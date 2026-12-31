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
    public void Store_RecordsVideoUnder15Seconds_WithSourcePathAndApp()
    {
        using var store = new VideoProgressStore(path: _storePath);
        var snap = MakeVideo("Chrome", "Cool Talk - YouTube", posMs: 4_000, durMs: 900_000);

        var offer = store.Observe(snap, sourcePath: "https://www.youtube.com/watch?v=abc123", sourceKind: "url");

        Assert.Null(offer);
        var items = store.ListHistory();
        var item = Assert.Single(items);
        Assert.Equal("Chrome", item.App);
        Assert.Equal("https://www.youtube.com/watch?v=abc123", item.SourcePath);
        Assert.Equal("url", item.SourceKind);
        Assert.Equal(4_000, item.PosMs);
        Assert.False(item.Completed);
        Assert.True(item.OpenedAtMs > 0);
    }

    [Fact]
    public void Store_PreservesSourcePath_AcrossNullUpdatesAndReload()
    {
        using (var store = new VideoProgressStore(path: _storePath))
        {
            var snap1 = MakeVideo("Chrome", "Inception (2010)", posMs: 120_000, durMs: 8_880_000);
            store.Observe(snap1, sourcePath: "https://example.com/inception", sourceKind: "url");

            // Simulate user switching tabs so resolver returns null path.
            var snap2 = MakeVideo("Chrome", "Inception (2010)", posMs: 180_000, durMs: 8_880_000, playing: false);
            store.Observe(snap2, sourcePath: null, sourceKind: null);
        }

        using var reloaded = new VideoProgressStore(path: _storePath);
        var item = Assert.Single(reloaded.ListHistory());
        Assert.Equal("https://example.com/inception", item.SourcePath);
        Assert.Equal("url", item.SourceKind);
        Assert.Equal(180_000, item.PosMs);
    }

    [Fact]
    public void Store_MarksNearEndAsCompleted_WithoutDeletingOrOfferingResume()
    {
        using var store = new VideoProgressStore(path: _storePath);
        var nearEnd = MakeVideo("VLC", "Dune.Part.Two.2024.1080p.mkv", posMs: 5_970_000, durMs: 6_000_000, playing: false);

        store.Observe(nearEnd, sourcePath: @"D:\Movies\Dune.Part.Two.2024.1080p.mkv", sourceKind: "file");

        var item = Assert.Single(store.ListHistory());
        Assert.True(item.Completed);
        Assert.Equal(@"D:\Movies\Dune.Part.Two.2024.1080p.mkv", item.SourcePath);

        // Switching away and reopening from 0:00 should not offer a resume banner for a completed video.
        store.Observe(null);
        var reopened = MakeVideo("VLC", "Dune.Part.Two.2024.1080p.mkv", posMs: 5_000, durMs: 6_000_000, playing: true);
        var offer = store.Observe(reopened);
        Assert.Null(offer);
    }

    [Fact]
    public void Store_ResumeOfferUpdatesSourceWithoutOverwritingTimestamp()
    {
        using var store = new VideoProgressStore(path: _storePath);
        var first = MakeVideo("VLC", "Severance.S01E01.1080p.mkv", posMs: 600_000, durMs: 3_000_000, playing: false);
        store.Observe(first);

        // Close and reopen at 0:05 with newly discovered file path.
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
    public void Store_AutoSeek_ConsumesOnceAndSkipsWhenAlreadyAtTarget()
    {
        using var store = new VideoProgressStore(path: _storePath);
        var snapStart = MakeVideo("Chrome", "My Documentary - YouTube", posMs: 2_000, durMs: 1_200_000);
        store.Observe(snapStart, sourcePath: "https://example.com/doc", sourceKind: "url");
        var key = store.ListHistory()[0].Key;

        store.ArmAutoSeek(key, "My Documentary", 300_000);
        var target = store.TryConsumeAutoSeek(snapStart);
        Assert.Equal(300_000, target);
        // Second call must be null (one-shot).
        Assert.Null(store.TryConsumeAutoSeek(snapStart));

        // If player already opened near target, skip auto-seek.
        store.ArmAutoSeek(key, "My Documentary", 300_000);
        var snapAlready = MakeVideo("Chrome", "My Documentary - YouTube", posMs: 295_000, durMs: 1_200_000);
        Assert.Null(store.TryConsumeAutoSeek(snapAlready));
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

    [Theory]
    [InlineData("https://www.youtube.com/watch?v=dQw4w9WgXcQ", 95_000, "https://www.youtube.com/watch?v=dQw4w9WgXcQ&t=95s")]
    [InlineData("https://www.youtube.com/watch?v=abc&t=12s&list=PL1", 120_000, "https://www.youtube.com/watch?v=abc&list=PL1&t=120s")]
    [InlineData("https://youtu.be/dQw4w9WgXcQ?t=5", 65_000, "https://youtu.be/dQw4w9WgXcQ?t=65s")]
    [InlineData("https://www.youtube.com/shorts/xyz123", 20_000, "https://www.youtube.com/shorts/xyz123")]
    [InlineData("https://www.twitch.tv/videos/12345678", 3_725_000, "https://www.twitch.tv/videos/12345678?t=1h2m5s")]
    [InlineData("https://vimeo.com/76979871", 45_000, "https://vimeo.com/76979871#t=45s")]
    [InlineData("https://www.dailymotion.com/video/x8abcde", 80_000, "https://www.dailymotion.com/video/x8abcde?start=80")]
    [InlineData("https://www.bilibili.com/video/BV1xx411c7mD", 90_000, "https://www.bilibili.com/video/BV1xx411c7mD?t=90")]
    [InlineData("https://example.com/watch/movie", 120_000, "https://example.com/watch/movie")]
    [InlineData("javascript:alert(1)", 10_000, null)]
    [InlineData("file:///C:/Movies/test.mp4", 10_000, null)]
    public void Launcher_BuildTimestampedUrl(string raw, long posMs, string? expected)
    {
        Assert.Equal(expected, VideoLauncher.BuildTimestampedUrl(raw, posMs));
    }

    [Fact]
    public void Launcher_BuildLocalPlayerArgs_SupportsPlayersAndRejectsExecutables()
    {
        var vlc = VideoLauncher.BuildLocalPlayerArgs(@"D:\Movies\Film.mkv", "VLC", 125_000);
        Assert.NotNull(vlc);
        Assert.Equal("vlc.exe", vlc!.Value.ExeName);
        Assert.Equal("--start-time=125 \"D:\\Movies\\Film.mkv\"", vlc.Value.Args);

        var mpv = VideoLauncher.BuildLocalPlayerArgs(@"D:\Movies\Film.mkv", "mpv", 125_000);
        Assert.Equal(("mpv.exe", "--start=125 \"D:\\Movies\\Film.mkv\""), mpv);

        var mpcHc = VideoLauncher.BuildLocalPlayerArgs(@"D:\Movies\Film.mkv", "MPC-HC", 125_000);
        Assert.Equal(("mpc-hc64.exe", "\"D:\\Movies\\Film.mkv\" /start 125000"), mpcHc);

        var mpcBe = VideoLauncher.BuildLocalPlayerArgs(@"D:\Movies\Film.mkv", "MPC-BE", 125_000);
        Assert.Equal(("mpc-be64.exe", "\"D:\\Movies\\Film.mkv\" /start 125000"), mpcBe);

        var pot = VideoLauncher.BuildLocalPlayerArgs(@"D:\Movies\Film.mkv", "PotPlayer", 3_725_000);
        Assert.Equal(("PotPlayerMini64.exe", "\"D:\\Movies\\Film.mkv\" /seek=01:02:05"), pot);

        Assert.Null(VideoLauncher.BuildLocalPlayerArgs(@"C:\Temp\evil.exe", "VLC", 10_000));
        Assert.Null(VideoLauncher.BuildLocalPlayerArgs(@"C:\Temp\script.bat", "mpv", 10_000));
    }

    [Theory]
    [InlineData("youtube.com/watch?v=abc123", "https://youtube.com/watch?v=abc123")]
    [InlineData("https://vimeo.com/12345", "https://vimeo.com/12345")]
    [InlineData("chrome://settings", null)]
    [InlineData("edge://extensions", null)]
    [InlineData("about:blank", null)]
    [InlineData("devtools://devtools/bundled/inspector.html", null)]
    [InlineData("view-source:https://example.com", null)]
    [InlineData("javascript:void(0)", null)]
    [InlineData("just a search query", null)]
    public void SourceResolver_NormalizeBrowserUrl(string raw, string? expected)
    {
        Assert.Equal(expected, VideoSourceResolver.NormalizeBrowserUrl(raw));
    }

    [Fact]
    public void SourceResolver_TitlesMatch_HandlesSuffixesAndExtensions()
    {
        Assert.True(VideoSourceResolver.TitlesMatch("Breaking Bad S01E01 - YouTube - Google Chrome", "Breaking Bad S01E01"));
        Assert.True(VideoSourceResolver.TitlesMatch("Interstellar.2014.1080p.mkv - VLC media player", "Interstellar 2014 1080p"));
        Assert.False(VideoSourceResolver.TitlesMatch("Inbox (3) - Gmail - Google Chrome", "Severance S02E01"));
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
}
