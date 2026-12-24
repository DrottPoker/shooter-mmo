using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Items.Transactions;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Items.Integration;

// Takes older copies of items out of a group whose database came back from an earlier moment. Each
// copy goes in a transaction of its own, which records it in the journal and keeps it in
// set_aside_items.
internal sealed class OlderItemCopies(
    NpgsqlDataSource dataSource,
    ICharacterLocks characterLocks,
    CharacterItemStateBootstrapper itemStates)
{
    // What lies in a bag that is taken comes to its character as a delivery of this kind.
    public const string DeliverySource = "set_aside_bag";

    // The state of an item with how often it moved, which its journal state leaves out.
    private const string KeptState = $"{ItemStateSql.State} || jsonb_build_object('moveCount', item.move_count)";

    // The bags come last, so nothing that goes too is delivered out of one first.
    private async Task<IReadOnlyList<Guid>> FindAsync(
        IReadOnlyCollection<ItemCopy> items,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<Guid>(new CommandDefinition(
            """
            select item.id
            from unnest(@ItemIds::uuid[], @MoveCounts::integer[], @HaveEnded::boolean[])
                as newer(id, move_count, has_ended)
            join item_instances item on item.id = newer.id
            where item.move_count < newer.move_count
               or (item.move_count = newer.move_count and newer.has_ended)
            group by item.id
            order by exists (select 1 from item_containers where bound_bag_item_instance_id = item.id), item.id;
            """,
            new
            {
                ItemIds = items.Select(item => item.ItemId).ToArray(),
                MoveCounts = items.Select(item => item.MoveCount).ToArray(),
                HaveEnded = items.Select(item => item.HasEnded).ToArray()
            },
            cancellationToken: cancellationToken))).AsList();
    }

    public async Task<int> SetAsideAsync(IReadOnlyCollection<ItemCopy> items, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        var count = 0;
        foreach (var itemId in await FindAsync(items, cancellationToken))
        {
            while (await SetAsideAsync(itemId, cancellationToken) is var taken)
            {
                if (taken is not null)
                {
                    count += taken.Value;
                    break;
                }
            }
        }

        return count;
    }

    // Null when the item lay somewhere else once it was locked. An item that is older once is older
    // for good, so its count is not compared again.
    private async Task<int?> SetAsideAsync(Guid itemId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        var found = await FindPlaceAsync(scope, itemId, cancellationToken);
        if (found is null)
        {
            return 0;
        }

        // The order in which every item operation locks: the character, its item state, then a
        // corpse, and then bags, containers and items.
        if (found.CharacterId is { } characterId)
        {
            await characterLocks.LockForUpdateAsync(scope, characterId, cancellationToken);
        }

        await connection.ExecuteAsync(new CommandDefinition(
            """
            select 1 from character_item_states where character_id = @CharacterId for update;
            select 1 from corpses where id = @CorpseId for update;
            """,
            found,
            transaction,
            cancellationToken: cancellationToken));
        var operationId = Guid.NewGuid();
        var session = new ItemTransactionSession(
            connection, transaction, operationId, ItemTransferKinds.SetAside, ItemTransactionActor.ForSystem());
        await new ItemMutationScopeLocks(session, operationsMetrics: null).LockMutationScopeAsync(
            [itemId],
            found.RecoveryStorageId is { } recoveryStorageId ? [recoveryStorageId] : [],
            cancellationToken);
        if (await FindPlaceAsync(scope, itemId, cancellationToken) != found)
        {
            return null;
        }

        var contents = found.BagContentsId is null
            ? []
            : (await connection.QueryAsync<Guid>(new CommandDefinition(
                """
                select id from item_instances
                where container_id = @BagContentsId
                order by container_slot_index, id;
                """,
                found,
                transaction,
                cancellationToken: cancellationToken))).ToArray();

        // What is in the bag stays with its owner, or in the corpse, because it may be the only copy.
        await RecordAsync(scope, operationId, found, itemId, contents, cancellationToken);
        if (found.CharacterId is not null && contents.Length > 0)
        {
            await DeliverAsync(scope, operationId, found, contents, cancellationToken);
        }

        await TakeAsync(scope, found, itemId, cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            $"""
            update item_operation_changes change
            set after_state = {ItemStateSql.State}
            from item_instances item
            where change.operation_id = @OperationId
              and item.id = change.item_instance_id;
            """,
            new { OperationId = operationId },
            transaction,
            cancellationToken: cancellationToken));
        if (found.CharacterId is { } owner)
        {
            await itemStates.RecomputeAsync(scope, owner, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return 1;
    }

    private static Task<Place?> FindPlaceAsync(
        PostgresTransactionScope scope,
        Guid itemId,
        CancellationToken cancellationToken)
    {
        return scope.Connection.QuerySingleOrDefaultAsync<Place>(new CommandDefinition(
            """
            with recursive held (container_id, character_id) as (
                select container_id, equipped_character_id
                from item_instances
                where id = @ItemId
                union
                select bag.container_id, bag.equipped_character_id
                from held
                join item_containers container on container.id = held.container_id
                join item_instances bag on bag.id = container.bound_bag_item_instance_id
            ), owner as (
                select coalesce(held.character_id, container.owner_character_id) as character_id
                from held
                left join item_containers container on container.id = held.container_id
                where coalesce(held.character_id, container.owner_character_id) is not null
            )
            select item.container_id as "ContainerId",
                   item.container_slot_index as "SlotIndex",
                   owner.character_id as "CharacterId",
                   state.recovery_storage_container_id as "RecoveryStorageId",
                   contents.id as "BagContentsId",
                   link.recovery_delivery_id as "DeliveryId",
                   (select section.corpse_id
                    from corpse_sections section
                    where section.container_id in (select container_id from held)
                    limit 1) as "CorpseId"
            from item_instances item
            left join owner on true
            left join character_item_states state on state.character_id = owner.character_id
            left join item_containers contents on contents.bound_bag_item_instance_id = item.id
            left join recovery_delivery_items link on link.item_instance_id = item.id
            where item.id = @ItemId;
            """,
            new { ItemId = itemId },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    // One committed operation with a change for the item that it takes and the ones that it moves,
    // which get their state afterwards.
    private static Task RecordAsync(
        PostgresTransactionScope scope,
        Guid operationId,
        Place place,
        Guid itemId,
        Guid[] contents,
        CancellationToken cancellationToken)
    {
        return scope.Connection.ExecuteAsync(new CommandDefinition(
            $"""
            insert into item_operations (
                operation_id, actor_character_id, operation_kind, request_hash, status, request_payload,
                result_payload, completed_at)
            values (
                @OperationId, @CharacterId, @Kind,
                encode(sha256(convert_to(@OperationId::uuid::text, 'UTF8')), 'hex'), 'committed',
                jsonb_build_object('itemId', @ItemId::uuid), '{EmptyResult}', now());

            insert into item_operation_changes (operation_id, change_index, item_instance_id, change_kind, before_state)
            select
                @OperationId::uuid,
                row_number() over (order by listed.position) - 1,
                item.id,
                case when item.id = @ItemId then @Kind else @MovedKind end,
                {ItemStateSql.State}
            from unnest(@Changed::uuid[]) with ordinality as listed(id, position)
            join item_instances item on item.id = listed.id;

            insert into set_aside_items (
                id, item_instance_id, move_count, definition_id, quantity, character_id, corpse_id, state, operation_id)
            select
                gen_random_uuid(), item.id, item.move_count, item.definition_id, item.quantity, @CharacterId, @CorpseId,
                {KeptState}, @OperationId
            from item_instances item
            where item.id = @ItemId;
            """,
            new
            {
                OperationId = operationId,
                place.CharacterId,
                place.CorpseId,
                Kind = ItemTransferKinds.SetAside,
                MovedKind = DeliverySource,
                ItemId = itemId,
                Changed = new[] { itemId }.Concat(contents).ToArray()
            },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    private static Task DeliverAsync(
        PostgresTransactionScope scope,
        Guid operationId,
        Place place,
        Guid[] contents,
        CancellationToken cancellationToken)
    {
        return scope.Connection.ExecuteAsync(new CommandDefinition(
            """
            insert into recovery_deliveries (
                id, character_id, recovery_storage_container_id, source_kind, source_event_id, available_at)
            values (@OperationId, @CharacterId, @RecoveryStorageId, @SourceKind, @OperationId::uuid::text, now());

            with listed as (
                select listed.id,
                       (listed.position - 1)::integer as item_order,
                       (listed.position - 1)::integer + (
                           select coalesce(max(slot_index) + 1, 0)
                           from item_container_slots
                           where container_id = @RecoveryStorageId) as slot_index
                from unnest(@Contents::uuid[]) with ordinality as listed(id, position)
            ), slots as (
                insert into item_container_slots (container_id, slot_index, slot_kind)
                select @RecoveryStorageId, slot_index, 'general' from listed
            ), links as (
                insert into recovery_delivery_items (recovery_delivery_id, item_instance_id, item_order)
                select @OperationId, id, item_order from listed
            )
            update item_instances item
            set container_id = @RecoveryStorageId,
                container_slot_index = listed.slot_index,
                revision = item.revision + 1,
                updated_at = now()
            from listed
            where item.id = listed.id;
            """,
            new
            {
                OperationId = operationId,
                place.CharacterId,
                place.RecoveryStorageId,
                SourceKind = DeliverySource,
                Contents = contents
            },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    // Deletes the item. A corpse keeps a section for its bag, with what was in it. A delivery without
    // items goes, and everyone who asked about the character or the containers before has to ask again.
    private static Task TakeAsync(
        PostgresTransactionScope scope,
        Place place,
        Guid itemId,
        CancellationToken cancellationToken)
    {
        return scope.Connection.ExecuteAsync(new CommandDefinition(
            """
            insert into item_containers (id, container_type, slot_capacity, lifecycle)
            select @SectionId, 'corpse_bag_contents', bag.slot_capacity, 'active'
            from corpse_sections section
            join item_containers bag on bag.id = section.container_id
            where section.container_id = @BagContentsId;

            insert into item_container_slots (container_id, slot_index, slot_kind)
            select section.id, slot.slot_index, slot.slot_kind
            from item_containers section
            join item_container_slots slot on slot.container_id = @BagContentsId
            where section.id = @SectionId;

            insert into item_container_slot_tags (container_id, slot_index, tag_id)
            select section.id, tag.slot_index, tag.tag_id
            from item_containers section
            join item_container_slot_tags tag on tag.container_id = @BagContentsId
            where section.id = @SectionId;

            update item_instances
            set container_id = @SectionId, revision = revision + 1, updated_at = now()
            where container_id = @BagContentsId;

            update corpse_sections set container_id = @SectionId where container_id = @BagContentsId;

            delete from item_instances where id = @ItemId;

            delete from item_container_slots
            where container_id = @RecoveryStorageId
              and container_id = @ContainerId
              and slot_index = @SlotIndex;

            delete from recovery_deliveries delivery
            where delivery.id = @DeliveryId
              and delivery.claimed_at is null
              and not exists (
                  select 1 from recovery_delivery_items link where link.recovery_delivery_id = delivery.id);

            update item_containers
            set revision = revision + 1, updated_at = now()
            where id = any(array[@ContainerId, @RecoveryStorageId]::uuid[]);

            update character_item_states
            set revision = revision + 1, updated_at = now()
            where character_id = @CharacterId;

            update corpses set revision = revision + 1 where id = @CorpseId;
            """,
            new
            {
                place.BagContentsId,
                place.RecoveryStorageId,
                place.ContainerId,
                place.SlotIndex,
                place.DeliveryId,
                place.CharacterId,
                place.CorpseId,
                SectionId = Guid.NewGuid(),
                ItemId = itemId
            },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    // Nobody asks for the result of the operation.
    private const string EmptyResult = "{}";

    // Where an item lies: with a character, also in one of its bags, or in a corpse.
    private sealed record Place(
        Guid? ContainerId,
        int? SlotIndex,
        Guid? CharacterId,
        Guid? RecoveryStorageId,
        Guid? BagContentsId,
        Guid? DeliveryId,
        Guid? CorpseId);
}
