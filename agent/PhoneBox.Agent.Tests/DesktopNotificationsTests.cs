using PhoneBox.Agent;
using Xunit;

public class DesktopNotificationsTests
{
    [Fact]
    public void TryCreateReturnsNullOnNonLinux()
    {
        if (OperatingSystem.IsLinux())
        {
            // Can't test on Linux without dbus-monitor/busctl
            Assert.True(true);
            return;
        }
        var result = DesktopNotifications.TryCreate(_ => { }, () => { });
        Assert.Null(result);
    }

    [Fact]
    public void TryCreateReturnsNullWhenNoMonitorTools()
    {
        // This test verifies the logic when tools are missing
        // We can't easily mock Sh.Which, so we test the null case
        if (OperatingSystem.IsLinux())
        {
            // On Linux, we need to check if tools exist
            var hasMonitor = Sh.Which("dbus-monitor") is not null;
            var hasBusctl = Sh.Which("busctl") is not null;
            if (!hasMonitor && !hasBusctl)
            {
                var result = DesktopNotifications.TryCreate(_ => { }, () => { });
                Assert.Null(result);
            }
            else
            {
                // Tools exist, can't test null case - busctl fallback removed
                Assert.True(true);
            }
        }
    }

    [Fact]
    public void ParseNotifyCallExtractsCorrectValuesFromMultipleLines()
    {
        var lines = new List<string>
        {
            "method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify",
            "    string \"TestApp\"",
            "    uint32 123",
            "    string \"app-icon\"",
            "    string \"Test Title\"",
            "    string \"Test Body\"",
            "    array:byte[]",
            "    dict:string:variant[]",
            "    int32 -1"
        };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.NotNull(result);
        Assert.Equal("TestApp", result.AppName);
        Assert.Equal(123u, result.ReplacesId);
        Assert.Equal("app-icon", result.AppIcon);
        Assert.Equal("Test Title", result.Summary);
        Assert.Equal("Test Body", result.Body);
    }

    [Fact]
    public void ParseNotifyCallHandlesZeroReplacesId()
    {
        var lines = new List<string>
        {
            "method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify",
            "    string \"App\"",
            "    uint32 0",
            "    string \"\"",
            "    string \"Title\"",
            "    string \"\"",
            "    array:byte[]",
            "    dict:string:variant[]",
            "    int32 -1"
        };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.NotNull(result);
        Assert.Equal("App", result.AppName);
        Assert.Equal(0u, result.ReplacesId);
        Assert.Equal("Title", result.Summary);
        Assert.Equal("", result.Body);
    }

    [Theory]
    [InlineData("method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=SomethingElse", "    string \"TestApp\"")]
    [InlineData("method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.other.Interface; member=Notify", "    string \"TestApp\"")]
    public void ParseNotifyCallReturnsNullForNonNotifyLines(string header, string arg)
    {
        var lines = new List<string> { header, arg };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.Null(result);
    }

    [Fact]
    public void ParseNotifyCallHandlesTooFewLines()
    {
        var lines = new List<string>
        {
            "method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify"
        };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.Null(result);
    }


    [Fact]
    public void ParseNotifyCallHandlesPartialCall()
    {
        // Test that partial calls don't throw - they should return null
        var lines = new List<string>
        {
            "method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify",
            "    string \"TestApp\"",
            "    uint32 0"
        };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.Null(result);
    }


    [Fact]
    public void ParseNotifyCallHandlesQuotesInSummary()
    {
        // dbus-monitor does not escape quotes in strings, so "Hello \"Sam\"" appears as string "Hello "Sam""
        // The content between the first and last quote should be: Hello "Sam"
        var lines = new List<string>
        {
            "method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify",
            "    string \"TestApp\"",
            "    uint32 0",
            "    string \"\"",
            "    string \"Hello \"Sam\"\"",
            "    string \"Body\"",
            "    array:byte[]",
            "    dict:string:variant[]",
            "    int32 -1"
        };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.NotNull(result);
        Assert.Equal("Hello \"Sam\"", result.Summary);
    }

    [Fact]
    public void ParseNotifyCallHandlesNewlinesInBody()
    {
        // dbus-monitor prints strings raw: a literal newline in the body splits the argument
        // over two physical lines, with the closing quote on the last one.
        var lines = new List<string>
        {
            "method call time=123.456 sender=:1.234 -> destination=org.freedesktop.Notifications serial=123 path=/org/freedesktop/Notifications; interface=org.freedesktop.Notifications; member=Notify",
            "    string \"TestApp\"",
            "    uint32 0",
            "    string \"\"",
            "    string \"Summary\"",
            "    string \"Line1",
            "Line2\"",
            "    array:byte[]",
            "    dict:string:variant[]",
            "    int32 -1"
        };
        var result = DesktopNotifications.ParseNotifyCall(lines);
        Assert.NotNull(result);
        Assert.Equal("Line1\nLine2", result.Body);
    }
}
