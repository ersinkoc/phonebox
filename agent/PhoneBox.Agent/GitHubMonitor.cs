using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

internal sealed class GhProcessException(string output, string message) : Exception(message)
{
    public string Output { get; } = output;
}

public sealed record GhPr(string Repo, int Number, string Title, string? Author, bool Draft, string? Review, string? Ci, long Updated, string Host = "github.com");

/// <summary>An unread GitHub notification: what it is about (PullRequest, Issue, Release, ...), why it came and when.</summary>
public sealed record GhNote(string Repo, string Title, string Type, string? Reason, int Number, long Updated, string Host = "github.com");

public sealed record GhHostView(string Host, string? User);

public sealed record GhHostError(string Host, string Error);

public sealed record GhToReview(int Me, int Team, bool Available);

public sealed record GhNeedsMe(int? ChangesRequested, int UnansweredThreads);

/// <summary>Review-inbox counters. A null counter means "unavailable" (its data was missing or errored), never 0.</summary>
public sealed record GhCounters
{
    public GhToReview ToReview { get; init; } = new GhToReview(0, 0, true);
    public int? MyPrs { get; init; }
    public GhNeedsMe NeedsMe { get; init; } = new GhNeedsMe(0, 0);
    /// <summary>PR identifiers ("repo/number") whose review needs the viewer: CHANGES_REQUESTED decisions and
    /// unreplied review threads. Lets the panel filter the "needs me" chip to the exact items its count came from.</summary>
    public IReadOnlyList<string> NeedsMePrs { get; init; } = [];
    public int? CiFailed { get; init; }
    public int? Mentions { get; init; }
}

/// <summary>One day of the contributions calendar: its date (yyyy-MM-dd) and the number of contributions.</summary>
public sealed record GhContribDay(string Date, int Count);

/// <summary>One month of the activity graph: its year and month (1-12) and the counts of the four contribution kinds.</summary>
public sealed record GhActivityMonth(int Year, int Month, int Commits, int PullRequests, int Issues, int Reviews);

public sealed record GhSnapshot(string? User, int Notifications, IReadOnlyList<GhPr> ReviewRequests, IReadOnlyList<GhPr> MyPrs,
    long? UpdatedAt, string? Error)
{
    /// <summary>
    /// The newest unread notifications themselves (the bell shows how many there are). Empty unless a GitHub widget on an
    /// enabled page has "List the unread notifications" on (off by default): the titles can come from private repositories.
    /// </summary>
    public IReadOnlyList<GhNote> NotificationItems { get; init; } = [];
    public IReadOnlyList<GhHostView> Hosts { get; init; } = [];
    public IReadOnlyList<GhHostError> Errors { get; init; } = [];

    /// <summary>Counter values for the GitHub widget. Null when no counter option is enabled — and not serialized at all then, so an all-off payload is exactly today's.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public GhCounters? Counters { get; init; }

    /// <summary>
    /// The signed-in user's contribution calendar ("green wall"): one entry per day. Null unless a GitHub widget on
    /// an enabled page shows it (its layout option is "contributions") — and not serialized at all then, so a payload
    /// without the calendar is exactly today's.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GhContribDay>? Contributions { get; init; }

    /// <summary>
    /// Monthly commits, pull requests, issues and reviews for the activity graph: one entry per month of the years
    /// the widgets ask for. Null unless a GitHub activity widget is on an enabled page — and not serialized at all
    /// then, so a payload without it is exactly today's.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<GhActivityMonth>? Activity { get; init; }
}

/// <summary>Collects a pull request and notification summary through the GitHub CLI (gh) every 3 minutes, while something shows or watches it.</summary>
public sealed class GitHubMonitor(ILogger<GitHubMonitor> log, ConfigStore? config = null, GitHubHosts? hosts = null) : BackgroundService
{
    private const string Query = """
        query {
          viewer {
            login
            pullRequests(states: OPEN, first: 8, orderBy: {field: UPDATED_AT, direction: DESC}) {
              nodes {
                number title isDraft reviewDecision updatedAt
                repository { nameWithOwner }
                commits(last: 1) { nodes { commit { statusCheckRollup { state } } } }
              }
            }
          }
          search(query: "is:pr is:open archived:false review-requested:@me", type: ISSUE, first: 8) {
            nodes {
              ... on PullRequest { number title isDraft updatedAt author { login } repository { nameWithOwner } }
            }
          }
        }
        """;

    private const string RequestFailed = "GitHub request failed.";
    internal const string SignInNeeded = "Run gh auth login to sign in to GitHub.";
    internal const string DiscoveryFailed = "Could not list GitHub hosts.";
    private volatile GhSnapshot? _snap;
    private Task? _refresh;
    private GitHubHostsSnapshot? _lastRefresh;
    private GitHubHostsSnapshot? _publishedDiscovery;
    private IReadOnlyList<string>? _publishedSelected;
    private readonly GitHubHosts _hosts = hosts ?? new();
    private readonly Lock _snapshotLock = config?.GitHubSelectionLock ?? new();
    private readonly Dictionary<string, HostState> _states = new(StringComparer.Ordinal);
    // The contributions calendar changes slowly, and only a widget that shows it asks for it: one request every
    // 15 minutes, through gh's own sign-in. A failed one keeps the last answer of the same host. Both caches belong
    // to the signed-in account behind the host, not to the host alone: switching accounts on one host must not
    // publish the previous account's counts under the new one's name.
    private sealed record Calendar(string Host, string? User, IReadOnlyList<GhContribDay> List);
    private Calendar? _calendar;
    // The activity graph's monthly counts ride the same request and the same rhythm.
    private sealed record ActivityCache(string Host, string? User, IReadOnlyList<GhActivityMonth> List);
    private ActivityCache? _activity;
    private (string Host, string Key, long Until)? _calendarWait;
    private static readonly TimeSpan CalendarEvery = TimeSpan.FromMinutes(15);

    private sealed class HostDeselectedException : Exception;

    private sealed class HostState(GitHubHost host)
    {
        public GitHubHost Host { get; } = host;
        public GhSnapshot? Data { get; set; }
        public string? Error { get; set; }
        public (IReadOnlyList<string> Teams, string? Login, bool Known) Teams { get; set; } = ([], null, false);
    }

    // Teams of the current gh viewer, discovered by the previous poll and reused to build the next team search
    // (the search qualifiers must be known before the query is sent). Instance-bound: they belong to one agent run.
    private volatile IReadOnlyList<string> _teams = [];
    private string? _lastViewerLogin;
    private bool _teamsKnown;
    internal TimeSpan StartDelay { get; init; } = TimeSpan.FromSeconds(3);
    internal TimeSpan DemandCheck { get; init; } = TimeSpan.FromSeconds(3);
    /// <summary>Injectable gh runner for tests; defaults to the real gh process.</summary>
    internal Func<string[], CancellationToken, Task<string>>? GhRunner { get; set; }

    /// <summary>The last summary; without the notification titles while no widget asks for them, and without counters when no widget asks for them.</summary>
    public GhSnapshot? Snapshot()
    {
        GhSnapshot? s;
        lock (_snapshotLock)
        lock (_hosts.DiscoveryLock)
        {
            // A warm refresh (including Settings) or a script save can change selection after the last poll.
            if (_hosts.Latest is { } discovery && _publishedDiscovery != null && _snap is not null)
            {
                var targets = GitHubHosts.Targets(discovery, config?.Get());
                var names = targets.Select(target => target.Host).ToArray();
                if (!ReferenceEquals(_publishedDiscovery, discovery) ||
                    _publishedSelected is null || !names.SequenceEqual(_publishedSelected))
                    ApplyTargets(targets);
            }
            s = _snap;
        }
        if (s == null || !Wanted) return null;
        if (s.NotificationItems.Count > 0 && !NotesWanted)
            s = s with { NotificationItems = [] };
        if (s.Counters != null && !CountersWanted)
            s = s with { Counters = null };
        if (s.Contributions != null && ContribWindowBy(config?.Get()) == 0)
            s = s with { Contributions = null };
        if (s.Activity != null && !ActivityWantedBy(config?.Get()))
            s = s with { Activity = null };
        return s;
    }

    /// <summary>Whether a summary is kept, shown or not (for the tests).</summary>
    internal bool HoldsSummary => _snap is not null;

    /// <summary>Whether anything uses the summary: GitHub is asked only then (PRIVACY.md).</summary>
    internal bool Wanted => config is null || WantedBy(config.Get());

    /// <summary>
    /// A GitHub widget, a GitHub activity widget, a Pet that reacts to CI (its default) or a Custom HTML widget
    /// (which may read it) on an enabled page, or an enabled rule on a review request or a failed CI run.
    /// </summary>
    internal static bool WantedBy(AgentConfig c) =>
        c.Widgets(enabledPagesOnly: true).Any(w => w.Type is "github" or "github-activity" or "html" || w.Type == "pet" && w.Bool("reactCi") != false)
        || c.Rules.Any(r => r.Enabled && (r.Uses("review-requested") || r.Uses("ci-failed")));

    /// <summary>Whether a GitHub widget on an enabled page lists the unread notifications (its "notifications" option).</summary>
    internal bool NotesWanted => NotesWantedBy(config?.Get());

    internal static bool NotesWantedBy(AgentConfig? c) =>
        c?.Widgets(enabledPagesOnly: true).Any(w => w.Type == "github" && w.Bool("notifications") == true) == true;

    /// <summary>Whether a GitHub widget on an enabled page wants any counter.</summary>
    public bool CountersWanted => CountersWantedBy(config?.Get());

    internal static bool CountersWantedBy(AgentConfig? c) =>
        c?.Widgets(enabledPagesOnly: true).Any(w => w.Type == "github" &&
            (w.Bool("countToReview") == true || w.Bool("countMyPrs") == true ||
             w.Bool("countNeedsMe") == true || w.Bool("countCiFailed") == true ||
             w.Bool("countMentions") == true)) == true;

    /// <summary>GitHub answers for one year at most.</summary>
    internal const int MaxCalendarDays = 365;

    /// <summary>GitHub answers for at most this many years of history (the years option of the widgets).</summary>
    internal const int MaxHistoryYears = 5;

    /// <summary>A widget showing the contributions calendar ("green wall"): the GitHub widget's layout, or an
    /// activity widget with its wall option on.</summary>
    private static bool WallWanted(WidgetConfig w) =>
        w.Type == "github" && w.Str("layout") == "contributions" || w.Type == "github-activity" && w.Bool("wall") == true;

    /// <summary>The largest contributions window (days) a GitHub widget on an enabled page shows, or 0 when none shows the calendar.</summary>
    internal static int ContribWindowBy(AgentConfig? c)
    {
        var wanted = c?.Widgets(enabledPagesOnly: true).Where(WallWanted).ToArray() ?? [];
        return wanted.Length == 0 ? 0 : Math.Min(wanted.Max(w => w.Int("days") is > 0 and var days ? days : MaxCalendarDays), MaxCalendarDays);
    }

    /// <summary>The largest years option among the widgets asking for the calendar, or 1 when none asks for more than a year.</summary>
    internal static int ContribYearsBy(AgentConfig? c)
    {
        var wanted = c?.Widgets(enabledPagesOnly: true).Where(WallWanted).ToArray() ?? [];
        return wanted.Length == 0 ? 1 : Math.Min(wanted.Max(w => w.Int("years") is > 1 and var years ? years : 1), MaxHistoryYears);
    }

    /// <summary>Whether a GitHub activity widget on an enabled page shows the activity graph.</summary>
    internal static bool ActivityWantedBy(AgentConfig? c) =>
        c?.Widgets(enabledPagesOnly: true).Any(w => w.Type == "github-activity") == true;

    /// <summary>The largest years option among the activity widgets, or 1 (this year alone).</summary>
    internal static int ActivityYearsBy(AgentConfig? c)
    {
        var wanted = c?.Widgets(enabledPagesOnly: true).Where(w => w.Type == "github-activity").ToArray() ?? [];
        return wanted.Length == 0 ? 1 : Math.Min(wanted.Max(w => w.Int("years") is > 1 and var years ? years : 1), MaxHistoryYears);
    }

    /// <summary>Where the calendar ask starts: the trailing days, or the first of January of the oldest year the
    /// widgets ask for — whichever reaches further back. A single year stays the trailing window, as before.</summary>
    internal static DateTimeOffset ContribStart(int days, int years, DateTimeOffset now)
    {
        var start = now.AddDays(-Math.Max(1, days));
        if (years > 1)
        {
            var january = new DateTimeOffset(now.Year - years + 1, 1, 1, 0, 0, 0, TimeSpan.Zero);
            if (january < start) start = january;
        }
        return start;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await Task.Delay(StartDelay, ct);
        while (!ct.IsCancellationRequested)
        {
            if (!Wanted)
            {
                lock (_snapshotLock)
                lock (_hosts.DiscoveryLock)
                {
                    _snap = null;
                    _states.Clear();
                    _publishedDiscovery = null;
                    _publishedSelected = null;
                    (_calendar, _activity, _calendarWait) = (null, null, null);
                }
                await Task.Delay(DemandCheck, ct); // a widget or a rule added later is filled within seconds
                continue;
            }
            try { await PollAsync(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception)
            {
                log.LogDebug("github: poll failed");
                _snap = new GhSnapshot(null, 0, [], [], null, RequestFailed);
            }
            // the next reading in 3 minutes, or at once after a refresh; when nothing wants it any more, it is forgotten above
            var (wake, next) = (Wake.Pending, Environment.TickCount64 + (long)TimeSpan.FromMinutes(3).TotalMilliseconds);
            while (Wanted && !wake.IsCompleted && Environment.TickCount64 < next) await Wake.Delay(DemandCheck, ct, wake);
        }
    }

    private async Task RefreshDiscoveryAsync(CancellationToken ct)
    {
        try
        {
            var result = await _hosts.RefreshAsync(ct);
            lock (_hosts.DiscoveryLock) _lastRefresh = result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception) { log.LogDebug("github: discovery failed"); }
    }

    internal async Task PollAsync(CancellationToken ct)
    {
        // Wait for discovery on a cold start, or while no requested host is signed in yet.
        if (_refresh is not { IsCompleted: false }) _refresh = RefreshDiscoveryAsync(ct);
        bool wait;
        lock (_snapshotLock)
        lock (_hosts.DiscoveryLock)
        {
            ct.ThrowIfCancellationRequested();
            var cfg = config?.Get();
            var requested = GitHubHosts.SelectedHostNames(cfg);
            wait = _hosts.Latest is null ||
                (requested.Count > 0 && GitHubHosts.Targets(_hosts.Latest, cfg).All(target => !target.SignedIn));
        }
        if (wait) await _refresh;
        ct.ThrowIfCancellationRequested();

        bool withNotes, withCounters;
        HostState[] states;
        string? contribHost = null;
        string? contribUser = null;
        var contribDays = 0;
        var contribYears = 1;
        var activityWanted = false;
        var activityYears = 1;
        lock (_snapshotLock)
        lock (_hosts.DiscoveryLock)
        {
            ct.ThrowIfCancellationRequested();
            if (_lastRefresh is { Error: { } refreshError } && wait)
            {
                var currentCfg = config?.Get();
                ApplyTargets(_hosts.Latest is { } known ? GitHubHosts.Targets(known, currentCfg) : []);
                _snap = _snap! with { Error = refreshError };
                return;
            }
            if (_hosts.Latest is not { } discovery)
            {
                _snap = new GhSnapshot(null, 0, [], [], null, _lastRefresh?.Error ?? DiscoveryFailed);
                _publishedDiscovery = null;
                _publishedSelected = null;
                return;
            }
            var cfg = config?.Get();
            var targets = GitHubHosts.Targets(discovery, cfg);
            withNotes = NotesWantedBy(cfg);
            withCounters = CountersWantedBy(cfg);
            contribDays = ContribWindowBy(cfg);
            contribYears = ContribYearsBy(cfg);
            activityWanted = ActivityWantedBy(cfg);
            activityYears = ActivityYearsBy(cfg);
            var contribTarget = contribDays > 0 || activityWanted ? targets.FirstOrDefault(target => target.SignedIn) : null;
            contribHost = contribTarget?.Host;
            contribUser = contribTarget?.User;
            if (_calendar is { } cal && (cal.Host != contribHost || cal.User != contribUser)) _calendar = null; // not shown any more, or another account's
            if (_activity is { } act && (act.Host != contribHost || act.User != contribUser)) _activity = null;
            if (contribHost is null) _calendarWait = null; // a layout chosen again is filled at once
            ApplyTargets(targets);
            states = targets.Where(target => target.SignedIn)
                .Select(target => _states[target.Host]).ToArray();
        }

        var contribFetch = contribHost is not null
            ? FetchContributionsAsync(contribHost, contribUser, contribDays, contribYears, activityWanted, activityYears, RunSelectedHostApi, ct)
            : Task.CompletedTask;
        await Task.WhenAll(contribFetch, Task.WhenAll(states.Select(PollHostAsync)));

        Task<string> RunSelectedHostApi(string host, string[] apiArgs, CancellationToken token)
        {
            lock (_snapshotLock)
            lock (_hosts.DiscoveryLock)
            {
                token.ThrowIfCancellationRequested();
                if (!CurrentTargets().Any(target => target.Host == host && target.SignedIn))
                    throw new HostDeselectedException();
                // The runner starts the process synchronously; its completion is awaited outside this lock.
                return GhRunner is { } runner ? runner(["api", .. apiArgs], token) : RunHostApi(host, apiArgs, token);
            }
        }

        async Task PollHostAsync(HostState state)
        {
            // Keep team-cache updates local until this host's result can be published.
            var pending = new HostState(state.Host) { Teams = state.Teams };
            GhSnapshot? data = null;
            string? error = null;
            try
            {
                data = await Fetch(pending, withNotes, withCounters, RunSelectedHostApi, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (HostDeselectedException) { }
            catch (Exception)
            {
                error = RequestFailed;
            }

            lock (_snapshotLock)
            lock (_hosts.DiscoveryLock)
            {
                ct.ThrowIfCancellationRequested();
                var targets = CurrentTargets();
                var target = targets.FirstOrDefault(candidate => candidate.Host == state.Host.Host);
                if (target is { SignedIn: true })
                {
                    if (!_states.TryGetValue(state.Host.Host, out var current) || current.Data is null)
                        _states[state.Host.Host] = state;
                    if (error != null) log.LogDebug("github ({Host}): {Msg}", state.Host.Host, error);
                    ct.ThrowIfCancellationRequested();
                    state.Teams = pending.Teams;
                    if (error is null)
                    {
                        state.Data = data;
                        state.Error = null;
                    }
                    else state.Error = error;
                }
                ApplyTargets(targets);
            }
        }
    }

    // Called with both the configuration and discovery locks held after first discovery.
    private IReadOnlyList<GitHubHostTarget> CurrentTargets() => GitHubHosts.Targets(_hosts.Latest!, config?.Get());

    private void ApplyTargets(IReadOnlyList<GitHubHostTarget> targets)
    {
        var targetNames = targets.Select(target => target.Host).ToArray();
        var names = targetNames.ToHashSet(StringComparer.Ordinal);
        foreach (var state in _states.Values.Where(state => !names.Contains(state.Host.Host)).ToArray())
            _states.Remove(state.Host.Host);

        foreach (var target in targets)
        {
            if (target.SignedIn)
            {
                if (!_states.TryGetValue(target.Host, out var state) || state.Host.User != target.User)
                    _states[target.Host] = new HostState(new GitHubHost(target.Host, target.User));
                else if (state.Error == SignInNeeded)
                    state.Error = null;
            }
            else
            {
                if (!_states.TryGetValue(target.Host, out var state))
                    _states[target.Host] = state = new HostState(new GitHubHost(target.Host, null));
                state.Error = SignInNeeded;
            }
        }

        _snap = BuildSnapshot(targets.Select(target => _states[target.Host]).ToArray());
        PublishCalendar(targets);
        PublishActivity(targets);
        _publishedDiscovery = _hosts.Latest;
        _publishedSelected = targetNames;
    }

    private async Task<string> RunHostApi(string host, string[] apiArgs, CancellationToken ct) =>
        ReadOutput(await _hosts.Run(["api", "--hostname", host, .. apiArgs], ct), keepOutput: apiArgs[0] == "graphql");

    private static GhSnapshot BuildSnapshot(HostState[] states)
    {
        var successes = states.Select(state => state.Data).OfType<GhSnapshot>().ToArray();
        var errors = states.Where(state => state.Error != null)
            .Select(state => new GhHostError(state.Host.Host, state.Error!)).ToArray();
        var single = states.Length == 1 ? states[0] : null;
        var error = errors.Length > 0 && errors.Length == states.Length ? RequestFailed : null;
        return new GhSnapshot(single?.Data?.User ?? single?.Host.User, successes.Sum(s => s.Notifications),
            successes.SelectMany(s => s.ReviewRequests).OrderByDescending(pr => pr.Updated).ToArray(),
            successes.SelectMany(s => s.MyPrs).OrderByDescending(pr => pr.Updated).ToArray(),
            successes.Max(s => s.UpdatedAt), error)
        {
            Hosts = states.Select(state => new GhHostView(state.Host.Host, state.Host.User)).ToArray(),
            Errors = errors,
            NotificationItems = successes.SelectMany(s => s.NotificationItems).OrderByDescending(note => note.Updated).ToArray(),
            Counters = MergeCounters(successes)
        };
    }

    private const string ContribCalendar = "contributionsCollection(from: $from) { contributionCalendar { weeks { contributionDays { date contributionCount } } } }";
    // The month's contribution counts, verified against GitHub's current schema (the Users reference's
    // ContributionsCollection): commits, pull requests opened, issues opened, pull request reviews left and
    // repositories created — the month's calendar counts the last one too, so the commits axis has to leave it out.
    private const string ActivityTotals = "totalCommitContributions totalPullRequestContributions totalIssueContributions totalPullRequestReviewContributions totalRepositoryContributions";

    // each aliased month also answers its own calendar; GitHub's anonymous one is capped at a year from $from
    private const string ActivityCal = "contributionCalendar { weeks { contributionDays { date contributionCount } } }";

    /// <summary>
    /// The contributions ask: the calendar (the green wall) and, when an activity widget wants it, one aliased
    /// collection per month carrying the four category counts — GitHub answers both in a single request. The
    /// calendar part needs the $from variable; the months carry their own dates, so an activity-only ask sends none.
    /// </summary>
    internal static string BuildContribQuery(bool calendar, IReadOnlyList<(string Alias, int Year, int Month)> months)
    {
        var sb = new StringBuilder(calendar ? "query($from: DateTime!) { viewer { " + ContribCalendar : "query { viewer {");
        foreach (var (alias, year, month) in months)
        {
            var start = new DateTimeOffset(year, month, 1, 0, 0, 0, TimeSpan.Zero);
            // the dates go out in the invariant format: a Buddhist-calendar culture (th-TH) would
            // otherwise answer the years of the request in its own, and the span would outrun the year GitHub answers
            var from = start.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
            var to = start.AddMonths(1).ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture);
            sb.Append($" {alias}: contributionsCollection(from: \"{from}\", to: \"{to}\") {{ {ActivityTotals} {ActivityCal} }}");
        }
        return sb.Append(" } }").ToString();
    }

    /// <summary>One aliased month per month from the start of the activity window up to and including this month.</summary>
    internal static IReadOnlyList<(string Alias, int Year, int Month)> ActivityMonths(DateTimeOffset from, DateTimeOffset now)
    {
        var list = new List<(string, int, int)>();
        var year = from.Year;
        var month = from.Month;
        while (year < now.Year || year == now.Year && month <= now.Month)
        {
            list.Add(($"m{year:0000}{month:00}", year, month));
            if (++month > 12) { month = 1; year++; }
        }
        return list;
    }

    // Called with both locks held: the calendar goes out only while its host is still chosen and signed in,
    // and the same account is still behind it.
    private void PublishCalendar(IReadOnlyList<GitHubHostTarget> targets)
    {
        var shown = _calendar is { } c && targets.Any(target => target.SignedIn && target.Host == c.Host && target.User == c.User) ? c.List : null;
        if (_snap is { } snap && !ReferenceEquals(snap.Contributions, shown)) _snap = snap with { Contributions = shown };
    }

    // The same for the activity graph's monthly counts.
    private void PublishActivity(IReadOnlyList<GitHubHostTarget> targets)
    {
        var shown = _activity is { } a && targets.Any(target => target.SignedIn && target.Host == a.Host && target.User == a.User) ? a.List : null;
        if (_snap is { } snap && !ReferenceEquals(snap.Activity, shown)) _snap = snap with { Activity = shown };
    }

    private async Task FetchContributionsAsync(string host, string? user, int days, int years, bool activityWanted, int activityYears,
        Func<string, string[], CancellationToken, Task<string>> run, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        // the wait belongs to the account too: switching accounts on the same host asks at once,
        // not a quarter of an hour later under the old account's cooldown
        var key = $"{days}|{years}|{(activityWanted ? activityYears : 0)}|{user}";
        lock (_snapshotLock)
        {
            if (_calendarWait is { } w && w.Host == host && w.Key == key && now.ToUnixTimeMilliseconds() < w.Until) return;
            _calendarWait = (host, key, now.Add(CalendarEvery).ToUnixTimeMilliseconds());
        }
        try
        {
            var from = ContribStart(days, years, now);
            // the wall can show a trailing window of up to a year, Year mode walks back to the oldest
            // calendar year, and the activity graph to its own window; the months start early enough for
            // whichever asks the furthest — a calendar of several years would otherwise lose everything
            // between its oldest January and the trailing year
            var january = new DateTimeOffset(now.Year - activityYears + 1, 1, 1, 0, 0, 0, TimeSpan.Zero);
            var monthsStart = from;
            if (activityWanted && january < monthsStart) monthsStart = january;
            if (days > 0)
            {
                var trailing = now.AddDays(-MaxCalendarDays);
                if (trailing < monthsStart) monthsStart = trailing;
            }
            var months = (activityWanted || days > 0) ? ActivityMonths(monthsStart, now) : [];
            var query = BuildContribQuery(days > 0, months);
            var args = new List<string> { "graphql", "-f", "query=" + query };
            if (days > 0) args.AddRange(["-f", "from=" + from.ToString("yyyy-MM-ddTHH:mm:ssZ", System.Globalization.CultureInfo.InvariantCulture)]);
            using var doc = JsonDocument.Parse(await run(host, args.ToArray(), ct));
            // the stitched per-month calendars cover the whole ask; the anonymous one alone stops at a year
            var stitched = days > 0 && months.Count > 0 ? ParseStitchedCalendar(doc.RootElement, months) : null;
            if (stitched is not null)
            {
                // a month's own calendar carries the days after today too; the wall's trailing window
                // would otherwise fill up with days that have not come yet
                var today = now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
                var kept = stitched.Where(d => string.CompareOrdinal(d.Date, today) <= 0).ToArray();
                stitched = kept.Length > 0 ? kept : null;
            }
            var list = stitched ?? (days > 0 ? ParseContributions(doc.RootElement) : null);
            // the graph shows the activity widget's own window only: the months the calendar ask adds
            // before it are the wall's, not the graph's
            var firstYear = now.Year - activityYears + 1;
            var activity = activityWanted ? ParseActivity(doc.RootElement, months.Where(m => m.Year >= firstYear).ToArray()) : null;
            lock (_snapshotLock)
            lock (_hosts.DiscoveryLock)
            {
                // the account behind the host can change while the ask is out; the answer is not the new account's
                if (!CurrentTargets().Any(target => target.SignedIn && target.Host == host && target.User == user)) return;
                if (list is not null) _calendar = new Calendar(host, user, list);
                if (activity is not null) _activity = new ActivityCache(host, user, activity);
                PublishCalendar(CurrentTargets()); // shown now, not with the next reading
                PublishActivity(CurrentTargets());
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (HostDeselectedException) { }
        catch (Exception ex) { log.LogDebug("github contributions: {Error}", ex.GetType().Name); }
    }

    internal static IReadOnlyList<GhContribDay> ParseContributions(JsonElement root)
    {
        var list = new List<GhContribDay>();
        var weeks = root.GetProperty("data").GetProperty("viewer").GetProperty("contributionsCollection")
            .GetProperty("contributionCalendar").GetProperty("weeks");
        foreach (var week in weeks.EnumerateArray())
        foreach (var day in week.GetProperty("contributionDays").EnumerateArray())
            if (Str(day, "date") is { } date)
                list.Add(new GhContribDay(date, day.TryGetProperty("contributionCount", out var c) && c.TryGetInt32(out var n) ? n : 0));
        return list;
    }

    /// <summary>The monthly category counts out of the aliased collections; a month GitHub did not answer is left out.</summary>
    internal static IReadOnlyList<GhActivityMonth> ParseActivity(JsonElement root, IReadOnlyList<(string Alias, int Year, int Month)> months)
    {
        var viewer = root.GetProperty("data").GetProperty("viewer");
        var list = new List<GhActivityMonth>();
        foreach (var (alias, year, month) in months)
            if (viewer.TryGetProperty(alias, out var coll) && coll.ValueKind == JsonValueKind.Object)
            {
                var prs = Cnt(coll, "totalPullRequestContributions");
                var issues = Cnt(coll, "totalIssueContributions");
                var reviews = Cnt(coll, "totalPullRequestReviewContributions");
                var repos = Cnt(coll, "totalRepositoryContributions");
                // the profile graph counts commits on every branch while the category total only sees the
                // default branch's; the month's own calendar carries the graph's number, so take that and
                // let the commits axis read like GitHub's own page — less the repository creations it counts too
                var daySum = CalendarDaySum(coll);
                var commits = daySum > 0 ? Math.Max(0, daySum - prs - issues - reviews - repos) : Cnt(coll, "totalCommitContributions");
                list.Add(new GhActivityMonth(year, month, commits, prs, issues, reviews));
            }
        return list;
    }

    /// <summary>What one month's calendar days add up to — the profile graph's own per-month count.</summary>
    private static int CalendarDaySum(JsonElement coll)
    {
        if (!coll.TryGetProperty("contributionCalendar", out var cal) || cal.ValueKind != JsonValueKind.Object) return 0;
        if (!cal.TryGetProperty("weeks", out var weeks) || weeks.ValueKind != JsonValueKind.Array) return 0;
        var sum = 0;
        foreach (var week in weeks.EnumerateArray())
        {
            if (!week.TryGetProperty("contributionDays", out var days) || days.ValueKind != JsonValueKind.Array) continue;
            foreach (var day in days.EnumerateArray())
                if (day.TryGetProperty("contributionCount", out var c) && c.TryGetInt32(out var n)) sum += n;
        }
        return sum;
    }

    private static int Cnt(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.TryGetInt32(out var n) ? n : 0;

    /// <summary>GitHub's anonymous calendar answers for at most a year from $from, so a wider ask would lose its
    /// tail; every aliased month carries its own month's calendar and the two stitch back into the whole window.</summary>
    internal static IReadOnlyList<GhContribDay>? ParseStitchedCalendar(JsonElement root, IReadOnlyList<(string Alias, int Year, int Month)> months)
    {
        var byDate = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var viewer = root.GetProperty("data").GetProperty("viewer");
        foreach (var (alias, _, _) in months)
        {
            if (!viewer.TryGetProperty(alias, out var coll) || coll.ValueKind != JsonValueKind.Object) continue;
            if (!coll.TryGetProperty("contributionCalendar", out var cal) || cal.ValueKind != JsonValueKind.Object) continue;
            if (!cal.TryGetProperty("weeks", out var weeks) || weeks.ValueKind != JsonValueKind.Array) continue;
            foreach (var week in weeks.EnumerateArray())
            {
                if (!week.TryGetProperty("contributionDays", out var days) || days.ValueKind != JsonValueKind.Array) continue;
                foreach (var day in days.EnumerateArray())
                    if (Str(day, "date") is { } date)
                        byDate[date] = day.TryGetProperty("contributionCount", out var c) && c.TryGetInt32(out var n) ? n : 0;
            }
        }
        if (byDate.Count == 0) return null;
        var list = new List<GhContribDay>(byDate.Count);
        foreach (var (date, count) in byDate) list.Add(new GhContribDay(date, count));
        return list;
    }

    private static GhCounters? MergeCounters(GhSnapshot[] successes)
    {
        if (successes.Length <= 1) return successes.SingleOrDefault()?.Counters;
        var counters = successes.Select(s => s.Counters).OfType<GhCounters>().ToArray();
        if (counters.Length != successes.Length) return null;

        int? SumKnown(Func<GhCounters, int?> select) => counters.All(c => select(c).HasValue) ? counters.Sum(select) : null;
        var reviewAvailable = counters.All(c => c.ToReview.Available);
        return new GhCounters
        {
            ToReview = new GhToReview(counters.Sum(c => c.ToReview.Me),
                reviewAvailable ? counters.Sum(c => c.ToReview.Team) : 0, reviewAvailable),
            MyPrs = SumKnown(c => c.MyPrs),
            NeedsMe = new GhNeedsMe(SumKnown(c => c.NeedsMe.ChangesRequested), counters.Sum(c => c.NeedsMe.UnansweredThreads)),
            NeedsMePrs = counters.SelectMany(c => c.NeedsMePrs).Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            CiFailed = SumKnown(c => c.CiFailed),
            Mentions = SumKnown(c => c.Mentions)
        };
    }

    // Keep the existing single-host fetch seam for the counter tests.
    internal async Task<GhSnapshot> Fetch(bool withNotes, bool withCounters, CancellationToken ct)
    {
        var state = new HostState(new GitHubHost(GitHubHosts.DefaultHost, null))
            { Teams = (_teams, _lastViewerLogin, _teamsKnown) };
        var result = await Fetch(state, withNotes, withCounters,
            GhRunner is { } run ? (_, args, token) => run(["api", .. args], token) : RunHostApi, ct);
        (_teams, _lastViewerLogin, _teamsKnown) = state.Teams;
        return result;
    }

    private async Task<GhSnapshot> Fetch(HostState state, bool withNotes, bool withCounters,
        Func<string, string[], CancellationToken, Task<string>> runApi, CancellationToken ct)
    {
        var host = state.Host.Host;
        var (teams, lastViewerLogin, _) = state.Teams;
        var allValidTeams = teams.Where(t => ValidTeamSlugRegex.IsMatch(t)).ToList();
        // GitHub search allows at most 5 OR operators (6 qualifiers): beyond that the team count would silently
        // leave teams out, so it is reported unavailable instead of partial.
        var teamsCapped = allValidTeams.Count > 6;
        var loginKnown = lastViewerLogin != null; // the query carries userLogins only when the login is known
        var query = withCounters ? BuildQuery(allValidTeams, lastViewerLogin) : Query;
        string graphqlResponse;
        bool usedFallback = false;

        Task<string> GraphQl(string q) => runApi(host, ["graphql", "-f", "query=" + q], ct);

        try
        {
            graphqlResponse = await GraphQl(query);
        }
        catch (GhProcessException ghex) when (withCounters)
        {
            // gh api graphql exits 1 on partial GraphQL errors but prints the full response (data+errors) on stdout.
            // Try to use it if it has a usable "data" property.
            if (TryParseJsonWithData(ghex.Output, out var errorDoc, out var errorRoot))
            {
                using (errorDoc)
                {
                    var errorData = errorRoot.GetProperty("data");
                    var errorViewer = errorData.GetProperty("viewer");
                    state.Teams = CacheTeams(state.Teams, errorData, Str(errorViewer, "login"), loginKnown);
                    var errorHasTeamsError = HasTeamsError(errorRoot);
                    return await BuildHostSnapshot(host, errorData, errorViewer, errorRoot, withNotes, withCounters, errorHasTeamsError, state.Teams.Known, teamsCapped, runApi, ct);
                }
            }
            // No usable JSON body from the failed GraphQL call, fall back to base query
            log.LogWarning("github counters: extended query failed; falling back to the base query for this poll");
            usedFallback = true;
            graphqlResponse = await GraphQl(Query);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw; // a stop is not a failure: never fall back on cancellation
        }
        catch (Exception ex) when (withCounters && ex is not HostDeselectedException)
        {
            log.LogWarning("github counters: extended query failed; falling back to the base query for this poll");
            usedFallback = true;
            graphqlResponse = await GraphQl(Query);
        }

        using var gqlDoc = JsonDocument.Parse(graphqlResponse);
        var root = gqlDoc.RootElement;
        var data = root.GetProperty("data");
        var viewer = data.GetProperty("viewer");

        if (withCounters && !usedFallback)
            state.Teams = CacheTeams(state.Teams, data, Str(viewer, "login"), loginKnown);

        var hasTeamsError = withCounters && !usedFallback && HasTeamsError(root);

        return await BuildHostSnapshot(host, data, viewer, root, withNotes, withCounters && !usedFallback, hasTeamsError, state.Teams.Known, teamsCapped, runApi, ct);
    }

    /// <summary>
    /// Cache the viewer's teams, bound to the gh identity. Only teams fetched WITH the userLogins filter are cached:
    /// on the first poll the login is not known yet, so that unfiltered result is discarded and the login is learned
    /// from the response for the next poll. An empty team list is a known answer (zero teams), not "unknown".
    /// </summary>
    internal void CacheTeams(JsonElement data, string? viewerLogin, bool loginKnown) =>
        (_teams, _lastViewerLogin, _teamsKnown) = CacheTeams((_teams, _lastViewerLogin, _teamsKnown), data, viewerLogin, loginKnown);

    private static (IReadOnlyList<string> Teams, string? Login, bool Known) CacheTeams(
        (IReadOnlyList<string> Teams, string? Login, bool Known) cache, JsonElement data, string? viewerLogin, bool loginKnown)
    {
        if (viewerLogin != null && viewerLogin != cache.Login)
            return ([], viewerLogin, false); // cached slugs belong to the previous identity
        var newTeams = ParseTeams(data);
        return newTeams != null && loginKnown ? (newTeams, cache.Login, true) : cache;
    }

    internal static bool TryParseJsonWithData(string json, out JsonDocument doc, out JsonElement root)
    {
        doc = null!;
        root = default;
        try
        {
            doc = JsonDocument.Parse(json);
            root = doc.RootElement;
            // Only a real payload counts: on a total GraphQL failure gh exits 1 with {"data": null, "errors": […]},
            // which must take the fallback path, not crash GetProperty("viewer") below.
            return root.TryGetProperty("data", out var d)
                && d.ValueKind == JsonValueKind.Object
                && d.TryGetProperty("viewer", out var v)
                && v.ValueKind == JsonValueKind.Object;
        }
        catch
        {
            doc?.Dispose();
            return false;
        }
    }

    private static async Task<GhSnapshot> BuildHostSnapshot(string host, JsonElement data, JsonElement viewer, JsonElement root, bool withNotes, bool withCounters, bool hasTeamsError, bool teamsKnown, bool teamsCapped, Func<string, string[], CancellationToken, Task<string>> runApi, CancellationToken ct)
    {
        var mine = viewer.GetProperty("pullRequests").GetProperty("nodes").EnumerateArray().Select(n =>
        {
            string? ci = null;
            var commits = n.GetProperty("commits").GetProperty("nodes");
            if (commits.GetArrayLength() > 0 && commits[0].GetProperty("commit").GetProperty("statusCheckRollup") is { ValueKind: JsonValueKind.Object } r)
                ci = r.GetProperty("state").GetString();
            return Pr(n, null, ci, Str(n, "reviewDecision"), host);
        }).ToList();

        var reviews = data.GetProperty("search").GetProperty("nodes").EnumerateArray()
            .Where(n => n.TryGetProperty("number", out _))
            .Select(n => Pr(n, n.TryGetProperty("author", out var a) && a.ValueKind == JsonValueKind.Object ? Str(a, "login") : null, null, null, host))
            .ToList();

        var notifications = 0;
        IReadOnlyList<GhNote> notes = [];
        int? mentions = null; // null = the notifications read failed: unavailable, never a fake 0
        try
        {
            using var nd = JsonDocument.Parse(await runApi(host, ["notifications?per_page=50"], ct));
            var notifs = nd.RootElement;
            notifications = notifs.GetArrayLength();
            if (withNotes) notes = ParseNotifications(notifs, 12, host);
            if (withCounters) mentions = CountMentions(notifs);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (HostDeselectedException) { throw; }
        catch { }

        GhCounters? counters = null;
        if (withCounters)
        {
            var parsedCounters = ParseCounters(data, root, hasTeamsError, teamsKnown, teamsCapped);
            if (parsedCounters != null)
                parsedCounters = parsedCounters with { Mentions = mentions };
            counters = parsedCounters;
        }

        return new GhSnapshot(Str(viewer, "login"), notifications, reviews, mine, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), null)
            { NotificationItems = notes, Counters = counters };
    }

    /// <summary>The REST notifications list (newest first) as widget rows; the number comes from the subject's API url.</summary>
    internal static List<GhNote> ParseNotifications(JsonElement list, int max, string host)
    {
        var notes = new List<GhNote>();
        if (list.ValueKind != JsonValueKind.Array) return notes;
        foreach (var n in list.EnumerateArray())
        {
            if (notes.Count >= max) break;
            if (!n.TryGetProperty("subject", out var s) || s.ValueKind != JsonValueKind.Object) continue;
            var repo = n.TryGetProperty("repository", out var r) && r.ValueKind == JsonValueKind.Object ? Str(r, "full_name") ?? "" : "";
            var url = Str(s, "url") ?? "";
            var tail = url[(url.LastIndexOf('/') + 1)..];
            var number = (Str(s, "type") is "PullRequest" or "Issue") && int.TryParse(tail, out var num) ? num : 0;
            notes.Add(new GhNote(repo, Str(s, "title") ?? "", Str(s, "type") ?? "", Str(n, "reason"), number,
                DateTimeOffset.TryParse(Str(n, "updated_at"), out var u) ? u.ToUnixTimeMilliseconds() : 0, host));
        }
        return notes;
    }

    private static GhPr Pr(JsonElement n, string? author, string? ci, string? review, string host) => new(
        n.GetProperty("repository").GetProperty("nameWithOwner").GetString() ?? "",
        n.GetProperty("number").GetInt32(),
        Str(n, "title") ?? "",
        author,
        n.TryGetProperty("isDraft", out var d) && d.ValueKind == JsonValueKind.True,
        review, ci,
        DateTimeOffset.TryParse(Str(n, "updatedAt"), out var u) ? u.ToUnixTimeMilliseconds() : 0, host);

    internal static string BuildQuery(IReadOnlyList<string> teams, string? viewerLogin = null)
    {
        var sb = new StringBuilder();
        // Only the viewer's own teams count (teams of the org the viewer is not a member of are irrelevant
        // for team-review-requested). The login is a GitHub login; validate it before putting it in the query.
        var loginFilter = viewerLogin != null && Regex.IsMatch(viewerLogin, @"^[A-Za-z0-9-]+$")
            ? $", userLogins: [\"{viewerLogin}\"]"
            : "";
        sb.Append("""
            query {
              viewer {
                login
                pullRequests(states: OPEN, first: 8, orderBy: {field: UPDATED_AT, direction: DESC}) {
                  nodes {
                    number title isDraft reviewDecision updatedAt
                    repository { nameWithOwner }
                    commits(last: 1) { nodes { commit { statusCheckRollup { state } } } }
                    reviewThreads(first: 10) { nodes { isResolved comments(last: 1) { nodes { viewerDidAuthor } } } }
                  }
                }
                organizations(first: 100) { nodes { login teams(first: 100PLACEHOLDER) { nodes { slug } } } }
              }
            """.Replace("PLACEHOLDER", loginFilter));

        // GitHub search query allows at most 5 OR operators (6 qualifiers max)
        var validTeams = teams.Where(t => ValidTeamSlugRegex.IsMatch(t)).Take(6).ToList();
        if (validTeams.Count > 0)
        {
            var teamQualifiers = "team-review-requested:" + string.Join(" OR team-review-requested:", validTeams);
            sb.Append("  toReviewTeam: search(query: \"is:pr is:open archived:false " + teamQualifiers + "\", type: ISSUE) { issueCount }\n");
        }

        sb.Append("""
              toReviewMe: search(query: "is:pr is:open archived:false user-review-requested:@me", type: ISSUE) { issueCount }
              myPrsCount: search(query: "is:pr is:open author:@me", type: ISSUE) { issueCount }
              needsMeChanges: search(query: "is:pr is:open author:@me review:changes-requested", type: ISSUE) { issueCount }
              ciFailed: search(query: "is:pr is:open author:@me status:failure", type: ISSUE) { issueCount }
              search(query: "is:pr is:open archived:false review-requested:@me", type: ISSUE, first: 8) {
                nodes {
                  ... on PullRequest { number title isDraft updatedAt author { login } repository { nameWithOwner } }
                }
              }
            }
            """);

        return sb.ToString();
    }

    internal static IReadOnlyList<string>? ParseTeams(JsonElement root)
    {
        // Accepts either the GraphQL `data` element (viewer.organizations) or the viewer element itself (organizations).
        if (root.TryGetProperty("viewer", out var viewerEl) && viewerEl.ValueKind == JsonValueKind.Object)
            root = viewerEl;
        if (!root.TryGetProperty("organizations", out var orgs))
            return null;
        if (orgs.ValueKind != JsonValueKind.Object || !orgs.TryGetProperty("nodes", out var orgNodes))
            return [];

        var result = new List<string>();
        foreach (var org in orgNodes.EnumerateArray())
        {
            if (org.ValueKind != JsonValueKind.Object) continue;
            var login = org.GetProperty("login").GetString();
            if (login == null) continue;
            if (!org.TryGetProperty("teams", out var teams) || teams.ValueKind != JsonValueKind.Object)
                continue;
            if (!teams.TryGetProperty("nodes", out var teamNodes) || teamNodes.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var team in teamNodes.EnumerateArray())
            {
                if (team.ValueKind != JsonValueKind.Object) continue;
                var slug = team.GetProperty("slug").GetString();
                if (slug != null && ValidTeamSlugRegex.IsMatch(login + "/" + slug))
                    result.Add(login + "/" + slug);
            }
        }
        return result.Count > 0 ? result : [];
    }

    /// <summary>Top-level aliases whose search failed in this response (first string element of each error path).</summary>
    internal static HashSet<string> ErroredAliases(JsonElement root)
    {
        var set = new HashSet<string>();
        if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Array)
        {
            foreach (var err in errors.EnumerateArray())
            {
                if (err.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in path.EnumerateArray())
                    {
                        if (p.ValueKind == JsonValueKind.String) { set.Add(p.GetString()!); break; }
                    }
                }
            }
        }
        return set;
    }

    internal static GhCounters? ParseCounters(JsonElement data, JsonElement root, bool hasTeamsError, bool teamsKnown = true, bool teamsCapped = false)
    {
        // A missing or errored alias means "unavailable" (null), never 0.
        var errored = ErroredAliases(root);
        int? Count(string alias) =>
            !errored.Contains(alias)
            && data.TryGetProperty(alias, out var el)
            && el.ValueKind == JsonValueKind.Object
            && el.TryGetProperty("issueCount", out var c)
            && c.ValueKind == JsonValueKind.Number ? c.GetInt32() : null;

        var toReviewMe = Count("toReviewMe");
        var toReviewTeam = Count("toReviewTeam");
        var myPrs = Count("myPrsCount");
        var needsMeChanges = Count("needsMeChanges");
        var ciFailed = Count("ciFailed");
        // To review is available only when its "me" count parsed and the team side is known and not capped
        // (a missing read:org scope, an empty team cache on the first poll, or >6 teams all mean unavailable).
        var available = !hasTeamsError && teamsKnown && !teamsCapped && toReviewMe != null;

        var unansweredThreads = 0;
        var needsMePrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (data.TryGetProperty("viewer", out var viewer) && viewer.TryGetProperty("pullRequests", out var prs) && prs.TryGetProperty("nodes", out var prNodes))
        {
            foreach (var pr in prNodes.EnumerateArray())
            {
                if (pr.ValueKind != JsonValueKind.Object) continue;
                var reviewDecision = Str(pr, "reviewDecision");
                var prKey = PrKey(pr);
                if (reviewDecision == "CHANGES_REQUESTED")
                {
                    if (prKey != null) needsMePrs.Add(prKey);
                    continue;
                }

                if (pr.TryGetProperty("reviewThreads", out var threads) && threads.TryGetProperty("nodes", out var threadNodes))
                {
                    bool hasUnanswered = false;
                    foreach (var thread in threadNodes.EnumerateArray())
                    {
                        if (thread.ValueKind != JsonValueKind.Object) continue;
                        var isResolved = thread.TryGetProperty("isResolved", out var ir) && ir.ValueKind == JsonValueKind.True;
                        if (isResolved) continue;
                        if (thread.TryGetProperty("comments", out var comments) && comments.TryGetProperty("nodes", out var commentNodes) && commentNodes.GetArrayLength() > 0)
                        {
                            var lastComment = commentNodes[0];
                            var viewerDidAuthor = lastComment.TryGetProperty("viewerDidAuthor", out var vda) && vda.ValueKind == JsonValueKind.True;
                            if (!viewerDidAuthor)
                            {
                                hasUnanswered = true;
                                break;
                            }
                        }
                    }
                    if (hasUnanswered)
                    {
                        unansweredThreads++;
                        if (prKey != null) needsMePrs.Add(prKey);
                    }
                }
            }
        }

        return new GhCounters
        {
            ToReview = new GhToReview(toReviewMe ?? 0, available ? toReviewTeam ?? 0 : 0, available),
            MyPrs = myPrs,
            NeedsMe = new GhNeedsMe(needsMeChanges, unansweredThreads),
            NeedsMePrs = needsMePrs.ToArray(),
            CiFailed = ciFailed,
            Mentions = null // set by BuildSnapshot from the notifications call; null when that read failed
        };
    }

    internal static int CountMentions(JsonElement list)
    {
        if (list.ValueKind != JsonValueKind.Array) return 0;
        var count = 0;
        foreach (var n in list.EnumerateArray())
        {
            var reason = Str(n, "reason");
            if (reason == "mention" || reason == "team_mention")
                count++;
        }
        return count;
    }

    internal static async Task<string> Gh(string[] args, CancellationToken ct) =>
        ReadOutput(await GitHubCli.RunAsync(args, ct));

    private static string ReadOutput(GhRun result, bool keepOutput = false) => result.ExitCode == 0 ? result.Output
        : throw new GhProcessException(keepOutput ? result.Output : "", RequestFailed);

    // gh writes UTF-8 whatever the console's code page. Left unset, the Windows agent decodes it with a legacy code page,
    // so "relatório" in a pull request title showed as "relatÃ³rio" (#1203). Only gh is pinned here: other tools run
    // through ToolProcess, such as netstat, can write the system code page.
    private static readonly UTF8Encoding GhEncoding = new(encoderShouldEmitUTF8Identifier: false);

    internal static async Task<string> RunGh(ProcessStartInfo psi, CancellationToken ct)
    {
        psi.StandardOutputEncoding ??= GhEncoding;
        psi.StandardErrorEncoding ??= GhEncoding;
        var result = await ToolProcess.RunAsync(psi, TimeSpan.FromSeconds(20), ct);
        return ReadOutput(new GhRun(result.ExitCode, result.Output, result.Error));
    }

    private static string? Str(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    /// <summary>The "repo/number" key the panel's myPrs rows carry, so a counter can point back at a list item.</summary>
    private static string? PrKey(JsonElement pr)
    {
        if (!pr.TryGetProperty("number", out var n) || n.ValueKind != JsonValueKind.Number) return null;
        var repo = pr.TryGetProperty("repository", out var r) && r.ValueKind == JsonValueKind.Object ? Str(r, "nameWithOwner") : null;
        return repo != null ? repo + "#" + n.GetInt32() : null;
    }

    internal static bool HasTeamsError(JsonElement root)
    {
        if (!root.TryGetProperty("errors", out var errors)) return false;
        foreach (var err in errors.EnumerateArray())
        {
            if (err.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.Array)
            {
                // A path can hold numeric list indexes (["viewer","organizations","nodes",0,"teams"]): compare only the string elements.
                var pathList = path.EnumerateArray()
                    .Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() : null)
                    .ToList();
                if (pathList.Contains("viewer") && (pathList.Contains("organizations") || pathList.Contains("teams")))
                    return true;
            }
        }
        return false;
    }

    private static readonly Regex ValidTeamSlugRegex = new Regex(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$");
}
