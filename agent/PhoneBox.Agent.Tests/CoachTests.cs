using System.Buffers.Binary;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>The Call coach hears only after a tap that says everyone knows, sends the call only to the servers set, and forgets it at the end.</summary>
public sealed class CoachTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"phonebox-coach-{Guid.NewGuid():N}.json");
    private readonly Channel<DeckAudioPacket> _sound = Channel.CreateUnbounded<DeckAudioPacket>();
    private readonly List<(string Url, string? Auth, string Body)> _sent = [];
    private int _captures;
    private bool _authorized = true;
    private string _chosen = "";
    private Func<(HttpStatusCode, string)> _answer = () => (HttpStatusCode.OK, """{"text":"The budget isn't fixed yet."}""");
    private Coach? _coach;

    public void Dispose() { _coach?.Dispose(); try { File.Delete(_path); } catch { } }

    private sealed class Handler(CoachTests t) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = await r.Content!.ReadAsStringAsync(ct);
            lock (t._sent) t._sent.Add((r.RequestUri!.ToString(), r.Headers.Authorization?.ToString(), body));
            var (status, text) = t._answer();
            return new(status) { Content = new StringContent(text) };
        }
    }

    private void Save(string coach = """ "speechUrl": "http://127.0.0.1:8080", "speechModel": "small", "speechKey": "secret" """, bool control = true) =>
        File.WriteAllText(_path, $$"""
            { "coach": { {{coach}} }, "pages": [ { "id": "p", "title": "P", "widgets": [
                { "id": "c", "type": "coach", "x": 0, "y": 0, "w": 8, "h": 6, "options": { "control": {{(control ? "true" : "false")}}, "topics": ["Problem", "Budget"] } } ] } ] }
            """);

    private Coach Make(string? unavailable = null, int leaseMs = 45_000) => _coach = new Coach(new ConfigStore(_path), ct => { Interlocked.Increment(ref _captures); return _sound.Reader.ReadAllAsync(ct); },
        _ => Task.FromResult(unavailable), new CoachSpeech(new Handler(this)), NullLogger.Instance) { CheckMs = 20, LeaseMs = leaseMs, Chosen = () => _chosen };

    private Task<(int Status, string? Error)> Start(Coach c, bool told = true) => c.Start("", "p/c", told, () => _authorized, default);

    private static JsonObject State(Coach c) => JsonSerializer.SerializeToNode(c.State("", "p/c"))!.AsObject();

    private static bool Heard(JsonObject s) => s["said"]?.AsArray().Count > 0;

    private static async Task<JsonObject> Until(Coach c, Func<JsonObject, bool> ok)
    {
        for (var i = 0; i < 500; i++) { var s = State(c); if (ok(s)) return s; await Task.Delay(10); }
        throw new Xunit.Sdk.XunitException("never happened: " + State(c));
    }

    private static DeckAudioPacket Sound(double seconds, double volume = 0.2, int rate = 48000, bool floats = false)
    {
        var n = (int)(seconds * rate);
        var size = floats ? 4 : 2;
        var bytes = new byte[n * 2 * size];
        for (var i = 0; i < n * 2; i++)
        {
            var v = volume * Math.Sin(i / 2 * 2 * Math.PI * 300 / rate);
            if (floats) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), (float)v);
            else BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), (short)(v * 32767));
        }
        return new(rate, 2, size * 8, floats ? "IeeeFloat" : "Pcm", Convert.ToBase64String(bytes));
    }

    private void Say() { _sound.Writer.TryWrite(Sound(1)); _sound.Writer.TryWrite(Sound(0.8, 0)); }

    [Fact]
    public async Task NothingIsHeardUntilEveryoneKnowsAndTheWidgetAllowsIt()
    {
        Save(control: false);
        Assert.Equal(403, (await Start(Make())).Status);
        Assert.Equal("off", (string?)State(_coach!)["state"]);
        Save("");
        Assert.Equal(403, (await Start(Make())).Status);
        Assert.Equal("setup", (string?)State(_coach!)["state"]);
        Save();
        Assert.Equal(400, (await Start(Make(), told: false)).Status);
        Assert.Equal((503, "no tools"), await Start(Make("no tools")));
        Assert.Equal(0, _captures);
        Assert.Null(_coach!.State("", "p/other"));
    }

    [Fact]
    public async Task AServerOnTheInternetNeedsItsOwnSwitchAndIsNamed()
    {
        const string online = """ "speechUrl": "https://api.example.com/v1" """;
        Save(online);
        Assert.Equal(403, (await Start(Make())).Status);
        Assert.Equal("online", (string?)State(_coach!)["state"]);
        Save(online + """, "allowOnline": true """);
        Assert.Equal(200, (await Start(Make())).Status);
        Assert.Equal("api.example.com", (string?)State(_coach!)["online"]);
        Assert.Equal("", CoachConfig.CleanUrl("http://api.example.com")); // never in the clear over the internet
        Assert.Equal("http://192.168.1.5:8080", CoachConfig.CleanUrl("192.168.1.5:8080"));
    }

    [Fact]
    public async Task WhatChangesWhileTheStartWaitsCounts()
    {
        Save();
        var c = _coach = new Coach(new ConfigStore(_path), ct => { Interlocked.Increment(ref _captures); return _sound.Reader.ReadAllAsync(ct); },
            _ => { _authorized = false; return Task.FromResult<string?>(null); }, new CoachSpeech(new Handler(this)), NullLogger.Instance);
        Assert.Equal(403, (await Start(c)).Status);
        Assert.Equal(("ready", 0), ((string?)State(c)["state"], _captures));
    }

    [Theory]
    [InlineData("http://speech:9/v1/x", "203.0.113.7")]
    [InlineData("https://pc.tailnet.ts.net:9/v1/x", "203.0.113.7")]
    public async Task ALocalNameThatLeadsToTheInternetIsNotReached(string url, string address)
    {
        Assert.False(CoachConfig.IsOnline(url));
        using var http = new HttpClient(CoachSpeech.Handler((_, _) => Task.FromResult<IPAddress[]>([IPAddress.Parse(address)])));
        var e = await Assert.ThrowsAsync<HttpRequestException>(() => http.PostAsync(url, new StringContent("x")));
        Assert.Contains("no address", e.ToString());
    }

    [Fact]
    public async Task ALocalNameIsReachedOnThisComputer()
    {
        using var server = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        server.Start();
        var asked = Task.Run(async () =>
        {
            using var s = await server.AcceptSocketAsync();
            await s.ReceiveAsync(new byte[4096]);
            await s.SendAsync("HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nok"u8.ToArray());
        });
        using var http = new HttpClient(CoachSpeech.Handler((_, _) => Task.FromResult<IPAddress[]>([IPAddress.Parse("203.0.113.7"), IPAddress.Loopback])));
        Assert.Equal("ok", await http.GetStringAsync($"http://speech:{((IPEndPoint)server.LocalEndpoint).Port}/"));
        await asked;
    }

    [Fact]
    public async Task WhatIsSaidReachesThePhoneAndTopicsAreTickedByHand()
    {
        Save();
        var c = Make();
        Assert.Equal(200, (await Start(c)).Status);
        Assert.Equal(409, (await Start(c)).Status);
        Say();
        var s = await Until(c, Heard);
        Assert.Equal("The budget isn't fixed yet.", (string?)s["said"]![0]!["text"]);
        lock (_sent)
        {
            var (url, auth, body) = Assert.Single(_sent);
            Assert.Equal(("http://127.0.0.1:8080/v1/audio/transcriptions", "Bearer secret"), (url, auth));
            Assert.Contains("small", body);
        }
        Assert.All(s["topics"]!.AsArray(), t => Assert.False((bool)t!["done"]!));
        Assert.True(c.Tick("", "p/c", 1, true));
        Assert.False(c.Tick("", "p/c", 9, true));
        Assert.False(c.Tick("another phone", "p/c", 0, true));
        Assert.Equal([false, true], State(c)["topics"]!.AsArray().Select(t => (bool)t!["done"]!));
        // only the last lines are kept
        for (var i = 0; i < Coach.ShownLines + 2; i++) { Say(); var id = i + 2; await Until(c, x => (int)x["said"]!.AsArray()[^1]!["id"]! == id); }
        Assert.Equal(Coach.ShownLines, State(c)["said"]!.AsArray().Count);
    }

    [Fact]
    public async Task AStopBeforeTheOutputIsOpenedLeavesItClosed()
    {
        Save();
        var (asked, go) = (new TaskCompletionSource(), new TaskCompletionSource<string?>());
        using var c = new Coach(new ConfigStore(_path), ct => { Interlocked.Increment(ref _captures); return _sound.Reader.ReadAllAsync(ct); },
            _ => Task.FromResult<string?>(null), new CoachSpeech(new Handler(this)), NullLogger.Instance) { CheckMs = 20, Output = _ => { asked.TrySetResult(); return go.Task; } };
        await Start(c);
        await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(c.Stop("", "p/c"));
        go.SetResult(null); // the worker goes on in here, up to its next wait
        await Task.Delay(100);
        Assert.Equal(0, _captures);
    }

    [Fact]
    public async Task StopEndsItAndForgets()
    {
        Save();
        var c = Make();
        await Start(c);
        Say();
        await Until(c, Heard);
        Assert.False(c.Stop("another phone", "p/c"));
        Assert.True(c.Stop("", "p/c"));
        var s = State(c);
        Assert.Equal("ready", (string?)s["state"]);
        Assert.DoesNotContain("budget isn", s.ToString());
        Assert.False(c.Stop("", "p/c"));
    }

    [Theory]
    [InlineData("option")]
    [InlineData("server")]
    [InlineData("key")]
    [InlineData("silent phone")]
    [InlineData("another output chosen")]
    public async Task ItEndsByItself(string why)
    {
        Save();
        var c = Make(leaseMs: why == "silent phone" ? 100 : 45_000);
        await Start(c);
        if (why == "silent phone") { await Task.Delay(600); Assert.Equal("ready", (string?)State(c)["state"]); return; }
        if (why == "another output chosen") { _chosen = "headset"; await Until(c, s => (string?)s["state"] == "ready"); return; }
        if (why == "key") _authorized = false;
        else if (why == "option") Save(control: false);
        else Save(""" "speechUrl": "http://127.0.0.1:9999" """);
        File.SetLastWriteTimeUtc(_path, DateTime.UtcNow.AddSeconds(5));
        await Until(c, s => (string?)s["state"] is "ready" or "off");
    }

    [Fact]
    public async Task AFailingServerIsNamedAndTheNextPieceClearsIt()
    {
        Save();
        var good = _answer;
        _answer = () => (HttpStatusCode.Unauthorized, "");
        var c = Make();
        await Start(c);
        Say();
        var s = await Until(c, s => s["error"] is not null);
        Assert.Equal("key", (string?)s["error"]);
        _answer = () => (HttpStatusCode.InternalServerError, "");
        Say();
        await Until(c, s => (string?)s["error"] == "speech");
        _answer = good;
        Say();
        await Until(c, s => Heard(s) && s["error"] is null);
        _answer = () => (HttpStatusCode.OK, "[]"); // JSON, but no answer: the session goes on
        Say();
        await Until(c, s => (string?)s["error"] == "speech");
        _answer = good;
        Say();
        await Until(c, s => Heard(s) && s["error"] is null);
    }

    [Fact]
    public async Task HeadphonesPluggedInDuringTheCallDoNotEndIt()
    {
        Save();
        var c = _coach = new Coach(new ConfigStore(_path), ct => Interlocked.Increment(ref _captures) == 1 ? Once() : _sound.Reader.ReadAllAsync(ct),
            _ => Task.FromResult<string?>(null), new CoachSpeech(new Handler(this)), NullLogger.Instance) { CheckMs = 20 };
        static async IAsyncEnumerable<DeckAudioPacket> Once() { await Task.Yield(); yield return Sound(0.1); }
        await Start(c);
        Say();
        await Until(c, Heard);
        Assert.Equal(2, _captures);
    }

    [Fact]
    public async Task ASilenceFollowsTheOutputOnlyWhenItChanged()
    {
        Save();
        var output = "speakers";
        var c = _coach = new Coach(new ConfigStore(_path), ct => { Interlocked.Increment(ref _captures); return _sound.Reader.ReadAllAsync(ct); },
            _ => Task.FromResult<string?>(null), new CoachSpeech(new Handler(this)), NullLogger.Instance) { CheckMs = 20, Output = _ => Task.FromResult<string?>(output) };
        await Start(c);
        await Until(c, _ => _captures == 1);
        for (var i = 0; i < 40; i++) _sound.Writer.TryWrite(new(48000, 2, 16, "Pcm", null));
        Say();
        await Until(c, Heard);
        Assert.Equal(1, _captures);
        var before = State(c)["said"]!.AsArray().Count;
        output = "headphones";
        for (var i = 0; i < 5; i++) _sound.Writer.TryWrite(Sound(0.5, 0.001)); // line noise is a silence too
        await Until(c, s => _captures == 2 && (string?)s["state"] == "listening");
        Say();
        await Until(c, s => s["said"]!.AsArray().Count > before);
    }

    [Theory]
    [InlineData(48000, false)]
    [InlineData(44100, true)]
    [InlineData(16000, false)]
    [InlineData(8000, true)] // a headset in call mode
    public void SpeechIsCutAtPausesTo16KHzMono(int rate, bool floats)
    {
        var cutter = new SpeechCutter();
        Assert.Empty(cutter.Feed(Sound(2, 0.001, rate, floats))); // line noise
        Assert.Empty(cutter.Feed(Sound(0.1, 0.2, rate, floats))); // a click
        Assert.Empty(cutter.Feed(new(rate, 2, 16, "Pcm", null)));
        Assert.Empty(cutter.Feed(Sound(1.5, 0.2, rate, floats)));
        var wav = Assert.Single(cutter.Feed(Sound(0.7, 0, rate, floats)));
        Assert.Equal(16000, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24)));
        Assert.Equal(1, BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22)));
        Assert.InRange((wav.Length - 44) / 32000.0, 2.0, 2.4); // the speech and the pause that ended it
        Assert.InRange(cutter.Feed(Sound(25, 0.2, rate, floats)).Count(), 2, 3); // a long speech comes in pieces
    }

    [Theory]
    [InlineData("[BLANK_AUDIO]", "")]
    [InlineData(" (upbeat music) ♪ ", "")]
    [InlineData(" We need it\nby March. ", "We need it by March.")]
    [InlineData("बजट अभी तय नहीं है", "बजट अभी तय नहीं है")]
    public void SoundsAreNotWords(string heard, string shown) => Assert.Equal(shown, CoachSpeech.Said(heard));

    [Theory]
    [InlineData("http://h:1", "http://h:1/v1/audio/transcriptions")]
    [InlineData("https://h/v1/", "https://h/v1/audio/transcriptions")]
    [InlineData("https://h/v1beta/openai/", "https://h/v1beta/openai/audio/transcriptions")]
    public void TheVersionIsAddedOnce(string url, string full) => Assert.Equal(full, CoachSpeech.Endpoint(url, "audio/transcriptions").ToString());

    [Fact]
    public void TheKeyNeverLeavesAndFollowsItsAddress()
    {
        var stored = new CoachConfig { SpeechUrl = "http://127.0.0.1:1", SpeechKey = "a" };
        var page = JsonSerializer.SerializeToNode(new { coach = new { speechKey = "a" } })!.AsObject();
        CoachConfig.Redact(page);
        Assert.Equal("""{"coach":{"speechKeySet":true}}""", page.ToJsonString());
        var same = new AgentConfig { Coach = new() { SpeechUrl = "127.0.0.1:1" } };
        Assert.True(CoachConfig.KeepKey(same, stored));
        Assert.Equal("a", same.Coach.SpeechKey);
        Assert.False(CoachConfig.KeepKey(new AgentConfig { Coach = new() { SpeechUrl = "http://127.0.0.1:2" } }, stored));
        Assert.False(CoachConfig.KeepKey(new AgentConfig { Coach = new() { SpeechUrl = "127.0.0.1:1", SpeechKey = "" } }, stored)); // removed
        Assert.DoesNotContain("speechUrl", JsonSerializer.Serialize(new AgentConfig { Coach = stored }.ToPublic()), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void APhoneAndABrowserWithFullControlReachIt()
    {
        foreach (var path in (string[])["/api/coach", "/api/coach/start", "/api/coach/stop", "/api/coach/tick"])
        {
            Assert.True(Lan.AllowedOverLan(new PathString(path)));
            Assert.True(BrowserPanel.AllowedForBrowser(new PathString(path)));
        }
        Assert.False(Lan.AllowedOverLan(new PathString("/api/coach/other")));
    }
}
