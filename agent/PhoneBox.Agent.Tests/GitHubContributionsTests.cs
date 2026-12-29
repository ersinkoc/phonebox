using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

// The GitHub widget's contributions calendar: asked only while a widget shows it, and shown as soon as it is there.
public sealed class GitHubContributionsTests
{
    private const string Answer = """{"data":{"viewer":{"contributionsCollection":{"contributionCalendar":{"weeks":[{"contributionDays":[{"date":"2026-12-27","contributionCount":3},{"date":"2026-12-28","contributionCount":0}]}]}}}}}""";

    private static string Config(string options) =>
        """{"pages":[{"id":"p","title":"p","enabled":true,"widgets":[{"id":"w","type":"github","x":0,"y":0,"w":4,"h":3,"options":OPT}]}]}""".Replace("OPT", options);

    private static (GitHubMonitor Monitor, ConfigStore Store, List<string[]> Asked) Create(string options, Func<string> answer)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("pb-ghwall-").FullName, "config.json");
        File.WriteAllText(path, Config(options));
        var store = new ConfigStore(path);
        var hosts = new GitHubHosts
        {
            Run = (args, _) => Task.FromResult(args is ["--version"]
                ? new GhRun(0, "gh version 2.81.0 (2025-01-01)", "")
                : new GhRun(0, """{"hosts":{"github.com":[{"state":"success","active":true,"login":"me"}]}}""", "")),
        };
        var asked = new List<string[]>();
        var monitor = new GitHubMonitor(NullLogger<GitHubMonitor>.Instance, store, hosts)
        {
            GhRunner = (args, _) =>
            {
                if (!args.Any(a => a.Contains("contributionsCollection"))) throw new InvalidOperationException("offline");
                lock (asked) asked.Add(args);
                return Task.FromResult(answer());
            },
        };
        return (monitor, store, asked);
    }

    [Fact]
    public async Task TheCalendarIsShownWithTheReadingThatAskedForIt_AndAskedOnceInFifteenMinutes()
    {
        var (gh, store, asked) = Create("""{"layout":"contributions"}""", () => Answer);
        using var _ = gh;
        await gh.PollAsync(CancellationToken.None);
        Assert.Equal([new GhContribDay("2026-12-27", 3), new GhContribDay("2026-12-28", 0)], gh.Snapshot()!.Contributions!);
        await gh.PollAsync(CancellationToken.None);
        Assert.Single(asked);
        // another layout: gone from the summary at once, and from memory with the next reading
        Assert.Null(store.Save(Config("""{"layout":"lists"}""")));
        Assert.Null(gh.Snapshot()!.Contributions);
        await gh.PollAsync(CancellationToken.None);
        Assert.Single(asked);
        // chosen again: filled with the next reading, not a quarter of an hour later
        Assert.Null(store.Save(Config("""{"layout":"contributions"}""")));
        await gh.PollAsync(CancellationToken.None);
        Assert.Equal(2, gh.Snapshot()!.Contributions!.Count);
    }

    [Fact]
    public async Task NoCalendarIsAskedForWithoutTheLayout()
    {
        var (gh, _, asked) = Create("{}", () => Answer);
        using var __ = gh;
        await gh.PollAsync(CancellationToken.None);
        Assert.Empty(asked);
        Assert.Null(gh.Snapshot()!.Contributions);
    }

    [Fact]
    public async Task AFailedCalendarLeavesTheRestAndWaits()
    {
        var (gh, _, asked) = Create("""{"layout":"contributions"}""", () => "not json");
        using var __ = gh;
        await gh.PollAsync(CancellationToken.None);
        await gh.PollAsync(CancellationToken.None);
        Assert.Single(asked);
        Assert.NotNull(gh.Snapshot());
        Assert.Null(gh.Snapshot()!.Contributions);
    }

    [Theory]
    [InlineData("""{"layout":"contributions","days":4000}""", 365)]
    [InlineData("""{"layout":"contributions","days":60}""", 60)]
    [InlineData("""{"layout":"contributions"}""", 365)]
    [InlineData("""{"layout":"contributions","days":0}""", 365)]
    [InlineData("""{"days":60}""", 0)]
    public void AYearAtMostIsAskedFor(string options, int days)
    {
        var (gh, store, _) = Create(options, () => Answer);
        gh.Dispose();
        Assert.Equal(days, GitHubMonitor.ContribWindowBy(store.Get()));
    }
}
