using System.Globalization;

namespace PhoneBox.Agent;

/// <summary>
/// Linux: the applications are the launchers (.desktop files) the desktop's own menu shows: Type=Application, not
/// NoDisplay or Hidden, and shown on this desktop (OnlyShowIn / NotShowIn against XDG_CURRENT_DESKTOP). A launcher's id
/// (its file name) belongs to the first folder that has it, the user's first, as the menu does. Named in the session's
/// language when the launcher has that name (Name[es]); opened with <c>gio launch</c> on the launcher's file (no shell,
/// the launcher's own Exec line, Flatpak and Snap apps included), or KDE's <c>kioclient exec</c> without gio.
/// </summary>
public sealed partial class AppCatalog
{
    internal sealed record Launcher(string Path, string Name, string? Icon);

    /// <summary>The menu's applications in <paramref name="dirs"/> (first folder wins per launcher id).</summary>
    internal static List<Launcher> ReadLaunchers(IEnumerable<string> dirs, string? desktops, string? language)
    {
        var current = (desktops ?? "").Split(':', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var found = new List<Launcher>();
        foreach (var dir in dirs)
        {
            List<string> files;
            try { files = Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.desktop").Order(StringComparer.Ordinal).ToList() : []; }
            catch { continue; }
            foreach (var file in files)
            {
                if (!ids.Add(System.IO.Path.GetFileName(file))) continue; // a user's copy (even a hidden one) replaces the system's
                try { if (ReadLauncher(file, current, language) is { } l) found.Add(l); }
                catch { }
            }
        }
        return found;
    }

    internal static Launcher? ReadLauncher(string file, IReadOnlyList<string> desktops, string? language)
    {
        var info = new FileInfo(file);
        if (info.Length > 256 * 1024) return null;
        // the session's language, then its base: es_ES.UTF-8 → Name[es_ES], Name[es]
        var lang = (language ?? "").Split('.', '@')[0];
        var baseLang = lang.Split('_')[0];
        string? name = null, nameLang = null, nameBase = null, icon = null, type = null, exec = null, only = null, not = null;
        bool hidden = false, inEntry = false;
        foreach (var raw in File.ReadLines(file))
        {
            var line = raw.Trim();
            if (line.StartsWith('[')) { if (inEntry) break; inEntry = line == "[Desktop Entry]"; continue; }
            if (!inEntry || line.Length == 0 || line[0] == '#') continue;
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var key = line[..eq].TrimEnd();
            var value = line[(eq + 1)..].TrimStart();
            switch (key)
            {
                case "Name": name ??= value; break;
                case "Icon": icon ??= value; break;
                case "Type": type ??= value; break;
                case "Exec": exec ??= value; break;
                case "OnlyShowIn": only ??= value; break;
                case "NotShowIn": not ??= value; break;
                case "NoDisplay" or "Hidden": hidden |= value.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                default:
                    if (lang.Length > 0 && key == $"Name[{lang}]") nameLang ??= value;
                    else if (baseLang.Length > 0 && key == $"Name[{baseLang}]") nameBase ??= value;
                    break;
            }
        }
        if (hidden || type != "Application" || exec is null) return null;
        static string[] List(string? v) => (v ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (only is not null && !List(only).Any(d => desktops.Contains(d, StringComparer.OrdinalIgnoreCase))) return null;
        if (List(not).Any(d => desktops.Contains(d, StringComparer.OrdinalIgnoreCase))) return null;
        var shown = nameLang ?? nameBase ?? name;
        return string.IsNullOrWhiteSpace(shown) ? null : new Launcher(file, shown, string.IsNullOrWhiteSpace(icon) ? null : icon);
    }

    /// <summary>The launcher folders, the user's first (see UnixProc.DesktopDirs).</summary>
    private static IEnumerable<string> LinuxRoots() =>
#if WINDOWS
        [];
#else
        UnixProc.DesktopDirs();
#endif

    private static byte[]? LinuxIcon(string? icon) =>
#if WINDOWS
        null;
#else
        icon is null ? null : UnixProc.IconNamed(icon);
#endif

    /// <summary>How a launcher is opened: <c>gio launch</c> with its file, or <c>kioclient exec</c> (KDE) without gio.</summary>
    internal static string[]? LinuxOpenCommand(string launcher, Func<string, string?> which) =>
        which("gio") is { } gio ? [gio, "launch", launcher]
        : which("kioclient") is { } kio ? [kio, "exec", launcher]
        : which("kioclient5") is { } kio5 ? [kio5, "exec", launcher]
        : null;

    private static string Language() =>
        Environment.GetEnvironmentVariable("LC_ALL") is { Length: > 0 } all ? all
        : Environment.GetEnvironmentVariable("LC_MESSAGES") is { Length: > 0 } messages ? messages
        : Environment.GetEnvironmentVariable("LANG") ?? CultureInfo.CurrentUICulture.Name.Replace('-', '_');
}
