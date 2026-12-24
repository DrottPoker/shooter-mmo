namespace Mmorpg.GameService.Accounts.Persistence;

internal static class CharacterBirthMigration
{
    public const string Id = "202612251100_character_births";

    // The directory creates a character alone: its entry holds the look that it is born with, which
    // is the package of its first move. GameService from before writes no such look, and its
    // characters have a home from the start. An entry also remembers the highest home number that a
    // move was given, because a number is never given twice.
    //
    // A move brings a character to another group. It is open until the directory knows where the
    // character lives, and a character has one open move at most.
    //
    // A preview is what character select shows when the character's home does not answer.
    public const string Sql = """
        alter table account_characters
            add column birth_look jsonb null,
            add column last_move_number bigint null;
        create index ix_account_characters_without_home on account_characters (created_at)
            where home_number = 0;

        create table character_moves (
            id uuid primary key,
            character_id uuid not null references account_characters(id) on delete cascade,
            from_group text null,
            from_number bigint not null,
            to_group text not null,
            to_number bigint not null,
            started_at timestamptz not null default clock_timestamp(),
            ended_at timestamptz null,
            has_arrived boolean null,
            constraint ck_character_moves_numbers check (to_number > from_number),
            constraint ck_character_moves_end check ((ended_at is null) = (has_arrived is null))
        );

        create unique index ux_character_moves_open on character_moves (character_id)
            where ended_at is null;
        create index ix_character_moves_character_id on character_moves (character_id);
        create index ix_character_moves_unfinished on character_moves (started_at, id)
            where ended_at is null;
        create index ix_character_moves_ended_at on character_moves (ended_at, id)
            where ended_at is not null;

        create table account_character_previews (
            character_id uuid primary key references account_characters(id) on delete cascade,
            home_number bigint not null,
            read_at timestamptz not null,
            preview jsonb not null
        );
        """;
}
