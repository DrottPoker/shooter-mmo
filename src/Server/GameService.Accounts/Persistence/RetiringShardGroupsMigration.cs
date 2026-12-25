namespace Mmorpg.GameService.Accounts.Persistence;

internal static class RetiringShardGroupsMigration
{
    public const string Id = "202612261010_retiring_shard_groups";

    // The Shard Groups that are emptied to be removed. ShardGroupEmptying writes it.
    public const string Sql = """
        create table retiring_shard_groups (
            group_id text primary key check (group_id <> ''),
            retiring_since timestamptz not null default now()
        );
        """;
}
