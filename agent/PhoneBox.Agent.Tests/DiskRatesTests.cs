using PhoneBox.Agent;
using Xunit;

// Disk read and write speed as metrics (#1630): Linux's /proc/diskstats for each volume's device, Windows' LogicalDisk
// counters; read only while a panel shows them.
public sealed class DiskRatesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"phonebox-disk-rates-{Guid.NewGuid():N}");
    public DiskRatesTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }

    private const string Mounts = """
        22 1 259:2 / / rw,relatime shared:1 - ext4 /dev/nvme0n1p2 rw
        30 22 8:17 / /mnt/my\040data rw,relatime shared:9 - ext4 /dev/sdb1 rw
        31 22 0:45 / /home rw,relatime shared:10 - btrfs /dev/sda2 rw
        """;

    private static string Stats(long rootRead, long rootWritten, long dataRead) => $"""
         259       0 nvme0n1 100 0 {rootRead + 10} 0 50 0 {rootWritten + 10} 0 0 0 0
         259       2 nvme0n1p2 90 0 {rootRead} 0 40 0 {rootWritten} 0 0 0 0
           8      17 sdb1 7 0 {dataRead} 0 0 0 0 0 0 0 0
        """;

    [Fact]
    public void TheCountersAndTheMountsAreRead()
    {
        var stats = LinuxDiskRates.ParseDiskStats(Stats(1000, 2000, 30));
        Assert.Equal((1000L, 2000L), stats[(259, 2)]);
        Assert.Equal((30L, 0L), stats[(8, 17)]);
        var mounts = LinuxDiskRates.ParseMountInfo(Mounts);
        Assert.Equal((259, 2), mounts["/"]);
        Assert.Equal((8, 17), mounts["/mnt/my data"]); // \040 is a space
        Assert.Equal((0, 45), mounts["/home"]);
    }

    [Fact]
    public void ASpeedIsTheSectorsBetweenTwoReadingsTimes512_AndAResetCounterGivesNone()
    {
        Assert.Equal((512_000.0, 1_024_000.0), LinuxDiskRates.Rate((0, 0), (2000, 4000), 2));
        Assert.Null(LinuxDiskRates.Rate((5000, 0), (10, 0), 1)); // the device came back: counting from 0 again
    }

    [Fact]
    public void EachVolumeGetsItsOwnDevicesSpeed_AVirtualDeviceNone()
    {
        var files = new Dictionary<string, string> { ["/proc/self/mountinfo"] = Mounts, ["/proc/diskstats"] = Stats(1000, 2000, 30) };
        var now = 1_000_000L;
        var rates = new LinuxDiskRates(p => files.GetValueOrDefault(p), () => now);
        DiskInfo[] disks = [new("/", 10, 100, true, "/"), new("my data", 5, 50, false, "/mnt/my data"), new("home", 1, 10, false, "/home")];
        Assert.Null(rates.Sample(disks)); // the first reading only starts counting
        files["/proc/diskstats"] = Stats(1000 + 4000, 2000 + 2000, 30 + 2000);
        now += 2000;
        var r = rates.Sample(disks)!;
        Assert.Equal((1_024_000.0, 512_000.0), r["/"]);
        Assert.Equal((512_000.0, 0.0), r["/mnt/my data"]);
        Assert.False(r.ContainsKey("/home")); // btrfs's 0:45 has no line in /proc/diskstats
    }

    [Fact]
    public void TheSpeedsGoWithTheirVolumes()
    {
        DiskInfo[] disks = [new("C:", 10, 100, true, "C:"), new("D:", 5, 50, false, "D:")];
        var merged = SystemMonitor.Merge(disks, new Dictionary<string, (double, double)> { ["C:"] = (1500.4, 20.6) });
        Assert.Equal((1500.0, 21.0), (merged[0].ReadBps, merged[0].WriteBps));
        Assert.Null(merged[1].ReadBps);
        Assert.Same(disks, SystemMonitor.Merge(disks, null));
    }

    private AgentConfig Config(string widgets, bool enabled = true)
    {
        var path = Path.Combine(_dir, $"config-{Guid.NewGuid():N}.json");
        // a page of its own next to an enabled one: with every page off, the settings turn the first one on again
        File.WriteAllText(path, $$"""{"pages":[{"id":"home","enabled":true,"widgets":[]},{"id":"p","enabled":{{(enabled ? "true" : "false")}},"widgets":{{widgets}}}]}""");
        return new ConfigStore(path).Get();
    }

    [Fact]
    public void TheyAreReadOnlyWhileAPanelShowsThem()
    {
        var tile = Config("""[{"id":"t","type":"stat","x":0,"y":0,"w":2,"h":2,"options":{"metric":"diskread"}}]""");
        var chart = Config("""[{"id":"c","type":"chart","x":0,"y":0,"w":4,"h":2,"options":{"metrics":["cpu","diskwrite"]}}]""");
        var used = Config("""[{"id":"t","type":"stat","x":0,"y":0,"w":2,"h":2,"options":{"metric":"disk"}}]""");
        var off = Config("""[{"id":"t","type":"stat","x":0,"y":0,"w":2,"h":2,"options":{"metric":"diskread"}}]""", enabled: false);
        Assert.True(DiskRates.Wanted(panelReading: true, tile));
        Assert.True(DiskRates.Wanted(panelReading: true, chart));
        Assert.False(DiskRates.Wanted(panelReading: false, tile)); // no panel reads the state
        Assert.False(DiskRates.Wanted(panelReading: true, used)); // used space only
        Assert.False(DiskRates.Wanted(panelReading: true, off)); // on a page that is off
    }

#if !WINDOWS
    [Theory]
    [InlineData("/dev/disk3s1s1", "disk3s1s1")]
    [InlineData("/dev/disk4s2", "disk4s2")]
    [InlineData("/dev/", null)]
    [InlineData("/dev/fd/3", null)]
    [InlineData("//user@nas/share", null)]
    [InlineData("map auto_home", null)]
    [InlineData("devfs", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void MacBsdNameExtractionOnlyAcceptsDevDevices(string? mntFromName, string? expected) =>
        Assert.Equal(expected, MacDiskRates.ParseBsdName(mntFromName));

    [Fact]
    public void MacRatesComputeBytesPerSecondAcrossMultipleVolumesAndPrimeFirst()
    {
        var readings = new Dictionary<string, MacDriveReading?>
        {
            ["/"] = new("0x1000009fa", 1_000_000, 2_000_000),
            ["/Volumes/External"] = new("0x100000abc", 500_000, 100_000),
            ["/Volumes/Share"] = null,
        };
        var now = 10_000L;
        var sampler = new MacDiskRates(m => readings.GetValueOrDefault(m), () => now);
        DiskInfo[] disks =
        [
            new("/", 100, 500, true, "/"),
            new("External", 50, 1000, false, "/Volumes/External"),
            new("Share", 10, 100, false, "/Volumes/Share"),
        ];

        Assert.Null(sampler.Sample(disks)); // first sample only primes counters
        Assert.Equal(2, sampler.TrackedCount);

        readings["/"] = new("0x1000009fa", 1_000_000 + 4_000_000, 2_000_000 + 2_000_000);
        readings["/Volumes/External"] = new("0x100000abc", 500_000 + 1_000_000, 100_000);
        now += 2_000;

        var r = sampler.Sample(disks)!;
        Assert.Equal((2_000_000.0, 1_000_000.0), r["/"]);
        Assert.Equal((500_000.0, 0.0), r["/Volumes/External"]);
        Assert.False(r.ContainsKey("/Volumes/Share"));
    }

    [Fact]
    public void MacRatesReprimeOnHotSwapCounterResetSleepGapAndNonPositiveDelta()
    {
        var before = new MacDriveReading("0x1", 5_000, 3_000);
        Assert.Equal((1_000.0, 500.0), MacDiskRates.Rate(before, new("0x1", 7_000, 4_000), 2_000));
        // hot-swap: different DriverKey at same mount
        Assert.Null(MacDiskRates.Rate(before, new("0x2", 9_000, 9_000), 1_000));
        // counter reset (read or write decreased)
        Assert.Null(MacDiskRates.Rate(before, new("0x1", 100, 3_000), 1_000));
        Assert.Null(MacDiskRates.Rate(before, new("0x1", 5_000, 100), 1_000));
        // sleep/wake gap > 10s
        Assert.Null(MacDiskRates.Rate(before, new("0x1", 9_000, 4_000), 10_001));
        Assert.NotNull(MacDiskRates.Rate(before, new("0x1", 9_000, 4_000), 10_000));
        // zero or negative elapsed time
        Assert.Null(MacDiskRates.Rate(before, new("0x1", 9_000, 4_000), 0));
        Assert.Null(MacDiskRates.Rate(before, new("0x1", 9_000, 4_000), -500));
        // huge counters above long.MaxValue do not overflow signed math
        var high = new MacDriveReading("0x1", (ulong)long.MaxValue + 100, (ulong)long.MaxValue + 200);
        Assert.Equal((2_000.0, 4_000.0), MacDiskRates.Rate(high, new("0x1", high.ReadBytes + 2_000, high.WriteBytes + 4_000), 1_000));
    }

    [Fact]
    public void MacRatesHandleHotPluggedHotSwappedAndUnpluggedVolumesWithoutDisruptingExistingOnes()
    {
        var readings = new Dictionary<string, MacDriveReading?>
        {
            ["/"] = new("0x1", 1_000, 2_000),
        };
        var now = 1_000L;
        var sampler = new MacDiskRates(m => readings.GetValueOrDefault(m), () => now);
        var root = new DiskInfo("/", 100, 500, true, "/");
        var ext = new DiskInfo("Ext", 50, 500, false, "/Volumes/Ext");

        // tick 1: prime /
        Assert.Null(sampler.Sample([root]));

        // tick 2: /Volumes/Ext plugged in -> / keeps reporting while Ext primes
        now += 1_000;
        readings["/"] = new("0x1", 3_000, 5_000);
        readings["/Volumes/Ext"] = new("0x2", 10_000, 20_000);
        var t2 = sampler.Sample([root, ext])!;
        Assert.Equal((2_000.0, 3_000.0), t2["/"]);
        Assert.False(t2.ContainsKey("/Volumes/Ext"));
        Assert.Equal(2, sampler.TrackedCount);

        // tick 3: both report
        now += 1_000;
        readings["/"] = new("0x1", 4_000, 5_000);
        readings["/Volumes/Ext"] = new("0x2", 15_000, 25_000);
        var t3 = sampler.Sample([root, ext])!;
        Assert.Equal((1_000.0, 0.0), t3["/"]);
        Assert.Equal((5_000.0, 5_000.0), t3["/Volumes/Ext"]);

        // tick 4: Ext hot-swapped to different physical drive (new DriverKey) -> re-primes without fake spike
        now += 1_000;
        readings["/"] = new("0x1", 5_000, 6_000);
        readings["/Volumes/Ext"] = new("0x3", 999_999, 999_999);
        var t4 = sampler.Sample([root, ext])!;
        Assert.Equal((1_000.0, 1_000.0), t4["/"]);
        Assert.False(t4.ContainsKey("/Volumes/Ext"));

        // tick 5: Ext unplugged -> pruned from tracked state
        now += 1_000;
        readings["/"] = new("0x1", 6_000, 7_000);
        readings.Remove("/Volumes/Ext");
        var t5 = sampler.Sample([root])!;
        Assert.Equal((1_000.0, 1_000.0), t5["/"]);
        Assert.Equal(1, sampler.TrackedCount);

        // tick 6: sleep/wake gap (>10s) -> re-primes cleanly and returns null
        now += 20_000;
        readings["/"] = new("0x1", 50_000, 50_000);
        Assert.Null(sampler.Sample([root]));

        // tick 7: resumes cleanly after sleep/wake
        now += 1_000;
        readings["/"] = new("0x1", 52_000, 51_000);
        var t7 = sampler.Sample([root])!;
        Assert.Equal((2_000.0, 1_000.0), t7["/"]);
    }

    [Fact]
    public void LiveMacDiskRatesReadRootVolumeStatistics()
    {
        if (!OperatingSystem.IsMacOS()) return;
        var t0 = MacDiskRates.MonotonicMs();
        using var sampler = new MacDiskRates();
        DiskInfo[] disks =
        [
            new("/", 10, 100, true, "/"),
            new("tmp", 10, 100, false, _dir),
        ];

        Assert.Null(sampler.Sample(disks)); // primes counters

        var file = Path.Combine(_dir, "io-probe.bin");
        var payload = new byte[256 * 1024];
        Array.Fill(payload, (byte)0x5a);
        using (var fs = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            fs.Write(payload);
            fs.Flush(flushToDisk: true);
        }
        _ = File.ReadAllBytes(file);
        Thread.Sleep(50);

        Assert.True(MacDiskRates.MonotonicMs() > t0);
        var rates = sampler.Sample(disks);
        Assert.NotNull(rates);
        Assert.True(rates!.TryGetValue("/", out var rootRate));
        Assert.True(double.IsFinite(rootRate.Read) && rootRate.Read >= 0);
        Assert.True(double.IsFinite(rootRate.Write) && rootRate.Write >= 0);
        Assert.True(rates.TryGetValue(_dir, out var probeRate));
        Assert.True(double.IsFinite(probeRate.Read) && probeRate.Read >= 0);
        Assert.True(double.IsFinite(probeRate.Write) && probeRate.Write >= 0);
        Assert.True(probeRate.Write > 0 || probeRate.Read > 0);
    }
#endif
}
