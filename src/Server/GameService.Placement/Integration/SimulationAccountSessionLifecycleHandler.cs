using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Placement.Integration;

// Ends simulation access in the same transaction that ends the account session. A pending join
// ticket of the ended session is consumed. A simulation session is not released but marked: the
// character's body stays in the world its full time on the worker, which releases the session when
// the body goes, while everything a client asks for on the session is refused. The worker ends the
// connection when its next registry heartbeat names the change, or at the first refusal.
//
// The ticket comes first, in the order in which a ticket consume locks the two. A consume under way
// holds the ticket, so this waits for it and the statement after it sees the session that the
// consume created; a consume that comes later finds the ticket used up. That is why a consume asks
// nothing of the directory.
internal sealed class SimulationAccountSessionLifecycleHandler : IAccountSessionLifecycleHandler
{
    public Task OnSessionsReplacedAsync(
        PostgresTransactionScope scope,
        AccountSessionsReplaced sessionsReplaced,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionsReplaced);
        return EndAccessAsync(
            scope,
            "account_id = @Id",
            sessionsReplaced.AccountId,
            AccountSessionRevocationReason.SessionReplaced,
            cancellationToken);
    }

    public Task OnSessionRevokedAsync(
        PostgresTransactionScope scope,
        AccountSessionRevoked sessionRevoked,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sessionRevoked);
        return EndAccessAsync(
            scope,
            "account_session_id = @Id",
            sessionRevoked.AccountSessionId,
            sessionRevoked.Reason,
            cancellationToken);
    }

    // The mark keeps its first time and reason. A reason without a mark is left from a session that
    // a reconnect gave a new login, so it does not count. The transaction may have begun before the
    // consume that it waited for, and the mark never lies before the session.
    private static Task EndAccessAsync(
        PostgresTransactionScope scope,
        string condition,
        Guid id,
        string reason,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var batch = new PostgresBatch(scope);
        batch.Execute(
            $"""
            update simulation_join_tickets
            set consumed_at = now(),
                transport_key = null
            where {condition} and consumed_at is null;
            """,
            new { Id = id });
        batch.Execute(
            $"""
            with marked_session as (
                update character_simulation_sessions
                set account_session_ended_at = coalesce(account_session_ended_at, greatest(now(), created_at)),
                    account_session_end_reason = {SimulationAccountSessionEndSql.FirstReason("@Reason")}
                where {condition} and released_at is null
                returning id
            )
            {SimulationSessionNotes.NoteSql("select id from marked_session")};
            """,
            new { Id = id, Reason = reason });
        return batch.ExecuteAsync(cancellationToken);
    }
}
