using PhoneBox.Agent;
using Xunit;

public class ChatQueueTests
{
    [Theory]
    [InlineData("codex", 409, 599999, true)]
    [InlineData("codex", 409, 600000, false)]
    [InlineData("codex", 504, 0, false)]
    [InlineData("codex", 200, 0, false)]
    [InlineData("claude", 409, 0, false)]
    public void RetryOnlyBoundedCodexConflicts(string agent, int status, long age, bool expected) =>
        Assert.Equal(expected, ChatQueue.RetryCodexConflict(agent, status, age));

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
