using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// What Claude Code is doing right now, for the Pet widget (reading, searching, working, testing, a failed
/// tool…). Claude Code's own hooks post every tool call here; the agent keeps the last one per session in memory and
/// puts it on that session's row in the "work" frame (<see cref="AgentSession.Activity"/>), which only the paired phone
/// gets. Codex and Antigravity need no hook: the panel reads their last tool from the sessions the agent already watches.
/// </summary>
public static partial class ClaudeHook
{
    public const string ActivityEndpoint = "/api/hooks/claude/activity";
    internal static readonly string[] ActivityEvents = ["PreToolUse", "PostToolUse", "PostToolUseFailure", "UserPromptSubmit", "Stop"];

    // short and never blocking Claude Code: with the agent closed curl fails and "|| exit 0" keeps that quiet
    private static void ConfigureActivity(JsonObject hooks, bool install, int port, bool windows)
    {
        foreach (var ev in ActivityEvents)
            ConfigureEvent(hooks, ev, ActivityEndpoint, install, new JsonObject
            {
                ["type"] = "command",
                ["command"] = HookCommand(port, ActivityEndpoint, windows).Replace("--max-time 3600", "--max-time 3") + " || exit 0",
                ["timeout"] = 10,
            });
    }
}

public static partial class AiActivity
{
    /// <summary>How long a test result or a failed tool shows before the session goes back to thinking.</summary>
    public const long ResultMs = 4000;
    /// <summary>A session closed mid-turn leaves its last activity behind: it is forgotten after this long.</summary>
    public const long StaleMs = 10 * 60_000;
    private static readonly HashSet<string> ResultValues = ["tests_ok", "tests_fail", "error"];

    // per Claude Code session id: what it does now, and its last result with the time it came
    private sealed record Entry(string? Current, long CurrentAt, string? Result, long ResultAt);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Entry> Entries = new(StringComparer.Ordinal);
    private static readonly HashSet<string> Reading = new(StringComparer.OrdinalIgnoreCase) { "Read", "Glob", "Grep", "LS", "NotebookRead" };
    private static readonly HashSet<string> Web = new(StringComparer.OrdinalIgnoreCase) { "WebSearch", "WebFetch" };

    [GeneratedRegex(@"\b(pytest|py\.test|unittest|jest|vitest|mocha|cargo test|go test|dotnet test|npm (run )?test|yarn test|pnpm test|make test|rspec|phpunit|gradlew test)\b")]
    private static partial Regex TestCommand();

    // a count above zero ("1 failed", "Failed: 2", "3 errors", unittest's "failures=1"), pytest's FAILED lines, a
    // traceback or a non-zero exit; "Failed: 0" and "0 errors" are a passing run
    [GeneratedRegex(@"\b[1-9]\d*\s+(failed|failures?|errors?)\b|\b(failed|failures?|errors?)(:\s*|=)[1-9]|(?-i:\bFAIL(ED)?\b)|traceback|assertionerror|exit code [1-9]", RegexOptions.IgnoreCase)]
    private static partial Regex Failed();

    /// <summary>The activity one hook event stands for, or null when it changes nothing.</summary>
    internal static string? Decide(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object) return null;
        var ev = Str(input, "hook_event_name");
        var tool = Str(input, "tool_name") ?? "";
        var cmd = input.TryGetProperty("tool_input", out var ti) && ti.ValueKind == JsonValueKind.Object ? Str(ti, "command") ?? "" : "";
        var test = tool == "Bash" && TestCommand().IsMatch(cmd);
        return ev switch
        {
            "PreToolUse" => Reading.Contains(tool) ? "reading" : Web.Contains(tool) ? "searching" : test ? "testing" : "working",
            "PostToolUseFailure" => test ? "tests_fail" : "error",
            "PostToolUse" => test ? (Failed().IsMatch(Text(input, "tool_response")) ? "tests_fail" : "tests_ok") : "thinking",
            "UserPromptSubmit" => "thinking",
            "Stop" => "done",
            _ => null,
        };
    }

    /// <summary>Keeps what one hook event says about its session.</summary>
    internal static void Record(JsonElement input, long now)
    {
        if (Decide(input) is not { } value || Str(input, "session_id") is not { Length: > 0 and <= 200 } session) return;
        Entries.AddOrUpdate(session,
            _ => Next(null, value, now),
            (_, old) => Next(old, value, now));
        if (Entries.Count > 64)   // closed sessions: forget the stale ones
            foreach (var kv in Entries) if (now - Math.Max(kv.Value.CurrentAt, kv.Value.ResultAt) > StaleMs) Entries.TryRemove(kv);   // only if unchanged since
    }

    // a result is kept apart with its own time, so the Stop that follows it does not cut its moment short
    private static Entry Next(Entry? old, string value, long now) =>
        ResultValues.Contains(value) ? new Entry("thinking", now, value, now)
        : value == "done" ? new Entry(null, now, old?.Result, old?.ResultAt ?? 0)
        : new Entry(value, now, old?.Result, old?.ResultAt ?? 0);

    /// <summary>What a Claude Code session is doing for the panel: a fresh result, else its current activity, else null.</summary>
    internal static string? For(string session, long now) =>
        Entries.TryGetValue(session, out var e) ? Of(e, now).Activity : null;

    // what one entry shows now, and the mark of its result: both from the same (immutable) entry
    private static (string? Activity, long? Mark) Of(Entry e, long now) =>
        e.Result is { } r && now - e.ResultAt < ResultMs ? (r, e.ResultAt)
        : e.Current is { } c && now - e.CurrentAt < StaleMs ? (c, null)
        : (null, null);

    /// <summary>The session rows with each Claude Code session's activity on it (the others are left as they are).</summary>
    public static IReadOnlyList<AgentSession> Annotate(IReadOnlyList<AgentSession> rows, long now)
    {
        if (Entries.IsEmpty) return rows;
        return rows.Select(r =>
        {
            if (r.Tool != "claude" || !r.Id.StartsWith("claude:", StringComparison.Ordinal)) return r;
            if (!Entries.TryGetValue(r.Id["claude:".Length..], out var e) || Of(e, now) is not ({ } a, var mark)) return r;
            // a result carries its own mark, so two results in a row are two moments on the panel
            return r with { Activity = a, ActivityId = mark };
        }).ToList();
    }

    internal static void Clear() => Entries.Clear();

    public static void MapAiActivity(this WebApplication app) =>
        app.MapPost(ClaudeHook.ActivityEndpoint, async (HttpRequest req) =>
        {
            try
            {
                using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted);
                Record(doc.RootElement, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            }
            catch (JsonException) { }
            return Results.Text("");
        });

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    // the response's text as the tool printed it: a string as it is, an object's string fields (stdout, stderr…) decoded,
    // so a line break is a line break and not the two characters \n
    private static string Text(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return "";
        var s = v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Object => string.Join("\n", v.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String).Select(p => p.Value.GetString())),
            _ => v.GetRawText(),
        };
        return s;   // whole: a failure summary can come well before the end of a long run (nothing of it is kept)
    }
}
