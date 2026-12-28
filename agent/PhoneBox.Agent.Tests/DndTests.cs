using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

/// <summary>
/// The do-not-disturb switch follows each platform's own mechanism through <see cref="DndHandler"/>,
/// which the test seams below stand in for: detection, tool lookup and command execution.
/// </summary>
public sealed class DndTests : IDisposable
{
    private readonly List<(int timeout, string tool, string[] args)> _calls = [];

    public DndTests()
    {
        _calls.Clear();
    }

    public void Dispose()
    {
        DndHandler.TestDetect = null;
        DndHandler.TestWhich = null;
        DndHandler.TestRun = null;
    }

    private void Gnome(string banners)
    {
        DndHandler.TestDetect = () => "gnome";
        DndHandler.TestWhich = tool => tool == "gsettings" ? "/usr/bin/gsettings" : null;
        DndHandler.TestRun = (timeout, tool, args) =>
        {
            _calls.Add((timeout, tool, args));
            return args[0] == "get" ? banners : "";
        };
    }

    [Fact]
    public void GnomeReadsTheBannerSettingAsTheState()
    {
        Gnome("false");
        Assert.True(DndHandler.State()); // show-banners off is do-not-disturb on
        Gnome("true");
        Assert.False(DndHandler.State());
        Gnome("whatever");
        Assert.Null(DndHandler.State()); // an answer the platform did not intend is not a state
    }

    [Fact]
    public void GnomeToggleFlipsTheBannerSetting()
    {
        Gnome("false");
        Assert.False(DndHandler.Toggle()); // banners were off (do-not-disturb on): they go back on, the mode ends
        var set = Assert.Single(_calls, c => c.args[0] == "set");
        Assert.Equal(new[] { "set", "org.gnome.desktop.notifications", "show-banners", "true" }, set.args);

        _calls.Clear();
        Gnome("true");
        Assert.True(DndHandler.Toggle()); // banners were on (do-not-disturb off): they go off, the mode starts
        Assert.Equal("false", Assert.Single(_calls, c => c.args[0] == "set").args[3]);
    }

    [Fact]
    public void GnomeToggleRefusesToGuessWhenThePlatformDoesNotAnswer()
    {
        DndHandler.TestDetect = () => "gnome";
        DndHandler.TestWhich = tool => tool == "gsettings" ? "/usr/bin/gsettings" : null;
        DndHandler.TestRun = (_, _, _) => null; // gsettings went silent
        Assert.Null(DndHandler.State());
        Assert.Null(DndHandler.Toggle());
        Assert.DoesNotContain(_calls, c => c.args.Length > 0 && c.args[0] == "set");
    }

    [Fact]
    public void KdeFlipsItsShortcutAndAnswersNoQuery()
    {
        DndHandler.TestDetect = () => "kde";
        DndHandler.TestWhich = tool => tool == "qdbus" ? "/usr/bin/qdbus" : null;
        DndHandler.TestRun = (timeout, tool, args) => { _calls.Add((timeout, tool, args)); return ""; };
        Assert.Null(DndHandler.State()); // the shortcut answers no query
        Assert.False(DndHandler.Toggle()); // flipped; the new state stays unknown
        var call = Assert.Single(_calls);
        Assert.Equal("qdbus", call.tool);
        Assert.Equal(new[] { "org.kde.kglobalaccel", "/component/plasmashell", "invokeShortcut", "toggle do not disturb" }, call.args);
    }

    [Fact]
    public void KdeFallsBackToDbusSendWhenQdbusIsMissing()
    {
        DndHandler.TestDetect = () => "kde";
        DndHandler.TestWhich = tool => tool == "dbus-send" ? "/usr/bin/dbus-send" : null;
        DndHandler.TestRun = (timeout, tool, args) => { _calls.Add((timeout, tool, args)); return ""; };
        Assert.False(DndHandler.Toggle());
        var call = Assert.Single(_calls);
        Assert.Equal("dbus-send", call.tool);
        Assert.Contains("--dest=org.kde.kglobalaccel", call.args);
    }

    [Fact]
    public void APlatformWithoutASwitchSaysSoInsteadOfFailing()
    {
        foreach (var platform in new[] { "windows", "macos", "xfce" })
        {
            DndHandler.TestDetect = () => platform;
            Assert.False(DndHandler.HasSwitch());
            Assert.Null(DndHandler.State());
            Assert.Null(DndHandler.Toggle());
        }
        Assert.Empty(_calls); // and nothing is ever run
    }

    [Fact]
    public void GnomeAndKdeHaveTheSwitch()
    {
        DndHandler.TestDetect = () => "gnome";
        Assert.True(DndHandler.HasSwitch());
        DndHandler.TestDetect = () => "kde";
        Assert.True(DndHandler.HasSwitch());
    }
}