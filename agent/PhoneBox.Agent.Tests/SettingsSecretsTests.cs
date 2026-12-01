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
          "homeAssistant": { "url": "http://ha.local:8123", "token": "secret-3" },
          "obs": { "url": "ws://127.0.0.1:4455", "password": "secret-4" },
          "discord": { "clientId": "1", "clientSecret": "secret-5" },
          "steam": { "apiKey": "secret-6" },
          "controls": { "spotifyToken": "secret-7", "spotifyRefreshToken": "secret-8", "plexUrl": "http://plex.local:32400", "plexToken": "secret-9" },
          "photos": { "immichUrl": "http://immich.local", "immichKey": "secret-10" }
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
        Assert.Contains("secret-10", Json(Read(Full)).ToJsonString());
        var redacted = Redacted();
        Assert.DoesNotContain("secret-", redacted);
        Assert.Contains("ha.local", redacted);
        Assert.Contains("plex.local", redacted);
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
        for (var i = 10; i >= 1; i--) body = body.Replace($"\"secret-{i}\"", "\"\"");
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
        Assert.Equal("other-10", proposed.Photos.ImmichKey);
    }

    [Theory]
    [InlineData("""{"homeAssistant":{"url":"http://elsewhere"}}""")]
    [InlineData("""{"obs":{"url":"ws://elsewhere:4455"}}""")]
    [InlineData("""{"controls":{"plexUrl":"http://elsewhere"}}""")]
    [InlineData("""{"photos":{"immichUrl":"http://elsewhere"}}""")]
    public void ASecretIsNotCarriedToAnotherAddress(string body)
    {
        var proposed = Read(body);
        SettingsSecrets.Keep(proposed, Read(Full), body);
        Assert.True(string.IsNullOrEmpty(proposed.HomeAssistant.Token));
        if (body.Contains("obs")) Assert.True(string.IsNullOrEmpty(proposed.Obs.Password));
        Assert.True(string.IsNullOrEmpty(proposed.Controls.PlexToken));
        Assert.Equal("", proposed.Photos.ImmichKey);
    }

    [Fact]
    public void ATrailingSlashAndLetterCaseAreTheSameAddress()
    {
        const string body = """{"HomeAssistant":{"url":"http://HA.local:8123/"},"Photos":{"immichUrl":"http://immich.local/","ImmichKey":null}}""";
        var proposed = Read(body);
        Assert.True(SettingsSecrets.Keep(proposed, Read(Full), body));
        Assert.Equal("secret-3", proposed.HomeAssistant.Token);
        Assert.Equal("secret-10", proposed.Photos.ImmichKey);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"lan":null,"steam":{"apiKey":null}}""")]
    public void MissingSectionsKeepTheWiFiKeysAndTheSteamKey(string body)
    {
        var proposed = Read(body);
        Assert.True(SettingsSecrets.Keep(proposed, Read(Full), body));
        Assert.Equal("secret-1", proposed.Lan.Token);
        Assert.Equal("secret-2", proposed.Lan.WebhookToken);
        Assert.Equal("secret-6", proposed.Steam.ApiKey);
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
