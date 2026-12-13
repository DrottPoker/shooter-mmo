using System.Collections.Generic;
using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // Health bars over the damaged players in view, the character's own included. Mobs show
    // their health on their nameplates instead, see WorldNameplates. The bars are placed every
    // frame, so the bar of a regenerating player rises with the clock and goes once the player is
    // whole again, without a new state.
    internal sealed class WorldHealthBars
    {
        private const int MaximumHealthBars = 32;
        private const float HealthBarRange = 60f;
        private const float HealthBarLift = 0.35f;
        private static readonly Vector2 HealthBarSize = new Vector2(72f, 9f);

        private readonly List<ulong> damagedCombatants = new List<ulong>();
        private readonly List<HudMeter> bars = new List<HudMeter>();
        private readonly RectTransform layer;

        public WorldHealthBars(RectTransform worldLayer)
        {
            layer = worldLayer;
        }

        public int VisibleCount
        {
            get
            {
                var count = 0;
                for (var index = 0; index < bars.Count; index++)
                {
                    count += bars[index].Track.gameObject.activeSelf ? 1 : 0;
                }

                return count;
            }
        }

        // The combatants whose state arrived damaged. Regeneration only raises the health between
        // states, so no other combatant can need a bar before its next state arrives.
        public void OnCombatStateChanged(CombatClientState state)
        {
            damagedCombatants.Clear();
            if (state == null)
            {
                return;
            }

            var combatants = state.Combatants;
            for (var index = 0; index < combatants.Count; index++)
            {
                var combatant = combatants[index];
                if (CombatHudPresentation.ShowsHealthBar(combatant.Health, combatant.MaximumHealth, combatant.LifeState))
                {
                    damagedCombatants.Add(combatant.EntityId);
                }
            }
        }

        public void Update(
            RealtimeOwnerCombatState owner,
            CombatClientState state,
            CombatantViewLocator views,
            CombatServerClock clock)
        {
            var playerCamera = views.PlayerCamera;
            var used = 0;
            if (playerCamera != null)
            {
                var ownerId = views.ControlledEntityId;
                if (CombatHudPresentation.ShowsHealthBar(owner.Health, owner.MaximumHealth, owner.LifeState))
                {
                    used = Place(views, playerCamera, ownerId, owner.Health, owner.MaximumHealth, used);
                }

                for (var index = 0; index < damagedCombatants.Count && used < MaximumHealthBars; index++)
                {
                    var entityId = damagedCombatants[index];
                    if (entityId == ownerId
                        || views.IsMob(entityId)
                        || !state.TryGetCombatant(entityId, out var combatant))
                    {
                        continue;
                    }

                    var health = state.HealthAt(combatant, clock);
                    if (CombatHudPresentation.ShowsHealthBar(health, combatant.MaximumHealth, combatant.LifeState))
                    {
                        used = Place(views, playerCamera, entityId, health, combatant.MaximumHealth, used);
                    }
                }
            }

            HideFrom(used);
        }

        public void Hide()
        {
            HideFrom(0);
        }

        private int Place(
            CombatantViewLocator views,
            Camera playerCamera,
            ulong entityId,
            int health,
            int maximumHealth,
            int used)
        {
            if (!views.TryGetView(entityId, out var view)
                || (view.Position - playerCamera.transform.position).sqrMagnitude
                    > HealthBarRange * HealthBarRange
                || !HudWorldProjection.TryProject(layer, playerCamera, view.Top + (Vector3.up * HealthBarLift), out var local))
            {
                return used;
            }

            if (used == bars.Count)
            {
                bars.Add(Create());
            }

            var bar = bars[used];
            bar.Track.gameObject.SetActive(true);
            bar.Track.anchoredPosition = local;
            var fraction = CombatHudPresentation.HealthFraction(health, maximumHealth);
            bar.Set(fraction, CombatHudPresentation.HealthColor(fraction));
            return used + 1;
        }

        private void HideFrom(int firstHidden)
        {
            for (var index = firstHidden; index < bars.Count; index++)
            {
                if (bars[index].Track.gameObject.activeSelf)
                {
                    bars[index].Track.gameObject.SetActive(false);
                }
            }
        }

        private HudMeter Create()
        {
            var root = UiFactory.Create("WorldHealthBar", layer);
            root.anchorMin = new Vector2(0.5f, 0.5f);
            root.anchorMax = new Vector2(0.5f, 0.5f);
            root.pivot = new Vector2(0.5f, 0f);
            root.sizeDelta = HealthBarSize;
            // Bars stay behind damage numbers.
            root.SetAsFirstSibling();
            return HudMeter.Create(root);
        }
    }
}
