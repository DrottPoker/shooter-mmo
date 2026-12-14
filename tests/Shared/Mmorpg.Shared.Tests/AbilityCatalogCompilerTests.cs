using Mmorpg.Testing.Content;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Items;

namespace Mmorpg.Shared.Tests;

// The ability compiler against the real item catalog, whose weapon families are the Melee axe and
// sword, the Ranged bow, and the Magic staff. Every validation rule has a test here.
public sealed class AbilityCatalogCompilerTests
{
    private const string CatalogIdError =
        "catalogId must be a lowercase letter followed by at most 63 lowercase letters, digits, '-', '_', or '.'.";

    private static readonly Lazy<ItemCatalogRuntimeDocument> Items = new(ItemCatalogTestData.Compile);

    [Fact]
    public void AValidCatalogCompilesToTheSameRevisionEveryTime()
    {
        var first = Compile(Strike(), Bolt(), Mend());
        var second = Compile(Strike(), Bolt(), Mend());

        Assert.Equal(AbilityCatalogFormat.Version, first.FormatVersion);
        Assert.Equal("core", first.CatalogId);
        Assert.Equal(1.5f, first.GlobalCooldownSeconds);
        Assert.Equal(64, first.Revision.Length);
        Assert.Equal(first.Revision, second.Revision);
        Assert.Equal(["ability.test_bolt", "ability.test_mend", "ability.test_strike"], first.Abilities.Select(ability => ability.Id));
        AbilityCatalogCompiler.ValidateRuntime(first);
        AbilityItemReferences.Validate(first, Items.Value);
    }

    // The compiled catalog holds no null: an absent requirement, range, damage type, or stat is
    // written as its empty form, and a weapon range has no distance of its own.
    [Fact]
    public void AbsentValuesCompileToTheirEmptyForms()
    {
        var self = Mend("ability.test_self_mend");
        self.TargetRule = AbilityTargetRuleIds.Self;
        self.Range = null;
        self.Effects[0].Recipient = AbilityEffectRecipientIds.Self;
        self.Effects[0].Amount.Stat = null;
        self.Effects[0].Amount.StatPercent = 0;

        var catalog = Compile(Strike(), self);

        var compiledSelf = catalog.Abilities.Single(ability => ability.Id == "ability.test_self_mend");
        Assert.Equal(string.Empty, compiledSelf.WeaponRequirement.CombatStyle);
        Assert.Empty(compiledSelf.WeaponRequirement.WeaponFamilies);
        Assert.Equal(AbilityRangeKindIds.None, compiledSelf.Range.Kind);
        Assert.Equal(0f, compiledSelf.Range.Distance);
        Assert.Equal(string.Empty, compiledSelf.Effects[0].DamageType);
        Assert.Equal(string.Empty, compiledSelf.Effects[0].Amount.Stat);
        var strike = catalog.Abilities.Single(ability => ability.Id == "ability.test_strike");
        Assert.Equal(AbilityRangeKindIds.Weapon, strike.Range.Kind);
        Assert.Equal(0f, strike.Range.Distance);
        AbilityCatalogCompiler.ValidateRuntime(catalog);
    }

    [Fact]
    public void EveryFieldChangesTheRevision()
    {
        var baseline = Compile(Strike()).Revision;
        var changes = new List<Action<AbilityAuthoringEntry>>
        {
            ability => ability.ManaCost = 1,
            ability => ability.CastTimeSeconds = 1.5f,
            ability => ability.CooldownSeconds = 13,
            ability => ability.GlobalCooldown = false,
            ability => ability.UsableWhileMoving = true,
            ability => ability.Effects[0].Amount.Base = 1,
            ability => ability.Effects[0].Amount.StatPercent = 41,
            ability => ability.Effects[0].DamageType = "fire"
        };

        foreach (var change in changes)
        {
            var changed = Strike();
            change(changed);
            Assert.NotEqual(baseline, Compile(changed).Revision);
        }
    }

    // A name and a description go only into the ability text table.
    [Fact]
    public void TextsChangeNeitherTheCatalogNorItsRevision()
    {
        var renamed = Strike();
        renamed.DisplayName = "Crushing Blow";
        renamed.Description = "Another line.";

        Assert.Equal(Compile(Strike()).Revision, Compile(renamed).Revision);
    }

    [Fact]
    public void TheWeaponFamiliesAreCompiledInIdOrder()
    {
        var strike = Strike();
        strike.WeaponRequirement = Families("sword", "axe");

        var compiled = Assert.Single(Compile(strike).Abilities);

        Assert.Equal(string.Empty, compiled.WeaponRequirement.CombatStyle);
        Assert.Equal(["axe", "sword"], compiled.WeaponRequirement.WeaponFamilies);
    }

    [Fact]
    public void OneRunReportsEveryProblem()
    {
        var strike = Strike();
        strike.ManaCost = -1;
        strike.CooldownSeconds = -1;
        var bolt = Bolt();
        bolt.DisplayName = string.Empty;

        var errors = Errors(strike, bolt);

        Assert.Contains("abilities[0].manaCost must be between 0 and 100000.", errors);
        Assert.Contains("abilities[0].cooldownSeconds must be between 0 and 3600.", errors);
        Assert.Contains("abilities[1].displayName is required.", errors);
    }

    [Theory]
    [InlineData(0, "formatVersion must be 2.")]
    [InlineData(1, "formatVersion must be 2.")]
    public void TheCatalogNeedsItsFormat(int formatVersion, string error)
    {
        var catalog = Catalog(Strike());
        catalog.FormatVersion = formatVersion;

        Assert.Contains(error, CatalogErrors(catalog));
    }

    // GameService serves the catalog under its id, so the id follows the rule of that route.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Core")]
    [InlineData("1core")]
    [InlineData("-core")]
    [InlineData("core/abilities")]
    public void TheCatalogNeedsACatalogId(string? catalogId)
    {
        var catalog = Catalog(Strike());
        catalog.CatalogId = catalogId;

        Assert.Contains(CatalogIdError, CatalogErrors(catalog));
    }

    [Fact]
    public void TheCatalogIdHasAtMostSixtyFourCharacters()
    {
        var longest = Catalog(Strike());
        longest.CatalogId = new string('a', 64);
        var tooLong = Catalog(Strike());
        tooLong.CatalogId = new string('a', 65);

        Assert.Equal(longest.CatalogId, AbilityCatalogCompiler.Compile(longest, Items.Value).CatalogId);
        Assert.Contains(CatalogIdError, CatalogErrors(tooLong));
    }

    [Fact]
    public void TheCatalogNeedsAGlobalCooldown()
    {
        var catalog = Catalog(Strike());
        catalog.GlobalCooldownSeconds = null;

        Assert.Contains("globalCooldownSeconds is required.", CatalogErrors(catalog));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(10.5f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void TheGlobalCooldownIsAboveZeroAndAtMostTenSeconds(float seconds)
    {
        var catalog = Catalog(Strike());
        catalog.GlobalCooldownSeconds = seconds;

        Assert.Contains("globalCooldownSeconds must be above 0 and at most 10.", CatalogErrors(catalog));
    }

    [Fact]
    public void TheCatalogHoldsAtMostFiveHundredAbilities()
    {
        var abilities = Enumerable.Range(0, AbilityContentRules.MaximumAbilities + 1)
            .Select(index => Strike("ability.test_" + index))
            .ToArray();

        Assert.Contains("abilities must hold at most 500 abilities.", Errors(abilities));
        Assert.Equal(500, Compile(abilities.Take(500).ToArray()).Abilities.Length);
    }

    [Fact]
    public void AnAbilityEntryIsRequired()
    {
        Assert.Contains("abilities[1] is required.", Errors(Strike(), null!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("heavy_strike")]
    [InlineData("ability.")]
    [InlineData("ability.Heavy_strike")]
    [InlineData("ability.heavy-strike")]
    [InlineData("ability.heavy.strike")]
    [InlineData("ability._heavy")]
    [InlineData("ability.heavy_")]
    [InlineData("abilities.heavy")]
    public void AnIdIsAbilityFollowedByALowerSnakeName(string? id)
    {
        var strike = Strike();
        strike.Id = id;

        Assert.Contains("abilities[0].id must be 'ability.' followed by a lower_snake name.", Errors(strike));
    }

    [Fact]
    public void IdsAreUnique()
    {
        Assert.Contains("abilities contains duplicate id 'ability.test_strike'.", Errors(Strike(), Strike()));
    }

    [Theory]
    [InlineData(null, "abilities[0].displayName is required.")]
    [InlineData(" ", "abilities[0].displayName is required.")]
    [InlineData(" Strike", "abilities[0].displayName must be one trimmed line of at most 64 characters.")]
    [InlineData("Heavy\nStrike", "abilities[0].displayName must be one trimmed line of at most 64 characters.")]
    [InlineData("Heavy\u2028Strike", "abilities[0].displayName must be one trimmed line of at most 64 characters.")]
    public void TheDisplayNameIsOneTrimmedLine(string? displayName, string error)
    {
        var strike = Strike();
        strike.DisplayName = displayName;

        Assert.Contains(error, Errors(strike));
    }

    [Fact]
    public void TheDisplayNameAndTheDescriptionHaveTheirLengths()
    {
        var longest = Strike();
        longest.DisplayName = new string('a', 64);
        longest.Description = new string('a', 500);
        var tooLong = Strike();
        tooLong.DisplayName = new string('a', 65);
        tooLong.Description = new string('a', 501);

        Assert.Single(Compile(longest).Abilities);
        var errors = Errors(tooLong);
        Assert.Contains("abilities[0].displayName must be one trimmed line of at most 64 characters.", errors);
        Assert.Contains("abilities[0].description must be one trimmed line of at most 500 characters.", errors);
    }

    [Theory]
    [InlineData(null, "abilities[0].description is required.")]
    [InlineData("", "abilities[0].description is required.")]
    [InlineData("A blow.\r\nAnother.", "abilities[0].description must be one trimmed line of at most 500 characters.")]
    [InlineData("A blow. ", "abilities[0].description must be one trimmed line of at most 500 characters.")]
    public void TheDescriptionIsOneTrimmedLine(string? description, string error)
    {
        var strike = Strike();
        strike.Description = description;

        Assert.Contains(error, Errors(strike));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("holy")]
    [InlineData("Melee")]
    public void TheCombatStyleIsKnown(string? combatStyle)
    {
        var strike = Strike();
        strike.CombatStyle = combatStyle;

        Assert.Contains("abilities[0].combatStyle has unsupported value '" + combatStyle + "'.", Errors(strike));
    }

    [Fact]
    public void AWeaponRequirementNamesExactlyOneOfAStyleAndFamilies()
    {
        var both = Strike();
        both.WeaponRequirement = new AbilityWeaponRequirementAuthoringEntry { CombatStyle = "melee", WeaponFamilies = ["sword"] };
        var neither = Strike();
        neither.WeaponRequirement = new AbilityWeaponRequirementAuthoringEntry();

        const string Error = "abilities[0].weaponRequirement must name exactly one of combatStyle and weaponFamilies.";
        Assert.Contains(Error, Errors(both));
        Assert.Contains(Error, Errors(neither));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("")]
    [InlineData("holy")]
    public void ARequiredCombatStyleIsAWeaponStyle(string combatStyle)
    {
        var strike = Strike();
        strike.WeaponRequirement = Style(combatStyle);

        Assert.Contains(
            "abilities[0].weaponRequirement.combatStyle has unsupported value '" + combatStyle + "'.",
            Errors(strike));
    }

    [Fact]
    public void RequiredWeaponFamiliesAreOneToSixteenKnownUniqueFamilies()
    {
        var empty = Strike();
        empty.WeaponRequirement = Families();
        var unknown = Strike();
        unknown.WeaponRequirement = Families("sword", "spear");
        var invalid = Strike();
        invalid.WeaponRequirement = Families("Sword");
        var duplicate = Strike();
        duplicate.WeaponRequirement = Families("sword", "sword");
        var tooMany = Strike();
        tooMany.WeaponRequirement = Families(Enumerable.Range(0, 17).Select(index => "family" + index).ToArray());

        Assert.Contains("abilities[0].weaponRequirement.weaponFamilies must name between 1 and 16 weapon families.", Errors(empty));
        Assert.Contains("abilities[0].weaponRequirement.weaponFamilies[1] names unknown weapon family 'spear'.", Errors(unknown));
        Assert.Contains("abilities[0].weaponRequirement.weaponFamilies[0] must be a content identifier.", Errors(invalid));
        Assert.Contains("abilities[0].weaponRequirement.weaponFamilies contains duplicate id 'sword'.", Errors(duplicate));
        Assert.Contains("abilities[0].weaponRequirement.weaponFamilies must name between 1 and 16 weapon families.", Errors(tooMany));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("enemy")]
    public void TheTargetRuleIsKnown(string? targetRule)
    {
        var strike = Strike();
        strike.TargetRule = targetRule;

        Assert.Contains("abilities[0].targetRule has unsupported value '" + targetRule + "'.", Errors(strike));
    }

    [Fact]
    public void ARangeIsRequiredForATarget()
    {
        var strike = Strike();
        strike.Range = null;

        Assert.Contains("abilities[0].range is required.", Errors(strike));
    }

    [Theory]
    [InlineData("self")]
    [InlineData("none")]
    public void ARangeIsNullWithoutATarget(string targetRule)
    {
        var mend = Mend();
        mend.TargetRule = targetRule;
        mend.Effects[0].Recipient = AbilityEffectRecipientIds.Self;

        Assert.Contains(
            "abilities[0].range must be null, because target rule '" + targetRule + "' has no target.",
            Errors(mend));
        mend.Range = null;
        Assert.Single(Compile(mend).Abilities);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("melee")]
    [InlineData("ground")]
    public void TheRangeKindIsKnown(string? kind)
    {
        var bolt = Bolt();
        bolt.Range = new AbilityRangeAuthoringEntry { Kind = kind, Distance = 10 };

        Assert.Contains("abilities[0].range.kind has unsupported value '" + kind + "'.", Errors(bolt));
    }

    [Fact]
    public void AWeaponRangeHasNoDistanceAndNeedsAWeaponRequirement()
    {
        var withDistance = Strike();
        withDistance.Range = new AbilityRangeAuthoringEntry { Kind = AbilityRangeKindIds.Weapon, Distance = 5 };
        var withoutWeapon = Mend();
        withoutWeapon.Range = WeaponRange();

        Assert.Contains("abilities[0].range.distance must be left out for a weapon range.", Errors(withDistance));
        Assert.Contains("abilities[0].range is the weapon's range, so it needs a weaponRequirement.", Errors(withoutWeapon));
    }

    [Fact]
    public void AFixedRangeNeedsItsDistance()
    {
        var bolt = Bolt();
        bolt.Range = new AbilityRangeAuthoringEntry { Kind = AbilityRangeKindIds.Fixed };

        Assert.Contains("abilities[0].range.distance is required.", Errors(bolt));
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(-1f)]
    [InlineData(64.5f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void AFixedDistanceIsAboveZeroAndAtMostTheLongestAttackRange(float distance)
    {
        var bolt = Bolt();
        bolt.Range = FixedRange(distance);

        Assert.Contains("abilities[0].range.distance must be above 0 and at most 64.", Errors(bolt));
    }

    [Fact]
    public void TheNumbersOfAnAbilityAreRequired()
    {
        var strike = Strike();
        strike.ManaCost = null;
        strike.CastTimeSeconds = null;
        strike.CooldownSeconds = null;
        strike.GlobalCooldown = null;
        strike.UsableWhileMoving = null;

        var errors = Errors(strike);

        Assert.Contains("abilities[0].manaCost is required.", errors);
        Assert.Contains("abilities[0].castTimeSeconds is required.", errors);
        Assert.Contains("abilities[0].cooldownSeconds is required.", errors);
        Assert.Contains("abilities[0].globalCooldown is required.", errors);
        Assert.Contains("abilities[0].usableWhileMoving is required.", errors);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100_001)]
    public void TheManaCostIsWithinItsLimit(int manaCost)
    {
        var bolt = Bolt();
        bolt.ManaCost = manaCost;

        Assert.Contains("abilities[0].manaCost must be between 0 and 100000.", Errors(bolt));
        bolt.ManaCost = 100_000;
        Assert.Single(Compile(bolt).Abilities);
    }

    [Theory]
    [InlineData(-0.5f)]
    [InlineData(30.5f)]
    [InlineData(float.NaN)]
    [InlineData(float.NegativeInfinity)]
    public void TheCastTimeIsWithinItsLimit(float seconds)
    {
        var bolt = Bolt();
        bolt.CastTimeSeconds = seconds;

        Assert.Contains("abilities[0].castTimeSeconds must be between 0 and 30.", Errors(bolt));
        bolt.CastTimeSeconds = 30f;
        Assert.Single(Compile(bolt).Abilities);
    }

    [Theory]
    [InlineData(-1f)]
    [InlineData(3600.5f)]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void TheCooldownIsWithinItsLimit(float seconds)
    {
        var bolt = Bolt();
        bolt.CooldownSeconds = seconds;

        Assert.Contains("abilities[0].cooldownSeconds must be between 0 and 3600.", Errors(bolt));
        bolt.CooldownSeconds = 3600f;
        Assert.Single(Compile(bolt).Abilities);
    }

    [Fact]
    public void AnAbilityHoldsOneToFourEffects()
    {
        var none = Strike();
        none.Effects = [];
        var missing = Strike();
        missing.Effects = null;
        var five = Strike();
        five.Effects = Enumerable.Range(0, 5).Select(_ => Damage(0, 100, "melee_power", 10)).ToArray();
        var four = Strike();
        four.Effects = Enumerable.Range(0, 4).Select(_ => Damage(0, 100, "melee_power", 10)).ToArray();

        const string Error = "abilities[0].effects must hold between 1 and 4 effects.";
        Assert.Contains(Error, Errors(none));
        Assert.Contains(Error, Errors(missing));
        Assert.Contains(Error, Errors(five));
        Assert.Equal(4, Assert.Single(Compile(four).Abilities).Effects.Length);
    }

    [Fact]
    public void AnEffectEntryIsRequired()
    {
        var strike = Strike();
        strike.Effects = [strike.Effects[0], null!];

        Assert.Contains("abilities[0].effects[1] is required.", Errors(strike));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("poison")]
    [InlineData("Damage")]
    public void TheEffectKindIsKnown(string? kind)
    {
        var strike = Strike();
        strike.Effects[0].Kind = kind;

        Assert.Contains("abilities[0].effects[0].kind has unsupported value '" + kind + "'.", Errors(strike));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("caster")]
    public void TheRecipientIsKnown(string? recipient)
    {
        var strike = Strike();
        strike.Effects[0].Recipient = recipient;

        Assert.Contains("abilities[0].effects[0].recipient has unsupported value '" + recipient + "'.", Errors(strike));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("holy")]
    public void DamageNeedsAKnownDamageType(string? damageType)
    {
        var strike = Strike();
        strike.Effects[0].DamageType = damageType;

        Assert.Contains(
            "abilities[0].effects[0].damageType must be one of normal, fire, cold, nature, shadow.",
            Errors(strike));
    }

    [Fact]
    public void AHealHasNoDamageType()
    {
        var mend = Mend();
        mend.Effects[0].DamageType = "normal";

        Assert.Contains("abilities[0].effects[0].damageType must be left out for a heal.", Errors(mend));
    }

    [Fact]
    public void AnEffectNeedsItsAmount()
    {
        var strike = Strike();
        strike.Effects[0].Amount = null;
        var parts = Strike();
        parts.Effects[0].Amount = new AbilityAmountAuthoringEntry();

        Assert.Contains("abilities[0].effects[0].amount is required.", Errors(strike));
        var errors = Errors(parts);
        Assert.Contains("abilities[0].effects[0].amount.base is required.", errors);
        Assert.Contains("abilities[0].effects[0].amount.weaponPercent is required.", errors);
        Assert.Contains("abilities[0].effects[0].amount.statPercent is required.", errors);
    }

    [Theory]
    [InlineData(-1, 0, 0, "abilities[0].effects[0].amount.base must be between 0 and 100000.")]
    [InlineData(100_001, 0, 0, "abilities[0].effects[0].amount.base must be between 0 and 100000.")]
    [InlineData(0, -1, 0, "abilities[0].effects[0].amount.weaponPercent must be between 0 and 1000.")]
    [InlineData(0, 1001, 0, "abilities[0].effects[0].amount.weaponPercent must be between 0 and 1000.")]
    [InlineData(0, 100, -1, "abilities[0].effects[0].amount.statPercent must be between 0 and 1000.")]
    [InlineData(0, 100, 1001, "abilities[0].effects[0].amount.statPercent must be between 0 and 1000.")]
    public void ThePartsOfAnAmountAreWithinTheirLimits(int @base, int weaponPercent, int statPercent, string error)
    {
        var strike = Strike();
        strike.Effects[0].Amount = Amount(@base, weaponPercent, "melee_power", statPercent);

        Assert.Contains(error, Errors(strike));
    }

    [Fact]
    public void TheHighestPartsCompile()
    {
        var strike = Strike();
        strike.Effects[0].Amount = Amount(100_000, 1000, "melee_power", 1000);

        Assert.Single(Compile(strike).Abilities);
    }

    [Fact]
    public void AnAmountOfZeroIsRefused()
    {
        var strike = Strike();
        strike.Effects[0].Amount = Amount(0, 0, null, 0);

        Assert.Contains(
            "abilities[0].effects[0].amount must have a base, a weaponPercent, or a statPercent above 0.",
            Errors(strike));
    }

    [Fact]
    public void AStatShareNamesItsStatAndAStatHasAShare()
    {
        var withoutStat = Strike();
        withoutStat.Effects[0].Amount = Amount(0, 100, null, 40);
        var withoutShare = Strike();
        withoutShare.Effects[0].Amount = Amount(0, 100, "melee_power", 0);
        var unknown = Strike();
        unknown.Effects[0].Amount = Amount(0, 100, "strength", 40);

        Assert.Contains("abilities[0].effects[0].amount.statPercent is a share of a stat, so it needs a stat.", Errors(withoutStat));
        Assert.Contains("abilities[0].effects[0].amount.stat needs a statPercent above 0.", Errors(withoutShare));
        Assert.Contains("abilities[0].effects[0].amount.stat names unknown stat 'strength'.", Errors(unknown));
    }

    [Fact]
    public void DamageNeedsACombatStyle()
    {
        var mend = Mend();
        mend.TargetRule = AbilityTargetRuleIds.Hostile;
        mend.Effects = [Damage(10, 0, null, 0)];

        Assert.Contains(
            "abilities[0].effects[0] deals damage, which needs a combat style, and the ability's combatStyle is 'none'.",
            Errors(mend));
    }

    [Theory]
    [InlineData("melee_power")]
    [InlineData("ranged_power")]
    [InlineData("magic_power")]
    public void DamageTakesAShareOfAPowerStat(string stat)
    {
        var bolt = Bolt();
        bolt.Effects[0].Amount = Amount(30, 0, stat, 80);

        Assert.Single(Compile(bolt).Abilities);
    }

    [Theory]
    [InlineData("healing_power")]
    [InlineData("armor")]
    [InlineData("health")]
    public void DamageTakesNoShareOfAnotherStat(string stat)
    {
        var bolt = Bolt();
        bolt.Effects[0].Amount = Amount(30, 0, stat, 80);

        Assert.Contains(
            "abilities[0].effects[0].amount.stat must be one of melee_power, ranged_power, magic_power for damage.",
            Errors(bolt));
    }

    [Theory]
    [InlineData("magic_power")]
    [InlineData("melee_power")]
    public void AHealTakesAShareOfHealingPowerOnly(string stat)
    {
        var mend = Mend();
        mend.Effects[0].Amount = Amount(25, 0, stat, 100);

        Assert.Contains("abilities[0].effects[0].amount.stat must be healing_power for a heal.", Errors(mend));
    }

    [Fact]
    public void AHealTakesNoShareOfTheWeapon()
    {
        var mend = Mend();
        mend.WeaponRequirement = Style("magic");
        mend.Effects[0].Amount = Amount(25, 50, "healing_power", 100);

        Assert.Contains("abilities[0].effects[0].amount.weaponPercent must be 0 for a heal.", Errors(mend));
    }

    [Fact]
    public void AWeaponShareNeedsAWeaponRequirement()
    {
        var strike = Strike();
        strike.WeaponRequirement = null;
        strike.Range = FixedRange(2);

        Assert.Contains(
            "abilities[0].effects[0].amount.weaponPercent is a share of the weapon's damage, so it needs a weaponRequirement.",
            Errors(strike));
    }

    [Fact]
    public void DamageOnTheTargetNeedsAHostileTarget()
    {
        var strike = Strike();
        strike.TargetRule = AbilityTargetRuleIds.FriendlyOrSelf;

        Assert.Contains(
            "abilities[0].effects[0] damages the target, which needs target rule 'hostile'.",
            Errors(strike));
    }

    [Fact]
    public void AHealOnTheTargetNeedsAFriendlyTarget()
    {
        var mend = Mend();
        mend.TargetRule = AbilityTargetRuleIds.Hostile;

        Assert.Contains(
            "abilities[0].effects[0] heals the target, which needs target rule 'friendly_or_self'.",
            Errors(mend));
    }

    [Theory]
    [InlineData("self")]
    [InlineData("none")]
    public void WithoutATargetEveryEffectLandsOnTheCaster(string targetRule)
    {
        var mend = Mend();
        mend.TargetRule = targetRule;
        mend.Range = null;

        Assert.Contains(
            "abilities[0].effects[0].recipient must be 'self', because target rule '" + targetRule + "' has no target.",
            Errors(mend));
        mend.Effects[0].Recipient = AbilityEffectRecipientIds.Self;
        Assert.Single(Compile(mend).Abilities);
    }

    // One ability may damage its target and heal its caster.
    [Fact]
    public void AHostileAbilityMayHealItsCaster()
    {
        var strike = Strike();
        strike.Effects = [strike.Effects[0], Heal(10, null, 0, AbilityEffectRecipientIds.Self)];

        Assert.Equal(2, Assert.Single(Compile(strike).Abilities).Effects.Length);
    }

    // No target rule lets an ability damage its own caster.
    [Theory]
    [InlineData(AbilityTargetRuleIds.Hostile)]
    [InlineData(AbilityTargetRuleIds.FriendlyOrSelf)]
    [InlineData(AbilityTargetRuleIds.Self)]
    [InlineData(AbilityTargetRuleIds.None)]
    public void NoAbilityDamagesItsCaster(string targetRule)
    {
        var strike = Strike();
        strike.TargetRule = targetRule;
        if (AbilityTargetRuleIds.UsesCasterOnly(targetRule))
        {
            strike.Range = null;
        }

        strike.Effects[0].Recipient = AbilityEffectRecipientIds.Self;

        Assert.Contains(
            "abilities[0].effects[0] damages the caster; damage lands only on the target of a 'hostile' ability.",
            Errors(strike));
    }

    [Fact]
    public void AWeaponShareOfDamageTakesTheAbilitysOwnStyle()
    {
        var style = Bolt();
        style.WeaponRequirement = Style("melee");
        style.Effects[0].Amount = Amount(30, 50, "magic_power", 80);
        var families = Strike();
        families.WeaponRequirement = Families("sword", "staff");

        Assert.Contains(
            "abilities[0].effects[0].amount.weaponPercent takes a share of a melee weapon, which does not match the ability's combatStyle 'magic'.",
            Errors(style));
        Assert.Contains(
            "abilities[0].effects[0].amount.weaponPercent takes a share of a magic weapon, which does not match the ability's combatStyle 'melee'.",
            Errors(families));
    }

    // Without a weapon share, the requirement only decides who may use the ability.
    [Fact]
    public void AWeaponRequirementWithoutAWeaponShareMayNameAnotherStyle()
    {
        var bolt = Bolt();
        bolt.WeaponRequirement = Families("sword", "staff");

        Assert.Single(Compile(bolt).Abilities);
    }

    [Fact]
    public void ARuntimeCatalogMatchesItsRevision()
    {
        var catalog = Compile(Strike(), Bolt());
        catalog.Abilities[0].ManaCost++;

        Assert.Contains(
            "runtime ability catalog revision does not match its content.",
            Assert.Throws<AbilityValidationException>(() => AbilityCatalogCompiler.ValidateRuntime(catalog)).Errors);
    }

    // A stamped catalog that breaks a rule of the compiler is refused, so the worker never runs it.
    [Fact]
    public void ARuntimeCatalogFollowsTheRulesOfTheCompiler()
    {
        var catalog = Compile(Strike(), Bolt());
        catalog.Abilities.Single(ability => ability.Id == "ability.test_bolt").CastTimeSeconds = 31f;
        AbilityCatalogCompiler.Stamp(catalog);

        Assert.Contains(
            "runtime ability ability.test_bolt.castTimeSeconds must be between 0 and 30.",
            Assert.Throws<AbilityValidationException>(() => AbilityCatalogCompiler.ValidateRuntime(catalog)).Errors);
    }

    [Fact]
    public void ARuntimeCatalogHoldsNoNullAndOnlyItsCanonicalForms()
    {
        var missing = Compile(Strike());
        missing.Abilities[0].Effects[0].Amount.Stat = null!;
        var noRange = Compile(Mend());
        noRange.Abilities[0].TargetRule = AbilityTargetRuleIds.Self;
        noRange.Abilities[0].Effects[0].Recipient = AbilityEffectRecipientIds.Self;
        noRange.Abilities[0].Range = new AbilityRangeDefinition { Kind = AbilityRangeKindIds.None, Distance = 3f };
        var unordered = Compile(Strike());
        unordered.Abilities[0].WeaponRequirement = new AbilityWeaponRequirementDefinition
        {
            CombatStyle = string.Empty,
            WeaponFamilies = ["sword", "axe"]
        };

        Assert.Contains("runtime ability ability.test_strike is missing a field or a list entry.", RuntimeErrors(missing));
        Assert.Contains("runtime ability ability.test_mend has no range but a range distance.", RuntimeErrors(noRange));
        Assert.Contains("runtime ability ability.test_strike lists its weapon families out of id order.", RuntimeErrors(unordered));
    }

    [Fact]
    public void ARuntimeCatalogHasItsFormatAndUniqueAbilities()
    {
        var catalog = Compile(Strike());
        catalog.FormatVersion = 1;
        catalog.CatalogId = "1core";
        catalog.GlobalCooldownSeconds = 0f;
        catalog.Abilities = [catalog.Abilities[0], catalog.Abilities[0]];

        var errors = RuntimeErrors(catalog);

        Assert.Contains("runtime ability catalog formatVersion must be 2.", errors);
        Assert.Contains("runtime ability catalog " + CatalogIdError, errors);
        Assert.Contains("runtime ability catalog globalCooldownSeconds must be above 0 and at most 10.", errors);
        Assert.Contains("runtime ability catalog holds a missing, invalid, or duplicate ability 'ability.test_strike'.", errors);
    }

    // The default ability bar takes the abilities in the order of the loaded catalog.
    [Fact]
    public void ARuntimeCatalogListsItsAbilitiesInIdOrder()
    {
        var catalog = Compile(Strike(), Bolt());
        catalog.Abilities = [catalog.Abilities[1], catalog.Abilities[0]];
        AbilityCatalogCompiler.Stamp(catalog);

        Assert.Contains("runtime ability ability.test_bolt is out of id order.", RuntimeErrors(catalog));
    }

    [Fact]
    public void ALoadedCatalogIsCheckedAgainstTheLoadedItemCatalog()
    {
        var strike = Strike();
        strike.WeaponRequirement = Families("sword");
        var catalog = Compile(strike);
        var items = ItemCatalogTestData.Compile();
        items.WeaponFamilies = items.WeaponFamilies.Where(family => family.Id != "sword").ToArray();
        var restyled = ItemCatalogTestData.Compile();
        restyled.WeaponFamilies.Single(family => family.Id == "sword").CombatStyle = "magic";

        Assert.Contains(
            "runtime ability ability.test_strike.weaponRequirement.weaponFamilies[0] names unknown weapon family 'sword'.",
            Assert.Throws<AbilityValidationException>(() => AbilityItemReferences.Validate(catalog, items)).Errors);
        Assert.Contains(
            "runtime ability ability.test_strike.effects[0].amount.weaponPercent takes a share of a magic weapon, which does not match the ability's combatStyle 'melee'.",
            Assert.Throws<AbilityValidationException>(() => AbilityItemReferences.Validate(catalog, restyled)).Errors);
    }

    [Fact]
    public void ConsumablesCompileInItemIdOrderAndChangeTheRevision()
    {
        var catalog = Catalog(Strike());
        catalog.Consumables = [Potion("potion.minor_mana", AbilityEffectKindIds.RestoreMana, 30), Potion()];

        var compiled = AbilityCatalogCompiler.Compile(catalog, Items.Value);

        Assert.Equal(["potion.minor_healing", "potion.minor_mana"], compiled.Consumables.Select(consumable => consumable.ItemId));
        var healing = compiled.Consumables[0];
        Assert.Equal("potion", healing.CooldownGroup);
        Assert.Equal(60f, healing.CooldownSeconds);
        var effect = Assert.Single(healing.Effects);
        Assert.Equal(AbilityEffectKindIds.Heal, effect.Kind);
        Assert.Equal(AbilityEffectRecipientIds.Self, effect.Recipient);
        Assert.Equal(string.Empty, effect.DamageType);
        Assert.Equal(string.Empty, effect.Amount.Stat);
        Assert.Equal(40, effect.Amount.Base);
        AbilityCatalogCompiler.ValidateRuntime(compiled);
        AbilityItemReferences.Validate(compiled, Items.Value);
        Assert.Empty(Compile(Strike()).Consumables);

        var baseline = compiled.Revision;
        var changes = new List<Action<ConsumableAuthoringEntry>>
        {
            consumable => consumable.CooldownGroup = "elixir",
            consumable => consumable.CooldownSeconds = 30f,
            consumable => consumable.Effects[0].Amount.Base = 41,
            consumable => consumable.Effects[0].Kind = AbilityEffectKindIds.RestoreMana
        };
        foreach (var change in changes)
        {
            var changed = Catalog(Strike());
            changed.Consumables = [Potion("potion.minor_mana", AbilityEffectKindIds.RestoreMana, 30), Potion()];
            change(changed.Consumables[1]);
            Assert.NotEqual(baseline, AbilityCatalogCompiler.Compile(changed, Items.Value).Revision);
        }
    }

    [Fact]
    public void AConsumableNamesAKnownItemOnce()
    {
        var unknown = Potion("potion.missing");
        var invalid = Potion("Potion");
        Assert.Contains("consumables[0].itemId names unknown item 'potion.missing'.", ConsumableErrors(unknown));
        Assert.Contains("consumables[0].itemId must be a content identifier.", ConsumableErrors(invalid));
        Assert.Contains("consumables contains duplicate itemId 'potion.minor_healing'.", ConsumableErrors(Potion(), Potion()));
        Assert.Contains("consumables[1] is required.", ConsumableErrors(Potion(), null!));
    }

    [Theory]
    [InlineData("food.cooked_trout")]
    [InlineData("potion.minor_mana")]
    public void AConsumableNamesAFoodOrAPotion(string itemId)
    {
        var catalog = Catalog(Strike());
        catalog.Consumables = [Potion(itemId)];

        Assert.Equal(itemId, Assert.Single(AbilityCatalogCompiler.Compile(catalog, Items.Value).Consumables).ItemId);
    }

    // A use spends one carried item of the definition, so a consumable never names an item that
    // is kept, such as a weapon, a piece of armor, or a quest item.
    [Theory]
    [InlineData("bag.travelers_pack", "bag", ", which is a bag.")]
    [InlineData("weapon.iron_sword", "weapon", ", which is a weapon.")]
    [InlineData("ammunition.bronze_arrow", "ammunition", ", which is ammunition.")]
    [InlineData("armor.leather_boots", "armor", ", which is equipment.")]
    [InlineData("clothing.wool_hood", "clothing", ", which is equipment.")]
    [InlineData("quest_item.wolf_fang", "quest_item", null)]
    [InlineData("material.iron_ore", "material", null)]
    public void AConsumableNamesNoItemOfAnotherKind(string itemId, string category, string? kindError)
    {
        var errors = ConsumableErrors(Potion(itemId));

        var named = "consumables[0].itemId names item '" + itemId + "' of category '" + category + "'";
        Assert.Contains(named + ", which a consumable cannot name; its category must be one of food, potion.", errors);
        if (kindError != null)
        {
            Assert.Contains(named + kindError, errors);
        }
    }

    // Each kind is refused on its own, also for an item of a consumable category, and an empty
    // nested object, as Unity's JsonUtility loads an absent one, is no such kind.
    [Fact]
    public void AConsumableItemIsNoBagWeaponAmmunitionOrEquipment()
    {
        var items = ItemCatalogTestData.Compile();
        var potion = items.Definitions.Single(definition => definition.Id == "potion.minor_healing");
        potion.Bag = items.Definitions.Single(definition => definition.Id == "bag.travelers_pack").Bag;
        potion.Weapon = items.Definitions.Single(definition => definition.Id == "weapon.iron_sword").Weapon;
        potion.Ammunition = items.Definitions.Single(definition => definition.Id == "ammunition.bronze_arrow").Ammunition;
        potion.EquipmentSlots = [ItemEquipmentSlotIds.MainHand];
        var mana = items.Definitions.Single(definition => definition.Id == "potion.minor_mana");
        mana.Bag = new BagDefinition { Slots = [] };
        mana.Weapon = new ItemWeaponEntry();
        mana.Ammunition = new ItemAmmunitionEntry();
        var catalog = Catalog(Strike());
        catalog.Consumables = [Potion(), Potion("potion.minor_mana", AbilityEffectKindIds.RestoreMana, 30)];

        var errors = Assert.Throws<AbilityValidationException>(() => AbilityCatalogCompiler.Compile(catalog, items)).Errors;

        const string Named = "consumables[0].itemId names item 'potion.minor_healing' of category 'potion'";
        Assert.Equal(
            [
                Named + ", which is a bag.",
                Named + ", which is a weapon.",
                Named + ", which is ammunition.",
                Named + ", which is equipment."
            ],
            errors);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Potion")]
    [InlineData("_potion")]
    [InlineData("potion_")]
    [InlineData("potion.group")]
    [InlineData("potion-group")]
    public void TheCooldownGroupIsALowerSnakeName(string? group)
    {
        var potion = Potion();
        potion.CooldownGroup = group;

        Assert.Contains(
            "consumables[0].cooldownGroup must be a lower_snake name of at most 64 characters.",
            ConsumableErrors(potion));
    }

    [Fact]
    public void TheCooldownGroupHasItsLength()
    {
        var potion = Potion();
        potion.CooldownGroup = new string('a', AbilityContentRules.MaximumCooldownGroupLength);
        var catalog = Catalog(Strike());
        catalog.Consumables = [potion];
        AbilityCatalogCompiler.Compile(catalog, Items.Value);

        potion.CooldownGroup += "a";

        Assert.Contains(
            "consumables[0].cooldownGroup must be a lower_snake name of at most 64 characters.",
            ConsumableErrors(potion));
    }

    // Every group may run at once and the owner's ability state carries every running group, so
    // a catalog has at most as many groups as the protocol carries.
    [Fact]
    public void TheConsumablesUseAtMostTheGroupsThatTheOwnerStateCarries()
    {
        static ConsumableAuthoringEntry[] Groups(int count)
        {
            return Enumerable.Range(0, count).Select(index =>
            {
                var potion = Potion("potion.test_" + index.ToString("00", System.Globalization.CultureInfo.InvariantCulture));
                potion.CooldownGroup = "group_" + index.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
                return potion;
            }).ToArray();
        }

        const string tooMany = "consumables must use at most 16 cooldown groups, not 17.";
        Assert.DoesNotContain(ConsumableErrors(Groups(16)), error => error.Contains("cooldown groups", StringComparison.Ordinal));
        Assert.Contains(tooMany, ConsumableErrors(Groups(17)));

        // Many consumables may share one group.
        var shared = Groups(17);
        foreach (var potion in shared)
        {
            potion.CooldownGroup = "potion";
        }

        Assert.DoesNotContain(ConsumableErrors(shared), error => error.Contains("cooldown groups", StringComparison.Ordinal));

        var catalog = Catalog(Strike());
        catalog.Consumables = [Potion()];
        var runtime = AbilityCatalogCompiler.Compile(catalog, Items.Value);
        var template = runtime.Consumables[0];
        runtime.Consumables = Enumerable.Range(0, 17).Select(index => new ConsumableDefinition
        {
            ItemId = "potion.test_" + index.ToString("00", System.Globalization.CultureInfo.InvariantCulture),
            CooldownGroup = "group_" + index.ToString("00", System.Globalization.CultureInfo.InvariantCulture),
            CooldownSeconds = template.CooldownSeconds,
            Effects = template.Effects
        }).ToArray();
        AbilityCatalogCompiler.Stamp(runtime);

        Assert.Contains(tooMany, RuntimeErrors(runtime));
    }

    [Fact]
    public void TheConsumableLimitsAreTheProtocolLimits()
    {
        Assert.Equal(Mmorpg.GameProtocol.RealtimeProtocolLimits.MaximumCooldownGroupLength, AbilityContentRules.MaximumCooldownGroupLength);
        Assert.Equal(Mmorpg.GameProtocol.RealtimeProtocolLimits.MaximumConsumableCooldowns, AbilityContentRules.MaximumCooldownGroups);
    }

    [Theory]
    [InlineData(null, "consumables[0].cooldownSeconds is required.")]
    [InlineData(0f, "consumables[0].cooldownSeconds must be above 0 and at most 3600.")]
    [InlineData(-1f, "consumables[0].cooldownSeconds must be above 0 and at most 3600.")]
    [InlineData(3600.5f, "consumables[0].cooldownSeconds must be above 0 and at most 3600.")]
    [InlineData(float.NaN, "consumables[0].cooldownSeconds must be above 0 and at most 3600.")]
    public void TheCooldownIsAboveZeroAndWithinItsLimit(float? seconds, string error)
    {
        var potion = Potion();
        potion.CooldownSeconds = seconds;

        Assert.Contains(error, ConsumableErrors(potion));
    }

    [Fact]
    public void AConsumableHoldsOneToFourEffects()
    {
        var none = Potion();
        none.Effects = [];
        var five = Potion();
        five.Effects = Enumerable.Range(0, 5).Select(_ => SelfEffect(AbilityEffectKindIds.Heal, 1)).ToArray();
        var missing = Potion();
        missing.Effects = [missing.Effects[0], null!];

        Assert.Contains("consumables[0].effects must hold between 1 and 4 effects.", ConsumableErrors(none));
        Assert.Contains("consumables[0].effects must hold between 1 and 4 effects.", ConsumableErrors(five));
        Assert.Contains("consumables[0].effects[1] is required.", ConsumableErrors(missing));
    }

    [Theory]
    [InlineData(AbilityEffectKindIds.Damage)]
    [InlineData("poison")]
    [InlineData(null)]
    public void AConsumableHealsOrRestoresMana(string? kind)
    {
        var potion = Potion();
        potion.Effects[0].Kind = kind;

        Assert.Contains("consumables[0].effects[0].kind must be heal or restore_mana for a consumable.", ConsumableErrors(potion));
    }

    [Fact]
    public void AConsumableEffectLandsOnTheUserWithABaseAmountAlone()
    {
        var target = Potion();
        target.Effects[0].Recipient = AbilityEffectRecipientIds.Target;
        var typed = Potion();
        typed.Effects[0].DamageType = "fire";
        var zero = Potion();
        zero.Effects[0].Amount.Base = 0;
        var weapon = Potion();
        weapon.Effects[0].Amount.WeaponPercent = 10;
        var stat = Potion();
        stat.Effects[0].Amount = Amount(40, 0, "healing_power", 10);
        var missing = Potion();
        missing.Effects[0].Amount = null;

        Assert.Contains("consumables[0].effects[0].recipient must be 'self' for a consumable.", ConsumableErrors(target));
        Assert.Contains("consumables[0].effects[0].damageType must be left out for a consumable.", ConsumableErrors(typed));
        Assert.Contains("consumables[0].effects[0].amount.base must be at least 1 for a consumable.", ConsumableErrors(zero));
        Assert.Contains(
            "consumables[0].effects[0].amount must be a base alone for a consumable: no weaponPercent, stat, or statPercent.",
            ConsumableErrors(weapon));
        Assert.Contains(
            "consumables[0].effects[0].amount must be a base alone for a consumable: no weaponPercent, stat, or statPercent.",
            ConsumableErrors(stat));
        Assert.Contains("consumables[0].effects[0].amount is required.", ConsumableErrors(missing));
    }

    [Fact]
    public void RestoreManaIsOnlyForAConsumable()
    {
        var mend = Mend();
        mend.Effects[0].Kind = AbilityEffectKindIds.RestoreMana;

        Assert.Contains("abilities[0].effects[0].kind 'restore_mana' is only for a consumable.", Errors(mend));
    }

    [Fact]
    public void ARuntimeCatalogChecksItsConsumables()
    {
        var catalog = Catalog(Strike());
        catalog.Consumables = [Potion(), Potion("potion.minor_mana", AbilityEffectKindIds.RestoreMana, 30)];
        var withoutList = AbilityCatalogCompiler.Compile(catalog, Items.Value);
        withoutList.Consumables = null!;
        var unordered = AbilityCatalogCompiler.Compile(catalog, Items.Value);
        unordered.Consumables = [unordered.Consumables[1], unordered.Consumables[0]];
        var missing = AbilityCatalogCompiler.Compile(catalog, Items.Value);
        missing.Consumables[0].CooldownGroup = null!;
        var broken = AbilityCatalogCompiler.Compile(catalog, Items.Value);
        broken.Consumables[0].Effects[0].Recipient = AbilityEffectRecipientIds.Target;
        AbilityCatalogCompiler.Stamp(broken);
        var duplicate = AbilityCatalogCompiler.Compile(catalog, Items.Value);
        duplicate.Consumables = [duplicate.Consumables[0], duplicate.Consumables[0]];

        Assert.Contains("runtime ability catalog must list its consumables.", RuntimeErrors(withoutList));
        Assert.Contains("runtime consumable potion.minor_healing is out of item id order.", RuntimeErrors(unordered));
        Assert.Contains("runtime consumable potion.minor_healing is missing a field or a list entry.", RuntimeErrors(missing));
        Assert.Contains(
            "runtime consumable potion.minor_healing.effects[0].recipient must be 'self' for a consumable.",
            RuntimeErrors(broken));
        Assert.Contains(
            "runtime ability catalog holds a missing, invalid, or duplicate consumable 'potion.minor_healing'.",
            RuntimeErrors(duplicate));
    }

    [Fact]
    public void ALoadedCatalogNeedsTheItemOfEveryConsumable()
    {
        var catalog = Catalog(Strike());
        catalog.Consumables = [Potion()];
        var compiled = AbilityCatalogCompiler.Compile(catalog, Items.Value);
        var items = ItemCatalogTestData.Compile();
        items.Definitions = items.Definitions.Where(definition => definition.Id != "potion.minor_healing").ToArray();

        Assert.Contains(
            "runtime consumable potion.minor_healing.itemId names unknown item 'potion.minor_healing'.",
            Assert.Throws<AbilityValidationException>(() => AbilityItemReferences.Validate(compiled, items)).Errors);
    }

    // The item catalog that a service loads may have changed the item since the ability catalog
    // was compiled.
    [Fact]
    public void ALoadedCatalogNeedsAConsumableItemForEveryConsumable()
    {
        var catalog = Catalog(Strike());
        catalog.Consumables = [Potion()];
        var compiled = AbilityCatalogCompiler.Compile(catalog, Items.Value);
        var items = ItemCatalogTestData.Compile();
        items.Definitions.Single(definition => definition.Id == "potion.minor_healing").Category = "material";

        Assert.Contains(
            "runtime consumable potion.minor_healing.itemId names item 'potion.minor_healing' of category 'material', which a consumable cannot name; its category must be one of food, potion.",
            Assert.Throws<AbilityValidationException>(() => AbilityItemReferences.Validate(compiled, items)).Errors);
    }

    private static IReadOnlyList<string> ConsumableErrors(params ConsumableAuthoringEntry[] consumables)
    {
        var catalog = Catalog(Strike());
        catalog.Consumables = consumables;
        return CatalogErrors(catalog);
    }

    // The Minor Healing Potion of the game content: heals its user by 40 on the potion group's
    // one-minute cooldown.
    private static ConsumableAuthoringEntry Potion(
        string itemId = "potion.minor_healing",
        string kind = AbilityEffectKindIds.Heal,
        int amount = 40)
    {
        return new ConsumableAuthoringEntry
        {
            ItemId = itemId,
            CooldownGroup = "potion",
            CooldownSeconds = 60f,
            Effects = [SelfEffect(kind, amount)]
        };
    }

    private static AbilityEffectAuthoringEntry SelfEffect(string kind, int amount)
    {
        return new AbilityEffectAuthoringEntry
        {
            Kind = kind,
            Recipient = AbilityEffectRecipientIds.Self,
            Amount = Amount(amount, 0, null, 0)
        };
    }

    private static AbilityCatalogRuntimeDocument Compile(params AbilityAuthoringEntry[] abilities)
    {
        return AbilityCatalogCompiler.Compile(Catalog(abilities), Items.Value);
    }

    private static IReadOnlyList<string> Errors(params AbilityAuthoringEntry[] abilities)
    {
        return CatalogErrors(Catalog(abilities));
    }

    private static IReadOnlyList<string> CatalogErrors(AbilityCatalogAuthoringDocument catalog)
    {
        return Assert.Throws<AbilityValidationException>(() => AbilityCatalogCompiler.Compile(catalog, Items.Value)).Errors;
    }

    private static IReadOnlyList<string> RuntimeErrors(AbilityCatalogRuntimeDocument catalog)
    {
        return Assert.Throws<AbilityValidationException>(() => AbilityCatalogCompiler.ValidateRuntime(catalog)).Errors;
    }

    private static AbilityCatalogAuthoringDocument Catalog(params AbilityAuthoringEntry[] abilities)
    {
        return new AbilityCatalogAuthoringDocument
        {
            FormatVersion = AbilityCatalogFormat.Version,
            CatalogId = "core",
            GlobalCooldownSeconds = 1.5f,
            Abilities = abilities
        };
    }

    // An instant Melee strike at the weapon's range: 150 % of the weapon and 40 % of Melee Power.
    private static AbilityAuthoringEntry Strike(string id = "ability.test_strike")
    {
        return new AbilityAuthoringEntry
        {
            Id = id,
            DisplayName = "Test Strike",
            Description = "A test blow.",
            CombatStyle = "melee",
            WeaponRequirement = Style("melee"),
            TargetRule = AbilityTargetRuleIds.Hostile,
            Range = WeaponRange(),
            ManaCost = 0,
            CastTimeSeconds = 0f,
            CooldownSeconds = 12f,
            GlobalCooldown = true,
            UsableWhileMoving = false,
            Effects = [Damage(0, 150, "melee_power", 40)]
        };
    }

    // A cast Magic bolt: 30 + 80 % of Magic Power as fire.
    private static AbilityAuthoringEntry Bolt(string id = "ability.test_bolt")
    {
        var bolt = Strike(id);
        bolt.DisplayName = "Test Bolt";
        bolt.CombatStyle = "magic";
        bolt.WeaponRequirement = Style("magic");
        bolt.Range = FixedRange(10);
        bolt.ManaCost = 12;
        bolt.CastTimeSeconds = 2f;
        bolt.CooldownSeconds = 8f;
        bolt.Effects = [Damage(30, 0, "magic_power", 80, "fire")];
        return bolt;
    }

    // A heal of a friend or the caster: 25 + 100 % of Healing Power.
    private static AbilityAuthoringEntry Mend(string id = "ability.test_mend")
    {
        var mend = Strike(id);
        mend.DisplayName = "Test Mend";
        mend.CombatStyle = AbilityCombatStyleIds.None;
        mend.WeaponRequirement = null;
        mend.TargetRule = AbilityTargetRuleIds.FriendlyOrSelf;
        mend.Range = FixedRange(10);
        mend.ManaCost = 15;
        mend.CastTimeSeconds = 2f;
        mend.CooldownSeconds = 10f;
        mend.Effects = [Heal(25, "healing_power", 100)];
        return mend;
    }

    private static AbilityEffectAuthoringEntry Damage(
        int @base,
        int weaponPercent,
        string? stat,
        int statPercent,
        string damageType = "normal")
    {
        return new AbilityEffectAuthoringEntry
        {
            Kind = AbilityEffectKindIds.Damage,
            Recipient = AbilityEffectRecipientIds.Target,
            DamageType = damageType,
            Amount = Amount(@base, weaponPercent, stat, statPercent)
        };
    }

    private static AbilityEffectAuthoringEntry Heal(
        int @base,
        string? stat,
        int statPercent,
        string recipient = AbilityEffectRecipientIds.Target)
    {
        return new AbilityEffectAuthoringEntry
        {
            Kind = AbilityEffectKindIds.Heal,
            Recipient = recipient,
            Amount = Amount(@base, 0, stat, statPercent)
        };
    }

    private static AbilityAmountAuthoringEntry Amount(int @base, int weaponPercent, string? stat, int statPercent)
    {
        return new AbilityAmountAuthoringEntry
        {
            Base = @base,
            WeaponPercent = weaponPercent,
            Stat = stat,
            StatPercent = statPercent
        };
    }

    private static AbilityWeaponRequirementAuthoringEntry Style(string combatStyle)
    {
        return new AbilityWeaponRequirementAuthoringEntry { CombatStyle = combatStyle };
    }

    private static AbilityWeaponRequirementAuthoringEntry Families(params string[] families)
    {
        return new AbilityWeaponRequirementAuthoringEntry { WeaponFamilies = families };
    }

    private static AbilityRangeAuthoringEntry WeaponRange()
    {
        return new AbilityRangeAuthoringEntry { Kind = AbilityRangeKindIds.Weapon };
    }

    private static AbilityRangeAuthoringEntry FixedRange(float distance)
    {
        return new AbilityRangeAuthoringEntry { Kind = AbilityRangeKindIds.Fixed, Distance = distance };
    }
}
