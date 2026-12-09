using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

/// <summary>The summary the desk display gets: short, free of secrets, and unchanged while nothing worth showing changes.</summary>
public class DisplayFeedTests
{
    private static Approval Card(string detail, long expires = 90_000, string kind = "permission") =>
        new("id1", "Claude", "s1", "my-project", "/Users/someone/private/path", "Bash", detail, null, 1_000, expires, kind);

    private static AgentSession Row(string status, string project, long since, string? waiting = null) =>
        new("id-" + project, "claude", project, project, status, waiting, since, since);

    private static JsonElement Frame(IReadOnlyList<Approval>? a = null, IReadOnlyList<AgentSession>? s = null,
        IReadOnlyList<QuotaProvider>? q = null, PcSnapshot? pc = null, IReadOnlyList<PanelEvent>? e = null) =>
        JsonSerializer.SerializeToElement(DisplayFeed.Build("HOST", a ?? [], s ?? [], q ?? [], pc, e ?? []), new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact(DisplayName = "a card's detail is cut short, control characters go, and the working folder never appears")]
    public void NeedIsShortAndClean()
    {
        var f = Frame(a: [Card("rm -rf\n" + new string('x', 500))]);
        var need = f.GetProperty("need")[0];
        var detail = need.GetProperty("detail").GetString()!;
        Assert.True(detail.Length <= DisplayFeed.DetailMax);
        Assert.DoesNotContain('\n', detail);
        Assert.Equal("my-project", need.GetProperty("proj").GetString());
        Assert.Equal(90_000, need.GetProperty("exp").GetInt64());
        Assert.DoesNotContain("/Users/someone", f.GetRawText());
    }

    [Fact(DisplayName = "agents are ordered by what needs the user first, then busy, then idle, and states use five words")]
    public void AgentsAreRankedByAttention()
    {
        var f = Frame(s: [Row("idle", "a", 1), Row("busy", "b", 2), Row("waiting", "c", 3), Row("failed", "d", 4), Row("completed", "e", 5), Row("something-new", "f", 6)]);
        var order = f.GetProperty("agents").EnumerateArray().Select(x => x.GetProperty("proj").GetString() + ":" + x.GetProperty("st").GetString()).ToArray();
        Assert.Equal(["c:wait", "d:fail", "b:busy", "e:done", "a:idle", "f:idle"], order);
        // a status the agent has never named still shows as waiting when the row says what it waits for
        Assert.Equal("wait", DisplayFeed.StatusOf(Row("unknown", "x", 1, waiting: "permission")));
    }

    [Fact(DisplayName = "each provider shows its fullest window, and the warning follows how full or how far ahead of pace it is")]
    public void QuotaShowsTheFullestWindow()
    {
        QuotaProvider P(string name, params QuotaLimit[] l) => new("id", name, "Pro", l, null, null, null);
        QuotaLimit L(string label, double pct, long? reset = null, double? delta = null, bool? onTrack = null) =>
            new(label, pct, reset, null, "ok", null, delta, null, onTrack);
        var f = Frame(q: [P("Claude", L("5h", 30), L("7d", 62, 5_000_000)), P("Codex", L("5h", 92)), P("Grok", L("m", 55, null, 20, false)), P("Idle", L("5h", 10))]);
        var q = f.GetProperty("quota").EnumerateArray().ToDictionary(x => x.GetProperty("p").GetString()!);
        Assert.Equal(62, q["Claude"].GetProperty("pct").GetInt32());
        Assert.Equal("7d", q["Claude"].GetProperty("l").GetString());
        Assert.Equal(5_000_000, q["Claude"].GetProperty("reset").GetInt64());
        Assert.Equal(0, q["Claude"].GetProperty("warn").GetInt32());
        Assert.Equal(2, q["Codex"].GetProperty("warn").GetInt32()); // nearly out
        Assert.Equal(2, q["Grok"].GetProperty("warn").GetInt32());  // 55% but 20 points ahead of pace
        Assert.Equal(0, q["Idle"].GetProperty("warn").GetInt32());
        // fullest provider first; one that failed to read is left out
        Assert.Equal("Codex", f.GetProperty("quota")[0].GetProperty("p").GetString());
        Assert.Empty(Frame(q: [new QuotaProvider("id", "Broken", "", [L("5h", 99)], null, null, "boom")]).GetProperty("quota").EnumerateArray());
    }

    [Fact(DisplayName = "the same PC reading gives the same frame, and a quiet network does not flicker")]
    public void PcIsQuantizedAndFrameHasNoClock()
    {
        PcSnapshot Pc(double down) => new(41.4, 55, "cpu", 12.34, 32, null, down, 10_000, [new DiskInfo("c", 100, 400)], 99);
        var a = Frame(pc: Pc(120_000)).GetRawText();
        Assert.Equal(a, Frame(pc: Pc(140_000)).GetRawText()); // 120 and 140 kB/s are both "100": steps of 50
        Assert.NotEqual(a, Frame(pc: Pc(400_000)).GetRawText());
        var pc = Frame(pc: Pc(0)).GetProperty("pc");
        Assert.Equal(41, pc.GetProperty("cpu").GetInt32());
        Assert.Equal(39, pc.GetProperty("ram").GetInt32());
        Assert.Equal(25, pc.GetProperty("disk").GetInt32());
        Assert.Equal(JsonValueKind.Null, pc.GetProperty("gpu").ValueKind);
        // the endpoint adds "now"; the content itself carries no clock, or every second would be a new frame
        Assert.False(Frame().TryGetProperty("now", out _));
    }

    [Fact(DisplayName = "only notifications reach the display, as a title and a text, the latest three")]
    public void NotesAreNotificationsOnly()
    {
        PanelEvent Ev(long seq, string kind, object data) => new(seq, kind, JsonSerializer.SerializeToElement(data), seq);
        var f = Frame(e: [Ev(1, "goto", new { page = "x" }), Ev(2, "notify", new { title = "Build", text = "failed" }), Ev(3, "notify", new { text = "just text" }),
            Ev(4, "notify", new { title = "T4", text = "b4" }), Ev(5, "notify", new { title = "T5", text = "b5" })]);
        var notes = f.GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("seq").GetInt64()).ToArray();
        Assert.Equal([3L, 4L, 5L], notes);
        Assert.Equal("just text", f.GetProperty("notes")[0].GetProperty("t").GetString());
    }
}
