using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

public sealed class BingWallpaperTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-bing-").FullName;
    private static readonly byte[] Upload = [0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a];
    private static readonly byte[] BingJpeg = SizedJpeg(1920, 1080);
    private const string Archive = "https://cn.bing.com/HPImageArchive.aspx?format=js&idx=0&n=1&mkt=zh-CN";
    private const string Image = "https://cn.bing.com/th?id=OHR.Sample_ZH-CN1_1920x1080.jpg";
    private const string UhdImage = "https://cn.bing.com/th?id=OHR.Sample_ZH-CN1_UHD.jpg";
    private const string Image4K = UhdImage + "&w=3840&h=2160";
    private const string ArchiveImage = "/th?id=OHR.Sample_ZH-CN1_1920x1080.jpg&rf=LaDigue_1920x1080.jpg&pid=hp";

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData("{}", "default", false, "1080p", "tonal-spot")]
    [InlineData("""{"display":{"theme":"amoled","wallpaper":null}}""", "amoled", false, "1080p", "tonal-spot")]
    [InlineData("""{"display":{"theme":null,"wallpaper":{"bingResolution":null,"accentScheme":null}}}""", "default", false, "1080p", "tonal-spot")]
    [InlineData("""{"display":{"theme":"other","wallpaper":{"autoAccent":true,"bingResolution":"8k","accentScheme":"invalid"}}}""", "default", true, "1080p", "tonal-spot")]
    [InlineData("""{"display":{"theme":"bing","wallpaper":{"autoAccent":true,"bingResolution":" 2K ","accentScheme":"vibrant"}}}""", "bing", true, "2k", "vibrant")]
    [InlineData("""{"display":{"theme":"bing","wallpaper":{"bingResolution":"4k","accentScheme":"neutral"}}}""", "bing", false, "4k", "neutral")]
    [InlineData("""{"display":{"theme":"bing","wallpaper":{"autoAccent":true,"accentScheme":"expressive"}}}""", "bing", true, "1080p", "expressive")]
    [InlineData("""{"display":{"theme":"bing","wallpaper":{"autoAccent":true,"accentScheme":"fidelity"}}}""", "bing", true, "1080p", "fidelity")]
    public void NormalizedWallpaperSettingsReachThePhone(string json, string theme, bool autoAccent, string resolution, string accentScheme)
    {
        var config = new ConfigStore(Path.Combine(_dir, "config.json"));
        Assert.Null(config.Save(json));
        var display = config.Get().Display;
        var normalized = display.Wallpaper;
        Assert.Equal(theme, display.Theme);
        Assert.Equal(autoAccent, normalized.AutoAccent);
        Assert.Equal(resolution, normalized.BingResolution);
        Assert.Equal(accentScheme, normalized.AccentScheme);

        var phone = JsonSerializer.SerializeToElement(config.Get().ToPublic(), ConfigStore.WriteOpts);
        var phoneDisplay = phone.GetProperty("display");
        Assert.Equal(theme, phoneDisplay.GetProperty("theme").GetString());
        var wallpaper = phoneDisplay.GetProperty("wallpaper");
        Assert.False(wallpaper.TryGetProperty("source", out _));
        Assert.Equal(autoAccent, wallpaper.GetProperty("autoAccent").GetBoolean());
        Assert.Equal(resolution, wallpaper.GetProperty("bingResolution").GetString());
        Assert.Equal(accentScheme, wallpaper.GetProperty("accentScheme").GetString());
    }

    [Fact]
    public async Task OtherThemesUseTheUploadEvenWithAutoAccent()
    {
        var config = CreateConfig("amoled", autoAccent: true);
        var uploaded = new WallpaperStore(_dir);
        Assert.Null(uploaded.Save(Upload));
        using var client = new HttpClient(new Handler((_, _) => throw new InvalidOperationException("Bing request while disabled")));
        using var bing = new BingWallpaper(config, uploaded, client);

        Assert.False(await bing.RefreshAsync(CancellationToken.None));
        Assert.Equal(Upload, bing.Read(config.Get().Display.Theme)?.Bytes);
        Assert.Equal(uploaded.Revision(), bing.Revision("amoled"));
    }

    [Fact]
    public async Task RefreshUsesTheFixedMarketAndReusesUnchangedImages()
    {
        var config = CreateConfig("bing");
        var uploaded = new WallpaperStore(_dir);
        Assert.Null(uploaded.Save(Upload));
        var requests = new List<string>();
        var archiveImage = ArchiveImage;
        using var client = new HttpClient(new Handler((req, _) =>
        {
            Assert.Equal(HttpMethod.Get, req.Method);
            var url = req.RequestUri!.AbsoluteUri;
            requests.Add(url);
            return Task.FromResult(url == Archive ? Metadata(archiveImage) : Content(BingJpeg));
        }));
        using var bing = new BingWallpaper(config, uploaded, client);

        Assert.Equal(uploaded.Revision(), bing.Revision("bing"));
        Assert.Null(bing.CachedRevision("bing"));
        var originalVersion = config.Version;
        var signal = StateSignal.Version;
        Assert.True(await bing.RefreshAsync(CancellationToken.None));
        Assert.Equal([Archive, Image], requests);
        Assert.Equal(originalVersion, config.Version);
        Assert.True(StateSignal.Version > signal);
        Assert.Equal(WallpaperStore.ContentRevision(BingJpeg), bing.CachedRevision("bing"));
        Assert.Equal(bing.CachedRevision("bing"), bing.Revision("bing"));
        Assert.Equal(BingJpeg, bing.Read("bing")?.Bytes);
        Assert.Equal("image/jpeg", bing.Read("bing")?.ContentType);
        Assert.Equal(Upload, uploaded.Read()?.Bytes);

        var version = config.Version;
        Assert.True(await bing.RefreshAsync(CancellationToken.None));
        Assert.Equal([Archive, Image, Archive], requests); // same image URL skips the download
        archiveImage = "https://cn.bing.com/th?id=OHR.Next_ZH-CN2_1920x1080.jpg&pid=hp";
        Assert.True(await bing.RefreshAsync(CancellationToken.None)); // new ID, identical bytes
        Assert.Equal("https://cn.bing.com/th?id=OHR.Next_ZH-CN2_1920x1080.jpg", requests[^1]);
        Assert.Equal(version, config.Version);

        Assert.Null(config.Save("""{"display":{"theme":"graphite"}}""", originalVersion));
        var theme = config.Get().Display.Theme;
        Assert.False(await bing.RefreshAsync(CancellationToken.None));
        Assert.Null(bing.CachedRevision(theme));
        Assert.Equal(Upload, bing.Read(theme)?.Bytes);
        Assert.Null(uploaded.Remove());
        Assert.Null(bing.Read("default"));
        Assert.Equal(BingJpeg, bing.Read("bing")?.Bytes);
    }

    [Fact]
    public async Task FailureKeepsTheCurrentImageAndThePreviousBingCacheSurvivesRestart()
    {
        var config = CreateConfig("bing");
        var uploaded = new WallpaperStore(_dir);
        Assert.Null(uploaded.Save(Upload));
        byte[] bytes = [];
        using var client = new HttpClient(new Handler((req, _) =>
        {
            var url = req.RequestUri!.AbsoluteUri;
            return Task.FromResult(url == Archive ? Metadata(ArchiveImage) : Content(bytes));
        }));
        using var bing = new BingWallpaper(config, uploaded, client);

        var originalVersion = config.Version;
        Assert.False(await bing.RefreshAsync(CancellationToken.None));
        Assert.Equal(originalVersion, config.Version);
        Assert.Equal(Upload, bing.Read("bing")?.Bytes);

        bytes = BingJpeg;
        Assert.True(await bing.RefreshAsync(CancellationToken.None));
        Assert.Null(config.Save(WallpaperSettings("bing", "4k")));
        var cachedVersion = config.Version;
        // This response is still 1080p. Keep the cache and retry the requested size.
        Assert.False(await bing.RefreshAsync(CancellationToken.None));
        Assert.Equal(cachedVersion, config.Version);
        Assert.Equal(BingJpeg, bing.Read("bing")?.Bytes);
        using var afterRestart = new BingWallpaper(config, uploaded, client);
        Assert.Equal(bing.Revision("bing"), afterRestart.Revision("bing"));
        Assert.Equal(BingJpeg, afterRestart.Read("bing")?.Bytes);
        Assert.Equal(Upload, afterRestart.Read("default")?.Bytes);
    }

    [Theory]
    [InlineData("2k", UhdImage + "&w=2560&h=1440", 2560, 1440)]
    [InlineData("4k", Image4K, 3840, 2160)]
    public async Task HigherResolutionsReplaceTheSameDaysCachedImage(string resolution, string expectedUrl, int width, int height)
    {
        var config = CreateConfig("bing");
        var requestedJpeg = SizedJpeg(width, height);
        var requests = new List<string>();
        using var client = new HttpClient(new Handler((req, _) =>
        {
            var url = req.RequestUri!.AbsoluteUri;
            requests.Add(url);
            return Task.FromResult(url == Archive ? Metadata(ArchiveImage) : Content(url == Image ? BingJpeg : requestedJpeg));
        }));
        using var bing = new BingWallpaper(config, new WallpaperStore(_dir), client);

        Assert.True(await bing.RefreshAsync(CancellationToken.None));
        Assert.Equal(BingJpeg, bing.Read("bing")?.Bytes);
        Assert.Null(config.Save(WallpaperSettings("bing", resolution)));
        Assert.True(await bing.RefreshAsync(CancellationToken.None));
        Assert.Equal([Archive, Image, Archive, expectedUrl], requests);
        Assert.Equal(requestedJpeg, bing.Read("bing")?.Bytes);
        Assert.True(await bing.RefreshAsync(CancellationToken.None));
        Assert.Equal([Archive, Image, Archive, expectedUrl, Archive], requests);
    }

    [Fact]
    public async Task SavingANewResolutionCancelsTheOldRequestAndStartsTheNewOne()
    {
        var config = CreateConfig("bing");
        var oldRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var oldCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var newRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new HttpClient(new Handler(async (req, ct) =>
        {
            var url = req.RequestUri!.AbsoluteUri;
            if (url == Archive) return Metadata(ArchiveImage);
            if (url == Image)
            {
                oldRequested.SetResult();
                try { await Task.Delay(Timeout.Infinite, ct); }
                finally { oldCancelled.SetResult(); }
            }
            Assert.Equal(Image4K, url);
            newRequested.SetResult();
            return Content(SizedJpeg(3840, 2160));
        }));
        using var bing = new BingWallpaper(config, new WallpaperStore(_dir), client);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await bing.StartAsync(deadline.Token);
        await oldRequested.Task.WaitAsync(deadline.Token);
        Assert.Null(config.Save(WallpaperSettings("bing", "4k")));
        await oldCancelled.Task.WaitAsync(deadline.Token);
        await newRequested.Task.WaitAsync(deadline.Token);
        await bing.StopAsync(deadline.Token);
    }

    [Theory]
    [InlineData("https://somewhere.example/th?id=OHR.Test_1920x1080.jpg")]
    [InlineData("//www.bing.com/th?id=OHR.Test_1920x1080.jpg")]
    [InlineData("http://cn.bing.com/th?id=OHR.Test_1920x1080.jpg")]
    [InlineData("https://user@cn.bing.com/th?id=OHR.Test_1920x1080.jpg")]
    [InlineData("https://cn.bing.com:444/th?id=OHR.Test_1920x1080.jpg")]
    [InlineData("/other?id=OHR.Test_1920x1080.jpg")]
    [InlineData("/th?id=OHR.Test_1920x1080.jpg#fragment")]
    [InlineData("/th?id=OHR.Test_1920x1080.jpg&id=OHR.Other_1920x1080.jpg")]
    [InlineData("/th?id=OHR.Test_UHD.jpg")]
    [InlineData("/th?id=OHR.Test%26redirect_1920x1080.jpg")]
    public async Task ArchiveCannotSupplyAnotherUrl(string path)
    {
        var config = CreateConfig("bing");
        using var client = new HttpClient(new Handler((req, _) =>
        {
            Assert.Equal(Archive, req.RequestUri!.AbsoluteUri);
            return Task.FromResult(Metadata(path));
        }));
        using var bing = new BingWallpaper(config, new WallpaperStore(_dir), client);

        Assert.False(await bing.RefreshAsync(CancellationToken.None));
        Assert.Null(bing.Read("bing"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OversizedUnknownLengthBodiesAreRejected(bool archiveIsOversized)
    {
        var config = CreateConfig("bing");
        var oversized = archiveIsOversized ? 64 * 1024 + 1 : BingWallpaper.MaxImageBytes + 1;
        using var content = new StreamContent(new UnknownLengthBody(oversized));
        content.Headers.ContentType = new MediaTypeHeaderValue(archiveIsOversized ? "application/json" : "image/jpeg");
        using var client = new HttpClient(new Handler((req, _) =>
            Task.FromResult(req.RequestUri!.AbsoluteUri == Archive && !archiveIsOversized
                ? Metadata(ArchiveImage)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = content })));
        using var bing = new BingWallpaper(config, new WallpaperStore(_dir), client);

        Assert.False(await bing.RefreshAsync(CancellationToken.None));
        Assert.Null(bing.Revision("bing"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnexpectedResponseTypesAreRejected(bool wrongArchiveType)
    {
        var config = CreateConfig("bing");
        using var client = new HttpClient(new Handler((req, _) =>
        {
            var isArchive = req.RequestUri!.AbsoluteUri == Archive;
            Assert.False(wrongArchiveType && !isArchive);
            var response = isArchive ? Metadata(ArchiveImage) : Content(BingJpeg);
            if (isArchive == wrongArchiveType) response.Content.Headers.ContentType = new MediaTypeHeaderValue("text/html");
            return Task.FromResult(response);
        }));
        using var bing = new BingWallpaper(config, new WallpaperStore(_dir), client);

        Assert.False(await bing.RefreshAsync(CancellationToken.None));
        Assert.Null(bing.Revision("bing"));
    }

    [Fact]
    public async Task StoppingTheServiceCancelsThePendingRequest()
    {
        var config = CreateConfig("bing");
        var imageRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var imageCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var client = new HttpClient(new Handler(async (req, ct) =>
        {
            if (req.RequestUri!.AbsoluteUri == Archive) return Metadata(ArchiveImage);
            imageRequested.SetResult();
            try { await Task.Delay(Timeout.Infinite, ct); }
            finally { imageCancelled.SetResult(); }
            throw new InvalidOperationException("The request did not cancel.");
        }));
        using var bing = new BingWallpaper(config, new WallpaperStore(_dir), client);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await bing.StartAsync(deadline.Token);
        await imageRequested.Task.WaitAsync(deadline.Token);
        await bing.StopAsync(deadline.Token);
        await imageCancelled.Task.WaitAsync(deadline.Token);
        Assert.Null(bing.Revision("bing"));
    }

    private ConfigStore CreateConfig(string theme, bool autoAccent = false, string resolution = "1080p")
    {
        var config = new ConfigStore(Path.Combine(_dir, "config.json"));
        Assert.Null(config.Save(WallpaperSettings(theme, resolution, autoAccent)));
        return config;
    }

    private static string WallpaperSettings(string theme, string resolution, bool autoAccent = false) =>
        JsonSerializer.Serialize(new { display = new { theme, wallpaper = new { bingResolution = resolution, autoAccent } } });

    private static byte[] SizedJpeg(int w, int h) =>
        [0xff, 0xd8, 0xff, 0xc0, 0, 11, 8, (byte)(h >> 8), (byte)h, (byte)(w >> 8), (byte)w, 1, 1, 0x11, 0, 0xff, 0xd9];

    private static HttpResponseMessage Metadata(string url) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(new { images = new[] { new { url } } }),
    };

    private static HttpResponseMessage Content(byte[] bytes) => new(HttpStatusCode.OK)
    {
        Content = new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue("image/jpeg") } },
    };

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class UnknownLengthBody(int length) : MemoryStream(new byte[length])
    {
        public override bool CanSeek => false;
    }
}
