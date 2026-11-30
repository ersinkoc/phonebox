using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

public sealed class VoiceMacrosTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"phonebox-voice-{Guid.NewGuid():N}.json");

    public void Dispose() { try { File.Delete(_path); } catch { } }

    private VoiceMacros Make(bool control = true, bool confirm = true, string idsJson = "[\"allowed-sc\"]")
    {
        File.WriteAllText(_path, $$"""
            {
              "shortcuts": [
                { "id": "allowed-sc", "label": "Allowed Action", "cmd": "" },
                { "id": "other-sc", "label": "Other Action", "cmd": "" }
              ],
              "voiceMacros": [
                { "phrase": "run allowed", "shortcutId": "allowed-sc" },
                { "phrase": "run other", "shortcutId": "other-sc" }
              ],
              "pages": [
                { "id": "p", "title": "P", "widgets": [
                  { "id": "v", "type": "voice", "x": 0, "y": 0, "w": 4, "h": 3, "options": {
                    "control": {{(control ? "true" : "false")}},
                    "confirm": {{(confirm ? "true" : "false")}},
                    "ids": {{idsJson}}
                  } }
                ] }
              ]
            }
            """);
        var push = new PushStore(NullLogger<PushStore>.Instance);
        var audio = new AudioControl(() => new AudioSnapshot(0, false));
        return new VoiceMacros(new ConfigStore(_path), push, audio, NullLogger<VoiceMacros>.Instance);
    }

    [Fact]
    public void OffControlIsRejected()
    {
        var vm = Make(control: false);
        var (status, err, confirm, _) = vm.TryExecute(null, "p/v", "run allowed");
        Assert.Equal(403, status);
        Assert.False(confirm);
        Assert.NotNull(err);
    }

    [Fact]
    public void EmptyAllowlistRejectsAllShortcuts()
    {
        var vm = Make(idsJson: "[]");
        var (status, _, confirm, _) = vm.TryExecute(null, "p/v", "run allowed");
        Assert.Equal(403, status);
        Assert.False(confirm);
    }

    [Fact]
    public void ShortcutOutsideWidgetAllowlistIsRejected()
    {
        var vm = Make();
        var (status, _, confirm, _) = vm.TryExecute(null, "p/v", "run other");
        Assert.Equal(404, status);
        Assert.False(confirm);
    }

    [Fact]
    public void FreeTextCommandsDoNotMatchOrKill()
    {
        var vm = Make();
        Assert.Equal(404, vm.TryExecute(null, "p/v", "close notepad").Status);
        Assert.Equal(404, vm.TryExecute(null, "p/v", "open allowed action").Status);
        Assert.Equal(404, vm.TryExecute(null, "p/v", "search cats").Status);
    }

    [Fact]
    public void AllowedMacroAsksForConfirmationWhenEnabled()
    {
        var vm = Make(confirm: true);
        var (status, err, confirm, label) = vm.TryExecute(null, "p/v", "  Run Allowed  ", confirmed: false);
        Assert.Equal(200, status);
        Assert.Null(err);
        Assert.True(confirm);
        Assert.Equal("Allowed Action", label);
    }

    [Fact]
    public void ConfirmedMacroRunsThroughShortcutsAndUsesHintOrGenericOnError()
    {
        var vm = Make(confirm: true);
        // Empty cmd fails in Shortcuts.Run and is sanitized via HintOrGeneric
        var (status, err, confirm, _) = vm.TryExecute(null, "p/v", "run allowed", confirmed: true);
        Assert.Equal(500, status);
        Assert.False(confirm);
        Assert.NotNull(err);
    }
}
