using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// Reads the Linear issues that are assigned to the user and not done, by the rules of <see cref="IssueMonitor"/>. Linear's
/// API takes POST only, so what is sent is one constant query, <see cref="Query"/>, and the place to go on from. The account
/// is the key.
/// </summary>
public sealed partial class LinearMonitor : IssueMonitor
{
    internal const string Source = "linear";
    internal const string Address = "https://api.linear.app/graphql";
    internal const string Query = """
        query($after: String) { viewer { assignedIssues(first: 100, after: $after, filter: { state: { type: { nin: ["completed", "canceled", "duplicate"] } } }) { nodes { identifier title url dueDate priority priorityLabel state { name } } pageInfo { hasNextPage endCursor } } } }
        """;

    public LinearMonitor(ConfigStore config, ILogger<LinearMonitor> log) : this(config, log, Handler(), TimeProvider.System) { }

    internal LinearMonitor(ConfigStore config, ILogger<LinearMonitor> log, HttpMessageHandler handler, TimeProvider time)
        : base(Source, config, log, handler, time) { }

    internal static bool Wanted(AgentConfig c) => Wanted(c, Source);

    private protected override bool Enabled(AgentConfig c) => c.Linear.Enabled;

    private protected override string? AccountOf(AgentConfig c) => c.Linear.ApiKey;

    private protected override bool Ready(AgentConfig c) => JiraConfig.ValidToken(c.Linear.ApiKey); // the same shape: printable, without spaces

    private protected override async Task<Page> Ask(AgentConfig c, string? after, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Address);
        request.Headers.TryAddWithoutValidation("Authorization", c.Linear.ApiKey); // a personal key goes without "Bearer"
        request.Content = new StringContent(JsonSerializer.Serialize(new { query = Query, variables = new { after } }), Encoding.UTF8, "application/json");
        var answer = await Send(request, true, ct);
        // an error may come with 200, and with a part of the issues: neither is a reading
        if (answer?["errors"] is JsonArray { Count: > 0 } || answer?["data"] is not JsonObject data || data["viewer"] is not JsonObject viewer
            || viewer["assignedIssues"] is not JsonObject list || list["nodes"] is not JsonArray nodes)
            throw new InvalidDataException();
        var more = list["pageInfo"]?["hasNextPage"] is JsonValue v && v.TryGetValue<bool>(out var goOn) && goOn;
        return new(nodes.OfType<JsonObject>().Select(Issue), more ? Text(list["pageInfo"]?["endCursor"]) : null);
    }

    [GeneratedRegex("^[A-Z0-9_]{1,20}-[0-9]{1,18}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyShape();

    private static Found? Issue(JsonObject node)
    {
        if (Text(node["identifier"]) is not { } id || !KeyShape().IsMatch(id)) return null;
        // 1 is urgent and 4 low; 0 is none, which has a label too
        var priority = node["priority"] is JsonValue v && v.TryGetValue<double>(out var p) && p is >= 1 and <= 4 ? (int)p : 5;
        // the address is the one Linear gave
        var link = Uri.TryCreate(Text(node["url"]), UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "linear.app" && uri.IsDefaultPort && uri.UserInfo.Length == 0 ? uri : null;
        return new(new(id, TrelloMonitor.Clean(Text(node["title"])) ?? "…", Name(node["state"]),
            priority == 5 ? null : TrelloMonitor.Clean(Text(node["priorityLabel"])), Due(node["dueDate"])), priority, link);
    }
}
