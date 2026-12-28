using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.Server.Common.Health;
using Mmorpg.Server.Common.Identity;
using Mmorpg.Server.Common.Networking;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Corpses;
using Mmorpg.SimulationWorker.Telemetry;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Quests;

namespace Mmorpg.SimulationWorker.GameServiceApi;

// A call that fails for a passing reason asks the availability for a registry heartbeat at once,
// so the worker learns of an outage within about one timeout; the heartbeat itself reports
// its outcome there. Every call that fails for a reason of the channel, a timeout, no connection,
// an error that GameService did not make, a server error, an invalid answer, or refused
// credentials, is counted by route group and reason.
public sealed class GameServiceClient(
    HttpClient httpClient,
    GameServiceAvailability? availability = null,
    GameServiceCallMetrics? callMetrics = null)
{
    private const string HeartbeatOperation = "GameService.HeartbeatSimulationWorker";

    private const int MaximumRestoredCorpses = 4_096;
    // A death creates at most one Recovery delivery per protection source. The bound only
    // rejects malformed responses.
    private const int MaximumDeathRecoveryDeliveries = 8;
    private const int MaximumForwardedErrorCodeLength = 64;
    private const int MaximumForwardedErrorMessageLength = 256;

    // One player item or corpse operation touches only a few containers and items, so these
    // bounds only reject malformed responses.
    private const int MaximumOperationContainerRevisions = 8;
    private const int MaximumOperationItemRevisions = 32;
    // A sanity bound for Loot all, which moves every corpse item and tops up as many carried
    // stacks: a player corpse holds a whole inventory, equipment, and Bag.
    private const int MaximumLootAllItemRevisions = 512;
    private const int MaximumOperationRecoveryDeliveries = 8;

    // A character has one item per equipment slot, and the catalog has far fewer slots.
    private const int MaximumEquippedItems = 64;


    public async Task<DependencyHealth> CheckReadinessAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/health/ready");
            request.SetRepeatRule(RepeatRule.Read);
            using var response = await httpClient.SendAsync(request, cancellationToken);
            return new DependencyHealth(
                "game-service",
                new Uri(httpClient.BaseAddress!, "/health/ready").ToString(),
                response.IsSuccessStatusCode,
                response.IsSuccessStatusCode ? null : $"HTTP {(int)response.StatusCode}");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return new DependencyHealth(
                "game-service",
                httpClient.BaseAddress!.ToString(),
                false,
                "Request timed out.");
        }
        catch (HttpRequestException)
        {
            return new DependencyHealth(
                "game-service",
                httpClient.BaseAddress!.ToString(),
                false,
                "Connection failed.");
        }
    }

    public Task<GameServiceResult<SimulationWorkerHeartbeatResponse>>
        HeartbeatSimulationWorkerAsync(
            string workerId,
            SimulationWorkerHeartbeatRequest request,
            CancellationToken cancellationToken)
    {
        return PostAsync<SimulationWorkerHeartbeatRequest, SimulationWorkerHeartbeatResponse>(
            HeartbeatOperation,
            RepeatRule.Idempotent,
            $"/api/simulation-workers/{Uri.EscapeDataString(workerId)}/heartbeat",
            request,
            response => string.Equals(response.WorkerId, workerId, StringComparison.Ordinal)
                && string.Equals(response.RuntimeId, request.RuntimeId, StringComparison.Ordinal)
                && string.Equals(response.FleetId, request.FleetId, StringComparison.Ordinal)
                && string.Equals(response.NodeId, request.NodeId, StringComparison.Ordinal)
                && string.Equals(response.ShardId, request.ShardId, StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(response.WorldId)
                && !string.IsNullOrWhiteSpace(response.RuleSet)
                && response.RuleSet.Length <= 128
                && string.Equals(response.Host, request.Host, StringComparison.OrdinalIgnoreCase)
                && response.UdpPort == request.UdpPort
                && response.MaxConnections == request.MaxConnections
                && response.ActiveConnections == request.ActiveConnections
                && response.ProtocolVersion == request.ProtocolVersion
                && string.Equals(
                    response.SimulationRevision,
                    request.SimulationRevision,
                    StringComparison.Ordinal)
                && string.Equals(
                    response.CollisionRevision,
                    request.CollisionRevision,
                    StringComparison.Ordinal)
                && string.Equals(
                    response.ItemCatalogRevision,
                    request.ItemCatalogRevision,
                    StringComparison.Ordinal)
                && string.Equals(
                    response.QuestCatalogRevision,
                    request.QuestCatalogRevision,
                    StringComparison.Ordinal)
                && string.Equals(
                    response.AbilityCatalogRevision,
                    request.AbilityCatalogRevision,
                    StringComparison.Ordinal)
                && response.LastHeartbeatAt != default
                && response.OnlineUntil > response.LastHeartbeatAt
                && response.SessionLeaseSeconds > 0
                && response.SessionLeaseEpoch > 0
                && response.SessionChanges is not null
                && response.SessionChanges.All(IsValidSessionChange)
                && response.CharacterOrders is not null
                && response.CharacterOrders.All(order =>
                    order is not null && order.OrderId != Guid.Empty && order.SimulationSessionId != Guid.Empty)
                && response.CharacterOrders.DistinctBy(order => order.OrderId).Count() == response.CharacterOrders.Count,
            cancellationToken);
    }

    public Task<GameServiceResult<SimulationWorkerOfflineResponse>>
        MarkSimulationWorkerOfflineAsync(
            string workerId,
            string runtimeId,
            CancellationToken cancellationToken)
    {
        return PostAsync<SimulationWorkerOfflineRequest, SimulationWorkerOfflineResponse>(
            "GameService.MarkSimulationWorkerOffline",
            RepeatRule.Idempotent,
            $"/api/simulation-workers/{Uri.EscapeDataString(workerId)}/offline",
            new SimulationWorkerOfflineRequest(runtimeId),
            response => string.Equals(response.WorkerId, workerId, StringComparison.Ordinal)
                && string.Equals(response.RuntimeId, runtimeId, StringComparison.Ordinal)
                && response.OfflineAt != default,
            cancellationToken);
    }

    public Task<GameServiceResult<CorpseRestoreResponse>> RestoreDurableCorpsesAsync(
        string workerId,
        string workerRuntimeId,
        string shardId,
        CancellationToken cancellationToken)
    {
        var path = $"/api/simulation-workers/{Uri.EscapeDataString(workerId)}/corpses"
            + $"?workerRuntimeId={Uri.EscapeDataString(workerRuntimeId)}"
            + $"&shardId={Uri.EscapeDataString(shardId)}";
        return GetAsync<CorpseRestoreResponse>(
            "GameService.RestoreDurableCorpses",
            RepeatRule.Read,
            path,
            response => IsValidCorpseRestore(response, shardId),
            cancellationToken);
    }

    public Task<GameServiceResult<PersistentMobCorpseResponse>>
        CreatePersistentMobCorpseAsync(
            CreatePersistentMobCorpseRequest request,
            CancellationToken cancellationToken)
    {
        return PostAsync<CreatePersistentMobCorpseRequest, PersistentMobCorpseResponse>(
            "GameService.CreatePersistentMobCorpse",
            RepeatRule.OperationId,
            $"/api/simulation-workers/{Uri.EscapeDataString(request.WorkerId)}/mob-corpses/durable",
            request,
            response => response.OperationId == request.OperationId
                && response.Corpse is not null
                && response.Corpse.CorpseId == request.CorpseId
                && response.Corpse.SourceCharacterId is null
                && string.Equals(
                    response.Corpse.SourceActorDefinitionId,
                    request.SourceActorDefinitionId.Trim(),
                    StringComparison.Ordinal)
                && Math.Abs(((response.Corpse.ExpiresAt - response.Corpse.CreatedAt)
                        - TimeSpan.FromSeconds(request.LifetimeSeconds)).TotalMilliseconds)
                    <= 1d
                && IsValidDurableCorpse(response.Corpse, request.ShardId, null)
                && IsValidKeptQuestDrops(response.QuestDrops, request.Loot),
            cancellationToken);
    }

    public Task<GameServiceResult<SimulationItemTransactionResponse>> GrantLiveMobLootAsync(
        Guid simulationSessionId,
        SimulationMobLootGrantRequest request,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationMobLootGrantRequest, SimulationItemTransactionResponse>(
            "GameService.GrantLiveMobLoot",
            RepeatRule.OperationId,
            $"/api/simulation-sessions/{simulationSessionId}/mob-loot-grants",
            request,
            response => IsValidLiveMobLootGrant(response, request),
            cancellationToken);
    }

    public Task<GameServiceResult<SimulationMobLootAllResponse>> GrantLiveMobLootAllAsync(
        Guid simulationSessionId,
        SimulationMobLootAllRequest request,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationMobLootAllRequest, SimulationMobLootAllResponse>(
            "GameService.GrantLiveMobLootAll",
            RepeatRule.OperationId,
            $"/api/simulation-sessions/{simulationSessionId}/mob-loot-grants/loot-all",
            request,
            response => IsValidLiveMobLootAll(response, request),
            cancellationToken);
    }

    // The part of the quest drops rolled for a live corpse's owner that the owner's quests still
    // need. It only reads, so every call may be repeated.
    public Task<GameServiceResult<SimulationQuestDropResponse>> ResolveQuestDropsAsync(
        Guid simulationSessionId,
        SimulationQuestDropRequest request,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationQuestDropRequest, SimulationQuestDropResponse>(
            "GameService.ResolveQuestDrops",
            RepeatRule.Read,
            $"/api/simulation-sessions/{simulationSessionId}/quest-drops",
            request,
            response => IsValidQuestDrops(response, request),
            cancellationToken);
    }

    public Task<GameServiceResult<CorpseViewSnapshotResponse>> OpenCorpseAsync(
        Guid simulationSessionId,
        Guid corpseId,
        SimulationCorpseOpenRequest request,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationCorpseOpenRequest, CorpseViewSnapshotResponse>(
            "GameService.OpenCorpse",
            RepeatRule.Read,
            $"/api/simulation-sessions/{simulationSessionId}/corpses/{corpseId}/open",
            request,
            response => IsValidCorpseView(response, corpseId, request.ShardId),
            cancellationToken);
    }

    public Task<GameServiceResult<CorpseMutationResponse>> MutateCorpseAsync(
        Guid simulationSessionId,
        Guid corpseId,
        SimulationCorpseMutationRequest request,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationCorpseMutationRequest, CorpseMutationResponse>(
            "GameService.MutateCorpse",
            RepeatRule.OperationId,
            $"/api/simulation-sessions/{simulationSessionId}/corpses/{corpseId}/item-operations",
            request,
            response => IsValidCorpseMutation(response, request, corpseId),
            cancellationToken);
    }

    // Forwards the join request's ticket id, nonce, and proof. The call carries the transport key
    // back, so it must reach GameService over TLS or a private network.
    public Task<GameServiceResult<ConsumedSimulationJoinTicketResponse>> ConsumeJoinTicketAsync(
        RealtimeJoinRequest joinRequest,
        string workerId,
        string runtimeId,
        string shardId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(joinRequest);
        return PostAsync<ConsumeSimulationJoinTicketRequest, ConsumedSimulationJoinTicketResponse>(
            "GameService.ConsumeJoinTicket",
            RepeatRule.Never,
            "/api/simulation-join-tickets/consume",
            new ConsumeSimulationJoinTicketRequest(
                joinRequest.TicketId,
                joinRequest.ClientNonce,
                joinRequest.Proof,
                joinRequest.WireVersion,
                workerId,
                runtimeId,
                shardId),
            response => IsValidConsumedTicket(response, workerId, runtimeId, shardId),
            cancellationToken);
    }

    public Task<GameServiceResult<PlayerDeathPartitionResponse>> ProcessPlayerDeathAsync(
        Guid simulationSessionId,
        SimulationPlayerDeathRequest request,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationPlayerDeathRequest, PlayerDeathPartitionResponse>(
            "GameService.ProcessPlayerDeath",
            RepeatRule.OperationId,
            $"/api/simulation-sessions/{simulationSessionId}/player-deaths",
            request,
            response => IsValidPlayerDeathPartition(response, request),
            cancellationToken);
    }

    // Compares the complete list of one worker runtime's sessions with what GameService holds. The
    // answer names only the sessions that differ.
    public Task<GameServiceResult<SimulationSessionComparisonResponse>>
        CompareSimulationSessionsAsync(
            string workerId,
            SimulationSessionComparisonRequest request,
            CancellationToken cancellationToken)
    {
        return PostAsync<SimulationSessionComparisonRequest, SimulationSessionComparisonResponse>(
            "GameService.CompareSimulationSessions",
            RepeatRule.Idempotent,
            $"/api/simulation-workers/{Uri.EscapeDataString(workerId)}/session-comparison",
            request,
            response => IsValidSessionComparison(response, request),
            cancellationToken);
    }

    // Lowers or raises a session's headwear, or in Development stores another body model and look.
    public Task<GameServiceResult<SimulationAppearance>> ChangeAppearanceAsync(
        Guid simulationSessionId,
        SimulationAppearanceChangeRequest request,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationAppearanceChangeRequest, SimulationAppearance>(
            "GameService.ChangeAppearance",
            RepeatRule.Idempotent,
            $"/api/simulation-sessions/{simulationSessionId}/appearance",
            request,
            IsValidAppearance,
            cancellationToken);
    }

    // Stores a session's whole ability bar.
    public Task<GameServiceResult<SimulationAbilityBar>> ChangeAbilityBarAsync(
        Guid simulationSessionId,
        SimulationAbilityBarChangeRequest request,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationAbilityBarChangeRequest, SimulationAbilityBar>(
            "GameService.ChangeAbilityBar",
            RepeatRule.Idempotent,
            $"/api/simulation-sessions/{simulationSessionId}/ability-bar",
            request,
            IsValidAbilityBar,
            cancellationToken);
    }

    // Stores a session's whole action bar.
    public Task<GameServiceResult<SimulationActionBar>> ChangeActionBarAsync(
        Guid simulationSessionId,
        SimulationActionBarChangeRequest request,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationActionBarChangeRequest, SimulationActionBar>(
            "GameService.ChangeActionBar",
            RepeatRule.Idempotent,
            $"/api/simulation-sessions/{simulationSessionId}/action-bar",
            request,
            IsValidActionBar,
            cancellationToken);
    }

    public Task<GameServiceResult<SimulationSessionLeaseResponse>> ReleaseSimulationSessionAsync(
        Guid simulationSessionId,
        string workerRuntimeId,
        string sessionToken,
        CancellationToken cancellationToken)
    {
        return ReleaseSimulationSessionAsync(
            simulationSessionId,
            workerRuntimeId,
            sessionToken,
            null,
            cancellationToken);
    }

    // The release carries the character's final state when the worker has one.
    public Task<GameServiceResult<SimulationSessionLeaseResponse>> ReleaseSimulationSessionAsync(
        Guid simulationSessionId,
        string workerRuntimeId,
        string sessionToken,
        SimulationCharacterStateRequest? finalState,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationSessionReleaseRequest, SimulationSessionLeaseResponse>(
            "GameService.ReleaseSimulationSession",
            RepeatRule.Idempotent,
            $"/api/simulation-sessions/{simulationSessionId}/release",
            new SimulationSessionReleaseRequest(workerRuntimeId, sessionToken, finalState),
            response => IsValidSimulationSessionLease(response)
                && (finalState is not null || !response.FinalStateSaved),
            cancellationToken);
    }

    // Saves the changed character states of this worker runtime's sessions in one batch.
    public Task<GameServiceResult<SimulationCharacterCheckpointResponse>> CheckpointCharacterStatesAsync(
        string workerId,
        SimulationCharacterCheckpointRequest request,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationCharacterCheckpointRequest, SimulationCharacterCheckpointResponse>(
            "GameService.CheckpointCharacterStates",
            RepeatRule.Idempotent,
            $"/api/simulation-workers/{Uri.EscapeDataString(workerId)}/checkpoint",
            request,
            response => response.Accepted >= 0
                && response.Skipped >= 0
                && response.Accepted + response.Skipped == request.States.Count,
            cancellationToken);
    }

    public Task<GameServiceResult<SimulationItemTransactionResponse>> ConsumeAmmunitionAsync(
        Guid simulationSessionId,
        SimulationAmmunitionConsumptionRequest request,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationAmmunitionConsumptionRequest, SimulationItemTransactionResponse>(
            "GameService.ConsumeAmmunition",
            RepeatRule.OperationId,
            $"/api/simulation-sessions/{simulationSessionId}/ammunition-consumptions",
            request,
            response => IsValidAmmunitionConsumption(response, request),
            cancellationToken);
    }

    public Task<GameServiceResult<SimulationItemTransactionResponse>>
        MutateSimulationItemsAsync(
            Guid simulationSessionId,
            SimulationItemOperationRequest request,
            CancellationToken cancellationToken)
    {
        return PostAsync<SimulationItemOperationRequest, SimulationItemTransactionResponse>(
            "GameService.MutateSimulationItems",
            RepeatRule.OperationId,
            $"/api/simulation-sessions/{simulationSessionId}/item-operations",
            request,
            response => IsValidSimulationItemTransaction(response, request),
            cancellationToken);
    }

    // A quest action answers like an item operation and names the quests it changed.
    public Task<GameServiceResult<SimulationItemTransactionResponse>>
        MutateSimulationQuestsAsync(
            Guid simulationSessionId,
            SimulationQuestOperationRequest request,
            CancellationToken cancellationToken)
    {
        return PostAsync<SimulationQuestOperationRequest, SimulationItemTransactionResponse>(
            "GameService.MutateSimulationQuests",
            RepeatRule.OperationId,
            $"/api/simulation-sessions/{simulationSessionId}/quest-operations",
            request,
            response => IsValidCharacterTransaction(
                response, request.OperationId, request.OperationKind, request.CharacterId),
            cancellationToken);
    }

    // Carries out an open operator order for a live character. The order's id is the operation id.
    public Task<GameServiceResult<SimulationItemTransactionResponse>> CarryOutOperatorOrderAsync(
        Guid simulationSessionId,
        Guid orderId,
        SimulationOperatorOrderRequest request,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationOperatorOrderRequest, SimulationItemTransactionResponse>(
            "GameService.CarryOutOperatorOrder",
            RepeatRule.OperationId,
            $"/api/simulation-sessions/{simulationSessionId}/operator-orders/{orderId}",
            request,
            response => IsValidCharacterTransaction(response, orderId, "operator_order", request.CharacterId),
            cancellationToken);
    }

    // The quest log the worker keeps for a joining character.
    public Task<GameServiceResult<SimulationQuestLogResponse>> ReadSimulationQuestLogAsync(
        Guid simulationSessionId,
        SimulationQuestLogRequest request,
        CancellationToken cancellationToken)
    {
        return PostAsync<SimulationQuestLogRequest, SimulationQuestLogResponse>(
            "GameService.ReadSimulationQuestLog",
            RepeatRule.Read,
            $"/api/simulation-sessions/{simulationSessionId}/quest-log",
            request,
            response => IsValidQuestLog(response, request.CharacterId),
            cancellationToken);
    }

    // Each call is one span named after its operation. A failure code lands on that
    // span, and the HTTP client span and the GameService request nest below it. The rule says
    // whether ServiceEndpointHandler may send the call once more to another GameService process
    // when the first one was cut off, and docs/SERVICE_FEATURES.md says why it holds for each call.
    private async Task<GameServiceResult<TResponse>> PostAsync<TRequest, TResponse>(
        string operation,
        RepeatRule rule,
        string path,
        TRequest requestBody,
        Func<TResponse, bool> responseValidator,
        CancellationToken cancellationToken)
    {
        using var activity = SimulationWorkerTelemetry.StartOperation(operation);
        return RecordOutcome(
            operation,
            activity,
            await SendPostAsync(rule, path, requestBody, responseValidator, cancellationToken));
    }

    private async Task<GameServiceResult<TResponse>> GetAsync<TResponse>(
        string operation,
        RepeatRule rule,
        string path,
        Func<TResponse, bool> responseValidator,
        CancellationToken cancellationToken)
    {
        using var activity = SimulationWorkerTelemetry.StartOperation(operation);
        return RecordOutcome(
            operation,
            activity,
            await SendGetAsync(rule, path, responseValidator, cancellationToken));
    }

    private GameServiceResult<T> RecordOutcome<T>(
        string operation,
        Activity? activity,
        GameServiceResult<T> result)
    {
        if (!result.Succeeded)
        {
            SimulationWorkerTelemetry.RecordFailure(activity, result.Error!.Code);
            if (result.FailureReason is { } reason)
            {
                callMetrics?.RecordCallFailure(operation, reason);
            }

            if (availability is not null
                && !string.Equals(operation, HeartbeatOperation, StringComparison.Ordinal)
                && GameServiceOutcome.IsTransient(result.Error.Code, result.StatusCode))
            {
                availability.RequestProbe();
            }
        }

        return result;
    }

    private async Task<GameServiceResult<TResponse>> SendPostAsync<TRequest, TResponse>(
        RepeatRule rule,
        string path,
        TRequest requestBody,
        Func<TResponse, bool> responseValidator,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = JsonContent.Create(requestBody)
            };
            request.SetRepeatRule(rule);
            request.Headers.TryAddWithoutValidation(
                "X-Correlation-ID",
                CreateCorrelationId());
            using var response = await httpClient.SendAsync(request, cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                var responseBody = await ReadJsonAsync<TResponse>(response, cancellationToken);
                return responseBody is not null && responseValidator(responseBody)
                    ? GameServiceResult<TResponse>.Success(responseBody)
                    : InvalidResponse<TResponse>();
            }

            var failure = await ReadFailureAsync<TResponse>(response, cancellationToken);
            return request.WasRepeated() && GameServiceOutcome.IsRolledBack(failure.Error!.Code)
                ? Unanswered<TResponse>()
                : failure;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return Unanswered<TResponse>();
        }
        catch (HttpRequestException)
        {
            return GameServiceResult<TResponse>.Failure(
                (int)HttpStatusCode.ServiceUnavailable,
                "auth_service_unavailable",
                "GameService could not be reached.") with
            {
                FailureReason = GameServiceCallMetrics.UnreachableReason
            };
        }
        catch (JsonException)
        {
            return InvalidResponse<TResponse>();
        }
        catch (NotSupportedException)
        {
            return InvalidResponse<TResponse>();
        }
    }

    // The outcome is unknown: no answer came in time, or the call was cut off in one process and
    // the other one rolled back, which happens while the first one still holds the operation and
    // may commit it. Asking again with the same operation id tells.
    private static GameServiceResult<T> Unanswered<T>()
    {
        return GameServiceResult<T>.Failure(
            (int)HttpStatusCode.GatewayTimeout,
            "auth_service_timeout",
            "GameService did not respond before the timeout.") with
        {
            FailureReason = GameServiceCallMetrics.TimeoutReason
        };
    }

    private async Task<GameServiceResult<TResponse>> SendGetAsync<TResponse>(
        RepeatRule rule,
        string path,
        Func<TResponse, bool> responseValidator,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.SetRepeatRule(rule);
            request.Headers.TryAddWithoutValidation(
                "X-Correlation-ID",
                CreateCorrelationId());
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                var responseBody = await ReadJsonAsync<TResponse>(response, cancellationToken);
                return responseBody is not null && responseValidator(responseBody)
                    ? GameServiceResult<TResponse>.Success(responseBody)
                    : InvalidResponse<TResponse>();
            }

            return await ReadFailureAsync<TResponse>(response, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException)
        {
            return Unanswered<TResponse>();
        }
        catch (HttpRequestException)
        {
            return GameServiceResult<TResponse>.Failure(
                (int)HttpStatusCode.ServiceUnavailable,
                "auth_service_unavailable",
                "GameService could not be reached.") with
            {
                FailureReason = GameServiceCallMetrics.UnreachableReason
            };
        }
        catch (JsonException)
        {
            return InvalidResponse<TResponse>();
        }
        catch (NotSupportedException)
        {
            return InvalidResponse<TResponse>();
        }
    }

    private static string CreateCorrelationId()
    {
        return Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");
    }

    private static async Task<T?> ReadJsonAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken);
    }

    // Only an answer with a success status whose body fails its validation is invalid, which ends
    // the session of the player that asked: GameService and the worker disagree about the call.
    private static GameServiceResult<T> InvalidResponse<T>()
    {
        return GameServiceResult<T>.Failure(
            (int)HttpStatusCode.BadGateway,
            "invalid_auth_response",
            "GameService returned an invalid response.") with
        {
            FailureReason = GameServiceCallMetrics.InvalidResponseReason
        };
    }

    // GameService answers every failure with Problem Details that carry a code, which this keeps.
    // An error status without a usable code was not made by GameService, so what it says is read
    // from its status alone, as WithoutProblemCode does.
    private static async Task<GameServiceResult<TResponse>> ReadFailureAsync<TResponse>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var status = (int)response.StatusCode;
        var problem = await TryReadProblemAsync(response, cancellationToken);
        if (problem is null || string.IsNullOrWhiteSpace(problem.Code))
        {
            return WithoutProblemCode<TResponse>(status);
        }

        if (string.Equals(
                problem.Code,
                "invalid_service_credentials",
                StringComparison.Ordinal))
        {
            return AuthenticationFailed<TResponse>(
                "Simulation worker could not authenticate with GameService.");
        }

        var failure = GameServiceResult<TResponse>.Failure(
            status,
            NormalizeForwardedErrorCode(problem.Code),
            NormalizeForwardedErrorMessage(problem.Detail ?? problem.Message));
        // A domain refusal is the call working as designed; only a server error counts as failed.
        return status >= (int)HttpStatusCode.InternalServerError
            ? failure with { FailureReason = GameServiceCallMetrics.ServerErrorReason }
            : failure;
    }

    // A proxy error page or an empty body is no Problem Details, and neither is it a GameService
    // that disagrees with the worker, so it is never invalid_auth_response:
    //   - 500 and above: the outage that the status says, with the code of an unreachable
    //     GameService, which is transient, flips the availability as a lost connection does, and
    //     ends no session;
    //   - 401 and 407: the credentials are wrong, as GameService's own invalid_service_credentials;
    //   - anything else: a rejection of this call that ends no session. Its status is 400 whatever
    //     the intermediary sent, because a caller reads 401, 404, and 409 as GameService's own
    //     answers about a session, and a proxy 404 page says nothing about one.
    private static GameServiceResult<T> WithoutProblemCode<T>(int status)
    {
        var detail = $"GameService answered HTTP {status.ToString(CultureInfo.InvariantCulture)} without an error code.";
        if (status >= (int)HttpStatusCode.InternalServerError)
        {
            return GameServiceResult<T>.Failure(status, "auth_service_unavailable", detail) with
            {
                FailureReason = GameServiceCallMetrics.NoProblemReason
            };
        }

        if (status is (int)HttpStatusCode.Unauthorized or (int)HttpStatusCode.ProxyAuthenticationRequired)
        {
            return AuthenticationFailed<T>(detail);
        }

        return GameServiceResult<T>.Failure(
            (int)HttpStatusCode.BadRequest,
            "auth_service_rejected",
            detail) with
        {
            FailureReason = GameServiceCallMetrics.NoProblemReason
        };
    }

    private static GameServiceResult<T> AuthenticationFailed<T>(string message)
    {
        return GameServiceResult<T>.Failure(
            (int)HttpStatusCode.BadGateway,
            "auth_service_authentication_failed",
            message) with
        {
            FailureReason = GameServiceCallMetrics.AuthenticationReason
        };
    }

    private static async Task<GameServiceProblemDetails?> TryReadProblemAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            return await ReadJsonAsync<GameServiceProblemDetails>(response, cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static bool IsValidConsumedTicket(
        ConsumedSimulationJoinTicketResponse response,
        string workerId,
        string runtimeId,
        string shardId)
    {
        return response.AccountId != Guid.Empty
            && response.CharacterId != Guid.Empty
            && response.SimulationSessionId != Guid.Empty
            && !string.IsNullOrWhiteSpace(response.CharacterName)
            && string.Equals(response.ShardId, shardId, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(response.WorldId)
            && string.Equals(response.WorkerId, workerId, StringComparison.Ordinal)
            && string.Equals(response.WorkerRuntimeId, runtimeId, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(response.SimulationSessionToken)
            && response.TransportKey is { Length: RealtimeTransportKeys.TransportKeySize }
            && response.SessionExpiresAt != default
            // Only a development bot lives outside the runtime's session lease.
            && (response.IsSyntheticBot ? response.SessionLeaseEpoch is null : response.SessionLeaseEpoch > 0)
            && IsValidCarryState(
                response.ItemStateRevision,
                response.CarriedWeight,
                response.CarryCapacity)
            && IsValidEquipment(response.Equipment)
            // A person's character always has a look; a development bot is dressed by the worker.
            && (response.IsSyntheticBot ? response.Appearance is null : IsValidAppearance(response.Appearance))
            // Nor a stored ability bar.
            && (response.AbilityBar is null
                || (!response.IsSyntheticBot && HasSlotCount(response.AbilityBar.Slots, CharacterAbilityBarStore.SlotCount)))
            // Nor a stored action bar.
            && (response.ActionBar is null
                || (!response.IsSyntheticBot && HasSlotCount(response.ActionBar.Slots, CharacterActionBarStore.SlotCount)))
            && (response.SyntheticSpawn is not { } spawn
                || (response.IsSyntheticBot && !string.IsNullOrWhiteSpace(spawn.CollisionRevision)
                    && IsFiniteCoordinate(spawn.X) && IsFiniteCoordinate(spawn.Z)))
            // A development bot has no stored place or vitals.
            && (response.SavedState is null || (!response.IsSyntheticBot && IsValidSavedState(response.SavedState)))
            // Nor a level.
            && (response.Progression is null
                || (!response.IsSyntheticBot
                    && IsValidProgression(
                        response.Progression.Level,
                        response.Progression.Experience,
                        response.Progression.ExperienceToNextLevel)));
    }

    // A whole bar of definition ids and empty slots, as GameService returns it after a change of
    // the bar that the worker sent.
    private static bool IsValidAbilityBar(SimulationAbilityBar? bar)
    {
        return IsValidSlotBar(bar?.Slots, CharacterAbilityBarStore.SlotCount);
    }

    private static bool IsValidActionBar(SimulationActionBar? bar)
    {
        return IsValidSlotBar(bar?.Slots, CharacterActionBarStore.SlotCount);
    }

    private static bool IsValidSlotBar(IReadOnlyList<string?>? slots, int slotCount)
    {
        return HasSlotCount(slots, slotCount)
            && slots!.All(slot => slot is null || ContentLayout.IsValidDefinitionId(slot));
    }

    // The stored bar of a join ticket needs only its slot count: the join empties a slot that holds
    // no definition id, so one unreadable slot never keeps the character out of every Shard.
    private static bool HasSlotCount(IReadOnlyList<string?>? slots, int slotCount)
    {
        return slots is not null && slots.Count == slotCount;
    }

    // A level and experience that the realtime protocol carries to the owner.
    private static bool IsValidProgression(int level, long experience, long experienceToNextLevel)
    {
        return level is >= 1 and <= ushort.MaxValue
            && experience >= 0
            && experienceToNextLevel >= 0;
    }

    private static bool IsValidProgressionChange(SimulationProgressionChange? change, Guid characterId)
    {
        return change is null
            || (change.CharacterId == characterId
                && IsValidProgression(change.Level, change.Experience, change.ExperienceToNextLevel)
                && change.ExperienceGained >= 0);
    }

    // Within the combat content bounds, which GameService stores it within; a living character
    // has health.
    private static bool IsValidSavedState(SimulationSavedCharacterState state)
    {
        return Identifiers.IsServiceIdentifier(state.WorldId)
            && !string.IsNullOrWhiteSpace(state.CollisionRevision)
            && state.CollisionRevision.Length <= Identifiers.MaximumLength
            && !state.CollisionRevision.Any(char.IsWhiteSpace)
            && IsFiniteCoordinate(state.PositionX)
            && IsFiniteCoordinate(state.PositionY)
            && IsFiniteCoordinate(state.PositionZ)
            && float.IsFinite(state.YawDegrees)
            && Math.Abs(state.YawDegrees) <= 360f
            && state.Health is >= 1 and <= CombatContentRules.MaximumHealth
            && state.Mana is >= 0 and <= CombatContentRules.MaximumMana;
    }

    private static bool IsFiniteCoordinate(float value)
    {
        return float.IsFinite(value) && Math.Abs(value) <= 1_000_000f;
    }

    public static bool IsValidAppearance(SimulationAppearance? appearance)
    {
        return appearance is not null
            && !string.IsNullOrWhiteSpace(appearance.BodyModel)
            && appearance.Choices is not null
            && appearance.Choices.All(choice => choice is not null
                && !string.IsNullOrWhiteSpace(choice.Kind)
                && choice.Slot is not null
                && !string.IsNullOrWhiteSpace(choice.Option));
    }

    // At most one difference per listed session, each either a refusal with a code or facts or an
    // item state that differ.
    private static bool IsValidSessionComparison(
        SimulationSessionComparisonResponse response,
        SimulationSessionComparisonRequest request)
    {
        if (response.Differences is null || response.Differences.Count > request.Sessions.Count)
        {
            return false;
        }

        var unnamed = request.Sessions.Select(session => session.SimulationSessionId).ToHashSet();
        return response.Differences.All(difference => difference is not null
            && unnamed.Remove(difference.SimulationSessionId)
            && (difference.Error is null) == (difference.Facts is not null || difference.ItemState is not null)
            && (difference.Error is null || !string.IsNullOrWhiteSpace(difference.Error.Code))
            && (difference.Facts is null || AreValidSessionFacts(difference.Facts))
            && (difference.ItemState is not { } itemState
                || (IsValidCarryState(itemState.ItemStateRevision, itemState.CarriedWeight, itemState.CarryCapacity)
                    && IsValidEquipment(itemState.Equipment))));
    }

    private static bool IsValidSessionChange(SimulationSessionChange change)
    {
        return change is { Facts: not null, Revision: > 0, SessionGeneration: > 0 }
            && change.SimulationSessionId != Guid.Empty
            && AreValidSessionFacts(change.Facts);
    }

    private static bool AreValidSessionFacts(SimulationSessionFacts facts)
    {
        return facts.BlockRevision >= 0
            && (facts.AccountSessionEnded is null || GameServiceOutcome.EndsAccountSession(facts.AccountSessionEnded));
    }

    private static bool IsValidSimulationSessionLease(
        SimulationSessionLeaseResponse response)
    {
        return response.SimulationSessionId != Guid.Empty
            && response.CharacterId != Guid.Empty
            && !string.IsNullOrWhiteSpace(response.ShardId)
            && !string.IsNullOrWhiteSpace(response.WorkerId)
            && !string.IsNullOrWhiteSpace(response.WorkerRuntimeId)
            && response.ExpiresAt != default
            && IsValidCarryState(
                response.ItemStateRevision,
                response.CarriedWeight,
                response.CarryCapacity)
            && IsValidEquipment(response.Equipment);
    }

    private static bool IsValidSimulationItemTransaction(
        SimulationItemTransactionResponse response,
        SimulationItemOperationRequest request)
    {
        if (response.OperationId != request.OperationId
            || !string.Equals(
                response.OperationKind,
                request.OperationKind,
                StringComparison.Ordinal)
            || !response.Succeeded
            || response.Error is not null
            || response.CharacterRevisions is null
            || response.ContainerRevisions is null
            || response.ItemRevisions is null
            || response.RecoveryDeliveryIds is null
            || response.CharacterRevisions.Count > 1
            || response.ContainerRevisions.Count > MaximumOperationContainerRevisions
            || response.ItemRevisions.Count > MaximumOperationItemRevisions
            || response.RecoveryDeliveryIds.Count > MaximumOperationRecoveryDeliveries)
        {
            return false;
        }

        return response.CharacterRevisions.Count == 1
            && response.CharacterRevisions[0].CharacterId == request.CharacterId
            && response.CharacterRevisions[0].Revision >= request.ExpectedCharacterRevision
            && IsValidCarryState(
                response.CharacterRevisions[0].Revision,
                response.CharacterRevisions[0].CarriedWeight,
                response.CharacterRevisions[0].CarryCapacity)
            && HasValidRevisions(response)
            && IsValidCharacterState(
                response.CharacterState,
                request.CharacterId,
                response.CharacterRevisions[0].Revision)
            && IsValidQuestLogChange(response.QuestLog, request.CharacterId);
    }

    // A quest action that moves no item, such as talking to an NPC, leaves the character's item
    // state as it was and names no character revision.
    // A committed quest action or operator order, which can change the items, the quest log, and the
    // progression of its one character.
    private static bool IsValidCharacterTransaction(
        SimulationItemTransactionResponse response,
        Guid operationId,
        string operationKind,
        Guid characterId)
    {
        if (response.OperationId != operationId
            || !string.Equals(response.OperationKind, operationKind, StringComparison.Ordinal)
            || !response.Succeeded
            || response.Error is not null
            || response.CharacterRevisions is null
            || response.ContainerRevisions is null
            || response.ItemRevisions is null
            || response.RecoveryDeliveryIds is null
            || response.CharacterRevisions.Count > 1
            || response.ContainerRevisions.Count > MaximumOperationContainerRevisions
            || response.ItemRevisions.Count > MaximumOperationItemRevisions
            || response.RecoveryDeliveryIds.Count > MaximumOperationRecoveryDeliveries)
        {
            return false;
        }

        var committedRevision = response.CharacterRevisions.Count == 0
            ? 0
            : response.CharacterRevisions[0].Revision;
        return (response.CharacterRevisions.Count == 0
                || (response.CharacterRevisions[0].CharacterId == characterId
                    && IsValidCarryState(
                        response.CharacterRevisions[0].Revision,
                        response.CharacterRevisions[0].CarriedWeight,
                        response.CharacterRevisions[0].CarryCapacity)))
            && HasValidRevisions(response)
            && IsValidCharacterState(response.CharacterState, characterId, committedRevision)
            && IsValidQuestLogChange(response.QuestLog, characterId)
            && IsValidProgressionChange(response.Progression, characterId);
    }

    private static bool HasValidRevisions(SimulationItemTransactionResponse response)
    {
        return response.ContainerRevisions.All(
                revision => revision.ContainerId != Guid.Empty && revision.Revision >= 0)
            && response.ItemRevisions.All(
                revision => revision.ItemInstanceId != Guid.Empty && revision.Revision >= 0)
            && response.RecoveryDeliveryIds.All(deliveryId => deliveryId != Guid.Empty);
    }

    // The worker keeps this quest log while the character plays, so it holds no more than the
    // quest catalog allows: each quest once, with the bounded progress of its current step.
    private static bool IsValidQuestLog(SimulationQuestLogResponse response, Guid characterId)
    {
        return response.CharacterId == characterId
            && !string.IsNullOrWhiteSpace(response.QuestCatalogRevision)
            && response.QuestLogRevision >= 0
            && response.ActiveQuests is not null
            && response.CompletedQuests is not null
            && response.ActiveQuests.Count <= QuestContentRules.MaximumActiveQuestLimit
            && response.ActiveQuests.All(quest =>
                quest is not null
                && Identifiers.IsContentIdentifier(quest.QuestId)
                && Identifiers.IsContentIdentifier(quest.StepId)
                && IsValidQuestProgress(quest.Objectives))
            && response.ActiveQuests.Select(quest => quest.QuestId).Distinct(StringComparer.Ordinal).Count()
                == response.ActiveQuests.Count
            && response.CompletedQuests.Count <= QuestContentRules.MaximumQuests
            && response.CompletedQuests.All(quest =>
                quest is not null
                && Identifiers.IsContentIdentifier(quest.QuestId)
                && quest.CompletionCount > 0)
            && response.CompletedQuests.Select(quest => quest.QuestId).Distinct(StringComparer.Ordinal).Count()
                == response.CompletedQuests.Count;
    }

    private static bool IsValidQuestDrops(SimulationQuestDropResponse response, SimulationQuestDropRequest request)
    {
        return response.Drops is not null && IsNeededSubsequence(request.Drops, response.Drops);
    }

    // A durable corpse keeps the quest drops of its request that the owner needs; a response
    // without the list keeps none.
    private static bool IsValidKeptQuestDrops(
        IReadOnlyList<SimulationQuestDrop>? kept,
        IReadOnlyList<MobCorpseLootEntryRequest> loot)
    {
        return kept is null
            || IsNeededSubsequence(
                loot.Where(entry => entry.QuestId is not null)
                    .Select(entry => new SimulationQuestDrop(entry.QuestId!, entry.DefinitionId, entry.Quantity))
                    .ToArray(),
                kept);
    }

    // The needed drops keep the requested order and never grow a drop, so each needed drop is a
    // requested one in turn.
    private static bool IsNeededSubsequence(
        IReadOnlyList<SimulationQuestDrop> requested,
        IReadOnlyList<SimulationQuestDrop> needed)
    {
        if (needed.Count > requested.Count)
        {
            return false;
        }

        var next = 0;
        foreach (var drop in needed)
        {
            while (next < requested.Count && !IsNeededPart(requested[next], drop))
            {
                next++;
            }

            if (next == requested.Count)
            {
                return false;
            }

            next++;
        }

        return true;

        static bool IsNeededPart(SimulationQuestDrop requested, SimulationQuestDrop? needed)
        {
            return needed is not null
                && string.Equals(needed.QuestId, requested.QuestId, StringComparison.Ordinal)
                && string.Equals(needed.DefinitionId, requested.DefinitionId, StringComparison.Ordinal)
                && needed.Quantity >= 1
                && needed.Quantity <= requested.Quantity;
        }
    }

    private static bool IsValidQuestLogChange(SimulationQuestLogChange? change, Guid characterId)
    {
        return change is null
            || (change.CharacterId == characterId
                && change.Revision >= 0
                && change.Quests is not null
                && change.Quests.Count <= QuestContentRules.MaximumQuests
                && change.Quests.All(quest =>
                    quest is not null
                    && Identifiers.IsContentIdentifier(quest.QuestId)
                    && (quest.StepId is null || Identifiers.IsContentIdentifier(quest.StepId))
                    && quest.CompletionCount >= 0
                    && IsValidQuestProgress(quest.Objectives)
                    && (quest.StepId is not null || quest.Objectives.Count == 0))
                && change.Quests.Select(quest => quest.QuestId).Distinct(StringComparer.Ordinal).Count()
                    == change.Quests.Count);
    }

    private static bool IsValidQuestProgress(IReadOnlyList<SimulationQuestObjectiveProgress>? objectives)
    {
        return objectives is not null
            && objectives.Count <= QuestContentRules.MaximumObjectivesPerStep
            && objectives.All(objective =>
                objective is not null
                && Identifiers.IsContentIdentifier(objective.ObjectiveId)
                && objective.Progress >= 0
                && objective.Progress <= QuestContentRules.MaximumObjectiveCount)
            && objectives.Select(objective => objective.ObjectiveId).Distinct(StringComparer.Ordinal).Count()
                == objectives.Count;
    }

    private static bool IsValidAmmunitionConsumption(
        SimulationItemTransactionResponse response,
        SimulationAmmunitionConsumptionRequest request)
    {
        return response.OperationId == request.OperationId
            && string.Equals(
                response.OperationKind,
                "consume_equipped_ammunition",
                StringComparison.Ordinal)
            && response.Succeeded
            && response.Error is null
            && response.CharacterRevisions is not null
            && response.CharacterRevisions.Count == 1
            && response.CharacterRevisions[0].CharacterId == request.CharacterId
            && response.CharacterRevisions[0].Revision > request.ExpectedCharacterRevision
            && IsValidCarryState(
                response.CharacterRevisions[0].Revision,
                response.CharacterRevisions[0].CarriedWeight,
                response.CharacterRevisions[0].CarryCapacity)
            && response.ContainerRevisions is not null
            && response.ContainerRevisions.Count == 0
            && response.ItemRevisions is not null
            && response.ItemRevisions.Count <= 1
            && response.ItemRevisions.All(revision =>
                revision.ItemInstanceId == request.ItemInstanceId
                && revision.Revision > request.ExpectedItemRevision)
            && response.RecoveryDeliveryIds is not null
            && response.RecoveryDeliveryIds.Count == 0
            && IsValidCharacterState(
                response.CharacterState,
                request.CharacterId,
                response.CharacterRevisions[0].Revision);
    }

    private static bool IsValidCorpseMutation(
        CorpseMutationResponse response,
        SimulationCorpseMutationRequest request,
        Guid corpseId)
    {
        var isInternalMove = request.OperationKind is "move_item" or "move_partial_stack";
        var expectedCharacterRevisionCount = isInternalMove ? 0 : 1;
        if (response.Transaction is null
            || response.Transaction.OperationId != request.OperationId
            || !response.Transaction.Succeeded
            || response.Transaction.Error is not null
            || response.Transaction.CharacterRevisions is null
            || response.Transaction.CharacterRevisions.Count != expectedCharacterRevisionCount
            || (!isInternalMove
                && response.Transaction.CharacterRevisions[0].CharacterId != request.CharacterId)
            || response.Transaction.ContainerRevisions is null
            || response.Transaction.ContainerRevisions.Count > MaximumOperationContainerRevisions
            || response.Transaction.ItemRevisions is null
            || response.Transaction.ItemRevisions.Count > (request.OperationKind == "loot_all"
                ? MaximumLootAllItemRevisions
                : MaximumOperationItemRevisions)
            || response.Transaction.RecoveryDeliveryIds is null
            || response.Transaction.RecoveryDeliveryIds.Count != 0)
        {
            return false;
        }

        var expectedOperationKind = request.OperationKind switch
        {
            "loot_all" => "loot_all_corpse_items",
            "loot_item" => "loot_corpse_item",
            "loot_partial_stack" => "loot_corpse_partial_stack",
            "loot_item_to_equipment" => "loot_corpse_item_to_equipment",
            "deposit_item" => "deposit_corpse_item",
            "deposit_partial_stack" => "deposit_corpse_partial_stack",
            "move_item" => "move_corpse_item",
            "move_partial_stack" => "move_corpse_partial_stack",
            "swap_bag" => "swap_corpse_bag",
            _ => string.Empty
        };
        return string.Equals(
                response.Transaction.OperationKind,
                expectedOperationKind,
                StringComparison.Ordinal)
            && (isInternalMove
                || IsValidCarryState(
                    response.Transaction.CharacterRevisions[0].Revision,
                    response.Transaction.CharacterRevisions[0].CarriedWeight,
                    response.Transaction.CharacterRevisions[0].CarryCapacity))
            && response.Transaction.ContainerRevisions.All(
                revision => revision.ContainerId != Guid.Empty && revision.Revision >= 0)
            && response.Transaction.ItemRevisions.All(
                revision => revision.ItemInstanceId != Guid.Empty && revision.Revision >= 0)
            && (response.Corpse is null
                || IsValidCorpseView(response.Corpse, corpseId, request.ShardId))
            && IsValidCharacterState(
                response.CharacterState,
                request.CharacterId,
                isInternalMove ? 0 : response.Transaction.CharacterRevisions[0].Revision);
    }

    private static bool IsValidLiveMobLootGrant(
        SimulationItemTransactionResponse response,
        SimulationMobLootGrantRequest request)
    {
        return response.OperationId == request.GrantId
            && string.Equals(response.OperationKind, "grant_mob_loot", StringComparison.Ordinal)
            && response.Succeeded
            && response.Error is null
            && response.CharacterRevisions is not null
            && response.CharacterRevisions.Count == 1
            && response.CharacterRevisions[0].CharacterId == request.CharacterId
            && IsValidCarryState(
                response.CharacterRevisions[0].Revision,
                response.CharacterRevisions[0].CarriedWeight,
                response.CharacterRevisions[0].CarryCapacity)
            && response.ContainerRevisions is not null
            // A grant into an equipment slot touches no container.
            && (request.EquipmentSlotId is null
                ? response.ContainerRevisions.Count == 1
                    && response.ContainerRevisions[0].ContainerId == request.DestinationContainerId
                    && response.ContainerRevisions[0].Revision
                        > request.ExpectedDestinationContainerRevision
                : response.ContainerRevisions.Count == 0)
            && response.ItemRevisions is not null
            && response.ItemRevisions.Count == 1
            && response.ItemRevisions[0].ItemInstanceId != Guid.Empty
            && response.ItemRevisions[0].Revision >= 0
            && response.RecoveryDeliveryIds is not null
            && response.RecoveryDeliveryIds.Count == 0
            && IsValidCharacterState(
                response.CharacterState,
                request.CharacterId,
                response.CharacterRevisions[0].Revision);
    }

    // Every granted id names an entry of the request, and the transaction belongs to the
    // character. Loot all may touch every slot of the inventory and the Bag.
    private static bool IsValidLiveMobLootAll(
        SimulationMobLootAllResponse response,
        SimulationMobLootAllRequest request)
    {
        var transaction = response?.Transaction;
        var requested = request.Loot.Select(loot => loot.GrantId).ToHashSet();
        return transaction is not null
            && transaction.OperationId == request.OperationId
            && string.Equals(transaction.OperationKind, "grant_mob_loot_all", StringComparison.Ordinal)
            && transaction.Succeeded
            && transaction.Error is null
            && transaction.CharacterRevisions is { Count: 1 }
            && transaction.CharacterRevisions[0].CharacterId == request.CharacterId
            && IsValidCarryState(
                transaction.CharacterRevisions[0].Revision,
                transaction.CharacterRevisions[0].CarriedWeight,
                transaction.CharacterRevisions[0].CarryCapacity)
            && transaction.ContainerRevisions is not null
            && transaction.ContainerRevisions.Count <= MaximumOperationContainerRevisions
            && transaction.ContainerRevisions.All(revision => revision.ContainerId != Guid.Empty && revision.Revision >= 0)
            && transaction.ItemRevisions is not null
            && transaction.ItemRevisions.Count <= MaximumLootAllItemRevisions
            && transaction.ItemRevisions.All(revision => revision.ItemInstanceId != Guid.Empty && revision.Revision >= 0)
            && transaction.RecoveryDeliveryIds is { Count: 0 }
            && response!.GrantedGrantIds is not null
            && response.GrantedGrantIds.Distinct().Count() == response.GrantedGrantIds.Count
            && response.GrantedGrantIds.All(requested.Contains)
            && IsValidCharacterState(
                transaction.CharacterState,
                request.CharacterId,
                transaction.CharacterRevisions[0].Revision);
    }

    private static bool IsValidCorpseView(
        CorpseViewSnapshotResponse response,
        Guid expectedCorpseId,
        string expectedShardId)
    {
        if (response is null
            || response.CorpseId != expectedCorpseId
            || response.SourceCharacterId == Guid.Empty
            || !CorpseSources.IsValid(response.SourceCharacterName, response.SourceActorDefinitionId)
            || !string.Equals(response.ShardId, expectedShardId, StringComparison.Ordinal)
            || !IsFinitePosition(response.PositionX)
            || !IsFinitePosition(response.PositionY)
            || !IsFinitePosition(response.PositionZ)
            || string.IsNullOrWhiteSpace(response.PresentationKey)
            || response.Revision < 0
            || response.CreatedAt == default
            || response.ExpiresAt <= response.CreatedAt
            || response.Sections is null
            || response.Sections.Count != 3
            || response.PresentationSnapshots is null)
        {
            return false;
        }

        var sectionKinds = new HashSet<string>(StringComparer.Ordinal);
        var itemIds = new HashSet<Guid>();
        foreach (var section in response.Sections)
        {
            if (!sectionKinds.Add(section.SectionKind)
                || section.SectionKind is not ("general_inventory" or "equipment" or "bag")
                || section.ContainerId == Guid.Empty
                || string.IsNullOrWhiteSpace(section.ContainerType)
                || section.ContainerRevision < 0
                || section.SlotCapacity < 0
                || section.SlotCapacity > RealtimeProtocolLimits.MaximumCorpseSectionSlotCapacity
                || section.Slots is null
                || section.Slots.Count != section.SlotCapacity)
            {
                return false;
            }

            var slotIndexes = new HashSet<int>();
            var equipmentSlotIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var slot in section.Slots)
            {
                var isEquipmentSlot = section.SectionKind == "equipment";
                if (!slotIndexes.Add(slot.SlotIndex)
                    || slot.SlotIndex < 0
                    || slot.SlotIndex >= section.SlotCapacity
                    || string.IsNullOrWhiteSpace(slot.SlotKind)
                    || slot.AcceptedTags is null
                    || isEquipmentSlot != !string.IsNullOrWhiteSpace(slot.EquipmentSlotId)
                    || (slot.EquipmentSlotId?.Length ?? 0)
                        > RealtimeProtocolLimits.MaximumEquipmentSlotIdLength
                    || (isEquipmentSlot && !equipmentSlotIds.Add(slot.EquipmentSlotId!)))
                {
                    return false;
                }

                if (slot.Item is null)
                {
                    continue;
                }

                if (!itemIds.Add(slot.Item.ItemInstanceId)
                    || slot.Item.ItemInstanceId == Guid.Empty
                    || string.IsNullOrWhiteSpace(slot.Item.DefinitionId)
                    || slot.Item.Quantity <= 0
                    || slot.Item.Revision < 0
                    || (slot.Item.BagContentsContainerId is null)
                        != (slot.Item.BagContentsRevision is null)
                    || slot.Item.BagContentsRevision < 0)
                {
                    return false;
                }
            }
        }

        return sectionKinds.Count == 3;
    }

    private static bool IsValidCorpseRestore(
        CorpseRestoreResponse response,
        string expectedShardId)
    {
        if (response.DatabaseTime == default
            || response.Corpses is null
            || response.Corpses.Count > MaximumRestoredCorpses)
        {
            return false;
        }

        var corpseIds = new HashSet<Guid>();
        foreach (var corpse in response.Corpses)
        {
            if (!corpseIds.Add(corpse.CorpseId)
                || !IsValidDurableCorpse(corpse, expectedShardId, response.DatabaseTime))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidPlayerDeathPartition(
        PlayerDeathPartitionResponse response,
        SimulationPlayerDeathRequest request)
    {
        return response.OperationId == request.OperationId
            && response.DeathEventId == request.DeathEventId
            && response.Corpse.SourceCharacterId == request.CharacterId
            && string.Equals(response.Corpse.PresentationKey, request.PresentationKey, StringComparison.Ordinal)
            && IsValidDurableCorpse(response.Corpse, request.ShardId, null)
            && response.CharacterRevision.CharacterId == request.CharacterId
            && response.CharacterRevision.Revision >= request.ExpectedCharacterRevision
            && IsValidCarryState(
                response.CharacterRevision.Revision,
                response.CharacterRevision.CarriedWeight,
                response.CharacterRevision.CarryCapacity)
            && response.RecoveryDeliveryIds is not null
            && response.RecoveryDeliveryIds.Count <= MaximumDeathRecoveryDeliveries
            && response.RecoveryDeliveryIds.All(deliveryId => deliveryId != Guid.Empty)
            && response.RecoveryDeliveryIds.Distinct().Count()
                == response.RecoveryDeliveryIds.Count
            && IsValidCharacterState(
                response.CharacterState,
                request.CharacterId,
                response.CharacterRevision.Revision);
    }

    private static bool IsValidDurableCorpse(
        DurableCorpseResponse corpse,
        string expectedShardId,
        DateTime? minimumExpiry)
    {
        if (corpse.CorpseId == Guid.Empty
            || corpse.SourceCharacterId == Guid.Empty
            || !CorpseSources.IsValid(corpse.SourceCharacterName, corpse.SourceActorDefinitionId)
            || !string.Equals(corpse.ShardId, expectedShardId, StringComparison.Ordinal)
            || !IsFinitePosition(corpse.PositionX)
            || !IsFinitePosition(corpse.PositionY)
            || !IsFinitePosition(corpse.PositionZ)
            || !IsNormalizedRotation(corpse)
            || string.IsNullOrWhiteSpace(corpse.PresentationKey)
            || corpse.PresentationKey.Length
                > RealtimeProtocolLimits.MaximumCorpsePresentationKeyLength
            || corpse.Revision < 0
            || corpse.CreatedAt == default
            || corpse.ExpiresAt <= corpse.CreatedAt
            || minimumExpiry is not null && corpse.ExpiresAt <= minimumExpiry.Value
            || corpse.Sections is null
            || corpse.Sections.Count != 3)
        {
            return false;
        }

        var sectionKinds = new HashSet<string>(StringComparer.Ordinal);
        var itemCount = 0L;
        foreach (var section in corpse.Sections)
        {
            if (!sectionKinds.Add(section.SectionKind)
                || section.SectionKind is not ("general_inventory" or "equipment" or "bag")
                || section.ContainerId == Guid.Empty
                || section.ContainerRevision < 0
                || section.ItemCount < 0)
            {
                return false;
            }

            itemCount += section.ItemCount;
        }

        return sectionKinds.Count == 3 && corpse.IsEmpty == (itemCount == 0);
    }

    private static bool IsFinitePosition(double value)
    {
        return double.IsFinite(value) && value is >= -1_000_000d and <= 1_000_000d;
    }

    private static bool IsNormalizedRotation(DurableCorpseResponse corpse)
    {
        var lengthSquared = (corpse.RotationX * corpse.RotationX)
            + (corpse.RotationY * corpse.RotationY)
            + (corpse.RotationZ * corpse.RotationZ)
            + (corpse.RotationW * corpse.RotationW);
        return double.IsFinite(lengthSquared)
            && Math.Abs(lengthSquared - 1d) <= 0.0001d
            && Math.Abs(corpse.RotationX) <= 1d
            && Math.Abs(corpse.RotationY) <= 1d
            && Math.Abs(corpse.RotationZ) <= 1d
            && Math.Abs(corpse.RotationW) <= 1d;
    }

    // GameService error text is forwarded into length-limited realtime protocol fields,
    // so only short printable ASCII passes and anything else becomes a stable default.
    internal static string NormalizeForwardedErrorCode(string code)
    {
        var trimmed = code.Trim();
        return trimmed.Length is > 0 and <= MaximumForwardedErrorCodeLength
            && trimmed.All(character => character is (>= 'a' and <= 'z')
                or (>= '0' and <= '9')
                or '_')
            ? trimmed
            : "auth_service_rejected";
    }

    internal static string NormalizeForwardedErrorMessage(string? message)
    {
        var printable = new string((message ?? string.Empty)
            .Select(character => character is >= ' ' and <= '~' ? character : '?')
            .ToArray())
            .Trim();
        if (printable.Length == 0)
        {
            return "GameService rejected the request.";
        }

        return printable.Length <= MaximumForwardedErrorMessageLength
            ? printable
            : printable[..MaximumForwardedErrorMessageLength];
    }

    // Every mutation response carries the acting character's state, read after the commit.
    // A later operation may have committed in between, so the state is never older than
    // the committed revision but can be newer.
    private static bool IsValidCharacterState(
        SimulationCharacterState? state,
        Guid characterId,
        long committedRevision)
    {
        return state is not null
            && state.CharacterId == characterId
            && state.ItemStateRevision >= committedRevision
            && IsValidCarryState(state.ItemStateRevision, state.CarriedWeight, state.CarryCapacity)
            && IsValidEquipment(state.Equipment);
    }

    private static bool IsValidEquipment(IReadOnlyList<SimulationEquippedItem>? equipment)
    {
        return equipment is not null
            && equipment.Count <= MaximumEquippedItems
            && equipment.All(item =>
                item is not null
                && Identifiers.IsContentIdentifier(item.EquipmentSlotId)
                && item.ItemInstanceId != Guid.Empty
                && Identifiers.IsContentIdentifier(item.DefinitionId)
                && item.Quantity > 0
                && item.Revision >= 0)
            && equipment.Select(item => item.EquipmentSlotId).Distinct(StringComparer.Ordinal).Count()
                == equipment.Count
            && equipment.Select(item => item.ItemInstanceId).Distinct().Count() == equipment.Count;
    }

    // Weight above the hard cap is valid: death can leave an involuntary overflow.
    private static bool IsValidCarryState(
        long itemStateRevision,
        long carriedWeight,
        long carryCapacity)
    {
        return itemStateRevision >= 0
            && carriedWeight >= 0
            && carryCapacity > 0;
    }
}
