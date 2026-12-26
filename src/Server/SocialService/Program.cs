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

// The contract version covers the tables and notes that several instances share while they run.
var identity = new ServiceIdentity(
    "SocialService", "Mmorpg.SocialService", "src/Server/SocialService", ContractVersion: 1);
var configured = new NpgsqlConnectionStringBuilder(connectionString);
var db = new NpgsqlConnectionStringBuilder(connectionString)
{
    ApplicationName = ServicePeers.CreateApplicationName(identity),
    MaxPoolSize = Math.Min(configured.MaxPoolSize, 20),
    CommandTimeout = 5,
    Timeout = 5
};
if (string.IsNullOrWhiteSpace(db.Database) || string.IsNullOrWhiteSpace(db.Username))
{
    throw new InvalidOperationException("SocialService requires a dedicated database and login.");
}

var directoryServices = DirectoryGateway.ReadAddresses(config);

// A developer does not wait for a proxy that is not there.
config[HttpServerOptions.ShutdownDrainKey] ??= builder.Environment.IsDevelopment() ? "0" : null;
var errors = new List<string>();
var options = new PlatformOptions(identity, db.ConnectionString, TimeSpan.FromSeconds(2), true)
{
    Http = HttpServerOptions.Read(config, errors)
};
if (errors.Count > 0)
{
    throw new InvalidOperationException(string.Join(' ', errors));
}

builder.Services.AddSingleton(options);
builder.Services.Configure<HostOptions>(host => host.ShutdownTimeout = options.Http.ShutdownTimeout);

// Only for the start, which locks and creates tables. Its connection closes when nothing uses it any more.
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(db.ConnectionString)
{
    ConnectionIdleLifetime = 10,
    ConnectionPruningInterval = 5
}.ConnectionString));
builder.Services.AddSingleton<DatabaseMigrationRunner>();
builder.Services.AddSingleton<ServicePeers>();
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
builder.Services.AddKeyedSingleton("players", (_, _) => NpgsqlDataSource.Create(SocialStore.Connect(db.ConnectionString)));
builder.Services.AddKeyedSingleton("live", (_, _) => NpgsqlDataSource.Create(SocialStore.Connect(db.ConnectionString, 4)));
builder.Services.AddSingleton(services => new SocialStore(
    services.GetRequiredKeyedService<NpgsqlDataSource>("players"), services.GetRequiredKeyedService<NpgsqlDataSource>("live")));
// Beside the pool of the players, whose rush says nothing about the database.
builder.Services.AddSingleton(services => new PostgresHealthProbe(
    services.GetRequiredKeyedService<NpgsqlDataSource>("live"), options));
builder.Services.AddSingleton<SocialHealth>();
builder.Services.AddSingleton<SocialHub>();
builder.Services.AddSingleton<SocialSocket>();
builder.Services.AddHostedService<SocialMaintenance>();
builder.Services.AddSocialStop();

// No request URLs or socket payloads in the logs.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
await using var app = builder.Build();
var runner = app.Services.GetRequiredService<DatabaseMigrationRunner>();
var database = app.Services.GetRequiredService<NpgsqlDataSource>();
await SocialHost.WaitForDatabaseAsync(database, TimeSpan.FromSeconds(20), app.Lifetime.ApplicationStopping);
await SocialHost.EnsureNoOlderBuildAsync(database, identity.ProcessName, app.Lifetime.ApplicationStopping);
await app.Services.GetRequiredService<ServicePeers>().EnsureMayRunBesideAsync(
    _ => Task.FromResult<IReadOnlyList<string>>([]), app.Lifetime.ApplicationStopping);
await runner.ApplyUnlessAheadAsync(SocialSchema.All, app.Lifetime.ApplicationStopping);

app.UseWebSockets(new WebSocketOptions
{
    KeepAliveInterval = TimeSpan.FromSeconds(15),
    KeepAliveTimeout = TimeSpan.FromSeconds(10)
});
app.MapGet("/health/live", () => Results.Ok(new { service = "SocialService", status = "live" }));
app.MapGet("/health/ready", async (SocialHealth health, CancellationToken ct) =>
{
    var status = await health.CheckAsync(ct);
    return Results.Json(new { service = "SocialService", status }, statusCode: status == "ready" ? 200 : 503);
});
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
