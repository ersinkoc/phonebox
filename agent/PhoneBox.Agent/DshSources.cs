using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>One live report from an installed DSH phone-bridge bundle: which home/profile/version it runs in.</summary>
internal sealed record DshRuntimeInfo(string InstanceId, string Home, string Profile, string? Version,
    string? SessionsRoot, int? Pid, long FirstSeen, long LastSeen);

/// <summary>
/// The bridge reports the DSH process it runs in to the local agent. The report is stored next to the agent's other
/// local state so homes found that way stay discoverable after the DSH process (or PhoneBox itself) restarts.
/// </summary>
internal static class DshRuntimes
{
    private static readonly object Gate = new();
    private static Dictionary<string, DshRuntimeInfo>? _items;
    private const int MaxInstances = 200;
    private const long ActiveWindowMs = 90_000;

    internal static string StoragePath => Path.Combine(AppPaths.LocalDir, "dsh-runtime.json");

    public static IReadOnlyList<DshRuntimeInfo> Snapshot(bool activeOnly = false, long? nowMs = null)
    {
        lock (Gate)
        {
            EnsureLoaded();
            var now = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return _items!.Values
                .Where(r => !activeOnly || now - r.LastSeen < ActiveWindowMs)
                .OrderByDescending(r => r.LastSeen).ThenBy(r => r.InstanceId, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }

    /// <summary>Accept one report from the DSH bridge. Paths are normalised, the timestamp is the agent's clock.</summary>
    internal static bool Report(JsonElement input, long? nowMs = null)
    {
        if (input.ValueKind != JsonValueKind.Object) return false;
        var home = CleanPath(Str(input, "dsh_home"));
        if (home is null) return false;
        var sessions = CleanPath(Str(input, "sessions_root"));
        if (sessions is null) sessions = Path.Combine(home, "sessions");
        var profile = CleanToken(Str(input, "profile"), 100) ?? "";
        var version = CleanToken(Str(input, "version"), 80);
        var pid = input.TryGetProperty("pid", out var p) && p.TryGetInt32(out var n) && n > 0 ? n : (int?)null;
        var instanceId = CleanToken(Str(input, "instance_id"), 200);
        if (string.IsNullOrEmpty(instanceId))
        {
            var basis = Encoding.UTF8.GetBytes(home + "\0" + profile + "\0" + (pid?.ToString() ?? ""));
            instanceId = Convert.ToHexString(SHA256.HashData(basis))[..24].ToLowerInvariant();
        }
        var now = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (Gate)
        {
            EnsureLoaded();
            if (_items!.TryGetValue(instanceId, out var old)) now = Math.Max(now, old.FirstSeen);
            var firstSeen = _items.TryGetValue(instanceId, out var prior) ? prior.FirstSeen : now;
            _items[instanceId] = new DshRuntimeInfo(instanceId, home, profile, version, sessions, pid, firstSeen, now);
            if (_items.Count > MaxInstances)
                foreach (var stale in _items.Values.OrderBy(r => r.LastSeen).Take(_items.Count - MaxInstances).ToArray())
                    _items.Remove(stale.InstanceId);
            Save();
        }
        return true;
    }

    /// <summary>Testable reset/load point; the normal agent keeps one process-wide registry.</summary>
    internal static void ResetForTests() { lock (Gate) _items = null; }

    private static void EnsureLoaded()
    {
        if (_items is not null) return;
        var loaded = new Dictionary<string, DshRuntimeInfo>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(StoragePath))
            using (var doc = JsonDocument.Parse(File.ReadAllText(StoragePath)))
            {
                if (doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("instances", out var array) && array.ValueKind == JsonValueKind.Array)
                    foreach (var row in array.EnumerateArray())
                    {
                        if (row.ValueKind != JsonValueKind.Object) continue;
                        var id = CleanToken(Str(row, "instance_id"), 200);
                        var home = CleanPath(Str(row, "dsh_home"));
                        if (id is null || home is null) continue;
                        var sessions = CleanPath(Str(row, "sessions_root")) ?? Path.Combine(home, "sessions");
                        var profile = CleanToken(Str(row, "profile"), 100) ?? "";
                        var version = CleanToken(Str(row, "version"), 80);
                        var pid = row.TryGetProperty("pid", out var p) && p.TryGetInt32(out var n) && n > 0 ? n : (int?)null;
                        var first = row.TryGetProperty("first_seen", out var f) && f.TryGetInt64(out var fv) ? fv : 0L;
                        var last = row.TryGetProperty("last_seen", out var l) && l.TryGetInt64(out var lv) ? lv : 0L;
                        if (first <= 0 || last <= 0) continue;
                        loaded[id] = new DshRuntimeInfo(id, home, profile, version, sessions, pid, first, last);
                    }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { loaded.Clear(); }
        _items = loaded;
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LocalDir);
            var temp = StoragePath + ".tmp";
            var rows = _items!.Values.OrderBy(r => r.LastSeen).Select(r => new
            {
                instance_id = r.InstanceId, dsh_home = r.Home, profile = r.Profile, version = r.Version,
                sessions_root = r.SessionsRoot, pid = r.Pid, first_seen = r.FirstSeen, last_seen = r.LastSeen,
            });
            File.WriteAllText(temp, JsonSerializer.Serialize(new { instances = rows }));
            File.Move(temp, StoragePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static string? Str(JsonElement value, string name) =>
        value.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static string? CleanToken(string? value, int max)
    {
        var s = value?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length > max || s.Any(char.IsControl)) return null;
        return s;
    }

    internal static string? CleanPath(string? value)
    {
        var s = value?.Trim();
        if (string.IsNullOrEmpty(s) || s.Length > 1000 || s.Any(char.IsControl)) return null;
        try
        {
            if (!Path.IsPathFullyQualified(s)) return null;
            return Path.GetFullPath(s).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }
}

/// <summary>Discover the DSH homes/session roots the agent can read: configured, environment, default, and reported.</summary>
internal static class DshSourceDiscovery
{
    private static StringComparer Comparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static IReadOnlyList<string> Homes(string? configuredHome)
    {
        var homes = new List<string>();
        var seen = new HashSet<string>(Comparer);
        void Add(string? value)
        {
            var home = NormalizeHome(value);
            if (home is null || !seen.Add(home)) return;
            homes.Add(home);
        }
        Add(configuredHome);
        Add(Environment.GetEnvironmentVariable("DSH_HOME"));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dsh"));
        foreach (var report in DshRuntimes.Snapshot())
        {
            Add(report.Home);
            if (string.IsNullOrEmpty(report.Home) && report.SessionsRoot is { } reportedRoot)
                Add(Path.GetDirectoryName(reportedRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
        }
        return homes;
    }

    internal static IReadOnlyList<string> SessionRoots(string? configuredHome)
    {
        var roots = new List<string>();
        var seen = new HashSet<string>(Comparer);
        void Add(string? root)
        {
            var clean = DshRuntimes.CleanPath(root);
            if (clean is null || !seen.Add(clean)) return;
            roots.Add(clean);
        }
        foreach (var home in Homes(configuredHome)) Add(SessionRoot(home));
        foreach (var report in DshRuntimes.Snapshot()) Add(report.SessionsRoot ?? SessionRoot(report.Home));
        return roots;
    }

    internal static string SessionRoot(string? home) =>
        string.IsNullOrWhiteSpace(home) ? "" :
        home.Trim().TrimEnd('\\', '/').EndsWith("sessions", StringComparison.OrdinalIgnoreCase)
            ? home.Trim() : Path.Combine(home.Trim(), "sessions");

    internal static string? NormalizeHome(string? value)
    {
        var text = value?.Trim();
        if (text == "~") text = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        else if (text is not null && (text.StartsWith("~/", StringComparison.Ordinal) || text.StartsWith("~\\", StringComparison.Ordinal)))
            text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), text[2..]);
        var clean = DshRuntimes.CleanPath(text);
        if (clean is null) return null;
        // The legacy setting accepted a path to the sessions folder as well as its parent.
        return clean.EndsWith("sessions", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(clean) ?? clean : clean;
    }
}

/// <summary>
/// A stable file the bridge plugin reads to find the agent after a port change. The plugin cannot import the agent's
/// config, and hook files would need rewriting for every port; this one small file is read again for each request.
/// </summary>
internal static class DshBridgeDiscovery
{
    internal const string FileName = "dsh-bridge.json";
    internal static string PathFor(string configDir) => Path.Combine(configDir, FileName);

    internal static void Write(string configDir, int port)
    {
        try
        {
            Directory.CreateDirectory(configDir);
            var path = PathFor(configDir);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(new { url = $"http://127.0.0.1:{port}", port }));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
