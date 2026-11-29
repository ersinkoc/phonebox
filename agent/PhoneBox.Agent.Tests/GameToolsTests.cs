using PhoneBox.Agent;
using Xunit;

// Game server ping, game mode, clipboard history, FPS counter, mouse DPI and local music: the logic behind the widgets.
public sealed class GameToolsTests
{
    [Fact]
    public void PingHostsAreCleanedAndCapped()
    {
        var hosts = GamePingMonitor.HostsFrom(["1.1.1.1, eu.valve.net:27015", "1.1.1.1\nbad host", null, "a,b,c,d,e,f,g"]);
        Assert.Equal(["1.1.1.1", "eu.valve.net", "bad", "host", "a", "b"], hosts);
    }

    [Fact]
    public void PingStatsShowJitterLossAndSpikes()
    {
        var calm = GamePingMonitor.Stats("h", [20, 22, 20, 22, 20, 21], 80);
        Assert.Equal(21, calm.Ms);
        Assert.Equal(20.8, calm.AvgMs);
        Assert.Equal(1.8, calm.JitterMs);
        Assert.False(calm.Spike);
        Assert.True(GamePingMonitor.Stats("h", [20, 21, 20, 22, 20, 90], 200).Spike); // far above the average
        Assert.True(GamePingMonitor.Stats("h", [100], 80).Spike);                    // over the warning limit
        var lost = GamePingMonitor.Stats("h", [20, null], 80);
        Assert.Equal(50, lost.LossPct);
        Assert.True(lost.Spike);
    }

    [Fact]
    public void GameModeClosesOnlyListedAppsAndPicksTheFastestPlan()
    {
        Assert.Equal(["OneDrive", "Teams"], GameMode.CloseList("OneDrive.exe, Teams; explorer, PhoneBoxAgent, bad/name, Teams"));
        Assert.Empty(GameMode.CloseList(null));
        var (plans, active) = GameMode.ParsePlans("""
            Existing Power Schemes (* Active)
            -----------------------------------
            Power Scheme GUID: 381b4222-f694-41f0-9685-ff5bb260df2e  (Balanced)
            Power Scheme GUID: 56253e81-d095-4746-9891-aea31d61d618  (Ultimate Performance)
            Power Scheme GUID: 8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c  (High performance)
            Power Scheme GUID: a1841308-3541-4fab-bc81-f71556f20b4a  (Power saver) *
            """);
        Assert.Equal(4, plans.Count);
        Assert.Equal("a1841308-3541-4fab-bc81-f71556f20b4a", active);
        Assert.Equal("56253e81-d095-4746-9891-aea31d61d618", GameMode.FastestPlan(plans));
        Assert.Equal("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", GameMode.FastestPlan(plans.Where(p => !p.Name.StartsWith("Ultimate")).ToList()));
        Assert.Null(GameMode.FastestPlan([("381b4222-f694-41f0-9685-ff5bb260df2e", "Balanced")]));
    }

    [Fact]
    public void ClipboardKeepsTheLastTenWithoutDuplicates()
    {
        var items = new List<ClipItem>();
        for (int i = 1; i <= 12; i++) items = ClipboardHistory.Add(items, "text " + i, i, i);
        Assert.Equal(ClipboardHistory.MaxItems, items.Count);
        Assert.Equal("text 12", items[0].Text);
        items = ClipboardHistory.Add(items, "text 5", 13, 13);
        Assert.Equal("text 5", items[0].Text);
        Assert.Single(items, i => i.Text == "text 5");
        Assert.Same(items, ClipboardHistory.Add(items, "   ", 14, 14));
    }

    [Fact]
    public void PresentMonLinesBecomeFrameRates()
    {
        var cols = FpsMonitor.Columns("Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,MsBetweenPresents,MsBetweenDisplayChange");
        Assert.Equal((0, 6), cols);
        Assert.Equal(("cs2", 4.2), FpsMonitor.ParseLine("cs2.exe,1234,0x1,DXGI,0,0,4.2,4.1", cols!.Value));
        Assert.Null(FpsMonitor.ParseLine("dwm.exe,1,0x1,DXGI,0,0,16.6,16.6", cols.Value));
        Assert.Null(FpsMonitor.ParseLine("cs2.exe,1,0x1", cols.Value));
        Assert.Equal((0, 2), FpsMonitor.Columns("Application,ProcessID,FrameTime"));
        Assert.Null(FpsMonitor.Columns("nothing,useful"));
        var frames = Enumerable.Repeat(4.0, 99).Append(20.0).ToList();
        var r = FpsMonitor.Reading("cs2", frames);
        Assert.Equal(240.4, r.Fps);
        Assert.Equal(50, r.Low1Fps);
    }

    [Theory]
    [InlineData("/api/fps")]
    [InlineData("/api/game-ping")]
    [InlineData("/api/gamemode")]
    [InlineData("/api/clipboard")]
    [InlineData("/api/clipboard/3")]
    [InlineData("/api/mouse-dpi")]
    [InlineData("/api/local-music/d-music/play")]
    public void ThePhoneCanReachTheToolWidgets(string path)
    {
        Assert.True(Lan.AllowedOverLan(path));
        Assert.True(UsbLink.Allowed("GET", path));
    }

    [Fact]
    public void OnlyProgramsFromTheGameLibraryCount()
    {
        string[] folders = [@"C:\Program Files (x86)\Steam\steamapps\common", @"D:\Games\Epic\"];
        Assert.True(FpsMonitor.InGameFolder(@"c:\program files (x86)\steam\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe", folders));
        Assert.True(FpsMonitor.InGameFolder(@"D:\Games\Epic\Fortnite\FortniteClient-Win64-Shipping.exe", folders));
        Assert.False(FpsMonitor.InGameFolder(@"C:\Program Files\Google\Chrome\Application\chrome.exe", folders));
        Assert.False(FpsMonitor.InGameFolder(@"C:\Program Files (x86)\Steam\steam.exe", folders));            // the launcher's menu
        Assert.False(FpsMonitor.InGameFolder(@"C:\Program Files (x86)\Steam\steamapps\commonX\x.exe", folders)); // not inside
        Assert.False(FpsMonitor.InGameFolder(null, folders));
        Assert.Equal(1, FpsMonitor.PidColumn("Application,ProcessID,SwapChainAddress"));
        Assert.Equal(-1, FpsMonitor.PidColumn("Application,FrameTime"));
    }

    [Fact]
    public void PresentMonOnlyEverTouchesPhoneBoxsOwnSession()
    {
        var start = FpsMonitor.StartArgs("PhoneBoxFps");
        var end = FpsMonitor.EndArgs("PhoneBoxFps");
        // a stale session of the same name is replaced on start, and closed by name on stop and at agent start-up
        Assert.Contains("--stop_existing_session", start);
        Assert.Equal("PhoneBoxFps", start[Array.IndexOf(start, "--session_name") + 1]);
        Assert.Equal(["--terminate_existing_session", "--session_name", "PhoneBoxFps"], end);
        // no option that reaches other tools' sessions or every session
        Assert.DoesNotContain(end.Concat(start), a => a.Contains("all", StringComparison.OrdinalIgnoreCase) && a != "--stop_existing_session");
    }

    [Fact]
    public void BrowsersAndChatAppsAreNotCountedAsGames()
    {
        Assert.True(FpsMonitor.NotAGame("claude"));
        Assert.True(FpsMonitor.NotAGame("Chrome"));
        Assert.False(FpsMonitor.NotAGame("cs2"));
    }

    [Fact]
    public void DpiListAndPresets()
    {
        // 100, step 50, 25600 (the G Pro's range)
        var (min, max, step, _) = BatteryMonitor.ParseDpiList([0x00, 0x00, 0x64, 0xE0, 0x32, 0x64, 0x00, 0x00, 0x00]);
        Assert.Equal((100, 25600, 50), (min, max, step));
        Assert.Equal([400, 800, 1600, 3200], BatteryMonitor.DpiPresets(null, 100, 25600));
        Assert.Equal([450, 900], BatteryMonitor.DpiPresets("450, 900, 99999, x", 100, 25600));
    }

    [Fact]
    public void LocalMusicListsOnlyAudioFiles()
    {
        var dir = Directory.CreateTempSubdirectory("pb-music-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "Album"));
            File.WriteAllText(Path.Combine(dir, "b.mp3"), "");
            File.WriteAllText(Path.Combine(dir, "Album", "a.flac"), "");
            File.WriteAllText(Path.Combine(dir, "cover.jpg"), "");
            var files = LocalMusic.Scan(dir);
            Assert.Equal(["a.flac", "b.mp3"], files.Select(Path.GetFileName));
            Assert.Equal("#EXTM3U\r\nC:\\x.mp3\r\n", LocalMusic.Playlist(["C:\\x.mp3"]));
            Assert.Empty(LocalMusic.Scan(Path.Combine(dir, "missing")));
        }
        finally { Directory.Delete(dir, true); }
    }
}
