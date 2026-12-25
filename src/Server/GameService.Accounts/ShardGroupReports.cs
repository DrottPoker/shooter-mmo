using System.Text.Json;
using Dapper;
using Mmorpg.GameService.Accounts.Contracts;
using Npgsql;

namespace Mmorpg.GameService.Accounts;

// The Shards of every group as the groups last reported them. Players read this copy, so the list
// is as old as the last report and stays readable while a group is gone.
internal sealed class ShardGroupReports(NpgsqlDataSource dataSource, ShardGroups groups) : IDirectoryShards
{
    // A group reports every few seconds. One that has been silent for longer than this is gone, and
    // its Shards are offline.
    public static readonly TimeSpan FreshTime = TimeSpan.FromSeconds(15);

    public async Task ReportAsync(string groupId, ShardGroupReport report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(report);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            """
            insert into shard_group_reports (group_id, shards, session_lease_seconds, reported_at)
            values (@GroupId, @Shards::jsonb, @SessionLeaseSeconds, clock_timestamp())
            on conflict (group_id) do update
            set shards = excluded.shards,
                session_lease_seconds = excluded.session_lease_seconds,
                reported_at = excluded.reported_at;
            """,
            new
            {
                GroupId = groupId,
                Shards = JsonSerializer.Serialize(report.Shards, JsonSerializerOptions.Web),
                report.SessionLeaseSeconds
            },
            cancellationToken: cancellationToken));
    }

    // Every Shard once, in the order of the groups, from the group that FindGroupAsync finds for it.
    // Those of a group that is retiring are left out, so nobody begins to play there. The address of a
    // group is the directory's own setting, whatever the group says.
    public async Task<IReadOnlyList<ShardResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var reports = await ReadAsync(cancellationToken);
        return groups.All
            .SelectMany(group => reports.TryGetValue(group.Id, out var report) && !report.IsRetiring
                ? report.Shards.Select(shard => (report.IsFresh ? shard : Offline(shard)) with
                {
                    GameServiceAddress = group.PublicAddress
                })
                : [])
            .DistinctBy(shard => shard.Id)
            .ToArray();
    }

    // The Shards that answer, also of a group that is retiring, because its players play on.
    public async Task<string[]> ReadOnlineIdsAsync(CancellationToken cancellationToken)
    {
        var reports = await ReadAsync(cancellationToken);
        return [.. groups.All
            .SelectMany(group => reports.TryGetValue(group.Id, out var report) && report.IsFresh ? report.Shards : [])
            .Where(shard => shard.IsOnline)
            .Select(shard => shard.Id)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
    }

    // The only group is asked about every id, and says itself which ones it does not have. Of
    // several groups the first one that reported the Shard has it, also when it is silent now.
    public async Task<ShardGroup?> FindGroupAsync(string shardId, CancellationToken cancellationToken)
    {
        if (groups.All is [var only])
        {
            return only;
        }

        var reports = await ReadAsync(cancellationToken);
        return groups.All.FirstOrDefault(group =>
            reports.TryGetValue(group.Id, out var report)
            && report.Shards.Any(shard => string.Equals(shard.Id, shardId, StringComparison.Ordinal)));
    }

    // How each group of the settings stands, in their order.
    public async Task<IReadOnlyList<ShardGroupState>> ReadStatesAsync(CancellationToken cancellationToken)
    {
        var reports = await ReadAsync(cancellationToken);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        return groups.All
            .Select(group => reports.TryGetValue(group.Id, out var report)
                ? new ShardGroupState(
                    group.Id,
                    report.IsFresh,
                    report.IsRetiring,
                    [.. report.Shards.Select(shard => shard.Id).Where(shardId => !taken.Add(shardId))])
                : new ShardGroupState(group.Id, IsAnswering: false, IsRetiring: false, []))
            .ToArray();
    }

    private static ShardResponse Offline(ShardResponse shard)
    {
        return shard with { IsOnline = false, ActivePlayers = 0, Capacity = 0 };
    }

    private async Task<Dictionary<string, StoredReport>> ReadAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var rows = await connection.QueryAsync<ReportRow>(new CommandDefinition(
            """
            select group_id as "GroupId", shards::text as "Shards",
                   reported_at > clock_timestamp() - make_interval(secs => @FreshSeconds) as "IsFresh",
                   exists (
                       select 1 from retiring_shard_groups retiring
                       where retiring.group_id = report.group_id) as "IsRetiring"
            from shard_group_reports report;
            """,
            new { FreshSeconds = FreshTime.TotalSeconds },
            cancellationToken: cancellationToken));
        return rows.ToDictionary(
            row => row.GroupId,
            row => new StoredReport(
                JsonSerializer.Deserialize<ShardResponse[]>(row.Shards, JsonSerializerOptions.Web) ?? [],
                row.IsFresh,
                row.IsRetiring),
            StringComparer.Ordinal);
    }

    private sealed record ReportRow(string GroupId, string Shards, bool IsFresh, bool IsRetiring);

    private sealed record StoredReport(IReadOnlyList<ShardResponse> Shards, bool IsFresh, bool IsRetiring);
}
