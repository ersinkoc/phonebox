using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// Matches spoken phrases from the Voice macros widget against configured <see cref="VoiceMacro"/> entries,
/// limited strictly to the widget's allowed shortcut IDs and executed via <see cref="Shortcuts.Run"/>.
/// </summary>
public sealed class VoiceMacros(ConfigStore config, PushStore push, AudioControl audio, ILogger<VoiceMacros> log)
{
    public const string WidgetType = "voice";
    public const int MaxChars = 1000;

    public (int Status, string? Error, bool ConfirmRequired, string? Label) TryExecute(
        string? deviceId, string? widget, string? text, bool confirmed = false)
    {
        var cfg = config.Get();
        var w = PanelWidgets.Find(cfg, deviceId, widget, WidgetType);
        if (w is null)
            return (404, "this voice widget isn't on an enabled page of this phone", false, null);

        if (w.Bool("control") != true)
            return (403, "voice macros are off for this widget", false, null);

        if ((text ?? "").Length > MaxChars * 2)
            return (413, "the text is too long", false, null);

        var raw = Dictation.Clean(text).Trim();
        if (raw.Length == 0)
            return (400, "nothing was spoken", false, null);

        var allowed = AllowedShortcutIds(w);
        if (allowed.Count == 0)
            return (403, "no shortcuts are allowed on this voice widget", false, null);

        var macro = cfg.VoiceMacros.FirstOrDefault(m =>
            !string.IsNullOrWhiteSpace(m.Phrase) &&
            !string.IsNullOrWhiteSpace(m.ShortcutId) &&
            allowed.Contains(m.ShortcutId) &&
            raw.Equals(m.Phrase.Trim(), StringComparison.OrdinalIgnoreCase));

        if (macro is null)
            return (404, "no matching voice macro", false, null);

        var sc = cfg.Shortcuts.FirstOrDefault(s => s.Id == macro.ShortcutId);
        if (sc is null)
            return (404, "the configured shortcut no longer exists", false, null);

        var label = string.IsNullOrWhiteSpace(sc.Label) ? sc.Id : sc.Label;
        if (w.Bool("confirm") != false && !confirmed)
            return (200, null, true, label);

        var err = Shortcuts.Run(cfg, sc.Id, log, push, audio);
        if (err is not null)
            return (500, Program.HintOrGeneric(err), false, null);

        return (200, null, false, label);
    }

    private static HashSet<string> AllowedShortcutIds(WidgetConfig w)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (w.Opt("ids") is not { ValueKind: JsonValueKind.Array } arr) return ids;
        foreach (var item in arr.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } id)
                ids.Add(id);
        }
        return ids;
    }
}
