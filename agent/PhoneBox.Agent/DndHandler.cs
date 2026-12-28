using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

/// <summary>
/// Do-not-disturb for the computer the agent runs on. Each desktop keeps its own switch: GNOME's
/// notification-banner setting, KDE's "toggle do not disturb" shortcut, XFCE's notification daemon,
/// Windows' focus assist, the Mac's focus modes. The handler follows the platform's own switch and
/// never pretends a platform has one when it does not: what the platform answers, the widget shows.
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

    /// <summary>The platform's do-not-disturb switch, by name: "gnome", "kde", "xfce", "windows", "macos";
    /// null when the platform offers no command-line switch the agent can reach.</summary>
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
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return "windows";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return "macos";
        // Linux and the BSDs: the desktop names itself when the session says; else the tools decide
        var desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "";
        if (desktop.Contains("GNOME", StringComparison.OrdinalIgnoreCase)) return "gnome";
        if (desktop.Contains("KDE", StringComparison.OrdinalIgnoreCase) || desktop.Contains("PLASMA", StringComparison.OrdinalIgnoreCase)) return "kde";
        if (desktop.Contains("XFCE", StringComparison.OrdinalIgnoreCase)) return "xfce";
        if (Which("gsettings") is not null
            && Run(2000, "gsettings", "get", "org.gnome.desktop.notifications", "show-banners") is not null) return "gnome";
        if (Which("qdbus") is not null || Which("dbus-send") is not null) return "kde";
        return null;
    }

    /// <summary>Whether the platform has a switch the agent can reach: GNOME's banners setting and KDE's
    /// shortcut flip do; XFCE, Windows and macOS have no command-line one the agent can use.</summary>
    public static bool HasSwitch() => Platform() is "gnome" or "kde";

    /// <summary>The current state when the platform can say: true = do not disturb on. Null when it cannot
    /// (KDE's switch is a shortcut flip that answers no query), and for the platforms without a switch.</summary>
    public static bool? State()
    {
        if (Platform() != "gnome") return null;
        var value = Run(2000, "gsettings", "get", "org.gnome.desktop.notifications", "show-banners");
        // show-banners false silences the banners: do not disturb on
        return value?.Trim() switch { "false" => true, "true" => false, _ => null };
    }

    /// <summary>Flip the platform's switch as the platform does it: GNOME sets the state it just read,
    /// KDE flips its shortcut. Null when the platform has no switch the agent can reach, or when GNOME
    /// would not answer the state it is meant to flip.</summary>
    public static bool? Toggle()
    {
        var platform = Platform();
        if (platform == "gnome")
        {
            var current = State();
            if (current is null) return null; // the platform did not answer; do not guess
            var args = new[] { "set", "org.gnome.desktop.notifications", "show-banners", current.Value ? "true" : "false" };
            return Run(3000, "gsettings", args) is null ? null : !current.Value;
        }
        if (platform == "kde")
        {
            // KDE's switch is a shortcut flip: it takes no on/off, only the flip, and answers no query,
            // so the new state stays unknown and the widget says "tap to toggle"
            var tool = Which("qdbus") is not null ? "qdbus" : "dbus-send";
            var args = tool == "qdbus"
                ? new[] { "org.kde.kglobalaccel", "/component/plasmashell", "invokeShortcut", "toggle do not disturb" }
                : new[] { "--session", "--dest=org.kde.kglobalaccel", "/component/plasmashell", "org.kde.KGlobalAccel.invokeShortcut", "string:toggle do not disturb" };
            return Run(3000, tool, args) is null ? null : false; // flipped; the desktop now holds the other state, unknown to us
        }
        return null; // xfce, windows, macos: no command-line switch the agent can reach
    }
}