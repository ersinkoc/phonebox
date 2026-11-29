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

    private static readonly Lazy<Dictionary<string, (string Name, string? Icon)>> Desktop = new(() => ReadDesktopFiles(DesktopDirs()));

    private static string? DesktopName(string exe) => Desktop.Value.TryGetValue(exe, out var d) ? d.Name : null;

    /// <summary>Where launchers live, the user's first (XDG: a launcher in ~/.local/share/applications overrides the
    /// system's of the same program): $XDG_DATA_HOME, the user's Flatpak exports, $XDG_DATA_DIRS (default /usr/local/share
    /// and /usr/share), then Snap's and the system Flatpak's exports.</summary>
    internal static IEnumerable<string> DesktopDirs()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var dataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } dh ? dh : Path.Combine(home, ".local", "share");
        var dataDirs = Environment.GetEnvironmentVariable("XDG_DATA_DIRS") is { Length: > 0 } dd ? dd.Split(':') : ["/usr/local/share", "/usr/share"];
        return new[] { dataHome, Path.Combine(dataHome, "flatpak", "exports", "share") }
            .Concat(dataDirs.Where(d => d.Length > 0))
            .Concat(["/usr/local/share", "/usr/share", "/var/lib/snapd/desktop", "/var/lib/flatpak/exports/share"])
            .Select(d => Path.Combine(d, "applications"))
            .Distinct(StringComparer.Ordinal);
    }

    /// <summary>
    /// Linux: maps executables to the Name and Icon of their .desktop launcher. A launcher named after its program wins
    /// (systemsettings.desktop, org.kde.konsole.desktop) over others that start the same program with arguments: KDE's
    /// kcm_about-distro.desktop (<c>Exec=systemsettings kcm_about-distro</c>), or the launcher Steam writes into
    /// ~/.local/share/applications for each game (<c>Exec=steam steam://rungameid/…</c>). Among equals the folders'
    /// order decides (the user's first), then the file names'.
    /// </summary>
    internal static Dictionary<string, (string Name, string? Icon)> ReadDesktopFiles(IEnumerable<string> dirs)
    {
        var found = new List<(string Bin, string Name, string? Icon, bool Own)>();
        foreach (var dir in dirs)
        {
            if (!Directory.Exists(dir)) continue;
            List<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.desktop").Order(StringComparer.Ordinal).ToList(); }
            catch { continue; }
            foreach (var file in files)
            {
                try
                {
                    string? name = null, exec = null, icon = null;
                    var hidden = false;
                    var inEntry = false;
                    foreach (var line in File.ReadLines(file))
                    {
                        if (line.StartsWith('[')) { if (inEntry) break; inEntry = line.Trim() == "[Desktop Entry]"; continue; }
                        if (!inEntry) continue;
                        if (name is null && line.StartsWith("Name=")) name = line[5..].Trim();
                        else if (exec is null && line.StartsWith("Exec=")) exec = line[5..];
                        else if (icon is null && line.StartsWith("Icon=")) icon = line[5..].Trim();
                        else if (line.Trim() == "Hidden=true") hidden = true; // a launcher the user deleted
                    }
                    if (hidden || string.IsNullOrEmpty(name) || exec is null || LauncherProgram(exec) is not { } bin) continue;
                    var id = Path.GetFileNameWithoutExtension(file);
                    var own = string.Equals(id, bin, StringComparison.OrdinalIgnoreCase)
                        || id.EndsWith("." + bin, StringComparison.OrdinalIgnoreCase);
                    found.Add((bin, name, icon, own));
                }
                catch { }
            }
        }
        var map = new Dictionary<string, (string, string?)>(StringComparer.Ordinal);
        foreach (var (bin, name, icon, _) in found.OrderBy(f => f.Own ? 0 : 1)) // stable: folder, then file order
        {
            map.TryAdd(bin, (name, icon));
            // the kernel keeps 15 characters of a process name (/proc/PID/comm)
            if (bin.Length > 15) map.TryAdd(bin[..15], (name, icon));
        }
        return map;
    }

    /// <summary>Wrappers a launcher starts its program through: their own process is not the app.</summary>
    private static readonly HashSet<string> Wrappers = new(StringComparer.Ordinal)
    {
        "sh", "bash", "dash", "zsh", "env", "flatpak", "pkexec", "sudo", "gksu", "kdesu", "xdg-open", "gtk-launch",
        "kioclient", "kioclient5", "kioclient6", "gio", "dbus-send", "gdbus", "qdbus", "qdbus6", "systemd-run", "nice",
        "ionice", "taskset", "prime-run", "gamemoderun", "mangohud", "wine", "wine64", "java", "python", "python3", "perl",
    };

    /// <summary>
    /// The program a launcher's Exec line starts, as its process is named: the first word without its folder, past
    /// <c>env VAR=value</c> (Snap's launchers) and <c>pkexec</c>/<c>sudo</c>; for <c>flatpak run</c> its
    /// <c>--command=</c>. Null for a shell, an interpreter or another wrapper whose process is not the app (a <c>sh</c> or
    /// <c>flatpak</c> process would otherwise take the name of whichever launcher came first).
    /// </summary>
    internal static string? LauncherProgram(string exec)
    {
        var words = ExecWords(exec);
        var i = 0;
        while (i < words.Count)
        {
            var bin = Path.GetFileName(words[i]);
            if (bin == "env")
            {
                i++;
                while (i < words.Count && (words[i].Contains('=') || words[i].StartsWith('-')))
                    i += words[i] is "-u" or "--unset" or "-C" or "--chdir" ? 2 : 1;
                continue;
            }
            if (bin is "pkexec" or "sudo")
            {
                i++;
                while (i < words.Count && words[i].StartsWith('-')) i++;
                continue;
            }
            if (bin == "flatpak")
                return words.Skip(i + 1).FirstOrDefault(w => w.StartsWith("--command=")) is { } command
                    && Path.GetFileName(command["--command=".Length..]) is { Length: > 0 } inside && !Wrappers.Contains(inside) ? inside : null;
            return bin.Length > 0 && !Wrappers.Contains(bin) ? bin : null;
        }
        return null;
    }

    /// <summary>An Exec line's words: double quotes group, a backslash escapes inside them, field codes (%u…) are dropped.</summary>
    private static List<string> ExecWords(string exec)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        bool quoted = false, any = false;
        for (var i = 0; i < exec.Length; i++)
        {
            var c = exec[i];
            if (quoted && c == '\\' && i + 1 < exec.Length) { word.Append(exec[++i]); continue; }
            if (c == '"') { quoted = !quoted; any = true; continue; }
            if (!quoted && char.IsWhiteSpace(c))
            {
                if (any || word.Length > 0) words.Add(word.ToString());
                word.Clear(); any = false;
                continue;
            }
            word.Append(c);
        }
        if (any || word.Length > 0) words.Add(word.ToString());
        words.RemoveAll(w => w.Length == 2 && w[0] == '%');
        return words;
    }

    /// <summary>A PNG icon for the process, if one can be found (Linux icon themes, macOS app bundles).</summary>
    public static byte[]? Icon(string name, string? path)
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                var icon = Desktop.Value.TryGetValue(name, out var d) ? d.Icon : null;
                icon ??= name;
                if (icon.StartsWith('/') && icon.EndsWith(".png") && File.Exists(icon)) return File.ReadAllBytes(icon);
                foreach (var size in new[] { "64x64", "48x48", "128x128", "256x256", "32x32" })
                    foreach (var root in new[] { "/usr/share/icons/hicolor", "/usr/share/icons/Adwaita" })
                    {
                        var f = Path.Combine(root, size, "apps", icon + ".png");
                        if (File.Exists(f)) return File.ReadAllBytes(f);
                    }
                var px = Path.Combine("/usr/share/pixmaps", icon + ".png");
                return File.Exists(px) ? File.ReadAllBytes(px) : null;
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
