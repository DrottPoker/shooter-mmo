using Dapper;
using Mmorpg.GameService.Items.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Items.Transactions.Domain;

// How items end, for whatever reason: used up, sold, merged into another stack, expired or
// destroyed. This is the only place that deletes an item, and the same statement writes its end
// record from the deleted row, so an item never ends without one. A copy of the item that comes
// back with an older database is told apart by the record, as docs/SCALING_DESIGN.md describes
// under Backups And Restores.
internal static class ItemDestructions
{
    // For a command of several statements. The parameters are EndedItemIds, OperationId and
    // EndReason. The ids of a bag that is not empty must come with those of everything in it, because
    // the container of the bag goes with the bag and takes what lies there along.
    public const string EndSql = """
        with ended as (
            delete from item_instances
            where id = any(@EndedItemIds)
            returning id, definition_id, quantity, move_count
        )
        insert into item_destructions (
            item_instance_id, definition_id, source_operation_id, quantity, move_count, reason)
        select id, definition_id, @OperationId, quantity, move_count, @EndReason
        from ended;
        """;

    public static Task EndAsync(
        ItemTransactionContext context,
        Guid[] itemIds,
        string reason,
        CancellationToken cancellationToken)
    {
        return context.Connection.ExecuteAsync(new CommandDefinition(
            EndSql,
            new { EndedItemIds = itemIds, context.OperationId, EndReason = reason },
            context.Transaction,
            cancellationToken: cancellationToken));
    }

    public static void AddEnd(PostgresBatch batch, ItemTransactionContext context, Guid itemId, string reason)
    {
        batch.Execute(EndSql, new { EndedItemIds = new[] { itemId }, context.OperationId, EndReason = reason });
    }
}
