using System.Text.Json.Nodes;

namespace PhoneBox.Agent;

/// <summary>
/// The Task board widget's Todoist account (off by default): a personal API token. It is write-only, like the Jira and
/// Linear tokens: the settings page never gets it back and it never reaches the phone or the log.
/// </summary>
public sealed class TodoistConfig
{
    public bool Enabled { get; set; }
    /// <summary>Settings may write it but never read it.</summary>
    public string? Token { get; set; }

    internal static TodoistConfig Normalized(TodoistConfig? c)
    {
        c ??= new();
        c.Token = string.IsNullOrWhiteSpace(c.Token) ? null : c.Token.Trim();
        return c;
    }

    /// <summary>The settings page's copy: "tokenSet" instead of the token.</summary>
    internal static void Redact(JsonObject config)
    {
        if (config["todoist"] is not JsonObject todoist) return;
        var set = todoist["token"] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0;
        todoist.Remove("token");
        todoist["tokenSet"] = set;
    }

    /// <summary>A save without the token (the page never had it) keeps the stored one; "" clears it.</summary>
    internal static bool KeepSecrets(AgentConfig? proposed, TodoistConfig stored)
    {
        if (proposed?.Todoist is not { Token: null } todoist || stored.Token is null) return false;
        todoist.Token = stored.Token;
        return true;
    }

    /// <summary>Token to use for a local Settings test: a typed token wins, null uses the stored one, "" tests no token.</summary>
    internal static string? TokenForTest(TodoistConfig? sent, TodoistConfig stored) =>
        sent?.Token is null ? stored.Token : (string.IsNullOrWhiteSpace(sent.Token) ? null : sent.Token.Trim());
}
