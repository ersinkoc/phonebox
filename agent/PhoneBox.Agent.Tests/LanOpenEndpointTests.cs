using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The "open on the computer" endpoints answer only to the paired phone's key: a webhook token holder must not be
/// able to push a payload with a URL and then make the PC's browser open it (forced browsing / phishing).
/// </summary>
public class LanOpenEndpointTests
{
    private static readonly LanConfig lanConfig = new() { Enabled = true, Token = "phone-key", WebhookToken = "hook-key" };

    [Theory]
    [InlineData("/api/push/open")]
    [InlineData("/api/push/open/")]
    [InlineData("/api/push/open/.")]
    [InlineData("/api/push/open//")]
    [InlineData("/api/stocks/open")]
    [InlineData("/api/stocks/open/")]
    [InlineData("/api/calendar/open")]
    public void OpenEndpointsAnswerOnlyToThePhoneKey(string path)
    {
        Assert.Equal(Lan.LanAccess.Phone, Lan.AuthorizeRequest(lanConfig, "POST", path, "", "Bearer phone-key", null));
        Assert.Equal(Lan.LanAccess.Denied, Lan.AuthorizeRequest(lanConfig, "POST", path, "", "Bearer hook-key", null));
        Assert.Equal(Lan.LanAccess.Denied, Lan.AuthorizeRequest(lanConfig, "POST", path, "", null, null));
    }

    [Fact]
    public void WebhookTokenStillPushesData()
    {
        Assert.Equal(Lan.LanAccess.Webhook, Lan.AuthorizeRequest(lanConfig, "POST", "/api/push/my-key", "", "Bearer hook-key", null));
        Assert.Equal(Lan.LanAccess.Webhook, Lan.AuthorizeRequest(lanConfig, "POST", "/api/notify/x", "", "Bearer hook-key", null));
    }
}
