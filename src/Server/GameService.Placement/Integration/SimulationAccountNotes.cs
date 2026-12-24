using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Database;
using Npgsql;

namespace Mmorpg.GameService.Placement.Integration;

// Stores what the directory notes about accounts that play in this group, in one transaction.
//
// Every note brings the facts of its account, which renew the group's copy when they are newer. A
// login that ended is remembered, its pending join ticket is used up, and its simulation session is
// marked. The session is not released: the character's body stays in the World its full time on the
// worker, which releases the session when the body goes, while everything a client asks for on the
// session is refused. The worker ends the connection when its next registry heartbeat names the
// change, or at the first refusal.
//
// The copy comes first, as in a join. A join that is on its way either holds it, so this waits and
// then sees the ticket, or finds the ended login. The ticket comes before the session, in the order
// in which a ticket consume locks the two. A consume under way holds the ticket, so this waits for
// it and the statement after it sees the session that the consume created; a consume that comes
// later finds the ticket used up. That is why a consume asks nothing of the directory.
internal sealed class SimulationAccountNotes(NpgsqlDataSource dataSource) : IGroupNotes
{
    public async Task StoreAsync(IReadOnlyCollection<AccountNote> notes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notes);
        if (notes.Count == 0)
        {
            return;
        }

        var facts = notes
            .GroupBy(note => note.Facts.AccountId)
            .Select(account => account.Select(note => note.Facts).MaxBy(fact => fact.Revision)!)
            .ToArray();
        var ended = notes
            .Where(note => note.EndedLogin is not null)
            .DistinctBy(note => note.EndedLogin!.AccountSessionId)
            .ToArray();
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var batch = new PostgresBatch(new PostgresTransactionScope(connection, transaction));
        SimulationAccounts.AddStoreMany(batch, facts);
        if (ended.Length > 0)
        {
            AddEndLogins(batch, ended);
        }

        // The worker asks for what is new of every one of the accounts, so a repeat costs a line in
        // its next heartbeat and changes nothing.
        SimulationSessionNotes.AddNoteAccounts(batch, facts.Select(fact => fact.AccountId).ToArray());
        await batch.ExecuteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    // The mark keeps its first time and reason. A reason without a mark is left from a session that
    // a reconnect gave a new login, so it does not count. The transaction may have begun before the
    // consume that it waited for, and the mark never lies before the session.
    private static void AddEndLogins(PostgresBatch batch, IReadOnlyCollection<AccountNote> ended)
    {
        var parameters = new
        {
            LoginIds = ended.Select(note => note.EndedLogin!.AccountSessionId).ToArray(),
            AccountIds = ended.Select(note => note.Facts.AccountId).ToArray(),
            Reasons = ended.Select(note => note.EndedLogin!.Reason).ToArray()
        };
        batch.Execute(
            """
            insert into simulation_ended_logins (account_session_id, account_id, end_reason)
            select ended.account_session_id, ended.account_id, ended.end_reason
            from unnest(@LoginIds::uuid[], @AccountIds::uuid[], @Reasons::text[])
                as ended(account_session_id, account_id, end_reason)
            order by ended.account_session_id
            on conflict (account_session_id) do nothing;
            """,
            parameters);
        batch.Execute(
            """
            with pending as materialized (
                select id
                from simulation_join_tickets
                where account_session_id = any(@LoginIds) and consumed_at is null
                order by id
                for no key update
            )
            update simulation_join_tickets ticket
            set consumed_at = now(),
                transport_key = null
            from pending
            where ticket.id = pending.id and ticket.consumed_at is null;
            """,
            parameters);
        batch.Execute(
            $"""
            with held as materialized (
                select simulation_session.id, ended.end_reason
                from character_simulation_sessions simulation_session
                join unnest(@LoginIds::uuid[], @Reasons::text[]) as ended(account_session_id, end_reason)
                  on ended.account_session_id = simulation_session.account_session_id
                where simulation_session.released_at is null
                order by simulation_session.id
                for no key update of simulation_session
            )
            update character_simulation_sessions simulation_session
            set account_session_ended_at = coalesce(account_session_ended_at, greatest(now(), created_at)),
                account_session_end_reason = {SimulationAccountSessionEndSql.FirstReason("held.end_reason")}
            from held
            where simulation_session.id = held.id;
            """,
            parameters);
    }
}
