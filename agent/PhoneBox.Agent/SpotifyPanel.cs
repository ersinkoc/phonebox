using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

// Only Spotify actions are forwarded. The loopback service also hosts unrelated tools.
internal static class SpotifyPanel
{
    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        UseProxy = false, AllowAutoRedirect = false, UseCookies = false
    }) { Timeout = TimeSpan.FromSeconds(32), MaxResponseContentBufferSize = 8 * 1024 * 1024 };

    internal static bool Allowed(string method, string op)
    {
        if (method == "GET" && op is "items" or "liked" or "cover" or "player" or "queue") return true;
        if (method == "POST" && op is "player/control" or "player/transfer" or "play-track" or "play-uris") return true;
        var parts = op.Split('/');
        return parts.Length == 2 && (method == "GET" && parts[0] == "tracks" ||
            method == "POST" && parts[0] is "open" or "play") &&
            Regex.IsMatch(parts[1], @"\Apbox-collection-(album|playlist)-[A-Za-z0-9]{22}\z");
    }

    public static async Task<IResult> Handle(string operation, HttpRequest req, HttpResponse res,
        ConfigStore config, SpotifyControl spotify, CancellationToken ct)
    {
        if (!Allowed(req.Method, operation) || !config.Get().Widgets(enabledPagesOnly: true)
            .Any(w => w.Type == "hadash" && w.Str("browserWidget") == "spotify-library")) return Results.NotFound();
        var post = HttpMethods.IsPost(req.Method);
        if (post && req.ContentLength is not (>= 0 and <= 8192)) return Results.BadRequest();
        var keyFile = Path.Combine(AppPaths.LocalDir, "spotify-panel.key");
        if (!File.Exists(keyFile)) return Results.StatusCode(503);
        var key = (await File.ReadAllTextAsync(keyFile, ct)).Trim();
        if (!Regex.IsMatch(key, @"\A[a-f0-9]{48}\z")) return Results.StatusCode(503);
        const string origin = "http://127.0.0.1:18767";
        var query = post ? "" : QueryString.Create(req.Query.Where(x => x.Key is "limit" or "offset" or "refresh" or "u")).Value;
        using var message = new HttpRequestMessage(post ? HttpMethod.Post : HttpMethod.Get, $"{origin}/{key}/{operation}{query}");
        try
        {
            if (post)
            {
                message.Headers.Add("Origin", origin);
                message.Headers.Add("X-PhoneBox", "library");
                var data = req.ContentLength == 0 ? new JsonObject() : await JsonNode.ParseAsync(req.Body, cancellationToken: ct);
                if (data is not JsonObject body) return Results.BadRequest();
                if (operation.StartsWith("play-", StringComparison.Ordinal) || operation.StartsWith("play/", StringComparison.Ordinal))
                {
                    if (body["deviceId"] == null && await spotify.PanelDevice(ct) is { } device)
                        body["deviceId"] = device;
                }
                message.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            }
            using var reply = await Client.SendAsync(message, ct);
            var mime = reply.Content.Headers.ContentType?.MediaType;
            if (operation == "cover" && mime is not ("image/jpeg" or "image/png" or "image/webp" or "image/gif"))
                return Results.NotFound();
            res.Headers.CacheControl = operation == "cover" ? "private, max-age=86400" : "no-store";
            res.Headers["X-Content-Type-Options"] = "nosniff";
            res.StatusCode = (int)reply.StatusCode;
            return Results.Bytes(await reply.Content.ReadAsByteArrayAsync(ct), operation == "cover" ? mime : "application/json");
        }
        catch (JsonException) { return Results.BadRequest(); }
        catch (Exception e) when (e is IOException or HttpRequestException or OperationCanceledException)
        {
            return Results.Json(new { error = "Spotify dashboard unavailable. Check the PC connection." }, statusCode: 503);
        }
    }
}
