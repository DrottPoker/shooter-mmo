namespace Mmorpg.GameService.Placement.Persistence;

internal static class UnusedFirstShardMigration
{
    public const string Id = "202612261020_unused_first_shard";

    // The legacy baseline gives every new database a Shard local-shard-1 with a worker that never
    // ran, so a second Shard Group would report a Shard of the first. The seeder adds the Shard again
    // where the settings name it. A worker keeps its runtime once it ran, so a Shard with a history
    // stays.
    public const string Sql = """
        with unused as (
            select shard.id
            from shards shard
            where shard.id = 'local-shard-1'
              and not exists (
                  select 1
                  from simulation_assignments assignment
                  join simulation_workers worker on worker.id = assignment.worker_id
                  where assignment.shard_id = shard.id
                    and (worker.runtime_id is not null or assignment.released_at is not null))
              and not exists (select 1 from simulation_join_tickets ticket where ticket.shard_id = shard.id)
              and not exists (select 1 from character_simulation_sessions session where session.shard_id = shard.id)
              and not exists (select 1 from simulation_plays play where play.shard_id = shard.id)
        ), assignments as (
            delete from simulation_assignments where shard_id in (select id from unused)
        )
        delete from shards where id in (select id from unused);
        """;
}
