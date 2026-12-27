using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>The Hue bridge of the Lights widget, against answers written after its API v2.</summary>
public sealed class HueTests
{
    private const string Sofa = "639d878e-add1-4dca-89d5-a141ce4bd10b", Shelf = "0b0d2c6e-6f3a-4a57-9d6d-1f2f3a4b5c6d";
    private const string Lights = $$$"""
        {"errors":[],"data":[
          {"id":"{{{Sofa}}}","owner":{"rid":"c6328005-e4dd-4470-8b4d-5408f393d4a6","rtype":"device"},"metadata":{"name":"Sofa","archetype":"sultan_bulb"},"on":{"on":true},
           "dimming":{"brightness":59.68,"min_dim_level":0.2},"color_temperature":{"mirek":366,"mirek_valid":true,"mirek_schema":{"mirek_minimum":153,"mirek_maximum":454}},"type":"light"},
          {"id":"{{{Shelf}}}","metadata":{"name":"Shelf"},"on":{"on":false},"dimming":{"brightness":0.4},"type":"light"},
          {"id":"../../../api","metadata":{"name":"Odd"},"on":{"on":true}}]}
        """;
    private const string NotPressed = """[{"error":{"type":101,"address":"","description":"link button not pressed"}}]""";
    private const string Pressed = """[{"success":{"username":"a-key-of-the-bridge"}}]""";

    private sealed class Fixture
    {
        private static int _writes;
        private readonly string _file = Path.Combine(Directory.CreateTempSubdirectory("phonebox-hue-").FullName, "config.json");
        public readonly ConfigStore Config;
        public HueMonitor Monitor;
        public readonly List<string> Calls = [];
        public readonly List<string> Pins = [];
        public string Certificate = new('a', 64), Grant = Pressed;
        public Func<HttpRequestMessage, HttpResponseMessage?>? Override;
        public bool SlowReads;
        public TimeSpan TurnLimit = TimeSpan.FromSeconds(20);

        public Fixture(bool enabled = true, bool control = true, string light = "", bool page = true, TimeSpan memory = default)
        {
            Write(enabled, control, light, page);
            Config = new ConfigStore(_file, memory);
            Monitor = New();
        }

        public HueMonitor New() => new(Config, NullLogger<HueMonitor>.Instance,
            (pin, _) => { Pins.Add(pin); return new Handler(this); },
            (_, _) => Task.FromResult(new TrueNasTestResult(false, "unpinned", Certificate, null, null))) { PollEvery = TimeSpan.Zero, TurnLimit = TurnLimit };

        public void Write(bool enabled = true, bool control = true, string light = "", bool page = true)
        {
            File.WriteAllText(_file, JsonSerializer.Serialize(new
            {
                lights = new { enabled },
                phones = new[] { new { id = "hall", name = "Hall", pages = new[] { "home" } } },
                pages = new object[] { new { id = "home", title = "Home", widgets = Array.Empty<object>() }, new { id = "desk", title = "Desk", enabled = page, widgets = new[] { new { id = "l1", type = "lights", x = 0, y = 0, w = 4, h = 3, options = new { control, light } } } } },
            }));
            File.SetLastWriteTimeUtc(_file, DateTime.UtcNow.AddSeconds(Interlocked.Increment(ref _writes)));
        }

        /// <summary>Connects the bridge and reads its lights once.</summary>
        public async Task<Fixture> Ready()
        {
            Assert.True((await Monitor.Pair("192.168.1.50", default)).Paired);
            await Monitor.PollOnce(default);
            Calls.Clear();
            return this;
        }

        public IReadOnlyList<LightStatus> Phone(string? device = null) => Monitor.ForPhone(Config.Get(), device);
        public Task<LightsMonitor.Refusal?> Set(string id, bool? on = null, int? brightness = null, int? temperature = null, string? target = null, string widget = "desk/l1") =>
            Monitor.Set(null, widget, "hue:" + id, on, brightness, temperature, target ?? Phone().FirstOrDefault(l => l.Id == "hue:" + id)?.Target, new ValueRateGate(), default);

        private sealed class Handler(Fixture f) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
            {
                var key = r.Headers.TryGetValues("hue-application-key", out var k) ? " key=" + k.Single() : "";
                var body = r.Content is null ? "" : " " + await r.Content.ReadAsStringAsync(ct);
                lock (f.Calls) f.Calls.Add($"{r.Method} {r.RequestUri}{key}{body}");
                if (f.SlowReads && r.Method == HttpMethod.Get) await Task.Delay(TimeSpan.FromSeconds(30), ct);
                return f.Override?.Invoke(r) ?? Json(r.Method == HttpMethod.Post ? f.Grant : r.Method == HttpMethod.Put ? """{"data":[],"errors":[]}""" : Lights);
            }
        }
    }

    private static HttpResponseMessage Json(string text, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    [Fact]
    public void TheBridgesLightsAreReadByNameWithTheirOwnRange()
    {
        Assert.Equal([new HueLight(Shelf, "Shelf", false, 1, null, null, null), new HueLight(Sofa, "Sofa", true, 60, 2750, 2250, 6500)], HueReport.Parse(Lights));
        foreach (var other in new[] { "<html>router</html>", "[]", "{}", """{"data":{}}""" }) Assert.ThrowsAny<JsonException>(() => HueReport.Parse(other));
    }

    [Fact]
    public void ALightThatShowsAColourOrDoesNotKnowItsRangeIsStillRead()
    {
        var light = Assert.Single(HueReport.Parse($$$$"""{"data":[{"id":"{{{{Sofa}}}}","on":{"on":true},"color_temperature":{"mirek":null,"mirek_schema":{"mirek_minimum":0,"mirek_maximum":65535}}}]}"""));
        Assert.Equal(new HueLight(Sofa, "Light", true, null, null, 2000, 6500), light);
    }

    private static string Lamp(string color, string white = "") => $$$$"""{"data":[{"id":"{{{{Sofa}}}}","metadata":{"name":"Sofa"},"on":{"on":true},"color":{"xy":{{{{color}}}}}{{{{white}}}}}]}""";
    private const string White = ""","color_temperature":{"mirek":null,"mirek_schema":{"mirek_minimum":153,"mirek_maximum":500}}""";

    [Fact]
    public void AColourLampSaysWhichPresetItShows()
    {
        HueLight Read(string color, string white = "") => Assert.Single(HueReport.Parse(Lamp(color, white)));
        Assert.Equal((true, "red"), (Read("""{"x":0.64,"y":0.33}""").Colors, Read("""{"x":0.64,"y":0.33}""").Color));
        Assert.Equal("green", Read("""{"x":0.29,"y":0.605}""").Color); // moved a little by the lamp
        Assert.Null(Read("""{"x":0.45,"y":0.41}""").Color); // a colour from somewhere else
        Assert.Null(Read("""{"x":0.64,"y":0.33}""", White.Replace("null", "250")).Color); // white now: the colour is an old one
        Assert.False(Assert.Single(HueReport.Parse(Lights), l => l.Name == "Sofa").Colors);
        foreach (var c in LightColors.All) Assert.Equal(c, LightColors.Near(c.Xy.X, c.Xy.Y));
    }

    [Theory]
    [InlineData("red", "", """{"on":{"on":true},"color":{"xy":{"x":0.6401,"y":0.33}}}""")]
    [InlineData("white", "", """{"on":{"on":true},"color":{"xy":{"x":0.3127,"y":0.329}}}""")]
    [InlineData("white", White, """{"on":{"on":true},"color_temperature":{"mirek":250}}""")] // its own white
    public async Task AColourGoesToTheLampAsAPointOfTheChartAndSwitchesItOn(string color, string white, string body)
    {
        var f = await new Fixture { Override = r => r.Method == HttpMethod.Get ? Json(Lamp("""{"x":0.2,"y":0.2}""", white)) : null }.Ready();
        var light = Assert.Single(f.Phone());
        Assert.True(light.Colors);
        Assert.Null(await f.Monitor.Set(null, "desk/l1", light.Id, null, null, null, light.Target, new ValueRateGate(), default, null, color));
        Assert.Contains(f.Calls, c => c.StartsWith("PUT ", StringComparison.Ordinal) && c.EndsWith(" " + body, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AColourForALampWithoutColoursIsRefused()
    {
        var f = await new Fixture().Ready();
        var sofa = f.Phone().Single(l => l.Name == "Sofa");
        Assert.Equal(LightsMonitor.BadValue, await f.Monitor.Set(null, "desk/l1", sofa.Id, null, null, null, sofa.Target, new ValueRateGate(), default, null, "red"));
        Assert.Empty(f.Calls);
    }

    [Fact]
    public async Task ConnectingNeedsThePressOfTheButtonAndKeepsTheKeyWithTheCertificate()
    {
        var f = new Fixture { Grant = NotPressed };
        Assert.Equal(new HuePairing(false, null, "button"), await f.Monitor.Pair("192.168.1.50", default));
        Assert.False(File.Exists(f.Monitor.GrantPath));
        f.Grant = Pressed;
        f.Calls.Clear();
        Assert.Equal(new HuePairing(true, "192.168.1.50", null), await f.Monitor.Pair(" 192.168.1.50 ", default));
        Assert.Equal(["""POST https://192.168.1.50/api {"devicetype":"phonebox#computer"}""", "GET https://192.168.1.50/clip/v2/resource/light key=a-key-of-the-bridge"], f.Calls);
        Assert.All(f.Pins, pin => Assert.Equal(f.Certificate, pin));
        // after a restart too: the pin comes from the file, not from the bridge
        f.Pins.Clear();
        f.Monitor = f.New();
        f.Certificate = new('b', 64);
        await f.Monitor.PollOnce(default);
        Assert.Equal([new string('a', 64)], f.Pins);
        Assert.Equal(2, f.Phone().Count);
        if (!OperatingSystem.IsWindows()) Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(f.Monitor.GrantPath));
    }

    [Theory]
    [InlineData("8.8.8.8", "notLocal")]
    [InlineData("", "hue")]
    [InlineData("not a host/", "hue")]
    public async Task AnAddressThatIsNotLocalIsNeverAsked(string host, string kind)
    {
        var f = new Fixture();
        Assert.Equal(new HuePairing(false, null, kind), await f.Monitor.Pair(host, default));
        Assert.Empty(f.Calls);
    }

    [Fact]
    public async Task ABridgeThatFailsToConnectLeavesTheOneThereWas()
    {
        var f = await new Fixture().Ready();
        f.Override = r => r.Method == HttpMethod.Get ? Json("{}", HttpStatusCode.NotFound) : null; // a bridge without the API v2
        Assert.Equal(new HuePairing(true, "192.168.1.50", "hueOther"), await f.Monitor.Pair("192.168.1.51", default));
        f.Override = null;
        await f.Monitor.PollOnce(default);
        Assert.StartsWith("GET https://192.168.1.50/", f.Calls[^1]);
    }

    [Fact]
    public async Task AChangeThatWaitedIsNotSentForOneWhoMayNoLongerAsk()
    {
        var f = await new Fixture().Ready();
        using var sending = new ManualResetEventSlim(); using var go = new ManualResetEventSlim();
        f.Override = r => { if (r.Method == HttpMethod.Put) { sending.Set(); go.Wait(TimeSpan.FromSeconds(20)); } return null; };
        var (sofa, shelf) = (f.Phone().Single(l => l.Id == "hue:" + Sofa).Target, f.Phone().Single(l => l.Id == "hue:" + Shelf).Target);
        var first = Task.Run(() => f.Set(Sofa, on: false, target: sofa));
        Assert.True(sending.Wait(TimeSpan.FromSeconds(20)));
        var allowed = true;
        // waits behind the first, for another light
        var second = f.Monitor.Set(null, "desk/l1", "hue:" + Shelf, false, null, null, shelf, new ValueRateGate(), default, () => Volatile.Read(ref allowed));
        Assert.False(second.IsCompleted);
        Volatile.Write(ref allowed, false);
        go.Set();
        Assert.Null(await first);
        Assert.Equal(LightsMonitor.NotAllowed, await second);
        Assert.Single(f.Calls, c => c.StartsWith("PUT"));
    }

    [Fact]
    public async Task WhoMayStillAskIsLookedUpInTheSettingsAsTheyAreNow()
    {
        var f = await new Fixture(memory: TimeSpan.FromHours(1)).Ready();
        var target = f.Phone().Single(l => l.Id == "hue:" + Sofa).Target;
        var before = f.Config.Get();
        f.Write(); // edited by hand meanwhile: the store's short memory still has the old one
        Assert.Same(before, f.Config.Get());
        AgentConfig? asked = null;
        await f.Monitor.Set(null, "desk/l1", "hue:" + Sofa, false, null, null, target, new ValueRateGate(), default, () => { asked = f.Config.Get(); return false; });
        Assert.NotNull(asked);
        Assert.NotSame(before, asked);
        Assert.DoesNotContain(f.Calls, c => c.StartsWith("PUT"));
    }

    [Fact]
    public async Task AChangeDoesNotWaitLongForABusyBridgeAndIsNotSentLater()
    {
        var f = new Fixture { TurnLimit = TimeSpan.FromMilliseconds(50) };
        f.Monitor = f.New();
        await f.Ready();
        using var sending = new ManualResetEventSlim(); using var go = new ManualResetEventSlim();
        f.Override = r => { if (r.Method == HttpMethod.Put) { sending.Set(); go.Wait(TimeSpan.FromSeconds(20)); } return null; };
        var (sofa, shelf) = (f.Phone().Single(l => l.Id == "hue:" + Sofa).Target, f.Phone().Single(l => l.Id == "hue:" + Shelf).Target);
        var first = Task.Run(() => f.Set(Sofa, on: false, target: sofa));
        Assert.True(sending.Wait(TimeSpan.FromSeconds(20)));
        Assert.Equal(LightsMonitor.NotTaken, await f.Set(Shelf, on: false, target: shelf));
        go.Set();
        Assert.Null(await first);
        Assert.Single(f.Calls, c => c.StartsWith("PUT"));
    }

    [Theory]
    [InlineData("""{"pages":[]}""")]
    [InlineData("""{"Host":"example","pages":[]}""")]
    [InlineData("")]
    public async Task AnotherAgentsSettingsWithTheNameOfTheKeyFileAreLeftAlone(string settings)
    {
        var f = new Fixture();
        File.WriteAllText(f.Monitor.GrantPath, settings);
        Assert.False((await f.Monitor.Pair("192.168.1.50", default)).Paired);
        Assert.Empty(f.Calls); // no key is asked for that could not be kept
        await f.Monitor.Disconnect(default);
        Assert.Equal(settings, File.ReadAllText(f.Monitor.GrantPath));
        File.Delete(f.Monitor.GrantPath);
        Assert.True((await f.Monitor.Pair("192.168.1.50", default)).Paired);
        Assert.True((await f.Monitor.Pair("192.168.1.50", default)).Paired); // and a whole one is replaced
        Assert.True(f.New().Paired);
        await f.Monitor.Disconnect(default);
        Assert.False(File.Exists(f.Monitor.GrantPath));
    }

    [Fact]
    public async Task ForgettingABridgeWhoseKeyFileCannotBeReadIsNoSuccess()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess) return; // no file modes there
        var f = await new Fixture().Ready();
        File.SetUnixFileMode(f.Monitor.GrantPath, UnixFileMode.None);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => f.Monitor.Disconnect(default));
        Assert.True(f.Monitor.Paired); // still there, and Settings goes on offering to forget it
        File.SetUnixFileMode(f.Monitor.GrantPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        await f.Monitor.Disconnect(default);
        Assert.False(f.New().Paired);
    }

    [Fact]
    public async Task AKeyFileThatCannotBeReadAtTheStartIsReadLater()
    {
        if (OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess) return; // no file modes there
        var f = await new Fixture().Ready();
        File.SetUnixFileMode(f.Monitor.GrantPath, UnixFileMode.None);
        var restarted = f.New();
        Assert.False(restarted.Paired);
        File.SetUnixFileMode(f.Monitor.GrantPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.True(restarted.Paired);
    }

    [Fact]
    public void ARangeWithoutAStepInItIsNoRangeAndNoError()
    {
        static string Lamp(int cool, int warm) => $$$$$"""{"data":[{"id":"{{{{{Sofa}}}}}","metadata":{"name":"Sofa"},"on":{"on":true},"color_temperature":{"mirek":{{{{{cool}}}}},"mirek_schema":{"mirek_minimum":{{{{{cool}}}}},"mirek_maximum":{{{{{warm}}}}}}}}]}""";
        var narrow = HueReport.Parse(Lamp(328, 329)).Single();
        Assert.Equal((true, null, null, null), (narrow.On, narrow.Temperature, narrow.MinTemperature, narrow.MaxTemperature));
        for (var cool = 153; cool < 500; cool++)
        {
            var l = HueReport.Parse(Lamp(cool, cool + 1)).Single();
            Assert.True(l.MinTemperature is null && l.Temperature is null || l.MinTemperature <= l.Temperature && l.Temperature <= l.MaxTemperature);
        }
    }

    [Fact]
    public async Task OnlyTheKeyFileIsLeftAfterConnecting()
    {
        var f = new Fixture();
        File.WriteAllText(f.Monitor.GrantPath + ".tmp", ""); // someone else's
        await f.Ready();
        Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(f.Monitor.GrantPath)!, "*.hue-bridge.json*").Length);
        await f.Monitor.Disconnect(default);
        Assert.Equal([f.Monitor.GrantPath + ".tmp"], Directory.GetFiles(Path.GetDirectoryName(f.Monitor.GrantPath)!, "*.hue-bridge.json*"));
    }

    [Fact]
    public async Task AChangeTheBridgeTookIsASuccessAlsoWhenReadingTheLightsAgainIsSlow()
    {
        var f = await new Fixture().Ready();
        f.SlowReads = true;
        Assert.Null(await f.Set(Sofa, on: false));
        Assert.Equal(LightsMonitor.Connected, f.Phone()[0].State); // slow is no error
        Assert.False(f.Phone().Single(l => l.Id == "hue:" + Sofa).On); // a tap to undo it must not send the same again
        f.SlowReads = false;
        await f.Monitor.PollOnce(default);
        Assert.StartsWith("GET", f.Calls[^1]);
    }

    [Fact]
    public void TwoSettingsFilesInOneFolderDoNotShareABridge()
    {
        var dir = Directory.CreateTempSubdirectory("phonebox-hue-").FullName;
        string At(string file) => new HueMonitor(new ConfigStore(Path.Combine(dir, file)), NullLogger<HueMonitor>.Instance).GrantPath;
        string[] files = ["config.json", "CONFIG.json", "second.json", "hue-bridge.json"];
        Assert.Equal(files.Select(f => Path.Combine(dir, f + ".hue-bridge.json")), files.Select(At)); // and none is another's settings
    }

    [Fact]
    public async Task ForgettingTheBridgeDeletesTheKey()
    {
        var f = await new Fixture().Ready();
        await f.Monitor.Disconnect(default);
        Assert.False(File.Exists(f.Monitor.GrantPath));
        Assert.Equal(new HuePairing(false, null, null), f.Monitor.Pairing());
        await f.Monitor.PollOnce(default);
        Assert.Empty(f.Calls);
        Assert.Empty(f.Phone());
        Assert.Equal(LightsMonitor.NotAllowed, await f.Set(Sofa, on: false, target: "x"));
    }

    [Fact]
    public async Task TheBridgeIsAskedOnlyWhileAWidgetIsOnAnEnabledPage()
    {
        var f = await new Fixture().Ready();
        foreach (var (enabled, page) in new[] { (false, true), (true, false) })
        {
            f.Write(enabled: enabled, page: page);
            await f.Monitor.PollOnce(default);
            Assert.Empty(f.Calls);
        }
        f.Write();
        Assert.Equal(LightsMonitor.Connecting, Assert.Single(f.Phone()).State); // nothing old
        await f.Monitor.PollOnce(default);
        Assert.Single(f.Calls);
    }

    [Fact]
    public async Task APhoneGetsOnlyTheLightsItsOwnWidgetsShowAndNeverTheAddressOrTheKey()
    {
        var f = await new Fixture(light: "sofa").Ready();
        var sofa = Assert.Single(f.Phone());
        Assert.Equal(("hue:" + Sofa, "Sofa", true, 60, 2750, 2250, 6500), (sofa.Id, sofa.Name, sofa.On, sofa.Brightness, sofa.Temperature, sofa.MinTemperature, sofa.MaxTemperature));
        Assert.Empty(f.Phone("hall"));
        var sent = JsonSerializer.Serialize(f.Phone()) + JsonSerializer.Serialize(f.Monitor.Pairing());
        Assert.DoesNotContain("192.168.1.50", JsonSerializer.Serialize(f.Phone()));
        Assert.DoesNotContain("a-key-of-the-bridge", sent);
        Assert.DoesNotContain(f.Certificate, sent);
    }

    [Fact]
    public async Task AChangeIsOnePutToThatLightAndTheLightsAreReadAgain()
    {
        var f = await new Fixture().Ready();
        Assert.Null(await f.Set(Sofa, on: false));
        Assert.Null(await f.Set(Sofa, brightness: 25));
        Assert.Null(await f.Set(Sofa, temperature: 2250));
        var at = $"PUT https://192.168.1.50/clip/v2/resource/light/{Sofa} key=a-key-of-the-bridge ";
        Assert.Equal([at + """{"on":{"on":false}}""", at + """{"dimming":{"brightness":25}}""", at + """{"color_temperature":{"mirek":444}}"""], f.Calls.Where(c => c.StartsWith("PUT")));
        Assert.Equal(3, f.Calls.Count(c => c.StartsWith("GET")));
    }

    [Fact]
    public async Task AChangeNeedsTheAskingWidgetsOptionItsLightAValueInRangeAndTheLightItShowed()
    {
        var f = await new Fixture().Ready();
        Assert.Equal(LightsMonitor.BadValue, await f.Set(Sofa, temperature: 7000));
        Assert.Equal(LightsMonitor.BadValue, await f.Set(Shelf, temperature: 3000)); // it has none
        Assert.Equal(LightsMonitor.BadValue, await f.Set(Shelf, temperature: 0));
        Assert.Equal(LightsMonitor.BadValue, await f.Set(Sofa, on: true, brightness: 5));
        Assert.Equal(LightsMonitor.Changed, await f.Set(Sofa, on: true, target: "another"));
        Assert.Equal(LightsMonitor.NotAllowed, await f.Set(Sofa, on: true, widget: "desk/other"));
        Assert.Equal(LightsMonitor.NotAllowed, await f.Set("../../../api", on: true));
        f.Write(light: "Shelf");
        Assert.Equal(LightsMonitor.NotAllowed, await f.Set(Sofa, on: true, target: "x"));
        f.Write(control: false);
        Assert.Equal(LightsMonitor.NotAllowed, await f.Set(Sofa, on: true));
        Assert.Empty(f.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, "hueAgain")]
    [InlineData(HttpStatusCode.Unauthorized, "hueAgain")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "hue")]
    [InlineData(HttpStatusCode.NotFound, "hueOther")]
    public async Task AFailureIsOneRowWithItsKindAndTheBridgeIsLeftAloneForAWhile(HttpStatusCode status, string kind)
    {
        var f = await new Fixture(light: "Sofa").Ready();
        f.Override = _ => Json("{}", status);
        await f.Monitor.PollOnce(default);
        await f.Monitor.PollOnce(default);
        Assert.Single(f.Calls);
        var row = Assert.Single(f.Phone());
        Assert.Equal(("hue:", LightsMonitor.Error, kind, null), (row.Id, row.State, row.ErrorKind, row.On));
    }

    [Fact]
    public async Task ARefusedChangeSaysSo()
    {
        var f = await new Fixture().Ready();
        f.Override = r => r.Method == HttpMethod.Put ? Json("""{"errors":[{"description":"no"}],"data":[]}""", HttpStatusCode.BadRequest) : null;
        Assert.Equal(LightsMonitor.NotTaken, await f.Set(Sofa, on: false));
    }

    [Fact]
    public async Task AChangeTheBridgeOnlyMayHaveTakenIsNotCalledASuccessAndTheLightsAreReadAgain()
    {
        var f = await new Fixture().Ready();
        f.Override = r => r.Method == HttpMethod.Put ? Json("""{"data":[{"rid":"x","rtype":"light"}],"errors":[{"description":"device is off, command may not have effect"}]}""", HttpStatusCode.MultiStatus) : null;
        Assert.Equal(LightsMonitor.NotTaken, await f.Set(Shelf, brightness: 40));
        Assert.StartsWith("GET", f.Calls[^1]);
        Assert.Equal(LightsMonitor.Connected, f.Phone()[0].State);
    }
}
