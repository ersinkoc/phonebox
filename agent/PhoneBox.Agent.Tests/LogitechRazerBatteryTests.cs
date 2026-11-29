using PhoneBox.Agent;
using Xunit;

// Logitech receivers over HID++ 2.0 and the 2020 BlackShark V2 Pro's feature-report protocol.
public sealed class LogitechRazerBatteryTests
{
    [Theory]
    [InlineData(4300, 100)]
    [InlineData(4186, 100)]
    [InlineData(3811, 50)]
    [InlineData(3794, 45)] // halfway between 3778 (40) and 3811 (50)
    [InlineData(3500, 0)]
    [InlineData(3400, 0)]
    public void VoltageFollowsSolaarCurve(int millivolts, int percent)
        => Assert.Equal(percent, BatteryMonitor.PercentFromMillivolts(millivolts));

    [Fact]
    public void RequestCarriesDeviceFeatureFunctionAndSoftwareId()
    {
        var req = BatteryMonitor.BuildHidppRequest(1, 0, 0, 0x10, 0x04);
        Assert.Equal(20, req.Length);
        Assert.Equal(new byte[] { 0x11, 0x01, 0x00, 0x0A, 0x10, 0x04, 0x00 }, req[..7]);
        Assert.Equal(0x1A, BatteryMonitor.BuildHidppRequest(2, 5, 1)[3]);
    }

    [Fact]
    public void RepliesAreMatchedToTheirRequest()
    {
        byte[] answer = [0x11, 0x01, 0x06, 0x1A, 55, 0x08, 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        Assert.Equal(BatteryMonitor.HidppMatch.Answer, BatteryMonitor.MatchHidppReply(answer, 1, 6, 1));
        Assert.Equal(BatteryMonitor.HidppMatch.Other, BatteryMonitor.MatchHidppReply(answer, 2, 6, 1));
        // another program's software ID
        byte[] otherSw = [0x11, 0x01, 0x06, 0x1B, 55, 0, 0];
        Assert.Equal(BatteryMonitor.HidppMatch.Other, BatteryMonitor.MatchHidppReply(otherSw, 1, 6, 1));
        // HID++ 1.0 error seen from a LIGHTSPEED receiver whose mouse is asleep
        byte[] asleep = [0x10, 0x01, 0x8F, 0x00, 0x1A, 0x09, 0x00];
        Assert.Equal(BatteryMonitor.HidppMatch.Error, BatteryMonitor.MatchHidppReply(asleep, 1, 0, 1));
        byte[] hidpp2Error = [0x11, 0x01, 0xFF, 0x06, 0x1A, 0x05, 0, 0];
        Assert.Equal(BatteryMonitor.HidppMatch.Error, BatteryMonitor.MatchHidppReply(hidpp2Error, 1, 6, 1));
    }

    [Fact]
    public void BatteryFeaturesAreParsed()
    {
        Assert.Equal((55, true), BatteryMonitor.ParseUnifiedBattery([55, 0x04, 0x01]));
        Assert.Equal((80, false), BatteryMonitor.ParseUnifiedBattery([80, 0x08, 0x00]));
        Assert.Equal((50, false), BatteryMonitor.ParseUnifiedBattery([0, 0x04, 0x00])); // level only: "good"
        Assert.Equal((70, false), BatteryMonitor.ParseBatteryStatus([70, 50, 0x00]));
        Assert.Equal((90, true), BatteryMonitor.ParseBatteryStatus([90, 80, 0x01]));
        Assert.Null(BatteryMonitor.ParseBatteryStatus([0, 0, 0]));
        Assert.Equal((50, false), BatteryMonitor.ParseBatteryVoltage([0x0E, 0xE3, 0x00])); // 3811 mV
        Assert.Equal((100, true), BatteryMonitor.ParseBatteryVoltage([0x10, 0x5A, 0x80]));
        Assert.Null(BatteryMonitor.ParseBatteryVoltage([0, 0, 0]));
        Assert.Equal("mouse", BatteryMonitor.LogitechKindFromType(3));
        Assert.Equal("keyboard", BatteryMonitor.LogitechKindFromType(0));
    }

    [Fact]
    public void SleepingMouseKeepsItsLastReadingForAWhile()
    {
        var mouse = new DeviceBattery("Logitech G Pro Wireless Gaming Mouse", 71, "mouse", false);
        var (shown, seen) = BatteryMonitor.HoldRecentReadings(new Dictionary<string, (DeviceBattery, long)>(), [mouse], 1_000, 60_000);
        Assert.Equal([mouse], shown);
        (shown, seen) = BatteryMonitor.HoldRecentReadings(seen, [], 30_000, 60_000); // asleep: no answer
        Assert.Equal([mouse], shown);
        (shown, _) = BatteryMonitor.HoldRecentReadings(seen, [], 61_001, 60_000);
        Assert.Empty(shown);
    }

    [Theory]
    [InlineData("Hid Interface", true)]
    [InlineData("USB Receiver", true)]
    [InlineData("Razer BlackShark V2 Pro", false)]
    public void GenericProductNamesAreReplaced(string name, bool generic)
        => Assert.Equal(generic, BatteryMonitor.IsGenericHidProductName(name));

    [Fact]
    public void BlackShark2020RequestAndReply()
    {
        var req = BatteryMonitor.BuildRazerNariRequest();
        Assert.Equal(64, req.Length);
        Assert.Equal(new byte[] { 0xFF, 0x0A, 0x00, 0xFD, 0x04, 0x12, 0xF1, 0x02, 0x05, 0x00 }, req[..10]);

        var reply = new byte[64];
        new byte[] { 0xFF, 0x0F, 0x05, 0xFE, 0x12, 0x04, 0x1F, 0x08, 0x05, 0x03, 0x05, 0x01, 0x0E, 0xC0, 0x50 }.CopyTo(reply, 0);
        Assert.Equal((80, (bool?)false), BatteryMonitor.ParseRazerNariReply(reply));

        // receiver with the headset off
        var idle = new byte[64]; idle[0] = 0xFF; idle[1] = 0x01;
        Assert.Null(BatteryMonitor.ParseRazerNariReply(idle));
        // charging: no level
        var charging = (byte[])reply.Clone(); charging[11] = 0x09;
        Assert.Null(BatteryMonitor.ParseRazerNariReply(charging));
        Assert.DoesNotContain(BatteryMonitor.RazerBlackShark2020Pid, BatteryMonitor.RazerFeaturePids);
        Assert.Equal("headphones", BatteryMonitor.RazerKindFromPid(BatteryMonitor.RazerBlackShark2020Pid));
    }
}
