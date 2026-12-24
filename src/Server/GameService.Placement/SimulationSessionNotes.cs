using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Placement;

// Names the simulation sessions with a change that their worker must know: an ended account
// session, a chat mute, or a block filter. The worker's next registry heartbeats carry the change
// until the worker confirms its revision. A producer adds the note in the transaction that makes
// the change, after the change, so a change is never announced before it can be read.
internal static class SimulationSessionNotes
{
    // Adds or renews the note of every session that the given query of session ids returns.
    public static string NoteSql(string sessionIdsQuery)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionIdsQuery);
        return $"""
            insert into simulation_session_notes (simulation_session_id)
            {sessionIdsQuery}
            on conflict (simulation_session_id) do update set revision = default
            """;
    }

    // Adds the notes of the accounts' sessions to the caller's batch.
    public static void AddNoteAccounts(PostgresBatch batch, IReadOnlyCollection<Guid> accountIds)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(accountIds);
        batch.Execute(
            NoteSql("""
                select id
                from character_simulation_sessions
                where account_id = any(@AccountIds)
                  and released_at is null
                order by id
                """) + ";",
            new { AccountIds = accountIds.ToArray() });
    }
}
