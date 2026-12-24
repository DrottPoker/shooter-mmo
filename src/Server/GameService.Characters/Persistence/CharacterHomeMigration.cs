namespace Mmorpg.GameService.Characters.Persistence;

internal static class CharacterHomeMigration
{
    public const string Id = "202612251110_character_homes";

    // The number of the home that this row is. Every character from before has never moved, and
    // GameService from before creates only such characters, so the default is right for both.
    //
    // An arrival is what a character brought along when it moved in, under the id of its move. One
    // that the group refused is stored too, without its package, so the same move can never arrive
    // later. Retention keeps those, because nothing else here would know the move.
    public const string Sql = """
        alter table characters
            add column home_number bigint not null default 1;

        create table character_arrivals (
            move_id uuid primary key,
            character_id uuid not null,
            home_number bigint not null,
            kind text not null,
            format integer not null,
            content text null,
            checksum text null,
            refusal_code text null,
            refusal_reason text null,
            arrived_at timestamptz not null default clock_timestamp(),
            constraint ck_character_arrivals_refusal check ((refusal_code is null) = (refusal_reason is null)),
            constraint ck_character_arrivals_package check (
                (content is null) = (refusal_code is not null) and (content is null) = (checksum is null))
        );

        create index ix_character_arrivals_character_id on character_arrivals (character_id);
        create index ix_character_arrivals_arrived_at on character_arrivals (arrived_at, move_id)
            where refusal_code is null;
        """;
}
