using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// Scans installed Windows Start Menu shortcuts (.lnk) so the phone/PWA can add or remove
/// existing Windows apps on the Shortcuts &amp; Apps shelf without ever sending raw file paths.
/// </summary>
public static class WindowsAppsCatalog
{
    public const string IdPrefix = "winapp-";
    private const long CacheMs = 120_000;

    public sealed record WinAppEntry(string Id, string Name, string Path);

    private static readonly object Gate = new();
    private static IReadOnlyList<WinAppEntry> _cached = [];
    private static long _scannedAt = long.MinValue / 2;

    private static readonly string[] SkipWords =
    [
        "uninstall", "readme", "help", "manual", "license", "documentation", "release notes", "website", "visit "
    ];

    public static IReadOnlyList<WinAppEntry> Scan(bool force = false, IEnumerable<string>? rootsOverride = null)
    {
        if (rootsOverride is not null) return ScanRoots(rootsOverride);
        if (!OperatingSystem.IsWindows()) return [];
        var now = Environment.TickCount64;
        lock (Gate)
        {
            if (!force && _cached.Count > 0 && now - _scannedAt < CacheMs)
                return _cached;
            _cached = ScanRoots(DefaultRoots());
            _scannedAt = now;
            return _cached;
        }
    }

    private static IEnumerable<string> DefaultRoots()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (!string.IsNullOrWhiteSpace(appData))
            yield return Path.Combine(appData, "Microsoft", "Windows", "Start Menu", "Programs");
        if (!string.IsNullOrWhiteSpace(common))
            yield return Path.Combine(common, "Microsoft", "Windows", "Start Menu", "Programs");
    }

    internal static IReadOnlyList<WinAppEntry> ScanRoots(IEnumerable<string> roots)
    {
        var found = new Dictionary<string, WinAppEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var lnk in files)
            {
                var name = Path.GetFileNameWithoutExtension(lnk).Trim();
                if (string.IsNullOrEmpty(name)) continue;
                var lower = name.ToLowerInvariant();
                if (SkipWords.Any(w => lower.Contains(w, StringComparison.Ordinal))) continue;
                if (found.ContainsKey(lower)) continue;
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(lnk.ToLowerInvariant())))[..12].ToLowerInvariant();
                found[lower] = new WinAppEntry(IdPrefix + hash, name, lnk);
            }
        }
        return found.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static object ListForPhone(AgentConfig cfg, IEnumerable<string>? rootsOverride = null)
    {
        var supported = OperatingSystem.IsWindows() || rootsOverride is not null;
        if (!supported) return new { supported = false, apps = Array.Empty<object>() };
        var existingIds = cfg.Shortcuts.Select(s => s.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingLabels = cfg.Shortcuts.Select(s => s.Label.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var existingCmds = cfg.Shortcuts.Select(s => s.Cmd.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var apps = Scan(rootsOverride: rootsOverride).Select(a =>
        {
            var removable = existingIds.Contains(a.Id);
            var added = removable || existingCmds.Contains(a.Path) || existingLabels.Contains(a.Name);
            return new { id = a.Id, name = a.Name, added, removable };
        }).ToArray();
        return new { supported = true, apps };
    }

    public static (int Status, object Body) AddShortcut(string? id, ConfigStore store, PushStore push, IEnumerable<string>? rootsOverride = null)
    {
        if (string.IsNullOrWhiteSpace(id) || !id.StartsWith(IdPrefix, StringComparison.Ordinal))
            return (400, new { error = "Invalid app id." });
        var match = Scan(rootsOverride: rootsOverride).FirstOrDefault(a => a.Id == id);
        if (match is null)
            return (404, new { error = "Installed Windows app not found." });

        var current = store.Get();
        if (current.Shortcuts.Any(s => string.Equals(s.Id, match.Id, StringComparison.OrdinalIgnoreCase)))
            return (200, new { ok = true, id = match.Id, name = match.Name, alreadyAdded = true });

        current.Shortcuts.Add(new Shortcut
        {
            Id = match.Id,
            Label = match.Name,
            Icon = "🚀",
            Color = "#314657",
            Cmd = match.Path,
        });

        var json = JsonSerializer.Serialize(current, ConfigStore.WriteOpts);
        if (store.Save(json) is { } err)
            return (409, new { error = err });

        push.Emit("refresh");
        return (200, new { ok = true, id = match.Id, name = match.Name });
    }

    public static (int Status, object Body) RemoveShortcut(string? id, ConfigStore store, PushStore push)
    {
        if (string.IsNullOrWhiteSpace(id) || !id.StartsWith(IdPrefix, StringComparison.Ordinal))
            return (400, new { error = "Only added Windows apps can be removed here." });

        var current = store.Get();
        var removed = current.Shortcuts.RemoveAll(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
            return (404, new { error = "App shortcut not found." });

        var json = JsonSerializer.Serialize(current, ConfigStore.WriteOpts);
        if (store.Save(json) is { } err)
            return (409, new { error = err });

        push.Emit("refresh");
        return (200, new { ok = true, id });
    }
}
