using PhoneBox.Agent;
using Xunit;

// Tools installed after the agent started (GitHub CLI by winget) are found on the PATH Windows has saved.
public sealed class ToolFindTests
{
    [Fact]
    public void FindsAToolOnThePath()
    {
        if (!OperatingSystem.IsWindows()) return;
        Assert.NotNull(ToolProcess.Find("cmd"));
        Assert.Null(ToolProcess.Find("no-such-tool-phonebox"));
    }
}
