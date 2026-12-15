using Microsoft.Extensions.Logging;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Realtime;

// Stores a player's whole action bar through SlotBarIntentHandler: every item on it must be a
// consumable of the worker's ability catalog. The use of a consumable never reads the bar.
internal sealed class ActionBarIntentHandler(
    RealtimePeerRegistry peers,
    RealtimePeerSender sender,
    CharacterActionBarStore actionBars,
    RealtimeOperationTracker operationTracker,
    RealtimeCompletionQueue completions,
    RealtimeSessionTeardown teardown,
    OperationCompletionTargets targets,
    GameServiceClient? gameServiceClient,
    ILogger logger,
    GameServiceAvailability? availability = null,
    TimeProvider? timeProvider = null) : SlotBarIntentHandler(
        peers,
        sender,
        actionBars,
        operationTracker,
        completions,
        teardown,
        targets,
        gameServiceClient,
        logger,
        Texts,
        availability,
        timeProvider)
{
    private const string InvalidIntentCode = "invalid_action_bar_intent";

    private static readonly SlotBarTexts Texts = new(
        "action bar",
        DurableIntentKinds.ActionBar,
        RealtimeActionBarErrorCodes.Invalid,
        RealtimeActionBarErrorCodes.Unavailable,
        RealtimeActionBarErrorCodes.Busy,
        RealtimeActionBarErrorCodes.RateLimited,
        "action_bar_change_failed",
        InvalidIntentCode,
        "An item on the bar is not a consumable.");

    private static readonly RealtimeRejection DeliveryRejection = new(
        "invalid_action_bar_delivery",
        "Action bar intents require the reliable ordered control channel.");

    public static void AddRoute(RealtimeMessageRoutes routes, RealtimeMessageHandler handler)
    {
        routes.AddAuthenticated(RealtimeMessageType.ActionBarIntent, DeliveryRejection, handler);
    }

    // The owner learns its bar after every JoinAccepted.
    public void OnPlayerJoined(RealtimePeerContext context, PlayerSimulationEntity entity)
    {
        SendBarOnJoin(context, entity);
    }

    protected override bool TryDecode(byte[] packet, out Guid operationId, out IReadOnlyList<string> slots, out string error)
    {
        var decoded = RealtimeProtocol.TryDecodeActionBarIntent(packet, out var intent, out error);
        operationId = decoded ? intent.OperationId : Guid.Empty;
        slots = decoded ? intent.Slots : [];
        return decoded;
    }

    protected override TokenBucket QuotaOf(RealtimePeerContext context)
    {
        return context.ActionBarIntentQuota;
    }

    protected override async Task<GameServiceResult<IReadOnlyList<string?>>> ChangeAsync(
        GameServiceClient client,
        ActiveSimulationSession session,
        IReadOnlyList<string?> slots)
    {
        var result = await client.ChangeActionBarAsync(
            session.SimulationSessionId,
            new SimulationActionBarChangeRequest(session.WorkerRuntimeId, session.SimulationSessionToken, slots),
            CancellationToken.None);
        return SlotsOf(result, bar => bar.Slots);
    }

    protected override byte[]? EncodeBar(string[] slots)
    {
        var message = new RealtimeOwnerActionBar(slots);
        return RealtimeProtocol.CanEncodeOwnerActionBar(message) ? RealtimeProtocol.EncodeOwnerActionBar(message) : null;
    }

    protected override byte[] EncodeResult(Guid operationId, RealtimeError? error)
    {
        return RealtimeProtocol.EncodeActionBarIntentResult(new RealtimeActionBarIntentResult(operationId, error is null, error));
    }
}
