namespace Mmorpg.GameService.Accounts.Persistence;

internal static class OperatorModerationMigration
{
    public const string Id = "202612280900_operator_moderation";

    // The ban that an account has, and what operators did to accounts. A ban without an end is
    // permanent. The id of an action is the operation id of its request, so a repeat finds it.
    public const string Sql = """
        create table account_bans (
            account_id uuid primary key references accounts(id) on delete cascade,
            reason text not null check (reason <> ''),
            banned_at timestamptz not null default now(),
            banned_until timestamptz null
        );

        create table operator_actions (
            id uuid primary key,
            account_id uuid not null references accounts(id) on delete cascade,
            action text not null check (action <> ''),
            reason text not null check (reason <> ''),
            until timestamptz null,
            created_at timestamptz not null default now()
        );

        create index ix_operator_actions_account_id on operator_actions (account_id, created_at desc);
        """;
}
