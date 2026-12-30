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
using UnityEngine.UI;

namespace Mmorpg.Client.Tests.EditMode
{
    // What the combat HUD shows: the message line's texts for every refusal and its fade, the
    // ability tooltip's numbers, how a slot draws each state, the HUD before a join, the slots
    // that follow the worker's ability bar, the cast bar and the cast's slot, and the layout of
    // the frames, the bar, the message line, the cast bar, the experience bar, and the
    // interaction panel at the screen sizes the client supports.
    public sealed class CombatHudTests
    {
        private const string FireBolt = "ability.fire_bolt";
        private const string HeavyStrike = "ability.heavy_strike";
        private const string Mend = "ability.mend";

        // The smallest pixel size at which the HUD's short labels stay readable.
        private const float MinimumTextPixels = 12f;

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

        // Every refusal of an ability, an ability bar change, or an attack that a player can meet
        // has its own sentence, and none shows its code. A replaced use shows nothing.
        [Test]
        public void EveryAbilityAndCombatRefusalHasItsOwnText()
        {
            var generic = texts.Get("ui/combat/failed");
            Assert.That(generic, Is.EqualTo("That did not work."));
            var codes = Codes(typeof(RealtimeAbilityErrorCodes))
                .Concat(Codes(typeof(RealtimeAbilityBarErrorCodes)))
                .Concat(Codes(typeof(RealtimeCombatErrorCodes)))
                .Where(code => code != RealtimeCombatErrorCodes.IntentInvalid && code != RealtimeAbilityErrorCodes.Replaced)
                .ToArray();
            Assert.That(codes, Has.Length.EqualTo(24));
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
            Assert.That(HudMessageLine.TextFor(texts, RealtimeAbilityErrorCodes.Casting, null, null), Is.EqualTo("You are already casting."));
        }

        // Every refusal of a potion's use says why in its own words on the message line.
        [Test]
        public void EveryConsumableRefusalHasItsOwnText()
        {
            var generic = texts.Get("ui/combat/failed");
            var codes = Codes(typeof(RealtimeConsumableErrorCodes)).ToArray();
            Assert.That(codes, Has.Length.EqualTo(5));
            foreach (var code in codes)
            {
                var text = HudMessageLine.TextFor(texts, code, "diagnostic", null);
                Assert.That(text, Is.Not.Empty, code);
                Assert.That(text, Is.Not.EqualTo(generic), code);
                Assert.That(text, Does.Not.Contain(code), code);
            }

            Assert.That(HudMessageLine.TextFor(texts, RealtimeConsumableErrorCodes.OnCooldown, null, null), Is.EqualTo("That is not ready yet."));
            Assert.That(HudMessageLine.TextFor(texts, RealtimeConsumableErrorCodes.NoEffect, null, null), Is.EqualTo("That would have no effect."));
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
        // the character's stat, and the formula in words without them. An amount of one number
        // names its parts beside it, damage as a heal; a range of damage names only the range.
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
                    + "Hurls a bolt of fire at your target.\nDeals 50 damage (30 + 80% of Magic Power)"));
            Assert.That(
                AbilityTooltip.EffectText(Ability(FireBolt), Ability(FireBolt).Effects[0], new AbilityTooltip.Inputs(true, Staff, Stats(("magic_power", 40))), texts),
                Is.EqualTo("Deals 62 damage (30 + 80% of Magic Power)"),
                "The fire bolt's shape: its amount with its formula.");
            // A heal names its parts beside its amount, and a friendly ability whom it lands on.
            Assert.That(
                AbilityTooltip.Text(catalog, Ability(Mend), new AbilityTooltip.Inputs(false, default(MainHandWeapon), stats), null),
                Is.EqualTo("<b>Mend</b>\n15 Mana\n10 m range\nOn yourself or a friendly target\n2 s cast\n10 s cooldown\n\n"
                    + "Closes the wounds of a friend, or your own.\nHeals 35 (25 + 100% of Healing Power)"));
            Assert.That(
                AbilityTooltip.EffectText(Ability(Mend), Ability(Mend).Effects[0], new AbilityTooltip.Inputs(true, Sword, Stats(("healing_power", 0))), texts),
                Is.EqualTo("Heals 25 (25 + 100% of Healing Power)"));
            Assert.That(AbilityTooltip.TargetText(strike, texts), Is.Empty, "A hostile ability names no recipients.");

            // Without a weapon or a stat sheet the tooltip names the formula and the weapon range.
            Assert.That(
                AbilityTooltip.Text(catalog, strike, new AbilityTooltip.Inputs(false, default(MainHandWeapon), stats), null),
                Is.EqualTo("<b>Heavy Strike</b>\nNo cost\nWeapon range\nInstant\n12 s cooldown\n\n"
                    + "A slow, heavy blow with your weapon.\nDeals 150% of weapon damage + 40% of Melee Power"));
            Assert.That(
                AbilityTooltip.EffectText(Ability(Mend), Ability(Mend).Effects[0], new AbilityTooltip.Inputs(false, default(MainHandWeapon), null), texts),
                Is.EqualTo("Heals 25 + 100% of Healing Power"));

            // A main hand that does not meet the requirement counts as none: a bow gives Heavy
            // Strike no range and no numbers, since the worker refuses it with a bow.
            Assert.That(
                AbilityTooltip.Text(catalog, strike, new AbilityTooltip.Inputs(true, Bow, stats), null),
                Is.EqualTo("<b>Heavy Strike</b>\nNo cost\nWeapon range\nInstant\n12 s cooldown\n\n"
                    + "A slow, heavy blow with your weapon.\nDeals 150% of weapon damage + 40% of Melee Power"));
            Assert.That(
                AbilityTooltip.EffectText(strike, strike.Effects[0], new AbilityTooltip.Inputs(true, Staff, stats), texts),
                Is.EqualTo("Deals 150% of weapon damage + 40% of Melee Power"));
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

        // A press sends the ability; a hostile ability out of range attacks the target to walk in
        // and waits, but only when that attack was sent; a waiting use is sent once in range and
        // still, and says Out of range when it times out. Every failure reaches the message line.
        [Test]
        public void APressSendsOrWalksInAndEveryOutcomeIsSaid()
        {
            var sent = new List<string>();
            var shown = new List<string>();
            var attackSent = true;
            var sendSucceeds = true;
            var attacks = 0;
            var flow = new AbilityUseFlow(
                () =>
                {
                    attacks++;
                    return attackSent;
                },
                (abilityId, target) =>
                {
                    sent.Add(abilityId);
                    return sendSucceeds;
                },
                shown.Add,
                texts);
            const ulong Wolf = 42;
            var strike = Ability(HeavyStrike);

            // In range, or not hostile: the press sends at once.
            flow.Press(1, strike, AbilitySlotStatus.Ready, Wolf, true, 0f);
            flow.Press(2, Ability(Mend), AbilitySlotStatus.OutOfRange, Wolf, true, 0f);
            Assert.That(sent, Is.EqualTo(new[] { HeavyStrike, Mend }));
            Assert.That((attacks, shown.Count, flow.IsQueued), Is.EqualTo((0, 0, false)));

            // Out of range: the attack walks in and the use waits, then goes once in range and still.
            sent.Clear();
            flow.Press(1, strike, AbilitySlotStatus.OutOfRange, Wolf, true, 10f);
            Assert.That((attacks, flow.IsQueued, flow.QueuedSlotIndex, sent.Count), Is.EqualTo((1, true, 1, 0)));
            flow.Update(Wolf, false, false, true, AbilitySlotStatus.OutOfRange, 11f);
            flow.Update(Wolf, false, false, false, AbilitySlotStatus.Ready, 11.1f);
            flow.Update(Wolf, false, false, false, AbilitySlotStatus.Ready, 11.1f + QueuedAbilityUse.SettleSeconds + 0.01f);
            Assert.That((sent.Single(), flow.IsQueued), Is.EqualTo((HeavyStrike, false)));

            // A waiting use that never reaches the range says so when it times out.
            flow.Press(1, strike, AbilitySlotStatus.OutOfRange, Wolf, true, 20f);
            flow.Update(Wolf, false, false, false, AbilitySlotStatus.OutOfRange, 20f + QueuedAbilityUse.TimeoutSeconds + 0.01f);
            Assert.That((shown.Single(), flow.IsQueued), Is.EqualTo(("Out of range.", false)));

            // An attack that could not be sent keeps nothing waiting and says that it was not sent.
            shown.Clear();
            attackSent = false;
            flow.Press(1, strike, AbilitySlotStatus.OutOfRange, Wolf, true, 30f);
            Assert.That((flow.IsQueued, shown.Single()), Is.EqualTo((false, texts.Get("ui/abilities/not-sent"))));

            // A use that could not be sent says so too; a target change drops a waiting use quietly.
            shown.Clear();
            sendSucceeds = false;
            flow.Press(1, strike, AbilitySlotStatus.Ready, Wolf, true, 40f);
            Assert.That(shown.Single(), Is.EqualTo(texts.Get("ui/abilities/not-sent")));
            shown.Clear();
            attackSent = true;
            flow.Press(1, strike, AbilitySlotStatus.OutOfRange, Wolf, true, 50f);
            flow.Update(Wolf + 1, false, false, true, AbilitySlotStatus.OutOfRange, 50.1f);
            Assert.That((flow.IsQueued, shown.Count), Is.EqualTo((false, 0)));
            Assert.That(texts.Get("ui/abilities/not-sent"), Does.Not.StartWith("["));
        }

        // Pressing the slot of the waiting use again keeps it waiting as it is: it is neither sent
        // before the character stands still nor waits longer. Another target or slot replaces it.
        [Test]
        public void PressingAWaitingSlotAgainKeepsItsUse()
        {
            var sent = new List<(string AbilityId, ulong Target)>();
            var attacks = 0;
            var flow = new AbilityUseFlow(
                () =>
                {
                    attacks++;
                    return true;
                },
                (abilityId, target) =>
                {
                    sent.Add((abilityId, target));
                    return true;
                },
                message => { },
                texts);
            const ulong Wolf = 42;
            var strike = Ability(HeavyStrike);

            flow.Press(1, strike, AbilitySlotStatus.OutOfRange, Wolf, true, 10f);
            flow.Press(1, strike, AbilitySlotStatus.OutOfRange, Wolf, true, 12f);
            flow.Press(1, strike, AbilitySlotStatus.Ready, Wolf, true, 12.1f);
            Assert.That((attacks, sent.Count, flow.QueuedSlotIndex), Is.EqualTo((1, 0, 1)));

            flow.Update(Wolf, false, false, false, AbilitySlotStatus.Ready, 12.2f);
            flow.Update(Wolf, false, false, false, AbilitySlotStatus.Ready, 12.2f + QueuedAbilityUse.SettleSeconds + 0.01f);
            Assert.That((sent.Single(), flow.IsQueued), Is.EqualTo(((HeavyStrike, Wolf), false)));

            sent.Clear();
            flow.Press(1, strike, AbilitySlotStatus.OutOfRange, Wolf, true, 20f);
            flow.Press(1, strike, AbilitySlotStatus.Ready, Wolf + 1, true, 20.1f);
            Assert.That((sent.Single(), flow.IsQueued), Is.EqualTo(((HeavyStrike, Wolf + 1), false)), "Another target.");

            flow.Press(1, strike, AbilitySlotStatus.OutOfRange, Wolf, true, 30f);
            flow.Press(2, strike, AbilitySlotStatus.OutOfRange, Wolf, true, 30.1f);
            Assert.That(flow.QueuedSlotIndex, Is.EqualTo(2), "Another slot.");
        }

        // A friendly ability lands on a friend, named in the intent, and on the character itself
        // for every other target, named as 0. Out of range of a friend the press walks toward the
        // friend into the ability's range, never attacks, and sends on arrival with the same use;
        // on the character itself it never walks.
        [Test]
        public void AFriendlyAbilityLandsOnAFriendOrTheCharacterAndWalksOnlyToAFriend()
        {
            var sent = new List<(string AbilityId, ulong Target)>();
            var walks = new List<(ulong Target, float Range)>();
            var shown = new List<string>();
            var attacks = 0;
            var walkStarts = true;
            var flow = new AbilityUseFlow(
                () =>
                {
                    attacks++;
                    return true;
                },
                (abilityId, target) =>
                {
                    sent.Add((abilityId, target));
                    return true;
                },
                shown.Add,
                texts,
                walk: (target, range) =>
                {
                    walks.Add((target, range));
                    return walkStarts;
                });
            const ulong Friend = 7;
            const ulong Wolf = 42;
            var mend = Ability(Mend);

            // A friend, no target, and a hostile target.
            flow.Press(1, mend, AbilitySlotStatus.Ready, Friend, false, true, 0f);
            flow.Press(1, mend, AbilitySlotStatus.Ready, 0, false, false, 0f);
            flow.Press(1, mend, AbilitySlotStatus.Ready, Wolf, true, false, 0f);
            Assert.That(sent, Is.EqualTo(new[] { (Mend, Friend), (Mend, 0ul), (Mend, 0ul) }));

            // A hostile target out of a hostile ability's range never makes a heal walk or attack.
            sent.Clear();
            flow.Press(1, mend, AbilitySlotStatus.OutOfRange, Wolf, true, false, 1f);
            Assert.That((sent.Single(), attacks, walks.Count, flow.IsQueued), Is.EqualTo(((Mend, 0ul), 0, 0, false)));

            // Out of range of a friend: the walk goes to the ability's range, the use waits, and it
            // is sent once in range and still.
            sent.Clear();
            flow.Press(2, mend, AbilitySlotStatus.OutOfRange, Friend, false, true, 10f);
            Assert.That((walks.Single(), attacks, flow.IsQueued, flow.QueuedSlotIndex, sent.Count), Is.EqualTo(((Friend, 10f), 0, true, 2, 0)));
            flow.Update(Friend, true, false, true, AbilitySlotStatus.OutOfRange, 11f);
            flow.Update(Friend, true, false, false, AbilitySlotStatus.Ready, 11.1f);
            flow.Update(Friend, true, false, false, AbilitySlotStatus.Ready, 11.1f + QueuedAbilityUse.SettleSeconds + 0.01f);
            Assert.That((sent.Single(), flow.IsQueued, attacks), Is.EqualTo(((Mend, Friend), false, 0)));

            // A walk that cannot start keeps nothing waiting and says that it was not sent.
            walkStarts = false;
            flow.Press(2, mend, AbilitySlotStatus.OutOfRange, Friend, false, true, 20f);
            Assert.That((flow.IsQueued, shown.Single()), Is.EqualTo((false, texts.Get("ui/abilities/not-sent"))));
        }

        // The walk toward a friend is the flow's: a use that drops for any reason but its send ends
        // the walk and halts it, while a sent use ends it without halting. A walk that never
        // started, and a heal on the character itself, have nothing to end.
        [Test]
        public void AWaitingHealThatDropsHaltsItsWalkToTheFriend()
        {
            const ulong Friend = 7;
            var mend = Ability(Mend);
            var ends = new List<bool>();
            var casting = false;
            var sendSucceeds = true;
            var flow = new AbilityUseFlow(
                () => true,
                (abilityId, target) => sendSucceeds,
                text => { },
                texts,
                () => casting,
                (target, range) => true,
                ends.Add);
            void Walk(float now)
            {
                flow.Press(2, mend, AbilitySlotStatus.OutOfRange, Friend, false, true, now);
                Assert.That(flow.IsQueued, Is.True);
            }

            void AssertHalted(string reason)
            {
                Assert.That((flow.IsQueued, ends.Count, ends.LastOrDefault()), Is.EqualTo((false, 1, true)), reason);
                ends.Clear();
            }

            Walk(0f);
            flow.Update(Friend, false, false, true, AbilitySlotStatus.OutOfRange, 1f);
            AssertHalted("The friend died, left the view, or may be attacked.");

            Walk(0f);
            flow.Update(Friend + 1, true, false, true, AbilitySlotStatus.OutOfRange, 1f);
            AssertHalted("Another target.");

            Walk(0f);
            flow.Update(0, false, false, true, AbilitySlotStatus.OutOfRange, 1f);
            AssertHalted("The target was released, or the player ordered something else.");

            Walk(0f);
            flow.Update(Friend, true, true, false, AbilitySlotStatus.OutOfRange, 1f);
            AssertHalted("The character died.");

            Walk(0f);
            flow.Update(Friend, true, false, true, AbilitySlotStatus.OutOfRange, QueuedAbilityUse.TimeoutSeconds + 0.01f);
            AssertHalted("The time ran out.");

            Walk(0f);
            flow.Press(1, Ability(HeavyStrike), AbilitySlotStatus.NoTarget, Friend, false, true, 1f);
            AssertHalted("Another slot was pressed.");

            Walk(0f);
            flow.Clear();
            AssertHalted("The HUD dropped the use.");

            Walk(0f);
            casting = true;
            ArriveAndSettle(flow, Friend);
            AssertHalted("A cast runs when the use comes due, so it is not sent.");
            casting = false;

            Walk(0f);
            sendSucceeds = false;
            ArriveAndSettle(flow, Friend);
            AssertHalted("The use could not be sent.");
            sendSucceeds = true;

            // A sent use ends the walk that brought the character there without halting anything.
            Walk(0f);
            ArriveAndSettle(flow, Friend);
            Assert.That((flow.IsQueued, ends.Single()), Is.EqualTo((false, false)));
            ends.Clear();

            // No walk, nothing to end: a heal on the character itself and a hostile walk-in.
            flow.Press(2, mend, AbilitySlotStatus.Ready, 0, false, false, 0f);
            flow.Press(1, Ability(HeavyStrike), AbilitySlotStatus.OutOfRange, 42, true, false, 0f);
            flow.Update(0, false, false, false, AbilitySlotStatus.Ready, 1f);
            flow.Clear();
            Assert.That(ends, Is.Empty);
        }

        private static void ArriveAndSettle(AbilityUseFlow flow, ulong friend)
        {
            flow.Update(friend, true, false, false, AbilitySlotStatus.Ready, 1f);
            flow.Update(friend, true, false, false, AbilitySlotStatus.Ready, 1f + QueuedAbilityUse.SettleSeconds + 0.01f);
        }

        // A friendly ability's slot never says No target: without a friend it lands on the
        // character itself, which is always in range. Only a friend beyond the range is out of it.
        [Test]
        public void AFriendlySlotIsOutOfRangeOnlyForAFriendBeyondIt()
        {
            var mend = Ability(Mend);
            AbilitySlotStatus StatusOf(ulong target, bool hostile, bool friend, float distance)
            {
                var context = new AbilitySlotContext(false, 100, false, default(MainHandWeapon), 0f, 1.5f, target, hostile, distance, friend);
                return AbilitySlotRules.Evaluate(mend, context, 0f, false).Status;
            }

            Assert.That(StatusOf(0, false, false, -1f), Is.EqualTo(AbilitySlotStatus.Ready));
            Assert.That(StatusOf(42, true, false, 30f), Is.EqualTo(AbilitySlotStatus.Ready), "A hostile target makes the character the recipient.");
            Assert.That(StatusOf(9, false, false, 30f), Is.EqualTo(AbilitySlotStatus.Ready), "A dead or unattackable non-friend does too.");
            Assert.That(StatusOf(7, false, true, 9.5f), Is.EqualTo(AbilitySlotStatus.Ready));
            Assert.That(StatusOf(7, false, true, 10.5f), Is.EqualTo(AbilitySlotStatus.OutOfRange));
            Assert.That(
                AbilitySlotRules.Evaluate(mend, new AbilitySlotContext(false, 14, false, default(MainHandWeapon), 0f, 1.5f, 0, false, -1f), 0f, false).Status,
                Is.EqualTo(AbilitySlotStatus.NoMana));

            Assert.That(AbilityRecipientRules.IntentTarget(mend, 7, true), Is.EqualTo(7ul));
            Assert.That(AbilityRecipientRules.IntentTarget(mend, 42, false), Is.Zero);
            Assert.That(AbilityRecipientRules.IntentTarget(Ability(HeavyStrike), 42, false), Is.EqualTo(42ul));
            Assert.That(AbilityRecipientRules.IntentTarget(Ability(HeavyStrike), 7, true), Is.EqualTo(7ul));
        }

        // While the character casts, the worker would refuse every ability: a press sends nothing,
        // attacks nothing, and says so, and a waiting use that comes due during the cast is not
        // sent either. After the cast a press sends again.
        [Test]
        public void APressWhileCastingIsNotSent()
        {
            var sent = new List<string>();
            var shown = new List<string>();
            var attacks = 0;
            var casting = false;
            var flow = new AbilityUseFlow(
                () =>
                {
                    attacks++;
                    return true;
                },
                (abilityId, target) =>
                {
                    sent.Add(abilityId);
                    return true;
                },
                shown.Add,
                texts,
                () => casting);
            const ulong Wolf = 42;
            var castingText = "You are already casting.";

            // A use waits to walk in, and the cast starts before it is due.
            flow.Press(1, Ability(HeavyStrike), AbilitySlotStatus.OutOfRange, Wolf, true, 0f);
            Assert.That((attacks, flow.IsQueued), Is.EqualTo((1, true)));
            casting = true;
            flow.Update(Wolf, false, false, false, AbilitySlotStatus.Ready, 0.1f);
            flow.Update(Wolf, false, false, false, AbilitySlotStatus.Ready, 0.1f + QueuedAbilityUse.SettleSeconds + 0.01f);
            Assert.That((sent.Count, shown.Single(), flow.IsQueued), Is.EqualTo((0, castingText, false)));

            shown.Clear();
            flow.Press(2, Ability(FireBolt), AbilitySlotStatus.Ready, Wolf, true, 1f);
            flow.Press(1, Ability(HeavyStrike), AbilitySlotStatus.OutOfRange, Wolf, true, 1f);
            Assert.That((sent.Count, attacks, flow.IsQueued), Is.EqualTo((0, 1, false)));
            Assert.That(shown, Is.EqualTo(new[] { castingText, castingText }));

            casting = false;
            flow.Press(2, Ability(FireBolt), AbilitySlotStatus.Ready, Wolf, true, 2f);
            Assert.That(sent, Is.EqualTo(new[] { FireBolt }));
        }

        // The cast bar shows the ability's name, the seconds left as a cooldown shows them, and
        // fills over the cast; a cancel fills it red and fades it out; a running cast changes its
        // texts only when what they show does.
        [Test]
        public void TheCastBarFillsOverTheCastAndFlashesACancel()
        {
            var theme = AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath);
            var host = new GameObject("Cast", typeof(RectTransform));
            try
            {
                var bar = CastBarView.Create(theme, host.transform, CombatHud.CastBarBottom);
                Assert.That(bar.IsVisible, Is.False);
                Assert.That(bar.Rect.anchoredPosition.y, Is.EqualTo(CombatHud.CastBarBottom));
                Assert.That(bar.Rect.sizeDelta, Is.EqualTo(new Vector2(CastBarView.Width, CastBarView.Height)));

                bar.ShowCast("Fire Bolt", 0.25f, 1.5f);
                Assert.That((bar.IsVisible, bar.NameText, bar.SecondsText), Is.EqualTo((true, "Fire Bolt", "1.5")));
                Assert.That(bar.FillFraction, Is.EqualTo(0.25f).Within(0.001f));
                Assert.That(bar.FillColorShown, Is.EqualTo(CastBarView.FillColor));
                bar.ShowCast("Fire Bolt", 0.5f, 3.2f);
                Assert.That(bar.SecondsText, Is.EqualTo("4"));
                var fourSeconds = bar.SecondsText;
                bar.ShowCast("Fire Bolt", 0.55f, 3.1f);
                Assert.That(bar.SecondsText, Is.SameAs(fourSeconds), "A whole second keeps its text.");

                Assert.That(
                    ManagedAllocations.Of(() =>
                    {
                        for (var step = 0; step < 20; step++)
                        {
                            bar.ShowCast("Fire Bolt", step * 0.05f, 2.9f - (step * 0.1f));
                        }
                    }),
                    Is.Zero);

                bar.ShowCancelled("Fire Bolt", 10f);
                Assert.That((bar.IsVisible, bar.IsCancelFlashing, bar.SecondsText), Is.EqualTo((true, true, string.Empty)));
                Assert.That(bar.FillFraction, Is.EqualTo(1f));
                Assert.That(bar.FillColorShown.r, Is.EqualTo(CastBarView.CancelledColor.r));
                bar.Update(10f + (CastBarView.CancelFlashSeconds * 0.5f));
                Assert.That(bar.FillColorShown.a, Is.EqualTo(0.5f).Within(0.01f));
                bar.Update(10f + CastBarView.CancelFlashSeconds);
                Assert.That((bar.IsVisible, bar.IsCancelFlashing), Is.EqualTo((false, false)));

                bar.ShowCast("Fire Bolt", 0.9f, 0.2f);
                bar.Update(20f);
                Assert.That(bar.IsVisible, Is.False, "Without a cast and a cancel the bar hides.");
                Assert.That(bar.Rect.gameObject.activeSelf, Is.True, "Its place stays reserved.");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        // The HUD follows the character's cast from the worker's events: its own update marks the
        // slot of the cast ability and shows the cast bar with the ability's name; a release takes
        // both away, and a cancel flashes the bar, says so on the message line, and then hides it.
        // The cast update is the part of the HUD's frame that needs no joined World.
        [Test]
        public void TheHudFollowsTheCastOfTheController()
        {
            var theme = AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath);
            var host = new GameObject("CombatHud");
            var harness = new RealtimeHubHarness();
            Sprite sprite = null;
            try
            {
                var abilities = host.AddComponent<AbilityClientController>();
                abilities.Initialize(harness.Hub.Combat, harness.Hub.Session, harness.Hub.Movement);
                harness.JoinSession();
                harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                    new[] { HeavyStrike, "", FireBolt, "", "", "", "", "", "", "" })));
                var hud = host.AddComponent<CombatHud>();
                hud.Initialize(theme, null, null, abilities, catalog, null, null, null, null, null, null, null, null, null, texts);
                hud.Begin();
                sprite = hud.Bar.SweepSprite;
                var clock = default(CombatServerClock);

                // A running cast marks its slot, and only that one, and shows the cast bar.
                DeliverAbilityEvent(harness, RealtimeCombatEventKind.AbilityStarted, FireBolt, 1360);
                hud.UpdateCast(clock, Time.unscaledTime);
                Assert.That(CastMarks(hud), Is.EqualTo(new[] { 2 }));
                Assert.That(
                    (hud.IsCastBarVisible, hud.CastBar.IsCancelFlashing, hud.CastBar.NameText),
                    Is.EqualTo((true, false, "Fire Bolt")));
                var marks = hud.Bar[2].GetComponentsInChildren<RectTransform>(true)
                    .Where(rect => rect.name.StartsWith("CastMark", System.StringComparison.Ordinal) && rect.gameObject.activeSelf)
                    .ToArray();
                Assert.That(marks, Has.Length.EqualTo(8), "Four sides and the dark line inside them.");

                // The release ends both at once.
                DeliverAbilityEvent(harness, RealtimeCombatEventKind.AbilityReleased, FireBolt, 1372);
                hud.UpdateCast(clock, Time.unscaledTime);
                Assert.That(CastMarks(hud), Is.Empty);
                Assert.That(hud.IsCastBarVisible, Is.False);
                Assert.That(hud.MessageText, Is.Empty);

                // A cancel ends the mark, flashes the bar, says so, and the bar hides after the flash.
                DeliverAbilityEvent(harness, RealtimeCombatEventKind.AbilityStarted, FireBolt, 1420);
                hud.UpdateCast(clock, Time.unscaledTime);
                Assert.That(CastMarks(hud), Is.EqualTo(new[] { 2 }));
                DeliverAbilityEvent(harness, RealtimeCombatEventKind.AbilityCancelled, FireBolt, 0);
                var cancelled = Time.unscaledTime;
                hud.UpdateCast(clock, cancelled);
                Assert.That(CastMarks(hud), Is.Empty);
                Assert.That(hud.MessageText, Is.EqualTo("Cast cancelled."));
                Assert.That(
                    (hud.IsCastBarVisible, hud.CastBar.IsCancelFlashing, hud.CastBar.NameText),
                    Is.EqualTo((true, true, "Fire Bolt")));
                hud.UpdateCast(clock, cancelled + CastBarView.CancelFlashSeconds + 0.1f);
                Assert.That(hud.IsCastBarVisible, Is.False);
            }
            finally
            {
                Object.DestroyImmediate(host);
                harness.Dispose();
                DestroySprite(sprite);
            }
        }

        private static int[] CastMarks(CombatHud hud)
        {
            return Enumerable.Range(0, AbilityBar.SlotCount).Where(index => hud.Bar[index].IsCastMarked).ToArray();
        }

        private static void DeliverAbilityEvent(RealtimeHubHarness harness, RealtimeCombatEventKind kind, string abilityId, uint tick)
        {
            harness.Deliver(RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                1300,
                new[]
                {
                    new RealtimeCombatEvent(
                        kind, RealtimeHubMessages.ControlledEntityId, RealtimeHubMessages.ActorEntityId, tick, 0,
                        RealtimeCombatDamageType.Normal, 0, RealtimeCombatAttackStyle.Magic, RealtimeCombatAttackHand.MainHand,
                        false, false, false, abilityId)
                })));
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

            var danger = AbilityBarPresentation.DangerEdgeColor;
            Assert.That(AbilityBarPresentation.EdgeColor(AbilitySlotStatus.OutOfRange), Is.EqualTo(danger));
            Assert.That(AbilityBarPresentation.EdgeColor(AbilitySlotStatus.NoTarget), Is.EqualTo(danger));
            Assert.That(AbilityBarPresentation.EdgeColor(AbilitySlotStatus.WrongTarget), Is.EqualTo(danger));
            Assert.That(AbilityBarPresentation.EdgeColor(AbilitySlotStatus.NoMana), Is.EqualTo(AbilityBarPresentation.NoManaEdgeColor));
            Assert.That(AbilityBarPresentation.EdgeColor(AbilitySlotStatus.Ready), Is.EqualTo(Color.clear));

            // The edges are much brighter than the dimmed tiles they stand on, also on a tile of
            // their own hue.
            Assert.That(danger.maxColorComponent, Is.EqualTo(1f));
            Assert.That(AbilityBarPresentation.NoManaEdgeColor.maxColorComponent, Is.EqualTo(1f));
            Assert.That(
                Brightness(danger),
                Is.GreaterThan(Brightness(AbilityBarPresentation.TileColor(AbilitySlotStatus.OutOfRange, AbilityBarPresentation.MeleeColor)) * 1.5f));
            Assert.That(
                Brightness(AbilityBarPresentation.NoManaEdgeColor),
                Is.GreaterThan(Brightness(AbilityBarPresentation.TileColor(AbilitySlotStatus.NoMana, AbilityBarPresentation.MagicColor)) * 1.5f));

            // Only Ready, and the global cooldown under its sweep, draw the tile at full brightness;
            // an unavailable ability turns grey and dark.
            var style = AbilityBarPresentation.MeleeColor;
            foreach (AbilitySlotStatus status in System.Enum.GetValues(typeof(AbilitySlotStatus)))
            {
                var tile = AbilityBarPresentation.TileColor(status, style);
                var full = status == AbilitySlotStatus.Ready || status == AbilitySlotStatus.GlobalCooldown;
                if (status == AbilitySlotStatus.Empty)
                {
                    Assert.That(tile.a, Is.Zero);
                    continue;
                }

                Assert.That(Brightness(tile) >= Brightness(style) - 1e-5f, Is.EqualTo(full), status.ToString());
                Assert.That(AbilityBarPresentation.IsDimmed(status), Is.EqualTo(!full), status.ToString());
            }

            var unavailable = AbilityBarPresentation.TileColor(AbilitySlotStatus.Unavailable, style);
            Assert.That((unavailable.r, unavailable.g), Is.EqualTo((unavailable.b, unavailable.b)), "Grey.");
            Assert.That(Brightness(unavailable), Is.LessThan(Brightness(AbilityBarPresentation.TileColor(AbilitySlotStatus.OutOfRange, style))));
            Assert.That(AbilityBarPresentation.ShowsInitials(AbilitySlotStatus.OnCooldown), Is.False, "The seconds take the initials' place.");
            Assert.That(AbilityBarPresentation.ShowsInitials(AbilitySlotStatus.OutOfRange), Is.True);
            Assert.That(AbilityBarPresentation.FlashAlpha(0f), Is.EqualTo(1f));
            Assert.That(AbilityBarPresentation.FlashAlpha(AbilityBarPresentation.FlashSeconds), Is.Zero);
        }

        // A slot draws each state: a dark tile under the sweep with large seconds in place of the
        // initials on a cooldown, the sweep alone on the global cooldown, a blue edge and dim
        // tile without mana, a red edge and dim tile without reach, a grey tile when
        // unavailable, an empty frame, and a flash under the seconds and the key after a use.
        [Test]
        public void ASlotDrawsEveryState()
        {
            var theme = ScriptableObject.CreateInstance<UiTheme>();
            var sprite = HudSlotBarView.CreateSweepSprite();
            var host = new GameObject("Slots", typeof(RectTransform));
            try
            {
                var slot = HudSlotView.Create(theme, host.transform, "AbilitySlot10", 9, AbilityBar.KeyLabel(9), sprite);
                Assert.That(slot.KeyLabel, Is.EqualTo("0"));
                Assert.That(slot.KeyFontSize, Is.GreaterThanOrEqualTo(HudSlotView.KeySize));
                Assert.That((slot.Status, slot.Initials), Is.EqualTo((AbilitySlotStatus.Empty, string.Empty)));

                slot.SetAbility("HS", AbilityBarPresentation.MeleeColor);
                Assert.That((slot.Status, slot.Initials, slot.IsDimmed, slot.AreInitialsVisible), Is.EqualTo((AbilitySlotStatus.Ready, "HS", false, true)));
                Assert.That(slot.EdgeColor, Is.EqualTo(Color.clear));
                Assert.That(slot.TileColor, Is.EqualTo(AbilityBarPresentation.MeleeColor));

                slot.ApplyState(new AbilitySlotState(AbilitySlotStatus.OnCooldown, 2.44f, 0.2f));
                Assert.That((slot.SecondsText, slot.SweepFraction, slot.AreInitialsVisible, slot.IsDimmed), Is.EqualTo(("2.5", 0.2f, false, true)));
                slot.ApplyState(new AbilitySlotState(AbilitySlotStatus.OnCooldown, 9.5f, 0.8f));
                Assert.That((slot.SecondsText, slot.SweepFraction), Is.EqualTo(("10", 0.8f)));
                var tenSeconds = slot.SecondsText;
                slot.ApplyState(new AbilitySlotState(AbilitySlotStatus.OnCooldown, 9.1f, 0.76f));
                Assert.That(slot.SecondsText, Is.SameAs(tenSeconds), "A whole second keeps its text.");

                slot.ApplyState(new AbilitySlotState(AbilitySlotStatus.GlobalCooldown, 0f, 0.5f));
                Assert.That((slot.SecondsText, slot.SweepFraction, slot.AreInitialsVisible), Is.EqualTo((string.Empty, 0.5f, true)));

                slot.ApplyState(AbilitySlotState.Of(AbilitySlotStatus.NoMana));
                Assert.That((slot.EdgeColor, slot.IsDimmed, slot.SweepFraction), Is.EqualTo((AbilityBarPresentation.NoManaEdgeColor, true, 0f)));

                foreach (var status in new[] { AbilitySlotStatus.OutOfRange, AbilitySlotStatus.NoTarget, AbilitySlotStatus.WrongTarget })
                {
                    slot.ApplyState(AbilitySlotState.Of(status));
                    Assert.That((slot.EdgeColor, slot.IsDimmed), Is.EqualTo((AbilityBarPresentation.DangerEdgeColor, true)), status.ToString());
                }

                slot.ApplyState(AbilitySlotState.Of(AbilitySlotStatus.Unavailable));
                Assert.That((slot.EdgeColor, slot.IsDimmed), Is.EqualTo((Color.clear, true)));
                Assert.That(slot.TileColor, Is.EqualTo(AbilityBarPresentation.TileColor(AbilitySlotStatus.Unavailable, AbilityBarPresentation.MeleeColor)));

                // The edge is a border of four images, at least two canvas units wide, and the
                // flash draws under the seconds and the key.
                var edges = slot.GetComponentsInChildren<RectTransform>(true).Where(rect => rect.name.StartsWith("Edge", System.StringComparison.Ordinal)).ToArray();
                Assert.That(edges, Has.Length.EqualTo(8), "Four sides and the dark line inside them.");
                Assert.That(HudSlotView.EdgeWidth, Is.GreaterThanOrEqualTo(2f));
                var order = slot.GetComponentsInChildren<RectTransform>(true).Select(rect => rect.name).ToList();
                Assert.That(order.IndexOf("Flash"), Is.LessThan(order.IndexOf("Seconds")));
                Assert.That(order.IndexOf("Flash"), Is.LessThan(order.IndexOf("Key")));
                Assert.That(order.IndexOf("EdgeTop"), Is.LessThan(order.IndexOf("Seconds")));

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

        // A target's relation shows at the meter without covering the world behind the name.
        // An empty status, detail, or arrow line gives its row up, and the frame shrinks.
        [Test]
        public void AFrameLeavesTheWorldVisibleAndCollapsesAnEmptyLine()
        {
            var theme = ScriptableObject.CreateInstance<UiTheme>();
            var host = new GameObject("Frames", typeof(RectTransform));
            try
            {
                var target = UnitFrameView.CreateTarget(theme, host.transform, CombatHud.TargetFrameName);
                target.SetEdge(CombatHudPresentation.Opaque(theme.TargetHostileColor));
                Assert.That(target.Root.GetComponent<UnityEngine.UI.Image>(), Is.Null);
                Assert.That(target.Root.Find("Health/EdgeTop"), Is.Not.Null);
                Assert.That(target.EdgeColor, Is.EqualTo(CombatHudPresentation.Opaque(theme.TargetHostileColor)));
                Assert.That(target.EdgeColor.a, Is.EqualTo(1f));
                Assert.That(target.Root.GetComponents<UnityEngine.UI.BaseMeshEffect>(), Is.Empty, "No Outline tints the plate.");

                Assert.That(target.IsStatusShown, Is.False);
                var collapsed = target.Height;
                target.SetStatus("In combat", null);
                Assert.That(target.IsStatusShown, Is.True);
                Assert.That(target.Height, Is.GreaterThan(collapsed));
                target.SetStatus(string.Empty, null);
                Assert.That((target.IsStatusShown, target.Height), Is.EqualTo((false, collapsed)));

                var player = UnitFrameView.CreatePlayer(theme, host.transform, CombatHud.PlayerFrameName);
                Assert.That(player.Root.GetComponent<UnityEngine.UI.Image>(), Is.Null);
                Assert.That(player.Root.Find("Badge/Level"), Is.Not.Null);
                Assert.That(player.Root.GetComponentsInChildren<UnityEngine.UI.Graphic>(true).Any(graphic => graphic.raycastTarget), Is.False);
                var bare = player.Height;
                Assert.That((player.IsStatusShown, player.IsArrowLineShown), Is.EqualTo((false, false)));
                player.SetArrows("No arrows equipped");
                var idle = player.Height;
                Assert.That((player.IsArrowLineShown, idle > bare), Is.EqualTo((true, true)));
                player.SetStatus(string.Empty, "In combat");
                Assert.That((player.IsStatusShown, player.Height > idle), Is.EqualTo((true, true)));
                player.SetStatus(string.Empty, string.Empty);
                Assert.That((player.IsStatusShown, player.Height), Is.EqualTo((false, idle)));
                player.SetArrows(string.Empty);
                Assert.That((player.IsArrowLineShown, player.Height), Is.EqualTo((false, bare)));
                Assert.That(player.EdgeColor, Is.EqualTo(Color.clear));
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(theme);
            }
        }

        // Before a join the HUD shows nothing; its slots stay empty until the worker sends the
        // character's bar, and only the ten slots take the pointer.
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
                Assert.That(hud.IsActionBarVisible, Is.False);
                Assert.That(hud.IsDeathOverlayVisible, Is.False);
                Assert.That(hud.MessageText, Is.Empty);
                Assert.That(
                    Enumerable.Range(0, AbilityBar.SlotCount).Select(index => hud.Bar[index].Initials),
                    Has.All.Empty);
                Assert.That(hud.SlotState(0).Status, Is.EqualTo(AbilitySlotStatus.Empty), "Nothing is evaluated before a join.");
                var raycastTargets = host.GetComponentsInChildren<UnityEngine.UI.Graphic>(true).Where(graphic => graphic.raycastTarget).ToArray();
                Assert.That(raycastTargets, Has.Length.EqualTo(AbilityBar.SlotCount + ActionBar.SlotCount), "The slots of both bars.");
                Assert.That(raycastTargets.Select(graphic => graphic.GetComponent<HudSlotView>()), Has.None.Null);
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

        // The slots show the bar that the worker sent last: they fill when it comes, follow every
        // new bar, leave an ability that the client's catalog lacks empty, and empty again when
        // the session ends.
        [Test]
        public void TheSlotsFollowTheBarThatTheWorkerSent()
        {
            var theme = ScriptableObject.CreateInstance<UiTheme>();
            var host = new GameObject("CombatHud");
            var harness = new RealtimeHubHarness();
            Sprite sprite = null;
            try
            {
                var abilities = host.AddComponent<AbilityClientController>();
                abilities.Initialize(harness.Hub.Combat, harness.Hub.Session, harness.Hub.Movement);
                harness.JoinSession();
                harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                    new[] { HeavyStrike, "", FireBolt, "", "", "", "", "", "", "" })));

                // A HUD built after the bar came shows it at once.
                var hud = host.AddComponent<CombatHud>();
                hud.Initialize(theme, null, null, abilities, catalog, null, null, null, null, null, null, null, null, null, texts);
                hud.Begin();
                sprite = hud.Bar.SweepSprite;
                Assert.That(Initials(hud), Is.EqualTo(new[] { "HS", "", "FB", "", "", "", "", "", "", "" }));

                harness.Deliver(RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                    new[] { "", "", "", "", "", "", "", "", "ability.unknown", Mend })));
                Assert.That(Initials(hud), Is.EqualTo(new[] { "", "", "", "", "", "", "", "", "", "ME" }));
                Assert.That(hud.Abilities[8], Is.EqualTo("ability.unknown"), "The bar keeps what the worker sent.");

                Assert.That(harness.BeginLeave(), Is.True);
                harness.Deliver(RealtimeProtocol.EncodeLeaveAccepted(20));
                Assert.That(Initials(hud), Has.All.Empty);
            }
            finally
            {
                Object.DestroyImmediate(host);
                harness.Dispose();
                DestroySprite(sprite);
                Object.DestroyImmediate(theme);
            }
        }

        private static string[] Initials(CombatHud hud)
        {
            return Enumerable.Range(0, AbilityBar.SlotCount).Select(index => hud.Bar[index].Initials).ToArray();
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
                var bar = HudSlotBarView.Create(theme, root, CombatHud.BarBottom, HudSlotBarView.AbilityBarName, "AbilitySlot", AbilityBar.KeyLabel);
                sprite = bar.SweepSprite;
                Assert.That(bar.SlotSize, Is.EqualTo(theme.SlotSize));
                Assert.That(bar.Plate.sizeDelta.y, Is.EqualTo(HudSlotBarView.Height).Within(0.01f));

                root.sizeDelta = new Vector2(400f, 1080f);
                bar.Fit();
                Assert.That(bar.SlotSize, Is.LessThan(theme.SlotSize));
                Assert.That(bar.Plate.sizeDelta.x, Is.LessThanOrEqualTo(400f - (2f * theme.ScreenMargin) + 0.01f));
                Assert.That(bar.Plate.sizeDelta.y, Is.LessThanOrEqualTo(HudSlotBarView.Height));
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

        // The pieces at the edges of the screen never overlap and never leave it, from a 4:3
        // screen to an ultrawide and a 4K one: the player frame, the target frame with its detail
        // line, the ability bar, the action bar, the message line, the cast bar, the experience
        // bar's plate, a gained experience label where it starts, the interaction panel, and the
        // game messages panel. The tooltip of a slot of either bar stays inside the screen with
        // its bottom the gap above the cast bar, and the key labels, the carried counts, the
        // message line, and the cast bar draw at a readable pixel size.
        // Every canvas lays out on the size its own CanvasScaler gives that screen.
        [TestCase(1280, 720)]
        [TestCase(1920, 1080)]
        [TestCase(2560, 1080)]
        [TestCase(3840, 2160)]
        [TestCase(1024, 768)]
        public void TheHudPiecesFitWithoutOverlapAt(int screenWidth, int screenHeight)
        {
            var theme = AssetDatabase.LoadAssetAtPath<UiTheme>(UiThemeBuilder.ThemePath);
            Assert.That(theme, Is.Not.Null, UiThemeBuilder.ThemePath);

            // Active, so TextMesh Pro measures the experience bar's texts.
            var host = new GameObject("Hud");
            Sprite sprite = null;
            try
            {
                var hud = host.AddComponent<CombatHud>();
                hud.Initialize(theme, null, null, null, catalog, null, null, null, null, null, null, null, null, null, texts);
                hud.Begin();
                sprite = hud.Bar.SweepSprite;
                hud.TargetFrame.SetStatus("In combat", null);

                var progression = new ProgressionClientState();
                var experience = new GameObject("ExperienceBar");
                experience.transform.SetParent(host.transform, false);
                var experienceBar = experience.AddComponent<ExperienceBar>();
                experienceBar.Initialize(theme, progression, texts);
                experienceBar.Begin();
                progression.Apply(new RealtimeOwnerProgressionChanged(199, 12345678, 13900000, 196, 0, 0, RealtimeProgressionChangeReason.Snapshot));
                progression.Apply(new RealtimeOwnerProgressionChanged(199, 12345698, 13900000, 196, 20, 0, RealtimeProgressionChangeReason.MobKill));
                Assert.That(experienceBar.IsVisible, Is.True);
                Assert.That(experienceBar.GainTexts(), Has.Count.EqualTo(1));

                host.AddComponent<UnityEngine.EventSystems.EventSystem>();
                var manager = host.AddComponent<UiWindowManager>();
                manager.Initialize(theme, texts, null);
                var social = host.AddComponent<SocialWindow>();
                social.Initialize(theme, manager, texts, host.AddComponent<SocialClient>(), null);
                var socialButton = (RectTransform)host.transform.Find("SocialCanvas").GetComponentInChildren<Button>().transform;

                var panels = UiCanvas.Create(host.transform, "Panels", UiLayer.Panels, false);
                var interaction = UiFactory.Create(TemporaryWorldInteractionPanel.PanelName, panels.transform);
                interaction.sizeDelta = new Vector2(0f, 220f);
                var chat = UiCanvas.Create(host.transform, "Chat", UiLayer.Chat, true);
                var chatPanel = UiFactory.Create("Chat", chat.transform);
                var messages = UiCanvas.Create(host.transform, "Messages", UiLayer.GameMessages, false);
                var messagePanel = UiFactory.Create(TemporaryGameMessagePanel.PanelName, messages.transform);
                messagePanel.sizeDelta = new Vector2(0f, 120f);
                var tooltips = UiCanvas.Create(host.transform, "Tooltips", UiLayer.Tooltips, false);
                var tooltip = InventoryTooltipView.Create(theme, (RectTransform)tooltips.transform, null);

                // Every root canvas spans its scaled size in its own world-space frame, which all
                // share, as overlay canvases share the screen's.
                var rootCanvases = host.GetComponentsInChildren<Canvas>(true)
                    .Where(canvas => canvas.transform.parent.GetComponentInParent<Canvas>(true) == null)
                    .ToArray();
                Assert.That(rootCanvases, Has.Length.EqualTo(7));
                var canvasSize = CanvasSize(rootCanvases[0].GetComponent<CanvasScaler>(), screenWidth, screenHeight);
                foreach (var canvas in rootCanvases)
                {
                    Assert.That(CanvasSize(canvas.GetComponent<CanvasScaler>(), screenWidth, screenHeight), Is.EqualTo(canvasSize), canvas.name);
                    canvas.renderMode = RenderMode.WorldSpace;
                    var rect = (RectTransform)canvas.transform;
                    rect.localScale = Vector3.one;
                    rect.pivot = new Vector2(0.5f, 0.5f);
                    rect.anchoredPosition3D = new Vector3(canvasSize.x * 0.5f, canvasSize.y * 0.5f, 0f);
                    rect.sizeDelta = canvasSize;
                }

                hud.Bar.Fit();
                hud.ActionBarRow.Fit();
                TemporaryWorldInteractionPanel.Place(interaction);
                HudLayout.PlaceChat(chatPanel, theme);
                HudLayout.PlaceMessages(messagePanel, theme);
                var gain = experience.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == "ExperienceGained");
                var pieces = new Dictionary<string, Rect>
                {
                    ["player frame"] = CanvasRect(hud.PlayerFrame.Root),
                    ["target frame"] = CanvasRect(hud.TargetFrame.Root),
                    ["social button"] = CanvasRect(socialButton),
                    ["ability bar"] = CanvasRect(hud.Bar.Plate),
                    ["action bar"] = CanvasRect(hud.ActionBarRow.Plate),
                    ["message line"] = CanvasRect(hud.MessageLine.Rect),
                    ["cast bar"] = CanvasRect(hud.CastBar.Rect),
                    ["experience bar"] = CanvasRect(experience.GetComponentsInChildren<RectTransform>(true).Single(rect => rect.name == "Plate")),
                    ["experience gain"] = CanvasRect(gain),
                    ["interaction panel"] = CanvasRect(interaction),
                    ["chat"] = CanvasRect(chatPanel),
                    ["game messages"] = CanvasRect(messagePanel)
                };

                var screen = new Rect(Vector2.zero, canvasSize);
                foreach (var piece in pieces)
                {
                    Assert.That(piece.Value.width, Is.GreaterThan(100f), piece.Key);
                    Assert.That(piece.Value.height, Is.GreaterThan(20f), piece.Key);
                    Assert.That(Inside(screen, piece.Value), Is.True, piece.Key + " " + piece.Value + " leaves the canvas " + canvasSize);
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

                // Both bars keep the theme's slot size and the same width, the ability bar stands
                // above the experience bar and the action bar directly above it, and the panels at
                // the bottom stand above the message line.
                Assert.That(hud.Bar.SlotSize, Is.EqualTo(theme.SlotSize));
                Assert.That(hud.ActionBarRow.SlotSize, Is.EqualTo(theme.SlotSize));
                Assert.That(pieces["action bar"].width, Is.EqualTo(pieces["ability bar"].width).Within(0.01f));
                Assert.That(pieces["ability bar"].yMin, Is.GreaterThanOrEqualTo(pieces["experience bar"].yMax));
                Assert.That(pieces["action bar"].yMin, Is.EqualTo(pieces["ability bar"].yMax + CombatHud.BarGap).Within(0.01f));
                Assert.That(pieces["message line"].yMin, Is.GreaterThanOrEqualTo(pieces["action bar"].yMax));
                Assert.That(pieces["cast bar"].yMin, Is.GreaterThanOrEqualTo(pieces["message line"].yMax));
                Assert.That(pieces["cast bar"].yMax, Is.LessThanOrEqualTo(CombatHud.ReservedBottom));
                Assert.That(pieces["cast bar"].center.x, Is.EqualTo(canvasSize.x * 0.5f).Within(0.01f));
                Assert.That(pieces["interaction panel"].yMin, Is.EqualTo(CombatHud.ReservedBottom).Within(0.01f));
                Assert.That(pieces["chat"].yMin, Is.EqualTo(HudLayout.ChatMargin).Within(0.01f));
                Assert.That(pieces["game messages"].yMin, Is.EqualTo(pieces["chat"].yMax + HudLayout.ColumnGap).Within(0.01f));
                Assert.That(pieces["experience gain"].yMin, Is.GreaterThanOrEqualTo(pieces["cast bar"].yMax));
                Assert.That(pieces["player frame"].yMax, Is.EqualTo(canvasSize.y - theme.ScreenMargin).Within(0.01f));
                Assert.That(pieces["target frame"].center.x, Is.EqualTo(canvasSize.x * 0.5f).Within(0.01f));
                Assert.That(pieces["ability bar"].center.x, Is.EqualTo(canvasSize.x * 0.5f).Within(0.01f));
                Assert.That(pieces["action bar"].center.x, Is.EqualTo(canvasSize.x * 0.5f).Within(0.01f));
                for (var index = 0; index < AbilityBar.SlotCount; index++)
                {
                    Assert.That(
                        hud.ActionBarRow[index].Rect.anchoredPosition.x,
                        Is.EqualTo(hud.Bar[index].Rect.anchoredPosition.x).Within(0.01f),
                        "The slots of both bars stand in the same columns.");
                }

                // Canvas units to screen pixels.
                var pixels = screenWidth / canvasSize.x;
                Assert.That(HudSlotView.KeySize * pixels, Is.GreaterThanOrEqualTo(MinimumTextPixels), "key labels");
                Assert.That(HudSlotView.CountSize * pixels, Is.GreaterThanOrEqualTo(MinimumTextPixels), "carried counts");
                Assert.That(HudMessageLine.TextSize * pixels, Is.GreaterThanOrEqualTo(MinimumTextPixels), "message line");
                Assert.That(CastBarView.TextSize * pixels, Is.GreaterThanOrEqualTo(MinimumTextPixels), "cast bar");

                // The tooltip of the first and the last slot of either bar sits the gap above the
                // cast bar's place, centred on its slot where the screen has room, and never
                // leaves the screen.
                foreach (var slot in new[]
                {
                    hud.Bar[0], hud.Bar[1], hud.Bar[AbilityBar.SlotCount - 1],
                    hud.ActionBarRow[0], hud.ActionBarRow[ActionBar.SlotCount - 1]
                })
                {
                    var slotIndex = slot.name;
                    tooltip.ShowAbove(slot, AbilityTooltip.Text(catalog, Ability(HeavyStrike), default(AbilityTooltip.Inputs), theme), slot.Rect, hud.TooltipFloor, CombatHud.TooltipGap);
                    var shown = CanvasRect(tooltip.TooltipRect);
                    Assert.That(shown.yMin, Is.EqualTo(pieces["cast bar"].yMax + CombatHud.TooltipGap).Within(0.01f), slotIndex);
                    Assert.That(Inside(screen, shown), Is.True, "Tooltip " + shown + " leaves the canvas " + canvasSize);
                    Assert.That(shown.Overlaps(pieces["ability bar"]), Is.False);
                    Assert.That(shown.Overlaps(pieces["action bar"]), Is.False);
                    Assert.That(shown.Overlaps(pieces["message line"]), Is.False);
                    Assert.That(shown.Overlaps(pieces["cast bar"]), Is.False);
                    tooltip.Hide(null);
                }

                // An item slot's two-digit seconds touch neither its three-digit count nor its
                // key: the last action slot, whose key S0 is the widest, as the canvas lays it
                // out; an ability slot keeps its seconds centred over the whole slot. The bars
                // show only in a joined World, and TextMesh Pro measures only shown text.
                foreach (var shown in hud.ActionBarRow[0].GetComponentsInParent<Transform>(true).Concat(hud.Bar[0].GetComponentsInParent<Transform>(true)))
                {
                    shown.gameObject.SetActive(true);
                }

                var item = hud.ActionBarRow[ActionBar.SlotCount - 1];
                item.SetItem(null, "MH");
                item.SetCount(999);
                item.ApplyState(new AbilitySlotState(AbilitySlotStatus.OnCooldown, 99f, 0.5f));
                Assert.That((item.SecondsText, item.CountText), Is.EqualTo(("99", "999")));
                Assert.That(item.SecondsLabel.isActiveAndEnabled && item.CountLabel.isActiveAndEnabled, Is.True);
                var seconds = GlyphRect(item.SecondsLabel);
                var count = GlyphRect(item.CountLabel);
                var key = GlyphRect(item.GetComponentsInChildren<TMPro.TextMeshProUGUI>(true).Single(text => text.name == "Key"));
                var slotRect = CanvasRect(item.Rect);
                Assert.That(CanvasRect(item.SecondsLabel.rectTransform).Overlaps(CanvasRect(item.CountLabel.rectTransform)), Is.False, "the rects of the seconds and the count");
                Assert.That(seconds.Overlaps(count), Is.False, "seconds " + seconds + " touch the count " + count);
                Assert.That(seconds.Overlaps(key), Is.False, "seconds " + seconds + " touch the key " + key);
                Assert.That(Inside(slotRect, seconds), Is.True, "seconds " + seconds + " leave the slot " + slotRect);
                Assert.That(Inside(slotRect, count), Is.True, "count " + count + " leaves the slot " + slotRect);
                var ability = hud.Bar[0];
                ability.SetAbility("HS", Color.red);
                ability.ApplyState(new AbilitySlotState(AbilitySlotStatus.OnCooldown, 9f, 0.5f));
                Assert.That(CanvasRect(ability.SecondsLabel.rectTransform).width, Is.EqualTo(CanvasRect(ability.Rect).width - (2f * HudSlotView.EdgeWidth)).Within(0.01f));
                Assert.That(ability.SecondsLabel.alignment, Is.EqualTo(TMPro.TextAlignmentOptions.Center));
            }
            finally
            {
                Object.DestroyImmediate(host);
                DestroySprite(sprite);
            }
        }

        // The canvas size of a screen as the canvas's own CanvasScaler computes it: scaling
        // with the screen size, weighted between width and height by its match.
        private static Vector2 CanvasSize(CanvasScaler scaler, int screenWidth, int screenHeight)
        {
            Assert.That(scaler, Is.Not.Null);
            Assert.That(scaler.uiScaleMode, Is.EqualTo(CanvasScaler.ScaleMode.ScaleWithScreenSize));
            Assert.That(scaler.screenMatchMode, Is.EqualTo(CanvasScaler.ScreenMatchMode.MatchWidthOrHeight));
            var reference = scaler.referenceResolution;
            var logWidth = Mathf.Log(screenWidth / reference.x, 2f);
            var logHeight = Mathf.Log(screenHeight / reference.y, 2f);
            var scale = Mathf.Pow(2f, Mathf.Lerp(logWidth, logHeight, scaler.matchWidthOrHeight));
            return new Vector2(screenWidth / scale, screenHeight / scale);
        }

        private static bool Inside(Rect outer, Rect inner)
        {
            const float Tolerance = 0.01f;
            return inner.xMin >= outer.xMin - Tolerance
                && inner.yMin >= outer.yMin - Tolerance
                && inner.xMax <= outer.xMax + Tolerance
                && inner.yMax <= outer.yMax + Tolerance;
        }

        // The box of a text's visible characters, their outline included, on its root canvas.
        private static Rect GlyphRect(TMPro.TextMeshProUGUI text)
        {
            text.ForceMeshUpdate(true, true);
            var info = text.textInfo;
            var canvas = (RectTransform)text.GetComponentInParent<Canvas>(true).rootCanvas.transform;
            var origin = canvas.rect.min;
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            for (var index = 0; index < info.characterCount; index++)
            {
                var character = info.characterInfo[index];
                if (!character.isVisible)
                {
                    continue;
                }

                var bottomLeft = (Vector2)canvas.InverseTransformPoint(text.rectTransform.TransformPoint(character.bottomLeft)) - origin;
                var topRight = (Vector2)canvas.InverseTransformPoint(text.rectTransform.TransformPoint(character.topRight)) - origin;
                min = Vector2.Min(min, bottomLeft);
                max = Vector2.Max(max, topRight);
            }

            Assert.That(max.x, Is.GreaterThan(min.x), text.name + " shows no character.");
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        // The rectangle on its root canvas, whose lower left corner is the origin.
        private static Rect CanvasRect(RectTransform rect)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            var canvas = (RectTransform)rect.GetComponentInParent<Canvas>(true).rootCanvas.transform;
            var origin = canvas.rect.min;
            var min = (Vector2)canvas.InverseTransformPoint(corners[0]) - origin;
            var max = (Vector2)canvas.InverseTransformPoint(corners[2]) - origin;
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

        private static float Brightness(Color color)
        {
            return color.r + color.g + color.b;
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
