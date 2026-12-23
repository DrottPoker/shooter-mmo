using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.WorldData.Items;
using static Mmorpg.GameService.Items.ItemTransactionRejection;

namespace Mmorpg.GameService.Items.Transactions;

// Kernel-owned finalization of a successful handler: the handler's pending writes, container
// revisions, carry weight and the hard cap, character revisions, result item revisions, and
// audit rows, in this order, and the result with the journal's sections. It fails a transaction
// whose handler recorded no audit change. The hard cap check, which needs the new weight and
// comes before the character revisions, separates its two round trips.
internal sealed class ItemTransactionFinalizer(
    ItemTransactionSession session,
    ItemChangeJournal journal)
{
    // The changed items and the contents of a changed Bag in the Bag slot. Each branch is an
    // indexed lookup; an OR with a subquery scans every item.
    private const string ReportedItemsSql =
        """
        with reported as (
            select id
            from item_instances
            where id = any(@ItemIds)
            union
            select contents.id
            from item_instances bag
            join item_containers container
              on container.bound_bag_item_instance_id = bag.id
             and container.container_type = 'bag_contents'
            join item_instances contents on contents.container_id = container.id
            where bag.id = any(@ItemIds)
              and bag.equipment_slot_id = @BagSlot
        )
        """;

    // Bounds the stored result; no realtime change message carries more items anyway.
    private const int MaximumReportedItemChanges = 32;

    private PostgresBatch Writes => session.Writes;

    private Guid OperationId => session.OperationId;

    private string OperationKind => session.OperationKind;

    // The audit rows go into the completion batch unsent, so they travel with the operation's
    // completion, which the kernel adds to it.
    public async Task<ItemTransactionResult> FinalizeAsync(
        PostgresBatch completion,
        CancellationToken cancellationToken)
    {
        if (!journal.HasAuditChanges)
        {
            throw new InvalidOperationException(
                $"Item operation '{OperationKind}' produced no audit changes.");
        }

        var containerRevisions = AddContainerRevisions();
        var characterIds = journal.TouchedCharacterIds.Order().ToArray();
        var calculated = characterIds.Length == 0
            ? null
            : CarryStateCalculator.AddCalculate(Writes, characterIds);
        await Writes.ExecuteAsync(cancellationToken);
        var carryStates = calculated is null ? null : EnsureAllowed(characterIds, calculated);

        var results = new PostgresBatch(session.Scope);
        var characterRevisions = characterIds
            .Select(characterId => AddCharacterRevision(results, characterId, carryStates![characterId]))
            .ToArray();
        // The changes patch a character's inventory, so an operation without a character reports none.
        var changedItemCount = characterIds.Length == 0 ? null : (int?)journal.ChangedItemIds.Count;
        var itemChanges = changedItemCount is > 0 and <= MaximumReportedItemChanges
            ? AddItemChanges(results)
            : null;
        var itemRevisions = AddResultItemRevisions(results);
        await results.ExecuteAsync(cancellationToken);

        var auditChanges = journal.BuildAuditChanges();
        for (var index = 0; index < auditChanges.Count; index++)
        {
            var change = auditChanges[index];
            completion.Execute(
                """
                insert into item_operation_changes (
                    operation_id,
                    change_index,
                    item_instance_id,
                    change_kind,
                    before_state,
                    after_state)
                values (
                    @OperationId,
                    @ChangeIndex,
                    @ItemInstanceId,
                    @ChangeKind,
                    cast(@BeforeState as jsonb),
                    cast(@AfterState as jsonb));
                """,
                new
                {
                    OperationId,
                    ChangeIndex = index,
                    change.ItemInstanceId,
                    change.ChangeKind,
                    change.BeforeState,
                    change.AfterState
                });
        }

        return new ItemTransactionResult(
            OperationId,
            OperationKind,
            true,
            null,
            characterRevisions.Select(revision => revision.Value).ToArray(),
            containerRevisions?.Value ?? [],
            itemRevisions?.Value ?? [],
            journal.RecoveryDeliveryIds.Order().ToArray(),
            changedItemCount == 0 ? [] : itemChanges?.Value)
        {
            Sections = journal.BuildSections()
        };
    }

    // The read follows the update in the same round trip and sees the new revisions.
    private PostgresBatchResult<IReadOnlyList<ItemTransactionContainerRevision>>? AddContainerRevisions()
    {
        var containerIds = journal.TouchedContainerIds.Order().ToArray();
        if (containerIds.Length == 0)
        {
            return null;
        }

        Writes.Execute(
            """
            update item_containers
            set revision = revision + 1,
                updated_at = now()
            where id = any(@ContainerIds);
            """,
            new { ContainerIds = containerIds });
        return Writes.Query<ItemTransactionContainerRevision>(
            """
            select
                id as "ContainerId",
                revision as "Revision"
            from item_containers
            where id = any(@ContainerIds)
            order by id;
            """,
            new { ContainerIds = containerIds });
    }

    // The new carry state of every touched character, when the hard cap allows each of them.
    private IReadOnlyDictionary<Guid, CalculatedCarryState> EnsureAllowed(
        IReadOnlyList<Guid> characterIds,
        PostgresBatchResult<IReadOnlyDictionary<Guid, CalculatedCarryState>> calculated)
    {
        IReadOnlyDictionary<Guid, CalculatedCarryState> states;
        try
        {
            states = calculated.Value;
        }
        catch (OverflowException)
        {
            Reject(
                ItemTransactionErrorCodes.CarryWeightLimitExceeded,
                "The operation would overflow authoritative carry-weight arithmetic.");
            throw;
        }

        foreach (var characterId in characterIds)
        {
            var carry = states[characterId];
            if (!journal.AllowsInvoluntaryHardCapOverflow
                && !EncumbranceRules.IsAllowedVoluntaryTransition(
                    carry.PreviousCarriedWeight,
                    carry.PreviousCarryCapacity,
                    carry.CarriedWeight,
                    carry.CarryCapacity))
            {
                Reject(
                    ItemTransactionErrorCodes.CarryWeightLimitExceeded,
                    "The operation would exceed the character carry-weight hard cap.");
            }
        }

        return states;
    }

    private static PostgresBatchResult<ItemTransactionCharacterRevision> AddCharacterRevision(
        PostgresBatch batch,
        Guid characterId,
        CalculatedCarryState carry)
    {
        return batch
            .QuerySingleOrDefault<CharacterCarryResult>(
                $"""
                update character_item_states
                set revision = revision + 1,
                    carried_weight = @CarriedWeight,
                    carry_capacity = @CarryCapacity,
                    updated_at = now()
                where character_id = @CharacterId
                returning
                    revision as "Revision",
                    carried_weight as "CarriedWeight",
                    carry_capacity as "CarryCapacity",
                    {CharactersSql.CurrencyOf("character_item_states.character_id")} as "Currency";
                """,
                new
                {
                    CharacterId = characterId,
                    carry.CarriedWeight,
                    carry.CarryCapacity
                })
            .Select(state => state is null
                ? throw new InvalidOperationException($"Character '{characterId}' has no item state.")
                : new ItemTransactionCharacterRevision(
                    characterId,
                    state.Revision,
                    state.CarriedWeight,
                    state.CarryCapacity,
                    state.Currency));
    }

    private PostgresBatchResult<IReadOnlyList<ItemTransactionItemRevision>>? AddResultItemRevisions(
        PostgresBatch batch)
    {
        return journal.ResultItemIds.Count == 0
            ? null
            : batch.Query<ItemTransactionItemRevision>(
                """
                select
                    id as "ItemInstanceId",
                    revision as "Revision"
                from item_instances
                where id = any(@ItemIds)
                order by id;
                """,
                new { ItemIds = journal.ResultItemIds.Order().ToArray() });
    }

    // The final state of every changed item, so the simulation client can patch its
    // inventory, and of every item inside a changed Bag that sits in the Bag slot, whose
    // contents the client only sees once the Bag is equipped. A transaction above the limit
    // reports none, and the client refreshes.
    private PostgresBatchResult<IReadOnlyList<ItemTransactionItemChange>?> AddItemChanges(PostgresBatch batch)
    {
        var changedIds = journal.ChangedItemIds.Order().ToArray();
        var parameters = new { ItemIds = changedIds, BagSlot = ItemEquipmentSlotIds.Bag };
        var items = batch.Query<ChangedItemRow>(
            $"""
            {ReportedItemsSql}
            select
                item.id as "ItemInstanceId",
                item.definition_id as "DefinitionId",
                item.quantity as "Quantity",
                item.revision as "Revision",
                item.container_id as "ContainerId",
                item.container_slot_index as "ContainerSlotIndex",
                item.equipped_character_id as "EquippedCharacterId",
                item.equipment_slot_id as "EquipmentSlotId",
                contents.id as "BagContentsContainerId",
                contents.revision as "BagContentsRevision"
            from item_instances item
            join reported on reported.id = item.id
            left join item_containers contents
              on contents.bound_bag_item_instance_id = item.id
             and contents.container_type = 'bag_contents'
             and item.equipment_slot_id = @BagSlot;
            """,
            parameters);
        var policies = batch.Query<ChangedItemPolicyRow>(
            $"""
            {ReportedItemsSql}
            select
                policy.item_instance_id as "ItemInstanceId",
                policy.policy_kind as "PolicyKind",
                policy.status as "Status",
                policy.source_kind as "SourceKind"
            from item_instance_policies policy
            join reported on reported.id = policy.item_instance_id
            where policy.status = 'active'
            order by policy.item_instance_id, policy.policy_kind;
            """,
            parameters);
        return PostgresBatchResult.Combine(
            items,
            policies,
            (itemRows, policyRows) => BuildItemChanges(changedIds, itemRows, policyRows));
    }

    private static IReadOnlyList<ItemTransactionItemChange>? BuildItemChanges(
        Guid[] changedIds,
        IReadOnlyList<ChangedItemRow> itemRows,
        IReadOnlyList<ChangedItemPolicyRow> policyRows)
    {
        var items = itemRows.ToDictionary(row => row.ItemInstanceId);
        var policies = policyRows.ToLookup(row => row.ItemInstanceId);
        var itemIds = changedIds.Union(items.Keys).Order().ToArray();
        if (itemIds.Length > MaximumReportedItemChanges)
        {
            return null;
        }

        return itemIds
            .Select(itemId => items.TryGetValue(itemId, out var item)
                ? new ItemTransactionItemChange(
                    itemId,
                    false,
                    item.DefinitionId,
                    item.Quantity,
                    item.Revision,
                    item.ContainerId,
                    item.ContainerSlotIndex,
                    item.EquippedCharacterId,
                    item.EquipmentSlotId,
                    policies[itemId]
                        .Select(policy => new ItemPolicySummaryResponse(
                            policy.PolicyKind,
                            policy.Status,
                            ItemPolicySourceKinds.ToProtectionSource(policy.SourceKind)))
                        .ToArray(),
                    item.BagContentsContainerId,
                    item.BagContentsRevision)
                : new ItemTransactionItemChange(itemId, true, null, 0, 0, null, null, null, null, []))
            .ToArray();
    }

    private sealed class CharacterCarryResult
    {
        public long Revision { get; set; }

        public long CarriedWeight { get; set; }

        public long CarryCapacity { get; set; }

        public long Currency { get; set; }
    }

    private sealed class ChangedItemRow
    {
        public Guid ItemInstanceId { get; set; }

        public string DefinitionId { get; set; } = string.Empty;

        public int Quantity { get; set; }

        public long Revision { get; set; }

        public Guid? ContainerId { get; set; }

        public int? ContainerSlotIndex { get; set; }

        public Guid? EquippedCharacterId { get; set; }

        public string? EquipmentSlotId { get; set; }

        public Guid? BagContentsContainerId { get; set; }

        public long? BagContentsRevision { get; set; }
    }

    private sealed class ChangedItemPolicyRow
    {
        public Guid ItemInstanceId { get; set; }

        public string PolicyKind { get; set; } = string.Empty;

        public string Status { get; set; } = string.Empty;

        public string SourceKind { get; set; } = string.Empty;
    }
}
