namespace Mmorpg.GameService.Placement.Persistence;

internal static class WorkerAbilityCatalogRevisionMigration
{
    public const string Id = "202612181200_worker_ability_catalog_revision";

    // A worker predating the check cannot receive players until it registers again.
    public const string Sql = """
        alter table simulation_workers
            add column ability_catalog_revision text not null default '';
        """;
}
