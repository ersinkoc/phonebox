using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Http;
using PhoneBox.Agent;
using Xunit;

/// <summary>The keys and tokens that only the desktop settings page gets back, and that a save without them keeps.</summary>
public class SettingsSecretsTests
{
    private const string Full = """
        {
          "lan": { "enabled": true, "token": "secret-1", "webhookToken": "secret-2" },
          "controls": { "spotifyToken": "secret-7", "spotifyRefreshToken": "secret-8" },
          "photos": { "folder": "/Users/me/Pictures" }
        }
        """;

    private static AgentConfig Read(string json) => JsonSerializer.Deserialize<AgentConfig>(json, ConfigStore.ReadOpts)!;
    private static JsonObject Json(AgentConfig c) => JsonSerializer.SerializeToNode(c, ConfigStore.WriteOpts)!.AsObject();

    private static string Redacted()
    {
        var json = Json(Read(Full));
        SettingsSecrets.Redact(json);
        return json.ToJsonString(ConfigStore.WriteOpts);
    }

    [Fact]
    public void RedactLeavesNoSecretAndKeepsTheRest()
    {
        Assert.Contains("secret-8", Json(Read(Full)).ToJsonString());
        var redacted = Redacted();
        Assert.DoesNotContain("secret-", redacted);
        Assert.Contains("/Users/me/Pictures", redacted);
    }

    [Fact]
    public void ARedactedCopySavedBackKeepsEverySecret()
    {
        var body = Redacted();
        var proposed = Read(body);
        Assert.True(SettingsSecrets.Keep(proposed, Read(Full), body));
        Assert.Equal(Json(Read(Full)).ToJsonString(), Json(proposed).ToJsonString());
    }

    [Fact]
    public void AnEmptySecretClearsIt()
    {
        var body = Full;
        for (var i = 8; i >= 1; i--) body = body.Replace($"\"secret-{i}\"", "\"\"");
        var proposed = Read(body);
        Assert.False(SettingsSecrets.Keep(proposed, Read(Full), body));
        Assert.DoesNotContain("secret-", Json(proposed).ToJsonString());
    }

    [Fact]
    public void ANewSecretReplacesTheStoredOne()
    {
        var body = Full.Replace("secret-", "other-");
        var proposed = Read(body);
        Assert.False(SettingsSecrets.Keep(proposed, Read(Full), body));
        Assert.DoesNotContain("secret-", Json(proposed).ToJsonString());
        Assert.Equal("other-8", proposed.Controls.SpotifyRefreshToken);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"lan":null}""")]
    public void MissingSectionsKeepTheWiFiKeys(string body)
    {
        var proposed = Read(body);
        Assert.True(SettingsSecrets.Keep(proposed, Read(Full), body));
        Assert.Equal("secret-1", proposed.Lan.Token);
        Assert.Equal("secret-2", proposed.Lan.WebhookToken);
    }

    // Why Program checks for a shared Wi-Fi and webhook key after Keep, not on the raw body: a redacted copy has no Wi-Fi key,
    // so a webhook key set to the stored Wi-Fi key looks fine until Keep puts the Wi-Fi key back.
    [Fact]
    public void TheSharedKeyCheckSeesTheKeysKeepPutsBack()
    {
        var body = Redacted().Replace("\"lan\": {", "\"lan\": { \"webhookToken\": \"secret-1\",");
        Assert.False(Program.LanKeysShared(body));
        var proposed = Read(body);
        Assert.True(SettingsSecrets.Keep(proposed, Read(Full), body));
        Assert.True(Program.LanKeysShared(System.Text.Json.JsonSerializer.Serialize(proposed, ConfigStore.WriteOpts)));
    }

    [Fact]
    public void InvalidJsonKeepsNothing() => Assert.False(SettingsSecrets.Keep(null, Read(Full), "not json"));

    [Theory]
    [InlineData(true, "same-origin", "cors", "empty", true)]
    [InlineData(false, "same-origin", "cors", "empty", false)]
    [InlineData(true, null, null, null, false)]
    [InlineData(true, "same-origin", "navigate", "document", false)]
    [InlineData(true, "cross-site", "cors", "empty", false)]
    public void OnlyTheSettingsPageGetsSecrets(bool localPort, string? site, string? mode, string? dest, bool expected)
    {
        var headers = new HeaderDictionary();
        if (site is not null) headers["Sec-Fetch-Site"] = site;
        if (mode is not null) headers["Sec-Fetch-Mode"] = mode;
        if (dest is not null) headers["Sec-Fetch-Dest"] = dest;
        Assert.Equal(expected, SettingsSecrets.IsSettingsPage(localPort, headers));
    }
}
