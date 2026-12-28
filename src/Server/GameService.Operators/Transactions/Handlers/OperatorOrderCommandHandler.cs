using System.Diagnostics.CodeAnalysis;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Quests.Contracts;
using Mmorpg.WorldData.Items;

namespace Mmorpg.GameService.Operators.Transactions.Handlers;

// Changes the character as the order says and ends the order in the same transaction. The system
// carries out orders for characters outside the World, and the worker that simulates a character
// those for a character in it, because only that worker may change it.
internal sealed class OperatorOrderCommandHandler(
    ICharacterWallet wallet,
    ICharacterProgression progression,
    ISimulationPresence presence) : IItemCommandHandler<CarryOutOperatorOrderCommand>
{
    private readonly ICharacterWallet wallet = wallet;
    private readonly ICharacterProgression progression = progression;
    private readonly ISimulationPresence presence = presence;

    // The source id of the gold ledger rows, beside the Admin menu's.
    public const string CurrencySourceId = "operator";

    public async Task ExecuteAsync(
        ItemTransactionContext context,
        CarryOutOperatorOrderCommand command,
        CancellationToken cancellationToken)
    {
        // The character before the order, as every item mutation locks the character first.
        var character = await context.Locks.LockCharacterStateForIdempotentEventAsync(
            command.CharacterId,
            cancellationToken);
        if (context.Actor.Authority == ItemTransactionAuthority.System
            && await presence.FindActiveCharacterAsync(
                context.Scope, [command.CharacterId], cancellationToken) is not null)
        {
            ItemTransactionContext.Reject(
                ItemTransactionErrorCodes.OfflineAccessRequired,
                "The character is in the World.");
        }

        var order = await OperatorOrders.LockOpenAsync(
            context.Scope, command.OrderId, command.CharacterId, cancellationToken);
        if (order is null)
        {
            ItemTransactionContext.Reject(OperatorOrderErrorCodes.OrderEnded, "The order is not open.");
        }

        // The character's lock keeps the orders in turn, so an older level never replaces a newer one.
        if (await OperatorOrders.HasEarlierOpenAsync(context.Scope, order.Id, cancellationToken))
        {
            ItemTransactionContext.Reject(
                OperatorOrderErrorCodes.OrderWaits, "The character has an earlier open order.");
        }

        switch (order.Kind)
        {
            case OperatorOrderKinds.GrantGold:
            case OperatorOrderKinds.TakeGold:
                await ChangeGoldAsync(context, order, cancellationToken);
                break;
            case OperatorOrderKinds.GrantExperience:
                var change = RequireCharacter(await progression.GrantExperienceAsync(
                    context.Scope,
                    order.CharacterId,
                    order.Amount,
                    CharacterExperienceSources.Admin,
                    cancellationToken));
                if (change.Gained == 0)
                {
                    ItemTransactionContext.Reject(
                        OperatorOrderErrorCodes.OrderInvalid, "The character has the highest level.");
                }

                ProgressionSection.Set(context.Journal, order.CharacterId, change);
                break;
            case OperatorOrderKinds.SetLevel:
                await SetLevelAsync(context, order, cancellationToken);
                break;
            case OperatorOrderKinds.GrantItem:
                await GrantItemAsync(context, character, order, cancellationToken);
                break;
            default:
                ItemTransactionContext.Reject(
                    OperatorOrderErrorCodes.OrderInvalid,
                    $"This GameService does not know the order '{order.Kind}'.");
                break;
        }

        context.Journal.AddMetadataAudit(
            "operator_order_carried_out",
            null,
            new { order.CharacterId, OrderId = order.Id, order.Kind, order.Amount, order.ItemDefinitionId });
        await OperatorOrders.CompleteAsync(context.Scope, order.Id, cancellationToken);
    }

    // The touched character carries the new balance to the worker and the client.
    private async Task ChangeGoldAsync(
        ItemTransactionContext context,
        OperatorOrder order,
        CancellationToken cancellationToken)
    {
        var source = new CurrencyChangeSource(CurrencySourceKinds.AdminGrant, CurrencySourceId, context.OperationId);
        var grants = order.Kind == OperatorOrderKinds.GrantGold;
        var change = grants
            ? await wallet.CreditAsync(context.Scope, order.CharacterId, order.Amount, source, cancellationToken)
            : await wallet.DebitAsync(context.Scope, order.CharacterId, order.Amount, source, cancellationToken);
        if (!change.Succeeded)
        {
            ItemTransactionContext.Reject(
                grants ? ItemTransactionErrorCodes.CurrencyLimitExceeded : ItemTransactionErrorCodes.CurrencyInsufficient,
                grants
                    ? $"The character has {change.Before} gold, and the grant would exceed the maximum balance."
                    : $"The character has only {change.Before} gold.");
        }

        context.Journal.TouchCharacter(order.CharacterId);
    }

    private async Task SetLevelAsync(
        ItemTransactionContext context,
        OperatorOrder order,
        CancellationToken cancellationToken)
    {
        // The highest level may have been lowered since the order was given.
        if (order.Amount > progression.MaximumLevel)
        {
            ItemTransactionContext.Reject(
                OperatorOrderErrorCodes.OrderInvalid,
                $"The highest level is {progression.MaximumLevel}.");
        }

        var before = RequireCharacter(await progression.ReadAsync(
            context.Scope, order.CharacterId, cancellationToken));
        await progression.SetLevelAsync(context.Scope, order.CharacterId, (int)order.Amount, cancellationToken);
        var after = RequireCharacter(await progression.ReadAsync(
            context.Scope, order.CharacterId, cancellationToken));
        ProgressionSection.Set(context.Journal, order.CharacterId, before, after, 0);
    }

    private static async Task GrantItemAsync(
        ItemTransactionContext context,
        LockedCharacterState character,
        OperatorOrder order,
        CancellationToken cancellationToken)
    {
        var definition = await context.State.LoadDefinitionAsync(order.ItemDefinitionId!, cancellationToken);
        if (definition.RuntimeDefinition.Category == ItemCategoryIds.QuestItem)
        {
            ItemTransactionContext.Reject(
                ItemTransactionErrorCodes.ItemPolicyRestricted,
                "A quest item belongs to its quest and cannot be granted.");
        }

        await CarriedAcquisition.AcquireStacksAsync(
            context, character, definition, checked((int)order.Amount), "operator_granted", cancellationToken);
    }

    // The character is locked as active, so it is there.
    [return: NotNull]
    private static T RequireCharacter<T>(T? value)
        where T : class
    {
        return value ?? throw new InvalidOperationException("The locked character has no progression.");
    }
}
