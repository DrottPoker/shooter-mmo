namespace Mmorpg.GameService.Characters.Persistence;

internal static class CharacterDirectoryEntryMigration
{
    public const string Id = "202612240910_character_directory_entries";

    // The account of a character is the directory's, so characters refers to it by its id alone.
    // GameService from before the directory writes no entry there, so while such a process runs
    // beside this release, or after a rollback to it, the trigger writes the entry for it. This
    // release writes the entry first, which the trigger leaves as it is. The trigger is the one
    // statement that crosses the directory seam in the database, so a later release that cannot be
    // rolled back past this one drops it.
    public const string Sql = """
        alter table characters drop constraint characters_account_id_fkey;

        create function register_account_character() returns trigger
        language plpgsql
        as $$
        begin
            insert into account_characters (
                id, account_id, name, normalized_name, home_group, home_number, created_at, deleted_at)
            values (
                new.id, new.account_id, new.name, new.normalized_name, 'group-1', 1, new.created_at, new.deleted_at)
            on conflict (id) do update
            set deleted_at = excluded.deleted_at
            where account_characters.deleted_at is distinct from excluded.deleted_at;
            return null;
        end;
        $$;

        create trigger register_account_character
        after insert or update of deleted_at on characters
        for each row execute function register_account_character();
        """;
}
