using System.Globalization;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// The "repeat" part of a macro: <c>repeat:5</c> … <c>endrepeat</c> runs the steps in between that many times. It is kept
/// small on purpose: one level, at most <see cref="MaxRepeat"/> times, a limit on the time of the whole macro, one run at
/// a time, and nothing inside that switches power, locks the computer or puts it to sleep.
/// </summary>
internal static partial class MacroFlow
{
    internal const int MaxRepeat = 50;

    /// <summary>How long a macro that repeats may run, with everything it calls. A test makes it shorter.</summary>
    internal static int MaxRepeatMs = 30_000;

    /// <summary>The number of a repeat: step, or null when it is none from 1 to <see cref="MaxRepeat"/>.</summary>
    internal static int? RepeatCount(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= MaxRepeat ? n : null;

    /// <summary>Whether this macro repeats steps, itself or in a macro it calls: such a one has a time limit and runs once at a time.</summary>
    internal static bool Repeats(Shortcut macro, AgentConfig? cfg) =>
        Find(macro, cfg, s => s.Cmd == "builtin:macro" && HasRepeat(s) ? "" : null, [], 0) is not null;

    private static bool HasRepeat(Shortcut s) => (s.Steps ?? []).Any(step => Classify(step, out _) == Word.Repeat);

    /// <summary>Why this step can't stand inside a repeat:, or null. A key it runs is looked into, through macros and cycles.</summary>
    private static string? NotRepeatable(string step, AgentConfig? cfg)
    {
        if (LockKeys(step)) return "keys that lock the computer can't be repeated";
        if (ChargeGuard.MacroTarget(step) is not { } id || cfg?.Shortcuts.FirstOrDefault(s => s.Id == id) is not { } target) return null;
        return Find(target, cfg, s =>
            s.Cmd == "builtin:macro" && HasRepeat(s) ? $"'{s.Label}' repeats steps itself, and a repeat: can't stand inside another one"
            : SwitchesPower(s, cfg) ? $"'{s.Label}' switches power, locks the computer or puts it to sleep, which can't be repeated" : null, [], 0);
    }

    /// <summary>The first answer of <paramref name="ask"/> for a key or one it runs, as far as a macro may call others.</summary>
    private static string? Find(Shortcut sc, AgentConfig? cfg, Func<Shortcut, string?> ask, Dictionary<string, int> seen, int depth)
    {
        // a deeper visit can stop at the limit before reaching a key, so a shorter way there is still followed
        if (depth > Shortcuts.MaxDepth + 1 || (seen.TryGetValue(sc.Id, out var at) && at <= depth)) return null;
        seen[sc.Id] = depth;
        if (ask(sc) is { } found) return found;
        var targets = sc.Cmd == "builtin:macro" ? (sc.Steps ?? []).Select(ChargeGuard.MacroTarget).OfType<string>() : sc.Cmd == "builtin:cycle" ? sc.Cycle ?? [] : [];
        foreach (var id in targets)
            if (cfg?.Shortcuts.FirstOrDefault(s => s.Id == id) is { } next && Find(next, cfg, ask, seen, depth + 1) is { } deeper) return deeper;
        return null;
    }

    /// <summary>
    /// A key that switches power, locks or puts to sleep: the built-in ones, battery care's two keys, and the usual
    /// commands of the three systems. What a script of the user's own does can't be seen here; the guide says so.
    /// </summary>
    private static bool SwitchesPower(Shortcut s, AgentConfig cfg) =>
        cfg.Charge.Method == "shortcuts" && s.Id.Length > 0 && (s.Id == cfg.Charge.OnShortcut || s.Id == cfg.Charge.OffShortcut)
        || PowerCommand(s.Cmd, s.Args) || s.Toggle && PowerCommand(s.OffCmd ?? s.Cmd, s.OffArgs)
        || s.Cmd == "builtin:macro" && (s.Steps ?? []).Any(LockKeys);

    private static bool PowerCommand(string? cmd, string? args) => cmd?.Trim().ToLowerInvariant() switch
    {
        null or "" => false,
        "builtin:lock" or "builtin:monitor-off" or "builtin:screens" or "builtin:wake" => true,
        "builtin:keys" => LockKeys("keys:" + args),
        var c when c.StartsWith("builtin:", StringComparison.Ordinal) => false,
        var c => PowerWords().IsMatch(c + " " + args),
    };

    [GeneratedRegex(@"(?<![\w-])(shutdown|poweroff|reboot|halt|suspend|hibernate|hybrid-sleep|suspend-then-hibernate|lock-sessions?|lockworkstation|setsuspendstate|sleepnow|displaysleepnow|pmset|hyprlock|swaylock|i3lock|xdg-screensaver|stop-computer|restart-computer)(?![\w-])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PowerWords();

    /// <summary>Win + L (Windows and most Linux desktops) or Ctrl + Cmd + Q (macOS).</summary>
    private static bool LockKeys(string step)
    {
        var i = step.IndexOf(':');
        if (i > 0 && !step[..i].Trim().Equals("keys", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            return KeySender.Parse(step[(i > 0 ? i + 1 : 0)..]).Select(c => c.ToHashSet()) // a key named twice is still one key
                .Any(c => c.SetEquals(["win", "l"]) || c.SetEquals(["win", "ctrl", "q"]));
        }
        catch (ArgumentException) { return false; } // no keys: it says so when it runs
    }

    // ------------------------------------------------------------ one run at a time, for a limited time
    private static readonly HashSet<string> InRun = new(StringComparer.Ordinal);

    /// <summary>When the macro running on this thread has to end; a macro runs on one thread, with everything it calls.</summary>
    [ThreadStatic] private static long? _ends;

    /// <summary>Marks a macro that repeats as running until disposed; null while it already runs.</summary>
    internal static IDisposable? Enter(Shortcut macro)
    {
        lock (InRun) if (!InRun.Add(macro.Id)) return null;
        var outer = _ends;
        _ends ??= Environment.TickCount64 + MaxRepeatMs;
        return new Leave(() => { _ends = outer; lock (InRun) InRun.Remove(macro.Id); });
    }

    /// <summary>The answer for a macro that already runs; a caller that may try again asks <see cref="RunReport"/>, not this text.</summary>
    internal static string Busy(Shortcut macro) => $"'{macro.Label}' is still running";

    private sealed class Leave(Action leave) : IDisposable { public void Dispose() => leave(); }

    /// <summary>Stops a macro past its time; how much of <paramref name="wait"/> (ms) still fits otherwise.</summary>
    internal static int InTime(int wait = 0)
    {
        if (_ends is not { } ends) return wait;
        var left = ends - Environment.TickCount64;
        return left > 0 ? (int)Math.Min(wait, left) : throw OutOfTime();
    }

    /// <summary>How long the macro on this thread may still run (ms), or null when it has no limit.</summary>
    internal static int? Left => _ends is { } ends ? (int)Math.Max(0, ends - Environment.TickCount64) : null;

    internal static InvalidOperationException OutOfTime() => new(string.Create(CultureInfo.InvariantCulture, $"stopped: a macro with a repeat: may run for {MaxRepeatMs / 1000.0:0.#} seconds"));
}

/// <summary>What a run of a shortcut got to, for battery care and rules, which may try a run again.</summary>
public sealed class RunReport
{
    /// <summary>A macro that repeats was still running, the key itself or one it runs.</summary>
    public bool Busy;
    /// <summary>Something was done or tried: keys, a command, a page. Waits and conditions are nothing.</summary>
    public bool Acted;
    /// <summary>Turned away before anything was done, so running it again does nothing twice.</summary>
    public bool NotStarted => Busy && !Acted;
}
