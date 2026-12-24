namespace Mmorpg.GameService.Accounts.Persistence;

internal static class AccountCharacterMigration
{
    public const string Id = "202612240900_account_characters";

    // The directory's entry of a character: whose it is, its unique name, and its home. The home
    // number grows with every move between groups, and 0 means that the character has no home yet,
    // as docs/SCALING_DESIGN.md describes. The name of a deleted character stays taken, as it did
    // before.
    public const string Sql = """
        create table account_characters (
            id uuid primary key,
            account_id uuid not null references accounts(id) on delete cascade,
            name text not null,
            normalized_name text not null,
            home_group text null,
            home_number bigint not null,
            created_at timestamptz not null default now(),
            deleted_at timestamptz null,
            constraint account_characters_normalized_name_key unique (normalized_name),
            constraint ck_account_characters_home check (
                home_number >= 0 and (home_group is null) = (home_number = 0) and home_group <> '')
        );

        create index ix_account_characters_account_id on account_characters (account_id);
        """;
}
