using Mmorpg.GameService.Items.Contracts;

namespace Mmorpg.GameService.Operators;

// Carries out the orders of characters that left the World before their worker did it, and those
// that a stopped process left open.
internal sealed class OperatorOrderHostedService(
    OperatorOrders orders,
    IServiceScopeFactory scopes,
    ILogger<OperatorOrderHostedService> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await SweepAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "The open operator orders could not be carried out.");
            }
        }
    }

    internal async Task SweepAsync(CancellationToken cancellationToken)
    {
        foreach (var order in await orders.ListOpenOfflineAsync(cancellationToken))
        {
            // An order that breaks must not hold up those behind it.
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var execution = scope.ServiceProvider.GetRequiredService<OperatorOrderExecution>();
                await execution.CarryOutAsync(order, ItemTransactionActor.ForSystem(), cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(exception, "[OPERATOR] Order {OrderId} could not be carried out.", order.Id);
            }
        }
    }
}
