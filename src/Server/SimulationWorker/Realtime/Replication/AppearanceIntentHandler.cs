using Microsoft.Extensions.Logging;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Appearance;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Realtime;

internal sealed record AppearanceChangeCompleted(
    RealtimePeerContext PeerContext,
    ActiveSimulationSession Session,
    RealtimeAppearanceIntent Intent,
    GameServiceResult<SimulationAppearance>? Result)
    : RealtimeOperationResult(PeerContext);

// Lowers or raises a player's headwear, or in Development gives it another body model and look:
// GameService stores the change, the result answers the intent, and the appearance replicator
// sends the new look to everyone who sees the player. One change per simulation session runs at a
// time. Loop-confined; the GameService call runs off the loop.
internal sealed class AppearanceIntentHandler(
    RealtimePeerRegistry peers,
    RealtimePeerSender sender,
    CharacterLookStore looks,
    RealtimeOperationTracker operationTracker,
    RealtimeCompletionQueue completions,
    RealtimeSessionTeardown teardown,
    OperationCompletionTargets targets,
    GameServiceClient? gameServiceClient,
    ILogger logger,
    GameServiceAvailability? availability = null) : IRealtimeCompletionHandler
{
    public const string HeadwearChange = "headwear";
    public const string DevelopmentLookChange = "development_look";

    private static readonly RealtimeRejection DeliveryRejection = new(
        "invalid_appearance_delivery",
        "Appearance intents require the reliable ordered control channel.");

    // The simulation sessions with a change in flight. The transport reuses peer ids, so a new
    // connection never inherits the change of one that left.
    private readonly HashSet<Guid> inFlight = [];

    public static void AddRoute(RealtimeMessageRoutes routes, RealtimeMessageHandler handler)
    {
        routes.AddAuthenticated(RealtimeMessageType.AppearanceIntent, DeliveryRejection, handler);
    }

    public void HandleIntent(in RealtimeInboundMessage message)
    {
        var peer = message.Peer;
        var context = message.Context;
        if (!peers.TryGetBoundPlayer(context, out var entity))
        {
            sender.RejectProtocol(peer, context, "appearance_unavailable", "Appearance changes are not active for this peer.");
            return;
        }

        if (!RealtimeProtocol.TryDecodeAppearanceIntent(message.Packet, out var intent, out var error))
        {
            sender.RejectProtocol(peer, context, "invalid_appearance_intent", error);
            return;
        }

        var session = entity.Session;
        if (gameServiceClient is null || session.IsSyntheticBot)
        {
            SendResult(peer, intent, "appearance_unavailable", "This worker cannot change looks.");
            return;
        }

        if (availability is { IsAvailable: false })
        {
            availability.RecordRefusedIntent(DurableIntentKinds.Appearance);
            SendResult(peer, intent, GameServiceAvailability.UnavailableCode, GameServiceAvailability.UnavailableMessage);
            return;
        }

        if (!inFlight.Add(session.SimulationSessionId))
        {
            SendResult(peer, intent, "appearance_change_in_flight", "Another change of the look is waiting for GameService.");
            return;
        }

        operationTracker.Track(RunAsync(context, session, intent, ToRequest(session, intent)));
    }

    public void Complete(RealtimeOperationResult completion)
    {
        var completed = (AppearanceChangeCompleted)completion;
        inFlight.Remove(completed.Session.SimulationSessionId);
        var session = completed.Session;
        var stored = completed.Result is { Succeeded: true, Value: { } appearance }
            && looks.TryApply(session.CharacterId, session.SimulationSessionId, session.SimulationSessionToken, appearance);
        var failure = stored ? null : completed.Result?.Error;
        if (completed.Context.Session?.SimulationSessionId == session.SimulationSessionId
            && peers.TryGetCurrentPeer(completed.Context, out var peer))
        {
            if (stored)
            {
                sender.SendControl(peer, RealtimeProtocol.EncodeAppearanceIntentResult(new RealtimeAppearanceIntentResult(
                    completed.Intent.OperationId,
                    completed.Intent.Kind,
                    true,
                    null)));
            }
            else
            {
                SendResult(
                    peer,
                    completed.Intent,
                    failure?.Code ?? "appearance_change_failed",
                    failure?.Message ?? "SimulationWorker could not change the look.");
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
        inFlight.Remove(((AppearanceChangeCompleted)completion).Session.SimulationSessionId);
    }

    private async Task RunAsync(
        RealtimePeerContext context,
        ActiveSimulationSession session,
        RealtimeAppearanceIntent intent,
        SimulationAppearanceChangeRequest request)
    {
        try
        {
            var result = await gameServiceClient!.ChangeAppearanceAsync(
                session.SimulationSessionId,
                request,
                CancellationToken.None);
            completions.Post(this, new AppearanceChangeCompleted(context, session, intent, result));
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "[SIMULATION] Unhandled error while changing the look of simulation session {SimulationSessionId}.",
                session.SimulationSessionId);
            completions.Post(this, new AppearanceChangeCompleted(context, session, intent, null));
        }
    }

    private static SimulationAppearanceChangeRequest ToRequest(ActiveSimulationSession session, RealtimeAppearanceIntent intent)
    {
        return intent.Kind == RealtimeAppearanceIntentKind.SetDevelopmentLook
            ? new SimulationAppearanceChangeRequest(
                session.WorkerRuntimeId,
                session.SimulationSessionToken,
                DevelopmentLookChange,
                null,
                intent.BodyModel,
                intent.Choices.Select(choice => new SimulationAppearanceChoice(choice.Kind, choice.Slot, choice.Option)).ToArray())
            : new SimulationAppearanceChangeRequest(
                session.WorkerRuntimeId,
                session.SimulationSessionToken,
                HeadwearChange,
                intent.Kind == RealtimeAppearanceIntentKind.LowerHeadwear,
                null,
                null);
    }

    private void SendResult(IRealtimePeerConnection peer, RealtimeAppearanceIntent intent, string code, string message)
    {
        sender.SendControl(peer, RealtimeProtocol.EncodeAppearanceIntentResult(new RealtimeAppearanceIntentResult(
            intent.OperationId,
            intent.Kind,
            false,
            new RealtimeError(code, message))));
    }
}
