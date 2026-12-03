using System.Net;
using PhoneBox.Agent;
using Xunit;

public sealed class LyricsTranslationTests
{
    private sealed class Google(string answer) : HttpMessageHandler
    {
        public List<string> Bodies { get; } = [];
        public Uri? Address { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Address = request.RequestUri;
            Bodies.Add(WebUtility.UrlDecode(await request.Content!.ReadAsStringAsync(ct)));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) };
        }
    }

    [Fact]
    public async Task SendsOnlyDistinctWordsAndKeepsAllTimestampsAndGaps()
    {
        var google = new Google("""[["Sabah ışığı","en"],["Sessiz sokak","en"]]""");
        using var translate = new LyricsTranslation(google);
        var lyrics = new LyricsResult("ok", "Secret track", "Secret artist",
            "[ar: metadata]\n[00:01.00][00:25.00] Morning light\n[00:02.00]\n[00:03.25] Quiet street\n[00:30.00] Morning light");
        var id = LyricsTranslation.IdFor(lyrics, "tr");
        var answer = await translate.TranslateAsync(lyrics, id, "tr", CancellationToken.None);
        Assert.Equal("ok", answer.Status);
        Assert.Equal("[00:01.00][00:25.00] Sabah ışığı\n[00:02.00]\n[00:03.25] Sessiz sokak\n[00:30.00] Sabah ışığı", answer.Synced);
        Assert.Equal("translate.googleapis.com", google.Address?.Host);
        Assert.EndsWith("&tl=tr", google.Address?.Query);
        Assert.Equal("q=Morning light&q=Quiet street", Assert.Single(google.Bodies));
        Assert.Equal(answer, await translate.TranslateAsync(lyrics, id, "tr", CancellationToken.None));
        Assert.Single(google.Bodies);
    }

    [Fact]
    public async Task AStaleTrackOrLanguageNeverReachesGoogle()
    {
        var google = new Google("[]");
        using var translate = new LyricsTranslation(google);
        var lyrics = new LyricsResult("ok", Plain: "Morning light");
        var other = new LyricsResult("ok", Plain: "Quiet street");
        Assert.Equal("error", (await translate.TranslateAsync(lyrics, LyricsTranslation.IdFor(other, "tr"), "tr", CancellationToken.None)).Status);
        Assert.Equal("error", (await translate.TranslateAsync(lyrics, LyricsTranslation.IdFor(lyrics, "tr"), "tr&sl=fr", CancellationToken.None)).Status);
        Assert.Equal("error", (await translate.TranslateAsync(lyrics, LyricsTranslation.IdFor(lyrics, "tr"), "fr", CancellationToken.None)).Status);
        Assert.Empty(google.Bodies);
    }

    [Fact]
    public async Task KeepsPlainParagraphsAndRejectsMissingOrMisalignedLines()
    {
        var lyrics = new LyricsResult("ok", Plain: "One\n\nTwo");
        using var translate = new LyricsTranslation(new Google("""[["Bir","en"],["İki","en"]]"""));
        var id = LyricsTranslation.IdFor(lyrics, "tr");
        Assert.Equal("Bir\n\nİki", (await translate.TranslateAsync(lyrics, id, "tr", CancellationToken.None)).Plain);
        using var broken = new LyricsTranslation(new Google("""[["Combined","en"]]"""));
        Assert.Equal("error", (await broken.TranslateAsync(lyrics, id, "tr", CancellationToken.None)).Status);
    }
}
