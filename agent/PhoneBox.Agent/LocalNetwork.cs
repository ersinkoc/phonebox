using System.Net;
using System.Net.Sockets;

namespace PhoneBox.Agent;

/// <summary>
/// Connections to devices on the local network (printers, NAS servers, cameras, a router...): one rule for what is local, and
/// one way to connect, for every reader that sends a key or a password there.
/// </summary>
internal static class LocalNetwork
{
    /// <summary>The host leads to no local address; thrown before anything is sent. Its text never names the host.</summary>
    internal sealed class NotLocalException() : IOException("not a local address");

    /// <summary>
    /// An address on the local network: loopback, the private IPv4 ranges (10/8, 172.16/12, 192.168/16), link-local
    /// (169.254/16, fe80::/10) or an IPv6 unique local address (fc00::/7). Everything else is refused, including what is
    /// neither public nor local, such as NAT64 (64:ff9b::/96, which reaches internet addresses) or carrier-grade NAT.
    /// </summary>
    internal static bool IsLocal(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (IPAddress.IsLoopback(ip)) return true;
        var b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
            return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            return ip.IsIPv6LinkLocal || (b[0] & 0xFE) == 0xFC;
        return false;
    }

    /// <summary>
    /// The local addresses of <paramref name="host"/>: a literal is checked as it is, a name is resolved once. With none,
    /// <see cref="NotLocalException"/>.
    /// </summary>
    internal static async Task<List<IPAddress>> AddressesAsync(string host, Func<string, CancellationToken, Task<IPAddress[]>> resolve, CancellationToken ct)
    {
        var addresses = IPAddress.TryParse(host, out var literal) ? [literal] : await resolve(host, ct);
        var local = addresses.Where(IsLocal).ToList();
        return local.Count > 0 ? local : throw new NotLocalException();
    }

    /// <summary>
    /// For <see cref="SocketsHttpHandler.ConnectCallback"/>: connects only to a local address. A name is resolved here, once,
    /// and the connection goes to an address that passed, so a second answer of the name cannot lead elsewhere.
    /// </summary>
    internal static Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>> Connect(
        Func<string, CancellationToken, Task<IPAddress[]>> resolve) => async (ctx, ct) =>
        await ConnectAsync(await AddressesAsync(ctx.DnsEndPoint.Host, resolve, ct), ctx.DnsEndPoint.Port, ct);

    /// <summary>
    /// Connects to the first of <paramref name="addresses"/> that answers, in turn (an unreachable IPv6 one before the IPv4 one
    /// that works), all within the handler's ConnectTimeout: a cancel ends it. The last one's failure is thrown.
    /// </summary>
    internal static async Task<Stream> ConnectAsync(IReadOnlyList<IPAddress> addresses, int port, CancellationToken ct)
    {
        for (var i = 0; ; i++)
        {
            Socket? socket = null;
            try
            {
                // in here: a computer without IPv6 cannot even make the socket, and goes on to the next address
                socket = new Socket(addresses[i].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                await socket.ConnectAsync(new IPEndPoint(addresses[i], port), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException) when (i < addresses.Count - 1) { socket?.Dispose(); }
            catch { socket?.Dispose(); throw; }
        }
    }
}
