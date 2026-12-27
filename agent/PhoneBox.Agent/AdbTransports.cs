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
            var text = output.Trim();
            if (ok && text.Length > 0 && !text.Contains('\n') && text != "unknown") return new(text, false);
            var why = error.Trim();
            if (why.StartsWith("error:", StringComparison.OrdinalIgnoreCase)) why = why[6..].TrimStart();
            // "no devices found", "no emulators found", "no devices/emulators found"
            return new(null, !ok && why.StartsWith("no ", StringComparison.OrdinalIgnoreCase) && why.Contains("found", StringComparison.OrdinalIgnoreCase));
        }
    }

    private HashSet<string> _network = new(StringComparer.Ordinal);
    private string[] _asked = [];

    /// <summary>
    /// Those of <paramref name="serials"/> that may be used as what they look like. adb is asked only while one looks like a
    /// network connection, and again only when the list changed, <paramref name="changed"/> says that a device came or went,
    /// or the last answer left one out.
    /// </summary>
    /// <param name="ask">Runs <c>adb -d get-serialno</c> or <c>adb -e get-serialno</c>.</param>
    internal async Task<string[]> Filter(string[] serials, bool changed, Func<string, Task<Kind>> ask)
    {
        var looks = serials.Where(AgentConfig.IsNetworkSerial).ToArray();
        if (looks.Length == 0) { _network.Clear(); _asked = []; return serials; }
        if (changed || looks.Any(s => !_network.Contains(s)) || !serials.SequenceEqual(_asked, StringComparer.Ordinal))
        {
            _network = await Network(looks, ask);
            _asked = serials;
        }
        return [.. serials.Where(s => !AgentConfig.IsNetworkSerial(s) || _network.Contains(s))];
    }

    private async Task<HashSet<string>> Network(string[] looks, Func<string, Task<Kind>> ask)
    {
        var usb = await ask("-d");
        if (usb.None) return [.. looks];
        if (usb.Only is { } cable) return [.. looks.Where(s => s != cable)];
        var tcp = await ask("-e");
        if (tcp.None) return [];
        if (tcp.Only is { } net) return [.. looks.Where(s => s == net)];
        // several of both: one that was a network connection and never left the list still is
        return [.. looks.Where(s => _network.Contains(s) && _asked.Contains(s, StringComparer.Ordinal))];
    }
}
