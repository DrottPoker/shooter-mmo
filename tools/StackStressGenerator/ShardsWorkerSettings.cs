using System.Globalization;
using Microsoft.Extensions.Configuration;
using Mmorpg.Server.Common.Networking;
using Mmorpg.SimulationWorker.Config;

namespace Mmorpg.Tools.StackStressGenerator;

// SimulationWorker's own settings file, which gives the synthetic Shards the intervals, batches,
// and limits of a real worker, so a change of the worker's settings changes the load too.
public static class ShardsWorkerSettings
{
    // The copy that the build puts below the generator's output.
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "Config", "appsettings.json");

    public static string RepositoryPath(string repositoryRoot)
    {
        return Path.Combine(repositoryRoot, "src", "Server", "SimulationWorker", "Config", "appsettings.json");
    }

    // The most players one worker takes, and so one Shard.
    public static int ReadMaximumPlayers(string path)
    {
        return Read(path).GetValue<int?>("SimulationWorker:MaxConnections") is { } maximum and > 0
            ? maximum
            : throw new StressGeneratorOptionException($"'{path}' has no SimulationWorker:MaxConnections.");
    }

    public static void RequirePlayersFit(ShardsScenario scenario, int maximumPlayers)
    {
        if (scenario.PlayersPerShard > maximumPlayers)
        {
            throw new StressGeneratorOptionException(
                $"'playersPerShard' is {scenario.PlayersPerShard}, but a SimulationWorker takes at most {maximumPlayers} players.");
        }

        if (scenario.PerPlayer.GroupMovesPerMinute is not null
            && scenario.PlayersPerShard > maximumPlayers * ShardsScenario.MaximumFillWithMoves)
        {
            throw new StressGeneratorOptionException(string.Create(
                CultureInfo.InvariantCulture,
                $"'playersPerShard' is {scenario.PlayersPerShard}, but with 'groupMovesPerMinute' a Shard keeps room for those who come, so it is at most {ShardsScenario.MaximumFillWithMoves:P0} of the {maximumPlayers} players of a SimulationWorker."));
        }
    }

    // The configuration of the numbered synthetic Shard's worker.
    public static SimulationWorkerConfig Create(string path, int number, StressGeneratorOptions options)
    {
        return SimulationWorkerConfig.FromConfiguration(new ConfigurationBuilder()
            .AddJsonFile(path)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SimulationWorker:SimulationWorkerId"] = ShardsScenario.WorkerId(number),
                ["SimulationWorker:ShardId"] = ShardsScenario.ShardId(number),
                ["SimulationWorker:FleetId"] = options.FleetId,
                ["SimulationWorker:NodeId"] = options.NodeId,
                ["SimulationWorker:WorldId"] = options.WorldId,
                ["SimulationWorker:WorldDataPath"] = options.WorldDataPath,
                ["SimulationWorker:GameServiceBaseUrl"] = string.Join(ServiceAddresses.Separator, options.GameServiceAddressesOf(options.Shards?.GroupOf(number) ?? 1)),
                ["SimulationWorker:GameServiceSecret"] = options.WorkerSecret
            })
            .Build());
    }

    private static IConfiguration Read(string path)
    {
        try
        {
            return new ConfigurationBuilder().AddJsonFile(path).Build();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            throw new StressGeneratorOptionException($"The worker's settings cannot be read: {exception.Message}");
        }
    }
}
