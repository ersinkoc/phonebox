using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The "open on the computer" endpoint answers only to the paired phone's key: a webhook token holder must not be
/// able to push a payload with a URL and then make the PC's browser open it (forced browsing / phishing).
/// </summary>
public class LanOpenEndpointTests
{
    private static readonly LanConfig lanConfig = new() { Enabled = true, Token = "phone-key", WebhookToken = "hook-key" };

    [Fact]
    public void OpenEndpointAnswersOnlyToThePhoneKey()
    {
        Assert.Equal(Lan.LanAccess.Phone, Lan.AuthorizeRequest(lanConfig, "POST", "/api/open/push", "", "Bearer phone-key", null));
        Assert.Equal(Lan.LanAccess.Denied, Lan.AuthorizeRequest(lanConfig, "POST", "/api/open/push", "", "Bearer hook-key", null));
        Assert.Equal(Lan.LanAccess.Denied, Lan.AuthorizeRequest(lanConfig, "POST", "/api/open/push", "", null, null));
    }

    [Fact]
    public void WebhookTokenStillPushesData()
    {
        Assert.Equal(Lan.LanAccess.Webhook, Lan.AuthorizeRequest(lanConfig, "POST", "/api/push/my-key", "", "Bearer hook-key", null));
        Assert.Equal(Lan.LanAccess.Webhook, Lan.AuthorizeRequest(lanConfig, "POST", "/api/notify/x", "", "Bearer hook-key", null));
    }
}