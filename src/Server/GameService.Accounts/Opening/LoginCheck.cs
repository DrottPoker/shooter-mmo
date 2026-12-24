using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Opening;

// The logins after the directory went back. A login that was replaced in the seconds that it lost
// must not work again, and nobody knows which ones were. So only the logins of players in a World go
// on, and of those only the ones that their group has not heard the end of.
internal sealed class LoginCheck(
    NpgsqlDataSource dataSource,
    AccountsModuleOptions options,
    IAccountSessionCache sessionCache)
{
    // The logins that no player in a World has.
    private const string IdleSql = """
        account_session.revoked_at is null
          and account_session.expires_at > now()
          and not exists (
              select 1
              from account_plays play
              where play.account_session_id = account_session.id
                and play.started_at is not null
                and play.ended_at is null
                and play.left_behind_at is null)
        """;

    // The start of the token hash of a login whose row the check wrote.
    private const string LostTokenHash = "lost:";

    // Gives the logins of these plays that the directory lost a row again. Nobody can authenticate
    // with such a row, but the player stays in the World with it. The login that its account has
    // here was replaced by it in the lost seconds.
    public async Task TakeInAsync(
        OpeningRun run,
        IReadOnlyCollection<PlayReport> inWorld,
        CancellationToken cancellationToken)
    {
        var playing = inWorld
            .Where(report => report.AccountSessionId is not null && !report.LoginHasEnded)
            .DistinctBy(report => report.Play.AccountId)
            .ToArray();
        if (playing.Length == 0)
        {
            return;
        }

        var parameters = AccountSessionActivity.EndParameters(options, new
        {
            AccountSessionIds = playing.Select(report => report.AccountSessionId!.Value).ToArray(),
            AccountIds = playing.Select(report => report.Play.AccountId).ToArray()
        });
        const string lost = """
            unnest(@AccountSessionIds::uuid[], @AccountIds::uuid[]) as playing(id, account_id)
            join accounts account on account.id = playing.account_id
            where not exists (select 1 from account_sessions known where known.id = playing.id)
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ClosedDatabases.LockAsync(
            new PostgresTransactionScope(connection, transaction), run.Closings, cancellationToken);
        var replaced = (await connection.QueryAsync<LoginRow>(new CommandDefinition(
            $"""
            select {LoginRow.Columns}
            from account_sessions account_session
            where account_session.revoked_at is null
              and account_session.account_id in (select account.id from {lost})
            order by account_session.id
            for update of account_session;
            """,
            parameters,
            transaction,
            cancellationToken: cancellationToken))).AsList();
        if (!await EndAsync(
            run, connection, transaction, replaced, AccountSessionRevocationReason.SessionReplaced, cancellationToken))
        {
            return;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            $"""
            insert into account_sessions (id, account_id, token_hash, expires_at)
            select playing.id, account.id, '{LostTokenHash}' || playing.id,
                   now() + make_interval(secs => least(@SessionIdleLifetimeSeconds, @SessionMaximumLifetimeSeconds))
            from {lost}
            order by playing.id;
            """,
            parameters,
            transaction,
            cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
    }

    // Ends the logins of these plays that ended in the lost seconds, as their group heard: the
    // character's body is still in the World, and its player is not. One that the directory lost
    // had replaced every login that the account has here.
    public async Task EndEndedAsync(
        OpeningRun run,
        IReadOnlyCollection<PlayReport> inWorld,
        CancellationToken cancellationToken)
    {
        var over = inWorld.Where(report => report.AccountSessionId is not null && report.LoginHasEnded).ToArray();
        if (over.Length == 0)
        {
            return;
        }

        var parameters = new
        {
            Ids = over.Select(report => report.AccountSessionId!.Value).ToArray(),
            AccountIds = over.Select(report => report.Play.AccountId).ToArray()
        };
        const string lasting = $"""
            account_session.revoked_at is null
              and (account_session.id = any(@Ids)
                  or (not starts_with(account_session.token_hash, '{LostTokenHash}')
                      and account_session.account_id in (
                          select ended.account_id
                          from unnest(@Ids::uuid[], @AccountIds::uuid[]) as ended(id, account_id)
                          where not exists (select 1 from account_sessions known where known.id = ended.id))))
            """;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        if (!run.Corrects)
        {
            var count = await connection.ExecuteScalarAsync<int>(new CommandDefinition(
                $"select count(*)::integer from account_sessions account_session where {lasting};",
                parameters,
                cancellationToken: cancellationToken));
            if (count > 0)
            {
                run.Report($"{count} logins still work that ended in a group.");
            }

            return;
        }

        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ClosedDatabases.LockAsync(
            new PostgresTransactionScope(connection, transaction), run.Closings, cancellationToken);
        var ended = (await connection.QueryAsync<LoginRow>(new CommandDefinition(
            $"""
            select {LoginRow.Columns}
            from account_sessions account_session
            where {lasting}
            order by account_session.id
            for update of account_session;
            """,
            parameters,
            transaction,
            cancellationToken: cancellationToken))).AsList();
        if (await EndAsync(
            run, connection, transaction, ended, AccountSessionRevocationReason.SessionReplaced, cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public async Task RunAsync(OpeningRun run, CancellationToken cancellationToken)
    {
        if (!run.IsDirectoryClosed)
        {
            return;
        }

        if (run.Corrects)
        {
            while (await EndIdleAsync(run, cancellationToken))
            {
            }
        }
        else if (await CountIdleAsync(cancellationToken) is > 0 and var idle)
        {
            run.Report($"{idle} logins from before the directory went back still work.");
        }
    }

    // One batch of logins. False when none is left.
    private async Task<bool> EndIdleAsync(OpeningRun run, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await ClosedDatabases.LockAsync(
            new PostgresTransactionScope(connection, transaction), run.Closings, cancellationToken);
        var idle = (await connection.QueryAsync<LoginRow>(new CommandDefinition(
            $"""
            select {LoginRow.Columns}
            from account_sessions account_session
            where {IdleSql}
            order by account_session.id
            limit @Maximum
            for update of account_session;
            """,
            new { Maximum = OpeningRun.PageSize },
            transaction,
            cancellationToken: cancellationToken))).AsList();
        if (idle.Count == 0
            || !await EndAsync(
                run, connection, transaction, idle, AccountSessionRevocationReason.ManualRevoke, cancellationToken))
        {
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    // The cache hears of the end of a login before its commit, as with every login that ends.
    private async Task<bool> EndAsync(
        OpeningRun run,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IReadOnlyCollection<LoginRow> logins,
        string reason,
        CancellationToken cancellationToken)
    {
        if (logins.Count == 0)
        {
            return true;
        }

        if (!await sessionCache.PrepareRevocationsAsync(
            logins.Select(login => new AccountSessionCacheRevocation(login.Id, login.TokenHash, reason)).ToArray(),
            cancellationToken))
        {
            run.Report("The session cache does not answer, so the logins from before cannot end.");
            return false;
        }

        await connection.ExecuteAsync(new CommandDefinition(
            "update account_sessions set revoked_at = now(), revocation_reason = @Reason where id = any(@Ids);",
            new { Ids = logins.Select(login => login.Id).ToArray(), Reason = reason },
            transaction,
            cancellationToken: cancellationToken));
        await SocialAccountChanges.NoteAsync(
            new PostgresTransactionScope(connection, transaction),
            logins.Select(login => login.AccountId).ToArray(),
            cancellationToken);
        return true;
    }

    private async Task<int> CountIdleAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<int>(new CommandDefinition(
            $"select count(*)::integer from account_sessions account_session where {IdleSql};",
            cancellationToken: cancellationToken));
    }

    private sealed record LoginRow(Guid Id, Guid AccountId, string TokenHash)
    {
        public const string Columns = """
            account_session.id as "Id", account_session.account_id as "AccountId", account_session.token_hash as "TokenHash"
            """;
    }
}
