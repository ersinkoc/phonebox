namespace PhoneBox.Agent;

/// <summary>
/// How often Now Playing is read, the same on every system: every second while something asks for it (a widget that shows
/// the media, a media rule, a control), and every <see cref="IdlePoll"/> while nothing does. The first request after a quiet
/// spell reads at once.
/// </summary>
internal static class MediaPolling
{
    internal static readonly TimeSpan ActivePoll = TimeSpan.FromSeconds(1);
    internal static readonly TimeSpan IdlePoll = TimeSpan.FromSeconds(10);
    /// <summary>How long one request keeps the reader at ActivePoll.</summary>
    internal const long WantedForMs = 15_000;
    /// <summary>How old a reading a control may act on; an older one is read again first.</summary>
    internal const long FreshForMs = 2_000;

    internal static bool IsIdle(long lastRequest, long now) => now - lastRequest >= WantedForMs;
    internal static bool IsStale(long lastReading, long now) => now - lastReading > FreshForMs;

    /// <summary>
    /// A playing reading carried forward to <paramref name="now"/> (Stopwatch ticks) once it is over a second old. The panel
    /// adds the age it is sent only up to 5 s (a bogus age must not jump its bar), so a reading kept for up to IdlePoll would
    /// otherwise move the bar back.
    /// </summary>
    internal static MediaSnapshot? AsOfNow(MediaSnapshot? s, long now)
    {
        if (s is not { Playing: true, SampledAt: not 0, DurMs: > 0 }) return s;
        var ageMs = (long)System.Diagnostics.Stopwatch.GetElapsedTime(s.SampledAt, now).TotalMilliseconds;
        if (ageMs < 1000) return s;
        var pos = s.PosMs + (long)(ageMs * MediaTimeline.NormalizePlaybackRate(s.PlaybackRate));
        return s with { PosMs = Math.Min(pos, s.DurMs), SampledAt = now };
    }
}

/// <summary>
/// The reading loop of a media monitor that hears about changes (Windows): it reads at once on a request after a quiet
/// spell and on a change it was told of, at most once every <see cref="MinGap"/>, and otherwise waits ActivePoll or
/// IdlePoll. A change in a burst is never lost: one that comes while a read waits out the gap is read after it.
/// </summary>
internal sealed class MediaPacer(Func<long>? clock = null)
{
    /// <summary>
    /// After a new track or player the reader stays at ActivePoll this long, as the title and the artwork settle
    /// (<see cref="MediaArtworkCache"/> reads a new track's thumbnail again every second for its first 8 s).
    /// </summary>
    internal const long SettleMs = 8_000;
    internal static readonly TimeSpan MinGap = TimeSpan.FromSeconds(1);

    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private readonly SemaphoreSlim _wake = new(0, 1);
    private long _lastRequest = -MediaPolling.WantedForMs; // nobody has asked yet
    private long _settleUntil = long.MinValue / 2;
    private long _reads;

    internal TimeSpan ActiveInterval { get; set; } = MediaPolling.ActivePoll;
    internal TimeSpan IdleInterval { get; set; } = MediaPolling.IdlePoll;
    internal TimeSpan Gap { get; set; } = MinGap;

    /// <summary>How many readings the loop made; for tests and measurements.</summary>
    internal long Reads => Interlocked.Read(ref _reads);

    /// <summary>Nothing asked for WantedForMs and no new track is settling.</summary>
    internal bool Idle
    {
        get
        {
            var now = _clock();
            return MediaPolling.IsIdle(Interlocked.Read(ref _lastRequest), now) && now >= Interlocked.Read(ref _settleUntil);
        }
    }

    /// <summary>Someone reads the media now (Snapshot): read every second for a while, and at once after a quiet spell.</summary>
    internal void Ask()
    {
        var now = _clock();
        if (MediaPolling.IsIdle(Interlocked.Exchange(ref _lastRequest, now), now)) Wake();
    }

    /// <summary>The player, its track or its playback state changed; <paramref name="settle"/> for a new track or player.</summary>
    internal void Changed(bool settle)
    {
        if (settle) Interlocked.Exchange(ref _settleUntil, _clock() + SettleMs);
        Wake();
    }

    /// <summary>How long the loop waits after a reading unless something wakes it.</summary>
    internal TimeSpan NextWait => Idle ? IdleInterval : ActiveInterval;

    private void Wake() { try { _wake.Release(); } catch (SemaphoreFullException) { } }

    internal async Task RunAsync(Func<CancellationToken, Task> read, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var started = _clock();
            await read(ct);
            Interlocked.Increment(ref _reads);
            await _wake.WaitAsync(NextWait, ct);
            // woken early: still at most one reading a gap, the change that woke it read after the wait
            var left = Gap - TimeSpan.FromMilliseconds(_clock() - started);
            if (left > TimeSpan.Zero) await Task.Delay(left, ct);
        }
    }
}
