using Xunit;
using PhoneBox.Agent;

namespace PhoneBox.Agent.Tests;

public sealed class VideoHistoryTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _storePath;

    public VideoHistoryTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "phonebox-video-hist-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _storePath = Path.Combine(_tempDir, "video-progress.json");
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    private static MediaSnapshot MakeVideo(
        string app,
        string title,
        long posMs,
        long durMs = 3_600_000,
        bool playing = true,
        bool canSeek = true,
        string? sourceId = null) =>
        new(app, title, "", "", playing, posMs, durMs, 0, canSeek)
        {
            MediaKind = "video",
            NotMusic = true,
            SourceId = sourceId ?? app,
        };

    [Fact]
    public void Store_RecordsLocalVideo_WithSourcePathAndApp()
    {
        using var store = new VideoProgressStore(path: _storePath);
        var snap = MakeVideo("VLC", "Cool Talk.mp4", posMs: 4_000, durMs: 900_000);

        var offer = store.Observe(snap, sourcePath: @"D:\Videos\Cool Talk.mp4", sourceKind: "file");

        Assert.Null(offer);
        var item = Assert.Single(store.ListHistory());
        Assert.Equal("VLC", item.App);
        Assert.Equal(@"D:\Videos\Cool Talk.mp4", item.SourcePath);
        Assert.Equal("file", item.SourceKind);
        Assert.Equal(4_000, item.PosMs);
        Assert.False(item.Completed);
        Assert.True(item.OpenedAtMs > 0);
    }

    [Fact]
    public void Store_MarksNearEndAsCompleted_IncludingShortVideos()
    {
        using var store = new VideoProgressStore(path: _storePath);
        var shortEnd = MakeVideo("VLC", "Short Clip.mp4", posMs: 58_000, durMs: 60_000, playing: false);
        store.Observe(shortEnd, sourcePath: @"D:\Videos\Short Clip.mp4", sourceKind: "file");

        var item = Assert.Single(store.ListHistory());
        Assert.True(item.Completed);

        store.Observe(null);
        store.Observe(MakeVideo("VLC", "Short Clip.mp4", posMs: 5_000, durMs: 60_000));
        Assert.False(Assert.Single(store.ListHistory()).Completed);

        store.Observe(null);
        var reopened = MakeVideo("VLC", "Short Clip.mp4", posMs: 1_000, durMs: 60_000, playing: true);
        Assert.Null(store.Observe(reopened));
    }

    [Fact]
    public void Store_ResumeOfferUpdatesSourceWithoutOverwritingTimestamp()
    {
        using var store = new VideoProgressStore(path: _storePath);
        var first = MakeVideo("VLC", "Severance.S01E01.1080p.mkv", posMs: 600_000, durMs: 3_000_000, playing: false);
        store.Observe(first);

        store.Observe(null);
        var reopen = MakeVideo("VLC", "Severance.S01E01.1080p.mkv", posMs: 5_000, durMs: 3_000_000, playing: true);
        var offer = store.Observe(reopen, sourcePath: @"D:\TV\Severance.S01E01.1080p.mkv", sourceKind: "file");

        Assert.NotNull(offer);
        Assert.Equal(600_000, offer!.PosMs);
        var item = Assert.Single(store.ListHistory());
        Assert.Equal(600_000, item.PosMs);
        Assert.Equal(@"D:\TV\Severance.S01E01.1080p.mkv", item.SourcePath);
    }

    [Fact]
    public void Store_AutoSeek_RetryableUntilConfirmedOrCleared()
    {
        using var store = new VideoProgressStore(path: _storePath);
        var snapStart = MakeVideo("VLC", "My Documentary.mkv", posMs: 2_000, durMs: 1_200_000);
        store.Observe(snapStart, sourcePath: @"D:\Movies\My Documentary.mkv", sourceKind: "file");
        var key = store.ListHistory()[0].Key;

        var tok1 = store.ArmAutoSeek(key, "My Documentary", 300_000);
        var peek1 = store.PeekAutoSeek(snapStart);
        Assert.NotNull(peek1);
        Assert.Equal(tok1, peek1!.Value.Token);
        Assert.Equal(300_000, peek1.Value.TargetPosMs);
        Assert.NotNull(store.PeekAutoSeek(snapStart));
        store.ConfirmAutoSeek(snapStart, tok1);
        Assert.Null(store.PeekAutoSeek(snapStart));

        var tok2 = store.ArmAutoSeek(key, "My Documentary", 300_000);
        store.ClearAutoSeek(tok1);
        Assert.NotNull(store.PeekAutoSeek(snapStart));
        store.ClearAutoSeek(tok2);
        Assert.Null(store.PeekAutoSeek(snapStart));

        store.ArmAutoSeek(key, "My Documentary", 300_000);
        var snapAlready = MakeVideo("VLC", "My Documentary.mkv", posMs: 295_000, durMs: 1_200_000);
        Assert.Null(store.PeekAutoSeek(snapAlready));
    }

    [Fact]
    public void Store_DistinguishesMoviesByReleaseYear()
    {
        using var store = new VideoProgressStore(path: _storePath);
        store.Observe(MakeVideo("VLC", "Dune (1984).mkv", posMs: 600_000, durMs: 8_000_000, playing: false));
        store.Observe(MakeVideo("VLC", "Dune (2021).mkv", posMs: 120_000, durMs: 9_000_000, playing: false));

        Assert.Equal(2, store.ListHistory().Count);
    }

    [Fact]
    public void Store_RemoveAndClearHistory()
    {
        using var store = new VideoProgressStore(path: _storePath);
        store.Observe(MakeVideo("VLC", "Video One.mp4", posMs: 30_000, durMs: 300_000));
        store.Observe(MakeVideo("VLC", "Video Two.mp4", posMs: 40_000, durMs: 300_000));

        var items = store.ListHistory();
        Assert.Equal(2, items.Count);
        Assert.True(store.Remove(items[0].Key));
        Assert.Single(store.ListHistory());
        Assert.Equal(1, store.ClearHistory());
        Assert.Empty(store.ListHistory());
    }

    [Fact]
    public void Launcher_BuildLocalPlayerArgs_SupportsPlayersAndRejectsNonVideo()
    {
        var vlc = VideoLauncher.BuildLocalPlayerArgs(@"D:\Movies\Film.mkv", "VLC", 125_000);
        Assert.NotNull(vlc);
        Assert.Equal("vlc.exe", vlc!.Value.ExeName);
        Assert.Equal(["--start-time=125", @"D:\Movies\Film.mkv"], vlc.Value.Args);

        var mpv = VideoLauncher.BuildLocalPlayerArgs(@"D:\Movies\Film.mkv", "mpv", 125_000);
        Assert.Equal("mpv.exe", mpv!.Value.ExeName);
        Assert.Equal(["--start=125", @"D:\Movies\Film.mkv"], mpv.Value.Args);

        var mpcHc = VideoLauncher.BuildLocalPlayerArgs(@"D:\Movies\Film.mkv", "MPC-HC", 125_000);
        Assert.Equal("mpc-hc64.exe", mpcHc!.Value.ExeName);
        Assert.Equal([@"D:\Movies\Film.mkv", "/start", "125000"], mpcHc.Value.Args);

        var mpcBe = VideoLauncher.BuildLocalPlayerArgs(@"D:\Movies\Film.mkv", "MPC-BE", 125_000);
        Assert.Equal("mpc-be64.exe", mpcBe!.Value.ExeName);
        Assert.Equal([@"D:\Movies\Film.mkv", "/start", "125000"], mpcBe.Value.Args);

        var pot = VideoLauncher.BuildLocalPlayerArgs(@"D:\Movies\Film.mkv", "PotPlayer", 3_725_000);
        Assert.Equal("PotPlayerMini64.exe", pot!.Value.ExeName);
        Assert.Equal([@"D:\Movies\Film.mkv", "/seek=01:02:05"], pot.Value.Args);

        Assert.Null(VideoLauncher.BuildLocalPlayerArgs(@"C:\Temp\evil.exe", "VLC", 10_000));
        Assert.Null(VideoLauncher.BuildLocalPlayerArgs(@"C:\Temp\script.bat", "mpv", 10_000));
        Assert.Null(VideoLauncher.BuildLocalPlayerArgs(@"C:\Temp\payload.js", "VLC", 10_000));
    }

    [Fact]
    public void SourceResolver_TitlesMatch_RejectsConflictingEpisodes()
    {
        Assert.True(VideoSourceResolver.TitlesMatch("Interstellar.2014.1080p.mkv - VLC media player", "Interstellar 2014 1080p"));
        Assert.False(VideoSourceResolver.TitlesMatch("Severance S01E01", "Severance S01E02"));
        Assert.False(VideoSourceResolver.TitlesMatch("Severance S01E01", "Severance S02E01"));
    }

    [Fact]
    public void SourceResolver_ExtractVideoFileFromCommandLine()
    {
        var cmd = "\"C:\\Program Files\\VideoLAN\\VLC\\vlc.exe\" --started-from-file \"D:\\Series\\Severance S01E01.mkv\"";
        var hit = VideoSourceResolver.ExtractVideoFileFromCommandLine(
            cmd,
            "Severance S01E01",
            fileExists: p => p.EndsWith(".mkv", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(@"D:\Series\Severance S01E01.mkv", hit);
    }

    [Theory]
    [InlineData(89_000, 30_000, false)]
    [InlineData(90_000, 30_000, false)]
    [InlineData(90_000, 86_000, true)]
    [InlineData(600_000, 540_000, true)]
    public void Store_IsNearEnd_RespectsShortVideoBoundary(long durMs, long posMs, bool expected) =>
        Assert.Equal(expected, VideoProgressStore.IsNearEnd(posMs, durMs));

    [Fact]
    public void Store_UnansweredResumeOfferExpiresAfterBoundedPlayback()
    {
        using var store = new VideoProgressStore(path: _storePath);
        store.Observe(MakeVideo("VLC", "Long Film.mkv", posMs: 1_800_000, durMs: 3_600_000, playing: false));
        store.Observe(null);

        // Initial offer protects checkpoint during early playback
        Assert.NotNull(store.Observe(MakeVideo("VLC", "Long Film.mkv", posMs: 5_000, durMs: 3_600_000, playing: true)));
        Assert.NotNull(store.Observe(MakeVideo("VLC", "Long Film.mkv", posMs: 60_000, durMs: 3_600_000, playing: true)));
        Assert.Equal(1_800_000, Assert.Single(store.ListHistory()).PosMs);

        // After > 120s of elapsed playback, the offer expires and progress records normally
        store.Observe(MakeVideo("VLC", "Long Film.mkv", posMs: 120_000, durMs: 3_600_000, playing: true));
        Assert.Null(store.Observe(MakeVideo("VLC", "Long Film.mkv", posMs: 180_000, durMs: 3_600_000, playing: true)));
        Assert.Equal(180_000, Assert.Single(store.ListHistory()).PosMs);
    }

    [Fact]
    public void SourceResolver_RejectsUncPathsAndWeakTitleOverlap()
    {
        Assert.False(VideoSourceResolver.LooksLikeLocalPath(@"\\server\share\movie.mkv"));
        Assert.True(VideoSourceResolver.LooksLikeLocalPath(@"D:\Movies\movie.mkv"));
        Assert.False(VideoSourceResolver.TitlesMatch("Dune (1984)", "Dune (2021)"));
        Assert.False(VideoSourceResolver.TitlesMatch("Dark Night Rising", "Dark Morning Fall"));
        Assert.False(VideoSourceResolver.IsLocalVideoPlayer("Chrome", "chrome"));
        Assert.True(VideoSourceResolver.IsLocalVideoPlayer("VLC", "vlc"));
    }

    [Fact]
    public void Launcher_FromStartClearsPreviousAutoSeek()
    {
        var videoFile = Path.Combine(_tempDir, "sample.mkv");
        File.WriteAllBytes(videoFile, [1, 2, 3]);
        using var store = new VideoProgressStore(path: _storePath);
        var entry = new VideoProgressStore.Entry
        {
            Key = "v:sample",
            Title = "Sample",
            App = "VLC",
            SourcePath = videoFile,
            PosMs = 300_000,
        };
        store.ArmAutoSeek(entry.Key, entry.Title, 300_000);
        var launcher = new VideoLauncher(store);
        launcher.Open(entry, fromStart: true);
        Assert.Null(store.PeekAutoSeek(MakeVideo("VLC", "Sample.mkv", posMs: 1_000, durMs: 600_000)));
    }
}
