using System.Globalization;
using System.Text;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.SimulationWorker.Sessions;
using Channel = Mmorpg.GameProtocol.RealtimeChatChannel;
using Outcome = Mmorpg.GameProtocol.RealtimeChatOutcome;

namespace Mmorpg.SimulationWorker.Realtime;

internal sealed class ChatFeature
{
    private const int MaxQueuedMessages = 16;
    private const int DeliveriesPerTick = 256;

    private sealed class Broadcast(ChatEvidence.Entry entry, byte[] packet)
    {
        public ChatEvidence.Entry Entry { get; } = entry;
        public byte[] Packet { get; } = packet;
        public Queue<RealtimePeerContext> Recipients { get; } = new();
    }

    private readonly RealtimeCoreServices core;
    private readonly PartyRoster parties;
    private readonly PartyFeature invitations;
    private readonly TimeProvider time;
    private readonly ChatLimits limits;
    private readonly ChatEvidence evidence;
    private readonly Queue<Broadcast> pending = [];

    public ChatFeature(RealtimeCoreServices core, PartyRoster parties, PartyFeature invitations, TimeProvider? clock = null)
    {
        this.core = core;
        this.parties = parties;
        this.invitations = invitations;
        time = clock ?? TimeProvider.System;
        limits = new ChatLimits(time);
        evidence = new ChatEvidence(time);
        var registry = core.Registries;
        AddRoutes(registry.Routes, Send, Silence);
        registry.ShutdownSteps.Add(RealtimeShutdownOrder.Chat, "chat", Clear);
        var lane = registry.TickCadence.AddLane("chat policy", core.Config.MovementSimulation.TickRateHz);
        registry.TickPhases.Add(SimulationTickOrder.Chat, "chat", (in SimulationTick tick) =>
        {
            if (lane.IsDue(tick.ServerTick))
            {
                Refresh();
            }

            Drain();
        });
    }

    public static void AddRoutes(RealtimeMessageRoutes routes, RealtimeMessageHandler send, RealtimeMessageHandler silence)
    {
        var rejection = new RealtimeRejection("invalid_chat_delivery", "Chat requires the reliable ordered social channel.");
        routes.AddAuthenticated(RealtimeMessageType.ChatSend, rejection, send);
        routes.AddAuthenticated(RealtimeMessageType.ChatSilence, rejection, silence);
    }

    private void Send(in RealtimeInboundMessage message)
    {
        if (!RealtimeProtocol.TryDecodeChatSend(message.Packet, out var request, out var error))
        {
            core.Sender.RejectProtocol(message.Peer, message.Context, "invalid_chat_send", error);
            return;
        }

        var context = message.Context;
        if (context.Session is not { } session || !core.Peers.TryGetBoundPlayer(context, out var actor)
            || !core.SessionStore.TryGet(session.CharacterId, out var current) || current is null
            || current.SimulationSessionToken != session.SimulationSessionToken)
        {
            return;
        }

        var until = MuteDeadline(current);
        var outcome = until > 0 ? Outcome.Muted : Publish(actor, current, request);
        context.ChatMuteDeadline = until;
        Reply(message.Peer, request.OperationId, outcome, until);
    }

    private Outcome Publish(PlayerSimulationEntity actor, ActiveSimulationSession sender, RealtimeChatSend request)
    {
        var text = Normalize(request.Text);
        if (text is null)
        {
            return Outcome.InvalidText;
        }

        var channel = request.Channel;
        var party = parties.Find(sender.CharacterId);
        if (channel == Channel.Party && party is null)
        {
            return Outcome.NoParty;
        }

        if (channel == Channel.Shard && pending.Count >= MaxQueuedMessages)
        {
            return Outcome.ShardBusy;
        }

        var outcome = limits.Admit(sender, channel);
        if (outcome != Outcome.Sent)
        {
            return outcome;
        }

        var message = new RealtimeChatMessage(Guid.NewGuid(), channel, actor.NetworkEntityId, sender.CharacterName, text);
        var packet = RealtimeProtocol.EncodeChatMessage(message);
        var entry = evidence.Begin(message, sender.AccountId);
        if (channel == Channel.Party)
        {
            foreach (var seat in party!.Seats)
            {
                if (seat.Connected && core.ConnectionBindings.TryGetConnectionId(seat.EntityId, out var id)
                    && core.Peers.TryGetContext(id, out var context))
                {
                    Deliver(context, entry, packet);
                }
            }

            return Outcome.Sent;
        }

        var broadcast = channel == Channel.Shard ? new Broadcast(entry, packet) : null;
        foreach (var recipient in core.Peers.Contexts)
        {
            if (recipient.Session is not { } session || recipient.PendingDisconnect is not null
                || !core.Peers.TryGetBoundPlayer(recipient, out var player))
            {
                continue;
            }

            if (broadcast is not null)
            {
                if (!invitations.Silences.Contains(session, sender.AccountId))
                {
                    broadcast.Recipients.Enqueue(recipient);
                }
            }
            else if (InRange(actor, player))
            {
                Deliver(recipient, entry, packet);
            }
        }

        if (broadcast is not null)
        {
            pending.Enqueue(broadcast);
        }

        return Outcome.Sent;
    }

    private bool InRange(PlayerSimulationEntity actor, PlayerSimulationEntity other)
    {
        var a = actor.Movement.State.Position;
        var b = other.Movement.State.Position;
        var x = a.X - b.X;
        var y = a.Y - b.Y;
        var z = a.Z - b.Z;
        return x * x + y * y + z * z <= 30 * 30 && core.Config.Places.AreInSamePlace(a.X, a.Z, b.X, b.Z);
    }

    private void Drain()
    {
        var remaining = DeliveriesPerTick;
        while (remaining > 0 && pending.TryPeek(out var broadcast))
        {
            if (broadcast.Recipients.TryDequeue(out var recipient))
            {
                remaining--;
                Deliver(recipient, broadcast.Entry, broadcast.Packet);
            }

            if (broadcast.Recipients.Count == 0)
            {
                pending.Dequeue();
            }
        }
    }

    private void Deliver(RealtimePeerContext recipient, ChatEvidence.Entry entry, byte[] packet)
    {
        // Check the original connection again. A new owner of the same peer id gets no history.
        if (recipient.Session is { } session && recipient.PendingDisconnect is null
            && core.Peers.TryGetCurrentPeer(recipient, out var peer)
            && core.Peers.TryGetBoundPlayer(recipient, out _)
            && !invitations.Silences.Contains(session, entry.Sender)
            && core.Sender.TrySendControl(peer, packet))
        {
            evidence.Delivered(entry, session.AccountId);
        }
    }

    private void Silence(in RealtimeInboundMessage message)
    {
        if (!RealtimeProtocol.TryDecodeChatSilence(message.Packet, out var request, out var error))
        {
            core.Sender.RejectProtocol(message.Peer, message.Context, "invalid_chat_silence", error);
            return;
        }

        if (message.Context.Session is not { } session || !core.Peers.TryGetBoundPlayer(message.Context, out _))
        {
            return;
        }

        if (!limits.CanChangeFilter(session.AccountId))
        {
            Reply(message.Peer, 0, Outcome.SlowDown);
            return;
        }

        if (request.PendingName.Length > 0)
        {
            // Only affect this recipient. Never confirm whether a name is on this Shard.
            var target = evidence.SenderOf(request.MessageId, session.AccountId);
            if (target is null)
            {
                foreach (var context in core.Peers.Contexts)
                {
                    if (context.Session is { } candidate &&
                        string.Equals(candidate.CharacterName, request.PendingName, StringComparison.OrdinalIgnoreCase))
                    {
                        target = candidate.AccountId;
                        break;
                    }
                }
            }

            if (target is { } other && other != session.AccountId && invitations.Silences.Add(session, other, pending: true))
            {
                invitations.WithdrawSilenced(session);
            }

            return;
        }

        if (request.MessageId == Guid.Empty)
        {
            invitations.Silences.Clear(session.SimulationSessionId);
            Reply(message.Peer, 0, Outcome.Cleared);
        }
        else if (evidence.SenderOf(request.MessageId, session.AccountId) is { } account
            && account != session.AccountId && invitations.Silences.Add(session, account))
        {
            invitations.WithdrawSilenced(session);
            Reply(message.Peer, 0, Outcome.Silenced);
        }
        else
        {
            Reply(message.Peer, 0, Outcome.Unavailable);
        }
    }

    private long MuteDeadline(ActiveSimulationSession session)
    {
        return session.ChatMutedUntil is { } end && end > time.GetUtcNow().UtcDateTime
            ? new DateTimeOffset(end, TimeSpan.Zero).ToUnixTimeSeconds()
            : 0;
    }

    private void Refresh()
    {
        limits.Prune();
        evidence.Prune();
        invitations.Silences.Prune();
        foreach (var context in core.Peers.Contexts)
        {
            if (context.Session is not { } session || !core.SessionStore.TryGet(session.CharacterId, out var current)
                || current?.SimulationSessionId != session.SimulationSessionId)
            {
                continue;
            }

            invitations.WithdrawSilenced(current);
            var until = MuteDeadline(current);
            if (until != context.ChatMuteDeadline && core.Peers.TryGetCurrentPeer(context, out var peer))
            {
                context.ChatMuteDeadline = until;
                Reply(peer, 0, until > 0 ? Outcome.Muted : Outcome.Unmuted, until);
            }
        }
    }

    private void Reply(IRealtimePeerConnection peer, ulong operationId, Outcome outcome, long until = 0)
    {
        core.Sender.SendControl(peer, RealtimeProtocol.EncodeChatResult(new RealtimeChatResult(operationId, outcome, until)));
    }

    private void Clear()
    {
        pending.Clear();
        evidence.Clear();
    }

    internal static string? Normalize(string input)
    {
        foreach (var rune in input.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator || rune.Value is 0x061C or 0x200E or 0x200F
                or (>= 0x202A and <= 0x202E) or (>= 0x2066 and <= 0x2069))
            {
                return null;
            }
        }

        var text = input.Trim().Normalize(NormalizationForm.FormC);
        return text.Length > 0 && text.EnumerateRunes().Count() <= 200 ? text : null;
    }
}
