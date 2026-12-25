using System.Globalization;
using Mmorpg.Server.Common.Networking;

namespace Mmorpg.Tools.StackStressGenerator;

// One GameService process of a run: the name of its log files and the address it listens on.
public sealed record StressGameServiceProcess(string Name, string Url);

// What tools/Test-Load.ps1 does for the stop of one of several GameService processes: AtSeconds into
// the steady interval the generator writes RequestPath; the script then stops the first process,
// starts it again Seconds after the stop, with logs named RestartedName, and writes WindowPath.
public sealed record StressGameServiceStopPlan(
    string Kind,
    int AtSeconds,
    int Seconds,
    string RequestPath,
    string WindowPath,
    string RestartedName);

// The GameService processes of a run on one database, for both modes that have a GameService.
internal static class StressGameServicePlan
{
    public const int MaximumProcesses = 4;
    public const string FirstName = "game-service";
    public const string RestartedName = "game-service-restarted";
    public const string ShutdownDrainSetting = "Http__ShutdownDrainSeconds";

    // The outage names its restarted GameService game-service-2, so the others have a longer name.
    public static string ProcessName(int number)
    {
        return number == 1 ? FirstName : string.Create(CultureInfo.InvariantCulture, $"{FirstName}-process-{number}");
    }

    public static int Port(int number) => StressLoadPlan.FullStackGameServicePort + number - 1;

    // Refuses what a run cannot do. The script's own options are named, because its caller reads it.
    public static void Require(StressLoadPlanRequest request, StressLoadScenario scenario, int steadySeconds)
    {
        if (request.GameServices is < 1 or > MaximumProcesses)
        {
            throw new StressGeneratorOptionException($"-GameServices must be between 1 and {MaximumProcesses}.");
        }

        if (request.GameServices == 1 && request.StopGameService is null)
        {
            return;
        }

        if (scenario.Mode == StressRunMode.WorkerOnly)
        {
            throw new StressGeneratorOptionException(
                $"The scenario '{scenario.Name}' is worker-only and runs without GameService, so it takes neither -GameServices nor -StopGameService.");
        }

        if (request.StopGameService is not null && request.GameServices == 1)
        {
            throw new StressGeneratorOptionException(
                "-StopGameService needs another process that answers meanwhile, so it needs -GameServices 2 or more.");
        }

        if (scenario.Shards is { HasSecondGroup: true })
        {
            throw new StressGeneratorOptionException(
                $"The scenario '{scenario.Name}' has two Shard Groups with one GameService each, so it takes neither -GameServices nor -StopGameService.");
        }

        if (scenario.Outage is not null)
        {
            throw new StressGeneratorOptionException(
                $"The scenario '{scenario.Name}' has an outage of the only GameService, so it takes neither -GameServices nor -StopGameService.");
        }

        if (request.StopGameService is not null && steadySeconds < StressGameServiceStopOptions.MinimumSteadySeconds)
        {
            throw new StressGeneratorOptionException(
                $"The scenario '{scenario.Name}' has a steady interval of {steadySeconds} s. -StopGameService stops a process {StressGameServiceStopOptions.PlannedAtSeconds} s into it "
                + $"for {StressGameServiceStopOptions.PlannedSeconds} s and measures at least {StressGameServiceStopOptions.MinimumSecondsAfter} s after that, so it needs {StressGameServiceStopOptions.MinimumSteadySeconds} s. Pass -DurationSeconds 90.");
        }
    }

    public static IReadOnlyList<StressGameServiceProcess> Processes(int count)
    {
        return Enumerable.Range(1, count)
            .Select(number => new StressGameServiceProcess(
                ProcessName(number),
                string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{Port(number)}")))
            .ToArray();
    }

    // The addresses as the worker's and the generator's one setting takes them.
    public static string Addresses(int count)
    {
        return string.Join(ServiceAddresses.Separator, Processes(count).Select(process => process.Url));
    }

    // Adds the stop to the generator's arguments and GameService's settings, or does nothing
    // without one.
    public static StressGameServiceStopPlan? AddStop(
        StressLoadPlanRequest request,
        string runFolder,
        string workingDirectory,
        List<string> arguments,
        Dictionary<string, string> gameServiceEnvironment)
    {
        if (request.StopGameService is not { } kind)
        {
            return null;
        }

        if (kind == StressGameServiceStopKind.Orderly)
        {
            // Development stops without a drain, so the run would measure a stop that no deployment makes.
            using var settings = StressLoadPlan.GameServiceSettings(workingDirectory);
            gameServiceEnvironment[ShutdownDrainSetting] = settings.RootElement
                .GetProperty("Http").GetProperty("ShutdownDrainSeconds").GetInt32().ToString(CultureInfo.InvariantCulture);
        }

        var options = new StressGameServiceStopOptions(
            kind,
            TimeSpan.FromSeconds(StressGameServiceStopOptions.PlannedAtSeconds),
            TimeSpan.FromSeconds(StressGameServiceStopOptions.PlannedSeconds),
            runFolder);
        arguments.AddRange(
        [
            "--game-service-stop-at-seconds", StressGameServiceStopOptions.PlannedAtSeconds.ToString(CultureInfo.InvariantCulture),
            "--game-service-stop-seconds", StressGameServiceStopOptions.PlannedSeconds.ToString(CultureInfo.InvariantCulture),
            "--game-service-stop-kind", options.KindName
        ]);
        return new StressGameServiceStopPlan(
            options.KindName,
            StressGameServiceStopOptions.PlannedAtSeconds,
            StressGameServiceStopOptions.PlannedSeconds,
            options.RequestPath,
            options.WindowPath,
            RestartedName);
    }
}
