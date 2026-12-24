namespace Mmorpg.GameService.Accounts.Persistence;

internal static class ShardGroupReportMigration
{
    public const string Id = "202612251500_shard_group_reports";

    // The last report of each Shard Group: its Shards as players see them, and its session lease.
    // The groups write their rows again every few seconds, so nothing is copied here.
    public const string Sql = """
        create table shard_group_reports (
            group_id text primary key,
            shards jsonb not null,
            session_lease_seconds integer not null,
            reported_at timestamptz not null,
            constraint ck_shard_group_reports_lease check (session_lease_seconds > 0)
        );
        """;
}
