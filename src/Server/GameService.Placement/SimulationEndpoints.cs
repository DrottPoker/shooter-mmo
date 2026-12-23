using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Development;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Placement;

internal static class SimulationEndpoints
{
    public static IEndpointRouteBuilder MapSimulationEndpoints(this IEndpointRouteBuilder app)
    {
        var shardGroup = app.MapGroup("/api/shards");

        shardGroup.MapGet("/", async (
            ShardService shardService,
            CancellationToken cancellationToken) =>
        {
            var result = await shardService.ListShardsAsync(cancellationToken);
            return result.ToHttpResult();
        }).RequireRateLimiting(PublicRateLimitPolicy.PolicyName);

        shardGroup.MapPost("/{shardId}/join", async (
            string shardId,
            JoinShardRequest joinRequest,
            ClaimsPrincipal principal,
            ShardService shardService,
            CancellationToken cancellationToken) =>
        {
            var result = await shardService.CreateJoinTicketAsync(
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

        var workerGroup = app.MapGroup("/api/simulation-workers");

        workerGroup.MapPost("/{workerId}/heartbeat", async (
            string workerId,
            SimulationWorkerHeartbeatRequest request,
            ClaimsPrincipal principal,
            SimulationWorkerRegistryService registryService,
            CancellationToken cancellationToken) =>
        {
            if (!string.Equals(
                    workerId,
                    principal.GetSimulationWorkerId(),
                    StringComparison.Ordinal))
            {
                return ServiceResult<SimulationWorkerHeartbeatResponse>.Forbidden(
                    "service_worker_mismatch",
                    "The authenticated simulation worker cannot heartbeat another worker identity.")
                    .ToHttpResult();
            }

            var result = await registryService.HeartbeatAsync(
                workerId,
                request,
                cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(AuthenticationConstants.SimulationWorkerPolicy);

        workerGroup.MapPost("/{workerId}/offline", async (
            string workerId,
            SimulationWorkerOfflineRequest request,
            ClaimsPrincipal principal,
            SimulationWorkerRegistryService registryService,
            CancellationToken cancellationToken) =>
        {
            if (!string.Equals(
                    workerId,
                    principal.GetSimulationWorkerId(),
                    StringComparison.Ordinal))
            {
                return ServiceResult<SimulationWorkerOfflineResponse>.Forbidden(
                    "service_worker_mismatch",
                    "The authenticated simulation worker cannot update another worker identity.")
                    .ToHttpResult();
            }

            var result = await registryService.MarkOfflineAsync(
                workerId,
                request,
                cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(AuthenticationConstants.SimulationWorkerPolicy);

        // The complete list of a worker runtime's sessions, in one request.
        workerGroup.MapPost("/{workerId}/session-comparison", async (
            string workerId,
            SimulationSessionComparisonRequest request,
            ClaimsPrincipal principal,
            SimulationSessionComparisonService comparisonService,
            CancellationToken cancellationToken) =>
        {
            if (!string.Equals(
                    workerId,
                    principal.GetSimulationWorkerId(),
                    StringComparison.Ordinal))
            {
                return ServiceResult<SimulationSessionComparisonResponse>.Forbidden(
                    "service_worker_mismatch",
                    "The authenticated simulation worker cannot compare the sessions of another worker identity.")
                    .ToHttpResult();
            }

            var result = await comparisonService.CompareAsync(
                workerId,
                request,
                cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(AuthenticationConstants.SimulationWorkerPolicy)
            .WithMetadata(new RequestSizeLimitAttribute(SimulationSessionComparisonService.MaximumRequestBytes));

        // The changed character states of a worker runtime's sessions, in one batch.
        workerGroup.MapPost("/{workerId}/checkpoint", async (
            string workerId,
            SimulationCharacterCheckpointRequest request,
            ClaimsPrincipal principal,
            SimulationSessionService simulationSessionService,
            CancellationToken cancellationToken) =>
        {
            if (!string.Equals(
                    workerId,
                    principal.GetSimulationWorkerId(),
                    StringComparison.Ordinal))
            {
                return ServiceResult<SimulationCharacterCheckpointResponse>.Forbidden(
                    "service_worker_mismatch",
                    "The authenticated simulation worker cannot save the character states of another worker identity.")
                    .ToHttpResult();
            }

            var result = await simulationSessionService.CheckpointAsync(
                workerId,
                request,
                cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(AuthenticationConstants.SimulationWorkerPolicy);

        app.MapPost("/api/simulation-join-tickets/consume", async (
            ConsumeSimulationJoinTicketRequest consumeRequest,
            ClaimsPrincipal principal,
            ShardService shardService,
            DevelopmentSimulationBotAuthority developmentBotAuthority,
            CancellationToken cancellationToken) =>
        {
            if (!string.Equals(
                    consumeRequest.WorkerId,
                    principal.GetSimulationWorkerId(),
                    StringComparison.Ordinal))
            {
                return ServiceResult<ConsumedSimulationJoinTicketResponse>.Forbidden(
                    "service_worker_mismatch",
                    "The authenticated simulation worker cannot consume another worker's ticket.")
                    .ToHttpResult();
            }

            var result = developmentBotAuthority.TryConsumeTicket(
                consumeRequest,
                out var developmentBotResult)
                ? developmentBotResult
                : await shardService.ConsumeJoinTicketAsync(
                    consumeRequest,
                    cancellationToken);
            return result.ToHttpResult();
        })
            .RequireAuthorization(AuthenticationConstants.SimulationWorkerPolicy)
            .WithMetadata(new SensitiveResponseAttribute());

        // A session's character stores its whole ability bar, whose abilities the worker checked.
        app.MapPost("/api/simulation-sessions/{simulationSessionId:guid}/ability-bar", async (
            Guid simulationSessionId,
            SimulationAbilityBarChangeRequest request,
            ClaimsPrincipal principal,
            SimulationAbilityBarService abilityBarService,
            CancellationToken cancellationToken) =>
        {
            var result = await abilityBarService.ChangeAsync(
                simulationSessionId,
                principal.GetSimulationWorkerId(),
                request,
                cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(AuthenticationConstants.SimulationWorkerPolicy);

        // A session's character stores its whole action bar, whose items the worker checked.
        app.MapPost("/api/simulation-sessions/{simulationSessionId:guid}/action-bar", async (
            Guid simulationSessionId,
            SimulationActionBarChangeRequest request,
            ClaimsPrincipal principal,
            SimulationActionBarService actionBarService,
            CancellationToken cancellationToken) =>
        {
            var result = await actionBarService.ChangeAsync(
                simulationSessionId,
                principal.GetSimulationWorkerId(),
                request,
                cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(AuthenticationConstants.SimulationWorkerPolicy);

        // A session's character lowers or raises its headwear, or in Development takes another
        // body model and look.
        app.MapPost("/api/simulation-sessions/{simulationSessionId:guid}/appearance", async (
            Guid simulationSessionId,
            SimulationAppearanceChangeRequest request,
            ClaimsPrincipal principal,
            SimulationAppearanceService appearanceService,
            CancellationToken cancellationToken) =>
        {
            var result = await appearanceService.ChangeAsync(
                simulationSessionId,
                principal.GetSimulationWorkerId(),
                request,
                cancellationToken);
            return result.ToHttpResult();
        }).RequireAuthorization(AuthenticationConstants.SimulationWorkerPolicy);

        // A development bot has no stored state, so its release ignores a final state.
        app.MapPost("/api/simulation-sessions/{simulationSessionId:guid}/release", async (
            Guid simulationSessionId,
            SimulationSessionReleaseRequest request,
            ClaimsPrincipal principal,
            SimulationSessionService simulationSessionService,
            DevelopmentSimulationBotAuthority developmentBotAuthority,
            CancellationToken cancellationToken) =>
        {
            var workerId = principal.GetSimulationWorkerId();
            var result = developmentBotAuthority.TryReleaseSession(
                simulationSessionId,
                workerId,
                request.Credentials,
                out var developmentBotResult)
                ? developmentBotResult
                : await simulationSessionService.ReleaseAsync(
                    simulationSessionId,
                    workerId,
                    request,
                    cancellationToken);

            return result.ToHttpResult();
        }).RequireAuthorization(AuthenticationConstants.SimulationWorkerPolicy);

        return app;
    }
}
