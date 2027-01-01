namespace PhoneBox.Agent;

/// <summary>Jira as a source of the Task board widget: what the agent has to know of it (see <see cref="Integrations"/>).</summary>
internal static class JiraIntegration
{
    internal static readonly Integration Entry = new("jira",
        Normalize: c => c.Jira = JiraConfig.Normalized(c.Jira),
        KeepSecrets: (proposed, current) => JiraConfig.KeepSecrets(proposed, current.Jira),
        Redact: JiraConfig.Redact, // "tokenSet" instead of the API token
        AddServices: s => s.AddMonitor<JiraMonitor>(),
        MapRoutes: MapRoutes);

    private static void MapRoutes(IEndpointRouteBuilder app)
    {
        // Task board with Jira as its source: the last issues read, for the widget that asks (a phone request never asks Jira)
        app.ForPhone("the Task board widget (Jira)").MapGet("/api/jira", (string? widget, HttpRequest req, JiraMonitor jira, HttpResponse res) =>
        {
            res.Headers.CacheControl = "no-store";
            return jira.Board(req.Headers["X-PhoneBox-Device"].ToString(), widget) is { } board ? Results.Json(board) : Results.NotFound();
        });
        // Opens one of those issues in this computer's browser by its key (only with the asking widget's own option on)
        app.ForPhone("opens an issue on the computer by its key (a widget option)").MapPost("/api/jira/open", (string? widget, string? key, string? list, HttpRequest req, JiraMonitor jira) =>
            jira.Open(req.Headers["X-PhoneBox-Device"].ToString(), widget, key, list) ? Results.Ok(new { ok = true }) : Results.BadRequest(new { ok = false }));
    }
}
