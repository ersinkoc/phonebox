using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// Discovers recent Codex desktop / CLI project folders and manages shortcuts that open a specific
/// project or folder directly in Codex from the phone/PWA.
/// </summary>
public static partial class CodexProjects
{
    public const string IdPrefix = "codexproj-";

    public sealed record ProjectEntry(string Id, string Name, string Path);
    public sealed record FolderRequest(string? Id = null, string? Path = null, string? Label = null);

    [GeneratedRegex(@"^\[projects\.""((?:[^""\\]|\\.)+)""\]\s*$")]
    private static partial Regex TomlProjectSectionPattern();

    public static string? FindCodexExecutable(AgentConfig? cfg = null)
    {
        if (!OperatingSystem.IsWindows()) return null;

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            var desktopAlias = Path.Combine(localAppData, "Microsoft", "WindowsApps", "chatgpt-desktop.exe");
            if (File.Exists(desktopAlias)) return desktopAlias;
        }

        if (cfg?.Shortcuts is not null)
        {
            foreach (var s in cfg.Shortcuts)
            {
                var cmd = s.Cmd?.Trim();
                if (string.IsNullOrEmpty(cmd)) continue;
                if ((cmd.EndsWith("chatgpt-desktop.exe", StringComparison.OrdinalIgnoreCase)
                    || cmd.EndsWith("Codex.exe", StringComparison.OrdinalIgnoreCase))
                    && File.Exists(cmd))
                {
                    return cmd;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            var codexAlias = Path.Combine(localAppData, "Microsoft", "WindowsApps", "codex.exe");
            if (File.Exists(codexAlias)) return codexAlias;
        }

        return CodexQuota.Find();
    }

    public static IReadOnlyList<ProjectEntry> ScanRecentFolders(string? codexHomeOverride = null)
    {
        if (codexHomeOverride is null && !OperatingSystem.IsWindows()) return [];

        var home = codexHomeOverride
            ?? Environment.GetEnvironmentVariable("CODEX_HOME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        if (string.IsNullOrWhiteSpace(home) || !Directory.Exists(home)) return [];

        var seen = new Dictionary<string, ProjectEntry>(StringComparer.OrdinalIgnoreCase);

        var globalStatePath = Path.Combine(home, ".codex-global-state.json");
        if (File.Exists(globalStatePath))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(globalStatePath));
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("local-projects", out var lp) && lp.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var prop in lp.EnumerateObject())
                        {
                            var projObj = prop.Value;
                            if (projObj.ValueKind != JsonValueKind.Object) continue;
                            var friendlyName = projObj.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                                ? nameEl.GetString()?.Trim()
                                : null;
                            if (projObj.TryGetProperty("rootPaths", out var roots) && roots.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var r in roots.EnumerateArray())
                                    if (r.ValueKind == JsonValueKind.String)
                                        TryAddFolder(r.GetString(), friendlyName, seen);
                            }
                        }
                    }

                    foreach (var key in new[] { "active-workspace-roots", "electron-saved-workspace-roots" })
                    {
                        if (root.TryGetProperty(key, out var arr) && arr.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var r in arr.EnumerateArray())
                                if (r.ValueKind == JsonValueKind.String)
                                    TryAddFolder(r.GetString(), null, seen);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or System.Security.SecurityException)
            {
                // Skip unreadable or malformed global state files.
            }
        }

        var configTomlPath = Path.Combine(home, "config.toml");
        if (File.Exists(configTomlPath))
        {
            try
            {
                foreach (var rawLine in File.ReadLines(configTomlPath))
                {
                    var m = TomlProjectSectionPattern().Match(rawLine.Trim());
                    if (!m.Success) continue;
                    var unescaped = m.Groups[1].Value.Replace(@"\\", @"\").Replace(@"\""", "\"");
                    TryAddFolder(unescaped, null, seen);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                // Skip unreadable config.toml.
            }
        }

        return seen.Values.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Path, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private static void TryAddFolder(string? raw, string? friendlyName, Dictionary<string, ProjectEntry> seen)
    {
        var normalized = AntigravityProjects.NormalizeFolderPath(raw);
        if (normalized is null) return;
        if (seen.TryGetValue(normalized, out var existing))
        {
            if (!string.IsNullOrWhiteSpace(friendlyName) && existing.Name == FolderLabel(normalized))
                seen[normalized] = existing with { Name = friendlyName };
            return;
        }
        if (!Directory.Exists(normalized)) return;
        var label = !string.IsNullOrWhiteSpace(friendlyName) ? friendlyName : FolderLabel(normalized);
        seen[normalized] = new ProjectEntry(IdForPath(normalized), label, normalized);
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

    public static object ListForPhone(AgentConfig cfg, string? codexHomeOverride = null)
    {
        var supported = OperatingSystem.IsWindows() || codexHomeOverride is not null;
        var exe = codexHomeOverride is not null ? "chatgpt-desktop.exe" : FindCodexExecutable(cfg);
        if (!supported) return new { supported = false, ideFound = false, projects = Array.Empty<object>() };

        var saved = cfg.Shortcuts
            .Where(s => s.Id.StartsWith(IdPrefix, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);

        var items = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();

        foreach (var p in ScanRecentFolders(codexHomeOverride))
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

        // Keep saved Codex project shortcuts visible & removable even if removed from Codex state.
        foreach (var s in saved.Values)
        {
            if (items.ContainsKey(s.Id)) continue;
            var folder = AntigravityProjects.NormalizeFolderPath(s.Cwd) ?? s.Args?.Trim().Trim('"') ?? "";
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
            var normalized = AntigravityProjects.NormalizeFolderPath(rawPath);
            if (normalized is not null && Directory.Exists(normalized)) return normalized;
            return null;
        }
        if (!string.IsNullOrWhiteSpace(id))
        {
            var saved = cfg.Shortcuts.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
            if (saved is not null)
            {
                var fromSaved = AntigravityProjects.NormalizeFolderPath(saved.Cwd) ?? AntigravityProjects.NormalizeFolderPath(saved.Args);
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
            return (400, new { error = "Opening Codex folders is only supported on Windows." });

        var exe = FindCodexExecutable(cfg);
        if (exe is null)
            return (404, new { error = "Codex executable was not found on this PC." });

        var folder = ResolveFolderPath(id, rawPath, cfg);
        if (folder is null)
            return (404, new { error = "Folder not found on this PC." });

        try
        {
            var psi = new ProcessStartInfo(exe, $"\"{folder}\"")
            {
                UseShellExecute = true,
                WorkingDirectory = folder,
            };
            Process.Start(psi)?.Dispose();
            return (200, new { ok = true, path = folder });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return (500, new { error = "Could not launch Codex: " + ex.Message });
        }
    }

    public static (int Status, object Body) AddShortcut(string? id, string? rawPath, string? customLabel, ConfigStore store, PushStore push)
    {
        if (!OperatingSystem.IsWindows())
            return (400, new { error = "Codex project shortcuts are only supported on Windows." });

        var current = store.Get();
        var exe = FindCodexExecutable(current);
        if (exe is null)
            return (404, new { error = "Codex executable was not found on this PC." });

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
            Icon = "◎",
            Color = "#1f2937",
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
            return (400, new { error = "Only Codex project shortcuts can be removed here." });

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
