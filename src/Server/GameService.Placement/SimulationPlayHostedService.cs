namespace Mmorpg.GameService.Placement;

// Keeps the directory's picture of the group's plays right: it reports each change as soon as it is
// signalled, and everything that a stopped process left behind every 10 seconds.
internal sealed class SimulationPlayHostedService(
    IServiceScopeFactory scopes,
    SimulationPlayReporter reporter,
    SimulationPlaySignal signal,
    ILogger<SimulationPlayHostedService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    // The plays that are open when the process starts are reported before it answers anyone, since
    // the first process with plays finds the sessions of the version before.
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await ReportAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var lastRelease = TimeProvider.System.GetTimestamp();
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await signal.WaitAsync(Interval, stoppingToken);
                if (TimeProvider.System.GetElapsedTime(lastRelease) >= Interval)
                {
                    lastRelease = TimeProvider.System.GetTimestamp();
                    await ReleaseExpiredAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            await ReportAsync(stoppingToken);
        }
    }

    private async Task ReleaseExpiredAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var released = await scope.ServiceProvider.GetRequiredService<SimulationSessionService>()
                .ReleaseExpiredAsync(cancellationToken);
            if (released > 0)
            {
                logger.LogWarning(
                    "Released {ReleasedSessions} simulation sessions whose worker's lease ended.",
                    released);
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "The simulation sessions of workers without a lease could not be released.");
        }
    }

    private async Task ReportAsync(CancellationToken cancellationToken)
    {
        try
        {
            await reporter.ReportAsync(cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "The plays of the group could not be reported to the directory.");
        }
        catch (OperationCanceledException)
        {
        }
    }
}
