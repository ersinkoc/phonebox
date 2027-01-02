using System.Runtime.InteropServices;
using System.Text;

namespace PhoneBox.Agent;

internal sealed record MacDriveReading(string DriverKey, ulong ReadBytes, ulong WriteBytes);

/// <summary>
/// macOS disk read and write speed from IOKit's <c>IOBlockStorageDriver</c> statistics: resolves each volume's mount
/// point via <c>statfs</c> to its BSD device (<c>/dev/disk…</c>), walks parent entries in <c>IOService</c> to the
/// backing <c>IOBlockStorageDriver</c>(s), and sums their cumulative <c>Bytes (Read)</c> and <c>Bytes (Write)</c>.
/// </summary>
internal sealed class MacDiskRates(Func<string, MacDriveReading?>? readMount = null, Func<long>? clock = null) : DiskRates
{
    private const long MaxGapMs = 10_000;
    private const int MaxDepth = 32;
    private const int MaxVisited = 256;
    private const int ClockMonotonicRaw = 4; // CLOCK_MONOTONIC_RAW: monotonic and keeps advancing across macOS sleep

    // struct statfs with 64-bit inodes (only layout on arm64; statfs$INODE64 on x86_64):
    // f_mntfromname is char[1024] at byte offset 1112 of 2168 bytes.
    private const int StatfsSize = 2168;
    private const int MntFromNameOffset = 1112;
    private const int MntFromNameLength = 1024;

    private const uint Utf8 = 0x08000100; // kCFStringEncodingUTF8
    private static readonly nint SInt64 = 4; // kCFNumberSInt64Type

    private readonly Func<string, MacDriveReading?> _readMount = readMount ?? ReadMount;
    private readonly Func<long> _clock = clock ?? MonotonicMs;
    private readonly Dictionary<string, (MacDriveReading Reading, long AtMs)> _last = new(StringComparer.Ordinal);

    internal int TrackedCount => _last.Count;

    public override IReadOnlyDictionary<string, (double Read, double Write)>? Sample(IReadOnlyList<DiskInfo> disks)
    {
        var now = _clock();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        Dictionary<string, (double Read, double Write)>? rates = null;

        foreach (var d in disks)
        {
            var id = d.Id ?? SystemMonitor.DiskId(d.Name, false);
            if (!seen.Add(id)) continue;
            var mount = id.Length == 0 ? "/" : id;
            var cur = _readMount(mount);
            if (cur is null)
            {
                _last.Remove(id);
                continue;
            }
            if (_last.TryGetValue(id, out var prev)
                && Rate(prev.Reading, cur, now - prev.AtMs) is { } rate)
            {
                rates ??= new Dictionary<string, (double, double)>(StringComparer.Ordinal);
                rates[id] = rate;
            }
            _last[id] = (cur, now);
        }

        List<string>? stale = null;
        foreach (var key in _last.Keys)
            if (!seen.Contains(key)) (stale ??= []).Add(key);
        if (stale is not null)
            foreach (var key in stale) _last.Remove(key);

        return rates;
    }

    public override void Dispose() => _last.Clear();

    /// <summary>
    /// Bytes a second between two readings of the same backing driver(s); null on driver hot-swap, sleep/wake gaps
    /// longer than <see cref="MaxGapMs"/>, non-positive elapsed time, or counter reset.
    /// </summary>
    internal static (double Read, double Write)? Rate(MacDriveReading before, MacDriveReading now, long elapsedMs)
    {
        if (!string.Equals(before.DriverKey, now.DriverKey, StringComparison.Ordinal)
            || elapsedMs <= 0 || elapsedMs > MaxGapMs
            || now.ReadBytes < before.ReadBytes || now.WriteBytes < before.WriteBytes)
            return null;
        var seconds = elapsedMs / 1000.0;
        return ((now.ReadBytes - before.ReadBytes) / seconds, (now.WriteBytes - before.WriteBytes) / seconds);
    }

    /// <summary>Extracts the BSD device name (e.g. <c>disk3s1s1</c>) from a <c>statfs.f_mntfromname</c> path.</summary>
    internal static string? ParseBsdName(string? mntFromName)
    {
        const string prefix = "/dev/";
        if (string.IsNullOrEmpty(mntFromName) || !mntFromName.StartsWith(prefix, StringComparison.Ordinal))
            return null;
        var suffix = mntFromName[prefix.Length..];
        return suffix.Length > 0 && !suffix.Contains('/') ? suffix : null;
    }

    internal static long MonotonicMs()
    {
        if (OperatingSystem.IsMacOS())
        {
            try
            {
                var ns = clock_gettime_nsec_np(ClockMonotonicRaw);
                if (ns != 0) return (long)(ns / 1_000_000);
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SEHException) { }
        }
        return Environment.TickCount64;
    }

    internal static MacDriveReading? ReadMount(string mountPoint)
    {
        if (!OperatingSystem.IsMacOS() || string.IsNullOrEmpty(mountPoint)) return null;
        try
        {
            if (!NativeKeys.Valid) return null;
            var bsdName = ReadBsdName(mountPoint);
            if (bsdName is null) return null;

            var matching = IOBSDNameMatching(0, 0, bsdName);
            if (matching == IntPtr.Zero) return null;

            // IOServiceGetMatchingService always consumes one reference of matching, even on error.
            var root = IOServiceGetMatchingService(0, matching);
            if (root == 0) return null;

            return ReadBlockStorageDrivers(root);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SEHException)
        {
            return null;
        }
    }

    private static string? ReadBsdName(string mountPoint)
    {
        var buf = new byte[StatfsSize];
        var rc = RuntimeInformation.ProcessArchitecture == Architecture.X64
            ? StatfsX64(mountPoint, buf)
            : StatfsArm(mountPoint, buf);
        if (rc != 0) return null;
        var nul = Array.IndexOf(buf, (byte)0, MntFromNameOffset, MntFromNameLength);
        var length = nul < 0 ? MntFromNameLength : nul - MntFromNameOffset;
        return ParseBsdName(Encoding.UTF8.GetString(buf, MntFromNameOffset, length));
    }

    private static MacDriveReading? ReadBlockStorageDrivers(uint root)
    {
        var queue = new Queue<(uint Entry, int Depth)>();
        var visited = new HashSet<ulong>();
        var drivers = new Dictionary<ulong, (ulong Read, ulong Write)>();
        var inspected = 0;
        var rootQueued = false;

        try
        {
            queue.Enqueue((root, 0));
            rootQueued = true;

            while (queue.Count > 0)
            {
                var (entry, depth) = queue.Dequeue();
                try
                {
                    var hasId = IORegistryEntryGetRegistryEntryID(entry, out var entryId) == 0;
                    if (hasId && !visited.Add(entryId)) continue;
                    if (++inspected > MaxVisited) break;

                    if (IOObjectConformsTo(entry, "IOBlockStorageDriver") != 0)
                    {
                        if (hasId && TryReadDriverStatistics(entry, out var read, out var write))
                            drivers[entryId] = (read, write);
                        // Do not traverse past a matched IOBlockStorageDriver.
                        continue;
                    }

                    if (depth >= MaxDepth) continue;
                    if (IORegistryEntryGetParentIterator(entry, "IOService", out var iterator) != 0 || iterator == 0)
                        continue;

                    try
                    {
                        uint parent;
                        while ((parent = IOIteratorNext(iterator)) != 0)
                        {
                            var queued = false;
                            try
                            {
                                queue.Enqueue((parent, depth + 1));
                                queued = true;
                            }
                            finally
                            {
                                if (!queued) IOObjectRelease(parent);
                            }
                        }
                    }
                    finally
                    {
                        IOObjectRelease(iterator);
                    }
                }
                finally
                {
                    IOObjectRelease(entry);
                }
            }
        }
        finally
        {
            if (!rootQueued) IOObjectRelease(root);
            while (queue.Count > 0)
                IOObjectRelease(queue.Dequeue().Entry);
        }

        if (drivers.Count == 0) return null;

        ulong totalRead = 0, totalWrite = 0;
        foreach (var (_, (read, write)) in drivers)
        {
            totalRead = SaturatingAdd(totalRead, read);
            totalWrite = SaturatingAdd(totalWrite, write);
        }
        var key = string.Join(",", drivers.Keys.Order().Select(id => $"0x{id:x}"));
        return new MacDriveReading(key, totalRead, totalWrite);
    }

    private static bool TryReadDriverStatistics(uint entry, out ulong readBytes, out ulong writeBytes)
    {
        readBytes = 0;
        writeBytes = 0;
        var stats = IORegistryEntryCreateCFProperty(entry, NativeKeys.Statistics, IntPtr.Zero, 0);
        if (stats == IntPtr.Zero) return false;
        try
        {
            if (CFGetTypeID(stats) != CFDictionaryGetTypeID()) return false;
            return TryUInt64(stats, NativeKeys.BytesRead, out readBytes)
                && TryUInt64(stats, NativeKeys.BytesWrite, out writeBytes);
        }
        finally
        {
            CFRelease(stats);
        }
    }

    private static bool TryUInt64(IntPtr dictionary, IntPtr key, out ulong result)
    {
        result = 0;
        var value = CFDictionaryGetValue(dictionary, key); // borrowed; do not release
        if (value == IntPtr.Zero || CFGetTypeID(value) != CFNumberGetTypeID() || CFNumberIsFloatType(value))
            return false;
        if (!CFNumberGetInt64(value, SInt64, out var raw)) return false;
        result = unchecked((ulong)raw);
        return true;
    }

    private static ulong SaturatingAdd(ulong a, ulong b) => a > ulong.MaxValue - b ? ulong.MaxValue : a + b;

    private static class NativeKeys
    {
        internal static readonly IntPtr Statistics = Key("Statistics");
        internal static readonly IntPtr BytesRead = Key("Bytes (Read)");
        internal static readonly IntPtr BytesWrite = Key("Bytes (Write)");
        internal static bool Valid => Statistics != IntPtr.Zero && BytesRead != IntPtr.Zero && BytesWrite != IntPtr.Zero;

        private static IntPtr Key(string value) => CFStringCreateWithCString(IntPtr.Zero, value, Utf8);
    }

    private const string LibSystem = "/usr/lib/libSystem.dylib";
    private const string IOKit = "/System/Library/Frameworks/IOKit.framework/IOKit";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [DllImport(LibSystem, EntryPoint = "statfs", SetLastError = true)]
    private static extern int StatfsArm([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [Out] byte[] buf);
    [DllImport(LibSystem, EntryPoint = "statfs$INODE64", SetLastError = true)]
    private static extern int StatfsX64([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [Out] byte[] buf);
    [DllImport(LibSystem)]
    private static extern ulong clock_gettime_nsec_np(int clockId);

    [DllImport(IOKit)]
    private static extern IntPtr IOBSDNameMatching(uint mainPort, uint options,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string bsdName);
    [DllImport(IOKit)] private static extern uint IOServiceGetMatchingService(uint mainPort, IntPtr matching);
    [DllImport(IOKit)]
    private static extern int IORegistryEntryGetParentIterator(uint entry,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string plane, out uint iterator);
    [DllImport(IOKit)] private static extern uint IOIteratorNext(uint iterator);
    [DllImport(IOKit)]
    private static extern int IOObjectConformsTo(uint obj, [MarshalAs(UnmanagedType.LPUTF8Str)] string className);
    [DllImport(IOKit)] private static extern int IORegistryEntryGetRegistryEntryID(uint entry, out ulong entryId);
    [DllImport(IOKit)]
    private static extern IntPtr IORegistryEntryCreateCFProperty(uint entry, IntPtr key, IntPtr allocator, uint options);
    [DllImport(IOKit)] private static extern int IOObjectRelease(uint obj);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFStringCreateWithCString(IntPtr allocator,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string value, uint encoding);
    [DllImport(CoreFoundation)] private static extern nuint CFGetTypeID(IntPtr value);
    [DllImport(CoreFoundation)] private static extern nuint CFDictionaryGetTypeID();
    [DllImport(CoreFoundation)] private static extern nuint CFNumberGetTypeID();
    [DllImport(CoreFoundation)] private static extern IntPtr CFDictionaryGetValue(IntPtr dictionary, IntPtr key);
    [DllImport(CoreFoundation)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CFNumberIsFloatType(IntPtr number);
    [DllImport(CoreFoundation, EntryPoint = "CFNumberGetValue")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool CFNumberGetInt64(IntPtr number, nint type, out long value);
    [DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr value);
}
