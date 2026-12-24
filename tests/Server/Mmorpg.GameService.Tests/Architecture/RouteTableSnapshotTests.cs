using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Tests.Architecture;

// Clients, workers, and tools depend on these routes, methods, policies, rate limits,
// and no-store rules. Moving endpoints between modules must not change any of them.
public sealed class RouteTableSnapshotTests
{
    private static readonly string[] ExpectedRoutes =
    [
        "DELETE /api/accounts/sessions/{sessionId:guid} auth=AccountSession rate=account-action sensitive=no",
        "GET / auth=- rate=public sensitive=no",
        "GET /api/accounts/me auth=AccountSession rate=account-read sensitive=no",
        "GET /api/accounts/session auth=AccountSession rate=account-read sensitive=no",
        "GET /api/character-appearance auth=AccountSession rate=account-read sensitive=no",
        "GET /api/characters/ auth=AccountSession rate=account-read sensitive=no",
        "GET /api/characters/{characterId:guid}/bank auth=GroupAccountSession rate=account-read sensitive=yes",
        "GET /api/characters/{characterId:guid}/item-state auth=GroupAccountSession rate=account-read sensitive=yes",
        "GET /api/characters/{characterId:guid}/quests auth=GroupAccountSession rate=account-read sensitive=yes",
        "GET /api/characters/{characterId:guid}/recovery auth=GroupAccountSession rate=account-read sensitive=yes",
        "GET /api/content auth=- rate=content sensitive=no",
        "GET /api/content/{kind}/{id}/{revision} auth=- rate=content sensitive=no",
        "GET /api/content/{kind}/{locale}/{id}/{revision} auth=- rate=content sensitive=no",
        "GET /api/shards auth=- rate=public sensitive=no",
        "GET /api/simulation-workers/{workerId}/corpses auth=SimulationWorker rate=- sensitive=yes",
        "GET /health/live auth=- rate=- sensitive=no",
        "GET /health/ready auth=- rate=- sensitive=no",
        "POST /api/accounts/login auth=- rate=login sensitive=yes",
        "POST /api/accounts/logout auth=AccountSession rate=account-action sensitive=no",
        "POST /api/accounts/register auth=- rate=register sensitive=yes",
        "POST /api/characters/ auth=AccountSession rate=account-action sensitive=no",
        "POST /api/characters/{characterId:guid}/item-operations/destroy auth=GroupAccountSession rate=account-action sensitive=yes",
        "POST /api/characters/{characterId:guid}/item-operations/merge auth=GroupAccountSession rate=account-action sensitive=yes",
        "POST /api/characters/{characterId:guid}/item-operations/relocate auth=GroupAccountSession rate=account-action sensitive=yes",
        "POST /api/characters/{characterId:guid}/item-operations/split auth=GroupAccountSession rate=account-action sensitive=yes",
        "POST /api/development/simulation-bots/join-tickets auth=- rate=- sensitive=yes",
        "POST /api/development/stack-stress/characters/{characterId:guid}/inventory-fixture auth=GroupAccountSession rate=- sensitive=yes",
        "POST /api/development/stack-stress/characters/{characterId:guid}/kit auth=GroupAccountSession rate=- sensitive=yes",
        "POST /api/development/stack-stress/loot-hotspot auth=GroupAccountSession rate=- sensitive=yes",
        "POST /api/shards/{shardId}/join auth=AccountSession rate=account-action sensitive=yes",
        "POST /api/simulation-join-tickets/consume auth=SimulationWorker rate=- sensitive=yes",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/ability-bar auth=SimulationWorker rate=- sensitive=no",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/action-bar auth=SimulationWorker rate=- sensitive=no",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/ammunition-consumptions auth=SimulationWorker rate=- sensitive=yes",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/appearance auth=SimulationWorker rate=- sensitive=no",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/corpses/{corpseId:guid}/item-operations auth=SimulationWorker rate=- sensitive=yes",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/corpses/{corpseId:guid}/open auth=SimulationWorker rate=- sensitive=yes",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/item-operations auth=SimulationWorker rate=- sensitive=yes",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/mob-loot-grants auth=SimulationWorker rate=- sensitive=yes",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/mob-loot-grants/loot-all auth=SimulationWorker rate=- sensitive=yes",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/player-deaths auth=SimulationWorker rate=- sensitive=yes",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/quest-drops auth=SimulationWorker rate=- sensitive=yes",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/quest-log auth=SimulationWorker rate=- sensitive=yes",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/quest-operations auth=SimulationWorker rate=- sensitive=yes",
        "POST /api/simulation-sessions/{simulationSessionId:guid}/release auth=SimulationWorker rate=- sensitive=no",
        "POST /api/simulation-workers/{workerId}/checkpoint auth=SimulationWorker rate=- sensitive=no",
        "POST /api/simulation-workers/{workerId}/heartbeat auth=SimulationWorker rate=- sensitive=no",
        "POST /api/simulation-workers/{workerId}/mob-corpses/durable auth=SimulationWorker rate=- sensitive=yes",
        "POST /api/simulation-workers/{workerId}/offline auth=SimulationWorker rate=- sensitive=no",
        "POST /api/simulation-workers/{workerId}/session-comparison auth=SimulationWorker rate=- sensitive=no",
        "POST /api/social/tickets auth=AccountSession rate=account-action sensitive=yes",
        "POST /internal/social/changes auth=SocialService rate=- sensitive=yes",
        "POST /internal/social/consume auth=SocialService rate=- sensitive=yes",
        "POST /internal/social/filters auth=SocialService rate=- sensitive=yes",
        "POST /internal/social/lookup auth=SocialService rate=- sensitive=yes",
        "POST /internal/social/sessions auth=SocialService rate=- sensitive=yes"
    ];

    [Fact]
    public async Task GameServiceRouteTableIsUnchanged()
    {
        var routes = await GameServiceRoutes.LoadAsync();

        var actual = routes
            .Select(Describe)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(ExpectedRoutes, actual);
    }

    private static string Describe(RouteEndpoint endpoint)
    {
        var methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods
            ?? [];
        var policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Select(data => data.Policy ?? "(default)")
            .ToArray();
        var rateLimitPolicy = endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
        var sensitive = endpoint.Metadata.GetMetadata<SensitiveResponseAttribute>() is not null;
        return string.Join(
            ' ',
            string.Join(',', methods),
            endpoint.RoutePattern.RawText,
            $"auth={(policies.Length == 0 ? "-" : string.Join(',', policies))}",
            $"rate={rateLimitPolicy ?? "-"}",
            $"sensitive={(sensitive ? "yes" : "no")}");
    }
}
