using Dapper;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.WorldData.Items;

namespace Mmorpg.GameService.Items.Integration;

internal sealed class ItemOverview : IItemOverview
{
    public async Task<IReadOnlyList<ItemDefinitionSummary>> ListDefinitionsAsync(
        PostgresTransactionScope scope,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return (await scope.Connection.QueryAsync<ItemDefinitionSummary>(new CommandDefinition(
            """
            select definition.id as "DefinitionId",
                   definition.category_id as "Category",
                   definition.maximum_stack_size as "MaximumStackSize",
                   definition.category_id <> @QuestItem and not exists (
                       select 1 from item_definition_default_policies policy
                       where policy.definition_id = definition.id) as "IsGrantable"
            from item_definitions definition
            where definition.is_active
            order by definition.id;
            """,
            new { ItemCategoryIds.QuestItem },
            scope.Transaction,
            cancellationToken: cancellationToken))).AsList();
    }

    public async Task<IReadOnlyList<CharacterItemSummary>> ListOwnedAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return (await scope.Connection.QueryAsync<CharacterItemSummary>(new CommandDefinition(
            """
            select owned.place as "Place", owned.definition_id as "DefinitionId",
                   sum(owned.quantity)::bigint as "Quantity"
            from (
                select 'equipment' as place, item.definition_id, item.quantity
                from item_instances item
                where item.equipped_character_id = @CharacterId
                union all
                select container.container_type, item.definition_id, item.quantity
                from item_containers container
                join item_instances item on item.container_id = container.id
                where container.owner_character_id = @CharacterId
                  and container.lifecycle = 'active'
                union all
                select container.container_type, item.definition_id, item.quantity
                from item_instances bag
                join item_containers container
                  on container.bound_bag_item_instance_id = bag.id
                 and container.container_type = 'bag_contents'
                 and container.lifecycle = 'active'
                join item_instances item on item.container_id = container.id
                where bag.equipped_character_id = @CharacterId
            ) owned
            group by owned.place, owned.definition_id
            order by owned.place, owned.definition_id;
            """,
            new { CharacterId = characterId },
            scope.Transaction,
            cancellationToken: cancellationToken))).AsList();
    }
}
