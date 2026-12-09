using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

public sealed class FreeLlmApiUsageTests : IDisposable
{
    private const string Key = "test-only-proxy-key";
    private const string Usage = """
        {"object":"usage","month":"2026-12","resetsAt":"2027-01-01T00:00:00.000Z",
         "requests":152,"tokens":9007199254740993,"byKey":[{"label":"desktop only"}]}
        """;
    private static readonly long Now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private readonly string _root = Directory.CreateTempSubdirectory("phonebox-freellmapi-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task SelectedCardFetchesUsageAtTheConfiguredOriginAndPublishesOnlyTotals()
    {
        var (monitor, transport, _) = MakeMonitor();
        await monitor.FreeLlmApiTickAsync(Now, default);
        Assert.Equal(1, transport.Calls);
        var card = Assert.Single(monitor.Snapshot(Now), p => p.Id == "freellmapi");
        Assert.Empty(card.Limits);
        Assert.Null(card.Error);
        Assert.NotNull(card.MonthlyUsage);
        Assert.Equal("2026-12", card.MonthlyUsage.Month);
        Assert.Equal(9007199254740993, card.MonthlyUsage.Tokens);
        Assert.Equal(152, card.MonthlyUsage.Requests);
        Assert.Equal(new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(), card.MonthlyUsage.ResetsAt);
        var json = JsonSerializer.Serialize(card, JsonSerializerOptions.Web);
        Assert.Contains("\"tokens\":\"9007199254740993\"", json);
        Assert.DoesNotContain(Key, json);
        Assert.DoesNotContain("desktop only", json);

        await monitor.FreeLlmApiTickAsync(Now + 30_000, default);
        Assert.Equal(1, transport.Calls);
    }

    [Theory]
    [InlineData("claude", "http://127.0.0.1:31415", "test-only-proxy-key")]
    [InlineData("freellmapi", "http://example.com:31415", "test-only-proxy-key")]
    [InlineData("freellmapi", "http://127.0.0.1:31415", "")]
    public async Task OnlyASelectedCardWithAValidServerAndKeyMakesARequest(string provider, string url, string key)
    {
        var (monitor, transport, _) = MakeMonitor(provider, url, key);
        await monitor.FreeLlmApiTickAsync(Now, default);
        Assert.Equal(0, transport.Calls);
    }

    [Theory]
    [InlineData("https://proxy.example.com/v1/", "https://proxy.example.com/v1/usage")]
    [InlineData("http://127.0.0.1:31415/v1", "http://127.0.0.1:31415/v1/usage")]
    [InlineData("http://[::1]:31415/", "http://[::1]:31415/v1/usage")]
    [InlineData("http://example.com:31415", null)]
    [InlineData("http://127.0.0.1:31415@outside.example.com", null)]
    [InlineData("https://user:pass@localhost:31415", null)]
    [InlineData("http://localhost:31415/?key=hidden", null)]
    [InlineData("http://localhost:31415/#fragment", null)]
    [InlineData("http://localhost:31415/elsewhere", null)]
    public void OnlyAProxyOriginOrItsV1BaseCanReceiveTheBearer(string input, string? expected) =>
        Assert.Equal(expected, FreeLlmApiConfig.UsageEndpoint(input)?.AbsoluteUri);

    [Fact]
    public void SettingsRedactTheKeyAndKeepItOnlyForTheSameServer()
    {
        var (_, _, current) = MakeMonitor();
        Assert.Contains("freellmapi", current.CodexBar.Providers);
        Assert.DoesNotContain("freellmapi", new AgentConfig().CodexBar.Providers);
        Assert.DoesNotContain(Key, JsonSerializer.Serialize(current.ToPublic()));
        var settings = JsonSerializer.SerializeToNode(current, JsonSerializerOptions.Web)!.AsObject();
        FreeLlmApiConfig.Redact(settings);
        Assert.Null(settings["freeLlmApi"]!["apiKey"]);
        Assert.True(settings["freeLlmApi"]!["apiKeySet"]!.GetValue<bool>());

        var proposed = new AgentConfig { FreeLlmApi = new() { BaseUrl = "http://127.0.0.1:31415/" } };
        Assert.True(ConfigStore.KeepWriteOnly(proposed, current));
        Assert.Equal(Key, proposed.FreeLlmApi.ApiKey);
        proposed.FreeLlmApi.ApiKey = "";
        Assert.False(ConfigStore.KeepWriteOnly(proposed, current));
        Assert.Empty(proposed.FreeLlmApi.ApiKey);
        proposed.FreeLlmApi = new() { BaseUrl = "https://proxy.example.com" };
        Assert.False(ConfigStore.KeepWriteOnly(proposed, current));
        Assert.Null(proposed.FreeLlmApi.ApiKey);
    }

    [Fact]
    public void AnUnrelatedSaveKeepsTheKeyInSettingsAndThePrivateBackup()
    {
        var (_, _, current) = MakeMonitor();
        var file = Path.Combine(_root, "config.json");
        var store = new ConfigStore(file);
        var settings = JsonSerializer.SerializeToNode(current, ConfigStore.WriteOpts)!.AsObject();
        FreeLlmApiConfig.Redact(settings);
        settings["night"]!["enabled"] = true;
        var edited = settings.Deserialize<AgentConfig>(ConfigStore.ReadOpts)!;
        Assert.True(ConfigStore.KeepWriteOnly(edited, store.Get()));
        Assert.Null(store.Save(JsonSerializer.Serialize(edited, ConfigStore.WriteOpts), store.Version));
        Assert.True(new ConfigStore(file).Get().Night.Enabled);
        Assert.Equal(Key, new ConfigStore(file).Get().FreeLlmApi.ApiKey);
        Assert.Equal(Key, new ConfigStore(file + ".bak").Get().FreeLlmApi.ApiKey);

        edited.FreeLlmApi.BaseUrl = "";
        Assert.Null(store.Save(JsonSerializer.Serialize(edited, ConfigStore.WriteOpts), store.Version));
        Assert.Null(FreeLlmApiConfig.UsageEndpoint(new ConfigStore(file).Get().FreeLlmApi.BaseUrl));
    }

    [Fact]
    public async Task AFailedReadingKeepsPreviousTotalsOnlyWhileTheConnectionIsUnchanged()
    {
        var (monitor, transport, _) = MakeMonitor();
        await monitor.FreeLlmApiTickAsync(Now, default);
        var original = Assert.Single(monitor.Snapshot(Now), p => p.Id == "freellmapi");
        Assert.NotNull(original.MonthlyUsage);

        transport.Response = "{\"month\":\"2026-12\",\"requests\":850,\"tokens\":false}";
        await monitor.FreeLlmApiTickAsync(Now + 180_000, default);
        var afterBadReply = Assert.Single(monitor.Snapshot(Now), p => p.Id == "freellmapi");
        Assert.Equal(original.MonthlyUsage, afterBadReply.MonthlyUsage);
        Assert.NotNull(afterBadReply.Error);

        var update = new ConfigStore(Path.Combine(_root, "config.json"));
        var configured = update.Get();
        configured.FreeLlmApi.ApiKey = "test-only-new-key";
        transport.ExpectedKey = configured.FreeLlmApi.ApiKey;
        transport.Status = HttpStatusCode.Unauthorized;
        Assert.Null(update.Save(JsonSerializer.Serialize(configured, ConfigStore.WriteOpts)));
        await monitor.FreeLlmApiTickAsync(Now + 180_001, default);
        var afterNewKey = Assert.Single(monitor.Snapshot(Now), p => p.Id == "freellmapi");
        Assert.Null(afterNewKey.MonthlyUsage);
        Assert.Contains("refused", afterNewKey.Error);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "The proxy echoed a secret value")]
    [InlineData(HttpStatusCode.OK, "{\"month\":\"2026-12\",\"requests\":1}")]
    public async Task RefusedOrUnrecognizedRepliesDoNotInventUsageOrEchoTheBody(HttpStatusCode status, string response)
    {
        var (monitor, transport, _) = MakeMonitor();
        transport.Status = status;
        transport.Response = response;
        await monitor.FreeLlmApiTickAsync(Now, default);
        var card = Assert.Single(monitor.Snapshot(Now), p => p.Id == "freellmapi");
        Assert.Empty(card.Limits);
        Assert.Null(card.MonthlyUsage);
        Assert.NotNull(card.Error);
        Assert.DoesNotContain(response, card.Error);
    }

    [Fact]
    public async Task OversizedRepliesAreRefusedEvenWhenTheCountsAreValid()
    {
        var (monitor, transport, _) = MakeMonitor();
        transport.Response = Usage + new string(' ', 1024 * 1024);
        await monitor.FreeLlmApiTickAsync(Now, default);
        var card = Assert.Single(monitor.Snapshot(Now), p => p.Id == "freellmapi");
        Assert.Null(card.MonthlyUsage);
        Assert.NotNull(card.Error);
    }

    private (QuotaMonitor, Transport, AgentConfig) MakeMonitor(string provider = "freellmapi", string url = "http://127.0.0.1:31415/v1", string key = Key)
    {
        var path = Path.Combine(_root, "config.json");
        var text = $$"""
            {
              "freeLlmApi": { "baseUrl": "{{url}}", "apiKey": "{{key}}" },
              "codexBar": { "providers": ["{{provider}}"] },
              "pages": [{"id":"usage","title":"Usage","widgets":[{"id":"q","type":"quotas","x":0,"y":0,"w":12,"h":6}]}]
            }
            """;
        File.WriteAllText(path, text);
        var store = new ConfigStore(path);
        var transport = new Transport();
        var monitor = new QuotaMonitor(store, NullLogger<QuotaMonitor>.Instance) { FreeLlmApiHandler = transport };
        return (monitor, transport, store.Get());
    }

    private sealed class Transport : HttpMessageHandler
    {
        public int Calls { get; private set; }
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Response { get; set; } = Usage;
        public string ExpectedKey { get; set; } = Key;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("http://127.0.0.1:31415/v1/usage", request.RequestUri!.AbsoluteUri);
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal(ExpectedKey, request.Headers.Authorization?.Parameter);
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StringContent(Response, Encoding.UTF8, "application/json") });
        }
    }
}
