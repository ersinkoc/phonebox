using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// Discovers recent Antigravity IDE / Antigravity folders and manages shortcuts that open a specific
/// project or folder directly in Antigravity from the phone/PWA.
/// </summary>
public static class AntigravityProjects
{
    public const string IdPrefix = "agyproj-";

    public sealed record ProjectEntry(string Id, string Name, string Path);
    public sealed record FolderRequest(string? Id = null, string? Path = null, string? Label = null);

    public static string? FindIdeExecutable(AgentConfig? cfg = null)
    {
        if (!OperatingSystem.IsWindows()) return null;

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            string[] known =
            [
                Path.Combine(localAppData, "Programs", "Antigravity IDE", "Antigravity IDE.exe"),
                Path.Combine(localAppData, "Programs", "Antigravity", "Antigravity.exe"),
            ];
            foreach (var p in known)
                if (File.Exists(p)) return p;
        }

        if (cfg?.Shortcuts is not null)
        {
            foreach (var s in cfg.Shortcuts)
            {
                var cmd = s.Cmd?.Trim();
                if (string.IsNullOrEmpty(cmd)) continue;
                if ((cmd.EndsWith("Antigravity IDE.exe", StringComparison.OrdinalIgnoreCase)
                    || cmd.EndsWith("Antigravity.exe", StringComparison.OrdinalIgnoreCase))
                    && File.Exists(cmd))
                {
                    return cmd;
                }
            }
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        string[] bins = ["antigravity.cmd", "antigravity.exe", "agy.cmd", "agy.exe"];
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var bin in bins)
            {
                try
                {
                    var full = Path.Combine(dir, bin);
                    if (File.Exists(full)) return full;
                }
                catch { }
            }
        }
        return null;
    }

    public static IReadOnlyList<ProjectEntry> ScanRecentFolders(IEnumerable<string>? storageFilesOverride = null)
    {
        if (storageFilesOverride is null && !OperatingSystem.IsWindows()) return [];

        IEnumerable<string> storageFiles = storageFilesOverride ?? DefaultStorageFiles();
        var seen = new Dictionary<string, ProjectEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in storageFiles)
        {
            if (string.IsNullOrWhiteSpace(file) || !File.Exists(file)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;

                // Priority: currently open / last active windows first, then backup folders, then workspace history.
                if (root.TryGetProperty("windowsState", out var ws) && ws.ValueKind == JsonValueKind.Object)
                {
                    if (ws.TryGetProperty("lastActiveWindow", out var lastWin) && lastWin.ValueKind == JsonValueKind.Object)
                        TryAddFromWindowObject(lastWin, seen);
                    if (ws.TryGetProperty("openedWindows", out var opened) && opened.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var w in opened.EnumerateArray())
                            if (w.ValueKind == JsonValueKind.Object)
                                TryAddFromWindowObject(w, seen);
                    }
                }

                if (root.TryGetProperty("backupWorkspaces", out var bw) && bw.ValueKind == JsonValueKind.Object
                    && bw.TryGetProperty("folders", out var folders) && folders.ValueKind == JsonValueKind.Array)
                {
                    foreach (var f in folders.EnumerateArray())
                    {
                        if (f.ValueKind == JsonValueKind.Object && f.TryGetProperty("folderUri", out var u) && u.ValueKind == JsonValueKind.String)
                            TryAddFolder(u.GetString(), seen);
                    }
                }

                if (root.TryGetProperty("profileAssociations", out var pa) && pa.ValueKind == JsonValueKind.Object
                    && pa.TryGetProperty("workspaces", out var workspaces) && workspaces.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in workspaces.EnumerateObject())
                        TryAddFolder(prop.Name, seen);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException)
            {
                // Skip unreadable or malformed storage files.
            }
        }

        return seen.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static IEnumerable<string> DefaultStorageFiles()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData)) yield break;
        yield return Path.Combine(appData, "Antigravity IDE", "User", "globalStorage", "storage.json");
        yield return Path.Combine(appData, "Antigravity", "User", "globalStorage", "storage.json");
    }

    private static void TryAddFromWindowObject(JsonElement win, Dictionary<string, ProjectEntry> seen)
    {
        if (win.TryGetProperty("folder", out var f) && f.ValueKind == JsonValueKind.String)
            TryAddFolder(f.GetString(), seen);
        if (win.TryGetProperty("folderUri", out var fu) && fu.ValueKind == JsonValueKind.String)
            TryAddFolder(fu.GetString(), seen);
    }

    private static void TryAddFolder(string? raw, Dictionary<string, ProjectEntry> seen)
    {
        var normalized = NormalizeFolderPath(raw);
        if (normalized is null || seen.ContainsKey(normalized)) return;
        if (!Directory.Exists(normalized)) return;
        seen[normalized] = new ProjectEntry(IdForPath(normalized), FolderLabel(normalized), normalized);
    }

    internal static string? NormalizeFolderPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim().Trim('"');
        if (s.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                s = new Uri(s).LocalPath;
            }
            catch (UriFormatException)
            {
                s = Uri.UnescapeDataString(s["file://".Length..].TrimStart('/'));
            }
            // VS Code / Antigravity encode Windows drive colons as %3A, so Uri.LocalPath returns "/d:/...".
            if (OperatingSystem.IsWindows() && s.Length >= 3 && (s[0] == '/' || s[0] == '\\') && char.IsAsciiLetter(s[1]) && s[2] == ':')
                s = s[1..].Replace('/', '\\');
        }
        if (s.Length == 0 || s.StartsWith("vscode-", StringComparison.OrdinalIgnoreCase)) return null;
        try
        {
            var full = Path.GetFullPath(s);
            var root = Path.GetPathRoot(full);
            if (!string.IsNullOrEmpty(root) && string.Equals(full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
                return root;
            return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return null;
        }
    }

    internal static string IdForPath(string normalizedPath)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath.ToLowerInvariant())))[..12].ToLowerInvariant();
        return IdPrefix + hash;
    }

    private static string FolderLabel(string normalizedPath)
    {
        var name = Path.GetFileName(normalizedPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        return string.IsNullOrWhiteSpace(name) ? normalizedPath : name;
    }

    public static object ListForPhone(AgentConfig cfg, IEnumerable<string>? storageFilesOverride = null)
    {
        var supported = OperatingSystem.IsWindows() || storageFilesOverride is not null;
        var exe = storageFilesOverride is not null ? "Antigravity IDE.exe" : FindIdeExecutable(cfg);
        if (!supported) return new { supported = false, ideFound = false, projects = Array.Empty<object>() };

        var saved = cfg.Shortcuts
            .Where(s => s.Id.StartsWith(IdPrefix, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);

        var items = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();

        foreach (var p in ScanRecentFolders(storageFilesOverride))
        {
            var isAdded = saved.ContainsKey(p.Id);
            items[p.Id] = new
            {
                id = p.Id,
                name = isAdded && !string.IsNullOrWhiteSpace(saved[p.Id].Label) ? saved[p.Id].Label : p.Name,
                path = p.Path,
                added = isAdded,
                removable = isAdded,
            };
            order.Add(p.Id);
        }

        // Keep saved project shortcuts visible & removable even if no longer in storage.json.
        foreach (var s in saved.Values)
        {
            if (items.ContainsKey(s.Id)) continue;
            var folder = NormalizeFolderPath(s.Cwd) ?? s.Args?.Trim().Trim('"') ?? "";
            items[s.Id] = new
            {
                id = s.Id,
                name = string.IsNullOrWhiteSpace(s.Label) ? FolderLabel(folder) : s.Label,
                path = folder,
                added = true,
                removable = true,
            };
            order.Add(s.Id);
        }

        return new
        {
            supported = true,
            ideFound = exe is not null,
            projects = order.Select(id => items[id]).ToArray(),
        };
    }

    private static string? ResolveFolderPath(string? id, string? rawPath, AgentConfig cfg)
    {
        if (!string.IsNullOrWhiteSpace(rawPath))
        {
            var normalized = NormalizeFolderPath(rawPath);
            if (normalized is not null && Directory.Exists(normalized)) return normalized;
            return null;
        }
        if (!string.IsNullOrWhiteSpace(id))
        {
            var saved = cfg.Shortcuts.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
            if (saved is not null)
            {
                var fromSaved = NormalizeFolderPath(saved.Cwd) ?? NormalizeFolderPath(saved.Args);
                if (fromSaved is not null && Directory.Exists(fromSaved)) return fromSaved;
            }
            var scanned = ScanRecentFolders().FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));
            if (scanned is not null && Directory.Exists(scanned.Path)) return scanned.Path;
        }
        return null;
    }

    public static (int Status, object Body) OpenFolder(string? id, string? rawPath, AgentConfig cfg)
    {
        if (!OperatingSystem.IsWindows())
            return (400, new { error = "Opening Antigravity folders is only supported on Windows." });

        var exe = FindIdeExecutable(cfg);
        if (exe is null)
            return (404, new { error = "Antigravity IDE executable was not found on this PC." });

        var folder = ResolveFolderPath(id, rawPath, cfg);
        if (folder is null)
            return (404, new { error = "Folder not found on this PC." });

        try
        {
            ProcessStartInfo psi;
            if (exe.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || exe.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
            {
                psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = folder };
                psi.ArgumentList.Add("/c");
                psi.ArgumentList.Add(exe);
                psi.ArgumentList.Add(folder);
            }
            else
            {
                psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = folder };
                psi.ArgumentList.Add(folder);
            }
            Process.Start(psi)?.Dispose();
            return (200, new { ok = true, path = folder });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (500, new { error = "Could not launch Antigravity IDE: " + ex.Message });
        }
    }

    public static (int Status, object Body) AddShortcut(string? id, string? rawPath, string? customLabel, ConfigStore store, PushStore push)
    {
        if (!OperatingSystem.IsWindows())
            return (400, new { error = "Antigravity project shortcuts are only supported on Windows." });

        var current = store.Get();
        var exe = FindIdeExecutable(current);
        if (exe is null)
            return (404, new { error = "Antigravity IDE executable was not found on this PC." });

        var folder = ResolveFolderPath(id, rawPath, current);
        if (folder is null)
            return (400, new { error = "Enter an existing folder path on this PC." });

        var shortcutId = IdForPath(folder);
        var label = string.IsNullOrWhiteSpace(customLabel) ? FolderLabel(folder) : customLabel.Trim();
        if (label.Length > 48) label = label[..48].Trim();

        if (current.Shortcuts.Any(s => string.Equals(s.Id, shortcutId, StringComparison.OrdinalIgnoreCase)))
            return (200, new { ok = true, id = shortcutId, name = label, path = folder, alreadyAdded = true });

        current.Shortcuts.Add(new Shortcut
        {
            Id = shortcutId,
            Label = label,
            Icon = "✦",
            Color = "#1d3557",
            Cmd = exe,
            Args = $"\"{folder}\"",
            Cwd = folder,
        });

        var json = JsonSerializer.Serialize(current, ConfigStore.WriteOpts);
        if (store.Save(json) is { } err)
            return (409, new { error = err });

        push.Emit("refresh");
        return (200, new { ok = true, id = shortcutId, name = label, path = folder });
    }

    public static (int Status, object Body) RemoveShortcut(string? id, ConfigStore store, PushStore push)
    {
        if (string.IsNullOrWhiteSpace(id) || !id.StartsWith(IdPrefix, StringComparison.OrdinalIgnoreCase))
            return (400, new { error = "Only Antigravity project shortcuts can be removed here." });

        var current = store.Get();
        var removed = current.Shortcuts.RemoveAll(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
            return (404, new { error = "Project shortcut not found." });

        var json = JsonSerializer.Serialize(current, ConfigStore.WriteOpts);
        if (store.Save(json) is { } err)
            return (409, new { error = err });

        push.Emit("refresh");
        return (200, new { ok = true, id });
    }
}
