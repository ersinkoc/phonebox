using System.Diagnostics;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// The "if" part of a macro: <c>if:running:spotify</c> … <c>else</c> … <c>endif</c>. The steps after an <c>if:</c> run only
/// when its condition holds (and, after <c>else</c>, only when it does not). Blocks nest.
///   running:name   a program with that process name is running (without .exe)
///   muted          the computer's sound is muted
///   on:id          the on / off key with that shortcut id is on
///   push:key       the value pushed to /api/push/key is on (true, 1, "on"); push:key=value, it holds that value
///   app-in-front:name   the app in front has this in its name (several with |)
///   mic, camera         an app uses the microphone, the camera; mic:name, only that app (several with |)
///   time:22:00-07:00    it is between these times
///   obs-recording       OBS records
/// The last ones are read as the rules read them (<see cref="ComputerState"/>); what can't be read does not hold. A leading ! turns a condition around: <c>if:!running:obs64</c>.
/// And <c>repeat:5</c> … <c>endrepeat</c>, which runs the steps in between that many times (MacroFlow.Repeat.cs).
/// </summary>
internal static partial class MacroFlow
{
    internal enum Word { None, If, Else, EndIf, Repeat, EndRepeat }

    /// <summary>Tests decide which programs "run" instead of asking the computer.</summary>
    internal static Func<string, bool>? TestRunning;

    /// <summary>
    /// What a step is for the flow, with an if's condition or a repeat's number. "else", "endif" and "endrepeat" stand alone (the colon is optional); a bare "end" is not one,
    /// since End is a key a macro can press.
    /// </summary>
    internal static Word Classify(string step, out string condition)
    {
        condition = "";
        var text = step.Trim();
        var word = text.TrimEnd(':').Trim().ToLowerInvariant();
        if (word == "else") return Word.Else;
        if (word == "endif") return Word.EndIf;
        if (word == "endrepeat") return Word.EndRepeat;
        if (word == "repeat") return Word.Repeat; // without its number: refused by Check
        if (text.StartsWith("repeat:", StringComparison.OrdinalIgnoreCase)) { condition = text[7..].Trim(); return Word.Repeat; }
        if (text.StartsWith("if:", StringComparison.OrdinalIgnoreCase)) { condition = text[3..].Trim(); return Word.If; }
        return Word.None;
    }

    /// <summary>
    /// Checks this macro's if / else / endif and repeat / endrepeat structure and conditions before any of its own steps run, so a typo cannot
    /// leave it half done. A macro that a <c>shortcut:</c> step runs is checked when that step runs, so a typo in it
    /// shows only after the steps of the macro that called it.
    /// </summary>
    internal static void Check(IEnumerable<string> steps, AgentConfig? cfg = null)
    {
        // one entry per open if: or repeat:, its step, and for an if whether its else has been seen
        var open = new Stack<(int Step, bool Else, bool Repeat)>();
        var n = 0;
        foreach (var step in steps)
        {
            n++;
            switch (Classify(step, out var condition))
            {
                case Word.Repeat:
                    if (RepeatCount(condition) is null) throw new InvalidOperationException($"step {n}: \"repeat:\" needs a number from 1 to {MaxRepeat}");
                    if (open.Any(o => o.Repeat)) throw new InvalidOperationException($"step {n}: a repeat: can't stand inside another one");
                    open.Push((n, false, true));
                    break;
                case Word.EndRepeat:
                    if (!open.Any(o => o.Repeat)) throw new InvalidOperationException($"step {n}: endrepeat without a matching repeat:");
                    if (open.Pop() is { Repeat: false } inner) throw new InvalidOperationException($"step {inner.Step}: this if: has no endif before the endrepeat");
                    break;
                case Word.None when open.Any(o => o.Repeat):
                    if (NotRepeatable(step, cfg) is { } why) throw new InvalidOperationException($"step {n}: {why}");
                    break;
                case Word.If:
                    CheckCondition(condition, n, cfg);
                    open.Push((n, false, false));
                    break;
                case Word.Else:
                    if (open.Count == 0 || open.Peek().Repeat) throw new InvalidOperationException($"step {n}: else without a matching if:");
                    var opened = open.Pop();
                    if (opened.Else) throw new InvalidOperationException($"step {n}: a second else for the same if:");
                    open.Push(opened with { Else = true });
                    break;
                case Word.EndIf:
                    if (open.Count == 0 || open.Peek().Repeat) throw new InvalidOperationException($"step {n}: endif without a matching if:");
                    open.Pop();
                    break;
            }
        }
        if (open.TryPeek(out var last)) throw new InvalidOperationException($"step {last.Step}: this {(last.Repeat ? "repeat: has no endrepeat" : "if: has no endif")}");
    }

    private static (bool Negate, string Name, string Arg) Split(string condition)
    {
        var text = condition.Trim();
        var negate = text.StartsWith('!');
        if (negate) text = text[1..].Trim();
        var i = text.IndexOf(':');
        return i < 0 ? (negate, text.ToLowerInvariant(), "") : (negate, text[..i].Trim().ToLowerInvariant(), text[(i + 1)..].Trim());
    }

    private static void CheckCondition(string condition, int step, AgentConfig? cfg)
    {
        var (_, name, arg) = Split(condition);
        var known = name is "muted" or "running" or "on" or "push" or "app-in-front" or "mic" or "camera" or "time" or "obs-recording";
        if (!known) throw new InvalidOperationException($"step {step}: unknown condition \"{condition}\" (use running:, muted, on:, push:, app-in-front:, mic, camera, time: or obs-recording, with ! in front to turn it around)");
        if (name is "muted" or "obs-recording" && arg.Length > 0) throw new InvalidOperationException($"step {step}: \"{name}\" takes no value");
        if (name is not ("muted" or "obs-recording" or "mic" or "camera") && arg.Length == 0) throw new InvalidOperationException($"step {step}: \"{name}:\" needs a value");
        // ".exe" alone is no program name: an empty name matches every process on Linux
        if (name == "running" && ProgramName(arg).Length == 0) throw new InvalidOperationException($"step {step}: \"running:\" needs a program name");
        if (name == "time" && !RuleEngine.ValidWindow(arg)) throw new InvalidOperationException($"step {step}: \"time:\" needs times such as 22:00-07:00");
        // only that the key exists, not its state; a condition in a block that will be skipped is checked too
        if (name == "on" && cfg is not null && !cfg.Shortcuts.Any(s => s.Id == arg)) throw new InvalidOperationException($"step {step}: no such shortcut: {arg}");
    }

    internal static bool Evaluate(string condition, AgentConfig? cfg, PushStore? push, AudioControl? audio, ComputerState? computer = null)
    {
        var (negate, name, arg) = Split(condition);
        var holds = name switch
        {
            "running" => Running(arg),
            "muted" => audio?.Snapshot()?.Muted == true,
            "on" => cfg?.Shortcuts.FirstOrDefault(s => s.Id == arg) is { } other
                ? Shortcuts.State(other, push, audio) == true
                : throw new InvalidOperationException($"no such shortcut: {arg}"),
            "push" => Shortcuts.PushIsOn(push, arg),
            "app-in-front" => computer?.FrontApp(once: true) is { } front && Names(arg, front),
            "mic" => computer?.MicApps(once: true)?.Any(a => arg.Length == 0 || Names(arg, a)) == true,
            "camera" => computer?.CameraApps(once: true)?.Any(a => arg.Length == 0 || Names(arg, a)) == true,
            "time" => RuleEngine.InWindow(arg, DateTime.Now.TimeOfDay),
            "obs-recording" => computer?.ObsRecording == true,
            _ => throw new InvalidOperationException($"unknown condition \"{condition}\""),
        };
        return holds != negate;
    }

    private static bool Names(string arg, string app) => RuleEngine.RuleNames(arg).Any(n => app.Contains(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>What is wrong with a macro's if / else / endif or repeat / endrepeat, naming the step, or null.</summary>
    internal static string? Problem(Shortcut s, AgentConfig cfg)
    {
        if (s.Cmd != "builtin:macro") return null;
        try { Check(s.Steps ?? [], cfg); return null; }
        catch (InvalidOperationException ex) { return ex.Message; }
    }

    /// <summary>
    /// Whether a macro that can be run asks for the microphone or the camera: its key is on an enabled page, a rule runs it,
    /// or such a key leads to it (a folder, a long press, a double tap, a cycle, another macro). Any other macro reads them when it runs. One with a mistake in it
    /// never runs, so it asks for nothing and leads nowhere, and neither does one too many calls away.
    /// </summary>
    internal static (bool Mic, bool Camera) Reads(AgentConfig cfg)
    {
        var asking = cfg.Shortcuts.Where(s => s.Cmd == "builtin:macro" && Problem(s, cfg) is null).Select(s => (s.Id, Asks: (s.Steps ?? [])
            .Select(step => Classify(step, out var c) == Word.If ? Split(c).Name : "").ToList())).Where(m => m.Asks.Contains("mic") || m.Asks.Contains("camera")).ToList();
        if (asking.Count == 0) return default;
        var known = cfg.Shortcuts.GroupBy(s => s.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        // a key on a page can also be held, tapped twice or opened as a folder; what a rule, a pad, a cycle or a macro starts only runs
        var reached = new HashSet<(string Id, bool Key, int Depth)>();
        var next = new Stack<(string Id, bool Key, int Depth)>(cfg.Rules.Where(r => r.Enabled && r.Then == "shortcut" && r.Shortcut is not null).Select(r => (r.Shortcut!, false, 0)));
        foreach (var w in cfg.Widgets(enabledPagesOnly: true))
        {
            // only the options that hold keys: other text (a label, a page of HTML) can be the same as a key's id by chance
            if (w.Type is "shortcuts" or "steam-library")
            {
                var ids = w.Strings(w.Type == "shortcuts" ? "ids" : "games");
                // without a choice the grid shows every key
                foreach (var id in w.Type == "shortcuts" && !w.HasChoice("ids") ? [.. known.Keys] : ids) next.Push((id, w.Type == "shortcuts", 0)); // a game's tile only runs
            }
            else if (w.Type == "button" && cfg.Shortcuts.Count > 0)
                next.Push((w.Str("id") is { } id && known.ContainsKey(id) ? id : cfg.Shortcuts[0].Id, true, 0)); // as the phone does
            else
                foreach (var id in ControlDeck.ShortcutsOn(cfg, w)) next.Push((id, false, 0));
        }
        while (next.TryPop(out var at))
        {
            if (!known.TryGetValue(at.Id, out var s) || !reached.Add(at)) continue;
            if (at.Key && s.LongPress is { } hold) next.Push((hold, false, 0));
            if (at.Key && s.DoubleTap is { } twice) next.Push((twice, false, 0));
            if (at.Key) foreach (var other in s.Folder ?? []) next.Push((other, true, 0));
            if (at.Depth == Shortcuts.MaxDepth) continue; // what it would start is refused
            if (s.Cmd == "builtin:cycle") foreach (var other in s.Cycle ?? []) next.Push((other, false, at.Depth + 1));
            if (s.Cmd == "builtin:macro" && Problem(s, cfg) is null) foreach (var other in (s.Steps ?? []).Select(ChargeGuard.MacroTarget).OfType<string>()) next.Push((other, false, at.Depth + 1));
        }
        var run = reached.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var used = asking.Where(m => run.Contains(m.Id)).ToList();
        return (used.Any(m => m.Asks.Contains("mic")), used.Any(m => m.Asks.Contains("camera")));
    }

    private static string ProgramName(string program) => program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? program[..^4].Trim() : program;

    private static bool Running(string program)
    {
        if (TestRunning is { } t) return t(program);
        var found = Process.GetProcessesByName(ProgramName(program));
        try { return found.Length > 0; }
        finally { foreach (var p in found) p.Dispose(); }
    }
}
