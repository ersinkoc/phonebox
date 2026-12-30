namespace PhoneBox.Agent;

/// <summary>Linear as a source of the Task board widget: what the agent has to know of it (see <see cref="Integrations"/>).</summary>
internal static class LinearIntegration
{
    internal static readonly Integration Entry = new("linear",
        Normalize: c => c.Linear = LinearConfig.Normalized(c.Linear),
        KeepSecrets: (proposed, current) => LinearConfig.KeepSecrets(proposed, current.Linear),
        Redact: LinearConfig.Redact, // "apiKeySet" instead of the API key
        AddServices: s => s.AddMonitor<LinearMonitor>(),
        MapRoutes: MapRoutes);

    private static void MapRoutes(IEndpointRouteBuilder app)
    {
        // Task board with Linear as its source: the last issues read, for the widget that asks (a phone request never asks Linear)
        app.ForPhone("the Task board widget (Linear)").MapGet("/api/linear", (string? widget, HttpRequest req, LinearMonitor linear, HttpResponse res) =>
        {
            res.Headers.CacheControl = "no-store";
            return linear.Board(req.Headers["X-PhoneBox-Device"].ToString(), widget) is { } board ? Results.Json(board) : Results.NotFound();
        });
        app.ForPhone("opens an issue on the computer by its key (a widget option)").MapPost("/api/linear/open", (string? widget, string? key, string? list, HttpRequest req, LinearMonitor linear) =>
            linear.Open(req.Headers["X-PhoneBox-Device"].ToString(), widget, key, list) ? Results.Ok(new { ok = true }) : Results.BadRequest(new { ok = false }));
    }
}
