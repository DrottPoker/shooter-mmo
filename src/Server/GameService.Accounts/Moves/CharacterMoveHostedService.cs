namespace Mmorpg.GameService.Accounts.Moves;

// Brings every character home whose move or creation was cut off, and confirms the packages that
// arrived. Every process does it, and two that
// go on with the same move come to the same end.
internal sealed class CharacterMoveHostedService(
    CharacterMoves moves,
    ILogger<CharacterMoveHostedService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var arrived = await moves.ResumeAsync(stoppingToken);
                if (arrived > 0)
                {
                    logger.LogInformation("Brought {CharacterCount} characters home whose move was cut off.", arrived);
                }

                await moves.ConfirmAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "The moves that were cut off could not be resumed.");
            }
        }
    }
}
