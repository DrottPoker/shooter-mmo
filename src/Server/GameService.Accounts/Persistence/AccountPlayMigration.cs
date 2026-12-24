namespace Mmorpg.GameService.Accounts.Persistence;

internal static class AccountPlayMigration
{
    public const string Id = "202612251000_account_plays";

    // The plays of the accounts: one visit of one character to one Shard, from the join until its
    // body leaves the World. An account has one open play, beside those that it left behind in a
    // group that does not answer, and a character never more than one. The login goes first, so a
    // play names it without a reference. The groups report the plays that are open now, so none is
    // created here.
    public const string Sql = """
        create table account_plays (
            id uuid primary key,
            account_id uuid not null references accounts(id) on delete cascade,
            character_id uuid not null references account_characters(id) on delete cascade,
            account_session_id uuid null,
            group_id text not null,
            shard_id text not null,
            shard_name text null,
            attempt integer not null,
            opened_at timestamptz not null default clock_timestamp(),
            attempted_at timestamptz not null default clock_timestamp(),
            started_at timestamptz null,
            ended_at timestamptz null,
            left_behind_at timestamptz null,
            constraint ck_account_plays_group check (group_id <> ''),
            constraint ck_account_plays_shard check (shard_id <> '')
        );

        create unique index ux_account_plays_open_account on account_plays (account_id)
            where ended_at is null and left_behind_at is null;
        create unique index ux_account_plays_open_character on account_plays (character_id)
            where ended_at is null;
        create index ix_account_plays_account_id on account_plays (account_id);
        create index ix_account_plays_character_id on account_plays (character_id);
        create index ix_account_plays_unsettled on account_plays (group_id, attempted_at)
            where ended_at is null and (started_at is null or left_behind_at is not null);
        create index ix_account_plays_ended_at on account_plays (ended_at, id)
            where ended_at is not null;

        create table shard_group_contacts (
            group_id text primary key,
            heard_at timestamptz not null
        );
        """;
}
