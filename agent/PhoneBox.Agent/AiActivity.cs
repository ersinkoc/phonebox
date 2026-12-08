using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// What Claude Code is doing right now, for the Pet widget (reading, searching, working, testing, a failed
/// tool…). Claude Code's own hooks post every tool call here; the agent keeps the last one in the push store under
/// <see cref="Key"/> (local only), where the panel reads it like any pushed value. Codex and Antigravity need no hook:
/// the panel reads their last tool from the sessions the agent already watches.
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
    public const string Key = "ai-activity";
    private static readonly HashSet<string> Reading = new(StringComparer.OrdinalIgnoreCase) { "Read", "Glob", "Grep", "LS", "NotebookRead" };
    private static readonly HashSet<string> Web = new(StringComparer.OrdinalIgnoreCase) { "WebSearch", "WebFetch" };

    [GeneratedRegex(@"\b(pytest|py\.test|unittest|jest|vitest|mocha|cargo test|go test|dotnet test|npm (run )?test|yarn test|pnpm test|make test|rspec|phpunit|gradlew test)\b")]
    private static partial Regex TestCommand();

    [GeneratedRegex(@"(\bfailed\b|\bfailures?\b|\berrors?\b|traceback|assertionerror|\bFAIL\b|exit code [1-9])", RegexOptions.IgnoreCase)]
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

    public static void Hook(JsonElement input, PushStore push)
    {
        if (Decide(input) is not { } value) return;
        var data = JsonSerializer.SerializeToElement(new
        {
            value,
            tool = "claude",
            toolName = Str(input, "tool_name"),
            session = Str(input, "session_id"),
        });
        // a session that is closed mid-turn leaves its last activity behind: it fades after ten minutes
        push.Set(Key, data, 600);
    }

    public static void MapAiActivity(this WebApplication app) =>
        app.MapPost(ClaudeHook.ActivityEndpoint, async (HttpRequest req, PushStore push) =>
        {
            try
            {
                using var doc = await JsonDocument.ParseAsync(req.Body, cancellationToken: req.HttpContext.RequestAborted);
                Hook(doc.RootElement, push);
            }
            catch (JsonException) { }
            return Results.Text("");
        });

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string Text(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return "";
        var s = v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.GetRawText();
        return s.Length > 20_000 ? s[^20_000..] : s;
    }
}
