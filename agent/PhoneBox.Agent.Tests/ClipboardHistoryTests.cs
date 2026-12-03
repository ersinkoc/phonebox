using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

// Clipboard history: off until the widget allows it, the last ten texts, no duplicates, and the phone picks by id only.
public sealed class ClipboardHistoryTests
{
    [Fact]
    public void KeepsTheLastTenWithoutDuplicates()
    {
        var items = new List<ClipItem>();
        for (int i = 1; i <= 12; i++) items = ClipboardHistory.Add(items, "text " + i, i, i);
        Assert.Equal(ClipboardHistory.MaxItems, items.Count);
        Assert.Equal("text 12", items[0].Text);
        items = ClipboardHistory.Add(items, "text 5", 13, 13);
        Assert.Equal("text 5", items[0].Text);
        Assert.Single(items, i => i.Text == "text 5");
        Assert.Same(items, ClipboardHistory.Add(items, "   ", 14, 14));
        Assert.Same(items, ClipboardHistory.Add(items, new string('x', ClipboardHistory.MaxChars + 1), 15, 15));
    }

    private static ClipboardHistory With(Dictionary<string, object>? options)
    {
        var dir = Directory.CreateTempSubdirectory("pb-clip-").FullName;
        var path = Path.Combine(dir, "config.json");
        var widget = options is null ? "" : JsonSerializer.Serialize(new { id = "c", type = "clipboard", x = 0, y = 0, w = 4, h = 4, options });
        File.WriteAllText(path, "{\"pages\":[{\"id\":\"p\",\"title\":\"p\",\"enabled\":true,\"widgets\":[" + widget + "]}]}");
        return new ClipboardHistory(new ConfigStore(path), Microsoft.Extensions.Logging.Abstractions.NullLogger<ClipboardHistory>.Instance);
    }

    [Fact]
    public void NothingIsRecordedOrPastedUntilTheWidgetAllowsIt()
    {
        Assert.False(With(null).Recording);                                      // no widget
        Assert.False(With(new() { ["title"] = "Clipboard" }).Recording);         // the default: off
        Assert.False(With(new() { ["record"] = true }).PasteAllowed);            // recording does not paste
        Assert.False(With(new() { ["record"] = false, ["paste"] = true }).PasteAllowed);
        if (OperatingSystem.IsWindows())
        {
            Assert.True(With(new() { ["record"] = true }).Recording);
            Assert.True(With(new() { ["record"] = true, ["paste"] = true }).PasteAllowed);
        }
    }

    [Fact]
    public void ThePhoneGetsTheStartOfALongText()
    {
        var c = With(new() { ["record"] = true });
        c.Remember(new string('a', 1000));
        var shown = Assert.Single(c.Snapshot());
        Assert.Equal(ClipboardHistory.ShownChars + 1, shown.Text.Length); // the start and an ellipsis
        Assert.Equal(1000, shown.Chars);
        Assert.False(c.Use(99)); // an id that was never given out
    }
}
