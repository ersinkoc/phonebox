using Windows.Media.Control;

namespace PhoneBox.Agent;

/// <summary>Watches and controls the current Windows media session (Spotify, browsers, ...).</summary>
public sealed class MediaMonitor(ILogger<MediaMonitor> log) : BackgroundService
{
    private GlobalSystemMediaTransportControlsSessionManager? _mgr;
    private volatile MediaSnapshot? _snap;
    private readonly MediaArtworkCache _art = new();
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private readonly object _selectGate = new();
    private GlobalSystemMediaTransportControlsSession? _observed;
    private volatile GlobalSystemMediaTransportControlsSession? _control;
    private long _revision;
    // the player picked by a swipe on Now Playing (its app id); null: Windows' current one
    private volatile string? _selected;
    // every second while something asks, every 10 s while nothing does, and at once when Windows reports a change
    private readonly MediaPacer _pacer = new();
    // when the last reading was taken; a control acts on that reading, so it reads again first when this is old
    private long _lastReading = long.MinValue / 2;

    public AlbumArt? Art => _art.Current;

    /// <summary>Asks for the media: the reader reads every second while something asks (see <see cref="MediaPolling"/>).</summary>
    public MediaSnapshot? Snapshot()
    {
        _pacer.Ask();
        return Reading();
    }

    /// <summary>
    /// The last reading, without asking for the next one: the state frame every panel gets each second uses this, so a panel
    /// on screen does not keep the reader at the full rate by itself. A widget that shows the media asks through Snapshot
    /// (GET /api/media) while it is on screen (#523).
    /// </summary>
    public MediaSnapshot? Peek() => Reading();

    /// <summary>How many readings the loop made; for measurements.</summary>
    internal long Reads => _pacer.Reads;

    // a reading can be up to IdlePoll old while nothing asks: a playing one is carried forward, so the bar does not jump back
    private MediaSnapshot? Reading() => MediaPolling.AsOfNow(_snap, System.Diagnostics.Stopwatch.GetTimestamp());

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try
        {
            await _pacer.RunAsync(async token =>
            {
                try
                {
                    if (_mgr is null)
                    {
                        _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
                        _mgr.CurrentSessionChanged += SessionChanged;
                    }
                    await Poll(token);
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    log.LogDebug("media: {Msg}", ex.Message);
                    _snap = null;
                }
            }, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        finally
        {
            if (_mgr is not null) _mgr.CurrentSessionChanged -= SessionChanged;
            Observe(null);
            _art.Clear();
        }
    }

    // A new player or track is read at once, and every second while its title and artwork settle; a play or a pause is read
    // at once. The timeline is not followed: players report it several times a second, and the position is carried
    // forward (Reading), so a seek while nothing asks waits for the next reading.
    private void SessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        Interlocked.Increment(ref _revision);
        _pacer.Changed(settle: true);
    }
    private void PropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        Interlocked.Increment(ref _revision);
        _pacer.Changed(settle: true);
    }
    private void PlaybackChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => _pacer.Changed(settle: false);
    private void Observe(GlobalSystemMediaTransportControlsSession? session)
    {
        if (ReferenceEquals(session, _observed)) return;
        if (_observed is not null)
        {
            _observed.MediaPropertiesChanged -= PropertiesChanged;
            _observed.PlaybackInfoChanged -= PlaybackChanged;
        }
        _observed = session;
        if (_observed is not null)
        {
            _observed.MediaPropertiesChanged += PropertiesChanged;
            _observed.PlaybackInfoChanged += PlaybackChanged;
        }
    }

    private async Task Poll(CancellationToken ct = default, bool onlyIfStale = false)
    {
        await _pollGate.WaitAsync(ct);
        // a control that waited here for another's reading uses that one instead of reading again
        if (onlyIfStale && !MediaPolling.IsStale(Interlocked.Read(ref _lastReading), Environment.TickCount64)) { _pollGate.Release(); return; }
        var before = Reading(); // carried forward: a reading 10 s after the last is not a seek
        var asked = Environment.TickCount64;
        try
        {
            await PollCore(ct);
            Interlocked.Exchange(ref _lastReading, asked);
        }
        finally
        {
            _pollGate.Release();
            // a new track, a pause or a seek reaches the phone now, not at its next whole-second state
            if (StateSignal.MediaChanged(before, _snap)) StateSignal.Poke();
        }
    }

    /// <summary>The player Now playing follows: the one picked by a swipe while it is still there, else Windows' current one.</summary>
    private GlobalSystemMediaTransportControlsSession? Shown()
    {
        if (_mgr is null) return null;
        if (_selected is { } id)
        {
            var picked = _mgr.GetSessions().FirstOrDefault(x => x.SourceAppUserModelId == id);
            if (picked is not null) return picked;
            _selected = null; // the picked player closed: back to Windows' choice
        }
        return _mgr.GetCurrentSession();
    }

    /// <summary>Shows the next (step 1) or previous (step -1) player that has a media session, in Windows' order.</summary>
    public async Task<bool> Select(int step)
    {
        if (_mgr is null) return false;
        string target;
        string? previous;
        lock (_selectGate)
        {
            var all = _mgr.GetSessions().ToList();
            if (all.Count < 2) return false;
            var now = Shown();
            var i = Math.Max(0, all.FindIndex(x => x.SourceAppUserModelId == now?.SourceAppUserModelId));
            previous = _selected;
            target = all[((i + Math.Sign(step == 0 ? 1 : step)) % all.Count + all.Count) % all.Count].SourceAppUserModelId;
            _selected = target;
        }
        Interlocked.Increment(ref _revision);
        try { await Poll(); }
        catch
        {
            // the new player could not be read: keep the pair that is published (snapshot A, controls A)
            lock (_selectGate) { if (_selected == target) _selected = previous; }
            return false;
        }
        if (_snap?.SourceId != target)
        {
            // the snapshot did not switch to the picked player: do not leave the controls on another one
            lock (_selectGate) { if (_selected == target) _selected = previous; }
            return false;
        }
        return true;
    }

    private async Task PollCore(CancellationToken ct)
    {
        var s = Shown();
        Observe(s);
        if (s is null) { _snap = null; _control = null; _art.Clear(); return; }
        var revision = Interlocked.Read(ref _revision);

        var props = await s.TryGetMediaPropertiesAsync();
        var pb = s.GetPlaybackInfo();
        var tl = s.GetTimelineProperties();
        var playing = pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;

        // the title and the timeline are read together, before the artwork can take a while
        var sampledAt = System.Diagnostics.Stopwatch.GetTimestamp();
        var rate = MediaTimeline.NormalizePlaybackRate(pb.PlaybackRate);
        var elapsedMs = tl.LastUpdatedTime.Year > 2000
            ? (DateTimeOffset.Now - tl.LastUpdatedTime).TotalMilliseconds
            : 0;
        var durMs = (long)Math.Max(0, (tl.EndTime - tl.StartTime).TotalMilliseconds);
        var posMs = MediaTimeline.AdvancePositionMs((long)tl.Position.TotalMilliseconds, elapsedMs, playing, rate, durMs);
        var timeline = StreamTimelines.Shared.Read(s.SourceAppUserModelId, props.Title, props.Artist, posMs, durMs, playing);

        var key = $"{s.SourceAppUserModelId}|{props.Title}|{props.Artist}";
        // Refresh after metadata events and while a new track's thumbnail is still settling.
        try
        {
            await _art.UpdateAsync(key, revision, props.Thumbnail is { } thumb ? async token =>
            {
                using var stream = await thumb.OpenReadAsync();
                if (stream.Size > 8 * 1024 * 1024) return null;
                using var ms = new MemoryStream();
                await stream.AsStreamForRead().CopyToAsync(ms, token);
                return ms.Length > 0 ? new AlbumArt(ms.ToArray(), string.IsNullOrEmpty(stream.ContentType) ? "image/png" : stream.ContentType) : null;
            } : null, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { log.LogDebug("cover art: {Msg}", ex.Message); }

        var players = _mgr!.GetSessions().ToList(); // for the "1 / 2" on Now playing and its swipe

        _control = s; // the session Control/PauseAsync use is published with the snapshot that describes it
        _snap = new MediaSnapshot(
            App: MediaAppName.Friendly(s.SourceAppUserModelId),
            Title: props.Title ?? "",
            Artist: props.Artist ?? "",
            Album: props.AlbumTitle ?? "",
            Playing: playing,
            PosMs: timeline.PosMs,
            DurMs: timeline.DurMs,
            ArtId: Art is null ? 0 : _art.Id,
            CanSeek: pb.Controls.IsPlaybackPositionEnabled,
            PlaybackRate: rate)
        {
            PosKnown = timeline.PositionKnown,
            SampledAt = sampledAt, SourceId = s.SourceAppUserModelId,
            Players = players.Count, PlayerIndex = Math.Max(0, players.FindIndex(x => x.SourceAppUserModelId == s.SourceAppUserModelId)),
        };
    }

    /// <summary>
    /// While nothing asks, the last reading can be up to IdlePoll old: a control (a rule, a macro, the deck) reads again before
    /// it acts on it, so it acts on the player that is current now.
    /// </summary>
    private async Task RefreshIfStale()
    {
        if (!MediaPolling.IsStale(Interlocked.Read(ref _lastReading), Environment.TickCount64)) return;
        try { await Poll(onlyIfStale: true); }
        catch (Exception ex) { log.LogDebug("media: {Msg}", ex.Message); }
    }

    public async Task<bool> Control(string action, long? ms)
    {
        await RefreshIfStale();
        var s = _control;
        if (s is null)
        {
            // No session: send the media key instead (wakes up Spotify, for example).
            if (action == "playpause") { Keys.Tap(Keys.VK_MEDIA_PLAY_PAUSE); return true; }
            return false;
        }
        var ok = action switch
        {
            "playpause" => await s.TryTogglePlayPauseAsync(),
            "next" => await s.TrySkipNextAsync(),
            "prev" => await s.TrySkipPreviousAsync(),
            "seek" when ms is { } m => await s.TryChangePlaybackPositionAsync(TimeSpan.FromMilliseconds(m + StreamTimelines.Shared.StartOf(s.SourceAppUserModelId)).Ticks),
            _ => false,
        };
        try { await Poll(); } catch { }
        return ok;
    }

    public async Task<bool> PauseAsync()
    {
        await RefreshIfStale();
        var s = _control;
        if (s is null || s.GetPlaybackInfo().PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            return false;
        var ok = await s.TryPauseAsync();
        try { await Poll(); } catch { }
        return ok;
    }
}
