using Dapper;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Retention;

namespace Mmorpg.GameService.Characters.Retention;

// The characters that left, once their package has arrived. A call for such a move that comes later
// than the window finds the character gone. A package that somebody still waits for stays for as long
// as it takes, and a move that never sealed the character for good, because without its row a late
// call could.
internal sealed class CharacterDepartureRetentionTask : IRetentionTask
{
    public string Name => "character_departures";

    public RetentionClass Class => RetentionClass.ItemHistory;

    public async Task<RetentionBatchResult> DeleteDueAsync(
        PostgresTransactionScope scope,
        RetentionBatch batch,
        CancellationToken cancellationToken)
    {
        var row = await scope.Connection.QuerySingleAsync<RetentionBatchRow>(new CommandDefinition(
            """
            with due as (
                select move_id, settled_at
                from character_departures
                where settled_at < now() - make_interval(secs => @WindowSeconds)
                order by settled_at, move_id
                limit @BatchSize
                for update skip locked
            ), deleted as (
                delete from character_departures departure
                using due
                where departure.move_id = due.move_id
                returning due.settled_at
            )
            select
                count(*)::integer as "Deleted",
                extract(epoch from now() - min(deleted.settled_at))::double precision as "OldestDueAgeSeconds"
            from deleted;
            """,
            new { WindowSeconds = batch.Window.TotalSeconds, BatchSize = batch.Size },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return row.ToResult();
    }
}
