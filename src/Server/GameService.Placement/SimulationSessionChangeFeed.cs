using Dapper;
using Mmorpg.GameService.Placement.Contracts;
using Mmorpg.GameService.Platform.Http;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// Hands a worker the changes of its sessions that SimulationSessionNotes names, with every
// registry heartbeat until the worker confirms them.
internal sealed class SimulationSessionChangeFeed(NpgsqlDataSource dataSource, SimulationAccounts accounts)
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
                   simulation_session.account_id as "AccountId",
                   account.account_id is not null as "AccountIsKnown",
                   account.chat_muted_until as "ChatMutedUntil",
                   account.chat_mute_reason as "ChatMuteReason",
                   coalesce(account.block_revision, 0) as "BlockRevision",
                   account.blocked_accounts as "BlockedAccounts"
            from simulation_session_notes note
            join character_simulation_sessions simulation_session
              on simulation_session.id = note.simulation_session_id
            left join simulation_accounts account on account.account_id = simulation_session.account_id
            where simulation_session.simulation_worker_id = @WorkerId
              and simulation_session.session_lease_epoch = @SessionLeaseEpoch
              and simulation_session.released_at is null
            order by note.revision
            limit @MaximumChanges;
            """;

        var command = new CommandDefinition(
            sql,
            new
            {
                WorkerId = workerId,
                SessionLeaseEpoch = sessionLeaseEpoch,
                ConfirmedIds = confirmed.Select(change => change.SimulationSessionId).ToArray(),
                ConfirmedRevisions = confirmed.Select(change => change.Revision).ToArray(),
                MaximumChanges
            },
            cancellationToken: cancellationToken);
        var rows = await ReadAsync(command, cancellationToken);
        var unknown = rows.Where(row => !row.AccountIsKnown).Select(row => row.AccountId).ToArray();
        if (unknown.Length > 0)
        {
            // Sessions that GameService from before the directory created. Confirming twice is
            // harmless, so the exchange runs again with their copies in place. Without the
            // directory the next heartbeat asks again.
            try
            {
                await accounts.EnsureAsync(unknown, cancellationToken);
                rows = await ReadAsync(command, cancellationToken);
            }
            catch (ServiceUnavailableException)
            {
            }
        }

        return rows.Where(row => row.AccountIsKnown).Select(row => row.ToChange()).ToArray();
    }

    private async Task<IReadOnlyList<ChangeRow>> ReadAsync(CommandDefinition command, CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<ChangeRow>(command)).AsList();
    }

    private sealed record ChangeRow(
        Guid SimulationSessionId,
        long Revision,
        long SessionGeneration,
        SimulationAccountSessionEnd? AccountSessionEnd,
        Guid AccountId,
        bool AccountIsKnown,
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
