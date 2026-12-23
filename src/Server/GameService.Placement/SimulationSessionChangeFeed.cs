using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Contracts;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// Hands a worker the changes of its sessions that SimulationSessionNotes names, with every
// registry heartbeat until the worker confirms them.
internal sealed class SimulationSessionChangeFeed(NpgsqlDataSource dataSource)
{
    // The most changes that one answer names.
    public const int MaximumChanges = 500;

    // The most confirmations that one heartbeat holds, a whole answer and the one after it that
    // the worker already applied when the heartbeat before was lost.
    public const int MaximumConfirmations = 2 * MaximumChanges;

    // Forgets the confirmed notes and those of released sessions, and reads what remains. A note
    // that a producer holds is getting a new revision, so the confirmation of the old one says
    // nothing about it and skips it.
    public async Task<SimulationSessionChange[]> ExchangeAsync(
        string workerId,
        long sessionLeaseEpoch,
        IReadOnlyCollection<SimulationSessionChangeConfirmation> confirmed,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(confirmed);
        var sql = $"""
            with forgotten as materialized (
                select note.simulation_session_id
                from simulation_session_notes note
                join character_simulation_sessions simulation_session
                  on simulation_session.id = note.simulation_session_id
                left join unnest(@ConfirmedIds::uuid[], @ConfirmedRevisions::bigint[])
                    as confirmed(simulation_session_id, revision)
                  on confirmed.simulation_session_id = note.simulation_session_id
                 and confirmed.revision = note.revision
                where simulation_session.simulation_worker_id = @WorkerId
                  and (confirmed.revision is not null or simulation_session.released_at is not null)
                for update of note skip locked
            )
            delete from simulation_session_notes note
            using forgotten
            where note.simulation_session_id = forgotten.simulation_session_id;

            select note.simulation_session_id as "SimulationSessionId",
                   note.revision as "Revision",
                   simulation_session.session_generation as "SessionGeneration",
                   {SimulationAccountSessionEndSql.Of("simulation_session")} as "AccountSessionEnd",
                   policy.chat_muted_until as "ChatMutedUntil",
                   policy.chat_mute_reason as "ChatMuteReason",
                   coalesce(filter.revision, 0) as "BlockRevision",
                   filter.blocked as "BlockedAccounts"
            from simulation_session_notes note
            join character_simulation_sessions simulation_session
              on simulation_session.id = note.simulation_session_id
            join {AccountsSql.ChatPolicy} policy on policy.id = simulation_session.account_id
            left join social_block_filters filter on filter.account_id = simulation_session.account_id
            where simulation_session.simulation_worker_id = @WorkerId
              and simulation_session.session_lease_epoch = @SessionLeaseEpoch
              and simulation_session.released_at is null
            order by note.revision
            limit @MaximumChanges;
            """;

        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<ChangeRow>(new CommandDefinition(
            sql,
            new
            {
                WorkerId = workerId,
                SessionLeaseEpoch = sessionLeaseEpoch,
                ConfirmedIds = confirmed.Select(change => change.SimulationSessionId).ToArray(),
                ConfirmedRevisions = confirmed.Select(change => change.Revision).ToArray(),
                MaximumChanges
            },
            cancellationToken: cancellationToken));
        return rows.Select(row => row.ToChange()).ToArray();
    }

    private sealed record ChangeRow(
        Guid SimulationSessionId,
        long Revision,
        long SessionGeneration,
        SimulationAccountSessionEnd? AccountSessionEnd,
        DateTime? ChatMutedUntil,
        string? ChatMuteReason,
        long BlockRevision,
        Array? BlockedAccounts)
    {
        public SimulationSessionChange ToChange()
        {
            return new SimulationSessionChange(
                SimulationSessionId,
                Revision,
                SessionGeneration,
                new SimulationSessionFacts(
                    AccountSessionEnd is { } end ? SimulationAccountSessionEndCodes.Of(end) : null,
                    ChatMutedUntil,
                    ChatMuteReason,
                    BlockRevision,
                    (Guid[]?)BlockedAccounts));
        }
    }
}
