using Dapper;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Retention;

namespace Mmorpg.GameService.Placement.Retention;

// The logins that the directory said are over. The directory refuses them itself, so the group
// needs one only as long as a join with it can still be on its way.
internal sealed class EndedLoginRetentionTask : IRetentionTask
{
    public string Name => "ended_logins";

    public RetentionClass Class => RetentionClass.SessionHistory;

    public async Task<RetentionBatchResult> DeleteDueAsync(
        PostgresTransactionScope scope,
        RetentionBatch batch,
        CancellationToken cancellationToken)
    {
        var row = await scope.Connection.QuerySingleAsync<RetentionBatchRow>(new CommandDefinition(
            """
            with due as (
                select account_session_id, noted_at
                from simulation_ended_logins
                where noted_at < now() - make_interval(secs => @WindowSeconds)
                order by noted_at, account_session_id
                limit @BatchSize
                for update skip locked
            ), deleted as (
                delete from simulation_ended_logins ended
                using due
                where ended.account_session_id = due.account_session_id
                returning due.noted_at
            )
            select
                count(*)::integer as "Deleted",
                extract(epoch from now() - min(deleted.noted_at))::double precision as "OldestDueAgeSeconds"
            from deleted;
            """,
            new { WindowSeconds = batch.Window.TotalSeconds, BatchSize = batch.Size },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return row.ToResult();
    }
}
