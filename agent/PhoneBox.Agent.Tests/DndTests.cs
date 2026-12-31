using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

/// <summary>
/// The do-not-disturb switch follows each desktop's own mechanism through <see cref="DndHandler"/>,
/// which the test seams below stand in for: detection, tool lookup and command execution. The deck
/// offers the binding kind only where HasSwitch() is true, and never claims a state nobody has seen.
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
        var flipped = DndHandler.Toggle();
        Assert.True(flipped.Ok); // banners were off (do-not-disturb on): they go back on, the mode ends
        Assert.False(flipped.State);
        var set = Assert.Single(_calls, c => c.args[0] == "set");
        Assert.Equal(new[] { "set", "org.gnome.desktop.notifications", "show-banners", "true" }, set.args);

        _calls.Clear();
        Gnome("true");
        flipped = DndHandler.Toggle();
        Assert.True(flipped.Ok); // banners were on (do-not-disturb off): they go off, the mode starts
        Assert.True(flipped.State);
        Assert.Equal("false", Assert.Single(_calls, c => c.args[0] == "set").args[3]);
    }

    [Fact]
    public void GnomeToggleRefusesToGuessWhenThePlatformDoesNotAnswer()
    {
        DndHandler.TestDetect = () => "gnome";
        DndHandler.TestWhich = tool => tool == "gsettings" ? "/usr/bin/gsettings" : null;
        DndHandler.TestRun = (timeout, tool, args) => { _calls.Add((timeout, tool, args)); return null; }; // gsettings went silent
        Assert.Null(DndHandler.State());
        Assert.False(DndHandler.Toggle().Ok);
        Assert.Equal(2, _calls.Count); // the read was attempted, and the flip's read too, before the refusal
        Assert.DoesNotContain(_calls, c => c.args.Length > 0 && c.args[0] == "set");
    }

    /// <summary>Plasma answers the state query through the Notifications Inhibited property; a read
    /// that does not carry a boolean is not a state.</summary>
    [Fact]
    public void KdeReadsTheInhibitedPropertyAsTheState()
    {
        DndHandler.TestDetect = () => "kde";
        DndHandler.TestWhich = tool => tool == "qdbus" ? "/usr/bin/qdbus" : null;
        string reply = "variant boolean true";
        DndHandler.TestRun = (timeout, tool, args) => { _calls.Add((timeout, tool, args)); return reply; };
        Assert.True(DndHandler.State());
        var read = Assert.Single(_calls);
        reply = "variant boolean false";
        _calls.Clear();
        Assert.False(DndHandler.State());
        reply = "";
        _calls.Clear();
        Assert.Null(DndHandler.State());
        // the read is the property, on the Notifications service, through Properties.Get
        Assert.Equal("org.freedesktop.Notifications", read.args[0]);
        Assert.Contains("org.freedesktop.DBus.Properties.Get", read.args);
        Assert.Contains("Inhibited", read.args);
    }

    /// <summary>A KDE flip takes no on/off, only the shortcut — named in the component's own
    /// interface — and the state that follows is read back, never assumed from the flip.</summary>
    [Fact]
    public void KdeToggleFlipsTheShortcutAndReadsTheStateBack()
    {
        DndHandler.TestDetect = () => "kde";
        DndHandler.TestWhich = tool => tool == "qdbus" ? "/usr/bin/qdbus" : null;
        DndHandler.TestRun = (timeout, tool, args) =>
        {
            _calls.Add((timeout, tool, args));
            return args.Any(a => a.Contains("invokeShortcut")) ? "" : "variant boolean false";
        };
        var flipped = DndHandler.Toggle();
        Assert.True(flipped.Ok); // the flip took and the read says the mode is now off
        Assert.False(flipped.State);
        var flip = Assert.Single(_calls, c => c.args.Any(a => a.Contains("invokeShortcut")));
        Assert.Equal("qdbus", flip.tool);
        Assert.Contains("org.kde.kglobalaccel.Component.invokeShortcut", flip.args); // not the KGlobalAccel interface
        Assert.Equal("toggle do not disturb", flip.args[^1]);

        _calls.Clear();
        DndHandler.TestRun = (timeout, tool, args) =>
        {
            _calls.Add((timeout, tool, args));
            return args.Any(a => a.Contains("invokeShortcut")) ? "" : "variant boolean true";
        };
        flipped = DndHandler.Toggle();
        Assert.True(flipped.Ok);
        Assert.True(flipped.State);
    }

    [Fact]
    public void KdeToggleStaysUnknownWhenTheReadBackDoesNotAnswer()
    {
        DndHandler.TestDetect = () => "kde";
        DndHandler.TestWhich = tool => tool == "qdbus" ? "/usr/bin/qdbus" : null;
        DndHandler.TestRun = (timeout, tool, args) =>
        {
            _calls.Add((timeout, tool, args));
            return args.Any(a => a.Contains("invokeShortcut")) ? "" : null; // the flip took; Inhibited stayed silent
        };
        var flipped = DndHandler.Toggle();
        Assert.True(flipped.Ok); // executed…
        Assert.Null(flipped.State); // …but the state after it stays unknown, never guessed
        Assert.Single(_calls, c => c.args.Any(a => a.Contains("invokeShortcut"))); // the flip did happen
    }

    [Fact]
    public void KdeToggleRefusesWhenTheDesktopDidNotTakeTheFlip()
    {
        DndHandler.TestDetect = () => "kde";
        DndHandler.TestWhich = tool => tool == "qdbus" ? "/usr/bin/qdbus" : null;
        DndHandler.TestRun = (_, _, _) => null; // every call went silent
        Assert.False(DndHandler.Toggle().Ok);
    }

    [Fact]
    public void KdeFallsBackToDbusSendAndNamesTheComponentInterface()
    {
        DndHandler.TestDetect = () => "kde";
        DndHandler.TestWhich = tool => tool == "dbus-send" ? "/usr/bin/dbus-send" : null;
        DndHandler.TestRun = (timeout, tool, args) =>
        {
            _calls.Add((timeout, tool, args));
            return args.Any(a => a.Contains("invokeShortcut")) ? "method return time=1 sender=:1.1" : "variant boolean true";
        };
        var flipped = DndHandler.Toggle();
        Assert.True(flipped.Ok);
        Assert.True(flipped.State);
        var flip = Assert.Single(_calls, c => c.args.Any(a => a.Contains("invokeShortcut")));
        Assert.Equal("dbus-send", flip.tool);
        Assert.Contains("--dest=org.kde.kglobalaccel", flip.args);
        Assert.Contains("org.kde.kglobalaccel.Component.invokeShortcut", flip.args);
        Assert.Contains("--print-reply", flip.args); // the call waits for the method's reply
        var read = Assert.Single(_calls, c => c.args.Any(a => a.Contains("Properties.Get")));
        Assert.Contains("--print-reply", read.args);
    }

    /// <summary>Newer distributions name qdbus qdbus6 or qdbus-qt6; either one works, and the
    /// dbus-send path stays the last resort.</summary>
    [Fact]
    public void KdeUsesQdbusUnderAnyOfItsNames()
    {
        foreach (var name in new[] { "qdbus", "qdbus6", "qdbus-qt6" })
        {
            _calls.Clear();
            DndHandler.TestDetect = () => "kde";
            DndHandler.TestWhich = tool => tool == name ? "/usr/bin/" + name : null;
            DndHandler.TestRun = (timeout, tool, args) => { _calls.Add((timeout, tool, args)); return "variant boolean false"; };
            Assert.False(DndHandler.State());
            Assert.Equal(name, Assert.Single(_calls).tool);
        }
    }

    [Fact]
    public void APlatformWithoutASwitchSaysSoInsteadOfFailing()
    {
        foreach (var platform in new string?[] { null, "xfce", "windows", "macos" })
        {
            DndHandler.TestDetect = () => platform;
            Assert.False(DndHandler.HasSwitch());
            Assert.Null(DndHandler.State());
            Assert.False(DndHandler.Toggle().Ok);
        }
        Assert.Empty(_calls); // and nothing is ever run
    }

    [Fact]
    public void GnomeAndKdeHaveTheSwitch()
    {
        DndHandler.TestDetect = () => "gnome";
        DndHandler.TestWhich = tool => tool == "gsettings" ? "/usr/bin/gsettings" : null;
        Assert.True(DndHandler.HasSwitch());
        DndHandler.TestDetect = () => "kde";
        DndHandler.TestWhich = tool => tool == "qdbus" ? "/usr/bin/qdbus" : null;
        Assert.True(DndHandler.HasSwitch());
    }

    /// <summary>A session that names a desktop without the tool that reaches it is not advertised as
    /// having a switch: the settings page would offer a kind that could never flip.</summary>
    [Fact]
    public void ADesktopWithoutItsToolIsNotAdvertisedAsHavingASwitch()
    {
        DndHandler.TestDetect = () => "gnome";
        DndHandler.TestWhich = _ => null; // the session says GNOME, gsettings is not installed
        Assert.False(DndHandler.HasSwitch());
        DndHandler.TestDetect = () => "kde";
        Assert.False(DndHandler.HasSwitch()); // and no dbus tool under any name
    }

    /// <summary>An installed dbus-send alone does not make a desktop KDE: XFCE ships one too. Plasma
    /// is offered only when the shortcut service actually answers on the bus.</summary>
    [Fact]
    public void KdeIsOfferedOnlyWhenPlasmaAnswers()
    {
        var saved = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP");
        try
        {
            Environment.SetEnvironmentVariable("XDG_CURRENT_DESKTOP", "");
            DndHandler.TestDetect = null;
            DndHandler.TestWhich = tool => tool == "dbus-send" ? "/usr/bin/dbus-send" : null;
            DndHandler.TestRun = (timeout, tool, args) =>
            {
                _calls.Add((timeout, tool, args));
                return args.Any(a => a.Contains("GetNameOwner")) ? "    string \"\"" : "";
            };
            Assert.Null(DndHandler.DetectLinux(CancellationToken.None)); // the tool is there, Plasma is not on the bus
            DndHandler.TestRun = (timeout, tool, args) =>
            {
                _calls.Add((timeout, tool, args));
                // the owner of a name comes back as its unique connection name, ":1.23", not as the name
                return args.Any(a => a.Contains("GetNameOwner")) ? "    string \":1.23\"" : "";
            };
            Assert.Equal("kde", DndHandler.DetectLinux(CancellationToken.None));
            Assert.Contains(_calls, c => c.args.Any(a => a.Contains("GetNameOwner")));
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_CURRENT_DESKTOP", saved);
        }
    }

    /// <summary>The desktop's own name is not enough for KDE, and a gsettings key is not enough for GNOME: GTK installs that
    /// schema on XFCE as well. The service that follows the switch has to be on the bus.</summary>
    [Theory]
    [InlineData("KDE", "", null)]
    [InlineData("KDE", "org.kde.kglobalaccel", "kde")]
    [InlineData("XFCE", "org.kde.kglobalaccel org.gnome.Shell", null)]
    [InlineData("ubuntu:GNOME", "", "gnome")]
    [InlineData("", "", null)]
    [InlineData("", "org.gnome.Shell", "gnome")]
    [InlineData("", "org.kde.kglobalaccel", "kde")]
    public void TheDesktopIsTheOneWhoseServiceAnswers(string desktop, string onBus, string? expected)
    {
        var saved = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP");
        try
        {
            Environment.SetEnvironmentVariable("XDG_CURRENT_DESKTOP", desktop);
            DndHandler.TestWhich = tool => tool is "dbus-send" or "gsettings" ? "/usr/bin/" + tool : null;
            DndHandler.TestRun = (_, tool, args) => tool == "gsettings" ? "true" // the schema is readable everywhere
                : onBus.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(s => args.Contains("string:" + s)) ? "    string \":1.23\"" : null;
            Assert.Equal(expected, DndHandler.DetectLinux(CancellationToken.None));
        }
        finally { Environment.SetEnvironmentVariable("XDG_CURRENT_DESKTOP", saved); }
    }
}
