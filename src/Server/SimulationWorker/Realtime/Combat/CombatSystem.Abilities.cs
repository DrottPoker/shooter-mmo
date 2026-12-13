using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.Entities;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Combat;

namespace Mmorpg.SimulationWorker.Realtime;

// Abilities beside the attacks. A character uses an ability of the ability catalog on a target.
// The intent waits for the combat phase of the next tick, where the abilities of every peer take
// effect in the order they arrived, after the impacts that landed and before the attacks, so a
// kill by an ability dies in the same phase as a kill by an attack. There the worker checks it in
// a fixed order and answers it: the ability exists, it stands on the caster's ability bar as the
// bar is in that phase, this slice supports it, no equipment lockout holds, the main hand carries
// the weapon it asks for with arrows for a Ranged ability with a weapon share, its own and the
// global cooldown ended, the target can be attacked, the caster stands still unless the ability allows moving,
// the target is in range and in sight, and the mana is there. A used ability spends its mana,
// starts its cooldowns, takes its target as the attack target, and deals its damage at once
// through the hit of the attacks; an attack in its windup on the same target goes on.
internal sealed partial class CombatSystem
{
    private static readonly RealtimeRejection AbilityDeliveryRejection = new(
        "invalid_ability_delivery",
        "Ability intents require the reliable ordered control channel.");

    private readonly Dictionary<string, AbilityDefinition> abilities;
    private readonly CharacterAbilityBarStore abilityBars;
    private readonly List<QueuedAbilityIntent> abilityIntents = [];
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
            || !combatants.TryGet(player.NetworkEntityId, out _))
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

        abilityIntents.Add(new QueuedAbilityIntent(context, player.NetworkEntityId, intent));
    }

    // The abilities that arrived since the last combat phase take effect in their order, each
    // checked after the one before it took effect, and each answered now. An intent whose peer
    // left, or whose character is no longer the peer's combatant, is dropped without an answer.
    private void ProcessAbilityIntents()
    {
        foreach (var queued in abilityIntents)
        {
            if (!peers.TryGetCurrentPeer(queued.Context, out var peer)
                || !peers.TryGetBoundPlayer(queued.Context, out var player)
                || player.NetworkEntityId != queued.EntityId
                || !combatants.TryGet(queued.EntityId, out var caster))
            {
                continue;
            }

            var refusal = caster.IsAlive
                ? TryUseAbility(queued.Context, player, caster, queued.Intent)
                : (RealtimeCombatErrorCodes.CharacterDead, "The character is dead.");
            SendAbilityResult(peer, queued.Intent, refusal);
        }

        abilityIntents.Clear();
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

        if (!IsSupportedAbility(ability))
        {
            return (RealtimeAbilityErrorCodes.NotAvailable, "The ability cannot be used yet.");
        }

        if (!authority.TryGet(player.Session.SimulationSessionId, out var combatSession)
            || !TryGetItemState(player, out var itemState))
        {
            return ("combat_unavailable", "Combat is not active for this character.");
        }

        // Abilities run before the attacks of the phase, so an item state that committed since the
        // last phase gives its stats and starts its lockout here first.
        TrackStats(caster, itemState);
        TrackEquipmentChange(caster, itemState, serverTick);
        if (combatSession.EquipmentChangePending || EquipmentLockoutHolds(caster, serverTick))
        {
            return (RealtimeAbilityErrorCodes.EquipmentLockout, "The equipment changed a moment ago.");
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

        var cooldowns = caster.AbilityCooldowns!;
        if (cooldowns.IsRunning(ability.Id, serverTick))
        {
            return (RealtimeAbilityErrorCodes.OnCooldown, "The ability is on its cooldown.");
        }

        if (ability.GlobalCooldown && cooldowns.IsGlobalCooldownRunning(serverTick))
        {
            return (RealtimeAbilityErrorCodes.GlobalCooldown, "The global cooldown runs.");
        }

        if (intent.TargetEntityId == 0)
        {
            return (RealtimeAbilityErrorCodes.TargetRequired, "The ability needs a target.");
        }

        if (ValidateTarget(context, caster, intent.TargetEntityId) is { } targetRefusal)
        {
            return targetRefusal;
        }

        // ValidateTarget found the target as a living combatant.
        combatants.TryGet(intent.TargetEntityId, out var target);

        var movement = player.Movement;
        if (!ability.UsableWhileMoving && !movement.IsStandingStill)
        {
            return (RealtimeAbilityErrorCodes.Moving, "The ability needs the character to stand still.");
        }

        // The range of a weapon is the loadout's, the shorter of a dual wielder's two.
        var range = string.Equals(ability.Range.Kind, AbilityRangeKindIds.Weapon, StringComparison.Ordinal)
            ? loadout.Attack!.Range
            : ability.Range.Distance;
        var origin = movement.State.Position;
        var bounds = BoundsOf(target);
        if (bounds.DistanceFrom(origin) > range)
        {
            return (RealtimeAbilityErrorCodes.OutOfRange, "The target is out of range.");
        }

        if (!lineOfSight.HasLineOfSight(CombatLineOfSight.EyeOf(origin), bounds.Center))
        {
            return (RealtimeAbilityErrorCodes.LineOfSightBlocked, "The target is out of sight.");
        }

        if (caster.Mana < ability.ManaCost)
        {
            return (RealtimeAbilityErrorCodes.NotEnoughMana, "The character lacks the mana.");
        }

        // The arrows go first, so a shortfall the check above missed refuses the whole ability.
        for (var arrow = 0; arrow < arrows; arrow++)
        {
            if (!authority.TrySpendArrow(combatSession, loadout.Ammunition))
            {
                return (RealtimeAbilityErrorCodes.AmmunitionMissing, "The ability needs matching arrows.");
            }

            caster.MarkOwnerStateChanged();
        }

        UseAbility(caster, ability, loadout, target, serverTick);
        return null;
    }

    // The ability takes effect: its costs and cooldowns, its target, and its effects in order.
    private void UseAbility(
        Combatant caster,
        AbilityDefinition ability,
        PlayerCombatLoadout loadout,
        Combatant target,
        uint serverTick)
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
                ability.GlobalCooldown ? globalCooldownTicks : 0,
                serverTick))
        {
            caster.MarkAbilityStateChanged();
        }

        // A new target starts the attacks on it; the same target keeps the swing timers and an
        // attack in its windup as they are.
        if (caster.TargetEntityId != target.EntityId)
        {
            SetTarget(caster, target.EntityId);
        }

        EnterCombat(caster, serverTick);
        replicator.AbilityReleased(caster.EntityId, target.EntityId, serverTick, ability.CombatStyle, ability.Id);
        var ranged = string.Equals(ability.CombatStyle, CombatStyleIds.Ranged, StringComparison.Ordinal);
        foreach (var effect in ability.Effects)
        {
            // The rolls in their fixed order: the weapon, the arrow of a Ranged ability, the
            // critical hit, and then the dodge and block of the hit.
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
            var strike = CombatDamageCalculator.AbilityStrike(
                amount,
                ability.CombatStyle,
                effect.DamageType,
                caster.Stats,
                itemCatalog.StatRules,
                random);
            ApplyHit(caster.EntityId, target, strike, serverTick);
        }
    }

    // What this slice of the ability system uses: an instant ability on a hostile target whose
    // every effect damages that target. Later slices widen this until every catalog ability is
    // supported.
    private bool IsSupportedAbility(AbilityDefinition ability)
    {
        if (AbilityTicks.Cast(ability, config.MovementSimulation.TickRateHz) != 0
            || !string.Equals(ability.TargetRule, AbilityTargetRuleIds.Hostile, StringComparison.Ordinal)
            || ability.Effects is not { Length: > 0 })
        {
            return false;
        }

        foreach (var effect in ability.Effects)
        {
            if (!string.Equals(effect.Kind, AbilityEffectKindIds.Damage, StringComparison.Ordinal)
                || !string.Equals(effect.Recipient, AbilityEffectRecipientIds.Target, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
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

    private readonly record struct QueuedAbilityIntent(
        RealtimePeerContext Context,
        ulong EntityId,
        RealtimeAbilityIntent Intent);
}
