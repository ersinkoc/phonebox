namespace PhoneBox.Agent;

/// <summary>
/// Who may reach what, decided by the port a request came in on. It lives here rather than inline in Program.cs so tests
/// can put it in front of real endpoints on real (free) ports, and so a long-lived phone stream can ask it again later.
/// <list type="bullet">
/// <item>Local port (127.0.0.1 only): the Host check blocks DNS rebinding; from browsers only the settings page itself (same
/// origin) is accepted (no CSRF). The phone bridge's paths are refused here: nothing on this computer needs them, and any
/// local process (another user's, a sandboxed app with network access) could otherwise read every copy.</item>
/// <item>The phone's USB tunnel ends on a port of its own (UsbLink): every app on the phone can reach the tunnel, so it is
/// TLS with the certificate the app pins (handed over adb), needs the key the PhoneBox app made (read over adb), and serves
/// only the phone API.</item>
/// <item>The optional Wi-Fi port only serves the phone API, only over TLS, and only with the paired token.</item>
/// </list>
/// </summary>
/// <param name="lanPort">The Wi-Fi listener's port, or null when the agent did not open one.</param>
/// <param name="spotifyCallback">True for the browser's return from the Spotify sign-in, which a foreign site starts.</param>
/// <param name="localKey">The local port's key (see <see cref="LocalKey"/>); null only in tests that predate it.</param>
/// <param name="phoneKeys">The paired phones' own Wi-Fi keys (see <see cref="PhoneKeys"/>); null only in tests that predate them.</param>
internal sealed class RequestGate(int localPort, string[] sameOrigins, UsbLink usb, int? lanPort, ConfigStore config,
    Func<HttpContext, bool> spotifyCallback, ILogger log, string? localKey = null, PhoneKeys? phoneKeys = null, bool socket = false)
{
    /// <summary>
    /// Local paths that need no key: the hooks of the coding agents (they only put a card on the phone and wait for its
    /// answer; the answer itself needs the key), the settings page's static files and the Spotify sign-in's return.
    /// </summary>
    internal static bool OpenLocally(string method, PathString path) =>
        path.StartsWithSegments("/api/hooks")
        || (HttpMethods.IsGet(method) && (path == "/favicon.ico" || path.StartsWithSegments("/panel")));

    /// <summary>The key a local request carries: the settings page's cookie, or a Bearer header (scripts).</summary>
    internal static bool HasLocalKey(HttpRequest req, string key) =>
        LocalKey.Equal(req.Cookies[LocalKey.Cookie], key)
        || (req.Headers.Authorization.ToString() is { } auth && auth.StartsWith("Bearer ", StringComparison.Ordinal) && LocalKey.Equal(auth[7..], key));

    /// <summary>
    /// A connection through the owner-only Unix socket (the coding-agent hooks on macOS and Linux): Kestrel gives such a
    /// connection no IP addresses, which every TCP connection has. Only while the agent listens on the socket.
    /// </summary>
    private bool ThroughSocket(HttpContext ctx) =>
        socket && ctx.Connection.LocalIpAddress is null && ctx.Connection.RemoteIpAddress is null && ctx.Connection.LocalPort == 0;

    /// <summary>
    /// True when the request came from the iOS companion app, either by the explicit <c>X-PhoneBox-Platform: ios</c>
    /// header or by an Apple device identifier in <c>X-PhoneBox-Model</c> (for builds before the platform header existed).
    /// </summary>
    internal static bool IsIosApp(IHeaderDictionary headers)
    {
        if (headers.TryGetValue("X-PhoneBox-Platform", out var platform)
            && string.Equals(platform.ToString().Trim(), "ios", StringComparison.OrdinalIgnoreCase))
            return true;
        if (headers.TryGetValue("X-PhoneBox-Model", out var model))
        {
            var m = model.ToString().Trim();
            if (m.StartsWith("iOS ", StringComparison.OrdinalIgnoreCase)
                || m.StartsWith("iPhone", StringComparison.OrdinalIgnoreCase)
                || m.StartsWith("iPad", StringComparison.OrdinalIgnoreCase)
                || m.StartsWith("iPod", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    /// <summary>
    /// The phone bridge's phone-only namespace: reached only through the USB tunnel or the Wi-Fi port, with the phone's key.
    /// <c>/api/bridge/notification/test</c> is the Settings page's local test button (not on the Wi-Fi allow-list in Lan.cs).
    /// </summary>
    public static bool IsBridgePath(PathString path) =>
        path.StartsWithSegments("/api/bridge") && !path.Equals("/api/bridge/notification/test", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// True while a request on this port with this key may reach a phone path: the USB key check or the Wi-Fi check, the
    /// same ones <see cref="InvokeAsync"/> makes. A stream that stays open asks again with what its request carried, so a
    /// key that is revoked (a new Wi-Fi key, Wi-Fi turned off, a phone unplugged) ends it. Never true for the local port.
    /// </summary>
    public bool PhoneAllowed(int port, bool isHttps, string method, PathString path, string origin, string? authorization)
    {
        if (!isHttps) return false;
        if (port == usb.Port) return usb.Authorize(method, path, origin, authorization) == UsbLink.Access.Allowed;
        if (lanPort is { } wifi && port == wifi)
            return Lan.AuthorizeRequest(config.Get().Lan, method, path, origin, authorization, null, phoneKeys is null ? null : phoneKeys.Match, out _) == Lan.LanAccess.Phone;
        return false;
    }

    public async Task InvokeAsync(HttpContext ctx, Func<Task> next)
    {
        var origin = ctx.Request.Headers.Origin.ToString();
        if (ctx.Connection.LocalPort == usb.Port && ctx.Request.IsHttps)
        {
            // the phone over USB: only with its app's key, and only the paths the phone uses
            var access = usb.Authorize(ctx.Request.Method, ctx.Request.Path, origin, ctx.Request.Headers.Authorization);
            if (access != UsbLink.Access.Allowed)
            {
                ctx.Response.StatusCode = access == UsbLink.Access.Unauthorized ? StatusCodes.Status401Unauthorized : StatusCodes.Status403Forbidden;
                return;
            }
        }
        else if (lanPort is { } wifi && ctx.Connection.LocalPort == wifi && ctx.Request.IsHttps)
        {
            // The phone's key opens the panel API; the separate webhook key opens only the webhook endpoints, in a header
            // or, for senders that cannot set headers, in ?token= (URLs end up in logs, so it must not be the phone's key).
            var lan = config.Get().Lan;
            if (!Lan.PrivateInterface(ctx.Connection.LocalIpAddress))
            {
                ctx.Abort();
                return;
            }
            var access = Lan.AuthorizeRequest(lan, ctx.Request.Method, ctx.Request.Path, origin,
                ctx.Request.Headers.Authorization, ctx.Request.Query["token"], phoneKeys is null ? null : phoneKeys.Match, out var paired);
            if (access == Lan.LanAccess.Denied)
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            // the phone is the one its key belongs to, whatever device id its request names: one paired phone cannot
            // reach the pages and widgets another phone's layout has
            if (paired is not null) ctx.Request.Headers["X-PhoneBox-Device"] = paired;
            if (access is Lan.LanAccess.PairingClaim or Lan.LanAccess.Webhook)
            {
                // pairing claims and webhooks must not touch phone registry, app version or "phone connected" updates
                if (access == Lan.LanAccess.PairingClaim)
                    ctx.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>()!.MaxRequestBodySize = 1024;
                ctx.Response.Headers.CacheControl = "no-store";
                await next();
                return;
            }
        }
        else if (ThroughSocket(ctx))
        {
            // the owner-only socket: only this user's programs can connect, and only to the local API
            if (IsBridgePath(ctx.Request.Path) || origin != "")
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
        }
        else
        {
            var host = ctx.Request.Host.Host;
            if ((host != "127.0.0.1" && host != "localhost") || (origin != "" && !sameOrigins.Contains(origin))
                || IsBridgePath(ctx.Request.Path)
                || (!spotifyCallback(ctx) && BrowserGuard.IsForeign(ctx.Request.Headers["Sec-Fetch-Site"], ctx.Request.Headers["Sec-Fetch-Mode"], ctx.Request.Method, ctx.Request.Path)))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            if (localKey is { } key && !spotifyCallback(ctx) && !OpenLocally(ctx.Request.Method, ctx.Request.Path) && !HasLocalKey(ctx.Request, key))
            {
                // the settings page opened with its key (tray, menu bar, a second start): keep it as a cookie, then drop it
                // from the address so it is not left in the history or shown on screen
                if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path == "/" && LocalKey.Equal(ctx.Request.Query["key"], key))
                {
                    ctx.Response.Cookies.Append(LocalKey.Cookie, key, new CookieOptions
                    {
                        HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true,
                        Expires = DateTimeOffset.UtcNow.AddYears(1),
                    });
                    ctx.Response.Headers.CacheControl = "no-store";
                    ctx.Response.Redirect("/");
                    return;
                }
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                ctx.Response.Headers.CacheControl = "no-store";
                if (HttpMethods.IsGet(ctx.Request.Method) && ctx.Request.Path == "/")
                {
                    ctx.Response.ContentType = "text/html; charset=utf-8";
                    await ctx.Response.WriteAsync("<!doctype html><meta charset=utf-8><title>PhoneDeck</title>"
                        + "<p style='font:16px system-ui;margin:2em'>Abre los ajustes de PhoneDeck desde su icono en la barra de men&uacute;s "
                        + "(o vuelve a abrir la aplicaci&oacute;n). Esta direcci&oacute;n necesita la llave local.</p>");
                }
                return;
            }
        }
        // any request from the app shows the phone is there, not only a state poll: an app on the live stream polls
        // nothing, and a stream that is not yet (or no longer) open must not hide the phone from a permission prompt (#497)
        if (ctx.Request.Headers.ContainsKey("X-PhoneBox-App"))
            Interlocked.Exchange(ref ApprovalStore.PhoneLastSeen, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if (ctx.Request.Headers.TryGetValue("X-PhoneBox-Device", out var device))
        {
            var problem = PhoneRegistry.Touch(device.ToString(), ctx.Request.Headers["X-PhoneBox-Model"].ToString(),
                ctx.Connection.LocalPort == usb.Port ? "USB" : ctx.Connection.LocalPort == localPort ? "local" : "Wi-Fi", ctx.Request.Headers["X-PhoneBox-WebView"].ToString(),
                ctx.Request.Headers["X-PhoneBox-WebView-Engine"].ToString());
            if (problem is not null) log.LogWarning("WebView: {Problem}", problem);
        }
        // Only Android app versions are compared against the APK release in UpdateService.Status(): the iOS app has its
        // own version (e.g. 0.1.0), and storing it here would show false update prompts and reinstall the Android APK (#604).
        if (!IsIosApp(ctx.Request.Headers) && ctx.Request.Headers.TryGetValue("X-PhoneBox-App", out var appVersion) && appVersion.ToString().Length is > 0 and < 32)
            UpdateService.AppVersion = appVersion.ToString();
        ctx.Response.Headers.CacheControl = "no-store";
        // only the panel may be framed, and only by the settings page itself (the live preview)
        ctx.Response.Headers["X-Frame-Options"] = ctx.Request.Path.StartsWithSegments("/panel") ? "SAMEORIGIN" : "DENY";
        await next();
    }
}
