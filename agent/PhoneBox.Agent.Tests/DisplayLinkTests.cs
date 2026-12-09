using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

/// <summary>The desk display's USB link: what counts as the display, which ports are opened, and the line it is sent.</summary>
public class DisplayLinkTests
{
    [Fact(DisplayName = "a port is opened for probing only if it is a USB serial device node or a COM port")]
    public void OnlyDeviceNodesAreValidPorts()
    {
        foreach (var ok in new[] { "/dev/cu.usbmodem12201", "/dev/ttyACM0", "/dev/ttyUSB1", "COM5", "COM12" })
            Assert.True(DeskDisplayConfig.ValidPort(ok), ok);
        foreach (var bad in new[] { "", " ", "/etc/passwd", "/dev/../etc/passwd", "/dev/sda", "/dev/cu.", "../../x", "COM", "COM1234", "file.txt", "/dev/ttyACM0; rm -rf /" })
            Assert.False(DeskDisplayConfig.ValidPort(bad), bad);
        Assert.False(DeskDisplayConfig.ValidPort(null));
    }

    [Fact(DisplayName = "the display is off by default, and a bad port in the settings reads as 'find it'")]
    public void OffByDefaultAndBadPortIsDropped()
    {
        Assert.False(new DeskDisplayConfig().Enabled);
        Assert.Null(new DeskDisplayConfig().Port);
        Assert.Null(Load("""{"deskDisplay":{"enabled":true,"port":"/etc/passwd"}}""").DeskDisplay.Port);
        Assert.Equal("/dev/cu.usbmodem1", Load("""{"deskDisplay":{"enabled":true,"port":" /dev/cu.usbmodem1 "}}""").DeskDisplay.Port);
        Assert.True(Load("""{"deskDisplay":{"enabled":true}}""").DeskDisplay.Enabled);
        Assert.False(Load("""{"deskDisplay":null}""").DeskDisplay.Enabled); // a hand-edited null must not break the settings
        Assert.False(Load("{}").DeskDisplay.Enabled);
    }

    [Fact(DisplayName = "orientation is one of four names, read as degrees, and anything else is portrait")]
    public void OrientationIsOneOfFour()
    {
        Assert.Equal("portrait", new DeskDisplayConfig().Orientation);
        foreach (var (name, deg) in new[] { ("portrait", 0), ("landscape", 90), ("portrait-flipped", 180), ("landscape-flipped", 270) })
        {
            Assert.Equal(deg, DeskDisplayConfig.Degrees(name));
            Assert.Equal(name, Load("{\"deskDisplay\":{\"orientation\":\"" + name + "\"}}").DeskDisplay.Orientation);
        }
        Assert.Equal("landscape", Load("""{"deskDisplay":{"orientation":" Landscape "}}""").DeskDisplay.Orientation);
        Assert.Equal("portrait", Load("""{"deskDisplay":{"orientation":"sideways"}}""").DeskDisplay.Orientation);
        Assert.Equal("portrait", Load("""{"deskDisplay":{"orientation":null}}""").DeskDisplay.Orientation);
        Assert.Equal(0, DeskDisplayConfig.Degrees(null));
        Assert.Equal(0, DeskDisplayConfig.Degrees("sideways"));
    }

    private static JsonElement Frame(DeskDisplayConfig? cfg, IReadOnlyList<QuotaProvider>? quotas = null) =>
        JsonSerializer.SerializeToElement(DisplayFeed.Build("H", [], [], quotas ?? [], null, [], cfg), new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact(DisplayName = "the frame carries the orientation, so turning the screen in Settings reaches it as soon as it is saved")]
    public void FrameCarriesRotation()
    {
        Assert.Equal(270, Frame(new DeskDisplayConfig { Orientation = "landscape-flipped" }).GetProperty("rot").GetInt32());
        Assert.Equal(0, Frame(null).GetProperty("rot").GetInt32());
    }

    [Fact(DisplayName = "the rotation always lists every screen once, in the order given, with unknown ones dropped and times kept in range")]
    public void ScreensAreNormalized()
    {
        var d = Load("""{"deskDisplay":{"screens":[{"id":"network","on":true,"sec":1},{"id":"QUOTA","on":false,"sec":600},{"id":"network","sec":9},{"id":"nonsense"},{"id":"agents","on":true,"sec":12},null]}}""").DeskDisplay;
        Assert.Equal(["network", "quota", "agents", "cpu-gpu", "memory-disk"], d.Screens.Select(x => x.Id));
        Assert.Equal([3, 60, 12, 6, 6], d.Screens.Select(x => x.Sec));
        Assert.Equal([true, false, true, true, true], d.Screens.Select(x => x.On));
        // untouched settings give the five screens, all on, six seconds each
        var fresh = Load("{}").DeskDisplay;
        Assert.Equal(DeskDisplayConfig.ScreenIds, fresh.Screens.Select(x => x.Id));
        Assert.All(fresh.Screens, x => { Assert.True(x.On); Assert.Equal(6, x.Sec); });
        Assert.Equal(5, Load("""{"deskDisplay":{"screens":null}}""").DeskDisplay.Screens.Count);
    }

    [Fact(DisplayName = "brightness stays between 5 and 100, and the on/off options default to on")]
    public void BrightnessIsClamped()
    {
        var d = Load("""{"deskDisplay":{"brightness":500,"idleBrightness":-3}}""").DeskDisplay;
        Assert.Equal(100, d.Brightness);
        Assert.Equal(5, d.IdleBrightness);
        var fresh = Load("{}").DeskDisplay;
        Assert.Equal((70, 30), (fresh.Brightness, fresh.IdleBrightness));
        Assert.True(fresh.Smart);
        Assert.True(fresh.Toasts);
    }

    [Fact(DisplayName = "the frame lists the screens that are on, in order, with how long each stays, and the other options")]
    public void FrameCarriesTheRotation()
    {
        var cfg = new DeskDisplayConfig { Smart = false, Toasts = false, Brightness = 80, IdleBrightness = 10 };
        cfg.Screens = [new() { Id = "network", Sec = 9 }, new() { Id = "agents", On = false }, new() { Id = "quota", Sec = 4 }];
        var f = Frame(cfg);
        Assert.Equal(["network:9", "quota:4", "cpu-gpu:6", "memory-disk:6"], f.GetProperty("scr").EnumerateArray().Select(x => x[0].GetString() + ":" + x[1].GetInt32()));
        Assert.Equal(0, f.GetProperty("smart").GetInt32());
        Assert.Equal(0, f.GetProperty("toast").GetInt32());
        Assert.Equal([80, 10], f.GetProperty("br").EnumerateArray().Select(x => x.GetInt32()));
    }

    [Fact(DisplayName = "a provider left off in Settings is not on the quota screen")]
    public void HiddenQuotaIsLeftOut()
    {
        QuotaProvider P(string n) => new("id", n, "", [new QuotaLimit("5h", 40, null, null, "ok")], null, null, null);
        var f = Frame(new DeskDisplayConfig { HiddenQuota = ["Codex"] }, [P("Claude"), P("Codex"), P("Grok")]);
        Assert.Equal(["Claude", "Grok"], f.GetProperty("quota").EnumerateArray().Select(x => x.GetProperty("p").GetString()).Order());
    }

    [Fact(DisplayName = "the phone is not told about the desk display")]
    public void PhoneConfigHasNoDeskDisplay()
    {
        var json = JsonSerializer.Serialize(Load("""{"deskDisplay":{"enabled":true,"port":"/dev/cu.usbmodem1"}}""").ToPublic(), ConfigStore.WriteOpts);
        Assert.DoesNotContain("deskDisplay", json);
        Assert.DoesNotContain("usbmodem", json);
    }

    private static AgentConfig Load(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-cfg-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        try { return new ConfigStore(path).Get(); }
        finally { File.Delete(path); }
    }

    [Fact(DisplayName = "only the display's own hello is taken for the display")]
    public void HelloIsRecognised()
    {
        Assert.True(DisplayLink.IsHello("""{"t":"hello","app":"phonebox-display","fw":"0.1.0"}"""));
        Assert.True(DisplayLink.IsHello("  {\"t\":\"hello\",\"app\":\"phonebox-display\"}\r\n"));
        // a modem, a GPS or another ESP32 project's JSON is not the display
        Assert.False(DisplayLink.IsHello("""{"t":"hello","fw":"0.4.0"}"""));
        Assert.False(DisplayLink.IsHello("""{"t":"status","app":"phonebox-display"}"""));
        Assert.False(DisplayLink.IsHello("""{"t":"hello","app":"other"}"""));
        Assert.False(DisplayLink.IsHello("AT+CSQ"));
        Assert.False(DisplayLink.IsHello(""));
        Assert.False(DisplayLink.IsHello("{\"t\":\"hello\",\"app\":\"phonebox-display\"" + new string(' ', 300) + "}"));
        Assert.False(DisplayLink.IsHello("""{"t":"hello","app":["phonebox-display"]}"""));
    }

    [Fact(DisplayName = "a frame is one line of JSON with the time first")]
    public void FrameIsOneLine()
    {
        var line = DisplayLink.FrameLine(1234, """{"v":1,"host":"PC","need":[]}""");
        Assert.EndsWith("\n", line);
        Assert.Single(line.TrimEnd('\n').Split('\n'));
        using var d = JsonDocument.Parse(line);
        Assert.Equal(1234, d.RootElement.GetProperty("now").GetInt64());
        Assert.Equal(1, d.RootElement.GetProperty("v").GetInt32());
        Assert.Equal("PC", d.RootElement.GetProperty("host").GetString());
    }

    [Fact(DisplayName = "a detail with a line break still goes out as one line")]
    public void LineBreaksInTextStayInsideTheString()
    {
        var f = JsonSerializer.Serialize(DisplayFeed.Build("H", [new Approval("i", "Claude", "s", "p", "/c", "Bash", "a\nb\r\nc", null, 0, 99_000)], [], [], null, []),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain('\n', f);
        Assert.DoesNotContain('\r', f);
    }

    [Fact(DisplayName = "candidate ports come from the platform's own device names and nowhere else")]
    public void CandidatesAreListedNotGuessed()
    {
        var seen = new List<string>();
        var found = DisplayLink.Candidates((dir, pattern) => { seen.Add(dir + "/" + pattern); return [dir + "/x"]; }).ToArray();
        if (!OperatingSystem.IsWindows())
        {
            Assert.Single(seen);
            Assert.Equal(OperatingSystem.IsMacOS() ? "/dev/cu.usbmodem*" : "/dev/ttyACM*", seen[0]);
            Assert.Equal(["/dev/x"], found);
        }
    }
}
