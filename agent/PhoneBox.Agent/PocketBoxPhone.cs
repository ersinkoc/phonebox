using System.Text.Json;

namespace PhoneBox.Agent;

public sealed class PocketBoxPhone
{
    public TouchSettings? Touch { get; set; }
    public ServiceSettings? Service { get; set; }
    public string? BrowserRequest { get; set; }

    public sealed record TouchSettings(string Revision, bool Enabled, int HeightPercent);
    public sealed record ServiceSettings(string Revision, bool Enabled);

    internal string? Validate()
    {
        static bool Revision(string? value) => Guid.TryParseExact(value, "D", out _);
        if (Touch is { } touch && (!Revision(touch.Revision) || touch.HeightPercent is < 1 or > 90))
            return "PocketBox touch protection requires a height between 1% and 90%.";
        if (Service is { } service && !Revision(service.Revision)) return "Invalid PocketBox service setting.";
        return BrowserRequest is not null && !Revision(BrowserRequest) ? "Invalid PocketBox browser pairing request." : null;
    }

}

/// <summary>Most recent observations from authenticated phones. Nothing here is written to the desktop config.</summary>
internal sealed class PocketBoxPhoneStatus
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Sample> _samples = new(StringComparer.Ordinal);

    internal sealed record Sample(JsonElement Status, long SeenAt);

    public Sample? Get(string id)
    {
        lock (_gate) return _samples.GetValueOrDefault(id);
    }

    public void Record(string id, JsonElement value)
    {
        lock (_gate)
        {
            if (!_samples.ContainsKey(id) && _samples.Count >= 32)
                _samples.Remove(_samples.MinBy(x => x.Value.SeenAt).Key);
            _samples[id] = new(value.Clone(), DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }
    }
}
