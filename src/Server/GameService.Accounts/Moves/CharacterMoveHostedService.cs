namespace Mmorpg.GameService.Accounts.Moves;

// Brings every character home whose move or creation was cut off, and confirms the packages that
// arrived. Every process does it, and two that
// go on with the same move come to the same end.
internal sealed class CharacterMoveHostedService(
    CharacterMoves moves,
    ILogger<CharacterMoveHostedService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    // The two are apart, so a group that is slow with a move delays no confirmation either.
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        return Task.WhenAll(
            GroupRounds.RepeatAsync(Interval, () => ResumeAsync(stoppingToken), stoppingToken),
            GroupRounds.RepeatAsync(Interval, () => ConfirmAsync(stoppingToken), stoppingToken));
    }

    private async Task ResumeAsync(CancellationToken stoppingToken)
    {
        try
        {
            var arrived = await moves.ResumeAsync(stoppingToken);
            if (arrived > 0)
            {
                logger.LogInformation("Brought {CharacterCount} characters home whose move was cut off.", arrived);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The moves that were cut off could not be resumed.");
        }
    }

    private async Task ConfirmAsync(CancellationToken stoppingToken)
    {
        try
        {
            await moves.ConfirmAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The packages that arrived could not be confirmed.");
        }
    }
}
