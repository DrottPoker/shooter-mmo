using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Characters.Persistence;

// Migrations owned by Characters. The host merges them with every other module's by id.
internal static class CharactersSchemaMigrations
{
    public static IReadOnlyList<DatabaseMigration> All { get; } =
    [
        new(CharacterLevelMigration.Id, CharacterLevelMigration.Sql),
        new(CharacterCurrencyLedgerMigration.Id, CharacterCurrencyLedgerMigration.Sql),
        new(CharacterAppearanceMigration.Id, CharacterAppearanceMigration.Sql),
        new(QuestRewardCurrencyMigration.Id, QuestRewardCurrencyMigration.Sql),
        new(CharacterSimulationStateMigration.Id, CharacterSimulationStateMigration.Sql),
        new(CharacterForeignKeyIndexMigration.Id, CharacterForeignKeyIndexMigration.Sql),
        new(CharacterDataStepMigration.Id, CharacterDataStepMigration.Sql),
        new(CharacterExperienceMigration.Id, CharacterExperienceMigration.Sql),
        new(AdminGrantCurrencyMigration.Id, AdminGrantCurrencyMigration.Sql),
        new(CharacterAbilityBarMigration.Id, CharacterAbilityBarMigration.Sql),
        new(CharacterActionBarMigration.Id, CharacterActionBarMigration.Sql),
        new(MobKillCurrencyMigration.Id, MobKillCurrencyMigration.Sql),
        new(CharacterDirectoryEntryMigration.Id, CharacterDirectoryEntryMigration.Sql),
        new(CharacterHomeMigration.Id, CharacterHomeMigration.Sql),
        new(CharacterDepartureMigration.Id, CharacterDepartureMigration.Sql),
        new(CurrencyTransferKindMigration.Id, CurrencyTransferKindMigration.Sql),
        new(SetAsideDepartureMigration.Id, SetAsideDepartureMigration.Sql)
    ];
}
