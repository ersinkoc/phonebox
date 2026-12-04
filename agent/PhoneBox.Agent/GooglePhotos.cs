using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>The settings page's request to validate a public Google Photos album.</summary>
public sealed record GooglePhotosAlbumRequest(string? Url);

/// <summary>Reads public shared Google Photos albums without the OAuth API.</summary>
internal sealed class GooglePhotosClient(HttpClient http)
{
    internal const int MaxPhotos = 5000;
    private const long MaxHtmlBytes = 8L * 1024 * 1024, MaxImageBytes = 12L * 1024 * 1024;
    private const string BrowserUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";
    internal const string InvalidUrl = "invalid_url";
    internal const string PrivateAlbum = "private_album";
    internal const string EmptyAlbum = "empty_album";
    internal const string TooLarge = "too_large";
    internal const string HttpError = "http_error";
    internal const string TemporarilyUnavailable = "temporarily_unavailable";
    internal const string Timeout = "timeout";
    internal const string Unreachable = "unreachable";

    internal TimeSpan RequestTimeout { get; init; } = TimeSpan.FromSeconds(30);

    internal static Uri? ParseAlbumUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("http" or "https") || uri.UserInfo.Length > 0) return null;
        if (uri.Host.Equals("photos.app.goo.gl", StringComparison.OrdinalIgnoreCase))
            return uri.AbsolutePath.Length > 1 ? uri : null;
        if (uri.Host.Equals("photos.google.com", StringComparison.OrdinalIgnoreCase) && uri.AbsolutePath.StartsWith("/share/", StringComparison.OrdinalIgnoreCase))
            return uri.AbsolutePath.Length > "/share/".Length && uri.AbsolutePath["/share/".Length] != '/' ? uri : null;
        return null;
    }

    internal static string AlbumErrorText(string? code) => code switch
    {
        InvalidUrl => "Enter a public Google Photos album link",
        PrivateAlbum => "This Google Photos album is private or can't be read",
        EmptyAlbum => "No photos were found in this Google Photos album",
        TooLarge => "The Google Photos answer is too large",
        TemporarilyUnavailable => "Google Photos is temporarily unavailable",
        Timeout => "Google Photos didn't answer in time",
        Unreachable => "Google Photos can't be reached",
        HttpError => "Google Photos answered with an HTTP error",
        _ => "Google Photos can't be read",
    };

    private static bool AllowedAlbumRedirectHost(Uri uri) =>
        uri.Host.Equals("photos.google.com", StringComparison.OrdinalIgnoreCase)
        || uri.Host.Equals("photos.app.goo.gl", StringComparison.OrdinalIgnoreCase)
        || uri.Host.Equals("lh3.googleusercontent.com", StringComparison.OrdinalIgnoreCase);

    private static bool AllowedImageRedirectHost(Uri uri) =>
        uri.Host.Equals("lh3.googleusercontent.com", StringComparison.OrdinalIgnoreCase);

    private async Task<HttpResponseMessage> SendWithValidatedRedirects(
        HttpRequestMessage initial,
        Func<Uri, bool> allowedHost,
        CancellationToken ct)
    {
        Uri current = initial.RequestUri ?? throw new InvalidOperationException("A Google Photos request has no URL");
        HttpRequestMessage? req = null;
        try
        {
            for (var redirect = 0; redirect <= 5; redirect++)
            {
                if (redirect == 0)
                {
                    req = initial;
                }
                else
                {
                    req = new HttpRequestMessage(HttpMethod.Get, current);
                    req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
                    req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
                }

                if (req.RequestUri is not { } requestUri
                    || requestUri.Scheme is not ("http" or "https")
                    || requestUri.UserInfo.Length > 0
                    || !allowedHost(requestUri))
                    throw new InvalidOperationException("Google Photos redirected to a host that isn't allowed");

                var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                if (res.StatusCode is not (
                    HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or HttpStatusCode.SeeOther
                    or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))
                    return res;
                if (res.Headers.Location is not { } location)
                    return res;
                try
                {
                    var target = location.IsAbsoluteUri ? location : new Uri(current, location);
                    if (target.Scheme is not ("http" or "https")
                        || target.UserInfo.Length > 0
                        || !allowedHost(target)
                        || (current.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
                            && target.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase)))
                        throw new InvalidOperationException("Google Photos returned a redirect to a host that isn't allowed");
                    if (redirect == 5)
                        throw new InvalidOperationException("Google Photos returned too many redirects");
                    current = target;
                }
                catch
                {
                    res.Dispose();
                    throw;
                }
                res.Dispose();
                req = null;
            }
            throw new InvalidOperationException("Google Photos returned too many redirects");
        }
        finally
        {
            if (req is not null && req != initial) req.Dispose();
        }
    }

    internal async Task<(IReadOnlyList<string>? Photos, string? Error)> LoadAlbum(Uri album, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(RequestTimeout);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, album);
            req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            using var res = await SendWithValidatedRedirects(req, AllowedAlbumRedirectHost, limit.Token);
            if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                return (null, PrivateAlbum);
            if (!res.IsSuccessStatusCode)
                return (null, res.StatusCode >= HttpStatusCode.InternalServerError
                    ? TemporarilyUnavailable
                    : HttpError);
            var final = res.RequestMessage?.RequestUri;
            if (final is not null && final.Host is not null
                && !final.Host.Equals("photos.google.com", StringComparison.OrdinalIgnoreCase)
                && !final.Host.Equals("photos.app.goo.gl", StringComparison.OrdinalIgnoreCase)
                && !final.Host.Equals("lh3.googleusercontent.com", StringComparison.OrdinalIgnoreCase))
                return (null, PrivateAlbum);
            if (res.Content.Headers.ContentLength > MaxHtmlBytes)
                return (null, TooLarge);
            var html = await ReadTextCapped(res.Content, MaxHtmlBytes, limit.Token);
            if (html is null) return (null, TooLarge);
            var photos = ExtractPhotoUrls(html);
            return photos.Count == 0
                ? (null, EmptyAlbum)
                : (photos, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return (null, Timeout); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
        {
            return (null, Unreachable);
        }
    }

    internal async Task<(byte[]? Bytes, string? Error)> FetchImage(string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var image)
            || !image.Host.Equals("lh3.googleusercontent.com", StringComparison.OrdinalIgnoreCase)
            || image.Scheme is not ("http" or "https"))
            return (null, "Unknown photo");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(RequestTimeout);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, image);
            req.Headers.TryAddWithoutValidation("User-Agent", BrowserUserAgent);
            using var res = await SendWithValidatedRedirects(req, AllowedImageRedirectHost, limit.Token);
            if (res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                return (null, "expired");
            if (!res.IsSuccessStatusCode)
                return (null, res.StatusCode >= HttpStatusCode.InternalServerError
                    ? "Google Photos is temporarily unavailable"
                    : $"Google Photos answered {(int)res.StatusCode}");
            if (res.Content.Headers.ContentLength > MaxImageBytes)
                return (null, "That photo is too large to show");
            var bytes = await ReadBytesCapped(res.Content, MaxImageBytes, limit.Token);
            if (bytes is null) return (null, "That photo is too large to show");
            if (PhotoFrame.MimeOf(bytes) is not { } mime || PhotoFrame.SizeOf(bytes, mime) is not { } size)
                return (null, "That photo can't be shown");
            if (size.W <= 0 || size.H <= 0 || size.W > 8192 || size.H > 8192
                || (long)size.W * size.H > PhotoFrame.MaxPhonePixels)
                return (null, "That photo is too large to show");
            return (bytes, null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return (null, "Google Photos didn't answer in time"); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException)
        {
            return (null, "Google Photos can't be reached");
        }
    }

    internal static IReadOnlyList<string> ExtractPhotoUrls(string html)
    {
        var text = html.Replace("\\/", "/")
            .Replace("\\u0026", "&")
            .Replace("\\u003d", "=")
            .Replace("&amp;", "&");
        var matches = Regex.Matches(text, @"https://lh3\.googleusercontent\.com/[A-Za-z0-9._~%:/?#+=@!$&'()*+,;-]+", RegexOptions.IgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>(Math.Min(MaxPhotos, 500));
        foreach (Match match in matches)
        {
            var candidate = match.Value.TrimEnd('.', ',', ';', ')', ']', '}');
            if (CleanPhotoUrl(candidate) is not { } url) continue;
            if (seen.Add(url) && result.Count < MaxPhotos) result.Add(url);
        }
        return result;
    }

    internal static string? CleanPhotoUrl(string candidate)
    {
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri)
            || !uri.Host.Equals("lh3.googleusercontent.com", StringComparison.OrdinalIgnoreCase)
            || uri.Scheme is not ("http" or "https"))
            return null;

        var existingSuffix = Regex.Match(uri.AbsolutePath, @"=[A-Za-z0-9_-]*(?:-[A-Za-z0-9_-]+)*$", RegexOptions.None);
        if (existingSuffix.Success)
        {
            var suffix = existingSuffix.Value.ToLowerInvariant();
            foreach (Match small in Regex.Matches(suffix, @"(?:^|[=-])[swh](\d+)"))
            {
                if (int.TryParse(small.Groups[1].Value, out var dimension) && dimension < 200) return null;
            }
        }

        var path = existingSuffix.Success ? uri.AbsolutePath[..existingSuffix.Index] : uri.AbsolutePath;
        if (path.Length < 20) return null;

        var baseUrl = "https://lh3.googleusercontent.com" + path;
        if (!uri.Query.Equals("", StringComparison.Ordinal)) baseUrl += uri.Query;
        if (uri.Query.Length > 0)
        {
            var queryIndex = baseUrl.IndexOf('?');
            baseUrl = baseUrl[..queryIndex] + "=w1920-h1080-no" + baseUrl[queryIndex..];
        }
        else baseUrl += "=w1920-h1080-no";
        return baseUrl;
    }

    private static async Task<string?> ReadTextCapped(HttpContent content, long max, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buffer = new byte[(int)Math.Min(81920, max + 1)];
        int n;
        while ((n = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + n > max) return null;
            ms.Write(buffer, 0, n);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static async Task<byte[]?> ReadBytesCapped(HttpContent content, long max, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buffer = new byte[(int)Math.Min(81920, max + 1)];
        int n;
        while ((n = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + n > max) return null;
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }
}

public sealed partial class PhotoFrame
{
    /// <summary>Test seam: the handler public Google Photos requests go through.</summary>
    internal HttpMessageHandler? GooglePhotosHandler { get; init; }
    /// <summary>Test seam: how long a Google Photos HTTP exchange may take.</summary>
    internal TimeSpan GooglePhotosTimeout { get; init; } = TimeSpan.FromSeconds(30);
    private HttpClient? _googlePhotosHttp;

    private HttpClient GooglePhotosHttp
    {
        get
        {
            lock (_gate)
                return _googlePhotosHttp ??= new HttpClient(GooglePhotosHandler ?? NewGooglePhotosHandler()) { Timeout = TimeSpan.FromSeconds(30) };
        }
    }

    internal static SocketsHttpHandler NewGooglePhotosHandler() => new()
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    };

    internal async Task<(IReadOnlyList<string>? Photos, string? Error)> GooglePhotosValidate(string? url, CancellationToken ct)
    {
        if (GooglePhotosClient.ParseAlbumUrl(url) is not { } album)
            return (null, GooglePhotosClient.InvalidUrl);
        var client = new GooglePhotosClient(GooglePhotosHttp) { RequestTimeout = GooglePhotosTimeout };
        var (photos, error) = await client.LoadAlbum(album, ct);
        return (photos, error);
    }

    private sealed class GooglePhotosSource(PhotoFrame owner, Uri album) : IPhotoSource
    {
        public string Key { get; } = "googlephotos\n" + album.AbsoluteUri;
        public string ScanError => "The Google Photos album can't be read";
        public TimeSpan RefreshInterval => TimeSpan.FromHours(1);
        private GooglePhotosClient Client => new(owner.GooglePhotosHttp) { RequestTimeout = owner.GooglePhotosTimeout };

        public Library Scan(CancellationToken ct)
        {
            var (urls, error) = Client.LoadAlbum(album, ct).GetAwaiter().GetResult();
            if (urls is null)
                return new(Key, [], 0, GooglePhotosClient.AlbumErrorText(error),
                    error is GooglePhotosClient.Unreachable or GooglePhotosClient.Timeout or GooglePhotosClient.TemporarilyUnavailable);
            var photos = urls.Select(url =>
                new Photo(IdOf("googlephotos:" + album.AbsoluteUri, StablePhotoIdentity(url)), url, 0, 0)).ToList();
            return new(Key, photos, 0, photos.Count == 0 ? "No photos in the album" : null);
        }

        private static string StablePhotoIdentity(string url)
        {
            if (Uri.TryCreate(url, UriKind.Absolute, out var uri)
                && uri.Host.Equals("lh3.googleusercontent.com", StringComparison.OrdinalIgnoreCase))
            {
                var path = uri.AbsolutePath;
                var suffix = Regex.Match(path, @"=[A-Za-z0-9_-]*(?:-[A-Za-z0-9_-]+)*$", RegexOptions.None);
                if (suffix.Success) path = path[..suffix.Index];
                return uri.Host.ToLowerInvariant() + path;
            }
            return url;
        }

        private async Task<(IReadOnlyList<string>? Photos, string? Error, int Generation)> RenewAlbum(int generation, CancellationToken ct)
        {
            string? lastError = null;
            for (var attempt = 0; attempt < 2; attempt++)
            {
                lock (owner._gate)
                    if (owner._generation != generation) return (null, null, generation);
                var (photos, error) = await Client.LoadAlbum(album, ct);
                lock (owner._gate)
                    if (owner._generation != generation) return (null, null, generation);
                if (photos is { Count: > 0 }) return (photos, null, generation);
                lastError = error;
                if (error is not (GooglePhotosClient.Unreachable or GooglePhotosClient.Timeout or GooglePhotosClient.TemporarilyUnavailable))
                    return (null, error, generation);
                if (attempt == 0) await Task.Delay(TimeSpan.FromMilliseconds(250), ct);
            }
            return (null, lastError, generation);
        }

        public async Task<(byte[]? Bytes, string? Type, string? Error)> Fetch(Photo photo, int generation, CancellationToken ct)
        {
            var cache = System.IO.Path.Combine(owner.CacheDir, CacheKey(photo) + ".jpg");
            Library? expectedLibrary;
            lock (owner._gate)
            {
                if (owner._generation != generation || owner._library is not { } current || current.Key != Key)
                    return (null, null, "That photo is no longer available");
                expectedLibrary = current;
            }
            try
            {
                if (File.Exists(cache) && File.GetLastWriteTimeUtc(cache) > DateTime.UtcNow.AddHours(-24))
                {
                    var cached = await File.ReadAllBytesAsync(cache, ct);
                    lock (owner._gate)
                        if (owner._generation != generation) return (null, null, "That photo is no longer available");
                    if (MimeOf(cached) is { } cachedMime) return (cached, cachedMime, null);
                }

                lock (owner._gate)
                    if (owner._generation != generation) return (null, null, "That photo is no longer available");
                var (bytes, error) = await Client.FetchImage(photo.Path, ct);
                lock (owner._gate)
                    if (owner._generation != generation) return (null, null, "That photo is no longer available");
                if (bytes is null)
                {
                    if (error == "expired")
                    {
                        var (renewed, renewalError, renewalGeneration) = await RenewAlbum(generation, ct);
                        if (renewed is { Count: > 0 })
                        {
                            var renewedPhotos = renewed.Select(url =>
                                new Photo(IdOf("googlephotos:" + album.AbsoluteUri, StablePhotoIdentity(url)), url, 0, 0)).ToList();
                            if (!owner.ReplaceLibrary(new Library(Key, renewedPhotos, 0, null), renewalGeneration))
                                return (null, null, "That photo is no longer available");
                            var matches = renewedPhotos.Where(candidate => candidate.Id == photo.Id).Take(2).ToList();
                            if (matches.Count == 1)
                            {
                                lock (owner._gate)
                                    if (owner._generation != renewalGeneration) return (null, null, "That photo is no longer available");
                                var (retry, retryError) = await Client.FetchImage(matches[0].Path, ct);
                                lock (owner._gate)
                                    if (owner._generation != renewalGeneration) return (null, null, "That photo is no longer available");
                                if (retry is not null && MimeOf(retry) is { } retryMime)
                                {
                                    var retryCache = System.IO.Path.Combine(owner.CacheDir, CacheKey(matches[0]) + ".jpg");
                                    owner.WriteCache(retryCache, retry, renewalGeneration);
                                    return (retry, retryMime, null);
                                }
                            }
                        }
                        else if (renewalError is not (GooglePhotosClient.Unreachable or GooglePhotosClient.Timeout or GooglePhotosClient.TemporarilyUnavailable))
                            owner.InvalidateLibrary(Key, generation, expectedLibrary);
                    }
                    return (null, null, error == "expired" ? "That photo is no longer available" : "That photo can't be shown");
                }
                if (MimeOf(bytes) is not { } mime) return (null, null, "That photo can't be shown");

                owner.WriteCache(cache, bytes, generation);
                return (bytes, mime, null);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                owner.LogPhotoDebug("google photos photo {Id} can't be shown", photo.Id);
                return (null, null, "That photo can't be shown");
            }
        }
    }
}
