namespace Mmorpg.GameService.Characters.Persistence;

internal static class CharacterDepartureMigration
{
    public const string Id = "202612251300_character_departures";

    // A character that moved away keeps its row, because its corpses and the history here name it.
    //
    // A departure decides a move once: the character was sealed, with everything that it had in the
    // package, or this move never seals it, with the reason. A package is settled once it arrived,
    // and retention deletes nothing else: somebody waits for the package, and without its refusal a
    // late call could still seal the character.
    //
    // The needs of a package are the definitions that it names, so a release can ask for them
    // without reading the packages.
    //
    // CurrencyTransferKindMigration checks the old rows of the ledger, because this migration holds
    // the characters meanwhile.
    public const string Sql = """
        alter table characters
            add column moved_away_at timestamptz null;

        create table character_departures (
            move_id uuid primary key,
            character_id uuid not null,
            home_number bigint not null,
            to_group text not null,
            format integer null,
            content text null,
            checksum text null,
            needs jsonb null,
            refusal_code text null,
            refusal_reason text null,
            decided_at timestamptz not null default clock_timestamp(),
            settled_at timestamptz null,
            constraint ck_character_departures_package check (
                (content is null) = (format is null)
                and (content is null) = (checksum is null)
                and (content is null) = (needs is null)),
            constraint ck_character_departures_refusal check (
                (content is null) = (refusal_code is not null)
                and (refusal_code is null) = (refusal_reason is null)),
            constraint ck_character_departures_settled check (content is not null or settled_at is null)
        );

        create index ix_character_departures_character_id on character_departures (character_id);
        create index ix_character_departures_settled_at on character_departures (settled_at, move_id)
            where settled_at is not null;

        alter table character_arrivals
            add column needs jsonb null;

        alter table character_currency_ledger
            drop constraint ck_character_currency_ledger_source_kind,
            add constraint ck_character_currency_ledger_source_kind
                check (source_kind in (
                    'opening_balance',
                    'starting_balance',
                    'vendor_purchase',
                    'vendor_sale',
                    'insurance',
                    'development',
                    'quest_reward',
                    'admin_grant',
                    'mob_kill',
                    'transfer_out',
                    'transfer_in')) not valid;
        """;
}
