using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Mmorpg.Client.Ui
{
    // The dim over the screen while the character is dead, with the respawn countdown. It is a
    // canvas of its own above every window and dialog, so an open inventory or corpse view never
    // hides a death and its countdown, and it takes no raycast.
    internal sealed class DeathOverlay
    {
        private readonly TextCatalog texts;
        private TextMeshProUGUI countdown;
        private int shownSeconds = int.MinValue;

        private DeathOverlay(TextCatalog uiTexts)
        {
            texts = uiTexts;
        }

        public GameObject Root { get; private set; }

        public bool IsVisible
        {
            get { return Root != null && Root.activeSelf; }
        }

        public string CountdownText
        {
            get { return countdown != null ? countdown.text : string.Empty; }
        }

        public static DeathOverlay Create(Transform parent, string name, TextCatalog texts)
        {
            var overlay = new DeathOverlay(texts);
            var root = UiFactory.Create(name, parent);
            overlay.Root = root.gameObject;
            UiCanvas.AddNested(overlay.Root, UiLayers.SortingOrder(UiLayer.DeathOverlay), false);
            UiFactory.Fill(root);
            var dim = overlay.Root.AddComponent<Image>();
            dim.color = new Color(0.08f, 0f, 0f, 0.55f);
            dim.raycastTarget = false;

            var title = TemporaryUiKit.AddText(
                UiFactory.Create("Title", root).gameObject,
                texts.Get("ui/combat/you-died"),
                54,
                FontStyles.Bold,
                TextAlignmentOptions.Center,
                TemporaryUiKit.DangerColor);
            UiFactory.Stretch(title.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0f, 10f), new Vector2(0f, 80f));
            title.fontSharedMaterial = WorldLabels.OutlinedMaterial;

            overlay.countdown = TemporaryUiKit.AddText(
                UiFactory.Create("Countdown", root).gameObject,
                string.Empty,
                26,
                FontStyles.Bold,
                TextAlignmentOptions.Center,
                TemporaryUiKit.TextPrimary);
            UiFactory.Stretch(overlay.countdown.rectTransform, new Vector2(0f, 0.5f), new Vector2(1f, 0.5f), new Vector2(0f, -50f), Vector2.zero);
            overlay.countdown.fontSharedMaterial = WorldLabels.OutlinedMaterial;
            overlay.Root.SetActive(false);
            return overlay;
        }

        public void Update(RealtimeOwnerCombatState owner, CombatServerClock clock)
        {
            var dead = owner != null && owner.LifeState == RealtimeCombatLifeState.Dead;
            if (Root.activeSelf != dead)
            {
                Root.SetActive(dead);
            }

            if (!dead)
            {
                shownSeconds = int.MinValue;
                return;
            }

            // The text changes only with the whole second it shows.
            var seconds = clock.IsKnown
                ? Mathf.CeilToInt(Mathf.Max(0f, clock.SecondsUntil(owner.RespawnTick)))
                : -1;
            if (seconds == shownSeconds)
            {
                return;
            }

            shownSeconds = seconds;
            countdown.text = CombatHudPresentation.RespawnCountdownText(
                clock.IsKnown,
                clock.SecondsUntil(owner.RespawnTick),
                texts);
        }

        public void Hide()
        {
            if (Root.activeSelf)
            {
                Root.SetActive(false);
            }

            shownSeconds = int.MinValue;
        }
    }
}
