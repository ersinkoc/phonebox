namespace PhoneBox.Agent;

/// <summary>
/// What the computer is doing right now, for whoever asks: the rules, once a second, and a macro's <c>if:</c>, when its key
/// is pressed. Null means it can't be told, and a condition on it does not hold.
/// </summary>
public sealed class ComputerState(PrivacyMonitor privacy, ObsMonitor obs) : IDisposable
{
    /// <summary>How long a macro waits for a reading that nothing has asked for yet.</summary>
    internal static readonly TimeSpan OnceLimit = TimeSpan.FromSeconds(1.5);

    /// <summary>The apps that use the microphone or the camera. With <paramref name="once"/>, read now when nobody else has it read.</summary>
    internal IReadOnlyList<string>? MicApps(bool once = false) => privacy.Apps(camera: false, once ? OnceLimit : null);
    internal IReadOnlyList<string>? CameraApps(bool once = false) => privacy.Apps(camera: true, once ? OnceLimit : null);

    /// <summary>OBS is connected and records; a paused recording does not count.</summary>
    internal bool ObsRecording => obs.Recording;

    /// <summary>For tests: a fake front-app reader instead of the OS probes.</summary>
    internal Func<string?>? FrontProbe;
    /// <summary>For tests: a fake OS probe below the lock and the short memory. Asked with a limit, it may wait that long.</summary>
    internal Func<TimeSpan?, string?>? FrontReader;

    private readonly Lock _frontLock = new(); // a macro runs on another thread than the rules
    private string? _front;
    private long _frontAt;

    /// <summary>The name of the app that owns the foreground window, or null when it cannot be told. With
    /// <paramref name="once"/> it is read now, as the next step of a macro can type into that window, and a reader that
    /// has only just been started gets a moment to answer; otherwise it can be 1.5 seconds old.</summary>
    internal string? FrontApp(bool once = false)
    {
        if (FrontProbe is not null) return FrontProbe();
        lock (_frontLock)
        {
            if (!once && _frontAt != 0 && Environment.TickCount64 - _frontAt < 1500) return _front;
            // timed from the end of the probe: osascript or xdotool can take up to 2 s, and every app-in-front rule in
            // the same pass must reuse that answer instead of starting its own probe
            _front = Read(null);
            _frontAt = Environment.TickCount64;
            if (_front is not null || !once) return _front;
        }
        // waits without the lock: the rules go on with "not known yet" meanwhile
        var front = Read(OnceLimit);
        if (front is not null)
            lock (_frontLock) (_front, _frontAt) = (front, Environment.TickCount64);
        return front;
    }

    private string? Read(TimeSpan? limit) => FrontReader is { } fake ? fake(limit) : limit is { } wait ? FrontAppWait(wait) : FrontAppOs();

#if WINDOWS
    private static string? FrontAppOs() => FrontWindow.Current()?.Process;
    private static string? FrontAppWait(TimeSpan limit) => null; // nothing to wait for

    public void Dispose() { }
#else
    /// <summary>KDE Plasma under Wayland: KWin reports the window in front. Made on an ask; while this isn't (yet) such a
    /// session it is looked for again every 30 s, since an agent started at login can see the session only later.</summary>
    private KWinFrontWindow? _kwin;
    private long _kwinLookedAt = long.MinValue / 2;

    private KWinFrontWindow? KWin()
    {
        if (_kwin is null && Environment.TickCount64 - _kwinLookedAt >= 30_000)
        {
            _kwinLookedAt = Environment.TickCount64;
            _kwin = KWinFrontWindow.TryCreate();
        }
        return _kwin;
    }

    /// <summary>Only KWin has something to wait for: the first report of a script that was just loaded.</summary>
    private string? FrontAppWait(TimeSpan limit) => _kwin?.Current(limit) is { Length: > 0 } front ? front : null;

    private string? FrontAppOs()
    {
        // macOS: System Events, same Accessibility permission as sending keys. Linux: xdotool on X11; under Wayland
        // KDE Plasma's KWin tells (a script loaded only while a rule asks); other Wayland desktops have no
        // desktop-wide frontmost-app query, so the rule simply stays off.
        if (OperatingSystem.IsMacOS())
            return Sh.Run("osascript", "-e", "tell application \"System Events\" to get name of first process whose frontmost is true")?.Trim() is { Length: > 0 } app ? app : null;
        if (Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is null)
            return Sh.Run("xdotool", "getactivewindow", "getwindowclassname")?.Trim() is { Length: > 0 } cls ? cls : null;
        return KWin()?.Current() is { Length: > 0 } front ? front : null;
    }

    public void Dispose() => _kwin?.Dispose(); // unloads the KWin script when the agent stops
#endif
}
