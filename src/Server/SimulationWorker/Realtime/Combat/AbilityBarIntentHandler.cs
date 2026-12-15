using Microsoft.Extensions.Logging;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Realtime;

// Stores a player's whole ability bar through SlotBarIntentHandler: every ability on it must exist
// in the worker's ability catalog.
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
    GameServiceAvailability? availability = null,
    TimeProvider? timeProvider = null) : SlotBarIntentHandler(
        peers,
        sender,
        abilityBars,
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
    private const string InvalidIntentCode = "invalid_ability_bar_intent";

    private static readonly SlotBarTexts Texts = new(
        "ability bar",
        DurableIntentKinds.AbilityBar,
        RealtimeAbilityBarErrorCodes.Invalid,
        RealtimeAbilityBarErrorCodes.Unavailable,
        RealtimeAbilityBarErrorCodes.Busy,
        RealtimeAbilityBarErrorCodes.RateLimited,
        "ability_bar_change_failed",
        InvalidIntentCode,
        "An ability on the bar does not exist.");

    private static readonly RealtimeRejection DeliveryRejection = new(
        "invalid_ability_bar_delivery",
        "Ability bar intents require the reliable ordered control channel.");

    public static void AddRoute(RealtimeMessageRoutes routes, RealtimeMessageHandler handler)
    {
        routes.AddAuthenticated(RealtimeMessageType.AbilityBarIntent, DeliveryRejection, handler);
    }

    // The owner learns its bar after every JoinAccepted.
    public void OnPlayerJoined(RealtimePeerContext context, PlayerSimulationEntity entity)
    {
        SendBarOnJoin(context, entity);
    }

    protected override bool TryDecode(byte[] packet, out Guid operationId, out IReadOnlyList<string> slots, out string error)
    {
        var decoded = RealtimeProtocol.TryDecodeAbilityBarIntent(packet, out var intent, out error);
        operationId = decoded ? intent.OperationId : Guid.Empty;
        slots = decoded ? intent.Slots : [];
        return decoded;
    }

    protected override TokenBucket QuotaOf(RealtimePeerContext context)
    {
        return context.AbilityBarIntentQuota;
    }

    protected override async Task<GameServiceResult<IReadOnlyList<string?>>> ChangeAsync(
        GameServiceClient client,
        ActiveSimulationSession session,
        IReadOnlyList<string?> slots)
    {
        var result = await client.ChangeAbilityBarAsync(
            session.SimulationSessionId,
            new SimulationAbilityBarChangeRequest(session.WorkerRuntimeId, session.SimulationSessionToken, slots),
            CancellationToken.None);
        return SlotsOf(result, bar => bar.Slots);
    }

    protected override byte[]? EncodeBar(string[] slots)
    {
        var message = new RealtimeOwnerAbilityBar(slots);
        return RealtimeProtocol.CanEncodeOwnerAbilityBar(message) ? RealtimeProtocol.EncodeOwnerAbilityBar(message) : null;
    }

    protected override byte[] EncodeResult(Guid operationId, RealtimeError? error)
    {
        return RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(operationId, error is null, error));
    }
}
