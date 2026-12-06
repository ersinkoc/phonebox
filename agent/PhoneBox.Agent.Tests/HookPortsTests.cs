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

    private string HookFile(int port, string endpoint = Endpoint)
    {
        var path = Path.Combine(_dir, $"settings-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, $$$"""{"hooks":{"PermissionRequest":[{"hooks":[{"type":"command","command":"curl -s --noproxy 127.0.0.1 --max-time 3600 -X POST http://127.0.0.1:{{{port}}}{{{endpoint}}} -H \"Content-Type: application/json\" --data-binary \"@-\""}]}]}}""");
        return path;
    }

    private HookPorts.Kind Kind(Func<IEnumerable<string>> files, string? error = null) =>
        new("Test", files, [Endpoint], port => { _installs.Add(port); return error; });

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
        HookPorts.Move(LastPort, 8765, [Kind(() => [file])], NullLogger.Instance);
        Assert.Empty(_installs);
        Assert.Equal(8765, HookPorts.ReadPort(LastPort));
    }

    [Fact]
    public void AfterAPortChangeTheHooksOnTheOldPortAreInstalledAgain()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        HookPorts.Move(LastPort, 18765, [Kind(() => [file])], NullLogger.Instance);
        Assert.Equal(new[] { 18765 }, _installs);
        Assert.Equal(18765, HookPorts.ReadPort(LastPort));

        // the next start on the same port does nothing
        HookPorts.Move(LastPort, 18765, [Kind(() => [file])], NullLogger.Instance);
        Assert.Equal(new[] { 18765 }, _installs);
    }

    [Fact]
    public void AnAgentFromBeforeThePortSettingCountsAs8765()
    {
        var file = HookFile(8765);
        HookPorts.Move(LastPort, 18765, [Kind(() => [file])], NullLogger.Instance);
        Assert.Equal(new[] { 18765 }, _installs);
    }

    [Fact]
    public void HooksOnAnotherPortAreLeftAlone()
    {
        File.WriteAllText(LastPort, "8765");
        // a development agent's (--port 18766), and a kind that is not installed at all
        var development = HookFile(18766);
        var missing = Path.Combine(_dir, "missing.json");
        HookPorts.Move(LastPort, 18765, [Kind(() => [development]), Kind(() => [missing])], NullLogger.Instance);
        Assert.Empty(_installs);
        Assert.Equal(18765, HookPorts.ReadPort(LastPort));
    }

    [Fact]
    public void AHookThatCouldNotBeMovedIsTriedAgainAtTheNextStart()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        HookPorts.Move(LastPort, 18765, [Kind(() => [file], error: "locked")], NullLogger.Instance);
        Assert.Equal(8765, HookPorts.ReadPort(LastPort));
        HookPorts.Move(LastPort, 18765, [Kind(() => throw new IOException("unreadable"))], NullLogger.Instance);
        Assert.Equal(8765, HookPorts.ReadPort(LastPort));
        HookPorts.Move(LastPort, 18765, [Kind(() => [file])], NullLogger.Instance);
        Assert.Equal(new[] { 18765, 18765 }, _installs);
        Assert.Equal(18765, HookPorts.ReadPort(LastPort));
    }

    [Fact]
    public void OneKindFailingDoesNotStopTheOthers()
    {
        File.WriteAllText(LastPort, "8765");
        var file = HookFile(8765);
        HookPorts.Move(LastPort, 18765, [Kind(() => throw new UnauthorizedAccessException()), Kind(() => [file])], NullLogger.Instance);
        Assert.Equal(new[] { 18765 }, _installs);
        Assert.Equal(8765, HookPorts.ReadPort(LastPort));
    }

    [Theory]
    [InlineData("18765", 18765)]
    [InlineData(" 18765\n", 18765)]
    [InlineData("80", null)]
    [InlineData("-18765", null)]
    [InlineData("port", null)]
    [InlineData("", null)]
    public void ReadPortTakesOnlyAValidPort(string text, int? expected)
    {
        File.WriteAllText(LastPort, text);
        Assert.Equal(expected, HookPorts.ReadPort(LastPort));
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
