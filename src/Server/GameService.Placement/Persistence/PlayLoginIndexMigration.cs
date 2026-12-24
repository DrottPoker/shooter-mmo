namespace Mmorpg.GameService.Placement.Persistence;

internal static class PlayLoginIndexMigration
{
    public const string Id = "202612251511_play_login_index";

    public const string IndexName = "ix_simulation_plays_login";

    // Joins and releases write to the table all the time, so the index is built beside them.
    public const string Sql = """
        create index concurrently ix_simulation_plays_login on simulation_plays (login_token_hash)
            where ended_at is null and login_token_hash is not null;
        """;
}
