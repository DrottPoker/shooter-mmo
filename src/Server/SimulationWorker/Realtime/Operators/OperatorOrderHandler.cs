using Microsoft.Extensions.Logging;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Operators;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Realtime;

internal sealed record OperatorOrderCompleted(
    RealtimePeerContext PeerContext,
    ActiveSimulationSession Session,
    SimulationCharacterOrder Order,
    OperatorOrderOutcome Outcome)
    : RealtimeOperationResult(PeerContext);

// Carries out the operator orders that a heartbeat answer listed, such as gold from the control
// panel, on the authority lane of the character's connection, as the Admin menu's tools run. The
// player gets the changed balance, items, or progression and no answer, since the player asked for
// nothing. A character without a connection, such as a lingering body, and a synthetic bot are left
// alone: GameService carries their orders out once they leave the World.
// Loop-confined; the GameService call runs off the loop.
internal sealed class OperatorOrderHandler(
    OperatorOrderInbox inbox,
    OperatorOrderExecutor executor,
    RealtimePeerRegistry peers,
    RealtimePeerSender sender,
    CarryStateSynchronizer carrySync,
    RealtimeSessionTeardown teardown,
    OperationCompletionTargets targets,
    AuthorityOperationScheduler authorityScheduler,
    RealtimeOperationTracker operationTracker,
    RealtimeCompletionQueue completions,
    ProgressionReplicator progression,
    ICombatOperationGate combatGate,
    ILogger logger) : IRealtimeCompletionHandler
{
    // The orders that wait or run, that must ask again, and that are done but that a list read
    // before their commit can still name.
    private readonly Dictionary<Guid, Attempt> attempts = [];

    public void AddTickPhase(SimulationTickPhases phases)
    {
        phases.AddPeriodic(SimulationTickOrder.OperatorOrders, "operator orders", (in SimulationTick tick) => TakeOrders());
    }

    // False on a tick without a new list.
    public bool TakeOrders()
    {
        if (inbox.Take() is not { } listed)
        {
            return false;
        }

        var orders = listed.ToDictionary(order => order.OrderId);
        foreach (var (orderId, attempt) in attempts.ToArray())
        {
            if (attempt.State == AttemptState.Uncertain)
            {
                // The order may be done and no longer listed, and its answer still tells what changed.
                attempts.Remove(orderId);
                orders.TryAdd(orderId, attempt.Order);
            }
            else if (attempt.State == AttemptState.Done ? !orders.ContainsKey(orderId) : !peers.OwnsPeerId(attempt.Context))
            {
                // A connection that ended dropped the orders that waited in its lane.
                attempts.Remove(orderId);
            }
        }

        foreach (var order in orders.Values)
        {
            Start(order);
        }

        return true;
    }

    public void Complete(RealtimeOperationResult completion)
    {
        if (completion is OperatorOrderCompleted completed)
        {
            FinishOrder(completed);
        }
    }

    private void Start(SimulationCharacterOrder order)
    {
        if (attempts.ContainsKey(order.OrderId)
            || FindPlayer(order.SimulationSessionId) is not { } context
            || context.AuthorityOperationQueue.Count >= RealtimePeerContext.MaximumQueuedAuthorityOperations)
        {
            return;
        }

        attempts[order.OrderId] = new Attempt(order, context, AttemptState.Running);

        // Spent arrows commit first, so the order sees the item state GameService has.
        combatGate.BeforeClientOperation(context);
        authorityScheduler.Enqueue(context, new QueuedOperatorOrder(this, order));
    }

    private RealtimePeerContext? FindPlayer(Guid simulationSessionId)
    {
        foreach (var context in peers.Contexts)
        {
            if (context.Session is { IsSyntheticBot: false } session
                && session.SimulationSessionId == simulationSessionId
                && peers.TryGetBoundPlayer(context, out _))
            {
                return context;
            }
        }

        return null;
    }

    private void StartOrder(RealtimePeerContext context, ActiveSimulationSession session, SimulationCharacterOrder order)
    {
        combatGate.ClientOperationStarting(context, false);
        operationTracker.Track(RunAsync(context, session, order));
    }

    private async Task RunAsync(RealtimePeerContext context, ActiveSimulationSession session, SimulationCharacterOrder order)
    {
        OperatorOrderOutcome outcome;
        try
        {
            outcome = await executor.ExecuteAsync(session, order.OrderId, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "[SIMULATION] Unhandled error while carrying out operator order {OrderId} for simulation session {SimulationSessionId}.",
                order.OrderId,
                session.SimulationSessionId);
            outcome = new OperatorOrderOutcome(
                false, "operator_order_failed", "SimulationWorker could not carry out the order.", Uncertain: true);
        }

        completions.Post(this, new OperatorOrderCompleted(context, session, order, outcome));
    }

    // As an admin tool of the player ends, without a result message. A refused order is forgotten,
    // so it runs again only when GameService still lists it as open.
    private void FinishOrder(OperatorOrderCompleted completed)
    {
        var outcome = completed.Outcome;
        var order = completed.Order;
        if (outcome.Succeeded || outcome.Uncertain)
        {
            attempts[order.OrderId] = new Attempt(
                order, completed.Context, outcome.Succeeded ? AttemptState.Done : AttemptState.Uncertain);
        }
        else
        {
            attempts.Remove(order.OrderId);
            logger.LogWarning(
                "[SIMULATION] GameService refused operator order {OrderId} for simulation session {SimulationSessionId}: {Code}.",
                order.OrderId,
                completed.Session.SimulationSessionId,
                outcome.Code);
        }

        combatGate.ClientOperationFinished(completed.Session);
        var kept = outcome.Progression is { } change
            ? progression.Keep(completed.Session, change, RealtimeProgressionChangeReason.Admin)
            : null;
        authorityScheduler.Release(completed.Context);
        if (!targets.TryResolve(completed.Context, completed.Session, out var target))
        {
            progression.Announce(kept, null);
            return;
        }

        if (outcome.ShouldDisconnect)
        {
            teardown.EndForAuthorityFailure(target, outcome.Code, outcome.Message);
            return;
        }

        if (target.Owner is { } owner && outcome.ItemStateChange is not null)
        {
            sender.SendControl(owner, RealtimeProtocol.EncodeOwnerItemStateChanged(outcome.ItemStateChange));
        }

        progression.Announce(kept, target.Owner);
        carrySync.ApplyLatest(target.Entity);
        authorityScheduler.StartNext(completed.Context);
    }

    private enum AttemptState
    {
        Running,
        Uncertain,
        Done
    }

    private readonly record struct Attempt(
        SimulationCharacterOrder Order,
        RealtimePeerContext Context,
        AttemptState State);

    private sealed record QueuedOperatorOrder(OperatorOrderHandler Owner, SimulationCharacterOrder Order)
        : IRealtimeAuthorityOperation
    {
        public void Start(RealtimePeerContext context, PlayerSimulationEntity entity, PlayerMovementState state)
        {
            Owner.StartOrder(context, context.Session!, Order);
        }

        // A death cleared the lane, and the next list names the order again.
        public void Cancel(RealtimePeerContext context, string code, string message)
        {
            Owner.attempts.Remove(Order.OrderId);
        }
    }
}
