using System.Net;
using System.Text;
using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

public sealed class ColabControlTests
{
    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => respond(request);
    }

    private sealed class Fixture : IDisposable
    {
        public readonly string DirectoryPath = Path.Combine(Path.GetTempPath(), "phonebox-colab-" + Guid.NewGuid().ToString("N"));
        public ConfigStore Config { get; }
        public Fixture(bool clientId = true)
        {
            Directory.CreateDirectory(DirectoryPath);
            var path = Path.Combine(DirectoryPath, "config.json");
            var json = JsonSerializer.SerializeToNode(new { controls = new { colabClientId = clientId ? "test-client" : null } })!;
            File.WriteAllText(path, json.ToJsonString());
            Config = new ConfigStore(path);
        }
        public ColabControl Create(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler) =>
            new(Config, new AgentEndpoint(19886), new HttpClient(new Handler(handler)));
        public string CredentialPath => Config.Path + ".colab.json";
        public void Dispose() => Directory.Delete(DirectoryPath, true);
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string QueryValue(string url, string key) =>
        url.Split('?')[1].Split('&').Select(p => p.Split('=', 2)).First(pair => pair[0] == key)[1];

    [Fact]
    public void BeginBuildsTheConsentUrlWithPkceAndTheReadonlyScope()
    {
        using var fixture = new Fixture();
        using var colab = fixture.Create(_ => throw new InvalidOperationException("no call may go out"));
        var url = colab.Begin();
        Assert.StartsWith("https://accounts.google.com/o/oauth2/v2/auth?", url);
        Assert.Equal("test-client", QueryValue(url, "client_id"));
        Assert.Equal("code", QueryValue(url, "response_type"));
        Assert.Equal("S256", QueryValue(url, "code_challenge_method"));
        Assert.Contains("auth%2Fcolaboratory", QueryValue(url, "scope"));
        Assert.Equal("offline", QueryValue(url, "access_type"));
        Assert.Contains("/api/controls/colab/callback", Uri.UnescapeDataString(QueryValue(url, "redirect_uri")));
        Assert.NotEmpty(QueryValue(url, "state"));
        Assert.NotEmpty(QueryValue(url, "code_challenge"));
    }

    [Fact]
    public void BeginRefusesWithoutAClientId()
    {
        using var fixture = new Fixture(clientId: false);
        using var colab = fixture.Create(_ => throw new InvalidOperationException());
        Assert.Throws<InvalidOperationException>(() => colab.Begin());
    }

    [Fact]
    public async Task TheCallbackOnlyAcceptsTheStateThisComputerIssued()
    {
        using var fixture = new Fixture();
        using var colab = fixture.Create(_ => Task.FromResult(Json("{}")));
        var url = colab.Begin();
        var state = QueryValue(url, "state");
        Assert.True(colab.HasPendingState(state));
        Assert.False(colab.HasPendingState("some-other-state"));
        Assert.False(colab.HasPendingState(null));
        // a code that carries the wrong state never reaches Google
        Assert.False(await colab.Complete("some-other-state", "a-code", CancellationToken.None));
    }

    [Fact]
    public async Task CompleteExchangesTheCodeAndSavesTheRefreshToken()
    {
        using var fixture = new Fixture();
        var posted = new List<KeyValuePair<string, string>>();
        using var colab = fixture.Create(async request =>
        {
            var body = await request.Content!.ReadAsStringAsync();
            foreach (var pair in body.Split('&'))
            {
                var kv = pair.Split('=', 2);
                posted.Add(new KeyValuePair<string, string>(Uri.UnescapeDataString(kv[0]), kv.Length > 1 ? Uri.UnescapeDataString(kv[1]) : ""));
            }
            return Json("""{"access_token":"a1","refresh_token":"r1","expires_in":3599}""");
        });
        var url = colab.Begin();
        Assert.True(await colab.Complete(QueryValue(url, "state"), "the-code", CancellationToken.None));
        Assert.Contains(posted, p => p.Key == "grant_type" && p.Value == "authorization_code");
        Assert.Contains(posted, p => p.Key == "code_verifier");
        // the token lives only in the credential file, user-only, never in the config
        Assert.True(File.Exists(fixture.CredentialPath));
        Assert.Contains("r1", await File.ReadAllTextAsync(fixture.CredentialPath));
        Assert.DoesNotContain("r1", await File.ReadAllTextAsync(fixture.Config.Path));
    }

    [Fact]
    public async Task SnapshotShowsTheTierAndTheAssignedRuntimes()
    {
        using var fixture = new Fixture();
        using var colab = fixture.Create(async request =>
        {
            var path = request.RequestUri!.AbsolutePath;
            return path.EndsWith("/token")
                ? Json("""{"access_token":"a1","refresh_token":"r1","expires_in":3599}""")
                : path.EndsWith("/subscription")
                    ? Json("""{"tier":"SUBSCRIPTION_TIER_PRO_PLUS"}""")
                    : path.EndsWith("/runtimes")
                        ? Json("""{"runtimes":[{"runtimeSpec":{"accelerator":"L4","variant":"VARIANT_GPU"}},{"runtimeSpec":{"accelerator":"NONE","variant":"VARIANT_CPU"}}]}""")
                        : throw new InvalidOperationException("unexpected " + path);
        });
        var url = colab.Begin();
        await colab.Complete(QueryValue(url, "state"), "the-code", CancellationToken.None);
        var snapshot = await colab.Snapshot(CancellationToken.None);
        Assert.Equal(true, snapshot["connected"]?.GetValue<bool>());
        Assert.Equal("SUBSCRIPTION_TIER_PRO_PLUS", snapshot["tier"]?.GetValue<string>());
        var runtimes = snapshot["runtimes"]!.AsArray();
        Assert.Equal(2, runtimes.Count);
        Assert.Equal("L4", runtimes[0]!["accelerator"]!.GetValue<string>());
        // the API's VARIANT_ prefix is stripped: the panel's labels are the bare names
        Assert.Equal("GPU", runtimes[0]!["variant"]!.GetValue<string>());
        Assert.Equal("CPU", runtimes[1]!["variant"]!.GetValue<string>());
    }

    [Fact]
    public async Task WithoutASignInTheWidgetIsToldToConnectInDesktopSettings()
    {
        using var fixture = new Fixture();
        using var colab = fixture.Create(_ => throw new InvalidOperationException("no call may go out"));
        var snapshot = await colab.Snapshot(CancellationToken.None);
        Assert.Equal(false, snapshot["connected"]?.GetValue<bool>());
        Assert.Equal("Connect Colab in desktop settings", snapshot["error"]?.GetValue<string>());
    }

    [Fact]
    public async Task DisconnectRemovesTheCredentialFile()
    {
        using var fixture = new Fixture();
        using var colab = fixture.Create(_ => Task.FromResult(Json("""{"access_token":"a1","refresh_token":"r1","expires_in":3599}""")));
        var url = colab.Begin();
        await colab.Complete(QueryValue(url, "state"), "the-code", CancellationToken.None);
        Assert.True(File.Exists(fixture.CredentialPath));
        await colab.Disconnect(CancellationToken.None);
        Assert.False(File.Exists(fixture.CredentialPath));
        var snapshot = await colab.Snapshot(CancellationToken.None);
        Assert.Equal(false, snapshot["connected"]?.GetValue<bool>());
    }
}