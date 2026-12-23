using Dapper;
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

    public static Task NoteAccountAsync(
        PostgresTransactionScope scope,
        Guid accountId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return scope.Connection.ExecuteAsync(new CommandDefinition(
            NoteSql("""
                select id
                from character_simulation_sessions
                where account_id = @AccountId
                  and released_at is null
                """) + ";",
            new { AccountId = accountId },
            scope.Transaction,
            cancellationToken: cancellationToken));
    }
}
