#if WINDOWS
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace PhoneBox.Agent;

/// <summary>Reads displayed frame intervals for the foreground process from Intel PresentMon's ETW console reader.</summary>
internal sealed class PresentMonFpsReader : IDisposable
{
    private const string Executable = "PresentMon-2.6.1-x64.exe";
    private const string SessionName = "PhoneBoxFPS";
    private const int MinSamples = 15;
    private const int MinOnePercentLowSamples = 100;
    private static readonly long SampleWindowTicks = Stopwatch.Frequency;
    private static readonly long OnePercentWindowTicks = Stopwatch.Frequency * 60;
    private static readonly long MaxSampleAgeTicks = Stopwatch.Frequency * 2;
    private static readonly long RetryDelayTicks = Stopwatch.Frequency * 10;

    private readonly object _gate = new();
    private readonly ConcurrentQueue<(long At, double DisplayedMs)> _samples = new();
    private Process? _capture;
    private string? _processName;
    private int _targetPid;
    private long _retryAfter;

    public PresentMonFpsReader() => StopEtwSession();

    public ActiveAppFpsInfo? Read()
    {
        var foreground = FrontWindow.CurrentApp();
        if (foreground is null || foreground.Pid == 0)
        {
            StopCapture();
            return null;
        }

        lock (_gate)
        {
            var pid = checked((int)foreground.Pid);
            if (_targetPid != pid)
            {
                StopCaptureLocked();
                _targetPid = pid;
                _processName = foreground.Process;
            }

            if (_capture is not null && HasExited(_capture))
            {
                StopEtwSession();
                _capture.Dispose();
                _capture = null;
            }

            if (_capture is null)
            {
                if (Stopwatch.GetTimestamp() >= _retryAfter) StartCaptureLocked(pid);
            }

            var now = Stopwatch.GetTimestamp();
            while (_samples.TryPeek(out var first) && now - first.At > OnePercentWindowTicks)
                _samples.TryDequeue(out _);

            var samples = _samples.ToArray();
            if (samples.Length < MinSamples || now - samples[^1].At > MaxSampleAgeTicks) return null;

            var recent = samples.Where(x => now - x.At <= SampleWindowTicks).ToArray();
            if (recent.Length < MinSamples) return null;
            var averageDisplayedMs = recent.Average(x => x.DisplayedMs);
            var fps = averageDisplayedMs > 0 ? 1000d / averageDisplayedMs : 0;
            double? onePercentLow = null;
            if (samples.Length >= MinOnePercentLowSamples)
            {
                var slowestFrameCount = Math.Max(1, (int)Math.Ceiling(samples.Length * 0.01));
                var slowestAverageMs = samples.OrderByDescending(x => x.DisplayedMs)
                    .Take(slowestFrameCount).Average(x => x.DisplayedMs);
                if (slowestAverageMs > 0) onePercentLow = Math.Round(1000d / slowestAverageMs);
            }
            return double.IsFinite(fps) && fps is > 0 and <= 1000
                ? new ActiveAppFpsInfo(Math.Round(fps, 1), _processName, onePercentLow)
                : null;
        }
    }

    private void StartCaptureLocked(int pid)
    {
        var executable = Path.Combine(AppContext.BaseDirectory, "Tools", Executable);
        if (!File.Exists(executable))
        {
            _retryAfter = Stopwatch.GetTimestamp() + RetryDelayTicks;
            return;
        }

        try
        {
            var start = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = AppContext.BaseDirectory,
            };
            start.ArgumentList.Add("--process_id");
            start.ArgumentList.Add(pid.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add("--output_stdout");
            start.ArgumentList.Add("--no_console_stats");
            start.ArgumentList.Add("--v2_metrics");
            start.ArgumentList.Add("--session_name");
            start.ArgumentList.Add(SessionName);

            var capture = new Process { StartInfo = start, EnableRaisingEvents = true };
            capture.OutputDataReceived += (_, e) => ReadLine(pid, e.Data);
            capture.ErrorDataReceived += (_, _) => { }; // Drain PresentMon diagnostics; no console is attached to the agent.
            capture.Exited += (_, _) =>
            {
                if (Volatile.Read(ref _targetPid) == pid)
                    Interlocked.Exchange(ref _retryAfter, Stopwatch.GetTimestamp() + RetryDelayTicks);
            };

            if (!capture.Start())
            {
                capture.Dispose();
                _retryAfter = Stopwatch.GetTimestamp() + RetryDelayTicks;
                return;
            }

            _capture = capture;
            _retryAfter = 0;
            capture.BeginOutputReadLine();
            capture.BeginErrorReadLine();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _capture?.Dispose();
            _capture = null;
            _retryAfter = Stopwatch.GetTimestamp() + RetryDelayTicks;
        }
    }

    private void ReadLine(int pid, string? line)
    {
        if (string.IsNullOrWhiteSpace(line) || Volatile.Read(ref _targetPid) != pid) return;

        var columns = Csv(line);
        if (columns.Length > 1 && columns[0].Equals("Application", StringComparison.OrdinalIgnoreCase)) return;
        if (columns.Length < 18 || !int.TryParse(columns[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rowPid) || rowPid != pid)
            return;
        if (!double.TryParse(columns[17], NumberStyles.Float, CultureInfo.InvariantCulture, out var displayedMs) ||
            !double.IsFinite(displayedMs) || displayedMs is <= 0 or > 1000)
            return;

        _samples.Enqueue((Stopwatch.GetTimestamp(), displayedMs));
    }

    private static string[] Csv(string line)
    {
        var fields = new List<string>();
        var value = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (ch == '"')
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"') { value.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (ch == ',' && !quoted)
            {
                fields.Add(value.ToString());
                value.Clear();
            }
            else value.Append(ch);
        }
        fields.Add(value.ToString());
        return [.. fields];
    }

    private static bool HasExited(Process process)
    {
        try { return process.HasExited; }
        catch (ObjectDisposedException) { return true; }
        catch (InvalidOperationException) { return true; }
    }

    private void StopCapture()
    {
        lock (_gate) StopCaptureLocked();
    }

    private void StopCaptureLocked()
    {
        var hadCapture = _targetPid != 0 || _capture is not null;
        Volatile.Write(ref _targetPid, 0);
        _processName = null;
        _retryAfter = 0;
        while (_samples.TryDequeue(out _)) { }

        var capture = _capture;
        _capture = null;
        if (hadCapture) StopEtwSession();
        if (capture is null) return;
        try
        {
            if (!capture.WaitForExit(500) && !HasExited(capture)) capture.Kill(entireProcessTree: true);
            capture.WaitForExit(1500);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        finally { capture.Dispose(); }
    }

    private static void StopEtwSession()
    {
        try
        {
            var stop = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "logman.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            stop.ArgumentList.Add("stop");
            stop.ArgumentList.Add(SessionName);
            stop.ArgumentList.Add("-ets");
            using var process = Process.Start(stop);
            process?.WaitForExit(1500);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    public void Dispose() => StopCapture();
}
#endif
