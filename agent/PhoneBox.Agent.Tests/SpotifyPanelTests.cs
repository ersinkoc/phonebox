using PhoneBox.Agent;
using Xunit;

public class SpotifyPanelTests
{
    [Theory]
    [InlineData("GET", "items", true)]
    [InlineData("GET", "cover", true)]
    [InlineData("GET", "tracks/pbox-collection-album-41GuZcammIkupMPKH2OJ6I", true)]
    [InlineData("POST", "play/pbox-collection-album-41GuZcammIkupMPKH2OJ6I", true)]
    [InlineData("POST", "player/control", true)]
    [InlineData("POST", "player/transfer", true)]
    [InlineData("GET", "player/control", false)]
    [InlineData("POST", "items", false)]
    [InlineData("POST", "launch", false)]
    [InlineData("GET", "session", false)]
    [InlineData("POST", "play/../launch", false)]
    [InlineData("GET", "tracks/pbox-collection-playlist-short", false)]
    [InlineData("GET", "cover/other", false)]
    public void OnlySpotifyOperationsAreForwarded(string method, string operation, bool allowed) =>
        Assert.Equal(allowed, SpotifyPanel.Allowed(method, operation));
}
