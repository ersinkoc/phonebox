using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

// The FPS widget's game session: graph, play time and the summary when the game closes.
public sealed class GameSessionTests
{
    private static FpsReading R(double fps, double low) => new("cs2", fps, 1000 / fps, low);

    [Fact]
    public void ASessionSamplesOnceASecondAndEndsWithASummary()
    {
        var s = new GameSessionTracker();
        s.Observe(R(300, 150), 10_000, startedAt: 4_000);
        s.Observe(R(999, 999), 10_500, 4_000);          // the same second: not sampled
        s.Observe(R(200, 100), 11_000, 4_000);
        Assert.Equal([300, 200], s.History);
        Assert.Equal(7_000, s.PlayMs(11_000));            // from the process start
        s.Observe(null, 20_000, null);                   // alt-tab: not over yet
        Assert.Null(s.Last);
        s.Observe(null, 11_000 + GameSessionTracker.GoneMs + 1, null);
        Assert.Equal(new GameSessionSummary("cs2", 7_000, 250, 125, 11_000), s.Last);
        Assert.Null(s.PlayMs(30_000));
        Assert.Empty(s.History);
    }

    [Fact]
    public void TheGraphKeepsTheLastMinute()
    {
        var s = new GameSessionTracker();
        for (int i = 0; i < 90; i++) s.Observe(R(100 + i, 50), 1_000L * i, 0);
        Assert.Equal(GameSessionTracker.HistorySize, s.History.Count);
        Assert.Equal(189, s.History[^1]);
    }
}
