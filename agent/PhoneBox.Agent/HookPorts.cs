using System.Globalization;

namespace PhoneBox.Agent;

/// <summary>
/// The AI agents' hooks name the agent's port in their command (<c>http://127.0.0.1:&lt;port&gt;/api/hooks/…</c>). When the
/// installed agent starts on another port than before (#682), each kind of hook with a file that still posts to an
/// earlier port is installed again, as the settings page's Install button does, so the prompts keep reaching the phone.
/// A kind whose files post only to other ports (a development agent's, <c>--port</c>) is not installed again; installing
/// a kind replaces PhoneBox's hooks in the files it writes, as that button does.
/// </summary>
internal static class HookPorts
{
    /// <summary>Next to the settings file: the port the installed agent last started on. A second launch opens it.</summary>
    internal const string LastPortFile = "last-port";

    /// <summary>Next to the settings file, while hooks may still post to them: the ports the agent started on before.
    /// Kept until every kind's files were read and moved, so a move that failed, or a port changed again before it was
    /// done, is tried again at each start.</summary>
    internal const string OldPortsFile = "hook-ports";

    /// <summary>The files a kind of hook can be in that can be read now, and how many more it may be in that cannot: a
    /// remembered install in a stopped WSL distro, whose share is not opened (that would start the distro).</summary>
    internal sealed record HookFiles(IReadOnlyList<string> Readable, int Stopped = 0);

    /// <summary>One kind of hook: its files, the endpoints its commands post to, and its Install.</summary>
    internal sealed record Kind(string Name, Func<HookFiles> Files, string[] Endpoints, Func<int, string?> Install);

    /// <summary>The files are the ones the settings page reads for each card (WSL only with watching on or after an
    /// install there), with or without the latest set of hooks: an older install posts to the old port too. Installing
    /// again also reaches a remembered WSL install while WSL watching is off, which Install alone leaves as it is.</summary>
    internal static IReadOnlyList<Kind> Kinds(AgentConfig c) =>
    [
        new("Claude Code", () =>
            {
                var targets = ClaudeHook.AllTargets(c.Claude);
                return new([.. targets.Where(t => t.Running).Select(t => t.Path)], targets.Count(t => !t.Running));
            },
            [ClaudeHook.Endpoint, ClaudeHook.ContinuedEndpoint, ClaudeHook.StopEndpoint],
            port => ClaudeHook.ConfigureAll(true, port, c.Claude, rememberedToo: true)),
        new("Codex", () => new([CodexHook.HooksPath]), [CodexHook.Endpoint],
            port => CodexHook.Configure(true, port, c.Claude.TimeoutSec)),
        new("Cursor", () =>
            {
                var (running, stopped) = WslHookInstalls.Targets(c.Cursor.WatchWsl, () => WslHomes.Running(),
                    CursorHook.Remembered(CursorHook.WslInstallsPath), ".cursor", "hooks.json");
                return new([CursorHook.HooksPath, .. running], stopped.Count);
            },
            [CursorHook.Endpoint],
            port => CursorHook.ConfigureAll(true, port, c.Claude.TimeoutSec, c.Cursor.WatchWsl, rememberedToo: true)),
        new("WorkBuddy", () => new([WorkBuddyHook.SettingsPath]), [WorkBuddyHook.Endpoint, WorkBuddyHook.ElicitationEndpoint],
            port => WorkBuddyHook.Configure(true, port, c.WorkBuddy.TimeoutSec)),
        new("Pi", () => new([.. PiHook.Targets().Select(t => t.Path)]), [PiHook.Endpoint],
            port => PiHook.ConfigureAll(true, port, c.Claude.TimeoutSec)),
    ];

    internal static void Move(string configDir, int port, IReadOnlyList<Kind> kinds, ILogger log)
    {
        var lastPath = Path.Combine(configDir, LastPortFile);
        var oldPath = Path.Combine(configDir, OldPortsFile);
        // an agent from before #682 always started on 8765
        var last = ReadPort(lastPath) ?? AgentEndpoint.DefaultPort;
        var old = ReadPorts(oldPath).Append(last).Where(p => p != port).Distinct().Order().ToList();
        try
        {
            // the earlier ports first: a start that ends before the hooks are moved still finds them at the next one
            if (old.Count > 0) File.WriteAllText(oldPath, string.Join('\n', old) + "\n");
            if (last != port || !File.Exists(lastPath)) File.WriteAllText(lastPath, port.ToString(CultureInfo.InvariantCulture));
            if (old.Count == 0)
            {
                File.Delete(oldPath);
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("Could not note the agent's port in {Path}: {Error}", configDir, ex.Message);
            return;
        }
        var olds = string.Join(", ", old);
        var moved = true;
        foreach (var kind in kinds)
        {
            try
            {
                var files = kind.Files();
                if (files.Stopped > 0)
                {
                    moved = false;
                    log.LogInformation("{Hook} hooks in {Count} stopped WSL distro(s) are checked for port {Old} at a later start",
                        kind.Name, files.Stopped, olds);
                }
                if (!files.Readable.Any(f => FilePostsTo(f, old, kind.Endpoints))) continue;
                var error = kind.Install(port);
                // a file that Install does not write keeps its hook on the old port: tried again next time, not taken as moved
                if (error is null && files.Readable.FirstOrDefault(f => FilePostsTo(f, old, kind.Endpoints)) is { } left)
                    error = $"{left} was not changed";
                if (error is null) log.LogInformation("{Hook} hooks moved from port {Old} to {Port}", kind.Name, olds, port);
                else
                {
                    moved = false;
                    log.LogWarning("{Hook} hooks still post to port {Old}: {Error}. Install them again in Settings", kind.Name, olds, error);
                }
            }
            catch (Exception ex)
            {
                moved = false;
                log.LogWarning("{Hook} hooks still post to port {Old}: {Error}. Install them again in Settings", kind.Name, olds, ex.Message);
            }
        }
        if (!moved) return;
        try { File.Delete(oldPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.LogWarning("Could not delete {Path}: {Error}", oldPath, ex.Message);
        }
    }

    /// <summary>The one port in a file such as <see cref="LastPortFile"/>, or null.</summary>
    internal static int? ReadPort(string path) => ReadPorts(path) is [var port] ? port : null;

    /// <summary>The ports in a file, one per line; none when it is missing, unreadable, or has a line that is not one.</summary>
    internal static IReadOnlyList<int> ReadPorts(string path)
    {
        try
        {
            var ports = new List<int>();
            foreach (var line in File.ReadAllLines(path).Select(l => l.Trim()).Where(l => l.Length > 0))
            {
                if (!int.TryParse(line, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1024 or > 65535)
                    return [];
                ports.Add(port);
            }
            return ports;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>A missing file posts to nothing; one that cannot be read throws, so its move is tried again.</summary>
    private static bool FilePostsTo(string path, IReadOnlyList<int> ports, string[] endpoints)
    {
        string text;
        try { text = File.ReadAllText(path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
        return ports.Any(port => PostsTo(text, port, endpoints));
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
