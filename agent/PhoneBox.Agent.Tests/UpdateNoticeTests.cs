using PhoneBox.Agent;
using Xunit;

// The phone's "new version" notice can be turned off for a customised build.
public sealed class UpdateNoticeTests
{
    [Fact]
    public void NoticeFollowsTheSetting()
    {
        Assert.True(new UpdateConfig().Notify);
        Assert.True(UpdateConfig.ShowsNotice(new UpdateConfig(), appUpdate: true, agentUpdate: false));
        Assert.False(UpdateConfig.ShowsNotice(new UpdateConfig(), appUpdate: false, agentUpdate: false));
        Assert.False(UpdateConfig.ShowsNotice(new UpdateConfig { Notify = false }, appUpdate: true, agentUpdate: true));
    }
}
