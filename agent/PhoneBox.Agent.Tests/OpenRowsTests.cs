using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The addresses the agent opens on this computer when a phone taps a row: a pushed list entry's stored URL
/// (PushStore.ResolveUrl) and a watchlist symbol's Yahoo Finance page (StockService.YahooSymbol).
/// </summary>
public class OpenRowsTests
{
    [Fact]
    public void ResolveUrlFindsTheStoredEntryUrl()
    {
        var data = JsonSerializer.SerializeToElement(new { items = new object[]
            { new { label = "a", url = "https://mail.google.com/x" }, new { label = "b" }, new { label = "c", url = "http://ok/y" } } });
        Assert.Equal("https://mail.google.com/x", PushStore.ResolveUrl(data, 0));
        Assert.Equal("http://ok/y", PushStore.ResolveUrl(data, 2));
    }

    [Fact]
    public void ResolveUrlRejectsMissingOrNonWebEntries()
    {
        var data = JsonSerializer.SerializeToElement(new { items = new object[] { new { label = "a", url = "ftp://x/y" }, new { label = "b" } } });
        Assert.Null(PushStore.ResolveUrl(data, 0)); // not a web scheme
        Assert.Null(PushStore.ResolveUrl(data, 1)); // no url
        Assert.Null(PushStore.ResolveUrl(data, 2)); // out of range
        Assert.Null(PushStore.ResolveUrl(default, 0));
        Assert.Null(PushStore.ResolveUrl(JsonSerializer.SerializeToElement(new { other = 1 }), 0));
    }

    [Theory]
    [InlineData("ustsm", "TSM")]
    [InlineData("kr005930", "005930.KS")]
    [InlineData("tw2330", "2330.TW")]
    [InlineData("hk00700", "00700.HK")]
    [InlineData("sh600000", null)]
    [InlineData("not-a-code", null)]
    public void YahooSymbolMapsWatchlistCodes(string code, string? expected) =>
        Assert.Equal(expected, StockService.YahooSymbol(code));
}
