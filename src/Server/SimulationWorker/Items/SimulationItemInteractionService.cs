using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Items;

// Forwards one realtime item operation to GameService with the item service access that
// the realtime loop evaluated when the operation started.
public sealed class SimulationItemInteractionService(GameServiceClient gameServiceClient, TimeProvider? timeProvider = null)
{
    // The use of a consumable predicts nothing and gives its effect only on a commit, so an answer
    // that may hide a commit, a timeout, a lost connection, or a server error, asks again with the
    // same operation id, whose stored result GameService replays. After such an answer, a rollback
    // for concurrent database work, such as a lock timeout while the first attempt still commits,
    // asks again too, as it says nothing of whether the first attempt committed. Three attempts in
    // all, half a second apart, the first step of the arrow batches' backoff.
    public const int MaximumUseAttempts = 3;
    public static readonly TimeSpan UseRetryDelay = TimeSpan.FromMilliseconds(500);

    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;

    public async Task<SimulationItemInteractionResult> ExecuteAsync(
        ActiveSimulationSession session,
        RealtimeItemOperationIntent intent,
        ItemInteractionAccess access,
        CancellationToken cancellationToken,
        long? expectedCharacterRevision = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(intent);
        ArgumentNullException.ThrowIfNull(access);

        if (session.IsSyntheticBot)
        {
            return SimulationItemInteractionResult.Rejected(
                intent,
                "item_operation_unavailable",
                "Synthetic development sessions cannot mutate durable item state.");
        }

        // The realtime loop forwards an intent whose revision only the worker's own arrow
        // batches advanced with the newest revision.
        var request = CreateRequest(session, intent, access) with
        {
            ExpectedCharacterRevision = expectedCharacterRevision ?? intent.ExpectedCharacterRevision
        };
        var attempts = 0;
        var earlierUncertain = false;
        GameServiceResult<SimulationItemTransactionResponse> result;
        while (true)
        {
            attempts++;
            result = await gameServiceClient.MutateSimulationItemsAsync(
                session.SimulationSessionId,
                request,
                cancellationToken);
            if (!AsksAgain(intent, result, attempts, earlierUncertain))
            {
                break;
            }

            earlierUncertain |= GameServiceOutcome.MayHaveCommitted(result.Error!.Code, result.StatusCode);
            await Task.Delay(UseRetryDelay, time, cancellationToken);
        }

        if (result.Succeeded)
        {
            return SimulationItemInteractionResult.Committed(intent, result.Value!) with { Attempts = attempts };
        }

        var error = result.Error!;
        var uncertain = IsUncertain(error.Code, result.StatusCode, earlierUncertain);
        return SimulationItemInteractionResult.Rejected(
            intent,
            error.Code,
            error.Message,
            uncertain || RequiresInventoryRefresh(error.Code),
            GameServiceOutcome.EndsItemSession(error.Code) || GameServiceOutcome.EndsAccountSession(error.Code)) with
        {
            Attempts = attempts,
            Uncertain = uncertain
        };
    }

    // Only a use asks again: while an answer may hide a commit, and after such an answer also on
    // a rollback.
    private static bool AsksAgain(
        RealtimeItemOperationIntent intent,
        GameServiceResult<SimulationItemTransactionResponse> result,
        int attempts,
        bool earlierUncertain)
    {
        return intent.OperationKind == RealtimeItemOperationKind.Use
            && attempts < MaximumUseAttempts
            && !result.Succeeded
            && IsUncertain(result.Error!.Code, result.StatusCode, earlierUncertain);
    }

    // Whether a failed answer leaves the outcome unknown: it may hide a commit itself, or it is a
    // rollback after an earlier attempt whose answer may have hidden one, which may have committed
    // since.
    private static bool IsUncertain(string code, int statusCode, bool earlierUncertain)
    {
        return GameServiceOutcome.MayHaveCommitted(code, statusCode)
            || (earlierUncertain && GameServiceOutcome.IsRolledBack(code));
    }

    private static SimulationItemOperationRequest CreateRequest(
        ActiveSimulationSession session,
        RealtimeItemOperationIntent intent,
        ItemInteractionAccess access)
    {
        var operationKind = ToOperationKind(intent.OperationKind);
        int? destinationSlotIndex = intent.DestinationSlotIndex < 0
            ? null
            : intent.DestinationSlotIndex;
        var items = intent.OperationKind == RealtimeItemOperationKind.ClaimRecoveryDelivery
            ? intent.Items
                .Select(item => new SimulationItemRevisionExpectation(
                    item.ItemInstanceId,
                    item.Revision))
                .ToArray()
            : null;

        return new SimulationItemOperationRequest(
            intent.OperationId,
            session.AccountId,
            session.CharacterId,
            session.WorkerId,
            session.WorkerRuntimeId,
            session.ShardId,
            session.SimulationSessionToken,
            new SimulationItemAccessRequest(
                access.Bank,
                access.RecoveryStorage,
                false),
            operationKind,
            intent.ExpectedCharacterRevision,
            intent.ItemInstanceId == Guid.Empty ? null : intent.ItemInstanceId,
            intent.ItemInstanceId == Guid.Empty ? null : intent.ExpectedItemRevision,
            intent.TargetItemInstanceId == Guid.Empty ? null : intent.TargetItemInstanceId,
            intent.TargetItemInstanceId == Guid.Empty
                ? null
                : intent.ExpectedTargetItemRevision,
            intent.DestinationContainerId == Guid.Empty
                ? null
                : intent.DestinationContainerId,
            destinationSlotIndex,
            intent.Quantity <= 0 ? null : intent.Quantity,
            string.IsNullOrWhiteSpace(intent.EquipmentSlotId)
                ? null
                : intent.EquipmentSlotId,
            intent.RecoveryDeliveryId == Guid.Empty ? null : intent.RecoveryDeliveryId,
            intent.RecoveryDeliveryId == Guid.Empty
                ? null
                : intent.ExpectedRecoveryDeliveryRevision,
            items,
            DefinitionId: intent.OperationKind == RealtimeItemOperationKind.Use
                ? intent.DefinitionId
                : null);
    }

    private static string ToOperationKind(RealtimeItemOperationKind operationKind)
    {
        return operationKind switch
        {
            RealtimeItemOperationKind.Relocate => "relocate",
            RealtimeItemOperationKind.Equip => "equip",
            RealtimeItemOperationKind.Unequip => "unequip",
            RealtimeItemOperationKind.SplitStack => "split_stack",
            RealtimeItemOperationKind.MergeStacks => "merge_stacks",
            RealtimeItemOperationKind.SwapContainerItems => "swap_container_items",
            RealtimeItemOperationKind.Destroy => "destroy",
            RealtimeItemOperationKind.ClaimRecoveryDelivery => "claim_recovery_delivery",
            RealtimeItemOperationKind.Use => "consume_carried_item",
            _ => throw new ArgumentOutOfRangeException(
                nameof(operationKind),
                operationKind,
                "Unsupported realtime item operation kind.")
        };
    }

    // A refusal whose code says the client's inventory is stale; an uncertain outcome asks for the
    // reload as well, whatever its code.
    private static bool RequiresInventoryRefresh(string code)
    {
        return code is "item_state_conflict"
            or "item_operation_conflict"
            or "item_quantity_changed"
            or "bag_state_changed"
            or "item_not_found"
            or "item_not_owned"
            or "item_not_carried";
    }
}

public sealed record SimulationItemInteractionResult(
    RealtimeItemOperationIntent Intent,
    SimulationItemTransactionResponse? Transaction,
    SimulationWorkerErrorResponse? Error,
    bool RequiresInventoryRefresh,
    bool ShouldDisconnect)
{
    public bool Succeeded => Transaction is not null && Error is null;

    // The calls to GameService that the operation took; a use asks again after an uncertain answer.
    public int Attempts { get; init; } = 1;

    // The last answer may hide a commit, such as a timeout, or is a rollback after an answer that
    // may have hidden one, so the outcome is unknown.
    public bool Uncertain { get; init; }

    public static SimulationItemInteractionResult Committed(
        RealtimeItemOperationIntent intent,
        SimulationItemTransactionResponse transaction)
    {
        return new SimulationItemInteractionResult(
            intent,
            transaction,
            null,
            false,
            false);
    }

    public static SimulationItemInteractionResult Rejected(
        RealtimeItemOperationIntent intent,
        string code,
        string message,
        bool requiresInventoryRefresh = false,
        bool shouldDisconnect = false)
    {
        return new SimulationItemInteractionResult(
            intent,
            null,
            new SimulationWorkerErrorResponse(code, message),
            requiresInventoryRefresh,
            shouldDisconnect);
    }
}
