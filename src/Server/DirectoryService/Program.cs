using Mmorpg.DirectoryService;
using Mmorpg.DirectoryService.Commands;
using Mmorpg.DirectoryService.Config;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.Server.Common.Health;

// `probe` is the health check of a container: it runs before any host or configuration exists.
if (ContainerProbe.IsProbe(args))
{
    Environment.ExitCode = await ContainerProbe.RunAsync(args, Console.Out, CancellationToken.None);
    return;
}

// A command runs instead of the web host. One that is not written right is refused here, before the
// configuration or the database is touched.
DirectoryCommand? command;
string[] configurationArgs;
try
{
    (command, configurationArgs) = DirectoryCommandLine.Parse(args);
}
catch (DirectoryCommandLineException exception)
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

var configuration = DirectoryServiceConfiguration.Load(builder.Configuration, builder.Environment);
builder.AddDirectoryServiceTelemetry(configuration);
builder.ConfigureDirectoryServiceHost(configuration);

builder.Services.AddDirectoryService(configuration);

var app = builder.Build();

if (command is not null)
{
    Environment.ExitCode = await DirectoryCommandLine.RunAsync(
        command,
        app.Services,
        Console.Out,
        Console.Error,
        CancellationToken.None);
    // Flushes the console log before the process ends.
    await app.DisposeAsync();
    return;
}

app.UseDirectoryServicePipeline();

await app.PrepareDatabaseAsync(CancellationToken.None);

if (await app.Services.GetRequiredService<ServicePeers>().FindConnectionShortageAsync(CancellationToken.None) is { } shortage)
{
    app.Logger.LogWarning("{DatabaseConnectionShortage}", shortage);
}

app.MapDirectoryService(configuration);

app.LogServiceSettings(configuration.Platform.Http, configuration.Telemetry);

app.Run();
