using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PhoneBox.Agent;
using Xunit;

/// <summary>A background service that fails starts again on its own, and the agent and its other services go on.</summary>
public sealed class SupervisedTests
{
    private static readonly TimeSpan Soon = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    /// <summary>Runs what the test gives it for each run, numbered from 1.</summary>
    private sealed class Service(Func<int, CancellationToken, Task> run) : BackgroundService
    {
        public int Runs;
        public bool Stopped;

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            await Task.Yield();
            await run(Interlocked.Increment(ref Runs), ct);
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            await base.StopAsync(cancellationToken);
            Stopped = true;
        }
    }

    /// <summary>Cannot be started a second time, and throws before its first await when it runs.</summary>
    private sealed class FailsToRestart : BackgroundService
    {
        public int Starts;
        public bool Stopped;
        public readonly TaskCompletionSource Third = Signal();

        public override Task StartAsync(CancellationToken cancellationToken)
        {
            var n = Interlocked.Increment(ref Starts);
            if (n == 3) Third.TrySetResult();
            return n == 1 ? base.StartAsync(cancellationToken) : throw new InvalidOperationException("no second start");
        }

        protected override Task ExecuteAsync(CancellationToken ct) => throw new InvalidOperationException("at once");

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            await base.StopAsync(cancellationToken);
            Stopped = true;
        }
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // ends canceled without being asked to: the host counts it as a failure too
    public async Task AFailedServiceStartsAgainAndTheHostGoesOn(bool canceled)
    {
        var again = Signal();
        var service = new Service(async (run, ct) =>
        {
            if (run == 1) throw canceled ? new OperationCanceledException("a timeout of its own") : new InvalidOperationException("no reading");
            again.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
        });
        var log = new ListLogger<Service>();
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Services.AddHostedService(sp => new Supervised<Service>(service, log, sp.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping, Soon));
        builder.Services.AddSingleton(sp => new HostFailure(() => sp.GetServices<IHostedService>(), new ListLogger<HostFailure>()));
        builder.Services.AddHostedService(sp => sp.GetRequiredService<HostFailure>());
        using var host = builder.Build();
        await host.StartAsync();

        await again.Task.WaitAsync(Limit);
        var life = host.Services.GetRequiredService<IHostApplicationLifetime>();
        Assert.False(life.ApplicationStopping.IsCancellationRequested);
        Assert.Contains(log.Lines, l => l.Contains("Service failed; it starts again"));

        await host.StopAsync();
        Assert.True(service.Stopped);
        Assert.Equal(2, service.Runs);
        Assert.Empty(host.Services.GetRequiredService<HostFailure>().Failures);
    }

    [Fact]
    public async Task WhatAFailedRunStartedOnTheSideEndsBeforeTheNextRun()
    {
        var side = CancellationToken.None;
        var endedFirst = Signal();
        var service = new Service(async (run, ct) =>
        {
            if (run == 1) { side = ct; throw new InvalidOperationException(); }
            if (side.IsCancellationRequested) endedFirst.SetResult(); else endedFirst.SetException(new Exception("the first run's loops still go on"));
            await Task.Delay(Timeout.Infinite, ct);
        });
        var supervised = new Supervised<Service>(service, new ListLogger<Service>(), default, Soon);
        await supervised.StartAsync(default);
        await endedFirst.Task.WaitAsync(Limit);
        await supervised.StopAsync(default);
    }

    [Fact]
    public async Task AStopDuringTheWaitDoesNotStartItAgain()
    {
        var log = new ListLogger<Service>();
        var service = new Service((_, _) => throw new InvalidOperationException());
        var supervised = new Supervised<Service>(service, log, default, TimeSpan.FromHours(1));
        await supervised.StartAsync(default);
        var end = DateTime.UtcNow + Limit;
        while (!log.Lines.Any(l => l.Contains("starts again")) && DateTime.UtcNow < end) await Task.Delay(10);

        await supervised.StopAsync(default).WaitAsync(Limit);
        Assert.Equal(1, service.Runs);
        Assert.True(service.Stopped);
    }

    [Fact]
    public async Task AServiceThatReturnsIsLeftAlone()
    {
        var log = new ListLogger<Service>();
        var service = new Service((_, _) => Task.CompletedTask);
        var supervised = new Supervised<Service>(service, log, default, TimeSpan.Zero);
        await supervised.StartAsync(default);
        await service.ExecuteTask!.WaitAsync(Limit);
        await Task.Delay(100);
        await supervised.StopAsync(default).WaitAsync(Limit);
        Assert.Equal(1, service.Runs);
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task AStartThatFailsIsTriedAgainAndTheServiceIsStillStopped()
    {
        var service = new FailsToRestart();
        var supervised = new Supervised<FailsToRestart>(service, new ListLogger<FailsToRestart>(), default, Soon);
        await supervised.StartAsync(default);
        await service.Third.Task.WaitAsync(Limit);
        await supervised.StopAsync(default).WaitAsync(Limit);
        Assert.True(service.Stopped);
    }

    [Fact]
    public async Task WhatAServiceThrowsWhileTheAgentStopsIsNotAFailure()
    {
        // repeated, as in HostFailureTests: which of the host's stop steps runs first is not fixed
        for (var i = 0; i < 20; i++)
        {
            var started = Signal();
            IHostApplicationLifetime? life = null;
            var service = new Service(async (_, ct) =>
            {
                // fails as soon as the agent begins to stop, before anyone stops the service itself
                using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, life!.ApplicationStopping);
                started.SetResult();
                try { await Task.Delay(Timeout.Infinite, both.Token); }
                catch (OperationCanceledException) { throw new InvalidOperationException("late"); }
            });
            var log = new ListLogger<Service>();
            var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
            builder.Services.AddHostedService(sp => new Supervised<Service>(service, log, sp.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping, TimeSpan.Zero));
            using var host = builder.Build();
            life = host.Services.GetRequiredService<IHostApplicationLifetime>();
            await host.StartAsync();
            await started.Task.WaitAsync(Limit);
            life.StopApplication();
            await host.WaitForShutdownAsync().WaitAsync(Limit);

            Assert.Empty(log.Lines);
            Assert.Equal(1, service.Runs);
            Assert.True(service.Stopped);
        }
    }

    [Fact]
    public void TheWaitGrowsToALimitAndStartsOverAfterASteadyRun()
    {
        var wait = SupervisedWait.First;
        for (var i = 0; i < 20; i++) wait = SupervisedWait.After(wait);
        Assert.Equal(SupervisedWait.Longest, wait);
        Assert.Equal(wait, SupervisedWait.Before(wait, TimeSpan.FromSeconds(30), SupervisedWait.First));
        Assert.Equal(SupervisedWait.First, SupervisedWait.Before(wait, SupervisedWait.Steady, SupervisedWait.First));
    }
}
