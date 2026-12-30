using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PhoneBox.Agent;

/// <summary>
/// The Call coach's OpenAI-compatible speech server, which turns the call's sound into text
/// (<c>/v1/audio/transcriptions</c>). Off while its address is empty. An address outside this computer and its network is used only with <see cref="AllowOnline"/>. The
/// key is write-only, like the Ollama one.
/// </summary>
public sealed class CoachConfig
{
    [JsonConverter(typeof(LenientStringJsonConverter))] public string SpeechUrl { get; set; } = "";
    [JsonConverter(typeof(LenientStringJsonConverter))] public string SpeechModel { get; set; } = "";
    public string? SpeechKey { get; set; }
    /// <summary>Whether a server on the internet may be used: it then gets the other people's voices.</summary>
    public bool AllowOnline { get; set; }

    internal static CoachConfig Normalized(CoachConfig? c)
    {
        c ??= new();
        c.SpeechUrl = CleanUrl(c.SpeechUrl);
        c.SpeechModel = Short(c.SpeechModel) ?? "";
        c.SpeechKey = Short(c.SpeechKey, 1000);
        return c;
    }

    /// <summary>An http(s) address without a query; plain http only to this computer or its network, as for Gitea: the
    /// call's sound and the key would cross the internet in the clear.</summary>
    internal static string CleanUrl(string? url)
    {
        var clean = ConfigStore.NormalizeLlamaSwapUrl(url);
        return clean.Length > 0 && Uri.TryCreate(clean, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || !IsOnline(clean)) ? clean : "";
    }

    /// <summary>Whether the address is outside this computer and its network.</summary>
    internal static bool IsOnline(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && !GiteaConfig.LocalAddress(u.Host.Trim('[', ']'));

    private static string? Short(string? s, int max = 200) => string.IsNullOrWhiteSpace(s) ? null : s.Trim() is var t && t.Length > max ? t[..max] : t;

    /// <summary>The settings page's copy: "speechKeySet" instead of the key.</summary>
    internal static void Redact(JsonObject config)
    {
        if (config["coach"] is not JsonObject coach) return;
        var set = coach["speechKey"] is JsonValue v && v.TryGetValue<string>(out var k) && k.Length > 0;
        coach.Remove("speechKey");
        coach["speechKeySet"] = set;
    }

    /// <summary>A save without a key keeps the stored one, but only for the address it was saved for; "" clears it.</summary>
    internal static bool KeepKey(AgentConfig? proposed, CoachConfig stored)
    {
        if (proposed?.Coach is not { SpeechKey: null } coach || stored.SpeechKey is null || CleanUrl(coach.SpeechUrl) != stored.SpeechUrl) return false;
        coach.SpeechKey = stored.SpeechKey;
        return true;
    }
}
