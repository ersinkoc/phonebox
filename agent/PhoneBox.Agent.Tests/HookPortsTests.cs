using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>HookPorts against hook files in a temporary folder and a fake Install (never the real ~/.claude and the others).</summary>
public sealed class HookPortsTests : IDisposable
{
    private const string Endpoint = "/api/hooks/claude/permission";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"phonebox-hookports-{Guid.NewGuid():N}");
    private readonly List<int> _installs = [];

    public HookPortsTests() => Directory.CreateDirectory(_dir);
    public void Dispose() => Directory.Delete(_dir, true);

    private string LastPort => Path.Combine(_dir, HookPorts.LastPortFile);
    private string OldPorts => Path.Combine(_dir, HookPorts.OldPortsFile);

    private string HookFile(int port, string endpoint = Endpoint)
    {
        var path = Path.Combine(_dir, $"settings-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, $$$"""{"hooks":{"PermissionRequest":[{"hooks":[{"type":"command","command":"curl -s --noproxy 127.0.0.1 --max-time 3600 -X POST http://127.0.0.1:{{{port}}}{{{endpoint}}} -H \"Content-Type: application/json\" --data-binary \"@-\""}]}]}}""");
        return path;
    }

    private static bool PostsTo(string path, int port) => HookPorts.PostsTo(File.ReadAllText(path), port, [Endpoint]);

    /// <summary>Install points every hook in the kind's files at the port, as the real ones do; with an error, or with
    /// <paramref name="writes"/> false, it changes nothing.</summary>
    private HookPorts.Kind Kind(Func<IEnumerable<string>> files, string? error = null, int stopped = 0, bool writes = true) =>
        new("Test", () => new([.. files()], stopped), [Endpoint], port =>
        {
            _installs.Add(port);
            if (error is null && writes)
            {
                foreach (var f in files().Where(File.Exists))
                    File.WriteAllText(f, Regex.Replace(File.ReadAllText(f), @"127\.0\.0\.1:\d+/", $"127.0.0.1:{port}/"));
            }
            return error;
        });

    private void Move(int port, params HookPorts.Kind[] kinds) => HookPorts.Move(_dir, port, kinds, NullLogger.Instance);

    [Theory]
    [InlineData("curl -X POST http://127.0.0.1:8765/api/hooks/claude/permission -H x", 8765, true)]
    [InlineData("\"command\": \"curl http://127.0.0.1:8765/api/hooks/claude/permission\"", 8765, true)]
    [InlineData("-Uri 'http://127.0.0.1:8765/api/hooks/claude/permission' -Method Post", 8765, true)]
    [InlineData("http://127.0.0.1:8765/api/hooks/claude/permission", 8765, true)]
    [InlineData("curl http://127.0.0.1:18765/api/hooks/claude/permission", 8765, false)]
    [InlineData("curl http://127.0.0.1:8765/api/hooks/claude/permission", 18765, false)]
    [InlineData("curl http://127.0.0.1:8765/api/hooks/claude/permission-audit", 8765, false)]
    [InlineData("curl http://127.0.0.1:8765/api/hooks/claude/permission/x", 8765, false)]
    [InlineData("curl http://127.0.0.1:8765/api/hooks/codex/permission", 8765, false)]
    public void PostsToNeedsThePortAndTheWholeEndpoint(string text, int port, bool expected) =>
        Assert.Equal(expected, HookPorts.PostsTo(text, port, [Endpoint]));

    [Fact]
    public void FirstStartOnTheDefaultPortNotesItAndInstallsNothing()
    {
        var file = HookFile(8765);
        Move(8765, Kind(() => [file]));
        Assert.Empty(_installs);
        Assert.Equal(8765, HookPorts.ReadPort(LastPort));
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void AfterAPortChangeTheHooksOnTheOldPortAreInstalledAgain()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        Move(18765, Kind(() => [file]));
        Assert.Equal(new[] { 18765 }, _installs);
        Assert.True(PostsTo(file, 18765));
        Assert.Equal(18765, HookPorts.ReadPort(LastPort));
        Assert.False(File.Exists(OldPorts));

        // the next start on the same port does nothing
        Move(18765, Kind(() => [file]));
        Assert.Equal(new[] { 18765 }, _installs);
    }

    [Fact]
    public void AnAgentFromBeforeThePortSettingCountsAs8765()
    {
        var file = HookFile(8765);
        Move(18765, Kind(() => [file]));
        Assert.Equal(new[] { 18765 }, _installs);
    }

    [Fact]
    public void AKindWithNoHookOnTheOldPortIsNotInstalledAgain()
    {
        File.WriteAllText(LastPort, "8765");
        // a development agent's (--port 18766), and a kind that is not installed at all
        var development = HookFile(18766);
        var missing = Path.Combine(_dir, "missing", "settings.json");
        Move(18765, Kind(() => [development]), Kind(() => [missing]));
        Assert.Empty(_installs);
        Assert.True(PostsTo(development, 18766));
        Assert.Equal(18765, HookPorts.ReadPort(LastPort));
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void AHookThatCouldNotBeMovedIsTriedAgainAtTheNextStart()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        Move(18765, Kind(() => [file], error: "locked"));
        // the agent runs on 18765 (a second launch opens it), the hooks are still to move from 8765
        Assert.Equal(18765, HookPorts.ReadPort(LastPort));
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));
        Move(18765, Kind(() => throw new IOException("unreadable")));
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));
        Move(18765, Kind(() => [file]));
        Assert.Equal(new[] { 18765, 18765 }, _installs);
        Assert.True(PostsTo(file, 18765));
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void OneKindFailingDoesNotStopTheOthers()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        Move(18765, Kind(() => throw new UnauthorizedAccessException()), Kind(() => [file]));
        Assert.Equal(new[] { 18765 }, _installs);
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));
    }

    [Fact]
    public void AHookFileThatCannotBeReadKeepsTheMoveToDo()
    {
        File.WriteAllText(LastPort, "8765");
        // a folder where the file should be: it cannot be read as one, so whether it posts to 8765 is not known
        var unreadable = Path.Combine(_dir, "settings.json");
        Directory.CreateDirectory(unreadable);
        Move(18765, Kind(() => [unreadable]));
        Assert.Empty(_installs);
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));
    }

    [Fact]
    public void AStoppedDistroKeepsTheMoveToDoUntilItIsRead()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        Move(18765, Kind(() => [file], stopped: 1));
        // the files that can be read are moved now; the distro's is looked at when it runs at a start
        Assert.Equal(new[] { 18765 }, _installs);
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));
        var inDistro = HookFile(8765);
        Move(18765, Kind(() => [file, inDistro]));
        Assert.Equal(new[] { 18765, 18765 }, _installs);
        Assert.True(PostsTo(inDistro, 18765));
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void AFileInstallLeftOnTheOldPortKeepsTheMoveToDo()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        Move(18765, Kind(() => [file], writes: false));
        Assert.Equal(new[] { 18765 }, _installs);
        Assert.Equal(new[] { 8765 }, HookPorts.ReadPorts(OldPorts));
    }

    [Fact]
    public void AMoveLeftHalfDoneSurvivesAnotherPortChange()
    {
        File.WriteAllText(LastPort, "8765");
        var moved = HookFile(8765);
        var stuck = HookFile(8765);
        Move(18765, Kind(() => [moved]), Kind(() => [stuck], error: "locked"));
        Assert.True(PostsTo(moved, 18765));
        Assert.True(PostsTo(stuck, 8765));

        // back to 8765 before the second kind moved: the first one's hooks post to 18765 now, and move back
        Move(8765, Kind(() => [moved]), Kind(() => [stuck]));
        Assert.Equal(new[] { 18765, 18765, 8765 }, _installs);
        Assert.True(PostsTo(moved, 8765));
        Assert.True(PostsTo(stuck, 8765));
        Assert.Equal(8765, HookPorts.ReadPort(LastPort));
        Assert.False(File.Exists(OldPorts));
    }

    [Fact]
    public void EveryEarlierPortIsMovedFrom()
    {
        File.WriteAllText(LastPort, "18765");
        File.WriteAllText(OldPorts, "8765\n");
        var first = HookFile(8765);
        var second = HookFile(18765);
        Move(18766, Kind(() => [first]), Kind(() => [second]));
        Assert.True(PostsTo(first, 18766));
        Assert.True(PostsTo(second, 18766));
        Assert.False(File.Exists(OldPorts));
    }

    [Theory]
    [InlineData("18765", 18765)]
    [InlineData(" 18765\n", 18765)]
    [InlineData("80", null)]
    [InlineData("-18765", null)]
    [InlineData("port", null)]
    [InlineData("", null)]
    [InlineData("8765\n18765\n", null)]
    public void ReadPortTakesOnlyOneValidPort(string text, int? expected)
    {
        File.WriteAllText(LastPort, text);
        Assert.Equal(expected, HookPorts.ReadPort(LastPort));
    }

    [Theory]
    [InlineData("8765\n18765\n", new[] { 8765, 18765 })]
    [InlineData("8765\n\n", new[] { 8765 })]
    [InlineData("8765\nport\n", new int[0])]
    [InlineData("", new int[0])]
    public void ReadPortsTakesAPortALine(string text, int[] expected)
    {
        File.WriteAllText(OldPorts, text);
        Assert.Equal(expected, HookPorts.ReadPorts(OldPorts));
        Assert.Empty(HookPorts.ReadPorts(Path.Combine(_dir, "missing")));
    }

    [Fact]
    public void EveryKindOfHookIsCovered()
    {
        var kinds = HookPorts.Kinds(new AgentConfig());
        Assert.Equal(new[] { "Claude Code", "Codex", "Cursor", "WorkBuddy", "Pi" }, kinds.Select(k => k.Name));
        Assert.Contains(ClaudeHook.StopEndpoint, kinds[0].Endpoints);
        Assert.Contains(WorkBuddyHook.ElicitationEndpoint, kinds[3].Endpoints);
    }
}
