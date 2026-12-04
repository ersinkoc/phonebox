using PhoneBox.Agent;
using Xunit;

/// <summary>The Windows adapter's hybrid-integrated flag survives the merge with a LibreHardwareMonitor row for the same GPU.</summary>
public sealed class GpuIntegratedMergeTests
{
    private static GpuInfo Gpu(string name, double vram, string source, bool integrated) =>
        new(name, null, null, null, null, null, vram, null, null, Source: source, Integrated: integrated);

    [Fact]
    public void TheWindowsIntegratedFlagIsKeptWhenAnEarlierSourceMergesTheSameGpu()
    {
        // a name the heuristic doesn't recognise, so only Windows knows it is the integrated GPU of a hybrid laptop
        var lhm = new[] { Gpu("Vendor iGPU 600", 2, "lhm", false), Gpu("Vendor dGPU 9000", 1, "lhm", false) };
        var os = new[] { Gpu("Vendor iGPU 600", 2, "windows", true), Gpu("Vendor dGPU 9000", 1, "windows", false) };

        var gpus = Gpus.Compose(null, lhm, os);

        Assert.Equal(["Vendor dGPU 9000", "Vendor iGPU 600"], gpus.Select(g => g.Name));
        Assert.True(gpus[1].Integrated);
        Assert.False(gpus[0].Integrated);
    }

    [Fact]
    public void NvidiaVendorPrefixDoesNotDuplicateOneP2200AcrossSources()
    {
        var smi = new[]
        {
            Gpu("NVIDIA GeForce RTX 2060 SUPER", 8, "nvidia-smi", false),
            Gpu("Quadro P2200", 5, "nvidia-smi", false),
        };
        var lhm = new[]
        {
            Gpu("NVIDIA Quadro P2200", 5, "lhm", false),
            Gpu("Intel(R) UHD Graphics 630", 0.12, "lhm", true),
        };

        var gpus = Gpus.Compose(smi, lhm, null);

        Assert.Equal(3, gpus.Count);
        Assert.Equal(1, gpus.Count(g => Gpus.Key(g.Name) == Gpus.Key("Quadro P2200")));
        Assert.Contains(gpus, g => g.Name == "NVIDIA GeForce RTX 2060 SUPER");
        Assert.Contains(gpus, g => g.Name == "Intel(R) UHD Graphics 630" && g.Integrated);
        Assert.Contains(gpus, g => g.Name == "Quadro P2200" && g.Source == "nvidia-smi+lhm");
    }
}
