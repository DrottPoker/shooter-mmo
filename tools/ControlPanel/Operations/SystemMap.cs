namespace Mmorpg.Tools.ControlPanel.Operations;

internal sealed record FlowValue(string Name, string Unit, double? Value);
internal sealed record Flow(string From, string To, string Name, FlowValue[] Values);
internal sealed record SystemAnswer(Part[] Parts, Flow[] Flows, string? Problem);

// How the parts of the game talk with each other right now: over the last minute, or five for a latency.
internal sealed class SystemMap(ServiceStatus services, IMonitoring monitoring)
{
    private sealed record Query(string Name, string Unit, string Text);
    private sealed record Definition(string From, string To, string Name, Query[] Queries);

    private const string Directory = "job=\"mmorpg/directory-service\"";
    private const string Game = "job=\"mmorpg/game-service\"";
    private const string Worker = "job=\"mmorpg/simulation-worker\"";

    private static readonly Definition[] Flows =
    [
        new("players", "worker", "Realtime play over UDP",
        [
            new("Players", "short", $"sum(simulation_worker_realtime_players_real{{{Worker}}})"),
            new("Bots", "short", $"sum(simulation_worker_realtime_players_synthetic{{{Worker}}})"),
            new("To the players", "Bps", $"sum(rate(simulation_worker_realtime_datagrams_sent_bytes_total{{{Worker}}}[1m]))"),
            new("From the players", "Bps", $"sum(rate(simulation_worker_realtime_datagrams_received_bytes_total{{{Worker}}}[1m]))"),
            new("Snapshots dropped", "pps", $"sum(rate(simulation_worker_realtime_snapshot_dropped_packets_total{{{Worker}}}[1m]))")
        ]),
        // Without the Shard list, which this panel reads itself all the time.
        Requests("players", "directory", "Login and characters", "server", $"{Directory}, http_route!~\"/?(internal|health|api/shards).*\""),
        Requests("social", "directory", "Logins and changes of accounts", "server", $"{Directory}, http_route=~\"/?internal/social.*\""),
        Requests("players", "game", "Content and storage", "server", $"{Game}, http_route=~\"/?api/(content|characters).*\""),
        Requests("worker", "game", "Joins, items, quests and checkpoints", "client", Worker),
        Requests("directory", "game", "Plays, notes and moves", "client", Directory),
        Requests("game", "directory", "Shard reports, accounts and logins", "client", Game),
        Database("directory", Directory),
        Database("game", Game),
        new("directory", "redis", "Session cache and login limits",
        [
            new("Operations", "ops", $"sum(rate({{__name__=~\"game_service_redis_(session_cache|authentication_rate_limit)_operations_total\", {Directory}}}[1m]))"),
            new("Failures per minute", "short", $"sum(increase(game_service_redis_failures_total{{{Directory}}}[1m]))")
        ])
    ];

    internal async Task<SystemAnswer> Read(CancellationToken token)
    {
        var parts = services.Read(token);
        Flow[] flows = [];
        string? problem = null;
        try
        {
            flows = await Task.WhenAll(Flows.Select(async f => new Flow(f.From, f.To, f.Name, await Task.WhenAll(f.Queries.Select(async q =>
                new FlowValue(q.Name, q.Unit, (await monitoring.Now(q.Text, token)).FirstOrDefault()?.Values[0]))))));
        }
        catch (MonitoringException ex)
        {
            problem = ex.Message;
        }
        return new(await parts, flows, problem);
    }

    private static Definition Requests(string from, string to, string name, string side, string selector)
    {
        string metric = $"http_{side}_request_duration_seconds";
        string failed = side == "client" ? "error_type!=\"\"" : "http_response_status_code=~\"5..\"";
        return new(from, to, name,
        [
            new("Requests", "reqps", $"sum(rate({metric}_count{{{selector}}}[1m]))"),
            new("p95 latency", "s", $"histogram_quantile(0.95, sum by (le) (rate({metric}_bucket{{{selector}}}[5m])))"),
            new("Failures per minute", "short", $"sum(increase({metric}_count{{{selector}, {failed}}}[1m]))")
        ]);
    }

    private static Definition Database(string from, string selector) => new(from, "postgres", "Database",
    [
        new("Operations", "ops", $"sum(rate(db_client_operation_duration_seconds_count{{{selector}}}[1m]))"),
        new("p95 latency", "s", $"histogram_quantile(0.95, sum by (le) (rate(db_client_operation_duration_seconds_bucket{{{selector}}}[5m])))")
    ]);
}
