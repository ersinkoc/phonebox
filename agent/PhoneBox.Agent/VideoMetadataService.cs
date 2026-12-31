using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

public sealed record VideoSearchCandidate(
    string Title,
    string Kind,
    int? Year,
    string? ImdbId,
    int? TvMazeId,
    double? Rating,
    string? Genres,
    string? Overview,
    string? PosterUrl,
    int PosterArtId,
    string Source);

public sealed record VideoSelectRequest(
    string? KindOverride = null,
    bool Reset = false,
    string? Title = null,
    string? Kind = null,
    string? ImdbId = null,
    int? TvMazeId = null,
    int? Year = null,
    int? Season = null,
    int? Episode = null,
    string? PosterUrl = null,
    int PosterArtId = 0);

/// <summary>
/// Keyless online video metadata and poster lookup service.
/// Uses TVMaze for TV series, per-season posters, and exact episode metadata; IMDb suggestion API for movies
/// and cross-platform ID/poster matching; and Apple iTunes Search API as a season-poster fallback.
/// All posters are downloaded once and cached in memory under dedicated ArtIds served by GET /api/art.
/// </summary>
public sealed partial class VideoMetadataService : IDisposable
{
    internal const int FirstArtId = 2_000_000_000;
    private const int MaxCacheEntries = 128;
    private const int MaxPosters = 64;
    private const int MaxPosterBytes = 4 * 1024 * 1024;
    private static readonly long HitTtlMs = 24L * 60 * 60 * 1000;
    private static readonly long MissTtlMs = 20L * 60 * 1000;

    private readonly ILogger<VideoMetadataService> _log;
    private readonly VideoProgressStore? _progress;
    private readonly HttpClient _http;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (VideoMetadata Meta, long Until, long LastUsed)> _cache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task> _pending = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MediaOverride> _overrides = new(StringComparer.Ordinal);
    private readonly Dictionary<int, (AlbumArt Art, long LastUsed)> _posters = [];
    private int _nextArtId = FirstArtId;

    private sealed record MediaOverride(string? KindOverride, VideoMetadata? ManualMeta);

    public VideoMetadataService(ILogger<VideoMetadataService> log, VideoProgressStore? progress = null, HttpMessageHandler? handler = null)
    {
        _log = log;
        _progress = progress;
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All,
        })
        {
            Timeout = TimeSpan.FromSeconds(15),
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd($"PhoneBox/{AppPaths.Version} (+https://github.com/ersinkoc/phonebox)");
    }

    public AlbumArt? Art(int id)
    {
        lock (_gate)
        {
            if (!_posters.TryGetValue(id, out var entry)) return null;
            _posters[id] = (entry.Art, Environment.TickCount64);
            return entry.Art;
        }
    }

    private int StorePoster(AlbumArt art)
    {
        var id = Interlocked.Increment(ref _nextArtId);
        var now = Environment.TickCount64;
        lock (_gate)
        {
            _posters[id] = (art, now);
            while (_posters.Count > MaxPosters)
            {
                var oldest = _posters.MinBy(kv => kv.Value.LastUsed).Key;
                _posters.Remove(oldest);
            }
        }
        return id;
    }

    private static string MediaKey(MediaSnapshot snap) =>
        $"{snap.SourceId ?? snap.App}|{snap.Title}|{snap.Artist}";

    private static string LookupKey(VideoParseResult p) =>
        $"{p.VideoKind}|{p.CleanTitle.Trim().ToLowerInvariant()}|{p.Season}|{p.Episode}|{p.Year}";

    /// <summary>
    /// Fast non-blocking enrichment called by /api/state and /api/media.
    /// Returns cached metadata immediately, or returns locally normalized text with status="loading"
    /// while kicking off a deduplicated background lookup.
    /// </summary>
    public MediaSnapshot? Enrich(MediaSnapshot? snap)
    {
        if (snap is null)
        {
            _progress?.Observe(null);
            return null;
        }
        var mKey = MediaKey(snap);
        MediaOverride? ov;
        lock (_gate) _overrides.TryGetValue(mKey, out ov);

        if (ov?.KindOverride is { } forcedKind)
        {
            snap = snap with
            {
                MediaKind = forcedKind,
                NotMusic = forcedKind == "video",
            };
        }

        if (snap.MediaKind != "video")
        {
            _progress?.Observe(null);
            return snap;
        }

        var parsed = VideoDetector.Normalize(snap.Title, snap.Artist, snap.Album, snap.App);
        var activeEntry = _progress?.GetActiveEntry(snap);
        if (ov?.ManualMeta is { } pinned)
        {
            var offerPinned = _progress?.Observe(snap, parsed, pinned);
            activeEntry = _progress?.GetActiveEntry(snap) ?? activeEntry;
            return snap with
            {
                Video = pinned with
                {
                    RawTitle = snap.Title,
                    ResumePosMs = offerPinned?.PosMs,
                    ResumeSavedAtMs = offerPinned?.SavedAtMs,
                    SourcePath = activeEntry?.SourcePath,
                    SourceKind = activeEntry?.SourceKind,
                },
            };
        }

        var local = new VideoMetadata(
            Status: parsed.ShouldLookupOnline ? "loading" : "local",
            Kind: parsed.VideoKind,
            Title: parsed.CleanTitle,
            EpisodeTitle: parsed.EpisodeHint,
            Season: parsed.Season,
            Episode: parsed.Episode,
            Year: parsed.Year,
            Source: "Normalized",
            RawTitle: snap.Title);

        if (!parsed.ShouldLookupOnline)
        {
            var offerLocal = _progress?.Observe(snap, parsed, local);
            activeEntry = _progress?.GetActiveEntry(snap) ?? activeEntry;
            return snap with
            {
                Video = local with
                {
                    ResumePosMs = offerLocal?.PosMs,
                    ResumeSavedAtMs = offerLocal?.SavedAtMs,
                    SourcePath = activeEntry?.SourcePath,
                    SourceKind = activeEntry?.SourceKind,
                },
            };
        }

        var lKey = LookupKey(parsed);
        var now = Environment.TickCount64;
        lock (_gate)
        {
            if (_cache.TryGetValue(lKey, out var hit) && hit.Until > now)
            {
                _cache[lKey] = (hit.Meta, hit.Until, now);
                var offerHit = _progress?.Observe(snap, parsed, hit.Meta);
                activeEntry = _progress?.GetActiveEntry(snap) ?? activeEntry;
                return snap with
                {
                    Video = hit.Meta with
                    {
                        RawTitle = snap.Title,
                        ResumePosMs = offerHit?.PosMs,
                        ResumeSavedAtMs = offerHit?.SavedAtMs,
                        SourcePath = activeEntry?.SourcePath,
                        SourceKind = activeEntry?.SourceKind,
                    },
                };
            }

            if (!_pending.ContainsKey(lKey))
            {
                var task = Task.Run(() => ResolveAndCacheAsync(lKey, parsed, snap.Title));
                _pending[lKey] = task;
                _ = task.ContinueWith(done =>
                {
                    lock (_gate)
                    {
                        if (_pending.TryGetValue(lKey, out var cur) && ReferenceEquals(cur, done))
                            _pending.Remove(lKey);
                    }
                }, TaskScheduler.Default);
            }
        }

        var offerPending = _progress?.Observe(snap, parsed, local);
        activeEntry = _progress?.GetActiveEntry(snap) ?? activeEntry;
        return snap with
        {
            Video = local with
            {
                ResumePosMs = offerPending?.PosMs,
                ResumeSavedAtMs = offerPending?.SavedAtMs,
                SourcePath = activeEntry?.SourcePath,
                SourceKind = activeEntry?.SourceKind,
            },
        };
    }

    private async Task ResolveAndCacheAsync(string cacheKey, VideoParseResult parsed, string rawTitle)
    {
        VideoMetadata result;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(18));
            result = await ResolveOnlineAsync(parsed, rawTitle, cts.Token)
                ?? new VideoMetadata(
                    Status: "notfound",
                    Kind: parsed.VideoKind,
                    Title: parsed.CleanTitle,
                    EpisodeTitle: parsed.EpisodeHint,
                    Season: parsed.Season,
                    Episode: parsed.Episode,
                    Year: parsed.Year,
                    Source: "Normalized",
                    RawTitle: rawTitle);
        }
        catch (Exception ex)
        {
            _log.LogDebug("video metadata lookup failed for {Title}: {Msg}", parsed.CleanTitle, ex.Message);
            result = new VideoMetadata(
                Status: "notfound",
                Kind: parsed.VideoKind,
                Title: parsed.CleanTitle,
                EpisodeTitle: parsed.EpisodeHint,
                Season: parsed.Season,
                Episode: parsed.Episode,
                Year: parsed.Year,
                Source: "Normalized",
                RawTitle: rawTitle);
        }

        var now = Environment.TickCount64;
        var ttl = result.Status == "ok" ? HitTtlMs : MissTtlMs;
        lock (_gate)
        {
            _cache[cacheKey] = (result, now + ttl, now);
            while (_cache.Count > MaxCacheEntries)
            {
                var oldest = _cache.MinBy(kv => kv.Value.LastUsed).Key;
                _cache.Remove(oldest);
            }
        }
        StateSignal.Poke();
    }

    private async Task<VideoMetadata?> ResolveOnlineAsync(VideoParseResult parsed, string rawTitle, CancellationToken ct)
    {
        var isEpisodeOrSeason = parsed.Season is not null || parsed.Episode is not null;
        if (isEpisodeOrSeason)
        {
            var tv = await ResolveTvShowAsync(parsed.CleanTitle, parsed.Year, parsed.Season ?? 1, parsed.Episode, parsed.EpisodeHint, null, rawTitle, ct);
            if (tv is not null) return tv;

            // Fallback to IMDb suggestion if TVMaze had no match.
            var imdbTv = await SearchImdbAsync(parsed.CleanTitle, parsed.Year, preferTv: true, ct);
            if (imdbTv.Count > 0)
            {
                var best = imdbTv[0];
                var itunesSeasonPoster = await TryItunesSeasonPosterAsync(best.Title, parsed.Season ?? 1, ct);
                var posterUrl = itunesSeasonPoster ?? best.PosterUrl;
                var posterKind = itunesSeasonPoster is not null ? "season" : (best.PosterUrl is not null ? "show" : null);
                var artId = posterUrl is not null ? await DownloadPosterAsync(posterUrl, ct) : 0;
                return new VideoMetadata(
                    Status: "ok",
                    Kind: parsed.Episode is not null ? "episode" : "series",
                    Title: best.Title,
                    EpisodeTitle: parsed.EpisodeHint,
                    Season: parsed.Season ?? 1,
                    Episode: parsed.Episode,
                    Year: best.Year ?? parsed.Year,
                    ImdbId: best.ImdbId,
                    Rating: best.Rating,
                    Genres: best.Genres,
                    Overview: best.Overview,
                    PosterArtId: artId,
                    PosterKind: artId > 0 ? posterKind : null,
                    Source: itunesSeasonPoster is not null ? "iTunes" : "IMDb",
                    RawTitle: rawTitle);
            }
            return null;
        }

        // Movie / untyped video: start with IMDb suggestion API.
        var imdbHits = await SearchImdbAsync(parsed.CleanTitle, parsed.Year, preferTv: false, ct);
        if (imdbHits.Count > 0)
        {
            var best = imdbHits[0];
            var isTv = best.Kind is "series" or "episode";
            string? genres = best.Genres;
            double? rating = best.Rating;
            string? overview = best.Overview;
            var posterUrl = best.PosterUrl;
            var posterKind = isTv ? "show" : "movie";
            var source = "IMDb";

            // Cross-enrich TV series or movie IMDb IDs via TVMaze when available.
            if (isTv && !string.IsNullOrEmpty(best.ImdbId))
            {
                var maze = await LookupTvMazeByImdbAsync(best.ImdbId, ct);
                if (maze is not null)
                {
                    rating ??= maze.Rating;
                    genres ??= maze.Genres;
                    overview ??= maze.Overview;
                    var seasonUrl = await GetTvMazeSeasonPosterAsync(maze.TvMazeId, 1, ct);
                    if (seasonUrl is not null)
                    {
                        posterUrl = seasonUrl;
                        posterKind = "season";
                        source = "TVMaze";
                    }
                    else if (posterUrl is null && maze.PosterUrl is not null)
                    {
                        posterUrl = maze.PosterUrl;
                        source = "TVMaze";
                    }
                }
            }

            var artId = posterUrl is not null ? await DownloadPosterAsync(posterUrl, ct) : 0;
            return new VideoMetadata(
                Status: "ok",
                Kind: isTv ? "series" : "movie",
                Title: best.Title,
                Year: best.Year ?? parsed.Year,
                ImdbId: best.ImdbId,
                Rating: rating,
                Genres: genres,
                Overview: overview,
                PosterArtId: artId,
                PosterKind: artId > 0 ? posterKind : null,
                Source: source,
                RawTitle: rawTitle);
        }

        // Fallback to TVMaze search.
        var mazeFallback = await SearchTvMazeAsync(parsed.CleanTitle, parsed.Year, ct);
        if (mazeFallback.Count > 0)
        {
            var best = mazeFallback[0];
            var artId = best.PosterUrl is not null ? await DownloadPosterAsync(best.PosterUrl, ct) : 0;
            return new VideoMetadata(
                Status: "ok",
                Kind: "series",
                Title: best.Title,
                Year: best.Year ?? parsed.Year,
                ImdbId: best.ImdbId,
                Rating: best.Rating,
                Genres: best.Genres,
                Overview: best.Overview,
                PosterArtId: artId,
                PosterKind: artId > 0 ? "show" : null,
                Source: "TVMaze",
                RawTitle: rawTitle);
        }

        return null;
    }

    private async Task<VideoMetadata?> ResolveTvShowAsync(
        string query,
        int? year,
        int season,
        int? episode,
        string? episodeHint,
        int? knownTvMazeId,
        string rawTitle,
        CancellationToken ct)
    {
        TvMazeShow? show = null;
        if (knownTvMazeId is { } id && id > 0)
        {
            show = await GetTvMazeShowAsync(id, ct);
        }
        if (show is null)
        {
            var list = await SearchTvMazeAsync(query, year, ct);
            if (list.Count == 0) return null;
            show = list[0];
        }

        string? posterUrl = null;
        string? posterKind = null;
        var source = "TVMaze";

        // 1. Season-specific poster from TVMaze.
        var seasonPoster = await GetTvMazeSeasonPosterAsync(show.TvMazeId, season, ct);
        if (seasonPoster is not null)
        {
            posterUrl = seasonPoster;
            posterKind = "season";
            source = "TVMaze";
        }
        else
        {
            // 2. Season-specific poster fallback from Apple iTunes TV Seasons.
            var itunesSeason = await TryItunesSeasonPosterAsync(show.Title, season, ct);
            if (itunesSeason is not null)
            {
                posterUrl = itunesSeason;
                posterKind = "season";
                source = "iTunes";
            }
        }

        // 3. Episode metadata (exact title, rating, summary, still fallback).
        string? episodeTitle = episodeHint;
        double? epRating = null;
        string? epOverview = null;
        string? epStillUrl = null;
        if (episode is { } ep && ep > 0)
        {
            var epInfo = await GetTvMazeEpisodeAsync(show.TvMazeId, season, ep, ct);
            if (epInfo is not null)
            {
                if (!string.IsNullOrWhiteSpace(epInfo.Name)) episodeTitle = epInfo.Name;
                epRating = epInfo.Rating;
                epOverview = epInfo.Summary;
                epStillUrl = epInfo.StillUrl;
            }
        }

        // 4. Fallback to show poster or episode still if no season poster exists.
        if (posterUrl is null && !string.IsNullOrWhiteSpace(show.PosterUrl))
        {
            posterUrl = show.PosterUrl;
            posterKind = "show";
        }
        else if (posterUrl is null && !string.IsNullOrWhiteSpace(epStillUrl))
        {
            posterUrl = epStillUrl;
            posterKind = "still";
        }

        var artId = posterUrl is not null ? await DownloadPosterAsync(posterUrl, ct) : 0;
        return new VideoMetadata(
            Status: "ok",
            Kind: episode is > 0 ? "episode" : "series",
            Title: show.Title,
            EpisodeTitle: episodeTitle,
            Season: season,
            Episode: episode,
            Year: show.Year ?? year,
            ImdbId: show.ImdbId,
            Rating: epRating ?? show.Rating,
            Genres: show.Genres,
            Overview: !string.IsNullOrWhiteSpace(epOverview) ? epOverview : show.Overview,
            PosterArtId: artId,
            PosterKind: artId > 0 ? posterKind : null,
            Source: source,
            RawTitle: rawTitle);
    }

    public async Task<IReadOnlyList<VideoSearchCandidate>> SearchAsync(string query, int? season, int? episode, CancellationToken ct)
    {
        var q = (query ?? "").Trim();
        if (q.Length < 2) return [];

        var preferTv = season is not null || episode is not null;
        var imdbTask = SearchImdbAsync(q, null, preferTv, ct);
        var mazeTask = SearchTvMazeAsync(q, null, ct);
        await Task.WhenAll(imdbTask, mazeTask);

        var merged = new List<RawCandidate>();
        var seenImdb = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenKey = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(RawCandidate c)
        {
            if (!string.IsNullOrEmpty(c.ImdbId) && !seenImdb.Add(c.ImdbId)) return;
            var k = $"{c.Title.ToLowerInvariant()}|{c.Year}|{c.Kind}";
            if (!seenKey.Add(k)) return;
            merged.Add(c);
        }

        if (preferTv)
        {
            foreach (var m in mazeTask.Result) Add(new RawCandidate(m.Title, "series", m.Year, m.ImdbId, m.TvMazeId, m.Rating, m.Genres, m.Overview, m.PosterUrl, "TVMaze"));
            foreach (var i in imdbTask.Result) Add(i);
        }
        else
        {
            foreach (var i in imdbTask.Result) Add(i);
            foreach (var m in mazeTask.Result) Add(new RawCandidate(m.Title, "series", m.Year, m.ImdbId, m.TvMazeId, m.Rating, m.Genres, m.Overview, m.PosterUrl, "TVMaze"));
        }

        var top = merged.Take(8).ToList();
        var artTasks = top.Select(async c =>
        {
            var url = c.PosterUrl;
            if (preferTv && season is > 0 && c.TvMazeId is > 0)
            {
                var sp = await GetTvMazeSeasonPosterAsync(c.TvMazeId.Value, season.Value, ct);
                if (sp is not null) url = sp;
            }
            var artId = url is not null ? await DownloadPosterAsync(url, ct) : 0;
            return new VideoSearchCandidate(c.Title, c.Kind, c.Year, c.ImdbId, c.TvMazeId, c.Rating, c.Genres, c.Overview, url, artId, c.Source);
        });

        return await Task.WhenAll(artTasks);
    }

    public async Task<VideoMetadata?> ApplySelectionAsync(MediaSnapshot current, VideoSelectRequest req, CancellationToken ct)
    {
        var mKey = MediaKey(current);
        if (req.Reset)
        {
            lock (_gate) _overrides.Remove(mKey);
            StateSignal.Poke();
            return null;
        }

        if (req.KindOverride is { } kindOv)
        {
            var normalized = kindOv.Trim().ToLowerInvariant();
            if (normalized is "auto" or "")
            {
                lock (_gate) _overrides.Remove(mKey);
            }
            else if (normalized is "video" or "music")
            {
                lock (_gate)
                {
                    _overrides.TryGetValue(mKey, out var existing);
                    _overrides[mKey] = new MediaOverride(normalized, normalized == "music" ? null : existing?.ManualMeta);
                }
            }
            StateSignal.Poke();
            return null;
        }

        if (string.IsNullOrWhiteSpace(req.Title)) return null;

        VideoMetadata? meta = null;
        var isSeriesOrEp = req.Kind is "series" or "episode" || req.Season is > 0 || req.Episode is > 0;
        if (isSeriesOrEp && (req.Season is > 0 || req.Episode is > 0))
        {
            var mazeId = req.TvMazeId;
            if (mazeId is null && !string.IsNullOrEmpty(req.ImdbId))
                mazeId = (await LookupTvMazeByImdbAsync(req.ImdbId, ct))?.TvMazeId;

            meta = await ResolveTvShowAsync(
                req.Title.Trim(), req.Year, req.Season ?? 1, req.Episode, null, mazeId, current.Title, ct);
        }

        if (meta is null)
        {
            var artId = req.PosterArtId > 0 && Art(req.PosterArtId) is not null
                ? req.PosterArtId
                : (!string.IsNullOrWhiteSpace(req.PosterUrl) ? await DownloadPosterAsync(req.PosterUrl, ct) : 0);
            meta = new VideoMetadata(
                Status: "ok",
                Kind: isSeriesOrEp ? (req.Episode is > 0 ? "episode" : "series") : "movie",
                Title: req.Title.Trim(),
                Season: req.Season,
                Episode: req.Episode,
                Year: req.Year,
                ImdbId: req.ImdbId,
                PosterArtId: artId,
                PosterKind: artId > 0 ? (isSeriesOrEp ? "show" : "movie") : null,
                Source: req.TvMazeId is > 0 ? "TVMaze" : "IMDb",
                RawTitle: current.Title);
        }

        lock (_gate)
        {
            _overrides[mKey] = new MediaOverride("video", meta);
        }
        StateSignal.Poke();
        return meta;
    }

    // ------------------------------------------------------------------ Providers

    private sealed record RawCandidate(
        string Title, string Kind, int? Year, string? ImdbId, int? TvMazeId,
        double? Rating, string? Genres, string? Overview, string? PosterUrl, string Source);

    private sealed record TvMazeShow(
        int TvMazeId, string Title, int? Year, string? ImdbId, double? Rating,
        string? Genres, string? Overview, string? PosterUrl);

    private sealed record TvMazeEpisode(string? Name, double? Rating, string? Summary, string? StillUrl);

    private async Task<List<RawCandidate>> SearchImdbAsync(string query, int? year, bool preferTv, CancellationToken ct)
    {
        var slug = CleanImdbQuery(query);
        if (slug.Length == 0) return [];
        var first = char.IsAsciiLetterOrDigit(slug[0]) ? char.ToLowerInvariant(slug[0]) : '_';
        var url = $"https://v3.sg.media-imdb.com/suggestion/{first}/{Uri.EscapeDataString(slug)}.json";
        try
        {
            using var doc = await GetJsonAsync(url, ct);
            if (doc is null || !doc.RootElement.TryGetProperty("d", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return [];

            var list = new List<(RawCandidate Cand, double Score)>();
            foreach (var item in arr.EnumerateArray())
            {
                var id = Str(item, "id");
                if (id is null || !id.StartsWith("tt", StringComparison.OrdinalIgnoreCase)) continue;
                var qid = Str(item, "qid") ?? "";
                if (qid is not ("movie" or "tvSeries" or "tvMiniSeries" or "tvMovie" or "short")) continue;
                var title = Str(item, "l");
                if (string.IsNullOrWhiteSpace(title)) continue;
                var itemYear = item.TryGetProperty("y", out var yEl) && yEl.ValueKind == JsonValueKind.Number ? (int?)yEl.GetInt32() : null;
                string? posterUrl = null;
                if (item.TryGetProperty("i", out var imgEl) && imgEl.ValueKind == JsonValueKind.Object)
                    posterUrl = ResizeImdbPoster(Str(imgEl, "imageUrl"));

                var kind = qid is "tvSeries" or "tvMiniSeries" ? "series" : "movie";
                var score = ScoreMatch(query, title, year, itemYear);
                if (preferTv && kind == "series") score += 0.15;
                if (!preferTv && kind == "movie") score += 0.10;
                if (posterUrl is not null) score += 0.05;

                list.Add((new RawCandidate(title, kind, itemYear, id, null, null, null, null, posterUrl, "IMDb"), score));
            }
            return list.OrderByDescending(x => x.Score).Select(x => x.Cand).Take(6).ToList();
        }
        catch (Exception ex)
        {
            _log.LogDebug("IMDb search failed for {Query}: {Msg}", query, ex.Message);
            return [];
        }
    }

    private async Task<List<TvMazeShow>> SearchTvMazeAsync(string query, int? year, CancellationToken ct)
    {
        var url = $"https://api.tvmaze.com/search/shows?q={Uri.EscapeDataString(query)}";
        try
        {
            using var doc = await GetJsonAsync(url, ct);
            if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Array) return [];
            var list = new List<(TvMazeShow Show, double Score)>();
            foreach (var entry in doc.RootElement.EnumerateArray())
            {
                if (!entry.TryGetProperty("show", out var s) || s.ValueKind != JsonValueKind.Object) continue;
                var show = ParseTvMazeShow(s);
                if (show is null) continue;
                var score = ScoreMatch(query, show.Title, year, show.Year);
                if (entry.TryGetProperty("score", out var sc) && sc.ValueKind == JsonValueKind.Number)
                    score += Math.Min(0.2, sc.GetDouble() * 0.2);
                list.Add((show, score));
            }
            return list.OrderByDescending(x => x.Score).Select(x => x.Show).Take(6).ToList();
        }
        catch (Exception ex)
        {
            _log.LogDebug("TVMaze search failed for {Query}: {Msg}", query, ex.Message);
            return [];
        }
    }

    private async Task<TvMazeShow?> GetTvMazeShowAsync(int showId, CancellationToken ct)
    {
        try
        {
            using var doc = await GetJsonAsync($"https://api.tvmaze.com/shows/{showId}", ct);
            return doc is null ? null : ParseTvMazeShow(doc.RootElement);
        }
        catch { return null; }
    }

    private async Task<TvMazeShow?> LookupTvMazeByImdbAsync(string imdbId, CancellationToken ct)
    {
        try
        {
            using var doc = await GetJsonAsync($"https://api.tvmaze.com/lookup/shows?imdb={Uri.EscapeDataString(imdbId)}", ct);
            return doc is null ? null : ParseTvMazeShow(doc.RootElement);
        }
        catch { return null; }
    }

    private async Task<string?> GetTvMazeSeasonPosterAsync(int showId, int season, CancellationToken ct)
    {
        try
        {
            using var doc = await GetJsonAsync($"https://api.tvmaze.com/shows/{showId}/seasons", ct);
            if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            foreach (var s in doc.RootElement.EnumerateArray())
            {
                if (!s.TryGetProperty("number", out var nEl) || nEl.ValueKind != JsonValueKind.Number) continue;
                if (nEl.GetInt32() != season) continue;
                return PickImage(s);
            }
        }
        catch (Exception ex)
        {
            _log.LogDebug("TVMaze season poster failed for {ShowId} S{Season}: {Msg}", showId, season, ex.Message);
        }
        return null;
    }

    private async Task<TvMazeEpisode?> GetTvMazeEpisodeAsync(int showId, int season, int episode, CancellationToken ct)
    {
        try
        {
            using var doc = await GetJsonAsync($"https://api.tvmaze.com/shows/{showId}/episodebynumber?season={season}&number={episode}", ct);
            if (doc is null || doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            var root = doc.RootElement;
            var name = Str(root, "name");
            double? rating = null;
            if (root.TryGetProperty("rating", out var rEl) && rEl.ValueKind == JsonValueKind.Object
                && rEl.TryGetProperty("average", out var avg) && avg.ValueKind == JsonValueKind.Number)
                rating = avg.GetDouble();
            var summary = StripHtml(Str(root, "summary"));
            var still = PickImage(root);
            return new TvMazeEpisode(name, rating, summary, still);
        }
        catch (Exception ex)
        {
            _log.LogDebug("TVMaze episode lookup failed for {ShowId} S{Season}E{Episode}: {Msg}", showId, season, episode, ex.Message);
            return null;
        }
    }

    private async Task<string?> TryItunesSeasonPosterAsync(string showTitle, int season, CancellationToken ct)
    {
        var term = $"{showTitle} Season {season}";
        var url = $"https://itunes.apple.com/search?term={Uri.EscapeDataString(term)}&media=tvShow&entity=tvSeason&limit=6";
        try
        {
            using var doc = await GetJsonAsync(url, ct);
            if (doc is null || !doc.RootElement.TryGetProperty("results", out var arr) || arr.ValueKind != JsonValueKind.Array)
                return null;
            var normShow = NormalizeForCompare(showTitle);
            foreach (var item in arr.EnumerateArray())
            {
                var artist = NormalizeForCompare(Str(item, "artistName") ?? "");
                var collection = Str(item, "collectionName") ?? "";
                if (!artist.Contains(normShow) && !normShow.Contains(artist)) continue;
                var sm = Regex.Match(collection, @"\bSeason\s*(\d+)\b", RegexOptions.IgnoreCase);
                if (!sm.Success || !int.TryParse(sm.Groups[1].Value, out var colSeason) || colSeason != season) continue;
                var art = Str(item, "artworkUrl100") ?? Str(item, "artworkUrl60");
                if (string.IsNullOrWhiteSpace(art)) continue;
                return Regex.Replace(art, @"/\d+x\d+bb\.", "/600x600bb.");
            }
        }
        catch (Exception ex)
        {
            _log.LogDebug("iTunes season poster failed for {Show} S{Season}: {Msg}", showTitle, season, ex.Message);
        }
        return null;
    }

    private async Task<int> DownloadPosterAsync(string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            return 0;
        try
        {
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
            if (bytes.Length < 128) return 0;
            var mime = DetectImageMime(bytes, res.Content.Headers.ContentType?.MediaType);
            if (mime is null) return 0;
            return StorePoster(new AlbumArt(bytes, mime));
        }
        catch (Exception ex)
        {
            _log.LogDebug("poster download failed ({Host}): {Msg}", uri.Host, ex.Message);
            return 0;
        }
    }

    private async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken ct)
    {
        using var res = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (res.StatusCode == HttpStatusCode.NotFound || !res.IsSuccessStatusCode) return null;
        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    private static TvMazeShow? ParseTvMazeShow(JsonElement s)
    {
        if (!s.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number) return null;
        var name = Str(s, "name");
        if (string.IsNullOrWhiteSpace(name)) return null;
        int? year = null;
        var premiered = Str(s, "premiered");
        if (premiered is { Length: >= 4 } && int.TryParse(premiered[..4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y))
            year = y;
        string? imdb = null;
        if (s.TryGetProperty("externals", out var ext) && ext.ValueKind == JsonValueKind.Object)
            imdb = Str(ext, "imdb");
        double? rating = null;
        if (s.TryGetProperty("rating", out var rEl) && rEl.ValueKind == JsonValueKind.Object
            && rEl.TryGetProperty("average", out var avg) && avg.ValueKind == JsonValueKind.Number)
            rating = avg.GetDouble();
        string? genres = null;
        if (s.TryGetProperty("genres", out var gEl) && gEl.ValueKind == JsonValueKind.Array)
        {
            var gList = gEl.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Take(3).ToList();
            if (gList.Count > 0) genres = string.Join(", ", gList);
        }
        return new TvMazeShow(idEl.GetInt32(), name, year, imdb, rating, genres, StripHtml(Str(s, "summary")), PickImage(s));
    }

    private static string? PickImage(JsonElement obj)
    {
        if (!obj.TryGetProperty("image", out var img) || img.ValueKind != JsonValueKind.Object) return null;
        return Str(img, "original") ?? Str(img, "medium");
    }

    private static string? ResizeImdbPoster(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (url.Contains("._V1_.", StringComparison.OrdinalIgnoreCase))
            return url.Replace("._V1_.", "._V1_FMjpg_UX800_.", StringComparison.OrdinalIgnoreCase);
        return url;
    }

    private static string CleanImdbQuery(string q) =>
        Regex.Replace(q.Trim().ToLowerInvariant(), @"[^a-z0-9\u0600-\u06ff\s]+", " ").Trim();

    private static string NormalizeForCompare(string s) =>
        Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9\u0600-\u06ff]+", "");

    private static double ScoreMatch(string query, string candidate, int? wantYear, int? gotYear)
    {
        var q = NormalizeForCompare(query);
        var c = NormalizeForCompare(candidate);
        if (q.Length == 0 || c.Length == 0) return 0;
        double score = q == c ? 1.0 : c.StartsWith(q) ? 0.85 : c.Contains(q) ? 0.7 : 0.0;
        if (score == 0)
        {
            var qTokens = query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            var cTokens = candidate.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
            var overlap = qTokens.Intersect(cTokens).Count();
            score = qTokens.Count > 0 ? (double)overlap / Math.Max(qTokens.Count, cTokens.Count) * 0.75 : 0;
        }
        if (wantYear is not null && gotYear is not null)
            score += wantYear == gotYear ? 0.25 : (Math.Abs(wantYear.Value - gotYear.Value) <= 1 ? 0.1 : -0.15);
        return score;
    }

    private static string? StripHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var text = WebUtility.HtmlDecode(HtmlTagRx().Replace(html, " "));
        text = Regex.Replace(text, @"\s+", " ").Trim();
        return text.Length > 260 ? text[..257].TrimEnd() + "…" : text;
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

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex HtmlTagRx();

    public void Dispose() => _http.Dispose();
}
