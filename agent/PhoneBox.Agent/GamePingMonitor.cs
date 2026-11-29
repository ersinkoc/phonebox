using System.Net.NetworkInformation;

namespace PhoneBox.Agent;

/// <param name="Spike">The last reply was well above the recent average, or over the widget's warning limit.</param>
public sealed record GamePingHost(string Host, double? Ms, double? AvgMs, double? JitterMs, double LossPct, bool Spike);

/// <summary>
/// Game server ping widget: pings the hosts listed in the "Game server ping" widgets on enabled pages every 2 s and
/// reports the latest round trip, the average, the jitter and the loss over the last minute. Nothing is pinged while no
/// such widget is on an enabled page, or while no phone asked for the readings in the last 2 minutes.
/// </summary>
public sealed class GamePingMonitor(ConfigStore config) : BackgroundService
{
    internal const int Window = 30;
    internal const int MaxHosts = 6;
    private readonly Dictionary<string, Queue<double?>> _samples = new(StringComparer.OrdinalIgnoreCase);
    private volatile IReadOnlyList<GamePingHost> _snap = [];
    private long _askedAt = long.MinValue / 2; // "never", far enough back that now minus it cannot overflow

    public IReadOnlyList<GamePingHost> Snapshot()
    {
        Interlocked.Exchange(ref _askedAt, Environment.TickCount64);
        return _snap;
    }

    /// <summary>The hosts of every Game server ping widget on an enabled page ("eu.server.net, 1.2.3.4" or one per line).</summary>
    internal static List<string> HostsFrom(IEnumerable<string?> options)
    {
        var hosts = new List<string>();
        foreach (var option in options)
            foreach (var raw in (option ?? "").Split([',', '\n', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var host = raw.Contains(':') && !raw.Contains("::") ? raw[..raw.LastIndexOf(':')] : raw; // a "host:port" keeps the host
                if (host.Length is 0 or > 253 || host.Any(ch => ch <= ' ' || ch > '~')) continue;
                if (!hosts.Contains(host, StringComparer.OrdinalIgnoreCase)) hosts.Add(host);
                if (hosts.Count >= MaxHosts) return hosts;
            }
        return hosts;
    }

    /// <summary>Average, jitter (mean change between consecutive replies), loss and whether the last reply is a spike.</summary>
    internal static GamePingHost Stats(string host, IReadOnlyList<double?> samples, double warnMs)
    {
        var ok = samples.Where(s => s is not null).Select(s => s!.Value).ToList();
        double? avg = ok.Count > 0 ? Math.Round(ok.Average(), 1) : null;
        double? jitter = ok.Count > 1 ? Math.Round(ok.Zip(ok.Skip(1), (a, b) => Math.Abs(b - a)).Average(), 1) : null;
        var loss = samples.Count == 0 ? 0 : Math.Round(100.0 * (samples.Count - ok.Count) / samples.Count, 1);
        var last = samples.Count > 0 ? samples[^1] : null;
        var spike = last is null && samples.Count > 0
                    || last is { } ms && (ms >= warnMs || (avg is { } a && ok.Count >= 5 && ms > a * 1.5 + 20));
        return new GamePingHost(host, last, avg, jitter, loss, spike);
    }

    private (List<string> Hosts, double WarnMs) Wanted()
    {
        var widgets = config.Get().Widgets(enabledPagesOnly: true).Where(w => w.Type == "game-ping").ToList();
        var warn = widgets.Select(w => w.Int("warn")).FirstOrDefault(v => v is > 0) ?? 80;
        return (HostsFrom(widgets.Select(w => w.Str("hosts"))), warn);
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var (hosts, warn) = Wanted();
            var asked = Environment.TickCount64 - Interlocked.Read(ref _askedAt) < 120_000;
            foreach (var gone in _samples.Keys.Where(k => !hosts.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList()) _samples.Remove(gone);
            if (hosts.Count > 0 && asked)
            {
                var replies = await Task.WhenAll(hosts.Select(PingOnce));
                var snap = new List<GamePingHost>();
                for (int i = 0; i < hosts.Count; i++)
                {
                    if (!_samples.TryGetValue(hosts[i], out var q)) _samples[hosts[i]] = q = new Queue<double?>();
                    q.Enqueue(replies[i]);
                    while (q.Count > Window) q.Dequeue();
                    snap.Add(Stats(hosts[i], q.ToList(), warn));
                }
                _snap = snap;
            }
            else if (hosts.Count == 0) _snap = [];
            await Task.Delay(2000, ct);
        }
    }

    private static async Task<double?> PingOnce(string host)
    {
        try
        {
            using var ping = new Ping();
            var r = await ping.SendPingAsync(host, 1500);
            return r.Status == IPStatus.Success ? r.RoundtripTime : null;
        }
        catch { return null; }
    }
}
