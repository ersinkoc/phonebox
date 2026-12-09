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

    [Fact(DisplayName = "the frame carries the orientation, so turning the screen in Settings reaches it as soon as it is saved")]
    public void FrameCarriesRotation()
    {
        var f = JsonSerializer.SerializeToElement(DisplayFeed.Build("H", [], [], [], null, [], 270), new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(270, f.GetProperty("rot").GetInt32());
        Assert.Equal(0, JsonSerializer.SerializeToElement(DisplayFeed.Build("H", [], [], [], null, []), new JsonSerializerOptions(JsonSerializerDefaults.Web)).GetProperty("rot").GetInt32());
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
