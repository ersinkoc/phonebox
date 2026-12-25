using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

// Which of the computer's media apps Now playing follows (Settings › Now playing, #1826): one choice for the agent, so the
// panel, the rules, the lyrics and the Control Deck agree.
public sealed class MediaAppsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"phonebox-media-apps-{Guid.NewGuid():N}");

    public MediaAppsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static MediaAppsConfig Apps(string mode, params string[] apps) => new() { Mode = mode, Apps = [.. apps] };

    [Fact]
    public void TheListIsKeptTrimmedCutAndWithoutRepeats_AtMost40_AndAnUnknownModeIsAll()
    {
        var long1 = new string('a', 250);
        var n = MediaApps.Normalize(new MediaAppsConfig { Mode = " ONLY ", Apps = ["  Spotify ", "spotify", "", "   ", long1, .. Enumerable.Range(0, 60).Select(i => $"app{i}")] });
        Assert.Equal("only", n.Mode);
        Assert.Equal("Spotify", n.Apps[0]);
        Assert.Equal(200, n.Apps[1].Length);
        Assert.Equal(MediaApps.MaxApps, n.Apps.Count);
        Assert.Equal(n.Apps.Count, n.Apps.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal("all", MediaApps.Normalize(new MediaAppsConfig { Mode = "some", Apps = ["x"] }).Mode);
        Assert.Equal("all", MediaApps.Normalize(null).Mode);
    }

    [Fact]
    public void OnlyWithNothingCheckedCountsEveryApp_LikeAll()
    {
        Assert.False(MediaApps.Filters(Apps("only")));
        Assert.True(MediaApps.Counts(Apps("only"), "Spotify.exe", "Spotify"));
        Assert.False(MediaApps.Filters(Apps("all", "Spotify.exe")));
        Assert.True(MediaApps.Filters(Apps("only", "Spotify.exe")));
        Assert.True(MediaApps.Filters(Apps("except", "Spotify.exe")));
    }

    [Theory]
    // by the system's key, by the name shown, without case; an MPRIS instance counts as its player
    [InlineData("only", "Spotify.exe", "Spotify", true)]
    [InlineData("only", "spotify", "Spotify", true)]
    [InlineData("only", "chrome", "Chrome", false)]
    [InlineData("except", "Spotify.exe", "Spotify", false)]
    [InlineData("except", "SPOTIFY.EXE", null, false)]
    [InlineData("except", "chrome", "Chrome", true)]
    [InlineData("except", "firefox.instance_1_23", null, false)]
    public void AnAppCountsByItsKeyOrItsName(string mode, string key, string? name, bool counts) =>
        Assert.Equal(counts, MediaApps.Counts(Apps(mode, mode == "only" ? "Spotify" : "spotify.exe", "firefox"), key, name));

    private static readonly (string Key, string Name)[] Players = [("chrome", "Chrome"), ("Spotify.exe", "Spotify"), ("MSEdge", "Edge")];

    [Fact]
    public void NowPlayingFollowsTheSwipedOrCurrentPlayerWhileItCounts_ElseTheFirstThatDoes()
    {
        var except = Apps("except", "chrome");
        Assert.Equal(1, MediaApps.Pick(except, Players, selectedKey: null, currentKey: "chrome")); // Windows' current is left out
        Assert.Equal(2, MediaApps.Pick(except, Players, selectedKey: "MSEdge", currentKey: "Spotify.exe")); // a swipe's pick stays
        Assert.Equal(1, MediaApps.Pick(except, Players, selectedKey: "chrome", currentKey: "chrome")); // ...while it counts
        Assert.Equal(-1, MediaApps.Pick(Apps("only", "vlc"), Players, null, "chrome")); // only apps that don't count play
        // every app counts: Windows' own choice, as before
        Assert.Equal(0, MediaApps.Pick(Apps("all"), Players, null, "chrome"));
        Assert.Equal(-1, MediaApps.Pick(Apps("all"), Players, null, null));
    }

    [Fact]
    public void PlayPauseSendsNoMediaKeyWhileOnlyAppsThatDontCountAreThere_ButDoesWithNoPlayerAtAll()
    {
        Assert.False(MediaApps.MediaKeyAllowed(Apps("except", "chrome"), [("chrome", "Chrome")]));
        Assert.True(MediaApps.MediaKeyAllowed(Apps("except", "chrome"), [])); // a player Windows doesn't list
        Assert.True(MediaApps.MediaKeyAllowed(Apps("all"), [("chrome", "Chrome")]));
        Assert.True(MediaApps.MediaKeyAllowed(Apps("only"), [("chrome", "Chrome")])); // nothing checked: every app counts
    }

    [Fact]
    public void LinuxLeavesOutThePlayersThatDontCountBeforeOneIsPicked()
    {
        var lines = "spotify\tPlaying\tSong\tA\tB\t1000\t200000000\t\tspotify\t\n"
            + "firefox.instance_1_23\tPlaying\tVideo\tC\tD\t2000\t300000000\t\tfirefox\t";
        var kept = MediaMonitor.KeepCounted(lines, Apps("except", "spotify"), out var leftOut);
        Assert.True(leftOut);
        Assert.DoesNotContain("Song", kept);
        Assert.Equal("firefox.instance_1_23", MediaMonitor.PickPlayer(kept, null)![0]);
        Assert.Equal("spotify", MediaMonitor.PickPlayer(MediaMonitor.KeepCounted(lines, Apps("only", "Spotify"), out _), null)![0]);
        Assert.Equal(lines, MediaMonitor.KeepCounted(lines, Apps("only"), out var none));
        Assert.False(none);
    }

    [Fact]
    public void AnInstanceListedByItselfIsLeftOut_ButNotTheAppsOtherWindows()
    {
        var lines = "firefox.instance_1_23\tPlaying\tVideo\tC\tD\t2000\t300000000\t\tfirefox\t\n"
            + "firefox.instance_4_56\tPlaying\tOther\tE\tF\t3000\t300000000\t\tfirefox\t";
        var kept = MediaMonitor.KeepCounted(lines, Apps("except", "firefox.instance_1_23"), out var leftOut);
        Assert.True(leftOut);
        Assert.Equal("firefox.instance_4_56", MediaMonitor.PickPlayer(kept, null)![0]);
        // listed by the app's name, every window of it is left out
        Assert.Null(MediaMonitor.PickPlayer(MediaMonitor.KeepCounted(lines, Apps("except", "firefox"), out _), null));
    }

    private ConfigStore Store(string json)
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, json);
        return new ConfigStore(path);
    }

    [Fact]
    public async Task OnlyAppsThatDontCountPlaying_ReadsAsNothing_AndAChangeAppliesAtTheNextReading()
    {
        var cfg = Store("""{"mediaApps":{"mode":"except","apps":["Spotify"]}}""");
        using var polled = new SemaphoreSlim(0);
        var monitor = new MediaMonitor(NullLogger<MediaMonitor>.Instance, cfg)
        {
            ActivePollInterval = TimeSpan.FromSeconds(30),
            IdlePollInterval = TimeSpan.FromSeconds(30),
            ReadPlatform = () =>
            {
                var snap = new MediaSnapshot("Spotify", "Track", "Artist", "Album", true, 10_000, 120_000, 0, true);
                polled.Release();
                return (snap, "");
            },
        };
        await monitor.StartAsync(CancellationToken.None);
        try
        {
            Assert.True(await polled.WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.True(await Until(() => monitor.OnlyIgnoredPlay));
            Assert.Null(monitor.Peek());
            Assert.False(await monitor.Control("playpause", null)); // no player is asked, not even a default one
            // the app counts again: the next reading shows it
            Assert.Null(cfg.Save("""{"mediaApps":{"mode":"all","apps":[]}}"""));
            monitor.Snapshot();
            Assert.True(await Until(() => monitor.Peek()?.App == "Spotify"));
            Assert.False(monitor.OnlyIgnoredPlay);
        }
        finally { await monitor.StopAsync(CancellationToken.None); }
    }

    private static async Task<bool> Until(Func<bool> done, int ms = 10_000)
    {
        var end = Environment.TickCount64 + ms;
        while (!done()) { if (Environment.TickCount64 > end) return false; await Task.Delay(20); }
        return true;
    }

    [Fact]
    public void TheListStaysOnThisComputer_ItIsNotInThePhonesConfig()
    {
        var cfg = Store("""{"mediaApps":{"mode":"only","apps":["SecretPlayer"]}}""");
        Assert.Equal("only", cfg.Get().MediaApps.Mode);
        var phone = System.Text.Json.JsonSerializer.Serialize(cfg.Get().ToPublic());
        Assert.DoesNotContain("SecretPlayer", phone);
        Assert.DoesNotContain("mediaApps", phone, StringComparison.OrdinalIgnoreCase);
    }
}
