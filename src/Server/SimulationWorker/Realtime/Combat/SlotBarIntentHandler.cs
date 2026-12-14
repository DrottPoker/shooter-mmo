using Microsoft.Extensions.Logging;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Sessions;

namespace Mmorpg.SimulationWorker.Realtime;

internal sealed record SlotBarChangeCompleted(
    RealtimePeerContext PeerContext,
    ActiveSimulationSession Session,
    Guid OperationId,
    GameServiceResult<IReadOnlyList<string?>>? Result)
    : RealtimeOperationResult(PeerContext);

// The words and codes of one bar for SlotBarIntentHandler: Name in the messages, such as "ability
// bar"; the error codes of its protocol family; the code of a change that failed without one of
// GameService; and the message of a slot that the bar's catalog does not hold.
internal sealed record SlotBarTexts(
    string Name,
    string DurableIntentKind,
    string InvalidCode,
    string UnavailableCode,
    string BusyCode,
    string RateLimitedCode,
    string ChangeFailedCode,
    string InvalidIntentCode,
    string NotInCatalogMessage);

// Stores a player's whole bar of slots: every id on it must be in the bar's catalog, GameService
// stores the bar, the store takes it, and the owner receives the new bar before the result. One
// change per simulation session runs at a time, under a budget of the bar's own. A change touches
// no cooldown and waits for no combat state, so it runs in combat and while dead too. Every join
// sends the bar after its JoinAccepted. The ability bar and the action bar each derive their
// messages and their GameService route. Loop-confined; the GameService call runs off the loop.
internal abstract class SlotBarIntentHandler(
    RealtimePeerRegistry peers,
    RealtimePeerSender sender,
    CharacterSlotBarStore bars,
    RealtimeOperationTracker operationTracker,
    RealtimeCompletionQueue completions,
    RealtimeSessionTeardown teardown,
    OperationCompletionTargets targets,
    GameServiceClient? gameServiceClient,
    ILogger logger,
    SlotBarTexts texts,
    GameServiceAvailability? availability = null,
    TimeProvider? timeProvider = null) : IRealtimeCompletionHandler
{
    // Storing a whole bar is idempotent, so an answer that may hide a commit, a timeout, a lost
    // connection, or a server error, sends the same bar once more, half a second later.
    public const int MaximumChangeAttempts = 2;
    public static readonly TimeSpan ChangeRetryDelay = TimeSpan.FromMilliseconds(500);

    private readonly TimeProvider time = timeProvider ?? TimeProvider.System;

    // The simulation sessions with a change in flight. The transport reuses peer ids, so a new
    // connection never inherits the change of one that left.
    private readonly HashSet<Guid> inFlight = [];

    public void HandleIntent(in RealtimeInboundMessage message)
    {
        var peer = message.Peer;
        var context = message.Context;
        if (!peers.TryGetBoundPlayer(context, out var entity))
        {
            sender.RejectProtocol(peer, context, texts.UnavailableCode, $"{Capitalized(texts.Name)} changes are not active for this peer.");
            return;
        }

        if (!TryDecode(message.Packet, out var operationId, out var wireSlots, out var error))
        {
            sender.RejectProtocol(peer, context, texts.InvalidIntentCode, error);
            return;
        }

        if (!QuotaOf(context).TryConsume(1d))
        {
            SendResult(peer, operationId, texts.RateLimitedCode, $"{Capitalized(texts.Name)} intents exceeded the per-peer rate limit.");
            return;
        }

        var session = entity.Session;
        if (gameServiceClient is null || session.IsSyntheticBot)
        {
            SendResult(peer, operationId, texts.UnavailableCode, $"This worker cannot change {texts.Name}s.");
            return;
        }

        // The worker holds the catalog, so it refuses an id that the bar cannot hold without
        // asking GameService, which checks only the shape of the bar.
        var slots = ToSlots(wireSlots);
        if (slots.Any(id => id is not null && !bars.IsInCatalog(id)))
        {
            SendResult(peer, operationId, texts.InvalidCode, texts.NotInCatalogMessage);
            return;
        }

        if (availability is { IsAvailable: false })
        {
            availability.RecordRefusedIntent(texts.DurableIntentKind);
            SendResult(peer, operationId, GameServiceAvailability.UnavailableCode, GameServiceAvailability.UnavailableMessage);
            return;
        }

        if (!inFlight.Add(session.SimulationSessionId))
        {
            SendResult(peer, operationId, texts.BusyCode, $"Another change of the {texts.Name} is waiting for GameService.");
            return;
        }

        // An id that this worker's catalog lacks stays stored in a slot the change leaves empty.
        var stored = bars.ToStore(session.CharacterId, session.SimulationSessionId, slots);
        operationTracker.Track(RunAsync(context, session, operationId, gameServiceClient, stored));
    }

    public void Complete(RealtimeOperationResult completion)
    {
        var completed = (SlotBarChangeCompleted)completion;
        inFlight.Remove(completed.Session.SimulationSessionId);
        var session = completed.Session;
        var stored = completed.Result is { Succeeded: true, Value: { } bar }
            && bars.TryApply(session.CharacterId, session.SimulationSessionId, session.SimulationSessionToken, bar);
        var failure = stored ? null : completed.Result?.Error;
        if (completed.Context.Session?.SimulationSessionId == session.SimulationSessionId
            && peers.TryGetCurrentPeer(completed.Context, out var peer))
        {
            if (stored)
            {
                SendBar(peer, session);
                sender.SendControl(peer, EncodeResult(completed.OperationId, null));
            }
            else
            {
                SendResult(
                    peer,
                    completed.OperationId,
                    failure?.Code ?? texts.ChangeFailedCode,
                    failure?.Message ?? $"SimulationWorker could not change the {texts.Name}.");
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
        inFlight.Remove(((SlotBarChangeCompleted)completion).Session.SimulationSessionId);
    }

    // The owner learns its bar after every JoinAccepted, also after a reconnect, whose join
    // registered the bar GameService stores then.
    protected void SendBarOnJoin(RealtimePeerContext context, PlayerSimulationEntity entity)
    {
        if (peers.TryGetCurrentPeer(context, out var peer))
        {
            SendBar(peer, entity.Session);
        }
    }

    // Decodes the bar's intent into its operation id and its slots as they travel.
    protected abstract bool TryDecode(byte[] packet, out Guid operationId, out IReadOnlyList<string> slots, out string error);

    // The peer's budget for changes of this bar.
    protected abstract TokenBucket QuotaOf(RealtimePeerContext context);

    // Asks GameService to store the whole bar, and returns the stored slots.
    protected abstract Task<GameServiceResult<IReadOnlyList<string?>>> ChangeAsync(
        GameServiceClient client,
        ActiveSimulationSession session,
        IReadOnlyList<string?> slots);

    // The owner's bar message with every slot as it travels, or null when it does not fit one
    // packet.
    protected abstract byte[]? EncodeBar(string[] slots);

    // The result of an intent: a success when error is null.
    protected abstract byte[] EncodeResult(Guid operationId, RealtimeError? error);

    // An empty string on the wire is an empty slot.
    private static string?[] ToSlots(IReadOnlyList<string> slots)
    {
        return slots.Select(slot => string.IsNullOrWhiteSpace(slot) ? null : slot).ToArray();
    }

    private static string Capitalized(string name)
    {
        return string.Concat(char.ToUpperInvariant(name[0]).ToString(), name[1..]);
    }

    private async Task RunAsync(
        RealtimePeerContext context,
        ActiveSimulationSession session,
        Guid operationId,
        GameServiceClient client,
        IReadOnlyList<string?> slots)
    {
        try
        {
            var result = await ChangeAsync(client, session, slots);
            for (var attempt = 1;
                 attempt < MaximumChangeAttempts
                 && result.Error is { } error
                 && GameServiceOutcome.IsTransient(error.Code, result.StatusCode);
                 attempt++)
            {
                await Task.Delay(ChangeRetryDelay, time, CancellationToken.None);
                result = await ChangeAsync(client, session, slots);
            }

            completions.Post(this, new SlotBarChangeCompleted(context, session, operationId, result));
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "[SIMULATION] Unhandled error while changing the {Bar} of simulation session {SimulationSessionId}.",
                texts.Name,
                session.SimulationSessionId);
            completions.Post(this, new SlotBarChangeCompleted(context, session, operationId, null));
        }
    }

    // The session's bar as the store holds it, with an empty string for an empty slot. A session
    // that the store does not hold has no bar to send.
    private void SendBar(IRealtimePeerConnection peer, ActiveSimulationSession session)
    {
        if (!bars.TryGet(session.CharacterId, session.SimulationSessionId, out var bar))
        {
            return;
        }

        var packet = EncodeBar(bar.Select(slot => slot ?? string.Empty).ToArray());
        if (packet is null)
        {
            logger.LogError(
                "[SIMULATION] The {Bar} of simulation session {SimulationSessionId} does not fit one packet.",
                texts.Name,
                session.SimulationSessionId);
            return;
        }

        sender.SendControl(peer, packet);
    }

    private void SendResult(IRealtimePeerConnection peer, Guid operationId, string code, string message)
    {
        sender.SendControl(peer, EncodeResult(operationId, new RealtimeError(code, message)));
    }

    // A stored bar's slots as GameService returned them, in a result of the shared shape.
    protected static GameServiceResult<IReadOnlyList<string?>> SlotsOf<TBar>(
        GameServiceResult<TBar> result,
        Func<TBar, IReadOnlyList<string?>> slots)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(slots);
        return new GameServiceResult<IReadOnlyList<string?>>(
            result.Value is { } value ? slots(value) : null,
            result.Error,
            result.StatusCode)
        {
            FailureReason = result.FailureReason
        };
    }
}
