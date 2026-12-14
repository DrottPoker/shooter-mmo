using System;
using Mmorpg.Client.Networking;
using Mmorpg.WorldData.Abilities;
using UnityEngine;

namespace Mmorpg.Client.Combat
{
    // The consumables of the ability catalog, such as potions, and their cooldown groups as the
    // worker sent them last, for the item windows. The client never predicts a cooldown: one runs
    // from the owner ability state that names its group until the client's server clock passes
    // its end.
    public sealed class ClientConsumables
    {
        private readonly ClientAbilityCatalog catalog;
        private readonly AbilityClientController abilities;
        private readonly IRealtimeDiagnostics diagnostics;
        private readonly IRealtimeMovementChannel movement;

        public ClientConsumables(
            ClientAbilityCatalog catalog,
            AbilityClientController abilities,
            IRealtimeDiagnostics diagnostics,
            IRealtimeMovementChannel movement)
        {
            this.catalog = catalog;
            this.abilities = abilities;
            this.diagnostics = diagnostics;
            this.movement = movement;
        }

        // The consumable of an item definition, or false for an item that cannot be used.
        public bool TryGet(string itemId, out ConsumableDefinition consumable)
        {
            consumable = null;
            return catalog != null && catalog.TryGetConsumable(itemId, out consumable);
        }

        // The seconds left of the consumable's cooldown group, or 0 when it does not run.
        public float SecondsLeft(ConsumableDefinition consumable)
        {
            return consumable == null || abilities == null
                ? 0f
                : AbilityClientController.ConsumableCooldownSecondsLeft(abilities.State, Clock(), consumable.CooldownGroup);
        }

        // The whole seconds left of every running group added up, 0 when none runs. It changes
        // once a second while a group runs, so a window redraws its cooldown lines only then.
        public int RunningWholeSeconds()
        {
            var state = abilities != null ? abilities.State : null;
            if (state == null || state.ConsumableCooldowns == null || state.ConsumableCooldowns.Length == 0)
            {
                return 0;
            }

            var clock = Clock();
            if (!clock.IsKnown)
            {
                return 0;
            }

            var total = 0;
            foreach (var cooldown in state.ConsumableCooldowns)
            {
                total += Mathf.CeilToInt(Math.Max(0f, clock.SecondsUntil(cooldown.EndTick)));
            }

            return total;
        }

        private CombatServerClock Clock()
        {
            return CombatServerClock.FromDiagnostics(
                diagnostics,
                movement != null ? movement.MovementSession : null);
        }
    }
}
