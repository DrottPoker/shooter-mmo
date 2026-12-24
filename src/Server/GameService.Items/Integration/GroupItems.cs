using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Items.Integration;

// What the opening check asks about the items of the group.
internal sealed class GroupItems(NpgsqlDataSource dataSource, OlderItemCopies olderCopies) : IGroupItems
{
    public async Task<IReadOnlyList<ItemCopy>> ReadMovedAsync(
        ItemCopy? after,
        int maximum,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        List<ItemCopy> copies = [];
        if (after is not { HasEnded: true })
        {
            copies.AddRange(await connection.QueryAsync<ItemCopy>(new CommandDefinition(
                """
                select id as "ItemId", move_count as "MoveCount", false as "HasEnded"
                from item_instances
                where move_count > 0 and id > @After
                order by id
                limit @Maximum;
                """,
                new { After = after?.ItemId ?? Guid.Empty, Maximum = maximum },
                cancellationToken: cancellationToken)));
        }

        if (copies.Count < maximum)
        {
            copies.AddRange(await connection.QueryAsync<ItemCopy>(new CommandDefinition(
                """
                select item_instance_id as "ItemId", move_count as "MoveCount", true as "HasEnded"
                from item_destructions
                where move_count > 0 and item_instance_id > @After
                order by item_instance_id
                limit @Maximum;
                """,
                new
                {
                    After = after is { HasEnded: true } ? after.ItemId : Guid.Empty,
                    Maximum = maximum - copies.Count
                },
                cancellationToken: cancellationToken)));
        }

        return copies;
    }

    public async Task<IReadOnlyList<ItemCopy>> FindAsync(
        IReadOnlyCollection<Guid> itemIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(itemIds);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<ItemCopy>(new CommandDefinition(
            """
            select id as "ItemId", move_count as "MoveCount", false as "HasEnded"
            from item_instances
            where id = any(@ItemIds)
            union all
            select item_instance_id, move_count, true
            from item_destructions
            where item_instance_id = any(@ItemIds);
            """,
            new { ItemIds = itemIds.ToArray() },
            cancellationToken: cancellationToken))).AsList();
    }

    public Task<int> SetAsideOlderAsync(IReadOnlyCollection<ItemCopy> items, CancellationToken cancellationToken)
    {
        return olderCopies.SetAsideAsync(items, cancellationToken);
    }

    public async Task<IReadOnlyList<PackageContents>> ReadPackagesAsync(
        IReadOnlyCollection<Guid> moveIds,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(moveIds);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = (await connection.QueryAsync<PackedItemRow>(new CommandDefinition(
            $"""
            select package.move_id as "MoveId",
                   (package.content ->> 'currency')::bigint as "Currency",
                   (item.packed ->> 'id')::uuid as "ItemId",
                   item.packed ->> 'definition_id' as "DefinitionId",
                   coalesce(definition.maximum_stack_size, 1) > 1 as "IsStack",
                   (item.packed ->> 'quantity')::integer as "Quantity",
                   (item.packed ->> 'move_count')::integer as "MoveCount"
            from {CharacterPackagesSql.ByMove} package
            left join lateral jsonb_array_elements(package.content -> 'tables' -> 'item_instances')
                as item(packed) on true
            left join item_definitions definition on definition.id = item.packed ->> 'definition_id'
            where package.move_id = any(@MoveIds);
            """,
            new { MoveIds = moveIds.ToArray() },
            cancellationToken: cancellationToken))).AsList();
        return rows
            .GroupBy(row => row.MoveId)
            .Select(package => new PackageContents(
                package.Key,
                package.First().Currency,
                package
                    .Where(row => row.ItemId is not null)
                    .Select(row => new PackedItem(
                        row.ItemId!.Value, row.DefinitionId!, row.IsStack, row.Quantity!.Value, row.MoveCount!.Value))
                    .ToArray()))
            .ToArray();
    }

    private sealed record PackedItemRow(
        Guid MoveId,
        long Currency,
        Guid? ItemId,
        string? DefinitionId,
        bool IsStack,
        int? Quantity,
        int? MoveCount);
}
