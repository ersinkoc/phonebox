using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// Tracks full watch history (with local file path or web URL) and playback checkpoints for opened videos
/// so users can resume from the exact minute they closed or relaunch any video in one tap.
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
        public string? EpisodeTitle { get; set; }
        public string? App { get; set; }
        public string? SourceId { get; set; }
        public string? SourcePath { get; set; }
        public string? SourceKind { get; set; }
        public bool Completed { get; set; }
        public long PosMs { get; set; }
        public long DurMs { get; set; }
        public long OpenedAtMs { get; set; }
        public long SavedAtMs { get; set; }
    }

    public static bool HistoryAllowed(AgentConfig cfg) =>
        cfg.Widgets(enabledPagesOnly: true).Any(w => w.Type == "media" && w.Bool("videoHistory") == true);

    public static bool OpenAllowed(AgentConfig cfg) =>
        cfg.Widgets(enabledPagesOnly: true).Any(w => w.Type == "media" && w.Bool("openHistory") == true);

    public sealed record ResumeOffer(long PosMs, long SavedAtMs);

    private sealed record PendingAutoSeek(long Token, string? Key, string? Title, long TargetPosMs, long ExpiresAtTick);

    private const int MaxEntries = 200;
    private const long MinSavePosMs = 15_000;
    private const long MinVideoDurMs = 45_000;
    private const long ResumeGapMs = 15_000;
    private const long FinishedTailMs = 60_000;
    private const long UnansweredOfferMaxPlaybackMs = 120_000;
    private const long PersistIntervalMs = 10_000;
    private const long AutoSeekWindowMs = 25_000;
    private const long AutoSeekToleranceMs = 12_000;
    private const long TtlMs = 90L * 24 * 60 * 60 * 1000;

    private readonly string _path;
    private readonly ILogger<VideoProgressStore>? _log;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);

    // Current active playback session state (cleared when player closes or video switches).
    private string? _activeSessionId;
    private string? _activeKey;
    private string? _activeResolvedKey;
    private string? _activeResolvedTitle;
    private bool _activeDismissed;
    private bool _activeInitialResumeChecked;
    private bool _activeLastPlaying;
    private bool _activeLastCompleted;
    private Entry? _activePending;
    private long _activeOfferPlaybackMs;
    private long _activeOfferLastPosMs = -1;
    private long _activeLastPosMs;
    private long _activeLastDurMs;
    private PendingAutoSeek? _autoSeek;
    private long _nextAutoSeekToken;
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
                    if (string.IsNullOrWhiteSpace(e.Key) || e.SavedAtMs < cutoff) continue;
                    if (e.OpenedAtMs <= 0) e.OpenedAtMs = e.SavedAtMs;
                    _entries[e.Key] = e;
                }
            }
        }
        catch (Exception ex)
        {
            _log?.LogDebug("video-progress load: {Msg}", ex.Message);
        }
    }

    private bool SaveLocked(bool force)
    {
        if (!_dirty && !force) return true;
        var nowTick = Environment.TickCount64;
        if (!force && nowTick - _lastSavedAtTick < PersistIntervalMs) return true;

        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var cutoff = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - TtlMs;
            var snapshot = _entries.Values
                .Where(e => e.SavedAtMs >= cutoff)
                .OrderByDescending(e => e.SavedAtMs)
                .Take(MaxEntries)
                .ToList();
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(snapshot, JsonCfg));
            File.Move(tmp, _path, overwrite: true);
            AppPaths.RestrictToOwner(_path);
            _dirty = false;
            _lastSavedAtTick = nowTick;
            return true;
        }
        catch (Exception ex)
        {
            _log?.LogDebug("video-progress save: {Msg}", ex.Message);
            return false;
        }
    }

    internal static string SessionIdOf(MediaSnapshot snap) =>
        $"{snap.SourceId ?? snap.App}|{snap.Title}|{snap.Artist}|{snap.Album}";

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
            var isTv = meta?.Kind is "episode" or "series" || s is not null || e is not null;
            var kind = isTv ? "tv" : "v";
            if (!isTv && y is not null)
            {
                keys.Add($"{kind}:{clean}|{y}");
            }
            else
            {
                keys.Add($"{kind}:{clean}|s{s}|e{e}");
                if (y is not null) keys.Add($"{kind}:{clean}|{y}");
            }
        }
        var raw = (snap.Title ?? "").Trim().ToLowerInvariant();
        if (raw.Length >= 2) keys.Add($"raw:{raw}");
        return keys;
    }

    internal static bool IsNearEnd(long posMs, long durMs) =>
        (durMs >= 10_000 && posMs >= (long)(durMs * 0.95))
        || (durMs >= 10 * 60_000 && posMs >= durMs - FinishedTailMs);

    /// <summary>
    /// Updates saved watch history and playback checkpoint for the active video (flushing to disk when
    /// closed/switched) and returns a <see cref="ResumeOffer"/> if a previously closed checkpoint exists
    /// ahead of the current timestamp.
    /// </summary>
    public ResumeOffer? Observe(
        MediaSnapshot? snap,
        VideoParseResult? parsed = null,
        VideoMetadata? meta = null,
        string? sourcePath = null,
        string? sourceKind = null)
    {
        if (snap is null || snap.MediaKind != "video" || string.IsNullOrWhiteSpace(snap.Title))
        {
            bool endedSession;
            lock (_gate)
            {
                endedSession = _activeSessionId is not null;
                _activeSessionId = null;
                _activeKey = null;
                _activeResolvedKey = null;
                _activeResolvedTitle = null;
                _activeDismissed = false;
                _activeInitialResumeChecked = false;
                _activeLastPlaying = false;
                _activeLastCompleted = false;
                _activePending = null;
                _activeOfferPlaybackMs = 0;
                _activeOfferLastPosMs = -1;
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
        var cleanPath = string.IsNullOrWhiteSpace(sourcePath) ? null : sourcePath.Trim();
        var cleanKind = string.IsNullOrWhiteSpace(sourceKind) ? null : sourceKind.Trim();
        var curYear = meta?.Year ?? parsed.Year;

        lock (_gate)
        {
            if (_activeSessionId != sessionId)
            {
                // Switching to another video / reopening the same video after close -> flush previous & evaluate resume.
                if (_activeSessionId is not null) SaveLocked(force: true);
                _activeSessionId = sessionId;
                _activeKey = null;
                _activeResolvedKey = null;
                _activeResolvedTitle = null;
                _activeDismissed = false;
                _activeInitialResumeChecked = false;
                _activeLastPlaying = snap.Playing;
                _activeLastCompleted = false;
                _activePending = null;
                _activeOfferPlaybackMs = 0;
                _activeOfferLastPosMs = -1;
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

            // Look up any existing entry across all candidate keys (skipping movies with a conflicting known year).
            Entry? existing = null;
            foreach (var k in keys)
            {
                if (_entries.TryGetValue(k, out var hit))
                {
                    if (curYear is not null && hit.Year is not null && curYear != hit.Year) continue;
                    existing = hit;
                    break;
                }
            }

            var resolvedPath = cleanPath ?? existing?.SourcePath;
            var resolvedKind = cleanKind ?? (cleanPath is not null ? null : existing?.SourceKind);
            var resolvedApp = !string.IsNullOrWhiteSpace(snap.App) ? snap.App : existing?.App;
            var resolvedSourceId = !string.IsNullOrWhiteSpace(snap.SourceId) ? snap.SourceId : existing?.SourceId;
            var resolvedOpenedAt = existing is { OpenedAtMs: > 0 } ? existing.OpenedAtMs : nowMs;
            var resolvedEpTitle = !string.IsNullOrWhiteSpace(meta?.EpisodeTitle)
                ? meta.EpisodeTitle
                : (!string.IsNullOrWhiteSpace(existing?.EpisodeTitle) ? existing.EpisodeTitle : parsed.EpisodeHint);

            if (existing is not null && !existing.Completed && existing.PosMs >= MinSavePosMs && !_activeDismissed && !_activeInitialResumeChecked)
            {
                // Guard against players starting fresh at 0:00 (or earlier than saved checkpoint):
                // offer to continue only on session open/switch, never on an in-session backward seek.
                var effectiveDur = durMs > 0 ? durMs : existing.DurMs;
                if (posMs + ResumeGapMs < existing.PosMs && !IsNearEnd(existing.PosMs, effectiveDur))
                {
                    if (UpdateSourceFieldsLocked(existing, resolvedPath, resolvedKind, resolvedApp, resolvedSourceId))
                    {
                        _dirty = true;
                        SaveLocked(force: false);
                    }
                    _activeKey = existing.Key;
                    _activeInitialResumeChecked = true;
                    _activeOfferLastPosMs = posMs;
                    if (_activePending is null || _activePending.PosMs < existing.PosMs)
                        _activePending = existing;
                    return new ResumeOffer(_activePending.PosMs, _activePending.SavedAtMs);
                }
                else
                {
                    _activeInitialResumeChecked = true;
                    if (_activePending is not null && posMs + ResumeGapMs >= _activePending.PosMs)
                    {
                        _activePending = null;
                        _activeDismissed = true;
                    }
                }
            }
            else if (_activePending is null)
            {
                _activeInitialResumeChecked = true;
            }

            // If an offer is currently active and unanswered, protect the saved checkpoint only for a bounded amount of playback.
            if (_activePending is not null)
            {
                if (snap.Playing && _activeOfferLastPosMs >= 0 && posMs > _activeOfferLastPosMs)
                    _activeOfferPlaybackMs += Math.Min(posMs - _activeOfferLastPosMs, 60_000);
                _activeOfferLastPosMs = posMs;

                if (posMs + ResumeGapMs < _activePending.PosMs && _activeOfferPlaybackMs < UnansweredOfferMaxPlaybackMs)
                {
                    if (UpdateSourceFieldsLocked(_activePending, resolvedPath, resolvedKind, resolvedApp, resolvedSourceId))
                    {
                        _dirty = true;
                        SaveLocked(force: false);
                    }
                    _activeKey = _activePending.Key;
                    return new ResumeOffer(_activePending.PosMs, _activePending.SavedAtMs);
                }

                // Offer timed out after bounded playback or viewer caught up to the saved checkpoint.
                _activePending = null;
                _activeDismissed = true;
                _activeInitialResumeChecked = true;
            }

            var isNearEnd = IsNearEnd(posMs, durMs);
            var effectivePosMs = posMs;
            var completed = existing?.Completed ?? false;

            if (isNearEnd)
            {
                completed = true;
            }
            else if (durMs >= 10_000)
            {
                // Rewatching from earlier resets completed state.
                if (posMs >= MinSavePosMs || (existing?.Completed == true && snap.Playing))
                    completed = false;
            }

            // Avoid overwriting a meaningful saved timestamp with a transient 0ms reset right as a player closes.
            if (effectivePosMs < MinSavePosMs)
            {
                if (_activeLastPosMs >= MinSavePosMs && durMs == _activeLastDurMs)
                {
                    effectivePosMs = _activeLastPosMs;
                }
                else if (existing is not null && existing.PosMs >= MinSavePosMs && !existing.Completed && !_activeDismissed && (durMs == 0 || durMs == existing.DurMs))
                {
                    effectivePosMs = existing.PosMs;
                }
            }

            if (effectivePosMs >= MinSavePosMs)
            {
                _activeLastPosMs = effectivePosMs;
                _activeLastDurMs = durMs;
            }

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
                EpisodeTitle = resolvedEpTitle,
                App = resolvedApp,
                SourceId = resolvedSourceId,
                SourcePath = resolvedPath,
                SourceKind = resolvedKind,
                Completed = completed,
                PosMs = Math.Max(0, effectivePosMs),
                DurMs = durMs > 0 ? durMs : (existing?.DurMs ?? 0),
                OpenedAtMs = resolvedOpenedAt,
                SavedAtMs = nowMs,
            };

            var hadKey = _entries.TryGetValue(primaryKey, out var prevAtPrimary);
            var transitionedToPaused = _activeLastPlaying && !snap.Playing;
            var transitionedToCompleted = !_activeLastCompleted && completed;
            _activeLastPlaying = snap.Playing;
            _activeLastCompleted = completed;
            var forceSave = transitionedToPaused
                || transitionedToCompleted
                || !hadKey
                || (prevAtPrimary is not null && prevAtPrimary.SourcePath != entry.SourcePath);

            // Save under primary key and clean superseded alias keys to prevent duplicates.
            _entries[primaryKey] = entry;
            for (var i = 1; i < keys.Count; i++)
                _entries.Remove(keys[i]);
            _activeKey = primaryKey;
            _dirty = true;
            SaveLocked(force: forceSave);
            return null;
        }
    }

    private static bool UpdateSourceFieldsLocked(
        Entry target,
        string? sourcePath,
        string? sourceKind,
        string? app,
        string? sourceId)
    {
        var changed = false;
        if (!string.IsNullOrWhiteSpace(sourcePath) && target.SourcePath != sourcePath)
        {
            target.SourcePath = sourcePath;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(sourceKind) && target.SourceKind != sourceKind)
        {
            target.SourceKind = sourceKind;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(app) && target.App != app)
        {
            target.App = app;
            changed = true;
        }
        if (!string.IsNullOrWhiteSpace(sourceId) && target.SourceId != sourceId)
        {
            target.SourceId = sourceId;
            changed = true;
        }
        return changed;
    }

    /// <summary>Attaches a resolved local path or URL asynchronously to the active session's history entry.</summary>
    public void AttachSource(string sessionId, string sourcePath, string sourceKind)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(sourcePath)) return;
        lock (_gate)
        {
            if (_activeSessionId != sessionId || _activeKey is null) return;
            if (!_entries.TryGetValue(_activeKey, out var entry)) return;
            if (UpdateSourceFieldsLocked(entry, sourcePath.Trim(), sourceKind?.Trim(), null, null))
            {
                entry.SavedAtMs = Math.Max(entry.SavedAtMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                _dirty = true;
                SaveLocked(force: true);
            }
        }
    }

    public Entry? GetActiveEntry(MediaSnapshot? snap)
    {
        if (snap is null) return null;
        lock (_gate)
        {
            if (_activeSessionId != SessionIdOf(snap) || _activeKey is null) return null;
            return _entries.TryGetValue(_activeKey, out var entry) ? entry : null;
        }
    }

    public IReadOnlyList<Entry> ListHistory(int limit = 100)
    {
        var cap = Math.Clamp(limit, 1, MaxEntries);
        var cutoff = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - TtlMs;
        lock (_gate)
        {
            return _entries.Values
                .Where(e => e.SavedAtMs >= cutoff)
                .OrderByDescending(e => e.SavedAtMs)
                .Take(cap)
                .Select(CloneEntry)
                .ToList();
        }
    }

    public Entry? GetByKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        lock (_gate)
        {
            return _entries.TryGetValue(key.Trim(), out var entry) ? CloneEntry(entry) : null;
        }
    }

    public bool Remove(string key) => RemoveEntry(key).Removed;

    public (bool Removed, bool Saved) RemoveEntry(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return (false, true);
        lock (_gate)
        {
            if (!_entries.Remove(key.Trim())) return (false, true);
            if (string.Equals(_activeKey, key.Trim(), StringComparison.OrdinalIgnoreCase)) _activeKey = null;
            if (string.Equals(_activePending?.Key, key.Trim(), StringComparison.OrdinalIgnoreCase)) _activePending = null;
            _dirty = true;
            var saved = SaveLocked(force: true);
            return (true, saved);
        }
    }

    public int ClearHistory() => ClearHistoryWithStatus().Cleared;

    public (int Cleared, bool Saved) ClearHistoryWithStatus()
    {
        lock (_gate)
        {
            var count = _entries.Count;
            if (count == 0 && !_dirty) return (0, true);
            _entries.Clear();
            _activeKey = null;
            _activePending = null;
            _dirty = true;
            var saved = SaveLocked(force: true);
            return (count, saved);
        }
    }

    /// <summary>Unconditionally clears any pending auto-seek intent (e.g. when launching a video from the start).</summary>
    public void DisarmAutoSeek()
    {
        lock (_gate) _autoSeek = null;
    }

    /// <summary>Arms a one-shot auto-seek so a newly launched video jumps to <paramref name="targetPosMs"/> once ready. Returns a token for clearing/confirming.</summary>
    public long ArmAutoSeek(string? key, string? title, long targetPosMs)
    {
        if (targetPosMs < 5_000) return 0;
        lock (_gate)
        {
            var token = ++_nextAutoSeekToken;
            _autoSeek = new PendingAutoSeek(
                Token: token,
                Key: string.IsNullOrWhiteSpace(key) ? null : key.Trim(),
                Title: string.IsNullOrWhiteSpace(title) ? null : title.Trim(),
                TargetPosMs: targetPosMs,
                ExpiresAtTick: Environment.TickCount64 + AutoSeekWindowMs);
            return token;
        }
    }

    /// <summary>Clears a pending auto-seek only if its token matches the one currently armed.</summary>
    public void ClearAutoSeek(long token)
    {
        if (token == 0) return;
        lock (_gate)
        {
            if (_autoSeek?.Token == token) _autoSeek = null;
        }
    }

    /// <summary>
    /// If a pending auto-seek matches <paramref name="snap"/> and the player is seekable, returns its token and
    /// target position without consuming it until <see cref="ConfirmAutoSeek"/> is called after seek success.
    /// </summary>
    public (long Token, long TargetPosMs)? PeekAutoSeek(MediaSnapshot? snap)
    {
        if (snap is null || snap.MediaKind != "video" || string.IsNullOrWhiteSpace(snap.Title))
            return null;

        var parsed = VideoDetector.Normalize(snap.Title, snap.Artist, snap.Album, snap.App);
        var snapKeys = CandidateKeys(snap, parsed, null);

        lock (_gate)
        {
            var pending = _autoSeek;
            if (pending is null) return null;
            if (Environment.TickCount64 > pending.ExpiresAtTick)
            {
                _autoSeek = null;
                return null;
            }
            if (!snap.CanSeek || snap.DurMs <= 0) return null;

            var matched = false;
            if (!string.IsNullOrWhiteSpace(pending.Key) && snapKeys.Contains(pending.Key, StringComparer.OrdinalIgnoreCase))
            {
                matched = true;
            }
            else if (!string.IsNullOrWhiteSpace(pending.Title) && VideoSourceResolver.TitlesMatch(snap.Title, pending.Title))
            {
                var pTitle = VideoDetector.Normalize(pending.Title);
                matched = pTitle.Season == parsed.Season
                    && pTitle.Episode == parsed.Episode
                    && (pTitle.Year is null || parsed.Year is null || pTitle.Year == parsed.Year);
            }
            else if (!string.IsNullOrWhiteSpace(pending.Key) && _entries.TryGetValue(pending.Key, out var entry))
            {
                var idConsistent = entry.Season == parsed.Season
                    && entry.Episode == parsed.Episode
                    && (entry.Year is null || parsed.Year is null || entry.Year == parsed.Year);
                matched = idConsistent && ((!string.IsNullOrWhiteSpace(entry.RawTitle) && VideoSourceResolver.TitlesMatch(snap.Title, entry.RawTitle))
                    || (!string.IsNullOrWhiteSpace(entry.Title) && VideoSourceResolver.TitlesMatch(snap.Title, entry.Title)));
            }

            if (!matched) return null;

            var curPos = MediaTimeline.AdvancePositionMs(snap.PosMs, snap.AgeMs, snap.Playing, snap.PlaybackRate, snap.DurMs);
            if (Math.Abs(curPos - pending.TargetPosMs) <= AutoSeekToleranceMs)
            {
                _autoSeek = null;
                _activeDismissed = true;
                _activePending = null;
                return null;
            }

            return (pending.Token, Math.Clamp(pending.TargetPosMs, 0L, snap.DurMs));
        }
    }

    /// <summary>Commits an auto-seek and dismisses the resume offer after the player accepts the seek.</summary>
    public void ConfirmAutoSeek(MediaSnapshot? snap, long token)
    {
        if (token == 0) return;
        lock (_gate)
        {
            if (_autoSeek?.Token != token) return;
            _autoSeek = null;
            if (snap is not null && _activeSessionId == SessionIdOf(snap))
            {
                _activeDismissed = true;
                _activePending = null;
            }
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

    private static Entry CloneEntry(Entry e) => new()
    {
        Key = e.Key,
        Title = e.Title,
        Kind = e.Kind,
        ImdbId = e.ImdbId,
        Season = e.Season,
        Episode = e.Episode,
        Year = e.Year,
        RawTitle = e.RawTitle,
        EpisodeTitle = e.EpisodeTitle,
        App = e.App,
        SourceId = e.SourceId,
        SourcePath = e.SourcePath,
        SourceKind = e.SourceKind,
        Completed = e.Completed,
        PosMs = e.PosMs,
        DurMs = e.DurMs,
        OpenedAtMs = e.OpenedAtMs,
        SavedAtMs = e.SavedAtMs,
    };

    private static readonly JsonSerializerOptions JsonCfg = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };
}
