using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using System.Text;
using System.Text.Json;
using Xunit;

// The GitHub activity widget's monthly counts: one aliased contributionsCollection per month with the
// category totals (commits, pull requests, issues, reviews and the repository creations the calendar
// counts too), asked and shown only while a widget on an enabled page wants them.
public sealed class GitHubActivityTests
{
    private const string Answer = """{"data":{"viewer":{"contributionsCollection":{"contributionCalendar":{"weeks":[{"contributionDays":[{"date":"2026-01-01","contributionCount":2}]}]}},"m202601":{"totalCommitContributions":3,"totalPullRequestContributions":1,"totalIssueContributions":2,"totalPullRequestReviewContributions":4},"m202602":{"totalCommitContributions":5,"totalPullRequestContributions":0,"totalIssueContributions":0,"totalPullRequestReviewContributions":1}}}}""";

    // a valid answer with no aliased months: enough for the ask to be recorded and parsed
    private const string NoMonths = """{"data":{"viewer":{"contributionsCollection":{"contributionCalendar":{"weeks":[]}}}}}""";

    // The monitor asks one aliased month per month from January of the current year to this month (an
    // activity-only widget, one year of history); the answer follows the real clock, so the test cannot
    // rot on January 1st, when the previous year's months are no longer asked.
    private static string MonthEntry(int commits) =>
        $$"""{alias}:{"totalCommitContributions":{{commits}},"totalPullRequestContributions":1,"totalIssueContributions":2,"totalPullRequestReviewContributions":4}""";

    private static string AnswerForThisYear(int commits = 3)
    {
        var now = DateTimeOffset.UtcNow;
        var months = GitHubMonitor.ActivityMonths(new DateTimeOffset(now.Year, 1, 1, 0, 0, 0, TimeSpan.Zero), now);
        var sb = new StringBuilder("""{"data":{"viewer":{""");
        for (var i = 0; i < months.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(MonthEntry(commits).Replace("{alias}", '"' + months[i].Alias + '"'));
        }
        return sb.Append("}}}").ToString();
    }

    // The aliased months a recorded ask requests: the answer's months follow the query, not the other way round.
    private static int AskedMonths(string[] args) =>
        System.Text.RegularExpressions.Regex.Matches(args[^1], "m\\d{6}:").Count;

    private static string Config(string options, string type = "github-activity") =>
        """{"pages":[{"id":"p","title":"p","enabled":true,"widgets":[{"id":"w","type":"TYPE","x":0,"y":0,"w":4,"h":3,"options":OPT}]}]}""".Replace("TYPE", type).Replace("OPT", options);

    // two widgets on one page: a contributions-wall GitHub widget and an activity widget next to it
    private static string Config2(string githubOptions, string activityOptions) =>
        """{"pages":[{"id":"p","title":"p","enabled":true,"widgets":[{"id":"a","type":"github","x":0,"y":0,"w":4,"h":3,"options":GA},{"id":"b","type":"github-activity","x":0,"y":3,"w":4,"h":3,"options":AC}]}]}""".Replace("GA", githubOptions).Replace("AC", activityOptions);

    private static (GitHubMonitor Monitor, ConfigStore Store, List<string[]> Asked, GitHubHosts Hosts) Create(string config, Func<string> answer, Func<string>? account = null)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("pb-ghact-").FullName, "config.json");
        File.WriteAllText(path, config);
        var store = new ConfigStore(path);
        var hosts = new GitHubHosts
        {
            Run = (args, _) => Task.FromResult(args is ["--version"]
                ? new GhRun(0, "gh version 2.81.0 (2025-01-01)", "")
                : new GhRun(0, """{"hosts":{"github.com":[{"state":"success","active":true,"login":"LOGIN"}]}}""".Replace("LOGIN", account?.Invoke() ?? "me"), "")),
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
        return (monitor, store, asked, hosts);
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
        var (gh, store, asked, _) = Create(Config("{}"), () => AnswerForThisYear());
        using var _ = gh;
        await gh.PollAsync(CancellationToken.None);
        Assert.NotNull(gh.Snapshot()!.Activity);
        // however many months the monitor asked for is however many it shows — the real clock decides,
        // and the ask says which they are
        Assert.Equal(AskedMonths(asked[0]), gh.Snapshot()!.Activity!.Count);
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
        Assert.Equal(AskedMonths(asked[^1]), gh.Snapshot()!.Activity!.Count);
    }

    [Fact]
    public async Task TheWallOptionOfAnActivityWidgetAsksForTheCalendarToo()
    {
        var (gh, _, asked, _) = Create(Config("""{"wall":true}"""), () => Answer);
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
    public async Task TheStitchedWallDropsTheDaysThatHaveNotComeYet()
    {
        // a month's own calendar carries the days after today too; the wall's trailing window would
        // otherwise fill up with days that have not come yet and count fewer real days than it shows
        var now = DateTimeOffset.UtcNow;
        var yesterday = now.AddDays(-1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var tomorrow = now.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var alias = $"m{now.Year:0000}{now.Month:00}";
        var answer = """{"data":{"viewer":{"ALIAS":{"contributionCalendar":{"weeks":[{"contributionDays":[{"date":"YESTERDAY","contributionCount":1},{"date":"TOMORROW","contributionCount":9}]}]}}}}}"""
            .Replace("ALIAS", alias).Replace("YESTERDAY", yesterday).Replace("TOMORROW", tomorrow);
        var (gh, _, _, _) = Create(Config("""{"layout":"contributions"}""", "github"), () => answer);
        using var __ = gh;
        await gh.PollAsync(CancellationToken.None);
        var days = gh.Snapshot()!.Contributions!;
        Assert.Contains(days, (d) => d.Date == yesterday);
        Assert.DoesNotContain(days, (d) => d.Date == tomorrow);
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
        var (gh, _, asked, _) = Create(Config("""{"layout":"contributions"}""", "github"), () => Answer);
        using var __ = gh;
        await gh.PollAsync(CancellationToken.None);
        var query = asked.Single().First(a => a.StartsWith("query"));
        // the expected alias in the invariant format too: the monitor writes its dates so, whatever the
        // machine's culture, and a Buddhist-calendar culture would otherwise name another year here
        var trailing = DateTimeOffset.UtcNow.AddDays(-365).ToString("yyyyMM", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains($"m{trailing}", query);
        Assert.Contains("contributionCalendar", query);
    }

    [Fact]
    public async Task TheWallOfSeveralYearsAsksEveryMonthFromTheOldestYear()
    {
        // years=3 with no activity widget: the months start at the oldest calendar January — the trailing
        // year alone would leave everything between it and January out of the stitched wall
        var (gh, _, asked, _) = Create(Config("""{"layout":"contributions","years":3}""", "github"), () => NoMonths);
        using var _ = gh;
        await gh.PollAsync(CancellationToken.None);
        var query = asked.Single().First(a => a.StartsWith("query"));
        var now = DateTimeOffset.UtcNow;
        Assert.Contains($"m{now.Year - 2:0000}01:", query);
        Assert.Contains("m" + now.ToString("yyyyMM", System.Globalization.CultureInfo.InvariantCulture) + ":", query); // and up to this month
    }

    [Fact]
    public async Task TheWallOfAnActivityWidgetKeepsTheTrailingWindowOfItsOwn()
    {
        // wall=true with years=1: the months reach back the whole trailing year, not just to January —
        // in June the wall would otherwise lose the days before January
        var (gh, _, asked, _) = Create(Config("""{"wall":true}"""), () => NoMonths);
        using var __ = gh;
        await gh.PollAsync(CancellationToken.None);
        var query = asked.Single().First(a => a.StartsWith("query"));
        var trailing = DateTimeOffset.UtcNow.AddDays(-365).ToString("yyyyMM", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains($"m{trailing}:", query);
    }

    [Fact]
    public async Task AWallThatAsksMoreThanTheActivityGraphStillStitchesTheWholeAsk()
    {
        // a GitHub widget asking three years next to an activity widget asking one: the months start at
        // the calendar's oldest January, while the graph keeps showing only its own year
        var now = DateTimeOffset.UtcNow;
        var older = $"m{now.Year - 2:0000}01";
        var answer = """{"data":{"viewer":{"contributionsCollection":{"contributionCalendar":{"weeks":[]}}},"OLDER":{"totalCommitContributions":9,"totalPullRequestContributions":0,"totalIssueContributions":0,"totalPullRequestReviewContributions":0,"totalRepositoryContributions":0}}}""".Replace("OLDER", older);
        var (gh, _, asked, _) = Create(Config2("""{"layout":"contributions","years":3}""", "{}"), () => answer);
        using var _ = gh;
        await gh.PollAsync(CancellationToken.None);
        var query = asked.Single().First(a => a.StartsWith("query"));
        Assert.Contains(older + ":", query);
        // the older month is the wall's: the graph asked for one year and must not show it
        Assert.Empty(gh.Snapshot()!.Activity!);
    }

    [Fact]
    public async Task AnotherAccountOnTheSameHostGetsItsOwnActivityAtOnce()
    {
        // one host, two accounts in turn: the first account's counts must not ride under the second's
        // name, and the second's ask must not wait out the first's quarter-of-an-hour cooldown
        var login = "me";
        var (gh, _, asked, hosts) = Create(Config("{}"), () => AnswerForThisYear(login == "me" ? 3 : 9), () => login);
        using var _ = gh;
        await gh.PollAsync(CancellationToken.None);
        Assert.Equal(3, gh.Snapshot()!.Activity![0].Commits);

        // the host signs in as another account; the next reading asks the new one at once
        login = "you";
        await hosts.RefreshAsync(CancellationToken.None);
        await gh.PollAsync(CancellationToken.None);
        Assert.Equal(2, asked.Count); // the cooldown belongs to the account, not to the host
        Assert.Equal(9, gh.Snapshot()!.Activity![0].Commits); // the new account's own counts, not the first's
    }

    [Fact]
    public void TheCommitsAxisLeavesOutTheRepositoryCreationsTheCalendarCounts()
    {
        // GitHub's calendar counts creating a repository; the month's graph number must not charge it to commits
        const string answer = """{"data":{"viewer":{"m202601":{"totalCommitContributions":0,"totalPullRequestContributions":0,"totalIssueContributions":0,"totalPullRequestReviewContributions":0,"totalRepositoryContributions":1,"contributionCalendar":{"weeks":[{"contributionDays":[{"date":"2026-01-10","contributionCount":1}]}]}}}}}""";
        using var doc = JsonDocument.Parse(answer);
        var months = GitHubMonitor.ActivityMonths(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 1, 31, 0, 0, 0, TimeSpan.Zero));
        Assert.Equal([new GhActivityMonth(2026, 1, 0, 0, 0, 0)], GitHubMonitor.ParseActivity(doc.RootElement, months));
    }

    [Fact]
    public void TheMonthlyDatesKeepTheInvariantFormat()
    {
        // a Buddhist-calendar culture (th-TH) would answer the years of the request in its own, and the
        // span would outrun the year GitHub answers; the dates go out in the invariant format whatever
        // the thread culture is
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("th-TH");
            var months = GitHubMonitor.ActivityMonths(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero));
            var query = GitHubMonitor.BuildContribQuery(true, months);
            Assert.Contains("m202601: contributionsCollection(from: \"2026-01-01T00:00:00Z\", to: \"2026-02-01T00:00:00Z\")", query);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public async Task AFailedAskLeavesTheRestAndWaits()
    {
        var (gh, _, asked, _) = Create(Config("{}"), () => "not json");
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
        var (gh, store, _, _) = Create(Config(options), () => Answer);
        gh.Dispose();
        Assert.Equal(years, GitHubMonitor.ActivityYearsBy(store.Get()));
    }

    [Fact]
    public void TheWallYearsComeFromTheWidgetsThatShowTheWall()
    {
        var (gh, store, _, _) = Create(Config("""{"layout":"contributions","years":3}""", "github"), () => Answer);
        gh.Dispose();
        Assert.Equal(3, GitHubMonitor.ContribYearsBy(store.Get()));
        var (other, otherStore, _, _) = Create(Config("""{"wall":true,"years":2}"""), () => Answer);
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
        var (gh, store, _, _) = Create(Config("{}"), () => Answer);
        gh.Dispose();
        Assert.True(GitHubMonitor.WantedBy(store.Get()));
        var (other, otherStore, _, _) = Create(Config("{}", "sessions"), () => Answer);
        other.Dispose();
        Assert.False(GitHubMonitor.WantedBy(otherStore.Get()));
    }
}