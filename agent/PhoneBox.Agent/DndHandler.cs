using System.Runtime.InteropServices;
using System.Threading;

namespace PhoneBox.Agent;

/// <summary>
/// Do-not-disturb for the computer the agent runs on, as the Control Deck's own switch: GNOME's
/// notification-banner setting and KDE's "toggle do not disturb" shortcut. The handler follows the
/// platform's own switch and never pretends a platform has one when it does not: what the platform
/// answers, the deck shows. KDE's switch is a flip that answers no query, so its on/off comes from
/// Plasma's Notifications Inhibited property and stays unknown when that does not answer.
/// </summary>
public static class DndHandler
{
    private static string? _platform;
    private static (long At, bool? Value)? _stateCache; // read and written under _cacheLock, like _flips
    private static int _flips; // a read that began before a flip must not be kept as the state after it
    private const long StateCacheMs = 2000;
    // detection and a flip must not queue behind each other: a flip holds the switch for seconds,
    // and /api/info waits on detection — one lock for each keeps the settings page responsive
    private static readonly Lock _detectLock = new();
    private static readonly Lock _flipLock = new();
    private static readonly Lock _cacheLock = new(); // held only for the assignment, never while a tool runs

    // Test seams (null = the real thing): detection, tool lookup, command execution.
    internal static Func<string?>? TestDetect;
    internal static Func<string, string?>? TestWhich;
    internal static Func<int, string, string[], string?>? TestRun;

    private static string? Which(string tool)
    {
        if (TestWhich is not null) return TestWhich(tool);
#if WINDOWS
        return null; // the Windows build does not carry the Unix tool helpers (Unix/ is excluded there)
#else
        return Sh.Which(tool);
#endif
    }

    private static string? Run(int timeoutMs, CancellationToken ct, string tool, params string[] args)
    {
        if (TestRun is not null) return TestRun(timeoutMs, tool, args);
#if WINDOWS
        return null;
#else
        return Sh.RunWithTimeout(timeoutMs, ct, tool, args);
#endif
    }

    /// <summary>The desktop's do-not-disturb switch, by name: "gnome" or "kde"; null when the platform
    /// offers no command-line switch the agent can reach (XFCE, Windows and macOS have none).</summary>
    public static string? Platform(CancellationToken ct = default)
    {
        if (TestDetect is not null) return TestDetect();
        lock (_detectLock)
        {
            if (_platform is not null) return _platform;
            var found = Detect(ct);
            // a detection that was cancelled must not be remembered as the answer
            if (ct.IsCancellationRequested) return null;
            _platform = found;
            return found;
        }
    }

    private static string? Detect(CancellationToken ct)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return null;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return null;
        return DetectLinux(ct);
    }

    /// <summary>The Linux and BSD half of detection on its own, so the tests can pin it without the
    /// operating-system gate that ends the answer before a fake runner ever sees a call.</summary>
    internal static string? DetectLinux(CancellationToken ct)
    {
        // Linux and the BSDs: the desktop names itself when the session says; else what answers on the bus decides
        var desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "";
        if (desktop.Contains("GNOME", StringComparison.OrdinalIgnoreCase)) return "gnome";
        if (desktop.Contains("KDE", StringComparison.OrdinalIgnoreCase) || desktop.Contains("PLASMA", StringComparison.OrdinalIgnoreCase))
            return OnBus("org.kde.kglobalaccel", ct) ? "kde" : null; // not up yet: asked again next time, null is not remembered
        if (desktop.Length > 0) return null; // another desktop, which said so
        // a readable gsettings key proves nothing: GTK installs that schema on XFCE too, where nothing follows it
        if (Which("gsettings") is not null && OnBus("org.gnome.Shell", ct)) return "gnome";
        if (OnBus("org.kde.kglobalaccel", ct)) return "kde";
        return null;
    }

    /// <summary>Whether a desktop's own service is really on the bus: an installed dbus-send alone does not
    /// make a desktop KDE — XFCE ships one too, and would be offered a binding whose flip could never land.</summary>
    private static bool OnBus(string service, CancellationToken ct)
    {
        var tool = Dbus();
        if (tool is null) return false;
        var args = tool == "dbus-send"
            ? new[] { "--print-reply", "--session", "--dest=org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus.GetNameOwner", "string:" + service }
            : new[] { "org.freedesktop.DBus", "/org/freedesktop/DBus", "org.freedesktop.DBus.GetNameOwner", service };
        var output = Run(2000, ct, tool, args);
        // GetNameOwner answers with the owner's unique name (":1.23"), not the name asked for: a reply
        // that came back means the service is on the bus; an error means nobody owns the name.
        var o = output ?? "";
        return o.Contains("method return", StringComparison.Ordinal) || o.Contains(":1.", StringComparison.Ordinal);
    }

    /// <summary>Whether the platform has a switch the agent can reach: GNOME's banners setting and KDE's
    /// shortcut flip do — and only when the tool that reaches them is installed, so a session that names
    /// a desktop without the tool is not advertised as having a switch. The settings page offers the
    /// binding kind only when this is true.</summary>
    public static bool HasSwitch(CancellationToken ct = default) => Platform(ct) switch
    {
        "gnome" => Which("gsettings") is not null,
        "kde" => Dbus() is not null,
        _ => false,
    };

    /// <summary>The D-Bus tool this machine has: qdbus under any of its names, else dbus-send.</summary>
    private static string? Dbus()
    {
        foreach (var tool in new[] { "qdbus", "qdbus6", "qdbus-qt6" })
            if (Which(tool) is not null) return tool;
        return Which("dbus-send") is not null ? "dbus-send" : null;
    }

    /// <summary>Plasma keeps the do-not-disturb state in the Notifications Inhibited property. Null when
    /// the property does not answer (or the read tool is missing), so the deck says "unknown" instead of
    /// guessing from a flip it made itself.</summary>
    private static bool? KdeInhibited(CancellationToken ct)
    {
        var tool = Dbus();
        if (tool is null) return null;
        var args = tool == "dbus-send"
            ? new[] { "--print-reply", "--session", "--dest=org.freedesktop.Notifications", "/org/freedesktop/Notifications", "org.freedesktop.DBus.Properties.Get", "string:org.freedesktop.Notifications", "string:Inhibited" }
            : new[] { "org.freedesktop.Notifications", "/org/freedesktop/Notifications", "org.freedesktop.DBus.Properties.Get", "org.freedesktop.Notifications", "Inhibited" };
        var output = Run(2000, ct, tool, args);
        return output is null ? null : output.Contains("true", StringComparison.OrdinalIgnoreCase) ? true
            : output.Contains("false", StringComparison.OrdinalIgnoreCase) ? false : null;
    }

    /// <summary>The current state when the platform can say: true = do not disturb on. GNOME answers
    /// through its banners setting; KDE through Plasma's Inhibited property; null whenever neither
    /// answers, so the deck never claims a state it has not seen. Cached for two seconds in real use:
    /// the deck snapshot asks every tick, and the read is a process launch.</summary>
    public static bool? State(CancellationToken ct = default)
    {
        if (TestRun is null)
        {
            int flips;
            lock (_cacheLock)
            {
                if (_stateCache is { } cached && Environment.TickCount64 - cached.At < StateCacheMs) return cached.Value;
                flips = _flips;
            }
            var value = StateCore(ct);
            // the two seconds run from the end of the read, and a cancelled read populates nothing:
            // a timed-out answer must not sit in the cache pretending to be current
            lock (_cacheLock)
                if (!ct.IsCancellationRequested && flips == _flips) _stateCache = (Environment.TickCount64, value);
            return value;
        }
        return StateCore(ct);
    }

    /// <summary>Forgets the state from before a flip, also one that is being read right now.</summary>
    private static void Flipped() { lock (_cacheLock) { _stateCache = null; _flips++; } }

    private static bool? StateCore(CancellationToken ct)
    {
        switch (Platform(ct))
        {
            case "gnome":
                var value = Run(2000, ct, "gsettings", "get", "org.gnome.desktop.notifications", "show-banners");
                // show-banners false silences the banners: do not disturb on
                return value?.Trim() switch { "false" => true, "true" => false, _ => null };
            case "kde":
                return KdeInhibited(ct);
            default:
                return null;
        }
    }

    /// <summary>Flip the platform's switch as the platform does it. Ok says the desktop took the call
    /// (GNOME's set ran, KDE's shortcut reply came back); State is what follows it when the platform can
    /// say — null means executed but unknown (KDE's read-back stayed silent), never a guess. Ok false
    /// means no switch, or the desktop did not answer the call at all.</summary>
    public static (bool Ok, bool? State) Toggle(CancellationToken ct = default)
    {
        switch (Platform(ct))
        {
            case "gnome":
                // the read and the set are one critical section: two taps landing together must not
                // both read the same state and flip to the same side, losing one. A private lock,
                // not the detection's: a flip holds the switch for seconds and /api/info must not
                // queue behind it.
                lock (_flipLock)
                {
                    var current = StateCore(ct); // fresh read, never the two-second cache: a flip must see the state it flips
                    if (current is null) return (false, null); // the platform did not answer; do not guess
                    var args = new[] { "set", "org.gnome.desktop.notifications", "show-banners", current.Value ? "true" : "false" };
                    var done = Run(3000, ct, "gsettings", args);
                    Flipped();
                    return done is null ? (false, null) : (true, !current.Value);
                }
            case "kde":
                // KDE's switch is a shortcut flip: it takes no on/off, only the flip. A component's
                // methods live in org.kde.kglobalaccel.Component — not in the KGlobalAccel interface
                // name the old dbus-send line used. --print-reply makes the call wait for the method's
                // reply, so a flip that failed does not count as taken.
                var tool = Dbus();
                if (tool is null) return (false, null);
                var flip = tool == "dbus-send"
                    ? new[] { "--print-reply", "--session", "--dest=org.kde.kglobalaccel", "/component/plasmashell", "org.kde.kglobalaccel.Component.invokeShortcut", "string:toggle do not disturb" }
                    : new[] { "org.kde.kglobalaccel", "/component/plasmashell", "org.kde.kglobalaccel.Component.invokeShortcut", "toggle do not disturb" };
                var taken = Run(3000, ct, tool, flip);
                Flipped();
                if (taken is null) return (false, null); // the desktop did not answer the flip
                return (true, KdeInhibited(ct)); // the state that follows, read back rather than assumed
            default:
                return (false, null); // xfce, windows, macos: no command-line switch the agent can reach
        }
    }
}