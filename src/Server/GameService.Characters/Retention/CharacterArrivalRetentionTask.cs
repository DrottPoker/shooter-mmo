using Dapper;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Retention;

namespace Mmorpg.GameService.Characters.Retention;

// The moves that brought a character to the group. A call for such a move that comes later than the
// window finds the character with its home number. A refused move leaves no character behind, so its
// row stays: it is small, and it is all that keeps the move from arriving after all.
internal sealed class CharacterArrivalRetentionTask : IRetentionTask
{
    public string Name => "character_arrivals";

    public RetentionClass Class => RetentionClass.ItemHistory;

    public async Task<RetentionBatchResult> DeleteDueAsync(
        PostgresTransactionScope scope,
        RetentionBatch batch,
        CancellationToken cancellationToken)
    {
        var row = await scope.Connection.QuerySingleAsync<RetentionBatchRow>(new CommandDefinition(
            """
            with due as (
                select move_id, arrived_at
                from character_arrivals
                where refusal_code is null
                  and arrived_at < now() - make_interval(secs => @WindowSeconds)
                order by arrived_at, move_id
                limit @BatchSize
                for update skip locked
            ), deleted as (
                delete from character_arrivals arrival
                using due
                where arrival.move_id = due.move_id
                returning due.arrived_at
            )
            select
                count(*)::integer as "Deleted",
                extract(epoch from now() - min(deleted.arrived_at))::double precision as "OldestDueAgeSeconds"
            from deleted;
            """,
            new { WindowSeconds = batch.Window.TotalSeconds, BatchSize = batch.Size },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return row.ToResult();
    }
}
