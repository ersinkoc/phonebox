using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

public sealed class LyricsStudioConfigTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-lystudio-" + Guid.NewGuid().ToString("N"));
    private readonly ConfigStore _cfg;

    public LyricsStudioConfigTests()
    {
        Directory.CreateDirectory(_dir);
        _cfg = new ConfigStore(Path.Combine(_dir, "config.json"));
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [Fact]
    public void DefaultsAndNewStudioFieldsRoundTripThroughConfigStore()
    {
        var initial = _cfg.Get().LyricsStudio;
        Assert.Equal("classic", initial.TextStyle);
        Assert.Equal("wallpaper", initial.Bg);
        Assert.Equal("sans", initial.Font);
        Assert.Equal("solid", initial.TextFx);
        Assert.Equal("none", initial.Fx);
        Assert.Equal("normal", initial.LineGap);
        Assert.False(initial.ShowProgress);

        var err = _cfg.SetLyricsStudio(ls =>
        {
            ls.TextStyle = "karaoke";
            ls.Bg = "mesh";
            ls.BgColor1 = "#1a093b";
            ls.BgColor2 = "#e11d98";
            ls.BgBlur = 40;
            ls.Align = "right";
            ls.ShowProgress = true;
            ls.LineGap = "airy";
            ls.Font = "condensed";
            ls.Case = "upper";
            ls.TextFx = "shadow3d";
            ls.Accent = "#ff4fd8";
            ls.Glow = 85;
            ls.Fx = "rain";
            ls.WaveStyle = "equalizer";
        });
        Assert.Null(err);

        var reloaded = new ConfigStore(Path.Combine(_dir, "config.json")).Get().LyricsStudio;
        Assert.Equal("karaoke", reloaded.TextStyle);
        Assert.Equal("mesh", reloaded.Bg);
        Assert.Equal("#1a093b", reloaded.BgColor1);
        Assert.Equal("#e11d98", reloaded.BgColor2);
        Assert.Equal(40, reloaded.BgBlur);
        Assert.Equal("right", reloaded.Align);
        Assert.True(reloaded.ShowProgress);
        Assert.Equal("airy", reloaded.LineGap);
        Assert.Equal("condensed", reloaded.Font);
        Assert.Equal("upper", reloaded.Case);
        Assert.Equal("shadow3d", reloaded.TextFx);
        Assert.Equal("#ff4fd8", reloaded.Accent);
        Assert.Equal(85, reloaded.Glow);
        Assert.Equal("rain", reloaded.Fx);
        Assert.Equal("equalizer", reloaded.WaveStyle);
    }

    [Fact]
    public void LyricsStudioPatchDeserializesAllCamelCaseFields()
    {
        const string json = """
        {
          "textStyle": "typewriter",
          "bg": "spotlight",
          "bgColor1": "#0a2540",
          "bgColor2": "#06b6d4",
          "bgBlur": 25,
          "align": "left",
          "showHeader": false,
          "showSideArt": true,
          "showProgress": true,
          "lineGap": "compact",
          "font": "rounded",
          "case": "lower",
          "textFx": "pill",
          "accent": "#7df9ff",
          "glow": 70,
          "fx": "grid",
          "waveStyle": "orbit",
          "waveColor": "#a5ead7",
          "waveSpeed": "fast",
          "waveSize": 120
        }
        """;
        var patch = JsonSerializer.Deserialize<LyricsStudioPatch>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Assert.NotNull(patch);
        Assert.Equal("typewriter", patch!.TextStyle);
        Assert.Equal("spotlight", patch.Bg);
        Assert.Equal("#0a2540", patch.BgColor1);
        Assert.Equal("#06b6d4", patch.BgColor2);
        Assert.Equal(25, patch.BgBlur);
        Assert.Equal("left", patch.Align);
        Assert.False(patch.ShowHeader);
        Assert.True(patch.ShowSideArt);
        Assert.True(patch.ShowProgress);
        Assert.Equal("compact", patch.LineGap);
        Assert.Equal("rounded", patch.Font);
        Assert.Equal("lower", patch.Case);
        Assert.Equal("pill", patch.TextFx);
        Assert.Equal("#7df9ff", patch.Accent);
        Assert.Equal(70, patch.Glow);
        Assert.Equal("grid", patch.Fx);
        Assert.Equal("orbit", patch.WaveStyle);
    }
}
