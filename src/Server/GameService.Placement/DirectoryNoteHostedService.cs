namespace Mmorpg.GameService.Placement;

internal sealed class DirectoryNoteHostedService(
    DirectoryNoteInbox inbox,
    ILogger<DirectoryNoteHostedService> logger) : BackgroundService
{
    // The most that a note can be late while the group and the directory reach each other, which
    // docs/SCALING_DESIGN.md counts on under Logins And Sessions.
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var collected = await inbox.CollectAsync(stoppingToken);
                if (collected > 0)
                {
                    logger.LogInformation("Collected {NoteCount} account notes that had not been delivered.", collected);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "The account notes of the directory could not be collected.");
            }
        }
    }
}
