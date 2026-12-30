using Microsoft.AspNetCore.Routing.Patterns;

namespace PhoneBox.Agent;

/// <summary>On a route: it answers on the phone's ports, and why it has to.</summary>
public sealed record PhoneRoute(string Why);

/// <summary>
/// Which routes answer on the phone's ports (the USB tunnel and Wi-Fi). <see cref="Lan.AllowedOverLan"/> and the lists
/// beside it decide that by path, partly by prefix, so a route added under an allowed prefix is open to the phone by itself.
/// Each such route therefore says so where it is defined, <c>app.ForPhone("why").MapGet(...)</c>, and <see cref="Problems"/>
/// compares the marks with the lists: CI runs the agent with <see cref="CheckArgument"/>, which fails when they differ.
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
    /// Whether any key opens this path on a phone port: the phone's, a paired browser's, the webhook key, another
    /// machine's hook key, or a one-time pairing code.
    /// </summary>
    internal static bool Reachable(string method, PathString path) =>
        UsbLink.Allowed(method, path) || Lan.IsRemoteHook(path) || Lan.IsPairingClaim(method, path)
        || path == BrowserPanel.ClaimPath || BrowserPanel.AllowedForBrowser(path, method);

    /// <summary>The <c>/api</c> routes whose mark and reach differ, one line each; empty when all agree.</summary>
    internal static IReadOnlyList<string> Problems(IEnumerable<Endpoint> endpoints)
    {
        var problems = new List<string>();
        foreach (var (route, methods, path) in Api(endpoints))
        {
            var reachable = methods.Any(m => Reachable(m, path));
            var marked = route.Metadata.GetMetadata<PhoneRoute>() is not null;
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
        foreach (var (route, methods, path) in Api(all).OrderBy(r => r.Route.RoutePattern.RawText, StringComparer.Ordinal))
        {
            if (route.Metadata.GetMetadata<PhoneRoute>() is not { } mark) continue;
            marked++;
            var browser = methods.Any(m => BrowserPanel.AllowedForBrowser(path, m)) ? " [browser too]" : "";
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
            // a route without methods (a WebSocket) answers any of them
            var methods = route.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods is { Count: > 0 } m ? m : [HttpMethods.Get];
            yield return (route, methods, path);
        }
    }

    /// <summary>A path the route answers. "1" fits a parameter with or without a constraint such as int.</summary>
    internal static string Sample(RoutePattern pattern) =>
        "/" + string.Join('/', pattern.PathSegments.Select(s =>
            string.Concat(s.Parts.Select(p => p switch
            {
                RoutePatternLiteralPart l => l.Content,
                RoutePatternSeparatorPart d => d.Content,
                _ => "1",
            }))));
}
