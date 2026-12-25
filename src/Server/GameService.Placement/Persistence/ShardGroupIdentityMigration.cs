namespace Mmorpg.GameService.Placement.Persistence;

internal static class ShardGroupIdentityMigration
{
    public const string Id = "202612261000_shard_group_identity";

    // Which Shard Group the database belongs to. OwnGroupDatabase writes the row.
    public const string Sql = """
        create table shard_group_identity (
            is_only boolean primary key default true check (is_only),
            group_id text not null check (group_id <> ''),
            claimed_at timestamptz not null default now()
        );
        """;
}
