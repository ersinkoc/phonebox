using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

// Now Playing's volume row changes the playing app's own volume in the mixer, not the whole computer's
public class MediaAppVolumeTests
{
    private static DeckSession S(string id, string name, string process, int pid = 100) =>
        new(id, name, pid, "dev", 50, false, 0, process);

    private static readonly DeckSession[] Mixer =
    [
        S("sys", "System sounds", "System sounds", 0),
        S("chrome1", "Google Chrome", "chrome"),
        S("chrome2", "Google Chrome", "chrome", 101),
        S("spotify", "Spotify", "Spotify", 200),
        S("ff", "Firefox", "firefox", 300),
        S("discord", "Discord", "Discord", 400),
    ];

    [Theory]
    [InlineData("Chrome", "Chrome", new[] { "chrome1", "chrome2" })]
    [InlineData("Spotify.exe", "Spotify", new[] { "spotify" })]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify", new[] { "spotify" })]
    [InlineData("308046B0AF4A39CB", "Firefox", new[] { "ff" })]
    [InlineData("MSEdge", "Edge", new string[0])]
    public void FindsThePlayersOwnSessions(string sourceId, string app, string[] expected) =>
        Assert.Equal(expected, ControlDeck.MediaSessions(sourceId, app, Mixer).Select(s => s.Id).ToArray());

    [Fact]
    public void NeverPicksSystemSoundsOrAnUnrelatedApp()
    {
        var found = ControlDeck.MediaSessions("Chrome", "Chrome", Mixer);
        Assert.DoesNotContain(found, s => s.Pid == 0 || s.Id == "discord");
        Assert.Empty(ControlDeck.MediaSessions(null, null, Mixer));
    }
}
