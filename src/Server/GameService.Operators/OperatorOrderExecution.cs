using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Operators.Transactions;

namespace Mmorpg.GameService.Operators;

// Tries to carry out an order as one actor. An order that nobody can carry out fails with the
// reason, and one that only this actor could not carry out now stays open for the next attempt.
internal sealed class OperatorOrderExecution(
    IItemTransactions transactions,
    OperatorOrders orders,
    ILogger<OperatorOrderExecution> logger)
{
    public async Task<ItemTransactionResult> CarryOutAsync(
        OperatorOrder order,
        ItemTransactionActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);
        var result = await transactions.ExecuteAsync(
            new ItemTransactionRequest<CarryOutOperatorOrderCommand>(
                order.Id,
                actor,
                new CarryOutOperatorOrderCommand(order.CharacterId, order.Id)),
            cancellationToken);
        if (result.Error is { } error && !IsAboutTheAttempt(error.Code))
        {
            logger.LogInformation(
                "[OPERATOR] Order {OrderId} failed with {ErrorCode}.", order.Id, error.Code);
            await orders.EndAsync(order.Id, OperatorOrderStatuses.Failed, error.Message, cancellationToken);
        }

        return result;
    }

    private static bool IsAboutTheAttempt(string code)
    {
        return code is OperatorOrderErrorCodes.OrderWaits
            or ItemTransactionErrorCodes.OfflineAccessRequired
            or ItemTransactionErrorCodes.ItemTransactionTimeout
            or ItemTransactionErrorCodes.SimulationSessionInvalid
            or ItemTransactionErrorCodes.WrongSimulationWorker
            or ItemTransactionErrorCodes.WorkerRuntimeChanged
            or ItemTransactionErrorCodes.AccountSessionReplaced
            or ItemTransactionErrorCodes.AccountSessionEnded;
    }
}
