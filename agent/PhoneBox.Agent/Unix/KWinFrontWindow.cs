using System.Diagnostics;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// The app in front on KDE Plasma under Wayland, for "an app is in front" rules (xdotool can't see Wayland windows).
/// A small KWin script reports the active window's <c>resourceClass</c> (never its title) on every activation, as a D-Bus
/// method call that no one answers; <c>dbus-monitor</c> watches for exactly that call (sender KWin, our interface, path
/// and member). Nothing new is installed: busctl loads the script, and both tools come with every systemd/D-Bus desktop.
/// The script is loaded only while a rule asks (<see cref="Current"/>), unloaded <see cref="IdleMs"/> after the last
/// ask and when the agent stops, and has a fixed name, so a crash leaves no second copy: the next start replaces it.
/// </summary>
internal sealed partial class KWinFrontWindow : IDisposable
{
    internal const string ScriptName = "phonebox-front";
    internal const string Interface = "net.oxog.PhoneBox.Front";
    internal const string ObjectPath = "/Front";
    /// <summary>How long after the last ask the script stays loaded.</summary>
    internal const int IdleMs = 10_000;
    /// <summary>How often a loaded script is checked for (KWin restarted, or its scripts were reloaded).</summary>
    internal const int CheckMs = 60_000;
    /// <summary>A watcher that ended this soon is not started again before <see cref="RetryMs"/>.</summary>
    internal const int RetryMs = 30_000;

    internal const string Script = $$"""
        // PhoneBox: reports the active window's app (resourceClass, never the title) for "an app is in front" rules.
        function report(w) {
            callDBus("{{Interface}}", "{{ObjectPath}}", "{{Interface}}", "Active", w ? String(w.resourceClass || "") : "");
        }
        workspace.windowActivated.connect(report);
        report(workspace.activeWindow);
        """;

    /// <summary>The dbus-monitor match: only KWin's call to our interface, path and member.</summary>
    internal const string Match = $"type='method_call',sender='org.kde.KWin',path='{ObjectPath}',interface='{Interface}',member='Active'";

    private readonly Func<IReadOnlyList<string>, string?> _busctl;
    private readonly Func<Action<string>, Action, IDisposable?> _listen;
    private readonly Func<long> _now;
    private readonly string _scriptPath;
    private readonly Lock _gate = new();
    private IDisposable? _watcher;
    private Timer? _timer;
    private long _askedAt, _checkedAt, _startedAt = long.MinValue / 2;
    private bool _awaitingValue;
    private volatile string? _current;

    /// <param name="busctl">Runs <c>busctl --user</c> with these arguments: its output, or null when it failed.</param>
    /// <param name="listen">Starts the watcher: each output line to the first action, the second when it ends; null when it can't start.</param>
    internal KWinFrontWindow(Func<IReadOnlyList<string>, string?> busctl, Func<Action<string>, Action, IDisposable?> listen,
        string scriptPath, Func<long>? now = null)
    {
        _busctl = busctl;
        _listen = listen;
        _scriptPath = scriptPath;
        _now = now ?? (() => Environment.TickCount64);
    }

    /// <summary>Whether this is a Plasma session under Wayland (the agent's environment, imported by Plasma's systemd units).</summary>
    internal static bool Applies(Func<string, string?> env) =>
        env("WAYLAND_DISPLAY") is { Length: > 0 }
        && (env("XDG_CURRENT_DESKTOP") ?? "").Split(':').Contains("KDE", StringComparer.OrdinalIgnoreCase);

    /// <summary>The backend on KDE Plasma under Wayland with busctl and dbus-monitor, or null.</summary>
    public static KWinFrontWindow? TryCreate()
    {
        if (!OperatingSystem.IsLinux() || !Applies(Environment.GetEnvironmentVariable)) return null;
        if (Sh.Which("busctl") is null || Sh.Which("dbus-monitor") is not { } monitor) return null;
        return new KWinFrontWindow(args => Sh.Run("busctl", ["--user", .. args]), (line, ended) => Watch(monitor, line, ended),
            Path.Combine(AppPaths.LocalDir, "kwin-front.js"));
    }

    /// <summary>
    /// The resourceClass of the window in front ("org.kde.konsole", "firefox"), or null when it isn't known yet or no
    /// window is active. Each call keeps the script loaded for <see cref="IdleMs"/> more; the first one loads it.
    /// </summary>
    public string? Current()
    {
        lock (_gate)
        {
            var now = _now();
            _askedAt = now;
            if (_watcher is null)
            {
                if (now - _startedAt >= RetryMs) Start(now);
            }
            else if (now - _checkedAt >= CheckMs) EnsureLoaded(now);
        }
        return _current;
    }

    private void Start(long now)
    {
        _startedAt = now;
        try { AppPaths.WriteAllTextPrivate(_scriptPath, Script); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        IDisposable? watcher = null;
        watcher = _listen(OnLine, () => { lock (_gate) if (ReferenceEquals(_watcher, watcher)) { _watcher = null; _current = null; } });
        if (watcher is null) return;
        _watcher = watcher;
        _awaitingValue = false;
        // the watcher listens before the script's first report; a copy left by a crash is replaced, not doubled
        _busctl(["call", "org.kde.KWin", "/Scripting", "org.kde.kwin.Scripting", "unloadScript", "s", ScriptName]);
        Load(now);
        _timer ??= new Timer(_ => Idle(), null, 2000, 2000);
    }

    private void Load(long now)
    {
        _checkedAt = now;
        if (_busctl(["call", "org.kde.KWin", "/Scripting", "org.kde.kwin.Scripting", "loadScript", "ss", _scriptPath, ScriptName]) is null) return;
        _busctl(["call", "org.kde.KWin", "/Scripting", "org.kde.kwin.Scripting", "start"]);
    }

    private void EnsureLoaded(long now)
    {
        _checkedAt = now;
        if (_busctl(["call", "org.kde.KWin", "/Scripting", "org.kde.kwin.Scripting", "isScriptLoaded", "s", ScriptName])?.Trim() != "b true")
            Load(now);
    }

    /// <summary>Unloads the script once no rule has asked for <see cref="IdleMs"/>.</summary>
    internal void Idle()
    {
        lock (_gate)
            if (_watcher is not null && _now() - _askedAt >= IdleMs) StopLocked();
    }

    private void StopLocked()
    {
        _busctl(["call", "org.kde.KWin", "/Scripting", "org.kde.kwin.Scripting", "unloadScript", "s", ScriptName]);
        var watcher = _watcher;
        _watcher = null;
        _current = null;
        watcher?.Dispose();
    }

    /// <summary>One line of dbus-monitor's output: the call's header line, then its string argument.</summary>
    internal void OnLine(string line)
    {
        if (line.StartsWith("method call ", StringComparison.Ordinal))
        {
            _awaitingValue = line.Contains($"interface={Interface};", StringComparison.Ordinal) && line.Contains("member=Active", StringComparison.Ordinal);
            return;
        }
        if (!_awaitingValue) return;
        _awaitingValue = false;
        var m = StringArgument().Match(line);
        // an app id, nothing else: a class that isn't one (or a title, should a script ever send one) is dropped
        _current = m.Success && AppClass().IsMatch(m.Groups[1].Value) ? m.Groups[1].Value : null;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            if (_watcher is not null) StopLocked();
        }
    }

    /// <summary>dbus-monitor on the session bus with <see cref="Match"/>; lines to <paramref name="line"/>.</summary>
    private static IDisposable? Watch(string monitor, Action<string> line, Action ended)
    {
        var psi = new ProcessStartInfo(monitor)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true,
            WorkingDirectory = AppPaths.NeutralCwd,
        };
        psi.ArgumentList.Add("--session");
        psi.ArgumentList.Add(Match);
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
            }) { IsBackground = true, Name = "PhoneBox KWin front" }.Start();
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

    [GeneratedRegex("""^\s*string "([^"\\]*)"\s*$""")]
    private static partial Regex StringArgument();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._\-]{0,127}$")]
    private static partial Regex AppClass();
}
