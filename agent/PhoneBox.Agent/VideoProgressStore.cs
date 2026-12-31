using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// Remembers where the user stopped/closed movies and episodes so the next time the same video
/// opens from an earlier timestamp, PhoneBox can offer "Continue from MM:SS?".
/// Persists atomically to LocalAppData\PhoneBox\video-progress.json.
/// </summary>
public sealed class VideoProgressStore : IDisposable
{
    public sealed class Entry
    {
        public string Key { get; set; } = "";
        public string Title { get; set; } = "";
        public string? Kind { get; set; }
        public string? ImdbId { get; set; }
        public int? Season { get; set; }
        public int? Episode { get; set; }
        public int? Year { get; set; }
        public string? RawTitle { get; set; }
        public long PosMs { get; set; }
        public long DurMs { get; set; }
        public long SavedAtMs { get; set; }
    }

    public sealed record ResumeOffer(long PosMs, long SavedAtMs);

    private const int MaxEntries = 200;
    private const long MinSavePosMs = 15_000;
    private const long MinVideoDurMs = 45_000;
    private const long ResumeGapMs = 15_000;
    private const long FinishedTailMs = 60_000;
    private const long PersistIntervalMs = 10_000;
    private const long TtlMs = 90L * 24 * 60 * 60 * 1000;

    private readonly string _path;
    private readonly ILogger<VideoProgressStore>? _log;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    // Current active playback session state (cleared when player closes or video switches).
    private string? _activeSessionId;
    private string? _activeResolvedKey;
    private string? _activeResolvedTitle;
    private bool _activeDismissed;
    private Entry? _activePending;
    private long _activeLastPosMs;
    private long _activeLastDurMs;
    private bool _dirty;
    private long _lastSavedAtTick;

    public VideoProgressStore(ILogger<VideoProgressStore>? log = null, string? path = null)
    {
        _log = log;
        _path = path ?? Path.Combine(AppPaths.LocalDir, "video-progress.json");
        Load();
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var json = File.ReadAllText(_path);
            var list = JsonSerializer.Deserialize<List<Entry>>(json, JsonCfg);
            if (list is null) return;
            var cutoff = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - TtlMs;
            lock (_gate)
            {
                foreach (var e in list)
                {
                    if (string.IsNullOrWhiteSpace(e.Key) || e.PosMs < MinSavePosMs || e.SavedAtMs < cutoff) continue;
                    _entries[e.Key] = e;
                }
            }
        }
        catch (Exception ex)
        {
            _log?.LogDebug("video-progress load: {Msg}", ex.Message);
        }
    }

    private void SaveLocked(bool force)
    {
        if (!_dirty && !force) return;
        var nowTick = Environment.TickCount64;
        if (!force && nowTick - _lastSavedAtTick < PersistIntervalMs) return;

        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var cutoff = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - TtlMs;
            var snapshot = _entries.Values
                .Where(e => e.PosMs >= MinSavePosMs && e.SavedAtMs >= cutoff)
                .OrderByDescending(e => e.SavedAtMs)
                .Take(MaxEntries)
                .ToList();
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, JsonCfg));
            File.Move(tmp, _path, overwrite: true);
            AppPaths.RestrictToOwner(_path);
            _dirty = false;
            _lastSavedAtTick = nowTick;
        }
        catch (Exception ex)
        {
            _log?.LogDebug("video-progress save: {Msg}", ex.Message);
        }
    }

    private static string SessionIdOf(MediaSnapshot snap) =>
        $"{snap.SourceId ?? snap.App}|{snap.Title}";

    private static List<string> CandidateKeys(MediaSnapshot snap, VideoParseResult parsed, VideoMetadata? meta)
    {
        var keys = new List<string>(4);
        var s = meta?.Season ?? parsed.Season;
        var e = meta?.Episode ?? parsed.Episode;
        var y = meta?.Year ?? parsed.Year;
        if (!string.IsNullOrWhiteSpace(meta?.ImdbId))
        {
            var imdb = meta.ImdbId.Trim().ToLowerInvariant();
            keys.Add(s is not null || e is not null ? $"imdb:{imdb}|s{s}|e{e}" : $"imdb:{imdb}");
        }
        var clean = (!string.IsNullOrWhiteSpace(meta?.Title) ? meta.Title : parsed.CleanTitle).Trim().ToLowerInvariant();
        if (clean.Length >= 2)
        {
            var kind = meta?.Kind is "episode" or "series" || s is not null || e is not null ? "tv" : "v";
            keys.Add($"{kind}:{clean}|s{s}|e{e}");
            if (y is not null) keys.Add($"{kind}:{clean}|{y}");
        }
        var raw = (snap.Title ?? "").Trim().ToLowerInvariant();
        if (raw.Length >= 2) keys.Add($"raw:{raw}");
        return keys;
    }

    private static bool IsNearEnd(long posMs, long durMs) =>
        durMs >= MinVideoDurMs * 2 && (posMs >= durMs - FinishedTailMs || posMs >= (long)(durMs * 0.95));

    /// <summary>
    /// Updates saved playback checkpoint for the active video (flushing to disk when closed/switched)
    /// and returns a <see cref="ResumeOffer"/> if a previously closed checkpoint exists ahead of the current timestamp.
    /// </summary>
    public ResumeOffer? Observe(MediaSnapshot? snap, VideoParseResult? parsed = null, VideoMetadata? meta = null)
    {
        if (snap is null || snap.MediaKind != "video" || string.IsNullOrWhiteSpace(snap.Title))
        {
            bool endedSession;
            lock (_gate)
            {
                endedSession = _activeSessionId is not null;
                _activeSessionId = null;
                _activeResolvedKey = null;
                _activeResolvedTitle = null;
                _activeDismissed = false;
                _activePending = null;
                _activeLastPosMs = 0;
                _activeLastDurMs = 0;
                if (endedSession) SaveLocked(force: true);
            }
            return null;
        }

        parsed ??= VideoDetector.Normalize(snap.Title, snap.Artist, snap.Album, snap.App);
        var keys = CandidateKeys(snap, parsed, meta);
        if (keys.Count == 0) return null;

        var sessionId = SessionIdOf(snap);
        var posMs = MediaTimeline.AdvancePositionMs(snap.PosMs, snap.AgeMs, snap.Playing, snap.PlaybackRate, snap.DurMs);
        var durMs = snap.DurMs;
        var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        lock (_gate)
        {
            if (_activeSessionId != sessionId)
            {
                // Switching to another video / reopening the same video after close -> flush previous & evaluate resume.
                if (_activeSessionId is not null) SaveLocked(force: true);
                _activeSessionId = sessionId;
                _activeResolvedKey = null;
                _activeResolvedTitle = null;
                _activeDismissed = false;
                _activePending = null;
                _activeLastPosMs = 0;
                _activeLastDurMs = 0;
            }
            if (!string.IsNullOrWhiteSpace(meta?.ImdbId))
            {
                _activeResolvedKey = keys[0];
                _activeResolvedTitle = meta.Title;
            }
            else if (_activeResolvedKey is not null && !keys.Contains(_activeResolvedKey, StringComparer.OrdinalIgnoreCase))
            {
                keys.Insert(0, _activeResolvedKey);
            }

            // Look up any existing checkpoint across all candidate keys (resolved IMDb ID, normalized title, raw title).
            Entry? existing = null;
            foreach (var k in keys)
            {
                if (_entries.TryGetValue(k, out var hit) && hit.PosMs >= MinSavePosMs)
                {
                    existing = hit;
                    break;
                }
            }

            if (existing is not null && !_activeDismissed)
            {
                // Guard against players starting fresh at 0:00 (or earlier than saved checkpoint):
                // offer to continue if saved position is meaningfully ahead of current position.
                if (posMs + ResumeGapMs < existing.PosMs && !IsNearEnd(existing.PosMs, durMs > 0 ? durMs : existing.DurMs))
                {
                    if (_activePending is null || _activePending.PosMs < existing.PosMs)
                        _activePending = existing;
                    return new ResumeOffer(_activePending.PosMs, _activePending.SavedAtMs);
                }
                else if (_activePending is not null && posMs + ResumeGapMs >= _activePending.PosMs)
                {
                    // User already seeked to or reached the checkpoint (e.g. player auto-resumed or user tapped Continue).
                    _activePending = null;
                    _activeDismissed = true;
                }
            }

            // If an offer is currently active and unanswered, don't overwrite the saved checkpoint with 0:00..2:00 playback.
            if (_activePending is not null)
                return new ResumeOffer(_activePending.PosMs, _activePending.SavedAtMs);

            // Ignore videos shorter than 45s.
            if (durMs > 0 && durMs < MinVideoDurMs) return null;

            // If video finished near credits, clear saved checkpoint so next play starts cleanly.
            if (IsNearEnd(posMs, durMs))
            {
                var removed = false;
                foreach (var k in keys) removed |= _entries.Remove(k);
                if (removed) { _dirty = true; SaveLocked(force: true); }
                return null;
            }

            // Ignore sudden transient 0ms resets right as a player closes (keep last meaningful position).
            if (posMs < MinSavePosMs)
            {
                if (_activeLastPosMs >= MinSavePosMs && durMs == _activeLastDurMs)
                    posMs = _activeLastPosMs;
                else
                    return null;
            }

            _activeLastPosMs = posMs;
            _activeLastDurMs = durMs;

            var primaryKey = keys[0];
            var displayTitle = !string.IsNullOrWhiteSpace(meta?.Title) ? meta.Title
                : (!string.IsNullOrWhiteSpace(_activeResolvedTitle) ? _activeResolvedTitle : parsed.CleanTitle);
            var imdb = meta?.ImdbId ?? existing?.ImdbId;
            var entry = new Entry
            {
                Key = primaryKey,
                Title = displayTitle,
                Kind = meta?.Kind ?? existing?.Kind ?? parsed.VideoKind,
                ImdbId = imdb,
                Season = meta?.Season ?? existing?.Season ?? parsed.Season,
                Episode = meta?.Episode ?? existing?.Episode ?? parsed.Episode,
                Year = meta?.Year ?? existing?.Year ?? parsed.Year,
                RawTitle = snap.Title,
                PosMs = posMs,
                DurMs = durMs,
                SavedAtMs = nowMs,
            };

            // Save under primary key and clean superseded alias keys to prevent duplicates.
            _entries[primaryKey] = entry;
            for (var i = 1; i < keys.Count; i++)
                _entries.Remove(keys[i]);
            _dirty = true;
            SaveLocked(force: !snap.Playing);
            return null;
        }
    }

    public long? PeekResumePosMs(MediaSnapshot? snap)
    {
        lock (_gate)
        {
            if (snap is null || _activeSessionId != SessionIdOf(snap) || _activeDismissed) return null;
            return _activePending?.PosMs;
        }
    }

    public void DismissCurrent(MediaSnapshot? snap)
    {
        if (snap is null) return;
        lock (_gate)
        {
            if (_activeSessionId == SessionIdOf(snap))
            {
                _activeDismissed = true;
                _activePending = null;
            }
        }
    }

    public void Flush()
    {
        lock (_gate) SaveLocked(force: true);
    }

    public void Dispose() => Flush();

    private static readonly JsonSerializerOptions JsonCfg = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };
}
