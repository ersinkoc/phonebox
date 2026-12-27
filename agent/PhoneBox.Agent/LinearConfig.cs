using System.Text.Json.Nodes;

namespace PhoneBox.Agent;

/// <summary>
/// The Task board widget's Linear account (off by default): a personal API key. It is write-only, like the Jira token: the
/// settings page never gets it back and it never reaches the phone or the log.
/// </summary>
public sealed class LinearConfig
{
    public bool Enabled { get; set; }
    /// <summary>Settings may write it but never read it.</summary>
    public string? ApiKey { get; set; }

    internal static LinearConfig Normalized(LinearConfig? c)
    {
        c ??= new();
        c.ApiKey = string.IsNullOrWhiteSpace(c.ApiKey) ? null : c.ApiKey.Trim();
        return c;
    }

    /// <summary>The settings page's copy: "apiKeySet" instead of the key.</summary>
    internal static void Redact(JsonObject config)
    {
        if (config["linear"] is not JsonObject linear) return;
        var set = linear["apiKey"] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0;
        linear.Remove("apiKey");
        linear["apiKeySet"] = set;
    }

    /// <summary>A save without the key (the page never had it) keeps the stored one; "" clears it.</summary>
    internal static bool KeepSecrets(AgentConfig? proposed, LinearConfig stored)
    {
        if (proposed?.Linear is not { ApiKey: null } linear || stored.ApiKey is null) return false;
        linear.ApiKey = stored.ApiKey;
        return true;
    }
}
