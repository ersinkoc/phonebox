using System.Net;

namespace PhoneBox.Agent;

/// <summary>Runtime HTTP for this USB-only build. Connections are limited to numeric loopback,
/// and the agent cannot send account authentication headers, cookies, or URL user info.</summary>
internal sealed class LocalOnlyHttpClient : HttpClient
{
    public LocalOnlyHttpClient() : this(new SocketsHttpHandler()) { }

    public LocalOnlyHttpClient(HttpMessageHandler handler, bool disposeHandler = true)
        : base(new Gate(new HttpMessageInvoker(Configure(handler), disposeHandler))) { }

    static HttpMessageHandler Configure(HttpMessageHandler handler)
    {
        if (handler is SocketsHttpHandler sockets)
        {
            sockets.AllowAutoRedirect = false;
            sockets.UseProxy = false;
            sockets.UseCookies = false;
            sockets.Credentials = null;
            sockets.Proxy = null;
        }
        if (handler is HttpClientHandler http)
        {
            http.AllowAutoRedirect = false;
            http.UseProxy = false;
            http.UseCookies = false;
            http.UseDefaultCredentials = false;
            http.Credentials = null;
            http.Proxy = null;
        }
        return handler;
    }

    private sealed class Gate(HttpMessageInvoker inner) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri;
            if (uri is null || uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 ||
                !IPAddress.TryParse(uri.IdnHost, out var address) || !IPAddress.IsLoopback(address) ||
                request.Headers.Any(h => IsCredentialHeader(h.Key)))
                throw new HttpRequestException("Network integrations and credential forwarding are disabled in this PhoneBox build.");
            return inner.SendAsync(request, cancellationToken);
        }

        static bool IsCredentialHeader(string name) =>
            name.Contains("auth", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("token", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("api-key", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Cookie", StringComparison.OrdinalIgnoreCase);

        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
