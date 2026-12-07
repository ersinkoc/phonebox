using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The PhoneBox browser extension on this computer's port, behind the agent's real request gate: its fixed id reaches the
/// browser-tab camera's two paths and nothing else, and no other site or extension gets in through it.
/// </summary>
public sealed class TabExtensionGateTests : IAsyncLifetime
{
    private readonly string _config = Path.Combine(Path.GetTempPath(), $"pb-ext-gate-{Guid.NewGuid():N}.json");
    private WebApplication? _app;
    private readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromSeconds(20) };
    private int _local;

    public async Task InitializeAsync()
    {
        File.WriteAllText(_config, "{}");
        var store = new ConfigStore(_config);
        for (var attempt = 0; ; attempt++)
        {
            _local = UsbLink.FreeLoopbackPort();
            try
            {
                var builder = WebApplication.CreateSlimBuilder();
                builder.Logging.ClearProviders();
                builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, _local));
                var app = builder.Build();
                var gate = new RequestGate(_local, [$"http://127.0.0.1:{_local}", $"http://localhost:{_local}"],
                    new UsbLink(UsbLink.FreeLoopbackPort(), "pin"), null, store, _ => false, NullLogger.Instance);
                app.UseRouting();
                app.Use(gate.InvokeAsync);
                app.MapPost("/api/camera/tab", () => Results.Json(new { wanted = false }));
                app.MapGet("/api/camera/tabs", () => Results.Json(new { tabs = Array.Empty<object>() }));
                app.MapGet("/api/settings", () => Results.Json(new { secret = "x" }));
                app.MapPost("/api/restart", () => Results.Ok());
                await app.StartAsync();
                _app = app;
                break;
            }
            catch (IOException) when (attempt < 5) { }
        }
    }

    public async Task DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
        _http.Dispose();
        File.Delete(_config);
        File.Delete(_config + ".bak");
    }

    private Task<HttpResponseMessage> Send(HttpMethod method, string path, string origin, string? site = "none")
    {
        var req = new HttpRequestMessage(method, $"http://127.0.0.1:{_local}{path}");
        req.Headers.TryAddWithoutValidation("Origin", origin);
        if (site is not null) req.Headers.TryAddWithoutValidation("Sec-Fetch-Site", site);
        if (method == HttpMethod.Post) req.Content = new ByteArrayContent([]);
        return _http.SendAsync(req);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("cross-site")]
    public async Task TheExtensionReachesTheTabCamerasPaths(string site)
    {
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, "/api/camera/tab?id=x", CameraFeeds.ExtensionOrigin, site)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Get, "/api/camera/tabs", CameraFeeds.ExtensionOrigin, site)).StatusCode);
    }

    [Fact]
    public async Task TheExtensionReachesNothingElse()
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "/api/settings", CameraFeeds.ExtensionOrigin)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "/api/restart", CameraFeeds.ExtensionOrigin)).StatusCode);
    }

    [Theory]
    [InlineData("chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("https://example.com")]
    [InlineData("http://127.0.0.1:1")]
    public async Task NoOtherOriginGetsInThroughIt(string origin)
    {
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Post, "/api/camera/tab?id=x", origin, "cross-site")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Send(HttpMethod.Get, "/api/camera/tabs", origin, "cross-site")).StatusCode);
    }
}
