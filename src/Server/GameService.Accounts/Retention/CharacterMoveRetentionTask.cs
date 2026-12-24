using Dapper;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Retention;

namespace Mmorpg.GameService.Accounts.Retention;

// The moves that ended, once the group that sealed the character knows that it arrived. They stay as long as the packages of the groups, so a support case can
// follow a character from group to group.
internal sealed class CharacterMoveRetentionTask : IRetentionTask
{
    public string Name => "character_moves";

    public RetentionClass Class => RetentionClass.ItemHistory;

    public async Task<RetentionBatchResult> DeleteDueAsync(
        PostgresTransactionScope scope,
        RetentionBatch batch,
        CancellationToken cancellationToken)
    {
        var row = await scope.Connection.QuerySingleAsync<RetentionBatchRow>(new CommandDefinition(
            """
            with due as (
                select id, ended_at
                from character_moves
                where ended_at < now() - make_interval(secs => @WindowSeconds)
                  and (from_group is null or not has_arrived or confirmed_at is not null)
                order by ended_at, id
                limit @BatchSize
                for update skip locked
            ), deleted as (
                delete from character_moves move
                using due
                where move.id = due.id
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
