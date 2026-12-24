using System.Security.Claims;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Accounts;

internal static class CharacterEndpoints
{
    public static IEndpointRouteBuilder MapCharacterEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/characters");
        group.RequireAuthorization(AuthenticationConstants.AccountSessionPolicy);

        group.MapGet("/", async (
            ClaimsPrincipal principal,
            CharacterService characterService,
            CancellationToken cancellationToken) =>
        {
            var result = await characterService.ListAsync(principal.GetAccountId(), cancellationToken);
            return result.ToHttpResult();
        }).RequireRateLimiting(AccountRateLimitPolicies.Read);

        group.MapPost("/", async (
            ClaimsPrincipal principal,
            CreateCharacterRequest createRequest,
            CharacterService characterService,
            CancellationToken cancellationToken) =>
        {
            var result = await characterService.CreateAsync(
                principal.GetAccountId(),
                createRequest,
                cancellationToken);

            return result.ToHttpResult();
        }).RequireRateLimiting(AccountRateLimitPolicies.Action);

        app.MapGet("/api/character-appearance", async (
                CharacterService characterService,
                CancellationToken cancellationToken) =>
                (await characterService.ReadAppearancesAsync(cancellationToken)).ToHttpResult())
            .RequireAuthorization(AuthenticationConstants.AccountSessionPolicy)
            .RequireRateLimiting(AccountRateLimitPolicies.Read);

        return app;
    }
}
