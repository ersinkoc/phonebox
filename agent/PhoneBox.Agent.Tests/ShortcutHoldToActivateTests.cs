using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

/// <summary>Hold to activate: a tap does nothing and the hold runs the key itself.</summary>
public sealed class ShortcutHoldToActivateTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-hold-activate-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void SavingKeepsHoldToActivate()
    {
        var store = new ConfigStore(Path.Combine(_dir, "config.json"));
        var json = """
            { "shortcuts": [
              { "id": "a", "label": "A", "cmd": "builtin:lock", "holdToActivate": true } ] }
            """;
        Assert.Null(store.Save(json));
        Assert.True(Assert.Single(store.Get().Shortcuts).HoldToActivate);
    }

    [Fact]
    public void HoldToActivateTakesThePlaceOfALongPressTarget()
    {
        var store = new ConfigStore(Path.Combine(_dir, "config.json"));
        var json = """
            { "shortcuts": [
              { "id": "a", "label": "A", "cmd": "builtin:lock", "holdToActivate": true, "longPress": "b" },
              { "id": "b", "label": "B", "cmd": "builtin:lock" } ] }
            """;
        Assert.Null(store.Save(json));
        var keys = store.Get().Shortcuts.ToDictionary(s => s.Id);
        Assert.True(keys["a"].HoldToActivate);
        Assert.Null(keys["a"].LongPress);
    }

    [Fact]
    public void AFolderOrSubPageKeyCannotRequireAHold()
    {
        var store = new ConfigStore(Path.Combine(_dir, "config.json"));
        var json = """
            { "pages": [ { "id": "chat", "title": "Chat", "subPage": true } ],
              "shortcuts": [
              { "id": "f", "label": "F", "cmd": "a.exe", "folder": ["k"], "holdToActivate": true },
              { "id": "p", "label": "P", "cmd": "a.exe", "subPage": "chat", "subPageHold": true, "holdToActivate": true },
              { "id": "k", "label": "K", "cmd": "builtin:lock" } ] }
            """;
        Assert.Null(store.Save(json));
        var keys = store.Get().Shortcuts.ToDictionary(s => s.Id);
        Assert.False(keys["f"].HoldToActivate);
        Assert.False(keys["p"].HoldToActivate);
    }

    [Fact]
    public void ThePhoneLearnsThatTheKeyMustBeHeld()
    {
        var cfg = new AgentConfig
        {
            Shortcuts =
            [
                new Shortcut { Id = "a", Label = "A", Cmd = "builtin:lock", HoldToActivate = true },
                new Shortcut { Id = "b", Label = "B", Cmd = "builtin:lock" },
            ],
        };
        var text = JsonSerializer.Serialize(cfg.ToPublic());
        using var doc = JsonDocument.Parse(text);
        var keys = doc.RootElement.GetProperty("shortcuts").EnumerateArray().ToDictionary(k => k.GetProperty("Id").GetString()!);
        Assert.True(keys["a"].GetProperty("holdToActivate").GetBoolean());
        Assert.False(keys["b"].GetProperty("holdToActivate").GetBoolean());
    }
}
