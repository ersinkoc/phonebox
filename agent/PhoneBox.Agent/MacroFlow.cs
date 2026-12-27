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
/// </summary>
internal static class MacroFlow
{
    internal enum Word { None, If, Else, EndIf }

    /// <summary>Tests decide which programs "run" instead of asking the computer.</summary>
    internal static Func<string, bool>? TestRunning;

    /// <summary>
    /// What a step is for the flow. "else" and "endif" stand alone (the colon is optional); a bare "end" is not one,
    /// since End is a key a macro can press.
    /// </summary>
    internal static Word Classify(string step, out string condition)
    {
        condition = "";
        var text = step.Trim();
        var word = text.TrimEnd(':').Trim().ToLowerInvariant();
        if (word == "else") return Word.Else;
        if (word == "endif") return Word.EndIf;
        if (text.StartsWith("if:", StringComparison.OrdinalIgnoreCase)) { condition = text[3..].Trim(); return Word.If; }
        return Word.None;
    }

    /// <summary>
    /// Checks this macro's if / else / endif structure and conditions before any of its own steps run, so a typo cannot
    /// leave it half done. A macro that a <c>shortcut:</c> step runs is checked when that step runs, so a typo in it
    /// shows only after the steps of the macro that called it.
    /// </summary>
    internal static void Check(IEnumerable<string> steps, AgentConfig? cfg = null)
    {
        var open = new Stack<(int Step, bool Else)>(); // one entry per open if: its step, and whether its else has been seen
        var n = 0;
        foreach (var step in steps)
        {
            n++;
            switch (Classify(step, out var condition))
            {
                case Word.If:
                    CheckCondition(condition, n, cfg);
                    open.Push((n, false));
                    break;
                case Word.Else:
                    if (open.Count == 0) throw new InvalidOperationException($"step {n}: else without a matching if:");
                    var opened = open.Pop();
                    if (opened.Else) throw new InvalidOperationException($"step {n}: a second else for the same if:");
                    open.Push(opened with { Else = true });
                    break;
                case Word.EndIf:
                    if (open.Count == 0) throw new InvalidOperationException($"step {n}: endif without a matching if:");
                    open.Pop();
                    break;
            }
        }
        if (open.TryPeek(out var last)) throw new InvalidOperationException($"step {last.Step}: this if: has no endif");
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

    /// <summary>What is wrong with a macro's if / else / endif, naming the step, or null.</summary>
    internal static string? Problem(Shortcut s, AgentConfig cfg)
    {
        if (s.Cmd != "builtin:macro") return null;
        try { Check(s.Steps ?? [], cfg); return null; }
        catch (InvalidOperationException ex) { return ex.Message; }
    }

    /// <summary>
    /// Whether a macro that can be run asks for the microphone or the camera: its key is on an enabled page, a rule runs it,
    /// or such a key leads to it (a folder, a long press, a cycle, another macro). Any other macro reads them when it runs.
    /// </summary>
    internal static (bool Mic, bool Camera) Reads(AgentConfig cfg)
    {
        var asking = cfg.Shortcuts.Where(s => s.Cmd == "builtin:macro").Select(s => (s.Id, Asks: (s.Steps ?? [])
            .Select(step => Classify(step, out var c) == Word.If ? Split(c).Name : "").ToList())).Where(m => m.Asks.Contains("mic") || m.Asks.Contains("camera")).ToList();
        if (asking.Count == 0) return default;
        var known = cfg.Shortcuts.GroupBy(s => s.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var reached = new HashSet<string>(StringComparer.Ordinal);
        var next = new Stack<string>(cfg.Rules.Where(r => r.Enabled && r.Then == "shortcut" && r.Shortcut is not null).Select(r => r.Shortcut!));
        foreach (var w in cfg.Widgets(enabledPagesOnly: true))
        {
            // only the options that hold keys: other text (a label, a page of HTML) can be the same as a key's id by chance
            if (w.Type is "shortcuts" or "steam-library" || DeckPads.ContainsKey(w.Type))
            {
                var ids = w.Opt(w.Type == "steam-library" ? "games" : "ids") is { ValueKind: JsonValueKind.Array } list
                    ? list.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!).ToList() : [];
                // without a choice the grid and the pads show every key, a pad only those of its kind
                var all = ids.Count == 0 && w.Type != "steam-library";
                if (!DeckPads.TryGetValue(w.Type, out var kind))
                    foreach (var id in all ? [.. known.Keys] : ids) next.Push(id);
                else // a pad also shows the Control Deck's own controls, so its choice names a key as shortcut:<id>
                    foreach (var (id, key) in known)
                        if (ControlDeck.ShortcutKind(key) == kind && (all || ids.Contains("shortcut:" + id))) next.Push(id);
            }
            else if (w.Type == "button" && cfg.Shortcuts.Count > 0)
                next.Push(w.Str("id") is { } id && known.ContainsKey(id) ? id : cfg.Shortcuts[0].Id); // as the phone does
        }
        while (next.TryPop(out var id))
        {
            if (!known.TryGetValue(id, out var s) || !reached.Add(id)) continue;
            if (s.LongPress is { } hold) next.Push(hold);
            foreach (var other in s.Folder ?? []) next.Push(other);
            if (s.Cmd == "builtin:cycle") foreach (var other in s.Cycle ?? []) next.Push(other);
            if (s.Cmd == "builtin:macro") foreach (var other in (s.Steps ?? []).Select(ChargeGuard.MacroTarget).OfType<string>()) next.Push(other);
        }
        var used = asking.Where(m => reached.Contains(m.Id)).ToList();
        return (used.Any(m => m.Asks.Contains("mic")), used.Any(m => m.Asks.Contains("camera")));
    }

    /// <summary>The Control Deck pads whose keys can run a macro, and the kind of key they show (<c>groups</c> in
    /// controls.js): a macro itself, or a key such as a cycle that can lead to one.</summary>
    private static readonly Dictionary<string, string> DeckPads = new()
    {
        ["macro-pad"] = "macro", ["focus-profile"] = "macro", ["meeting-profile"] = "macro", ["app-dock"] = "shortcut", ["script-pad"] = "shortcut",
    };

    private static string ProgramName(string program) => program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? program[..^4].Trim() : program;

    private static bool Running(string program)
    {
        if (TestRunning is { } t) return t(program);
        var found = Process.GetProcessesByName(ProgramName(program));
        try { return found.Length > 0; }
        finally { foreach (var p in found) p.Dispose(); }
    }
}
