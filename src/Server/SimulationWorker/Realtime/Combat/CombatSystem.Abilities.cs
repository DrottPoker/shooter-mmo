using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Combat;

namespace Mmorpg.SimulationWorker.Realtime;

// Abilities between the attacks. A character uses an ability of the ability catalog on a target.
// The intent waits for the combat phase of the next tick, where the abilities of every peer take
// effect in the order they arrived, after the impacts that landed and the casts that advanced and
// before the attacks, so a kill by an ability dies in the same phase as a kill by an attack. There
// the worker checks it in a fixed order and answers it: the ability exists, it stands on the
// caster's ability bar as the bar is in that phase, this slice supports it, no equipment lockout
// holds, the caster is not casting, the main hand carries the weapon it asks for with arrows for a
// Ranged ability with a weapon share, its own cooldown ended, the target fits the target rule, the
// caster stands still unless the ability allows moving, the target is in range, the mana is there,
// the global cooldown ended, and the target is in sight. The global cooldown comes after every
// other cheap check, because a use that only lacks its end waits for it when it is near, instead
// of being refused: the use is checked again in every phase until a newer use of the caster
// replaces it, or, for a hostile ability, an order to attack another target or none. A hostile
// ability needs a target that may be attacked; a friendly one lands on a friendly character the
// caster names, and on the caster itself in every other case, which needs no range and no sight.
// An instant ability releases at once. An ability with a cast time starts its cast instead: the
// global cooldown starts, a hostile target becomes the attack target, an attack in its windup is
// cancelled, and no attack starts until the cast ends. A cast is cancelled at once when its
// caster's client joins again, which never saw it start, and when its caster changes place.
// Every phase advances the casts and cancels one whose caster moved or left its place, whose
// target is no longer valid, or whose caster's equipment changed; at its release tick it
// releases when the target is in sight, the mana is there, and the arrows of a Ranged ability
// with a weapon share are there. A release spends the mana, starts the ability's own cooldown,
// and deals its damage through the hit of the attacks, at once or, for a Magic or Ranged
// ability from a weapon with a projectile, after the flight, or heals at once. A hostile
// ability is an attack of its own: its release ends an attack in its windup and restarts the
// swing timers, and an attack that releases starts a short global cooldown, so an ability and
// an attack never land together.
internal sealed partial class CombatSystem
{
    // A cast's caster may move this far along the ground, squared, the distance at which a walk
    // counts a waypoint as reached, before the cast counts it as moved.
    private const float CastMoveToleranceSquared =
        PlayerMovementSimulation.WaypointArrivalDistance * PlayerMovementSimulation.WaypointArrivalDistance;

    private static readonly RealtimeRejection AbilityDeliveryRejection = new(
        "invalid_ability_delivery",
        "Ability intents require the reliable ordered control channel.");

    private static readonly (string Code, string Message) GlobalCooldownRefusal =
        (RealtimeAbilityErrorCodes.GlobalCooldown, "The global cooldown runs.");

    private static readonly (string Code, string Message) ReplacedRefusal =
        (RealtimeAbilityErrorCodes.Replaced, "Another order took the place of the ability.");

    private readonly Dictionary<string, AbilityDefinition> abilities;
    private readonly CharacterAbilityBarStore abilityBars;
    private readonly List<QueuedAbilityIntent> abilityIntents = [];
    private readonly List<QueuedAbilityIntent> abilityIntentBuffer = [];

    // The combatants whose cast runs, in entity id order, and a copy to advance them by.
    private readonly SortedList<ulong, Combatant> casters = [];
    private readonly List<Combatant> casterBuffer = [];
    private readonly uint globalCooldownTicks;

    public static void AddAbilityRoute(RealtimeMessageRoutes routes, RealtimeMessageHandler handler)
    {
        routes.AddAuthenticated(RealtimeMessageType.AbilityIntent, AbilityDeliveryRejection, handler);
    }

    // What must happen when the intent arrives: the peer plays a combatant, the intent reads, and
    // the shared budget of the combat intents has room. The budget bounds the queue.
    public void HandleAbilityIntent(in RealtimeInboundMessage message)
    {
        var peer = message.Peer;
        var context = message.Context;
        if (!peers.TryGetBoundPlayer(context, out var player)
            || !combatants.TryGet(player.NetworkEntityId, out var caster))
        {
            metrics?.RecordAbility("combat_unavailable");
            sender.RejectProtocol(peer, context, "combat_unavailable", "Combat is not active for this peer.");
            return;
        }

        if (!RealtimeProtocol.TryDecodeAbilityIntent(message.Packet, out var intent, out var error))
        {
            metrics?.RecordAbility(RealtimeCombatErrorCodes.IntentInvalid);
            sender.RejectProtocol(peer, context, RealtimeCombatErrorCodes.IntentInvalid, error);
            return;
        }

        if (!context.CombatIntentQuota.TryConsume(1d))
        {
            SendAbilityResult(peer, intent, ("combat_intent_rate_limited", "Combat intents exceeded the per-peer rate limit."));
            return;
        }

        abilityIntents.Add(new QueuedAbilityIntent(context, player.NetworkEntityId, intent, ++caster.AbilityIntentCount, Waited: false));
    }

    // The abilities that wait for the global cooldown and those that arrived since the last combat
    // phase take effect in the order they arrived, each checked after the one before it took
    // effect, and each answered now unless it waits on. An intent whose peer left, or whose
    // character is no longer the peer's combatant, is dropped without an answer.
    private void ProcessAbilityIntents()
    {
        abilityIntentBuffer.Clear();
        abilityIntentBuffer.AddRange(abilityIntents);
        abilityIntents.Clear();
        foreach (var queued in abilityIntentBuffer)
        {
            if (!peers.TryGetCurrentPeer(queued.Context, out var peer)
                || !peers.TryGetBoundPlayer(queued.Context, out var player)
                || player.NetworkEntityId != queued.EntityId
                || !combatants.TryGet(queued.EntityId, out var caster))
            {
                continue;
            }

            // Only the caster's newest use waits.
            var newest = queued.Number == caster.AbilityIntentCount;
            var refusal = !caster.IsAlive
                ? (RealtimeCombatErrorCodes.CharacterDead, "The character is dead.")
                : queued.Waited && !newest
                    ? ReplacedRefusal
                    : TryUseAbility(queued.Context, player, caster, queued.Intent);
            if (refusal == GlobalCooldownRefusal && GlobalCooldownEndsSoon(caster))
            {
                if (newest)
                {
                    abilityIntents.Add(queued with { Waited = true });
                    continue;
                }

                refusal = ReplacedRefusal;
            }

            SendAbilityResult(peer, queued.Intent, refusal);
        }
    }

    // Whether a use may wait for the end of the global cooldown: when at most the one of an attack
    // is left, so a press right after an attack is never lost.
    private bool GlobalCooldownEndsSoon(Combatant caster)
    {
        return caster.AbilityCooldowns!.GlobalEndTick is { } end
            && unchecked(end - clock.ServerTick) <= attackGlobalCooldownTicks;
    }

    // The player orders the character to attack another target, or none, for 0: a hostile ability
    // on any other one that has not been used yet would turn the character back, so it goes.
    private void ReplaceQueuedAbilities(Combatant caster, ulong attackTargetEntityId)
    {
        for (var index = abilityIntents.Count - 1; index >= 0; index--)
        {
            var queued = abilityIntents[index];
            if (queued.EntityId != caster.EntityId
                || queued.Intent.TargetEntityId == attackTargetEntityId
                || !abilities.TryGetValue(queued.Intent.AbilityId, out var ability)
                || !IsHostile(ability))
            {
                continue;
            }

            abilityIntents.RemoveAt(index);
            if (peers.TryGetCurrentPeer(queued.Context, out var peer))
            {
                SendAbilityResult(peer, queued.Intent, ReplacedRefusal);
            }
        }
    }

    // Uses the ability, or says why not; nothing changes before the last check passed.
    private (string Code, string Message)? TryUseAbility(
        RealtimePeerContext context,
        PlayerSimulationEntity player,
        Combatant caster,
        RealtimeAbilityIntent intent)
    {
        var serverTick = clock.ServerTick;
        if (!abilities.TryGetValue(intent.AbilityId, out var ability))
        {
            return (RealtimeAbilityErrorCodes.Unknown, "The ability does not exist.");
        }

        if (!abilityBars.IsOnBar(player.Session.CharacterId, player.Session.SimulationSessionId, ability.Id))
        {
            return (RealtimeAbilityErrorCodes.NotOnBar, "The ability is not on the character's ability bar.");
        }

        if (!SupportedAbilities.IsSupported(ability))
        {
            return (RealtimeAbilityErrorCodes.NotAvailable, "The ability cannot be used yet.");
        }

        if (!authority.TryGet(player.Session.SimulationSessionId, out var combatSession)
            || !TryGetItemState(player, out var itemState))
        {
            return (PlayerCombatAuthority.CombatUnavailableCode, "Combat is not active for this character.");
        }

        // Abilities run before the attacks of the phase, so an item state that committed since the
        // last phase gives its stats and starts its lockout here first.
        TrackStats(caster, itemState);
        TrackEquipmentChange(caster, itemState, serverTick);
        if (combatSession.EquipmentChangePending || EquipmentLockoutHolds(caster, serverTick))
        {
            return (RealtimeAbilityErrorCodes.EquipmentLockout, "The equipment changed a moment ago.");
        }

        if (caster.Cast is not null)
        {
            return (RealtimeAbilityErrorCodes.Casting, "The character is already casting.");
        }

        var loadout = itemCatalog.Resolve(itemState);
        if (!MeetsWeaponRequirement(ability, loadout.Attack))
        {
            return (RealtimeAbilityErrorCodes.WeaponRequired, "The ability needs another weapon in the main hand.");
        }

        var arrows = ArrowsSpentBy(ability);
        if (arrows > 0
            && (loadout.Status != CombatLoadoutStatus.Ready
                || authority.GetLiveAmmunition(combatSession, loadout.Ammunition).Quantity < arrows))
        {
            return (RealtimeAbilityErrorCodes.AmmunitionMissing, "The ability needs matching arrows.");
        }

        if (caster.AbilityCooldowns!.IsRunning(ability.Id, serverTick))
        {
            return (RealtimeAbilityErrorCodes.OnCooldown, "The ability is on its cooldown.");
        }

        // A hostile ability needs a target that may be attacked; a friendly one has no refusal of
        // its target and lands on the caster when the target is not a friend.
        Combatant target;
        if (IsHostile(ability))
        {
            if (intent.TargetEntityId == 0)
            {
                return (RealtimeAbilityErrorCodes.TargetRequired, "The ability needs a target.");
            }

            if (ValidateTarget(context, caster, intent.TargetEntityId) is { } targetRefusal)
            {
                return targetRefusal;
            }

            // ValidateTarget found the target as a living combatant.
            combatants.TryGet(intent.TargetEntityId, out var hostile);
            target = hostile!;
        }
        else
        {
            target = FriendlyRecipient(context, caster, intent.TargetEntityId);
        }

        var movement = player.Movement;
        if (!ability.UsableWhileMoving && !movement.IsStandingStill)
        {
            return (RealtimeAbilityErrorCodes.Moving, "The ability needs the character to stand still.");
        }

        // Range and sight hold toward another combatant; an ability on the caster itself needs
        // neither.
        var origin = movement.State.Position;
        var distance = 0f;
        var onCaster = ReferenceEquals(target, caster);
        if (!onCaster)
        {
            // The range of a weapon is the loadout's, the shorter of a dual wielder's two; a weapon
            // range needs a weapon requirement, which the check above met.
            var range = string.Equals(ability.Range.Kind, AbilityRangeKindIds.Weapon, StringComparison.Ordinal)
                ? loadout.Attack!.Range
                : ability.Range.Distance;
            distance = BoundsOf(target).DistanceFrom(origin);
            if (distance > range)
            {
                return (RealtimeAbilityErrorCodes.OutOfRange, "The target is out of range.");
            }
        }

        if (caster.Mana < ability.ManaCost)
        {
            return (RealtimeAbilityErrorCodes.NotEnoughMana, "The character lacks the mana.");
        }

        if (ability.GlobalCooldown && caster.AbilityCooldowns.IsGlobalCooldownRunning(serverTick))
        {
            return GlobalCooldownRefusal;
        }

        // Sight costs a raycast, so a use that waits for the global cooldown checks it once, last.
        if (!onCaster && !lineOfSight.HasLineOfSight(CombatLineOfSight.EyeOf(origin), BoundsOf(target).Center))
        {
            return (RealtimeAbilityErrorCodes.LineOfSightBlocked, "The target is out of sight.");
        }

        var castTicks = CastTicks(ability);
        if (castTicks > 0)
        {
            // The mana and the arrows wait for the release.
            StartCast(caster, ability, target, castTicks, origin, serverTick);
            return null;
        }

        // The arrows go first, so a shortfall the check above missed refuses the whole ability.
        if (!TrySpendAbilityArrows(caster, combatSession, loadout, arrows))
        {
            return (RealtimeAbilityErrorCodes.AmmunitionMissing, "The ability needs matching arrows.");
        }

        if (IsHostile(ability))
        {
            EngageAbilityTarget(caster, target, serverTick);
        }

        ReleaseAbility(caster, ability, loadout, target, distance, serverTick, startGlobalCooldown: true);
        return null;
    }

    private bool TrySpendAbilityArrows(Combatant caster, PlayerCombatSession combatSession, PlayerCombatLoadout loadout, int arrows)
    {
        for (var arrow = 0; arrow < arrows; arrow++)
        {
            if (!authority.TrySpendArrow(combatSession, loadout.Ammunition))
            {
                return false;
            }

            caster.MarkOwnerStateChanged();
        }

        return true;
    }

    // An ability used on a hostile target takes it as the attack target, which starts the attacks
    // on it once their swing timers allow.
    private void EngageAbilityTarget(Combatant caster, Combatant target, uint serverTick)
    {
        if (caster.TargetEntityId != target.EntityId)
        {
            SetTarget(caster, target.EntityId);
        }

        EnterCombat(caster, serverTick);
    }

    // The cast starts: the global cooldown runs from now, the ability's own cooldown waits for the
    // release, and an attack in its windup ends at no cost, as any interruption ends it. A hostile
    // cast takes its target as the attack target; a friendly one leaves the attack target, the
    // combat state of both, and the attacks after the cast as they are.
    private void StartCast(
        Combatant caster,
        AbilityDefinition ability,
        Combatant target,
        uint castTicks,
        SimulationVector3 position,
        uint serverTick)
    {
        if (ability.GlobalCooldown && caster.AbilityCooldowns!.Start(ability.Id, 0, globalCooldownTicks, serverTick))
        {
            caster.MarkAbilityStateChanged();
        }

        if (IsHostile(ability))
        {
            EngageAbilityTarget(caster, target, serverTick);
        }

        CancelPendingAttack(caster);
        caster.OffHandStaggerDue = true;
        var releaseTick = unchecked(serverTick + castTicks);
        caster.Cast = new ActiveCast(ability, target.EntityId, serverTick, releaseTick, position, caster.EquipmentSignature);
        casters[caster.EntityId] = caster;
        replicator.AbilityStarted(caster.EntityId, target.EntityId, releaseTick, ability.CombatStyle, ability.Id);
        metrics?.RecordCast("started");
    }

    // Every running cast, in entity id order, ends when a reason to cancel it holds, checked in a
    // fixed order, or releases at its release tick. Runs after the impacts of the phase, so a
    // caster or a target they killed is dead here, and before the ability intents, so a caster
    // whose cast released may use the next ability in the same phase.
    private void AdvanceCasts(uint serverTick)
    {
        if (casters.Count == 0)
        {
            return;
        }

        casterBuffer.Clear();
        casterBuffer.AddRange(casters.Values);
        foreach (var caster in casterBuffer)
        {
            // A release before this one may have killed the caster, which ended its cast.
            if (caster.Cast is not { } cast)
            {
                continue;
            }

            AdvanceCast(caster, cast, serverTick);
        }
    }

    private void AdvanceCast(Combatant caster, ActiveCast cast, uint serverTick)
    {
        var ability = cast.Ability;
        var player = caster.Player;
        if (!caster.IsAlive || player is null)
        {
            EndCast(caster, cancelled: true);
            return;
        }

        var movement = player.Movement;
        if (!ability.UsableWhileMoving
            && (!movement.IsStandingStill || HasMovedSince(cast.Position, movement.State.Position)))
        {
            EndCast(caster, cancelled: true);
            return;
        }

        // A caster without a peer, such as a lingering body, has no view to check the target in.
        if (!connectionBindings.TryGetConnectionId(caster.EntityId, out var connectionId)
            || !peers.TryGetContext(connectionId, out var context)
            || !TryGetCastTarget(context, caster, cast, out var target))
        {
            EndCast(caster, cancelled: true);
            return;
        }

        if (!authority.TryGet(player.Session.SimulationSessionId, out var combatSession)
            || !TryGetItemState(player, out var itemState))
        {
            EndCast(caster, cancelled: true);
            return;
        }

        TrackStats(caster, itemState);
        TrackEquipmentChange(caster, itemState, serverTick);
        var loadout = itemCatalog.Resolve(itemState);
        // The equipment is compared with that of the cast's start, so a change cancels the cast
        // also without a lockout, and also when an earlier check of this cast saw it first.
        if (combatSession.EquipmentChangePending
            || EquipmentLockoutHolds(caster, serverTick)
            || !string.Equals(caster.EquipmentSignature, cast.EquipmentSignature, StringComparison.Ordinal)
            || !MeetsWeaponRequirement(ability, loadout.Attack))
        {
            EndCast(caster, cancelled: true);
            return;
        }

        if (!CombatTicks.IsReached(serverTick, cast.ReleaseTick))
        {
            return;
        }

        // The range is not checked again: a target that walked out of it is still hit. A cast on
        // the caster itself needs no sight.
        var origin = movement.State.Position;
        var onCaster = ReferenceEquals(target, caster);
        var bounds = BoundsOf(target);
        var arrows = ArrowsSpentBy(ability);
        if ((!onCaster && !lineOfSight.HasLineOfSight(CombatLineOfSight.EyeOf(origin), bounds.Center))
            || caster.Mana < ability.ManaCost
            || (arrows > 0
                && (loadout.Status != CombatLoadoutStatus.Ready
                    || authority.GetLiveAmmunition(combatSession, loadout.Ammunition).Quantity < arrows)))
        {
            EndCast(caster, cancelled: true);
            return;
        }

        // A shortfall of arrows the check above missed cancels as well.
        if (!TrySpendAbilityArrows(caster, combatSession, loadout, arrows))
        {
            EndCast(caster, cancelled: true);
            return;
        }

        EndCast(caster, cancelled: false);
        metrics?.RecordCast("released");
        ReleaseAbility(caster, ability, loadout, target, onCaster ? 0f : bounds.DistanceFrom(origin), serverTick, startGlobalCooldown: false);
    }

    // The combatant a running cast still lands on. A hostile cast's target must still be one that
    // may be attacked. A friendly cast keeps the recipient it started with, whatever the client
    // selects since: the caster itself has no reason to lose, and another character is lost when
    // it died, left the caster's view or the simulation, or may now be attacked.
    private bool TryGetCastTarget(RealtimePeerContext context, Combatant caster, ActiveCast cast, out Combatant target)
    {
        if (IsHostile(cast.Ability))
        {
            if (ValidateTarget(context, caster, cast.TargetEntityId) is null
                && combatants.TryGet(cast.TargetEntityId, out var hostile))
            {
                target = hostile;
                return true;
            }

            target = null!;
            return false;
        }

        target = cast.TargetEntityId == caster.EntityId
            ? caster
            : FriendlyRecipient(context, caster, cast.TargetEntityId);
        return target.EntityId == cast.TargetEntityId;
    }

    // Whether the caster left the place where its cast started: along the ground or up or down by
    // more than the distance at which a walk counts a waypoint as reached. This catches what
    // IsStandingStill cannot see between two combat phases, a walk that started and ended within
    // one tick, a relocation such as a teleport, and a fall straight down.
    private static bool HasMovedSince(SimulationVector3 start, SimulationVector3 now)
    {
        var x = now.X - start.X;
        var y = now.Y - start.Y;
        var z = now.Z - start.Z;
        return (x * x) + (z * z) > CastMoveToleranceSquared
            || Math.Abs(y) > PlayerMovementSimulation.WaypointArrivalDistance;
    }

    // The cast ends. A cancelled cast costs nothing, starts no cooldown of its own, and keeps the
    // global cooldown it started; a released one goes on to its release. After a cancelled or a
    // friendly cast the attacks begin again in the same phase, as after any interruption.
    private void EndCast(Combatant caster, bool cancelled)
    {
        if (caster.Cast is not { } cast)
        {
            return;
        }

        caster.Cast = null;
        casters.Remove(caster.EntityId);
        if (cancelled)
        {
            replicator.AbilityCancelled(caster.EntityId, cast.TargetEntityId, cast.Ability.CombatStyle, cast.Ability.Id);
            metrics?.RecordCast("cancelled");
        }
    }

    // A combatant that leaves the simulation takes its cast with it, without an event.
    private void DropCast(Combatant combatant)
    {
        combatant.Cast = null;
        casters.Remove(combatant.EntityId);
    }

    // The ability takes effect: its mana, its own cooldown, and the global cooldown of an instant
    // ability, whose cast did not start it already, then its effects in order. A hostile ability
    // puts the caster in combat and restarts its swing timers; a friendly one leaves an attack in
    // its windup and the timers as they are. A Damage effect of a Magic or Ranged ability flies
    // like the bolt or arrow of the main hand's weapon when that weapon has a projectile, with its
    // amount rolled now; any other lands at once. A Heal effect always lands at once and makes no
    // roll of its own, so it leaves the random sequence of the damage as it was.
    private void ReleaseAbility(
        Combatant caster,
        AbilityDefinition ability,
        PlayerCombatLoadout loadout,
        Combatant target,
        float distance,
        uint serverTick,
        bool startGlobalCooldown)
    {
        if (ability.ManaCost > 0)
        {
            caster.Mana -= ability.ManaCost;
            caster.MarkOwnerStateChanged();
        }

        var tickRate = config.MovementSimulation.TickRateHz;
        if (caster.AbilityCooldowns!.Start(
                ability.Id,
                AbilityTicks.Cooldown(ability, tickRate),
                startGlobalCooldown && ability.GlobalCooldown ? globalCooldownTicks : 0,
                serverTick))
        {
            caster.MarkAbilityStateChanged();
        }

        var hostile = IsHostile(ability);
        if (hostile)
        {
            EnterCombat(caster, serverTick);
            RestartSwingTimers(caster, loadout, serverTick);
        }

        var ranged = string.Equals(ability.CombatStyle, CombatStyleIds.Ranged, StringComparison.Ordinal);
        var travels = hostile && (ranged || string.Equals(ability.CombatStyle, CombatStyleIds.Magic, StringComparison.Ordinal));
        var flightTicks = travels && loadout.Attack is { } mainHand
            ? CombatTicks.FlightTicks(distance, mainHand.ProjectileSpeed, tickRate)
            : 0u;

        // As for a released attack, the event names the tick at which the effects land: the
        // release tick for a hit at once, and the impact tick after the flight otherwise.
        var impactTick = unchecked(serverTick + flightTicks);
        replicator.AbilityReleased(caster.EntityId, target.EntityId, impactTick, ability.CombatStyle, ability.Id);
        foreach (var effect in ability.Effects)
        {
            // The rolls in their fixed order: the weapon, the arrow of a Ranged ability, the
            // critical hit, and then the dodge and block of the hit, at once or at the impact. An
            // amount without a weapon share rolls nothing for it.
            var weaponRoll = 0;
            if (effect.Amount.WeaponPercent > 0)
            {
                var weapon = loadout.Attack!;
                weaponRoll = random.NextInclusive(weapon.MinimumDamage, weapon.MaximumDamage);
                if (ranged)
                {
                    var ammunition = loadout.Ammunition!;
                    weaponRoll += random.NextInclusive(ammunition.MinimumDamage, ammunition.MaximumDamage);
                }
            }

            var statValue = string.IsNullOrEmpty(effect.Amount.Stat) ? 0 : caster.Stats.ValueOf(effect.Amount.Stat);
            var amount = AbilityAmounts.Roll(effect.Amount, weaponRoll, statValue);
            if (string.Equals(effect.Kind, AbilityEffectKindIds.Heal, StringComparison.Ordinal))
            {
                ApplyHeal(caster, target, amount, serverTick);
                continue;
            }

            var strike = CombatDamageCalculator.AbilityStrike(
                amount,
                ability.CombatStyle,
                effect.DamageType,
                caster.Stats,
                itemCatalog.StatRules,
                random);
            if (flightTicks == 0)
            {
                ApplyHit(caster.EntityId, target, strike, serverTick);
            }
            else
            {
                projectiles.Enqueue(
                    new Projectile(caster.EntityId, caster.Player?.Session.CharacterId, target.EntityId, strike),
                    (impactTick, projectileSequence++));
            }
        }
    }

    // A heal restores its amount up to the recipient's maximum health; the event says what it
    // restored, 0 on full health, and a changed health replicates as after a hit. It is never
    // critical, dodged, blocked, or reduced, and it never changes the recipient's combat. A
    // healer joins the fight of another recipient that is in combat when the heal lands, and only
    // then; a heal on the healer itself leaves its combat as it was. A recipient that died or left
    // in the meantime gets nothing.
    private void ApplyHeal(Combatant healer, Combatant recipient, long amount, uint serverTick)
    {
        if (!recipient.IsAlive
            || !combatants.TryGet(recipient.EntityId, out var registered)
            || !ReferenceEquals(registered, recipient))
        {
            return;
        }

        var restored = (int)Math.Clamp(amount, 0L, Math.Max(0, recipient.MaximumHealth - recipient.Health));
        if (restored > 0)
        {
            recipient.Health += restored;
            combatants.RecordHealing(healer, recipient);
            recipient.MarkStateChanged();
        }

        if (!ReferenceEquals(healer, recipient) && IsInCombatAt(recipient, serverTick))
        {
            EnterCombat(healer, serverTick);
        }

        metrics?.RecordHeal(recipient.Kind, restored);
        replicator.Healed(healer.EntityId, recipient.EntityId, restored, recipient.Health);
    }

    // An ability's cast in whole ticks: 0 for an instant ability, and at least 1 for any cast
    // time, so a cast shorter than half a tick still casts.
    private uint CastTicks(AbilityDefinition ability)
    {
        return ability.CastTimeSeconds > 0f
            ? Math.Max(1u, AbilityTicks.Cast(ability, config.MovementSimulation.TickRateHz))
            : 0u;
    }

    private static bool IsHostile(AbilityDefinition ability)
    {
        return SupportedAbilities.IsHostile(ability);
    }

    // An ability without a requirement needs no weapon; one with a requirement needs a weapon in
    // the main hand of the required combat style or of one of the required weapon families.
    private static bool MeetsWeaponRequirement(AbilityDefinition ability, CombatAttackProfile? mainHand)
    {
        var requirement = ability.WeaponRequirement;
        var style = requirement?.CombatStyle ?? string.Empty;
        var families = requirement?.WeaponFamilies ?? [];
        if (style.Length == 0 && families.Length == 0)
        {
            return true;
        }

        if (mainHand is null)
        {
            return false;
        }

        return style.Length > 0
            ? string.Equals(mainHand.CombatStyle, style, StringComparison.Ordinal)
            : mainHand.WeaponFamily is { } family && Array.IndexOf(families, family) >= 0;
    }

    // A Ranged ability spends one arrow for every effect with a share of the weapon's damage.
    private static int ArrowsSpentBy(AbilityDefinition ability)
    {
        if (!string.Equals(ability.CombatStyle, CombatStyleIds.Ranged, StringComparison.Ordinal))
        {
            return 0;
        }

        var arrows = 0;
        foreach (var effect in ability.Effects)
        {
            arrows += effect.Amount.WeaponPercent > 0 ? 1 : 0;
        }

        return arrows;
    }

    // Ended cooldowns leave every tick without a new state, since the owner already knows when
    // they end.
    private static void PruneAbilityCooldowns(Combatant player, uint serverTick)
    {
        if (player.AbilityCooldowns is { IsEmpty: false } cooldowns)
        {
            cooldowns.Prune(serverTick);
        }
    }

    private void SendAbilityResult(
        IRealtimePeerConnection peer,
        RealtimeAbilityIntent intent,
        (string Code, string Message)? refusal)
    {
        metrics?.RecordAbility(refusal?.Code ?? "used");
        sender.SendControl(peer, RealtimeProtocol.EncodeAbilityIntentResult(new RealtimeAbilityIntentResult(
            intent.OperationId,
            intent.AbilityId,
            refusal is null,
            refusal is { } value ? new RealtimeError(value.Code, value.Message) : null)));
    }

    // An intent with its number among those of its caster, and whether it waited for the global
    // cooldown in an earlier phase.
    private readonly record struct QueuedAbilityIntent(
        RealtimePeerContext Context,
        ulong EntityId,
        RealtimeAbilityIntent Intent,
        long Number,
        bool Waited);
}
