using System.Reflection;
using Mmorpg.Server.Telemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Mmorpg.GameService.Platform.Hosting;

// The telemetry of an HTTP service on Platform: the meters it names, ASP.NET Core requests, and
// Npgsql commands. Health probes are not traced, because they would bury the requests that matter.
public static class ServiceTelemetry
{
    // Npgsql publishes its meter and activity source under this name.
    public const string NpgsqlInstrumentationName = "Npgsql";

    public static WebApplicationBuilder AddServiceTelemetry(
        this WebApplicationBuilder builder,
        string telemetryServiceName,
        TelemetryOptions options,
        Assembly versionSource,
        IReadOnlyList<string> meterNames,
        params KeyValuePair<string, object>[] resourceAttributes)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(telemetryServiceName);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(versionSource);
        ArgumentNullException.ThrowIfNull(meterNames);

        var resource = new TelemetryResource(
            telemetryServiceName,
            TelemetryResource.ResolveServiceVersion(versionSource),
            ResolveServiceInstanceId(options),
            builder.Environment.EnvironmentName,
            resourceAttributes);
        builder.AddServerTelemetry(
            options,
            resource,
            meterNames,
            [NpgsqlInstrumentationName],
            metrics => metrics.AddAspNetCoreInstrumentation(),
            tracing => tracing.AddAspNetCoreInstrumentation(instrumentation =>
            {
                instrumentation.Filter = context => !context.Request.Path.StartsWithSegments("/health");
                instrumentation.RecordException = true;
            }));
        return builder;
    }

    // The host name keeps one series per host across restarts; replicas that share a
    // host must set Telemetry:ServiceInstanceId to stay apart.
    public static string ResolveServiceInstanceId(TelemetryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options.ServiceInstanceId ?? Environment.MachineName.ToLowerInvariant();
    }
}
