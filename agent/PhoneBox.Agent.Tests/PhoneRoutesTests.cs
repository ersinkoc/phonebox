using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using PhoneBox.Agent;
using Xunit;

/// <summary>The check that a route the phone can reach is marked where it is defined, on made-up routes. CI runs it on the real ones.</summary>
public sealed class PhoneRoutesTests
{
    private static IEnumerable<Endpoint> Routes(Action<IEndpointRouteBuilder> map)
    {
        var app = WebApplication.CreateSlimBuilder().Build();
        map(app);
        return ((IEndpointRouteBuilder)app).DataSources.SelectMany(d => d.Endpoints).ToList();
    }

    [Fact]
    public void ARouteUnderAnAllowedPrefixHasToBeMarked()
    {
        var problem = Assert.Single(PhoneRoutes.Problems(Routes(app => app.MapPut("/api/widget/{pageId}/{widgetId}/option", () => ""))));
        Assert.Contains("/api/widget/{pageId}/{widgetId}/option", problem);
        Assert.Contains("ForPhone", problem);
        Assert.Empty(PhoneRoutes.Problems(Routes(app => app.ForPhone("a test").MapPut("/api/widget/{pageId}/{widgetId}/option", () => ""))));
    }

    [Fact]
    public void AParameterWhereAnAllowedPrefixFitsCounts()
    {
        var problem = Assert.Single(PhoneRoutes.Problems(Routes(app =>
        {
            app.ForPhone("a test").MapGet("/api/media", () => "");
            app.MapGet("/api/{section}/debug", () => "");
            app.MapGet("/api/settings/{section}", () => ""); // no phone path starts like this
        })));
        Assert.Contains("/api/{section}/debug", problem);

        // the mark it asks for settles it, and a number cannot be "media"
        Assert.Empty(PhoneRoutes.Problems(Routes(app =>
        {
            app.ForPhone("a test").MapGet("/api/media", () => "");
            app.ForPhone("a test").MapGet("/api/{section}/debug", () => "");
            app.MapGet("/api/{id:int}/debug", () => "");
        })));
    }

    [Fact]
    public void ACheckHasSettingsAndAPortOfItsOwn()
    {
        var args = PhoneRoutes.CheckArguments();
        var config = args[Array.IndexOf(args, "--config") + 1];
        try
        {
            Assert.Contains(PhoneRoutes.CheckArgument, args);
            Assert.StartsWith(Path.GetFullPath(Path.GetTempPath()), config);
            Assert.True(int.Parse(args[Array.IndexOf(args, "--port") + 1]) > 0);
        }
        finally { Directory.Delete(Path.GetDirectoryName(config)!, recursive: true); }
    }

    [Fact]
    public void AMarkedRouteThatNoListAllowsIsAProblem() =>
        Assert.Contains("no list", Assert.Single(PhoneRoutes.Problems(Routes(app => app.ForPhone("a test").MapGet("/api/settings", () => "")))));

    [Fact]
    public void ALocalRouteAndAPageNeedNoMark() =>
        Assert.Empty(PhoneRoutes.Problems(Routes(app => { app.MapGet("/api/settings", () => ""); app.MapGet("/panel/{*file}", () => ""); app.MapGet("/", () => ""); })));

    [Theory] // reached over USB only, with another key than the phone's, or as a WebSocket
    [InlineData("GET", "/api/pair", true)]
    [InlineData("POST", "/api/pair", false)]
    [InlineData("GET", "/api/proxy", true)]
    [InlineData("POST", "/api/pair/claim", true)]
    [InlineData("POST", "/api/pair/browser", true)]
    [InlineData("POST", "/api/pair/start", false)]
    [InlineData("POST", "/api/hooks/claude/permission", true)]
    [InlineData("GET", "/api/pair/browser", false)]
    [InlineData("GET", "/api/hooks/claude/permission", false)]
    [InlineData("GET", "/api/hooks/copilot/permission/history", false)]
    [InlineData("GET", "/api/media-apps", false)]
    [InlineData(null, "/api/trackpad", true)]
    [InlineData(null, "/api/pair/browser", true)] // any method, so POST as well
    [InlineData(null, "/api/hooks/claude/stop", true)]
    [InlineData(null, "/api/settings", false)]
    public void EveryKeyOnAPhonePortCounts(string? method, string path, bool reachable) =>
        Assert.Equal(reachable ? 1 : 0, PhoneRoutes.Problems(Routes(app =>
            _ = method is null ? app.Map(path, () => "") : app.MapMethods(path, [method], () => ""))).Count);

    [Theory]
    [InlineData("/api/clipboard/{id:int}", "/api/clipboard/1")]
    [InlineData("/api/pets/{name}/{file}", "/api/pets/1/1")]
    [InlineData("/panel/{*file}", "/panel/1")]
    [InlineData("/", "/")]
    public void ASamplePathFitsTheRoute(string pattern, string path) =>
        Assert.Equal(path, PhoneRoutes.Sample(RoutePatternFactory.Parse(pattern)));

    [Fact]
    public void TheMarkKeepsTheRouteAsItWasWritten()
    {
        var route = Assert.IsType<RouteEndpoint>(Assert.Single(Routes(app => app.ForPhone("a test").MapGet("/api/state", () => ""))));
        Assert.Equal("GET /api/state", RequestTimings.RouteOf(route, "GET"));
        Assert.Equal("a test", route.Metadata.GetMetadata<PhoneRoute>()?.Why);
    }

    [Theory]
    [InlineData(8765, "/api/widget/a/b/option", false, true)] // this computer's own port
    [InlineData(8766, "/api/widget/a/b/option", false, false)] // a phone's port: allowed by its prefix, but not marked
    [InlineData(8766, "/api/widget/a/b/option", true, true)]
    [InlineData(8766, "/panel/main.js", false, true)] // the browser panel's files are the gate's business
    [InlineData(8766, "/api/none", null, true)] // no route: the answer stays 404
    public async Task AnUnmarkedRouteIsRefusedOnAPhonePort(int port, string path, bool? marked, bool goesOn)
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.LocalPort = port;
        ctx.Request.Path = path;
        if (marked is { } m) ctx.SetEndpoint(Assert.Single(Routes(app => (m ? app.ForPhone("a test") : app).MapGet(path, () => ""))));
        var log = new ListLogger<PhoneRoutesTests>();
        var went = false;
        await PhoneRoutes.RefuseUnmarked(8765, log)(ctx, _ => { went = true; return Task.CompletedTask; });
        Assert.Equal(goesOn, went);
        Assert.Equal(goesOn ? 200 : 403, ctx.Response.StatusCode);
        Assert.Equal(goesOn ? 0 : 1, log.Lines.Count);
    }

    [Fact]
    public void TheCommandListsTheRoutesOrFails()
    {
        var ok = new StringWriter();
        Assert.Equal(0, PhoneRoutes.Check(Routes(app => { app.ForPhone("the state").MapGet("/api/state", () => ""); app.ForPhone("keys").MapPost("/api/numpad/{key}", () => ""); app.ForPhone("any").MapGet("/api/{section}/debug", () => ""); }), ok));
        Assert.Contains("GET /api/{section}/debug [browser too]: any", ok.ToString()); // as /api/state/debug
        Assert.Contains("GET /api/state [browser too]: the state", ok.ToString());
        Assert.Contains("POST /api/numpad/{key}: keys", ok.ToString());
        Assert.Equal(1, PhoneRoutes.Check(Routes(app => app.MapGet("/api/state", () => "")), new StringWriter()));
    }
}
