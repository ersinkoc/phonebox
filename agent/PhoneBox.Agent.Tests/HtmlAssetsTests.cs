using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

public sealed class HtmlAssetsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-html-" + Guid.NewGuid().ToString("N"));
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
    public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); }

    [Fact]
    public void AcceptsOnlyBoundedRasterUploads()
    {
        var assets = new HtmlAssets(_dir);
        Assert.NotNull(assets.Save("image/svg+xml", "<svg/>"u8.ToArray(), out _));
        Assert.NotNull(assets.Save("image/png", "<script>"u8.ToArray(), out _));
        Assert.NotNull(assets.Save("image/webp", Png, out _));
        Assert.NotNull(assets.Save("image/png", new byte[ShortcutIconUploads.MaxBytes + 1], out _));
        Assert.False(Directory.Exists(_dir));
        Assert.False(Lan.AllowedOverLan("/api/settings/html-asset"));
        Assert.False(Lan.AllowedOverLan("/api/settings/html-asset/id"));
        Assert.True(Lan.AllowedOverLan("/api/widget/p/w/asset/id"));
    }

    [Fact]
    public void AReplacementGetsANewAddressAndSurvivesASaveAndRestart()
    {
        var root = Path.Combine(_dir, "html-assets");
        var assets = new HtmlAssets(root);
        Assert.Null(assets.Save("image/png", Png, out var original));
        var webp = Convert.FromBase64String("UklGRiIAAABXRUJQVlA4IBYAAAAwAQCdASoBAAEADsD+JaQAA3AAAAAA");
        Assert.Null(assets.Save("image/webp", webp, out var replacement));
        Assert.NotEqual(original, replacement);
        var widget = new WidgetConfig { Type = "html", W = 3, H = 2 };
        widget.Set("assets", new Dictionary<string, string> { ["cat.webp"] = replacement });
        var cfg = new AgentConfig { Pages = [new() { Enabled = true, Widgets = [widget] }] };
        var path = Path.Combine(_dir, "config.json");
        Assert.Null(new ConfigStore(path).Save(JsonSerializer.Serialize(cfg, ConfigStore.WriteOpts)));
        var saved = new ConfigStore(path).Get();
        assets.Cleanup(saved);
        var page = saved.Pages[0];
        var loaded = new HtmlAssets(root).Read(saved, null, page.Id, page.Widgets![0].Id, replacement);
        Assert.Equal(webp, loaded?.Bytes);
        Assert.Equal("image/webp", loaded?.ContentType);
        Assert.Single(Directory.GetFiles(root));
    }

    [Fact]
    public void PublishesOnlySavedReferencesOnTheRightWidgetAndCleansUpAfterTheLastReference()
    {
        var assets = new HtmlAssets(_dir);
        Assert.Null(assets.Save("image/png", Png, out var id));
        Assert.Null(assets.Save("image/png", Png, out var again));
        Assert.Equal(id, again);
        var w = new WidgetConfig { Type = "html", Id = "h", W = 3, H = 2 };
        var cfg = new AgentConfig { Pages = [new() { Id = "p", Enabled = true, Widgets = [w] }] };
        Assert.Null(assets.Preview(cfg, id));
        Assert.Null(assets.Read(cfg, null, "p", "h", id));
        w.Set("assets", new Dictionary<string, string> { ["cat.png"] = id });
        var panel = JsonSerializer.Serialize(cfg.ToPublic(), ConfigStore.WriteOpts);
        Assert.Contains(id, panel);
        Assert.DoesNotContain(Convert.ToBase64String(Png), panel);
        Assert.Equal(Png, assets.Read(cfg, null, "p", "h", id)?.Bytes);
        Assert.Null(assets.Read(cfg, null, "other", "h", id));
        Assert.Null(assets.Read(cfg, null, "p", "other", id));
        Assert.Null(assets.Read(cfg, null, "p", "h", "../other"));
        var stack = new WidgetConfig { Type = "stack", Id = "deck" };
        stack.Set("widgets", new[] { new { id = "cat", type = "html", options = w.Options } });
        cfg.Pages[0].Widgets = [stack];
        cfg.Pages[0].Enabled = false;
        Assert.Equal(Png, assets.Preview(cfg, id)?.Bytes);
        assets.Cleanup(cfg);
        Assert.Null(assets.Read(cfg, null, "p", "deck:cat", id));
        cfg.Pages[0].Enabled = true;
        Assert.Equal(Png, assets.Read(cfg, null, "p", "deck:cat", id)?.Bytes);
        cfg.Pages.Clear();
        assets.Cleanup(cfg);
        Assert.Empty(Directory.GetFiles(_dir));
    }
}
