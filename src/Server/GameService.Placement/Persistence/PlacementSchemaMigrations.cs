using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Placement.Persistence;

// Migrations owned by Placement. The host merges them with every other module's by id.
internal static class PlacementSchemaMigrations
{
    public static IReadOnlyList<DatabaseMigration> All { get; } =
    [
        new(DevelopmentWorldIdentityMigration.Id, DevelopmentWorldIdentityMigration.Sql),
        new(WorkerSelectedWorldBindingMigration.Id, WorkerSelectedWorldBindingMigration.Sql),
        new(WorkerItemCatalogRevisionMigration.Id, WorkerItemCatalogRevisionMigration.Sql),
        new(WorkerQuestCatalogRevisionMigration.Id, WorkerQuestCatalogRevisionMigration.Sql),
        new(SimulationSessionAccountEndMigration.Id, SimulationSessionAccountEndMigration.Sql),
        new(PlacementForeignKeyIndexMigration.Id, PlacementForeignKeyIndexMigration.Sql),
        new(PlacementRetentionIndexMigration.Id, PlacementRetentionIndexMigration.Sql),
        new(JoinTicketTransportKeyMigration.Id, JoinTicketTransportKeyMigration.Sql),
        new(SimulationSessionGenerationMigration.Id, SimulationSessionGenerationMigration.Sql),
        new(SocialAccessMigration.Id, SocialAccessMigration.Sql),
        new(WorkerAbilityCatalogRevisionMigration.Id, WorkerAbilityCatalogRevisionMigration.Sql),
        new(JoinTicketProtocolMigration.Id, JoinTicketProtocolMigration.Sql),
        new(WorkerSessionLeaseMigration.Id, WorkerSessionLeaseMigration.Sql),
        new(SimulationAccountMigration.Id, SimulationAccountMigration.Sql),
        new(EndedLoginTicketMigration.Id, EndedLoginTicketMigration.Sql),
        new(EndedLoginMigration.Id, EndedLoginMigration.Sql),
        new(JoinTicketPlayMigration.Id, JoinTicketPlayMigration.Sql),
        new(SimulationPlayMigration.Id, SimulationPlayMigration.Sql),
        new(PlayReservationMigration.Id, PlayReservationMigration.Sql),
        new(OpenPlayCharacterMigration.Id, OpenPlayCharacterMigration.Sql),
        new(PlayLoginMigration.Id, PlayLoginMigration.Sql),
        DatabaseMigration.CreateIndexConcurrently(
            PlayLoginIndexMigration.Id,
            PlayLoginIndexMigration.IndexName,
            PlayLoginIndexMigration.Sql),
        new(ShardGroupIdentityMigration.Id, ShardGroupIdentityMigration.Sql),
        new(UnusedFirstShardMigration.Id, UnusedFirstShardMigration.Sql)
    ];
}
