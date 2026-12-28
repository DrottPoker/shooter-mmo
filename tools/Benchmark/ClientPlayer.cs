namespace Mmorpg.Tools.Benchmark;

// What a client measurement depends on beside the server: the player, the bots and scripts that
// drive it, and the graphics card with its driver.
internal sealed record ClientStamp(string Player, string Inputs, string Graphics)
{
    // Each graphics card is stamped with its driver version last.
    internal string[] Cards => [.. Graphics.Split("; ").Select(card => card[..Math.Max(0, card.LastIndexOf(' '))])];
}

// The source a saved player was built from and what the build wrote.
internal sealed record PlayerBuild(string Commit, string Source, string Player);

internal sealed class ClientPlayer(string root, LoadRunner runner)
{
    internal const string Bots = "tools/ActiveSimulationBots";
    private const string Scripts = "src/Client/Assets/Scripts/";
    private static readonly string[] Inputs = [Bots, "tools/SimulationBotClient", "tools/Test-ClientLoad.ps1",
        "tools/ClientCrowdCommon.ps1", "tools/LoadStack.ps1", "tools/LoadMonitor.ps1", "tools/LoadLifecycle.ps1",
        "tools/LocalStackCommon.ps1", "tools/Test-Load.ps1", "tools/IntegratedStack.ps1", Scripts + "App/CrowdBenchmarkRunner.cs",
        Scripts + "App/CrowdFrames.cs", Scripts + "App/CrowdRoute.cs", Scripts + "App/IntegratedRoute.cs",
        Scripts + "Networking/BenchmarkProbe.cs"];

    private readonly string folder = Path.Combine(root, "src", "Client", "Builds", "local-release-crowd");
    private readonly string saved = Path.Combine(root, "src", "Client", "Builds", "local-release-crowd.benchmark.json");

    internal async Task<ClientStamp> Prepare(string commit, string source, CancellationToken token)
    {
        string player = await Build(commit, source, token);
        string inputs = Files.Fingerprint(new
        {
            files = await runner.Git(token, ["ls-files", "-s", "--", .. Inputs]),
            changes = await runner.Git(token, ["diff", "--binary", "HEAD", "--", .. Inputs])
        });
        string graphics = await runner.Command("powershell.exe", ["-NoProfile", "-NonInteractive", "-Command",
            "(Get-CimInstance Win32_VideoController | Sort-Object Name | ForEach-Object { $_.Name + ' ' + $_.DriverVersion }) -join '; '"], token);
        return new(player, inputs, graphics);
    }

    // Reuse the player only when neither the source nor the built files changed since.
    private async Task<string> Build(string commit, string source, CancellationToken token)
    {
        if (Saved(commit, source) is { } known && known.Player == Hash(folder))
        {
            Console.WriteLine("Using the client player that was built from this source.");
            return known.Player;
        }
        token.ThrowIfCancellationRequested();
        Console.WriteLine("Building the client player, about 12 minutes. Stopping the run waits for it, because Unity restores its files last.");
        try
        {
            await runner.Command("powershell.exe", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
                "tools/Build-Client.ps1", "-Environment", "local", "-CrowdBenchmark"], CancellationToken.None);
        }
        catch (IOException ex)
        {
            throw new IOException("The client player was not built. Close the Unity Editor of this checkout or read " +
                $"src/Client/Builds/local-release-crowd.unity-build.log. {ex.Message}", ex);
        }
        var build = new PlayerBuild(commit, source, Hash(folder));
        Files.Write(saved, build);
        return build.Player;
    }

    // The build of this source, without reading whether its files changed since.
    internal PlayerBuild? Saved(string commit, string source) => File.Exists(saved) && Directory.Exists(folder) &&
        Files.Read<PlayerBuild>(saved) is var known && known.Commit == commit && known.Source == source ? known : null;

    // Everything the player ships. IL2CPP and Burst leave debug folders beside it.
    internal static string Hash(string folder) => Files.Fingerprint(Directory
        .EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .Select(path => Path.GetRelativePath(folder, path).Replace('\\', '/'))
        .Where(name => !name.Split('/')[0].EndsWith("_BackUpThisFolder_ButDontShipItWithYourGame", StringComparison.Ordinal) &&
            !name.Split('/')[0].EndsWith("_BurstDebugInformation_DoNotShip", StringComparison.Ordinal))
        .Order(StringComparer.Ordinal)
        .Select(name => new { name, hash = Files.Hash(Path.Combine(folder, name)) }).ToArray());
}
