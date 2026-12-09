using System.IO.Ports;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// Keeps a desk display (an ESP32-S3 screen) up to date over USB serial. With Settings › Desk display on, it finds the
/// display, sends it the summary from <see cref="DisplayFeed"/> as one line of JSON whenever that changes (and every few
/// seconds otherwise, so the screen knows the computer is still there), and starts again if the cable is pulled.
/// <para>
/// Nothing leaves this computer and nothing comes in: the display only listens, the port is opened only if it is the one
/// set in Settings or if it says <c>{"t":"hello","app":"phonebox-display"}</c> on connecting, and there is no key because
/// there is no network path to protect.
/// </para>
/// </summary>
public sealed class DisplayLink(ConfigStore config, ApprovalStore approvals, SessionMonitor sessions, QuotaMonitor quotas,
    SystemMonitor monitor, PushStore push, ILogger<DisplayLink> log) : BackgroundService
{
    private const int Baud = 115200; // ignored by a USB serial port, but a value is needed
    private static readonly TimeSpan Keepalive = TimeSpan.FromSeconds(5), ProbeFor = TimeSpan.FromSeconds(4);

    private volatile string _status = "off";

    /// <summary>What Settings shows: off, looking, or connected (with the port), or why not.</summary>
    public string Status => _status;

    /// <summary>The frame the display would get now, for the preview in Settings (the saved settings, live data).</summary>
    public string PreviewFrame() => JsonSerializer.Serialize(DisplayFeed.Build(Environment.MachineName, approvals.Snapshot(), sessions.Snapshot(),
        quotas.Snapshot(), monitor.Read(), push.Since(0), config.Get().DeskDisplay), new JsonSerializerOptions(JsonSerializerDefaults.Web));

    /// <summary>The frame as one line: "now" first, then the summary's own fields. <paramref name="body"/> is a JSON object.</summary>
    internal static string FrameLine(long nowMs, string body) => $"{{\"now\":{nowMs},{body[1..]}\n";

    /// <summary>Whether a line from a port is the display saying who it is.</summary>
    internal static bool IsHello(string line)
    {
        line = line.Trim();
        if (line.Length is < 10 or > 200 || line[0] != '{') return false;
        try
        {
            using var d = JsonDocument.Parse(line);
            return d.RootElement.ValueKind == JsonValueKind.Object
                && d.RootElement.TryGetProperty("t", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == "hello"
                && d.RootElement.TryGetProperty("app", out var app) && app.ValueKind == JsonValueKind.String && app.GetString() == "phonebox-display";
        }
        catch (JsonException) { return false; }
    }

    /// <summary>Serial ports that could be a display: USB serial devices on macOS and Linux, any COM port on Windows.</summary>
    internal static IEnumerable<string> Candidates(Func<string, string, string[]>? list = null)
    {
        list ??= (dir, pattern) => Directory.Exists(dir) ? Directory.GetFiles(dir, pattern) : [];
        if (OperatingSystem.IsWindows()) return SerialPort.GetPortNames();
        return OperatingSystem.IsMacOS() ? list("/dev", "cu.usbmodem*") : list("/dev", "ttyACM*");
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var cfg = config.Get().DeskDisplay;
                if (!cfg.Enabled) { _status = "off"; await Task.Delay(2000, stop); continue; }
                _status = "looking for the display";
                var port = cfg.Port ?? await FindAsync(stop);
                if (port is null) { await Task.Delay(3000, stop); continue; }
                _status = $"connected on {port}";
                log.LogInformation("desk display: connected on {Port}", port);
                await SendAsync(port, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or TimeoutException)
            {
                _status = "lost the display; trying again";
                log.LogInformation("desk display: {Reason}", ex.Message);
                await Task.Delay(3000, stop);
            }
        }
    }

    private async Task<string?> FindAsync(CancellationToken stop)
    {
        foreach (var name in Candidates())
        {
            if (stop.IsCancellationRequested || !config.Get().DeskDisplay.Enabled) return null;
            if (await Task.Run(() => Probe(name), stop)) return name;
        }
        return null;
    }

    // Opens one port and waits a few seconds for the display's hello (it says it about once a second until it is spoken to).
    private static bool Probe(string name)
    {
        try
        {
            using var sp = Open(name);
            sp.ReadTimeout = 500;
            var end = DateTime.UtcNow + ProbeFor;
            while (DateTime.UtcNow < end)
            {
                try { if (IsHello(sp.ReadLine())) return true; }
                catch (TimeoutException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException) { }
        return false;
    }

    private static SerialPort Open(string name)
    {
        // no DTR or RTS: on an ESP32-S3 they are the reset and boot lines
        var sp = new SerialPort(name, Baud) { DtrEnable = false, RtsEnable = false, WriteTimeout = 2000, NewLine = "\n" };
        sp.Open();
        return sp;
    }

    private async Task SendAsync(string name, CancellationToken stop)
    {
        using var sp = Open(name);
        using var wake = new SemaphoreSlim(0);
        void Poke() { try { wake.Release(); } catch (ObjectDisposedException) { } }
        push.Emitted += Poke;
        StateSignal.Changed += Poke;
        try
        {
            string last = "";
            var lastWrite = DateTime.MinValue;
            while (!stop.IsCancellationRequested)
            {
                var cfg = config.Get().DeskDisplay;
                if (!cfg.Enabled || (cfg.Port is { } p && p != name)) return; // switched off, or pointed at another port
                var body = JsonSerializer.Serialize(DisplayFeed.Build(Environment.MachineName, approvals.Snapshot(), sessions.Snapshot(),
                    quotas.Snapshot(), monitor.Read(), push.Since(0), cfg), new JsonSerializerOptions(JsonSerializerDefaults.Web));
                if (body != last || DateTime.UtcNow - lastWrite >= Keepalive)
                {
                    var bytes = Encoding.UTF8.GetBytes(FrameLine(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), body));
                    await sp.BaseStream.WriteAsync(bytes, stop);
                    await sp.BaseStream.FlushAsync(stop);
                    last = body;
                    lastWrite = DateTime.UtcNow;
                }
                sp.DiscardInBuffer(); // the display's own log lines are not for us; do not let them pile up
                await wake.WaitAsync(TimeSpan.FromMilliseconds(500), stop);
            }
        }
        finally
        {
            push.Emitted -= Poke;
            StateSignal.Changed -= Poke;
        }
    }
}
