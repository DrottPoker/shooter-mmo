using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Database.Migrations;

// The migrations of the directory's tables from the time when they were in this database. The
// history needs them on a new database too, and DirectoryMovedOutMigration drops what they made. The
// directory's own history is in the Accounts module.
internal static class DirectoryMigrations
{
    public static IReadOnlyList<DatabaseMigration> All { get; } =
    [
        new(AccountSessionRetentionIndexMigration.Id, AccountSessionRetentionIndexMigration.Sql),
        new(ChatMuteMigration.Id, ChatMuteMigration.Sql),
        new(AccountCharacterMigration.Id, AccountCharacterMigration.Sql),
        new(AccountNoteMigration.Id, AccountNoteMigration.Sql),
        new(AccountPlayMigration.Id, AccountPlayMigration.Sql),
        new(CharacterBirthMigration.Id, CharacterBirthMigration.Sql),
        new(CharacterMoveConfirmationMigration.Id, CharacterMoveConfirmationMigration.Sql),
        new(OpeningCheckMigration.Id, OpeningCheckMigration.Sql),
        new(ShardGroupReportMigration.Id, ShardGroupReportMigration.Sql),
        new(DirectoryMovedOutMigration.Id, DirectoryMovedOutMigration.Sql)
    ];
}
