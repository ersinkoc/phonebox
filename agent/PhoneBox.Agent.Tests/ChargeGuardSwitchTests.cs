using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>The charge guard switches the phone's power only through the configured shortcuts.</summary>
public sealed class ChargeGuardSwitchTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pb-charge-switch-" + Guid.NewGuid().ToString("N"));
    private readonly ConfigStore _store;
    private readonly ChargeGuard _guard;

    public ChargeGuardSwitchTests()
    {
        Directory.CreateDirectory(_dir);
        _store = new ConfigStore(Path.Combine(_dir, "config.json"));
        _guard = new ChargeGuard(_store, new PushStore(NullLogger<PushStore>.Instance, Path.Combine(_dir, "data.json")),
            new AudioControl(), NullLogger<ChargeGuard>.Instance);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private void Configure(string? on, string? off)
    {
        var error = _store.Save(JsonSerializer.Serialize(new { charge = new { enabled = true, onShortcut = on, offShortcut = off } }));
        if (error is not null) throw new Exception(error);
    }

    [Fact]
    public async Task ASwitchWithoutAShortcutReportsIt()
    {
        Configure(on: null, off: null);
        Assert.Equal("no shortcut set for power off", await _guard.Switch(_store.Get().Charge, "off"));
        var status = JsonSerializer.SerializeToElement(_guard.Status());
        Assert.Equal("no shortcut set for power off", status.GetProperty("error").GetString());
    }

    [Fact]
    public async Task ATestForReplacedShortcutsIsRefused()
    {
        Configure(on: "a-on", off: "a-off");
        var asked = _store.Get().Charge;
        Configure(on: "b-on", off: "b-off");
        Assert.Equal("the power settings changed; test the new supply again", await _guard.Switch(asked, "off"));
    }

    [Fact]
    public void OlderSettingsLoadAsShortcuts()
    {
        File.WriteAllText(Path.Combine(_dir, "config.json"), """{ "charge": { "enabled": true, "method": "ha", "entity": "switch.plug" } }""");
        Assert.Equal("shortcuts", new ConfigStore(Path.Combine(_dir, "config.json")).Get().Charge.Method);
    }
}
