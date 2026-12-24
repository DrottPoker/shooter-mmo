using Mmorpg.GameService.Platform.Configuration;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Platform.Health;

public static class HealthEndpoints
{
    public static IEndpointRouteBuilder MapServiceHealthEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var serviceName = app.ServiceProvider.GetRequiredService<PlatformOptions>().Service.Name;
        app.MapGet("/", () => Results.Redirect("/health/ready"))
            .RequireRateLimiting(PublicRateLimitPolicy.PolicyName);

        // The two health routes are for the platform's probes, the proxy's and the container's, which
        // come every few seconds from one address. They carry no rate limit, as the worker's routes
        // carry none, so a prober is never answered 429 and taken for a service that is down. They
        // also answer from the stop signal on, so a limit could never be what takes the service out
        // of rotation. Readiness costs one round trip to each dependency, so
        // ServiceHealthService shares one check among the callers that ask within a second.
        app.MapGet("/health/live", () => Results.Ok(new
        {
            service = serviceName,
            status = "live",
            checkedAt = DateTimeOffset.UtcNow
        }));
        app.MapGet("/health/ready", async (
            ServiceHealthService healthService,
            CancellationToken cancellationToken) =>
        {
            var health = await healthService.CheckReadinessAsync(cancellationToken);
            return Results.Json(
                health,
                statusCode: health.Status == "ready"
                    ? StatusCodes.Status200OK
                    : StatusCodes.Status503ServiceUnavailable);
        });
        return app;
    }
}
