namespace PhoneBox.Agent;

// A rule's "also turn the phone's screen off" (see RuleScreenOff): the phone side of it.
public sealed partial class AdbReverse
{
    /// <summary>
    /// Sends the sleep key to the chosen phone when it is connected over USB and its screen is on. Over Wi-Fi nothing is
    /// sent: a sleeping phone may drop its Wi-Fi, and then nothing could wake it. Returns the ids that took the key.
    /// </summary>
    internal async Task<string[]> SleepLitUsbAsync(CancellationToken ct)
    {
        if (ResolveAdb() is not { } adb) return [];
        List<string> done = [];
        foreach (var d in ChosenUsbPhones())
        {
            if (await AsleepAsync(adb, d, ct) != false) continue; // dark already, or it can't be told: not ours to wake later
            try
            {
                await Adb(adb, ["-s", d, "shell", "input", "keyevent", "KEYCODE_SLEEP"], ct);
                done.Add(StableIdOf(d));
                log.LogInformation("{Device}: phone screen off (rule)", d);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { log.LogWarning(ex, "{Device}: failed to turn the phone screen off", d); }
        }
        return [.. done];
    }

    /// <summary>
    /// Wakes the phones in <paramref name="ids"/> that still sleep, as after the computer's unlock (<see cref="WakeChosenAsync"/>:
    /// a secure lock screen stays and asks). One that somebody has switched on meanwhile is left alone, whatever it shows.
    /// </summary>
    internal async Task<string[]> WakeAsleepAsync(IReadOnlyCollection<string> ids, CancellationToken ct)
    {
        if (ResolveAdb() is not { } adb) return [];
        List<string> done = [];
        foreach (var id in ids)
            if (ChosenPhones().FirstOrDefault(d => StableIdOf(d) == id) is { } device && await AsleepAsync(adb, device, ct) == false) done.Add(id);
            else done.AddRange(await WakeChosenAsync([id], ct));
        return [.. done];
    }

    /// <summary>Whether the computer is locked while the phone's screen follows its lock, so that the unlock wakes the phone.</summary>
    internal bool ComputerLockHoldsPhone(CancellationToken ct) => WindowsSessionState.Locked
        || cfg.Get().Display.FollowComputerLock && (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux()) && ComputerLocked(ct) == true;

    private async Task<bool?> AsleepAsync(string adb, string d, CancellationToken ct)
    {
        try { return Asleep(await Adb(adb, ["-s", d, "shell", "dumpsys", "power"], ct, anyExit: true)); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            log.LogInformation("{Device}: could not read whether the screen is on ({Why})", d, ex.Message);
            return null;
        }
    }

    /// <summary>Reads "mWakefulness=Awake" from a "dumpsys power" dump: true for Asleep and Dozing, null when it isn't there.</summary>
    internal static bool? Asleep(string dump)
    {
        const string key = "mWakefulness=";
        foreach (var line in dump.Split('\n'))
            if (line.Trim() is var text && text.StartsWith(key, StringComparison.Ordinal))
                return text[key.Length..] switch { "Asleep" or "Dozing" => true, "Awake" or "Dreaming" => false, _ => null };
        return null;
    }
}
