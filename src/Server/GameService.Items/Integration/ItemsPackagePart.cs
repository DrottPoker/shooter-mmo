using Dapper;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Items.Transactions;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Items.Integration;

// The items of a character with everything that holds them: inventory, bank, Recovery Storage and
// the bags. What lies in a corpse belongs to its Shard and stays there, like the history of what
// happened in the group.
internal sealed class ItemsPackagePart(CharacterItemStateBootstrapper itemStates) : ICharacterPackagePart
{
    // The containers of the character and those of its bags, wherever a bag lies.
    private const string Containers = """
        with recursive held (id) as (
            select id from item_containers where owner_character_id = @CharacterId
            union
            select content.id
            from item_instances worn
            join item_containers content on content.bound_bag_item_instance_id = worn.id
            where worn.equipped_character_id = @CharacterId
            union
            select content.id
            from held
            join item_instances bag on bag.container_id = held.id
            join item_containers content on content.bound_bag_item_instance_id = bag.id
        )
        """;

    // Each list of ids is an array, so every condition is an indexed lookup however large the
    // tables are.
    private const string ContainerIds = $"any(array({Containers} select id from held))";

    private const string ItemIds = $"""
        any(array({Containers}
            select id from item_instances where equipped_character_id = @CharacterId
            union all
            select item.id from held join item_instances item on item.container_id = held.id))
        """;

    // What a package needs of a catalog.
    private const string Needed = "unnest(@Ids::text[], @Fingerprints::text[]) as needed(id, fingerprint)";

    private const string SettingsFingerprint =
        "concat_ws('/', base_carry_capacity, permanent_inventory_slot_count, bank_slot_count)";

    private const string DeliveryIds =
        "any(array(select id from recovery_deliveries where character_id = @CharacterId))";

    public IReadOnlyList<PackedTable> Tables { get; } =
    [
        new("item_containers",
            ["id"],
            [
                "id", "container_type", "owner_character_id", "bound_bag_item_instance_id", "slot_capacity",
                "revision", "lifecycle", "created_at", "updated_at"
            ],
            $"id = {ContainerIds}"),
        new("item_container_slots",
            ["container_id", "slot_index"],
            ["container_id", "slot_index", "slot_kind", "equipment_slot_id"],
            $"container_id = {ContainerIds}"),
        new("item_container_slot_tags",
            ["container_id", "slot_index", "tag_id"],
            ["container_id", "slot_index", "tag_id"],
            $"container_id = {ContainerIds}"),
        new("item_instances",
            ["id"],
            [
                "id", "definition_id", "quantity", "revision", "container_id", "container_slot_index",
                "equipped_character_id", "equipment_slot_id", "created_at", "updated_at", "move_count"
            ],
            $"id = {ItemIds}")
        {
            OnArrival = new Dictionary<string, string> { ["move_count"] = "packed.move_count + 1" }
        },
        new("item_instance_policies",
            ["id"],
            [
                "id", "item_instance_id", "policy_kind", "status", "source_kind", "source_id", "revision",
                "created_at", "consumed_at", "removed_at"
            ],
            $"item_instance_id = {ItemIds}"),
        new("recovery_deliveries",
            ["id"],
            [
                "id", "character_id", "recovery_storage_container_id", "source_kind", "source_event_id", "revision",
                "created_at", "available_at", "expires_at", "claimed_at"
            ],
            "character_id = @CharacterId"),
        new("recovery_delivery_items",
            ["recovery_delivery_id", "item_instance_id"],
            ["recovery_delivery_id", "item_instance_id", "item_order"],
            $"recovery_delivery_id = {DeliveryIds}"),

        // A request from before the move names a revision that the character no longer has.
        new("character_item_states",
            ["character_id"],
            [
                "character_id", "revision", "carried_weight", "base_carry_capacity", "carry_capacity",
                "permanent_inventory_container_id", "bank_container_id", "recovery_storage_container_id",
                "created_at", "updated_at"
            ],
            "character_id = @CharacterId")
        {
            OnArrival = new Dictionary<string, string> { ["revision"] = "packed.revision + 1" }
        }
    ];

    public IReadOnlyList<PackedCatalog> Catalogs { get; } =
    [
        new(ItemPackageCatalogs.Definitions,
            $"""
            select definition.id as "Id", definition.structural_fingerprint as "Fingerprint"
            from item_definitions definition
            where definition.id in (select definition_id from item_instances where id = {ItemIds});
            """,
            $"""
            select definition.id
            from {Needed}
            join item_definitions definition on definition.id = needed.id
            where definition.is_active and definition.structural_fingerprint = needed.fingerprint;
            """),

        // How much the character has in the slot, which must fit.
        new(ItemPackageCatalogs.EquipmentSlots,
            """
            select equipment_slot_id as "Id", quantity::text as "Fingerprint"
            from item_instances
            where equipped_character_id = @CharacterId;
            """,
            $"""
            select slot.id
            from {Needed}
            join equipment_slots slot on slot.id = needed.id
            where slot.is_active and slot.maximum_quantity >= needed.fingerprint::integer;
            """),

        // The sizes that every character of a group has.
        new(ItemPackageCatalogs.CharacterSettings,
            $"""
            select id as "Id", {SettingsFingerprint} as "Fingerprint"
            from item_system_settings
            where exists (select 1 from character_item_states where character_id = @CharacterId);
            """,
            $"""
            select settings.id
            from {Needed}
            join item_system_settings settings on settings.id = needed.id
            where {SettingsFingerprint} = needed.fingerprint;
            """)
    ];

    public Task OnSealingAsync(
        PostgresTransactionScope scope,
        MovingCharacter character,
        CancellationToken cancellationToken)
    {
        return RecordAsync(scope, character, ItemTransferKinds.Out, "before_state", cancellationToken);
    }

    // The weights and the capacity come from the catalog of this group, which can have been updated
    // while the character was on its way.
    public async Task OnUnpackedAsync(
        PostgresTransactionScope scope,
        MovingCharacter character,
        CancellationToken cancellationToken)
    {
        await itemStates.RecomputeAsync(scope, character.CharacterId, cancellationToken);
        await RecordAsync(scope, character, ItemTransferKinds.In, "after_state", cancellationToken);
    }

    // One committed operation with the id of the move and a change for every item, in the form that
    // ItemChangeJournal writes.
    private static async Task RecordAsync(
        PostgresTransactionScope scope,
        MovingCharacter character,
        string kind,
        string stateColumn,
        CancellationToken cancellationToken)
    {
        await scope.Connection.ExecuteAsync(new CommandDefinition(
            $"""
            insert into item_operations (
                operation_id, actor_account_id, actor_character_id, operation_kind, request_hash, status,
                request_payload, result_payload, completed_at)
            values (
                @MoveId, @AccountId, @CharacterId, @Kind, encode(sha256(convert_to(@MoveId::uuid::text, 'UTF8')), 'hex'),
                'committed', jsonb_build_object('characterId', @CharacterId::uuid), '{EmptyResult}', now());

            insert into item_operation_changes (operation_id, change_index, item_instance_id, change_kind, {stateColumn})
            select
                @MoveId::uuid,
                row_number() over (order by item.id) - 1,
                item.id,
                @Kind,
                jsonb_build_object(
                    'itemInstanceId', item.id,
                    'definitionId', item.definition_id,
                    'quantity', item.quantity,
                    'revision', item.revision,
                    'containerId', item.container_id,
                    'containerSlotIndex', item.container_slot_index,
                    'equippedCharacterId', item.equipped_character_id,
                    'equipmentSlotId', item.equipment_slot_id,
                    'policies', (
                        select coalesce(
                            jsonb_agg(
                                jsonb_build_object(
                                    'policyKind', policy.policy_kind,
                                    'status', policy.status,
                                    'sourceKind', policy.source_kind,
                                    'sourceId', policy.source_id,
                                    'revision', policy.revision)
                                order by policy.created_at, policy.id),
                            '[]')
                        from item_instance_policies policy
                        where policy.item_instance_id = item.id))
            from item_instances item
            where item.id = {ItemIds};
            """,
            new { character.MoveId, character.AccountId, character.CharacterId, Kind = kind },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }

    // Nobody asks for the result of a transfer.
    private const string EmptyResult = "{}";
}
