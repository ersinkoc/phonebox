using System.Text.Json;
using System.Text.Json.Nodes;

namespace PhoneBox.Agent;

/// <summary>
/// The keys and tokens in the settings that only the desktop settings page gets back. Every other caller of
/// GET /api/settings gets the settings without them, and a save that leaves them out keeps the stored ones.
/// <para>
/// This keeps secrets out of plain reads (scripts, add-ons, tools that fetch local addresses). It is not a login: a
/// program on this computer can send the page's headers itself, and can save settings. The local port has no password
/// (SECURITY.md). The Slack token is write-only for the page too and are handled on their own.
/// </para>
/// </summary>
internal static class SettingsSecrets
{
    private static readonly (string Section, string Field)[] Fields =
    [
        ("lan", "token"), ("lan", "webhookToken"),
        ("controls", "spotifyToken"), ("controls", "spotifyRefreshToken"),
    ];

    /// <summary>A same-origin fetch by the settings page, as browsers mark it. The phone's proxy and scripts send no such headers.</summary>
    internal static bool IsSettingsPage(bool localPort, IHeaderDictionary headers) =>
        localPort && headers["Sec-Fetch-Site"] == "same-origin" && headers["Sec-Fetch-Mode"] == "cors" && headers["Sec-Fetch-Dest"] == "empty";

    internal static void Redact(JsonObject settings)
    {
        foreach (var (section, field) in Fields)
            if (settings[section] is JsonObject o) o.Remove(field);
    }

    /// <summary>
    /// Puts back the stored secrets that <paramref name="proposed"/> (read from <paramref name="body"/>) leaves out; "" clears
    /// one.
    /// </summary>
    internal static bool Keep(AgentConfig? proposed, AgentConfig stored, string body)
    {
        if (proposed is null) return false;
        var kept = false;
        string? Or(string? value, string? old)
        {
            if (value is not null || string.IsNullOrEmpty(old)) return value;
            kept = true;
            return old;
        }

        proposed.Lan ??= new();
        proposed.Lan.Token = Or(proposed.Lan.Token, stored.Lan.Token);
        proposed.Lan.WebhookToken = Or(proposed.Lan.WebhookToken, stored.Lan.WebhookToken);
        if (proposed.Controls is { } controls && stored.Controls is { } oldControls)
        {
            controls.SpotifyToken = Or(controls.SpotifyToken, oldControls.SpotifyToken);
            controls.SpotifyRefreshToken = Or(controls.SpotifyRefreshToken, oldControls.SpotifyRefreshToken);
        }
        return kept;
    }
}
