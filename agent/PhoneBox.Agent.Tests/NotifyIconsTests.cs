using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

// Forwarded phone notifications with their app icon: kept in memory by content, only small PNG / JPEG / WebP pictures.
public sealed class NotifyIconsTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13];

    [Fact]
    public void PicturesAreRecognisedByTheirFirstBytes()
    {
        Assert.Equal("image/png", NotifyIcons.ImageType(Png));
        Assert.Equal("image/jpeg", NotifyIcons.ImageType([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal("image/webp", NotifyIcons.ImageType("RIFF\0\0\0\0WEBPVP8 "u8.ToArray()));
        Assert.Null(NotifyIcons.ImageType("<svg>"u8.ToArray()));
    }

    [Fact]
    public void BothPlainBase64AndDataUrlsWorkAndBadOnesAreDropped()
    {
        var b64 = Convert.ToBase64String(Png);
        Assert.NotNull(NotifyIcons.Decode(b64));
        Assert.NotNull(NotifyIcons.Decode("data:image/png;base64," + b64));
        Assert.Null(NotifyIcons.Decode("data:image/png," + b64));           // not base64
        Assert.Null(NotifyIcons.Decode("not base64 at all"));
        Assert.Null(NotifyIcons.Decode(Convert.ToBase64String("hello"u8.ToArray()))); // not a picture
        var big = new byte[NotifyIcons.MaxBytes + 1]; Png.CopyTo(big, 0);
        Assert.Null(NotifyIcons.Decode(Convert.ToBase64String(big)));
    }

    [Fact]
    public void TheEventCarriesAnIdAndTheSameIconIsKeptOnce()
    {
        var icons = new NotifyIcons();
        var b64 = Convert.ToBase64String(Png);
        using var doc = JsonDocument.Parse($$"""{"app":"WhatsApp","package":"com.whatsapp","title":"Ali","text":"hi","icon":"{{b64}}"}""");
        var out1 = icons.Strip(doc.RootElement);
        Assert.False(out1.TryGetProperty("icon", out _));
        Assert.Equal("WhatsApp", out1.GetProperty("app").GetString());
        Assert.Equal("Ali", out1.GetProperty("title").GetString());
        var id = out1.GetProperty("iconId").GetString()!;
        Assert.Matches("^[0-9a-f]{16}$", id);
        Assert.Equal(Png, icons.Get(id)!.Value.Bytes);
        Assert.Equal(id, icons.Strip(doc.RootElement).GetProperty("iconId").GetString()); // same picture, same id

        using var bad = JsonDocument.Parse("""{"text":"x","icon":"nope","iconId":"forged"}""");
        var out2 = icons.Strip(bad.RootElement);
        Assert.False(out2.TryGetProperty("iconId", out _)); // a sender cannot point at another icon
        using var plain = JsonDocument.Parse("""{"text":"no icon"}""");
        Assert.Equal("no icon", icons.Strip(plain.RootElement).GetProperty("text").GetString());
        Assert.Null(icons.Get("0000000000000000"));
    }

    [Fact]
    public void ThePhoneCanLoadTheIcons()
    {
        Assert.True(Lan.AllowedOverLan("/api/notify/icon"));
        Assert.True(UsbLink.Allowed("GET", "/api/notify/icon"));
    }
}
