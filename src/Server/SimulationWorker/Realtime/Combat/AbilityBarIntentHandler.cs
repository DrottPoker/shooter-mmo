using Microsoft.Extensions.Logging;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Realtime;

internal sealed record AbilityBarChangeCompleted(
    RealtimePeerContext PeerContext,
    ActiveSimulationSession Session,
    RealtimeAbilityBarIntent Intent,
    GameServiceResult<SimulationAbilityBar>? Result)
    : RealtimeOperationResult(PeerContext);

// Stores a player's whole ability bar: every ability on it must exist in the worker's ability
// catalog, GameService stores the bar, the store takes it, and the owner receives the new bar
// before the result. One change per peer runs at a time, under a budget of its own. A change
// touches no cooldown and waits for no combat state, so it runs in combat and while dead too.
// Every join sends the bar after its JoinAccepted. Loop-confined; the GameService call runs off
// the loop.
internal sealed class AbilityBarIntentHandler(
    RealtimePeerRegistry peers,
    RealtimePeerSender sender,
    CharacterAbilityBarStore abilityBars,
    RealtimeOperationTracker operationTracker,
    RealtimeCompletionQueue completions,
    RealtimeSessionTeardown teardown,
    OperationCompletionTargets targets,
    GameServiceClient? gameServiceClient,
    ILogger logger,
    GameServiceAvailability? availability = null) : IRealtimeCompletionHandler
{
    private static readonly RealtimeRejection DeliveryRejection = new(
        "invalid_ability_bar_delivery",
        "Ability bar intents require the reliable ordered control channel.");

    private readonly HashSet<int> inFlight = [];

    public static void AddRoute(RealtimeMessageRoutes routes, RealtimeMessageHandler handler)
    {
        routes.AddAuthenticated(RealtimeMessageType.AbilityBarIntent, DeliveryRejection, handler);
    }

    // The owner learns its bar after every JoinAccepted, also after a reconnect, whose join
    // registered the bar GameService stores then.
    public void OnPlayerJoined(RealtimePeerContext context, PlayerSimulationEntity entity)
    {
        if (peers.TryGetCurrentPeer(context, out var peer))
        {
            SendBar(peer, entity.Session);
        }
    }

    public void HandleIntent(in RealtimeInboundMessage message)
    {
        var peer = message.Peer;
        var context = message.Context;
        if (!peers.TryGetBoundPlayer(context, out var entity))
        {
            sender.RejectProtocol(peer, context, RealtimeAbilityBarErrorCodes.Unavailable, "Ability bar changes are not active for this peer.");
            return;
        }

        if (!RealtimeProtocol.TryDecodeAbilityBarIntent(message.Packet, out var intent, out var error))
        {
            sender.RejectProtocol(peer, context, "invalid_ability_bar_intent", error);
            return;
        }

        if (!context.AbilityBarIntentQuota.TryConsume(1d))
        {
            SendResult(peer, intent, RealtimeAbilityBarErrorCodes.RateLimited, "Ability bar intents exceeded the per-peer rate limit.");
            return;
        }

        var session = entity.Session;
        if (gameServiceClient is null || session.IsSyntheticBot)
        {
            SendResult(peer, intent, RealtimeAbilityBarErrorCodes.Unavailable, "This worker cannot change ability bars.");
            return;
        }

        // The worker holds the ability catalog, so it refuses an ability that does not exist
        // without asking GameService, which checks only the shape of the bar.
        var slots = ToSlots(intent.Slots);
        if (slots.Any(abilityId => abilityId is not null && !abilityBars.IsInCatalog(abilityId)))
        {
            SendResult(peer, intent, RealtimeAbilityBarErrorCodes.Invalid, "An ability on the bar does not exist.");
            return;
        }

        if (availability is { IsAvailable: false })
        {
            availability.RecordRefusedIntent(DurableIntentKinds.AbilityBar);
            SendResult(peer, intent, GameServiceAvailability.UnavailableCode, GameServiceAvailability.UnavailableMessage);
            return;
        }

        if (!inFlight.Add(context.PeerId))
        {
            SendResult(peer, intent, RealtimeAbilityBarErrorCodes.Busy, "Another change of the ability bar is waiting for GameService.");
            return;
        }

        operationTracker.Track(RunAsync(
            context,
            session,
            intent,
            new SimulationAbilityBarChangeRequest(session.WorkerRuntimeId, session.SimulationSessionToken, slots)));
    }

    public void Complete(RealtimeOperationResult completion)
    {
        var completed = (AbilityBarChangeCompleted)completion;
        inFlight.Remove(completed.Context.PeerId);
        var session = completed.Session;
        var stored = completed.Result is { Succeeded: true, Value: { } bar }
            && abilityBars.TryApply(session.CharacterId, session.SimulationSessionId, session.SimulationSessionToken, bar.Slots);
        var failure = stored ? null : completed.Result?.Error;
        if (completed.Context.Session?.SimulationSessionId == session.SimulationSessionId
            && peers.TryGetCurrentPeer(completed.Context, out var peer))
        {
            if (stored)
            {
                SendBar(peer, session);
                sender.SendControl(peer, RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(
                    completed.Intent.OperationId,
                    true,
                    null)));
            }
            else
            {
                SendResult(
                    peer,
                    completed.Intent,
                    failure?.Code ?? "ability_bar_change_failed",
                    failure?.Message ?? "SimulationWorker could not change the ability bar.");
            }
        }

        // The account session ended: the connection ends and the character's body stays.
        if (failure is not null
            && GameServiceOutcome.EndsAccountSession(failure.Code)
            && targets.TryResolve(completed.Context, session, out var target))
        {
            teardown.EndForAuthorityFailure(target, failure.Code, failure.Message);
        }
    }

    public void OnCompletionFailed(RealtimeOperationResult completion)
    {
        inFlight.Remove(completion.Context.PeerId);
    }

    // An empty string on the wire is an empty slot.
    private static string?[] ToSlots(IReadOnlyList<string> slots)
    {
        return slots.Select(slot => string.IsNullOrWhiteSpace(slot) ? null : slot).ToArray();
    }

    private async Task RunAsync(
        RealtimePeerContext context,
        ActiveSimulationSession session,
        RealtimeAbilityBarIntent intent,
        SimulationAbilityBarChangeRequest request)
    {
        try
        {
            var result = await gameServiceClient!.ChangeAbilityBarAsync(
                session.SimulationSessionId,
                request,
                CancellationToken.None);
            completions.Post(this, new AbilityBarChangeCompleted(context, session, intent, result));
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "[SIMULATION] Unhandled error while changing the ability bar of simulation session {SimulationSessionId}.",
                session.SimulationSessionId);
            completions.Post(this, new AbilityBarChangeCompleted(context, session, intent, null));
        }
    }

    // The session's bar as the store holds it, with an empty string for an empty slot. A session
    // that the store does not hold has no bar to send.
    private void SendBar(IRealtimePeerConnection peer, ActiveSimulationSession session)
    {
        if (!abilityBars.TryGet(session.CharacterId, session.SimulationSessionId, out var bar))
        {
            return;
        }

        var message = new RealtimeOwnerAbilityBar(bar.Select(slot => slot ?? string.Empty).ToArray());
        if (!RealtimeProtocol.CanEncodeOwnerAbilityBar(message))
        {
            logger.LogError(
                "[SIMULATION] The ability bar of simulation session {SimulationSessionId} does not fit one packet.",
                session.SimulationSessionId);
            return;
        }

        sender.SendControl(peer, RealtimeProtocol.EncodeOwnerAbilityBar(message));
    }

    private void SendResult(IRealtimePeerConnection peer, RealtimeAbilityBarIntent intent, string code, string message)
    {
        sender.SendControl(peer, RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(
            intent.OperationId,
            false,
            new RealtimeError(code, message))));
    }
}
