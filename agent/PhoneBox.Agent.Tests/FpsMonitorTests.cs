using PhoneBox.Agent;
using Xunit;

// FPS counter: PresentMon's lines, which programs count as games, and the trace session PhoneBox owns.
public sealed class FpsMonitorTests
{
    [Fact]
    public void PresentMonLinesBecomeFrameRates()
    {
        var cols = FpsMonitor.Columns("Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,MsBetweenPresents,MsBetweenDisplayChange");
        Assert.Equal((0, 6), cols);
        Assert.Equal(("cs2", 4.2), FpsMonitor.ParseLine("cs2.exe,1234,0x1,DXGI,0,0,4.2,4.1", cols!.Value));
        Assert.Null(FpsMonitor.ParseLine("dwm.exe,1,0x1,DXGI,0,0,16.6,16.6", cols.Value));
        Assert.Null(FpsMonitor.ParseLine("cs2.exe,1,0x1", cols.Value));
        Assert.Equal((0, 2), FpsMonitor.Columns("Application,ProcessID,FrameTime"));
        Assert.Equal((0, 9), FpsMonitor.Columns("Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msInPresentAPI,msBetweenPresents"));
        Assert.Null(FpsMonitor.Columns("nothing,useful"));
        var frames = Enumerable.Repeat(4.0, 99).Append(20.0).ToList();
        var r = FpsMonitor.Reading("cs2", frames);
        Assert.Equal(240.4, r.Fps);
        Assert.Equal(50, r.Low1Fps);
    }

    [Fact]
    public void OnlyProgramsFromTheGameLibraryCount()
    {
        string[] folders = [@"C:\Program Files (x86)\Steam\steamapps\common", @"D:\Games\Epic\"];
        Assert.True(FpsMonitor.InGameFolder(@"c:\program files (x86)\steam\steamapps\common\Some Game\bin\game.exe", folders));
        Assert.True(FpsMonitor.InGameFolder(@"D:\Games\Epic\Other\other.exe", folders));
        Assert.False(FpsMonitor.InGameFolder(@"C:\Program Files\Google\Chrome\Application\chrome.exe", folders));
        Assert.False(FpsMonitor.InGameFolder(@"C:\Program Files (x86)\Steam\steam.exe", folders));            // the launcher
        Assert.False(FpsMonitor.InGameFolder(@"C:\Program Files (x86)\Steam\steamapps\commonX\x.exe", folders)); // not inside
        Assert.False(FpsMonitor.InGameFolder(null, folders));
        Assert.Equal(1, FpsMonitor.PidColumn("Application,ProcessID,SwapChainAddress"));
        Assert.Equal(-1, FpsMonitor.PidColumn("Application,FrameTime"));
        Assert.True(FpsMonitor.NotAGame("chrome"));
        Assert.False(FpsMonitor.NotAGame("cs2"));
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
    }
}
