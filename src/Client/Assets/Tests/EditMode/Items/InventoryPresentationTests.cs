using System;
using System.Linq;
using Mmorpg.Client.Items;
using Mmorpg.Client.Ui;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Text;
using NUnit.Framework;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class InventoryPresentationTests
    {
        private static readonly string[] DesignSlotIds =
        {
            "head", "neck", "shoulders", "back", "body", "legs", "hands", "feet", "main_hand",
            "off_hand", "ammunition", "ring_1", "ring_2", "tool", "bag"
        };

        private ClientItemCatalog catalog;

        [SetUp]
        public void SetUp()
        {
            ItemPresentationCatalogLoader.ResetCache();
            catalog = FixtureItemCatalog.Load();
        }

        [TearDown]
        public void TearDown()
        {
            ItemPresentationCatalogLoader.ResetCache();
        }

        // A potion's tooltip tells what it restores and its cooldown, and the time left while its
        // group cools down, from the real catalog and texts.
        [Test]
        public void APotionTooltipTellsWhatItRestoresAndItsCooldown()
        {
            var texts = TextCatalog.Create(new[] { FixtureTexts.UiTable() });
            var abilities = AbilityBarTests.Load(texts);
            Assert.That(abilities.TryGetConsumable("potion.minor_healing", out var healing), Is.True);
            Assert.That(abilities.TryGetConsumable("potion.minor_mana", out var mana), Is.True);
            Assert.That(abilities.TryGetConsumable("fixture.ore", out _), Is.False);

            Assert.That(
                InventorySlotPresentation.ConsumableLines(texts, healing, 0f),
                Is.EqualTo("Use: Restores 40 health.\nCooldown: 1 min"));
            Assert.That(
                InventorySlotPresentation.ConsumableLines(texts, mana, 41.2f),
                Is.EqualTo("Use: Restores 30 mana.\nCooldown: 1 min\nReady in 42 s"));
            Assert.That(InventorySlotPresentation.DurationText(texts, 90f), Is.EqualTo("1 min 30 s"));
            Assert.That(InventorySlotPresentation.DurationText(texts, 0.2f), Is.EqualTo("1 s"));
            Assert.That(InventorySlotPresentation.ConsumableLines(texts, null, 0f), Is.Empty);

            var potion = new InventoryItem(Guid.NewGuid(), "fixture.potion", 2, 1, Array.Empty<InventoryPolicy>());
            var tooltip = InventorySlotPresentation.BuildItemTooltip(catalog, potion, "Slot", null, "Use: Restores 40 health.");
            Assert.That(tooltip, Does.Contain("\nUse: Restores 40 health.\n"));
            Assert.That(tooltip, Does.EndWith("Slot"));
        }

        [Test]
        public void PaperDollPutsTheSlotsAroundTheCharacterAndTheHandsBelow()
        {
            var arrangement = EquipmentPaperDollLayout.Arrange(DesignSlotIds);

            Assert.That(arrangement.Left, Is.EqualTo(new[] { "head", "shoulders", "body", "legs", "feet" }));
            Assert.That(arrangement.Right, Is.EqualTo(new[] { "neck", "hands", "ring_1", "ring_2", "bag" }));
            Assert.That(arrangement.BottomRows.Count, Is.EqualTo(1));
            Assert.That(arrangement.BottomRows[0], Is.EqualTo(new[] { "main_hand", "off_hand", "ammunition", "tool" }));
            // The cloak's Back slot is hidden; every other slot shows once.
            Assert.That(arrangement.All, Is.EquivalentTo(DesignSlotIds.Where(slotId => slotId != "back")));
        }

        [Test]
        public void PaperDollAppendsUnknownSlotsInRowsBelow()
        {
            var arrangement = EquipmentPaperDollLayout.Arrange(
                DesignSlotIds.Concat(new[] { "cape", "head", " ", null, "quiver", "trinket", "belt", "charm" }));

            Assert.That(arrangement.BottomRows.Count, Is.EqualTo(3));
            Assert.That(arrangement.BottomRows[1], Is.EqualTo(new[] { "cape", "quiver", "trinket", "belt" }));
            Assert.That(arrangement.BottomRows[2], Is.EqualTo(new[] { "charm" }));
            Assert.That(arrangement.All.Count(), Is.EqualTo(DesignSlotIds.Length - 1 + 5));

            // The fixture catalog lacks some design slots; its columns are shorter.
            var fixture = EquipmentPaperDollLayout.Arrange(catalog.Gameplay.EquipmentSlots.Select(slot => slot.Id));
            Assert.That(
                fixture.All,
                Is.EquivalentTo(catalog.Gameplay.EquipmentSlots.Select(slot => slot.Id).Where(slotId => slotId != "back")));
            var empty = EquipmentPaperDollLayout.Arrange(null);
            Assert.That(empty.All, Is.Empty);
            Assert.That(empty.BottomRows, Is.Empty);
        }

        [Test]
        public void SearchMatchesNameOrCategoryIgnoringCase()
        {
            Assert.That(InventorySearch.Matches(catalog, "fixture.ore", string.Empty), Is.True);
            Assert.That(InventorySearch.Matches(catalog, "fixture.ore", "  "), Is.True);
            Assert.That(InventorySearch.Matches(catalog, "fixture.ore", "ORE"), Is.True);
            Assert.That(InventorySearch.Matches(catalog, "fixture.ore", "materi"), Is.True);
            Assert.That(InventorySearch.Matches(catalog, "fixture.ore", "arrow"), Is.False);
            Assert.That(InventorySearch.Matches(null, "fixture.ore", "ore"), Is.False);
        }

        [Test]
        public void SlotControlsScaleTheThreeLayersIndependently()
        {
            var theme = UnityEngine.ScriptableObject.CreateInstance<UiTheme>();
            try
            {
                theme.BackgroundTint = 40;
                theme.StoneTexture = 0;
                theme.HoverLight = 15;
                var wash = theme.SlotWashColor(theme.RarityCommon);
                Assert.That(wash.r, Is.EqualTo(theme.RarityCommon.r));
                Assert.That(wash.a, Is.EqualTo(0.4f).Within(0.001f));
                Assert.That(theme.SlotSlateColor.a, Is.Zero);
                Assert.That(theme.SlotHoverColor.a, Is.EqualTo(0.15f).Within(0.001f));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(theme);
            }
        }

        [Test]
        public void CarryMeterSpansToTheHardCapAndReportsTheLoadLevel()
        {
            var normal = CarryLoadPresentation.From(1_800, 2_500, 7_200, 10_000);
            Assert.That(normal.Level, Is.EqualTo(CarryLoadLevel.Normal));
            Assert.That(normal.FillFraction, Is.EqualTo(7_200f / 14_000f).Within(0.0001f));
            Assert.That(normal.FullCapacityMarkerFraction, Is.EqualTo(100f / 140f).Within(0.0001f));
            Assert.That(normal.WeightText, Is.EqualTo("1800 / 2500"));
            Assert.That(normal.LoadPercentText, Is.EqualTo("72%"));
            Assert.That(normal.SpeedPercentText, Is.EqualTo("100%"));

            Assert.That(
                CarryLoadPresentation.From(2_500, 2_500, 10_000, 10_000).Level,
                Is.EqualTo(CarryLoadLevel.Normal));
            var slowed = CarryLoadPresentation.From(3_000, 2_500, 12_000, 6_000);
            Assert.That(slowed.Level, Is.EqualTo(CarryLoadLevel.Slowed));
            Assert.That(slowed.SpeedPercentText, Is.EqualTo("60%"));
            var capped = CarryLoadPresentation.From(3_500, 2_500, 14_000, 2_000);
            Assert.That(capped.Level, Is.EqualTo(CarryLoadLevel.AtHardCap));
            Assert.That(capped.FillFraction, Is.EqualTo(1f));

            // An involuntary death overflow above the cap still fills the bar exactly once.
            var overflow = CarryLoadPresentation.From(4_000, 2_500, 16_000, 2_000);
            Assert.That(overflow.Level, Is.EqualTo(CarryLoadLevel.AtHardCap));
            Assert.That(overflow.FillFraction, Is.EqualTo(1f));

            // The floored ratio of an exact hard cap can stay below 140 percent.
            var flooredCap = CarryLoadPresentation.From(2_801, 2_001, 13_998, 2_000);
            Assert.That(flooredCap.Level, Is.EqualTo(CarryLoadLevel.AtHardCap));
            Assert.That(flooredCap.FillFraction, Is.EqualTo(1f));
            Assert.That(
                CarryLoadPresentation.From(2_800, 2_001, 13_993, 2_010).Level,
                Is.EqualTo(CarryLoadLevel.Slowed));
            Assert.That(
                CarryLoadPresentation.From(0, 0, 14_000, 2_000).Level,
                Is.EqualTo(CarryLoadLevel.AtHardCap));
            Assert.That(
                CarryLoadPresentation.From(10, 2_000, 50, 10_000).LoadPercentText,
                Is.EqualTo("0.5%"));
        }

        [Test]
        public void BlockedEquipmentSlotsNameTheItemThatBlocksThem()
        {
            var bow = CreateItem("fixture.bow", 1);
            var equipment = new[]
            {
                new InventoryEquipmentSlot("main_hand", 2, bow),
                new InventoryEquipmentSlot("off_hand", 3, null),
                new InventoryEquipmentSlot("head", 0, null)
            };

            var blocked = InventorySlotPresentation.FindBlockedEquipmentSlots(catalog, equipment);

            Assert.That(blocked.Keys, Is.EquivalentTo(new[] { "off_hand" }));
            Assert.That(blocked["off_hand"].SlotId, Is.EqualTo("main_hand"));
            Assert.That(blocked["off_hand"].Item, Is.SameAs(bow));

            var swordOnly = new[]
            {
                new InventoryEquipmentSlot("main_hand", 2, CreateItem("fixture.sword", 1)),
                new InventoryEquipmentSlot("off_hand", 3, null)
            };
            Assert.That(InventorySlotPresentation.FindBlockedEquipmentSlots(catalog, swordOnly), Is.Empty);

            // An occupied slot is drawn with its item, never as blocked.
            var occupied = new[]
            {
                new InventoryEquipmentSlot("main_hand", 2, bow),
                new InventoryEquipmentSlot("off_hand", 3, CreateItem("fixture.shield", 1))
            };
            Assert.That(InventorySlotPresentation.FindBlockedEquipmentSlots(catalog, occupied), Is.Empty);
        }

        [Test]
        public void SlotLabelsUseCatalogDisplayNames()
        {
            Assert.That(
                InventorySlotPresentation.AcceptedTagsLabel(catalog, new[] { "potion", "material" }),
                Is.EqualTo("Potion/Material"));
            Assert.That(
                InventorySlotPresentation.AcceptedTagsLabel(catalog, new[] { "unknown_tag" }),
                Is.EqualTo("unknown_tag"));
            Assert.That(
                InventorySlotPresentation.AcceptedTagsLabel(catalog, Array.Empty<string>()),
                Is.Empty);
            Assert.That(
                InventorySlotPresentation.EquipmentSlotName(catalog, "main_hand"),
                Is.EqualTo("Main Hand"));
            Assert.That(
                InventorySlotPresentation.EquipmentSlotName(catalog, "neck"),
                Is.EqualTo("neck"));
            Assert.That(InventorySlotPresentation.QuantityText(1), Is.Empty);
            Assert.That(InventorySlotPresentation.QuantityText(480), Is.EqualTo("480"));
            Assert.That(InventorySlotPresentation.QuantityText(1000), Is.EqualTo("1000"));
        }

        [Test]
        public void ItemTooltipShowsQuantityWeightSlotsAndPolicies()
        {
            var arrows = InventorySlotPresentation.BuildItemTooltip(
                catalog,
                CreateItem("fixture.arrow", 30),
                "Equipped in Ammunition");
            Assert.That(arrows, Does.Contain("<b>Fixture Arrow</b>"));
            Assert.That(
                arrows,
                Does.Contain(Ui("ui/inventory/tooltip-category-quantity", ("category", "Ammunition"), ("quantity", "30"), ("maximum", "60"))));
            Assert.That(arrows, Does.Contain(Ui("ui/inventory/tooltip-weight-each", ("weight", "30"), ("unit", "1"))));
            Assert.That(arrows, Does.Contain(Ui("ui/inventory/tooltip-equips", ("slots", "Ammunition"))));
            Assert.That(arrows, Does.EndWith("Equipped in Ammunition"));
            Assert.That(arrows, Does.Not.Contain(Ui("ui/inventory/tooltip-indestructible")));

            var bow = InventorySlotPresentation.BuildItemTooltip(
                catalog,
                CreateItem("fixture.bow", 1),
                string.Empty);
            Assert.That(
                bow,
                Does.Contain(Ui("ui/inventory/tooltip-equips-blocks", ("slots", "Main Hand"), ("blocked", "Off Hand"))));
            Assert.That(bow, Does.Not.Contain("Not allowed"));
            Assert.That(bow, Does.Contain(Ui("ui/inventory/tooltip-weight", ("weight", "25"))));
            Assert.That(bow, Does.Not.Contain("each"));

            var letter = new InventoryItem(
                Guid.NewGuid(),
                "fixture.letter",
                1,
                1,
                new[]
                {
                    new InventoryPolicy("protected_on_death", "active", "catalog_default"),
                    new InventoryPolicy("insured", "consumed", "insurance_npc")
                });
            var letterTooltip = InventorySlotPresentation.BuildItemTooltip(catalog, letter, null);
            Assert.That(
                letterTooltip,
                Does.Contain(Ui(
                    "ui/inventory/tooltip-policy",
                    ("policy", Ui("ui/inventory/policy-protected-on-death")),
                    ("source", Ui("ui/inventory/protection-catalog-rule")))));
            Assert.That(letterTooltip, Does.Not.Contain(Ui("ui/inventory/policy-insured")));
            Assert.That(letterTooltip, Does.Contain(Ui("ui/inventory/tooltip-indestructible")));
            Assert.That(InventorySlotPresentation.PolicyBadge(letter), Is.EqualTo("P"));
            Assert.That(
                InventorySlotPresentation.PolicyBadge(new InventoryItem(
                    Guid.NewGuid(),
                    "fixture.ring",
                    1,
                    1,
                    new[]
                    {
                        new InventoryPolicy("protected_on_death", "active", "quest_grant"),
                        new InventoryPolicy("insured", "active", "insurance_npc")
                    })),
                Is.EqualTo("PI"));
            Assert.That(InventorySlotPresentation.PolicyBadge(CreateItem("fixture.ore", 5)), Is.Empty);
            Assert.That(
                InventorySlotPresentation.BuildItemTooltip(catalog, CreateItem("fixture.missing", 2), "Bank slot 1"),
                Is.EqualTo("<b>fixture.missing</b>\n" + Ui("ui/inventory/tooltip-quantity", ("quantity", "2")) + "\nBank slot 1"));
        }

        [Test]
        public void ItemTooltipListsTheStatsBetweenTheSlotsAndThePolicies()
        {
            var tunic = new InventoryItem(
                Guid.NewGuid(),
                "fixture.tunic",
                1,
                1,
                new[] { new InventoryPolicy("protected_on_death", "active", "catalog_default") });
            var tooltip = InventorySlotPresentation.BuildItemTooltip(catalog, tunic, "Equipped in Body");

            var equips = Ui("ui/inventory/tooltip-equips", ("slots", "Body"));
            var health = Ui("ui/inventory/tooltip-stat", ("sign", "+"), ("value", "5"), ("stat", "Health"));
            var armor = Ui("ui/inventory/tooltip-stat", ("sign", "+"), ("value", "2"), ("stat", "Armor"));
            var policy = Ui(
                "ui/inventory/tooltip-policy",
                ("policy", Ui("ui/inventory/policy-protected-on-death")),
                ("source", Ui("ui/inventory/protection-catalog-rule")));
            var gearPower = Ui("ui/inventory/tooltip-gear-power", ("power", "9"));
            Assert.That(health, Is.EqualTo("+5 Health"));
            Assert.That(
                tooltip,
                Does.Contain(
                    equips + "\n" + health + "\n" + armor + "\n" + gearPower + "\n" + policy + "\nEquipped in Body"));

            // An item without stats, such as the arrows, gets no stat line.
            Assert.That(
                InventorySlotPresentation.BuildItemTooltip(catalog, CreateItem("fixture.arrow", 30), null),
                Does.Not.Contain("+"));
        }

        [Test]
        public void ItemTooltipShowsAWeaponsDamageAndTheGearPower()
        {
            var sword = InventorySlotPresentation.BuildItemTooltip(catalog, CreateItem("fixture.sword", 1), "Equipped in Main Hand");
            var equips = Ui("ui/inventory/tooltip-equips", ("slots", "Main Hand or Off Hand"));
            var damage = Ui("ui/inventory/tooltip-weapon-damage", ("minimum", "6"), ("maximum", "12"));
            var speed = Ui("ui/inventory/tooltip-weapon-speed", ("speed", "1.80"));
            var perSecond = Ui("ui/inventory/tooltip-weapon-dps", ("dps", "5.0"));
            var offHand = Ui("ui/inventory/tooltip-weapon-off-hand", ("percent", "50"));
            var power = Ui("ui/inventory/tooltip-gear-power", ("power", "30"));
            Assert.That(damage, Is.EqualTo("6-12 Damage"));
            Assert.That(speed, Is.EqualTo("Speed 1.80"));
            Assert.That(perSecond, Is.EqualTo("5.0 damage per second"));
            Assert.That(offHand, Is.EqualTo("Off hand: 50% damage"));
            Assert.That(power, Is.EqualTo("Gear Power 30"));

            // The sword fits the off hand too, so it tells the share of its damage it deals there.
            Assert.That(
                sword,
                Does.Contain(
                    equips + "\n" + damage + "\n" + speed + "\n" + perSecond + "\n" + offHand + "\n" + power
                    + "\nEquipped in Main Hand"));
            Assert.That(sword, Does.Not.Contain("mana"));

            // A player sees a whole number: the bow's 35.0 shows as 35. The bow fits the main hand
            // alone and has no off-hand line, nor has the shield, which is no weapon.
            var bow = InventorySlotPresentation.BuildItemTooltip(catalog, CreateItem("fixture.bow", 1), null);
            Assert.That(bow, Does.Not.Contain(offHand));
            Assert.That(
                InventorySlotPresentation.BuildItemTooltip(catalog, CreateItem("fixture.shield", 1), null),
                Does.Not.Contain(offHand));
            Assert.That(bow, Does.Contain("\n" + Ui("ui/inventory/tooltip-gear-power", ("power", "35"))));
            Assert.That(bow, Does.Not.Contain("35.0"));

            // The stats come between the damage and the Gear Power, and an item without stats or
            // damage, such as the arrows, has no Gear Power line.
            var tunic = InventorySlotPresentation.BuildItemTooltip(catalog, CreateItem("fixture.tunic", 1), null);
            Assert.That(
                tunic,
                Does.Contain(
                    Ui("ui/inventory/tooltip-stat", ("sign", "+"), ("value", "2"), ("stat", "Armor"))
                    + "\n" + Ui("ui/inventory/tooltip-gear-power", ("power", "9"))));
            Assert.That(
                InventorySlotPresentation.BuildItemTooltip(catalog, CreateItem("fixture.arrow", 30), null),
                Does.Not.Contain("Gear Power"));
        }

        [Test]
        public void WeaponLinesShowTheRangeTheSpeedAndTheDamagePerSecond()
        {
            var texts = FixtureTexts.Ui();

            // A whole interval still shows two decimals, and 43 / 2 / 3 = 7.17 shows as 7.2.
            var slow = new ItemWeaponEntry { WeaponFamily = "blade", MinimumDamage = 16, MaximumDamage = 27, AttackIntervalSeconds = 3f };
            Assert.That(InventorySlotPresentation.WeaponDamageLine(texts, slow), Is.EqualTo("16-27 Damage"));
            Assert.That(InventorySlotPresentation.WeaponSpeedLine(texts, slow), Is.EqualTo("Speed 3.00"));
            Assert.That(InventorySlotPresentation.WeaponDamagePerSecondLine(texts, slow), Is.EqualTo("7.2 damage per second"));

            // 13 / 2.2 = 5.91 shows as 5.9.
            var quick = new ItemWeaponEntry { WeaponFamily = "blade", MinimumDamage = 10, MaximumDamage = 16, AttackIntervalSeconds = 2.2f };
            Assert.That(InventorySlotPresentation.WeaponSpeedLine(texts, quick), Is.EqualTo("Speed 2.20"));
            Assert.That(InventorySlotPresentation.WeaponDamagePerSecondLine(texts, quick), Is.EqualTo("5.9 damage per second"));

            Assert.That(InventorySlotPresentation.WeaponDamageLine(texts, null), Is.Empty);
            Assert.That(InventorySlotPresentation.WeaponSpeedLine(texts, null), Is.Empty);
            Assert.That(InventorySlotPresentation.WeaponDamagePerSecondLine(texts, null), Is.Empty);
        }

        // The arrows show what they add to every shot where a weapon shows its damage: after the
        // equips line.
        [Test]
        public void ItemTooltipShowsWhatAmmunitionAddsToEveryShot()
        {
            var arrows = InventorySlotPresentation.BuildItemTooltip(catalog, CreateItem("fixture.arrow", 30), "Equipped in Ammunition");
            var equips = Ui("ui/inventory/tooltip-equips", ("slots", "Ammunition"));
            var adds = Ui("ui/inventory/tooltip-ammunition-damage", ("minimum", "1"), ("maximum", "3"));
            Assert.That(adds, Is.EqualTo("Adds 1-3 Damage"));
            Assert.That(arrows, Does.Contain(equips + "\n" + adds + "\nEquipped in Ammunition"));

            // A weapon has no ammunition line.
            Assert.That(
                InventorySlotPresentation.BuildItemTooltip(catalog, CreateItem("fixture.bow", 1), null),
                Does.Not.Contain("Adds"));
        }

        // Arrows have no Gear Power of their own: their tooltip shows what they give with the bow
        // in the main hand, 1-3 at the fixture bow's speed of 2.4 s, and nothing with a sword in
        // hand or with an empty hand.
        [Test]
        public void AmmunitionTooltipShowsItsGearPowerWithTheBowInTheMainHand()
        {
            var arrow = CreateItem("fixture.arrow", 30);
            var bow = CreateItem("fixture.bow", 1);
            var withBow = Ui(
                "ui/inventory/tooltip-gear-power-with",
                ("power", "5"),
                ("weapon", catalog.GetDisplayName("fixture.bow")));
            var adds = Ui("ui/inventory/tooltip-ammunition-damage", ("minimum", "1"), ("maximum", "3"));

            Assert.That(withBow, Does.StartWith("Gear Power 5 with "));
            Assert.That(
                InventorySlotPresentation.BuildItemTooltip(catalog, arrow, "Equipped in Ammunition", bow),
                Does.Contain(adds + "\n" + withBow + "\nEquipped in Ammunition"));
            Assert.That(
                InventorySlotPresentation.BuildItemTooltip(catalog, arrow, null, CreateItem("fixture.sword", 1)),
                Does.Not.Contain("Gear Power"));
            Assert.That(InventorySlotPresentation.BuildItemTooltip(catalog, arrow, null), Does.Not.Contain("Gear Power"));

            // The bow keeps its own number, whatever arrows there are.
            Assert.That(
                InventorySlotPresentation.BuildItemTooltip(catalog, bow, null, bow),
                Does.Contain(Ui("ui/inventory/tooltip-gear-power", ("power", "35"))).And.Not.Contain(" with "));
        }

        // Without a snapshot there is no main hand, and without its parts the line is empty.
        [Test]
        public void TheAmmunitionGearPowerLineIsEmptyWithoutItsParts()
        {
            Assert.That(InventorySlotPresentation.MainHandItem(null), Is.Null);
            Assert.That(InventorySlotPresentation.AmmunitionGearPowerLine(catalog, null, CreateItem("fixture.bow", 1)), Is.Empty);
            Assert.That(InventorySlotPresentation.AmmunitionGearPowerLine(null, null, null), Is.Empty);
        }

        [Test]
        public void AmmunitionLineShowsTheRangeAndNothingForAmmunitionThatAddsNothing()
        {
            var texts = FixtureTexts.Ui();

            Assert.That(
                InventorySlotPresentation.AmmunitionDamageLine(texts, new ItemAmmunitionEntry { AmmunitionFamily = "arrow", MinimumDamage = 2, MaximumDamage = 5 }),
                Is.EqualTo("Adds 2-5 Damage"));
            Assert.That(
                InventorySlotPresentation.AmmunitionDamageLine(texts, new ItemAmmunitionEntry { AmmunitionFamily = "arrow", MinimumDamage = 0, MaximumDamage = 1 }),
                Is.EqualTo("Adds 0-1 Damage"));
            Assert.That(
                InventorySlotPresentation.AmmunitionDamageLine(texts, new ItemAmmunitionEntry { AmmunitionFamily = "arrow", MinimumDamage = 0, MaximumDamage = 0 }),
                Is.Empty);
            Assert.That(InventorySlotPresentation.AmmunitionDamageLine(texts, null), Is.Empty);
        }

        [Test]
        public void StatLineShowsAChanceInPercentAndALossWithAMinus()
        {
            Assert.That(
                InventorySlotPresentation.StatLine(catalog, new ItemStatValueEntry { StatId = "dodge_chance", Value = 1 }),
                Is.EqualTo("+1 % Dodge Chance"));
            Assert.That(
                InventorySlotPresentation.StatLine(catalog, new ItemStatValueEntry { StatId = "magic_power", Value = -3 }),
                Is.EqualTo("-3 Magic Power"));
            Assert.That(
                InventorySlotPresentation.StatLine(catalog, new ItemStatValueEntry { StatId = "block_chance", Value = -2 }),
                Is.EqualTo("-2 % Block Chance"));
            Assert.That(InventorySlotPresentation.StatLine(catalog, null), Is.Empty);
        }

        // A text of the checked-in ui table with its named values, as the player reads it.
        private static string Ui(string key, params (string Name, string Value)[] values)
        {
            return FixtureTexts.Ui().Format(
                key,
                values.Select(value => MessageArgument.Text(value.Name, value.Value)).ToArray());
        }

        private static InventoryItem CreateItem(string definitionId, int quantity)
        {
            return new InventoryItem(
                Guid.NewGuid(),
                definitionId,
                quantity,
                1,
                Array.Empty<InventoryPolicy>());
        }
    }
}
