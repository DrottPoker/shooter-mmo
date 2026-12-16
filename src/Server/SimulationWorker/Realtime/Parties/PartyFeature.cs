using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.SimulationWorker.Sessions;
using ActionKind = Mmorpg.GameProtocol.RealtimePartyIntentKind;
using Notice = Mmorpg.GameProtocol.RealtimePartyNoticeKind;

namespace Mmorpg.SimulationWorker.Realtime;

// One incoming offer per character. Accepting uses the current leader and
// capacity on the same thread that changes membership and resolves combat.
internal sealed class PartyFeature
{
    private sealed record Invitation(ulong Id, Guid From, ulong FromEntity, Guid To, ulong ToEntity, uint Deadline);

    private readonly RealtimeCoreServices core;
    private readonly PartyRoster roster;
    private readonly CombatSystem combat;
    private readonly ProgressionReplicator progression;
    private readonly Dictionary<Guid, Invitation> offers = [];
    // Retain even answered invitations for one minute. This also indexes
    // pending offers by sender without scanning other characters on a leave.
    private readonly Dictionary<Guid, Queue<Invitation>> sentOffers = [];
    private readonly List<Party> expired = [];
    private readonly uint minute;
    private ulong nextOffer;
    private ulong revision;

    public PartyFeature(RealtimeCoreServices core, PartyRoster roster, CombatSystem combat, ProgressionReplicator progression)
    {
        this.core = core;
        Silences = new SessionSilences(core.SessionStore);
        this.roster = roster;
        this.combat = combat;
        combat.PartyRolls.Send = SendRoll;
        this.progression = progression;
        var rate = core.Config.MovementSimulation.TickRateHz;
        minute = (uint)rate * 60;
        var registry = core.Registries;
        AddRoute(registry.Routes, Handle);
        registry.Hooks.AddPlayerJoined(Joined);
        registry.Hooks.AddConnectionEnded(Disconnected);
        registry.Hooks.AddPlayerRemoved(Removed);
        registry.ShutdownSteps.Add(RealtimeShutdownOrder.Parties, "parties", Clear);
        const string phase = "parties";
        var lane = registry.TickCadence.AddLane(phase, (rate + 1) / 2);
        registry.TickPhases.AddPeriodic(SimulationTickOrder.Parties, phase, (in SimulationTick tick) =>
        {
            if (!lane.IsDue(tick.ServerTick))
            {
                return false;
            }

            Refresh();
            return true;
        });
    }

    public SessionSilences Silences { get; }

    public void WithdrawSilenced(ActiveSimulationSession recipient)
    {
        if (offers.TryGetValue(recipient.CharacterId, out var offer)
            && TryOnline(offer.FromEntity, out var sender) && Silences.Contains(recipient, sender.AccountId))
        {
            Withdraw(recipient.CharacterId, offer);
        }
    }

    private uint Now => core.Clock.ServerTick;

    public static void AddRoute(RealtimeMessageRoutes routes, RealtimeMessageHandler handler)
    {
        routes.AddAuthenticated(
            RealtimeMessageType.PartyIntent,
            new RealtimeRejection("invalid_party_delivery", "Party intents require the reliable ordered social channel."),
            handler);
    }

    private void Handle(in RealtimeInboundMessage message)
    {
        var context = message.Context;
        if (!RealtimeProtocol.TryDecodePartyIntent(message.Packet, out var intent, out var error))
        {
            core.Sender.RejectProtocol(message.Peer, context, "invalid_party_intent", error);
            return;
        }

        if (!core.Peers.TryGetBoundPlayer(context, out var actor))
        {
            return;
        }

        Notice? result = !context.PartyIntentQuota.TryConsume(1) ? Notice.Throttled : intent.Kind switch
        {
            ActionKind.Roll or ActionKind.Pass => Answer(actor.Session.CharacterId, intent),
            ActionKind.Invite => Invite(actor, context.PeerId, intent.TargetId),
            ActionKind.Accept or ActionKind.Decline => Respond(actor, intent),
            _ => Manage(actor, intent)
        };
        if (result.HasValue)
        {
            Notify(actor.NetworkEntityId, result.Value);
        }
    }

    private Notice? Answer(Guid characterId, RealtimePartyIntent intent)
    {
        combat.PartyRolls.Answer(characterId, intent.TargetId, intent.Kind == ActionKind.Roll);
        return null;
    }

    private void SendRoll(Guid characterId, RealtimePartyLootRoll roll)
    {
        if (core.EntityRegistry.TryGetPlayerByCharacterId(characterId, out var player) && player is not null)
        {
            Send(player.NetworkEntityId, RealtimeProtocol.EncodePartyLootRoll(roll));
        }
    }

    private Notice Invite(PlayerSimulationEntity actor, int peerId, ulong target)
    {
        var from = actor.Session.CharacterId;
        if (actor.Session.IsSyntheticBot || target == actor.NetworkEntityId || !core.Presence.IsVisibleTo(peerId, target)
            || !TryOnline(target, out var recipient) || recipient.IsSyntheticBot)
        {
            return Notice.Unavailable;
        }

        if (roster.Find(from) is { } party)
        {
            if (party.Leader?.CharacterId != from)
            {
                return Notice.LeaderOnly;
            }

            if (party.Seats.Count >= RealtimeProtocolLimits.MaximumPartyMembers)
            {
                return Notice.Full;
            }
        }

        var to = recipient.CharacterId;
        if (roster.Find(to) is not null)
        {
            return Notice.AlreadyGrouped;
        }

        if (offers.ContainsKey(to))
        {
            return Notice.Busy;
        }

        if (!sentOffers.TryGetValue(from, out var recent))
        {
            recent = new Queue<Invitation>();
            sentOffers.Add(from, recent);
        }

        Prune(recent);
        if (recent.Count >= 5)
        {
            return Notice.Throttled;
        }

        var offer = new Invitation(++nextOffer, from, actor.NetworkEntityId, to, target, unchecked(Now + minute));
        recent.Enqueue(offer);
        if (Silences.Contains(recipient, actor.Session.AccountId))
        {
            return Notice.Invited;
        }

        offers.Add(to, offer);
        Send(target, RealtimeProtocol.EncodePartyInvitation(new RealtimePartyInvitation(offer.Id, actor.Session.CharacterName)));
        return Notice.Invited;
    }

    private Notice? Respond(PlayerSimulationEntity actor, RealtimePartyIntent intent)
    {
        var id = actor.Session.CharacterId;
        if (!offers.TryGetValue(id, out var offer) || offer.Id != intent.TargetId)
        {
            return Notice.Expired;
        }

        Withdraw(id, offer);
        if (CombatTicks.IsReached(Now, offer.Deadline)
            || !TryOnline(offer.FromEntity, out var inviter) || inviter.CharacterId != offer.From
            || Silences.Contains(actor.Session, inviter.AccountId))
        {
            return Notice.Expired;
        }

        if (intent.Kind == ActionKind.Decline)
        {
            Notify(offer.FromEntity, Notice.Declined);
            return null;
        }

        if (roster.Find(id) is not null)
        {
            return Notice.AlreadyGrouped;
        }

        var party = roster.Find(offer.From);
        if (party is null)
        {
            party = new Party();
            roster.Add(party, inviter, offer.FromEntity);
            CancelIncoming(offer.From);
        }
        else if (party.Leader?.CharacterId != offer.From)
        {
            return Notice.Expired;
        }
        else if (party.Seats.Count >= RealtimeProtocolLimits.MaximumPartyMembers)
        {
            return Notice.Full;
        }

        CancelOutgoing(id);
        roster.Add(party, actor.Session, actor.NetworkEntityId);
        Publish(party);
        return null;
    }

    private Notice? Manage(PlayerSimulationEntity actor, RealtimePartyIntent intent)
    {
        var id = actor.Session.CharacterId;
        var party = roster.Find(id);
        var target = party?.Seats.Find(seat => seat.Id == intent.TargetId);
        if (party is null || target is null)
        {
            return Notice.Unavailable;
        }

        if (intent.Kind == ActionKind.Leave)
        {
            if (target.CharacterId != id)
            {
                return Notice.Unavailable;
            }

            Depart(party, target, null);
            return null;
        }

        if (party.Leader?.CharacterId != id || target.CharacterId == id)
        {
            return Notice.LeaderOnly;
        }

        if (intent.Kind == ActionKind.Remove)
        {
            Depart(party, target, Notice.Removed);
        }
        else if (target.Connected)
        {
            CancelOutgoing(id);
            party.Leader = target;
            Publish(party);
        }
        else
        {
            return Notice.Unavailable;
        }

        return null;
    }

    private void Depart(Party party, PartySeat seat, Notice? notice)
    {
        Detach(party, seat, notice);
        if (party.Seats.Count == 1)
        {
            Detach(party, party.Seats[0], Notice.Disbanded);
        }
        else
        {
            Publish(party);
        }
    }

    private void Detach(Party party, PartySeat seat, Notice? notice)
    {
        CancelOutgoing(seat.CharacterId);
        roster.Remove(party, seat);
        if (seat.Connected)
        {
            Send(seat.EntityId, RealtimeProtocol.EncodePartyState(new RealtimePartyState(++revision, 0, [])));
            if (notice.HasValue)
            {
                Notify(seat.EntityId, notice.Value);
            }
        }
    }

    private void Joined(RealtimePeerContext context, PlayerSimulationEntity entity)
    {
        var id = entity.Session.CharacterId;
        combat.PartyRolls.Joined(id);
        CancelIncoming(id);
        CancelOutgoing(id);
        if (roster.Find(id) is { } party)
        {
            var seat = party.Member(id);
            if (IsExpired(seat))
            {
                Depart(party, seat, null);
                return;
            }

            seat.EntityId = entity.NetworkEntityId;
            seat.Connected = true;
            party.ElectLeader();
            Publish(party);
        }
    }

    private void Disconnected(RealtimePeerContext context, ActiveSimulationSession session, PlayerSimulationEntity entity)
    {
        EndConnection(session.CharacterId, entity.NetworkEntityId, removed: false);
    }

    private void Removed(RealtimePeerContext context, ActiveSimulationSession session, ulong entityId)
    {
        EndConnection(session.CharacterId, entityId, removed: true);
    }

    private void EndConnection(Guid id, ulong entityId, bool removed)
    {
        CancelIncoming(id);
        CancelOutgoing(id);
        if (roster.Find(id) is not { } party)
        {
            return;
        }

        var seat = party.Member(id);
        if (seat.EntityId != entityId)
        {
            return;
        }

        seat.Connected = false;
        if (removed)
        {
            UpdateVitals(seat);
            seat.EntityId = 0;
            seat.ExpiresAt = unchecked(Now + 5 * minute);
        }

        party.ElectLeader();
        Publish(party);
    }

    private bool IsExpired(PartySeat seat) => seat.EntityId == 0 && CombatTicks.IsReached(Now, seat.ExpiresAt);

    private void Refresh()
    {
        foreach (var (id, recent) in sentOffers)
        {
            Prune(recent);
            if (recent.Count == 0)
            {
                sentOffers.Remove(id);
            }
        }

        foreach (var (id, offer) in offers)
        {
            if (CombatTicks.IsReached(Now, offer.Deadline))
            {
                Withdraw(id, offer);
                Notify(offer.ToEntity, Notice.Expired);
            }
        }

        foreach (var party in roster)
        {
            var changed = false;
            foreach (var seat in party.Seats)
            {
                if (IsExpired(seat))
                {
                    expired.Add(party);
                    changed = false;
                    break;
                }

                changed |= UpdateVitals(seat);
            }

            if (changed)
            {
                Publish(party);
            }
        }

        foreach (var party in expired)
        {
            while (party.Seats.Find(IsExpired) is { } seat)
            {
                Depart(party, seat, null);
            }
        }

        expired.Clear();
    }

    private void Prune(Queue<Invitation> recent)
    {
        while (recent.TryPeek(out var first) && CombatTicks.IsReached(Now, first.Deadline))
        {
            recent.Dequeue();
        }
    }

    private bool UpdateVitals(PartySeat seat)
    {
        if (!combat.TryGetPlayerCombatant(seat.EntityId, out var player))
        {
            return false;
        }

        var vitals = new PartyVitals(
            progression.LevelOf(seat.CharacterId), player.Health, player.MaximumHealth,
            player.Mana, player.MaximumMana, !player.IsAlive);
        if (vitals == seat.Vitals)
        {
            return false;
        }

        seat.Vitals = vitals;
        return true;
    }

    private void Publish(Party party)
    {
        var members = new RealtimePartyMember[party.Seats.Count];
        for (var index = 0; index < members.Length; index++)
        {
            var seat = party.Seats[index];
            UpdateVitals(seat);
            var v = seat.Vitals;
            members[index] = new RealtimePartyMember(
                seat.Id, seat.CharacterId, seat.EntityId, seat.Name, v.Level, v.Health,
                v.MaximumHealth, v.Mana, v.MaximumMana, v.Dead, seat.Connected);
        }

        var packet = RealtimeProtocol.EncodePartyState(new RealtimePartyState(++revision, party.Leader?.Id ?? 0, members));
        foreach (var seat in party.Seats)
        {
            if (seat.Connected)
            {
                Send(seat.EntityId, packet);
            }
        }
    }

    private void CancelIncoming(Guid character)
    {
        if (offers.TryGetValue(character, out var offer))
        {
            Withdraw(character, offer);
        }
    }

    private void CancelOutgoing(Guid character)
    {
        if (!sentOffers.TryGetValue(character, out var recent))
        {
            return;
        }

        foreach (var offer in recent)
        {
            if (offers.TryGetValue(offer.To, out var pending) && pending.Id == offer.Id)
            {
                Withdraw(offer.To, offer);
            }
        }
    }

    private void Withdraw(Guid character, Invitation offer)
    {
        offers.Remove(character);
        Send(offer.ToEntity, RealtimeProtocol.EncodePartyInvitation(new RealtimePartyInvitation(0, string.Empty)));
    }

    private bool TryOnline(ulong entityId, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ActiveSimulationSession? session)
    {
        session = null;
        if (core.ConnectionBindings.TryGetConnectionId(entityId, out var id)
            && core.Peers.TryGetAuthenticatedPeer(id, out var context, out _))
        {
            session = context.Session;
        }

        return session is not null;
    }

    private void Notify(ulong entity, Notice kind)
    {
        Send(entity, RealtimeProtocol.EncodePartyNotice(new RealtimePartyNotice(kind)));
    }

    private void Send(ulong entityId, byte[] packet)
    {
        if (core.ConnectionBindings.TryGetConnectionId(entityId, out var id)
            && core.Peers.TryGetAuthenticatedPeer(id, out _, out var peer))
        {
            core.Sender.SendControl(peer, packet);
        }
    }

    private void Clear()
    {
        offers.Clear();
        sentOffers.Clear();
        roster.Clear();
        expired.Clear();
    }
}
