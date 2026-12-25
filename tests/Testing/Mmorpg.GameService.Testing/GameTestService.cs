using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mmorpg.GameService;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Config;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.Testing;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Text;

namespace Mmorpg.GameService.Testing;

// GameService as Program.cs builds it, with the settings that it ships and the catalogs of the tests,
// as the first Shard Group. The database belongs to the test.
internal sealed class GameTestService(string connectionString, Uri directoryAddress, Uri address)
    : TestServiceProcess(address, port => Build(Settings(connectionString, directoryAddress), port))
{
    public const string WorkerId = "local-simulation-worker-1";
    public const string WorkerSecret = "a-secret-of-the-worker-in-the-service-tests";

    // As Program.cs runs a command.
    public async Task<(int ExitCode, string Output, string Error)> RunAsync(params string[] args)
    {
        await using var output = new StringWriter();
        await using var error = new StringWriter();
        var (command, _) = GameServiceCommandLine.Parse(args);
        var exitCode = await ServiceDatabaseCommandLine.RunAsync(
            command!.Value, Services, output, error, TestContext.Current.CancellationToken);
        return (exitCode, output.ToString(), error.ToString());
    }

    private static Dictionary<string, string?> Settings(string connectionString, Uri directoryAddress)
    {
        return new Dictionary<string, string?>
        {
            ["AllowedHosts"] = "localhost;127.0.0.1",
            ["ConnectionStrings:Postgres"] = connectionString,
            ["Directory:ServiceAddresses"] = directoryAddress.ToString(),
            ["Directory:Secret"] = SplitServiceHost.SecretOf(ShardGroups.First),
            [$"ServiceAuthentication:SimulationWorkers:{WorkerId}"] = WorkerSecret,
            ["Audit:Enabled"] = "true",
            ["Http:ShutdownDrainSeconds"] = "0",
            ["WorldData:WorldsPath"] = RepositoryPaths.Worlds,
            ["Characters:AppearancePath"] = RepositoryPaths.CharacterAppearancePath,
            ["Characters:ProgressionRulesPath"] = RepositoryPaths.ProgressionRulesPath,
            ["Items:CatalogPath"] = RepositoryPaths.ItemCatalogFixtureRuntimePath,
            ["Quests:CatalogPath"] = RepositoryPaths.QuestCatalogFixtureRuntimePath,
            ["Content:AbilityCatalogPath"] = ContentLayout.GeneratedAbilityCatalogPath(RepositoryPaths.Generated),
            ["Content:TextTablesPath"] =
                ContentLayout.GeneratedTextDirectory(RepositoryPaths.Generated, TextTableFormat.SourceLocale)
        };
    }

    private static WebApplication Build(Dictionary<string, string?> settings, int port)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = DirectoryTestService.OnATestDatabase });
        builder.Logging.ClearProviders();
        builder.Host.UseDefaultServiceProvider(options =>
        {
            options.ValidateScopes = true;
            options.ValidateOnBuild = true;
        });
        builder.Configuration.Sources.Clear();
        builder.Configuration
            .AddJsonFile(Path.Combine(RepositoryPaths.Root, "src", "Server", "GameService", "Config", "appsettings.json"))
            .AddInMemoryCollection(settings);
        var configuration = GameServiceConfiguration.Load(builder.Configuration, builder.Environment);
        builder.AddGameServiceTelemetry(configuration);
        builder.ConfigureGameServiceHost(configuration);
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, port));
        builder.Services.AddGameService(configuration);

        var application = builder.Build();
        application.UseGameServicePipeline();
        application.MapGameService(configuration);
        return application;
    }
}
