using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

// The desktop opts in by naming exactly one USB device in its private config directory.
internal sealed class MobilePower
{
    internal const string PathName = "/api/browser/device-power";
    private readonly object gate = new();
    private readonly Dictionary<string, (Guid Token, string Action, string Target, long Until)> pending = new();

    private static bool ValidAction(string action) => action is "wake" or "screen-off" or "lock" or "off";

    internal Guid Prepare(string session, string action, string target, long now)
    {
        if (!ValidAction(action) || target is not ("pc" or "phone" or "both")) return Guid.Empty;
        lock (gate)
        {
            var token = Guid.NewGuid();
            pending[session] = (token, action, target, now + 30000);
            return token;
        }
    }

    internal bool Consume(string session, Guid token, string action, string target, long now)
    {
        lock (gate)
            return pending.Remove(session, out var item) && item.Token == token && item.Action == action
                && item.Target == target && now < item.Until;
    }

    internal static async Task<string?> Apply(string action, string target, Func<Task<string?>> phone, Func<string?> pc)
    {
        if (!ValidAction(action) || target is not ("pc" or "phone" or "both")) return "Invalid command.";
        if (target != "pc" && await phone() is { } error) return error;
        return target == "phone" ? null : pc();
    }

    internal async Task<IResult> Handle(HttpRequest req, string session, string serial, AdbReverse adb)
    {
        var q = req.Query;
        var action = q["action"].ToString();
        var target = q["target"].ToString();
        if (req.Headers["X-PhoneBox-Panel"] != "1" || !OperatingSystem.IsWindows()) return Results.StatusCode(403);
        if (!ValidAction(action) || target is not ("phone" or "pc" or "both")) return Results.BadRequest();
        var now = Environment.TickCount64;
        if (target != "pc" && !adb.DeviceList.Contains(serial))
            return Results.Conflict(new { error = "Connect your Mi MIX 2S to the PC by USB." });
        if (q["step"] == "prepare") return Results.Json(new { token = Prepare(session, action, target, now) });
        if (q["step"] != "confirm" || !Guid.TryParse(req.Headers["X-Power-Confirm"], out var token)
            || !Consume(session, token, action, target, now))
            return Results.Conflict(new { error = "Confirmation expired. Choose the action again." });
        try
        {
            var error = await Apply(action, target, () => Phone(adb, serial, action), () => Computer(action));
            return error == null ? Results.Ok(new { ok = true }) : Results.Conflict(new { error });
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or IOException or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            return Results.Conflict(new { error = "Could not verify the command. Check the devices before trying again." });
        }
    }

    private static async Task<string?> Phone(AdbReverse adb, string serial, string action)
    {
        if (!adb.DeviceList.Contains(serial) || adb.ResolveAdb() is not { } path) return "USB phone unavailable.";
        static ProcessStartInfo AdbStart(string adbPath, params string[] arguments)
        {
            var psi = new ProcessStartInfo(adbPath) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var arg in arguments) psi.ArgumentList.Add(arg);
            return psi;
        }
        if (action == "wake")
        {
            var wake = await ToolProcess.RunAsync(AdbStart(path, "-s", serial, "shell", "input", "keyevent", "KEYCODE_WAKEUP"), TimeSpan.FromSeconds(8), CancellationToken.None);
            _ = await ToolProcess.RunAsync(AdbStart(path, "-s", serial, "shell", "wm", "dismiss-keyguard"), TimeSpan.FromSeconds(5), CancellationToken.None);
            var open = await ToolProcess.RunAsync(AdbStart(path, "-s", serial, "shell", "am", "start", "-n", "net.oxog.phonebox.deskpanel/.MainActivity", "--ez", "agentWake", "true"), TimeSpan.FromSeconds(8), CancellationToken.None);
            return wake.ExitCode == 0 || open.ExitCode == 0 ? null : "Could not wake the phone screen. Check USB connection.";
        }
        string[] args = action is "lock" or "screen-off" ? ["-s", serial, "shell", "input", "keyevent", "KEYCODE_SLEEP"]
            : ["-s", serial, "shell", "svc", "power", "shutdown"];
        var result = await ToolProcess.RunAsync(AdbStart(path, args), TimeSpan.FromSeconds(8), CancellationToken.None);
        if (result.ExitCode == 0 && string.IsNullOrWhiteSpace(result.Error) && string.IsNullOrWhiteSpace(result.Output)) return null;
        return action is "lock" or "screen-off" ? "MIUI refused screen sleep. Check USB debugging (Security settings) on the phone."
            : "Android did not confirm shutdown. Check the phone.";
    }

    [DllImport("user32.dll")]
    private static extern bool LockWorkStation();
    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);
    private static string? Computer(string action)
    {
        if (action == "wake")
        {
            SetThreadExecutionState(0x00000003 /* ES_SYSTEM_REQUIRED | ES_DISPLAY_REQUIRED */);
#if WINDOWS
            Shortcuts.MonitorPower(-1);
            KeySender.NudgeInput();
#endif
            return null;
        }
        if (action == "screen-off")
        {
#if WINDOWS
            Shortcuts.MonitorPower(2);
#endif
            return null;
        }
        if (action == "lock") return LockWorkStation() ? null : "Windows could not lock.";
        using var process = Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "shutdown.exe")) {
            UseShellExecute = false, CreateNoWindow = true, ArgumentList = { "/s", "/t", "0" }
        });
        return process != null && process.WaitForExit(3000) && process.ExitCode == 0 ? null : "Windows did not confirm shutdown.";
    }
}
