using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Operators.Persistence;

// Migrations owned by Operators. The host merges them with every other module's by id.
internal static class OperatorsSchemaMigrations
{
    public static IReadOnlyList<DatabaseMigration> All { get; } =
    [
        new(OperatorOrderMigration.Id, OperatorOrderMigration.Sql)
    ];
}
