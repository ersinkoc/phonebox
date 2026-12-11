using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// Listens to <c>org.freedesktop.Notifications.Notify</c> calls on the session D-Bus for Linux.
/// Uses <c>dbus-monitor</c> with <c>eavesdrop='true'</c> to read other clients' notifications.
/// </summary>
internal sealed partial class DesktopNotifications : IDisposable
{
    /// <summary>How long after the listener ended this soon is it not started again before <see cref="RetryMs"/>.</summary>
    internal const int RetryMs = 30_000;

    /// <summary>The dbus-monitor match: only Notify method calls on the Notifications interface.</summary>
    internal const string NotifyMatch = "type='method_call',interface='org.freedesktop.Notifications',member='Notify',eavesdrop='true'";

    private readonly string? _monitorPath;
    private readonly Action<string> _onLine;
    private readonly Action _onEnded;
    private readonly Lock _gate = new();
    private IDisposable? _watcher;
    private long _endedAt = long.MinValue / 2;
    private long _watcherGeneration = 0;

    /// <summary>
    /// Tries to create a D-Bus notifications listener on Linux. Returns null on non-Linux or when dbus-monitor is not available.
    /// </summary>
    /// <param name="onLine">Called for each line of output from the monitor process.</param>
    /// <param name="onEnded">Called when the monitor process ends.</param>
    public static DesktopNotifications? TryCreate(Action<string> onLine, Action onEnded)
    {
        if (!OperatingSystem.IsLinux()) return null;
        var monitor = Sh.Which("dbus-monitor");
        if (monitor is null) return null;

        return new DesktopNotifications(monitor, onLine, onEnded);
    }

    private DesktopNotifications(string monitorPath, Action<string> onLine, Action onEnded)
    {
        _monitorPath = monitorPath;
        _onLine = onLine;
        _onEnded = onEnded;
        _listen = (line, ended) => Watch(monitorPath, line, ended);
    }

    private readonly Func<Action<string>, Action, IDisposable?> _listen;

    /// <summary>True while the listener is running.</summary>
    public bool IsRunning => _watcher is not null;

    /// <summary>
    /// Starts the listener. Does nothing if it is already running. Returns true if it was started or was already running.
    /// </summary>
    public bool Start()
    {
        lock (_gate)
        {
            var now = Environment.TickCount64;
            if (_watcher is null && now - _endedAt >= RetryMs)
            {
                _watcherGeneration++;
                var generation = _watcherGeneration;
                _watcher = _listen(_onLine, () => OnWatcherEnded(generation));
                return _watcher is not null;
            }
            return _watcher is not null;
        }
    }

    /// <summary>Stops the listener.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    /// <summary>Called when the watcher ends (by itself or because we stopped it).</summary>
    internal void OnWatcherEnded()
    {
        OnWatcherEnded(_watcherGeneration);
    }

    /// <summary>Called when the watcher ends with a specific generation.</summary>
    private void OnWatcherEnded(long generation)
    {
        lock (_gate)
        {
            // Only apply if this callback is for the current watcher
            if (generation == _watcherGeneration)
            {
                _endedAt = Environment.TickCount64;
                _watcher = null;
            }
        }
    }

    public void Dispose() => Stop();

    /// <summary>dbus-monitor on the session bus with the Notify match; lines to <paramref name="line"/>.</summary>
    private static IDisposable? Watch(string tool, Action<string> line, Action ended)
    {
        var psi = new ProcessStartInfo(tool)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            WorkingDirectory = AppPaths.NeutralCwd,
            ArgumentList = { "--session", NotifyMatch }
        };
        Process? process = null;
        try
        {
            process = Process.Start(psi);
            if (process is null) return null;
            var p = process;
            _ = p.StandardError.ReadToEndAsync();
            new Thread(() =>
            {
                try { while (p.StandardOutput.ReadLine() is { } l) line(l); }
                catch { }
                finally { ended(); }
            }) { IsBackground = true, Name = "PhoneBox DesktopNotifications" }.Start();
            return new Stopper(p);
        }
        catch
        {
            try { process?.Kill(); } catch { }
            process?.Dispose();
            return null;
        }
    }

    private sealed class Stopper(Process process) : IDisposable
    {
        public void Dispose()
        {
            try { if (!process.HasExited) process.Kill(); } catch { }
            process.Dispose();
        }
    }

    /// <summary>
    /// Parses a set of dbus-monitor lines for a Notify call and returns the app_name, replaces_id, app_icon, summary, body.
    /// dbus-monitor outputs each argument on a separate line after the method call header.
    /// Notify signature: string app_name, uint32 replaces_id, string app_icon, string summary, string body, array:byte actions, dict:hint, int32 expire_timeout
    /// dbus-monitor does NOT escape strings - a summary containing quotes appears as: string "Hello "Sam""
    /// </summary>
    /// <param name="lines">All lines of the Notify call (header + arguments).</param>
    public static NotificationData? ParseNotifyCall(IReadOnlyList<string> lines)
    {
        // Need at least: header + 8 arguments
        if (lines.Count < 9) return null;

        // First line should be the method call header
        var header = lines[0];
        if (!header.Contains("member=Notify") || !header.Contains("interface=org.freedesktop.Notifications"))
            return null;

        // Collect string arguments and uint32
        var stringArgs = new List<string>();
        uint replacesId = 0;

        for (int i = 1; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.TrimStart().StartsWith("string \""))
            {
                // dbus-monitor prints strings raw (no escaping): a value containing quotes arrives as
                // string "Hello "Sam"", and a value with a literal newline spans several physical lines.
                // Join the continuation lines until the closing quote, then read the content between the
                // first and the last quote of the combined text.
                var combined = line;
                while (!combined.TrimEnd().EndsWith('"') && i + 1 < lines.Count)
                {
                    i++;
                    combined += "\n" + lines[i];
                }
                var content = ExtractStringContent(combined.Trim());
                if (content != null)
                {
                    stringArgs.Add(content);
                }
            }
            else if (line.TrimStart().StartsWith("uint32 "))
            {
                var match = UInt32Value().Match(line);
                if (match.Success && uint.TryParse(match.Groups[1].Value, out var id))
                    replacesId = id;
            }
        }

        // Notify has 5 string arguments: app_name, app_icon, summary, body, and then others
        // We need at least app_name, app_icon, summary, body (4 string args)
        if (stringArgs.Count < 4) return null;

        return new NotificationData(stringArgs[0], replacesId, stringArgs[1], stringArgs[2], stringArgs[3]);
    }

    /// <summary>Extracts the raw string content from a dbus-monitor string line.
    /// dbus-monitor does not escape strings, so the value is everything between the first "
    /// and the last " of the (possibly multi-line) text.</summary>
    private static string? ExtractStringContent(string line)
    {
        int start = line.IndexOf('"');
        if (start < 0) return null;
        int end = line.LastIndexOf('"');
        if (end <= start) return null;
        return line.Substring(start + 1, end - start - 1);
    }

    [GeneratedRegex("""uint32\s+(\d+)""")]
    private static partial Regex UInt32Value();
}

/// <summary>Parsed data from a Notify D-Bus call.</summary>
public sealed record NotificationData(string AppName, uint ReplacesId, string AppIcon, string Summary, string Body);
