using PhoneBox.Agent;
using Xunit;

// The Windows media reader (MediaPacer): every second while something asks, every 10 s while nothing does, at once on a
// request after a quiet spell or on a change Windows reports, and never more than once a gap.
public sealed class MediaPacerTests
{
    private sealed class Run : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private readonly Task _loop;
        private readonly Lock _gate = new();
        private readonly List<long> _readAt = [];
        public string Source = "track A"; // what the player shows now
        public volatile string? Shown;    // what the last reading saw
        public MediaPacer Pacer { get; }

        public Run(MediaPacer pacer)
        {
            Pacer = pacer;
            _loop = pacer.RunAsync(_ =>
            {
                lock (_gate) _readAt.Add(Environment.TickCount64);
                Shown = Source;
                return Task.CompletedTask;
            }, _cts.Token);
        }

        public int Reads { get { lock (_gate) return _readAt.Count; } }
        public long LastReadAt { get { lock (_gate) return _readAt[^1]; } }

        public async Task<bool> Until(Func<bool> done, int ms = 10_000)
        {
            var end = Environment.TickCount64 + ms;
            while (!done()) { if (Environment.TickCount64 > end) return false; await Task.Delay(10); }
            return true;
        }

        public async ValueTask DisposeAsync()
        {
            _cts.Cancel();
            try { await _loop; } catch (OperationCanceledException) { }
        }
    }

    private static MediaPacer Frozen(out Func<long, long> advance)
    {
        var now = 1_000_000L;
        advance = by => now += by;
        return new MediaPacer(() => now) { ActiveInterval = TimeSpan.FromMilliseconds(20), IdleInterval = TimeSpan.FromSeconds(30), Gap = TimeSpan.Zero };
    }

    [Fact]
    public async Task ReadsOnceAndThenWaitsTheIdlePeriodWhileNothingAsks()
    {
        await using var run = new Run(Frozen(out _));
        Assert.True(await run.Until(() => run.Reads == 1));
        await Task.Delay(300);
        Assert.Equal(1, run.Reads);
        Assert.True(run.Pacer.Idle);
    }

    [Fact]
    public async Task AnAskAfterAQuietSpellReadsAtOnce_ThenEverySecondUntilNothingAskedForAWhile()
    {
        var pacer = Frozen(out var advance);
        await using var run = new Run(pacer);
        Assert.True(await run.Until(() => run.Reads == 1));
        Assert.Equal(pacer.IdleInterval, pacer.NextWait);
        pacer.Ask();
        Assert.True(await run.Until(() => run.Reads >= 2)); // not after the 30 s idle wait
        Assert.Equal(pacer.ActiveInterval, pacer.NextWait); // asked recently: the active period
        advance(MediaPolling.WantedForMs - 1);
        Assert.Equal(pacer.ActiveInterval, pacer.NextWait);
        advance(1);
        Assert.True(pacer.Idle);
        Assert.Equal(pacer.IdleInterval, pacer.NextWait);
    }

    [Fact]
    public async Task APanelBackAfterATrackChangeWithoutAnyEventGetsTheNewTrackOnItsFirstAsk()
    {
        var pacer = Frozen(out var advance);
        await using var run = new Run(pacer);
        Assert.True(await run.Until(() => run.Shown == "track A"));
        advance(60_000);
        run.Source = "track B"; // the player moved on, and Windows said nothing
        await Task.Delay(100);
        Assert.Equal("track A", run.Shown);
        pacer.Ask(); // the panel's media widget asks as it comes back (GET /api/media)
        Assert.True(await run.Until(() => run.Shown == "track B")); // not after the 30 s idle wait
    }

    [Fact]
    public async Task ANewTrackIsReadAtOnceAndAtTheFullRateWhileItSettles_APlayOrPauseOnlyOnce()
    {
        var pacer = Frozen(out var advance);
        await using var run = new Run(pacer);
        Assert.True(await run.Until(() => run.Reads == 1));
        pacer.Changed(settle: false);
        Assert.True(await run.Until(() => run.Reads == 2));
        Assert.Equal(pacer.IdleInterval, pacer.NextWait); // a pause is read once: still idle
        pacer.Changed(settle: true);
        Assert.True(await run.Until(() => run.Reads >= 3));
        Assert.Equal(pacer.ActiveInterval, pacer.NextWait); // the title and the artwork settle
        advance(MediaPacer.SettleMs - 1);
        Assert.False(pacer.Idle);
        advance(1);
        Assert.True(pacer.Idle);
    }

    [Fact]
    public async Task AChangeRightAfterAnotherIsReadAfterTheGap_NotDropped()
    {
        var pacer = new MediaPacer(() => 1_000_000) { IdleInterval = TimeSpan.FromSeconds(30), Gap = TimeSpan.FromMilliseconds(100) };
        await using var run = new Run(pacer);
        Assert.True(await run.Until(() => run.Reads == 1));
        run.Source = "paused";
        pacer.Changed(settle: false);
        Assert.True(await run.Until(() => run.Shown == "paused"));
        run.Source = "playing"; // within the same gap: a throttle that drops it would show "paused" for the 30 s idle wait
        pacer.Changed(settle: false);
        Assert.True(await run.Until(() => run.Shown == "playing"));
    }

    [Fact]
    public async Task ABurstOfChangesIsReadAtMostOnceAGap_AndTheLastChangeIsRead()
    {
        var pacer = new MediaPacer { IdleInterval = TimeSpan.FromSeconds(30), Gap = TimeSpan.FromMilliseconds(200) };
        await using var run = new Run(pacer);
        Assert.True(await run.Until(() => run.Reads == 1));
        var first = Environment.TickCount64;
        long last = 0;
        for (var i = 0; i < 30; i++)
        {
            pacer.Changed(settle: false); // a play or pause flood, as Chrome sends in bursts
            last = Environment.TickCount64;
            await Task.Delay(20);
        }
        await Task.Delay(500);
        var reads = run.Reads - 1;
        var spanMs = last - first;
        Assert.InRange(reads, 2, spanMs / 200 + 2); // not one a change
        Assert.True(run.LastReadAt >= last, "a change in the burst's gap was dropped");
    }
}
