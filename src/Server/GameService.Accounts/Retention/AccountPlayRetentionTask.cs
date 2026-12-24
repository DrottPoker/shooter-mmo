using Dapper;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Retention;

namespace Mmorpg.GameService.Accounts.Retention;

// The plays that ended. A report about one that is gone would begin it again, and none is on its
// way for as long as the window.
internal sealed class AccountPlayRetentionTask : IRetentionTask
{
    public string Name => "account_plays";

    public RetentionClass Class => RetentionClass.SessionHistory;

    public async Task<RetentionBatchResult> DeleteDueAsync(
        PostgresTransactionScope scope,
        RetentionBatch batch,
        CancellationToken cancellationToken)
    {
        var row = await scope.Connection.QuerySingleAsync<RetentionBatchRow>(new CommandDefinition(
            """
            with due as (
                select id, ended_at
                from account_plays
                where ended_at < now() - make_interval(secs => @WindowSeconds)
                order by ended_at, id
                limit @BatchSize
                for update skip locked
            ), deleted as (
                delete from account_plays play
                using due
                where play.id = due.id
                returning due.ended_at
            )
            select
                count(*)::integer as "Deleted",
                extract(epoch from now() - min(deleted.ended_at))::double precision as "OldestDueAgeSeconds"
            from deleted;
            """,
            new { WindowSeconds = batch.Window.TotalSeconds, BatchSize = batch.Size },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return row.ToResult();
    }
}
