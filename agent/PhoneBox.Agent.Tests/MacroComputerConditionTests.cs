using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>A macro's if: on what the computer is doing: read as the rules read it, and only while something can ask.</summary>
[Collection("Macro recorders")]
public sealed class MacroComputerConditionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-macro-computer-").FullName;
    private readonly List<string> _events = [];
    private readonly List<(bool Mic, bool Camera)> _reads = [];
    private readonly PrivacyMonitor _privacy = new(NullLogger<PrivacyMonitor>.Instance) { ReadsBoth = false };
    private readonly ComputerState _computer;
    private List<string> _mic = [], _camera = [];

    public MacroComputerConditionTests()
    {
        _privacy.Probe = (mic, camera) => { lock (_reads) _reads.Add((mic, camera)); return (_mic, _camera); };
        _computer = new(_privacy, new ObsMonitor(Store(), NullLogger<ObsMonitor>.Instance));
        Shortcuts.TestKeys = k => _events.Add(k);
        Shortcuts.Computer = _computer;
    }

    public void Dispose()
    {
        Shortcuts.TestKeys = null; Shortcuts.Computer = null;
        _computer.Dispose(); _privacy.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    private ConfigStore Store() => new(Path.Combine(_dir, "config.json"));

    private bool Holds(string condition)
    {
        _events.Clear();
        Assert.Null(Shortcuts.Execute(new Shortcut { Id = "m", Label = "m", Cmd = "builtin:macro", Steps = ["if:" + condition, "keys:y", "else", "keys:n", "endif"] }, NullLogger.Instance));
        return _events.Single() == "y";
    }

    [Fact]
    public void TheAppInFrontIsFoundByAPartOfItsName()
    {
        _computer.FrontProbe = () => "Code - Insiders";
        Assert.True(Holds("app-in-front:code"));
        Assert.True(Holds("app-in-front:obs64|insiders"));
        Assert.False(Holds("app-in-front:obs64"));
        Assert.False(Holds("!app-in-front:code"));
        _computer.FrontProbe = () => null; // can't be told
        Assert.False(Holds("app-in-front:code"));
    }

    [Fact]
    public async Task AMacroThatWaitsForTheAppInFrontDoesNotHoldUpTheRules()
    {
        using var waiting = new ManualResetEventSlim(); using var report = new ManualResetEventSlim();
        _computer.FrontReader = limit =>
        {
            if (limit is null) return null; // not known yet
            waiting.Set();
            report.Wait(TimeSpan.FromSeconds(20));
            return "obs64";
        };
        var macro = Task.Run(() => _computer.FrontApp(once: true));
        Assert.True(waiting.Wait(TimeSpan.FromSeconds(20)));
        var rule = Task.Run(() => _computer.FrontApp());
        Assert.Same(rule, await Task.WhenAny(rule, Task.Delay(TimeSpan.FromSeconds(10))));
        Assert.Null(await rule);
        report.Set();
        Assert.Equal("obs64", await macro);
        Assert.Equal("obs64", _computer.FrontApp()); // and the rules have it from the macro
    }

    [Fact]
    public void AMacroReadsTheAppInFrontAgainAndNotWhatARuleJustSaw()
    {
        string? front = "code";
        var probes = 0;
        _computer.FrontReader = limit => { if (limit is null) probes++; return front; };
        Assert.Equal("code", _computer.FrontApp());
        front = "chat";
        Assert.Equal("code", _computer.FrontApp()); // the rules share one reading for a moment
        Assert.Equal(1, probes);
        Assert.False(Holds("app-in-front:code")); // but a macro would type into the chat
        Assert.True(Holds("app-in-front:chat"));
        front = null;
        Assert.False(Holds("app-in-front:chat")); // can't be told any more
    }

    [Fact]
    public void TheMicrophoneAndTheCameraAreReadOnTheirOwn()
    {
        _mic = ["Teams"];
        Assert.True(Holds("mic"));
        Assert.True(Holds("mic:zoom|teams"));
        Assert.False(Holds("mic:zoom"));
        Assert.False(Holds("camera"));
        Assert.Equal([(true, false), (true, false), (true, false), (false, true)], _reads); // nothing had them read: once per press
    }

    [Fact]
    public void AReadingThatTakesTooLongDoesNotHoldTheMacro()
    {
        using var never = new ManualResetEventSlim();
        _privacy.Probe = (_, _) => { never.Wait(TimeSpan.FromSeconds(20)); return (["Teams"], []); };
        var began = DateTime.UtcNow;
        Assert.False(Holds("mic"));
        Assert.True(DateTime.UtcNow - began < TimeSpan.FromSeconds(10));
        never.Set();
    }

    [Fact]
    public void AReadingThatFailsDoesNotHold()
    {
        _privacy.Probe = (_, _) => throw new IOException("no sound system");
        Assert.False(Holds("mic"));
    }

    [Fact]
    public async Task WhatTheMonitorHasReadIsNotReadAgainAndTheOtherPartIsNotTakenAsOff()
    {
        var store = Store();
        Assert.Null(store.Save("""{"pages":[{"id":"p","widgets":[{"id":"o","type":"onair","options":{"source":"mic"}}]}]}"""));
        using var privacy = new PrivacyMonitor(NullLogger<PrivacyMonitor>.Instance, store) { ReadsBoth = false };
        var reads = new List<(bool, bool)>();
        privacy.Probe = (mic, camera) => { lock (reads) reads.Add((mic, camera)); return (["Teams"], camera ? ["Teams"] : []); };
        await privacy.StartAsync(default);
        for (var i = 0; i < 200 && privacy.Apps(camera: false, null) is null; i++) await Task.Delay(10);
        Assert.Equal(["Teams"], privacy.Apps(camera: false, TimeSpan.FromSeconds(5)));
        Assert.Null(privacy.Apps(camera: true, null));
        lock (reads) Assert.DoesNotContain((false, true), reads);
        Assert.Equal(["Teams"], privacy.Apps(camera: true, TimeSpan.FromSeconds(5)));
        lock (reads) Assert.Contains((false, true), reads);
        await privacy.StopAsync(default);
    }

    [Fact]
    public void TimesAndObs()
    {
        Assert.True(Holds("time:00:00-24:00"));
        var hour = DateTime.Now.Hour;
        Assert.False(Holds($"time:{(hour + 2) % 24:00}:00-{(hour + 3) % 24:00}:00"));
        Assert.False(Holds("obs-recording")); // not connected
        Shortcuts.Computer = null;
        Assert.False(Holds("mic"));
    }

    [Fact]
    public async Task WhatNobodyAskedForIsNotPassedOn()
    {
        var store = Store();
        Assert.Null(store.Save("""{"pages":[{"id":"p","widgets":[{"id":"o","type":"onair","options":{"source":"mic"}}]}]}"""));
        using var privacy = new PrivacyMonitor(NullLogger<PrivacyMonitor>.Instance, store) { ReadsBoth = false };
        privacy.ReadsBoth = true;
        privacy.Probe = (_, _) => (["Teams"], ["Zoom"]); // Windows and macOS read both together
        await privacy.StartAsync(default);
        for (var i = 0; i < 200 && privacy.Snapshot() is null; i++) await Task.Delay(10);
        Assert.Equal(["Teams"], privacy.Snapshot()!.MicApps);
        Assert.Empty(privacy.Snapshot()!.CameraApps);
        Assert.False(privacy.Snapshot()!.Camera);
        await privacy.StopAsync(default);
    }

    [Fact]
    public async Task WhatIsNoLongerAskedForGoesAlsoWhenTheNextReadingFails()
    {
        string Json(string source) => """{"pages":[{"id":"p","widgets":[{"id":"o","type":"onair","options":{"source":"SOURCE"}}]}]}""".Replace("SOURCE", source);
        var store = Store();
        Assert.Null(store.Save(Json("both")));
        using var privacy = new PrivacyMonitor(NullLogger<PrivacyMonitor>.Instance, store) { ReadsBoth = false };
        var broken = false;
        privacy.Probe = (_, _) => Volatile.Read(ref broken) ? throw new IOException("no sound system") : (["Teams"], ["Zoom"]);
        await privacy.StartAsync(default);
        for (var i = 0; i < 200 && privacy.Snapshot() is null; i++) await Task.Delay(10);
        Assert.Equal(["Zoom"], privacy.Snapshot()!.CameraApps);
        Volatile.Write(ref broken, true);
        Assert.Null(store.Save(Json("mic")));
        for (var i = 0; i < 1000 && privacy.Snapshot()!.CameraApps.Count > 0; i++) await Task.Delay(10);
        Assert.Empty(privacy.Snapshot()!.CameraApps);
        Assert.Equal(["Teams"], privacy.Snapshot()!.MicApps);

        // the phones keep the last reading, a condition goes by it only for a while
        Assert.Equal(["Teams"], privacy.Apps(camera: false, TimeSpan.FromSeconds(10)));
        using var computer = new ComputerState(privacy, new ObsMonitor(store, NullLogger<ObsMonitor>.Instance));
        Shortcuts.Computer = computer;
        Assert.True(Holds("mic"));
        Assert.True(Holds("mic:teams"));
        privacy.Now = () => Environment.TickCount64 + PrivacyMonitor.StaleMs + 1;
        Assert.Null(privacy.Apps(camera: false, TimeSpan.FromSeconds(10)));
        Assert.Null(privacy.Apps(camera: false, null)); // what the rules ask
        Assert.False(Holds("mic")); // too old, and it can't be read again
        Assert.False(Holds("mic:teams"));
        Assert.Equal(["Teams"], privacy.Snapshot()!.MicApps);
        await privacy.StopAsync(default);
    }

    [Fact]
    public async Task WhatStopsBeingAskedForDuringASlowReadingIsNotPublished()
    {
        var store = Store();
        Assert.Null(store.Save("""{"pages":[{"id":"p","widgets":[{"id":"o","type":"onair"}]}]}"""));
        using var privacy = new PrivacyMonitor(NullLogger<PrivacyMonitor>.Instance, store) { ReadsBoth = true };
        using var reading = new ManualResetEventSlim(); using var go = new ManualResetEventSlim();
        privacy.Probe = (_, _) => { reading.Set(); go.Wait(TimeSpan.FromSeconds(20)); return (["Teams"], ["Zoom"]); };
        await privacy.StartAsync(default);
        Assert.True(reading.Wait(TimeSpan.FromSeconds(10)));
        Assert.Null(store.Save("""{"pages":[{"id":"p","widgets":[{"id":"o","type":"onair","options":{"source":"mic"}}]}]}"""));
        go.Set();
        for (var i = 0; i < 1000 && privacy.Snapshot() is null; i++) await Task.Delay(2);
        Assert.Equal(["Teams"], privacy.Snapshot()!.MicApps);
        Assert.Empty(privacy.Snapshot()!.CameraApps);
        await privacy.StopAsync(default);
    }

    [Fact]
    public async Task WhatIsNoLongerAskedForGoesWhileTheNextReadingStillRuns()
    {
        var store = Store();
        Assert.Null(store.Save("""{"pages":[{"id":"p","widgets":[{"id":"o","type":"onair"}]}]}"""));
        using var privacy = new PrivacyMonitor(NullLogger<PrivacyMonitor>.Instance, store) { ReadsBoth = true };
        using var second = new ManualResetEventSlim(); using var go = new ManualResetEventSlim();
        var n = 0;
        privacy.Probe = (_, _) => { if (Interlocked.Increment(ref n) > 1) { second.Set(); go.Wait(TimeSpan.FromSeconds(30)); } return (["Teams"], ["Zoom"]); };
        await privacy.StartAsync(default);
        Assert.True(second.Wait(TimeSpan.FromSeconds(20)));
        Assert.Equal(["Zoom"], privacy.Snapshot()!.CameraApps);
        Assert.Null(store.Save("""{"pages":[]}"""));
        for (var i = 0; i < 1000 && privacy.Snapshot() is not null; i++) await Task.Delay(10);
        Assert.Null(privacy.Snapshot());
        go.Set();
        await privacy.StopAsync(default);
    }

    [Fact]
    public async Task ASlowCameraDoesNotHoldUpTheMicrophone()
    {
        var store = Store();
        Assert.Null(store.Save("""{"pages":[{"id":"p","widgets":[{"id":"o","type":"onair"}]}]}"""));
        using var privacy = new PrivacyMonitor(NullLogger<PrivacyMonitor>.Instance, store) { ReadsBoth = false };
        using var go = new ManualResetEventSlim();
        var n = 0;
        privacy.Probe = (_, camera) =>
        {
            if (!camera) return (["call " + Interlocked.Increment(ref n)], []);
            go.Wait(TimeSpan.FromSeconds(30));
            return ([], ["Zoom"]);
        };
        await privacy.StartAsync(default);
        for (var i = 0; i < 2000 && privacy.Snapshot()?.MicApps is not ["call 2"]; i++) await Task.Delay(10);
        Assert.Equal(["call 2"], privacy.Snapshot()!.MicApps); // read, and read again, while the camera's still runs
        Assert.Null(privacy.Apps(camera: true, null));
        go.Set();
        for (var i = 0; i < 2000 && privacy.Apps(camera: true, null) is null; i++) await Task.Delay(10);
        Assert.Equal(["Zoom"], privacy.Apps(camera: true, null));
        await privacy.StopAsync(default);
    }

    [Fact]
    public async Task EachOfTheTwoAgesFromItsOwnReading()
    {
        var store = Store();
        Assert.Null(store.Save("""{"pages":[{"id":"p","widgets":[{"id":"o","type":"onair"}]}]}"""));
        using var privacy = new PrivacyMonitor(NullLogger<PrivacyMonitor>.Instance, store) { ReadsBoth = false };
        using var micRead = new ManualResetEventSlim();
        long clock = 1000;
        privacy.Now = () => { var now = Interlocked.Read(ref clock); micRead.Set(); return now; };
        privacy.Probe = (_, camera) =>
        {
            if (!camera) return (["Teams"], []);
            micRead.Wait(TimeSpan.FromSeconds(20)); // the microphone's time is taken, the camera takes long
            Interlocked.Exchange(ref clock, 1000 + PrivacyMonitor.StaleMs);
            return ([], ["Zoom"]);
        };
        await privacy.StartAsync(default);
        for (var i = 0; i < 1000 && privacy.Apps(camera: true, null) is null; i++) await Task.Delay(2);
        await privacy.StopAsync(default);
        Interlocked.Add(ref clock, 1);
        Assert.Null(privacy.Apps(camera: false, null));
        Assert.Equal(["Zoom"], privacy.Apps(camera: true, null));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMacroJoinsTheMonitorsReading(bool both)
    {
        var store = Store();
        Assert.Null(store.Save("""{"pages":[{"id":"p","widgets":[{"id":"o","type":"onair"}]}]}"""));
        using var privacy = new PrivacyMonitor(NullLogger<PrivacyMonitor>.Instance, store) { ReadsBoth = both };
        using var go = new ManualResetEventSlim();
        var started = 0;
        privacy.Probe = (_, _) => { Interlocked.Increment(ref started); go.Wait(TimeSpan.FromSeconds(20)); return (["Teams"], ["Zoom"]); };
        await privacy.StartAsync(default);
        for (var i = 0; i < 1000 && Volatile.Read(ref started) < (both ? 1 : 2); i++) await Task.Delay(10);
        Assert.Null(privacy.Apps(camera: false, TimeSpan.FromMilliseconds(50)));
        Assert.Null(privacy.Apps(camera: true, TimeSpan.FromMilliseconds(50)));
        Assert.Equal(both ? 1 : 2, Volatile.Read(ref started)); // the microphone's and the camera's, or the one for both
        go.Set();
        await privacy.StopAsync(default);
    }

    [Fact]
    public void ASlowReadingIsNotStartedASecondTime()
    {
        using var slow = new ManualResetEventSlim();
        var started = 0;
        _privacy.Probe = (_, _) => { Interlocked.Increment(ref started); slow.Wait(TimeSpan.FromSeconds(20)); return (["Teams"], []); };
        Assert.Null(_privacy.Apps(camera: false, TimeSpan.FromMilliseconds(500)));
        Assert.Null(_privacy.Apps(camera: false, TimeSpan.FromMilliseconds(50)));
        slow.Set();
        Assert.Equal(["Teams"], _privacy.Apps(camera: false, TimeSpan.FromSeconds(10)));
        Assert.InRange(started, 1, 2); // the third may come just after the first has ended
    }

    [Fact]
    public void AMacroThatThisSaveBreaksIsRefused()
    {
        var store = Store();
        const string macro = """{"id":"m","label":"Night","cmd":"builtin:macro","steps":["keys:a","if:on:lamp","endif"]}""";
        Assert.Null(store.Save($$"""{"shortcuts":[{{macro}},{"id":"lamp","label":"Lamp","cmd":"x","toggle":true}]}"""));
        Assert.StartsWith("Shortcut 'Night': step 2: ", store.Save($$"""{"shortcuts":[{{macro}}]}"""));
    }

    [Fact]
    public void AnIfWithoutItsEndifNamesTheStepItStartsAt() =>
        Assert.StartsWith("Shortcut 'm': step 2: ", Store().Save("""{"shortcuts":[{"id":"m","label":"m","cmd":"builtin:macro","steps":["keys:a","if:mic","else","keys:b"]}]}"""));

    [Theory]
    [InlineData("if:app-in-front:", "needs a value")]
    [InlineData("if:time:25:00-26:00", "22:00-07:00")]
    [InlineData("if:obs-recording:yes", "takes no value")]
    [InlineData("if:weather:rain", "unknown condition")]
    public void AWrongConditionIsRefusedOnSaveAndNamesTheStep(string step, string problem)
    {
        var store = Store();
        string Json(string label, params string[] steps) => JsonSerializer.Serialize(new { shortcuts = new[] { new { id = "m", label, cmd = "builtin:macro", steps } } });
        var error = store.Save(Json("Meeting", "keys:a", step, "endif"));
        Assert.StartsWith("Shortcut 'Meeting': step 2: ", error);
        Assert.Contains(problem, error);
        Assert.Null(store.Save(Json("Meeting", "if:!mic", "if:camera:zoom", "if:time:22:00-07:00", "endif", "endif", "endif")));

        // one from before this check stays, so that it does not block other changes
        File.WriteAllText(store.Path, Json("Meeting", step, "endif"));
        File.SetLastWriteTimeUtc(store.Path, DateTime.UtcNow.AddMinutes(1));
        Assert.Null(store.Save(Json("Call", step, "endif")));
        Assert.NotNull(store.Save(Json("Call", step, "keys:a", "endif")));
    }

    public static TheoryData<string, string, bool> Places => new()
    {
        { """[]""", "[]", false },
        { """[{"id":"w","type":"shortcuts"}]""", "[]", true }, // every key
        { """[{"id":"w","type":"shortcuts","options":{"ids":["other"]}}]""", "[]", false },
        { """[{"id":"w","type":"button","options":{"id":"m"}}]""", "[]", true },
        { """[{"id":"w","type":"button","options":{"id":"folder"}}]""", "[]", true },
        { """[{"id":"w","type":"button","options":{"id":"hold"}}]""", "[]", true },
        { """[{"id":"w","type":"button","options":{"id":"twice"}}]""", "[]", true },
        { """[{"id":"w","type":"button","options":{"id":"outer"}}]""", "[]", true }, // a macro that runs it
        { """[{"id":"w","type":"macro-pad","options":{"ids":["shortcut:m"]}}]""", "[]", true },
        { """[{"id":"w","type":"macro-pad"}]""", "[]", true }, // every macro
        { """[{"id":"w","type":"macro-pad","options":{"ids":["other"]}}]""", "[]", false },
        { """[{"id":"w","type":"app-dock","options":{"ids":["shortcut:cycle"]}}]""", "[]", true }, // a cycle that leads to it
        { """[{"id":"w","type":"app-dock","options":{"ids":["cycle"]}}]""", "[]", false }, // a control of that id, not the key
        { """[{"id":"w","type":"shortcuts","options":{"ids":["shortcut:m"]}}]""", "[]", false }, // the grid takes plain ids
        { """[{"id":"w","type":"shortcuts","options":{"ids":[null]}}]""", "[]", false }, // the phone shows no key for it
        { """[{"id":"w","type":"shortcuts","options":{"ids":[]}}]""", "[]", true },
        { """[{"id":"w","type":"macro-pad","options":{"ids":[null]}}]""", "[]", false },
        { """[{"id":"w","type":"macro-pad","options":{"ids":[]}}]""", "[]", true },
        { """[{"id":"w","type":"button","options":{"id":"broken"}}]""", "[]", false }, // it runs the macro, but never gets that far
        { """[{"id":"w","type":"script-pad"}]""", "[]", true },
        { """[{"id":"w","type":"script-pad","options":{"ids":["shortcut:m"]}}]""", "[]", false }, // it shows no macros
        { """[{"id":"w","type":"steam-library","options":{"games":["m"]}}]""", "[]", true },
        { """[{"id":"w","type":"steam-library"}]""", "[]", false },
        { """[{"id":"w","type":"text","options":{"text":"m"}}]""", "[]", false }, // a text that happens to be its id
        { """[{"id":"w","type":"stack","options":{"widgets":[{"type":"button","options":{"id":"m"}}]}}]""", "[]", true },
        { """[{"id":"w","type":"stack","options":{"widgets":[{"type":"button","enabled":false,"options":{"id":"m"}}]}}]""", "[]", false },
        { """[]""", """[{"id":"r","when":"always","then":"shortcut","shortcut":"m","enabled":true}]""", true },
        { """[]""", """[{"id":"r","when":"always","then":"shortcut","shortcut":"m","enabled":false}]""", false },
    };

    [Theory]
    [InlineData("""{"type":"app-dock"}""", true)]
    [InlineData("""{"type":"app-dock","options":{"ids":["deck"]}}""", true)]
    [InlineData("""{"type":"app-dock","options":{"ids":["off"]}}""", false)] // a disabled action
    [InlineData("""{"type":"app-dock","options":{"ids":["song"]}}""", false)] // its target is a file, not a shortcut
    [InlineData("""{"type":"app-dock","options":{"ids":["held"]}}""", false)] // a pad can't hold a key for its long press
    [InlineData("""{"type":"steam-library","options":{"games":["x"]}}""", false)] // nor can a game's tile
    [InlineData("""{"type":"button","options":{"id":"x"}}""", true)] // a key on a page can
    [InlineData("""{"type":"soundboard"}""", false)]
    [InlineData("""{"type":"audio-profiles"}""", true)] // the profile starts the action
    [InlineData("""{"type":"focus-profile","options":{"ids":["evening"]}}""", true)]
    [InlineData("""{"type":"focus-profile","options":{"ids":["empty"]}}""", false)]
    [InlineData("""{"type":"focus-profile","options":{"ids":[null]}}""", false)]
    [InlineData("""{"type":"audio-profiles","options":{"ids":[null]}}""", true)] // it has no choice
    public void ControlDeckActionsAndProfilesLeadToAMacroToo(string widget, bool watched)
    {
        var cfg = JsonSerializer.Deserialize<AgentConfig>("""
            {"pages":[{"id":"p","widgets":[WIDGET]}],"shortcuts":[{"id":"m","label":"m","cmd":"builtin:macro","steps":["if:mic","keys:a","endif"]},
               {"id":"x","label":"x","cmd":"x","longPress":"m"}],
             "controls":{"actions":[{"id":"deck","label":"d","kind":"app","target":"m"},{"id":"held","label":"h","kind":"app","target":"x"},{"id":"off","label":"o","kind":"app","target":"m","enabled":false},
               {"id":"song","label":"s","kind":"sound","target":"m"}],
              "profiles":[{"id":"evening","label":"e","actions":["deck"]},{"id":"empty","label":"n"}]}}
            """.Replace("WIDGET", widget), ConfigStore.ReadOpts)!;
        Assert.Equal(watched, PrivacyMonitor.Wanted(cfg).Mic);
    }

    [Theory]
    [InlineData("m0", false)] // m4 would be the fifth in a row
    [InlineData("m1", true)]
    [InlineData("c0", false)] // a cycle counts as one too
    [InlineData("c1", true)]
    [InlineData("m0,m1", true)] // the shorter way counts, whichever comes first
    [InlineData("m1,m0", true)]
    public void AMacroTooManyCallsAwayIsNotWatchedForAndDoesNotRun(string keys, bool runs)
    {
        var cfg = JsonSerializer.Deserialize<AgentConfig>("""
            {"pages":[{"id":"p","widgets":[{"type":"shortcuts","options":{"ids":["KEYS"]}}]}],"shortcuts":[
              {"id":"m0","label":"0","cmd":"builtin:macro","steps":["shortcut:m1"]},{"id":"m1","label":"1","cmd":"builtin:macro","steps":["shortcut:m2"]},
              {"id":"m2","label":"2","cmd":"builtin:macro","steps":["shortcut:m3"]},{"id":"m3","label":"3","cmd":"builtin:macro","steps":["shortcut:m4"]},
              {"id":"c0","label":"c","cmd":"builtin:cycle","cycle":["m1"]},{"id":"c1","label":"d","cmd":"builtin:cycle","cycle":["m2"]},
              {"id":"m4","label":"4","cmd":"builtin:macro","steps":["if:mic","keys:y","else","keys:n","endif"]}]}
            """.Replace("KEYS", keys.Replace(",", "\",\"")), ConfigStore.ReadOpts)!;
        Assert.Equal(runs, PrivacyMonitor.Wanted(cfg).Mic);
        _reads.Clear();
        Assert.Equal(runs, keys.Split(',').Select(k => Shortcuts.Run(cfg, k, NullLogger.Instance)).ToList().Contains(null)); // the two agree
        Assert.Equal(runs, _reads.Count > 0);
    }

    [Theory]
    [MemberData(nameof(Places))]
    public void TheMicrophoneIsWatchedOnlyWhileTheKeyCanBePressedOrARuleRunsIt(string widgets, string rules, bool watched)
    {
        AgentConfig Config(bool page) => JsonSerializer.Deserialize<AgentConfig>($$"""
            {"pages":[{"id":"p","enabled":{{(page ? "true" : "false")}},"widgets":{{widgets}}}],"rules":{{rules}},"shortcuts":[
              {"id":"other","label":"o","cmd":"x"},{"id":"m","label":"m","cmd":"builtin:macro","steps":["if:!mic","keys:a","endif"]},
              {"id":"folder","label":"f","folder":["m"]},{"id":"hold","label":"h","cmd":"x","longPress":"m"},{"id":"twice","label":"t","cmd":"x","doubleTap":"m"},
              {"id":"outer","label":"u","cmd":"builtin:macro","steps":["shortcut:m"]},
              {"id":"broken","label":"b","cmd":"builtin:macro","steps":["if:camera","shortcut:m"]},
              {"id":"cycle","label":"c","cmd":"builtin:cycle","cycle":["m","other"]}]}
            """, ConfigStore.ReadOpts)!;
        Assert.Equal((watched, false), PrivacyMonitor.Wanted(Config(page: true)));
        Assert.Equal((watched && rules != "[]", false), PrivacyMonitor.Wanted(Config(page: false)));
    }
}
