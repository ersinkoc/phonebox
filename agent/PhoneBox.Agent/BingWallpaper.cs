using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.WebUtilities;

namespace PhoneBox.Agent;

/// <summary>Downloads the Bing daily wallpaper when selected and keeps the last usable image across restarts.</summary>
internal sealed class BingWallpaper : BackgroundService
{
    private const string BingHost = "cn.bing.com";
    private const string BingOrigin = "https://" + BingHost;
    private const string ArchiveSuffix = "_1920x1080.jpg";
    private static readonly Uri Archive = new(BingOrigin + "/HPImageArchive.aspx?format=js&idx=0&n=1&mkt=zh-CN");
    private static readonly Regex ImageId = new(@"\AOHR\.[A-Za-z0-9][A-Za-z0-9_-]*_1920x1080\.jpg\z");
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private const int MaxMetadataBytes = 64 * 1024;
    internal const int MaxImageBytes = 8 * 1024 * 1024;

    private sealed record Picture(byte[] Bytes, long Revision);

    private readonly ConfigStore _config;
    private readonly WallpaperStore _uploads;
    private readonly HttpClient _http;
    private readonly string _path;
    private Picture? _cached;
    private Uri? _cachedUri;

    public BingWallpaper(ConfigStore config, WallpaperStore uploads, HttpClient http)
    {
        _config = config;
        _uploads = uploads;
        _http = http;
        _path = Path.Combine(config.DataDir, "wallpaper.bing.jpg");
        _cached = Load(_path);
    }

    private string? SelectedResolution => _config.Get().Display is { Theme: DisplayConfig.BingTheme } display
        ? display.Wallpaper.BingResolution : null;

    internal long? CachedRevision(string theme) =>
        theme == DisplayConfig.BingTheme ? Volatile.Read(ref _cached)?.Revision : null;

    internal long? Revision(string theme) => CachedRevision(theme) ?? _uploads.Revision();

    internal (byte[] Bytes, string ContentType)? Read(string theme) =>
        theme == DisplayConfig.BingTheme && Volatile.Read(ref _cached) is { } cached
            ? (cached.Bytes, "image/jpeg")
            : _uploads.Read();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(CheckInterval);
        Task<bool>? refresh = null;
        CancellationTokenSource? active = null;
        string? selection = null;
        var next = DateTimeOffset.MinValue;
        try
        {
            // Polling the selection picks up settings saves and hand edits, and cancels stale downloads.
            do
            {
                var wanted = SelectedResolution;
                if (wanted != selection)
                {
                    active?.Cancel();
                    selection = wanted;
                    next = DateTimeOffset.MinValue;
                }

                if (refresh is { IsCompleted: true })
                {
                    var ok = await refresh;
                    if (!active!.IsCancellationRequested)
                        next = DateTimeOffset.UtcNow + (ok ? RefreshInterval : RetryInterval);
                    active.Dispose();
                    active = null;
                    refresh = null;
                }

                if (selection is not null && refresh is null && DateTimeOffset.UtcNow >= next)
                {
                    active = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    refresh = RefreshAsync(selection, active.Token);
                }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        finally
        {
            if (active is not null)
            {
                active.Cancel();
                try { await refresh!; }
                finally { active.Dispose(); }
            }
        }
    }

    internal Task<bool> RefreshAsync(CancellationToken ct) => SelectedResolution is { } resolution
        ? RefreshAsync(resolution, ct) : Task.FromResult(false);

    /// <returns>True when today's image at the chosen resolution is cached.</returns>
    private async Task<bool> RefreshAsync(string resolution, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return false;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(RequestTimeout);
        try
        {
            var token = deadline.Token;
            if (await Fetch(Archive, MaxMetadataBytes, token) is not { } metadata || GetImageId(metadata) is not { } id)
                return false;
            var size = resolution switch
            {
                "2k" => (2560, 1440),
                "4k" => (3840, 2160),
                _ => (1920, 1080),
            };
            var uri = ImageUri(id, resolution, size);
            if (uri == _cachedUri) return true;
            if (SelectedResolution != resolution || token.IsCancellationRequested) return false;
            if (await Fetch(uri, MaxImageBytes, token) is not { } bytes ||
                !IsJpeg(bytes) || PhotoFrame.SizeOf(bytes, "image/jpeg") != size)
                return false;
            var revision = WallpaperStore.ContentRevision(bytes);

            lock (Program.IconCommit)
            {
                if (SelectedResolution != resolution || token.IsCancellationRequested) return false;
                var before = Revision(DisplayConfig.BingTheme);
                if (_cached?.Revision != revision)
                {
                    Save(bytes);
                    Volatile.Write(ref _cached, new Picture(bytes, revision));
                }
                _cachedUri = uri;
                if (before != revision) StateSignal.Poke();
            }
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or JsonException or OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<byte[]?> Fetch(Uri uri, int limit, CancellationToken ct)
    {
        using var res = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!res.IsSuccessStatusCode || res.Content.Headers.ContentLength > limit) return null;
        var type = res.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
        if (uri == Archive ? type is not ("application/json" or "text/javascript") : type != "image/jpeg") return null;
        using var stream = await res.Content.ReadAsStreamAsync(ct);
        return await WallpaperStore.ReadBounded(stream, limit, ct);
    }

    private static string? GetImageId(byte[] metadata)
    {
        using var doc = JsonDocument.Parse(metadata);
        if (doc.RootElement.ValueKind != JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("images", out var images) ||
            images.ValueKind != JsonValueKind.Array || images.GetArrayLength() == 0 ||
            images[0].ValueKind != JsonValueKind.Object ||
            !images[0].TryGetProperty("url", out var value) || value.ValueKind != JsonValueKind.String ||
            value.GetString() is not { Length: > 0 and <= 2048 } path ||
            !Uri.TryCreate(Archive, path, out var url) ||
            url.Scheme != Uri.UriSchemeHttps || url.Host != BingHost || !url.IsDefaultPort ||
            url.AbsolutePath != "/th" || url.UserInfo.Length != 0 || url.Fragment.Length != 0)
            return null;

        var query = QueryHelpers.ParseQuery(url.Query);
        if (!query.TryGetValue("id", out var ids) || ids.Count != 1 ||
            ids[0] is not { Length: <= 240 } id || !ImageId.IsMatch(id))
            return null;

        return id;
    }

    private static Uri ImageUri(string id, string resolution, (int Width, int Height) size)
    {
        var url = BingOrigin + "/th?id=";
        if (resolution == WallpaperConfig.DefaultBingResolution) return new Uri(url + Uri.EscapeDataString(id));

        // Bing serves the larger sizes by resizing the UHD original.
        var original = Uri.EscapeDataString(id[..^ArchiveSuffix.Length] + "_UHD.jpg");
        return new Uri(string.Create(CultureInfo.InvariantCulture, $"{url}{original}&w={size.Width}&h={size.Height}"));
    }

    private static bool IsJpeg(byte[] bytes) =>
        bytes.Length >= 5 && WallpaperStore.LooksValid(".jpg", bytes) && bytes[^2] == 0xff && bytes[^1] == 0xd9;

    private static Picture? Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var file = File.OpenRead(path);
            if (file.Length > MaxImageBytes) return null;
            var bytes = new byte[(int)file.Length];
            file.ReadExactly(bytes);
            return IsJpeg(bytes) ? new Picture(bytes, WallpaperStore.ContentRevision(bytes)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private void Save(byte[] bytes)
    {
        Directory.CreateDirectory(_config.DataDir);
        var temp = _path + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, _path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
