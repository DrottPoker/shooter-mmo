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
