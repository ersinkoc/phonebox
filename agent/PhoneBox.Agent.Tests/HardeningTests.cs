using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// PhoneDeck's hardening: the local key on the local port, one Wi-Fi key per phone, the Wi-Fi port only on private
/// networks, the coding-agent hooks on an owner-only socket, and no releases or pairing pages of the original project.
/// </summary>
public sealed class HardeningTests : IAsyncLifetime
{
    private const string LocalKeyValue = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string SharedKey = "shared-key-0123456789abcdef0123456789abcdef";
    private const string WebhookKey = "hook-key-0123456789abcdef0123456789abcdef";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "pd-hardening-" + Guid.NewGuid());
    private readonly ConfigStore _store;
    private readonly PhoneKeys _keys = new(null);
    private WebApplication? _app;
    private X509Certificate2? _cert;
    private HttpClient? _http;
    private int _local, _usbPort, _wifi;

    public HardeningTests()
    {
        Directory.CreateDirectory(_root);
        var config = Path.Combine(_root, "config.json");
        File.WriteAllText(config, "{\"lan\":{\"enabled\":true,\"token\":\"" + SharedKey + "\",\"webhookToken\":\"" + WebhookKey + "\"}}");
        _store = new ConfigStore(config);
    }

    public async Task InitializeAsync()
    {
        _cert = Lan.Certificate(_root);
        for (var attempt = 0; ; attempt++)
        {
            (_local, _usbPort, _wifi) = (UsbLink.FreeLoopbackPort(), UsbLink.FreeLoopbackPort(), UsbLink.FreeLoopbackPort());
            if (_local == _usbPort || _local == _wifi || _usbPort == _wifi) continue;
            try { _app = await StartAsync(); break; }
            catch (IOException) when (attempt < 5) { }
        }
        var thumbprint = _cert.Thumbprint;
        _http = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false,
            SslOptions = { RemoteCertificateValidationCallback = (_, cert, _, _) => cert is not null && cert.GetCertHashString() == thumbprint },
        }) { Timeout = TimeSpan.FromSeconds(20) };
    }

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseKestrelHttpsConfiguration();
        builder.WebHost.ConfigureKestrel(k =>
        {
            k.Listen(IPAddress.Loopback, _local);
            k.Listen(IPAddress.Loopback, _usbPort, l => l.UseHttps(_cert!));
            k.Listen(IPAddress.Loopback, _wifi, l => l.UseHttps(_cert!));
        });
        var app = builder.Build();
        var gate = new RequestGate(_local, [$"http://127.0.0.1:{_local}", $"http://localhost:{_local}"], new UsbLink(_usbPort, "pin"), _wifi,
            _store, _ => false, NullLogger.Instance, LocalKeyValue, _keys);
        app.UseRouting();
        app.Use(gate.InvokeAsync);
        app.MapGet("/", () => Results.Text("settings page"));
        app.MapGet("/panel/{*file}", () => Results.Text("panel"));
        app.MapGet("/api/info", () => Results.Text("info"));
        app.MapPost("/api/approvals/{id}", (string id) => Results.Ok());
        app.MapPost(ClaudeHook.Endpoint, () => Results.Text(""));
        // echoes the device the request is taken to come from
        app.MapGet("/api/state", (HttpRequest req) => Results.Text(req.Headers["X-PhoneBox-Device"].ToString()));
        await app.StartAsync();
        return app;
    }

    public async Task DisposeAsync()
    {
        _http?.Dispose();
        if (_app is not null) { await _app.StopAsync(); await _app.DisposeAsync(); }
        _cert?.Dispose();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    private async Task<HttpResponseMessage> Send(HttpMethod method, string url, string? bearer = null, string? cookie = null, string? device = null)
    {
        var m = new HttpRequestMessage(method, url);
        if (bearer is not null) m.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (cookie is not null) m.Headers.Add("Cookie", $"{LocalKey.Cookie}={cookie}");
        if (device is not null) m.Headers.Add("X-PhoneBox-Device", device);
        return await _http!.SendAsync(m);
    }

    private string Local(string path) => $"http://127.0.0.1:{_local}{path}";
    private string Wifi(string path) => $"https://127.0.0.1:{_wifi}{path}";

    // ---- the local port needs the local key ----

    [Theory]
    [InlineData("GET", "/api/info")]
    [InlineData("POST", "/api/approvals/abc")]
    [InlineData("GET", "/")]
    public async Task TheLocalPortRefusesRequestsWithoutTheKey(string method, string path)
    {
        using var res = await Send(new HttpMethod(method), Local(path));
        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        using var wrong = await Send(new HttpMethod(method), Local(path), bearer: new string('f', 64));
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
    }

    [Fact]
    public async Task TheKeyOpensTheLocalPortAsAHeaderOrTheCookie()
    {
        using (var res = await Send(HttpMethod.Get, Local("/api/info"), bearer: LocalKeyValue)) Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        using (var res = await Send(HttpMethod.Post, Local("/api/approvals/abc"), cookie: LocalKeyValue)) Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task TheSettingsAddressTurnsTheKeyIntoAStrictHttpOnlyCookie()
    {
        using var res = await Send(HttpMethod.Get, Local("/?key=" + LocalKeyValue));
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/", res.Headers.Location?.OriginalString);
        var cookie = Assert.Single(res.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith($"{LocalKey.Cookie}={LocalKeyValue}", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        using var wrong = await Send(HttpMethod.Get, Local("/?key=" + new string('0', 64)));
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
    }

    [Fact]
    public async Task HooksAndStaticFilesNeedNoKey()
    {
        using (var res = await Send(HttpMethod.Post, Local(ClaudeHook.Endpoint))) Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        using (var res = await Send(HttpMethod.Get, Local("/panel/index.html"))) Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    // ---- one Wi-Fi key per phone ----

    [Fact]
    public async Task OnlyAPhonesOwnKeyOpensTheWifiPortAndItNamesThatPhone()
    {
        var (device, key) = _keys.KeyFor("aabbccddeeff", "Pixel");
        using (var res = await Send(HttpMethod.Get, Wifi("/api/state"), bearer: key, device: "000000000000"))
        {
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            // the device comes from the key, not from the header the phone sent
            Assert.Equal(device, await res.Content.ReadAsStringAsync());
        }
        // the key every phone used to share no longer opens anything
        using (var res = await Send(HttpMethod.Get, Wifi("/api/state"), bearer: SharedKey)) Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        // nor does the webhook key
        using (var res = await Send(HttpMethod.Get, Wifi("/api/state"), bearer: WebhookKey)) Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.True(_keys.Revoke(device));
        using (var res = await Send(HttpMethod.Get, Wifi("/api/state"), bearer: key)) Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public void PhoneKeysAreOwnStableRevocableAndKeptOwnerOnly()
    {
        var path = Path.Combine(_root, "phone-keys.json");
        var keys = new PhoneKeys(path);
        var (a, keyA) = keys.KeyFor("aaaa", "A");
        var (b, keyB) = keys.KeyFor("bbbb", "B");
        Assert.NotEqual(keyA, keyB);
        Assert.Equal(keyA, keys.KeyFor("aaaa", "A").Key); // asking again over USB gives the same key
        Assert.Equal(a, keys.Match("Bearer " + keyA));
        Assert.Null(keys.Match("Bearer " + keyA + "x"));
        // pairing with a code makes a new key, so naming another phone's id never hands out its key
        var (_, fresh) = keys.KeyFor("aaaa", "A", fresh: true);
        Assert.NotEqual(keyA, fresh);
        Assert.Null(keys.Match("Bearer " + keyA));
        // kept across restarts
        var reloaded = new PhoneKeys(path);
        Assert.Equal(b, reloaded.Match("Bearer " + keyB));
        Assert.DoesNotContain(reloaded.List(), p => p.Device == "zzzz");
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        reloaded.RevokeAll();
        Assert.Empty(new PhoneKeys(path).List());
        // a phone without a usable id gets one of the agent's
        var (made, _) = keys.KeyFor("../../x", null);
        Assert.Matches("^p[0-9a-f]{12}$", made);
    }

    [Theory]
    [InlineData("192.168.1.5", true)]
    [InlineData("10.0.0.2", true)]
    [InlineData("172.20.1.1", true)]
    [InlineData("100.100.1.1", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("172.32.0.1", false)]
    [InlineData("2001:db8::1", false)]
    public void TheWifiPortAnswersOnlyOnPrivateNetworks(string address, bool allowed) =>
        Assert.Equal(allowed, Lan.PrivateInterface(IPAddress.Parse(address)));

    // ---- the hooks' socket ----

    [Fact]
    public void HooksUseTheOwnerOnlySocketWhenTheAgentHasOne()
    {
        if (OperatingSystem.IsWindows()) return;
        var path = Path.Combine(_root, "claude", "settings.json");
        var before = ClaudeHook.SocketPath;
        ClaudeHook.SocketPath = "/home/me/Library/Application Support/PhoneBox/agent.sock";
        try
        {
            Assert.Null(ClaudeHook.Configure(true, 18765, 30, path));
            var text = File.ReadAllText(path);
            Assert.Contains("--unix-socket '/home/me/Library/Application Support/PhoneBox/agent.sock'", text);
            Assert.DoesNotContain("127.0.0.1", text);
            Assert.True(ClaudeHook.Installed(path));
            Assert.Null(ClaudeHook.Configure(false, 18765, 30, path));
            var root = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            Assert.Null(root["hooks"]);
        }
        finally { ClaudeHook.SocketPath = before; }
    }

    // ---- nothing from the original project ----

    [Fact]
    public void UpdatesAreOffAndNeverComeFromTheOriginalProject()
    {
        Assert.False(new UpdateConfig().Auto);
        Assert.Equal("juandf/PhoneDeck", new UpdateConfig().Repo);
        var path = Path.Combine(_root, "old.json");
        File.WriteAllText(path, "{\"updates\":{\"auto\":true,\"repo\":\"ersinkoc/phonebox\"}}");
        Assert.Equal(UpdateConfig.DefaultRepo, new ConfigStore(path).Get().Updates.Repo);
    }

    [Fact]
    public void EndingProcessesIsOffUntilTheWidgetTurnsItOn()
    {
        var path = Path.Combine(_root, "procs.json");
        File.WriteAllText(path, "{\"pages\":[{\"title\":\"P\",\"widgets\":[{\"type\":\"processes\",\"x\":0,\"y\":0,\"w\":4,\"h\":3}]}]}");
        Assert.False(new ConfigStore(path).Get().AllowKill());
    }
}
