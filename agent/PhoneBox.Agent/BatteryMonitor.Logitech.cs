using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PhoneBox.Agent;

/// <summary>
/// Logitech wireless devices behind a USB receiver (LIGHTSPEED, Unifying, Bolt) on Windows, read over HID++ 2.0 the
/// way Solaar does on Linux. Requests go out as long reports (ID 0x11, 20 bytes) on the receiver's FF00/0002
/// collection; answers come back there, and errors for a device that is off or asleep come back as short HID++ 1.0
/// reports (ID 0x10) on FF00/0001. G HUB and Options+ can stay open: HID++ requests carry a software ID, so their
/// answers are told apart.
/// </summary>
public sealed partial class BatteryMonitor
{
    internal const int LogitechVendorId = 0x046D;
    internal const byte HidppShortId = 0x10;
    internal const byte HidppLongId = 0x11;
    internal const int HidppShortLength = 7;
    internal const int HidppLongLength = 20;
    internal const byte HidppSoftwareId = 0x0A;
    internal const ushort HidppFeatureDeviceName = 0x0005;
    internal const ushort HidppFeatureBatteryStatus = 0x1000;
    internal const ushort HidppFeatureBatteryVoltage = 0x1001;
    internal const ushort HidppFeatureUnifiedBattery = 0x1004;
    // A receiver has at most six paired devices (indexes 1-6).
    internal const int HidppMaxDeviceIndex = 6;
    internal const int HidppReplyTimeoutMs = 150;
    private const long LogitechTotalBudgetMs = 2500;

    internal static byte[] BuildHidppRequest(byte device, byte featureIndex, byte function, params byte[] parameters)
    {
        var buf = new byte[HidppLongLength];
        buf[0] = HidppLongId;
        buf[1] = device;
        buf[2] = featureIndex;
        buf[3] = (byte)((function << 4) | HidppSoftwareId);
        parameters.AsSpan(0, Math.Min(parameters.Length, HidppLongLength - 4)).CopyTo(buf.AsSpan(4));
        return buf;
    }

    internal enum HidppMatch { Other, Answer, Error }

    /// <summary>Whether a report answers the request (device, feature index, function and our software ID).</summary>
    internal static HidppMatch MatchHidppReply(ReadOnlySpan<byte> report, byte device, byte featureIndex, byte function)
    {
        if (report.Length < 5 || report[1] != device) return HidppMatch.Other;
        var fnSw = (byte)((function << 4) | HidppSoftwareId);
        // HID++ 1.0 error (device off, asleep or not paired): 10 dev 8F feat fn|sw code
        if (report[0] == HidppShortId && report[2] == 0x8F && report[3] == featureIndex && report[4] == fnSw) return HidppMatch.Error;
        if (report[0] != HidppLongId) return HidppMatch.Other;
        // HID++ 2.0 error: 11 dev FF feat fn|sw code
        if (report[2] == 0xFF && report[3] == featureIndex && report[4] == fnSw) return HidppMatch.Error;
        return report[2] == featureIndex && report[3] == fnSw ? HidppMatch.Answer : HidppMatch.Other;
    }

    /// <summary>UNIFIED_BATTERY (0x1004) getStatus: p[0] percent, p[2] charging state (1, 2 charging; 3 full).</summary>
    internal static (int Level, bool Charging)? ParseUnifiedBattery(ReadOnlySpan<byte> p)
    {
        if (p.Length < 3 || p[0] > 100) return null;
        // devices without a percentage report 0 and only a coarse level in p[1]: full, good, low, critical
        int level = p[0];
        if (level == 0)
            level = (p[1] & 0x08) != 0 ? 100 : (p[1] & 0x04) != 0 ? 50 : (p[1] & 0x02) != 0 ? 20 : (p[1] & 0x01) != 0 ? 5 : -1;
        if (level < 0) return null;
        return (level, p[2] is 1 or 2);
    }

    /// <summary>BATTERY_STATUS (0x1000) getLevelStatus: p[0] percent, p[2] status (1 recharging, 2 almost full, 3 full).</summary>
    internal static (int Level, bool Charging)? ParseBatteryStatus(ReadOnlySpan<byte> p)
    {
        if (p.Length < 3 || p[0] is 0 or > 100) return null;
        return (p[0], p[2] is 1 or 2);
    }

    /// <summary>BATTERY_VOLTAGE (0x1001) getBatteryInfo: p[0..1] millivolts big-endian, p[2] bit 7 external power.</summary>
    internal static (int Level, bool Charging)? ParseBatteryVoltage(ReadOnlySpan<byte> p)
    {
        if (p.Length < 3) return null;
        var millivolts = (p[0] << 8) | p[1];
        if (millivolts == 0) return null;
        return (PercentFromMillivolts(millivolts), (p[2] & 0x80) != 0);
    }

    // Solaar's discharge curve for Logitech's Li-ion cells (millivolts, percent), highest first.
    private static readonly (int Mv, int Pct)[] LogitechVoltageCurve =
    [
        (4186, 100), (4067, 90), (3989, 80), (3922, 70), (3859, 60), (3811, 50), (3778, 40),
        (3751, 30), (3717, 20), (3671, 10), (3646, 5), (3579, 2), (3500, 0),
    ];

    internal static int PercentFromMillivolts(int millivolts)
    {
        if (millivolts >= LogitechVoltageCurve[0].Mv) return 100;
        for (int i = 1; i < LogitechVoltageCurve.Length; i++)
        {
            var (mv, pct) = LogitechVoltageCurve[i];
            if (millivolts < mv) continue;
            var (hiMv, hiPct) = LogitechVoltageCurve[i - 1];
            return (int)Math.Round(pct + (double)(millivolts - mv) * (hiPct - pct) / (hiMv - mv));
        }
        return 0;
    }

    /// <summary>DEVICE_NAME (0x0005) getDeviceType: 0 keyboard, 3 mouse, 4 trackpad, 5 trackball, 8 headset, ...</summary>
    internal static string LogitechKindFromType(int type) => type switch
    {
        0 or 2 => "keyboard",
        3 or 4 or 5 => "mouse",
        8 => "headphones",
        1 or 6 => "other",
        _ => "mouse",
    };

    internal static bool IsGenericHidProductName(string name)
        => name.Equals("Hid Interface", StringComparison.OrdinalIgnoreCase)
           || name.Equals("USB Receiver", StringComparison.OrdinalIgnoreCase)
           || name.Equals("USB Input Device", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A wireless mouse sleeps seconds after it stops moving and then answers nothing, so a reading taken while it was
    /// awake is kept for <paramref name="holdMs"/> when a later scan misses it. Returns the devices to show and the
    /// updated memory (name → reading and when it was taken).
    /// </summary>
    internal static (List<DeviceBattery> Shown, Dictionary<string, (DeviceBattery Battery, long At)> Seen) HoldRecentReadings(
        IReadOnlyDictionary<string, (DeviceBattery Battery, long At)> seen, IEnumerable<DeviceBattery> current, long now, long holdMs)
    {
        var next = new Dictionary<string, (DeviceBattery Battery, long At)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, entry) in seen)
            if (now - entry.At < holdMs) next[name] = entry;
        foreach (var device in current) next[device.Name] = (device, now);
        return (next.Values.Select(e => e.Battery).ToList(), next);
    }

    /// <summary>How long a Logitech reading stays shown after the device stops answering (it sleeps while still).</summary>
    internal const long LogitechHoldMs = 15 * 60_000;

#if WINDOWS
    private sealed class HidppChannel(SafeFileHandle longHandle, SafeFileHandle? shortHandle, long deadline)
    {
        /// <summary>Sends a request and waits for its answer; null when the device does not answer or reports an error.</summary>
        public byte[]? Ask(byte device, byte featureIndex, byte function, params byte[] parameters)
        {
            if (Environment.TickCount64 >= deadline) return null;
            var request = BuildHidppRequest(device, featureIndex, function, parameters);
            if (PaOverlappedIo(isWrite: true, longHandle, request, HidppReplyTimeoutMs) != request.Length) return null;
            var until = Math.Min(deadline, Environment.TickCount64 + HidppReplyTimeoutMs);
            while (Environment.TickCount64 < until)
            {
                foreach (var (handle, length) in new[] { (longHandle, HidppLongLength), (shortHandle, HidppShortLength) })
                {
                    if (handle is null) continue;
                    var buf = new byte[length];
                    var read = PaOverlappedIo(isWrite: false, handle, buf, 20);
                    if (read == -2) return null;
                    if (read <= 0) continue;
                    switch (MatchHidppReply(buf.AsSpan(0, read), device, featureIndex, function))
                    {
                        case HidppMatch.Answer: return buf[4..];
                        case HidppMatch.Error: return null;
                    }
                }
            }
            return null;
        }

        public byte? FeatureIndex(byte device, ushort feature)
        {
            var p = Ask(device, 0, 0, (byte)(feature >> 8), (byte)feature);
            return p is { Length: > 0 } && p[0] != 0 ? p[0] : null;
        }
    }

    private static (List<DeviceBattery> Devices, string? Error) WindowsLogitech()
    {
        var found = new List<DeviceBattery>();
        string? lastError = null;
        var deadline = Environment.TickCount64 + LogitechTotalBudgetMs;
        // receiver (parent USB device) -> its HID++ long and short collection paths
        var receivers = new Dictionary<string, (string? Long, string? Short)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var guid = HidInterfaceGuid;
            var set = SetupDiGetClassDevs(ref guid, IntPtr.Zero, IntPtr.Zero, 0x02 | 0x10);
            if (set == IntPtr.Zero || set == new IntPtr(-1)) return ([], null);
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
                    catch (Exception ex) { lastError ??= ex.Message; }
                    finally { Marshal.FreeHGlobal(mem); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }

            foreach (var (longPath, shortPath) in receivers.Values)
            {
                if (longPath is null || Environment.TickCount64 >= deadline) continue;
                try { found.AddRange(ReadLogitechReceiver(longPath, shortPath, deadline)); }
                catch (Exception ex) { lastError ??= ex.Message; }
            }
        }
        catch (Exception ex) { lastError ??= ex.Message; }
        return (found, lastError);
    }

    private static List<DeviceBattery> ReadLogitechReceiver(string longPath, string? shortPath, long deadline)
    {
        var found = new List<DeviceBattery>();
        // GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, FILE_FLAG_OVERLAPPED
        using var longHandle = CreateFileW(longPath, 0xC0000000u, 3, IntPtr.Zero, 3, 0x40000000u, IntPtr.Zero);
        if (longHandle.IsInvalid) return found;
        using var shortHandle = shortPath is null ? null : CreateFileW(shortPath, 0x80000000u, 3, IntPtr.Zero, 3, 0x40000000u, IntPtr.Zero);
        var channel = new HidppChannel(longHandle, shortHandle is { IsInvalid: false } ? shortHandle : null, deadline);

        for (byte device = 1; device <= HidppMaxDeviceIndex && Environment.TickCount64 < deadline; device++)
        {
            (int Level, bool Charging)? battery = null;
            if (channel.FeatureIndex(device, HidppFeatureUnifiedBattery) is { } unified)
            {
                if (channel.Ask(device, unified, 1) is { } p) battery = ParseUnifiedBattery(p);
            }
            else if (channel.FeatureIndex(device, HidppFeatureBatteryStatus) is { } status)
            {
                if (channel.Ask(device, status, 0) is { } p) battery = ParseBatteryStatus(p);
            }
            else if (channel.FeatureIndex(device, HidppFeatureBatteryVoltage) is { } voltage)
            {
                if (channel.Ask(device, voltage, 0) is { } p) battery = ParseBatteryVoltage(p);
            }
            if (battery is not { } b) continue;

            var (name, kind) = ReadLogitechName(channel, device);
            found.Add(new DeviceBattery(name, b.Level, kind, b.Charging));
        }
        return found;
    }

    private static (string Name, string Kind) ReadLogitechName(HidppChannel channel, byte device)
    {
        string name = "Logitech wireless device";
        string kind = "mouse";
        if (channel.FeatureIndex(device, HidppFeatureDeviceName) is not { } index) return (name, kind);
        if (channel.Ask(device, index, 0) is { Length: > 0 } count && count[0] is > 0 and <= 64)
        {
            var sb = new StringBuilder();
            while (sb.Length < count[0])
            {
                if (channel.Ask(device, index, 1, (byte)sb.Length) is not { } chunk) break;
                var text = Encoding.UTF8.GetString(chunk).TrimEnd('\0');
                if (text.Length == 0) break;
                sb.Append(text);
            }
            var read = sb.ToString(0, Math.Min(sb.Length, count[0])).Trim();
            if (read.Length > 0) name = read.StartsWith("Logitech", StringComparison.OrdinalIgnoreCase) ? read : "Logitech " + read;
        }
        if (channel.Ask(device, index, 2) is { Length: > 0 } type) kind = LogitechKindFromType(type[0]);
        return (name, kind);
    }
#endif
}
