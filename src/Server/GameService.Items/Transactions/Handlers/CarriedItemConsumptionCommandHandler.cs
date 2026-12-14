using Mmorpg.GameService.Items.Contracts;

namespace Mmorpg.GameService.Items.Transactions.Handlers;

// Spends one carried item of a definition for a use, such as a drunk potion. The worker sends
// the operation id of the client's use, so a retry replays the stored result.
internal sealed class CarriedItemConsumptionCommandHandler
    : IItemCommandHandler<ConsumeCarriedItemCommand>
{
    public async Task ExecuteAsync(
        ItemTransactionContext context,
        ConsumeCarriedItemCommand command,
        CancellationToken cancellationToken)
    {
        var characters = await context.Locks.LockCharacterStatesAsync(
            [new CharacterLockRequest(command.CharacterId, command.ExpectedCharacterRevision)],
            cancellationToken);
        if (!await CarriedStacks.TryTakeOneAsync(
                context,
                characters[command.CharacterId],
                command.DefinitionId,
                cancellationToken))
        {
            ItemTransactionContext.Reject(
                ItemTransactionErrorCodes.ItemNotCarried,
                "The character carries no item of that definition.");
        }
    }
}
