using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

/// <summary>Hide label: the phone draws the key without its name, while the label stays for screen readers and the settings.</summary>
public sealed class ShortcutHideLabelTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-hide-label-").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void SavingKeepsHideLabel()
    {
        var store = new ConfigStore(Path.Combine(_dir, "config.json"));
        var json = """
            { "shortcuts": [
              { "id": "a", "label": "A", "cmd": "builtin:lock", "hideLabel": true } ] }
            """;
        Assert.Null(store.Save(json));
        Assert.True(Assert.Single(store.Get().Shortcuts).HideLabel);
    }

    [Fact]
    public void ThePhoneLearnsWhetherToHideTheKeysLabel()
    {
        var cfg = new AgentConfig
        {
            Shortcuts =
            [
                new Shortcut { Id = "a", Label = "A", Cmd = "builtin:lock", HideLabel = true },
                new Shortcut { Id = "b", Label = "B", Cmd = "builtin:lock" },
            ],
        };
        var text = JsonSerializer.Serialize(cfg.ToPublic());
        using var doc = JsonDocument.Parse(text);
        var keys = doc.RootElement.GetProperty("shortcuts").EnumerateArray().ToDictionary(k => k.GetProperty("Id").GetString()!);
        Assert.True(keys["a"].GetProperty("hideLabel").GetBoolean());
        Assert.False(keys["b"].GetProperty("hideLabel").GetBoolean());
    }
}
