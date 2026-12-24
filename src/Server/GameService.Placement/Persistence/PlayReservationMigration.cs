namespace Mmorpg.GameService.Placement.Persistence;

internal static class PlayReservationMigration
{
    public const string Id = "202612251120_play_reservations";

    // The place that a worker keeps for a character that is still on its way to the group. A ticket
    // needs the character's row, so it cannot hold the place itself.
    public const string Sql = """
        alter table simulation_plays
            add column reserved_worker_id text null,
            add column reserved_runtime_id text null,
            add column reserved_until timestamptz null;

        create index ix_simulation_plays_reserved on simulation_plays (reserved_worker_id, reserved_until)
            where reserved_until is not null and ended_at is null;
        """;
}
