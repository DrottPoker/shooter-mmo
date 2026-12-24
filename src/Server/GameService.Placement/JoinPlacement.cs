using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Development;
using Npgsql;

namespace Mmorpg.GameService.Placement;

// The Shard and the worker that a join gets, and the versions and catalogs that this worker runs.
internal sealed record JoinPlacement(
    string ShardId,
    string ShardDisplayName,
    string WorldId,
    string FleetId,
    string FleetDisplayName,
    string RegionCode,
    string RuleSet,
    string WorkerId,
    string RuntimeId,
    string Host,
    int UdpPort,
    int Capacity,
    int ActivePlayers,
    int ProtocolVersion,
    string SimulationRevision,
    string CollisionRevision,
    string ItemCatalogRevision,
    string QuestCatalogRevision,
    string AbilityCatalogRevision,
    int? CompatibleProtocolVersion)
{
    public ShardResponse ToShardResponse()
    {
        return new ShardResponse(
            ShardId,
            ShardDisplayName,
            WorldId,
            FleetId,
            FleetDisplayName,
            RegionCode,
            RuleSet,
            true,
            ActivePlayers,
            Capacity);
    }

    public SimulationEndpointResponse ToEndpointResponse(int wireVersion)
    {
        return new SimulationEndpointResponse(
            WorkerId,
            RuntimeId,
            Host,
            UdpPort,
            wireVersion,
            SimulationRevision,
            CollisionRevision);
    }

    // The versions that the Shard's fresh, online worker reported, whatever its capacity, or null
    // when the Shard has no such worker, which the placement answers with shard_unavailable. A
    // Shard has at most one worker.
    public static async Task<WorkerVersions?> ReadWorkerVersionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string shardId,
        int heartbeatTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        var row = await connection.QuerySingleOrDefaultAsync<WorkerVersionsRow>(new CommandDefinition(
            """
            select worker.protocol_version as "ProtocolVersion",
                   worker.simulation_revision as "SimulationRevision",
                   shard.world_id as "WorldId",
                   worker.collision_revision as "CollisionRevision",
                   worker.compatible_protocol_version as "CompatibleProtocolVersion"
            from shards shard
            join simulation_assignments assignment
              on assignment.shard_id = shard.id
             and assignment.released_at is null
            join simulation_workers worker
              on worker.id = assignment.worker_id
             and worker.is_online
             and worker.last_heartbeat_at
                 + make_interval(secs => @HeartbeatTimeoutSeconds) > now()
            where shard.id = @ShardId;
            """,
            new { ShardId = shardId, HeartbeatTimeoutSeconds = heartbeatTimeoutSeconds },
            transaction,
            cancellationToken: cancellationToken));
        return row is null
            ? null
            : new WorkerVersions(
                row.ProtocolVersion,
                row.SimulationRevision,
                row.WorldId,
                row.CollisionRevision,
                row.CompatibleProtocolVersion);
    }

    // Development bot reservations exist only in GameService memory, so they are joined
    // in as parameters and count against capacity like database sessions and tickets. The
    // worker row lock serializes the joins of one worker from before they count until their
    // ticket is committed; FOR NO KEY UPDATE lets the foreign key insert of a redeemed session
    // through. The place that the play itself has reserved is its own.
    public static async Task<JoinPlacement?> SelectAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid playId,
        string shardId,
        int heartbeatTimeoutSeconds,
        IReadOnlyList<DevelopmentSimulationBotReservation> botReservations,
        CancellationToken cancellationToken)
    {
        // Lock first, count after. A statement counts what its snapshot shows, and waiting
        // for a row lock does not renew that snapshot, so a join that waited inside the
        // counting statement would count without the ticket of the join it waited for.
        await connection.ExecuteAsync(new CommandDefinition(
            """
            select worker.id
            from simulation_assignments assignment
            join simulation_workers worker on worker.id = assignment.worker_id
            where assignment.shard_id = @ShardId
              and assignment.released_at is null
            for no key update of worker;
            """,
            new { ShardId = shardId },
            transaction,
            cancellationToken: cancellationToken));

        const string sql = """
            select shard.id as "ShardId",
                   shard.display_name as "ShardDisplayName",
                   shard.world_id as "WorldId",
                   fleet.id as "FleetId",
                   fleet.display_name as "FleetDisplayName",
                   fleet.region_code as "RegionCode",
                   shard.rule_set as "RuleSet",
                   worker.id as "WorkerId",
                   worker.runtime_id as "RuntimeId",
                   worker.host as "Host",
                   worker.udp_port as "UdpPort",
                   worker.max_connections as "Capacity",
                   greatest(
                       worker.active_connections,
                       session_usage.active_players + bot_usage.active_sessions)
                       as "ActivePlayers",
                   worker.protocol_version as "ProtocolVersion",
                   worker.simulation_revision as "SimulationRevision",
                   worker.collision_revision as "CollisionRevision",
                   worker.item_catalog_revision as "ItemCatalogRevision",
                   worker.quest_catalog_revision as "QuestCatalogRevision",
                   worker.ability_catalog_revision as "AbilityCatalogRevision",
                   worker.compatible_protocol_version as "CompatibleProtocolVersion"
            from shards shard
            join fleets fleet on fleet.id = shard.fleet_id and fleet.is_enabled
            join simulation_assignments assignment
              on assignment.shard_id = shard.id
             and assignment.released_at is null
            join simulation_workers worker
              on worker.id = assignment.worker_id
             and worker.is_online
             and worker.last_heartbeat_at
                 + make_interval(secs => @HeartbeatTimeoutSeconds) > now()
            cross join lateral (
                select count(*)::integer as active_players
                from character_simulation_sessions simulation_session
                where simulation_session.simulation_worker_id = worker.id
                  and simulation_session.worker_runtime_id = worker.runtime_id
                  and simulation_session.released_at is null
                  and worker.session_lease_expires_at > now()
            ) session_usage
            cross join lateral (
                select count(*)::integer as pending_tickets
                from simulation_join_tickets pending_ticket
                where pending_ticket.simulation_worker_id = worker.id
                  and pending_ticket.worker_runtime_id = worker.runtime_id
                  and pending_ticket.consumed_at is null
                  and pending_ticket.simulation_session_id is null
                  and pending_ticket.expires_at > now()
            ) ticket_usage
            cross join lateral (
                select count(*)::integer as reserved_places
                from simulation_plays reserved_play
                where reserved_play.reserved_worker_id = worker.id
                  and reserved_play.reserved_runtime_id = worker.runtime_id
                  and reserved_play.reserved_until > now()
                  and reserved_play.ended_at is null
                  and reserved_play.id <> @PlayId
            ) reservation_usage
            cross join lateral (
                select coalesce(sum(bot.active_sessions), 0)::integer as active_sessions,
                       coalesce(sum(bot.pending_tickets), 0)::integer as pending_tickets
                from unnest(
                    @BotWorkerIds::text[],
                    @BotRuntimeIds::text[],
                    @BotActiveSessions::integer[],
                    @BotPendingTickets::integer[])
                    as bot(worker_id, runtime_id, active_sessions, pending_tickets)
                where bot.worker_id = worker.id
                  and bot.runtime_id = worker.runtime_id
            ) bot_usage
            where shard.id = @ShardId
              and shard.is_enabled
              and greatest(
                      worker.active_connections,
                      session_usage.active_players + bot_usage.active_sessions)
                  + ticket_usage.pending_tickets
                  + reservation_usage.reserved_places
                  + bot_usage.pending_tickets
                  < worker.max_connections
            order by (
                worker.active_connections::numeric
                / greatest(worker.max_connections, 1)) asc,
                worker.id asc
            for no key update of worker
            limit 1;
            """;

        var placement = await connection.QuerySingleOrDefaultAsync<JoinPlacement>(new CommandDefinition(
            sql,
            new
            {
                PlayId = playId,
                ShardId = shardId,
                HeartbeatTimeoutSeconds = heartbeatTimeoutSeconds,
                BotWorkerIds = botReservations.Select(value => value.WorkerId).ToArray(),
                BotRuntimeIds = botReservations.Select(value => value.WorkerRuntimeId).ToArray(),
                BotActiveSessions = botReservations.Select(value => value.ActiveSessions).ToArray(),
                BotPendingTickets = botReservations.Select(value => value.PendingTickets).ToArray()
            },
            transaction,
            cancellationToken: cancellationToken));
        if (placement is null)
        {
            return null;
        }

        // The lock re-reads the worker row but not the joined assignment row, so a worker
        // that moved to another Shard meanwhile is caught by a fresh read after the lock.
        var stillAssigned = await connection.ExecuteScalarAsync<bool>(new CommandDefinition(
            """
            select exists (
                select 1
                from simulation_assignments assignment
                join simulation_workers worker on worker.id = assignment.worker_id
                where assignment.worker_id = @WorkerId
                  and assignment.shard_id = @ShardId
                  and assignment.released_at is null
                  and worker.runtime_id = @RuntimeId);
            """,
            new { placement.WorkerId, placement.ShardId, placement.RuntimeId },
            transaction,
            cancellationToken: cancellationToken));
        return stillAssigned ? placement : null;
    }

    public static async Task<JoinPlacement?> SelectReconnectAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        AccountSimulationSession session,
        int heartbeatTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        const string sql = """
            select shard.id as "ShardId",
                   shard.display_name as "ShardDisplayName",
                   shard.world_id as "WorldId",
                   fleet.id as "FleetId",
                   fleet.display_name as "FleetDisplayName",
                   fleet.region_code as "RegionCode",
                   shard.rule_set as "RuleSet",
                   worker.id as "WorkerId",
                   worker.runtime_id as "RuntimeId",
                   worker.host as "Host",
                   worker.udp_port as "UdpPort",
                   worker.max_connections as "Capacity",
                   worker.active_connections as "ActivePlayers",
                   worker.protocol_version as "ProtocolVersion",
                   worker.simulation_revision as "SimulationRevision",
                   worker.collision_revision as "CollisionRevision",
                   worker.item_catalog_revision as "ItemCatalogRevision",
                   worker.quest_catalog_revision as "QuestCatalogRevision",
                   worker.ability_catalog_revision as "AbilityCatalogRevision",
                   worker.compatible_protocol_version as "CompatibleProtocolVersion"
            from shards shard
            join fleets fleet on fleet.id = shard.fleet_id and fleet.is_enabled
            join simulation_workers worker
              on worker.id = @WorkerId
             and worker.runtime_id = @WorkerRuntimeId
             and worker.is_online
             and worker.last_heartbeat_at
                 + make_interval(secs => @HeartbeatTimeoutSeconds) > now()
            join simulation_assignments assignment
              on assignment.worker_id = worker.id
             and assignment.shard_id = shard.id
             and assignment.released_at is null
            where shard.id = @ShardId
              and shard.is_enabled
            for no key update of worker;
            """;

        return await connection.QuerySingleOrDefaultAsync<JoinPlacement>(new CommandDefinition(
            sql,
            new
            {
                session.ShardId,
                WorkerId = session.SimulationWorkerId,
                session.WorkerRuntimeId,
                HeartbeatTimeoutSeconds = heartbeatTimeoutSeconds
            },
            transaction,
            cancellationToken: cancellationToken));
    }

    // Holds the enabled Shard FOR KEY SHARE, the lock that the ticket's foreign key takes
    // anyway: it lets other joins, ticket redeems, corpses, and the worker's heartbeat through
    // and waits only for a World rebind, which holds the row FOR UPDATE.
    public static async Task<bool> LockShardAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string shardId,
        CancellationToken cancellationToken)
    {
        var lockedShardId = await connection.QuerySingleOrDefaultAsync<string>(
            new CommandDefinition(
                """
                select shard.id
                from shards shard
                join fleets fleet on fleet.id = shard.fleet_id
                where shard.id = @ShardId
                  and shard.is_enabled
                  and shard.world_id is not null
                  and fleet.is_enabled
                for key share of shard;
                """,
                new { ShardId = shardId },
                transaction,
                cancellationToken: cancellationToken));

        return lockedShardId is not null;
    }

    private sealed record WorkerVersionsRow(
        int ProtocolVersion,
        string SimulationRevision,
        string WorldId,
        string CollisionRevision,
        int? CompatibleProtocolVersion);
}
