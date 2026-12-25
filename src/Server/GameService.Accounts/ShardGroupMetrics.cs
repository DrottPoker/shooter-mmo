using System.Diagnostics.Metrics;

namespace Mmorpg.GameService.Accounts;

// How the directory sees one Shard Group. DisputedShardIds are the Shards of its latest report that a
// group before it reports too, so players never reach them.
internal sealed record ShardGroupState(
    string GroupId,
    bool IsAnswering,
    bool IsRetiring,
    IReadOnlyList<string> DisputedShardIds);

// Every group of the settings, so a group that never started has a series too.
internal sealed class ShardGroupMetrics : IDisposable
{
    public const string MeterName = "Mmorpg.GameService.ShardGroups";

    private readonly Meter meter = new(MeterName, "1.0.0");
    private volatile IReadOnlyList<ShardGroupState> groups = [];

    public ShardGroupMetrics()
    {
        meter.CreateObservableGauge(
            "game_service.shard_groups.answering", () => Observe(group => group.IsAnswering ? 1 : 0));
        meter.CreateObservableGauge(
            "game_service.shard_groups.retiring", () => Observe(group => group.IsRetiring ? 1 : 0));
        meter.CreateObservableGauge(
            "game_service.shard_groups.disputed_shards", () => Observe(group => group.DisputedShardIds.Count));
    }

    public void ObserveGroups(IReadOnlyList<ShardGroupState> states)
    {
        ArgumentNullException.ThrowIfNull(states);
        groups = states;
    }

    public void Dispose()
    {
        meter.Dispose();
    }

    private IEnumerable<Measurement<int>> Observe(Func<ShardGroupState, int> value)
    {
        return groups.Select(group => new Measurement<int>(
            value(group), new KeyValuePair<string, object?>("shard_group_id", group.GroupId)));
    }
}
