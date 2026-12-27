using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// Reads the Linear issues that are assigned to the user and not done, for the Task board widgets whose source is Linear, by
/// the same rules as <see cref="JiraMonitor"/>: only while Linear is on in Settings and such a widget is on an enabled page,
/// every <see cref="PollEvery"/>, one reading however many phones ask. Linear's API takes POST only, so what is sent is one
/// constant query, <see cref="Query"/>, and the place to go on from. After Linear refuses the key nothing is sent until the
/// key changes.
/// </summary>
public sealed partial class LinearMonitor : BackgroundService
{
    internal const string Source = "linear";
    internal const string Address = "https://api.linear.app/graphql";
    internal const string Query = """
        query($after: String) { viewer { assignedIssues(first: 100, after: $after, filter: { state: { type: { nin: ["completed", "canceled", "duplicate"] } } }) { nodes { identifier title url dueDate priority priorityLabel state { name } } pageInfo { hasNextPage endCursor } } } }
        """;
    internal const int MaxIssues = 200, MaxPages = 5;
    internal static readonly TimeSpan PollEvery = TimeSpan.FromMinutes(5);

    /// <param name="Links">Each issue's own page, by its key. It stays here.</param>
    private sealed record Published(JiraSnapshot Value, string? Key, string? List, IReadOnlyDictionary<string, Uri> Links);

    private static readonly Dictionary<string, Uri> NoLinks = [];

    private readonly ConfigStore _config;
    private readonly ILogger<LinearMonitor> _log;
    private readonly HttpClient _http;
    private readonly TimeProvider _time;
    private volatile Published _published = new(JiraMonitor.Empty(null), null, null, NoLinks);
    private string? _key;
    private string? _list; // a new one for each key, so a tap on an older list opens nothing
    private string? _refused; // the key Linear refused: it stays refused when Linear is turned off and on
    private DateTimeOffset _nextPoll = DateTimeOffset.MinValue;
    private readonly Dictionary<string, DateTimeOffset> _asked = []; // until when Linear asked each key to wait: it holds when Linear is turned off and on
    private int _failures;

    /// <summary>Test seam: opens an issue's page on this computer.</summary>
    internal Action<Uri> Opener { get; init; } = FeedMonitor.OpenInBrowser;

    public LinearMonitor(ConfigStore config, ILogger<LinearMonitor> log)
        : this(config, log, new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }, TimeProvider.System) { }

    /// <summary>No redirects: the key goes to <see cref="Address"/> and nowhere else.</summary>
    internal LinearMonitor(ConfigStore config, ILogger<LinearMonitor> log, HttpMessageHandler handler, TimeProvider time)
    {
        _config = config;
        _log = log;
        _time = time;
        _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 4 * 1024 * 1024 };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("PhoneBox/" + AppPaths.Version);
    }

    private static bool IsLinear(WidgetConfig w) => w.Str("source") == Source;

    internal static bool Wanted(AgentConfig c) => PanelWidgets.OnEnabledPages(c, TrelloMonitor.WidgetType).Any(IsLinear);

    private static bool IsActive(AgentConfig c, string? key) => c.Linear.Enabled && Wanted(c) && c.Linear.ApiKey == key;

    /// <summary>The last answer for the Task board this phone names as "page/widget", null when it is not one with Linear; never asks Linear.</summary>
    public JiraBoard? Board(string? deviceId, string? widget) => Board(_config.Get(), _published, deviceId, widget);

    private static JiraBoard? Board(AgentConfig c, Published published, string? deviceId, string? widget)
    {
        if (PanelWidgets.Find(c, deviceId, widget, TrelloMonitor.WidgetType) is not { } w || !IsLinear(w)) return null;
        var current = c.Linear.Enabled && published.Key == c.Linear.ApiKey;
        return new(c.Linear.Enabled, w.Bool("openIssue") == true, current ? published.Value : JiraMonitor.Empty(null), current ? published.List : null);
    }

    /// <summary>
    /// Opens an issue of the current list in this computer's browser, for a widget with its own option on. The phone names the
    /// issue only: the address is the one Linear gave with it. False when it is not allowed, not in the list, tapped on a list
    /// of another key or did not work.
    /// </summary>
    public bool Open(string? deviceId, string? widget, string? key, string? list)
    {
        var published = _published; // one read: the list and its links belong together
        if (Board(_config.Get(), published, deviceId, widget) is not { Enabled: true, CanOpen: true, List: { } current } || current != list
            || key is null || !published.Links.TryGetValue(key, out var link)) return false;
        try { Opener(link); }
        catch (Exception ex) { _log.LogWarning("linear: could not open an issue: {Msg}", ex.GetType().Name); return false; }
        _log.LogInformation("linear issue opened from the phone");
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

    /// <summary>One turn of the loop: start, stop or switch key, and read when a reading is due.</summary>
    internal async Task Tick(CancellationToken ct)
    {
        var c = _config.Get();
        if (!c.Linear.Enabled || !Wanted(c))
        {
            Reset(null);
            return;
        }
        var key = c.Linear.ApiKey;
        if (key is null || !JiraConfig.ValidToken(key)) // the same shape: printable, without spaces
        {
            Reset(null);
            _published = new(JiraMonitor.Empty("setup"), key, null, NoLinks);
            return;
        }
        if (key != _key) Reset(key);
        if (_refused == key)
        {
            _published = new(JiraMonitor.Empty("refused"), key, null, NoLinks);
            return;
        }
        if (_time.GetUtcNow() < _nextPoll || (_asked.TryGetValue(key, out var until) && _time.GetUtcNow() < until)) return;
        try
        {
            // null: turned off, the widget removed or another key while it read: the next turn starts over
            if (await Read(key, ct) is not { } read || !IsActive(_config.Get(), key)) return;
            var end = _time.GetUtcNow();
            _published = new(new(true, null, end.ToUnixTimeMilliseconds(), read.Issues), key, _list, read.Links);
            _failures = 0;
            _nextPoll = end + PollEvery;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            var answer = ex as JiraAnswerException;
            var refused = answer is { Status: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden };
            // it counts even when Linear was turned off meanwhile: turning it on again must not send that key again
            if (refused) (_refused, _published) = (key, new(JiraMonitor.Empty("refused"), key, null, NoLinks));
            if (answer?.RetryAfter is { } asked)
            {
                foreach (var (old, end) in _asked.ToList()) if (end <= _time.GetUtcNow()) _asked.Remove(old);
                _asked[key] = _time.GetUtcNow() + JiraMonitor.RetryDelay(_failures + 1, asked);
            }
            if (!IsActive(_config.Get(), key)) return;
            _failures++;
            _nextPoll = _time.GetUtcNow() + JiraMonitor.RetryDelay(_failures, answer?.RetryAfter);
            // after any failure but a refusal the last issues stay, marked as not current
            if (!refused) _published = _published with { Value = _published.Value with { Connected = false, ErrorKind = "failed" } };
            // never the key, an issue or Linear's own words
            _log.LogInformation("linear: {Msg}", answer is null ? ex.GetType().Name : "HTTP " + (int)answer.Status);
        }
    }

    private void Reset(string? key)
    {
        if (key != _key) _list = Guid.NewGuid().ToString("N");
        _key = key;
        _failures = 0;
        _nextPoll = DateTimeOffset.MinValue;
        _published = new(JiraMonitor.Empty(null), key, null, NoLinks);
    }

    private async Task<(List<JiraIssue> Issues, Dictionary<string, Uri> Links)?> Read(string key, CancellationToken ct)
    {
        var found = new Dictionary<string, (JiraIssue Issue, int Priority, Uri? Link)>(StringComparer.Ordinal);
        string? next = null;
        for (var page = 0; page < MaxPages && found.Count < MaxIssues; page++)
        {
            // checked before each request: once Linear is turned off, nothing more is asked
            if (!IsActive(_config.Get(), key)) return null;
            var list = await Ask(key, next, ct);
            if (list["nodes"] is not JsonArray nodes) throw new InvalidDataException();
            foreach (var node in nodes.OfType<JsonObject>().Select(Issue))
                if (node is { } n && found.Count < MaxIssues) found.TryAdd(n.Issue.Key, n);
            var after = Text(list["pageInfo"]?["endCursor"]);
            if (list["pageInfo"]?["hasNextPage"] is not JsonValue more || !more.TryGetValue<bool>(out var goOn) || !goOn || string.IsNullOrEmpty(after) || after == next) break;
            next = after;
        }
        // soonest due first and issues without a date last, then by priority
        return (found.Values.OrderBy(i => i.Issue.Due ?? "9999-99-99", StringComparer.Ordinal).ThenBy(i => i.Priority).Select(i => i.Issue).ToList(),
            found.Where(i => i.Value.Link is not null).ToDictionary(i => i.Key, i => i.Value.Link!, StringComparer.Ordinal));
    }

    [GeneratedRegex("^[A-Z0-9_]{1,20}-[0-9]{1,18}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyShape();

    private static (JiraIssue Issue, int Priority, Uri? Link)? Issue(JsonObject node)
    {
        if (Text(node["identifier"]) is not { } id || !KeyShape().IsMatch(id)) return null;
        var due = DateOnly.TryParseExact(Text(node["dueDate"]), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
        // 1 is urgent and 4 low; 0 is none, which has a label too
        var priority = node["priority"] is JsonValue v && v.TryGetValue<double>(out var p) && p is >= 1 and <= 4 ? (int)p : 5;
        var link = Uri.TryCreate(Text(node["url"]), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "linear.app" && uri.IsDefaultPort && uri.UserInfo.Length == 0 ? uri : null;
        return (new(id, TrelloMonitor.Clean(Text(node["title"])) ?? "…", TrelloMonitor.Clean(Text(node["state"] is JsonObject s ? s["name"] : null)),
            priority == 5 ? null : TrelloMonitor.Clean(Text(node["priorityLabel"])), due), priority, link);
    }

    /// <summary>One request, and the list in its answer.</summary>
    private async Task<JsonObject> Ask(string key, string? after, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Address);
        request.Headers.TryAddWithoutValidation("Authorization", key); // a personal key goes without "Bearer"
        request.Content = new StringContent(JsonSerializer.Serialize(new { query = Query, variables = new { after } }), Encoding.UTF8, "application/json");
        using var response = await _http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            var wait = response.Headers.RetryAfter;
            throw new JiraAnswerException(response.StatusCode, wait?.Delta ?? wait?.Date - _time.GetUtcNow(), true);
        }
        var answer = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct)) as JsonObject;
        // an error may come with 200, and with a part of the issues: neither is a reading
        if (answer?["errors"] is JsonArray { Count: > 0 } || answer?["data"] is not JsonObject data || data["viewer"] is not JsonObject viewer || viewer["assignedIssues"] is not JsonObject list)
            throw new InvalidDataException();
        return list;
    }

    private static string? Text(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
