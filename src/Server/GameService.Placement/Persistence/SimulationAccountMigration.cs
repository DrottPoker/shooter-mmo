namespace Mmorpg.GameService.Placement.Persistence;

internal static class SimulationAccountMigration
{
    public const string Id = "202612240920_simulation_accounts";

    // The group's own copy of what it must know about the accounts that play there, so no statement
    // of play reads the directory's tables. A new revision comes with every change of a copy. A
    // copy that a session of GameService from before this release lacks is fetched when it is
    // needed. A simulation session keeps why its login ended, beside when, and a ticket says when
    // its login is past its end and lasts only with the session that it returns to. An account or a
    // login is from now on only an id here, without a foreign key.
    public const string Sql = """
        create table simulation_accounts (
            account_id uuid primary key,
            account_created_at timestamptz not null,
            chat_muted_until timestamptz null,
            chat_mute_reason text null,
            block_revision bigint not null,
            blocked_accounts uuid[] null,
            revision bigint generated always as identity,
            constraint ck_simulation_accounts_block_filter check (
                block_revision >= 0 and (block_revision = 0) = (blocked_accounts is null))
        );

        alter table character_simulation_sessions
            add column account_session_end_reason text null,
            drop constraint character_world_sessions_account_id_fkey,
            drop constraint character_world_sessions_account_session_id_fkey;

        alter table simulation_join_tickets
            add column login_past_its_end boolean not null default false,
            drop constraint world_join_tickets_account_id_fkey,
            drop constraint world_join_tickets_account_session_id_fkey;
        """;
}
