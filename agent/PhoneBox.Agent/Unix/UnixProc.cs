using System.Diagnostics;

namespace PhoneBox.Agent;

/// <summary>Process details on Linux (/proc) and macOS (ps): executable, arguments, owner, a friendly name and an icon.</summary>
public static class UnixProc
{
    // OrdinalIgnoreCase: Kill("finder") must match "Finder" the same way the process list locks it.
    public static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        // Linux
        "systemd", "init", "kthreadd", "Xorg", "Xwayland", "gnome-shell", "gnome-session-binary", "plasmashell", "kwin_x11", "kwin_wayland",
        "mutter", "pipewire", "pipewire-pulse", "wireplumber", "pulseaudio", "dbus-daemon", "dbus-broker", "sshd", "login", "gdm", "sddm", "lightdm",
        "NetworkManager", "polkitd", "udisksd", "upowerd",
        // macOS
        "kernel_task", "launchd", "WindowServer", "loginwindow", "Dock", "Finder", "SystemUIServer", "coreaudiod", "mds", "mds_stores",
        "cfprefsd", "distnoted", "ControlCenter", "NotificationCenter",
        // ours
        "PhoneBoxAgent", "adb", "dotnet",
    };

    private record PsRow(uint Uid, string Path, string Comm, string Args, long RssKb);
    private static Dictionary<int, PsRow> _ps = [];
    private static long _psAt;
    private static readonly object PsLock = new();

    /// <summary>macOS: owner, executable, RSS (KiB) and arguments of every process from two <c>ps</c> calls, cached for
    /// two seconds (one <c>ps</c> per process takes seconds with a few hundred processes).</summary>
    private static Dictionary<int, PsRow> Ps()
    {
        lock (PsLock)
        {
            if (Environment.TickCount64 - _psAt < 2000) return _ps;
            var map = new Dictionary<int, PsRow>();
            var args = new Dictionary<int, string>();
            foreach (var line in (Sh.Run("ps", "-axww", "-o", "pid=,args=") ?? "").Split('\n'))
            {
                var t = line.Trim(); var i = t.IndexOf(' ');
                if (i > 0 && int.TryParse(t[..i], out var pid)) args[pid] = t[(i + 1)..].Trim();
            }
            // rss is KiB; .NET WorkingSet64 is often 0 for kernel_task / WindowServer / launchd.
            foreach (var line in (Sh.Run("ps", "-axww", "-o", "pid=,uid=,rss=,comm=") ?? "").Split('\n'))
            {
                if (ParsePsCommLine(line) is not { } row) continue;
                map[row.Pid] = new PsRow(row.Uid, row.Path, row.Comm, args.GetValueOrDefault(row.Pid, ""), row.RssKb);
            }
            _ps = map;
            _psAt = Environment.TickCount64;
            return map;
        }
    }

    /// <summary>
    /// Parses one <c>ps -o pid=,uid=,rss=,comm=</c> line. Parenthesized <c>comm</c> values such as
    /// <c>(WindowServer)</c> become the bare name for grouping/Protected checks; only values that look like
    /// filesystem paths are kept as <see cref="PsRow.Path"/> for icons and titles.
    /// </summary>
    internal static (int Pid, uint Uid, long RssKb, string Path, string Comm)? ParsePsCommLine(string line)
    {
        var f = line.Trim().Split(' ', 4, StringSplitOptions.RemoveEmptyEntries);
        if (f.Length != 4 || !int.TryParse(f[0], out var pid) || !uint.TryParse(f[1], out var uid)
            || !long.TryParse(f[2], out var rssKb))
            return null;
        var (path, comm) = SplitPsComm(f[3]);
        return (pid, uid, Math.Max(0, rssKb), path, comm);
    }

    /// <summary>
    /// Splits a raw <c>ps</c> <c>comm</c> field into an executable path (when present) and a canonical process name.
    /// BSD <c>ps</c> may report a discarded image name as <c>(WindowServer)</c>; that is a name, not a path.
    /// </summary>
    internal static (string Path, string Comm) SplitPsComm(string raw)
    {
        raw = raw.Trim();
        if (raw.Length == 0) return ("", "");
        if (raw.Contains('/'))
            return (raw, Path.GetFileName(raw));
        // Entire field wrapped in parentheses: bare command name, not a filesystem path.
        if (raw.Length >= 3 && raw[0] == '(' && raw[^1] == ')')
            raw = raw[1..^1].Trim();
        return ("", raw);
    }

    /// <summary>macOS RSS from <c>ps</c> in bytes; 0 when unknown. Used when <c>Process.WorkingSet64</c> is unreadable.</summary>
    public static long RssBytes(int pid) =>
        OperatingSystem.IsMacOS() && Ps().TryGetValue(pid, out var row) ? row.RssKb * 1024 : 0;

    /// <summary>macOS <c>ps</c> command name for a PID (e.g. kernel_task for PID 0, where <c>Process.ProcessName</c> is empty).</summary>
    public static string? Comm(int pid) =>
        OperatingSystem.IsMacOS() && Ps().TryGetValue(pid, out var row) && row.Comm.Length > 0 ? row.Comm : null;

    private static long _wiredBytes;
    private static long _wiredAt = -10_000;
    private static readonly object WiredLock = new();

    /// <summary>
    /// Wired memory from <c>vm_stat</c> (bytes), cached for two seconds like <see cref="Ps"/>. <c>ps</c> and
    /// <c>Process.WorkingSet64</c> omit PID 0; Activity Monitor's kernel_task figure is largely this wired total.
    /// </summary>
    public static long KernelWiredBytes()
    {
        if (!OperatingSystem.IsMacOS()) return 0;
        lock (WiredLock)
        {
            if (Environment.TickCount64 - _wiredAt < 2000) return _wiredBytes;
            long bytes = 0;
            try
            {
                var text = Sh.Run("vm_stat") ?? "";
                var pageSize = 4096L;
                foreach (var line in text.Split('\n'))
                {
                    // "Mach Virtual Memory Statistics: (page size of 16384 bytes)"
                    const string pagePrefix = "page size of ";
                    var p = line.IndexOf(pagePrefix, StringComparison.Ordinal);
                    if (p >= 0)
                    {
                        var n = line[(p + pagePrefix.Length)..];
                        var end = n.IndexOf(' ');
                        if (end > 0 && long.TryParse(n.AsSpan(0, end), out var ps) && ps > 0) pageSize = ps;
                    }
                    const string wiredPrefix = "Pages wired down:";
                    if (!line.StartsWith(wiredPrefix, StringComparison.Ordinal)) continue;
                    var digits = line[wiredPrefix.Length..].Trim().TrimEnd('.');
                    if (long.TryParse(digits, out var pages) && pages > 0) { bytes = pages * pageSize; break; }
                }
            }
            catch { }
            _wiredBytes = bytes;
            _wiredAt = Environment.TickCount64;
            return _wiredBytes;
        }
    }

    /// <summary>True if the process belongs to the user running the agent (only those may be ended).</summary>
    public static bool IsOwn(int pid)
    {
        if (OperatingSystem.IsLinux())
        {
            var status = Sh.ReadFile($"/proc/{pid}/status");
            var uidLine = status?.Split('\n').FirstOrDefault(l => l.StartsWith("Uid:"));
            return uidLine is not null && uint.TryParse(uidLine.Split('\t', ' ', StringSplitOptions.RemoveEmptyEntries)[1], out var uid) && uid == Sh.Uid;
        }
        return Ps().TryGetValue(pid, out var row) && row.Uid == Sh.Uid;
    }

    /// <summary>The parent's PID: /proc/&lt;pid&gt;/stat on Linux (the field after the command name), ps on macOS.</summary>
    public static int? ParentPid(int pid)
    {
        if (OperatingSystem.IsLinux())
        {
            var stat = Sh.ReadFile($"/proc/{pid}/stat");
            var close = stat?.LastIndexOf(')') ?? -1; // the command name may contain spaces and parentheses
            var f = close < 0 ? [] : stat![(close + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return f.Length > 1 && int.TryParse(f[1], out var pp) ? pp : null;
        }
        lock (PsLock)
        {
            if (Environment.TickCount64 - _ppidAt >= 2000) // one ps call for the whole tree walk
            {
                var map = new Dictionary<int, int>();
                foreach (var line in (Sh.Run("ps", "-axo", "pid=,ppid=") ?? "").Split('\n'))
                {
                    var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    if (f.Length == 2 && int.TryParse(f[0], out var p) && int.TryParse(f[1], out var pp)) map[p] = pp;
                }
                _ppid = map;
                _ppidAt = Environment.TickCount64;
            }
            return _ppid.TryGetValue(pid, out var parent) ? parent : null;
        }
    }

    private static Dictionary<int, int> _ppid = [];
    private static long _ppidAt = -10_000;

    public static string? ImagePath(Process p)
    {
        if (OperatingSystem.IsLinux())
        {
            try { return new FileInfo($"/proc/{p.Id}/exe").LinkTarget; } catch { return null; }
        }
        return Ps().TryGetValue(p.Id, out var row) && row.Path.Length > 0 ? row.Path : null;
    }

    public static string? Args(int pid)
    {
        string? cmd = OperatingSystem.IsLinux()
            ? Sh.ReadFile($"/proc/{pid}/cmdline")?.Replace('\0', ' ').Trim()
            : Ps().GetValueOrDefault(pid)?.Args;
        if (string.IsNullOrWhiteSpace(cmd)) return null;
        var i = cmd.IndexOf(' ');
        var rest = i > 0 ? cmd[(i + 1)..].Trim() : "";
        return rest.Length == 0 ? null : rest.Length > 140 ? rest[..137] + "…" : rest;
    }

    /// <summary>"Visual Studio Code" for /Applications/Visual Studio Code.app/…, otherwise the process name.</summary>
    public static string Title(string name, string? path)
    {
        if (path is not null && path.Contains(".app/"))
        {
            var app = path[..path.IndexOf(".app/")];
            return Path.GetFileName(app);
        }
        if (OperatingSystem.IsLinux() && DesktopName(name) is { } n) return n;
        return name;
    }

    private static readonly Lazy<Dictionary<string, (string Name, string? Icon)>> Desktop = new(ReadDesktopFiles);

    private static string? DesktopName(string exe) => Desktop.Value.TryGetValue(exe, out var d) ? d.Name : null;

    /// <summary>Linux: maps executables to the Name and Icon of their .desktop launcher.</summary>
    private static Dictionary<string, (string, string?)> ReadDesktopFiles()
    {
        var map = new Dictionary<string, (string, string?)>(StringComparer.Ordinal);
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var dir in new[] { "/usr/share/applications", "/usr/local/share/applications", "/var/lib/snapd/desktop/applications",
                     "/var/lib/flatpak/exports/share/applications", Path.Combine(home, ".local/share/applications") })
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*.desktop"))
            {
                try
                {
                    string? name = null, exec = null, icon = null;
                    foreach (var line in File.ReadLines(file))
                    {
                        if (line.StartsWith('[') && line != "[Desktop Entry]" && name is not null) break;
                        if (name is null && line.StartsWith("Name=")) name = line[5..];
                        else if (exec is null && line.StartsWith("Exec=")) exec = line[5..];
                        else if (icon is null && line.StartsWith("Icon=")) icon = line[5..];
                    }
                    if (name is null || exec is null) continue;
                    var bin = Path.GetFileName(exec.Trim('"').Split(' ')[0].Trim('"'));
                    if (bin.Length > 0 && bin.Length <= 15) map.TryAdd(bin.Length > 15 ? bin[..15] : bin, (name, icon));
                    map.TryAdd(bin, (name, icon));
                }
                catch { }
            }
        }
        return map;
    }

    /// <summary>Where icon themes live (the icon theme spec's order): the user's, $XDG_DATA_DIRS, then the Flatpak exports.</summary>
    internal static IReadOnlyList<string> IconBases()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } dh ? dh : Path.Combine(home, ".local", "share");
        var dataDirs = Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } dd ? dd.Split(':') : ["/usr/local/share", "/usr/share"];
        return [.. new[] { Path.Combine(home, ".icons"), Path.Combine(dataHome, "icons"), Path.Combine(dataHome, "flatpak", "exports", "share", "icons") }
            .Concat(dataDirs.Where(d => d.Length > 0).Select(d => Path.Combine(d, "icons")))
            .Concat(["/usr/share/icons", "/var/lib/flatpak/exports/share/icons"])
            .Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The themes looked in: KDE's chosen theme (kdeglobals), then the common desktop themes and hicolor, which
    /// every app installs into.</summary>
    internal static IReadOnlyList<string> IconThemes()
    {
        var themes = new List<string>();
        try
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } ch ? ch : Path.Combine(home, ".config");
            var kdeglobals = Path.Combine(config, "kdeglobals");
            if (File.Exists(kdeglobals))
            {
                var inIcons = false;
                foreach (var line in File.ReadLines(kdeglobals))
                {
                    if (line.StartsWith('[')) inIcons = line.Trim() == "[Icons]";
                    else if (inIcons && line.StartsWith("Theme=") && line[6..].Trim() is { Length: > 0 } t && !t.Contains('/')) themes.Add(t);
                }
            }
        }
        catch { }
        themes.AddRange(["breeze", "Yaru", "Adwaita", "hicolor"]);
        return [.. themes.Distinct(StringComparer.Ordinal)];
    }

    private static readonly string[] PngSizes = ["64x64", "48x48", "128x128", "96x96", "256x256", "512x512", "32x32"];
    private static readonly string[] SvgFolders = ["scalable/apps", "apps/48", "apps/64", "apps/scalable", "64x64/apps", "48x48/apps"];

    /// <summary>
    /// The file of an icon name, theme by theme (the one in use first, hicolor last): in each a PNG (64 px preferred),
    /// then a scalable SVG (hicolor's <c>scalable/apps</c>, Breeze's <c>apps/48</c>); then /usr/share/pixmaps. Most KDE and GNOME apps ship only SVG, so
    /// without it Konsole, Dolphin or System Settings had no icon. An absolute path is used as it is.
    /// </summary>
    internal static string? FindIcon(string icon, IReadOnlyList<string> bases, IReadOnlyList<string> themes) =>
        FindIcons(icon, bases, themes).FirstOrDefault();

    /// <summary>Every file that could be the icon, best first (<see cref="FindIcon"/>'s order), so an SVG that can't be
    /// drawn (no converter) falls through to the next one, such as a PNG in /usr/share/pixmaps.</summary>
    internal static IEnumerable<string> FindIcons(string icon, IReadOnlyList<string> bases, IReadOnlyList<string> themes)
    {
        if (string.IsNullOrWhiteSpace(icon)) yield break;
        if (icon.StartsWith('/'))
        {
            if ((icon.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || icon.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                && File.Exists(icon)) yield return icon;
            yield break;
        }
        if (icon.Contains('/') || icon.Contains('\\') || icon.Contains("..")) yield break;
        // "name.png" in Icon= is tolerated by most desktops
        if (icon.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || icon.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) icon = icon[..^4];
        // theme by theme, as the icon theme spec does: the theme in use wins over a PNG in another (Breeze's own
        // utilities-terminal.svg over another theme's 48 px PNG); within a theme a PNG, 64 px first, then an SVG
        foreach (var theme in themes)
        {
            var dirs = bases.Select(root => Path.Combine(root, theme)).Where(Directory.Exists).ToList();
            foreach (var dir in dirs)
                foreach (var size in PngSizes)
                    if (Path.Combine(dir, size, "apps", icon + ".png") is var png && File.Exists(png)) yield return png;
            foreach (var dir in dirs)
                foreach (var rel in SvgFolders)
                    if (Path.Combine(dir, rel, icon + ".svg") is var svg && File.Exists(svg)) yield return svg;
        }
        foreach (var ext in new[] { ".png", ".svg" })
            if (Path.Combine("/usr/share/pixmaps", icon + ext) is var px && File.Exists(px)) yield return px;
    }

    /// <summary>Rasterized SVG icons by file, failures included, so a missing converter is not started again per request.</summary>
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (byte[]? Png, long At)> SvgIcons = new(StringComparer.Ordinal);

    /// <summary>How long a failed conversion (no converter, a timeout) is remembered before it is tried again.</summary>
    internal const long SvgRetryMs = 60_000;

    /// <summary>A candidate's PNG (an SVG drawn), or null when it can't be read or drawn: the caller goes on to the next.</summary>
    internal static byte[]? ReadIconFile(string file, Func<string, byte[]?>? rasterize = null, Func<long>? now = null)
    {
        try
        {
            if (!file.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return File.ReadAllBytes(file);
            rasterize ??= f => RasterizeSvg(f, Sh.Which);
            var t = (now ?? (() => Environment.TickCount64))();
            if (SvgIcons.TryGetValue(file, out var hit) && (hit.Png is not null || t - hit.At < SvgRetryMs)) return hit.Png;
            var png = rasterize(file);
            if (SvgIcons.Count < 512 || SvgIcons.ContainsKey(file)) SvgIcons[file] = (png, t);
            return png;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; } // unreadable: try the next
    }

    /// <summary>A 64 px PNG of an SVG icon, through rsvg-convert (librsvg2-bin) or ImageMagick when either is installed;
    /// null without them (the phone then shows its own tile, as before).</summary>
    internal static byte[]? RasterizeSvg(string svg, Func<string, string?> which)
    {
        var output = Path.Combine(Path.GetTempPath(), "phonebox-icon-" + Guid.NewGuid().ToString("N") + ".png");
        try
        {
            // the file can never be read as an option: "--" ends rsvg-convert's options, and ImageMagick gets an absolute
            // path behind an explicit "svg:" format (ArgumentList already keeps it from any shell)
            svg = Path.GetFullPath(svg);
            string[]? args = which("rsvg-convert") is { } rsvg ? [rsvg, "--keep-aspect-ratio", "-w", "64", "-h", "64", "-o", output, "--", svg]
                : which("magick") is { } magick ? [magick, "-background", "none", "-density", "384", "svg:" + svg, "-resize", "64x64", "PNG32:" + output]
                : which("convert") is { } convert ? [convert, "-background", "none", "-density", "384", "svg:" + svg, "-resize", "64x64", "PNG32:" + output]
                : null;
            if (args is null) return null;
            Sh.RunWithTimeout(5000, args[0], args[1..]);
            return File.Exists(output) && new FileInfo(output).Length > 0 ? File.ReadAllBytes(output) : null;
        }
        catch { return null; }
        finally { try { File.Delete(output); } catch { } }
    }

    /// <summary>A PNG icon for the process, if one can be found (Linux icon themes, macOS app bundles).</summary>
    public static byte[]? Icon(string name, string? path)
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                var icon = Desktop.Value.TryGetValue(name, out var d) ? d.Icon : null;
                foreach (var file in FindIcons(icon ?? name, IconBases(), IconThemes()))
                    if (ReadIconFile(file) is { } png) return png;
                return null;
            }
            if (OperatingSystem.IsMacOS() && path is not null && path.Contains(".app/"))
            {
                var app = path[..(path.IndexOf(".app/") + 4)];
                var res = Path.Combine(app, "Contents", "Resources");
                var icns = Directory.Exists(res) ? Directory.EnumerateFiles(res, "*.icns").OrderBy(f => f.Length).FirstOrDefault() : null;
                if (icns is null) return null;
                var png = Path.Combine(Path.GetTempPath(), $"phonebox-icon-{name.GetHashCode():x}.png");
                Sh.Run("sips", "-s", "format", "png", "--resampleWidth", "64", icns, "--out", png);
                return File.Exists(png) ? File.ReadAllBytes(png) : null;
            }
        }
        catch { }
        return null;
    }
}
