using System.Diagnostics;
using Dapper;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;
using static Mmorpg.GameService.Items.ItemTransactionRejection;

namespace Mmorpg.GameService.Items.Transactions;

// Discovers and locks the mutation scope of a command: Bag aggregate roots, then
// containers, then ordinary items and Bag children, then item policies, each in
// ascending id order. The discovery can travel with the character locks before it, and the
// handler's first reads with the last locks. Lock waits are recorded as mutation_scope.
internal sealed class ItemMutationScopeLocks(
    ItemTransactionSession session,
    ItemOperationsMetrics? operationsMetrics)
{
    private NpgsqlConnection Connection => session.Connection;

    private NpgsqlTransaction Transaction => session.Transaction;

    public async Task LockMutationScopeAsync(
        IEnumerable<Guid> itemIds,
        IEnumerable<Guid> containerIds,
        CancellationToken cancellationToken)
    {
        var discovery = new PostgresBatch(session.Scope);
        var scope = AddDiscovery(discovery, itemIds, containerIds);
        await LockAsync(discovery, scope, static (_, _) => 0, cancellationToken);
    }

    // Adds the reads that find what the command touches: the items' own containers, and every
    // Bag that holds or is one of the items or containers.
    public ItemMutationScope AddDiscovery(
        PostgresBatch batch,
        IEnumerable<Guid> itemIds,
        IEnumerable<Guid> containerIds)
    {
        var requestedItemIds = Distinct(itemIds);
        var requestedContainerIds = Distinct(containerIds);
        var items = requestedItemIds.Length == 0
            ? null
            : batch.Query<DiscoveredItemRow>(
                """
                select
                    item.id as "ItemInstanceId",
                    item.definition_id as "DefinitionId",
                    item.container_id as "ContainerId",
                    case when bag.definition_id is null then null else item.id end as "ItemBagRootId",
                    source_container.bound_bag_item_instance_id as "SourceBagRootId",
                    bag_contents.id as "BagContentsContainerId"
                from item_instances item
                left join bag_definitions bag on bag.definition_id = item.definition_id
                left join item_containers source_container on source_container.id = item.container_id
                left join item_containers bag_contents
                  on bag_contents.bound_bag_item_instance_id = item.id
                 and bag_contents.container_type = 'bag_contents'
                where item.id = any(@ItemIds)
                order by item.id;
                """,
                new { ItemIds = requestedItemIds });
        // The items' own containers need no second read: the item rows name their Bags.
        var containerBagRoots = requestedContainerIds.Length == 0
            ? null
            : batch.Query<Guid>(
                """
                select bound_bag_item_instance_id
                from item_containers
                where id = any(@ContainerIds)
                  and bound_bag_item_instance_id is not null
                order by bound_bag_item_instance_id;
                """,
                new { ContainerIds = requestedContainerIds });
        return new ItemMutationScope(requestedItemIds, requestedContainerIds, items, containerBagRoots);
    }

    // Locks a scope whose discovery the batch holds or already ran. The reads that addReads adds
    // follow the last locks in the same round trip, so they see the locked state.
    public async Task<TReads> LockAsync<TReads>(
        PostgresBatch discovery,
        ItemMutationScope scope,
        Func<PostgresBatch, ItemMutationScope, TReads> addReads,
        CancellationToken cancellationToken)
    {
        var lockStarted = Stopwatch.GetTimestamp();
        try
        {
            await discovery.ExecuteAsync(cancellationToken);
            return await LockCoreAsync(scope, addReads, cancellationToken);
        }
        finally
        {
            operationsMetrics?.RecordLockWait(
                "mutation_scope",
                Stopwatch.GetElapsedTime(lockStarted));
        }
    }

    private async Task<TReads> LockCoreAsync<TReads>(
        ItemMutationScope scope,
        Func<PostgresBatch, ItemMutationScope, TReads> addReads,
        CancellationToken cancellationToken)
    {
        var requestedItemIds = scope.RequestedItemIds;
        var discoveryRows = scope.Items;
        var explicitContainerIds = scope.RequestedContainerIds
            .Concat(discoveryRows.Select(row => row.ContainerId ?? Guid.Empty))
            .Concat(discoveryRows.Select(row => row.BagContentsContainerId ?? Guid.Empty))
            .Where(id => id != Guid.Empty)
            .Distinct()
            .Order()
            .ToArray();
        var bagRootIds = discoveryRows
            .SelectMany(row => new[] { row.ItemBagRootId, row.SourceBagRootId })
            .Where(id => id is not null)
            .Select(id => id!.Value)
            .Concat(scope.ContainerBagRootIds)
            .Distinct()
            .Order()
            .ToArray();

        if (bagRootIds.Length > 0)
        {
            var lockedBagCount = (await Connection.QueryAsync<Guid>(new CommandDefinition(
                """
                select id
                from item_instances
                where id = any(@BagItemIds)
                order by id
                for update;
                """,
                new { BagItemIds = bagRootIds },
                Transaction,
                cancellationToken: cancellationToken))).Count();
            if (lockedBagCount != bagRootIds.Length)
            {
                Reject(
                    ItemTransactionErrorCodes.BagStateChanged,
                    "A required Bag aggregate changed before it could be locked.");
            }
        }

        // No check separates the locks below and the handler's first reads, so they share round
        // trips. Only the Bag children, which name the items and policies to lock, need a round
        // trip of their own first.
        var locks = new PostgresBatch(session.Scope);
        if (explicitContainerIds.Length > 0)
        {
            locks.Query<Guid>(
                """
                select id
                from item_containers
                where id = any(@ContainerIds)
                order by id
                for update;
                """,
                new { ContainerIds = explicitContainerIds });
        }

        var aggregateContainerIds = discoveryRows
            .Where(row => row.ItemBagRootId is not null
                && row.BagContentsContainerId is not null)
            .Select(row => row.BagContentsContainerId!.Value)
            .Distinct()
            .Order()
            .ToArray();
        IReadOnlyList<Guid> aggregateChildItemIds = [];
        if (aggregateContainerIds.Length > 0)
        {
            var children = locks.Query<Guid>(
                """
                select id
                from item_instances
                where container_id = any(@ContainerIds)
                order by id;
                """,
                new { ContainerIds = aggregateContainerIds });
            await locks.ExecuteAsync(cancellationToken);
            aggregateChildItemIds = children.Value;
        }

        var ordinaryItemIds = requestedItemIds
            .Except(bagRootIds)
            .Concat(aggregateChildItemIds)
            .Distinct()
            .Order()
            .ToArray();
        if (ordinaryItemIds.Length > 0)
        {
            locks.Query<Guid>(
                """
                select id
                from item_instances
                where id = any(@ItemIds)
                order by id
                for update;
                """,
                new { ItemIds = ordinaryItemIds });
        }

        var policyItemIds = requestedItemIds
            .Concat(bagRootIds)
            .Concat(aggregateChildItemIds)
            .Distinct()
            .Order()
            .ToArray();
        if (policyItemIds.Length > 0)
        {
            locks.Query<Guid>(
                """
                select id
                from item_instance_policies
                where item_instance_id = any(@ItemIds)
                order by item_instance_id, id
                for update;
                """,
                new { ItemIds = policyItemIds });
        }

        var reads = addReads(locks, scope);
        await locks.ExecuteAsync(cancellationToken);
        return reads;
    }

    private static Guid[] Distinct(IEnumerable<Guid> ids)
    {
        return ids.Where(id => id != Guid.Empty).Distinct().Order().ToArray();
    }
}

// What the discovery of a mutation scope found, readable once its batch ran.
internal sealed class ItemMutationScope(
    Guid[] requestedItemIds,
    Guid[] requestedContainerIds,
    PostgresBatchResult<IReadOnlyList<DiscoveredItemRow>>? items,
    PostgresBatchResult<IReadOnlyList<Guid>>? containerBagRoots)
{
    public Guid[] RequestedItemIds { get; } = requestedItemIds;

    public Guid[] RequestedContainerIds { get; } = requestedContainerIds;

    public IReadOnlyList<DiscoveredItemRow> Items => items?.Value ?? [];

    public IReadOnlyList<Guid> ContainerBagRootIds => containerBagRoots?.Value ?? [];

    // The definition of a requested item, which never changes while the item exists, or null
    // when the item does not exist.
    public string? DefinitionIdOf(Guid itemInstanceId)
    {
        return Items.SingleOrDefault(row => row.ItemInstanceId == itemInstanceId)?.DefinitionId;
    }
}

internal sealed class DiscoveredItemRow
{
    public Guid ItemInstanceId { get; set; }

    public string DefinitionId { get; set; } = string.Empty;

    public Guid? ContainerId { get; set; }

    public Guid? ItemBagRootId { get; set; }

    public Guid? SourceBagRootId { get; set; }

    public Guid? BagContentsContainerId { get; set; }
}
