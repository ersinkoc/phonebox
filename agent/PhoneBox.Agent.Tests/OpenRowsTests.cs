using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The address the agent opens on this computer when a phone taps a pushed entry: the entry's stored URL
/// (PushStore.ResolveUrl), read from the value the agent holds, never from what the phone says.
/// </summary>
public class OpenRowsTests
{
    [Fact]
    public void ResolveUrlFindsTheStoredEntryUrl()
    {
        var data = JsonSerializer.SerializeToElement(new { items = new object[]
            { new { label = "a", url = "https://mail.google.com/x" }, new { label = "b" }, new { label = "c", url = "http://ok/y" } } });
        Assert.Equal("https://mail.google.com/x", PushStore.ResolveUrl(data, 0)?.AbsoluteUri);
        Assert.Equal("http://ok/y", PushStore.ResolveUrl(data, 2)?.AbsoluteUri);
    }

    [Fact]
    public void ResolveUrlKeepsTheAddressAsItWasPushed()
    {
        const string escaped = "https://example.com/a%20b/c%2Fd?q=x%26y&z=%C5%9F#p%20q";
        var data = JsonSerializer.SerializeToElement(new object[] { new { label = "a", url = escaped } });
        Assert.Equal(escaped, PushStore.ResolveUrl(data, 0)?.AbsoluteUri);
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
}