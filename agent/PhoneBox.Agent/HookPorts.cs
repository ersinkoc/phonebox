using System.Globalization;

namespace PhoneBox.Agent;

/// <summary>
/// The AI agents' hooks name the agent's port in their command (<c>http://127.0.0.1:&lt;port&gt;/api/hooks/…</c>). When the
/// installed agent starts on another port than the one it last started on (#682), each kind of hook that still posts to
/// that old port is installed again, as the settings page's Install button does, so the prompts keep reaching the phone.
/// Hooks on any other port (a development agent's, <c>--port</c>) are left alone.
/// </summary>
internal static class HookPorts
{
    /// <summary>Next to the settings file: the port the installed agent last started on.</summary>
    internal const string LastPortFile = "last-port";

    /// <summary>One kind of hook: the files it can be in, the endpoints its commands post to, and its Install.</summary>
    internal sealed record Kind(string Name, Func<IEnumerable<string>> Files, string[] Endpoints, Func<int, string?> Install);

    /// <summary>The files are the ones the settings page reads for each card: WSL only with watching on or after an
    /// install there, and never a stopped distro's share (opening it would start the distro).</summary>
    internal static IReadOnlyList<Kind> Kinds(AgentConfig c) =>
    [
        new("Claude Code", () => ClaudeHook.AllTargets(c.Claude).Where(t => t.Installed && t.Running).Select(t => t.Path),
            [ClaudeHook.Endpoint, ClaudeHook.ContinuedEndpoint, ClaudeHook.StopEndpoint],
            port => ClaudeHook.ConfigureAll(true, port, c.Claude)),
        new("Codex", () => [CodexHook.HooksPath], [CodexHook.Endpoint],
            port => CodexHook.Configure(true, port, c.Claude.TimeoutSec)),
        new("Cursor", () => [CursorHook.HooksPath, .. WslHookInstalls.Targets(c.Cursor.WatchWsl, () => WslHomes.Running(),
                CursorHook.Remembered(CursorHook.WslInstallsPath), ".cursor", "hooks.json").Running],
            [CursorHook.Endpoint],
            port => CursorHook.ConfigureAll(true, port, c.Claude.TimeoutSec, c.Cursor.WatchWsl)),
        new("WorkBuddy", () => [WorkBuddyHook.SettingsPath], [WorkBuddyHook.Endpoint, WorkBuddyHook.ElicitationEndpoint],
            port => WorkBuddyHook.Configure(true, port, c.WorkBuddy.TimeoutSec)),
        new("Pi", () => PiHook.Targets().Where(t => t.Installed).Select(t => t.Path), [PiHook.Endpoint],
            port => PiHook.ConfigureAll(true, port, c.Claude.TimeoutSec)),
    ];

    internal static void Move(string lastPortPath, int port, IReadOnlyList<Kind> kinds, ILogger log)
    {
        // an agent from before #682 always started on 8765
        var last = ReadPort(lastPortPath) ?? AgentEndpoint.DefaultPort;
        var moved = true;
        if (last != port)
        {
            foreach (var kind in kinds)
            {
                try
                {
                    if (!kind.Files().Any(f => FilePostsTo(f, last, kind.Endpoints))) continue;
                    if (kind.Install(port) is { } error)
                    {
                        moved = false;
                        log.LogWarning("{Hook} hooks still post to port {Old}: {Error}. Install them again in Settings", kind.Name, last, error);
                    }
                    else log.LogInformation("{Hook} hooks moved from port {Old} to {Port}", kind.Name, last, port);
                }
                catch (Exception ex)
                {
                    moved = false;
                    log.LogWarning("{Hook} hooks still post to port {Old}: {Error}. Install them again in Settings", kind.Name, last, ex.Message);
                }
            }
        }
        // not noted while a hook still posts to the old port, so the next start tries again
        if (!moved || (last == port && File.Exists(lastPortPath))) return;
        try { File.WriteAllText(lastPortPath, port.ToString(CultureInfo.InvariantCulture)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("Could not note the agent's port in {Path}: {Error}", lastPortPath, ex.Message);
        }
    }

    internal static int? ReadPort(string path)
    {
        try
        {
            return int.TryParse(File.ReadAllText(path).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                && AgentEndpoint.Valid(port) ? port : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static bool FilePostsTo(string path, int port, string[] endpoints)
    {
        try { return File.Exists(path) && PostsTo(File.ReadAllText(path), port, endpoints); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>True when <paramref name="text"/> posts to one of <paramref name="endpoints"/> on 127.0.0.1:<paramref name="port"/>.</summary>
    internal static bool PostsTo(string text, int port, IEnumerable<string> endpoints) => endpoints.Any(endpoint =>
    {
        var url = "127.0.0.1:" + port.ToString(CultureInfo.InvariantCulture) + endpoint;
        for (var i = text.IndexOf(url, StringComparison.Ordinal); i >= 0; i = text.IndexOf(url, i + 1, StringComparison.Ordinal))
        {
            // the endpoint must end there, as for ClaudeHook.IsOurs: /api/hooks/codex/permission-audit is someone else's
            var end = i + url.Length;
            if (end == text.Length || !IsPathChar(text[end])) return true;
        }
        return false;
    });

    private static bool IsPathChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '/' or '~' or '%';
}
