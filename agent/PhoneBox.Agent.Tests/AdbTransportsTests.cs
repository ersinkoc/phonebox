using Xunit;

namespace PhoneBox.Agent.Tests;

public class AdbTransportsTests
{
    private const string Net = "192.168.1.20:41000", Net2 = "adb-R58M-AbC._adb-tls-connect._tcp", Cable = "R58M12345";
    private readonly AdbTransports _transports = new();
    private int _asked;

    /// <summary>adb with these devices on the cable and over TCP, answering as it does.</summary>
    private Task<string[]> Filter(string[] usb, string[] tcp, bool changed = true) =>
        _transports.Filter([.. usb, .. tcp], changed, kind =>
        {
            _asked++;
            var of = kind == "-d" ? usb : tcp;
            return Task.FromResult(of.Length == 1 ? AdbTransports.Kind.Parse(true, of[0] + "\r\n", "")
                : AdbTransports.Kind.Parse(false, "", of.Length > 1 ? "error: more than one " + (kind == "-d" ? "USB device" : "emulator")
                    : kind == "-d" ? "error: no devices found\n" : "error: no emulators found\n"));
        });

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
        await Filter([Cable, "x:1"], [Net2]); // it left the list
        Assert.DoesNotContain(Net, await Filter([Cable, "x:1"], [Net, Net2]));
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
    public void AnythingElseSaysNothing(bool ok, string output, string error) =>
        Assert.Equal(default, AdbTransports.Kind.Parse(ok, output, error));

    [Theory]
    [InlineData("error: no devices found"), InlineData("error: no devices/emulators found"), InlineData("no emulators found")]
    public void NoneIsUnderstoodInEveryWording(string error) => Assert.True(AdbTransports.Kind.Parse(false, "", error).None);
}
