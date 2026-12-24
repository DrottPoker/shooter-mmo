using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Accounts;

internal static class ShardEndpoints
{
    public static IEndpointRouteBuilder MapShardEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/shards", async (ShardGroupReports reports, CancellationToken cancellationToken) =>
                Results.Ok(await reports.ListAsync(cancellationToken)))
            .RequireRateLimiting(PublicRateLimitPolicy.PolicyName);
        return app;
    }
}
