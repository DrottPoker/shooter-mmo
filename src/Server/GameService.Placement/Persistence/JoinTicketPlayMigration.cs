namespace Mmorpg.GameService.Placement.Persistence;

internal static class JoinTicketPlayMigration
{
    public const string Id = "202612251005_join_ticket_plays";

    // The play that a ticket belongs to. A column of its own transaction, because a join locks the
    // tickets and the simulation sessions together, and a migration that did too could meet one in
    // a deadlock.
    public const string Sql = """
        alter table simulation_join_tickets add column play_id uuid null;
        """;
}
