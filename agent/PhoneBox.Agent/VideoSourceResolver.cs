using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
#if WINDOWS
using Microsoft.Win32;
#endif

namespace PhoneBox.Agent;

/// <summary>
/// Resolves the underlying file path ("file") or web URL ("url") for an active video playback session
/// asynchronously so media polling is never blocked.
/// </summary>
public sealed partial class VideoSourceResolver
{
    public sealed record VideoSource(string Path, string Kind);

    private sealed class ProbeState
    {
        public bool InFlight { get; set; }
        public long LastAttemptTick { get; set; }
        public int Attempts { get; set; }
    }

    private const int MaxCacheEntries = 64;
    private const int MaxAttempts = 10;
    private const long RetryDelayMs = 3_000;

    private readonly ILogger<VideoSourceResolver>? _log;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (VideoSource Source, long LastUsedTick)> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ProbeState> _probes = new(StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv", ".mp4", ".avi", ".mov", ".webm", ".m4v", ".ts", ".wmv", ".flv", ".mpg", ".mpeg", ".ogv", ".m2ts", ".3gp",
    };

    private static readonly HashSet<string> TitleStopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "with", "from", "you", "your", "this", "that", "watch", "online",
        "free", "full", "video", "official", "movie", "episode", "season", "part", "hd", "4k", "1080p", "720p",
    };

    public VideoSourceResolver(ILogger<VideoSourceResolver>? log = null) => _log = log;

    public VideoSource? Resolve(MediaSnapshot? snap, Action<string, VideoSource>? onResolved = null)
    {
        if (snap is null || snap.MediaKind != "video" || string.IsNullOrWhiteSpace(snap.Title))
            return null;

        var sessionId = VideoProgressStore.SessionIdOf(snap);
        var nowTick = Environment.TickCount64;

        lock (_gate)
        {
            if (_cache.TryGetValue(sessionId, out var cached))
            {
                _cache[sessionId] = (cached.Source, nowTick);
                return cached.Source;
            }
        }

        // Fast synchronous check when the player puts the full local file path directly in Title.
        if (LooksLikeLocalPath(snap.Title) && HasVideoExtension(snap.Title) && File.Exists(snap.Title.Trim('"')))
        {
            var direct = new VideoSource(snap.Title.Trim('"'), "file");
            Cache(sessionId, direct);
            return direct;
        }

        bool shouldProbe = false;
        lock (_gate)
        {
            if (!_probes.TryGetValue(sessionId, out var state))
            {
                state = new ProbeState();
                _probes[sessionId] = state;
            }
            if (!state.InFlight && state.Attempts < MaxAttempts && (state.LastAttemptTick == 0 || nowTick - state.LastAttemptTick >= RetryDelayMs))
            {
                state.InFlight = true;
                state.LastAttemptTick = nowTick;
                state.Attempts++;
                shouldProbe = true;
            }
        }

        if (!shouldProbe) return null;

        var snapCopy = snap;
        _ = Task.Run(() =>
        {
            VideoSource? found = null;
            try
            {
                found = ProbePlatform(snapCopy);
            }
            catch (Exception ex)
            {
                _log?.LogDebug("video source probe failed for {App}: {Msg}", snapCopy.App, ex.Message);
            }
            finally
            {
                lock (_gate)
                {
                    if (_probes.TryGetValue(sessionId, out var state))
                        state.InFlight = false;
                }
            }

            if (found is not null)
            {
                Cache(sessionId, found);
                try { onResolved?.Invoke(sessionId, found); } catch { }
                StateSignal.Poke();
            }
        });

        return null;
    }

    private void Cache(string sessionId, VideoSource source)
    {
        var now = Environment.TickCount64;
        lock (_gate)
        {
            _cache[sessionId] = (source, now);
            while (_cache.Count > MaxCacheEntries)
            {
                var oldest = _cache.MinBy(kv => kv.Value.LastUsedTick).Key;
                _cache.Remove(oldest);
            }
        }
    }

    internal static bool LooksLikeLocalPath(string s)
    {
        var t = s.Trim().Trim('"');
        if (t.Length < 4) return false;
        return (char.IsAsciiLetter(t[0]) && t[1] == ':' && (t[2] == '\\' || t[2] == '/'))
            || t.StartsWith(@"\\", StringComparison.Ordinal);
    }

    internal static bool HasVideoExtension(string path)
    {
        try { return VideoExtensions.Contains(Path.GetExtension(path.Trim().Trim('"'))); }
        catch { return false; }
    }

    /// <summary>
    /// Normalizes a raw browser address-bar string into a safe URL or local file path.
    /// Rejects internal browser schemes (chrome://, edge://, about:, devtools:, view-source:, javascript:).
    /// </summary>
    internal static string? NormalizeBrowserUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.Trim();

        if (s.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            if (Uri.TryCreate(s, UriKind.Absolute, out var fileUri) && fileUri.IsFile)
                return fileUri.LocalPath;
            return null;
        }

        if (s.StartsWith("chrome://", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("edge://", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("about:", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("devtools:", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("view-source:", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("brave://", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("vivaldi://", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("opera://", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("moz-extension://", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase))
            return null;

        if (!s.Contains("://", StringComparison.Ordinal))
        {
            // Ignore plain search text without a domain dot or localhost.
            if (s.Contains(' ') || (!s.Contains('.') && !s.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)))
                return null;
            s = "https://" + s;
        }

        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("http" or "https")) return null;
        if (string.IsNullOrWhiteSpace(uri.Host)) return null;
        return uri.AbsoluteUri;
    }

    internal static bool IsKnownVideoWatchUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        var host = uri.Host.ToLowerInvariant();
        var path = uri.AbsolutePath.ToLowerInvariant();
        return (host.Contains("youtube.com") && (path.StartsWith("/watch") || path.StartsWith("/shorts/") || path.StartsWith("/live/")))
            || host == "youtu.be"
            || (host.Contains("twitch.tv") && path.StartsWith("/videos/"))
            || host.Contains("vimeo.com")
            || (host.Contains("dailymotion.com") && path.StartsWith("/video/"))
            || (host.Contains("bilibili.com") && path.StartsWith("/video/"))
            || (host.Contains("netflix.com") && path.StartsWith("/watch/"))
            || host.Contains("disneyplus.com")
            || host.Contains("primevideo.com")
            || host.Contains("crunchyroll.com");
    }

    private static string NormalizeForMatch(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var t = s.Trim();
        // Strip common video extensions.
        t = ExtStripRx().Replace(t, "");
        // Strip common browser & player window suffixes.
        t = WindowSuffixRx().Replace(t, "");
        t = t.Replace('_', ' ').Replace('.', ' ').Replace('-', ' ');
        t = NonWordRx().Replace(t, " ");
        return SpaceRx().Replace(t, " ").Trim().ToLowerInvariant();
    }

    internal static bool TitlesMatch(string windowOrFileTitle, string mediaTitle)
    {
        var a = NormalizeForMatch(windowOrFileTitle);
        var b = NormalizeForMatch(mediaTitle);
        if (a.Length < 2 || b.Length < 2) return false;
        if (a.Contains(b, StringComparison.Ordinal) || b.Contains(a, StringComparison.Ordinal))
            return true;

        var wordsA = a.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 2 && !TitleStopWords.Contains(w))
            .ToHashSet(StringComparer.Ordinal);
        var wordsB = b.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 2 && !TitleStopWords.Contains(w))
            .ToHashSet(StringComparer.Ordinal);

        if (wordsA.Count == 0 || wordsB.Count == 0)
        {
            wordsA = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
            wordsB = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);
        }

        var shared = wordsA.Count(wordsB.Contains);
        if (shared == 0) return false;
        var minCount = Math.Min(wordsA.Count, wordsB.Count);
        return (double)shared / minCount >= 0.5;
    }

    internal static string? ExtractVideoFileFromCommandLine(
        string commandLine,
        string mediaTitle,
        Func<string, bool>? fileExists = null)
    {
        if (string.IsNullOrWhiteSpace(commandLine)) return null;
        var exists = fileExists ?? File.Exists;
        var args = SplitCommandLine(commandLine);
        var candidates = new List<string>();

        // Skip arg 0 (executable itself).
        for (var i = 1; i < args.Count; i++)
        {
            var arg = args[i].Trim();
            if (arg.Length < 4 || arg.StartsWith('-')) continue;
            if (arg.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
            {
                if (Uri.TryCreate(arg, UriKind.Absolute, out var u) && u.IsFile)
                    arg = u.LocalPath;
            }
            if (!LooksLikeLocalPath(arg) || !HasVideoExtension(arg)) continue;
            if (!exists(arg)) continue;
            candidates.Add(arg);
        }

        if (candidates.Count == 0) return null;

        foreach (var c in candidates)
        {
            var fileName = Path.GetFileNameWithoutExtension(c);
            if (!string.IsNullOrWhiteSpace(mediaTitle) && TitlesMatch(fileName, mediaTitle))
                return c;
        }

        return candidates.Count == 1 ? candidates[0] : null;
    }

    private static List<string> SplitCommandLine(string cmdLine)
    {
        var args = new List<string>();
        var sb = new StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < cmdLine.Length; i++)
        {
            var ch = cmdLine[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (sb.Length > 0)
                {
                    args.Add(sb.ToString());
                    sb.Clear();
                }
            }
            else
            {
                sb.Append(ch);
            }
        }
        if (sb.Length > 0) args.Add(sb.ToString());
        return args;
    }

    private static VideoSource? ProbePlatform(MediaSnapshot snap)
    {
#if WINDOWS
        return ProbeWindows(snap);
#else
        return null;
#endif
    }

#if WINDOWS
    private static readonly Dictionary<string, (string[] Procs, int Property, string BarName, bool Wake)> BrowserFamilies =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Chrome"] = (["chrome"], 30012, "OmniboxViewViews", false),
            ["YouTube"] = (["chrome", "msedge", "brave", "firefox", "zen", "vivaldi", "opera"], 30012, "OmniboxViewViews", false),
            ["Edge"] = (["msedge"], 30012, "OmniboxViewViews", false),
            ["Brave"] = (["brave"], 30012, "BraveOmniboxViewViews", false),
            ["Firefox"] = (["firefox", "librewolf", "waterfox"], 30011, "urlbar-input", true),
            ["Zen"] = (["zen"], 30011, "urlbar-input", true),
            ["Vivaldi"] = (["vivaldi"], 30011, "urlFieldInput", true),
            ["Opera"] = (["opera"], 30012, "OmniboxViewViews", false),
        };

    private static readonly Dictionary<string, string[]> LocalPlayerProcs =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["VLC"] = ["vlc"],
            ["mpv"] = ["mpv"],
            ["MPC-HC"] = ["mpc-hc64", "mpc-hc"],
            ["MPC-BE"] = ["mpc-be64", "mpc-be"],
            ["PotPlayer"] = ["PotPlayerMini64", "PotPlayerMini", "PotPlayer64"],
            ["KMPlayer"] = ["KMPlayer", "KMPlayer64"],
            ["GOM"] = ["GOM", "GOM64"],
            ["Media Player"] = ["Microsoft.Media.Player"],
            ["Movies & TV"] = ["Video.UI"],
        };

    private static bool IsBrowserApp(MediaSnapshot snap)
    {
        if (BrowserFamilies.ContainsKey(snap.App)) return true;
        var id = (snap.SourceId ?? "").ToLowerInvariant();
        return id.Contains("chrome") || id.Contains("msedge") || id.Contains("firefox")
            || id.Contains("brave") || id.Contains("zen") || id.Contains("vivaldi") || id.Contains("opera");
    }

    private static VideoSource? ProbeWindows(MediaSnapshot snap)
    {
        if (IsBrowserApp(snap))
            return ProbeBrowserWindows(snap);

        return ProbeLocalPlayerWindows(snap);
    }

    private static (int Property, string BarName, bool Wake) BarInfoForProcess(string procName)
    {
        var p = procName.ToLowerInvariant();
        if (p is "brave") return (30012, "BraveOmniboxViewViews", false);
        if (p is "firefox" or "librewolf" or "waterfox" or "zen") return (30011, "urlbar-input", true);
        if (p is "vivaldi") return (30011, "urlFieldInput", true);
        return (30012, "OmniboxViewViews", false);
    }

    private static VideoSource? ProbeBrowserWindows(MediaSnapshot snap)
    {
        string[] targetProcs;
        if (BrowserFamilies.TryGetValue(snap.App, out var fam))
        {
            targetProcs = fam.Procs;
        }
        else
        {
            targetProcs = ["chrome", "msedge", "brave", "firefox", "zen", "vivaldi", "opera"];
        }

        var procSet = new HashSet<string>(targetProcs, StringComparer.OrdinalIgnoreCase);
        var windows = new List<(nint Hwnd, string ProcName, string Title)>();

        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            var title = GetWindowTextString(hwnd);
            if (string.IsNullOrWhiteSpace(title)) return true;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0) return true;
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                if (!procSet.Contains(proc.ProcessName)) return true;
                windows.Add((hwnd, proc.ProcessName, title));
            }
            catch { }
            return true;
        }, 0);

        if (windows.Count == 0) return null;

        // First pass: windows whose title matches the playing video title.
        var matching = windows.Where(w => TitlesMatch(w.Title, snap.Title)).ToList();
        var fallback = windows.Where(w => !matching.Contains(w) && string.IsNullOrWhiteSpace(w.Title)).ToList();

        foreach (var w in matching)
        {
            var url = ReadAddressBarUrl(w.Hwnd, BarInfoForProcess(w.ProcName));
            if (url is null) continue;
            if (LooksLikeLocalPath(url)) return new VideoSource(url, "file");
            return new VideoSource(url, "url");
        }

        foreach (var w in fallback)
        {
            var url = ReadAddressBarUrl(w.Hwnd, BarInfoForProcess(w.ProcName));
            if (url is null || !IsKnownVideoWatchUrl(url)) continue;
            return new VideoSource(url, "url");
        }

        return null;
    }

    private static string? ReadAddressBarUrl(nint hwnd, (int Property, string BarName, bool Wake) bar)
    {
        try
        {
            const int Descendants = 4;
            const int ControlTypeProp = 30003;
            const int ValueProp = 30045;
            const int EditControlType = 50004;
            var automation = (IUIAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("e22ad333-b25f-460c-83d0-0581107395c9"))!)!;
            var root = automation.ElementFromHandle(hwnd);
            if (root is null) return null;

            var found = root.FindFirst(Descendants, automation.CreatePropertyCondition(bar.Property, bar.BarName));
            if (found is null && bar.Property == 30012)
            {
                if (!string.Equals(bar.BarName, "OmniboxViewViews", StringComparison.OrdinalIgnoreCase))
                    found = root.FindFirst(Descendants, automation.CreatePropertyCondition(30012, "OmniboxViewViews"));
                if (found is null && !string.Equals(bar.BarName, "BraveOmniboxViewViews", StringComparison.OrdinalIgnoreCase))
                    found = root.FindFirst(Descendants, automation.CreatePropertyCondition(30012, "BraveOmniboxViewViews"));
            }

            if (found is not null)
            {
                var raw = found.GetCurrentPropertyValue(ValueProp) as string;
                var normalized = NormalizeBrowserUrl(raw);
                if (normalized is not null) return normalized;
            }

            // Fallback: inspect Edit controls (handles Chromium forks and custom omnibox class names).
            var editEl = root.FindFirst(Descendants, automation.CreatePropertyCondition(ControlTypeProp, EditControlType));
            if (editEl is not null)
            {
                var rawEdit = editEl.GetCurrentPropertyValue(ValueProp) as string;
                var normalizedEdit = NormalizeBrowserUrl(rawEdit);
                if (normalizedEdit is not null) return normalizedEdit;
            }

            if (found is null && bar.Wake)
            {
                SendMessageTimeout(hwnd, 0x003D, 0, -4, 2, 400, out _);
                SendMessageTimeout(hwnd, 0x003D, 0, 1, 2, 400, out _);
            }
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static VideoSource? ProbeLocalPlayerWindows(MediaSnapshot snap)
    {
        // 1. Process command line (works for VLC, mpv, MPC-HC/BE, PotPlayer launched with a file argument).
        var procNames = LocalPlayerProcs.TryGetValue(snap.App, out var list) ? list : [];
        foreach (var name in procNames)
        {
            try
            {
                foreach (var proc in Process.GetProcessesByName(name))
                {
                    using (proc)
                    {
                        var cmd = TryReadProcessCommandLine(proc.Id);
                        if (string.IsNullOrWhiteSpace(cmd)) continue;
                        var hit = ExtractVideoFileFromCommandLine(cmd, snap.Title);
                        if (hit is not null) return new VideoSource(hit, "file");
                    }
                }
            }
            catch { }
        }

        // 2. Player-specific MRU lists.
        var mruHit = snap.App switch
        {
            "VLC" => ProbeVlcRecent(snap.Title),
            "MPC-HC" => ProbeRegistryRecent(@"Software\MPC-HC\MPC-HC\Recent File List", snap.Title),
            "MPC-BE" => ProbeRegistryRecent(@"Software\MPC-BE\Recent File List", snap.Title),
            "PotPlayer" => ProbeRegistryRecent(@"Software\DAUM\PotPlayer64\RememberFiles", snap.Title)
                ?? ProbeRegistryRecent(@"Software\DAUM\PotPlayerMini64\RememberFiles", snap.Title),
            _ => null,
        };
        if (mruHit is not null) return new VideoSource(mruHit, "file");

        // 3. Windows Recent (.lnk) files (covers Media Player, Movies & TV, and players opened from Explorer).
        var recentHit = ProbeWindowsRecentFolder(snap.Title);
        if (recentHit is not null) return new VideoSource(recentHit, "file");

        return null;
    }

    private static string? ProbeVlcRecent(string mediaTitle)
    {
        try
        {
            var ini = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "vlc", "vlc-qt-interface.ini");
            if (!File.Exists(ini)) return null;
            var inSection = false;
            foreach (var rawLine in File.ReadLines(ini))
            {
                var line = rawLine.Trim();
                if (line.StartsWith('[') && line.EndsWith(']'))
                {
                    inSection = string.Equals(line, "[RecentsMRL]", StringComparison.OrdinalIgnoreCase);
                    continue;
                }
                if (!inSection || !line.StartsWith("list=", StringComparison.OrdinalIgnoreCase)) continue;
                var items = line[5..].Split(',', StringSplitOptions.RemoveEmptyEntries);
                foreach (var item in items)
                {
                    var trimmed = item.Trim();
                    string? path = null;
                    if (trimmed.StartsWith("file://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) && uri.IsFile)
                        path = uri.LocalPath;
                    else if (LooksLikeLocalPath(trimmed))
                        path = trimmed;

                    if (path is null || !HasVideoExtension(path) || !File.Exists(path)) continue;
                    if (TitlesMatch(Path.GetFileNameWithoutExtension(path), mediaTitle))
                        return path;
                }
            }
        }
        catch { }
        return null;
    }

    private static string? ProbeRegistryRecent(string subKeyPath, string mediaTitle)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKeyPath);
            if (key is null) return null;
            foreach (var valName in key.GetValueNames())
            {
                var raw = key.GetValue(valName) as string;
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var candidate = raw.Trim().Trim('"');
                // PotPlayer RememberFiles sometimes appends metadata separated by ';'.
                var semi = candidate.IndexOf(';');
                if (semi > 0) candidate = candidate[..semi].Trim();
                if (!LooksLikeLocalPath(candidate) || !HasVideoExtension(candidate) || !File.Exists(candidate)) continue;
                if (TitlesMatch(Path.GetFileNameWithoutExtension(candidate), mediaTitle))
                    return candidate;
            }
        }
        catch { }
        return null;
    }

    private static string? ProbeWindowsRecentFolder(string mediaTitle)
    {
        try
        {
            var recentDir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
            if (string.IsNullOrWhiteSpace(recentDir) || !Directory.Exists(recentDir)) return null;

            var lnks = new DirectoryInfo(recentDir)
                .EnumerateFiles("*.lnk")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Take(60);

            foreach (var lnk in lnks)
            {
                var nameNoExt = Path.GetFileNameWithoutExtension(lnk.Name);
                // Quick filename pre-filter before resolving COM shortcut.
                if (!TitlesMatch(nameNoExt, mediaTitle)) continue;
                var target = ResolveShortcutTarget(lnk.FullName);
                if (target is null || !HasVideoExtension(target) || !File.Exists(target)) continue;
                return target;
            }
        }
        catch { }
        return null;
    }

    private static string? ResolveShortcutTarget(string lnkPath)
    {
        try
        {
            var shellLinkType = Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"));
            if (shellLinkType is null) return null;
            var obj = Activator.CreateInstance(shellLinkType);
            if (obj is not IPersistFile persist || obj is not IShellLinkW link) return null;
            persist.Load(lnkPath, 0);
            var sb = new StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, 0, 0);
            var target = sb.ToString();
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch
        {
            return null;
        }
    }

    private static string? TryReadProcessCommandLine(int pid)
    {
        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        const uint PROCESS_VM_READ = 0x0010;
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_VM_READ, false, (uint)pid);
        if (handle == 0) return null;
        try
        {
            var pbi = new PROCESS_BASIC_INFORMATION();
            var status = NtQueryInformationProcess(handle, 0, ref pbi, Marshal.SizeOf<PROCESS_BASIC_INFORMATION>(), out _);
            if (status != 0 || pbi.PebBaseAddress == 0) return null;

            // Only 64-bit PEB offsets supported here.
            if (IntPtr.Size != 8) return null;

            var ptrBuf = new byte[8];
            if (!ReadProcessMemory(handle, pbi.PebBaseAddress + 0x20, ptrBuf, 8, out _)) return null;
            var procParams = BitConverter.ToInt64(ptrBuf, 0);
            if (procParams == 0) return null;

            var ustrBuf = new byte[16];
            if (!ReadProcessMemory(handle, (nint)(procParams + 0x70), ustrBuf, 16, out _)) return null;
            var len = BitConverter.ToUInt16(ustrBuf, 0);
            var strPtr = BitConverter.ToInt64(ustrBuf, 8);
            if (len == 0 || len > 16384 || strPtr == 0) return null;

            var cmdBuf = new byte[len];
            if (!ReadProcessMemory(handle, (nint)strPtr, cmdBuf, len, out _)) return null;
            return Encoding.Unicode.GetString(cmdBuf);
        }
        catch
        {
            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static string GetWindowTextString(nint hwnd)
    {
        var len = GetWindowTextLength(hwnd);
        if (len <= 0) return "";
        var sb = new StringBuilder(len + 1);
        GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private delegate bool EnumWindowsProc(nint hwnd, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(nint hwnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(nint hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(nint hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(nint hProcess, nint lpBaseAddress, byte[] lpBuffer, int dwSize, out nint lpNumberOfBytesRead);

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(nint processHandle, int processInformationClass, ref PROCESS_BASIC_INFORMATION processInformation, int processInformationLength, out int returnLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_BASIC_INFORMATION
    {
        public nint Reserved1;
        public nint PebBaseAddress;
        public nint Reserved2_0;
        public nint Reserved2_1;
        public nint UniqueProcessId;
        public nint Reserved3;
    }

    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomation
    {
        void CompareElements(); void CompareRuntimeIds(); void GetRootElement();
        IUIAutomationElement? ElementFromHandle(nint window);
        void ElementFromPoint(); void GetFocusedElement(); void GetRootElementBuildCache(); void ElementFromHandleBuildCache();
        void ElementFromPointBuildCache(); void GetFocusedElementBuildCache(); void CreateTreeWalker(); void ControlViewWalker();
        void ContentViewWalker(); void RawViewWalker(); void RawViewCondition(); void ControlViewCondition();
        void ContentViewCondition(); void CreateCacheRequest(); void CreateTrueCondition(); void CreateFalseCondition();
        [return: MarshalAs(UnmanagedType.IUnknown)]
        object CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object value);
    }

    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IUIAutomationElement
    {
        void SetFocus(); void GetRuntimeId();
        IUIAutomationElement? FindFirst(int scope, [MarshalAs(UnmanagedType.IUnknown)] object condition);
        void FindAll(); void FindFirstBuildCache(); void FindAllBuildCache(); void BuildUpdatedCache();
        [return: MarshalAs(UnmanagedType.Struct)]
        object? GetCurrentPropertyValue(int property);
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cchMaxPath, nint pfd, uint fFlags);
    }

    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
    }
#endif

    [GeneratedRegex(@"\.(mkv|mp4|avi|mov|webm|m4v|ts|wmv|flv|mpg|mpeg|ogv|m2ts|3gp)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ExtStripRx();

    [GeneratedRegex(@"\s*[-–—|]\s*(?:YouTube|Google Chrome|Microsoft\u200b?\s*Edge|Mozilla Firefox|Brave|Vivaldi|Opera|Zen Browser|VLC media player|MPC-HC|MPC-BE|PotPlayer|Media Player|Movies & TV|mpv)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex WindowSuffixRx();

    [GeneratedRegex(@"[^\p{L}\p{N}\s]+")]
    private static partial Regex NonWordRx();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRx();
}
