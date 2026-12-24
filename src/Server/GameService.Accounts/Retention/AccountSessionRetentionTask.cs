using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Retention;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Retention;

// Account sessions, counted from the stored end of their token, also when they were revoked
// earlier: until then a replaced token still answers account_session_replaced, and the session
// cache keeps no entry past it. Activity moves the end only while the session is active, so a due
// session never moves again. A session that a character in the World holds past its stored end
// ends when that character leaves, but a session that the group still names waits until the
// group's own retention deleted what names it, so it stays a window after its real end too. The
// group answers before the batch begins, which is enough: no new row can name an ended session, so
// one that nothing names stays unnamed until the delete.
internal sealed class AccountSessionRetentionTask(NpgsqlDataSource dataSource, IGroupPlaces places) : IRetentionTask
{
    public string Name => "account_sessions";

    public RetentionClass Class => RetentionClass.SessionHistory;

    // The oldest due sessions that the group no longer names, up to a batch of them. It reads on
    // past the ones that wait for the group, so they never hide the due sessions behind them.
    public async Task<IReadOnlyCollection<Guid>?> FindCandidatesAsync(
        RetentionBatch batch,
        CancellationToken cancellationToken)
    {
        var unnamed = new List<Guid>();
        var after = new DueSession(Guid.Empty, DateTime.MinValue);
        while (unnamed.Count < batch.Size)
        {
            var due = await ReadDueAsync(batch, after, cancellationToken);
            if (due.Count == 0)
            {
                break;
            }

            var named = await places.FindNamedLoginsAsync(due.Select(session => session.Id).ToArray(), cancellationToken);
            unnamed.AddRange(due
                .Select(session => session.Id)
                .Where(id => !named.Contains(id))
                .Take(batch.Size - unnamed.Count));
            if (due.Count < batch.Size)
            {
                break;
            }

            after = due[^1];
        }

        return unnamed;
    }

    public async Task<RetentionBatchResult> DeleteDueAsync(
        PostgresTransactionScope scope,
        RetentionBatch batch,
        CancellationToken cancellationToken)
    {
        if (batch.Candidates is not { Count: > 0 } unnamed)
        {
            return RetentionBatchResult.None;
        }

        var row = await scope.Connection.QuerySingleAsync<RetentionBatchRow>(new CommandDefinition(
            """
            with due as (
                select account_session.id, account_session.expires_at
                from account_sessions account_session
                where account_session.id = any(@AccountSessionIds)
                  and account_session.expires_at < now() - make_interval(secs => @WindowSeconds)
                order by account_session.expires_at, account_session.id
                for update of account_session skip locked
            ), deleted as (
                delete from account_sessions account_session
                using due
                where account_session.id = due.id
                returning due.expires_at
            )
            select
                count(*)::integer as "Deleted",
                extract(epoch from now() - min(deleted.expires_at))::double precision as "OldestDueAgeSeconds"
            from deleted;
            """,
            new { AccountSessionIds = unnamed.ToArray(), WindowSeconds = batch.Window.TotalSeconds },
            scope.Transaction,
            cancellationToken: cancellationToken));
        return row.ToResult();
    }

    private async Task<IReadOnlyList<DueSession>> ReadDueAsync(
        RetentionBatch batch,
        DueSession after,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<DueSession>(new CommandDefinition(
            """
            select id as "Id", expires_at as "ExpiresAt"
            from account_sessions
            where expires_at < now() - make_interval(secs => @WindowSeconds)
              and (expires_at, id) > (@AfterExpiresAt::timestamptz, @AfterId)
            order by expires_at, id
            limit @BatchSize;
            """,
            new
            {
                WindowSeconds = batch.Window.TotalSeconds,
                AfterExpiresAt = DateTime.SpecifyKind(after.ExpiresAt, DateTimeKind.Utc),
                AfterId = after.Id,
                BatchSize = batch.Size
            },
            cancellationToken: cancellationToken))).AsList();
    }

    private sealed record DueSession(Guid Id, DateTime ExpiresAt);
}
