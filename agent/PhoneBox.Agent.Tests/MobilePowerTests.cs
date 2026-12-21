using PhoneBox.Agent;
using Xunit;

public class MobilePowerTests
{
    [Fact]
    public void ChallengeIsSingleUseAndBoundToSessionCommandAndExpiry()
    {
        var service = new MobilePower();
        Assert.Equal(Guid.Empty, service.Prepare("a", "run", "pc", 0));
        Assert.Equal(Guid.Empty, service.Prepare("a", "off", "other", 0));
        Guid New() => service.Prepare("a", "off", "both", 0);
        var token = New();
        Assert.False(service.Consume("b", token, "off", "both", 1));
        Assert.True(service.Consume("a", token, "off", "both", 1));
        Assert.False(service.Consume("a", token, "off", "both", 2));
        Assert.False(service.Consume("a", New(), "lock", "both", 1));
        Assert.False(service.Consume("a", New(), "off", "pc", 1));
        Assert.False(service.Consume("a", New(), "off", "both", 30000));
        Assert.False(BrowserPanel.AllowedForBrowser(MobilePower.PathName,"GET"));
        Assert.True(BrowserPanel.AllowedForBrowser(MobilePower.PathName,"POST"));
    }

    [Theory]
    [InlineData("phone","phone")]
    [InlineData("pc","pc")]
    [InlineData("both","phone,pc")]
    public async Task OnlySelectedDevicesReceiveAction(string target, string expected)
    {
        var calls = new List<string>();
        foreach (var action in new[] { "wake", "screen-off", "lock", "off" })
        {
            calls.Clear();
            var error = await MobilePower.Apply(action,target, () => { calls.Add("phone"); return Task.FromResult<string?>(null); },
                () => { calls.Add("pc"); return null; });
            Assert.Null(error);
            Assert.Equal(expected, string.Join(",", calls));
        }
    }

    [Fact]
    public async Task FailedPhoneLeavesComputerRunning()
    {
        Assert.Equal("offline", await MobilePower.Apply("off","both", () => Task.FromResult<string?>("offline"),
            () => throw new InvalidOperationException()));
    }

    [Fact]
    public void BrowserScreenAndKeyboardTrackpadPermissionsAndKeyParsing()
    {
        Assert.True(BrowserPanel.AllowedForBrowser("/api/browser/screen", "GET"));
        Assert.False(BrowserPanel.AllowedForBrowser("/api/browser/screen", "POST"));
        Assert.True(BrowserPanel.AllowedForBrowser("/api/browser/trackpad", "GET"));
        Assert.True(BrowserPanel.AllowedForBrowser("/api/browser/trackpad", "POST"));
        Assert.Single(KeySender.Parse("backspace"));
        Assert.Single(KeySender.Parse("ctrl+c"));
    }
}
