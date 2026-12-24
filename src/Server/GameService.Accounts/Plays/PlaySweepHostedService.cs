using Mmorpg.GameService.Accounts.Opening;

namespace Mmorpg.GameService.Accounts.Plays;

// While the directory is closed, the opening check settles the plays: until then the directory does
// not know which ones a player went on with.
internal sealed class PlaySweepHostedService(
    AccountPlays plays,
    ClosedDatabases databases,
    ILogger<PlaySweepHostedService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                if (!await databases.IsDirectoryClosedAsync(stoppingToken))
                {
                    await plays.SweepAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "The plays that did not finish could not be settled.");
            }
        }
    }
}
