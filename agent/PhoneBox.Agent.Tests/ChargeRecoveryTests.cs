using PhoneBox.Agent;
using Xunit;

public sealed class ChargeRecoveryTests
{
    [Theory]
    [InlineData(60_000, null, null)]
    [InlineData(60_000, "off", "on")]
    [InlineData(0, null, "off")]
    [InlineData(-60_000, "off", null)]
    [InlineData(-600_000, null, "off")]
    [InlineData(-600_001, "off", "on")]
    public void AReportFromBeforeAClockRollbackCannotDisableTheSupply(long offset, string? last, string? expected)
    {
        const long now = 2_000_000;
        var c = new ChargeConfig { Min = 50, Max = 80 };
        var reading = new PhoneBatteryReport(95, true, null, now + offset);
        Assert.Equal(expected, ChargeGuard.Decide(c, reading, now, last, now - 10_000));
    }
}
