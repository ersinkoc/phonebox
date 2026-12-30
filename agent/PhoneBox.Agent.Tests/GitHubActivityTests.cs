using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using System.Text.Json;
using Xunit;

// The GitHub activity widget's monthly counts: one aliased contributionsCollection per month with the four
// category totals, asked and shown only while a widget on an enabled page wants them.
public sealed class GitHubActivityTests
{
    private const string Answer = """{"data":{"viewer":{"contributionsCollection":{"contributionCalendar":{"weeks":[{"contributionDays":[{"date":"2026-01-01","contributionCount":2}]}]}},"m202601":{"totalCommitContributions":3,"totalPullRequestContributions":1,"totalIssueContributions":2,"totalPullRequestReviewContributions":4},"m202602":{"totalCommitContributions":5,"totalPullRequestContributions":0,"totalIssueContributions":0,"totalPullRequestReviewContributions":1}}}}""";

    private static string Config(string options, string type = "github-activity") =>
        """{"pages":[{"id":"p","title":"p","enabled":true,"widgets":[{"id":"w","type":"TYPE","x":0,"y":0,"w":4,"h":3,"options":OPT}]}]}""".Replace("TYPE", type).Replace("OPT", options);

    private static (GitHubMonitor Monitor, ConfigStore Store, List<string[]> Asked) Create(string config, Func<string> answer)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("pb-ghact-").FullName, "config.json");
        File.WriteAllText(path, config);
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
    public void ParseActivityReadsTheAliasedMonths()
    {
        using var doc = JsonDocument.Parse(Answer);
        var months = GitHubMonitor.ActivityMonths(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 2, 15, 0, 0, 0, TimeSpan.Zero));
        var list = GitHubMonitor.ParseActivity(doc.RootElement, months);
        Assert.Equal([new GhActivityMonth(2026, 1, 3, 1, 2, 4), new GhActivityMonth(2026, 2, 5, 0, 0, 1)], list);
    }

    [Fact]
    public void ActivityMonthsRunToThisMonth()
    {
        var months = GitHubMonitor.ActivityMonths(new DateTimeOffset(2025, 11, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 2, 15, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal(["m202511", "m202512", "m202601", "m202602"], months.Select(m => m.Alias));
    }

    [Fact]
    public void BuildContribQueryCarriesTheCalendarAndTheMonths()
    {
        var months = GitHubMonitor.ActivityMonths(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero));
        var query = GitHubMonitor.BuildContribQuery(true, months);
        Assert.Contains("contributionsCollection(from: $from) { contributionCalendar", query);
        Assert.Contains("m202601: contributionsCollection(from: \"2026-01-01T00:00:00Z\", to: \"2026-02-01T00:00:00Z\")", query);
        Assert.Contains("m202602: contributionsCollection(from: \"2026-02-01T00:00:00Z\", to: \"2026-03-01T00:00:00Z\")", query);
        Assert.Contains("totalPullRequestReviewContributions", query);
        // an activity-only ask declares no variables and no anonymous calendar, but the months still carry
        // their own: the commits axis reads like the profile graph whether or not a wall shows it
        var bare = GitHubMonitor.BuildContribQuery(false, months);
        Assert.StartsWith("query { viewer {", bare);
        Assert.DoesNotContain("from: $from", bare);
        Assert.Contains("contributionCalendar", bare);
    }

    [Fact]
    public async Task TheActivityIsAskedForAndShownWithTheReadingThatAskedForIt()
    {
        var (gh, store, asked) = Create(Config("{}"), () => Answer);
        using var _ = gh;
        await gh.PollAsync(CancellationToken.None);
        Assert.NotNull(gh.Snapshot()!.Activity);
        Assert.Equal(2, gh.Snapshot()!.Activity!.Count);
        // the one ask carries the monthly totals and the per-month calendars; no anonymous one while no widget shows it
        var only = string.Join(" ", asked.Single());
        Assert.Contains("totalCommitContributions", only);
        Assert.DoesNotContain("from: $from", only);
        // and an activity-only ask carries no from variable: api, graphql, -f, query
        Assert.Equal(4, asked.Single().Length);
        // another widget type: gone from the summary at once, and from memory with the next reading
        Assert.Null(store.Save(Config("{}", "github")));
        Assert.Null(gh.Snapshot()!.Activity);
        await gh.PollAsync(CancellationToken.None);
        Assert.Single(asked);
        // chosen again: filled with the next reading, not a quarter of an hour later
        Assert.Null(store.Save(Config("{}")));
        await gh.PollAsync(CancellationToken.None);
        Assert.Equal(2, gh.Snapshot()!.Activity!.Count);
    }

    [Fact]
    public async Task TheWallOptionOfAnActivityWidgetAsksForTheCalendarToo()
    {
        var (gh, _, asked) = Create(Config("""{"wall":true}"""), () => Answer);
        using var __ = gh;
        await gh.PollAsync(CancellationToken.None);
        var query = asked.Single().First(a => a.StartsWith("query"));
        Assert.Contains("contributionCalendar", query);
        Assert.Contains("totalCommitContributions", query);
        Assert.NotNull(gh.Snapshot()!.Contributions);
        Assert.NotNull(gh.Snapshot()!.Activity);
        // the calendar part needs its from variable, so the ask carries one
        Assert.Contains("from=", string.Join(" ", asked.Single()));
    }

    [Fact]
    public void TheStitchedCalendarsCoverWhatTheAnonymousOneCannot()
    {
        // the anonymous calendar stops at a year from $from; each month's own calendar keeps the tail
        const string stitched = """{"data":{"viewer":{"m202601":{"contributionCalendar":{"weeks":[{"contributionDays":[{"date":"2026-01-30","contributionCount":1},{"date":"2026-01-31","contributionCount":2}]}]}},"m202602":{"contributionCalendar":{"weeks":[{"contributionDays":[{"date":"2026-02-01","contributionCount":3}]}]}}}}}""";
        using var doc = JsonDocument.Parse(stitched);
        var months = GitHubMonitor.ActivityMonths(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 2, 15, 0, 0, 0, TimeSpan.Zero));
        var list = GitHubMonitor.ParseStitchedCalendar(doc.RootElement, months);
        Assert.Equal([new GhContribDay("2026-01-30", 1), new GhContribDay("2026-01-31", 2), new GhContribDay("2026-02-01", 3)], list);
        // the query asks every month for its own calendar on top of the anonymous one
        var query = GitHubMonitor.BuildContribQuery(true, months);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(query, "contributionCalendar").Count);
    }

    [Fact]
    public void TheCommitAxisFollowsTheProfileGraphNotTheDefaultBranch()
    {
        // the profile graph counts commits on every branch; the category total only the default branch's.
        // the month's calendar carries the graph's number: 10 day-sum minus the other three categories
        const string answer = """{"data":{"viewer":{"m202601":{"totalCommitContributions":4,"totalPullRequestContributions":2,"totalIssueContributions":1,"totalPullRequestReviewContributions":1,"contributionCalendar":{"weeks":[{"contributionDays":[{"date":"2026-01-05","contributionCount":10}]}]}}}}}""";
        using var doc = JsonDocument.Parse(answer);
        var months = GitHubMonitor.ActivityMonths(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 1, 31, 0, 0, 0, TimeSpan.Zero));
        var list = GitHubMonitor.ParseActivity(doc.RootElement, months);
        Assert.Equal([new GhActivityMonth(2026, 1, 6, 2, 1, 1)], list);
        // no calendar answered: fall back to the category total, as before
        const string bareAnswer = """{"data":{"viewer":{"m202601":{"totalCommitContributions":4,"totalPullRequestContributions":2,"totalIssueContributions":1,"totalPullRequestReviewContributions":1}}}}""";
        using var doc2 = JsonDocument.Parse(bareAnswer);
        Assert.Equal([new GhActivityMonth(2026, 1, 4, 2, 1, 1)], GitHubMonitor.ParseActivity(doc2.RootElement, months));
    }

    [Fact]
    public async Task TheWallAsksForTheTrailingYearEvenWithoutAnActivityWidget()
    {
        // the old widget's contributions layout shows a sliding window of up to a year; the months have to
        // reach back that far even when no activity widget asks for them
        var (gh, _, asked) = Create(Config("""{"layout":"contributions"}""", "github"), () => Answer);
        using var __ = gh;
        await gh.PollAsync(CancellationToken.None);
        var query = asked.Single().First(a => a.StartsWith("query"));
        Assert.Contains($"m{DateTimeOffset.UtcNow.AddDays(-365):yyyyMM}", query);
        Assert.Contains("contributionCalendar", query);
    }

    [Fact]
    public async Task AFailedAskLeavesTheRestAndWaits()
    {
        var (gh, _, asked) = Create(Config("{}"), () => "not json");
        using var __ = gh;
        await gh.PollAsync(CancellationToken.None);
        await gh.PollAsync(CancellationToken.None);
        Assert.Single(asked);
        Assert.NotNull(gh.Snapshot());
        Assert.Null(gh.Snapshot()!.Activity);
    }

    [Theory]
    [InlineData("""{"years":3}""", 3)]
    [InlineData("""{"years":99}""", 5)]
    [InlineData("""{"years":0}""", 1)]
    [InlineData("""{}""", 1)]
    public void TheActivityYearsOptionIsReadAndCapped(string options, int years)
    {
        var (gh, store, _) = Create(Config(options), () => Answer);
        gh.Dispose();
        Assert.Equal(years, GitHubMonitor.ActivityYearsBy(store.Get()));
    }

    [Fact]
    public void TheWallYearsComeFromTheWidgetsThatShowTheWall()
    {
        var (gh, store, _) = Create(Config("""{"layout":"contributions","years":3}""", "github"), () => Answer);
        gh.Dispose();
        Assert.Equal(3, GitHubMonitor.ContribYearsBy(store.Get()));
        var (other, otherStore, _) = Create(Config("""{"wall":true,"years":2}"""), () => Answer);
        other.Dispose();
        Assert.Equal(2, GitHubMonitor.ContribYearsBy(otherStore.Get()));
    }

    [Fact]
    public void TheWindowStaysTrailingForOneYearAndReachesBackForMore()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(now.AddDays(-60), GitHubMonitor.ContribStart(60, 1, now));
        Assert.Equal(new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero), GitHubMonitor.ContribStart(365, 2, now));
        Assert.Equal(new DateTimeOffset(2022, 1, 1, 0, 0, 0, TimeSpan.Zero), GitHubMonitor.ContribStart(7, 5, now));
    }

    [Fact]
    public void AnActivityWidgetAloneWantsGitHub()
    {
        var (gh, store, _) = Create(Config("{}"), () => Answer);
        gh.Dispose();
        Assert.True(GitHubMonitor.WantedBy(store.Get()));
        var (other, otherStore, _) = Create(Config("{}", "sessions"), () => Answer);
        other.Dispose();
        Assert.False(GitHubMonitor.WantedBy(otherStore.Get()));
    }
}