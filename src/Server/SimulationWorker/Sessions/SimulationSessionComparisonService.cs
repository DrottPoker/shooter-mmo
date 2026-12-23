using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Registry;
using Mmorpg.SimulationWorker.Telemetry;

namespace Mmorpg.SimulationWorker.Sessions;

// Compares the complete list of the worker's sessions with GameService once per interval, and
// releases every session when the worker stops. The registry heartbeat renews the lease of all
// sessions and brings what changed for them; the comparison finds what a lost message left behind,
// on either side. While GameService does not answer, no list goes.
public sealed class SimulationSessionComparisonService(
    GameServiceClient gameServiceClient,
    SimulationSessionReleaseService releaseService,
    ActiveSimulationSessionStore sessionStore,
    CharacterItemStateStore itemStateStore,
    SimulationWorkerIdentity identity,
    SimulationWorkerConfig config,
    ILogger<SimulationSessionComparisonService> logger,
    GameServiceAvailability? availability = null,
    TimeProvider? timeProvider = null,
    PresenceMetrics? metrics = null) : BackgroundService
{
    private readonly CommittedCarryApplier carryApplier = new(itemStateStore, sessionStore);
    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Workers that start together spread their lists over the interval.
        var delay = config.SessionComparisonInterval * (0.5 + (Random.Shared.NextDouble() / 2));
        while (true)
        {
            await Task.Delay(delay, time, stoppingToken);
            if (availability is { IsAvailable: false } && !await availability.WaitUntilAvailableAsync(stoppingToken))
            {
                return;
            }

            delay = await CompareAsync(stoppingToken)
                ? config.SessionComparisonInterval
                : config.RegistryHeartbeatInterval;
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        // A release that cannot reach GameService would only spend its timeout; the session lease
        // expires on its own, and a runtime that replaces this one releases the sessions at once.
        if (availability is { IsAvailable: false })
        {
            logger.LogWarning(
                "GameService does not answer, so the {Count} simulation sessions are not released at shutdown; their lease expires.",
                sessionStore.ListActiveSessions().Count);
            await base.StopAsync(cancellationToken);
            return;
        }

        await BoundedAsync.ForEachAsync(
            sessionStore.ListActiveSessions(),
            config.SessionReleaseMaxConcurrency,
            async (session, token) =>
            {
                try
                {
                    var result = await releaseService.ReleaseAsync(session, token);

                    if (result.Succeeded)
                    {
                        return;
                    }

                    logger.LogWarning(
                        "Could not release simulation session {SimulationSessionId} during shutdown: {Code}.",
                        session.SimulationSessionId,
                        result.Code);
                }
                catch (Exception exception) when (IsExpectedTransportException(exception))
                {
                    logger.LogWarning(
                        exception,
                        "Could not release simulation session {SimulationSessionId} during shutdown.",
                        session.SimulationSessionId);
                }
            },
            cancellationToken);

        await base.StopAsync(cancellationToken);
    }

    // Sends the list and repairs what differs. False when the request failed for a reason that the
    // same request may get past, so it goes again sooner. An empty list goes too: GameService may
    // still hold a session whose release never reached it.
    internal async Task<bool> CompareAsync(CancellationToken cancellationToken)
    {
        var sessions = sessionStore.ListForComparison();
        var held = sessions.ToDictionary(entry => entry.Key.SimulationSessionId, entry => entry.Key);
        // A session that a reconnect took over goes by its new token only.
        var releasing = releaseService.PendingReleases
            .Where(session => !held.ContainsKey(session.SimulationSessionId))
            .DistinctBy(session => session.SimulationSessionId)
            .Select(session => new SimulationSessionComparisonEntry(session.SimulationSessionId, session.SimulationSessionToken));
        using var activity = SimulationWorkerTelemetry.StartOperation("simulation.session.comparison");
        activity?.SetTag("mmorpg.simulation_session.count", sessions.Count);
        var request = new SimulationSessionComparisonRequest(
            identity.RuntimeId,
            sessions
                .Select(entry => new SimulationSessionComparisonEntry(
                    entry.Key.SimulationSessionId,
                    entry.Key.SimulationSessionToken)
                {
                    ItemStateRevision = entry.Key.CarryState.ItemStateRevision,
                    BlockRevision = entry.Key.BlockRevision,
                    ChatMutedUntil = entry.Key.ChatMutedUntil,
                    AccountSessionEnded = entry.Value
                })
                .Concat(releasing)
                .ToArray());
        GameServiceResult<SimulationSessionComparisonResponse> result;
        try
        {
            result = await gameServiceClient.CompareSimulationSessionsAsync(
                config.SimulationWorkerId,
                request,
                cancellationToken);
        }
        catch (Exception exception) when (IsExpectedTransportException(exception)
            && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Could not compare {Count} simulation sessions.", sessions.Count);
            metrics?.RecordSessionComparison(PresenceMetrics.ComparisonFailed);
            return exception is not (HttpRequestException or TaskCanceledException);
        }

        if (!result.Succeeded)
        {
            logger.LogWarning(
                "Could not compare {Count} simulation sessions: {Code}.",
                sessions.Count,
                result.Error!.Code);
            metrics?.RecordSessionComparison(PresenceMetrics.ComparisonFailed);
            return !GameServiceOutcome.IsTransient(result.Error.Code, result.StatusCode);
        }

        // Nothing here plays a session that is being released, so it needs no repair.
        var differences = result.Value!.Differences
            .Where(difference => held.ContainsKey(difference.SimulationSessionId))
            .ToArray();
        metrics?.RecordSessionComparison(
            differences.Length == 0 ? PresenceMetrics.ComparisonAgreed : PresenceMetrics.ComparisonRepaired);
        foreach (var difference in differences)
        {
            Repair(held[difference.SimulationSessionId], difference);
        }

        return true;
    }

    private void Repair(ActiveSimulationSession session, SimulationSessionDifference difference)
    {
        if (difference.Error is { } error)
        {
            End(session, error);
            return;
        }

        // The account session ended, but the session goes on: the realtime loop ends the
        // connection that still plays it, and the character's body stays its full time.
        if (difference.Facts is { } facts
            && sessionStore.ApplyComparedFacts(session, facts) is { } accountSessionEnd)
        {
            logger.LogInformation(
                "The account session of simulation session {SimulationSessionId} ended with {Code}; its connection ends and its body stays.",
                session.SimulationSessionId,
                accountSessionEnd);
        }

        if (difference.ItemState is { } itemState && sessionStore.IsCurrentGeneration(session))
        {
            Apply(session, itemState);
        }
    }

    // GameService holds no such session, so the generation ended whatever the code says, unless a
    // reconnect's join rotated its token at GameService and registers the session again: such a
    // refusal waits for the joins in flight.
    private void End(ActiveSimulationSession session, SimulationWorkerErrorResponse error)
    {
        var refusal = GameServiceClient.NormalizeForwardedErrorCode(error.Code);
        var (code, message) = GameServiceOutcome.AccountSessionEndDisconnect(refusal);
        var outcome = sessionStore.RefuseCredentials(
            session.CharacterId,
            session.SimulationSessionId,
            session.SimulationSessionToken,
            code,
            message,
            () =>
            {
                itemStateStore.Remove(session.CharacterId, session.SimulationSessionId);
                logger.LogWarning(
                    "Invalidated simulation session {SimulationSessionId} with code {Code} after a comparison refused it: {Refusal}.",
                    session.SimulationSessionId,
                    code,
                    refusal);
            });
        if (outcome == SessionCredentialsRefusal.WaitsForJoins)
        {
            logger.LogInformation(
                "The comparison refused simulation session {SimulationSessionId} with {Refusal} while a join is in flight; the session ends once the joins in flight ended unless a reconnect registered it again.",
                session.SimulationSessionId,
                refusal);
        }
        else if (outcome == SessionCredentialsRefusal.EarlierGeneration)
        {
            logger.LogDebug(
                "The comparison refused simulation session {SimulationSessionId} with {Refusal} for a token that a reconnect replaced.",
                session.SimulationSessionId,
                refusal);
        }
    }

    private void Apply(ActiveSimulationSession session, SimulationSessionItemState state)
    {
        var itemState = CharacterItemState.Create(
            new PlayerCarryState(state.ItemStateRevision, state.CarriedWeight, state.CarryCapacity),
            state.Equipment);
        if (carryApplier.Apply(session, itemState, out _) != ItemStateApplyResult.Conflict)
        {
            return;
        }

        var invalidated = sessionStore.Invalidate(
            session.CharacterId,
            session.SimulationSessionId,
            session.SimulationSessionToken,
            "carry_state_conflict",
            "GameService returned conflicting carry state for one item-state revision.");
        if (invalidated)
        {
            itemStateStore.Remove(session.CharacterId, session.SimulationSessionId);
        }

        logger.LogError(
            "Invalidated simulation session {SimulationSessionId} because GameService returned conflicting carry state revision {ItemStateRevision}.",
            session.SimulationSessionId,
            itemState.ItemStateRevision);
    }

    private static bool IsExpectedTransportException(Exception exception)
    {
        return exception is HttpRequestException
            or TaskCanceledException
            or JsonException
            or NotSupportedException;
    }
}
