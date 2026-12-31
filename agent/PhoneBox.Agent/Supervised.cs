namespace PhoneBox.Agent;

/// <summary>
/// Runs a background service and starts it again when it fails. A BackgroundService that throws stops the whole host
/// (#1008: one failed reading of the network interfaces ended the agent), and only launchd and systemd bring it back. The
/// host sees this class instead of the service, so a failure stays with the service it happened in: it is logged, and the
/// service starts again after a wait that grows while it keeps failing.
/// </summary>
/// <remarks>
/// The same object is started again, so its ExecuteAsync must be able to run twice. Each run has a token of its own, which
/// is cancelled before the next one: loops the failed run started on the side end with it. A service that returns has
/// nothing to do on this computer, and is left alone.
/// </remarks>
/// <param name="agentStopping">Cancelled when the agent begins to stop. What a service throws from then on is part of the stop.</param>
internal sealed class Supervised<T>(T service, ILogger<T> log, CancellationToken agentStopping, TimeSpan? firstWait = null) : IHostedService
    where T : BackgroundService
{
    private readonly CancellationTokenSource _stopping = CancellationTokenSource.CreateLinkedTokenSource(agentStopping);
    private CancellationTokenSource _run = new();
    private Task _watch = Task.CompletedTask;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await service.StartAsync(_run.Token);
        _watch = Watch();
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // the watcher first: it must not start the service again while, or after, it is stopped
        try { _stopping.Cancel(); await _watch; }
        catch (Exception ex) { log.LogError(ex, "{Service}: its supervision ended early", typeof(T).Name); }
        // always reached: a service may put something back when it stops (a rule on the phone, a power switch)
        await service.StopAsync(cancellationToken);
    }

    private async Task Watch()
    {
        var first = firstWait ?? SupervisedWait.First;
        var wait = first;
        var started = Environment.TickCount64;
        var error = await Failure();
        while (error is not null)
        {
            try { _run.Cancel(); }
            catch (AggregateException ex) { log.LogDebug(ex, "{Service}: ending its failed run", typeof(T).Name); }

            wait = SupervisedWait.Before(wait, TimeSpan.FromMilliseconds(Environment.TickCount64 - started), first);
            log.LogError(error, "{Service} failed; it starts again in {Seconds} s", typeof(T).Name, Math.Round(wait.TotalSeconds));
            try { await Task.Delay(wait, _stopping.Token); }
            catch (OperationCanceledException) { return; }
            if (_stopping.IsCancellationRequested) return; // the stop came just as the wait ended
            wait = SupervisedWait.After(wait);

            _run = new CancellationTokenSource();
            started = Environment.TickCount64;
            try { await service.StartAsync(_run.Token); }
            catch (Exception ex) { error = ex; continue; } // it could not even start: one more failure
            error = await Failure();
        }
    }

    /// <summary>
    /// Waits for the run to end: what it failed with, or null when it returned or the agent stops. An
    /// OperationCanceledException of its own (a timeout, say) is a failure too: nobody asked it to stop.
    /// </summary>
    private async Task<Exception?> Failure()
    {
        if (service.ExecuteTask is not { } run) return null;
        try { await run.WaitAsync(_stopping.Token); return null; }
        catch (Exception ex) { return _stopping.IsCancellationRequested ? null : ex; }
    }
}

/// <summary>How long <see cref="Supervised{T}"/> waits before it starts a failed service again.</summary>
internal static class SupervisedWait
{
    internal static readonly TimeSpan First = TimeSpan.FromSeconds(5);
    internal static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);
    /// <summary>A service that ran this long had recovered: its next failure is a new one.</summary>
    internal static readonly TimeSpan Steady = TimeSpan.FromMinutes(10);

    internal static TimeSpan Before(TimeSpan wait, TimeSpan ran, TimeSpan first) => ran >= Steady ? first : wait;
    internal static TimeSpan After(TimeSpan wait) => wait * 2 < Longest ? wait * 2 : Longest;
}

/// <summary>Registers background services so that one that fails starts again on its own, instead of stopping the agent.</summary>
internal static class SupervisedServices
{
    internal static IServiceCollection AddMonitor<T>(this IServiceCollection s) where T : BackgroundService => s.AddSingleton<T>().Supervise<T>();

    /// <summary>For a service that is registered already.</summary>
    internal static IServiceCollection Supervise<T>(this IServiceCollection s) where T : BackgroundService =>
        s.AddHostedService(sp => new Supervised<T>(sp.GetRequiredService<T>(), sp.GetRequiredService<ILogger<T>>(),
            sp.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping));
}
