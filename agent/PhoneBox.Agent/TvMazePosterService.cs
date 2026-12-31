using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// Optional keyless TV poster lookup backed exclusively by the public TVMaze API (api.tvmaze.com)
/// and static.tvmaze.com images. Disabled by default until a Now playing widget enables "videoPosters".
/// Posters are cached in memory only under dedicated ArtIds served by GET /api/art.
/// </summary>
public sealed partial class TvMazePosterService : IDisposable
{
    internal const int FirstArtId = 2_000_000_000;
    private const int MaxCacheEntries = 128;
    private const int MaxPosters = 64;
    private const int MaxPosterBytes = 4 * 1024 * 1024;
    private const long CacheHitMs = 24L * 60 * 60 * 1000;
    private const long CacheMissMs = 30L * 60 * 1000;

    private static readonly HashSet<string> AllowedPosterHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "static.tvmaze.com",
    };

    private readonly ILogger<TvMazePosterService> _log;
    private readonly ConfigStore _config;
    private readonly HttpClient _http;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (int ArtId, long Until, long LastUsed)> _cache = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    private readonly Dictionary<int, (AlbumArt Art, long LastUsed)> _posters = [];
    private int _nextArtId = FirstArtId;

    public TvMazePosterService(ILogger<TvMazePosterService> log, ConfigStore config, HttpMessageHandler? handler = null)
    {
        _log = log;
        _config = config;
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AllowAutoRedirect = false,
            AutomaticDecompression = DecompressionMethods.All,
        })
        {
            Timeout = TimeSpan.FromSeconds(10),
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"PhoneBox/{AppPaths.Version} (+https://github.com/ersinkoc/phonebox)");
    }

    public static bool PostersAllowed(AgentConfig cfg) =>
        cfg.Widgets(enabledPagesOnly: true).Any(w => w.Type == "media" && w.Bool("videoPosters") == true);

    public AlbumArt? Art(int id)
    {
        if (id < FirstArtId) return null;
        lock (_gate)
        {
            if (!_posters.TryGetValue(id, out var entry)) return null;
            _posters[id] = (entry.Art, Environment.TickCount64);
            return entry.Art;
        }
    }

    public MediaSnapshot? Enrich(MediaSnapshot? snap)
    {
        if (snap is null || snap.MediaKind != "video" || string.IsNullOrWhiteSpace(snap.Title))
            return snap;

        if (!PostersAllowed(_config.Get()))
            return snap;

        var parsed = VideoDetector.Normalize(snap.Title, snap.Artist, snap.Album, snap.App);
        if (string.IsNullOrWhiteSpace(parsed.CleanTitle) || parsed.CleanTitle.Length < 2)
            return snap;

        var yearPart = parsed.Year is > 0 ? $"|y{parsed.Year}" : "";
        var key = $"{parsed.CleanTitle.Trim().ToLowerInvariant()}{yearPart}|s{parsed.Season}";
        var now = Environment.TickCount64;

        lock (_gate)
        {
            if (_cache.TryGetValue(key, out var hit) && hit.Until > now)
            {
                if (hit.ArtId > 0)
                {
                    if (_posters.ContainsKey(hit.ArtId))
                    {
                        _cache[key] = (hit.ArtId, hit.Until, now);
                        return snap with { VideoPosterArtId = hit.ArtId };
                    }
                    // Evicted poster image: drop stale positive cache entry so lookup retries.
                    _cache.Remove(key);
                }
                else
                {
                    _cache[key] = (hit.ArtId, hit.Until, now);
                    return snap;
                }
            }
            if (!_pending.Add(key))
                return snap;
        }

        _ = Task.Run(() => ResolveAndCacheAsync(key, parsed.CleanTitle.Trim(), parsed.Year, parsed.Season));
        return snap;
    }

    private async Task ResolveAndCacheAsync(string key, string title, int? year, int? season)
    {
        var artId = 0;
        var aborted = false;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var ct = cts.Token;

            if (!PostersAllowed(_config.Get())) { aborted = true; return; }
            var showUrl = year is > 0
                ? $"https://api.tvmaze.com/search/shows?q={Uri.EscapeDataString(title)}"
                : $"https://api.tvmaze.com/singlesearch/shows?q={Uri.EscapeDataString(title)}";
            using var res = await _http.GetAsync(showUrl, ct);
            if (res.IsSuccessStatusCode)
            {
                await using var stream = await res.Content.ReadAsStreamAsync(ct);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
                var show = SelectShow(doc.RootElement, year);
                if (show is { } root)
                {
                    string? posterUrl = null;

                    if (season is > 0 && root.TryGetProperty("id", out var idEl) && idEl.TryGetInt32(out var showId))
                    {
                        if (!PostersAllowed(_config.Get())) { aborted = true; return; }
                        posterUrl = await FetchSeasonPosterUrlAsync(showId, season.Value, ct);
                    }
                    if (string.IsNullOrWhiteSpace(posterUrl) && root.TryGetProperty("image", out var imgEl) && imgEl.ValueKind == JsonValueKind.Object)
                    {
                        posterUrl = Str(imgEl, "medium") ?? Str(imgEl, "original");
                    }

                    if (!string.IsNullOrWhiteSpace(posterUrl))
                    {
                        if (!PostersAllowed(_config.Get())) { aborted = true; return; }
                        artId = await DownloadPosterAsync(posterUrl, ct);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _log.LogDebug("TVMaze poster lookup failed for {Title}: {Msg}", title, ex.Message);
        }
        finally
        {
            var now = Environment.TickCount64;
            lock (_gate)
            {
                _pending.Remove(key);
                if (!aborted)
                {
                    _cache[key] = (artId, now + (artId > 0 ? CacheHitMs : CacheMissMs), now);
                    while (_cache.Count > MaxCacheEntries)
                    {
                        var oldest = _cache.MinBy(kv => kv.Value.LastUsed).Key;
                        _cache.Remove(oldest);
                    }
                }
            }
            if (!aborted && artId > 0) StateSignal.Poke();
        }
    }

    private static JsonElement? SelectShow(JsonElement root, int? year)
    {
        if (root.ValueKind == JsonValueKind.Object)
            return root;
        if (root.ValueKind != JsonValueKind.Array)
            return null;

        JsonElement? first = null;
        var yearPrefix = year is > 0 ? year.Value.ToString(CultureInfo.InvariantCulture) : null;
        foreach (var entry in root.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("show", out var show) || show.ValueKind != JsonValueKind.Object)
                continue;
            first ??= show;
            if (yearPrefix is not null && Str(show, "premiered") is { } premiered && premiered.StartsWith(yearPrefix, StringComparison.Ordinal))
                return show;
        }
        return first;
    }

    private async Task<string?> FetchSeasonPosterUrlAsync(int showId, int seasonNumber, CancellationToken ct)
    {
        try
        {
            if (!PostersAllowed(_config.Get())) return null;
            using var res = await _http.GetAsync($"https://api.tvmaze.com/shows/{showId}/seasons", ct);
            if (!res.IsSuccessStatusCode) return null;
            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                if (el.TryGetProperty("number", out var numEl) && numEl.TryGetInt32(out var num) && num == seasonNumber)
                {
                    if (el.TryGetProperty("image", out var imgEl) && imgEl.ValueKind == JsonValueKind.Object)
                        return Str(imgEl, "medium") ?? Str(imgEl, "original");
                }
            }
        }
        catch { }
        return null;
    }

    private async Task<int> DownloadPosterAsync(string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !AllowedPosterHosts.Contains(uri.Host))
            return 0;
        try
        {
            if (!PostersAllowed(_config.Get())) return 0;
            using var res = await _http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
            if (!res.IsSuccessStatusCode) return 0;
            if (res.Content.Headers.ContentLength is > MaxPosterBytes) return 0;
            await using var stream = await res.Content.ReadAsStreamAsync(ct);
            using var ms = new MemoryStream();
            var buf = new byte[16384];
            int read;
            while ((read = await stream.ReadAsync(buf, ct)) > 0)
            {
                if (ms.Length + read > MaxPosterBytes) return 0;
                ms.Write(buf, 0, read);
            }
            var bytes = ms.ToArray();
            var mime = DetectImageMime(bytes, res.Content.Headers.ContentType?.MediaType);
            if (mime is null) return 0;

            lock (_gate)
            {
                var id = _nextArtId++;
                _posters[id] = (new AlbumArt(bytes, mime), Environment.TickCount64);
                while (_posters.Count > MaxPosters)
                {
                    var oldest = _posters.MinBy(kv => kv.Value.LastUsed).Key;
                    _posters.Remove(oldest);
                }
                return id;
            }
        }
        catch { return 0; }
    }

    private static string? DetectImageMime(byte[] bytes, string? headerMime)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return "image/jpeg";
        if (bytes.Length >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return "image/png";
        if (bytes.Length >= 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F'
            && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P') return "image/webp";
        if (headerMime is not null && headerMime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return headerMime;
        return null;
    }

    private static string? Str(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    public void Dispose() => _http.Dispose();
}
