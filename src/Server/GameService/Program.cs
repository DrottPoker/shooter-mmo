using Mmorpg.GameService;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Config;
using Mmorpg.GameService.Items;
using Mmorpg.GameService.Placement.Development;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.Server.Common.Health;

// `probe` is the health check of a container: it runs before any host or configuration exists.
if (ContainerProbe.IsProbe(args))
{
    Environment.ExitCode = await ContainerProbe.RunAsync(args, Console.Out, CancellationToken.None);
    return;
}

// `migrate`, `migrate --plan`, and `audit` run instead of the web host; the other arguments configure.
// A command line that names one of them but is not one it understands is refused here, before
// the configuration or the database is touched.
ServiceDatabaseCommand? databaseCommand;
string[] configurationArgs;
try
{
    (databaseCommand, configurationArgs) = ServiceDatabaseCommandLine.Parse(GameServiceIdentity.Value, args);
}
catch (ServiceDatabaseCommandLineException exception)
{
    await Console.Error.WriteLineAsync(exception.Message);
    Environment.ExitCode = 1;
    return;
}

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = configurationArgs,
    ContentRootPath = AppContext.BaseDirectory
});
builder.AddServiceConfiguration(configurationArgs);

builder.Logging.ClearProviders();
builder.Logging.AddConsole();

var configuration = GameServiceConfiguration.Load(builder.Configuration, builder.Environment);
builder.AddGameServiceTelemetry(configuration);
builder.ConfigureGameServiceHost(configuration);

builder.Services.AddGameService(configuration);

var app = builder.Build();
var databaseInitializer = app.Services.GetRequiredService<ServiceDatabaseInitializer>();

if (databaseCommand is { } command)
{
    Environment.ExitCode = await ServiceDatabaseCommandLine.RunAsync(
        command,
        app.Services,
        Console.Out,
        Console.Error,
        CancellationToken.None);
    // Flushes the console log before the process ends.
    await app.DisposeAsync();
    return;
}

app.UseGameServicePipeline();

// Without migrations at startup, a separate migrate run prepares the database, and a start
// refuses a database that it would still change.
var unknownMigrations = await databaseInitializer.PrepareForStartAsync(
    configuration.Platform.RunMigrationsOnStartup,
    app.Logger,
    CancellationToken.None);
app.Services.GetRequiredService<DatabaseAheadState>().Record(
    [.. app.Services.GetRequiredService<ServiceSchema>().Migrations.Select(migration => migration.Id)],
    unknownMigrations);

var commandExitCode = await ChatCommandLine.TryRunAsync(app.Services, args)
    ?? await ItemsCommandLine.TryRunAsync(app.Services, args, app.Logger);
if (commandExitCode is not null)
{
    Environment.ExitCode = commandExitCode.Value;
    return;
}

var peers = app.Services.GetRequiredService<ServicePeers>();
if (app.Services.GetRequiredService<DevelopmentSimulationBotOptions>().Enabled)
{
    await peers.EnsureAloneAsync(
        "DevelopmentSimulationBots:Enabled is true, and the tickets and sessions of the development bots live in the memory of one process",
        CancellationToken.None);
}

if (await peers.FindConnectionShortageAsync(CancellationToken.None) is { } shortage)
{
    app.Logger.LogWarning("{DatabaseConnectionShortage}", shortage);
}

app.MapGameService(configuration);

app.LogServiceSettings(configuration.Platform.Http, configuration.Telemetry);

app.Run();
