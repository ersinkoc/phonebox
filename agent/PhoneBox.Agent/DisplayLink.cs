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
    private volatile string? _denied; // a port the display may be on that this user may not open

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

    private const string EspressifVendor = "303a";

    /// <summary>
    /// Serial ports that could be a display. macOS: USB serial devices (<c>cu.usbmodem*</c>). Linux: <c>ttyACM*</c> ports whose USB
    /// vendor is Espressif (or that do not say). Windows: the COM ports of Espressif USB devices that are plugged in now.
    /// A board with its own USB-to-serial chip (CP210x, CH340) is not found this way: set its port in Settings.
    /// </summary>
    internal static IEnumerable<string> Candidates(Func<string, string, string[]>? list = null, Func<string, string?>? sysfsVendor = null,
        Func<IEnumerable<string>>? windowsPorts = null)
    {
        list ??= (dir, pattern) => Directory.Exists(dir) ? Directory.GetFiles(dir, pattern) : [];
        if (OperatingSystem.IsWindows()) return (windowsPorts ?? EspressifComPorts)();
        if (OperatingSystem.IsMacOS()) return list("/dev", "cu.usbmodem*");
        sysfsVendor ??= ReadSysfsVendor;
        return list("/dev", "ttyACM*").Where(p => VendorAllows(sysfsVendor(Path.GetFileName(p))));
    }

    /// <summary>Whether a port with this USB vendor id (null: unknown) may be a display: Espressif's, or one that does not say.</summary>
    internal static bool VendorAllows(string? vendor) => string.IsNullOrWhiteSpace(vendor) || vendor.Trim().Equals(EspressifVendor, StringComparison.OrdinalIgnoreCase);

    // /sys/class/tty/ttyACM0/device is the USB interface; its parent is the USB device that holds idVendor
    private static string? ReadSysfsVendor(string tty)
    {
        try { return File.ReadAllText($"/sys/class/tty/{tty}/device/../idVendor"); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// From the registry's USB entries (each a key such as <c>VID_303A&amp;PID_1001&amp;MI_00</c> with a <c>PortName</c> under
    /// Device Parameters), the COM ports of Espressif devices that are present now: the registry keeps the ports of
    /// devices that were unplugged long ago.
    /// </summary>
    internal static IEnumerable<string> EspressifPorts(IEnumerable<(string Key, string? Port)> usbEntries, IEnumerable<string> present)
    {
        var now = new HashSet<string>(present, StringComparer.OrdinalIgnoreCase);
        return usbEntries.Where(e => e.Key.StartsWith("VID_" + EspressifVendor + "&", StringComparison.OrdinalIgnoreCase) && e.Port is { Length: > 0 } && now.Contains(e.Port))
            .Select(e => e.Port!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static IEnumerable<string> EspressifComPorts()
    {
        var entries = new List<(string, string?)>();
        try
        {
            using var usb = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB");
            foreach (var device in usb?.GetSubKeyNames() ?? [])
            {
                using var dev = usb!.OpenSubKey(device);
                foreach (var instance in dev?.GetSubKeyNames() ?? [])
                {
                    using var parameters = dev!.OpenSubKey(instance + @"\Device Parameters");
                    entries.Add((device, parameters?.GetValue("PortName") as string));
                }
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return EspressifPorts(entries, SerialPort.GetPortNames());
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
                if (port is null)
                {
                    if (_denied is { } d) _status = DeniedMessage(d);
                    await Task.Delay(3000, stop);
                    continue;
                }
                _status = $"connected on {port}";
                log.LogInformation("desk display: connected on {Port}", port);
                await SendAsync(port, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (UnauthorizedAccessException)
            {
                _status = DeniedMessage(config.Get().DeskDisplay.Port ?? "the port");
                await Task.Delay(3000, stop);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException)
            {
                _status = "lost the display; trying again";
                log.LogInformation("desk display: {Reason}", ex.Message);
                await Task.Delay(3000, stop);
            }
        }
    }

    // On Linux a serial port belongs to the dialout (Debian, Ubuntu, Fedora) or uucp (Arch) group.
    private static string DeniedMessage(string port) => OperatingSystem.IsLinux()
        ? $"may not open {port}: add yourself to the dialout (or uucp) group, then sign in again"
        : $"may not open {port}: another program may be using it";

    private async Task<string?> FindAsync(CancellationToken stop)
    {
        _denied = null;
        foreach (var name in Candidates())
        {
            if (stop.IsCancellationRequested || !config.Get().DeskDisplay.Enabled) return null;
            if (await Task.Run(() => Probe(name), stop)) return name;
        }
        return null;
    }

    // Opens one port and waits a few seconds for the display's hello (it says it about once a second until it is spoken to).
    private bool Probe(string name)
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
        catch (UnauthorizedAccessException) { _denied = name; }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException) { }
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
