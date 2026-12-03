using System.Diagnostics;

namespace PhoneBox.Agent;

public sealed record FpsReading(string App, double Fps, double FrameMs, double Low1Fps);
public sealed record FpsSnapshot(FpsReading? Game, string? Error, bool ToolFound)
{
    /// <summary>FPS once a second over the last minute of the game that runs (the widget's sparkline).</summary>
    public IReadOnlyList<double> History { get; init; } = [];
    /// <summary>How long the game has been running (from its process start), or null outside a game.</summary>
    public long? PlayMs { get; init; }
    /// <summary>The summary of the last game that closed (kept in memory only).</summary>
    public GameSessionSummary? Last { get; init; }
}

public sealed record GameSessionSummary(string App, long DurationMs, double AvgFps, double Low1Fps, long EndedAt);

/// <summary>
/// One game at a time: a sample a second while it runs (for the sparkline and the averages), and a summary once it has
/// been gone for <see cref="GoneMs"/> (alt-tab and loading screens are not an end). Memory only.
/// </summary>
internal sealed class GameSessionTracker
{
    internal const long GoneMs = 15_000;
    internal const int HistorySize = 60;
    private string? _app;
    private long _start, _lastSeen, _lastSample = long.MinValue / 2;
    private readonly List<double> _fps = [], _lows = [];
    private readonly Queue<double> _history = new();

    public GameSessionSummary? Last { get; private set; }
    public IReadOnlyList<double> History => _history.ToList();
    public long? PlayMs(long now) => _app is null ? null : Math.Max(0, now - _start);

    /// <param name="now">Wall-clock milliseconds.</param>
    /// <param name="startedAt">When the game's process started (wall clock), when known.</param>
    public void Observe(FpsReading? reading, long now, long? startedAt)
    {
        if (reading is not null)
        {
            if (!string.Equals(_app, reading.App, StringComparison.OrdinalIgnoreCase))
            {
                Finish();
                _app = reading.App;
                _start = startedAt is { } s && s <= now ? s : now;
            }
            _lastSeen = now;
            if (now - _lastSample >= 1000)
            {
                _lastSample = now;
                _fps.Add(reading.Fps);
                _lows.Add(reading.Low1Fps);
                _history.Enqueue(reading.Fps);
                while (_history.Count > HistorySize) _history.Dequeue();
            }
        }
        else if (_app is not null && now - _lastSeen > GoneMs) Finish();
    }

    private void Finish()
    {
        if (_app is not null && _fps.Count > 0)
            Last = new GameSessionSummary(_app, Math.Max(0, _lastSeen - _start), Math.Round(_fps.Average(), 1), Math.Round(_lows.Average(), 1), _lastSeen);
        _app = null;
        _fps.Clear(); _lows.Clear(); _history.Clear();
    }
}

/// <summary>
/// FPS counter widget: frame rate of the game in front, measured by Intel's PresentMon (the same ETW frame timing that
/// overlays use). PresentMon is not bundled: put PresentMon*.exe in %LOCALAPPDATA%\PhoneBox\tools (or on PATH). Reading
/// frame events needs administrator rights or membership of the "Performance Log Users" group. PresentMon runs only
/// while an FPS widget is on an enabled page and a phone asked in the last minute.
/// </summary>
public sealed class FpsMonitor(ConfigStore config, ILogger<FpsMonitor> log) : BackgroundService
{
    private readonly object _gate = new();
    private readonly Dictionary<string, Queue<(long At, double Ms)>> _frames = new(StringComparer.OrdinalIgnoreCase);
    private long _askedAt = long.MinValue / 2; // "never", far enough back that now minus it cannot overflow
    private volatile string? _error;
    private volatile bool _toolFound;
    private readonly Dictionary<string, int> _pids = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, bool> _isGame = [];
    private (long At, IReadOnlyList<string> Folders) _folders = (long.MinValue / 2, []);
    private readonly GameSessionTracker _session = new();

    /// <summary>
    /// The install folders of the games in the Game library (Steam and the others it finds), set at start-up: only a
    /// program from one of them counts as a game, so browsers, launchers and menus never show a frame rate.
    /// </summary>
    public Func<IReadOnlyList<string>>? GameFolders { get; set; }

    /// <summary>The ETW session PresentMon uses (a second one, for a check beside the running agent, takes another name).</summary>
    internal string SessionName { get; init; } = "PhoneBoxFps";

    /// <summary>Whether a program's file lies inside one of the game folders.</summary>
    internal static bool InGameFolder(string? exePath, IEnumerable<string> folders) =>
        exePath is { Length: > 0 } && folders.Any(f => f.Length > 0
            && exePath.StartsWith(f.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));

    private bool IsGame(string app)
    {
        if (!_pids.TryGetValue(app, out var pid)) return false;
        if (_isGame.TryGetValue(pid, out var known)) return known;
        var now = Environment.TickCount64;
        if (now - _folders.At > 60_000)
        {
            IReadOnlyList<string> folders;
            try { folders = GameFolders?.Invoke() ?? []; } catch { folders = []; }
            _folders = (now, folders);
        }
        var isGame = InGameFolder(ExePath(pid), _folders.Folders);
        // the folders may not be known yet (library still being read): only a game is remembered for good
        if (isGame || _folders.Folders.Count > 0) _isGame[pid] = isGame;
        return isGame;
    }

    public FpsSnapshot Snapshot()
    {
        Interlocked.Exchange(ref _askedAt, Environment.TickCount64);
        lock (_gate)
        {
            var now = Environment.TickCount64;
            var candidates = _frames.Select(kv => (kv.Key, Frames: kv.Value.Where(f => now - f.At < 2000).Select(f => f.Ms).ToList()))
                .Where(x => x.Frames.Count >= 5).ToList();
            // only the games of the Game library; the one in front first, else the busiest
            candidates = candidates.Where(x => !NotAGame(x.Key) && IsGame(x.Key)).ToList();
            var front = ForegroundApp();
            var best = candidates.FirstOrDefault(x => front is not null && x.Key.Equals(front, StringComparison.OrdinalIgnoreCase));
            if (best.Key is null) best = candidates.OrderByDescending(x => x.Frames.Count).FirstOrDefault();
            var reading = best.Key is null ? null : Reading(best.Key, best.Frames);
            var wall = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _session.Observe(reading, wall, reading is not null && _pids.TryGetValue(reading.App, out var gamePid) ? StartedAt(gamePid) : null);
            return new FpsSnapshot(reading, _error, _toolFound)
            {
                History = reading is null ? [] : _session.History,
                PlayMs = reading is null ? null : _session.PlayMs(wall),
                Last = _session.Last,
            };
        }
    }

    /// <summary>FPS from the frame times of the last 2 seconds, and the "1% low" (the slowest 1% of frames).</summary>
    internal static FpsReading Reading(string app, IReadOnlyList<double> frameMs)
    {
        var avg = frameMs.Average();
        var sorted = frameMs.OrderByDescending(m => m).ToList();
        var worst = sorted.Take(Math.Max(1, sorted.Count / 100)).Average();
        return new FpsReading(app, Math.Round(1000 / avg, 1), Math.Round(avg, 2), Math.Round(1000 / worst, 1));
    }

    /// <summary>The columns PresentMon writes: the app name and the frame time (v1 MsBetweenPresents, v2 FrameTime).</summary>
    internal static (int App, int Ms)? Columns(string header)
    {
        var cols = header.Split(',').Select(c => c.Trim()).ToList();
        var app = cols.FindIndex(c => c is "Application" or "ProcessName");
        var ms = cols.FindIndex(c => c is "MsBetweenPresents" or "FrameTime" or "msBetweenPresents");
        return app >= 0 && ms >= 0 ? (app, ms) : null;
    }

    /// <summary>The ProcessID column, or -1.</summary>
    internal static int PidColumn(string header) => header.Split(',').Select(c => c.Trim()).ToList().FindIndex(c => c is "ProcessID" or "ProcessId");

    internal static (string App, double Ms)? ParseLine(string line, (int App, int Ms) cols)
    {
        var parts = line.Split(',');
        if (parts.Length <= Math.Max(cols.App, cols.Ms)) return null;
        if (!double.TryParse(parts[cols.Ms], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var ms)
            || ms is <= 0 or > 1000) return null;
        var app = Path.GetFileNameWithoutExtension(parts[cols.App].Trim());
        // the desktop and the agent's own panels are not games
        if (app.Length == 0 || app.Equals("dwm", StringComparison.OrdinalIgnoreCase)) return null;
        return (app, ms);
    }

    // apps that draw frames but are not games: shown only while they are the window in front
    private static readonly string[] NonGames = ["claude", "chrome", "msedge", "firefox", "brave", "opera", "Discord", "Spotify", "Code",
        "explorer", "steamwebhelper", "PhoneBoxAgent", "CamoStudio", "obs64", "Teams", "slack", "ApplicationFrameHost", "SearchHost"];
    internal static bool NotAGame(string app) => NonGames.Contains(app, StringComparer.OrdinalIgnoreCase);

    private static string? ForegroundApp()
    {
#if WINDOWS
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero || GetWindowThreadProcessId(hwnd, out var pid) == 0) return null;
            using var p = Process.GetProcessById((int)pid);
            return p.ProcessName;
        }
        catch { return null; }
#else
        return null;
#endif
    }

    private static long? StartedAt(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return new DateTimeOffset(p.StartTime).ToUnixTimeMilliseconds(); }
        catch { return null; }
    }

    /// <summary>The program file of a process (also for one this account may only query, not read).</summary>
    private static string? ExePath(int pid)
    {
#if WINDOWS
        var handle = OpenProcess(0x1000 /* PROCESS_QUERY_LIMITED_INFORMATION */, false, (uint)pid);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buf = new System.Text.StringBuilder(1024);
            var size = buf.Capacity;
            return QueryFullProcessImageNameW(handle, 0, buf, ref size) ? buf.ToString(0, size) : null;
        }
        finally { CloseHandle(handle); }
#else
        try { using var p = Process.GetProcessById(pid); return p.MainModule?.FileName; } catch { return null; }
#endif
    }

#if WINDOWS
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [System.Runtime.InteropServices.DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, System.Text.StringBuilder name, ref int size);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
#endif

    internal static string? FindTool()
    {
        var dirs = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhoneBox", "tools") };
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        foreach (var dir in dirs)
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                var exe = Directory.EnumerateFiles(dir, "PresentMon*.exe").OrderByDescending(f => f).FirstOrDefault();
                if (exe is not null) return exe;
            }
            catch { }
        }
        return null;
    }

    private bool Shown() => config.Get().Widgets(enabledPagesOnly: true).Any(w => w.Type == "fps");

    private bool Wanted() => Environment.TickCount64 - Interlocked.Read(ref _askedAt) < 60_000 && Shown();

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // a session left behind by an agent that crashed or was force-closed: close it once at start-up
        if (OperatingSystem.IsWindows() && Shown() && FindTool() is { } startTool) await Task.Run(() => EndSession(startTool), ct);
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(2000, ct);
            if (!OperatingSystem.IsWindows() || !Wanted()) continue;
            var tool = FindTool();
            _toolFound = tool is not null;
            if (tool is null) { _error = @"PresentMon.exe is needed: put it in %LOCALAPPDATA%\PhoneBox\tools"; continue; }
            try { await RunPresentMon(tool, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex) { _error = ex.Message; log.LogDebug("fps: {Msg}", ex.Message); }
            await Task.Delay(5000, ct);
        }
    }

    /// <summary>PresentMon's arguments: CSV on stdout, under PhoneBox's own session name, replacing a stale one of that name.</summary>
    internal static string[] StartArgs(string session) =>
        ["--output_stdout", "--stop_existing_session", "--session_name", session, "--no_console_stats", "--v1_metrics"];

    /// <summary>Closes PhoneBox's own session (left running by a crash or a force-close); other tools' sessions are not named.</summary>
    internal static string[] EndArgs(string session) => ["--terminate_existing_session", "--session_name", session];

    /// <summary>Stops this monitor's trace session (PresentMon --terminate_existing_session), waiting a few seconds at most.</summary>
    private void EndSession(string tool)
    {
        try
        {
            var psi = new ProcessStartInfo(tool) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in EndArgs(SessionName)) psi.ArgumentList.Add(a);
            using var stop = Process.Start(psi);
            if (stop is not null && !stop.WaitForExit(5000)) stop.Kill();
        }
        catch (Exception ex) { log.LogDebug("fps: closing the trace session: {Msg}", ex.Message); }
    }
    private async Task RunPresentMon(string tool, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(tool)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
        };
        foreach (var a in StartArgs(SessionName))
            psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("PresentMon did not start");
        var errors = proc.StandardError.ReadToEndAsync(ct);
        try
        {
            (int App, int Ms)? cols = null;
            var pidCol = -1;
            _error = null;
            while (!ct.IsCancellationRequested && Wanted())
            {
                var line = await proc.StandardOutput.ReadLineAsync(ct);
                if (line is null) break;
                if (cols is null) { cols = Columns(line); pidCol = PidColumn(line); continue; }
                if (ParseLine(line, cols.Value) is not { } frame) continue;
                var now = Environment.TickCount64;
                var parts = pidCol >= 0 ? line.Split(',') : [];
                var pid = pidCol >= 0 && pidCol < parts.Length && int.TryParse(parts[pidCol], out var p) ? p : 0;
                lock (_gate)
                {
                    if (pid > 0 && (!_pids.TryGetValue(frame.App, out var old) || old != pid)) { _pids[frame.App] = pid; _isGame.Remove(pid); }
                    if (!_frames.TryGetValue(frame.App, out var q)) _frames[frame.App] = q = new();
                    q.Enqueue((now, frame.Ms));
                    while (q.Count > 0 && now - q.Peek().At > 2000) q.Dequeue();
                    foreach (var stale in _frames.Where(kv => kv.Value.Count == 0 || now - kv.Value.Last().At > 3000).Select(kv => kv.Key).ToList())
                        _frames.Remove(stale);
                }
            }
        }
        finally
        {
            var killed = false;
            try { if (!proc.HasExited) { proc.Kill(); killed = true; } } catch { }
            // a killed PresentMon leaves its Windows trace session running: close it, so none is left behind
            if (killed) EndSession(tool);
            lock (_gate) { _frames.Clear(); _pids.Clear(); _isGame.Clear(); }
        }
        if (proc.HasExited && proc.ExitCode != 0)
        {
            var text = (await errors).Trim();
            _error = text.Contains("access", StringComparison.OrdinalIgnoreCase) || text.Contains("privilege", StringComparison.OrdinalIgnoreCase)
                ? "PresentMon needs administrator rights or the Performance Log Users group"
                : "PresentMon stopped: " + (text.Split('\n').FirstOrDefault()?.Trim() ?? proc.ExitCode.ToString());
        }
    }
}
