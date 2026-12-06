using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

public sealed class IntegrationVisibilityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HiddenPagesGrantNoDockerControl(bool stack)
    {
        using var f = new IntegrationVisibilityFixture();
        f.Configure(enabled: false, control: true, stack);
        Assert.False(f.Docker.ControlAllowed());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HidingAfterSuccessRevokesControlPermission(bool stack)
    {
        using var f = new IntegrationVisibilityFixture();
        f.Configure(enabled: true, control: false, stack);
        Assert.False(f.Docker.ControlAllowed());
        f.Configure(enabled: true, control: true, stack);
        Assert.True(f.Docker.ControlAllowed());
        f.Configure(enabled: false, control: true, stack);
        Assert.False(f.Docker.ControlAllowed());
    }

    [Fact]
    public void DisabledStackChildrenGrantNoControl()
    {
        using var f = new IntegrationVisibilityFixture();
        f.Configure(enabled: true, control: true, stack: true, childEnabled: false);
        Assert.False(f.Docker.ControlAllowed());
    }
}

// Docker checks exercise its public authorization predicate; no Docker daemon or container is accessed by these tests.
public sealed class IntegrationVisibilityFixture : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pb-integration-visibility-" + Guid.NewGuid().ToString("N"));
    private readonly ConfigStore _store;
    public DockerMonitor Docker { get; }

    public IntegrationVisibilityFixture()
    {
        Directory.CreateDirectory(_dir);
        _store = new ConfigStore(Path.Combine(_dir, "config.json"));
        Docker = new DockerMonitor(_store, NullLogger<DockerMonitor>.Instance);
    }

    public void Configure(bool enabled, bool control, bool stack = false, bool childEnabled = true)
    {
        object[] widgets = [new { type = "docker", enabled = childEnabled, options = new { control } }];
        if (stack) widgets = [new { type = "stack", options = new { widgets } }];
        var error = _store.Save(JsonSerializer.Serialize(new {
            pages = new object[] {
                new { id = "home", enabled = true, widgets = new[] { new { type = "clock" } } },
                new { id = "integrations", enabled, widgets },
            },
        }));
        if (error is not null) throw new Exception(error);
    }

    public void Dispose()
    {
        Docker.Dispose();
        Directory.Delete(_dir, recursive: true);
    }
}
