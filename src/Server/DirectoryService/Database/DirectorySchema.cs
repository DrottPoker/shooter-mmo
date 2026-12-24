using Mmorpg.DirectoryService.Database.Migrations;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.DirectoryService.Database;

// The schema of the directory's own database. Its history is its own: it begins with the tables as
// GameService's history left them, and the migrations of the Accounts module still belong to
// GameService, so no module brings any.
internal static class DirectorySchema
{
    // The id of every migration that shipped, in application order. Add new ones at the end.
    public static IReadOnlyList<string> FrozenHistory { get; } =
    [
        "202612260900_directory_baseline",
        "202612260910_directory_imports"
    ];

    public static ServiceSchema Create()
    {
        return ServiceSchema.Create(
            DirectoryServiceIdentity.Value,
            FrozenHistory,
            [
                new(DirectoryBaselineMigration.Id, DirectoryBaselineMigration.Sql),
                new(DirectoryImportMigration.Id, DirectoryImportMigration.Sql)
            ],
            modules: []);
    }
}
