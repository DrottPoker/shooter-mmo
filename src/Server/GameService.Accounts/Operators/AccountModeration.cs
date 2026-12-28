using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Social;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Npgsql;

namespace Mmorpg.GameService.Accounts.Operators;

// What an operator does to an account. Minutes is how long a ban or a mute lasts; a ban without
// them has no end. The operation id makes a request that is sent again change nothing more.
internal sealed record AccountActionRequest(Guid OperationId, string? Reason, int? Minutes);

internal enum AccountAction
{
    Ban,
    Unban,
    Kick,
    Mute,
    Unmute
}

// Bans, kicks, and mutes accounts, and lifts bans and mutes. Every action is recorded in the
// transaction that carries it out, under the account's lock, so a login, a join, and two operators
// follow each other. A ban and a kick end the account's login as a logout does: the Shard Group of
// its character hears of it, and the worker ends the connection.
internal sealed class AccountModeration(
    NpgsqlDataSource dataSource,
    SessionService sessions,
    SessionRevocationBulkhead revocationBulkhead,
    ChatMutes mutes,
    AccountNotes notes,
    ILogger<AccountModeration> logger)
{
    public const int MaximumReasonLength = 200;

    // Ten years, so a time that is computed from it stays in range.
    public const int MaximumMinutes = 10 * 366 * 24 * 60;

    private const string MuteReasonCode = "operator";

    public async Task<ServiceResult<bool>> ExecuteAsync(
        Guid accountId,
        AccountAction action,
        AccountActionRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var reason = request.Reason?.Trim();
        if (request.OperationId == Guid.Empty
            || reason is not { Length: > 0 and <= MaximumReasonLength }
            || request.Minutes is < 1 or > MaximumMinutes
            || (action == AccountAction.Mute && request.Minutes is null))
        {
            return ServiceResult<bool>.BadRequest(
                "invalid_operator_action",
                $"An action needs an operation id, a reason of at most {MaximumReasonLength} characters, and a valid time.");
        }

        // As in a logout, the slot is taken before the connection and given back before the wait
        // for the group.
        ServiceResult<bool> result;
        IReadOnlyList<PendingNotes> pendingNotes;
        using (var slot = action is AccountAction.Ban or AccountAction.Kick
            ? await revocationBulkhead.TryEnterAsync(cancellationToken)
            : null)
        {
            if (slot is null && action is AccountAction.Ban or AccountAction.Kick)
            {
                return ServiceResult<bool>.ServiceUnavailable(
                    AccountService.AuthBusyCode,
                    "Too many logins and logouts are being processed. Try again after the Retry-After interval.",
                    SessionRevocationBulkhead.RetryAfter);
            }

            try
            {
                (result, pendingNotes) = await StoreAsync(
                    accountId, action, request with { Reason = reason }, cancellationToken);
            }
            catch (SessionCacheInvalidationUnavailableException)
            {
                return ServiceResult<bool>.ServiceUnavailable(
                    "session_cache_invalidation_unavailable",
                    "The login could not be ended safely because the distributed session cache is unavailable.");
            }
        }

        await notes.SendAsync(pendingNotes);
        if (result.Succeeded)
        {
            logger.LogInformation("[OPERATOR] {Action} of account {AccountId}.", action, accountId);
        }

        return result;
    }

    private async Task<(ServiceResult<bool> Result, IReadOnlyList<PendingNotes> Notes)> StoreAsync(
        Guid accountId,
        AccountAction action,
        AccountActionRequest request,
        CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var scope = new PostgresTransactionScope(connection, transaction);
        if (await connection.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
            AccountLocks.LockSql, new { AccountId = accountId }, transaction, cancellationToken: cancellationToken)) is null)
        {
            return (ServiceResult<bool>.NotFound("account_not_found", "Account was not found."), []);
        }

        var parameters = new
        {
            Id = request.OperationId,
            AccountId = accountId,
            Action = NameOf(action),
            request.Reason,
            Minutes = action is AccountAction.Ban or AccountAction.Mute ? request.Minutes : null
        };
        if (await RecordAsync(scope, parameters, cancellationToken) is { } answered)
        {
            return (answered, []);
        }

        // Leaving without a commit takes the record back, too.
        IReadOnlyList<PendingNotes> pendingNotes = [];
        switch (action)
        {
            case AccountAction.Ban:
                await ExecuteSqlAsync(
                    """
                    insert into account_bans (account_id, reason, banned_until)
                    values (@AccountId, @Reason, now() + make_interval(mins => @Minutes))
                    on conflict (account_id) do update
                    set reason = excluded.reason, banned_at = excluded.banned_at, banned_until = excluded.banned_until;
                    """);
                (_, pendingNotes) = await EndLoginAsync(scope, accountId, cancellationToken);
                break;
            case AccountAction.Unban:
                if (await ExecuteSqlAsync(
                    $"delete from account_bans ban where ban.account_id = @AccountId and {AccountBans.CountsSql};") == 0)
                {
                    return (ServiceResult<bool>.Conflict("account_not_banned", "The account is not banned."), []);
                }

                break;
            case AccountAction.Kick:
                (var ended, pendingNotes) = await EndLoginAsync(scope, accountId, cancellationToken);
                if (!ended)
                {
                    return (ServiceResult<bool>.Conflict("account_not_logged_in", "The account has no login to end."), []);
                }

                break;
            case AccountAction.Mute:
                pendingNotes = await mutes.SetAsync(
                    scope, accountId, new ChatMute(request.Minutes!.Value, MuteReasonCode), cancellationToken) ?? [];
                break;
            case AccountAction.Unmute:
                if (!await connection.QuerySingleAsync<bool>(new CommandDefinition(
                    "select coalesce(chat_muted_until > now(), false) from accounts where id = @AccountId;",
                    parameters,
                    transaction,
                    cancellationToken: cancellationToken)))
                {
                    return (ServiceResult<bool>.Conflict("account_not_muted", "The account is not muted."), []);
                }

                pendingNotes = await mutes.SetAsync(scope, accountId, null, cancellationToken) ?? [];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "The action is unknown.");
        }

        await transaction.CommitAsync(cancellationToken);
        return (ServiceResult<bool>.Ok(true), pendingNotes);

        Task<int> ExecuteSqlAsync(string sql) => connection.ExecuteAsync(
            new CommandDefinition(sql, parameters, transaction, cancellationToken: cancellationToken));
    }

    // Null when the action is new, else the answer to a request that came before.
    private static async Task<ServiceResult<bool>?> RecordAsync(
        PostgresTransactionScope scope,
        object parameters,
        CancellationToken cancellationToken)
    {
        if (await scope.Connection.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
            """
            insert into operator_actions (id, account_id, action, reason, until)
            values (@Id, @AccountId, @Action, @Reason, now() + make_interval(mins => @Minutes))
            on conflict (id) do nothing
            returning id;
            """,
            parameters,
            scope.Transaction,
            cancellationToken: cancellationToken)) is not null)
        {
            return null;
        }

        // The row was written with one now(), so its two times give back how long the action lasts.
        var isRepeat = await scope.Connection.QuerySingleAsync<bool>(new CommandDefinition(
            """
            select exists (
                select 1 from operator_actions
                where id = @Id and account_id = @AccountId and action = @Action and reason = @Reason
                  and until is not distinct from created_at + make_interval(mins => @Minutes));
            """,
            parameters,
            scope.Transaction,
            cancellationToken: cancellationToken));
        return isRepeat
            ? ServiceResult<bool>.Ok(true)
            : ServiceResult<bool>.Conflict("operation_conflict", "The operation id belongs to another action.");
    }

    private async Task<(bool Ended, IReadOnlyList<PendingNotes> Notes)> EndLoginAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        var ended = await sessions.EndActiveSessionsAsync(
            scope, accountId, AccountSessionRevocationReason.ManualRevoke, cancellationToken);
        if (ended.Count == 0)
        {
            return (false, []);
        }

        var pendingNotes = await notes.AddAsync(
            scope,
            accountId,
            ended.Select(id => new EndedLogin(id, AccountSessionRevocationReason.ManualRevoke)).ToArray(),
            cancellationToken);
        await SocialAccountChanges.NoteAsync(scope, [accountId], cancellationToken);
        return (true, pendingNotes);
    }

    private static string NameOf(AccountAction action)
    {
        return action.ToString().ToLowerInvariant();
    }
}
