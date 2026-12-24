namespace Mmorpg.GameService.Database.Migrations;

internal static class DirectoryMovedOutMigration
{
    public const string Id = "202612260800_directory_moved_out";

    // The directory has a database of its own, so its tables leave this one, with the triggers that
    // kept both sides together for GameService from before the split. DirectoryService's import moved
    // the tables of a game to the schema moved_to_directory, which holds password hashes and goes
    // too. A game that still has its accounts here was not imported, and nothing of it is dropped.
    // The lock keeps an account from coming after the check.
    //
    // A function takes its trigger along, wherever the table is.
    public const string Sql = """
        do $$
        declare
            has_accounts boolean := false;
        begin
            if to_regclass('public.accounts') is not null then
                lock table public.accounts in access exclusive mode;
                select exists (select 1 from public.accounts) into has_accounts;
            end if;
            if has_accounts then
                raise exception 'This game has not been imported: its accounts are still in the database of GameService. Run the import command of DirectoryService first, as docs/GAME_SERVICE_MODULES.md describes under The Import Of A Game. Nothing was dropped.';
            end if;
        end;
        $$;

        drop function if exists register_account_character() cascade;
        drop function if exists use_up_tickets_with_login() cascade;
        drop function if exists use_up_ticket_of_ended_login() cascade;
        drop function if exists give_simulation_session_a_play() cascade;

        drop table if exists
            public.accounts,
            public.account_sessions,
            public.account_characters,
            public.account_character_previews,
            public.account_notes,
            public.account_plays,
            public.character_moves,
            public.character_holds,
            public.closed_databases,
            public.shard_group_contacts,
            public.shard_group_reports,
            public.social_tickets,
            public.social_block_filters,
            public.social_account_changes;
        drop sequence if exists public.account_facts_revisions;

        drop schema if exists moved_to_directory cascade;
        """;
}
