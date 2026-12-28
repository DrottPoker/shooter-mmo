using System.Security.Claims;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.GameService.Platform.Security;

namespace Mmorpg.GameService.Operators;

// What the control panel's server asks a Shard Group for an operator, and the route on which a
// worker carries out an order for a character that it simulates.
internal static class OperatorEndpoints
{
    public static void MapOperatorEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(OperatorAuthentication.RoutePrefix)
            .RequireAuthorization(OperatorAuthentication.Policy)
            .WithMetadata(new SensitiveResponseAttribute());
        group.MapGet("/catalog", async (OperatorCharacters characters, CancellationToken ct) =>
            Results.Ok(await characters.ReadCatalogAsync(ct)));
        group.MapGet("/characters/{characterId:guid}", async (
            Guid characterId, OperatorCharacters characters, CancellationToken ct) =>
            (await characters.ReadAsync(characterId, ct) is { } character
                ? ServiceResult<OperatorCharacter>.Ok(character)
                : ServiceResult<OperatorCharacter>.NotFound(
                    "character_not_found", "The character does not live here.")).ToHttpResult());
        group.MapPost("/characters/{characterId:guid}/orders", async (
            Guid characterId, OperatorOrderRequest request, OperatorOrderService orders, CancellationToken ct) =>
            (await orders.OrderAsync(characterId, request, ct)).ToHttpResult());
        group.MapPost("/orders/{orderId:guid}/cancel", async (
            Guid orderId, OperatorOrderService orders, CancellationToken ct) =>
            (await orders.CancelAsync(orderId, ct)).ToHttpResult());

        endpoints.MapPost(
            "/api/simulation-sessions/{simulationSessionId:guid}/operator-orders/{orderId:guid}",
            async (
                Guid simulationSessionId,
                Guid orderId,
                SimulationOperatorOrderRequest request,
                ClaimsPrincipal principal,
                OperatorOrderService orders,
                CancellationToken ct) =>
                (await orders.CarryOutLiveAsync(
                    principal.GetSimulationWorkerId(), simulationSessionId, orderId, request, ct)).ToHttpResult())
            .RequireAuthorization(AuthenticationConstants.SimulationWorkerPolicy)
            .WithMetadata(new SensitiveResponseAttribute());
    }
}
