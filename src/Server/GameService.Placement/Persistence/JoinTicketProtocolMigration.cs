namespace Mmorpg.GameService.Placement.Persistence;

internal static class JoinTicketProtocolMigration
{
    public const string Id = "202612181800_join_ticket_protocol";

    // Pre-upgrade tickets were issued only for a matching worker.
    public const string Sql = """
        alter table simulation_workers add column compatible_protocol_version integer;
        alter table simulation_join_tickets add column protocol_version integer;
        update simulation_join_tickets ticket
        set protocol_version = worker.protocol_version
        from simulation_workers worker
        where ticket.simulation_worker_id = worker.id and ticket.worker_runtime_id = worker.runtime_id
            and ticket.consumed_at is null and ticket.expires_at > now();
        """;
}
