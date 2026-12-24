using Dapper;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Retention;

namespace Mmorpg.GameService.Placement.Retention;

// The plays that ended, counted from their end, and those that never began, counted from their
// first order, whose tickets are long gone. One that the directory has not heard of yet stays.
internal sealed class SimulationPlayRetentionTask : IRetentionTask
{
    public string Name => "simulation_plays";

    public RetentionClass Class => RetentionClass.SessionHistory;

    public async Task<RetentionBatchResult> DeleteDueAsync(
        PostgresTransactionScope scope,
        RetentionBatch batch,
        CancellationToken cancellationToken)
    {
        var row = await scope.Connection.QuerySingleAsync<RetentionBatchRow>(new CommandDefinition(
            """
            with due as (
                select id, coalesce(ended_at, created_at) as over_at
                from simulation_plays
                where coalesce(ended_at, created_at) < now() - make_interval(secs => @WindowSeconds)
                  and (ended_at is not null or started_at is null)
                  and not unreported
                order by coalesce(ended_at, created_at), id
                limit @BatchSize
                for update skip locked
            ), deleted as (
                delete from simulation_plays play
                using due
                where play.id = due.id
                returning due.over_at
            )
            select
                count(*)::integer as "Deleted",
                extract(epoch from now() - min(deleted.over_at))::double precision as "OldestDueAgeSeconds"
            from deleted;
            """,
            new { WindowSeconds = batch.Window.TotalSeconds, BatchSize = batch.Size },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return row.ToResult();
    }
}
