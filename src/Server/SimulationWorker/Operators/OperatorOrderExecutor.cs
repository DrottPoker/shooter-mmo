using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Operators;

// What an operator's order committed for the player, or why it did not. An uncertain failure may
// have committed, so the same order asks again.
public sealed record OperatorOrderOutcome(
    bool Succeeded,
    string Code,
    string Message,
    bool ShouldDisconnect = false,
    bool Uncertain = false,
    RealtimeOwnerItemStateChanged? ItemStateChange = null,
    SimulationProgressionChange? Progression = null);

// Carries out one operator order for a live character through GameService and applies the item
// state that it committed. GameService knows what the order says and runs it with the order's id as
// the operation id, so asking again never changes the character twice. It runs off the realtime
// loop and touches only the synchronized stores.
public sealed class OperatorOrderExecutor(
    GameServiceClient gameServiceClient,
    CharacterItemStateStore itemStateStore,
    ActiveSimulationSessionStore sessionStore)
{
    private readonly CommittedCarryApplier carryApplier = new(itemStateStore, sessionStore);

    public async Task<OperatorOrderOutcome> ExecuteAsync(
        ActiveSimulationSession session,
        Guid orderId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        var request = new SimulationOperatorOrderRequest(
            session.AccountId,
            session.CharacterId,
            session.WorkerId,
            session.WorkerRuntimeId,
            session.ShardId,
            session.SimulationSessionToken);
        var result = await gameServiceClient.CarryOutOperatorOrderAsync(
            session.SimulationSessionId, orderId, request, cancellationToken);
        if (!result.Succeeded)
        {
            var error = result.Error!;
            return new OperatorOrderOutcome(
                false,
                error.Code,
                error.Message,
                ShouldDisconnect: GameServiceOutcome.EndsItemSession(error.Code),
                Uncertain: GameServiceOutcome.IsRetryable(error.Code, result.StatusCode));
        }

        var transaction = result.Value!;
        RealtimeOwnerItemStateChanged? itemChange = null;
        if (transaction.CharacterRevisions.Count > 0)
        {
            if (!CommittedCarryApplier.TryGetCommittedState(transaction, out var committed))
            {
                return Diverged();
            }

            var applied = carryApplier.Apply(session, committed, out _);
            if (CommittedCarryApplier.IsDiverged(applied))
            {
                return Diverged();
            }

            itemChange = applied == ItemStateApplyResult.Applied
                ? OwnerItemStateChangeMapper.TryCreate(Guid.Empty, session.CharacterId, transaction)
                : null;
        }

        return new OperatorOrderOutcome(
            true, string.Empty, string.Empty, ItemStateChange: itemChange, Progression: transaction.Progression);
    }

    private static OperatorOrderOutcome Diverged()
    {
        return new OperatorOrderOutcome(
            false,
            "item_state_diverged",
            "The committed operator order diverged from the active simulation state.",
            ShouldDisconnect: true);
    }
}
