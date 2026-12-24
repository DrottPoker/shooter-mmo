namespace Mmorpg.DirectoryService.Database.Migrations;

internal static class DirectoryImportMigration
{
    public const string Id = "202612260910_directory_imports";

    // The game whose tables this directory took in: the name of its database and the moment of its
    // first migration. The row is written with the rows of the game, so it says that they are all here.
    public const string Sql = """
        create table directory_imports (
            id bigint generated always as identity primary key,
            game_database text not null,
            game_database_began_at timestamptz not null,
            imported_at timestamptz not null default clock_timestamp()
        );
        """;
}

internal static class DirectoryImportContentsMigration
{
    public const string Id = "202612260920_directory_import_contents";

    // How many rows of each table came, with a sum over them, so an import that stopped before its
    // last step can be finished after the directory went on.
    public const string Sql = "alter table directory_imports add column contents jsonb not null default '{}';";
}
