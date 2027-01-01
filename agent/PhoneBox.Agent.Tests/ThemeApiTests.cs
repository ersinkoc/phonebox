using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>The custom theme routes over real HTTP on loopback: install, rescan, remove, asset serving, and port isolation.</summary>
public class ThemeApiTests
{
    private sealed class Server : IAsyncDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "pb-theme-api-" + Guid.NewGuid().ToString("N"));
        public ConfigStore Config { get; }
        public ThemeStore Store { get; }
        public WebApplication App { get; }
        public int Local { get; } = MqttTestBroker.FreePort();
        public int Other { get; } = MqttTestBroker.FreePort();
        public HttpClient Client { get; } = new();

        public Server()
        {
            Directory.CreateDirectory(Dir);
            var configPath = Path.Combine(Dir, "config.json");
            File.WriteAllText(configPath, "{}");
            Config = new ConfigStore(configPath);
            Store = new ThemeStore(Dir, NullLogger<ThemeStore>.Instance, "0.13.11");
            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls($"http://127.0.0.1:{Local}", $"http://127.0.0.1:{Other}");
            builder.Services.AddSingleton(Config);
            builder.Services.AddSingleton(Store);
            App = builder.Build();
            ThemeApi.Map(App, Local);
        }

        public Task Start() => App.StartAsync();
        public string Url(string path, bool other = false) => $"http://127.0.0.1:{(other ? Other : Local)}{path}";

        public async ValueTask DisposeAsync()
        {
            await App.StopAsync();
            await App.DisposeAsync();
            Client.Dispose();
            try { if (Directory.Exists(Dir)) Directory.Delete(Dir, recursive: true); } catch { }
        }
    }

    private static byte[] ValidPng() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
    private static byte[] ValidWav() => Encoding.ASCII.GetBytes("RIFF\x24\x00\x00\x00WAVEfmt ");
    private static byte[] ValidWoff2() => [0x77, 0x4F, 0x46, 0x32, 0x00, 0x01, 0x00, 0x00];

    private static SortedDictionary<string, byte[]> SampleThemeFiles() => new(StringComparer.Ordinal)
    {
        ["theme.json"] = Encoding.UTF8.GetBytes("""
            {
              "api": 1,
              "id": "studio-slate",
              "name": "Studio Slate",
              "description": "Test theme",
              "version": "1.0.0",
              "author": "Tester",
              "license": "MIT",
              "accent": "217, 138, 64",
              "lightSide": true,
              "lightBase": "white",
              "preview": "images/preview.png",
              "css": ["theme.css"],
              "lightCss": ["theme-light.css"],
              "fonts": [{ "family": "Studio Mono", "src": "fonts/mono.woff2" }],
              "sounds": { "tap": "sounds/tap.wav" },
              "locales": ["en"]
            }
            """),
        ["theme.css"] = Encoding.UTF8.GetBytes("html { color: #edf1f5; background: url(\"images/bg.svg\"); }"),
        ["theme-light.css"] = Encoding.UTF8.GetBytes("html[data-theme-side=\"light\"] { color: #1f242b; }"),
        ["images/preview.png"] = ValidPng(),
        ["images/bg.svg"] = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\"><rect width=\"10\" height=\"10\"/></svg>"),
        ["fonts/mono.woff2"] = ValidWoff2(),
        ["sounds/tap.wav"] = ValidWav(),
        ["locales/en.json"] = Encoding.UTF8.GetBytes("""{"name":"Studio Slate"}"""),
        ["README.md"] = Encoding.UTF8.GetBytes("# Studio Slate"),
    };

    private static byte[] MakeZip(IReadOnlyDictionary<string, byte[]> files, string prefix = "")
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in files)
            {
                var entry = zip.CreateEntry(prefix + name);
                using var s = entry.Open();
                s.Write(bytes);
            }
        }
        return ms.ToArray();
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> SendJson(HttpClient client, HttpMethod method, string url, HttpContent? content = null)
    {
        using var req = new HttpRequestMessage(method, url) { Content = content };
        using var res = await client.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        return (res.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    [Fact]
    public async Task ZipInstallListServeCssAndAssetsAndRemove()
    {
        await using var s = new Server();
        await s.Start();

        var (listStatus, emptyList) = await SendJson(s.Client, HttpMethod.Get, s.Url("/api/themes"));
        Assert.Equal(HttpStatusCode.OK, listStatus);
        Assert.Empty(emptyList.GetProperty("themes").EnumerateArray());
        Assert.Equal(ThemeStore.MaxThemes, emptyList.GetProperty("limits").GetProperty("maxThemes").GetInt32());

        var zipContent = new ByteArrayContent(MakeZip(SampleThemeFiles(), "studio-slate/"));
        zipContent.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        var (installStatus, installBody) = await SendJson(s.Client, HttpMethod.Post, s.Url("/api/themes/install"), zipContent);
        Assert.Equal(HttpStatusCode.OK, installStatus);

        var installed = installBody.GetProperty("installed");
        var rev = installed.GetProperty("rev").GetString()!;
        Assert.Equal("studio-slate", installed.GetProperty("id").GetString());
        Assert.NotEqual(installBody.GetProperty("before").GetString(), installBody.GetProperty("version").GetString());
        Assert.Equal(installBody.GetProperty("before").GetString(), installBody.GetProperty("themes").GetProperty("before").GetString());

        // Dark and light CSS responses with immutable cache header when ?v= matches, no-store otherwise
        using (var dark = await s.Client.GetAsync(s.Url($"/api/theme/studio-slate/css?v={rev}&side=dark")))
        {
            Assert.Equal(HttpStatusCode.OK, dark.StatusCode);
            Assert.Equal("text/css; charset=utf-8", dark.Content.Headers.ContentType?.ToString());
            Assert.Equal("nosniff", dark.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.True(dark.Headers.CacheControl?.Private);
            Assert.Equal(TimeSpan.FromSeconds(31536000), dark.Headers.CacheControl?.MaxAge);
            Assert.Contains("immutable", dark.Headers.GetValues("Cache-Control").Single());
            Assert.Contains("Studio Mono", await dark.Content.ReadAsStringAsync());
        }
        using (var light = await s.Client.GetAsync(s.Url($"/api/theme/studio-slate/css?v=stale&side=light")))
        {
            Assert.Equal(HttpStatusCode.OK, light.StatusCode);
            Assert.Equal("no-store", light.Headers.CacheControl?.ToString());
            Assert.Contains("data-theme-side=\"light\"", await light.Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.NotFound, (await s.Client.GetAsync(s.Url("/api/theme/unknown/css"))).StatusCode);

        // Image assets include sandbox CSP; fonts/audio include nosniff without image CSP
        using (var svg = await s.Client.GetAsync(s.Url($"/api/theme/studio-slate/asset/images/bg.svg?v={rev}")))
        {
            Assert.Equal(HttpStatusCode.OK, svg.StatusCode);
            Assert.Equal("nosniff", svg.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Contains("sandbox", svg.Headers.GetValues("Content-Security-Policy").Single());
        }
        using (var font = await s.Client.GetAsync(s.Url($"/api/theme/studio-slate/asset/fonts/mono.woff2?v={rev}")))
        {
            Assert.Equal(HttpStatusCode.OK, font.StatusCode);
            Assert.Equal("nosniff", font.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.False(font.Headers.Contains("Content-Security-Policy"));
        }
        using (var wav = await s.Client.GetAsync(s.Url($"/api/theme/studio-slate/asset/sounds/tap.wav?v={rev}")))
        {
            Assert.Equal(HttpStatusCode.OK, wav.StatusCode);
            Assert.Equal("nosniff", wav.Headers.GetValues("X-Content-Type-Options").Single());
        }

        // Metadata, locales, docs, missing assets, and traversal are never served
        foreach (var blocked in new[] { "theme.json", "locales/en.json", "README.md", "images/missing.png", "../config.json" })
        {
            var res = await s.Client.GetAsync(s.Url($"/api/theme/studio-slate/asset/{blocked}?v={rev}"));
            Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        }

        // Exercise ServeAsset directly so path traversal is rejected by the handler, not HTTP URL normalization.
        foreach (var traversal in new[] { "../config.json", "images/../../config.json", "..\\config.json" })
        {
            var res = ThemeApi.ServeAsset("studio-slate", traversal, rev, s.Store, new DefaultHttpContext().Response);
            Assert.Equal(404, Assert.IsAssignableFrom<IStatusCodeHttpResult>(res).StatusCode);
        }

        // Rescan bumps settings version and reports before
        var (rescanStatus, rescanBody) = await SendJson(s.Client, HttpMethod.Post, s.Url("/api/themes/rescan"));
        Assert.Equal(HttpStatusCode.OK, rescanStatus);
        Assert.NotEqual(rescanBody.GetProperty("before").GetString(), rescanBody.GetProperty("version").GetString());

        // Remove deletes the theme and returns 404 on repeat
        var (delStatus, delBody) = await SendJson(s.Client, HttpMethod.Delete, s.Url("/api/themes/studio-slate"));
        Assert.Equal(HttpStatusCode.OK, delStatus);
        Assert.NotEqual(delBody.GetProperty("before").GetString(), delBody.GetProperty("version").GetString());
        Assert.Empty(delBody.GetProperty("themes").EnumerateArray());
        Assert.Equal(HttpStatusCode.NotFound, (await SendJson(s.Client, HttpMethod.Delete, s.Url("/api/themes/studio-slate"))).Status);
    }

    [Fact]
    public async Task MultipartFolderUploadAndBadUploads()
    {
        await using var s = new Server();
        await s.Start();

        using (var form = new MultipartFormDataContent())
        {
            foreach (var (name, bytes) in SampleThemeFiles())
                form.Add(new ByteArrayContent(bytes), "file", "studio-slate/" + name);
            var (status, body) = await SendJson(s.Client, HttpMethod.Post, s.Url("/api/themes/install"), form);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("studio-slate", body.GetProperty("installed").GetProperty("id").GetString());
        }

        using (var emptyForm = new MultipartFormDataContent())
        {
            emptyForm.Add(new StringContent("none"), "note");
            var (status, body) = await SendJson(s.Client, HttpMethod.Post, s.Url("/api/themes/install"), emptyForm);
            Assert.Equal(HttpStatusCode.BadRequest, status);
            Assert.Equal("package.empty", body.GetProperty("error").GetProperty("code").GetString());
        }

        var (unsupported, unsupportedBody) = await SendJson(
            s.Client, HttpMethod.Post, s.Url("/api/themes/install"), new StringContent("hi", Encoding.UTF8, "text/plain"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, unsupported);
        Assert.Equal("package.badUpload", unsupportedBody.GetProperty("error").GetProperty("code").GetString());

        var badZip = new ByteArrayContent(Encoding.UTF8.GetBytes("not a zip"));
        badZip.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        var (badZipStatus, badZipBody) = await SendJson(s.Client, HttpMethod.Post, s.Url("/api/themes/install"), badZip);
        Assert.Equal(HttpStatusCode.BadRequest, badZipStatus);
        Assert.Equal("package.badZip", badZipBody.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task ManagementRoutesAreLocalOnlyWhileThemeAssetsAnswerOnOtherPort()
    {
        await using var s = new Server();
        await s.Start();

        s.Store.Install(SampleThemeFiles());
        var rev = s.Store.Find("studio-slate")!.Rev;

        Assert.Equal(HttpStatusCode.NotFound, (await s.Client.GetAsync(s.Url("/api/themes", other: true))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Client.PostAsync(s.Url("/api/themes/install", other: true), new ByteArrayContent([]))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Client.PostAsync(s.Url("/api/themes/rescan", other: true), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Client.DeleteAsync(s.Url("/api/themes/studio-slate", other: true))).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await s.Client.GetAsync(s.Url($"/api/theme/studio-slate/css?v={rev}", other: true))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await s.Client.GetAsync(s.Url($"/api/theme/studio-slate/asset/images/bg.svg?v={rev}", other: true))).StatusCode);
    }
}
