using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

public class DefaultSettingsTests
{
    public static TheoryData<string> Platforms => [.. DefaultSettings.Platforms];

    [Theory]
    [MemberData(nameof(Platforms))]
    public void EverySystemGetsSettingsThatParseWithoutAMark(string platform)
    {
        var text = DefaultSettings.For(platform);
        Assert.DoesNotContain("//@", text);
        Assert.NotNull(JsonSerializer.Deserialize<AgentConfig>(text, ConfigStore.ReadOpts));
    }

    [Theory]
    [InlineData("windows", "wt.exe")]
    [InlineData("linux", "x-terminal-emulator")]
    [InlineData("macos", "-a Terminal")]
    public void EverySystemGetsItsOwnShortcutsOnly(string platform, string own)
    {
        foreach (var other in new[] { "wt.exe", "x-terminal-emulator", "-a Terminal" })
            Assert.Equal(other == own, DefaultSettings.For(platform).Contains(other, StringComparison.Ordinal));
    }

    [Fact]
    public void AFirstRunWritesTheSettingsOfThisSystem()
    {
        var dir = Directory.CreateTempSubdirectory("phonebox-defaults-").FullName;
        try
        {
            var path = Path.Combine(dir, "config.json");
            AppPaths.EnsureConfig(path, _ => true);
            Assert.Equal(DefaultSettings.For(DefaultSettings.Platform), File.ReadAllText(path));
            Assert.NotEqual(0xEF, File.ReadAllBytes(path)[0]); // no byte order mark
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("windows", "a\n w\nz\n")]
    [InlineData("linux", "a\n lm\nz\n")]
    [InlineData("macos", "a\n lm\nz\n")]
    public void MarkedLinesAreForTheNamedSystemsAndTheRestIsKeptAsItIs(string platform, string expected) =>
        Assert.Equal(expected, DefaultSettings.Pick("a\n  //@only windows\n w\n  //@end\n//@only linux macos\n lm\n//@end\nz\n", platform));

    [Theory]
    [InlineData("//@only windws\na\n//@end")] // a name with a typo would drop the lines everywhere
    [InlineData("//@only windows\na")]
    [InlineData("a\n//@end")]
    [InlineData("//@only windows\n//@only linux\n//@end")]
    [InlineData("//@onyl windows\na\n//@end")]
    public void AMarkThatIsNotUnderstoodIsRefused(string text) =>
        Assert.Throws<FormatException>(() => DefaultSettings.Pick(text, "windows"));
}
