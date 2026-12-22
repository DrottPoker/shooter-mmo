using System.Text.Json;

namespace Mmorpg.Tools.Benchmark;

// Reads what the release client recorded among the bots of tools/Test-ClientLoad.ps1.
internal static class ClientEvidence
{
    internal const string Standing = "client-standing";
    internal const string Route = "client-route";
    internal const string Result = "crowd-run.json";
    internal const string Completed = "crowd.passed";
    internal const string Failure = "crowd.failed";

    // The scored client metrics with their units. Lower is better for all of them.
    internal static readonly IReadOnlyDictionary<string, string> Metrics = new Dictionary<string, string>
    {
        ["frame_p95_ms"] = "ms",
        ["frame_p99_ms"] = "ms",
        ["frame_stalls_per_minute"] = "per minute"
    };

    private static readonly string[] Steps = ["inventory", "exploration", "town-entry", "fast-turns", "combat-approach", "combat-live"];
    private static readonly string[] Replays = ["combat-replay-1", "combat-replay-2"];

    internal static Observation Read(string directory, Attempt attempt, BenchmarkTask task, Workload workload,
        EnvironmentStamp stamp)
    {
        Observation Stop(Verdict verdict, string reason) => new(attempt.Sample, verdict, [], [], [reason]);
        string crash = Path.Combine(directory, "crash");
        if (attempt.Status is "critical" || File.Exists(crash))
        {
            string cause = File.Exists(crash) ? File.ReadAllText(crash).Trim() : "";
            return Stop(Verdict.Critical, cause.Length == 0 ? "Client run crashed." : $"Client run crashed. {cause}.");
        }
        if (attempt.Status == "invalid")
        {
            return Stop(Verdict.Invalid, "The service configuration changed during the run.");
        }
        try
        {
            string failure = Path.Combine(directory, Failure);
            if (File.Exists(failure))
            {
                return Stop(Verdict.Failed, $"The client did not finish. {File.ReadAllText(failure).Trim()}") with { Unfinished = true };
            }
            if (!File.Exists(Path.Combine(directory, Completed)))
            {
                return Stop(Verdict.Incomplete, "The client did not finish its checks.");
            }
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, Result)));
            var data = document.RootElement;
            bool route = workload.Profile == Route;
            if (data.GetProperty("runtime").GetString() != "IL2CPP" || data.GetProperty("developmentBuild").GetBoolean() ||
                data.GetProperty("diagnosticOnly").GetBoolean() || data.GetProperty("commit").GetString() != stamp.Commit ||
                data.GetProperty("treeDirty").GetBoolean() != stamp.Dirty ||
                data.GetProperty("expectedBots").GetInt32() != workload.Bots ||
                data.GetProperty("scene").GetString() != (route ? "DevelopmentWorld2" : "DevelopmentWorld1"))
            {
                return Stop(Verdict.Invalid, "Client result differs from the planned run.");
            }
            if (stamp.Client == null || !Rendered(data, 0, stamp.Client))
            {
                return Stop(Verdict.Invalid, "The client did not render 1920x1080 without a frame limit on the expected graphics card.");
            }
            var phases = data.GetProperty("phases").EnumerateArray().ToDictionary(p => p.GetProperty("phase").GetString()!);
            // The recording may end within the last frame.
            if (phases["standing"].GetProperty("seconds").GetDouble() < task.DurationSeconds - 0.1)
            {
                return Stop(Verdict.Incomplete, "The client recording is shorter than planned.");
            }
            return new(attempt.Sample, Verdict.Passed, Values(directory, data, phases, route), Activity(data, phases, route), []);
        }
        catch (Exception ex) when (LoadEvidence.Missing(ex) || ex is ArgumentException)
        {
            return Stop(Verdict.Incomplete, "Missing or malformed client evidence.");
        }
    }

    // Any other window would measure something else: full HD without VSync, with the planned frame
    // limit or none, on a graphics card that the host reported. Another host reports none.
    internal static bool Rendered(JsonElement data, int frameLimit, ClientStamp? client) =>
        data.GetProperty("screenWidth").GetInt32() == 1920 && data.GetProperty("screenHeight").GetInt32() == 1080 &&
        data.GetProperty("vSyncCount").GetInt32() == 0 && Math.Max(0, data.GetProperty("targetFrameRate").GetInt32()) == frameLimit &&
        client?.Cards.Contains(data.GetProperty("graphicsDevice").GetString()) != false;

    private static Dictionary<string, decimal> Values(string directory, JsonElement data,
        Dictionary<string, JsonElement> phases, bool route)
    {
        static decimal Statistic(JsonElement phase, string series, string name) =>
            phase.GetProperty(series).GetProperty(name).GetDecimal();

        // The route scores everything the player does live. A replay or a loading screen is not play.
        var scored = phases[route ? "route" : "standing"];
        if (scored.GetProperty("framesMs").GetProperty("count").GetInt32() == 0)
        {
            throw new InvalidOperationException("No frames.");
        }
        decimal played = Statistic(scored, "framesMs", "count") * Statistic(scored, "framesMs", "average") / 1000;
        Dictionary<string, decimal> values = new()
        {
            ["frame_p95_ms"] = Statistic(scored, "framesMs", "p95"),
            ["frame_p99_ms"] = Statistic(scored, "framesMs", "p99"),
            // A recording below a minute counts as one, so a single stall never looks like several.
            ["frame_stalls_per_minute"] = scored.GetProperty("stallsOver50Ms").GetInt32() * 60 / Math.Max(60, played),
            ["detail.playedSeconds"] = played,
            ["detail.frameP50Ms"] = Statistic(scored, "framesMs", "p50"),
            ["detail.frameMaximumMs"] = Statistic(scored, "framesMs", "maximum"),
            ["detail.low1Fps"] = scored.GetProperty("low1Fps").GetDecimal(),
            ["detail.collections"] = scored.GetProperty("collections").GetInt32(),
            ["detail.graphicsDriverMiB"] = scored.GetProperty("graphicsDriverBytes").GetDecimal() / 1048576,
            ["detail.managedHeapMiB"] = scored.GetProperty("heapBytes").GetDecimal() / 1048576,
            ["detail.worldLoadMs"] = data.GetProperty("worldLoadSeconds").GetDecimal() * 1000,
            ["detail.crowdShownMs"] = data.GetProperty("crowdShownSeconds").GetDecimal() * 1000,
            // Lower quality would look like a faster client, so a comparison shows these too.
            ["detail.quality.renderScale"] = data.GetProperty("renderScale").GetDecimal(),
            ["detail.quality.msaaSamples"] = data.GetProperty("msaaSamples").GetDecimal(),
            ["detail.quality.shadowDistance"] = data.GetProperty("shadowDistance").GetDecimal(),
            ["detail.quality.shadowResolution"] = data.GetProperty("shadowResolution").GetDecimal(),
            ["detail.quality.textureLimit"] = data.GetProperty("textureLimit").GetDecimal()
        };
        foreach (string series in new[] { "cpu", "gpu" })
        {
            // Some drivers report no graphics times.
            if (scored.GetProperty(series + "Ms").GetProperty("count").GetInt32() > 0)
            {
                values[$"detail.{series}P95Ms"] = Statistic(scored, series + "Ms", "p95");
            }
        }
        if (route)
        {
            values["detail.worldReloadMs"] = data.GetProperty("worldReloadSeconds").GetDecimal() * 1000;
            // The route's own count includes the World reload between its steps.
            values["detail.collections"] = Steps.Sum(s => phases[s].GetProperty("collections").GetInt32());
            foreach (string step in Steps.Concat(Replays).Append("standing"))
            {
                values[$"detail.{step}.p95Ms"] = Statistic(phases[step], "framesMs", "p95");
            }
        }
        string background = Path.Combine(directory, "background.json");
        if (File.Exists(background))
        {
            using var load = JsonDocument.Parse(File.ReadAllText(background));
            if (load.RootElement.TryGetProperty("playerMiB", out var memory) && memory.ValueKind == JsonValueKind.Number)
            {
                values["detail.privatePeakMiB"] = memory.GetDecimal();
            }
        }
        return values;
    }

    private static Dictionary<string, int> Activity(JsonElement data, Dictionary<string, JsonElement> phases, bool route)
    {
        int Fewest(string name) => data.GetProperty(name).EnumerateArray().Min(n => n.GetInt32());
        int shown = data.GetProperty("fewestShownBots").GetInt32();
        return route
            ? new()
            {
                ["shown"] = Math.Min(shown, Fewest("shownPlayers")),
                ["mobs"] = Fewest("shownMobs"),
                ["effects"] = Fewest("effects"),
                ["replays"] = Replays.Count(r => phases[r].GetProperty("framesMs").GetProperty("count").GetInt32() > 0)
            }
            : new() { ["shown"] = shown, ["mobs"] = data.GetProperty("fewestShownMobs").GetInt32() };
    }
}
