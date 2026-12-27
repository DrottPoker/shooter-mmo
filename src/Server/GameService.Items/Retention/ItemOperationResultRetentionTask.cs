using Dapper;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Retention;

namespace Mmorpg.GameService.Items.Retention;

// The stored results of item operations, which only answer a repeated call. The task clears the
// result and keeps the row, so the ledger still refuses the operation id until the row is due
// itself. A result never comes back once it is cleared, so one statement may lock and decide. The
// lock lets a row that refers to the operation be written meanwhile. The request, which only the
// versions before stored, goes in the same write.
internal sealed class ItemOperationResultRetentionTask : IRetentionTask
{
    public string Name => "item_operation_results";

    public RetentionClass Class => RetentionClass.ItemResult;

    public async Task<RetentionBatchResult> DeleteDueAsync(
        PostgresTransactionScope scope,
        RetentionBatch batch,
        CancellationToken cancellationToken)
    {
        var row = await scope.Connection.QuerySingleAsync<RetentionBatchRow>(new CommandDefinition(
            """
            with due as (
                select operation_id, completed_at
                from item_operations
                where result_payload is not null
                  and completed_at < now() - make_interval(secs => @WindowSeconds)
                order by completed_at, operation_id
                limit @BatchSize
                for no key update skip locked
            ), cleared as (
                update item_operations operation
                set result_payload = null,
                    request_payload = null
                from due
                where operation.operation_id = due.operation_id
                returning due.completed_at
            )
            select
                count(*)::integer as "Deleted",
                extract(epoch from now() - min(completed_at))::double precision as "OldestDueAgeSeconds"
            from cleared;
            """,
            new { WindowSeconds = batch.Window.TotalSeconds, BatchSize = batch.Size },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return row.ToResult();
    }
}
