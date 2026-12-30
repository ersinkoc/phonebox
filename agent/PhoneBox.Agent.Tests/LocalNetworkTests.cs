using System.Net;
using System.Net.Sockets;
using PhoneBox.Agent;
using Xunit;

/// <summary>The one connection to local devices that the readers share. What counts as local: KlipperTests.</summary>
public sealed class LocalNetworkTests
{
    private static TcpListener Listen()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return listener;
    }

    private static int PortOf(TcpListener listener) => ((IPEndPoint)listener.LocalEndpoint).Port;

    [Fact]
    public async Task TheNextAddressIsTriedWhenOneDoesNotAnswer()
    {
        using var listener = Listen();
        // the listener is on IPv4 only: IPv6 refuses, or is missing on this computer
        await using var stream = await LocalNetwork.ConnectAsync([IPAddress.IPv6Loopback, IPAddress.Loopback], PortOf(listener), default);
        using var accepted = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Assert.True(accepted.Connected);
    }

    [Fact]
    public async Task TheLastFailureIsThrown()
    {
        int port;
        using (var listener = Listen()) port = PortOf(listener);
        await Assert.ThrowsAnyAsync<SocketException>(() => LocalNetwork.ConnectAsync([IPAddress.Loopback, IPAddress.Loopback], port, default));
    }

    [Fact]
    public async Task ANameThatLeadsOutOfTheLocalNetworkIsNeverConnectedTo()
    {
        using var listener = Listen();
        var asked = 0;
        using var http = new HttpClient(new SocketsHttpHandler
        {
            UseProxy = false,
            ConnectCallback = LocalNetwork.Connect((_, _) => { asked++; return Task.FromResult<IPAddress[]>([IPAddress.Parse("203.0.113.7")]); }),
        });
        var failure = await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync($"http://device.test:{PortOf(listener)}/"));
        Assert.IsType<LocalNetwork.NotLocalException>(failure.InnerException);
        Assert.Equal(1, asked);
        Assert.False(listener.Pending());
    }
}
