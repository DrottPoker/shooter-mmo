namespace Mmorpg.GameService.Placement.Persistence;

internal static class PlayLoginMigration
{
    public const string Id = "202612251510_play_logins";

    // The login of the play's last order, with the hash of its token, so the group knows who a
    // player in the World is without the directory. A play from before this has neither, and the
    // directory is asked until the player joins again.
    public const string Sql = """
        alter table simulation_plays
            add column account_session_id uuid null,
            add column login_token_hash text null;

        create index ix_simulation_plays_login on simulation_plays (login_token_hash)
            where ended_at is null and login_token_hash is not null;
        """;
}
