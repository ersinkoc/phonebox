using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>Synced lyrics from the user's own .lrc files (#669): found by name, before LRCLIB, and without its lookup.</summary>
public sealed class LyricsFilesTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-lrc-").FullName;
    private string Music => Path.Combine(_dir, "music");

    public LyricsFilesTests() => Directory.CreateDirectory(Music);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private void Put(string name, string text, Encoding? encoding = null)
    {
        var path = Path.Combine(Music, name.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
    }

    private string? Words(string title, string artist) => new LyricsFiles().Find(Music, title, artist)?.Synced;

    [Theory]
    [InlineData("Daft Punk - Get Lucky.lrc", "Get Lucky", "Daft Punk")]
    [InlineData("daft_punk_-_get_lucky.LRC", "Get Lucky", "Daft Punk")]
    [InlineData("Daft Punk - Get Lucky (feat. Pharrell Williams).lrc", "Get Lucky", "Daft Punk, Pharrell Williams")]
    [InlineData("Daft Punk - Get Lucky.lrc", "Get Lucky (feat. Pharrell Williams) - 2023 Remaster", "Daft Punk")]
    [InlineData("08. Daft Punk - Get Lucky.lrc", "Get Lucky", "Daft Punk")]
    [InlineData("50 Cent - In da Club.lrc", "In Da Club", "50 Cent")]
    [InlineData("Halo - Beyonce.lrc", "Halo", "Beyoncé")]
    [InlineData("Daft Punk/Random Access Memories/08 Get Lucky.lrc", "Get Lucky", "Daft Punk")]
    [InlineData("AC-DC - Back in Black.lrc", "Back In Black", "AC/DC")]
    [InlineData("米津玄師 - Lemon.lrc", "Lemon", "米津玄師")]
    public void AFileIsFoundByItsName(string file, string title, string artist)
    {
        Put("Other/Somebody - Something.lrc", "[00:01.00]no");
        Put(file, "[00:01.00]yes");
        Assert.Equal("[00:01.00]yes", Words(title, artist));
    }

    [Fact]
    public void AnotherSongIsNotTaken()
    {
        Put("Artist - Home Alone.lrc", "[00:01.00]no");
        Put("Artist - Home (Live).lrc", "[00:01.00]no"); // another recording: its times would be wrong
        Put("Loose/Home.lrc", "[ar:Somebody else]\n[00:01.00]no");
        Assert.Null(Words("Home", "Artist"));
        Put("Loose/03 Home.lrc", "[ar: Artist]\n[00:01.00]tagged");
        Assert.Equal("[00:01.00]tagged", Words("Home", "Artist"));
    }

    [Fact]
    public void ATitleNeverLeadsOutOfTheFolder()
    {
        File.WriteAllText(Path.Combine(_dir, "secret.lrc"), "[00:01.00]secret");
        File.WriteAllText(Path.Combine(Music, "A - secret.txt"), "[00:01.00]not lyrics");
        foreach (var title in new[] { "../secret", @"..\secret", Path.Combine(_dir, "secret"), "secret", new string('(', 5000) + " remaster" })
            Assert.Null(Words(title, "A"));
        Assert.Null(new LyricsFiles().Find("music", "secret", "A")); // not a full path
        Assert.Null(new LyricsFiles().Find(Path.GetPathRoot(_dir), "secret", "A")); // a whole drive
        Assert.Null(new LyricsFiles().Count(Path.Combine(_dir, "missing")));
    }

    [Fact]
    public void WordMarksGoAndTheFilesOwnOffsetIsApplied()
    {
        var synced = LyricsFiles.Parse("[ti:Song]\r\n[offset:+500]\r\n[00:01.20]<00:01.20>One <00:01.60>two<00:02.00>\r\n[01:00.00][01:10.5]again\r\n[00:00.10]start")!;
        Assert.Equal("[00:00.700]One two\n[00:59.500][01:10.000]again\n[00:00.000]start", synced.Synced);
        Assert.Equal("file", synced.Source);
        var plain = LyricsFiles.Parse("[ar:X]\nFirst\n\nSecond [chorus]\n")!;
        Assert.Null(plain.Synced);
        Assert.Equal("First\n\nSecond [chorus]", plain.Plain);
        Assert.Null(LyricsFiles.Parse("[ti:Song]\n[00:01.00]\n"));
        Assert.Null(LyricsFiles.Parse("  "));
    }

    private static string Times(string lrc) => string.Join(" / ", (LyricsFiles.Parse(lrc)!.Words ?? [])
        .Select(l => $"{l.At}: " + string.Join("|", l.Pieces.Select(p => $"{p.At} {p.Text}"))));

    [Fact]
    public void TheWordTimesComeInAFieldOfTheirOwn()
    {
        const string lrc = "[00:01.20]<00:01.20>One <00:01.60>two<00:02.00>\n[00:03.00] Hel<00:03.50>lo <00:04.00>\n[00:05.00]plain";
        Assert.Equal("[00:01.20]One two\n[00:03.00] Hello\n[00:05.00]plain", LyricsFiles.Parse(lrc)!.Synced);
        Assert.Equal("1200: 1200 One |1600 two|2000  / 3000: 3000 Hel|3500 lo |4000 ", Times(lrc));
        // the pieces are the line's text, whatever the spaces around the marks
        foreach (var l in LyricsFiles.Parse(lrc)!.Words!)
            Assert.Contains(string.Concat(l.Pieces.Select(p => p.Text)).Trim(), LyricsFiles.Parse(lrc)!.Synced);
        Assert.Null(LyricsFiles.Parse("[00:01.00]no marks")!.Words);
    }

    [Fact]
    public void TheFilesOwnOffsetMovesTheWordsToo() =>
        Assert.Equal("700: 700 One |1100 two|1500 ", Times("[offset:+500]\n[00:01.20]<00:01.20>One <00:01.60>two<00:02.00>"));

    [Theory]
    [InlineData("<00:02.00>One <00:01.50>two")] // backwards
    [InlineData("<00:00.50>One <00:02.00>two")] // before the line
    [InlineData("<00:01.00>One <00:03.50>two")] // past the next line
    public void AnOffsetThatMovesALineToTheStartDoesNotHideItsBrokenMarks(string words) =>
        Assert.Equal("1000: 1000 last", Times($"[offset:+5000]\n[00:01.00]{words}\n[00:03.00]next\n[00:06.00]<00:06.00>last"));

    [Theory]
    [InlineData("<00:01.00>One <00:01.80>two <00:01.40>three")] // backwards
    [InlineData("<00:00.50>One <00:01.80>two")] // before the line
    [InlineData("<00:01.00>One <00:03.50>two")] // past the next line
    [InlineData("<00:01.00>One <00:01.50>two<00:03.10>")] // its end too
    [InlineData("<00:01.00><00:02.00>")] // no words
    public void ALineWithBrokenMarksIsLeftToTheEstimate(string words)
    {
        var lrc = $"[00:01.00]{words}\n[00:03.00]<00:03.00>next";
        Assert.Equal("3000: 3000 next", Times(lrc));
        Assert.DoesNotContain("<", LyricsFiles.Parse(lrc)!.Synced);
    }

    [Fact]
    public void ALineSungTwiceHasWordTimesWhereTheyFit() =>
        Assert.Equal("1000: 1000 la |1500 la", Times("[00:01.00][00:09.00]<00:01.00>la <00:01.50>la\n[00:03.00]x"));

    [Theory]
    [InlineData("One<00:01.20> <00:01.40>two", "1000: 1000 One |1400 two")] // the space has a mark of its own
    [InlineData("One<00:01.50>", "1000: 1000 One|1500 ")] // only its end is timed
    public void WordsInFrontOfTheFirstMarkStartWithTheLine(string words, string times) =>
        Assert.Equal(times, Times("[00:01.00]" + words));

    [Fact]
    public void DigitsOfAnotherScriptAreNoTime()
    {
        var odd = LyricsFiles.Parse("[00:02.00]<00:02.00>One <00:0\u0663.00>two")!;
        Assert.Equal(("[00:02.00]One two", null), (odd.Synced, odd.Words)); // out of the text as before, and the line is estimated
        Assert.Null(LyricsFiles.Parse("[00:02.00]<00:0\u0661.00>")); // no words: the next file or lookup has its turn
        foreach (var empty in new[] { "[00:0\u0661.00]", "[00:0\u0661.00]\n[00:02.00]" }) Assert.Null(LyricsFiles.Parse(empty));
        Assert.Equal("One\nTwo", LyricsFiles.Parse("[00:0\u0661.00]One\n[00:0\u0662.00]Two")!.Plain);
        Assert.Equal("1500: 1500 Two", Times("[offset:+500]\n[00:0\u0661.00]One\n[00:02.00]<00:02.00>Two"));
    }

    [Fact]
    public void ALineWithManyStartsIsCopiedOnlyWhereItsWordTimesFit()
    {
        var starts = string.Concat(Enumerable.Range(1, 5_000).Select(i => $"[{i / 60:000}:{i % 60:00}.00]"));
        var lrc = starts + "<00:01.00>One" + new string(' ', 200_000) + "<00:01.10>two";
        var before = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(1000, Assert.Single(LyricsFiles.Parse(lrc)!.Words!).At);
        Assert.InRange(GC.GetAllocatedBytesForCurrentThread() - before, 0, 100_000_000); // a copy for each start is 2 GB
    }

    [Theory]
    [InlineData("[00:01.00]<00:01.00>One <00:01.50>two<00:02.00>\n[00:03.00]<00:03.00>One <00:06.00>two<00:07.00>\n[00:08.00]")]
    [InlineData("[00:05.00]<00:05.00>One <00:06.00>two<00:07.00>\n[00:03.00]<00:03.00>One <00:04.00>two<00:04.50>\n[00:08.00]")] // the first lands right at the start
    public void LinesTheOffsetPutsTogetherAtTheStartOfTheSongAreEstimated(string lines) =>
        Assert.Equal("3000: 3000 next", Times("[offset:+5000]\n" + lines + "<00:08.00>next"));

    [Fact]
    public void ALineAloneAtTheStartOfTheSongKeepsItsWordTimes() =>
        Assert.Equal("0: 0 One |500 two", Times("[offset:+5000]\n[00:05.00]<00:05.00>One <00:05.50>two"));

    [Fact]
    public void TheWordTimesHaveLimits()
    {
        static int Bytes(LyricsResult song) => JsonSerializer.SerializeToUtf8Bytes(song.Words, new JsonSerializerOptions(JsonSerializerDefaults.Web)).Length;
        string Line(int second, int words) => $"[{second / 60:00}:{second % 60:00}.00]" + string.Concat(Enumerable.Repeat($"<{second / 60:00}:{second % 60:00}.10>la ", words));
        Assert.Null(LyricsFiles.Parse(Line(1, LyricsFiles.MaxWords + 1))!.Words);
        var song = LyricsFiles.Parse(string.Join('\n', Enumerable.Range(0, 300).Select(i => Line(i, LyricsFiles.MaxWords))))!;
        Assert.InRange(Bytes(song), 1, LyricsFiles.MaxWordsSize);
        Assert.InRange(song.Words!.Count, 1, 299);
        Assert.Equal(300, song.Synced!.Split('\n').Length); // the lines are all there
        // as many bytes as the answer has, not letters
        foreach (var letter in new[] { '\u0001', '歌' }) Assert.Null(LyricsFiles.Parse("[00:01.00]<00:01.00>One" + new string(letter, 60_000))!.Words);
        // many short lines, late in the file's longest times: with a word in front of their one mark, which is a piece too, and without
        foreach (var words in new[] { "la<{0}.50>", "<{0}.00>la" })
        {
            var many = LyricsFiles.Parse(string.Join('\n', Enumerable.Range(49_000, 10_000).Select(i => $"{i / 60:000}:{i % 60:00}").Select(t => $"[{t}.00]" + string.Format(words, t))))!;
            Assert.InRange(Bytes(many), LyricsFiles.MaxWordsSize / 2, LyricsFiles.MaxWordsSize);
        }
    }

    [Fact]
    public void AFileWithoutWordsGivesWayToTheNext()
    {
        Put("A - Song.lrc", "[ti:Song]\n[00:01.00]");
        Put("Album/01 A - Song.lrc", "[00:01.00]words");
        Assert.Equal("[00:01.00]words", Words("Song", "A"));
        // half a character at the cut, or from the player itself, is no error
        Assert.Null(Words(new string('x', LyricsFiles.MaxNameLength - 1) + "🎵", "A"));
        Assert.Null(Words("Song", "\ud83c"));
    }

    [Fact]
    public void OldEncodingsAreRead()
    {
        Put("A - Utf16.lrc", "[00:01.00]çalışır", Encoding.Unicode);
        Put("A - Mark.lrc", "[00:01.00]çalışır", new UTF8Encoding(true));
        Put("A - Latin.lrc", "[00:01.00]déjà vu", Encoding.Latin1);
        Assert.Equal("[00:01.00]çalışır", Words("Utf16", "A"));
        Assert.Equal("[00:01.00]çalışır", Words("Mark", "A"));
        Assert.Equal("[00:01.00]déjà vu", Words("Latin", "A"));
    }

    [Fact]
    public void ANewFileIsSeenAfterAMiss()
    {
        var now = 0L;
        var files = new LyricsFiles(() => now);
        Assert.Null(files.Find(Music, "New", "A"));
        Put("A - New.lrc", "[00:01.00]new");
        now = LyricsFiles.RereadAfterMissMs - 1;
        Assert.Null(files.Find(Music, "New", "A")); // the folder is not read for every miss
        now++;
        Assert.NotNull(files.Find(Music, "New", "A"));
    }

    private sealed class Lrclib : HttpMessageHandler
    {
        public int Asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Asked);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""[{"trackName":"Net","artistName":"A","duration":200,"syncedLyrics":"[00:01.00]net","plainLyrics":"net"}]""", Encoding.UTF8, "application/json") });
        }
    }

    [Fact]
    public async Task TheFolderComesFirstAndLrclibOnlyForAWidgetThatMayAskIt()
    {
        Put("A - Own.lrc", "[00:01.00]own");
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new { lyrics = new { folder = Music }, pages = new[] { new { id = "p", title = "P", enabled = true, widgets = new object[] {
            new { id = "on", type = "lyrics", x = 0, y = 0, w = 6, h = 3, options = new { lookup = true } },
            new { id = "off", type = "lyrics", x = 6, y = 0, w = 6, h = 3, options = new { lookup = false } },
            new { id = "clock", type = "clock", x = 0, y = 3, w = 6, h = 3 } } } } }));
        var lrclib = new Lrclib();
        using var lyrics = new LyricsService(new ConfigStore(path), NullLogger<LyricsService>.Instance, lrclib);
        Task<LyricsResult> Ask(string title, string widget) => lyrics.ForAsync(new MediaSnapshot("Spotify", title, "A", "", true, 1000, 200_000, 0, true), null, "p/" + widget, CancellationToken.None);

        foreach (var widget in new[] { "on", "off" })
        {
            var own = await Ask("Own", widget);
            Assert.Equal(("ok", "[00:01.00]own", "file"), (own.Status, own.Synced, own.Source));
        }
        Assert.Equal(0, lrclib.Asked);
        var net = await Ask("Net", "on");
        Assert.Equal(("ok", "[00:01.00]net", null), (net.Status, net.Synced, net.Source));
        Assert.True(lrclib.Asked > 0);
        var asked = lrclib.Asked;
        Assert.Equal("notfound", (await Ask("Net", "off")).Status); // not the answer the other widget got
        Assert.Equal("off", (await Ask("Own", "clock")).Status);
        Assert.Equal(asked, lrclib.Asked);
    }

    [Fact]
    public void ThePhoneLearnsOnlyThatThereIsAFolder()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new { lyrics = new { folder = " " + Music + " " } }));
        var json = JsonSerializer.Serialize(new ConfigStore(path).Get().ToPublic(), JsonSerializerOptions.Web);
        Assert.Contains("\"lyrics\":{\"files\":true}", json);
        Assert.DoesNotContain(JsonSerializer.Serialize(Music).Trim('"'), json);
        Assert.False(Lan.AllowedOverLan(new PathString("/api/lyrics/files")));
        File.WriteAllText(path, """{"lyrics":null}""");
        Assert.Contains("\"lyrics\":{\"files\":false}", JsonSerializer.Serialize(new ConfigStore(path).Get().ToPublic(), JsonSerializerOptions.Web));
    }
}
