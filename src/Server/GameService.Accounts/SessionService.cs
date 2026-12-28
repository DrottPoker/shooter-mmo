using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Redis;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Security;
using Npgsql;

namespace Mmorpg.GameService.Accounts;

internal sealed class SessionService(
    NpgsqlDataSource dataSource,
    AccountsModuleOptions options,
    AccountNotes notes,
    IAccountSessionCache? configuredSessionCache = null,
    RedisAccelerationMetrics? redisMetrics = null,
    SessionRevocationBulkhead? revocationBulkhead = null)
{
    private readonly IAccountSessionCache sessionCache =
        configuredSessionCache ?? NullAccountSessionCache.Instance;

    // A new session starts at its login, created_at, and ends after the idle lifetime unless
    // activity moves its end.
    public async Task<(Guid SessionId, string Token, DateTime ExpiresAt)> CreateSessionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        var token = TokenGenerator.CreateToken();
        var tokenHash = TokenGenerator.HashToken(token);
        var sessionId = Guid.NewGuid();

        const string sql = """
            insert into account_sessions (id, account_id, token_hash, expires_at)
            values (
                @Id,
                @AccountId,
                @TokenHash,
                least(
                    now() + make_interval(secs => @SessionIdleLifetimeSeconds),
                    now() + make_interval(secs => @SessionMaximumLifetimeSeconds)))
            returning expires_at;
            """;

        var expiresAt = await connection.QuerySingleAsync<DateTime>(new CommandDefinition(
            sql,
            AccountSessionActivity.EndParameters(
                options,
                new
                {
                    Id = sessionId,
                    AccountId = accountId,
                    TokenHash = tokenHash
                }),
            transaction,
            cancellationToken: cancellationToken));

        return (sessionId, token, expiresAt);
    }

    // The caller commits and then sends the notes about the logins that this one ended, without a
    // connection of its own.
    public async Task<(Guid SessionId, string Token, DateTime ExpiresAt, int ReplacedSessionCount, IReadOnlyList<PendingNotes> Notes)>
        ReplaceSessionAsync(
            NpgsqlConnection connection,
            NpgsqlTransaction transaction,
            Guid accountId,
            CancellationToken cancellationToken)
    {
        await connection.QuerySingleAsync<Guid>(new CommandDefinition(
            AccountLocks.LockSql,
            new { AccountId = accountId },
            transaction,
            cancellationToken: cancellationToken));

        var scope = new PostgresTransactionScope(connection, transaction);
        var replaced = await EndActiveSessionsAsync(
            scope, accountId, AccountSessionRevocationReason.SessionReplaced, cancellationToken);
        var pendingNotes = replaced.Count == 0
            ? []
            : await notes.AddAsync(
                scope,
                accountId,
                replaced.Select(id => new EndedLogin(id, AccountSessionRevocationReason.SessionReplaced)).ToArray(),
                cancellationToken);

        var session = await CreateSessionAsync(
            connection,
            transaction,
            accountId,
            cancellationToken);

        // SocialService hears of the account, too. Its note is the last lock of the transaction.
        await SocialAccountChanges.NoteAsync(scope, [accountId], cancellationToken);
        return (
            session.SessionId,
            session.Token,
            session.ExpiresAt,
            replaced.Count,
            pendingNotes);
    }

    // Ends what login the account has, which is at most one, and returns its id. The caller holds the
    // account's lock and a slot of the revocation bulkhead, and notes what ended. Throws
    // SessionCacheInvalidationUnavailableException when Redis cannot take the tombstones, and then the
    // caller's transaction must not commit.
    public async Task<IReadOnlyList<Guid>> EndActiveSessionsAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        string revocationReason,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);

        // Also a login past its end, because an open play may hold it and a request extend it meanwhile.
        const string activeSessionsSql = """
            select id as "SessionId",
                   token_hash as "TokenHash"
            from account_sessions
            where account_id = @AccountId
              and revoked_at is null
            for update;
            """;

        var activeSessions = (await scope.Connection.QueryAsync<ActiveAccountSessionRow>(
            new CommandDefinition(
                activeSessionsSql,
                new { AccountId = accountId },
                scope.Transaction,
                cancellationToken: cancellationToken)))
            .ToArray();
        var revocationsPrepared = await sessionCache.PrepareRevocationsAsync(
            activeSessions
                .Select(session => new AccountSessionCacheRevocation(
                    session.SessionId,
                    session.TokenHash,
                    revocationReason))
                .ToArray(),
            cancellationToken);
        if (!revocationsPrepared)
        {
            throw new SessionCacheInvalidationUnavailableException();
        }

        const string revokeSessionsSql = """
            update account_sessions
            set revoked_at = now(),
                revocation_reason = @RevocationReason
            where account_id = @AccountId
              and revoked_at is null
            returning id;
            """;

        return (await scope.Connection.QueryAsync<Guid>(new CommandDefinition(
            revokeSessionsSql,
            new { AccountId = accountId, RevocationReason = revocationReason },
            scope.Transaction,
            cancellationToken: cancellationToken))).AsList();
    }

    public async Task<AuthenticatedAccount?> AuthenticateTokenAsync(
        string token,
        CancellationToken cancellationToken)
    {
        var result = await ResolveTokenAsync(token, cancellationToken);
        return result.Account;
    }

    public Task<AccountSessionAuthenticationResult> ResolveTokenAsync(
        string token,
        CancellationToken cancellationToken,
        bool extend = true)
    {
        return ResolveTokenHashAsync(TokenGenerator.HashToken(token), cancellationToken, extend);
    }

    public async Task<AccountSessionAuthenticationResult> ResolveTokenHashAsync(
        string tokenHash,
        CancellationToken cancellationToken,
        bool extend = true)
    {
        // A cached session carries the end it had when it was cached and lives no longer than
        // the cache lifetime and that end, so a later end shows at the next resolve that reaches
        // PostgreSQL, and a revocation removes it through its tombstone.
        var cachedSession = await sessionCache.GetAsync(tokenHash, cancellationToken);
        if (cachedSession is
            {
                Status: AccountSessionCacheLookupStatus.Hit,
                Entry: not null
            })
        {
            return AccountSessionAuthenticationResult.Success(new AuthenticatedAccount(
                cachedSession.Entry.AccountId,
                cachedSession.Entry.Username,
                cachedSession.Entry.SessionId));
        }

        redisMetrics?.RecordSessionCacheDatabaseFallback();

        // A token that reaches PostgreSQL is activity: the same statement moves the end of a
        // session whose end has not passed, at most once an hour, and answers with the new end.
        // Whether the session is active reads the row as the statement found it.
        var sql = $"""
            with extended_session as (
                update account_sessions account_session
                set expires_at = {AccountSessionActivity.EndSql("account_session")}
                where @Extend and account_session.token_hash = @TokenHash
                  and account_session.expires_at > now()
                  and {AccountSessionActivity.ExtendsSql("account_session")}
                returning account_session.expires_at
            )
            select a.id as "AccountId",
                   a.username as "Username",
                   s.id as "SessionId",
                   coalesce((select extended_session.expires_at from extended_session), s.expires_at) as "ExpiresAt",
                   s.expires_at > now() as "Lasts",
                   exists (
                       select 1 from account_plays play
                       where play.account_id = s.account_id
                         and play.account_session_id = s.id
                         and play.ended_at is null) as "Plays",
                   s.revoked_at as "RevokedAt",
                   s.revocation_reason as "RevocationReason"
            from account_sessions s
            join accounts a on a.id = s.account_id
            where s.token_hash = @TokenHash;
            """;

        AccountSessionAuthenticationRow? session;
        await using (var connection = await dataSource.OpenConnectionAsync(cancellationToken))
        {
            session = await connection.QuerySingleOrDefaultAsync<AccountSessionAuthenticationRow>(
                new CommandDefinition(
                    sql,
                    AccountSessionActivity.EndParameters(options, new { TokenHash = tokenHash, Extend = extend }),
                    cancellationToken: cancellationToken));
        }

        if (session is null)
        {
            return AccountSessionAuthenticationResult.Invalid();
        }

        if (session.RevokedAt is not null)
        {
            return string.Equals(
                session.RevocationReason,
                AccountSessionRevocationReason.SessionReplaced,
                StringComparison.Ordinal)
                ? AccountSessionAuthenticationResult.Replaced()
                : AccountSessionAuthenticationResult.Invalid();
        }

        // An open play holds the session past its end, because its character is in the World.
        var expiresAt = session.ExpiresAt;
        if (!session.Lasts)
        {
            if (!session.Plays)
            {
                return AccountSessionAuthenticationResult.Invalid();
            }

            if (extend)
            {
                expiresAt = await ExtendHeldSessionAsync(session.SessionId, cancellationToken) ?? expiresAt;
            }
        }

        await sessionCache.TryStoreAsync(
            tokenHash,
            new AccountSessionCacheEntry(
                session.AccountId,
                session.Username,
                session.SessionId,
                expiresAt),
            cancellationToken);

        return AccountSessionAuthenticationResult.Success(new AuthenticatedAccount(
            session.AccountId,
            session.Username,
            session.SessionId));
    }

    // Moves the end of a session that a character in the World holds. Null when the end stays, as
    // at its maximum lifetime, or when a logout or a login came first.
    private async Task<DateTime?> ExtendHeldSessionAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return await connection.QuerySingleOrDefaultAsync<DateTime?>(new CommandDefinition(
            $"""
            update account_sessions account_session
            set expires_at = {AccountSessionActivity.EndSql("account_session")}
            where account_session.id = @SessionId
              and {AccountSessionActivity.ExtendsSql("account_session")}
            returning account_session.expires_at;
            """,
            AccountSessionActivity.EndParameters(options, new { SessionId = sessionId }),
            cancellationToken: cancellationToken));
    }

    public async Task<ServiceResult<bool>> RevokeAsync(
        Guid accountId,
        Guid sessionId,
        string revocationReason,
        CancellationToken cancellationToken)
    {
        if (revocationReason is not (
            AccountSessionRevocationReason.Logout
            or AccountSessionRevocationReason.ManualRevoke))
        {
            throw new ArgumentException("Revocation reason is invalid.", nameof(revocationReason));
        }

        // The tombstones go to Redis inside the transaction, so the slot that bounds how many
        // callers may be in that section is taken before the connection, as a login takes it. It is
        // given back before the wait for the group.
        ServiceResult<bool> result;
        IReadOnlyList<PendingNotes> pendingNotes;
        using (var revocationSlot = revocationBulkhead is null
            ? null
            : await revocationBulkhead.TryEnterAsync(cancellationToken))
        {
            if (revocationBulkhead is not null && revocationSlot is null)
            {
                return ServiceResult<bool>.ServiceUnavailable(
                    AccountService.AuthBusyCode,
                    "Too many logins and logouts are being processed. Try again after the Retry-After interval.",
                    SessionRevocationBulkhead.RetryAfter);
            }

            (result, pendingNotes) = await RevokeAndNoteAsync(accountId, sessionId, revocationReason, cancellationToken);
        }

        await notes.SendAsync(pendingNotes);
        return result;
    }

    private async Task<(ServiceResult<bool> Result, IReadOnlyList<PendingNotes> Notes)> RevokeAndNoteAsync(
        Guid accountId,
        Guid sessionId,
        string revocationReason,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

        // Lock the account first, in the same order as a login and a join.
        await connection.ExecuteAsync(new CommandDefinition(
            AccountLocks.LockSql,
            new { AccountId = accountId },
            transaction,
            cancellationToken: cancellationToken));

        // Also a login past its end, as a login revokes it.
        const string activeSessionSql = """
            select id as "SessionId",
                   token_hash as "TokenHash"
            from account_sessions
            where id = @SessionId
              and account_id = @AccountId
              and revoked_at is null
            for update;
            """;

        var activeSession = await connection.QuerySingleOrDefaultAsync<ActiveAccountSessionRow>(
            new CommandDefinition(
                activeSessionSql,
                new { AccountId = accountId, SessionId = sessionId },
                transaction,
                cancellationToken: cancellationToken));
        if (activeSession is not null)
        {
            var revocationPrepared = await sessionCache.PrepareRevocationsAsync(
                [new AccountSessionCacheRevocation(
                    activeSession.SessionId,
                    activeSession.TokenHash,
                    revocationReason)],
                cancellationToken);
            if (!revocationPrepared)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (ServiceResult<bool>.ServiceUnavailable(
                    "session_cache_invalidation_unavailable",
                    "The session could not be revoked safely because the distributed session cache is unavailable."), []);
            }
        }

        const string revokeSessionSql = """
            update account_sessions
            set revoked_at = coalesce(revoked_at, now()),
                revocation_reason = coalesce(revocation_reason, @RevocationReason)
            where id = @SessionId and account_id = @AccountId;
            """;

        var ownedSessions = await connection.ExecuteAsync(new CommandDefinition(
            revokeSessionSql,
            new
            {
                AccountId = accountId,
                SessionId = sessionId,
                RevocationReason = revocationReason
            },
            transaction,
            cancellationToken: cancellationToken));
        if (ownedSessions == 0)
        {
            // Another account's session id must not release its leases or tickets.
            // Report success so the response does not reveal foreign session ids.
            await transaction.RollbackAsync(cancellationToken);
            return (ServiceResult<bool>.Ok(true), []);
        }

        var scope = new PostgresTransactionScope(connection, transaction);
        var pendingNotes = await notes.AddAsync(
            scope,
            accountId,
            [new EndedLogin(sessionId, revocationReason)],
            cancellationToken);
        await SocialAccountChanges.NoteAsync(scope, [accountId], cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return (ServiceResult<bool>.Ok(true), pendingNotes);
    }

    public ValueTask TryCacheSessionAsync(
        Guid accountId,
        string username,
        Guid sessionId,
        string token,
        DateTime expiresAt,
        CancellationToken cancellationToken)
    {
        return sessionCache.TryStoreAsync(
            TokenGenerator.HashToken(token),
            new AccountSessionCacheEntry(accountId, username, sessionId, expiresAt),
            cancellationToken);
    }

    private sealed record AccountSessionAuthenticationRow(
        Guid AccountId,
        string Username,
        Guid SessionId,
        DateTime ExpiresAt,
        bool Lasts,
        bool Plays,
        DateTime? RevokedAt,
        string? RevocationReason);

    private sealed record ActiveAccountSessionRow(Guid SessionId, string TokenHash);
}

internal sealed class SessionCacheInvalidationUnavailableException : Exception
{
    public SessionCacheInvalidationUnavailableException()
        : base("Redis session revocation tombstones could not be stored.")
    {
    }
}

internal sealed record AccountSessionAuthenticationResult(
    AuthenticatedAccount? Account,
    string? ErrorCode,
    string? ErrorMessage)
{
    public static AccountSessionAuthenticationResult Success(AuthenticatedAccount account)
    {
        return new AccountSessionAuthenticationResult(account, null, null);
    }

    public static AccountSessionAuthenticationResult Invalid()
    {
        return new AccountSessionAuthenticationResult(
            null,
            AccountSessionErrorCode.InvalidToken,
            AccountSessionErrorCode.InvalidTokenMessage);
    }

    public static AccountSessionAuthenticationResult Replaced()
    {
        return new AccountSessionAuthenticationResult(
            null,
            AccountSessionErrorCode.SessionReplaced,
            AccountSessionErrorCode.SessionReplacedMessage);
    }
}
