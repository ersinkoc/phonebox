using Xunit;

namespace PhoneBox.Agent.Tests;

public class AdbTransportsTests
{
    private const string Net = "192.168.1.20:41000", Net2 = "adb-R58M-AbC._adb-tls-connect._tcp", Cable = "R58M12345";
    private readonly AdbTransports _transports = new();
    private int _asked;
    private Func<int, IReadOnlyDictionary<string, string>?>? _connections; // the answer to the first look, the second…
    private int _looks;

    /// <summary>adb with these devices on the cable and over TCP, answering as it does.</summary>
    private Task<string[]> Filter(string[] usb, string[] tcp, bool changed = true) =>
        _transports.Filter([.. usb, .. tcp], changed, kind =>
        {
            _asked++;
            var of = kind == "-d" ? usb : tcp;
            return Task.FromResult(of.Length == 1 ? AdbTransports.Kind.Parse(true, of[0] + "\r\n", "")
                : AdbTransports.Kind.Parse(false, "", of.Length > 1 ? "error: more than one " + (kind == "-d" ? "USB device" : "emulator")
                    : kind == "-d" ? "error: no devices found\n" : "error: no emulators found\n"));
        }, () => Task.FromResult(_connections is { } fake ? fake(_looks++)
            : usb.Concat(tcp).Distinct().ToDictionary(s => s, s => "of " + s)));

    [Fact]
    public async Task ARealWifiConnectionPassesWithOrWithoutAPhoneOnTheCable()
    {
        Assert.Equal([Net, Net2], await Filter([], [Net, Net2]));
        Assert.Equal([Cable, Net], await Filter([Cable], [Net]));
        Assert.Equal([Cable, "second", Net], await Filter([Cable, "second"], [Net]));
    }

    [Theory]
    [InlineData("x:1"), InlineData(Net), InlineData(Net2)]
    public async Task APhoneOnTheCableThatLooksLikeOneIsLeftOut(string serial)
    {
        Assert.Empty(await Filter([serial], []));
        Assert.Equal(["10.0.0.5:5555"], await Filter([serial], ["10.0.0.5:5555"]));
        Assert.Equal([Cable], await Filter([Cable, serial], []));
        Assert.Equal([Cable, "10.0.0.5:5555"], await Filter([Cable, serial], ["10.0.0.5:5555"]));
    }

    [Fact]
    public async Task WithSeveralOfBothOnlyOneKnownBeforePasses()
    {
        Assert.Equal([Cable, "second"], await Filter([Cable, "second"], [Net, Net2]));
        await Filter([Cable], [Net, Net2]);
        Assert.Equal([Cable, Net, Net2], await Filter([Cable, "x:1"], [Net, Net2]));
        _transports.Forget(); // another adb server: its numbers start from 1 again
        Assert.Equal([Cable], await Filter([Cable, "x:1"], [Net, Net2]));
        await Filter([Cable], [Net, Net2]);
        // the same names, but the connection is another one: a phone on the cable may have taken its place
        _connections = _ => new Dictionary<string, string> { [Cable] = "of " + Cable, ["x:1"] = "of x:1", [Net] = "another", [Net2] = "of " + Net2 };
        Assert.Equal([Cable, Net2], await Filter([Cable, "x:1"], [Net, Net2]));
        _connections = null;
        await Filter([Cable, "x:1"], [Net2]); // it left the list
        Assert.DoesNotContain(Net, await Filter([Cable, "x:1"], [Net, Net2]));
    }

    [Theory]
    [InlineData(" 192.168.1.20:41000"), InlineData("192.168.1.20:41000 "), InlineData("192.168.1.20:41000\t"), InlineData("x:1\r"), InlineData("é:1"), InlineData("x:\u00a01")]
    public async Task ASerialWithAnythingButPlainTextIsNeverANetworkConnection(string serial)
    {
        Assert.Empty(await Filter([serial], []));
        Assert.Empty(await Filter([], [serial]));
        Assert.Equal([Net], await Filter([serial], [Net]));
    }

    [Fact]
    public async Task ANameThatIsNotInTheListSaysNothingAboutTheOnesThatAre()
    {
        // what -d names is not listed that way: the phone on the cable may be any of the listed ones
        var left = await _transports.Filter(["x:1"], true, kind => Task.FromResult(kind == "-d" ? new AdbTransports.Kind("x:1 ", false) : new AdbTransports.Kind(null, true)),
            () => Task.FromResult<IReadOnlyDictionary<string, string>?>(new Dictionary<string, string> { ["x:1"] = "1" }));
        Assert.Empty(left);
    }

    [Fact]
    public async Task AConnectionListedTwiceIsNotUsed() => Assert.Empty(await Filter([Net], [Net]));

    [Fact]
    public async Task ADeviceThatCameOrWentWhileAdbWasAskedWaitsForTheNextLook()
    {
        static Dictionary<string, string> Seen(string? id) => id is null ? new() { [Cable] = "9" } : new() { [Net] = id, [Cable] = "9" };
        foreach (var (before, after) in new (string?, string?)[] { ("1", "2"), ("1", null), (null, "1") })
        {
            _looks = 0;
            _connections = look => Seen(look == 0 ? before : after);
            Assert.Equal([Cable], await Filter([Cable], [Net]));
        }
        _connections = _ => null; // adb did not answer
        Assert.Equal([Cable], await Filter([Cable], [Net]));
        _connections = _ => new Dictionary<string, string>(); // or listed nothing
        Assert.Equal([Cable], await Filter([Cable], [Net]));
        _connections = _ => AdbTransports.ParseConnections($"List of devices attached\r\n{Cable}    device\r\n{Net}    device\r\n\r\n"); // adb before 28 has no numbers
        Assert.Equal([Cable, Net], await Filter([Cable], [Net]));
    }

    [Theory]
    [InlineData(Net + "   device transport_id:3\n" + Net + " transport_id:7   device transport_id:4")] // another device's serial begins with it
    [InlineData(Net + " transport_id:7   device")]
    [InlineData(Net + " transport_id:7   device transport_id:4")]
    [InlineData(Net + "   device transport_id:3\n" + Net + "   device transport_id:4")]
    public void ADevicesOwnWordsAreNoNumber(string lines) =>
        Assert.Equal([Cable], AdbTransports.ParseConnections($"List of devices attached\n{lines}\n{Cable}   device transport_id:1\n").Keys);

    [Fact]
    public void TheNumbersOfTheConnectionsAreRead()
    {
        var seen = AdbTransports.ParseConnections($"List of devices attached\n{Cable}   device product:a model:b transport_id:18\n{Net}\toffline transport_id:2\r\n\n");
        Assert.Equal(new Dictionary<string, string> { [Cable] = "18", [Net] = "2" }, seen);
    }

    [Fact]
    public async Task AdbIsAskedOnlyWhenItMatters()
    {
        await Filter([Cable], []);
        Assert.Equal(0, _asked); // nothing looks like a network connection
        await Filter([], [Net]);
        await Filter([], [Net], changed: false);
        Assert.Equal(1, _asked);
        await Filter([], [Net]);
        Assert.Equal(2, _asked);
    }

    [Theory]
    [InlineData(false, "", "error: device unauthorized.")]
    [InlineData(false, "", "error: device offline")]
    [InlineData(false, "", "")]
    [InlineData(true, "unknown", "")]
    [InlineData(true, "a\nb", "")]
    [InlineData(true, "\n", "")]
    public void AnythingElseSaysNothing(bool ok, string output, string error) =>
        Assert.Equal(default, AdbTransports.Kind.Parse(ok, output, error));

    [Theory]
    [InlineData("x:1 \r\n", "x:1 "), InlineData(" x:1\n", " x:1"), InlineData("x:1", "x:1")]
    public void ASerialIsTakenAsItIs(string output, string serial) => Assert.Equal(serial, AdbTransports.Kind.Parse(true, output, "").Only);

    [Theory]
    [InlineData("error: no devices found"), InlineData("error: no devices/emulators found"), InlineData("no emulators found")]
    public void NoneIsUnderstoodInEveryWording(string error) => Assert.True(AdbTransports.Kind.Parse(false, "", error).None);
}
