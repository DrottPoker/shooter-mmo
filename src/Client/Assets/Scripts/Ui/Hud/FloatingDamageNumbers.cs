using System.Collections.Generic;
using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Text;
using TMPro;
using UnityEngine;

namespace Mmorpg.Client.Ui
{
    // Damage numbers that rise from every hit in view and fade: a critical hit's number is larger,
    // and a block or a dodge shows its word. A heal that restored health rises as a green number
    // with a plus sign. A Mob's numbers rise from above its nameplate, at the
    // nameplate's size, so they never cover its health. A projectile's hit on a target that left
    // the view meanwhile, such as through an opening, shows where the target was last seen. The
    // texts are pooled TextMesh Pro world labels, like the nameplates.
    internal sealed class FloatingDamageNumbers
    {
        private const int MaximumDamageNumbers = 24;
        private const float DamageNumberSeconds = 1.1f;
        private const float DamageNumberFontSize = 26f;
        private const float DamageNumberRise = 56f;

        // The targets of projectiles that are remembered, for longer than any flight, and how near
        // the player a remembered place still shows a hit, so none shows from a place it left.
        private const int MaximumAimedTargets = 32;
        private const float AimedTargetSeconds = 5f;
        private const float AimedTargetRange = 64f;

        private readonly List<AimedTarget> aimedTargets = new List<AimedTarget>();
        private readonly List<DamageNumber> numbers = new List<DamageNumber>();
        private readonly Stack<TextMeshProUGUI> idleTexts = new Stack<TextMeshProUGUI>();
        private readonly RectTransform layer;
        private readonly TextCatalog texts;
#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
        public int CreatedEffects { get; private set; }
        public ulong TrackedSource { get; set; }
        public string VisibleHit { get; private set; }
#endif

        public FloatingDamageNumbers(RectTransform worldLayer, TextCatalog uiTexts)
        {
            layer = worldLayer;
            texts = uiTexts;
        }

        public int Count
        {
            get { return numbers.Count; }
        }

        public void OnEventsReceived(RealtimeCombatEventBatch batch, CombatantViewLocator views)
        {
            if (views == null || batch.Events == null)
            {
                return;
            }

            for (var index = 0; index < batch.Events.Length; index++)
            {
                var combatEvent = batch.Events[index];
                if (CombatProjectileRules.IsProjectile(combatEvent, batch.ServerTick))
                {
                    Remember(combatEvent.TargetEntityId, views);
                }

                var look = CombatHudPresentation.RisingNumber(combatEvent, texts);
                if (look == null || !TryFindAnchor(combatEvent.TargetEntityId, views, out var top))
                {
                    continue;
                }

                Show(combatEvent.TargetEntityId, top, views.IsMob(combatEvent.TargetEntityId), look.Value);
#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
                if (TrackedSource != 0 && combatEvent.SourceEntityId == TrackedSource && combatEvent.Damage > 0)
                {
                    var number = numbers[numbers.Count - 1];
                    number.Key = BenchmarkPacketTrace.DamageKey(combatEvent);
                    numbers[numbers.Count - 1] = number;
                }
#endif
            }
        }

        public void Update(CombatantViewLocator views, float now)
        {
            FollowAimedTargets(views, now);
            var playerCamera = views.PlayerCamera;
            var player = views.LocalPlayer;
#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
            string visibleHit = null;
#endif
            for (var index = numbers.Count - 1; index >= 0; index--)
            {
                var number = numbers[index];
                var age = now - number.StartedAt;
                if (age >= DamageNumberSeconds || number.Text == null)
                {
                    numbers.RemoveAt(index);
                    Release(number.Text);
                    continue;
                }

                if (views.TryGetView(number.TargetEntityId, out var view))
                {
                    number.Anchor = view.Top;
                    number.NameplateScale = player != null
                        ? NameplatePresentation.MobNameplateScale(
                            Vector3.Distance(view.Position, player.transform.position))
                        : 1f;
                    numbers[index] = number;
                }

                var anchor = number.OverNameplate
                    ? number.Anchor + (Vector3.up * WorldNameplates.AnchorLift)
                    : number.Anchor;
                if (playerCamera == null || !HudWorldProjection.TryProject(layer, playerCamera, anchor, out var local))
                {
                    number.Text.gameObject.SetActive(false);
                    continue;
                }

                var progress = age / DamageNumberSeconds;
                var start = number.OverNameplate ? WorldNameplates.Height * number.NameplateScale : 0f;
                number.Text.gameObject.SetActive(true);
#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
                if (number.Key != null && number.Text.gameObject.activeInHierarchy)
                {
                    // The loop runs from the newest number, so the oldest one wins.
                    visibleHit = number.Key;
                }
#endif
                number.Text.rectTransform.anchoredPosition = local + new Vector2(0f, start + (DamageNumberRise * progress));
                var color = number.Color;
                color.a = 1f - (progress * progress);
                number.Text.color = color;
            }
#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
            VisibleHit ??= visibleHit;
#endif
        }

        public void Hide()
        {
            for (var index = 0; index < numbers.Count; index++)
            {
                Release(numbers[index].Text);
            }

            numbers.Clear();
            aimedTargets.Clear();
        }

        private void Remember(ulong targetEntityId, CombatantViewLocator views)
        {
            if (!views.TryGetView(targetEntityId, out var view))
            {
                return;
            }

            var known = IndexOfAimedTarget(targetEntityId);
            if (known >= 0 || aimedTargets.Count >= MaximumAimedTargets)
            {
                aimedTargets.RemoveAt(Mathf.Max(0, known));
            }

            aimedTargets.Add(new AimedTarget(targetEntityId, view.Top, Time.unscaledTime));
        }

        private int IndexOfAimedTarget(ulong entityId)
        {
            for (var index = 0; index < aimedTargets.Count; index++)
            {
                if (aimedTargets[index].EntityId == entityId)
                {
                    return index;
                }
            }

            return -1;
        }

        private void FollowAimedTargets(CombatantViewLocator views, float now)
        {
            for (var index = aimedTargets.Count - 1; index >= 0; index--)
            {
                var aimed = aimedTargets[index];
                if (now - aimed.ReleasedAt > AimedTargetSeconds)
                {
                    aimedTargets.RemoveAt(index);
                }
                else if (views.TryGetView(aimed.EntityId, out var view))
                {
                    aimedTargets[index] = new AimedTarget(aimed.EntityId, view.Top, aimed.ReleasedAt);
                }
            }
        }

        // The top of the target, or where the target of a projectile was when it left the view. One
        // that the building cutaway conceals is still there and shows no number.
        private bool TryFindAnchor(ulong targetEntityId, CombatantViewLocator views, out Vector3 top)
        {
            if (views.TryGetView(targetEntityId, out var view))
            {
                top = view.Top;
                return true;
            }

            top = Vector3.zero;
            var player = views.LocalPlayer;
            var index = IndexOfAimedTarget(targetEntityId);
            if (index < 0 || player == null || views.TryGetBodyRoot(targetEntityId, out _))
            {
                return false;
            }

            top = aimedTargets[index].Top;
            return Vector3.Distance(top, player.transform.position) <= AimedTargetRange;
        }

        // The oldest number makes room when too many fly at once.
        private void Show(ulong targetEntityId, Vector3 anchor, bool overNameplate, DamageNumberLook look)
        {
#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
            CreatedEffects++;
#endif
            if (numbers.Count >= MaximumDamageNumbers)
            {
                var oldest = numbers[0];
                numbers.RemoveAt(0);
                Release(oldest.Text);
            }

            TextMeshProUGUI text = null;
            while (text == null && idleTexts.Count > 0)
            {
                text = idleTexts.Pop();
            }

            if (text == null)
            {
                text = Create();
            }

            text.text = look.Text;
            text.color = look.Color;
            text.fontSize = DamageNumberFontSize * look.Scale;
            text.gameObject.SetActive(false);
            numbers.Add(new DamageNumber(text, targetEntityId, anchor, overNameplate, look.Color, Time.unscaledTime));
        }

        private void Release(TextMeshProUGUI text)
        {
            if (text == null)
            {
                return;
            }

            text.gameObject.SetActive(false);
            idleTexts.Push(text);
        }

        private TextMeshProUGUI Create()
        {
            var text = WorldLabels.Create(
                layer,
                "DamageNumber",
                DamageNumberFontSize,
                HorizontalAlignmentOptions.Center,
                VerticalAlignmentOptions.Middle,
                CombatHudPresentation.NormalDamageColor);
            var rect = text.rectTransform;
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0f);
            rect.sizeDelta = new Vector2(120f, 34f);
            text.gameObject.SetActive(false);
            return text;
        }

        // The target of a projectile that was released, and where its top was last seen.
        private readonly struct AimedTarget
        {
            public AimedTarget(ulong entityId, Vector3 top, float releasedAt)
            {
                EntityId = entityId;
                Top = top;
                ReleasedAt = releasedAt;
            }

            public ulong EntityId { get; }

            public Vector3 Top { get; }

            public float ReleasedAt { get; }
        }

        private struct DamageNumber
        {
#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
            public string Key;
#endif
            public DamageNumber(
                TextMeshProUGUI text,
                ulong targetEntityId,
                Vector3 anchor,
                bool overNameplate,
                Color color,
                float startedAt)
            {
#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
                Key = null;
#endif
                Text = text;
                TargetEntityId = targetEntityId;
                Anchor = anchor;
                OverNameplate = overNameplate;
                Color = color;
                StartedAt = startedAt;
                NameplateScale = 1f;
            }

            public TextMeshProUGUI Text { get; }

            public ulong TargetEntityId { get; }

            public Vector3 Anchor { get; set; }

            // Whether the target was a Mob at the hit. The number of the hit that killed it keeps
            // its place after the Mob is gone.
            public bool OverNameplate { get; }

            // The size of the target's nameplate, which the number rises from.
            public float NameplateScale { get; set; }

            public Color Color { get; }

            public float StartedAt { get; }
        }
    }
}
