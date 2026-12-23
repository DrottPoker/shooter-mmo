using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Corpses;

public sealed class LiveMobCorpseInteractionService(
    LiveMobCorpseStore corpseStore,
    GameServiceClient gameServiceClient,
    CharacterItemStateStore itemStateStore)
{
    private const string ItemAlreadyLootedCode = "item_already_looted";

    public Task<SimulationCorpseInteractionResult> OpenAsync(
        ActiveSimulationSession session,
        RealtimeCorpseInteractionIntent intent,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(intent);
        cancellationToken.ThrowIfCancellationRequested();
        if (session.IsSyntheticBot)
        {
            return Task.FromResult(SimulationCorpseInteractionResult.Rejected(
                intent,
                "corpse_interaction_unavailable",
                "Synthetic development sessions cannot interact with live Mob corpses."));
        }

        if (corpseStore.TryGetActive(intent.CorpseId, out var owned)
            && owned is not null
            && !CorpseLootRights.CanLoot(owned, session.CharacterId))
        {
            return Task.FromResult(NotLootable(intent));
        }

        var snapshot = corpseStore.CreateSnapshot(intent.CorpseId);
        if (snapshot is not null
            && !string.Equals(snapshot.ShardId, session.ShardId, StringComparison.Ordinal))
        {
            return Task.FromResult(SimulationCorpseInteractionResult.Rejected(
                intent,
                "wrong_simulation_worker",
                "The live Mob corpse belongs to another Shard.",
                shouldCloseView: true));
        }

        return Task.FromResult(snapshot is null
            ? SimulationCorpseInteractionResult.Rejected(
                intent,
                "corpse_not_found",
                "The live Mob corpse is not active.",
                shouldCloseView: true)
            : SimulationCorpseInteractionResult.Opened(intent, snapshot));
    }

    public async Task<SimulationCorpseInteractionResult> MutateAsync(
        ActiveSimulationSession session,
        RealtimeCorpseInteractionIntent intent,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(intent);
        if (session.IsSyntheticBot)
        {
            return SimulationCorpseInteractionResult.Rejected(
                intent,
                "corpse_interaction_unavailable",
                "Synthetic development sessions cannot interact with live Mob corpses.");
        }

        if (intent.OperationKind == RealtimeCorpseInteractionKind.LootAll)
        {
            return await LootAllAsync(session, intent, cancellationToken);
        }

        // Live loot never swaps: the worker holds the corpse in memory and cannot take an item back.
        // It claims a whole item into an empty inventory or equipment slot, or tops up the stack
        // the client names there, which GameService accepts only when the two stacks merge.
        var toEquipment = intent.OperationKind == RealtimeCorpseInteractionKind.LootToEquipment;
        if (intent.OperationKind != RealtimeCorpseInteractionKind.LootItem && !toEquipment)
        {
            return SimulationCorpseInteractionResult.Rejected(
                intent,
                "live_mob_corpse_operation_unsupported",
                "Live Mob corpses support only whole-item loot claims.");
        }

        if (!corpseStore.TryGetLootEntry(
                intent.CorpseId,
                intent.ItemInstanceId,
                out var corpse,
                out var lootEntry)
            || corpse is null
            || lootEntry is null)
        {
            return SimulationCorpseInteractionResult.Rejected(
                intent,
                "corpse_not_found",
                "The live Mob corpse or loot entry is not active.",
                requiresCorpseRefresh: true,
                shouldCloseView: corpse is null);
        }

        if (!string.Equals(corpse.ShardId, session.ShardId, StringComparison.Ordinal))
        {
            return SimulationCorpseInteractionResult.Rejected(
                intent,
                "wrong_simulation_worker",
                "The live Mob corpse belongs to another Shard.",
                shouldCloseView: true);
        }

        if (!CorpseLootRights.CanLoot(corpse, session.CharacterId))
        {
            return NotLootable(intent);
        }

        if (intent.ExpectedCorpseRevision != corpse.Revision
            || intent.ExpectedItemRevision != 0)
        {
            return SimulationCorpseInteractionResult.Rejected(
                intent,
                "item_state_conflict",
                "The live Mob corpse state changed before the loot claim.",
                requiresCorpseRefresh: true,
                requiresInventoryRefresh: true);
        }

        if (intent.Quantity > 0
            || (!toEquipment
                && (intent.DestinationContainerId == Guid.Empty
                    || intent.ExpectedDestinationContainerRevision < 0
                    || intent.DestinationSlotIndex < 0)))
        {
            return SimulationCorpseInteractionResult.Rejected(
                intent,
                "live_mob_corpse_operation_unsupported",
                "Live Mob loot moves a whole item into one inventory or equipment slot.");
        }

        // The session object is the join-time snapshot; carry changes after the join
        // are only in the carry store, and GameService rejects any stale revision.
        if (!itemStateStore.TryGet(
                session.CharacterId,
                session.SimulationSessionId,
                out var currentCarryState))
        {
            return SimulationCorpseInteractionResult.Rejected(
                intent,
                "carry_state_missing",
                "The authoritative carry state is no longer active.",
                requiresInventoryRefresh: true);
        }

        var response = await gameServiceClient.GrantLiveMobLootAsync(
            session.SimulationSessionId,
            new SimulationMobLootGrantRequest(
                lootEntry.GrantId,
                session.AccountId,
                session.CharacterId,
                currentCarryState!.ItemStateRevision,
                session.WorkerId,
                session.WorkerRuntimeId,
                session.ShardId,
                session.SimulationSessionToken,
                corpse.CorpseId,
                corpse.SourceActorDefinitionId,
                lootEntry.DefinitionId,
                lootEntry.Quantity,
                toEquipment ? Guid.Empty : intent.DestinationContainerId,
                toEquipment ? 0 : intent.ExpectedDestinationContainerRevision,
                toEquipment ? -1 : intent.DestinationSlotIndex,
                toEquipment ? intent.EquipmentSlotId : null,
                intent.TargetItemInstanceId == Guid.Empty ? null : intent.TargetItemInstanceId,
                intent.TargetItemInstanceId == Guid.Empty ? null : intent.ExpectedTargetItemRevision,
                lootEntry.QuestId),
            cancellationToken);
        if (!response.Succeeded)
        {
            // The entry was already granted by an operation whose answer never came, so it only has
            // to leave the corpse: by a Loot all, or by a claim like this one. GameService keeps no
            // claim that it refused, so another request under the grant's id is one it committed.
            var error = response.Error!;
            if (error.Code is ItemAlreadyLootedCode or "item_operation_conflict")
            {
                corpseStore.CompleteClaim(corpse.CorpseId, lootEntry.LootEntryId, lootEntry.GrantId);
                error = error with { Code = ItemAlreadyLootedCode };
            }

            return FromError(intent, error);
        }

        var snapshot = corpseStore.CompleteClaim(
            corpse.CorpseId,
            lootEntry.LootEntryId,
            lootEntry.GrantId);
        return SimulationCorpseInteractionResult.Committed(
            intent,
            new CorpseMutationResponse(response.Value!, snapshot));
    }

    // GameService grants every entry that fits, whole, in one transaction and names the
    // grants that left the corpse, which all leave it here at once.
    private async Task<SimulationCorpseInteractionResult> LootAllAsync(
        ActiveSimulationSession session,
        RealtimeCorpseInteractionIntent intent,
        CancellationToken cancellationToken)
    {
        if (!corpseStore.TryGetActive(intent.CorpseId, out var corpse) || corpse is null)
        {
            return SimulationCorpseInteractionResult.Rejected(
                intent,
                "corpse_not_found",
                "The live Mob corpse is not active.",
                requiresCorpseRefresh: true,
                shouldCloseView: true);
        }

        if (!string.Equals(corpse.ShardId, session.ShardId, StringComparison.Ordinal))
        {
            return SimulationCorpseInteractionResult.Rejected(
                intent,
                "wrong_simulation_worker",
                "The live Mob corpse belongs to another Shard.",
                shouldCloseView: true);
        }

        if (!CorpseLootRights.CanLoot(corpse, session.CharacterId))
        {
            return NotLootable(intent);
        }

        if (intent.ExpectedCorpseRevision != corpse.Revision)
        {
            return SimulationCorpseInteractionResult.Rejected(
                intent,
                "item_state_conflict",
                "The live Mob corpse state changed before Loot all.",
                requiresCorpseRefresh: true,
                requiresInventoryRefresh: true);
        }

        if (!itemStateStore.TryGet(
                session.CharacterId,
                session.SimulationSessionId,
                out var currentCarryState))
        {
            return SimulationCorpseInteractionResult.Rejected(
                intent,
                "carry_state_missing",
                "The authoritative carry state is no longer active.",
                requiresInventoryRefresh: true);
        }

        var response = await gameServiceClient.GrantLiveMobLootAllAsync(
            session.SimulationSessionId,
            new SimulationMobLootAllRequest(
                intent.OperationId,
                session.AccountId,
                session.CharacterId,
                currentCarryState!.ItemStateRevision,
                session.WorkerId,
                session.WorkerRuntimeId,
                session.ShardId,
                session.SimulationSessionToken,
                corpse.CorpseId,
                corpse.SourceActorDefinitionId,
                corpse.Loot
                    .OrderBy(entry => entry.SlotIndex)
                    .Select(entry => new MobCorpseLootEntryRequest(
                        entry.GrantId,
                        entry.DefinitionId,
                        entry.Quantity,
                        entry.QuestId))
                    .ToArray()),
            cancellationToken);
        if (!response.Succeeded)
        {
            return FromError(intent, response.Error!);
        }

        var snapshot = corpseStore.CompleteClaims(corpse.CorpseId, response.Value!.GrantedGrantIds.ToHashSet());
        return SimulationCorpseInteractionResult.Committed(
            intent,
            new CorpseMutationResponse(response.Value.Transaction, snapshot));
    }

    // Only the player the Mob credited may see or take its loot.
    private static SimulationCorpseInteractionResult NotLootable(RealtimeCorpseInteractionIntent intent)
    {
        return SimulationCorpseInteractionResult.Rejected(
            intent,
            RealtimeCorpseViewClosureCodes.NotLootable,
            "Another player tagged this Mob, so only they may loot it.",
            shouldCloseView: true);
    }

    private static SimulationCorpseInteractionResult FromError(
        RealtimeCorpseInteractionIntent intent,
        SimulationWorkerErrorResponse error)
    {
        var requiresRefresh = GameServiceOutcome.IsUncertain(error.Code)
            || error.Code is ItemAlreadyLootedCode
                or "item_state_conflict"
            or "item_operation_conflict"
            or "item_slot_occupied"
            or "item_stack_limit_exceeded";
        return SimulationCorpseInteractionResult.Rejected(
            intent,
            error.Code,
            error.Message,
            requiresCorpseRefresh: requiresRefresh,
            requiresInventoryRefresh: true,
            shouldCloseView: error.Code is "corpse_not_found" or "wrong_simulation_worker",
            shouldDisconnect: GameServiceOutcome.EndsSession(error.Code) || GameServiceOutcome.EndsAccountSession(error.Code));
    }
}
