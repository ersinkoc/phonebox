using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

/// <param name="Onboard">The mouse runs from its onboard profile: DPI changes would be ignored, so they are not sent.</param>
public sealed record MouseDpi(string Name, int Dpi, int DefaultDpi, int Min, int Max, IReadOnlyList<int> Presets, bool Onboard, string? Error);

/// <summary>
/// DPI of a Logitech mouse behind a receiver, over HID++ 2.0 ADJUSTABLE_DPI (0x2201). Setting the DPI changes only the
/// mouse's working value (RAM): the onboard profiles in its memory are never written. When the mouse is in onboard-profile
/// mode (ONBOARD_PROFILES 0x8100 reports mode 1) the DPI is shown but not changed: switch the profile mode in G HUB.
/// </summary>
public sealed partial class BatteryMonitor
{
    internal const ushort HidppFeatureAdjustableDpi = 0x2201;
    internal const ushort HidppFeatureOnboardProfiles = 0x8100;

    /// <summary>getSensorDpiList: big-endian values; one with the top bits 0xE000 is the step between its neighbours.</summary>
    internal static (int Min, int Max, int Step, List<int> Values) ParseDpiList(ReadOnlySpan<byte> p)
    {
        var values = new List<int>(); int step = 0;
        for (int i = 1; i + 1 < p.Length; i += 2)
        {
            var v = (p[i] << 8) | p[i + 1];
            if (v == 0) break;
            if ((v & 0xE000) == 0xE000) { step = v & 0x1FFF; continue; }
            values.Add(v);
        }
        if (values.Count == 0) return (0, 0, 0, values);
        return (values.Min(), values.Max(), step, values);
    }

    /// <summary>The widget's presets ("400, 800, 1600") within what the sensor supports; defaults when none fit.</summary>
    internal static List<int> DpiPresets(string? option, int min, int max)
    {
        var wanted = (option ?? "").Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s, out var v) ? v : 0).Where(v => v > 0).ToList();
        if (wanted.Count == 0) wanted = [400, 800, 1600, 3200];
        return wanted.Where(v => min == 0 || (v >= min && v <= max)).Distinct().Take(8).ToList();
    }

#if WINDOWS
    private static readonly SemaphoreSlim HidppGate = new(1, 1);

    /// <summary>Reads (and with <paramref name="setTo"/> sets) the DPI of the first Logitech mouse that answers.</summary>
    public static async Task<MouseDpi?> MouseDpiAsync(int? setTo, string? presetOption)
    {
        await HidppGate.WaitAsync();
        try { return await Task.Run(() => MouseDpiCore(setTo, presetOption)); }
        finally { HidppGate.Release(); }
    }

    private static MouseDpi? MouseDpiCore(int? setTo, string? presetOption)
    {
        var deadline = Environment.TickCount64 + 3000;
        foreach (var (longPath, shortPath) in FindLogitechReceivers())
        {
            using var longHandle = CreateFileW(longPath, 0xC0000000u, 3, IntPtr.Zero, 3, 0x40000000u, IntPtr.Zero);
            if (longHandle.IsInvalid) continue;
            using var shortHandle = shortPath is null ? null : CreateFileW(shortPath, 0x80000000u, 3, IntPtr.Zero, 3, 0x40000000u, IntPtr.Zero);
            var channel = new HidppChannel(longHandle, shortHandle is { IsInvalid: false } ? shortHandle : null, deadline);
            for (byte device = 1; device <= HidppMaxDeviceIndex && Environment.TickCount64 < deadline; device++)
            {
                if (channel.FeatureIndex(device, HidppFeatureAdjustableDpi) is not { } dpiIndex) continue;
                var onboard = channel.FeatureIndex(device, HidppFeatureOnboardProfiles) is { } ob
                              && channel.Ask(device, ob, 2) is { Length: > 0 } mode && mode[0] == 1;
                (int Min, int Max, int Step, List<int> Values) list = channel.Ask(device, dpiIndex, 1, 0) is { } l ? ParseDpiList(l) : (0, 0, 0, new List<int>());
                string? error = null;
                if (setTo is { } dpi)
                {
                    if (onboard) error = "The mouse uses its onboard profile: switch G HUB's profile mode to change DPI from here";
                    else if (list.Min > 0 && (dpi < list.Min || dpi > list.Max)) error = $"Choose {list.Min}-{list.Max} DPI";
                    else if (channel.Ask(device, dpiIndex, 3, 0, (byte)(dpi >> 8), (byte)dpi) is null) error = "The mouse did not take the DPI";
                }
                if (channel.Ask(device, dpiIndex, 2, 0) is not { Length: >= 5 } cur) continue;
                var (name, _) = ReadLogitechName(channel, device);
                return new MouseDpi(name, (cur[1] << 8) | cur[2], (cur[3] << 8) | cur[4], list.Min, list.Max,
                    DpiPresets(presetOption, list.Min, list.Max), onboard, error);
            }
        }
        return null;
    }

    /// <summary>Each Logitech receiver's HID++ long (FF00/0002) and short (FF00/0001) collection paths.</summary>
    private static List<(string Long, string? Short)> FindLogitechReceivers()
    {
        var receivers = new Dictionary<string, (string? Long, string? Short)>(StringComparer.OrdinalIgnoreCase);
        var guid = HidInterfaceGuid;
        var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x02 | 0x10);
        if (set == IntPtr.Zero || set == new IntPtr(-1)) return [];
        try
        {
            var ifData = new SP_DEVICE_INTERFACE_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
            var devData = new SP_DEVINFO_DATA { cbSize = (uint)Marshal.SizeOf<SP_DEVINFO_DATA>() };
            for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref guid, i, ref ifData); i++)
            {
                SetupDiGetDeviceInterfaceDetailW(set, ref ifData, IntPtr.Zero, 0, out var req, IntPtr.Zero);
                if (req == 0) continue;
                var mem = Marshal.AllocHGlobal((int)req);
                try
                {
                    Marshal.WriteInt32(mem, IntPtr.Size == 8 ? 8 : 6);
                    if (!SetupDiGetDeviceInterfaceDetailW(set, ref ifData, mem, req, out _, ref devData)) continue;
                    var path = Marshal.PtrToStringUni(IntPtr.Add(mem, 4));
                    if (string.IsNullOrEmpty(path) || !path.Contains("vid_046d", StringComparison.OrdinalIgnoreCase)) continue;
                    using var handle = CreateFileW(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                    if (handle.IsInvalid || !TryGetHidCaps(handle, out var caps) || caps.UsagePage != 0xFF00) continue;
                    var receiver = GetPhysicalDeviceId(path, devData.DevInst);
                    receivers.TryGetValue(receiver, out var paths);
                    if (caps.Usage == 0x0002 && caps.OutputReportByteLength == HidppLongLength) paths.Long = path;
                    else if (caps.Usage == 0x0001 && caps.InputReportByteLength == HidppShortLength) paths.Short = path;
                    else continue;
                    receivers[receiver] = paths;
                }
                finally { Marshal.FreeHGlobal(mem); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
        return receivers.Values.Where(r => r.Long is not null).Select(r => (r.Long!, r.Short)).ToList();
    }
#endif
}
