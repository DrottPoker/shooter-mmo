using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Combat;
using Mmorpg.WorldData.Abilities;

namespace Mmorpg.SimulationWorker.Realtime;

// Consumables, such as potions. A use is an item operation that spends one carried item at
// GameService through the character's authority lane. When it starts, the worker checks in a fixed
// order that combat holds the character, it lives, the item is a consumable of the ability catalog, no other use is
// in flight, the consumable's cooldown group is not cooling down, and one of its effects would
// restore something. A committed spend starts the group's cooldown at once and queues the effects,
// which land in the next combat phase after the abilities and before the attacks, in commit order,
// on a character that still lives there. A character that died while the spend was on its way gets
// the cooldown but no effect, also after a respawn. A failed spend starts nothing. A use needs no global
// cooldown, starts none, ignores the equipment lockout, a cast, movement, combat, and the ability
// bar, cancels nothing, and leaves the attack target and the combat state as they were.
internal sealed partial class CombatSystem : IConsumableUses
{
    private readonly Dictionary<string, ConsumableDefinition> consumables;
    private readonly Dictionary<string, uint> consumableCooldownTicks;
    private readonly List<QueuedConsumableEffects> consumableEffects = [];

    public (string Code, string Message)? CheckUse(PlayerCombatSession combatSession, string definitionId)
    {
        ArgumentNullException.ThrowIfNull(combatSession);
        if (!TryGetSessionCombatant(combatSession, out var player))
        {
            return (PlayerCombatAuthority.CombatUnavailableCode, "Combat is not active for this character.");
        }

        if (combatSession.Death is not null || !player.IsAlive)
        {
            return (RealtimeCombatErrorCodes.CharacterDead, "The character is dead.");
        }

        if (!consumables.TryGetValue(definitionId ?? string.Empty, out var consumable))
        {
            return (RealtimeConsumableErrorCodes.Unknown, "The item is not a consumable.");
        }

        if (combatSession.ConsumableUseInFlight)
        {
            return (RealtimeConsumableErrorCodes.Busy, "Another use of an item has not finished.");
        }

        if (player.AbilityCooldowns?.IsGroupRunning(consumable.CooldownGroup, clock.ServerTick) == true)
        {
            return (RealtimeConsumableErrorCodes.OnCooldown, "The consumable's cooldown group is cooling down.");
        }

        return WouldRestore(player, consumable)
            ? null
            : (RealtimeConsumableErrorCodes.NoEffect, "The consumable would restore nothing.");
    }

    public void Used(PlayerCombatSession combatSession, string definitionId, bool applyEffects)
    {
        ArgumentNullException.ThrowIfNull(combatSession);
        if (!consumables.TryGetValue(definitionId ?? string.Empty, out var consumable)
            || !TryGetSessionCombatant(combatSession, out var player)
            || player.AbilityCooldowns is not { } cooldowns)
        {
            return;
        }

        cooldowns.StartGroup(consumable.CooldownGroup, consumableCooldownTicks[consumable.ItemId], clock.ServerTick);
        player.MarkAbilityStateChanged();
        if (applyEffects)
        {
            consumableEffects.Add(new QueuedConsumableEffects(player, consumable));
        }
    }

    // The queued effects of the committed uses, in commit order. A player that died or left in
    // the meantime gets nothing.
    private void ApplyConsumableEffects(uint serverTick)
    {
        foreach (var queued in consumableEffects)
        {
            var player = queued.Player;
            if (!player.IsAlive
                || !combatants.TryGet(player.EntityId, out var registered)
                || !ReferenceEquals(registered, player))
            {
                continue;
            }

            foreach (var effect in queued.Consumable.Effects)
            {
                if (string.Equals(effect.Kind, AbilityEffectKindIds.Heal, StringComparison.Ordinal))
                {
                    ApplyHeal(player, player, effect.Amount.Base, serverTick);
                }
                else if (string.Equals(effect.Kind, AbilityEffectKindIds.RestoreMana, StringComparison.Ordinal))
                {
                    RestoreMana(player, effect.Amount.Base);
                }
            }
        }

        consumableEffects.Clear();
    }

    // Mana restores its amount up to the maximum mana. Mana is owner-only state, so the change
    // reaches only the owner, and no combat event tells of it.
    private static void RestoreMana(Combatant player, int amount)
    {
        var restored = Math.Clamp(amount, 0, Math.Max(0, player.MaximumMana - player.Mana));
        if (restored > 0)
        {
            player.Mana += restored;
            player.MarkOwnerStateChanged();
        }
    }

    // Whether one effect would restore something: a heal below the maximum health, or a mana
    // restore below the maximum mana.
    private static bool WouldRestore(Combatant player, ConsumableDefinition consumable)
    {
        foreach (var effect in consumable.Effects)
        {
            if ((string.Equals(effect.Kind, AbilityEffectKindIds.Heal, StringComparison.Ordinal)
                    && player.Health < player.MaximumHealth)
                || (string.Equals(effect.Kind, AbilityEffectKindIds.RestoreMana, StringComparison.Ordinal)
                    && player.Mana < player.MaximumMana))
            {
                return true;
            }
        }

        return false;
    }

    private bool TryGetSessionCombatant(PlayerCombatSession combatSession, out Combatant player)
    {
        if (entityRegistry.TryGetPlayerByCharacterId(combatSession.Session.CharacterId, out var entity)
            && combatants.TryGet(entity!.NetworkEntityId, out var combatant)
            && combatant.Kind == CombatantKind.Player)
        {
            player = combatant;
            return true;
        }

        player = null!;
        return false;
    }

    private static Dictionary<string, uint> ConsumableCooldownTicks(
        IEnumerable<ConsumableDefinition> definitions,
        int tickRateHz)
    {
        return definitions.ToDictionary(
            consumable => consumable.ItemId,
            consumable => Math.Max(1u, CombatTicks.FromSeconds(consumable.CooldownSeconds, tickRateHz)),
            StringComparer.Ordinal);
    }

    private readonly record struct QueuedConsumableEffects(Combatant Player, ConsumableDefinition Consumable);
}
