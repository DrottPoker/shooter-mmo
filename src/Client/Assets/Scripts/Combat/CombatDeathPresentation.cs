using Mmorpg.Client.Gameplay;
using Mmorpg.Client.WorldActors;
using Mmorpg.GameProtocol;
using UnityEngine;

namespace Mmorpg.Client.Combat
{
    // Shows the life state of every player body in view from the combat state: the owner's
    // state for the local player and the combatant states for other players. A body falls
    // when its character dies in view, lies dead at once when it comes into view already
    // dead, and stands again when the character respawns. Each frame tells every body its
    // state, so a body that spawns, or whose state arrives later, catches up by itself. A
    // player without combat state, such as a development bot, never dies. A Mob's creature
    // with clips of its own, such as a wolf, falls when the Mob dies, until its corpse
    // replaces it.
    public sealed class CombatDeathPresentation : MonoBehaviour
    {
        private CombatClientController combatController;
        private CombatantViewLocator views;

        // Called by the composition root before the component is activated.
        public void Initialize(CombatClientController combat, CombatantViewLocator combatantViews)
        {
            Unsubscribe();
            combatController = combat;
            views = combatantViews;
            if (combatController != null)
            {
                combatController.State.EventsReceived += OnEventsReceived;
            }
        }

        private void OnDestroy()
        {
            Unsubscribe();
        }

        private void Unsubscribe()
        {
            if (combatController != null)
            {
                combatController.State.EventsReceived -= OnEventsReceived;
            }
        }

        // A death and a despawn can arrive before the next Update, especially without loot.
        private void OnEventsReceived(RealtimeCombatEventBatch batch)
        {
            if (views == null || batch.Events == null)
            {
                return;
            }

            foreach (var hit in batch.Events)
            {
                if (hit?.Kind == RealtimeCombatEventKind.Died
                    && views.TryGetMob(hit.TargetEntityId, out var mob)
                    && mob.Creature != null)
                {
                    mob.Creature.ShowLifeState(true);
                }
            }
        }

        private void Update()
        {
            if (combatController == null || views == null)
            {
                return;
            }

            var state = combatController.State;
            var player = views.LocalPlayer;
            var localBody = player != null ? player.Body : null;
            if (state.Owner != null && localBody != null && localBody.isActiveAndEnabled)
            {
                localBody.ShowLifeState(state.Owner.LifeState == RealtimeCombatLifeState.Dead, state.Owner.FallsForward);
            }

            foreach (var remote in views.RemotePlayers)
            {
                if (remote == null || !state.TryGetCombatant(remote.NetworkEntityId, out var combatant))
                {
                    continue;
                }

                var body = remote.Body;
                if (body != null && body.isActiveAndEnabled)
                {
                    body.ShowLifeState(combatant.LifeState == RealtimeCombatLifeState.Dead, combatant.FallsForward);
                }
            }

            foreach (var actor in views.WorldActors)
            {
                var creature = actor is MobView mobView ? mobView.Creature : null;
                if (creature != null
                    && creature.isActiveAndEnabled
                    && state.TryGetCombatant(actor.TargetEntityId, out var mob))
                {
                    creature.ShowLifeState(mob.LifeState == RealtimeCombatLifeState.Dead);
                }
            }
        }
    }
}
