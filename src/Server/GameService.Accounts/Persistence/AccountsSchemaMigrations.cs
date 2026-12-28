using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Accounts.Persistence;

// Migrations owned by Accounts, which are the history of the directory's own database. The host of
// the directory adds its own.
internal static class AccountsSchemaMigrations
{
    public static IReadOnlyList<DatabaseMigration> All { get; } =
    [
        new(DirectoryBaselineMigration.Id, DirectoryBaselineMigration.Sql),
        new(RetiringShardGroupsMigration.Id, RetiringShardGroupsMigration.Sql),
        new(OperatorModerationMigration.Id, OperatorModerationMigration.Sql)
    ];
}
