using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
#if WINDOWS
using Microsoft.Win32;
#endif

namespace PhoneBox.Agent;

/// <summary>
/// Resolves the underlying local video file path ("file") for an active local video player session
/// asynchronously so media polling is never blocked. Does not read browser windows or address bars.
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

    private string? _activeSessionId;

    private static readonly HashSet<string> LocalVideoApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "VLC", "mpv", "MPC-HC", "MPC-BE", "PotPlayer", "KMPlayer", "GOM",
        "Movies & TV", "Media Player", "Infuse", "IINA",
    };

    [GeneratedRegex(@"(?<![a-z0-9])(?:zunevideo|video\.ui|mpv|mpc-hc|mpc-be|potplayer(?:mini(?:64)?)?|kmplayer|gomplayer|infuse|iina|vlc)(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LocalVideoSourceRx();

    internal static bool IsLocalVideoPlayer(string? app, string? sourceId) =>
        (!string.IsNullOrWhiteSpace(app) && LocalVideoApps.Contains(app.Trim()))
        || (!string.IsNullOrWhiteSpace(sourceId) && LocalVideoSourceRx().IsMatch(sourceId));

    /// <summary>Clears cached file associations and retry budgets for the active playback session.</summary>
    public void EndSession()
    {
        lock (_gate)
        {
            if (_activeSessionId is not null)
            {
                _cache.Remove(_activeSessionId);
                _probes.Remove(_activeSessionId);
                _activeSessionId = null;
            }
        }
    }

    public VideoSourceResolver(ILogger<VideoSourceResolver>? log = null) => _log = log;

    public VideoSource? Resolve(MediaSnapshot? snap, Action<string, VideoSource>? onResolved = null)
    {
        if (snap is null || snap.MediaKind != "video" || string.IsNullOrWhiteSpace(snap.Title))
        {
            EndSession();
            return null;
        }

        var sessionId = VideoProgressStore.SessionIdOf(snap);
        var nowTick = Environment.TickCount64;

        lock (_gate)
        {
            if (_activeSessionId is not null && !string.Equals(_activeSessionId, sessionId, StringComparison.OrdinalIgnoreCase))
            {
                _cache.Remove(_activeSessionId);
                _probes.Remove(_activeSessionId);
            }
            _activeSessionId = sessionId;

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
        // Drive-letter local paths only: skip UNC paths so File.Exists never contacts network shares.
        return char.IsAsciiLetter(t[0]) && t[1] == ':' && (t[2] == '\\' || t[2] == '/');
    }

    internal static bool HasVideoExtension(string path)
    {
        try { return VideoExtensions.Contains(Path.GetExtension(path.Trim().Trim('"'))); }
        catch { return false; }
    }

    private static string NormalizeForMatch(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var t = s.Trim();
        t = ExtStripRx().Replace(t, "");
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

        // Reject conflicting episode, season, or release year before fuzzy matching.
        var parsedA = VideoDetector.Normalize(windowOrFileTitle);
        var parsedB = VideoDetector.Normalize(mediaTitle);
        if (parsedA.Season is not null && parsedB.Season is not null && parsedA.Season != parsedB.Season)
            return false;
        if (parsedA.Episode is not null && parsedB.Episode is not null && parsedA.Episode != parsedB.Episode)
            return false;
        if (parsedA.Year is not null && parsedB.Year is not null && parsedA.Year != parsedB.Year)
            return false;

        if (parsedA.CleanTitle.Length >= 2 && parsedB.CleanTitle.Length >= 2
            && string.Equals(parsedA.CleanTitle, parsedB.CleanTitle, StringComparison.OrdinalIgnoreCase))
            return true;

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
        var maxCount = Math.Max(wordsA.Count, wordsB.Count);
        return (double)shared / maxCount >= 0.75;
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

        if (string.IsNullOrWhiteSpace(mediaTitle))
            return candidates.Count == 1 ? candidates[0] : null;

        var matches = candidates
            .Where(c => TitlesMatch(Path.GetFileNameWithoutExtension(c), mediaTitle))
            .ToList();
        return matches.Count == 1 ? matches[0] : null;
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
        return ProbeLocalPlayerWindows(snap);
#else
        return null;
#endif
    }

#if WINDOWS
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

    private static VideoSource? ProbeLocalPlayerWindows(MediaSnapshot snap)
    {
        // 1. Process command line for known local video players.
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
            if (status != 0 || pbi.PebBaseAddress == 0 || IntPtr.Size != 8) return null;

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
#endif

    [GeneratedRegex(@"\.(mkv|mp4|avi|mov|webm|m4v|ts|wmv|flv|mpg|mpeg|ogv|m2ts|3gp)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ExtStripRx();

    [GeneratedRegex(@"\s*[-–—|]\s*(?:VLC media player|MPC-HC|MPC-BE|PotPlayer|Media Player|Movies & TV|mpv)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex WindowSuffixRx();

    [GeneratedRegex(@"[^\p{L}\p{N}\s]+")]
    private static partial Regex NonWordRx();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SpaceRx();
}
