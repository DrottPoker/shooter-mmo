using System.Net.Http.Headers;
using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Health;
using Mmorpg.GameService.Platform.Hosting;
using Mmorpg.Server.Common.Configuration;
using Mmorpg.Server.Common.Health;
using Mmorpg.Server.Common.Networking;
using Mmorpg.SocialService;
using Npgsql;

if (ContainerProbe.IsProbe(args))
{
    Environment.ExitCode = await ContainerProbe.RunAsync(args, Console.Out, CancellationToken.None);
    return;
}

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;
config.AddOptionalDotEnvFile(Directory.GetCurrentDirectory(), AppContext.BaseDirectory);
config.AddEnvironmentVariables().AddCommandLine(args);
if (config["Social:ServiceKey"] is not { Length: >= 32 } key ||
    config.GetConnectionString("Social") is not { Length: > 0 } connectionString)
{
    throw new InvalidOperationException("Configure Social:ServiceKey and ConnectionStrings:Social.");
}

// SocialService looks for no other process of its own, so nothing compares the contract version.
var identity = new ServiceIdentity(
    "SocialService", "Mmorpg.SocialService", "src/Server/SocialService", ContractVersion: 1);
var configured = new NpgsqlConnectionStringBuilder(connectionString);
var db = new NpgsqlConnectionStringBuilder(connectionString)
{
    ApplicationName = identity.ProcessName,
    MaxPoolSize = Math.Min(configured.MaxPoolSize, 20),
    // Planning a statement costs about twice as much as running it.
    MaxAutoPrepare = PlatformOptions.DefaultMaximumPreparedStatements,
    CommandTimeout = 5,
    Timeout = 5
};
if (string.IsNullOrWhiteSpace(db.Database) || string.IsNullOrWhiteSpace(db.Username))
{
    throw new InvalidOperationException("SocialService requires a dedicated database and login.");
}

var directoryServices = DirectoryGateway.ReadAddresses(config);

builder.Services.AddSingleton(new PlatformOptions(identity, db.ConnectionString, TimeSpan.FromSeconds(2), true));
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(db.ConnectionString));
builder.Services.AddSingleton<DatabaseMigrationRunner>();
builder.Services.AddSingleton<PostgresHealthProbe>();
builder.Services.AddSingleton(services => new ServiceEndpointPool(
    "DirectoryService", directoryServices, services.GetRequiredService<ILogger<ServiceEndpointPool>>()));
builder.Services.AddSingleton(services =>
{
    // The endpoint handler replaces the origin when there are several.
    var pool = services.GetRequiredService<ServiceEndpointPool>();
    var http = new HttpClient(new ServiceEndpointHandler(pool) { InnerHandler = pool.CreatePrimaryHandler() })
    {
        BaseAddress = new Uri(directoryServices[0], "/internal/social/"),
        Timeout = TimeSpan.FromSeconds(4)
    };
    http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Social", key);
    return http;
});
builder.Services.AddSingleton<DirectoryGateway>();
builder.Services.AddKeyedSingleton("live", (_, _) => NpgsqlDataSource.Create(
    new NpgsqlConnectionStringBuilder(db.ConnectionString) { MaxPoolSize = 4 }.ConnectionString));
builder.Services.AddSingleton(services => new SocialStore(
    services.GetRequiredService<NpgsqlDataSource>(), services.GetRequiredKeyedService<NpgsqlDataSource>("live")));
builder.Services.AddSingleton<SocialHub>();
builder.Services.AddSingleton<SocialSocket>();
builder.Services.AddHostedService<SocialMaintenance>();

// No request URLs or socket payloads in the logs.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
await using var app = builder.Build();
var runner = app.Services.GetRequiredService<DatabaseMigrationRunner>();
await runner.ApplyUnlessAheadAsync(SocialSchema.All, app.Lifetime.ApplicationStopping);

app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(15),
    KeepAliveTimeout = TimeSpan.FromSeconds(10)
});
app.MapGet("/health/live", () => Results.Ok(new { service = "SocialService", status = "live" }));
app.MapGet("/health/ready", async (PostgresHealthProbe probe, CancellationToken ct) =>
    (await probe.CheckAsync(ct)).IsReachable
        ? Results.Ok(new { service = "SocialService", status = "ready" })
        : Results.StatusCode(503));
if (app.Environment.IsDevelopment())
{
    // Test the real credentials separately from readiness, without a player session.
    app.MapGet("/health/game", async (DirectoryGateway directory, CancellationToken ct) =>
    {
        try
        {
            await directory.ValidateAsync([Guid.Empty], ct);
            return Results.Ok();
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException
            or System.Text.Json.JsonException or InvalidDataException)
        {
            return Results.StatusCode(503);
        }
    });
}

app.Map("/social", (HttpContext context, SocialSocket socket) => socket.RunAsync(context));
await app.RunAsync();
