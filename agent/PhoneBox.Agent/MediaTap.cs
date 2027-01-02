namespace PhoneBox.Agent;
/// <summary>
/// Now playing's Tap action (#2948): the phone taps the track title and sends only which widget it tapped, and the
/// agent runs the shortcut that widget's "Tap action" option names (the integration is a shortcut defined on this
/// computer, like a key or a rule). Off by default, and off when that shortcut no longer exists: the widget must be on
/// an enabled page this phone shows, so hiding or removing it turns the action off like every other control of the
/// computer (CONTRIBUTING.md).
/// </summary>
public static class MediaTap
{
    /// <summary>The shortcut a Now playing widget's title tap runs, or null when it names none or that shortcut is gone.</summary>
    public static string? ShortcutId(AgentConfig c, string? deviceId, string? key) =>
        PanelWidgets.Find(c, deviceId, key, "media")?.Str("tapAction") is { Length: > 0 } id
        && c.Shortcuts.Any(s => s.Id == id) ? id : null;
}
