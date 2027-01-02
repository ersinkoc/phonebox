using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;
/// <summary>
/// Now playing's Tap action (#2948): off unless the tapped widget's own option names a shortcut that still exists, on an
/// enabled page this phone shows. The phone sends only which widget it tapped; the shortcut id comes from the config,
/// and RunShortcutForPhone then runs that shortcut (the test hook records what it would start instead of starting it).
/// </summary>
public sealed class MediaTapTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-media-tap-").FullName;
    private readonly PushStore _push;
    private readonly AudioControl _audio = new(() => null);
    public MediaTapTests() => _push = new PushStore(NullLogger<PushStore>.Instance, Path.Combine(_dir, "push.json"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }
    private AgentConfig Load(string json)
    {
        var path = Path.Combine(_dir, $"config-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        return new ConfigStore(path).Get();
    }
    private IEnumerable<ProcessStartInfo> Start(string? deviceId, string? key)
    {
        var c = Load(Config);
        var started = new List<ProcessStartInfo>();
        Shortcuts.TestStart.Value = started.Add;
        try
        {
            var result = MediaTap.ShortcutId(c, deviceId, key) is { } id
                ? Program.RunShortcutForPhone(c, id, NullLogger.Instance, _push, _audio)
                : Results.NotFound();
            Assert.IsType<Ok>(result);
            return started;
        }
        finally { Shortcuts.TestStart.Value = null; }
    }
    private const string Config = """
        {"shortcuts":[{"id":"show-tab","label":"Show playing tab","cmd":"show-tab"},{"id":"other","label":"Other","cmd":"other"}],
         "pages":[
           {"id":"home","title":"Home","enabled":true,"widgets":[
             {"id":"media","type":"media","x":0,"y":0,"w":6,"h":4,"options":{"tapAction":"show-tab"}},
             {"id":"off","type":"media","x":6,"y":0,"w":6,"h":4,"options":{}},
             {"id":"gone","type":"media","x":0,"y":4,"w":6,"h":4,"options":{"tapAction":"missing"}},
             {"id":"clock","type":"clock","x":6,"y":4,"w":6,"h":4,"options":{"tapAction":"show-tab"}}]},
           {"id":"work","title":"Work","enabled":true,"widgets":[
             {"id":"media","type":"media","x":0,"y":0,"w":6,"h":4,"options":{"tapAction":"other"}}]},
           {"id":"hidden","title":"Hidden","enabled":false,"widgets":[
             {"id":"media","type":"media","x":0,"y":0,"w":6,"h":4,"options":{"tapAction":"show-tab"}}]}],
         "phones":[{"id":"workphone","pages":["work"]}]}
        """;
    [Fact]
    public void TappingTheWidgetRunsOnlyTheShortcutItsOwnOptionNames()
    {
        var c = Load(Config);
        Assert.Equal("show-tab", MediaTap.ShortcutId(c, null, "home/media"));
        Assert.Null(MediaTap.ShortcutId(c, null, "home/off"));    // off by default
        Assert.Null(MediaTap.ShortcutId(c, null, "home/gone"));   // the shortcut was removed
        Assert.Null(MediaTap.ShortcutId(c, null, "home/clock"));  // only a Now playing widget
        Assert.Null(MediaTap.ShortcutId(c, null, "home/missing"));
        Assert.Null(MediaTap.ShortcutId(c, null, null));
        Assert.Null(MediaTap.ShortcutId(c, null, ""));
        // the agent runs the configured shortcut itself: the phone never sends a command or the shortcut id
        var started = Assert.Single(Start(null, "home/media"));
        Assert.Equal("show-tab", started.FileName + started.Arguments);
    }
    [Fact]
    public void AHiddenRemovedOrUnshownWidgetRunsNothing()
    {
        var c = Load(Config);
        Assert.Null(MediaTap.ShortcutId(c, null, "hidden/media")); // page disabled
        Assert.Null(MediaTap.ShortcutId(c, null, "gone/media"));   // page or widget gone
        // the phone only shows its own chosen page: another widget on a page it does not show is not reachable
        Assert.Equal("other", MediaTap.ShortcutId(c, "workphone", "work/media"));
        Assert.Null(MediaTap.ShortcutId(c, "workphone", "home/media"));
        // a refused tap starts nothing
        var started = new List<ProcessStartInfo>();
        Shortcuts.TestStart.Value = started.Add;
        try
        {
            foreach (var key in new[] { "home/off", "home/gone", "home/clock", "hidden/media", "gone/media", "home/media" })
            {
                var device = key == "home/media" ? "workphone" : null;
                var result = MediaTap.ShortcutId(c, device, key) is { } id
                    ? Program.RunShortcutForPhone(c, id, NullLogger.Instance, _push, _audio)
                    : Results.NotFound();
                Assert.IsType<NotFound>(result);
            }
        }
        finally { Shortcuts.TestStart.Value = null; }
        Assert.Empty(started);
    }
}
