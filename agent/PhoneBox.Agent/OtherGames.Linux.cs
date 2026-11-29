using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// Linux: the games Heroic Games Launcher (Epic through Legendary, GOG) and Lutris installed, read from the launchers'
/// own records only; no drive is walked. They start only through the launcher's own address
/// (<c>heroic://launch?appName=…&amp;runner=…</c>, <c>lutris:rungameid/&lt;id&gt;</c>), handed to <c>xdg-open</c>, so no
/// program the agent picked is run.
/// </summary>
public sealed partial class OtherGames
{
    /// <summary>The largest launcher record read (a library of a few thousand games is far smaller).</summary>
    private const int MaxRecordBytes = 16 << 20;
    /// <summary>How long <c>lutris --list-games</c> may take; it runs only when the list is read again.</summary>
    internal const int LutrisTimeoutMs = 15_000;

    private static (string Name, Func<IEnumerable<Found>> Read)[] LinuxLaunchers()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } c ? c : Path.Combine(home, ".config");
        // the AppImage / package and the Flatpak keep their records apart
        string[] heroic = [Path.Combine(config, "heroic"), Path.Combine(home, ".var", "app", "com.heroicgameslauncher.hgl", "config", "heroic")];
        return
        [
            ("heroic", () => heroic.SelectMany(d => FromHeroic(d))),
            ("lutris", () => FromLutris(RunLutris())),
        ];
    }

    /// <summary>
    /// Heroic's installed Epic games (<c>legendaryConfig/legendary/installed.json</c>, Legendary's own record: app name →
    /// title, install path, DLC) and GOG games (<c>gog_store/installed.json</c>: {"installed": [appName, install_path…]},
    /// named by the game's own goggame-&lt;id&gt;.info, else its folder). No record: Heroic or that store is not set up.
    /// A record that can't be read fails the look, so the last games found stay (<see cref="Collect"/>).
    /// </summary>
    internal static IEnumerable<Found> FromHeroic(string dir, Func<string, bool>? isLink = null)
    {
        var games = new List<Found>();
        if (Record(Path.Combine(dir, "legendaryConfig", "legendary", "installed.json")) is { } epic)
        {
            using var doc = JsonDocument.Parse(epic);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var entry in doc.RootElement.EnumerateObject())
                {
                    var g = entry.Value;
                    if (g.ValueKind != JsonValueKind.Object || Flag(g, "is_dlc")) continue;
                    var app = Text(g, "app_name") ?? entry.Name;
                    if (!LauncherId().IsMatch(app) || Text(g, "install_path") is not { Length: > 0 } path || !Usable(path, isLink)) continue;
                    var title = Text(g, "title") is { Length: > 0 } t ? t : Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
                    games.Add(new Found(IdOf(path), title, "heroic", path, null, HeroicUrl(app, "legendary")));
                }
        }
        if (Record(Path.Combine(dir, "gog_store", "installed.json")) is { } gog)
        {
            using var doc = JsonDocument.Parse(gog);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("installed", out var list)
                && list.ValueKind == JsonValueKind.Array)
                foreach (var g in list.EnumerateArray())
                {
                    if (g.ValueKind != JsonValueKind.Object || Flag(g, "is_dlc")) continue;
                    if (Text(g, "appName") is not { } app || !LauncherId().IsMatch(app)
                        || Text(g, "install_path") is not { Length: > 0 } path || !Usable(path, isLink)) continue;
                    games.Add(new Found(IdOf(path), GogName(path, app), "heroic", path, null, HeroicUrl(app, "gog")));
                }
        }
        return games;
    }

    internal static string HeroicUrl(string app, string runner) =>
        $"heroic://launch?appName={Uri.EscapeDataString(app)}&runner={runner}";

    /// <summary>A GOG game's name from its goggame-&lt;id&gt;.info (JSON, "name"), else its folder's name.</summary>
    private static string GogName(string dir, string app)
    {
        try
        {
            var info = Path.Combine(dir, $"goggame-{app}.info");
            if (File.Exists(info) && new FileInfo(info).Length < 1 << 20)
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(info));
                if (Text(doc.RootElement, "name") is { Length: > 0 } name) return name;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return Path.GetFileName(Path.TrimEndingDirectorySeparator(dir));
    }

    /// <summary>
    /// Lutris's installed games from <c>lutris --list-games --installed --json</c>: id, name, runner and folder. Games
    /// Lutris runs through Steam are left out (the widget lists Steam's games itself), and so are games without a folder
    /// here. Null output: Lutris is not installed.
    /// </summary>
    internal static IEnumerable<Found> FromLutris(string? json, Func<string, bool>? isLink = null)
    {
        if (json is null) return [];
        // Lutris may print a line or two before the list
        var start = json.IndexOf('[');
        if (start < 0) throw new InvalidDataException("Lutris did not list its games");
        var games = new List<Found>();
        using var doc = JsonDocument.Parse(json[start..]);
        foreach (var g in doc.RootElement.EnumerateArray())
        {
            if (g.ValueKind != JsonValueKind.Object || !g.TryGetProperty("id", out var idValue) || !idValue.TryGetInt64(out var id) || id <= 0) continue;
            if (string.Equals(Text(g, "runner"), "steam", StringComparison.OrdinalIgnoreCase)) continue;
            if (Text(g, "name") is not { Length: > 0 } name || Text(g, "directory") is not { Length: > 0 } dir || !Usable(dir, isLink)) continue;
            games.Add(new Found(IdOf(dir), name, "lutris", dir, null, $"lutris:rungameid/{id}"));
        }
        return games;
    }

    /// <summary>Lutris's list (its own command, or its Flatpak's), or null when Lutris is not installed. A list it
    /// could not give fails the look, so the last games found stay.</summary>
    private static string? RunLutris()
    {
#if WINDOWS
        return null;
#else
        string[]? command = Sh.Which("lutris") is { } lutris ? [lutris]
            : Sh.Which("flatpak") is { } flatpak && FlatpakInstalled("net.lutris.Lutris") ? [flatpak, "run", "--command=lutris", "net.lutris.Lutris"]
            : null;
        if (command is null) return null;
        return Sh.RunWithTimeout(LutrisTimeoutMs, command[0], [.. command[1..], "--list-games", "--installed", "--json"])
            ?? throw new IOException("lutris did not answer");
#endif
    }

    private static bool FlatpakInstalled(string app)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return File.Exists(Path.Combine("/var/lib/flatpak/exports/share/applications", app + ".desktop"))
            || File.Exists(Path.Combine(home, ".local", "share", "flatpak", "exports", "share", "applications", app + ".desktop"));
    }

    /// <summary>The address handed to the system: on Linux to <c>xdg-open</c> as one argument (no shell), elsewhere to
    /// the shell's URL handler as before.</summary>
    internal static ProcessStartInfo UrlStart(string url)
    {
        if (!OperatingSystem.IsLinux()) return new ProcessStartInfo { FileName = url, UseShellExecute = true };
        var start = new ProcessStartInfo("xdg-open") { UseShellExecute = false, WorkingDirectory = AppPaths.NeutralCwd };
        start.ArgumentList.Add(url);
        return start;
    }

    /// <summary>A launcher's record, or null when it isn't there (the launcher or store is not set up).</summary>
    private static string? Record(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return null;
            if (info.Length > MaxRecordBytes) throw new InvalidDataException("a launcher record is too large: " + path);
            return File.ReadAllText(path);
        }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static string? Text(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Flag(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;

    /// <summary>A launcher's game id: Legendary's app names and GOG's numbers; nothing that could change the address.</summary>
    [GeneratedRegex("^[A-Za-z0-9_.-]{1,128}$")]
    private static partial Regex LauncherId();
}
