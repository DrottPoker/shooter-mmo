using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.Server.Common.Configuration;
using Mmorpg.Server.Telemetry;

namespace Mmorpg.GameService.Platform.Hosting;

// The steps of a start that every service on Platform shares. The host's Program.cs decides their
// order.
public static class ServiceHost
{
    // The configuration sources, each over the one before: the shipped files below Config, the
    // optional .env file, the environment, and the command line.
    public static WebApplicationBuilder AddServiceConfiguration(
        this WebApplicationBuilder builder,
        string[] configurationArgs)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configurationArgs);

        builder.Configuration
            .AddJsonFile(
                Path.Combine("Config", "appsettings.json"),
                optional: false,
                reloadOnChange: false)
            .AddJsonFile(
                Path.Combine(
                    "Config",
                    $"appsettings.{builder.Environment.EnvironmentName}.json"),
                optional: true,
                reloadOnChange: false);
        builder.Configuration.AddOptionalDotEnvFile(
            Directory.GetCurrentDirectory(),
            AppContext.BaseDirectory);
        builder.Configuration.AddEnvironmentVariables();
        builder.Configuration.AddCommandLine(configurationArgs);
        return builder;
    }

    // Kestrel's request limits and the host's shutdown timeout, from the Http section and the
    // largest request body that the service takes, as docs/SERVICE_FEATURES.md describes under
    // Behind A Proxy.
    public static WebApplicationBuilder ConfigureServiceLimits(
        this WebApplicationBuilder builder,
        HttpServerOptions http,
        long maximumRequestBodyBytes)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(http);

        builder.WebHost.ConfigureKestrel(options =>
        {
            options.Limits.MaxRequestBodySize = maximumRequestBodyBytes;
            options.Limits.MaxRequestHeadersTotalSize = http.MaxRequestHeadersTotalSizeBytes;
            options.Limits.MaxRequestHeaderCount = http.MaxRequestHeaderCount;
            options.Limits.MaxRequestLineSize = http.MaxRequestLineSizeBytes;
            options.Limits.RequestHeadersTimeout = http.RequestHeadersTimeout;
            options.Limits.KeepAliveTimeout = http.KeepAliveTimeout;
        });
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = http.ShutdownTimeout);
        return builder;
    }

    // Prepares the database before anything serves. Without migrations at startup, a separate migrate
    // run prepares it, and a start refuses a database that it would still change. The migrations
    // that a newer release added are kept for whatever judges data with this build's rules.
    public static async Task PrepareDatabaseAsync(this WebApplication app, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(app);

        var unknownMigrations = await app.Services.GetRequiredService<ServiceDatabaseInitializer>().PrepareForStartAsync(
            app.Services.GetRequiredService<PlatformOptions>().RunMigrationsOnStartup,
            app.Logger,
            cancellationToken);
        app.Services.GetRequiredService<DatabaseAheadState>().Record(
            [.. app.Services.GetRequiredService<ServiceSchema>().Migrations.Select(migration => migration.Id)],
            unknownMigrations);
    }

    // Says at the start whom the service takes client addresses from and where it exports telemetry.
    public static void LogServiceSettings(
        this WebApplication app,
        HttpServerOptions http,
        TelemetryOptions telemetry)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(telemetry);

        if (http.TrustsProxies)
        {
            app.Logger.LogInformation(
                "Client addresses come from X-Forwarded-For of the trusted proxies {TrustedProxies}.",
                app.Configuration[HttpServerOptions.TrustedProxiesKey]);
        }
        else
        {
            app.Logger.LogInformation(
                "No trusted proxies are configured: the connection's address is the client's, and forwarded headers are ignored.");
        }

        if (telemetry.IsEnabled)
        {
            app.Logger.LogInformation(
                "Exporting metrics, traces, and logs over OTLP to {OtlpEndpoint}.",
                telemetry.OtlpEndpoint);
        }
        else
        {
            app.Logger.LogInformation(
                "Telemetry export is disabled. Set Telemetry:OtlpEndpoint to export metrics, traces, and logs.");
        }
    }
}
