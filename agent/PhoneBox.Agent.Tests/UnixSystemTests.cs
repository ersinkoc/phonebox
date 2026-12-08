using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using PhoneBox.Agent;
using Xunit;

public sealed class UnixSystemTests
{
    [Fact]
    public void MacSwapUsageMatchesTheDarwinAbi() => Assert.Equal(32, Marshal.SizeOf<UnixSystem.XswUsage>());

    [Fact]
    public void MacUsedMemoryUsesInternalMinusPurgeablePlusWiredAndCompressed()
    {
        Assert.Equal((100d - 25 + 30 + 10) * 4096,
            UnixSystem.MacUsedMemoryBytes(100, 25, 90, 30, 10, 4096));
    }

    [Fact]
    public void MacUsedMemoryFallsBackToActiveWithoutInternalPages()
    {
        Assert.Equal((90d + 30 + 10) * 4096,
            UnixSystem.MacUsedMemoryBytes(0, 25, 90, 30, 10, 4096));
    }

    [Fact]
    public void MacUsedMemoryNeverSubtractsPurgeableBelowZero()
    {
        Assert.Equal((30d + 10) * 4096,
            UnixSystem.MacUsedMemoryBytes(20, 25, 90, 30, 10, 4096));
    }

    [Fact]
    public void MacUsedMemoryKeepsUnsignedPageCounts()
    {
        const uint pages = (uint)int.MaxValue + 10;
        Assert.Equal(((double)pages - 5 + 3 + 2) * 16_384,
            UnixSystem.MacUsedMemoryBytes(pages, 5, 1, 3, 2, 16_384));
    }

    [Fact]
    public void LiveMacMemoryAndSwapMatchTheCommandLineFallbacks()
    {
        if (!OperatingSystem.IsMacOS()) return;

        var memory = UnixSystem.Memory();
        var expectedTotal = double.Parse(Sh.Run("sysctl", "-n", "hw.memsize")!.Trim(), CultureInfo.InvariantCulture);
        var vm = Sh.Run("vm_stat")!;
        var page = double.Parse(Regex.Match(vm, @"page size of (\d+) bytes").Groups[1].Value, CultureInfo.InvariantCulture);
        double Pages(string name) => Regex.Match(vm, $@"{Regex.Escape(name)}:\s+(\d+)") is { Success: true } match
            ? double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : 0;
        var expectedUsed = UnixSystem.MacUsedMemoryBytes((uint)Pages("Anonymous pages"), (uint)Pages("Pages purgeable"),
            (uint)Pages("Pages active"), (uint)Pages("Pages wired down"), (uint)Pages("Pages occupied by compressor"), (ulong)page);

        Assert.Equal(expectedTotal, memory.Total);
        Assert.InRange(memory.Used, 0, memory.Total * 1.2);
        Assert.InRange(Math.Abs(memory.Used - expectedUsed), 0, 2d * 1024 * 1024 * 1024);

        var swap = UnixSystem.Swap();
        Assert.InRange(swap.Used, 0, swap.Total);
        const double tolerance = 1024 * 1024;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var before = UnixSystem.ParseMacSwap(Sh.Run("sysctl", "-n", "vm.swapusage"));
            Assert.True(UnixSystem.TryReadMacSwap(out var directSwap));
            var after = UnixSystem.ParseMacSwap(Sh.Run("sysctl", "-n", "vm.swapusage"));
            Assert.InRange(directSwap.Used, 0, directSwap.Total);
            if (Math.Abs(before.Used - after.Used) > tolerance || Math.Abs(before.Total - after.Total) > tolerance)
                continue;
            Assert.InRange(Math.Abs(directSwap.Used - before.Used), 0, tolerance);
            Assert.InRange(Math.Abs(directSwap.Total - before.Total), 0, tolerance);
            break;
        }
    }
}
