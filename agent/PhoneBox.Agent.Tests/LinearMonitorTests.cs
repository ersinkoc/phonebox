using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PhoneBox.Agent;
using Xunit;

/// <summary>Linear as a source of the Task board widget, against answers written after its public schema.</summary>
public sealed class LinearMonitorTests : IDisposable
{
    private const string Key = "lin_api_secret0123456789";
    private readonly string _dir = Directory.CreateTempSubdirectory("pb-linear-").FullName;
    private readonly FakeTime _time = new(DateTimeOffset.Parse("2026-12-08T12:00:00Z"));
    private readonly FakeLinear _linear = new();
    private readonly ListLogger<LinearMonitor> _log = new();
    private static int _saves;

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static string Json(bool enabled = true, string? apiKey = Key, string source = "linear", bool pageEnabled = true, bool open = false) =>
        JsonSerializer.Serialize(new
        {
            linear = new { enabled, apiKey },
            pages = new[]
            {
                new { id = "home", title = "Home", enabled = true, widgets = Array.Empty<object>() },
                new { id = "p", title = "P", enabled = pageEnabled, widgets = new object[]
                {
                    new { id = "t", type = "trello", x = 0, y = 0, w = 4, h = 4, options = new { source, openIssue = open } },
                    new { id = "other", type = "trello", x = 4, y = 0, w = 4, h = 4, options = new { source } },
                } },
            },
        });

    private (ConfigStore Store, LinearMonitor Monitor, List<Uri> Opened) Start(string json)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, json);
        var store = new ConfigStore(path);
        var opened = new List<Uri>();
        return (store, new LinearMonitor(store, _log, _linear, _time) { Opener = opened.Add }, opened);
    }

    private static void Save(ConfigStore store, string json)
    {
        File.WriteAllText(store.Path, json);
        File.SetLastWriteTimeUtc(store.Path, DateTime.UtcNow.AddSeconds(5 * Interlocked.Increment(ref _saves)));
    }

    private static Task Tick(LinearMonitor monitor) => monitor.Tick(CancellationToken.None);
    private static JiraSnapshot Shown(LinearMonitor monitor) => monitor.Board(null, "p/t")!.Snapshot;

    private static string Node(string id, string? due = null, int priority = 0, string label = "No priority", string? url = null, string title = "Title") =>
        JsonSerializer.Serialize(new { identifier = id, title, url = url ?? "https://linear.app/example/issue/" + id, dueDate = due, priority, priorityLabel = label, state = new { name = "Todo" } });
    private static string Page(IEnumerable<string> nodes, string? next = null) =>
        $$"""{"data":{"viewer":{"assignedIssues":{"nodes":[{{string.Join(',', nodes)}}],"pageInfo":{"hasNextPage":{{(next is null ? "false" : "true")}},"endCursor":{{JsonSerializer.Serialize(next)}} } } } } }""";

    private sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeLinear : HttpMessageHandler
    {
        public readonly List<(HttpMethod Method, string Uri, string? Auth, JsonObject Body)> Calls = [];
        public Func<int, HttpResponseMessage> Answer = _ => Ok(Page([Node("ENG-1")]));
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Calls.Add((r.Method, r.RequestUri!.AbsoluteUri, string.Join(' ', r.Headers.GetValues("Authorization")), JsonNode.Parse(await r.Content!.ReadAsStringAsync(ct))!.AsObject()));
            return Answer(Calls.Count - 1);
        }
    }

    private static HttpResponseMessage Ok(string body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    // ---------------------------------------------------------------- what is sent

    [Fact]
    public async Task OnlyTheOneQueryIsSentAndItChangesNothing()
    {
        _linear.Answer = n => Ok(n == 0 ? Page([Node("ENG-1")], "cursor-1") : Page([Node("ENG-2")]));
        var (_, monitor, _) = Start(Json());
        await Tick(monitor);
        Assert.Equal(2, _linear.Calls.Count);
        foreach (var call in _linear.Calls)
        {
            Assert.Equal((HttpMethod.Post, "https://api.linear.app/graphql", Key), (call.Method, call.Uri, call.Auth));
            Assert.Equal(["query", "variables"], call.Body.Select(p => p.Key));
            Assert.Equal(LinearMonitor.Query, call.Body["query"]!.GetValue<string>());
        }
        Assert.Equal([null, "cursor-1"], _linear.Calls.Select(c => c.Body["variables"]!["after"]?.GetValue<string>()));
        // one operation, a query
        Assert.Matches(@"^query\(\$after: String\) \{", LinearMonitor.Query);
        Assert.DoesNotMatch(new Regex(@"mutation|subscription|\bissue(Create|Update|Delete|Archive)", RegexOptions.IgnoreCase), LinearMonitor.Query);
        // and nothing of an issue but the fields the phone gets, its address and its order
        Assert.Contains("nodes { identifier title url dueDate priority priorityLabel state { name } }", LinearMonitor.Query);
    }

    [Fact]
    public void NoFileOfTheAgentHasALinearMutation()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "PhoneBox.Agent", "Integrations", "Linear"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var files = Directory.GetFiles(Path.Combine(dir.FullName, "PhoneBox.Agent"), "Linear*.cs", SearchOption.AllDirectories);
        Assert.Contains(files, f => Path.GetFileName(f) == "LinearMonitor.cs");
        Assert.All(files, f => Assert.DoesNotContain("mutation", File.ReadAllText(f), StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task NothingIsSentWhileLinearIsOffOrNoTaskBoardShowsItOrWithoutAUsableKey()
    {
        foreach (var json in new[] { Json(enabled: false), Json(source: "trello"), Json(pageEnabled: false) }) await Tick(Start(json).Monitor);
        foreach (var key in new[] { null, "", "two words", "short" })
        {
            var (_, monitor, _) = Start(Json(apiKey: key));
            await Tick(monitor);
            Assert.Equal("setup", Shown(monitor).ErrorKind);
        }
        Assert.Empty(_linear.Calls);
    }

    [Fact]
    public async Task ItIsReadEveryFiveMinutesAndNoFurtherPageOnceItIsTurnedOff()
    {
        var (store, monitor, _) = Start(Json());
        await Tick(monitor);
        _time.Now += TimeSpan.FromMinutes(4);
        await Tick(monitor);
        Assert.Single(_linear.Calls);
        _time.Now += TimeSpan.FromMinutes(1);
        _linear.Answer = _ => { Save(store, Json(enabled: false)); return Ok(Page([Node("ENG-9")], "more")); };
        await Tick(monitor);
        Assert.Equal(2, _linear.Calls.Count);
        Assert.Empty(Shown(monitor).Issues);
    }

    // ---------------------------------------------------------------- what the phone gets

    [Fact]
    public async Task TheIssuesComeByDueDateThenPriorityWithFiveFieldsOnly()
    {
        _linear.Answer = _ => Ok(Page([Node("ENG-1"), Node("ENG-2", priority: 4, label: "Low"), Node("ENG-3", "2026-12-20", 3, "Medium"), Node("ENG-4", "2026-12-20", 1, "Urgent"),
            Node("ENG-5", "2026-12-09", title: "A\u0007b"), Node("not a key"), "7", """{"identifier":"ENG-6"}"""]));
        var (_, monitor, _) = Start(Json());
        await Tick(monitor);
        var shown = Shown(monitor);
        Assert.True(shown.Connected);
        Assert.Equal(["ENG-5", "ENG-4", "ENG-3", "ENG-2", "ENG-1", "ENG-6"], shown.Issues.Select(i => i.Key));
        Assert.Equal(new JiraIssue("ENG-4", "Title", "Todo", "Urgent", "2026-12-20"), shown.Issues[1]);
        Assert.Null(shown.Issues[4].Priority); // "No priority" is none
        var sent = JsonSerializer.Serialize(monitor.Board(null, "p/t"));
        Assert.DoesNotContain("linear.app", sent);
        Assert.DoesNotContain(Key, sent);
        Assert.Null(monitor.Board(null, "home/t"));
    }

    [Fact]
    public async Task AReadingHasLimits()
    {
        _linear.Answer = n => Ok(Page(Enumerable.Range(0, 100).Select(i => Node($"ENG-{n * 100 + i}")), "c" + n));
        var (_, many, _) = Start(Json());
        await Tick(many);
        Assert.Equal((2, LinearMonitor.MaxIssues), (_linear.Calls.Count, Shown(many).Issues.Count));
        _linear.Calls.Clear();
        _linear.Answer = n => Ok(Page([Node("ENG-" + n)], "c" + n));
        await Tick(Start(Json()).Monitor);
        Assert.Equal(LinearMonitor.MaxPages, _linear.Calls.Count);
    }

    // ---------------------------------------------------------------- failures

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task ARefusedKeyIsNotSentAgainUntilItChanges(HttpStatusCode status)
    {
        var (store, monitor, _) = Start(Json());
        await Tick(monitor);
        _time.Now += LinearMonitor.PollEvery;
        _linear.Answer = _ => Ok("""{"errors":[{"message":"Authentication required, not authenticated"}]}""", status);
        await Tick(monitor);
        Assert.Equal(("refused", 0), (Shown(monitor).ErrorKind, Shown(monitor).Issues.Count));
        foreach (var json in new[] { Json(), Json(enabled: false), Json() })
        {
            Save(store, json);
            _time.Now += TimeSpan.FromDays(1);
            await Tick(monitor);
        }
        Assert.Equal((2, "refused"), (_linear.Calls.Count, Shown(monitor).ErrorKind));
        _linear.Answer = _ => Ok(Page([Node("ENG-1")]));
        Save(store, Json(apiKey: Key + "new"));
        await Tick(monitor);
        Assert.Equal((3, true), (_linear.Calls.Count, Shown(monitor).Connected));
        Assert.DoesNotContain(_log.Lines, l => l.Contains(Key) || l.Contains("ENG-") || l.Contains("Authentication"));
    }

    [Theory]
    [InlineData("""{"errors":[{"message":"x"}],"data":{"viewer":{"assignedIssues":{"nodes":[],"pageInfo":{"hasNextPage":false}}}}}""", 200)]
    [InlineData("""{"data":{"viewer":null}}""", 200)]
    [InlineData("<html>", 200)]
    [InlineData("""{"errors":[{"extensions":{"code":"RATELIMITED"}}]}""", 429)]
    [InlineData("", 503)]
    public async Task AfterAnyOtherFailureTheLastIssuesStayAndItTriesAgain(string body, int status)
    {
        var (_, monitor, _) = Start(Json());
        await Tick(monitor);
        _time.Now += LinearMonitor.PollEvery;
        _linear.Answer = _ => Ok(body, (HttpStatusCode)status);
        await Tick(monitor);
        var shown = Shown(monitor);
        Assert.Equal((false, "failed", 1), (shown.Connected, shown.ErrorKind, shown.Issues.Count));
        _linear.Answer = _ => Ok(Page([]));
        _time.Now += TimeSpan.FromSeconds(59);
        await Tick(monitor);
        Assert.Equal(2, _linear.Calls.Count);
        _time.Now += TimeSpan.FromSeconds(1);
        await Tick(monitor);
        Assert.True(Shown(monitor).Connected);
    }

    [Fact]
    public async Task TheWaitLinearAsksForIsKept()
    {
        _linear.Answer = _ => { var r = Ok("", HttpStatusCode.TooManyRequests); r.Headers.RetryAfter = new(TimeSpan.FromMinutes(40)); return r; };
        var (store, monitor, _) = Start(Json());
        await Tick(monitor);
        // also when Linear is turned off, or its widget removed, and put back meanwhile
        foreach (var json in new[] { Json(enabled: false), Json(), Json(source: "trello"), Json() })
        {
            Save(store, json);
            await Tick(monitor);
        }
        _time.Now += TimeSpan.FromMinutes(39);
        await Tick(monitor);
        Assert.Single(_linear.Calls);
        _time.Now += TimeSpan.FromMinutes(1);
        await Tick(monitor);
        Assert.Equal(2, _linear.Calls.Count);
    }

    [Fact]
    public async Task EachKeyKeepsItsOwnWait()
    {
        _linear.Answer = _ => { var r = Ok("", HttpStatusCode.TooManyRequests); r.Headers.RetryAfter = new(TimeSpan.FromMinutes(40)); return r; };
        var (store, monitor, _) = Start(Json());
        await Tick(monitor);
        Save(store, Json(apiKey: Key + "second"));
        await Tick(monitor); // a new key has no wait yet, and gets its own
        Assert.Equal([Key, Key + "second"], _linear.Calls.Select(c => c.Auth));
        Save(store, Json());
        _time.Now += TimeSpan.FromMinutes(39);
        await Tick(monitor);
        Assert.Equal(2, _linear.Calls.Count);
        _time.Now += TimeSpan.FromMinutes(1);
        await Tick(monitor);
        Assert.Equal((3, Key), (_linear.Calls.Count, _linear.Calls[^1].Auth));
    }

    // ---------------------------------------------------------------- opening an issue

    [Fact]
    public async Task AnIssueOpensOnlyForAWidgetWithItsOptionFromItsCurrentListAndOnLinear()
    {
        _linear.Answer = _ => Ok(Page([Node("ENG-1"), Node("ENG-2", url: "https://linear.app.example.com/x"), Node("ENG-3", url: "file:///etc/passwd"), Node("ENG-4", url: "http://linear.app/x")]));
        var (store, monitor, opened) = Start(Json(open: true));
        await Tick(monitor);
        var list = monitor.Board(null, "p/t")!.List;
        foreach (var key in new[] { "ENG-2", "ENG-3", "ENG-4", "ENG-5", null }) Assert.False(monitor.Open(null, "p/t", key, list));
        Assert.False(monitor.Open(null, "p/other", "ENG-1", list)); // its option is off
        Assert.False(monitor.Open(null, "p/t", "ENG-1", "another"));
        Assert.True(monitor.Open(null, "p/t", "ENG-1", list));
        Assert.Equal([new Uri("https://linear.app/example/issue/ENG-1")], opened);
        // another account's list has the same key
        Save(store, Json(apiKey: Key + "new", open: true));
        await Tick(monitor);
        Assert.False(monitor.Open(null, "p/t", "ENG-1", list));
        Assert.Single(opened);
    }

    // ---------------------------------------------------------------- settings

    [Fact]
    public void TheKeyIsWriteOnlyAndASaveWithoutItKeepsIt()
    {
        var config = JsonNode.Parse(Json())!.AsObject();
        LinearConfig.Redact(config);
        Assert.Equal("""{"enabled":true,"apiKeySet":true}""", config["linear"]!.ToJsonString());
        var stored = new LinearConfig { ApiKey = Key };
        var left = new AgentConfig();
        Assert.True(LinearConfig.KeepSecrets(left, stored));
        Assert.Equal(Key, left.Linear.ApiKey);
        var cleared = new AgentConfig { Linear = new() { ApiKey = "" } };
        Assert.False(LinearConfig.KeepSecrets(cleared, stored));
        Assert.Null(LinearConfig.Normalized(cleared.Linear).ApiKey);
        Assert.True(Lan.AllowedOverLan("/api/linear") && Lan.AllowedOverLan("/api/linear/open"));
    }

    [Fact]
    public void ABoardWithLinearNeedsNoTrello()
    {
        var path = Path.Combine(_dir, "t.json");
        File.WriteAllText(path, Json());
        Assert.False(TrelloMonitor.Wanted(new ConfigStore(path).Get()));
        Assert.True(LinearMonitor.Wanted(new ConfigStore(path).Get()));
        Assert.False(JiraMonitor.Wanted(new ConfigStore(path).Get()));
    }
}
