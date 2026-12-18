using System.Diagnostics.CodeAnalysis;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;

namespace Mmorpg.SimulationWorker.Realtime;

// The live arrow count the owner sees: the committed stack minus uncommitted shots.
internal interface IOwnerAmmunitionSource
{
    (Guid ItemInstanceId, int Quantity) GetLiveAmmunition(Combatant player);
}

// Sends combat state to the peers that may see it: a combatant's state to every peer
// that sees the combatant in detail, and to every peer that sees it when its life state
// changed; combat events to every peer that sees the attacker or the target in detail or
// controls one of them, a death to every peer that sees either; and the owner state and the
// stat sheet to the owner only. A peer that sees a combatant out of detail gets its newest
// state later, as EntityPresenceReplicator describes. Changes made during a tick are sent once
// at its end, after the targets of the tick, so a combatant's target and whoever targets it see
// it in detail at once. A combatant's state names its health regeneration, which viewers
// follow without a new state. The owner's ability cooldowns go to the owner only, after its owner
// state. Loop-confined.
internal sealed class CombatReplicator(
    RealtimePeerRegistry peers,
    RealtimePeerSender sender,
    ConnectionEntityBindingRegistry connectionBindings,
    EntityPresenceReplicator presence,
    CombatantRegistry combatants,
    RealtimeSimulationClock clock,
    CharacterAbilityBarStore abilityBars,
    int healthRegenerationPerSecond)
{
    private readonly List<RealtimeCombatEvent> events = [];
    private readonly List<KeyValuePair<string, uint>> cooldownBuffer = [];
    private readonly List<Combatant> combatantBuffer = [];
    private readonly List<Combatant> retargeted = [];
    private readonly List<int> recipients = [];

    // The events of a tick per recipient, and the recipients in the order of their first event.
    private readonly Dictionary<int, RecipientEvents> eventsByRecipient = [];
    private readonly List<int> eventRecipients = [];

    public IOwnerAmmunitionSource? Ammunition { get; set; }

    public int PendingEventCount => events.Count;

    // An attack started; every client plays its attacker's attack clip, with the hand that
    // makes it, so it strikes or looses at the release tick.
    public void AttackStarted(ulong attackerEntityId, ulong targetEntityId, uint releaseTick, string combatStyle, bool offHand)
    {
        AddAttackEvent(RealtimeCombatEventKind.AttackStarted, attackerEntityId, targetEntityId, releaseTick, combatStyle, offHand);
    }

    public void AttackReleased(ulong attackerEntityId, ulong targetEntityId, uint impactTick, string combatStyle, bool offHand)
    {
        AddAttackEvent(RealtimeCombatEventKind.AttackReleased, attackerEntityId, targetEntityId, impactTick, combatStyle, offHand);
    }

    // An attack ended in its windup and never released.
    public void AttackCancelled(ulong attackerEntityId, ulong targetEntityId, string combatStyle, bool offHand)
    {
        AddAttackEvent(RealtimeCombatEventKind.AttackCancelled, attackerEntityId, targetEntityId, 0, combatStyle, offHand);
    }

    // An ability's cast started and releases at the release tick.
    public void AbilityStarted(ulong casterEntityId, ulong targetEntityId, uint releaseTick, string combatStyle, string abilityId)
    {
        AddAbilityEvent(RealtimeCombatEventKind.AbilityStarted, casterEntityId, targetEntityId, releaseTick, combatStyle, abilityId);
    }

    // An ability released; the tick is the one at which its effects land, the release tick for a
    // hit at once and the impact tick for a projectile, as for a released attack. The damage it
    // deals follows in Hit events and its healing in Healed events. A caster that uses an ability
    // on itself, or without a target, is its own target.
    public void AbilityReleased(ulong casterEntityId, ulong targetEntityId, uint impactTick, string combatStyle, string abilityId)
    {
        AddAbilityEvent(RealtimeCombatEventKind.AbilityReleased, casterEntityId, targetEntityId, impactTick, combatStyle, abilityId);
    }

    // An ability's cast ended before its release, and nothing of it took effect.
    public void AbilityCancelled(ulong casterEntityId, ulong targetEntityId, string combatStyle, string abilityId)
    {
        AddAbilityEvent(RealtimeCombatEventKind.AbilityCancelled, casterEntityId, targetEntityId, 0, combatStyle, abilityId);
    }

    private void AddAbilityEvent(
        RealtimeCombatEventKind kind,
        ulong casterEntityId,
        ulong targetEntityId,
        uint tick,
        string combatStyle,
        string abilityId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(abilityId);
        events.Add(new RealtimeCombatEvent(
            kind,
            casterEntityId,
            targetEntityId,
            tick,
            0,
            RealtimeCombatDamageType.Normal,
            0,
            ToAttackStyle(combatStyle),
            RealtimeCombatAttackHand.MainHand,
            false,
            false,
            false,
            abilityId));
    }

    private void AddAttackEvent(
        RealtimeCombatEventKind kind,
        ulong attackerEntityId,
        ulong targetEntityId,
        uint tick,
        string combatStyle,
        bool offHand)
    {
        events.Add(new RealtimeCombatEvent(
            kind,
            attackerEntityId,
            targetEntityId,
            tick,
            0,
            RealtimeCombatDamageType.Normal,
            0,
            ToAttackStyle(combatStyle),
            offHand ? RealtimeCombatAttackHand.OffHand : RealtimeCombatAttackHand.MainHand,
            false,
            false,
            false,
            string.Empty));
    }

    // A hit and how it went: a dodged one deals 0 and leaves the health as it was.
    public void Hit(ulong attackerEntityId, ulong targetEntityId, int damage, string damageType, int healthAfter, CombatHitOutcome outcome)
    {
        events.Add(new RealtimeCombatEvent(
            RealtimeCombatEventKind.Hit,
            attackerEntityId,
            targetEntityId,
            0,
            damage,
            ToDamageType(damageType),
            healthAfter,
            RealtimeCombatAttackStyle.Melee,
            RealtimeCombatAttackHand.MainHand,
            (outcome & CombatHitOutcome.Critical) != 0,
            (outcome & CombatHitOutcome.Blocked) != 0,
            (outcome & CombatHitOutcome.Dodged) != 0,
            string.Empty));
    }

    // A heal and the health it restored, 0 on full health, with the health afterwards.
    public void Healed(ulong healerEntityId, ulong targetEntityId, int restored, int healthAfter)
    {
        events.Add(new RealtimeCombatEvent(
            RealtimeCombatEventKind.Healed,
            healerEntityId,
            targetEntityId,
            0,
            restored,
            RealtimeCombatDamageType.Normal,
            healthAfter,
            RealtimeCombatAttackStyle.Melee,
            RealtimeCombatAttackHand.MainHand,
            false,
            false,
            false,
            string.Empty));
    }

    public void Died(ulong killerEntityId, ulong targetEntityId)
    {
        events.Add(new RealtimeCombatEvent(
            RealtimeCombatEventKind.Died,
            killerEntityId == targetEntityId ? 0 : killerEntityId,
            targetEntityId,
            0,
            0,
            RealtimeCombatDamageType.Normal,
            0,
            RealtimeCombatAttackStyle.Melee,
            RealtimeCombatAttackHand.MainHand,
            false,
            false,
            false,
            string.Empty));
    }

    // Sends everything that changed in this tick.
    public void Flush(uint serverTick)
    {
        combatants.CopyTo(combatantBuffer);
        UpdateTargets();
        foreach (var combatant in combatantBuffer)
        {
            if (combatant.StateChanged)
            {
                BroadcastState(combatant, serverTick);
            }

            if (combatant.OwnerStateChanged)
            {
                SendOwnerState(combatant, serverTick);
            }

            if (combatant.CharacterStatsChanged)
            {
                SendCharacterStats(combatant);
            }

            if (combatant.AbilityStateChanged)
            {
                SendAbilityState(combatant, serverTick);
            }

            combatant.ClearChanges();
        }

        // A new target, and a combatant that took an entity as its target, bring each side
        // whatever it missed of the other.
        foreach (var combatant in retargeted)
        {
            if (connectionBindings.TryGetConnectionId(combatant.EntityId, out var connectionId))
            {
                presence.CatchUp(connectionId, combatant.ReplicatedTargetEntityId);
            }

            if (connectionBindings.TryGetConnectionId(combatant.ReplicatedTargetEntityId, out var targetConnectionId))
            {
                presence.CatchUp(targetConnectionId, combatant.EntityId);
            }
        }

        if (events.Count > 0)
        {
            BroadcastEvents(serverTick);
            events.Clear();
        }
    }

    // A spawn is always followed by the combatant's state, so no client shows a
    // combatant without health.
    public void OnSpawnSent(IRealtimePeerConnection peer, ulong entityId)
    {
        var packet = EncodeIncludedTag(entityId, peer.Id) ?? EncodeState(entityId);
        if (packet is not null)
        {
            sender.SendControl(peer, packet);
        }
    }

    // At most four viewers need the personal variant, including during a far refresh.
    public byte[]? EncodeIncludedTag(ulong entityId, int connectionId)
    {
        if (combatants.TryGet(entityId, out var mob) && mob.TagEntityId != 0
            && peers.TryGetAuthenticatedPeer(connectionId, out var context, out _)
            && context.Session is { } viewer && mob.IncludesViewer(viewer.CharacterId))
        {
            return RealtimeProtocol.EncodeCombatantState(mob.ToState(clock.ServerTick, healthRegenerationPerSecond, true));
        }

        return null;
    }

    // The combatant's state now, encoded, or null for an entity that is no combatant.
    public byte[]? EncodeState(ulong entityId)
    {
        return combatants.TryGet(entityId, out var combatant)
            ? RealtimeProtocol.EncodeCombatantState(combatant.ToState(clock.ServerTick, healthRegenerationPerSecond))
            : null;
    }

    public void Clear()
    {
        events.Clear();
        eventsByRecipient.Clear();
        eventRecipients.Clear();
    }

    // Tells presence every target that changed since the last flush, so the states and events
    // of this tick reach a combatant's target and whoever targets it in detail.
    private void UpdateTargets()
    {
        retargeted.Clear();
        foreach (var combatant in combatantBuffer)
        {
            var target = combatant.IsAlive ? combatant.TargetEntityId : 0;
            if (target == combatant.ReplicatedTargetEntityId)
            {
                continue;
            }

            combatant.ReplicatedTargetEntityId = target;
            presence.SetTarget(combatant.EntityId, target);
            if (target != 0)
            {
                retargeted.Add(combatant);
            }
        }
    }

    // A change of the life state, a death, a respawn, or an evading Mob, reaches every viewer at
    // once; any other change only the viewers that see the combatant in detail.
    private void BroadcastState(Combatant combatant, uint serverTick)
    {
        var urgent = combatant.LifeState != combatant.ReplicatedLifeState;
        combatant.ReplicatedLifeState = combatant.LifeState;
        presence.CollectChangeRecipients(combatant.EntityId, MissedStates.Combatant, urgent, -1, recipients);
        byte[]? packet = null;
        byte[]? included = null;
        foreach (var connectionId in recipients)
        {
            if (peers.TryGetAuthenticatedPeer(connectionId, out var context, out var peer))
            {
                var member = context.Session is { } viewer && combatant.IncludesViewer(viewer.CharacterId);
                ref var state = ref (member ? ref included : ref packet);
                state ??= RealtimeProtocol.EncodeCombatantState(combatant.ToState(serverTick, healthRegenerationPerSecond, member));
                sender.SendControl(peer, state);
            }
        }
    }

    private void SendOwnerState(Combatant player, uint serverTick)
    {
        if (!TryGetOwner(player, out var peer))
        {
            return;
        }

        var (ammunitionItemId, ammunitionQuantity) = Ammunition?.GetLiveAmmunition(player)
            ?? (Guid.Empty, 0);
        var dead = !player.IsAlive;
        sender.SendControl(peer, RealtimeProtocol.EncodeOwnerCombatState(new RealtimeOwnerCombatState(
            player.OwnerStateRevision,
            serverTick,
            dead ? 0 : player.Health,
            player.MaximumHealth,
            player.Mana,
            player.MaximumMana,
            dead ? RealtimeCombatLifeState.Dead : RealtimeCombatLifeState.Alive,
            player.LifeSequence,
            dead ? player.RespawnTick : 0,
            player.InCombat,
            dead ? 0 : player.TargetEntityId,
            dead
                ? RealtimeCombatAttackStatus.Dead
                : player.TargetEntityId == 0
                    ? RealtimeCombatAttackStatus.Idle
                    : player.AttackStatus,
            player.NextAttackTick,
            player.LockoutEndTick ?? 0,
            ammunitionQuantity > 0 ? ammunitionItemId : Guid.Empty,
            Math.Max(0, ammunitionQuantity),
            player.FallsForward)));
    }

    // The owner's stat sheet: every stat of the stat catalog in its order, Health and Mana as the
    // maximums, and the Gear Power of the equipped items. A player without a peer, such as a
    // lingering body, gets none; its next join sends it.
    private void SendCharacterStats(Combatant player)
    {
        if (!TryGetOwner(player, out var peer))
        {
            return;
        }

        var stats = new RealtimeCharacterStat[GearStatIds.All.Length];
        for (var index = 0; index < stats.Length; index++)
        {
            var statId = GearStatIds.All[index];
            stats[index] = new RealtimeCharacterStat(statId, player.Stats.ValueOf(statId));
        }

        sender.SendControl(peer, RealtimeProtocol.EncodeOwnerCharacterStats(
            new RealtimeOwnerCharacterStats(stats, player.GearPowerTenths)));
    }

    // The owner's ability cooldowns at the server tick: the end of the global cooldown, or the
    // server tick itself when none runs, every ability cooldown that runs, and every consumable
    // cooldown group that runs, each in ordinal order. A player without a peer gets none; its next
    // join sends it. The groups stop at their count limit. When more ability cooldowns run than the
    // message carries, by its count limit or by the packet size, which only many long ability ids
    // could reach, those of the abilities on the owner's stored ability bar are kept first and the
    // others fill what is left, each in ordinal order; the ones sent stay in ordinal order.
    private void SendAbilityState(Combatant player, uint serverTick)
    {
        var cooldowns = player.AbilityCooldowns;
        if (cooldowns is null || !TryGetOwner(player, out var peer))
        {
            return;
        }

        cooldowns.Prune(serverTick);
        var groups = cooldowns.GroupEndTicks
            .Take(RealtimeProtocolLimits.MaximumConsumableCooldowns)
            .Select(cooldown => new RealtimeConsumableCooldown(cooldown.Key, cooldown.Value))
            .ToArray();
        var global = cooldowns.GlobalEndTick ?? serverTick;
        var running = cooldowns.EndTicks;
        RealtimeOwnerAbilityState? state = null;
        if (running.Count <= RealtimeProtocolLimits.MaximumAbilityCooldowns)
        {
            state = new RealtimeOwnerAbilityState(
                serverTick,
                global,
                running.Select(cooldown => new RealtimeAbilityCooldown(cooldown.Key, cooldown.Value)).ToArray(),
                groups);
        }

        if (state is null || !RealtimeProtocol.CanEncodeOwnerAbilityState(state))
        {
            PrioritizeBarCooldowns(player, running);
            var count = Math.Min(cooldownBuffer.Count, RealtimeProtocolLimits.MaximumAbilityCooldowns);
            state = new RealtimeOwnerAbilityState(serverTick, global, KeptCooldowns(count), groups);
            while (!RealtimeProtocol.CanEncodeOwnerAbilityState(state) && count > 0)
            {
                count--;
                state = new RealtimeOwnerAbilityState(serverTick, global, KeptCooldowns(count), groups);
            }
        }

        sender.SendControl(peer, RealtimeProtocol.EncodeOwnerAbilityState(state));
    }

    // Fills the buffer with the running cooldowns in the order they are kept: those of the
    // abilities on the owner's stored bar first, then the others, each in ordinal order.
    private void PrioritizeBarCooldowns(Combatant player, IReadOnlyDictionary<string, uint> running)
    {
        cooldownBuffer.Clear();
        string?[] bar = [];
        if (player.Player is { } entity)
        {
            abilityBars.TryGet(entity.Session.CharacterId, entity.Session.SimulationSessionId, out bar);
        }

        foreach (var cooldown in running)
        {
            if (Array.IndexOf(bar, cooldown.Key) >= 0)
            {
                cooldownBuffer.Add(cooldown);
            }
        }

        foreach (var cooldown in running)
        {
            if (Array.IndexOf(bar, cooldown.Key) < 0)
            {
                cooldownBuffer.Add(cooldown);
            }
        }
    }

    // The first count cooldowns of the buffer, in ordinal order of their ability ids.
    private RealtimeAbilityCooldown[] KeptCooldowns(int count)
    {
        var kept = new RealtimeAbilityCooldown[count];
        for (var index = 0; index < count; index++)
        {
            kept[index] = new RealtimeAbilityCooldown(cooldownBuffer[index].Key, cooldownBuffer[index].Value);
        }

        Array.Sort(kept, static (left, right) => string.CompareOrdinal(left.AbilityId, right.AbilityId));
        return kept;
    }

    // The peer that controls a player now, or false for a Mob or a player without one.
    private bool TryGetOwner(Combatant player, [NotNullWhen(true)] out IRealtimePeerConnection? peer)
    {
        peer = null;
        return player.Kind == CombatantKind.Player
            && connectionBindings.TryGetConnectionId(player.EntityId, out var connectionId)
            && peers.TryGetContext(connectionId, out var context)
            && context.Session is not null
            && peers.TryGetCurrentPeer(context, out peer);
    }

    // Each event goes to whoever controls its source or target and to the viewers that see
    // either in detail, a death to every viewer of either; each recipient gets its events of the
    // tick in their order.
    private void BroadcastEvents(uint serverTick)
    {
        eventRecipients.Clear();
        for (var index = 0; index < events.Count; index++)
        {
            var combatEvent = events[index];
            var everyViewer = combatEvent.Kind == RealtimeCombatEventKind.Died;
            AddViewers(combatEvent.TargetEntityId, index, everyViewer);
            AddController(combatEvent.TargetEntityId, index);
            if (combatEvent.SourceEntityId != 0)
            {
                AddViewers(combatEvent.SourceEntityId, index, everyViewer);
                AddController(combatEvent.SourceEntityId, index);
            }
        }

        foreach (var connectionId in eventRecipients)
        {
            var recipient = eventsByRecipient[connectionId];
            if (peers.TryGetAuthenticatedPeer(connectionId, out _, out var peer))
            {
                SendEvents(peer, recipient.Events, serverTick);
            }

            recipient.Events.Clear();
            recipient.LastEvent = -1;
        }

        // The lists stay for the next tick, but not for connections that are gone for good.
        if (eventsByRecipient.Count > (2 * peers.Count) + 16)
        {
            eventsByRecipient.Clear();
        }
    }

    // A recipient's events of the tick in their order, in batches of at most the batch limit
    // that each fit one packet.
    private void SendEvents(IRealtimePeerConnection peer, List<RealtimeCombatEvent> recipientEvents, uint serverTick)
    {
        var start = 0;
        var size = RealtimeProtocol.CombatEventBatchEmptyPacketSize;
        for (var index = 0; index < recipientEvents.Count; index++)
        {
            var entrySize = RealtimeProtocol.CombatEventBatchEntrySize(recipientEvents[index]);
            if (index > start
                && (index - start == RealtimeProtocolLimits.MaximumCombatEventsPerBatch
                    || size + entrySize > RealtimeProtocol.MaximumPacketSize))
            {
                SendBatch(peer, recipientEvents, start, index - start, serverTick);
                start = index;
                size = RealtimeProtocol.CombatEventBatchEmptyPacketSize;
            }

            size += entrySize;
        }

        if (start < recipientEvents.Count)
        {
            SendBatch(peer, recipientEvents, start, recipientEvents.Count - start, serverTick);
        }
    }

    private void SendBatch(IRealtimePeerConnection peer, List<RealtimeCombatEvent> recipientEvents, int start, int count, uint serverTick)
    {
        sender.SendControl(peer, RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
            serverTick,
            recipientEvents.GetRange(start, count).ToArray())));
    }

    private void AddViewers(ulong entityId, int eventIndex, bool everyViewer)
    {
        presence.CollectChangeRecipients(entityId, MissedStates.None, everyViewer, -1, recipients);
        foreach (var connectionId in recipients)
        {
            AddRecipient(connectionId, eventIndex);
        }
    }

    // Whoever controls the source or the target gets the event, whether it sees the other or not.
    private void AddController(ulong entityId, int eventIndex)
    {
        if (connectionBindings.TryGetConnectionId(entityId, out var connectionId))
        {
            AddRecipient(connectionId, eventIndex);
        }
    }

    private void AddRecipient(int connectionId, int eventIndex)
    {
        if (!eventsByRecipient.TryGetValue(connectionId, out var recipient))
        {
            recipient = new RecipientEvents();
            eventsByRecipient.Add(connectionId, recipient);
        }

        if (recipient.LastEvent == eventIndex)
        {
            return;
        }

        if (recipient.Events.Count == 0)
        {
            eventRecipients.Add(connectionId);
        }

        recipient.LastEvent = eventIndex;
        recipient.Events.Add(events[eventIndex]);
    }

    private static RealtimeCombatDamageType ToDamageType(string damageType)
    {
        return damageType switch
        {
            "fire" => RealtimeCombatDamageType.Fire,
            "cold" => RealtimeCombatDamageType.Cold,
            "nature" => RealtimeCombatDamageType.Nature,
            "shadow" => RealtimeCombatDamageType.Shadow,
            _ => RealtimeCombatDamageType.Normal
        };
    }

    private static RealtimeCombatAttackStyle ToAttackStyle(string combatStyle)
    {
        return combatStyle switch
        {
            CombatStyleIds.Ranged => RealtimeCombatAttackStyle.Ranged,
            CombatStyleIds.Magic => RealtimeCombatAttackStyle.Magic,
            _ => RealtimeCombatAttackStyle.Melee
        };
    }

    // One recipient's events of a tick, and the index of the event it got last.
    private sealed class RecipientEvents
    {
        public List<RealtimeCombatEvent> Events { get; } = [];

        public int LastEvent { get; set; } = -1;
    }
}
