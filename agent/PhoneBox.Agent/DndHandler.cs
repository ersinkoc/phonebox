using System.Runtime.InteropServices;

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

    private static string? Run(int timeoutMs, string tool, params string[] args)
    {
        if (TestRun is not null) return TestRun(timeoutMs, tool, args);
#if WINDOWS
        return null;
#else
        return Sh.RunWithTimeout(timeoutMs, tool, args);
#endif
    }

    /// <summary>The desktop's do-not-disturb switch, by name: "gnome" or "kde"; null when the platform
    /// offers no command-line switch the agent can reach (XFCE, Windows and macOS have none).</summary>
    public static string? Platform()
    {
        if (TestDetect is not null) return TestDetect();
        lock (typeof(DndHandler))
        {
            if (_platform is null) _platform = Detect();
            return _platform;
        }
    }

    private static string? Detect()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return null;
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return null;
        // Linux and the BSDs: the desktop names itself when the session says; else the tools decide
        var desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "";
        if (desktop.Contains("GNOME", StringComparison.OrdinalIgnoreCase)) return "gnome";
        if (desktop.Contains("KDE", StringComparison.OrdinalIgnoreCase) || desktop.Contains("PLASMA", StringComparison.OrdinalIgnoreCase)) return "kde";
        if (Which("gsettings") is not null
            && Run(2000, "gsettings", "get", "org.gnome.desktop.notifications", "show-banners") is not null) return "gnome";
        if (Dbus() is not null) return "kde";
        return null;
    }

    /// <summary>Whether the platform has a switch the agent can reach: GNOME's banners setting and KDE's
    /// shortcut flip do. The settings page offers the binding kind only when this is true.</summary>
    public static bool HasSwitch() => Platform() is "gnome" or "kde";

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
    private static bool? KdeInhibited()
    {
        var tool = Dbus();
        if (tool is null) return null;
        var args = tool == "dbus-send"
            ? new[] { "--print-reply", "--session", "--dest=org.freedesktop.Notifications", "/org/freedesktop/Notifications", "org.freedesktop.DBus.Properties.Get", "string:org.freedesktop.Notifications", "string:Inhibited" }
            : new[] { "org.freedesktop.Notifications", "/org/freedesktop/Notifications", "org.freedesktop.DBus.Properties.Get", "org.freedesktop.Notifications", "Inhibited" };
        var output = Run(2000, tool, args);
        return output is null ? null : output.Contains("true", StringComparison.OrdinalIgnoreCase) ? true
            : output.Contains("false", StringComparison.OrdinalIgnoreCase) ? false : null;
    }

    /// <summary>The current state when the platform can say: true = do not disturb on. GNOME answers
    /// through its banners setting; KDE through Plasma's Inhibited property; null whenever neither
    /// answers, so the deck never claims a state it has not seen.</summary>
    public static bool? State()
    {
        switch (Platform())
        {
            case "gnome":
                var value = Run(2000, "gsettings", "get", "org.gnome.desktop.notifications", "show-banners");
                // show-banners false silences the banners: do not disturb on
                return value?.Trim() switch { "false" => true, "true" => false, _ => null };
            case "kde":
                return KdeInhibited();
            default:
                return null;
        }
    }

    /// <summary>Flip the platform's switch as the platform does it and report the state that follows:
    /// GNOME sets the state it just read; KDE flips its shortcut and then reads Inhibited back, so a
    /// flip that worked never reads as "now off" out of thin air. Null when the platform has no switch,
    /// when the flip did not happen, or when the state after a KDE flip cannot be read.</summary>
    public static bool? Toggle()
    {
        switch (Platform())
        {
            case "gnome":
                var current = State();
                if (current is null) return null; // the platform did not answer; do not guess
                var args = new[] { "set", "org.gnome.desktop.notifications", "show-banners", current.Value ? "true" : "false" };
                return Run(3000, "gsettings", args) is null ? null : !current.Value;
            case "kde":
                // KDE's switch is a shortcut flip: it takes no on/off, only the flip. A component's
                // methods live in org.kde.kglobalaccel.Component — not in the KGlobalAccel interface
                // name the old dbus-send line used.
                var tool = Dbus();
                if (tool is null) return null;
                var flip = tool == "dbus-send"
                    ? new[] { "--session", "--dest=org.kde.kglobalaccel", "/component/plasmashell", "org.kde.kglobalaccel.Component.invokeShortcut", "string:toggle do not disturb" }
                    : new[] { "org.kde.kglobalaccel", "/component/plasmashell", "org.kde.kglobalaccel.Component.invokeShortcut", "toggle do not disturb" };
                if (Run(3000, tool, flip) is null) return null; // the desktop did not take the flip
                return KdeInhibited(); // the state that follows, read back rather than assumed
            default:
                return null; // xfce, windows, macos: no command-line switch the agent can reach
        }
    }
}