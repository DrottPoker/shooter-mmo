using System.Security.Claims;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Accounts.Plays;

internal static class PlayEndpoints
{
    public static IEndpointRouteBuilder MapPlayEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/shards/{shardId}/join", async (
            string shardId,
            JoinShardRequest joinRequest,
            ClaimsPrincipal principal,
            PlayService playService,
            CancellationToken cancellationToken) =>
        {
            var result = await playService.JoinAsync(
                new AuthenticatedAccount(
                    principal.GetAccountId(),
                    principal.Identity!.Name!,
                    principal.GetSessionId()),
                shardId,
                joinRequest,
                cancellationToken);
            return result.ToHttpResult();
        })
            .RequireAuthorization(AuthenticationConstants.AccountSessionPolicy)
            .RequireRateLimiting(AccountRateLimitPolicies.Action)
            .WithMetadata(new SensitiveResponseAttribute());
        return app;
    }
}
