using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Editor.Ui;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Ui;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // What the combat HUD shows: the message line's texts for every refusal and its fade, the
    // ability tooltip's numbers, how a slot draws each state, the HUD before a join, and the
    // layout of the frames, the bar, the message line, the experience bar, and the interaction
    // panel at the screen sizes the client supports.
    public sealed class CombatHudTests
    {
        private const string FireBolt = "ability.fire_bolt";
        private const string HeavyStrike = "ability.heavy_strike";
        private const string Mend = "ability.mend";

        private static readonly MainHandWeapon Sword = new MainHandWeapon("blade", "melee", 6, 12, 1.5f);
        private static readonly MainHandWeapon Bow = new MainHandWeapon("bow", "ranged", 10, 18, 10f);
        private static readonly MainHandWeapon Staff = new MainHandWeapon("staff", "magic", 4, 8, 8f);

        private TextCatalog texts;
        private ClientAbilityCatalog catalog;

        [OneTimeSetUp]
        public void LoadCatalog()
        {
            texts = FixtureTexts.CombatHud();
            catalog = AbilityBarTests.Load(texts);
        }

        // Every refusal of an ability or an attack that a player can meet has its own sentence,
        // and none shows its code.
        [Test]
        public void EveryAbilityAndCombatRefusalHasItsOwnText()
        {
            var generic = texts.Get("ui/combat/failed");
            Assert.That(generic, Is.EqualTo("That did not work."));
            var codes = Codes(typeof(RealtimeAbilityErrorCodes))
                .Concat(Codes(typeof(RealtimeCombatErrorCodes)))
                .Where(code => code != RealtimeCombatErrorCodes.IntentInvalid)
                .ToArray();
            Assert.That(codes, Has.Length.EqualTo(18));
            foreach (var code in codes)
            {
                var text = HudMessageLine.TextFor(texts, code, "diagnostic", null);
                Assert.That(text, Is.Not.Empty, code);
                Assert.That(text, Is.Not.EqualTo(generic), code);
                Assert.That(text, Does.Not.Contain(code), code);
                Assert.That(text, Does.Not.Contain("{"), code);
            }

            Assert.That(HudMessageLine.TextFor(texts, RealtimeAbilityErrorCodes.OutOfRange, null, null), Is.EqualTo("Out of range."));
            Assert.That(HudMessageLine.TextFor(texts, RealtimeAbilityErrorCodes.NotEnoughMana, null, null), Is.EqualTo("Not enough mana."));
            Assert.That(HudMessageLine.TextFor(texts, RealtimeAbilityErrorCodes.OnCooldown, null, null), Is.EqualTo("Not ready yet."));
            Assert.That(HudMessageLine.TextFor(texts, RealtimeAbilityErrorCodes.Moving, null, null), Is.EqualTo("You must stand still."));
        }

        // A weapon requirement names the weapon that the ability needs; a code without a text,
        // or none at all, shows the plain failure and never the code.
        [Test]
        public void TheMessageLineNamesTheWeaponAndNeverShowsACode()
        {
            Assert.That(
                HudMessageLine.TextFor(texts, RealtimeAbilityErrorCodes.WeaponRequired, null, Ability(HeavyStrike)),
                Is.EqualTo("You need a melee weapon."));
            Assert.That(
                HudMessageLine.TextFor(texts, RealtimeAbilityErrorCodes.WeaponRequired, null, Ability(FireBolt)),
                Is.EqualTo("You need a magic weapon."));
            var ranged = new AbilityDefinition
            {
                Id = "ability.aimed_shot",
                WeaponRequirement = new AbilityWeaponRequirementDefinition { CombatStyle = "ranged", WeaponFamilies = new string[0] }
            };
            Assert.That(
                HudMessageLine.TextFor(texts, RealtimeAbilityErrorCodes.WeaponRequired, null, ranged),
                Is.EqualTo("You need a ranged weapon."));
            Assert.That(
                HudMessageLine.TextFor(texts, RealtimeAbilityErrorCodes.WeaponRequired, null, Ability(Mend)),
                Is.EqualTo("You need another weapon for that."));

            foreach (var code in new[] { RealtimeCombatErrorCodes.IntentInvalid, "combat_unavailable", "ability_something_new", null })
            {
                Assert.That(HudMessageLine.TextFor(texts, code, "diagnostic", null), Is.EqualTo("That did not work."), code);
            }
        }

        // The line shows the newest refusal, holds it, then fades it out.
        [Test]
        public void TheMessageLineHoldsThenFades()
        {
            Assert.That(HudMessageLine.Alpha(-0.1f), Is.Zero);
            Assert.That(HudMessageLine.Alpha(0f), Is.EqualTo(1f));
            Assert.That(HudMessageLine.Alpha(HudMessageLine.VisibleSeconds), Is.EqualTo(1f));
            Assert.That(HudMessageLine.Alpha(HudMessageLine.VisibleSeconds + (HudMessageLine.FadeSeconds * 0.5f)), Is.EqualTo(0.5f).Within(1e-5f));
            Assert.That(HudMessageLine.Alpha(HudMessageLine.VisibleSeconds + HudMessageLine.FadeSeconds), Is.Zero);

            var theme = ScriptableObject.CreateInstance<UiTheme>();
            var host = new GameObject("Line", typeof(RectTransform));
            try
            {
                var line = HudMessageLine.Create(theme, host.transform, 100f, 640f);
                Assert.That(line.IsVisible, Is.False);
                line.Show("Out of range.", 10f);
                Assert.That((line.IsVisible, line.Text), Is.EqualTo((true, "Out of range.")));
                line.Show("Not enough mana.", 11f);
                Assert.That(line.Text, Is.EqualTo("Not enough mana."));
                line.Update(11f + HudMessageLine.VisibleSeconds + 0.1f);
                Assert.That(line.IsVisible, Is.True, "Fading.");
                line.Update(11f + HudMessageLine.VisibleSeconds + HudMessageLine.FadeSeconds);
                Assert.That(line.IsVisible, Is.False);
                line.Show("Out of range.", 20f);
                line.Hide();
                Assert.That(line.IsVisible, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(theme);
            }
        }

        // The tooltip's amounts are the worker's own formula over the weapon's damage range and
        // the character's stat, and the formula in words without them.
        [Test]
        public void TheTooltipNumbersComeFromTheWorkersFormula()
        {
            var stats = Stats(("melee_power", 20), ("magic_power", 25), ("healing_power", 10));
            var strike = Ability(HeavyStrike);
            var expected = AbilityAmounts.Range(strike.Effects[0].Amount, Sword.MinimumDamage, Sword.MaximumDamage, 20);
            Assert.That((expected.Minimum, expected.Maximum), Is.EqualTo((17L, 26L)));
            Assert.That(
                AbilityTooltip.Text(catalog, strike, new AbilityTooltip.Inputs(true, Sword, stats), null),
                Is.EqualTo("<b>Heavy Strike</b>\nNo cost\n1.5 m range\nInstant\n12 s cooldown\n\n"
                    + "A slow, heavy blow with your weapon.\nDeals 17 to 26 damage"));
            Assert.That(
                AbilityTooltip.Text(catalog, Ability(FireBolt), new AbilityTooltip.Inputs(true, Staff, stats), null),
                Is.EqualTo("<b>Fire Bolt</b>\n12 Mana\n10 m range\n2 s cast\n8 s cooldown\n\n"
                    + "Hurls a bolt of fire at your target.\nDeals 50 damage"));
            Assert.That(
                AbilityTooltip.EffectText(Ability(Mend), Ability(Mend).Effects[0], new AbilityTooltip.Inputs(false, default(MainHandWeapon), stats), texts),
                Is.EqualTo("Heals 35"));

            // Without a weapon or a stat sheet the tooltip names the formula and the weapon range.
            Assert.That(
                AbilityTooltip.Text(catalog, strike, new AbilityTooltip.Inputs(false, default(MainHandWeapon), stats), null),
                Is.EqualTo("<b>Heavy Strike</b>\nNo cost\nWeapon range\nInstant\n12 s cooldown\n\n"
                    + "A slow, heavy blow with your weapon.\nDeals 150% of weapon damage + 40% of Melee Power"));
            Assert.That(
                AbilityTooltip.EffectText(Ability(Mend), Ability(Mend).Effects[0], new AbilityTooltip.Inputs(false, default(MainHandWeapon), null), texts),
                Is.EqualTo("Heals 25 + 100% of Healing Power"));
            Assert.That(
                AbilityTooltip.EffectText(strike, strike.Effects[0], new AbilityTooltip.Inputs(true, Sword, Stats(("magic_power", 5))), texts),
                Is.EqualTo("Deals 150% of weapon damage + 40% of Melee Power"),
                "A stat the sheet lacks is unknown.");

            // A Ranged ability adds the arrow's roll, which the client does not resolve.
            var aimed = new AbilityDefinition
            {
                Id = "ability.aimed_shot",
                CombatStyle = "ranged",
                Effects = new[]
                {
                    new AbilityEffectDefinition
                    {
                        Kind = AbilityEffectKindIds.Damage,
                        Amount = new AbilityAmountDefinition { Base = 5, WeaponPercent = 120, Stat = string.Empty }
                    }
                }
            };
            Assert.That(
                AbilityTooltip.EffectText(aimed, aimed.Effects[0], new AbilityTooltip.Inputs(true, Bow, stats), texts),
                Is.EqualTo("Deals 5 + 120% of weapon damage"));

            // The theme mutes the description.
            var theme = ScriptableObject.CreateInstance<UiTheme>();
            try
            {
                Assert.That(
                    AbilityTooltip.Text(catalog, strike, new AbilityTooltip.Inputs(true, Sword, stats), theme),
                    Does.Contain("<color=" + UiFactory.ColorTag(theme.MutedTextColor) + ">A slow, heavy blow with your weapon.</color>"));
            }
            finally
            {
                Object.DestroyImmediate(theme);
            }

            Assert.That(AbilityTooltip.Text(catalog, null, default(AbilityTooltip.Inputs), null), Is.Empty);
        }

        // The tooltip is built again only when the weapon or the stat sheet changed.
        [Test]
        public void TheTooltipInputsChangeWithTheWeaponAndTheSheet()
        {
            var stats = Stats(("melee_power", 20));
            var inputs = new AbilityTooltip.Inputs(true, Sword, stats);
            Assert.That(inputs.Equals(new AbilityTooltip.Inputs(true, Sword, stats)), Is.True);
            Assert.That(inputs.Equals(new AbilityTooltip.Inputs(true, Bow, stats)), Is.False);
            Assert.That(inputs.Equals(new AbilityTooltip.Inputs(false, Sword, stats)), Is.False);
            Assert.That(inputs.Equals(new AbilityTooltip.Inputs(true, Sword, Stats(("melee_power", 20)))), Is.False);
        }

        [Test]
        public void TheSlotLabelsAndColorsFollowTheAbilityAndItsState()
        {
            Assert.That(AbilityBarPresentation.Initials("Fire Bolt"), Is.EqualTo("FB"));
            Assert.That(AbilityBarPresentation.Initials("Mend"), Is.EqualTo("ME"));
            Assert.That(AbilityBarPresentation.Initials("Half-Moon Slash"), Is.EqualTo("HM"));
            Assert.That(AbilityBarPresentation.Initials(" "), Is.Empty);
            Assert.That(AbilityBarPresentation.StyleColor("melee"), Is.EqualTo(AbilityBarPresentation.MeleeColor));
            Assert.That(AbilityBarPresentation.StyleColor("ranged"), Is.EqualTo(AbilityBarPresentation.RangedColor));
            Assert.That(AbilityBarPresentation.StyleColor("magic"), Is.EqualTo(AbilityBarPresentation.MagicColor));
            Assert.That(AbilityBarPresentation.StyleColor("none"), Is.EqualTo(AbilityBarPresentation.OtherColor));

            // One decimal below three seconds, whole seconds rounded up above.
            Assert.That(AbilityBarPresentation.CooldownText(2.94f), Is.EqualTo("3.0"));
            Assert.That(AbilityBarPresentation.CooldownText(2.4f), Is.EqualTo("2.4"));
            Assert.That(AbilityBarPresentation.CooldownText(0.01f), Is.EqualTo("0.1"));
            Assert.That(AbilityBarPresentation.CooldownText(3f), Is.EqualTo("3"));
            Assert.That(AbilityBarPresentation.CooldownText(7.2f), Is.EqualTo("8"));
            Assert.That(AbilityBarPresentation.CooldownText(0f), Is.Empty);
            Assert.That(AbilityBarPresentation.CooldownText(2.4f), Is.SameAs(AbilityBarPresentation.CooldownText(2.4f)));

            var danger = Color.red;
            Assert.That(AbilityBarPresentation.EdgeColor(AbilitySlotStatus.OutOfRange, danger), Is.EqualTo(danger));
            Assert.That(AbilityBarPresentation.EdgeColor(AbilitySlotStatus.NoTarget, danger), Is.EqualTo(danger));
            Assert.That(AbilityBarPresentation.EdgeColor(AbilitySlotStatus.WrongTarget, danger), Is.EqualTo(danger));
            Assert.That(AbilityBarPresentation.EdgeColor(AbilitySlotStatus.NoMana, danger), Is.EqualTo(AbilityBarPresentation.NoManaEdgeColor));
            Assert.That(AbilityBarPresentation.EdgeColor(AbilitySlotStatus.Ready, danger), Is.EqualTo(Color.clear));
            Assert.That(AbilityBarPresentation.FlashAlpha(0f), Is.EqualTo(1f));
            Assert.That(AbilityBarPresentation.FlashAlpha(AbilityBarPresentation.FlashSeconds), Is.Zero);
        }

        // A slot draws each state: the sweep with seconds on a cooldown, the sweep alone on the
        // global cooldown, a blue edge and dim tile without mana, a red edge without reach, a dim
        // tile when unavailable, an empty frame, and a flash after a use.
        [Test]
        public void ASlotDrawsEveryState()
        {
            var theme = ScriptableObject.CreateInstance<UiTheme>();
            var sprite = AbilityBarView.CreateSweepSprite();
            var host = new GameObject("Slots", typeof(RectTransform));
            try
            {
                var slot = AbilitySlotView.Create(theme, host.transform, 9, sprite);
                Assert.That(slot.KeyLabel, Is.EqualTo("0"));
                Assert.That((slot.Status, slot.Initials), Is.EqualTo((AbilitySlotStatus.Empty, string.Empty)));

                slot.SetAbility("HS", AbilityBarPresentation.MeleeColor);
                Assert.That((slot.Status, slot.Initials, slot.IsDimmed), Is.EqualTo((AbilitySlotStatus.Ready, "HS", false)));
                Assert.That(slot.EdgeColor, Is.EqualTo(Color.clear));

                slot.ApplyState(new AbilitySlotState(AbilitySlotStatus.OnCooldown, 2.44f, 0.2f));
                Assert.That((slot.SecondsText, slot.SweepFraction), Is.EqualTo(("2.5", 0.2f)));
                slot.ApplyState(new AbilitySlotState(AbilitySlotStatus.OnCooldown, 9.5f, 0.8f));
                Assert.That((slot.SecondsText, slot.SweepFraction), Is.EqualTo(("10", 0.8f)));
                var tenSeconds = slot.SecondsText;
                slot.ApplyState(new AbilitySlotState(AbilitySlotStatus.OnCooldown, 9.1f, 0.76f));
                Assert.That(slot.SecondsText, Is.SameAs(tenSeconds), "A whole second keeps its text.");

                slot.ApplyState(new AbilitySlotState(AbilitySlotStatus.GlobalCooldown, 0f, 0.5f));
                Assert.That((slot.SecondsText, slot.SweepFraction), Is.EqualTo((string.Empty, 0.5f)));

                slot.ApplyState(AbilitySlotState.Of(AbilitySlotStatus.NoMana));
                Assert.That((slot.EdgeColor, slot.IsDimmed, slot.SweepFraction), Is.EqualTo((AbilityBarPresentation.NoManaEdgeColor, true, 0f)));

                foreach (var status in new[] { AbilitySlotStatus.OutOfRange, AbilitySlotStatus.NoTarget, AbilitySlotStatus.WrongTarget })
                {
                    slot.ApplyState(AbilitySlotState.Of(status));
                    Assert.That((slot.EdgeColor, slot.IsDimmed), Is.EqualTo((theme.DangerColor, false)), status.ToString());
                }

                slot.ApplyState(AbilitySlotState.Of(AbilitySlotStatus.Unavailable));
                Assert.That((slot.EdgeColor, slot.IsDimmed), Is.EqualTo((Color.clear, true)));

                slot.Flash(5f);
                slot.UpdateFlash(5.1f);
                Assert.That(slot.IsFlashing, Is.True);
                slot.UpdateFlash(5f + AbilityBarPresentation.FlashSeconds);
                Assert.That(slot.IsFlashing, Is.False);

                // A running cooldown that changes its seconds and sweep each frame allocates nothing.
                Assert.That(
                    ManagedAllocations.Of(() =>
                    {
                        for (var step = 0; step < 20; step++)
                        {
                            slot.ApplyState(new AbilitySlotState(AbilitySlotStatus.OnCooldown, 2.9f - (step * 0.1f), 1f - (step * 0.05f)));
                            slot.UpdateFlash(10f + step);
                        }
                    }),
                    Is.Zero);

                slot.SetAbility(null, default(Color));
                Assert.That((slot.Status, slot.Initials, slot.SecondsText), Is.EqualTo((AbilitySlotStatus.Empty, string.Empty, string.Empty)));
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(sprite);
                Object.DestroyImmediate(theme);
            }
        }

        // Before a join the HUD shows nothing; its bar already holds the development abilities,
        // and only the ten slots take the pointer.
        [Test]
        public void TheHudHidesBeforeAJoinAndOnlyItsSlotsTakeThePointer()
        {
            var theme = ScriptableObject.CreateInstance<UiTheme>();
            var host = new GameObject("CombatHud");
            Sprite sprite = null;
            try
            {
                var hud = host.AddComponent<CombatHud>();
                hud.Initialize(theme, null, null, null, catalog, null, null, null, null, null, null, null, null, null, texts);
                hud.Begin();
                sprite = hud.Bar.SweepSprite;

                Assert.That(hud.IsPlayerFrameVisible, Is.False);
                Assert.That(hud.IsTargetFrameVisible, Is.False);
                Assert.That(hud.IsAbilityBarVisible, Is.False);
                Assert.That(hud.IsDeathOverlayVisible, Is.False);
                Assert.That(hud.MessageText, Is.Empty);
                Assert.That(
                    Enumerable.Range(0, AbilityBar.SlotCount).Select(index => hud.Bar[index].Initials),
                    Is.EqualTo(new[] { "FB", "HS", "ME", "", "", "", "", "", "", "" }));
                Assert.That(hud.SlotState(0).Status, Is.EqualTo(AbilitySlotStatus.Empty), "Nothing is evaluated before a join.");
                var raycastTargets = host.GetComponentsInChildren<UnityEngine.UI.Graphic>(true).Where(graphic => graphic.raycastTarget).ToArray();
                Assert.That(raycastTargets, Has.Length.EqualTo(AbilityBar.SlotCount));
                Assert.That(raycastTargets.Select(graphic => graphic.GetComponent<AbilitySlotView>()), Has.None.Null);
                Assert.That(hud.HudCanvas.GetComponent<UnityEngine.UI.GraphicRaycaster>(), Is.Not.Null);
                Assert.That(host.GetComponentsInChildren<Canvas>(true), Has.Length.EqualTo(2), "The HUD canvas and the death overlay.");

                // A press before a join does nothing.
                hud.PressSlot(0);
                Assert.That(hud.MessageText, Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(host);
                DestroySprite(sprite);
                Object.DestroyImmediate(theme);
            }
        }

        // The bar keeps the theme's slot size where it fits and shrinks every slot and gap by
        // the same share on a narrower canvas, centred and inside the margins.
        [Test]
        public void TheBarShrinksToFitANarrowCanvas()
        {
            var theme = AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath);
            var host = new GameObject("Bar", typeof(RectTransform));
            Sprite sprite = null;
            try
            {
                var root = (RectTransform)host.transform;
                root.sizeDelta = new Vector2(1920f, 1080f);
                var bar = AbilityBarView.Create(theme, root, CombatHud.BarBottom);
                sprite = bar.SweepSprite;
                Assert.That(bar.SlotSize, Is.EqualTo(theme.SlotSize));
                Assert.That(bar.Plate.sizeDelta.y, Is.EqualTo(AbilityBarView.Height).Within(0.01f));

                root.sizeDelta = new Vector2(400f, 1080f);
                bar.Fit();
                Assert.That(bar.SlotSize, Is.LessThan(theme.SlotSize));
                Assert.That(bar.Plate.sizeDelta.x, Is.LessThanOrEqualTo(400f - (2f * theme.ScreenMargin) + 0.01f));
                Assert.That(bar.Plate.sizeDelta.y, Is.LessThanOrEqualTo(AbilityBarView.Height));
                var lefts = Enumerable.Range(0, AbilityBar.SlotCount).Select(index => bar[index].Rect.anchoredPosition.x).ToArray();
                Assert.That(lefts, Is.Ordered.Ascending);
                Assert.That(bar[9].Rect.anchoredPosition.x + bar.SlotSize, Is.LessThanOrEqualTo(bar.Plate.sizeDelta.x));
            }
            finally
            {
                Object.DestroyImmediate(host);
                DestroySprite(sprite);
            }
        }

        // The pieces of the HUD that share the screen never overlap and never leave it, from a
        // 4:3 screen to an ultrawide and a 4K one. The canvases scale with the screen at the
        // reference resolution, so each size is laid out on the canvas size it scales to.
        [TestCase(1280, 720)]
        [TestCase(1920, 1080)]
        [TestCase(2560, 1080)]
        [TestCase(3840, 2160)]
        [TestCase(1024, 768)]
        public void TheHudPiecesFitWithoutOverlapAt(int screenWidth, int screenHeight)
        {
            var theme = AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath);
            Assert.That(theme, Is.Not.Null, UiThemeBuilder.ThemePath);
            var canvasSize = CanvasSize(screenWidth, screenHeight);

            // Active, so TextMesh Pro measures the experience bar's texts.
            var host = new GameObject("Hud");
            Sprite sprite = null;
            try
            {
                var hud = host.AddComponent<CombatHud>();
                hud.Initialize(theme, null, null, null, catalog, null, null, null, null, null, null, null, null, null, texts);
                hud.Begin();
                sprite = hud.Bar.SweepSprite;

                var progression = new ProgressionClientState();
                var experience = new GameObject("ExperienceBar");
                experience.transform.SetParent(host.transform, false);
                var experienceBar = experience.AddComponent<ExperienceBar>();
                experienceBar.Initialize(theme, progression, texts);
                experienceBar.Begin();
                progression.Apply(new RealtimeOwnerProgressionChanged(199, 12345678, 13900000, 196, 0, 0, RealtimeProgressionChangeReason.Snapshot));
                Assert.That(experienceBar.IsVisible, Is.True);

                var panels = UiCanvas.Create(host.transform, "Panels", UiLayer.Panels, false);
                var interaction = UiFactory.Create(TemporaryWorldInteractionPanel.PanelName, panels.transform);
                TemporaryWorldInteractionPanel.Place(interaction);
                interaction.sizeDelta = new Vector2(interaction.sizeDelta.x, 220f);

                // Every root canvas spans the scaled canvas size in its own world-space frame.
                var rootCanvases = host.GetComponentsInChildren<Canvas>(true)
                    .Where(canvas => canvas.transform.parent.GetComponentInParent<Canvas>(true) == null)
                    .ToArray();
                Assert.That(rootCanvases, Has.Length.EqualTo(3));
                foreach (var canvas in rootCanvases)
                {
                    canvas.renderMode = RenderMode.WorldSpace;
                    var rect = (RectTransform)canvas.transform;
                    rect.localScale = Vector3.one;
                    rect.pivot = Vector2.zero;
                    rect.anchoredPosition3D = Vector3.zero;
                    rect.sizeDelta = canvasSize;
                }

                hud.Bar.Fit();
                var pieces = new Dictionary<string, Rect>
                {
                    ["player frame"] = CanvasRect(hud.PlayerFrame.Root),
                    ["target frame"] = CanvasRect(hud.TargetFrame.Root),
                    ["ability bar"] = CanvasRect(hud.Bar.Plate),
                    ["message line"] = CanvasRect(hud.MessageLine.Rect),
                    ["experience bar"] = CanvasRect(experience.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == "Plate")),
                    ["interaction panel"] = CanvasRect(interaction)
                };

                var screen = new Rect(Vector2.zero, canvasSize);
                foreach (var piece in pieces)
                {
                    Assert.That(piece.Value.width, Is.GreaterThan(100f), piece.Key);
                    Assert.That(piece.Value.height, Is.GreaterThan(20f), piece.Key);
                    Assert.That(
                        screen.Contains(piece.Value.min) && screen.Contains(piece.Value.max),
                        Is.True,
                        piece.Key + " " + piece.Value + " leaves the canvas " + canvasSize);
                }

                var names = pieces.Keys.ToArray();
                for (var first = 0; first < names.Length; first++)
                {
                    for (var second = first + 1; second < names.Length; second++)
                    {
                        Assert.That(
                            pieces[names[first]].Overlaps(pieces[names[second]]),
                            Is.False,
                            names[first] + " " + pieces[names[first]] + " overlaps " + names[second] + " " + pieces[names[second]]);
                    }
                }

                // The bar keeps the theme's slot size, stands above the experience bar, and the
                // panels at the bottom stand above the message line.
                Assert.That(hud.Bar.SlotSize, Is.EqualTo(theme.SlotSize));
                Assert.That(pieces["ability bar"].yMin, Is.GreaterThanOrEqualTo(pieces["experience bar"].yMax));
                Assert.That(pieces["message line"].yMin, Is.GreaterThanOrEqualTo(pieces["ability bar"].yMax));
                Assert.That(pieces["interaction panel"].yMin, Is.EqualTo(CombatHud.ReservedBottom).Within(0.01f));
                Assert.That(pieces["interaction panel"].yMin, Is.GreaterThanOrEqualTo(pieces["message line"].yMax));
                Assert.That(pieces["player frame"].yMax, Is.EqualTo(canvasSize.y - theme.ScreenMargin).Within(0.01f));
                Assert.That(pieces["target frame"].center.x, Is.EqualTo(canvasSize.x * 0.5f).Within(0.01f));
                Assert.That(pieces["ability bar"].center.x, Is.EqualTo(canvasSize.x * 0.5f).Within(0.01f));
            }
            finally
            {
                Object.DestroyImmediate(host);
                DestroySprite(sprite);
            }
        }

        // The canvas size of a screen, as the CanvasScaler of every HUD canvas computes it: the
        // scale is the reference resolution's, weighted between width and height.
        private static Vector2 CanvasSize(int screenWidth, int screenHeight)
        {
            var reference = UiCanvas.ReferenceResolution;
            var logWidth = Mathf.Log(screenWidth / reference.x, 2f);
            var logHeight = Mathf.Log(screenHeight / reference.y, 2f);
            var scale = Mathf.Pow(2f, Mathf.Lerp(logWidth, logHeight, UiCanvas.MatchWidthOrHeight));
            return new Vector2(screenWidth / scale, screenHeight / scale);
        }

        // The rectangle on its root canvas, whose lower left corner is the origin.
        private static Rect CanvasRect(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            var canvas = rect.GetComponentInParent<Canvas>(true).rootCanvas.transform;
            var min = canvas.InverseTransformPoint(corners[0]);
            var max = canvas.InverseTransformPoint(corners[2]);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        // The bar destroys its sweep sprite when it is destroyed in Play Mode; in an EditMode
        // test the test does.
        private static void DestroySprite(Sprite sprite)
        {
            if (sprite != null)
            {
                Object.DestroyImmediate(sprite);
            }
        }

        private AbilityDefinition Ability(string abilityId)
        {
            Assert.That(catalog.TryGetDefinition(abilityId, out var definition), Is.True, abilityId);
            return definition;
        }

        private static IEnumerable<string> Codes(System.Type codes)
        {
            return codes
                .GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(field => field.IsLiteral && field.FieldType == typeof(string))
                .Select(field => (string)field.GetRawConstantValue());
        }

        private static RealtimeOwnerCharacterStats Stats(params (string StatId, int Value)[] values)
        {
            return new RealtimeOwnerCharacterStats(
                values.Select(value => new RealtimeCharacterStat(value.StatId, value.Value)).ToArray(),
                0);
        }
    }
}
