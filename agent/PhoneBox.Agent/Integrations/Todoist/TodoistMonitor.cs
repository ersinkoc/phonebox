using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// A Todoist task as the phone gets it: its title, project name, due date ("2026-12-31", null without one), whether it is
/// priority 1 (urgent), its priority (1..4) and, only when completion or opening is allowed on this widget, a per-session
/// opaque handle. Never the Todoist id, description, comments or URL.
/// </summary>
public sealed record TodoistTask(string Name, string List, string? Date, bool Star, int Priority, Guid? Task);

/// <summary>
/// Connected: the last reading worked. ErrorKind: "setup" (token missing in Settings), "refused" (Todoist refused the token)
/// or "failed" (no usable answer; the agent tries again), else null. Updated: when the tasks were read (ms).
/// </summary>
public sealed record TodoistSnapshot(bool Connected, string? ErrorKind, long? Updated, IReadOnlyList<TodoistTask> Cards);

/// <summary>
/// What one Task board with Todoist as its source gets: canComplete and canOpen are that widget's own options (both off by
/// default). List is a random id per account that completion and task-open requests send back.
/// </summary>
public sealed record TodoistBoard(bool Enabled, bool CanComplete, bool CanOpen, TodoistSnapshot Snapshot, string? List = null, int? RefreshInMs = null);

/// <summary>Result of the local Settings connection test against Todoist API v1 (never carries the token or task text).</summary>
public sealed record TodoistTestResult(bool Ok, string? ErrorKind, int? Projects = null, int? Tasks = null, int? Inbox = null, int? StatusCode = null);

/// <summary>
/// Reads open Todoist tasks via Todoist API v1 (<c>https://api.todoist.com/api/v1/</c>) for Task board widgets with source
/// "todoist". Only polls while Todoist is enabled in Settings and such a widget is on an enabled page. Completing a task or
/// opening Todoist on the PC is opt-in per widget and uses opaque per-session handles so Todoist IDs stay on this computer.
/// </summary>
public sealed partial class TodoistMonitor : BackgroundService
{
    internal const string Source = "todoist";
    internal const string BaseAddress = "https://api.todoist.com/api/v1/";
    internal static readonly Uri InboxUri = new("https://app.todoist.com/app/inbox");
    internal const int MaxTasks = 200;
    internal const int MaxStoredTasks = 1000;
    internal const int MaxPages = 5;
    internal static readonly TimeSpan PollEvery = TimeSpan.FromMinutes(2);
    internal static readonly TimeSpan ManualRefreshGap = TimeSpan.FromSeconds(5);

    private static readonly byte[] HandleKey = RandomNumberGenerator.GetBytes(32);

    private sealed record Entry(string TaskId, string Name, string Project, bool IsInbox, string? Date, int Priority, bool IsRecurring, Guid Handle);
    private sealed record Published(bool Connected, string? ErrorKind, long? Updated, string? Account, string? List, IReadOnlyList<Entry> Items);

    private readonly ConfigStore _config;
    private readonly ILogger<TodoistMonitor> _log;
    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private readonly object _writeLock = new();
    private readonly HashSet<string> _completing = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _asked = [];

    private volatile Published _published = Nothing(null, null);
    private string? _account;
    private string? _list;
    private string? _refused;
    private DateTimeOffset _nextPoll = DateTimeOffset.MinValue;
    private DateTimeOffset _lastManual = DateTimeOffset.MinValue;
    private int _failures;

    /// <summary>Test seam: opens Todoist or a task page on this computer.</summary>
    internal Action<Uri> Opener { get; init; } = FeedMonitor.OpenInBrowser;

    public TodoistMonitor(ConfigStore config, ILogger<TodoistMonitor> log)
        : this(config, log, new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, TimeProvider.System) { }

    internal TodoistMonitor(ConfigStore config, ILogger<TodoistMonitor> log, HttpMessageHandler handler, TimeProvider time)
    {
        _config = config;
        _log = log;
        _time = time;
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("PhoneBox/" + AppPaths.Version);
    }

    internal static bool Wanted(AgentConfig c) => IssueMonitor.Wanted(c, Source);

    internal static Guid HandleOf(string taskId, string? due) =>
        new(HMACSHA256.HashData(HandleKey, Encoding.UTF8.GetBytes(taskId + "\0" + (due ?? ""))).AsSpan(0, 16));

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex TaskIdShape();

    private static Published Nothing(string? errorKind, string? account) => new(false, errorKind, null, account, null, []);

    private static bool IsOn(AgentConfig c) => c.Todoist.Enabled && Wanted(c);

    private static string? AccountOf(AgentConfig c) => c.Todoist.Token;

    private static bool Ready(AgentConfig c) => JiraConfig.ValidToken(c.Todoist.Token);

    private bool IsActive(string account) => _config.Get() is var c && IsOn(c) && AccountOf(c) == account;

    private static string ViewOf(WidgetConfig w) => w.Str("todoistView") is { } v and ("inbox" or "today" or "planned" or "all") ? v : "inbox";

    private IEnumerable<Entry> Filter(IReadOnlyList<Entry> items, string view)
    {
        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return view switch
        {
            "inbox" => items.Where(e => e.IsInbox),
            "today" => items.Where(e => e.Date is not null && string.CompareOrdinal(e.Date, today) <= 0),
            "planned" => items.Where(e => e.Date is not null),
            _ => items,
        };
    }

    /// <summary>The last reading for the Task board this phone names as "page/widget", null when it is not a Todoist board.</summary>
    public TodoistBoard? Board(string? deviceId, string? widget) => BuildBoard(_config.Get(), _published, deviceId, widget);

    /// <summary>Returns the board snapshot, triggering an initial read or manual refresh when needed.</summary>
    public async Task<TodoistBoard?> BoardAsync(string? deviceId, string? widget, bool force, CancellationToken ct)
    {
        var c = _config.Get();
        if (PanelWidgets.Find(c, deviceId, widget, TrelloMonitor.WidgetType) is not { } w || w.Str("source") != Source) return null;
        var account = AccountOf(c);
        var published = _published;
        var needsInitial = c.Todoist.Enabled && Ready(c)
            && (published.Account != account || (published.Updated is null && published.ErrorKind is null && _refused != account));
        if ((force || needsInitial) && c.Todoist.Enabled && Ready(c))
        {
            await _pollGate.WaitAsync(ct);
            try
            {
                var now = _time.GetUtcNow();
                if (force && now - _lastManual >= ManualRefreshGap)
                {
                    _lastManual = now;
                    _nextPoll = DateTimeOffset.MinValue;
                    await TickCore(ct);
                }
                else if (needsInitial)
                {
                    await TickCore(ct);
                }
            }
            finally { _pollGate.Release(); }
        }
        return BuildBoard(_config.Get(), _published, deviceId, widget);
    }

    /// <summary>
    /// Local-only Settings test: checks a typed or stored Todoist personal API token against Todoist API v1
    /// (<c>/projects</c> and <c>/tasks</c>) and reports connection status and counts without exposing token or task titles.
    /// </summary>
    internal async Task<TodoistTestResult> TestAsync(TodoistConfig? sent, CancellationToken ct)
    {
        var token = TodoistConfig.TokenForTest(sent, _config.Get().Todoist);
        if (!JiraConfig.ValidToken(token)) return new(false, "setup");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var projBody = await GetJson(BaseAddress + "projects?limit=200", token!, limit.Token);
            if (projBody?["results"] is not JsonArray projResults) return new(false, "failed");
            var projects = 0;
            string? inboxId = null;
            foreach (var p in projResults.OfType<JsonObject>())
            {
                var id = Text(p["id"]);
                if (string.IsNullOrEmpty(id)) continue;
                projects++;
                if (Bool(p["inbox_project"]) || Bool(p["is_inbox_project"])) inboxId = id;
            }
            var taskBody = await GetJson(BaseAddress + "tasks?limit=200", token!, limit.Token);
            if (taskBody?["results"] is not JsonArray taskResults) return new(false, "failed");
            var tasks = 0;
            var inbox = 0;
            foreach (var t in taskResults.OfType<JsonObject>())
            {
                if (Bool(t["checked"]) || Bool(t["is_deleted"])) continue;
                tasks++;
                if (inboxId is not null && Text(t["project_id"]) == inboxId) inbox++;
            }
            return new(true, null, projects, tasks, inbox, 200);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (IssueAnswerException ex)
        {
            var kind = ex.Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? "refused"
                : ex.Status == HttpStatusCode.TooManyRequests ? "rateLimit"
                : "failed";
            return new(false, kind, StatusCode: (int)ex.Status);
        }
        catch (Exception)
        {
            return new(false, "failed");
        }
    }

    private TodoistBoard? BuildBoard(AgentConfig c, Published published, string? deviceId, string? widget)
    {
        if (PanelWidgets.Find(c, deviceId, widget, TrelloMonitor.WidgetType) is not { } w || w.Str("source") != Source) return null;
        var enabled = c.Todoist.Enabled;
        var canComplete = w.Bool("completeTodoist") == true;
        var canOpen = w.Bool("openTodoist") == true;
        var current = enabled && published.Account == AccountOf(c);
        if (!current)
            return new(enabled, canComplete, canOpen, new(false, null, null, []), null, enabled ? 5000 : null);
        var includeHandle = canComplete || canOpen;
        var cards = Filter(published.Items, ViewOf(w)).Take(MaxTasks)
            .Select(e => new TodoistTask(e.Name, e.Project, e.Date, e.Priority == 4, e.Priority, includeHandle ? e.Handle : null))
            .ToList();
        var refreshInMs = !published.Connected && published.ErrorKind is null ? 5000 : 60000;
        return new(enabled, canComplete, canOpen, new(published.Connected, published.ErrorKind, published.Updated, cards), published.List, refreshInMs);
    }

    /// <summary>
    /// Marks one displayed task completed in Todoist (<c>POST /api/v1/tasks/{id}/close</c>) for a widget with its own
    /// <c>completeTodoist</c> option enabled. Returns 200 on success, 404 when not allowed/found, 409 on duplicate in-flight
    /// request, or 502 when Todoist fails.
    /// </summary>
    public async Task<IResult> CompleteAsync(string? deviceId, string? widget, Guid task, string? list, CancellationToken ct)
    {
        var c = _config.Get();
        var published = _published;
        if (!c.Todoist.Enabled || !Ready(c) || AccountOf(c) is not { } account || published.Account != account || published.List != list)
            return Results.NotFound(new { ok = false });
        if (PanelWidgets.Find(c, deviceId, widget, TrelloMonitor.WidgetType) is not { } w || w.Str("source") != Source || w.Bool("completeTodoist") != true)
            return Results.NotFound(new { ok = false });

        var entry = Filter(published.Items, ViewOf(w)).Take(MaxTasks).FirstOrDefault(e => e.Handle == task);
        if (entry is null || !TaskIdShape().IsMatch(entry.TaskId)) return Results.NotFound(new { ok = false });

        lock (_writeLock)
        {
            if (!_completing.Add(entry.TaskId)) return Results.Conflict(new { ok = false });
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, BaseAddress + "tasks/" + Uri.EscapeDataString(entry.TaskId) + "/close");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", account);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                await _pollGate.WaitAsync(ct);
                try
                {
                    if (_account == account) (_refused, _published) = (account, Nothing("refused", account));
                }
                finally { _pollGate.Release(); }
                return Results.StatusCode(502);
            }
            if (!response.IsSuccessStatusCode) return Results.StatusCode(502);

            await _pollGate.WaitAsync(ct);
            try
            {
                if (_published.Account == account && _published.List == list)
                {
                    var remaining = _published.Items.Where(e => e.TaskId != entry.TaskId).ToList();
                    _published = _published with { Items = remaining };
                    if (entry.IsRecurring)
                    {
                        _nextPoll = DateTimeOffset.MinValue;
                        await TickCore(ct);
                    }
                }
            }
            finally { _pollGate.Release(); }

            _log.LogInformation("todoist task completed from the phone");
            return Results.Ok(new { ok = true });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            _log.LogWarning("todoist: could not complete a task: {Msg}", ex.GetType().Name);
            return Results.StatusCode(502);
        }
        finally
        {
            lock (_writeLock) _completing.Remove(entry.TaskId);
        }
    }

    /// <summary>
    /// Opens Todoist on this computer for a widget with its own <c>openTodoist</c> option enabled. Without a task handle,
    /// opens the Todoist Inbox so the user can create or manage tasks; with a handle, opens that specific task from the
    /// widget's current list so the user can edit it.
    /// </summary>
    public bool Open(string? deviceId, string? widget, Guid? task, string? list)
    {
        var c = _config.Get();
        if (!c.Todoist.Enabled) return false;
        if (PanelWidgets.Find(c, deviceId, widget, TrelloMonitor.WidgetType) is not { } w || w.Str("source") != Source || w.Bool("openTodoist") != true)
            return false;

        Uri target;
        if (task is null)
        {
            target = InboxUri;
        }
        else
        {
            var published = _published;
            if (published.Account != AccountOf(c) || published.List != list) return false;
            var entry = Filter(published.Items, ViewOf(w)).Take(MaxTasks).FirstOrDefault(e => e.Handle == task.Value);
            if (entry is null || !TaskIdShape().IsMatch(entry.TaskId)) return false;
            target = new Uri("https://app.todoist.com/app/task/" + entry.TaskId);
        }

        try { Opener(target); }
        catch (Exception ex) { _log.LogWarning("todoist: could not open in browser: {Msg}", ex.GetType().Name); return false; }
        _log.LogInformation("todoist opened from the phone");
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            await Tick(ct);
            try { await Task.Delay(TimeSpan.FromSeconds(5), _time, ct); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>One turn of the loop: start, stop or switch account, and read when a reading is due.</summary>
    internal async Task Tick(CancellationToken ct)
    {
        await _pollGate.WaitAsync(ct);
        try { await TickCore(ct); }
        finally { _pollGate.Release(); }
    }

    private async Task TickCore(CancellationToken ct)
    {
        foreach (var (old, end) in _asked.ToList()) if (end <= _time.GetUtcNow()) _asked.Remove(old);
        var c = _config.Get();
        if (!IsOn(c))
        {
            Reset(null);
            return;
        }
        var account = AccountOf(c);
        if (account != _account) Reset(account);
        if (account is null || !Ready(c))
        {
            _published = Nothing("setup", account);
            return;
        }
        if (_refused == account)
        {
            _published = Nothing("refused", account);
            return;
        }
        if (_time.GetUtcNow() < _nextPoll || (_asked.TryGetValue(Hash(account), out var until) && _time.GetUtcNow() < until)) return;
        try
        {
            if (await Read(account, ct) is not { } items || !IsActive(account)) return;
            var end = _time.GetUtcNow();
            _published = new(true, null, end.ToUnixTimeMilliseconds(), account, _list, items);
            _failures = 0;
            _nextPoll = end + PollEvery;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            var answer = ex as IssueAnswerException;
            var refused = answer is { WithToken: true, Status: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden };
            if (refused) (_refused, _published) = (account, Nothing("refused", account));
            if (answer?.RetryAfter is { } asked) _asked[Hash(account)] = _time.GetUtcNow() + IssueMonitor.RetryDelay(_failures + 1, asked);
            if (!IsActive(account)) return;
            _failures++;
            _nextPoll = _time.GetUtcNow() + IssueMonitor.RetryDelay(_failures, answer?.RetryAfter);
            if (!refused) _published = _published with { Connected = false, ErrorKind = "failed" };
            _log.LogInformation("todoist: {Msg}", answer is null ? ex.GetType().Name : "HTTP " + (int)answer.Status);
        }
    }

    private static string Hash(string account) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(account)));

    private void Reset(string? account)
    {
        if (account != _account) _list = Guid.NewGuid().ToString("N");
        _account = account;
        _failures = 0;
        _nextPoll = DateTimeOffset.MinValue;
        _published = Nothing(null, account);
    }

    private async Task<List<Entry>?> Read(string token, CancellationToken ct)
    {
        // 1. Read projects (to map project_id -> name and identify the Inbox project)
        var projects = new Dictionary<string, string>(StringComparer.Ordinal);
        string? inboxId = null;
        string? cursor = null;
        for (var page = 0; page < MaxPages; page++)
        {
            if (!IsActive(token)) return null;
            var url = BaseAddress + "projects?limit=200" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
            var body = await GetJson(url, token, ct);
            if (body?["results"] is not JsonArray results) throw new InvalidDataException();
            foreach (var p in results.OfType<JsonObject>())
            {
                var id = Text(p["id"]);
                var name = TrelloMonitor.Clean(Text(p["name"]));
                if (string.IsNullOrEmpty(id) || name is null) continue;
                projects[id] = name;
                if (Bool(p["inbox_project"]) || Bool(p["is_inbox_project"])) inboxId = id;
            }
            var next = Text(body["next_cursor"]);
            if (string.IsNullOrEmpty(next) || next == cursor) break;
            cursor = next;
        }

        // 2. Read open tasks
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<Entry>();
        cursor = null;
        for (var page = 0; page < MaxPages && items.Count < MaxStoredTasks; page++)
        {
            if (!IsActive(token)) return null;
            var url = BaseAddress + "tasks?limit=200" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor));
            var body = await GetJson(url, token, ct);
            if (body?["results"] is not JsonArray results) throw new InvalidDataException();
            foreach (var node in results.OfType<JsonObject>())
            {
                if (items.Count >= MaxStoredTasks) break;
                if (Bool(node["checked"]) || Bool(node["is_deleted"])) continue;
                var id = Text(node["id"]);
                if (id is null || !TaskIdShape().IsMatch(id) || !seen.Add(id)) continue;
                var name = TrelloMonitor.Clean(Text(node["content"])) ?? "…";
                var projectId = Text(node["project_id"]);
                var project = projectId is not null && projects.TryGetValue(projectId, out var pn) ? pn : "Inbox";
                var isInbox = inboxId is not null ? projectId == inboxId : string.Equals(project, "Inbox", StringComparison.OrdinalIgnoreCase);
                var dueObj = node["due"] as JsonObject;
                var rawDue = Text(dueObj?["date"]);
                var date = ParseDue(rawDue, _time.LocalTimeZone);
                var recurring = Bool(dueObj?["is_recurring"]);
                var priority = node["priority"] is JsonValue pv && pv.TryGetValue<int>(out var pr) && pr is >= 1 and <= 4 ? pr : 1;
                items.Add(new(id, name, project, isInbox, date, priority, recurring, HandleOf(id, rawDue)));
            }
            var next = Text(body["next_cursor"]);
            if (string.IsNullOrEmpty(next) || next == cursor) break;
            cursor = next;
        }

        // Soonest due first, undated last, then highest Todoist priority (4=P1 urgent first)
        return items
            .OrderBy(e => e.Date ?? "9999-99-99", StringComparer.Ordinal)
            .ThenByDescending(e => e.Priority)
            .ToList();
    }

    private async Task<JsonObject?> GetJson(string url, string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var wait = response.Headers.RetryAfter;
            throw new IssueAnswerException(response.StatusCode, wait?.Delta ?? wait?.Date - _time.GetUtcNow(), true);
        }
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonObject;
    }

    private static string? Text(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static bool Bool(JsonNode? value) => value is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    internal static string? ParseDue(string? raw, TimeZoneInfo localZone)
    {
        if (string.IsNullOrEmpty(raw)) return null;
        if (raw.Length == 10)
        {
            return DateOnly.TryParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
        }
        if (raw.Length > 10 && raw[10] is 'T' or 't')
        {
            if (!DateOnly.TryParseExact(raw.AsSpan(0, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                return null;
            var hasZone = raw.AsSpan(11).IndexOfAny(['Z', 'z', '+', '-']) >= 0;
            if (hasZone)
            {
                if (!DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto))
                    return null;
                var local = TimeZoneInfo.ConvertTime(dto, localZone);
                return DateOnly.FromDateTime(local.DateTime).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
            if (!DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
                return null;
            return DateOnly.FromDateTime(dt).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        return null;
    }
}
