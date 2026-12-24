namespace Mmorpg.GameService.Characters.Persistence;

internal static class SetAsideDepartureMigration
{
    public const string Id = "202612251410_set_aside_departures";

    // The opening check takes a character out of a group whose database came back from an earlier
    // moment, when a newer home of it exists. Its package is kept for support and goes nowhere.
    public const string Sql = """
        alter table character_departures
            add column is_set_aside boolean not null default false,
            add constraint ck_character_departures_set_aside check (
                not is_set_aside or (content is not null and settled_at is null));
        """;
}
