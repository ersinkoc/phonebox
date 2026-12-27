using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// Reads the Jira Cloud issues that are assigned to the user and not done, by the rules of <see cref="IssueMonitor"/>. GET
/// requests with one fixed query. The account is the site, the email, the token and its kind.
/// </summary>
public sealed partial class JiraMonitor : IssueMonitor
{
    internal const string Source = "jira";
    internal const string Gateway = "https://api.atlassian.com/ex/jira/";
    internal const string Query = "assignee = currentUser() AND statusCategory != Done ORDER BY duedate ASC, priority DESC";
    internal const int PageSize = 100;

    private string? _cloudId;

    public JiraMonitor(ConfigStore config, ILogger<JiraMonitor> log) : this(config, log, Handler(), TimeProvider.System) { }

    internal JiraMonitor(ConfigStore config, ILogger<JiraMonitor> log, HttpMessageHandler handler, TimeProvider time)
        : base(Source, config, log, handler, time) { }

    internal static bool Wanted(AgentConfig c) => Wanted(c, Source);

    private protected override bool Enabled(AgentConfig c) => c.Jira.Enabled;

    private protected override string AccountOf(AgentConfig c) => string.Join('\n', c.Jira.Site, c.Jira.Email, c.Jira.Token, c.Jira.Scoped);

    private protected override bool Ready(AgentConfig c) => c.Jira.Site is not null && JiraConfig.ValidEmail(c.Jira.Email) && JiraConfig.ValidToken(c.Jira.Token);

    private protected override void Forget() => _cloudId = null;

    private protected override async Task Prepare(AgentConfig c, CancellationToken ct)
    {
        // the site's id, which its public address gives without a login
        if (c.Jira.Scoped)
            _cloudId ??= Guid.TryParse(Text((await Get(c.Jira.Site + "/_edge/tenant_info", null, ct))?["cloudId"]), out var id) ? id.ToString() : throw new InvalidDataException();
    }

    private protected override async Task<Page> Ask(AgentConfig c, string? after, CancellationToken ct)
    {
        var site = c.Jira.Site!;
        var login = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(c.Jira.Email + ":" + c.Jira.Token)));
        var answer = await Get($"{(c.Jira.Scoped ? Gateway + _cloudId : site)}/rest/api/3/search/jql?jql={Uri.EscapeDataString(Query)}&fields=summary,status,priority,duedate&maxResults={PageSize}"
            + (after is null ? "" : "&nextPageToken=" + Uri.EscapeDataString(after)), login, ct);
        if (answer?["issues"] is not JsonArray list) throw new InvalidDataException();
        return new(list.OfType<JsonObject>().Select(i => Issue(i, site)), Text(answer["nextPageToken"]));
    }

    [GeneratedRegex("^[A-Z][A-Z0-9_]{0,99}-[0-9]{1,18}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyShape();

    /// <summary>The link is made here from the site in Settings and the key Jira gave. The query sorts by priority, so all have the same one here.</summary>
    private static Found? Issue(JsonObject issue, string site) =>
        Text(issue["key"]) is { } key && KeyShape().IsMatch(key) && issue["fields"] is JsonObject fields
            ? new(new(key, TrelloMonitor.Clean(Text(fields["summary"])) ?? "…", Name(fields["status"]), Name(fields["priority"]), Due(fields["duedate"])), 0, new Uri(site + "/browse/" + key))
            : null;

    private async Task<JsonObject?> Get(string address, AuthenticationHeaderValue? login, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.Authorization = login;
        request.Headers.Accept.ParseAdd("application/json");
        return await Send(request, login is not null, ct);
    }
}
