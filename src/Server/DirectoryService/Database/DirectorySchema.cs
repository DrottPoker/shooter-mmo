using Mmorpg.DirectoryService.Database.Migrations;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.DirectoryService.Database;

// The schema of the directory's own database: the migrations of the Accounts module, which begin
// with the tables as GameService's history left them, and those of this host.
internal static class DirectorySchema
{
    // The id of every migration that shipped, in application order. Add new ones at the end.
    public static IReadOnlyList<string> FrozenHistory { get; } =
    [
        "202612260900_directory_baseline",
        "202612260910_directory_imports",
        "202612260920_directory_import_contents",
        "202612261010_retiring_shard_groups",
        "202612280900_operator_moderation"
    ];

    public static ServiceSchema Create(AccountsModule accounts)
    {
        return ServiceSchema.Create(
            DirectoryServiceIdentity.Value,
            FrozenHistory,
            [
                new(DirectoryImportMigration.Id, DirectoryImportMigration.Sql),
                new(DirectoryImportContentsMigration.Id, DirectoryImportContentsMigration.Sql)
            ],
            [accounts]);
    }
}
