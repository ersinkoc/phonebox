using PhoneBox.Agent;
using Xunit;

public sealed class EndpointTests
{
    [Fact]
    public void DefaultsAndIsolatedInstancesHaveDistinctUrlsAndMutexes()
    {
        var standard = AgentEndpoint.FromArgs([]);
        var isolated = AgentEndpoint.FromArgs(["--config", "test.json", "--port", "18765"]);
        Assert.Equal(8765, standard.Port);
        Assert.Equal(@"Local\PhoneBox.Agent", standard.MutexName);
        Assert.Equal("http://127.0.0.1:18765/", isolated.SettingsUrl);
        Assert.NotEqual(standard.MutexName, isolated.MutexName);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("not-a-port")]
    [InlineData("8765; command")]
    public void InvalidPortsAreRejected(string value) => Assert.Throws<ArgumentException>(() => AgentEndpoint.FromArgs(["--port", value]));

    [Fact]
    public void MissingAndRepeatedPortsAreRejected()
    {
        Assert.Throws<ArgumentException>(() => AgentEndpoint.FromArgs(["--port"]));
        Assert.Throws<ArgumentException>(() => AgentEndpoint.FromArgs(["--port", "18765", "--port", "18766"]));
    }

    [Fact]
    public void TheInstalledAgentUsesTheSavedPortAndKeepsItsLock()
    {
        var saved = AgentEndpoint.FromArgs(["--config", "test.json"], () => 18765);
        Assert.Equal(18765, saved.Port);
        Assert.False(saved.FromArgument);
        Assert.Equal("http://127.0.0.1:18765/", saved.SettingsUrl);
        // the lock is the installed agent's whatever its port: a second launch after a port change must find it
        Assert.Equal(@"Local\PhoneBox.Agent", saved.MutexName);
    }

    [Fact]
    public void PortArgumentWinsAndTheSavedPortIsNotRead()
    {
        var development = AgentEndpoint.FromArgs(["--port", "18766"], () => throw new InvalidOperationException("read"));
        Assert.Equal(18766, development.Port);
        Assert.True(development.FromArgument);
        Assert.Equal(@"Local\PhoneBox.Agent.18766", development.MutexName);
        // beside an installed agent that saved 18766, the development agent still has a lock of its own
        Assert.NotEqual(AgentEndpoint.FromArgs([], () => 18766).MutexName, development.MutexName);
    }

    [Theory]
    [InlineData("""{ "port": 18765 }""", 18765)]
    [InlineData("""{ "Port": 18765 }""", 18765)]
    [InlineData("""{ "port": 18765, "port": 18766 }""", 18766)]
    [InlineData("""{ "port": 18765, "port": "x" }""", 8765)]
    [InlineData("""{ "deviceSerial": null }""", 8765)]
    [InlineData("""{ "port": 1023 }""", 8765)]
    [InlineData("""{ "port": 65536 }""", 8765)]
    [InlineData("""{ "port": "18765" }""", 8765)]
    [InlineData("""{ "port": 18765.5 }""", 8765)]
    [InlineData("""{ "port": null }""", 8765)]
    [InlineData("[18765]", 8765)]
    [InlineData("not json", 8765)]
    [InlineData("""
        {
          // comments and a trailing comma, as in config.default.json
          "port": 18765,
        }
        """, 18765)]
    public void SavedPortIsReadLikeTheSettings(string json, int expected)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-port-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        try { Assert.Equal(expected, AgentEndpoint.SavedPort(path)); }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SavedPortWithoutASettingsFileIsTheDefault() =>
        Assert.Equal(8765, AgentEndpoint.SavedPort(Path.Combine(Path.GetTempPath(), $"phonebox-missing-{Guid.NewGuid():N}", "config.json")));

    [Theory]
    [InlineData("""{ "port": 18765 }""", 18765)]
    [InlineData("""{ "port": 80 }""", 8765)]
    [InlineData("""{ "port": 70000 }""", 8765)]
    [InlineData("{}", 8765)]
    public void ConfigStoreNormalizesThePortAsSavedPortReadsIt(string json, int expected)
    {
        var path = Path.Combine(Path.GetTempPath(), $"phonebox-port-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        try
        {
            Assert.Equal(expected, new ConfigStore(path).Get().Port);
            Assert.Equal(expected, AgentEndpoint.SavedPort(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ThePhoneDoesNotGetTheLocalPort()
    {
        var phone = System.Text.Json.JsonSerializer.SerializeToElement(new AgentConfig { Port = 18765 }.ToPublic(), ConfigStore.WriteOpts);
        Assert.False(phone.TryGetProperty("port", out _));
    }

    [Fact]
    public void RestartPreservesTheConfigPathAndPortAsSeparateArguments()
    {
        var info = AppRestart.StartInfo("PhoneBoxAgent.exe", ["--config", "C:/test folder/config.json", "--port", "18765", "--restart"]);
        Assert.Equal(new[] { "--config", "C:/test folder/config.json", "--port", "18765", "--restart" }, info.ArgumentList);
        Assert.False(info.UseShellExecute);
        var hosted = AppRestart.StartInfo("dotnet", ["--port", "18765"]);
        Assert.EndsWith("PhoneBoxAgent.dll", hosted.ArgumentList[0]);
    }
}
