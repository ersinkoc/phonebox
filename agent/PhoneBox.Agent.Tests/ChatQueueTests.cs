using PhoneBox.Agent;
using Xunit;

public class ChatQueueTests
{
    [Fact]
    public void SnapshotIsEmptyWhenNothingQueued()
    {
        Assert.Empty(ChatQueue.SnapshotForPhone("antigravity:does-not-exist"));
    }

    [Fact]
    public async Task FlushAndCancelReturnNotFoundWhenMissing()
    {
        var (flushStatus, _) = await ChatQueue.FlushAsync("codex:does-not-exist", null, CancellationToken.None);
        Assert.Equal(404, flushStatus);

        var (cancelStatus, _) = ChatQueue.Cancel("codex:does-not-exist", null);
        Assert.Equal(404, cancelStatus);
    }
}
