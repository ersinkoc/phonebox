using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>The Photo frame's public Google Photos source: domain validation, HTML extraction and proxy refresh.</summary>
public sealed class GooglePhotosPhotoTests : IDisposable
{
    private const string ShortUrl = "https://photos.app.goo.gl/AbCdEf123";
    private const string ShareUrl = "https://photos.google.com/share/FAKE?key=album-key";
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xC0, 0x00, 0x11, 0x08, 0x00, 0x10, 0x00, 0x10, 0x03, 0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01, 0xFF, 0xD9];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-google-photos-" + Guid.NewGuid().ToString("N"));
    public GooglePhotosPhotoTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private sealed class FakeGooglePhotos(string html, HttpStatusCode htmlStatus = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int AlbumRequests { get; private set; }
        public List<string> AlbumRequestUris { get; } = [];
        public int ImageRequests { get; private set; }
        public List<string> ImageRequestUris { get; } = [];
        public HttpStatusCode? ImageStatus { get; set; }
        public HttpStatusCode HtmlStatus { get; set; } = htmlStatus;
        public string Html { get; set; } = html;
        public Func<Uri, int, HttpStatusCode>? ImageResponse { get; set; }
        public Action<int>? AlbumRequestAction { get; set; }
        public Uri? RedirectLocation { get; set; }
        public string? LastUserAgent { get; private set; }
        public TrackingHttpContent? LastRedirectContent { get; private set; }

        public sealed class TrackingHttpContent : HttpContent
        {
            public bool IsDisposed { get; private set; }

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
                Task.CompletedTask;

            protected override bool TryComputeLength(out long length)
            {
                length = 0;
                return true;
            }

            protected override void Dispose(bool disposing)
            {
                IsDisposed = true;
                base.Dispose(disposing);
            }
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastUserAgent = request.Headers.TryGetValues("User-Agent", out var values) ? values.FirstOrDefault() : null;
            if (request.RequestUri!.Host == "lh3.googleusercontent.com")
            {
                ImageRequests++;
                ImageRequestUris.Add(request.RequestUri.AbsoluteUri);
                var status = ImageResponse?.Invoke(request.RequestUri, ImageRequests)
                    ?? ImageStatus
                    ?? HttpStatusCode.OK;
                return Task.FromResult(status == HttpStatusCode.OK
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Jpeg) }
                    : new HttpResponseMessage(status));
            }
            AlbumRequests++;
            AlbumRequestUris.Add(request.RequestUri!.AbsoluteUri);
            AlbumRequestAction?.Invoke(AlbumRequests);
            if (RedirectLocation is { } location)
            {
                var redirect = RedirectLocation;
                RedirectLocation = null;
                LastRedirectContent = new TrackingHttpContent();
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)
                {
                    Headers = { Location = redirect },
                    Content = LastRedirectContent,
                });
            }
            return Task.FromResult(new HttpResponseMessage(HtmlStatus)
            {
                Content = new StringContent(Html, Encoding.UTF8, "text/html"),
            });
        }
    }

    private (PhotoFrame Frame, ConfigStore Store) Frame(FakeGooglePhotos fake, bool widget = true, Func<long>? now = null)
    {
        var path = Path.Combine(_dir, "config.json");
        var widgets = widget ? "[{\"id\":\"w\",\"type\":\"photos\",\"x\":0,\"y\":0,\"w\":6,\"h\":4,\"options\":{}}]" : "[]";
        File.WriteAllText(path, $$"""
            {"photos":{"source":"googlephotos","googlePhotosUrl":"{{ShareUrl}}"},
             "pages":[{"id":"p","title":"P","widgets":{{widgets}}}]}
            """);
        var store = new ConfigStore(path);
        return (new PhotoFrame(store, NullLogger<PhotoFrame>.Instance)
        {
            CacheDir = Path.Combine(_dir, "cache"),
            GooglePhotosHandler = fake,
            Now = now ?? (() => Environment.TickCount64),
        }, store);
    }

    [Theory]
    [InlineData(ShortUrl)]
    [InlineData(ShareUrl)]
    [InlineData("http://photos.google.com/share/FAKE")]
    public void OnlyPublicGooglePhotosAlbumHostsAreAccepted(string url)
    {
        Assert.NotNull(GooglePhotosClient.ParseAlbumUrl(url));
    }

    [Theory]
    [InlineData("https://example.com/share/FAKE")]
    [InlineData("https://evilphotos.google.com/share/FAKE")]
    [InlineData("https://photos.google.com/other/FAKE")]
    [InlineData("https://photos.app.goo.gl/")]
    [InlineData("not a url")]
    [InlineData("https://photos.google.com/share/")]
    [InlineData("https://photos.google.com/share//")]
    public void OtherDomainsAndMalformedLinksAreRejected(string url)
    {
        Assert.Null(GooglePhotosClient.ParseAlbumUrl(url));
    }

    [Theory]
    [InlineData("googlephotos", "https://example.com/share/FAKE", true)]
    [InlineData(" GOOGLEPHOTOS ", "https://example.com/share/FAKE", true)]
    [InlineData(" GOOGLEPHOTOS ", "https://photos.google.com/share/FAKE", false)]
    [InlineData("GooglePhotos", "https://photos.app.goo.gl/AbCdEf123", false)]
    [InlineData(" folder ", "https://example.com/share/FAKE", false)]
    public void ProposedSettingsUseNormalizedGooglePhotosSource(string source, string url, bool invalid)
    {
        var proposed = JsonSerializer.Deserialize<AgentConfig>(
            JsonSerializer.Serialize(new
            {
                photos = new { source, googlePhotosUrl = url },
            }),
            ConfigStore.ReadOpts)!;

        Assert.Equal(invalid, Program.InvalidGooglePhotosAlbum(proposed));
    }

    [Fact]
    public void ExtractsDeduplicatesFormatsAndFiltersSmallAvatars()
    {
        const string One = "https://lh3.googleusercontent.com/album/a12345678901234567890=s2048-c-no";
        const string Avatar = "https://lh3.googleusercontent.com/a/avatar123456789012345=s48-c";
        var html = "<script>\"" + One + "\";\"" + One + "\"</script><img src=\"" + Avatar + "\">";

        var photos = GooglePhotosClient.ExtractPhotoUrls(html);

        Assert.Single(photos);
        Assert.Equal("https://lh3.googleusercontent.com/album/a12345678901234567890=w1920-h1080-no", photos[0]);
        Assert.DoesNotContain(photos, p => p.Contains("s48") || p.Contains("avatar"));
    }

    [Fact]
    public async Task ValidateAndFetchUseTheLocalProxyAndBrowserUserAgent()
    {
        const string One = "https://lh3.googleusercontent.com/album/a12345678901234567890=s2048-c-no";
        var fake = new FakeGooglePhotos($"<script>\"{One}\"</script>");
        var (frame, _) = Frame(fake);

        var (photos, error) = await frame.GooglePhotosValidate(ShareUrl, CancellationToken.None);
        Assert.Null(error);
        Assert.Single(photos!);

        frame.ScanNow();
        var list = frame.List();
        Assert.Single(list.Ids);
        var (bytes, type, fetchError) = await frame.Get(list.Ids[0], CancellationToken.None);
        Assert.Null(fetchError);
        Assert.Equal("image/jpeg", type);
        Assert.Equal(Jpeg, bytes);
        Assert.StartsWith("Mozilla/5.0", fake.LastUserAgent);
        Assert.Equal(1, fake.ImageRequests);
    }

    [Theory]
    [InlineData("https://evil.example/share/FAKE")]
    [InlineData("ftp://photos.google.com/share/FAKE")]
    [InlineData("https://photos.google.com/share/")]
    public async Task ValidateRejectsInvalidLinksWithoutRequestingGoogle(string url)
    {
        var fake = new FakeGooglePhotos("");
        var (frame, _) = Frame(fake);

        var (photos, error) = await frame.GooglePhotosValidate(url, CancellationToken.None);

        Assert.Null(photos);
        Assert.Equal(GooglePhotosClient.InvalidUrl, error);
        Assert.Equal(0, fake.AlbumRequests);
    }

    [Fact]
    public async Task APrivateOrEmptyAlbumHasFriendlyFeedback()
    {
        var privateAlbum = new FakeGooglePhotos("", HttpStatusCode.Forbidden);
        var (frame, _) = Frame(privateAlbum);
        Assert.Equal(GooglePhotosClient.PrivateAlbum, (await frame.GooglePhotosValidate(ShareUrl, CancellationToken.None)).Error);

        var empty = new FakeGooglePhotos("<html>No public photos here</html>");
        var (emptyFrame, _) = Frame(empty);
        Assert.Equal(GooglePhotosClient.EmptyAlbum, (await emptyFrame.GooglePhotosValidate(ShareUrl, CancellationToken.None)).Error);
    }

    [Fact]
    public async Task ExpiredImageInvalidatesTheLibraryForTheNextScan()
    {
        const string One = "https://lh3.googleusercontent.com/album/a12345678901234567890=s2048-c-no";
        var fake = new FakeGooglePhotos($"<script>\"{One}\"</script>");
        var (frame, _) = Frame(fake);
        frame.ScanNow();
        var id = frame.List().Ids.Single();

        fake.ImageStatus = HttpStatusCode.Forbidden;
        var (_, _, error) = await frame.Get(id, CancellationToken.None);

        Assert.Equal("That photo is no longer available", error);
        Assert.Equal(2, fake.ImageRequests); // original request, then one retry after immediate HTML renewal
        Assert.Equal(2, fake.AlbumRequests); // initial scan, then one renewal scan
        Assert.Single(frame.List().Ids); // renewed URLs replace the expired library entry
    }

    [Fact]
    public async Task ExpiredImageRenewsByStableIdentityInsteadOfAlbumIndex()
    {
        const string One = "https://lh3.googleusercontent.com/album/a12345678901234567890=s2048-c-no";
        const string Two = "https://lh3.googleusercontent.com/album/b12345678901234567890=s2048-c-no";
        const string Inserted = "https://lh3.googleusercontent.com/album/c12345678901234567890=s2048-c-no";
        var fake = new FakeGooglePhotos($"<script>\"{One}\";\"{Two}\"</script>");
        var (frame, _) = Frame(fake);
        frame.ScanNow();
        var id = frame.List().Ids[0];

        fake.Html = $"<script>\"{Inserted}\";\"{One}\";\"{Two}\"</script>";
        fake.ImageResponse = (uri, requestNumber) =>
            uri.AbsoluteUri.Contains("/a12345678901234567890")
                ? requestNumber == 1
                    ? HttpStatusCode.Forbidden
                    : HttpStatusCode.OK
                : HttpStatusCode.OK;

        var (bytes, _, error) = await frame.Get(id, CancellationToken.None);

        Assert.Null(error);
        Assert.Equal(Jpeg, bytes);
        Assert.Equal(2, fake.ImageRequests);
        Assert.Contains(fake.ImageRequestUris, uri => uri.Contains("/a12345678901234567890"));
        Assert.DoesNotContain(fake.ImageRequestUris, uri => uri.Contains("/c12345678901234567890"));
    }

    [Fact]
    public async Task ExpiredImageWithoutRenewedIdentityPublishesListAndReturnsUnavailable()
    {
        const string One = "https://lh3.googleusercontent.com/album/a12345678901234567890=s2048-c-no";
        const string Replacement = "https://lh3.googleusercontent.com/album/c12345678901234567890=s2048-c-no";
        var fake = new FakeGooglePhotos($"<script>\"{One}\"</script>");
        var (frame, _) = Frame(fake);
        frame.ScanNow();
        var oldId = frame.List().Ids.Single();

        fake.Html = $"<script>\"{Replacement}\"</script>";
        fake.ImageStatus = HttpStatusCode.Forbidden;

        var (_, _, error) = await frame.Get(oldId, CancellationToken.None);

        Assert.Equal("That photo is no longer available", error);
        Assert.Equal(1, fake.ImageRequests);
        Assert.Single(frame.List().Ids);
        Assert.NotEqual(oldId, frame.List().Ids.Single());
    }

    [Fact]
    public async Task TransientRenewalFailureKeepsTheGoodLibraryAndRetries()
    {
        const string One = "https://lh3.googleusercontent.com/album/a12345678901234567890=s2048-c-no";
        var fake = new FakeGooglePhotos($"<script>\"{One}\"</script>");
        var (frame, _) = Frame(fake);
        frame.ScanNow();
        var id = frame.List().Ids.Single();

        fake.ImageStatus = HttpStatusCode.Forbidden;
        fake.HtmlStatus = HttpStatusCode.ServiceUnavailable;
        var (_, _, error) = await frame.Get(id, CancellationToken.None);

        Assert.Equal("That photo is no longer available", error);
        Assert.Single(frame.List().Ids);
        Assert.Equal(3, fake.AlbumRequests); // initial scan plus a bounded two-attempt renewal
    }

    [Fact]
    public async Task PermanentRenewalFailureInvalidatesTheInitiatingLibrary()
    {
        const string One = "https://lh3.googleusercontent.com/album/a12345678901234567890=s2048-c-no";
        var fake = new FakeGooglePhotos($"<script>\"{One}\"</script>");
        var (frame, _) = Frame(fake);
        frame.ScanNow();
        var id = frame.List().Ids.Single();

        fake.ImageStatus = HttpStatusCode.Forbidden;
        fake.HtmlStatus = HttpStatusCode.Forbidden;
        var (_, _, error) = await frame.Get(id, CancellationToken.None);

        Assert.Equal("That photo is no longer available", error);
        Assert.Empty(frame.List().Ids);
    }

    [Fact]
    public async Task PermanentRenewalFailureDoesNotInvalidateANewerLibrary()
    {
        const string One = "https://lh3.googleusercontent.com/album/a12345678901234567890=s2048-c-no";
        const string Replacement = "https://lh3.googleusercontent.com/album/c12345678901234567890=s2048-c-no";
        var fake = new FakeGooglePhotos($"<script>\"{One}\"</script>");
        var (frame, _) = Frame(fake);
        frame.ScanNow();
        var id = frame.List().Ids.Single();

        fake.ImageStatus = HttpStatusCode.Forbidden;
        fake.HtmlStatus = HttpStatusCode.Forbidden;
        fake.AlbumRequestAction = requests =>
        {
            if (requests != 2) return;
            const string key = "googlephotos\n" + ShareUrl;
            frame.ReplaceLibrary(
                new PhotoFrame.Library(key,
                    [new PhotoFrame.Photo("newer-photo", Replacement, 0, 0)],
                    0, null),
                frame.Generation);
        };

        var (_, _, error) = await frame.Get(id, CancellationToken.None);

        Assert.Equal("That photo is no longer available", error);
        Assert.Equal(["newer-photo"], frame.List().Ids);
    }

    [Fact]
    public void AStaleGenerationCannotReplaceTheLibrary()
    {
        const string One = "https://lh3.googleusercontent.com/album/a12345678901234567890=s2048-c-no";
        var fake = new FakeGooglePhotos($"<script>\"{One}\"</script>");
        var (frame, _) = Frame(fake);
        frame.ScanNow();
        var before = frame.List();

        var replaced = frame.ReplaceLibrary(
            new PhotoFrame.Library("googlephotos\nother", [], 0, null),
            frame.Generation + 1);

        Assert.False(replaced);
        Assert.Equal(before.Ids, frame.List().Ids);
    }

    [Fact]
    public void GooglePhotosHandlerDoesNotUseAutomaticRedirects()
    {
        Assert.False(PhotoFrame.NewGooglePhotosHandler().AllowAutoRedirect);
    }

    [Fact]
    public void GooglePhotosValidationEndpointIsNotReachableOverWifi()
    {
        Assert.False(Lan.AllowedOverLan("/api/googlephotos/validate"));
        Assert.True(Lan.AllowedOverLan("/api/photos/list"));
    }

    [Fact]
    public async Task ShortLinkRedirectIsValidatedBeforeTheSecondAlbumRequest()
    {
        const string One = "https://lh3.googleusercontent.com/album/a12345678901234567890=s2048-c-no";
        var fake = new FakeGooglePhotos($"<script>\"{One}\"</script>")
        {
            RedirectLocation = new Uri(ShareUrl),
        };
        var (frame, _) = Frame(fake);

        var (photos, error) = await frame.GooglePhotosValidate(ShortUrl, CancellationToken.None);

        Assert.Null(error);
        Assert.Single(photos!);
        Assert.Equal(2, fake.AlbumRequests);
        Assert.Equal([ShortUrl, ShareUrl], fake.AlbumRequestUris);
    }

    [Fact]
    public async Task AlbumRedirectToAnUnallowedHostIsRejected()
    {
        var fake = new FakeGooglePhotos("")
        {
            RedirectLocation = new Uri("https://evil.example/album"),
        };
        var (frame, _) = Frame(fake);

        var (photos, error) = await frame.GooglePhotosValidate(ShortUrl, CancellationToken.None);

        Assert.Null(photos);
        Assert.Equal(GooglePhotosClient.Unreachable, error);
        Assert.Equal(1, fake.AlbumRequests);
        Assert.True(fake.LastRedirectContent!.IsDisposed);
    }

    [Fact]
    public async Task HttpRedirectDowngradeFromHttpsIsRejected()
    {
        var fake = new FakeGooglePhotos("")
        {
            RedirectLocation = new Uri("http://photos.google.com/share/FAKE"),
        };
        var (frame, _) = Frame(fake);

        var (photos, error) = await frame.GooglePhotosValidate(ShortUrl, CancellationToken.None);

        Assert.Null(photos);
        Assert.Equal(GooglePhotosClient.Unreachable, error);
        Assert.Equal(1, fake.AlbumRequests);
        Assert.True(fake.LastRedirectContent!.IsDisposed);
    }

    [Fact]
    public async Task ExplicitHttpAlbumLinkIsSupported()
    {
        const string One = "https://lh3.googleusercontent.com/album/a12345678901234567890=s2048-c-no";
        const string HttpUrl = "http://photos.google.com/share/FAKE";
        const string HttpRedirectUrl = "http://photos.google.com/share/FAKE?key=album-key";
        var fake = new FakeGooglePhotos($"<script>\"{One}\"</script>")
        {
            RedirectLocation = new Uri(HttpRedirectUrl),
        };
        var (frame, _) = Frame(fake);

        var (photos, error) = await frame.GooglePhotosValidate(HttpUrl, CancellationToken.None);

        Assert.Null(error);
        Assert.Single(photos!);
        Assert.Equal([HttpUrl, HttpRedirectUrl], fake.AlbumRequestUris);
    }
}
