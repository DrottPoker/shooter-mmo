namespace Mmorpg.GameService.Accounts.Persistence;

internal static class AccountNoteMigration
{
    public const string Id = "202612250900_account_notes";

    // What a Shard Group must still hear about an account: a login that ended, or, without one,
    // that a mute or a block filter changed. A note names what it is about and carries nothing of
    // it, so whoever reads it reads the account as it is then. The facts get a revision, by which
    // a group knows older ones from newer ones. GameService from before this release changes the
    // copy of the group itself and leaves the revision as it is.
    public const string Sql = """
        create sequence account_facts_revisions;

        alter table accounts add column facts_revision bigint not null default 0;

        create table account_notes (
            id uuid primary key,
            group_id text not null,
            account_id uuid not null references accounts(id) on delete cascade,
            account_session_id uuid null,
            end_reason text null,
            noted_at timestamptz not null default clock_timestamp(),
            constraint ck_account_notes_group check (group_id <> ''),
            constraint ck_account_notes_ended_login check ((account_session_id is null) = (end_reason is null))
        );

        create index ix_account_notes_group on account_notes (group_id, noted_at, id);
        create index ix_account_notes_account_id on account_notes (account_id);
        """;
}
