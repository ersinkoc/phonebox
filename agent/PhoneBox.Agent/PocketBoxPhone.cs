using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace PhoneBox.Agent;

public sealed class PocketBoxPhone
{
    public TouchSettings? Touch { get; set; }
    public ServiceSettings? Service { get; set; }
    public PlanSettings? Plan { get; set; }
    public string? BrowserRequest { get; set; }

    public sealed record TouchSettings(string Revision, bool Enabled, int HeightPercent);
    public sealed record ServiceSettings(string Revision, bool Enabled, bool ProxyEnabled, string Address, int Port,
        string Mode = "upstream", string Source = "127.0.0.1:12334", string SourceProtocol = "socks5");
    public sealed record PlanSettings(string Revision, bool Enabled, long TotalBytes, long RemainingBytes,
        long ExpiresAt, string TimeZone, long StartsAt = 0);

    internal string? Validate()
    {
        static bool Revision(string? value) => Guid.TryParseExact(value, "D", out _);
        if (Touch is { } touch && (!Revision(touch.Revision) || touch.HeightPercent is < 1 or > 90))
            return "PocketBox touch protection requires a height between 1% and 90%.";
        if (Service is { } service)
        {
            if (!Revision(service.Revision) || !UsableAddress(service.Address)
                || service.Port is < 1024 or > 65535 or 8765 or 8790 || (service.ProxyEnabled && !service.Enabled))
                return "Choose a phone IPv4 address and an available listen port above 1023.";
            if (service.Mode is not ("direct" or "upstream"))
                return "Choose how the proxy server connects to the internet.";
            if (service.Mode == "upstream" && (service.SourceProtocol is not ("socks5" or "http")
                || !IPEndPoint.TryParse(service.Source, out var source) || !UsableAddress(source.Address.ToString())
                || source.Port == 0 || source.ToString() != service.Source))
                return "Enter the source proxy as an IPv4 address and port, and choose its protocol.";
            if (service.Mode == "upstream" && service.Source == $"{service.Address}:{service.Port}")
                return "The source proxy must use a different endpoint from the PocketBox listener.";
        }
        if (Plan is { } plan && (!Revision(plan.Revision) || (plan.Enabled && (plan.TotalBytes is <= 0 or > 1_000_000_000_000_000
            || plan.RemainingBytes < 0 || plan.RemainingBytes > plan.TotalBytes || plan.ExpiresAt is <= 0 or > 253402300799999
            || plan.StartsAt < 0 || plan.StartsAt >= plan.ExpiresAt
            || string.IsNullOrWhiteSpace(plan.TimeZone) || plan.TimeZone.Length > 80))))
            return "Enter the data allowance and balance, with a start date before the expiration date.";
        return BrowserRequest is not null && !Revision(BrowserRequest) ? "Invalid PocketBox browser pairing request." : null;
    }

    internal static bool UsableAddress(string? value)
    {
        if (!IPAddress.TryParse(value, out var ip) || ip.AddressFamily != AddressFamily.InterNetwork || ip.ToString() != value) return false;
        var b = ip.GetAddressBytes();
        return ip.Equals(IPAddress.Loopback) || b[0] is > 0 and < 224 and not 127;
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
