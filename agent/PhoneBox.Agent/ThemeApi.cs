using Microsoft.AspNetCore.Http.Features;

namespace PhoneBox.Agent;

/// <summary>
/// Routes for custom theme packages. <c>/api/themes/*</c> manages packages on the local settings port only.
/// <c>/api/theme/{id}/css</c> and <c>/api/theme/{id}/asset/{*path}</c> are read-only routes allowed over LAN and
/// the Android WebView proxy so Android and Browser Panel clients render custom themes identically.
/// </summary>
public static class ThemeApi
{
    public static void Map(IEndpointRouteBuilder app, int localPort)
    {
        var routes = app.MapGroup("/api/themes").AddEndpointFilter(async (c, next) =>
            c.HttpContext.Connection.LocalPort == localPort ? await next(c) : Results.NotFound());
        routes.MapGet("", (ThemeStore store, ConfigStore config) => List(store, config));
        routes.MapPost("/install", (HttpRequest req, ThemeStore store, ConfigStore config, CancellationToken ct) => Install(req, store, config, ct));
        routes.MapPost("/rescan", (ThemeStore store, ConfigStore config) => Rescan(store, config));
        routes.MapDelete("/{id}", (string id, ThemeStore store, ConfigStore config) => Remove(id, store, config));

        app.ForPhone("a custom theme stylesheet").MapGet("/api/theme/{id}/css",
            (string id, string? v, string? side, ThemeStore store, HttpResponse res) => ServeCss(id, v, side, store, res));
        app.ForPhone("a custom theme asset").MapGet("/api/theme/{id}/asset/{*path}",
            (string id, string path, string? v, ThemeStore store, HttpResponse res) => ServeAsset(id, path, v, store, res));
    }

    public static IResult List(ThemeStore store, ConfigStore config) =>
        Results.Json(ListBody(store, config));

    private static object ListBody(ThemeStore store, ConfigStore config, string? before = null, string? version = null) => new
    {
        themes = store.Entries.Select(e => new
        {
            id = e.Id,
            valid = e.Problem is null && e.Theme is not null,
            problem = e.Problem is { } p ? new { code = p.Code, detail = p.Detail } : null,
            theme = e.Theme is { } t ? Summary(t) : null,
        }),
        limits = new
        {
            maxThemes = ThemeStore.MaxThemes,
            maxZipBytes = ThemePackage.MaxZipBytes,
            maxTotalBytes = ThemePackage.MaxTotalBytes,
        },
        before,
        version = version ?? config.VersionText,
    };

    public static object Summary(LoadedTheme t)
    {
        var m = t.Manifest;
        return new
        {
            m.Id,
            value = ThemeIds.CustomThemeId(m.Id),
            m.Name,
            m.Description,
            m.Version,
            m.Author,
            m.License,
            m.Homepage,
            m.MinPhoneBox,
            m.Api,
            m.Accent,
            m.LightSide,
            m.LightBase,
            m.PagerFadeMs,
            rev = t.Rev,
            preview = ThemePackage.PreviewDataUri(t),
            sounds = m.Sounds,
            fonts = m.Fonts.Select(f => f.Family),
            locales = m.Locales,
            strings = t.Strings,
            warnings = t.Warnings,
            files = t.Files.Count,
            bytes = t.Files.Values.Sum(b => (long)b.Length),
        };
    }

    public static async Task<IResult> Install(HttpRequest req, ThemeStore store, ConfigStore config, CancellationToken ct)
    {
        if (req.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = ThemePackage.MaxZipBytes + 256 * 1024;
        if (req.ContentLength > ThemePackage.MaxZipBytes + 256 * 1024)
            return Problem(new ThemeProblem("package.zipTooLarge"), 413);

        try
        {
            SortedDictionary<string, byte[]> files;
            if (req.HasFormContentType)
            {
                var form = await req.ReadFormAsync(new FormOptions
                {
                    MultipartBodyLengthLimit = ThemePackage.MaxZipBytes,
                    ValueCountLimit = ThemePackage.MaxZipEntries,
                    KeyLengthLimit = 256,
                }, ct);
                if (form.Files.Count == 0) return Problem(new ThemeProblem("package.empty"));
                if (form.Files.Count > ThemePackage.MaxZipEntries) return Problem(new ThemeProblem("package.tooManyFiles"));
                var streams = form.Files.Select(f => (f.FileName, f.OpenReadStream())).ToList();
                try { files = ThemePackage.FromUploads(streams); }
                finally { foreach (var (_, s) in streams) s.Dispose(); }
            }
            else if (req.ContentType is { } type && (type.StartsWith("application/zip", StringComparison.OrdinalIgnoreCase)
                || type.StartsWith("application/x-zip", StringComparison.OrdinalIgnoreCase)
                || type.StartsWith("application/octet-stream", StringComparison.OrdinalIgnoreCase)))
            {
                var zip = await ReadCapped(req.Body, ThemePackage.MaxZipBytes, ct);
                if (zip is null) return Problem(new ThemeProblem("package.zipTooLarge"), 413);
                files = ThemePackage.FromZip(zip);
            }
            else return Problem(new ThemeProblem("package.badUpload"), 415);

            var installed = store.Install(files);
            var (before, after) = config.TouchWithVersions();
            return Results.Json(new
            {
                installed = Summary(installed),
                themes = ListBody(store, config, before, after),
                before,
                version = after,
            });
        }
        catch (ThemeException ex) { return Problem(ex.Problem); }
        catch (BadHttpRequestException) { return Problem(new ThemeProblem("package.zipTooLarge"), 413); }
        catch (InvalidDataException) { return Problem(new ThemeProblem("package.badUpload")); }
    }

    public static IResult Rescan(ThemeStore store, ConfigStore config)
    {
        store.Rescan();
        var (before, after) = config.TouchWithVersions();
        return Results.Json(ListBody(store, config, before, after));
    }

    public static IResult Remove(string id, ThemeStore store, ConfigStore config)
    {
        try
        {
            store.Remove(id);
            var (before, after) = config.TouchWithVersions();
            return Results.Json(ListBody(store, config, before, after));
        }
        catch (ThemeException ex) { return Problem(ex.Problem, ex.Problem.Code == "theme.notFound" ? 404 : 400); }
    }

    public static IResult ServeCss(string id, string? v, string? side, ThemeStore store, HttpResponse res)
    {
        if (store.Find(id) is not { } theme) return Results.NotFound();
        var css = side == "light" && theme.LightCssCompiled is not null ? theme.LightCssCompiled : theme.DarkCss;
        res.Headers.CacheControl = v == theme.Rev ? "private, max-age=31536000, immutable" : "no-store";
        res.Headers.XContentTypeOptions = "nosniff";
        return Results.Text(css, "text/css; charset=utf-8");
    }

    public static IResult ServeAsset(string id, string path, string? v, ThemeStore store, HttpResponse res)
    {
        if (store.Find(id) is not { } theme) return Results.NotFound();
        var clean = path.Replace('\\', '/').TrimStart('/');
        if (!ThemePackage.ValidPath(clean)) return Results.NotFound();
        var mime = ThemePackage.MediaType(clean);
        if (mime is null || !theme.Files.TryGetValue(clean, out var bytes)) return Results.NotFound();
        res.Headers.CacheControl = v == theme.Rev ? "private, max-age=31536000, immutable" : "no-store";
        res.Headers.XContentTypeOptions = "nosniff";
        if (ThemePackage.IsImagePath(clean))
            res.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
        return Results.File(bytes, mime);
    }

    private static async Task<byte[]?> ReadCapped(Stream body, int max, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[64 * 1024];
        int n;
        while ((n = await body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + n > max) return null;
            buffer.Write(chunk, 0, n);
        }
        return buffer.ToArray();
    }

    private static IResult Problem(ThemeProblem problem, int status = 400) =>
        Results.Json(new { error = new { code = problem.Code, detail = problem.Detail } }, statusCode: status);
}
