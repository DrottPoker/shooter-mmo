namespace Mmorpg.Tools.StackStressGenerator;

// The environment commands that start a worker against the worker-only authority. They print
// the worker secret only when the generator generated it; a secret the caller gave stays out of
// the console and the log that captures it.
public static class StressWorkerOnlyInstructions
{
    public const string SuppliedSecretPlaceholder = "<the worker secret given to the generator>";

    public static void Write(StressGeneratorOptions options, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(output);
        var secret = options.WorkerSecretGenerated ? options.WorkerSecret : SuppliedSecretPlaceholder;
        output.WriteLine($"Stress authority listening at {options.AuthorityUrl}.");
        output.WriteLine("Start SimulationWorker in a separate PowerShell terminal with:");
        output.WriteLine($"$env:GAME_SERVICE_BASE_URL='{options.AuthorityUrl}'");
        output.WriteLine($"$env:SIMULATION_WORKER_SERVICE_SECRET='{secret}'");
        output.WriteLine($"$env:SIMULATION_WORKER_MAX_CONNECTIONS='{Math.Max(100, options.BotCount)}'");
        output.WriteLine($"$env:SIMULATION_WORKER_ID='{options.WorkerId}'");
        output.WriteLine($"$env:SIMULATION_FLEET_ID='{options.FleetId}'");
        output.WriteLine($"$env:SIMULATION_NODE_ID='{options.NodeId}'");
        output.WriteLine($"$env:SIMULATION_SHARD_ID='{options.ShardId}'");
        output.WriteLine($"$env:SIMULATION_WORLD_ID='{options.WorldId}'");
        output.WriteLine($"$env:SIMULATION_WORKER_UDP_PORT='{options.WorkerUdpPort}'");
        output.WriteLine($"$env:SIMULATION_WORKER_ADVERTISED_HOST='{options.WorkerHost}'");
        output.WriteLine($"$env:SIMULATION_WORKER_ADVERTISED_UDP_PORT='{options.WorkerUdpPort}'");
        output.WriteLine(
            "dotnet run --project src/Server/SimulationWorker --configuration Release --no-build --no-launch-profile");
        output.WriteLine(options.WorkerSecretGenerated
            ? "The secret is ephemeral for this stress run and is not written to the JSON report."
            : "Use the worker secret given to the generator; the generator does not print it or write it to the JSON report.");
    }
}
