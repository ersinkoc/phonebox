namespace PhoneBox.Agent;

/// <summary>
/// Which of the serials that look like a network connection (<see cref="AgentConfig.IsNetworkSerial"/>) are one. A phone on
/// the cable reports its own serial, and nothing keeps that from reading "192.168.1.20:5555"; network connections are not
/// asked about in <see cref="UsbTrust"/>. adb knows how it reached each device, but <c>adb devices -l</c> does not say so on
/// Windows, so it is asked by kind: <c>-d get-serialno</c> names the only device on USB, <c>-e</c> the only one over TCP,
/// and both say when there is none or more than one. What stays unclear is not used.
/// </summary>
internal sealed class AdbTransports
{
    /// <summary>What adb said about one kind: its only device's serial, that there is none, or neither (several, not ready).</summary>
    internal readonly record struct Kind(string? Only, bool None)
    {
        internal static Kind Parse(bool ok, string output, string error)
        {
            // only the line's end goes: a serial may have spaces of its own, and must not turn into another one here
            var text = output.EndsWith('\n') ? output[..^1] : output;
            if (text.EndsWith('\r')) text = text[..^1];
            if (ok && text.Length > 0 && !text.Contains('\n') && text != "unknown") return new(text, false);
            var why = error.Trim();
            if (why.StartsWith("error:", StringComparison.OrdinalIgnoreCase)) why = why[6..].TrimStart();
            // "no devices found", "no emulators found", "no devices/emulators found"
            return new(null, !ok && why.StartsWith("no ", StringComparison.OrdinalIgnoreCase) && why.Contains("found", StringComparison.OrdinalIgnoreCase));
        }
    }

    private Dictionary<string, string> _network = new(StringComparer.Ordinal); // confirmed, each with adb's number of its connection
    private string[] _asked = [];
    private volatile bool _forget;

    /// <summary>The adb server is another one now, or may be: it numbers its connections from 1 again, so no earlier answer counts.</summary>
    internal void Forget() => _forget = true;

    /// <summary>
    /// Those of <paramref name="serials"/> that may be used as what they look like. adb is asked only while one looks like a
    /// network connection, and again only when the list changed, <paramref name="changed"/> says that a device came or went,
    /// or the last answer left one out.
    /// </summary>
    /// <param name="ask">Runs <c>adb -d get-serialno</c> or <c>adb -e get-serialno</c>.</param>
    /// <param name="connections">adb's own number of each connection by serial (<see cref="ParseConnections"/>), or null when it
    /// did not answer. A device that is plugged in again has another one.</param>
    internal async Task<string[]> Filter(string[] serials, bool changed, Func<string, Task<Kind>> ask,
        Func<Task<IReadOnlyDictionary<string, string>?>> connections)
    {
        if (_forget) { _forget = false; _network.Clear(); _asked = []; }
        var looks = serials.Where(AgentConfig.IsNetworkSerial).ToArray();
        if (looks.Length == 0) { _network.Clear(); _asked = []; return serials; }
        if (changed || looks.Any(s => !_network.ContainsKey(s)) || !serials.SequenceEqual(_asked, StringComparer.Ordinal))
        {
            _network = await Network(serials, looks, ask, connections);
            _asked = serials;
        }
        return [.. serials.Where(s => !AgentConfig.IsNetworkSerial(s) || _network.ContainsKey(s))];
    }

    /// <summary>serial -> <c>transport_id</c> from <c>adb devices -l</c>; empty text for a device listed without one (adb before 28).
    /// adb writes it last; a line with two, or a first word on two lines, is not told apart from a device's own words and is left out.</summary>
    internal static Dictionary<string, string> ParseConnections(string listed)
    {
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        var unclear = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in listed.Split('\n').Skip(1))
        {
            var parts = line.Split((char[])[' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            var ids = parts.Count(x => x.StartsWith("transport_id:", StringComparison.Ordinal));
            var last = parts[^1].StartsWith("transport_id:", StringComparison.Ordinal) ? parts[^1]["transport_id:".Length..] : "";
            if (ids > 1 || (ids == 1 && last.Length == 0) || !found.TryAdd(parts[0], last)) unclear.Add(parts[0]);
        }
        foreach (var serial in unclear) found.Remove(serial);
        return found;
    }

    private async Task<Dictionary<string, string>> Network(string[] serials, string[] looks, Func<string, Task<Kind>> ask,
        Func<Task<IReadOnlyDictionary<string, string>?>> connections)
    {
        // an address and port or an mDNS name is plain text, and each connection is listed once
        looks = [.. looks.Where(s => s.All(c => c is > ' ' and < '\x7f') && serials.Count(x => x == s) == 1)];
        if (looks.Length == 0 || await connections() is not { } before) return new(StringComparer.Ordinal);
        var found = await Confirmed(serials, looks, before, ask);
        if (found.Length == 0 || await connections() is not { } after) return new(StringComparer.Ordinal);
        // the answers are about the devices of that moment: one that came or went meanwhile is asked about again next time
        return found.Where(s => before.TryGetValue(s, out var was) && after.TryGetValue(s, out var now) && was == now)
            .ToDictionary(s => s, s => after[s], StringComparer.Ordinal);
    }

    private async Task<string[]> Confirmed(string[] serials, string[] looks, IReadOnlyDictionary<string, string> connections, Func<string, Task<Kind>> ask)
    {
        var usb = await ask("-d");
        if (usb.None) return looks;
        // a name that is not in the list as it is says nothing about the ones that are
        if (usb.Only is { } cable && serials.Contains(cable, StringComparer.Ordinal)) return [.. looks.Where(s => s != cable)];
        var tcp = await ask("-e");
        if (tcp.None) return [];
        if (tcp.Only is { } net) return [.. looks.Where(s => s == net)];
        // several of both: one that was confirmed before still counts while it is the same connection
        return [.. looks.Where(s => _network.TryGetValue(s, out var was) && was.Length > 0 && connections.TryGetValue(s, out var now) && was == now)];
    }
}
