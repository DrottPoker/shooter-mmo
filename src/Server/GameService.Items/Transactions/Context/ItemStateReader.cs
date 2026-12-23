using Dapper;
using Mmorpg.GameService.Items.Transactions;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.WorldData.Items;
using Npgsql;
using static Mmorpg.GameService.Items.ItemTransactionRejection;

namespace Mmorpg.GameService.Items.Contracts;

// Reads items, containers, definitions, and policies inside one item transaction,
// with the ownership, revision, and live container access checks of each load.
public sealed class ItemStateReader
{
    private const string LoadItemSql =
        $"""
        select
            item.id as "ItemInstanceId",
            item.definition_id as "DefinitionId",
            item.quantity as "Quantity",
            item.revision as "Revision",
            item.container_id as "ContainerId",
            item.container_slot_index as "ContainerSlotIndex",
            item.equipped_character_id as "EquippedCharacterId",
            item.equipment_slot_id as "EquipmentSlotId",
            container.container_type as "SourceContainerType",
            container.lifecycle as "SourceContainerLifecycle",
            container.bound_bag_item_instance_id as "SourceBagItemInstanceId",
            {ItemOwnershipSql.OwningCharacterId} as "OwningCharacterId",
            (bag.definition_id is not null) as "IsBag",
            bag.carry_capacity_bonus as "BagCarryCapacityBonus",
            bag_container.id as "BagContentsContainerId",
            bag_container.lifecycle as "BagContentsLifecycle",
            bag_container.revision as "BagContentsRevision"
        from item_instances item
        {ItemOwnershipSql.Joins}
        left join bag_definitions bag on bag.definition_id = item.definition_id
        left join item_containers bag_container
          on bag_container.bound_bag_item_instance_id = item.id
         and bag_container.container_type = 'bag_contents'
        where item.id = @ItemInstanceId;
        """;

    private const string LoadContainerSql =
        """
        select
            container.id as "ContainerId",
            container.container_type as "ContainerType",
            container.owner_character_id as "DirectOwnerCharacterId",
            container.bound_bag_item_instance_id as "BoundBagItemInstanceId",
            coalesce(
                container.owner_character_id,
                bound_bag.equipped_character_id) as "OwningCharacterId",
            container.slot_capacity as "SlotCapacity",
            container.revision as "Revision",
            container.lifecycle as "Lifecycle"
        from item_containers container
        left join item_instances bound_bag
          on bound_bag.id = container.bound_bag_item_instance_id
        where container.id = @ContainerId;
        """;

    private const string LoadDefinitionSql =
        """
        select
            definition.id as "Id",
            definition.category_id as "Category",
            definition.unit_weight as "UnitWeight",
            definition.value as "Value",
            definition.maximum_stack_size as "MaximumStackSize",
            definition.player_destroyable as "PlayerDestroyable",
            definition.required_character_level as "RequiredCharacterLevel",
            definition.structural_fingerprint as "StructuralFingerprint",
            bag.carry_capacity_bonus as "BagCarryCapacityBonus",
            array(
                select tag_id
                from item_definition_tags
                where definition_id = definition.id
                order by tag_id) as "Tags",
            array(
                select equipment_slot_id
                from item_definition_equipment_slots
                where definition_id = definition.id
                order by equipment_slot_id) as "EquipmentSlots",
            array(
                select equipment_slot_id
                from item_definition_blocked_equipment_slots
                where definition_id = definition.id
                order by equipment_slot_id) as "BlockedEquipmentSlots",
            array(
                select policy_kind
                from item_definition_default_policies
                where definition_id = definition.id
                order by policy_kind) as "DefaultPolicies",
            array(
                select tool_kind_id
                from item_definition_tool_kinds
                where definition_id = definition.id
                order by tool_kind_id) as "ToolKinds"
        from item_definitions definition
        left join bag_definitions bag on bag.definition_id = definition.id
        where definition.id = @DefinitionId
          and definition.is_active;
        """;

    private const string LoadPoliciesSql =
        """
        select
            id as "PolicyId",
            policy_kind as "PolicyKind",
            status as "Status",
            source_kind as "SourceKind",
            source_id as "SourceId",
            revision as "Revision"
        from item_instance_policies
        where item_instance_id = @ItemInstanceId
        order by policy_kind, source_kind, source_id, id;
        """;

    private readonly ItemTransactionSession session;
    private readonly ItemActorAuthority authority;

    internal ItemStateReader(ItemTransactionSession session, ItemActorAuthority authority)
    {
        this.session = session;
        this.authority = authority;
    }

    private NpgsqlConnection Connection => session.Connection;

    private NpgsqlTransaction Transaction => session.Transaction;

    private ItemActorAuthority Authority => authority;

    public async Task<LockedItem> LoadOwnedItemAsync(
        Guid itemInstanceId,
        Guid characterId,
        long expectedRevision,
        CancellationToken cancellationToken)
    {
        return EnsureOwnedItem(
            await LoadItemAsync(itemInstanceId, cancellationToken),
            itemInstanceId,
            characterId,
            expectedRevision);
    }

    // The checks of LoadOwnedItemAsync for an item that a batch loaded.
    internal LockedItem EnsureOwnedItem(
        LockedItem? item,
        Guid itemInstanceId,
        Guid characterId,
        long expectedRevision)
    {
        if (item is null)
        {
            Reject(ItemTransactionErrorCodes.ItemNotFound, "The item instance was not found.");
        }

        if (item.OwningCharacterId != characterId)
        {
            Reject(ItemTransactionErrorCodes.ItemNotOwned, "The character does not own the item instance.");
        }

        if (item.Revision != expectedRevision)
        {
            Reject(
                ItemTransactionErrorCodes.ItemStateConflict,
                $"Item '{itemInstanceId}' changed before the operation committed.");
        }

        Authority.EnsureLiveContainerAccess(item.SourceContainerType);

        return item;
    }

    internal Task<LockedItem?> LoadItemAsync(
        Guid itemInstanceId,
        CancellationToken cancellationToken)
    {
        return Connection.QuerySingleOrDefaultAsync<LockedItem>(new CommandDefinition(
            LoadItemSql,
            new { ItemInstanceId = itemInstanceId },
            Transaction,
            cancellationToken: cancellationToken));
    }

    // The same read as LoadItemAsync, added to a batch.
    internal PostgresBatchResult<LockedItem?> AddLoadItem(PostgresBatch batch, Guid itemInstanceId)
    {
        return batch.QuerySingleOrDefault<LockedItem>(LoadItemSql, new { ItemInstanceId = itemInstanceId });
    }

    // The item that the character has equipped in the slot, or null when the slot is empty.
    internal Task<Guid?> LoadEquippedItemIdAsync(
        Guid characterId,
        string equipmentSlotId,
        CancellationToken cancellationToken)
    {
        return Connection.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
            """
            select id
            from item_instances
            where equipped_character_id = @CharacterId
              and equipment_slot_id = @EquipmentSlotId;
            """,
            new { CharacterId = characterId, EquipmentSlotId = equipmentSlotId },
            Transaction,
            cancellationToken: cancellationToken));
    }

    // Whether the character has an item of an active tool kind equipped in the tool slot.
    public Task<bool> HasEquippedToolKindAsync(
        Guid characterId,
        string toolKind,
        CancellationToken cancellationToken)
    {
        return Connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            """
            select exists (
                select 1
                from item_instances tool
                join item_definition_tool_kinds tool_kind
                  on tool_kind.definition_id = tool.definition_id
                join item_tool_kinds kind
                  on kind.id = tool_kind.tool_kind_id
                 and kind.is_active
                where tool.equipped_character_id = @CharacterId
                  and tool.equipment_slot_id = @ToolSlotId
                  and tool_kind.tool_kind_id = @ToolKind);
            """,
            new
            {
                CharacterId = characterId,
                ToolSlotId = ItemEquipmentSlotIds.Tool,
                ToolKind = toolKind
            },
            Transaction,
            cancellationToken: cancellationToken));
    }

    internal async Task<LockedContainer> LoadOwnedContainerAsync(
        Guid containerId,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        return EnsureOwnedContainer(await QueryContainerAsync(containerId, cancellationToken), characterId);
    }

    // The checks of LoadOwnedContainerAsync for a container that a batch loaded.
    internal LockedContainer EnsureOwnedContainer(LockedContainer? container, Guid characterId)
    {
        var owned = EnsureContainerOwner(EnsureActiveContainer(container), characterId);
        Authority.EnsureLiveContainerAccess(owned.ContainerType);

        return owned;
    }

    // Loads a container that the kernel itself places items into, such as Recovery Storage
    // for displaced items. It is not a player-chosen location, so no service access applies.
    internal async Task<LockedContainer> LoadKernelPlacementContainerAsync(
        Guid containerId,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        return EnsureContainerOwner(await LoadContainerAsync(containerId, cancellationToken), characterId);
    }

    private static LockedContainer EnsureContainerOwner(LockedContainer container, Guid characterId)
    {
        if (container.OwningCharacterId != characterId)
        {
            Reject(ItemTransactionErrorCodes.ItemNotOwned, "The character does not own the item container.");
        }

        return container;
    }

    internal async Task<LockedContainer> LoadContainerAsync(
        Guid containerId,
        CancellationToken cancellationToken)
    {
        return EnsureActiveContainer(await QueryContainerAsync(containerId, cancellationToken));
    }

    private Task<LockedContainer?> QueryContainerAsync(Guid containerId, CancellationToken cancellationToken)
    {
        return Connection.QuerySingleOrDefaultAsync<LockedContainer>(new CommandDefinition(
            LoadContainerSql,
            new { ContainerId = containerId },
            Transaction,
            cancellationToken: cancellationToken));
    }

    // The same read as LoadContainerAsync, added to a batch, without its check.
    internal PostgresBatchResult<LockedContainer?> AddLoadContainer(PostgresBatch batch, Guid containerId)
    {
        return batch.QuerySingleOrDefault<LockedContainer>(LoadContainerSql, new { ContainerId = containerId });
    }

    private static LockedContainer EnsureActiveContainer(LockedContainer? container)
    {
        if (container is null || !string.Equals(container.Lifecycle, "active", StringComparison.Ordinal))
        {
            Reject(ItemTransactionErrorCodes.ItemNotFound, "The item container was not found.");
        }

        return container;
    }

    public async Task<ResolvedItemDefinition> LoadDefinitionAsync(
        string definitionId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(definitionId))
        {
            Reject(ItemTransactionErrorCodes.ItemNotFound, "An item definition id is required.");
        }

        return EnsureDefinition(await Connection.QuerySingleOrDefaultAsync<DefinitionRow>(new CommandDefinition(
            LoadDefinitionSql,
            new { DefinitionId = definitionId },
            Transaction,
            cancellationToken: cancellationToken)));
    }

    // The same read as LoadDefinitionAsync, added to a batch. Its check runs when the caller
    // calls the result, so the caller's earlier checks decide first.
    internal PostgresBatchResult<Func<ResolvedItemDefinition>> AddLoadDefinition(
        PostgresBatch batch,
        string? definitionId)
    {
        return batch
            .QuerySingleOrDefault<DefinitionRow>(LoadDefinitionSql, new { DefinitionId = definitionId })
            .Select<Func<ResolvedItemDefinition>>(row => () => EnsureDefinition(row));
    }

    private static ResolvedItemDefinition EnsureDefinition(DefinitionRow? row)
    {
        if (row is null)
        {
            Reject(ItemTransactionErrorCodes.ItemNotFound, "The item definition was not found.");
        }

        var definition = new ItemDefinition
        {
            Id = row.Id,
            Category = row.Category,
            Tags = row.Tags,
            ToolKinds = row.ToolKinds,
            UnitWeight = row.UnitWeight,
            Value = row.Value,
            MaximumStackSize = row.MaximumStackSize,
            EquipmentSlots = row.EquipmentSlots,
            BlockedEquipmentSlots = row.BlockedEquipmentSlots,
            PlayerDestroyable = row.PlayerDestroyable,
            DefaultPolicies = row.DefaultPolicies,
            RequiredCharacterLevel = row.RequiredCharacterLevel,
            StructuralFingerprint = row.StructuralFingerprint
        };

        return new ResolvedItemDefinition(
            definition,
            row.BagCarryCapacityBonus is not null);
    }

    // Loads an active vendor profile of the current catalog with its offers in display order.
    // The vendor profiles are part of the mirrored item catalog, so this is the one vendor load
    // that the kernel context keeps.
    public async Task<VendorProfileDefinition> LoadVendorAsync(
        string vendorId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(vendorId))
        {
            Reject(ItemTransactionErrorCodes.VendorUnavailable, "A vendor profile id is required.");
        }

        using var grid = await Connection.QueryMultipleAsync(new CommandDefinition(
            """
            select
                id as "Id",
                purchase_price_basis_points as "PurchasePriceBasisPoints",
                sale_price_basis_points as "SalePriceBasisPoints"
            from vendor_profiles
            where id = @VendorId
              and is_active;

            select definition_id
            from vendor_offers
            where vendor_id = @VendorId
            order by offer_index;

            select category_id
            from vendor_sale_categories
            where vendor_id = @VendorId
            order by category_id;
            """,
            new { VendorId = vendorId },
            Transaction,
            cancellationToken: cancellationToken));
        var vendor = await grid.ReadSingleOrDefaultAsync<VendorRow>();
        if (vendor is null)
        {
            Reject(ItemTransactionErrorCodes.VendorUnavailable, "The vendor is not available.");
        }

        var offers = (await grid.ReadAsync<string>())
            .Select(definitionId => new VendorOfferEntry { DefinitionId = definitionId })
            .ToArray();
        var saleCategories = (await grid.ReadAsync<string>()).ToArray();
        return new VendorProfileDefinition
        {
            Id = vendor.Id,
            Offers = offers,
            PurchasePriceBasisPoints = vendor.PurchasePriceBasisPoints,
            SalePriceBasisPoints = vendor.SalePriceBasisPoints,
            SaleCategories = saleCategories
        };
    }

    public Task<bool> BagHasContentsAsync(
        LockedItem item,
        CancellationToken cancellationToken)
    {
        if (!item.IsBag || item.BagContentsContainerId is null)
        {
            return Task.FromResult(false);
        }

        return Connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            """
            select exists (
                select 1
                from item_instances
                where container_id = @ContainerId);
            """,
            new { ContainerId = item.BagContentsContainerId.Value },
            Transaction,
            cancellationToken: cancellationToken));
    }

    internal async Task<IReadOnlyList<Guid>> LoadBagAggregateItemIdsAsync(
        Guid bagItemInstanceId,
        CancellationToken cancellationToken)
    {
        return (await Connection.QueryAsync<Guid>(new CommandDefinition(
            """
            -- Each branch is an indexed lookup; an OR with a subquery scans every item.
            select id
            from item_instances
            where id = @BagItemInstanceId
            union
            select contents.id
            from item_containers container
            join item_instances contents on contents.container_id = container.id
            where container.bound_bag_item_instance_id = @BagItemInstanceId
              and container.container_type = 'bag_contents'
            order by id;
            """,
            new { BagItemInstanceId = bagItemInstanceId },
            Transaction,
            cancellationToken: cancellationToken))).ToArray();
    }

    public Task<IReadOnlyList<LockedItemPolicy>> LoadPoliciesAsync(
        Guid itemInstanceId,
        CancellationToken cancellationToken)
    {
        return LoadPoliciesCoreAsync(itemInstanceId, cancellationToken);
    }

    // The same read as LoadPoliciesAsync, added to a batch.
    internal PostgresBatchResult<IReadOnlyList<LockedItemPolicy>> AddLoadPolicies(
        PostgresBatch batch,
        Guid itemInstanceId)
    {
        return batch.Query<LockedItemPolicy>(LoadPoliciesSql, new { ItemInstanceId = itemInstanceId });
    }

    private async Task<IReadOnlyList<LockedItemPolicy>> LoadPoliciesCoreAsync(
        Guid itemInstanceId,
        CancellationToken cancellationToken)
    {
        return (await Connection.QueryAsync<LockedItemPolicy>(new CommandDefinition(
            LoadPoliciesSql,
            new { ItemInstanceId = itemInstanceId },
            Transaction,
            cancellationToken: cancellationToken))).ToArray();
    }

    private sealed class DefinitionRow
    {
        public string Id { get; set; } = string.Empty;


        public string Category { get; set; } = string.Empty;

        public long UnitWeight { get; set; }

        public long Value { get; set; }

        public int MaximumStackSize { get; set; }

        public bool PlayerDestroyable { get; set; }

        public int RequiredCharacterLevel { get; set; }

        public string StructuralFingerprint { get; set; } = string.Empty;

        public long? BagCarryCapacityBonus { get; set; }

        public string[] Tags { get; set; } = [];

        public string[] EquipmentSlots { get; set; } = [];

        public string[] BlockedEquipmentSlots { get; set; } = [];

        public string[] DefaultPolicies { get; set; } = [];

        public string[] ToolKinds { get; set; } = [];
    }

    private sealed class VendorRow
    {
        public string Id { get; set; } = string.Empty;


        public int PurchasePriceBasisPoints { get; set; }

        public int SalePriceBasisPoints { get; set; }
    }
}
