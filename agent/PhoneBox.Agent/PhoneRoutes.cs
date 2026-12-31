using Microsoft.AspNetCore.Routing.Patterns;

namespace PhoneBox.Agent;

/// <summary>On a route: it answers on the phone's ports, and why it has to.</summary>
public sealed record PhoneRoute(string Why);

/// <summary>
/// Which routes answer on the phone's ports (the USB tunnel and Wi-Fi). <see cref="Lan.AllowedOverLan"/> and the lists
/// beside it decide that by path, partly by prefix, so a route added under an allowed prefix is open to the phone by itself.
/// Each such route therefore says so where it is defined, <c>app.ForPhone("why").MapGet(...)</c>, and <see cref="Problems"/>
/// compares the marks with the lists: CI runs the agent with <see cref="CheckArgument"/>, which fails when they differ. On the
/// phone's ports an unmarked route is refused as well (<see cref="RefuseUnmarked"/>).
/// </summary>
public static class PhoneRoutes
{
    public const string CheckArgument = "--check-phone-routes";

    /// <summary>The routes mapped on the result answer on the phone's ports, for the reason given.</summary>
    public static IEndpointRouteBuilder ForPhone(this IEndpointRouteBuilder app, string why)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(why);
        return app.MapGroup("").WithMetadata(new PhoneRoute(why));
    }

    /// <summary>
    /// After <see cref="RequestGate"/>: on any port but the local one, an <c>/api</c> route without the mark answers 403, even
    /// where a list allows its path. Anything else goes on as the gate left it, also a path without a route (404) or a
    /// method no route has (405).
    /// </summary>
    internal static Func<HttpContext, RequestDelegate, Task> RefuseUnmarked(int localPort, ILogger log) => (ctx, next) =>
    {
        if (ctx.Connection.LocalPort == localPort || !ctx.Request.Path.StartsWithSegments("/api")
            || ctx.GetEndpoint() is not RouteEndpoint route || route.Metadata.GetMetadata<PhoneRoute>() is not null) return next(ctx);
        log.LogWarning("refused on a phone port: {Route} is not marked with ForPhone", route.RoutePattern.RawText);
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };

    /// <summary>
    /// Whether any key opens this path on a phone port: the phone's, a paired browser's, the webhook key, another
    /// machine's hook key, or a one-time pairing code.
    /// </summary>
    internal static bool Reachable(string method, PathString path) =>
        UsbLink.Allowed(method, path) || Lan.IsPairingClaim(method, path)
        || (HttpMethods.IsPost(method) && (Lan.IsRemoteHook(path) || path == BrowserPanel.ClaimPath)) || BrowserPanel.AllowedForBrowser(path, method);

    /// <summary>The <c>/api</c> routes whose mark and reach differ, one line each; empty when all agree.</summary>
    internal static IReadOnlyList<string> Problems(IEnumerable<Endpoint> endpoints)
    {
        var problems = new List<string>();
        var all = Api(endpoints).ToList();
        var words = Words(all.Select(r => r.Path));
        foreach (var (route, methods, _) in all)
        {
            var marked = route.Metadata.GetMetadata<PhoneRoute>() is not null;
            var reachable = Samples(route.RoutePattern, words).Any(p => methods.Any(m => Reachable(m, p)));
            var name = $"{string.Join(',', methods)} {route.RoutePattern.RawText}";
            if (reachable && !marked)
                problems.Add($"{name}: the phone can reach it (Lan.AllowedOverLan or a list beside it), but it is not marked. "
                    + "Add .ForPhone(\"why\") before its Map call, or move it to a path that is not allowed.");
            else if (marked && !reachable)
                problems.Add($"{name}: marked with ForPhone, but no list lets the phone reach it.");
        }
        return problems;
    }

    /// <summary>Runs the check for the command line: prints the marked routes or the problems, and returns the exit code.</summary>
    internal static int Check(IEnumerable<Endpoint> endpoints, TextWriter output)
    {
        var all = endpoints.ToList();
        var problems = Problems(all);
        foreach (var p in problems) output.WriteLine(p);
        if (problems.Count > 0) return 1;
        var marked = 0;
        var words = Words(Api(all).Select(r => r.Path));
        foreach (var (route, methods, _) in Api(all).OrderBy(r => r.Route.RoutePattern.RawText, StringComparer.Ordinal))
        {
            if (route.Metadata.GetMetadata<PhoneRoute>() is not { } mark) continue;
            marked++;
            var browser = Samples(route.RoutePattern, words).Any(p => methods.Any(m => BrowserPanel.AllowedForBrowser(p, m))) ? " [browser too]" : "";
            output.WriteLine($"{string.Join(',', methods)} {route.RoutePattern.RawText}{browser}: {mark.Why}");
        }
        output.WriteLine($"phone routes: {marked} marked, all as the lists have them");
        return 0;
    }

    private static IEnumerable<(RouteEndpoint Route, IReadOnlyList<string> Methods, PathString Path)> Api(IEnumerable<Endpoint> endpoints)
    {
        foreach (var route in endpoints.OfType<RouteEndpoint>())
        {
            var path = new PathString(Sample(route.RoutePattern));
            if (!path.StartsWithSegments("/api")) continue;
            // a route without methods (a WebSocket) answers any of them; the lists tell GET and POST apart
            var methods = route.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { Count: > 0 } m ? m : [HttpMethods.Get, HttpMethods.Post];
            yield return (route, methods, path);
        }
    }

    /// <summary>What stands at each place of the paths: a parameter there also takes these, "/api/{section}/debug" is "/api/media/debug".</summary>
    private static ILookup<int, string> Words(IEnumerable<PathString> paths) =>
        paths.SelectMany(p => p.Value!.Split('/').Select((word, at) => (word, at))).Distinct().ToLookup(w => w.at, w => w.word);

    /// <summary>
    /// The paths the route answers with each parameter as "1" and as every word another route has at its place. A parameter
    /// with a constraint (int, guid) is only "1": it does not take the words.
    /// </summary>
    private static IEnumerable<string> Samples(RoutePattern pattern, ILookup<int, string> words)
    {
        IEnumerable<string> paths = [""];
        for (var i = 0; i < pattern.PathSegments.Count; i++)
        {
            var parts = pattern.PathSegments[i].Parts;
            string[] here = parts is [RoutePatternParameterPart { ParameterPolicies.Count: 0 }] ? [.. words[i + 1].Append("1").Distinct()] : [Text(pattern.PathSegments[i])];
            paths = paths.SelectMany(p => here.Select(h => p + "/" + h));
        }
        return paths;
    }

    /// <summary>A path the route answers. "1" fits a parameter with or without a constraint such as int.</summary>
    internal static string Sample(RoutePattern pattern) =>
        "/" + string.Join('/', pattern.PathSegments.Select(Text));

    private static string Text(RoutePatternPathSegment segment) => string.Concat(segment.Parts.Select(p => p switch
    {
        RoutePatternLiteralPart l => l.Content,
        RoutePatternSeparatorPart d => d.Content,
        _ => "1",
    }));

    /// <summary>
    /// The arguments of a check: settings of its own in a new folder and a free port, whatever else was given. So it neither
    /// meets the running agent (which would answer for it) nor changes the user's settings.
    /// </summary>
    internal static string[] CheckArguments()
    {
        var config = Path.Combine(Directory.CreateTempSubdirectory("phonebox-routes-").FullName, "config.json");
        File.WriteAllText(config, "{}");
        return [CheckArgument, "--config", config, "--port", UsbLink.FreeLoopbackPort().ToString(System.Globalization.CultureInfo.InvariantCulture)];
    }
}
