using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

public sealed class PortableAppVolumeTests
{
    private sealed class FakeAppAudio(params AppAudioEntry[] entries) : IAppAudio
    {
        public List<AppAudioEntry> Entries { get; } = [.. entries];
        public List<(int Pid, int Volume, bool Muted)> Sets { get; } = [];
        public string? Failure { get; set; }
        public int Resets { get; private set; }
        public IReadOnlyList<AppAudioEntry> List() => Entries;
        public string? Set(int pid, int volume, bool muted) { Sets.Add((pid, volume, muted)); return Failure; }
        public void Reset() => Resets++;
    }

    private static PortableDeckNative Native(IAppAudio? apps, MediaMonitor media)
    {
        var master = new AudioControl(() => new AudioSnapshot(50, false, true));
        master.Current(); // the master volume has been read, as it has a moment after the agent starts
        return new(master, media, _ => null, apps);
    }

    [Fact]
    public void AudioListsEachApplicationPlayingAsASessionOnTheSystemOutput()
    {
        using var media = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        var apps = new FakeAppAudio(new AppAudioEntry(412, 40, true, true, 0.25, "Spotify", "com.spotify.client"),
            new(77, 100, false, false, 0, "Music", "com.apple.Music"));
        using var native = Native(apps, media);

        var sessions = native.Audio().Sessions;

        Assert.Equal([
            new DeckSession("pid:412", "Spotify", 412, "default", 40, true, 0.25, "com.spotify.client", true),
            new DeckSession("pid:77", "Music", 77, "default", 100, false, 0, "com.apple.Music", false),
        ], sessions);
    }

    [Fact]
    public void SessionSetsTheVolumeAndKeepsTheMuteStateNotGiven()
    {
        using var media = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        var apps = new FakeAppAudio(new AppAudioEntry(412, 40, true, true, 0, "Spotify", "com.spotify.client"));
        using var native = Native(apps, media);

        Assert.True(native.Session("pid:412", 70, null));
        Assert.True(native.Session("pid:412", null, false));

        Assert.Equal([(412, 70, true), (412, 40, false)], apps.Sets);
    }

    [Fact]
    public void SessionFailsForAnEndedApplicationOrARefusedChange()
    {
        using var media = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        var apps = new FakeAppAudio(new AppAudioEntry(412, 100, false, true, 0, "Spotify", "com.spotify.client"));
        using var native = Native(apps, media);

        Assert.False(native.Session("pid:999", 50, null));
        Assert.False(native.Session("default", 50, null));
        Assert.Empty(apps.Sets);

        apps.Failure = "permission";
        Assert.False(native.Session("pid:412", 50, null));
    }

    [Fact]
    public void WithoutApplicationAudioThereAreNoSessionsAndNoneCanBeSet()
    {
        using var media = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        using var native = Native(null, media);

        Assert.Empty(native.Audio().Sessions);
        Assert.False(native.Session("pid:412", 50, null));
    }

    [Fact]
    public void DisposePutsEveryApplicationBackOnItsNormalPath()
    {
        using var media = new MediaMonitor(NullLogger<MediaMonitor>.Instance);
        var apps = new FakeAppAudio();
        Native(apps, media).Dispose();
        Assert.Equal(1, apps.Resets);
    }

    [Fact]
    public void ParseReadsTheNativeListingAndSkipsMalformedLines()
    {
        var entries = MacAppAudio.Parse("412\t40\t1\t1\t0.2500\tSpotify\tcom.spotify.client\n"
            + "garbage\n"
            + "77\t100\t0\t0\t0.0000\t\tcom.apple.Music\n"
            + "0\t100\t0\t1\t0\tKernel\t\n");

        Assert.Equal([
            new AppAudioEntry(412, 40, true, true, 0.25, "Spotify", "com.spotify.client"),
            new AppAudioEntry(77, 100, false, false, 0, "com.apple.Music", "com.apple.Music"),
        ], entries);
    }

    [Fact]
    public void TheNativeLibraryListsApplicationsOnMacOS()
    {
        if (!OperatingSystem.IsMacOS() || !MacAppAudio.Supported) return;
        var apps = new MacAppAudio();
        Assert.All(apps.List(), e => Assert.True(e.Pid > 0 && e.Pid != Environment.ProcessId));
        // no such process: refused (for want of the permission, or of the process), and no tap is made
        Assert.NotNull(apps.Set(int.MaxValue, 50, false));
    }
}
