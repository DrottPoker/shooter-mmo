using Mmorpg.Testing.Content;
using Mmorpg.Tools.ItemCatalogCompiler;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Text;

namespace Mmorpg.Shared.Tests;

public sealed class ItemCatalogTests
{
    private static readonly string[] RepresentativeDefinitionIds =
    [
        "ammunition.bronze_arrow",
        "armor.heater_shield",
        "armor.leather_boots",
        "armor.leather_gloves",
        "armor.leather_jerkin",
        "armor.nasal_helm",
        "bag.travelers_pack",
        "clothing.blue_wool_cloak",
        "clothing.blue_wool_hood",
        "clothing.blue_wool_robe",
        "clothing.linen_shirt",
        "clothing.long_linen_shirt",
        "clothing.net_shirt",
        "clothing.red_wool_cloak",
        "clothing.red_wool_hood",
        "clothing.red_wool_robe",
        "clothing.wool_cloak",
        "clothing.wool_hood",
        "clothing.wool_robe",
        "clothing.wool_trousers",
        "food.cooked_trout",
        "jewelry.copper_ring",
        "material.iron_ore",
        "material.oak_log",
        "material.wolf_pelt",
        "potion.minor_healing",
        "quest_item.alpha_fang",
        "quest_item.sealed_letter",
        "quest_item.wolf_fang",
        "tool.starter_pickaxe",
        "tool.woodcutting_axe",
        "weapon.iron_greataxe",
        "weapon.iron_sword",
        "weapon.oak_staff",
        "weapon.training_shortbow"
    ];

    [Fact]
    public void CheckedInCatalogContainsEveryRepresentativeDefinitionAndMatchesRuntime()
    {
        var catalog = ItemCatalogTestData.Compile();

        Assert.Equal(ItemCatalogFormat.Version, catalog.FormatVersion);
        Assert.Equal("core", catalog.CatalogId);
        Assert.Equal(64, catalog.Revision.Length);
        Assert.Equal(
            RepresentativeDefinitionIds,
            catalog.Definitions.Select(definition => definition.Id));
        Assert.Equal(1, Definition(catalog, "ammunition.bronze_arrow").UnitWeight);
        Assert.Equal(80, Definition(catalog, "weapon.training_shortbow").UnitWeight);
        Assert.Equal(500, Definition(catalog, "bag.travelers_pack").Bag.CarryCapacityBonus);
        Assert.Equal(2000, catalog.Character.BaseCarryCapacity);
        Assert.Equal(1000, catalog.EquipmentSlots.Single(slot => slot.Id == "ammunition").MaximumQuantity);
        Assert.Equal(
            [
                "head",
                "neck",
                "shoulders",
                "back",
                "body",
                "legs",
                "hands",
                "feet",
                "main_hand",
                "off_hand",
                "ammunition",
                "ring_1",
                "ring_2",
                "tool",
                "bag"
            ],
            catalog.EquipmentSlots.Select(slot => slot.Id));
        Assert.Equal(1, catalog.EquipmentSlots.Single(slot => slot.Id == "shoulders").MaximumQuantity);
        // Cloaks are achievement rewards worn from their own window later, so no item equips
        // to the Back slot and no vendor sells a cloak.
        Assert.DoesNotContain(catalog.Definitions, definition => definition.EquipmentSlots.Contains("back"));
        Assert.Empty(Definition(catalog, "clothing.wool_cloak").EquipmentSlots);
        Assert.DoesNotContain(
            catalog.Vendors.SelectMany(vendor => vendor.Offers),
            offer => offer.DefinitionId.EndsWith("_cloak", StringComparison.Ordinal));
        Assert.Equal(4, catalog.WeaponFamilies.Length);
        var bow = catalog.WeaponFamilies.Single(family => family.Id == "bow");
        Assert.Equal(
            ("bow", CombatStyleIds.Ranged, "arrow", 30f, 0.8f),
            (bow.Id, bow.CombatStyle, bow.AmmunitionFamily, bow.ProjectileSpeed, bow.WindupSeconds));
        // A melee family fires nothing and hits at once when its windup ends.
        var sword = catalog.WeaponFamilies.Single(family => family.Id == "sword");
        Assert.Equal(
            (CombatStyleIds.Melee, string.Empty, 0f, 0.35f),
            (sword.CombatStyle, sword.AmmunitionFamily, sword.ProjectileSpeed, sword.WindupSeconds));
        var axe = catalog.WeaponFamilies.Single(family => family.Id == "axe");
        Assert.Equal(
            (CombatStyleIds.Melee, string.Empty, 0f, 0.6f),
            (axe.CombatStyle, axe.AmmunitionFamily, axe.ProjectileSpeed, axe.WindupSeconds));
        var greataxe = Definition(catalog, "weapon.iron_greataxe");
        Assert.Equal(
            ("axe", DamageTypeIds.Normal, 16, 27, 3.0f, 2.5f),
            (greataxe.Weapon.WeaponFamily, greataxe.Weapon.DamageType, greataxe.Weapon.MinimumDamage,
                greataxe.Weapon.MaximumDamage, greataxe.Weapon.AttackIntervalSeconds, greataxe.Weapon.Range));
        Assert.Equal((180, 180L), (greataxe.UnitWeight, greataxe.Value));
        Assert.Equal(new[] { "off_hand" }, greataxe.BlockedEquipmentSlots);
        var shortbow = Definition(catalog, "weapon.training_shortbow").Weapon;
        Assert.Equal(
            ("bow", DamageTypeIds.Normal, 10, 18),
            (shortbow.WeaponFamily, shortbow.DamageType, shortbow.MinimumDamage, shortbow.MaximumDamage));
        Assert.Equal((2.4f, 10f), (shortbow.AttackIntervalSeconds, shortbow.Range));
        var ironSword = Definition(catalog, "weapon.iron_sword").Weapon;
        Assert.Equal(
            ("sword", DamageTypeIds.Normal, 11, 19),
            (ironSword.WeaponFamily, ironSword.DamageType, ironSword.MinimumDamage, ironSword.MaximumDamage));
        Assert.Equal((2.4f, 2.5f), (ironSword.AttackIntervalSeconds, ironSword.Range));
        // A magic family fires a bolt without ammunition, and only its weapons cost mana.
        var staffFamily = catalog.WeaponFamilies.Single(family => family.Id == "staff");
        Assert.Equal(
            (CombatStyleIds.Magic, string.Empty, 20f, 0.15f),
            (staffFamily.CombatStyle, staffFamily.AmmunitionFamily, staffFamily.ProjectileSpeed, staffFamily.WindupSeconds));
        var oakStaff = Definition(catalog, "weapon.oak_staff");
        Assert.Equal(
            ("staff", DamageTypeIds.Normal, 10, 18, 5),
            (oakStaff.Weapon.WeaponFamily, oakStaff.Weapon.DamageType, oakStaff.Weapon.MinimumDamage,
                oakStaff.Weapon.MaximumDamage, oakStaff.Weapon.ManaCost));
        Assert.Equal((2.4f, 10f), (oakStaff.Weapon.AttackIntervalSeconds, oakStaff.Weapon.Range));
        Assert.Equal(new[] { "off_hand" }, oakStaff.BlockedEquipmentSlots);
        Assert.Equal((0, 0), (shortbow.ManaCost, ironSword.ManaCost));
        var arrow = Definition(catalog, "ammunition.bronze_arrow").Ammunition;
        Assert.Equal(("arrow", 5), (arrow.AmmunitionFamily, arrow.DamageBonusPercent));
        Assert.All(catalog.Definitions, definition =>
        {
            Assert.Equal(64, definition.StructuralFingerprint.Length);
            Assert.Equal(1, definition.RequiredCharacterLevel);
        });
        Assert.Equal(
            ItemCatalogJson.SerializeRuntime(catalog),
            NormalizeLineEndings(ItemCatalogTestData.RuntimeJson));
    }

    [Fact]
    public void CatalogRevisionIsIndependentOfAuthoringOrder()
    {
        var firstAuthoring = ItemCatalogTestData.LoadAuthoring();
        var reorderedAuthoring = ItemCatalogTestData.LoadAuthoring();
        Array.Reverse(reorderedAuthoring.Categories);
        Array.Reverse(reorderedAuthoring.Tags);
        Array.Reverse(reorderedAuthoring.Definitions);
        Array.Reverse(reorderedAuthoring.Retired.EquipmentSlots);
        foreach (var definition in reorderedAuthoring.Definitions)
        {
            Array.Reverse(definition.Tags);
            Array.Reverse(definition.EquipmentSlots);
            Array.Reverse(definition.BlockedEquipmentSlots);
            Array.Reverse(definition.DefaultPolicies);
            if (definition.Bag is null)
            {
                continue;
            }

            Array.Reverse(definition.Bag.Slots);
            foreach (var slot in definition.Bag.Slots)
            {
                Array.Reverse(slot.AcceptedTags);
            }
        }

        var first = ItemCatalogCompiler.Compile(firstAuthoring);
        var reordered = ItemCatalogCompiler.Compile(reorderedAuthoring);

        Assert.Equal(first.Revision, reordered.Revision);
        Assert.Equal(
            first.Definitions.Select(definition => definition.StructuralFingerprint),
            reordered.Definitions.Select(definition => definition.StructuralFingerprint));
    }

    // Equipment slots are listed in display order, so their order is part of the revision
    // but never of a structural fingerprint.
    [Fact]
    public void EquipmentSlotDisplayOrderChangesOnlyTheRevision()
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        var original = ItemCatalogCompiler.Compile(authoring);
        Array.Reverse(authoring.EquipmentSlots);

        var reordered = ItemCatalogCompiler.Compile(authoring);

        Assert.NotEqual(original.Revision, reordered.Revision);
        Assert.Equal(
            original.EquipmentSlots.Select(slot => slot.Id).Reverse(),
            reordered.EquipmentSlots.Select(slot => slot.Id));
        Assert.Equal(
            original.Definitions.Select(definition => definition.StructuralFingerprint),
            reordered.Definitions.Select(definition => definition.StructuralFingerprint));
    }

    [Fact]
    public void ATextChangeChangesNeitherTheCompiledCatalogNorItsRevision()
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        var original = ItemCatalogCompiler.Compile(authoring);
        var originalTexts = ContentText.FromItemCatalog(authoring);
        authoring.Definitions.Single(definition => definition.Id == "material.iron_ore")
            .DisplayName = "Iron Ore Sample";
        authoring.Categories[0].DisplayName = "Renamed Category";
        authoring.Tags[0].DisplayName = "Renamed Tag";
        authoring.ToolKinds[0].DisplayName = "Renamed Tool Kind";
        authoring.EquipmentSlots[0].DisplayName = "Renamed Slot";
        authoring.WeaponFamilies[0].DisplayName = "Renamed Weapon Family";
        authoring.AmmunitionFamilies[0].DisplayName = "Renamed Ammunition Family";
        authoring.Stats[0].DisplayName = "Renamed Stat";
        authoring.Vendors[0].DisplayName = "Renamed Vendor";
        authoring.Economy.CurrencyDisplayName = "Renamed Coin";

        var changed = ItemCatalogCompiler.Compile(authoring);

        // Only the text table follows the names.
        Assert.Equal(original.Revision, changed.Revision);
        Assert.Equal(ItemCatalogJson.SerializeRuntime(original), ItemCatalogJson.SerializeRuntime(changed));
        Assert.NotEqual(originalTexts.Revision, ContentText.FromItemCatalog(authoring).Revision);
    }

    // The compiled catalog holds rules only, so no server and no revision depends on a name.
    [Fact]
    public void TheCompiledCatalogCarriesNoText()
    {
        var catalog = ItemCatalogTestData.Compile();

        Assert.Null(catalog.Economy.CurrencyDisplayName);
        Assert.All(catalog.Categories, entry => Assert.Null(entry.DisplayName));
        Assert.All(catalog.Tags, entry => Assert.Null(entry.DisplayName));
        Assert.All(catalog.ToolKinds, entry => Assert.Null(entry.DisplayName));
        Assert.All(catalog.EquipmentSlots, entry => Assert.Null(entry.DisplayName));
        Assert.All(catalog.WeaponFamilies, entry => Assert.Null(entry.DisplayName));
        Assert.All(catalog.AmmunitionFamilies, entry => Assert.Null(entry.DisplayName));
        Assert.All(catalog.Stats, entry => Assert.Null(entry.DisplayName));
        Assert.DoesNotContain("isplayName", ItemCatalogJson.SerializeRuntime(catalog), StringComparison.Ordinal);
    }

    [Fact]
    public void ACompiledCatalogWithTextIsRefused()
    {
        var catalog = ItemCatalogTestData.Compile();
        Assert.Equal(catalog.Revision, ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(catalog).Revision);

        catalog.Categories[0].DisplayName = "Smuggled Name";
        catalog.Economy.CurrencyDisplayName = "Smuggled Coin";
        catalog.Stats[0].DisplayName = "Smuggled Stat";

        var errors = Assert.Throws<ItemCatalogValidationException>(
            () => ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(catalog)).Errors;
        Assert.Contains(errors, error => error.StartsWith("categories[0].displayName must be absent", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.StartsWith("stats[0].displayName must be absent", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.StartsWith("economy.currencyDisplayName must be absent", StringComparison.Ordinal));
    }

    [Fact]
    public void AuthoredContentNeedsEveryName()
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        authoring.Definitions[0].DisplayName = null;
        authoring.Vendors[0].DisplayName = " ";
        authoring.Economy.CurrencyDisplayName = new string('c', ItemCatalogFormat.MaximumCurrencyDisplayNameLength + 1);
        authoring.Stats[2].DisplayName = null;

        var errors = Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(authoring)).Errors;
        Assert.Contains(errors, error => error.StartsWith("stats[2].displayName is required", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.StartsWith("definitions[0].displayName is required", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.StartsWith("vendors[0].displayName is required", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.StartsWith("economy.currencyDisplayName is required", StringComparison.Ordinal));
    }

    [Fact]
    public void StructuralChangeChangesDefinitionFingerprint()
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        var original = ItemCatalogCompiler.Compile(authoring);
        authoring.Definitions.Single(definition => definition.Id == "material.iron_ore")
            .UnitWeight++;

        var changed = ItemCatalogCompiler.Compile(authoring);

        Assert.NotEqual(original.Revision, changed.Revision);
        Assert.NotEqual(
            Definition(original, "material.iron_ore").StructuralFingerprint,
            Definition(changed, "material.iron_ore").StructuralFingerprint);
    }

    // Pinned when the Secure Container left the catalog. SecureContainerRemovalMigration
    // restamps stored fingerprints to these values, and a format change that adds no
    // structural field must keep every persisted definition compatible.
    [Fact]
    public void StructuralFingerprintsDoNotDependOnTheCatalogFormatVersion()
    {
        var catalog = ItemCatalogTestData.Compile();

        Assert.Equal(4, ItemCatalogFormat.StructuralFingerprintVersion);
        Assert.Equal(
            "1b88be65bb0f83ee0d89743e20df4dcda649cd6ef76e53d05d088c9d0893b708",
            Definition(catalog, "weapon.training_shortbow").StructuralFingerprint);
    }

    [Fact]
    public void CombatDataAndLevelRequirementsChangeOnlyTheRevision()
    {
        var original = ItemCatalogTestData.Compile();
        var authoring = ItemCatalogTestData.LoadAuthoring();
        var shortbow = AuthoringDefinition(authoring, "weapon.training_shortbow");
        shortbow.Weapon.MaximumDamage++;
        shortbow.RequiredCharacterLevel = 5;
        authoring.WeaponFamilies.Single(family => family.Id == "bow").ProjectileSpeed = 40f;

        var changed = ItemCatalogCompiler.Compile(authoring);

        Assert.NotEqual(original.Revision, changed.Revision);
        Assert.Equal(
            original.Definitions.Select(definition => definition.StructuralFingerprint),
            changed.Definitions.Select(definition => definition.StructuralFingerprint));
    }

    [Theory]
    [InlineData("missing-weapon", "uses category 'weapon' but has no weapon block")]
    [InlineData("weapon-on-material", "has a weapon block but does not use category 'weapon'")]
    [InlineData("unknown-weapon-family", "references unknown weapon family")]
    [InlineData("unknown-damage-type", ".weapon.damageType must be")]
    [InlineData("inverted-damage", ".weapon.minimumDamage and maximumDamage")]
    [InlineData("zero-damage", ".weapon.minimumDamage and maximumDamage")]
    [InlineData("short-interval", ".weapon.attackIntervalSeconds")]
    [InlineData("nan-range", ".weapon.range")]
    [InlineData("missing-ammunition", "uses category 'ammunition' but has no ammunition block")]
    [InlineData("unknown-ammunition-family", "references unknown ammunition family")]
    [InlineData("negative-bonus", ".ammunition.damageBonusPercent")]
    [InlineData("level-zero", ".requiredCharacterLevel must be between 1")]
    [InlineData("level-above-cap", ".requiredCharacterLevel must be between 1")]
    [InlineData("ranged-without-ammunition", "weaponFamilies[bow].ammunitionFamily references unknown ammunition family")]
    [InlineData("ranged-without-speed", "projectileSpeed must be positive for a ranged family")]
    [InlineData("melee-with-ammunition", "ammunitionFamily must be empty unless the style is ranged")]
    [InlineData("melee-with-speed", "projectileSpeed must be 0 for a melee family")]
    [InlineData("unknown-style", "combatStyle must be melee, ranged, or magic")]
    [InlineData("duplicate-weapon-family", "weaponFamilies contains duplicate id 'bow'")]
    [InlineData("missing-weapon-families", "weaponFamilies is required")]
    [InlineData("magic-without-mana-cost", ".weapon.manaCost must be between 1")]
    [InlineData("magic-mana-cost-too-high", ".weapon.manaCost must be between 1")]
    [InlineData("ranged-with-mana-cost", ".weapon.manaCost must be 0 unless the weapon family is magic")]
    [InlineData("missing-mana-cost", ".weapon.manaCost must be 0 unless the weapon family is magic")]
    [InlineData("missing-windup", "weaponFamilies[bow].windupSeconds must be between 0 and 5")]
    [InlineData("negative-windup", "weaponFamilies[bow].windupSeconds must be between 0 and 5")]
    [InlineData("windup-too-long", "weaponFamilies[bow].windupSeconds must be between 0 and 5")]
    [InlineData("interval-within-windup", ".weapon.attackIntervalSeconds must be longer than the windup of its weapon family, 0.8 s")]
    public void InvalidCombatDataFailsValidation(string mutation, string expectedError)
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        var shortbow = AuthoringDefinition(authoring, "weapon.training_shortbow");
        var arrow = AuthoringDefinition(authoring, "ammunition.bronze_arrow");
        var ore = AuthoringDefinition(authoring, "material.iron_ore");
        var bow = authoring.WeaponFamilies.Single(family => family.Id == "bow");
        var staff = AuthoringDefinition(authoring, "weapon.oak_staff");
        // The bow's place among the families depends on the content, not on the rule.
        expectedError = expectedError.Replace(
            "[bow]",
            "[" + Array.IndexOf(authoring.WeaponFamilies, bow) + "]",
            StringComparison.Ordinal);
        switch (mutation)
        {
            case "missing-windup":
                bow.WindupSeconds = -1f;
                break;
            case "negative-windup":
                bow.WindupSeconds = -0.1f;
                break;
            case "windup-too-long":
                bow.WindupSeconds = CombatContentRules.MaximumWindupSeconds + 0.1f;
                break;
            case "interval-within-windup":
                shortbow.Weapon.AttackIntervalSeconds = 0.8f;
                break;
            case "magic-without-mana-cost":
                staff.Weapon.ManaCost = 0;
                break;
            case "magic-mana-cost-too-high":
                staff.Weapon.ManaCost = CombatContentRules.MaximumMana + 1;
                break;
            case "ranged-with-mana-cost":
                shortbow.Weapon.ManaCost = 5;
                break;
            case "missing-mana-cost":
                shortbow.Weapon.ManaCost = -1;
                break;
            case "missing-weapon":
                shortbow.Weapon = null;
                break;
            case "weapon-on-material":
                ore.Weapon = shortbow.Weapon;
                break;
            case "unknown-weapon-family":
                shortbow.Weapon.WeaponFamily = "crossbow";
                break;
            case "unknown-damage-type":
                shortbow.Weapon.DamageType = "lightning";
                break;
            case "inverted-damage":
                shortbow.Weapon.MinimumDamage = shortbow.Weapon.MaximumDamage + 1;
                break;
            case "zero-damage":
                shortbow.Weapon.MinimumDamage = 0;
                shortbow.Weapon.MaximumDamage = 0;
                break;
            case "short-interval":
                shortbow.Weapon.AttackIntervalSeconds = 0.1f;
                break;
            case "nan-range":
                shortbow.Weapon.Range = float.NaN;
                break;
            case "missing-ammunition":
                arrow.Ammunition = null;
                break;
            case "unknown-ammunition-family":
                arrow.Ammunition.AmmunitionFamily = "bolt";
                break;
            case "negative-bonus":
                arrow.Ammunition.DamageBonusPercent = -1;
                break;
            case "level-zero":
                ore.RequiredCharacterLevel = 0;
                break;
            case "level-above-cap":
                shortbow.RequiredCharacterLevel = CombatContentRules.MaximumCharacterLevel + 1;
                break;
            case "ranged-without-ammunition":
                bow.AmmunitionFamily = "bolt";
                break;
            case "ranged-without-speed":
                bow.ProjectileSpeed = 0f;
                break;
            case "melee-with-ammunition":
                bow.CombatStyle = CombatStyleIds.Melee;
                bow.ProjectileSpeed = 0f;
                break;
            case "melee-with-speed":
                bow.CombatStyle = CombatStyleIds.Melee;
                bow.AmmunitionFamily = string.Empty;
                break;
            case "unknown-style":
                bow.CombatStyle = "siege";
                break;
            case "duplicate-weapon-family":
                authoring.WeaponFamilies = [bow, bow];
                break;
            case "missing-weapon-families":
                authoring.WeaponFamilies = null;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        var exception = Assert.Throws<ItemCatalogValidationException>(
            () => ItemCatalogCompiler.Compile(authoring));

        Assert.Contains(
            exception.Errors,
            error => error.Contains(expectedError, StringComparison.Ordinal));
    }

    // The first values of today's items, as Gear Stats in GAME_DESIGN.md lists them.
    [Fact]
    public void CheckedInCatalogHasEveryCodedStatAndTheFirstItemValues()
    {
        var catalog = ItemCatalogTestData.Compile();

        Assert.Equal(GearStatIds.All, catalog.Stats.Select(stat => stat.Id));
        var health = catalog.Stats.Single(stat => stat.Id == GearStatIds.Health);
        Assert.Equal((100, 0, 100), (health.BaseValue, health.HighestValue, health.GearPowerValueHundredths));
        var dodge = catalog.Stats.Single(stat => stat.Id == GearStatIds.DodgeChance);
        Assert.Equal((0, 10, 300), (dodge.BaseValue, dodge.HighestValue, dodge.GearPowerValueHundredths));
        Assert.Equal(
            [(GearStatIds.Health, 10), (GearStatIds.Armor, 4)],
            Definition(catalog, "armor.leather_jerkin").Stats.Select(stat => (stat.StatId, stat.Value)));
        Assert.Equal(
            [(GearStatIds.Armor, 3), (GearStatIds.BlockChance, 10)],
            Definition(catalog, "armor.heater_shield").Stats.Select(stat => (stat.StatId, stat.Value)));
        Assert.Empty(Definition(catalog, "weapon.iron_sword").Stats);
        Assert.Contains(
            ContentText.FromItemCatalog(ItemCatalogTestData.LoadAuthoring()).Entries,
            entry => entry.Key == "stat/armor/name" && entry.Text == "Armor");
    }

    [Theory]
    [InlineData("missing-stats", "stats is required.")]
    [InlineData("invalid-stat-id", "stats[{armor}].id must be a canonical lowercase identifier.")]
    [InlineData("duplicate-stat", "stats contains duplicate id 'armor'.")]
    [InlineData("unknown-stat", "stats[12].id references unknown stat 'luck'.")]
    [InlineData("missing-coded-stat", "stats is missing required id 'dodge_chance'.")]
    [InlineData("negative-base", "stats[{armor}].baseValue is required and must be between 0 and 1000000.")]
    [InlineData("base-too-high", "stats[{armor}].baseValue is required and must be between 0 and 1000000.")]
    [InlineData("health-base-zero", "stats[{health}].baseValue must be at least 1 for health.")]
    [InlineData("negative-highest", "stats[{armor}].highestValue is required and must be between 0 and 1000000.")]
    [InlineData("highest-too-high", "stats[{armor}].highestValue is required and must be between 0 and 1000000.")]
    [InlineData("highest-below-base", "stats[{mana}].highestValue must be 0 for none or at least baseValue.")]
    [InlineData("chance-without-highest", "stats[{critical_chance}].highestValue must be between 1 and 100 for a chance.")]
    [InlineData("chance-above-hundred", "stats[{critical_chance}].highestValue must be between 1 and 100 for a chance.")]
    [InlineData("negative-gear-power-value", "stats[{armor}].gearPowerValueHundredths is required and must be between 0 and 100000.")]
    [InlineData("gear-power-value-too-high", "stats[{armor}].gearPowerValueHundredths is required and must be between 0 and 100000.")]
    [InlineData("missing-item-stats", "definitions[{tunic}].stats is required.")]
    [InlineData("unknown-item-stat", "definitions[{tunic}].stats[1].statId references unknown stat 'luck'.")]
    [InlineData("duplicate-item-stat", "definitions[{tunic}].stats contains duplicate stat 'health'.")]
    [InlineData("zero-item-stat", "definitions[{tunic}].stats[1].value must not be 0 and must be between -1000000 and 1000000.")]
    [InlineData("item-stat-too-high", "definitions[{tunic}].stats[1].value must not be 0 and must be between -1000000 and 1000000.")]
    [InlineData("item-stat-too-low", "definitions[{tunic}].stats[1].value must not be 0 and must be between -1000000 and 1000000.")]
    [InlineData("stats-without-equipment", "definitions[{ore}].stats requires equipment compatibility.")]
    public void InvalidStatsFailValidation(string mutation, string expectedError)
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        var tunic = AuthoringDefinition(authoring, "fixture.tunic");
        var ore = AuthoringDefinition(authoring, "fixture.ore");
        GearStatEntry Stat(string id) => authoring.Stats.Single(stat => stat.Id == id);
        expectedError = expectedError
            .Replace("{tunic}", Array.IndexOf(authoring.Definitions, tunic).ToString(), StringComparison.Ordinal)
            .Replace("{ore}", Array.IndexOf(authoring.Definitions, ore).ToString(), StringComparison.Ordinal);
        foreach (var id in GearStatIds.All)
        {
            expectedError = expectedError.Replace(
                "{" + id + "}",
                Array.IndexOf(authoring.Stats, Stat(id)).ToString(),
                StringComparison.Ordinal);
        }

        // The tunic gives health, then armor.
        Assert.Equal([GearStatIds.Health, GearStatIds.Armor], tunic.Stats.Select(stat => stat.StatId));
        switch (mutation)
        {
            case "missing-stats":
                authoring.Stats = null!;
                break;
            case "invalid-stat-id":
                Stat(GearStatIds.Armor).Id = "Armor";
                break;
            case "duplicate-stat":
                authoring.Stats = [.. authoring.Stats, Stat(GearStatIds.Armor)];
                break;
            case "unknown-stat":
                authoring.Stats =
                [
                    .. authoring.Stats,
                    new GearStatEntry
                    {
                        Id = "luck",
                        DisplayName = "Luck",
                        BaseValue = 0,
                        HighestValue = 0,
                        GearPowerValueHundredths = 100
                    }
                ];
                break;
            case "missing-coded-stat":
                authoring.Stats = authoring.Stats.Where(stat => stat.Id != GearStatIds.DodgeChance).ToArray();
                break;
            case "negative-base":
                Stat(GearStatIds.Armor).BaseValue = -1;
                break;
            case "base-too-high":
                Stat(GearStatIds.Armor).BaseValue = ItemCatalogFormat.MaximumStatValue + 1;
                break;
            case "health-base-zero":
                Stat(GearStatIds.Health).BaseValue = 0;
                break;
            case "negative-highest":
                Stat(GearStatIds.Armor).HighestValue = -1;
                break;
            case "highest-too-high":
                Stat(GearStatIds.Armor).HighestValue = ItemCatalogFormat.MaximumStatValue + 1;
                break;
            case "highest-below-base":
                Stat(GearStatIds.Mana).HighestValue = 50;
                break;
            case "chance-without-highest":
                Stat(GearStatIds.CriticalChance).HighestValue = 0;
                break;
            case "chance-above-hundred":
                Stat(GearStatIds.CriticalChance).HighestValue = 101;
                break;
            case "negative-gear-power-value":
                Stat(GearStatIds.Armor).GearPowerValueHundredths = -1;
                break;
            case "gear-power-value-too-high":
                Stat(GearStatIds.Armor).GearPowerValueHundredths = ItemCatalogFormat.MaximumGearPowerValueHundredths + 1;
                break;
            case "missing-item-stats":
                tunic.Stats = null!;
                break;
            case "unknown-item-stat":
                tunic.Stats[1].StatId = "luck";
                break;
            case "duplicate-item-stat":
                tunic.Stats[1].StatId = GearStatIds.Health;
                break;
            case "zero-item-stat":
                tunic.Stats[1].Value = 0;
                break;
            case "item-stat-too-high":
                tunic.Stats[1].Value = ItemCatalogFormat.MaximumStatValue + 1;
                break;
            case "item-stat-too-low":
                tunic.Stats[1].Value = -ItemCatalogFormat.MaximumStatValue - 1;
                break;
            case "stats-without-equipment":
                ore.Stats = [new ItemStatValueEntry { StatId = GearStatIds.Armor, Value = 1 }];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        var exception = Assert.Throws<ItemCatalogValidationException>(
            () => ItemCatalogCompiler.Compile(authoring));

        Assert.Contains(expectedError, exception.Errors);
    }

    // A stat may lower what a character has, and a stat catalog may list its stats in any
    // order, which is the display order.
    [Fact]
    public void NegativeItemStatsAndAnyStatCatalogOrderAreValid()
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        AuthoringDefinition(authoring, "fixture.tunic").Stats[0].Value = -ItemCatalogFormat.MaximumStatValue;
        Array.Reverse(authoring.Stats);

        var catalog = ItemCatalogCompiler.Compile(authoring);

        Assert.Equal(Enumerable.Reverse(GearStatIds.All), catalog.Stats.Select(stat => stat.Id));
        Assert.Equal(
            [(GearStatIds.Armor, 2), (GearStatIds.Health, -ItemCatalogFormat.MaximumStatValue)],
            Definition(catalog, "fixture.tunic").Stats.Select(stat => (stat.StatId, stat.Value)));
    }

    // The compiled definition lists its stats in the order of the stat catalog, so the
    // compiled catalog is canonical whatever order its author wrote.
    [Fact]
    public void CompiledStatsFollowTheStatCatalogOrder()
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        var original = ItemCatalogCompiler.Compile(authoring);
        Array.Reverse(AuthoringDefinition(authoring, "fixture.tunic").Stats);

        var reordered = ItemCatalogCompiler.Compile(authoring);

        Assert.Equal(original.Revision, reordered.Revision);
        Assert.Equal(
            [(GearStatIds.Health, 5), (GearStatIds.Armor, 2)],
            Definition(reordered, "fixture.tunic").Stats.Select(stat => (stat.StatId, stat.Value)));
        // A definition without stats compiles to an empty list, never to none.
        Assert.NotNull(Definition(reordered, "fixture.ore").Stats);
        Assert.Empty(Definition(reordered, "fixture.ore").Stats);
    }

    [Theory]
    [InlineData("base-value")]
    [InlineData("highest-value")]
    [InlineData("gear-power-value")]
    [InlineData("item-stat-value")]
    [InlineData("item-stat-added")]
    public void StatsChangeTheRevisionButNoStructuralFingerprint(string change)
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        var original = ItemCatalogCompiler.Compile(authoring);
        var armor = authoring.Stats.Single(stat => stat.Id == GearStatIds.Armor);
        var tunic = AuthoringDefinition(authoring, "fixture.tunic");
        switch (change)
        {
            case "base-value":
                armor.BaseValue++;
                break;
            case "highest-value":
                armor.HighestValue = 500;
                break;
            case "gear-power-value":
                armor.GearPowerValueHundredths++;
                break;
            case "item-stat-value":
                tunic.Stats[1].Value++;
                break;
            case "item-stat-added":
                tunic.Stats = [.. tunic.Stats, new ItemStatValueEntry { StatId = GearStatIds.DodgeChance, Value = 1 }];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change));
        }

        var changed = ItemCatalogCompiler.Compile(authoring);

        Assert.NotEqual(original.Revision, changed.Revision);
        Assert.Equal(
            original.Definitions.Select(definition => definition.StructuralFingerprint),
            changed.Definitions.Select(definition => definition.StructuralFingerprint));
    }

    [Fact]
    public void TheRuntimeVerifierTrustsCompiledStatsOnlyAsCompiled()
    {
        var catalog = ItemCatalogTestData.CompileFixture();
        Assert.Equal(
            [(GearStatIds.Health, 5), (GearStatIds.Armor, 2)],
            Definition(ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(catalog), "fixture.tunic").Stats
                .Select(stat => (stat.StatId, stat.Value)));

        var editedItem = ItemCatalogTestData.CompileFixture();
        Definition(editedItem, "fixture.tunic").Stats[1].Value = 200;
        var editedCatalog = ItemCatalogTestData.CompileFixture();
        editedCatalog.Stats.Single(stat => stat.Id == GearStatIds.Armor).GearPowerValueHundredths = 1;

        Assert.Throws<InvalidDataException>(() => ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(editedItem));
        Assert.Throws<InvalidDataException>(() => ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(editedCatalog));
    }

    [Fact]
    public void MissingDamageValueFailsValidation()
    {
        const string definitionId = "weapon.training_shortbow";
        var malformed = ItemCatalogTestData.DefinitionJson(definitionId).Replace(
            "    \"minimumDamage\": 10,\n",
            string.Empty,
            StringComparison.Ordinal);
        var authoring = ItemCatalogTestData.LoadAuthoring();
        var index = Array.FindIndex(authoring.Definitions, value => value.Id == definitionId);
        authoring.Definitions[index] = ItemCatalogJson.DeserializeDefinition(malformed);

        var exception = Assert.Throws<ItemCatalogValidationException>(
            () => ItemCatalogCompiler.Compile(authoring));

        Assert.Contains(
            exception.Errors,
            error => error.Contains(".weapon.minimumDamage", StringComparison.Ordinal));
    }

    [Fact]
    public void DuplicateDefinitionIdsFailValidation()
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        authoring.Definitions[1].Id = authoring.Definitions[0].Id;

        var exception = Assert.Throws<ItemCatalogValidationException>(
            () => ItemCatalogCompiler.Compile(authoring));

        Assert.Contains(exception.Errors, error => error.Contains("duplicate id", StringComparison.Ordinal));
    }

    [Fact]
    public void DuplicateBagSlotIndicesFailValidation()
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        var bag = authoring.Definitions.Single(definition => definition.Bag is not null).Bag;
        bag.Slots[1].Index = bag.Slots[0].Index;

        var exception = Assert.Throws<ItemCatalogValidationException>(
            () => ItemCatalogCompiler.Compile(authoring));

        Assert.Contains(exception.Errors, error => error.Contains("duplicate index", StringComparison.Ordinal));
    }

    [Fact]
    public void NegativeWeightFailsValidation()
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        authoring.Definitions[0].UnitWeight = -1;

        var exception = Assert.Throws<ItemCatalogValidationException>(
            () => ItemCatalogCompiler.Compile(authoring));

        Assert.Contains(
            exception.Errors,
            error => error.Contains("unitWeight", StringComparison.Ordinal));
    }

    [Fact]
    public void NonPositiveStackLimitFailsValidation()
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        authoring.Definitions[0].MaximumStackSize = 0;

        var exception = Assert.Throws<ItemCatalogValidationException>(
            () => ItemCatalogCompiler.Compile(authoring));

        Assert.Contains(
            exception.Errors,
            error => error.Contains("maximumStackSize", StringComparison.Ordinal));
    }

    [Fact]
    public void UnknownJsonMembersFailValidation()
    {
        var malformed = ItemCatalogTestData.CatalogJson.Replace(
            "\"catalogId\": \"core\",",
            "\"catalogId\": \"core\",\n  \"unknownCatalogField\": true,",
            StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() => ItemCatalogJson.DeserializeCatalog(malformed));
    }

    [Fact]
    public void CatalogFileRejectsInlineDefinitions()
    {
        var malformed = ItemCatalogTestData.CatalogJson.Replace(
            "\"catalogId\": \"core\",",
            "\"catalogId\": \"core\",\n  \"definitions\": [],",
            StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() => ItemCatalogJson.DeserializeCatalog(malformed));
    }

    [Fact]
    public void DecimalWeightFailsJsonValidation()
    {
        var malformed = ItemCatalogTestData.DefinitionJson("ammunition.bronze_arrow").Replace(
            "\"unitWeight\": 1",
            "\"unitWeight\": 1.5",
            StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(
            () => ItemCatalogJson.DeserializeDefinition(malformed));
    }

    [Fact]
    public void MissingRequiredBooleanFailsValidation()
    {
        const string definitionId = "ammunition.bronze_arrow";
        var malformed = ItemCatalogTestData.DefinitionJson(definitionId).Replace(
            "  \"playerDestroyable\": true,\n",
            string.Empty,
            StringComparison.Ordinal);
        var authoring = ItemCatalogTestData.LoadAuthoring();
        var index = Array.FindIndex(authoring.Definitions, value => value.Id == definitionId);
        authoring.Definitions[index] = ItemCatalogJson.DeserializeDefinition(malformed);

        var exception = Assert.Throws<ItemCatalogValidationException>(
            () => ItemCatalogCompiler.Compile(authoring));

        Assert.Contains(
            exception.Errors,
            error => error.Contains("playerDestroyable is required", StringComparison.Ordinal));
    }

    [Fact]
    public void DuplicateJsonPropertiesFailValidation()
    {
        var malformed = ItemCatalogTestData.CatalogJson.Replace(
            "\"catalogId\": \"core\",",
            "\"catalogId\": \"core\",\n  \"catalogId\": \"core\",",
            StringComparison.Ordinal);

        var exception = Assert.Throws<InvalidDataException>(
            () => ItemCatalogJson.DeserializeCatalog(malformed));

        Assert.Contains("duplicate property", exception.Message, StringComparison.Ordinal);
    }

    private static ItemDefinitionAuthoringEntry AuthoringDefinition(
        ItemCatalogAuthoringDocument authoring,
        string id)
    {
        return authoring.Definitions.Single(definition => definition.Id == id);
    }

    private static ItemDefinition Definition(ItemCatalogRuntimeDocument catalog, string id)
    {
        return catalog.Definitions.Single(definition => definition.Id == id);
    }

    private static string NormalizeLineEndings(string value)
    {
        return value.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal);
    }
}
