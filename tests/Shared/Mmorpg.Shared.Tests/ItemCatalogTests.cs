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
        "potion.minor_mana",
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
        // A dual wielder pairs two Iron Swords: the sword fits either hand and blocks none.
        Assert.Equal(new[] { "main_hand", "off_hand" }, Definition(catalog, "weapon.iron_sword").EquipmentSlots);
        Assert.Empty(Definition(catalog, "weapon.iron_sword").BlockedEquipmentSlots);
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
        Assert.Equal(("arrow", 1, 3), (arrow.AmmunitionFamily, arrow.MinimumDamage, arrow.MaximumDamage));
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

    // GameService serves the catalog under its id, so the id follows the rule of that route: a
    // lowercase letter first and at most 64 characters.
    [Fact]
    public void TheCatalogIdIsOneThatGameServiceServes()
    {
        const string Error = "catalogId must be a lowercase letter followed by at most 63 lowercase letters, digits, '-', '_', or '.'.";
        var digitFirst = ItemCatalogTestData.LoadAuthoring();
        digitFirst.CatalogId = "1core";
        var tooLong = ItemCatalogTestData.LoadAuthoring();
        tooLong.CatalogId = new string('a', 65);
        var longest = ItemCatalogTestData.LoadAuthoring();
        longest.CatalogId = new string('a', 64);
        var runtime = ItemCatalogTestData.Compile();
        runtime.CatalogId = "1core";

        Assert.Contains(Error, Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(digitFirst)).Errors);
        Assert.Contains(Error, Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(tooLong)).Errors);
        Assert.Equal(longest.CatalogId, ItemCatalogCompiler.Compile(longest).CatalogId);
        Assert.Contains(
            Error,
            Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(runtime)).Errors);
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
    [InlineData("negative-ammunition-damage", ".ammunition.minimumDamage must satisfy 0 <= minimum <= maximum <= 100000.")]
    [InlineData("inverted-ammunition-damage", ".ammunition.maximumDamage must satisfy 0 <= minimum <= maximum <= 100000.")]
    [InlineData("ammunition-damage-too-high", ".ammunition.maximumDamage must satisfy 0 <= minimum <= maximum <= 100000.")]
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
            case "negative-ammunition-damage":
                arrow.Ammunition.MinimumDamage = -2;
                break;
            case "inverted-ammunition-damage":
                arrow.Ammunition.MinimumDamage = arrow.Ammunition.MaximumDamage + 1;
                break;
            case "ammunition-damage-too-high":
                arrow.Ammunition.MaximumDamage = CombatContentRules.MaximumDamage + 1;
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

    // A weapon that fits the off hand is a one-handed Melee weapon that a dual wielder pairs
    // with another: it fits the main hand too and blocks no slot. A Ranged or Magic weapon never
    // fits the off hand.
    [Theory]
    [InlineData("ranged", "weapon.training_shortbow", ".equipmentSlots may contain 'off_hand' only for a melee weapon family.")]
    [InlineData("magic", "weapon.oak_staff", ".equipmentSlots may contain 'off_hand' only for a melee weapon family.")]
    [InlineData("off-hand-only", "weapon.iron_sword", ".equipmentSlots must contain 'main_hand' for a weapon that fits 'off_hand'.")]
    [InlineData("two-handed", "weapon.iron_greataxe", ".blockedEquipmentSlots must be empty for a weapon that fits 'off_hand'.")]
    public void AnOffHandWeaponMustBeAOneHandedMeleeWeapon(string mutation, string definitionId, string expectedError)
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        var weapon = AuthoringDefinition(authoring, definitionId);
        switch (mutation)
        {
            case "ranged":
            case "magic":
                weapon.EquipmentSlots = [ItemEquipmentSlotIds.MainHand, ItemEquipmentSlotIds.OffHand];
                weapon.BlockedEquipmentSlots = [];
                break;
            case "off-hand-only":
                weapon.EquipmentSlots = [ItemEquipmentSlotIds.OffHand];
                break;
            case "two-handed":
                weapon.EquipmentSlots = [ItemEquipmentSlotIds.MainHand, ItemEquipmentSlotIds.OffHand];
                weapon.BlockedEquipmentSlots = [ItemEquipmentSlotIds.Ammunition];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        var exception = Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(authoring));

        Assert.Equal(
            ["definitions[" + Array.IndexOf(authoring.Definitions, weapon) + "]" + expectedError],
            exception.Errors);
    }

    // A one-handed Melee weapon of either hand, as the Iron Sword is, compiles.
    [Fact]
    public void AOneHandedMeleeWeaponMayFitBothHands()
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        var axe = AuthoringDefinition(authoring, "weapon.iron_greataxe");
        axe.EquipmentSlots = [ItemEquipmentSlotIds.MainHand, ItemEquipmentSlotIds.OffHand];
        axe.BlockedEquipmentSlots = [];

        var catalog = ItemCatalogCompiler.Compile(authoring);

        Assert.Equal(new[] { "main_hand", "off_hand" }, Definition(catalog, "weapon.iron_greataxe").EquipmentSlots);
        Assert.Equal(new[] { "main_hand", "off_hand" }, Definition(catalog, "weapon.iron_sword").EquipmentSlots);
    }

    // An ammunition range that breaks 0 <= minimum <= maximum <= 100000 is refused at the field
    // that breaks it: a missing or out-of-bounds minimum, otherwise the maximum. -1 is how a
    // number the file leaves out reads.
    [Theory]
    [InlineData(-1, 3, true, false)]
    [InlineData(1, -1, false, true)]
    [InlineData(-1, -1, true, true)]
    [InlineData(3, 1, false, true)]
    [InlineData(0, 100_001, false, true)]
    [InlineData(100_001, 100_001, true, true)]
    public void AnInvalidAmmunitionRangeIsRefusedAtItsField(int minimum, int maximum, bool minimumRefused, bool maximumRefused)
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        var arrow = AuthoringDefinition(authoring, "ammunition.bronze_arrow");
        arrow.Ammunition.MinimumDamage = minimum;
        arrow.Ammunition.MaximumDamage = maximum;
        var path = "definitions[" + Array.IndexOf(authoring.Definitions, arrow) + "].ammunition.";
        const string Rule = " must satisfy 0 <= minimum <= maximum <= 100000.";
        var expected = new List<string>();
        if (minimumRefused)
        {
            expected.Add(path + "minimumDamage" + Rule);
        }

        if (maximumRefused)
        {
            expected.Add(path + "maximumDamage" + Rule);
        }

        var errors = Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(authoring)).Errors;

        Assert.Equal(expected, errors.Where(error => error.Contains(".ammunition.", StringComparison.Ordinal)));
    }

    // Ammunition that adds nothing is valid, and the range changes only the revision.
    [Fact]
    public void AZeroToZeroArrowIsValidAndTheRangeChangesOnlyTheRevision()
    {
        var original = ItemCatalogTestData.Compile();
        var authoring = ItemCatalogTestData.LoadAuthoring();
        var arrow = AuthoringDefinition(authoring, "ammunition.bronze_arrow");
        arrow.Ammunition.MinimumDamage = 0;
        arrow.Ammunition.MaximumDamage = 0;

        var changed = ItemCatalogCompiler.Compile(authoring);

        var compiled = Definition(changed, "ammunition.bronze_arrow").Ammunition;
        Assert.Equal((0, 0), (compiled.MinimumDamage, compiled.MaximumDamage));
        Assert.NotEqual(original.Revision, changed.Revision);
        Assert.Equal(
            original.Definitions.Select(definition => definition.StructuralFingerprint),
            changed.Definitions.Select(definition => definition.StructuralFingerprint));
    }

    // A damage number that a definition file leaves out reads as -1 and is refused with its field
    // path, never read as 0, which a valid range would accept.
    [Theory]
    [InlineData("minimumDamage")]
    [InlineData("maximumDamage")]
    public void AMissingAmmunitionDamageIsRefused(string field)
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        var index = Array.FindIndex(authoring.Definitions, definition => definition.Id == "ammunition.bronze_arrow");
        var json = ItemCatalogTestData.DefinitionJson("ammunition.bronze_arrow").Replace("\r\n", "\n", StringComparison.Ordinal);
        var withoutField = field == "minimumDamage"
            ? json.Replace(",\n    \"minimumDamage\": 1", string.Empty, StringComparison.Ordinal)
            : json.Replace("\n    \"maximumDamage\": 3,", string.Empty, StringComparison.Ordinal);
        Assert.NotEqual(json, withoutField);
        authoring.Definitions[index] = ItemCatalogJson.DeserializeDefinition(withoutField);

        // The JsonUtility shape of the Item Catalog window and the client keeps -1 as well.
        var unityShape = new ItemCatalogJsonAmmunition { ammunitionFamily = "arrow" };
        Assert.Equal((-1, -1), (unityShape.minimumDamage, unityShape.maximumDamage));
        if (field == "minimumDamage")
        {
            unityShape.maximumDamage = 3;
        }
        else
        {
            unityShape.minimumDamage = 1;
        }

        var fromUnityShape = ItemCatalogTestData.LoadAuthoring();
        fromUnityShape.Definitions[index].Ammunition = new ItemCatalogJsonDefinition
        {
            category = ItemCategoryIds.Ammunition,
            ammunition = unityShape
        }.ToAuthoringEntry().Ammunition;
        var expected = "definitions[" + index + "].ammunition." + field + " must satisfy 0 <= minimum <= maximum <= 100000.";

        Assert.Contains(expected, Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(authoring)).Errors);
        Assert.Contains(expected, Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(fromUnityShape)).Errors);
    }

    // Format 16 added the off-hand damage percent to the stat rules, and no reader accepts
    // format 15 any more: neither the authoring files nor a compiled catalog.
    [Fact]
    public void FormatFifteenIsRefused()
    {
        Assert.Equal(16, ItemCatalogFormat.Version);
        var authoring = ItemCatalogTestData.LoadAuthoring();
        authoring.FormatVersion = 15;
        var runtime = ItemCatalogTestData.Compile();
        runtime.FormatVersion = 15;

        Assert.Contains(
            "formatVersion is unsupported.",
            Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(authoring)).Errors);
        Assert.Contains(
            "formatVersion is unsupported.",
            Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(runtime)).Errors);
    }

    // The first values of today's items, as Gear Stats in GAME_DESIGN.md lists them.
    [Fact]
    public void CheckedInCatalogHasEveryCodedStatAndTheFirstItemValues()
    {
        var catalog = ItemCatalogTestData.Compile();

        Assert.Equal(GearStatIds.All, catalog.Stats.Select(stat => stat.Id));
        var health = catalog.Stats.Single(stat => stat.Id == GearStatIds.Health);
        Assert.Equal((50, 0, 100), (health.BaseValue, health.HighestValue, health.GearPowerValueHundredths));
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
    public void CheckedInCatalogHasTheStatRules()
    {
        var rules = ItemCatalogTestData.Compile().StatRules;

        Assert.Equal(
            (10, 100, 75, 4, 600, 50),
            (rules.PowerPerDamagePerSecond, rules.CriticalDamageBonusPercent, rules.BlockReductionPercent, rules.ArmorHitFactor,
                rules.WeaponDamageGearPowerValueHundredths, rules.OffHandDamagePercent));
    }

    // Every stat rule is accepted at both of its bounds.
    [Theory]
    [InlineData(1, 0, 0, 1, 0, 1)]
    [InlineData(1000, 1000, 100, 100, 100_000, 100)]
    public void TheStatRulesMayReachTheirBounds(int power, int critical, int block, int armor, int weapon, int offHand)
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        authoring.StatRules = StatRules(power, critical, block, armor, weapon, offHand);

        var rules = ItemCatalogCompiler.Compile(authoring).StatRules;

        Assert.Equal(
            (power, critical, block, armor, weapon, offHand),
            (rules.PowerPerDamagePerSecond, rules.CriticalDamageBonusPercent, rules.BlockReductionPercent, rules.ArmorHitFactor,
                rules.WeaponDamageGearPowerValueHundredths, rules.OffHandDamagePercent));
    }

    // Each stat rule just outside its bounds is refused with its field path. The weapon damage
    // value is bounded like a stat's Gear Power value.
    [Theory]
    [InlineData(0, 100, 75, 4, 600, "statRules.powerPerDamagePerSecond is required and must be between 1 and 1000.")]
    [InlineData(1001, 100, 75, 4, 600, "statRules.powerPerDamagePerSecond is required and must be between 1 and 1000.")]
    [InlineData(10, -1, 75, 4, 600, "statRules.criticalDamageBonusPercent is required and must be between 0 and 1000.")]
    [InlineData(10, 1001, 75, 4, 600, "statRules.criticalDamageBonusPercent is required and must be between 0 and 1000.")]
    [InlineData(10, 100, -1, 4, 600, "statRules.blockReductionPercent is required and must be between 0 and 100.")]
    [InlineData(10, 100, 101, 4, 600, "statRules.blockReductionPercent is required and must be between 0 and 100.")]
    [InlineData(10, 100, 75, 0, 600, "statRules.armorHitFactor is required and must be between 1 and 100.")]
    [InlineData(10, 100, 75, 101, 600, "statRules.armorHitFactor is required and must be between 1 and 100.")]
    [InlineData(10, 100, 75, 4, -1, "statRules.weaponDamageGearPowerValueHundredths is required and must be between 0 and 100000.")]
    [InlineData(10, 100, 75, 4, 100_001, "statRules.weaponDamageGearPowerValueHundredths is required and must be between 0 and 100000.")]
    [InlineData(10, 100, 75, 4, 600, "statRules.offHandDamagePercent is required and must be between 1 and 100.", 0)]
    [InlineData(10, 100, 75, 4, 600, "statRules.offHandDamagePercent is required and must be between 1 and 100.", 101)]
    public void AStatRuleOutsideItsBoundsIsRefused(
        int power,
        int critical,
        int block,
        int armor,
        int weapon,
        string expectedError,
        int offHand = 50)
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        authoring.StatRules = StatRules(power, critical, block, armor, weapon, offHand);

        var exception = Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(authoring));

        Assert.Contains(expectedError, exception.Errors);
    }

    // A stat rule that catalog.json leaves out reads as -1 and is refused with its field path,
    // never read as 0, which the critical bonus and the block reduction would accept.
    [Theory]
    [InlineData("powerPerDamagePerSecond", "statRules.powerPerDamagePerSecond is required and must be between 1 and 1000.")]
    [InlineData("criticalDamageBonusPercent", "statRules.criticalDamageBonusPercent is required and must be between 0 and 1000.")]
    [InlineData("blockReductionPercent", "statRules.blockReductionPercent is required and must be between 0 and 100.")]
    [InlineData("armorHitFactor", "statRules.armorHitFactor is required and must be between 1 and 100.")]
    [InlineData("weaponDamageGearPowerValueHundredths", "statRules.weaponDamageGearPowerValueHundredths is required and must be between 0 and 100000.")]
    [InlineData("offHandDamagePercent", "statRules.offHandDamagePercent is required and must be between 1 and 100.")]
    public void AMissingStatRuleIsRefused(string field, string expectedError)
    {
        var json = ItemCatalogTestData.CatalogJson;
        var line = json.Split('\n').Single(value => value.StartsWith("    \"" + field + "\": ", StringComparison.Ordinal));
        var header = ItemCatalogJson.DeserializeCatalog(
            json.Replace(line + "\n", string.Empty, StringComparison.Ordinal)
                .Replace(",\n  },\n  \"stats\"", "\n  },\n  \"stats\"", StringComparison.Ordinal));
        var authoring = ItemCatalogTestData.LoadAuthoring();
        authoring.StatRules = header.StatRules;

        // The JsonUtility shape of the Item Catalog window and the client keeps -1 for a number
        // the file leaves out as well.
        var unityRules = new ItemCatalogJsonStatRules();
        Assert.Equal(
            (-1, -1, -1, -1, -1, -1),
            (unityRules.armorHitFactor, unityRules.blockReductionPercent, unityRules.criticalDamageBonusPercent,
                unityRules.powerPerDamagePerSecond, unityRules.weaponDamageGearPowerValueHundredths,
                unityRules.offHandDamagePercent));
        unityRules.armorHitFactor = field == "armorHitFactor" ? -1 : 4;
        unityRules.blockReductionPercent = field == "blockReductionPercent" ? -1 : 75;
        unityRules.criticalDamageBonusPercent = field == "criticalDamageBonusPercent" ? -1 : 100;
        unityRules.powerPerDamagePerSecond = field == "powerPerDamagePerSecond" ? -1 : 10;
        unityRules.weaponDamageGearPowerValueHundredths = field == "weaponDamageGearPowerValueHundredths" ? -1 : 600;
        unityRules.offHandDamagePercent = field == "offHandDamagePercent" ? -1 : 50;
        var fromUnityShape = ItemCatalogTestData.LoadAuthoring();
        fromUnityShape.StatRules = new ItemCatalogJsonDocument { statRules = unityRules }.ToAuthoringDocument().StatRules;

        Assert.Contains(expectedError, Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(authoring)).Errors);
        Assert.Contains(expectedError, Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(fromUnityShape)).Errors);
    }

    [Fact]
    public void ACatalogWithoutStatRulesIsRefused()
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        authoring.StatRules = null!;

        var exception = Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(authoring));

        Assert.Contains("statRules is required.", exception.Errors);
        Assert.Null(new ItemCatalogJsonDocument().ToAuthoringDocument().StatRules);
    }

    // An unknown property in the stat rules is a typo, never a default.
    [Fact]
    public void AnUnknownStatRuleIsRefused()
    {
        var malformed = ItemCatalogTestData.CatalogJson.Replace(
            "    \"armorHitFactor\": 4,",
            "    \"armorHitFactor\": 4,\n    \"dodgeReductionPercent\": 100,",
            StringComparison.Ordinal);
        Assert.NotEqual(ItemCatalogTestData.CatalogJson, malformed);

        var exception = Assert.Throws<InvalidDataException>(() => ItemCatalogJson.DeserializeCatalog(malformed));

        Assert.Contains("dodgeReductionPercent", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("power")]
    [InlineData("critical")]
    [InlineData("block")]
    [InlineData("armor")]
    [InlineData("weapon")]
    [InlineData("off-hand")]
    public void AStatRuleChangesTheRevisionButNoStructuralFingerprint(string change)
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        var original = ItemCatalogCompiler.Compile(authoring);
        var rules = authoring.StatRules;
        switch (change)
        {
            case "power":
                rules.PowerPerDamagePerSecond++;
                break;
            case "critical":
                rules.CriticalDamageBonusPercent++;
                break;
            case "block":
                rules.BlockReductionPercent++;
                break;
            case "armor":
                rules.ArmorHitFactor++;
                break;
            case "weapon":
                rules.WeaponDamageGearPowerValueHundredths++;
                break;
            case "off-hand":
                rules.OffHandDamagePercent++;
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
    public void TheRuntimeVerifierCarriesTheStatRulesAndTrustsThemOnlyAsCompiled()
    {
        var catalog = ItemCatalogTestData.CompileFixture();

        var verified = ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(catalog);
        var authoring = ItemCatalogRuntimeVerifier.ToAuthoring(catalog);
        Assert.Equal(
            (10, 100, 75, 4, 600, 50),
            (verified.StatRules.PowerPerDamagePerSecond, verified.StatRules.CriticalDamageBonusPercent,
                verified.StatRules.BlockReductionPercent, verified.StatRules.ArmorHitFactor,
                verified.StatRules.WeaponDamageGearPowerValueHundredths, verified.StatRules.OffHandDamagePercent));
        Assert.Equal(
            (10, 100, 75, 4, 600, 50),
            (authoring.StatRules.PowerPerDamagePerSecond, authoring.StatRules.CriticalDamageBonusPercent,
                authoring.StatRules.BlockReductionPercent, authoring.StatRules.ArmorHitFactor,
                authoring.StatRules.WeaponDamageGearPowerValueHundredths, authoring.StatRules.OffHandDamagePercent));

        var edited = ItemCatalogTestData.CompileFixture();
        edited.StatRules.ArmorHitFactor = 5;
        Assert.Throws<InvalidDataException>(() => ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(edited));

        var editedWeaponValue = ItemCatalogTestData.CompileFixture();
        editedWeaponValue.StatRules.WeaponDamageGearPowerValueHundredths = 601;
        Assert.Throws<InvalidDataException>(() => ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(editedWeaponValue));

        var editedOffHand = ItemCatalogTestData.CompileFixture();
        editedOffHand.StatRules.OffHandDamagePercent = 51;
        Assert.Throws<InvalidDataException>(() => ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(editedOffHand));
    }

    // The Gear Power of today's items, as Gear Stats and Gear Power in GAME_DESIGN.md list them.
    [Theory]
    [InlineData("armor.leather_jerkin", 180)]
    [InlineData("armor.nasal_helm", 110)]
    [InlineData("armor.leather_boots", 70)]
    [InlineData("armor.leather_gloves", 70)]
    [InlineData("armor.heater_shield", 260)]
    [InlineData("jewelry.copper_ring", 50)]
    [InlineData("clothing.wool_robe", 160)]
    [InlineData("clothing.blue_wool_robe", 160)]
    [InlineData("clothing.red_wool_robe", 160)]
    [InlineData("clothing.wool_hood", 65)]
    [InlineData("clothing.blue_wool_hood", 65)]
    [InlineData("clothing.red_wool_hood", 65)]
    [InlineData("weapon.iron_sword", 375)]
    [InlineData("weapon.iron_greataxe", 430)]
    [InlineData("weapon.oak_staff", 350)]
    [InlineData("weapon.training_shortbow", 350)]
    [InlineData("clothing.linen_shirt", 0)]
    [InlineData("ammunition.bronze_arrow", 0)]
    public void CheckedInItemsHaveTheirGearPower(string definitionId, int gearPowerTenths)
    {
        var catalog = ItemCatalogTestData.Compile();

        Assert.Equal(gearPowerTenths, Definition(catalog, definitionId).GearPowerTenths);
        Assert.Equal(
            gearPowerTenths,
            Definition(ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(catalog), definitionId).GearPowerTenths);
    }

    // The stats alone: 5 Health at 1 and 2 Armor at 2 are 9, and a negative stat lowers it.
    [Fact]
    public void TheStatsOfAnItemGiveItsGearPower()
    {
        Assert.Equal(90, GearPowerOf([(GearStatIds.Health, 5), (GearStatIds.Armor, 2)]));
        Assert.Equal(-50, GearPowerOf([(GearStatIds.Health, 5), (GearStatIds.Armor, -5)]));
        Assert.Equal(0, GearPowerOf([]));
    }

    // A weapon's own damage counts 6 per point of damage per second: 11 to 19 every 2.4 s is 6.25
    // damage per second, so 37.5, and 16 to 27 every 3 s is 7.17, so 43.
    [Fact]
    public void AWeaponsDamageGivesItsGearPower()
    {
        Assert.Equal(375, GearPowerOf([], Weapon("blade", 11, 19, 2.4f)));
        Assert.Equal(430, GearPowerOf([], Weapon("blade", 16, 27, 3f)));

        // Ammunition, mana cost, and range add nothing.
        var staff = Weapon("staff", 10, 18, 2.4f);
        staff.Weapon.ManaCost = 500;
        staff.Weapon.Range = 50f;
        Assert.Equal(GearPowerOf([], Weapon("staff", 10, 18, 2.4f)), GearPowerOf([], staff));
    }

    // A weapon with stats adds both parts.
    [Fact]
    public void AWeaponsStatsAndDamageAddUp()
    {
        Assert.Equal(375 + 90, GearPowerOf([(GearStatIds.Health, 5), (GearStatIds.Armor, 2)], Weapon("blade", 11, 19, 2.4f)));
        Assert.Equal(375 - 20, GearPowerOf([(GearStatIds.MeleePower, -1)], Weapon("blade", 11, 19, 2.4f)));
    }

    // In the off hand a weapon counts its stats in full and its own damage at the off-hand
    // percent: 37.5 at 50 percent is 18.75, so 18.8, and with 5 Health and 2 Armor 27.8. At 100
    // percent it is the item's own Gear Power, and an item without a weapon counts its stats.
    [Fact]
    public void AWeaponInTheOffHandCountsItsDamageAtTheOffHandPercent()
    {
        var stats = StatCatalog();
        long OffHand((string StatId, int Value)[] values, ItemDefinition definition, GearStatRulesEntry rules)
        {
            definition.Stats = values.Select(stat => new ItemStatValueEntry { StatId = stat.StatId, Value = stat.Value }).ToArray();
            return GearPower.OfOffHandWeapon(definition, stats, rules);
        }

        Assert.Equal(188, OffHand([], Weapon("blade", 11, 19, 2.4f), StatRules(10, 100, 75, 4)));
        Assert.Equal(278, OffHand([(GearStatIds.Health, 5), (GearStatIds.Armor, 2)], Weapon("blade", 11, 19, 2.4f), StatRules(10, 100, 75, 4)));
        Assert.Equal(94, OffHand([], Weapon("blade", 11, 19, 2.4f), StatRules(10, 100, 75, 4, 600, 25)));
        Assert.Equal(
            GearPowerOf([(GearStatIds.Health, 5)], Weapon("blade", 11, 19, 2.4f)),
            OffHand([(GearStatIds.Health, 5)], Weapon("blade", 11, 19, 2.4f), StatRules(10, 100, 75, 4, 600, 100)));
        Assert.Equal(90, OffHand([(GearStatIds.Health, 5), (GearStatIds.Armor, 2)], new ItemDefinition(), StatRules(10, 100, 75, 4)));
    }

    // The off-hand weapon rounds once as well: 0.05 from the stats and 18.75 from the halved
    // damage are 18.8, where rounding each part would give 18.9.
    [Fact]
    public void AWeaponInTheOffHandRoundsOnce()
    {
        var stats = StatCatalog();
        stats.Single(stat => stat.Id == GearStatIds.Mana).GearPowerValueHundredths = 5;
        var sword = Weapon("blade", 11, 19, 2.4f);
        sword.Stats = [new ItemStatValueEntry { StatId = GearStatIds.Mana, Value = 1 }];

        Assert.Equal(188, GearPower.OfOffHandWeapon(sword, stats, StatRules(10, 100, 75, 4)));
        Assert.Equal(376, GearPower.OfDefinition(sword, stats, StatRules(10, 100, 75, 4)));
    }

    // A weapon's own damage has one value whatever its combat style, the weapon damage value of
    // the stat rules, and no Power stat's value changes it: with Ranged Power worth 3 and Magic
    // Power 4, 10 to 18 every 2.4 s, 5.83 damage per second, is 35 on every style, and 70 with a
    // weapon damage value of 12.
    [Fact]
    public void AWeaponsGearPowerFollowsTheWeaponDamageValueWhateverItsCombatStyle()
    {
        var stats = StatCatalog();
        stats.Single(stat => stat.Id == GearStatIds.RangedPower).GearPowerValueHundredths = 300;
        stats.Single(stat => stat.Id == GearStatIds.MagicPower).GearPowerValueHundredths = 400;

        Assert.Equal(350, GearPowerOf([], Weapon("blade", 10, 18, 2.4f), stats));
        Assert.Equal(350, GearPowerOf([], Weapon("bow", 10, 18, 2.4f), stats));
        Assert.Equal(350, GearPowerOf([], Weapon("staff", 10, 18, 2.4f), stats));

        var rules = StatRules(10, 100, 75, 4, 1200);
        Assert.Equal(700, GearPowerOf([], Weapon("blade", 10, 18, 2.4f), stats, rules));
        Assert.Equal(700, GearPowerOf([], Weapon("bow", 10, 18, 2.4f), stats, rules));
        Assert.Equal(700, GearPowerOf([], Weapon("staff", 10, 18, 2.4f), stats, rules));
    }

    // Ammunition counts with the weapon that fires it: 1 to 3 every 2.4 s is 0.83 damage per
    // second, 6 each, so 5. A faster weapon makes the same arrow worth more, the weapon damage
    // value scales it, and the Ranged Power stat's value does not.
    [Fact]
    public void AmmunitionCountsAsDamagePerSecondAtTheSpeedOfItsWeapon()
    {
        var rules = StatRules(10, 100, 75, 4);
        var arrow = new ItemAmmunitionEntry { AmmunitionFamily = "arrow", MinimumDamage = 1, MaximumDamage = 3 };
        ItemWeaponEntry Bow(float interval) => new() { WeaponFamily = "bow", MinimumDamage = 10, MaximumDamage = 18, AttackIntervalSeconds = interval };

        Assert.Equal(50, GearPower.OfAmmunition(arrow, Bow(2.4f), rules));
        Assert.Equal(120, GearPower.OfAmmunition(arrow, Bow(1f), rules));
        Assert.Equal(75, GearPower.OfAmmunition(arrow, Bow(2.4f), StatRules(10, 100, 75, 4, 900)));
        Assert.Equal(50, GearPower.OfAmmunition(arrow, Bow(2.4f), StatRules(20, 100, 75, 4)));
    }

    // Ammunition that adds nothing, a missing part, a weapon without a speed, and an invalid
    // range count nothing.
    [Fact]
    public void AmmunitionWithoutDamageOrWithoutAWeaponCountsNothing()
    {
        var rules = StatRules(10, 100, 75, 4);
        var bow = new ItemWeaponEntry { WeaponFamily = "bow", MinimumDamage = 10, MaximumDamage = 18, AttackIntervalSeconds = 2.4f };
        var arrow = new ItemAmmunitionEntry { AmmunitionFamily = "arrow", MinimumDamage = 1, MaximumDamage = 3 };

        Assert.Equal(0, GearPower.OfAmmunition(new ItemAmmunitionEntry { MinimumDamage = 0, MaximumDamage = 0 }, bow, rules));
        Assert.Equal(0, GearPower.OfAmmunition(null, bow, rules));
        Assert.Equal(0, GearPower.OfAmmunition(arrow, null, rules));
        Assert.Equal(0, GearPower.OfAmmunition(arrow, new ItemWeaponEntry { AttackIntervalSeconds = 0f }, rules));
        Assert.Equal(0, GearPower.OfAmmunition(new ItemAmmunitionEntry { MinimumDamage = -1, MaximumDamage = 3 }, bow, rules));
        Assert.Equal(0, GearPower.OfAmmunition(new ItemAmmunitionEntry { MinimumDamage = 3, MaximumDamage = 1 }, bow, rules));
    }

    // Equipped ammunition counts only with a Ranged weapon in the main hand whose family fires
    // its family: the fixture's arrows with its bow, never with its sword, another family's
    // ammunition, or an empty hand. The worker and the client's tooltip share this rule.
    [Fact]
    public void EquippedAmmunitionCountsOnlyWithTheWeaponThatFiresIt()
    {
        var catalog = ItemCatalogCompiler.Compile(ItemCatalogTestData.LoadFixtureAuthoring());
        var arrow = Definition(catalog, "fixture.arrow");
        var bow = Definition(catalog, "fixture.bow");
        var sword = Definition(catalog, "fixture.sword");
        var bolt = new ItemDefinition
        {
            Ammunition = new ItemAmmunitionEntry { AmmunitionFamily = "bolt", MinimumDamage = 1, MaximumDamage = 3 }
        };
        long With(ItemDefinition? ammunition, ItemDefinition? mainHand) =>
            GearPower.OfEquippedAmmunition(ammunition, mainHand, catalog.WeaponFamilies, catalog.StatRules);

        Assert.Equal(50, With(arrow, bow));
        Assert.Equal(0, With(arrow, sword));
        Assert.Equal(0, With(bolt, bow));
        Assert.Equal(0, With(arrow, null));
        Assert.Equal(0, With(null, bow));
        Assert.Equal(0, With(bow, bow));
        Assert.Equal(0, With(arrow, arrow));
        Assert.Equal(0, GearPower.OfEquippedAmmunition(arrow, bow, null, catalog.StatRules));
    }

    // Half a tenth rounds away from zero, once, after both parts are added.
    [Fact]
    public void GearPowerRoundsOnceAtTheEndHalvesAwayFromZero()
    {
        var stats = StatCatalog();
        stats.Single(stat => stat.Id == GearStatIds.Mana).GearPowerValueHundredths = 5;
        stats.Single(stat => stat.Id == GearStatIds.Health).GearPowerValueHundredths = 3;
        var rules = StatRules(10, 100, 75, 4, 1);

        // 0.05 rounds up to 0.1 and -0.05 down to -0.1; 0.03 rounds to 0.
        Assert.Equal(1, GearPowerOf([(GearStatIds.Mana, 1)], null, stats, rules));
        Assert.Equal(-1, GearPowerOf([(GearStatIds.Mana, -1)], null, stats, rules));
        Assert.Equal(0, GearPowerOf([(GearStatIds.Health, 1)], null, stats, rules));

        // 0 to 10 every second is 5 damage per second worth 0.01 each: 0.05 rounds up.
        Assert.Equal(1, GearPowerOf([], Weapon("blade", 0, 10, 1f), stats, rules));

        // 0.03 from the stats and 0.02 from the weapon would each round to 0, together to 0.1.
        Assert.Equal(1, GearPowerOf([(GearStatIds.Health, 1)], Weapon("blade", 0, 4, 1f), stats, rules));
    }

    // A stat's value moves the items with that stat, the weapon damage value moves the weapons,
    // and neither a Power stat's value nor powerPerDamagePerSecond moves a weapon.
    [Theory]
    [InlineData("gear-power-value", 110, 350)]
    [InlineData("power-per-damage-per-second", 90, 350)]
    [InlineData("weapon-damage-value", 90, 700)]
    public void GearPowerFollowsTheValuesAndTheStatRules(string change, int tunicTenths, int bowTenths)
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        var original = ItemCatalogCompiler.Compile(authoring);
        Assert.Equal((90, 350), (Definition(original, "fixture.tunic").GearPowerTenths, Definition(original, "fixture.bow").GearPowerTenths));
        switch (change)
        {
            case "gear-power-value":
                authoring.Stats.Single(stat => stat.Id == GearStatIds.Armor).GearPowerValueHundredths = 300;
                authoring.Stats.Single(stat => stat.Id == GearStatIds.RangedPower).GearPowerValueHundredths = 300;
                break;
            case "power-per-damage-per-second":
                authoring.StatRules.PowerPerDamagePerSecond = 20;
                break;
            case "weapon-damage-value":
                authoring.StatRules.WeaponDamageGearPowerValueHundredths = 1200;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(change));
        }

        var changed = ItemCatalogCompiler.Compile(authoring);

        Assert.Equal(
            (tunicTenths, bowTenths),
            (Definition(changed, "fixture.tunic").GearPowerTenths, Definition(changed, "fixture.bow").GearPowerTenths));
    }

    // Gear Power is derived from hashed content, so it is not hashed; a compiled file with an
    // edited Gear Power keeps its revision, and the verified catalog carries the computed value.
    [Fact]
    public void TheVerifiedCatalogCarriesTheComputedGearPowerWhateverTheFileSaid()
    {
        var catalog = ItemCatalogTestData.CompileFixture();
        var revision = catalog.Revision;
        Definition(catalog, "fixture.tunic").GearPowerTenths = 99_999;
        Definition(catalog, "fixture.bow").GearPowerTenths = -1;

        var verified = ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(catalog);

        Assert.Equal(revision, verified.Revision);
        Assert.Equal(90, Definition(verified, "fixture.tunic").GearPowerTenths);
        Assert.Equal(350, Definition(verified, "fixture.bow").GearPowerTenths);
    }

    // A Gear Power too large for a compiled definition fails compilation with the definition's path.
    [Fact]
    public void AGearPowerBeyondTheLimitFailsCompilation()
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        var tunic = AuthoringDefinition(authoring, "fixture.tunic");
        tunic.Stats[0].Value = ItemCatalogFormat.MaximumStatValue;
        authoring.Stats.Single(stat => stat.Id == GearStatIds.Health).GearPowerValueHundredths =
            ItemCatalogFormat.MaximumGearPowerValueHundredths;

        var exception = Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(authoring));

        Assert.Equal(
            ["definitions[" + Array.IndexOf(authoring.Definitions, tunic) + "] has a Gear Power beyond 100000000 in either direction."],
            exception.Errors);
    }

    [Fact]
    public void CheckedInCatalogHasTheGearPowerCeiling()
    {
        var ceiling = ItemCatalogTestData.Compile().GearPowerCeiling;

        Assert.Equal((60, 15), (ceiling.AtLevelOne, ceiling.PerLevel));
    }

    // Both numbers of the Gear Power ceiling are accepted at both of their bounds.
    [Theory]
    [InlineData(0, 0)]
    [InlineData(10_000_000, 10_000)]
    public void TheGearPowerCeilingMayReachItsBounds(int atLevelOne, int perLevel)
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        authoring.GearPowerCeiling = Ceiling(atLevelOne, perLevel);

        var ceiling = ItemCatalogCompiler.Compile(authoring).GearPowerCeiling;

        Assert.Equal((atLevelOne, perLevel), (ceiling.AtLevelOne, ceiling.PerLevel));
    }

    // Each number of the Gear Power ceiling just outside its bounds is refused with its field path.
    [Theory]
    [InlineData(-1, 15, "gearPowerCeiling.atLevelOne is required and must be between 0 and 10000000.")]
    [InlineData(10_000_001, 15, "gearPowerCeiling.atLevelOne is required and must be between 0 and 10000000.")]
    [InlineData(150, -1, "gearPowerCeiling.perLevel is required and must be between 0 and 10000.")]
    [InlineData(150, 10_001, "gearPowerCeiling.perLevel is required and must be between 0 and 10000.")]
    public void AGearPowerCeilingNumberOutsideItsBoundsIsRefused(int atLevelOne, int perLevel, string expectedError)
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        authoring.GearPowerCeiling = Ceiling(atLevelOne, perLevel);

        var exception = Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(authoring));

        Assert.Equal([expectedError], exception.Errors);
    }

    // A number of the Gear Power ceiling that catalog.json leaves out reads as -1 and is refused
    // with its field path, never read as 0, which both bounds would accept.
    [Theory]
    [InlineData("atLevelOne", "gearPowerCeiling.atLevelOne is required and must be between 0 and 10000000.")]
    [InlineData("perLevel", "gearPowerCeiling.perLevel is required and must be between 0 and 10000.")]
    public void AMissingGearPowerCeilingNumberIsRefused(string field, string expectedError)
    {
        var json = ItemCatalogTestData.CatalogJson;
        var line = json.Split('\n').Single(value => value.StartsWith("    \"" + field + "\": ", StringComparison.Ordinal));
        var header = ItemCatalogJson.DeserializeCatalog(
            json.Replace(line + "\n", string.Empty, StringComparison.Ordinal)
                .Replace(",\n  },\n  \"retired\"", "\n  },\n  \"retired\"", StringComparison.Ordinal));
        var authoring = ItemCatalogTestData.LoadAuthoring();
        authoring.GearPowerCeiling = header.GearPowerCeiling;

        // The JsonUtility shape of the Item Catalog window and the client keeps -1 for a number
        // the file leaves out as well.
        var unityCeiling = new ItemCatalogJsonGearPowerCeiling();
        Assert.Equal((-1, -1), (unityCeiling.atLevelOne, unityCeiling.perLevel));
        unityCeiling.atLevelOne = field == "atLevelOne" ? -1 : 60;
        unityCeiling.perLevel = field == "perLevel" ? -1 : 15;
        var fromUnityShape = ItemCatalogTestData.LoadAuthoring();
        fromUnityShape.GearPowerCeiling =
            new ItemCatalogJsonDocument { gearPowerCeiling = unityCeiling }.ToAuthoringDocument().GearPowerCeiling;

        Assert.Equal([expectedError], Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(authoring)).Errors);
        Assert.Equal([expectedError], Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(fromUnityShape)).Errors);
    }

    [Fact]
    public void ACatalogWithoutAGearPowerCeilingIsRefused()
    {
        var authoring = ItemCatalogTestData.LoadAuthoring();
        authoring.GearPowerCeiling = null!;

        var exception = Assert.Throws<ItemCatalogValidationException>(() => ItemCatalogCompiler.Compile(authoring));

        Assert.Equal(["gearPowerCeiling is required."], exception.Errors);
        Assert.Null(new ItemCatalogJsonDocument().ToAuthoringDocument().GearPowerCeiling);
    }

    // An unknown property in the Gear Power ceiling is a typo, never a default.
    [Fact]
    public void AnUnknownGearPowerCeilingFieldIsRefused()
    {
        var malformed = ItemCatalogTestData.CatalogJson.Replace(
            "    \"atLevelOne\": 60,",
            "    \"atLevelOne\": 60,\n    \"atLevelTwo\": 75,",
            StringComparison.Ordinal);
        Assert.NotEqual(ItemCatalogTestData.CatalogJson, malformed);

        var exception = Assert.Throws<InvalidDataException>(() => ItemCatalogJson.DeserializeCatalog(malformed));

        Assert.Contains("atLevelTwo", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("at-level-one")]
    [InlineData("per-level")]
    public void AGearPowerCeilingNumberChangesTheRevisionButNoStructuralFingerprint(string change)
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        var original = ItemCatalogCompiler.Compile(authoring);
        switch (change)
        {
            case "at-level-one":
                authoring.GearPowerCeiling.AtLevelOne++;
                break;
            case "per-level":
                authoring.GearPowerCeiling.PerLevel++;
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
    public void TheRuntimeVerifierCarriesTheGearPowerCeilingAndTrustsItOnlyAsCompiled()
    {
        var catalog = ItemCatalogTestData.CompileFixture();

        var verified = ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(catalog);
        var authoring = ItemCatalogRuntimeVerifier.ToAuthoring(catalog);
        Assert.Equal((60, 15), (verified.GearPowerCeiling.AtLevelOne, verified.GearPowerCeiling.PerLevel));
        Assert.Equal((60, 15), (authoring.GearPowerCeiling.AtLevelOne, authoring.GearPowerCeiling.PerLevel));

        var edited = ItemCatalogTestData.CompileFixture();
        edited.GearPowerCeiling.PerLevel = 16;
        Assert.Throws<InvalidDataException>(() => ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(edited));
    }

    // 60 at level 1 and 15 more for every level above it, in tenths; a level below 1 counts as 1.
    [Theory]
    [InlineData(1, 600)]
    [InlineData(2, 750)]
    [InlineData(10, 1950)]
    [InlineData(0, 600)]
    [InlineData(-5, 600)]
    public void TheGearPowerCeilingGrowsWithTheRequiredLevel(int requiredCharacterLevel, long ceilingTenths)
    {
        Assert.Equal(ceilingTenths, GearPower.CeilingTenths(requiredCharacterLevel, Ceiling(60, 15)));
    }

    [Fact]
    public void TheLargestGearPowerCeilingNeedsNoMoreThanALong()
    {
        Assert.Equal(
            (10_000_000L + (10_000L * (CombatContentRules.MaximumCharacterLevel - 1))) * 10L,
            GearPower.CeilingTenths(CombatContentRules.MaximumCharacterLevel, Ceiling(10_000_000, 10_000)));
        Assert.Throws<ArgumentNullException>(() => GearPower.CeilingTenths(1, null!));
    }

    // The fixture's tunic has 9 and its bow 35, both under 60.
    [Fact]
    public void AnItemBelowOrAtItsCeilingHasNoWarning()
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        Assert.Empty(ItemCatalogWarnings.Find(authoring, ItemCatalogCompiler.Compile(authoring)));

        // 56 Health at 1 and 2 Armor at 2 are exactly 60.
        AuthoringDefinition(authoring, "fixture.tunic").Stats = Stats((GearStatIds.Health, 56), (GearStatIds.Armor, 2));
        var compiled = ItemCatalogCompiler.Compile(authoring);

        Assert.Equal(600, Definition(compiled, "fixture.tunic").GearPowerTenths);
        Assert.Empty(ItemCatalogWarnings.Find(authoring, compiled));
    }

    // One Mana at 0.5 more is 60.5: one warning on the required level, with its field path, and
    // the catalog still compiles.
    [Fact]
    public void AnItemAboveItsCeilingHasOneWarningOnItsRequiredLevel()
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        var tunic = AuthoringDefinition(authoring, "fixture.tunic");
        tunic.Stats = Stats((GearStatIds.Health, 56), (GearStatIds.Armor, 2), (GearStatIds.Mana, 1));
        var index = Array.IndexOf(authoring.Definitions, tunic);

        var warning = Assert.Single(ItemCatalogWarnings.Find(authoring, ItemCatalogCompiler.Compile(authoring)));

        Assert.Equal(
            "definitions[" + index + "].requiredCharacterLevel 1 allows Gear Power 60, and the item has 60.5.",
            warning.Message);
        Assert.Equal(
            "fixture.tunic: required level 1 allows Gear Power 60, and the item has 60.5.",
            warning.ReadableMessage);
        Assert.Equal((index, "fixture.tunic", 1, 600L, 605L), (warning.DefinitionIndex, warning.DefinitionId,
            warning.RequiredCharacterLevel, warning.CeilingTenths, warning.GearPowerTenths));
    }

    // 10 to 40 every 2.4 s is 10.42 damage per second, 6 each, so 62.5.
    [Fact]
    public void AWeaponsDamageAloneCanPutItAboveItsCeiling()
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        var bow = AuthoringDefinition(authoring, "fixture.bow");
        Assert.Empty(bow.Stats);
        bow.Weapon.MaximumDamage = 40;

        var warning = Assert.Single(ItemCatalogWarnings.Find(authoring, ItemCatalogCompiler.Compile(authoring)));

        Assert.Equal(
            "fixture.bow: required level 1 allows Gear Power 60, and the item has 62.5.",
            warning.ReadableMessage);
    }

    // The same 60.5 is under the 75 of required level 2.
    [Fact]
    public void AHigherRequiredLevelLiftsTheSameItemUnderItsCeiling()
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        var tunic = AuthoringDefinition(authoring, "fixture.tunic");
        tunic.Stats = Stats((GearStatIds.Health, 56), (GearStatIds.Armor, 2), (GearStatIds.Mana, 1));
        Assert.Single(ItemCatalogWarnings.Find(authoring, ItemCatalogCompiler.Compile(authoring)));

        tunic.RequiredCharacterLevel = 2;

        Assert.Empty(ItemCatalogWarnings.Find(authoring, ItemCatalogCompiler.Compile(authoring)));
    }

    // The compiled catalog sorts its definitions by id, but the warnings follow the authoring
    // order, so each index names its own definition.
    [Fact]
    public void WarningsFollowTheAuthoringOrderOfTheDefinitions()
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        authoring.Definitions = Enumerable.Reverse(authoring.Definitions).ToArray();
        AuthoringDefinition(authoring, "fixture.bow").Weapon.MaximumDamage = 40;
        AuthoringDefinition(authoring, "fixture.tunic").Stats = Stats((GearStatIds.Health, 200));

        var warnings = ItemCatalogWarnings.Find(authoring, ItemCatalogCompiler.Compile(authoring));

        Assert.Equal(["fixture.tunic", "fixture.bow"], warnings.Select(warning => warning.DefinitionId));
        Assert.All(
            warnings,
            warning => Assert.Equal(warning.DefinitionId, authoring.Definitions[warning.DefinitionIndex].Id));
        Assert.True(warnings[0].DefinitionIndex < warnings[1].DefinitionIndex);
    }

    // A negative stat lowers Gear Power, and an item below zero is not above a ceiling of 0, which
    // the bow is.
    [Fact]
    public void AnItemWithNegativeStatsIsMeasuredByItsSum()
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        var tunic = AuthoringDefinition(authoring, "fixture.tunic");
        tunic.Stats = Stats((GearStatIds.Health, 70), (GearStatIds.Armor, -2), (GearStatIds.Mana, -1));
        Assert.Equal(
            "fixture.tunic: required level 1 allows Gear Power 60, and the item has 65.5.",
            Assert.Single(ItemCatalogWarnings.Find(authoring, ItemCatalogCompiler.Compile(authoring))).ReadableMessage);

        tunic.Stats = Stats((GearStatIds.Health, -5), (GearStatIds.Mana, -1));
        authoring.GearPowerCeiling = Ceiling(0, 0);
        var compiled = ItemCatalogCompiler.Compile(authoring);

        Assert.Equal(-55, Definition(compiled, "fixture.tunic").GearPowerTenths);
        var warnings = ItemCatalogWarnings.Find(authoring, compiled);
        Assert.Contains(warnings, warning => warning.DefinitionId == "fixture.bow");
        Assert.DoesNotContain(warnings, warning => warning.DefinitionId == "fixture.tunic");
        Assert.Equal("-5.5", GearPower.Format(-55));
        Assert.Equal("150", GearPower.Format(1500));
        Assert.Equal("163.3", GearPower.Format(1633));
        Assert.Equal("0", GearPower.Format(0));

        // A player sees the whole number, half away from zero.
        Assert.Equal("-6", GearPower.FormatWhole(-55));
        Assert.Equal("150", GearPower.FormatWhole(1500));
        Assert.Equal("163", GearPower.FormatWhole(1633));
        Assert.Equal("164", GearPower.FormatWhole(1635));
        Assert.Equal("0", GearPower.FormatWhole(4));
        Assert.Equal("0", GearPower.FormatWhole(-4));
        Assert.Equal(38, GearPower.Whole(375));
    }

    // A weapon's damage per second is the middle of its range over its speed, in tenths with
    // half away from zero, and its speed shows two decimals.
    [Theory]
    [InlineData(11, 19, 2.4f, 63, "6.3", "2.40")]
    [InlineData(10, 16, 2.2f, 59, "5.9", "2.20")]
    [InlineData(6, 12, 1.8f, 50, "5.0", "1.80")]
    [InlineData(16, 27, 3f, 72, "7.2", "3.00")]
    [InlineData(0, 0, 2f, 0, "0.0", "2.00")]
    public void AWeaponsDamagePerSecondComesFromItsRangeAndItsSpeed(
        int minimum,
        int maximum,
        float interval,
        long tenths,
        string perSecond,
        string speed)
    {
        Assert.Equal(tenths, WeaponDamage.DamagePerSecondTenths(minimum, maximum, interval));
        Assert.Equal(perSecond, WeaponDamage.FormatDamagePerSecond(tenths));
        Assert.Equal(speed, WeaponDamage.FormatSpeed(interval));
    }

    [Fact]
    public void AWeaponWithoutAPositiveSpeedHasNoDamagePerSecond()
    {
        Assert.Equal(0, WeaponDamage.DamagePerSecondTenths(10, 16, 0f));
        Assert.Equal(0, WeaponDamage.DamagePerSecondTenths(10, 16, -1f));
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

    private static GearStatRulesEntry StatRules(int power, int critical, int block, int armor, int weapon = 600, int offHand = 50)
    {
        return new GearStatRulesEntry
        {
            PowerPerDamagePerSecond = power,
            CriticalDamageBonusPercent = critical,
            BlockReductionPercent = block,
            ArmorHitFactor = armor,
            WeaponDamageGearPowerValueHundredths = weapon,
            OffHandDamagePercent = offHand
        };
    }

    private static GearPowerCeilingEntry Ceiling(int atLevelOne, int perLevel)
    {
        return new GearPowerCeilingEntry { AtLevelOne = atLevelOne, PerLevel = perLevel };
    }

    private static ItemStatValueEntry[] Stats(params (string StatId, int Value)[] stats)
    {
        return stats.Select(stat => new ItemStatValueEntry { StatId = stat.StatId, Value = stat.Value }).ToArray();
    }

    // The stat catalog of the fixture catalog, with its Gear Power values.
    private static GearStatEntry[] StatCatalog()
    {
        return ItemCatalogTestData.LoadFixtureAuthoring().Stats;
    }

    private static ItemDefinition Weapon(string family, int minimum, int maximum, float intervalSeconds)
    {
        return new ItemDefinition
        {
            Weapon = new ItemWeaponEntry
            {
                WeaponFamily = family,
                DamageType = DamageTypeIds.Normal,
                MinimumDamage = minimum,
                MaximumDamage = maximum,
                AttackIntervalSeconds = intervalSeconds,
                Range = 2.5f
            }
        };
    }

    // The Gear Power in tenths of an item with the given stats and, when given, a weapon's data,
    // with the fixture's stat catalog and stat rules unless others are given.
    private static int GearPowerOf(
        (string StatId, int Value)[] stats,
        ItemDefinition? weapon = null,
        GearStatEntry[]? statCatalog = null,
        GearStatRulesEntry? statRules = null)
    {
        var definition = weapon ?? new ItemDefinition();
        definition.Stats = stats.Select(stat => new ItemStatValueEntry { StatId = stat.StatId, Value = stat.Value }).ToArray();
        return checked((int)GearPower.OfDefinition(
            definition,
            statCatalog ?? StatCatalog(),
            statRules ?? StatRules(10, 100, 75, 4)));
    }

    private static string NormalizeLineEndings(string value)
    {
        return value.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal);
    }
}
