using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>A key's double tap: the phone says "tapped twice", and the agent runs the key's own double-tap shortcut.</summary>
public sealed class ShortcutDoubleTapTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-double-tap-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // a toggle remembers its state in the agent, which is how a test sees which key ran (ids are unique: the memory is static)
    private static Shortcut Key(string id, string? doubleTap = null) =>
        new() { Id = id, Label = id, Toggle = true, Cmd = "builtin:macro", Steps = ["wait:1"], DoubleTap = doubleTap };

    private static bool On(Shortcut s) => Shortcuts.State(s, null, null) == true;

    [Fact]
    public void ATapRunsTheKeyItself()
    {
        var id = "tap-" + Guid.NewGuid().ToString("N");
        var tap = Key(id, id + "-other"); var other = Key(id + "-other");
        var cfg = new AgentConfig { Shortcuts = [tap, other] };
        Assert.Null(Shortcuts.Run(cfg, id, NullLogger.Instance));
        Assert.True(On(tap));
        Assert.False(On(other));
    }

    [Fact]
    public void ADoubleTapRunsItsOwnShortcutAndNotTheKey()
    {
        var id = "double-" + Guid.NewGuid().ToString("N");
        var tap = Key(id, id + "-other"); var other = Key(id + "-other");
        var cfg = new AgentConfig { Shortcuts = [tap, other] };
        Assert.Null(Shortcuts.Run(cfg, id, NullLogger.Instance, twice: true));
        Assert.True(On(other));
        Assert.False(On(tap));
    }

    [Fact]
    public void ADoubleTapOnAKeyWithoutADoubleTapIsAnError()
    {
        var id = "plain-" + Guid.NewGuid().ToString("N");
        var plain = Key(id);
        var cfg = new AgentConfig { Shortcuts = [plain] };
        Assert.NotNull(Shortcuts.Run(cfg, id, NullLogger.Instance, twice: true));
        Assert.False(On(plain));
    }

    [Fact]
    public void ADoubleTapIsOneHopAndItsTargetsOwnDoubleTapIsNotFollowed()
    {
        var id = "chain-" + Guid.NewGuid().ToString("N");
        var a = Key(id, id + "-b"); var b = Key(id + "-b", id + "-c"); var c = Key(id + "-c");
        var cfg = new AgentConfig { Shortcuts = [a, b, c] };
        Assert.Null(Shortcuts.Run(cfg, id, NullLogger.Instance, twice: true));
        Assert.True(On(b));
        Assert.False(On(c));
    }

    [Fact]
    public void SavingDropsADoubleTapThatPointsAtItselfOrAtNothing()
    {
        var store = new ConfigStore(Path.Combine(_dir, "config.json"));
        var json = """
            { "shortcuts": [
              { "id": "a", "label": "A", "cmd": "builtin:lock", "doubleTap": "b" },
              { "id": "b", "label": "B", "cmd": "builtin:lock", "doubleTap": "b" },
              { "id": "c", "label": "C", "cmd": "builtin:lock", "doubleTap": "gone" },
              { "id": "d", "label": "D", "cmd": "builtin:lock", "doubleTap": "  " } ] }
            """;
        Assert.Null(store.Save(json));
        var keys = store.Get().Shortcuts.ToDictionary(s => s.Id);
        Assert.Equal("b", keys["a"].DoubleTap);
        Assert.Null(keys["b"].DoubleTap);
        Assert.Null(keys["c"].DoubleTap);
        Assert.Null(keys["d"].DoubleTap);
    }

    [Fact]
    public void ThePhoneLearnsOnlyThatAKeyHasADoubleTap()
    {
        var cfg = new AgentConfig { Shortcuts = [Key("a", "secret-target-id"), Key("b")] };
        var text = JsonSerializer.Serialize(cfg.ToPublic());
        using var doc = JsonDocument.Parse(text);
        var keys = doc.RootElement.GetProperty("shortcuts").EnumerateArray().ToDictionary(k => k.GetProperty("Id").GetString()!);
        Assert.True(keys["a"].GetProperty("twice").GetBoolean());
        Assert.False(keys["b"].GetProperty("twice").GetBoolean());
        Assert.DoesNotContain("secret-target-id", text);
    }

    [Fact]
    public void AFolderHasNoDoubleTapAndIsNoTargetOfOne()
    {
        var store = new ConfigStore(Path.Combine(_dir, "config.json"));
        var json = """
            { "shortcuts": [
              { "id": "a", "label": "A", "cmd": "builtin:lock", "doubleTap": "f" },
              { "id": "f", "label": "F", "folder": ["a"], "doubleTap": "a" } ] }
            """;
        Assert.Null(store.Save(json));
        Assert.All(store.Get().Shortcuts, s => Assert.Null(s.DoubleTap));
    }
}
