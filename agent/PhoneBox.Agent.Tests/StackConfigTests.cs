using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

public sealed class StackConfigTests
{
    private static AgentConfig Config(string children) => JsonSerializer.Deserialize<AgentConfig>("""
        {"pages":[{"id":"stack","enabled":true,"widgets":[{"type":"stack","options":{"widgets":CHILDREN}}]}]}
        """.Replace("CHILDREN", children), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    [Fact]
    public void NestedCommandsNeverReachThePhone()
    {
        var config = Config("""[{"type":"command","options":{"command":"PRIVATE SCRIPT"}},{"type":"clock"},{"type":"stack","options":{"widgets":[{"type":"command","options":{"command":"PRIVATE SCRIPT"}}]}}]""");
        var json = JsonSerializer.Serialize(config.ToPublic());
        Assert.DoesNotContain("PRIVATE SCRIPT", json);
        Assert.Single(config.Widgets(), w => w.Type == "clock");
        Assert.DoesNotContain(config.Widgets(), w => w.Type == "command");
    }

    [Fact]
    public void HaVoiceOnlyExposesItsSafeOptions()
    {
        var config = Config("""
            [
              {"type":"ha-voice","options":{"commandIds":["kitchen-light-on","Turn on the kitchen light"],"commands":"room-fan-on\nTurn on the fan"}},
              {"type":"ha-voice","options":{"commandIds":["nested-scene-id","Turn off every light"],"commands":"Turn on the nested fan"}}
            ]
            """);

        var json = JsonSerializer.Serialize(config.ToPublic());
        Assert.DoesNotContain("kitchen-light-on", json);
        Assert.DoesNotContain("Turn on the kitchen light", json);
        Assert.DoesNotContain("room-fan-on", json);
        Assert.DoesNotContain("Turn on the fan", json);
        Assert.DoesNotContain("nested-scene-id", json);
        Assert.DoesNotContain("Turn off every light", json);
        Assert.DoesNotContain("Turn on the nested fan", json);
    }

    [Fact]
    public void HaVoiceLegacyCommandOptionsAreNotExposed()
    {
        var config = Config("""
            [
              {"type":"ha-voice","options":{"commandIds":[{"command":"PRIVATE LEGACY ONLY"}],"secret":"PRIVATE-SECRET"}},
              {"type":"ha-voice","options":{"commandIds":[{"value":"living-room-on","command":"Turn on the living room"}],"token":"PRIVATE-TOKEN"}},
              {"type":"ha-voice","options":{"commandIds":[{"id":"explicit-id","command":"PRIVATE SPOKEN COMMAND"}],"secret":"PRIVATE-SECRET"}},
              {"type":"ha-voice","options":{"commandIds":[{"id":7,"commandId":"hello","command":"PRIVATE SPOKEN COMMAND"}]}},
              {"type":"ha-voice","options":{"commandIds":[{"command":"LEGACY COMMAND ONLY"}]}}
            ]
            """);

        var json = JsonSerializer.Serialize(config.ToPublic());
        Assert.DoesNotContain("living-room-on", json);
        Assert.DoesNotContain("explicit-id", json);
        Assert.DoesNotContain("hello", json);
        Assert.DoesNotContain("Turn on the living room", json);
        Assert.DoesNotContain("PRIVATE SPOKEN COMMAND", json);
        Assert.DoesNotContain("LEGACY COMMAND ONLY", json);
        Assert.DoesNotContain("PRIVATE-TOKEN", json);
        Assert.DoesNotContain("PRIVATE-SECRET", json);
    }

    [Fact]
    public void TitleRemainsPublicForHaVoiceInAStack()
    {
        var config = Config("""
            [{"type":"stack","options":{"widgets":[
              {"type":"ha-voice","options":{"title":"Voice","language":"en-US","commandIds":["PRIVATE-ID"],"commands":"PRIVATE TEXT"}}
            ]}}]
            """);

        var json = JsonSerializer.Serialize(config.ToPublic());
        Assert.Contains("\"title\":\"Voice\"", json);
        Assert.Contains("\"language\":\"en-US\"", json);
        Assert.DoesNotContain("PRIVATE-ID", json);
        Assert.DoesNotContain("PRIVATE TEXT", json);
    }

    [Fact]
    public void InvalidStackChildrenDoNotConsumeTheValidChildLimit()
    {
        var parent = JsonSerializer.Deserialize<WidgetConfig>("""
            {"type":"stack","options":{"widgets":[
              {"type":"command","options":{"command":"PRIVATE"}},
              {"type":"unknown"},
              {"type":"ha-voice","options":{"control":true}}
            ]}}
            """, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        var children = StackWidgets.Children(parent);
        Assert.Single(children);
        Assert.Equal("card-0", children[0].Id);
        Assert.Equal("ha-voice", children[0].Type);
    }

    [Fact]
    public void ChildPermissionsFollowEnabledStateAndPageVisibility()
    {
        var config = Config("""[{"type":"processes","enabled":false,"options":{"allowKill":true}}]""");
        Assert.False(config.AllowKill());
        config = Config("""[{"type":"processes","options":{"allowKill":true}}]""");
        Assert.True(config.AllowKill());
        config.Pages[0].Enabled = false;
        Assert.False(config.AllowKill());
    }

    [Fact]
    public void CodexBarSettingsPersistAndStayWithinSupportedRanges()
    {
        var path = Path.Combine(Path.GetTempPath(), "pb-config-" + Guid.NewGuid() + ".json");
        try
        {
            var store = new ConfigStore(path);
            Assert.Null(store.Save("""{"codexBar":{"providers":[],"pageSize":999,"rotateInterval":-1},"pages":[{"template":"codexbar"}]}"""));
            var config = new ConfigStore(path).Get();
            Assert.Empty(config.CodexBar.Providers);
            Assert.Equal(6, config.CodexBar.PageSize);
            Assert.Equal(2, config.CodexBar.RotateInterval);
            Assert.Contains(config.Pages[0].Widgets!, w => w.Type == "quotas");
        }
        finally { File.Delete(path); File.Delete(path + ".bak"); }
    }
}
