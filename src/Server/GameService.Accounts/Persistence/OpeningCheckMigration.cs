namespace Mmorpg.GameService.Accounts.Persistence;

internal static class OpeningCheckMigration
{
    public const string Id = "202612251400_opening_checks";

    // A database that came back from an earlier moment is closed until the opening check has
    // compared it with the others. Its name is that of its Shard Group, or directory. A database that
    // is closed again gets a new closing_id, so a check never opens a closing that it did not see.
    //
    // A held character cannot play until somebody released it. A hold names what it is about: the
    // move that the character arrived with, or the closing in which it was found. It has no reference, because the
    // directory may not know the character. A released hold stays, so the same thing never holds the
    // character twice.
    public const string Sql = """
        create table closed_databases (
            name text primary key,
            closing_id uuid not null default gen_random_uuid(),
            closed_at timestamptz not null default clock_timestamp(),
            constraint ck_closed_databases_name check (name <> '')
        );

        create table character_holds (
            character_id uuid not null,
            source_id uuid not null,
            reason text not null,
            details jsonb not null,
            normalized_name text null,
            held_at timestamptz not null default clock_timestamp(),
            released_at timestamptz null,
            release_note text null,
            constraint pk_character_holds primary key (character_id, source_id),
            constraint ck_character_holds_release check ((released_at is null) = (release_note is null))
        );

        create index ix_character_holds_name on character_holds (normalized_name)
            where released_at is null and normalized_name is not null;
        """;
}
