namespace PhoneBox.Agent;

// A bridge phone's voluntary report is for display only. It must never feed ChargeGuard.
internal sealed class BridgeBatteries
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (DeviceBattery Reading, long At)> _reports = [];
    // Android's periodic job can be deferred. Allow three 15-minute intervals before dropping a reading.
    internal const long LifetimeMs = 45 * 60 * 1000;

    internal void Report(string id, DeviceBattery? reading, long now)
    {
        lock (_gate)
        {
            _reports.Remove(id);
            if (reading is null) return;
            // Bound memory even if a paired client keeps changing its device header.
            if (_reports.Count >= 64) _reports.Remove(_reports.MinBy(pair => pair.Value.At).Key);
            _reports[id] = (reading.IdentifiedBy("bridge", id), now);
        }
    }

    internal DeviceBattery[] Snapshot(string? viewer, long now)
    {
        lock (_gate)
        {
            if (_reports.Count == 0) return [];
            foreach (var id in _reports.Where(p => now - p.Value.At >= LifetimeMs).Select(p => p.Key).ToArray())
                _reports.Remove(id);
            return _reports.Where(p => p.Key != viewer).OrderBy(p => p.Key, StringComparer.Ordinal)
                .Select(p => p.Value.Reading).ToArray();
        }
    }
}
