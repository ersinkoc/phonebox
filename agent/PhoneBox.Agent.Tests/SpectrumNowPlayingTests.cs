using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

// Spectrum bars follow only the app Now Playing shows (default), or everything the computer plays.
public sealed class SpectrumNowPlayingTests
{
    private static WidgetConfig Spectrum(string? source) => new()
    {
        Type = "spectrum",
        Options = source is null ? null : new() { ["source"] = JsonSerializer.SerializeToElement(source) },
    };

    [Fact]
    public void NowPlayingIsTheDefaultAndOneWidgetAskingForItWins()
    {
        Assert.True(SpectrumAnalyzer.FollowsPlayer([Spectrum(null)]));
        Assert.True(SpectrumAnalyzer.FollowsPlayer([Spectrum("nowplaying")]));
        Assert.False(SpectrumAnalyzer.FollowsPlayer([Spectrum("all")]));
        Assert.True(SpectrumAnalyzer.FollowsPlayer([Spectrum("all"), Spectrum(null)]));
        Assert.False(SpectrumAnalyzer.FollowsPlayer([new WidgetConfig { Type = "media" }]));
    }

    private static DeckSession Session(int pid, string process, double peak) =>
        new("id" + pid, process, pid, "dev", 50, false, peak, process);

    [Fact]
    public void ThePlayersProcessesLoudestFirstAndNothingWhilePaused()
    {
        var sessions = new[] { Session(10, "Discord", 0.9), Session(20, "chrome", 0.1), Session(21, "chrome", 0.6), Session(30, "Spotify", 0.5) };
        var chrome = new MediaSnapshot("Chrome", "Song", "", "", true, 0, 0, 0, false) { SourceId = "Chrome" };
        Assert.Equal([21, 20], ControlDeck.PlayerPids(chrome, sessions));
        var spotify = new MediaSnapshot("Spotify", "Song", "", "", true, 0, 0, 0, false) { SourceId = "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify" };
        Assert.Equal([30], ControlDeck.PlayerPids(spotify, sessions));
        Assert.Empty(ControlDeck.PlayerPids(spotify with { Playing = false }, sessions));
        Assert.Empty(ControlDeck.PlayerPids(null, sessions));
        // Discord is never picked for a player, even when it is the loudest
        Assert.DoesNotContain(10, ControlDeck.PlayerPids(chrome, sessions));
    }
}
