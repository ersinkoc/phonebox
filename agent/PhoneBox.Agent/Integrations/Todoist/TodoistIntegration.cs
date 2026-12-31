namespace PhoneBox.Agent;

/// <summary>Todoist as a source of the Task board widget: what the agent has to know of it (see <see cref="Integrations"/>).</summary>
internal static class TodoistIntegration
{
    internal static readonly Integration Entry = new("todoist",
        Normalize: c => c.Todoist = TodoistConfig.Normalized(c.Todoist),
        KeepSecrets: (proposed, current) => TodoistConfig.KeepSecrets(proposed, current.Todoist),
        Redact: TodoistConfig.Redact, // "tokenSet" instead of the API token
        AddServices: s => s.AddMonitor<TodoistMonitor>(),
        MapRoutes: MapRoutes);

    private static void MapRoutes(IEndpointRouteBuilder app)
    {
        // Task board with Todoist as its source: cached tasks (optional refresh), opt-in completion by opaque handle, and opt-in open on PC
        app.ForPhone("the Task board widget (Todoist)").MapGet("/api/todoist", async (string? widget, bool? refresh, HttpRequest req, TodoistMonitor todoist, HttpResponse res, CancellationToken ct) =>
        {
            res.Headers.CacheControl = "no-store";
            return await todoist.BoardAsync(req.Headers["X-PhoneBox-Device"].ToString(), widget, BrowserPanel.ForceAllowed(req.HttpContext, refresh), ct) is { } board
                ? Results.Json(board) : Results.NotFound();
        });
        app.ForPhone("completes a shown task (a widget option)").MapPost("/api/todoist/complete", (string? widget, Guid task, string? list, HttpRequest req, TodoistMonitor todoist, CancellationToken ct) =>
            todoist.CompleteAsync(req.Headers["X-PhoneBox-Device"].ToString(), widget, task, list, ct));
        app.ForPhone("opens a task on the computer (a widget option)").MapPost("/api/todoist/open", (string? widget, Guid? task, string? list, HttpRequest req, TodoistMonitor todoist) =>
            todoist.Open(req.Headers["X-PhoneBox-Device"].ToString(), widget, task, list) ? Results.Ok(new { ok = true }) : Results.BadRequest(new { ok = false }));
        app.MapPost("/api/todoist/test", async (TodoistConfig? body, TodoistMonitor todoist, CancellationToken ct) =>
            Results.Json(await todoist.TestAsync(body, ct)));
    }
}
