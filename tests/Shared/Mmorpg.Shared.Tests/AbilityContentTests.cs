using Mmorpg.Testing.Content;
using Mmorpg.Tools.AbilityCatalogCompiler;
using Mmorpg.Tools.ContentPipeline;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Text;

namespace Mmorpg.Shared.Tests;

// The checked-in abilities: the three of the first slice, one per kind of ability.
public sealed class AbilityContentTests
{
    private static readonly Lazy<AbilityCatalogRuntimeDocument> Catalog = new(AbilityCatalogTestData.Compile);

    [Fact]
    public void CheckedInAbilitiesMatchTheGeneratedCatalog()
    {
        AbilityCatalogCompiler.ValidateRuntime(Catalog.Value);

        Assert.Equal(
            AbilityJson.SerializeRuntime(Catalog.Value),
            StrictContentJson.NormalizeLineEndings(AbilityCatalogTestData.RuntimeJson));
    }

    [Fact]
    public void TheCatalogHasTheOneGlobalCooldownAndTheThreeAbilities()
    {
        Assert.Equal("core", Catalog.Value.CatalogId);
        Assert.Equal(1.5f, Catalog.Value.GlobalCooldownSeconds);
        Assert.Equal(
            ["ability.fire_bolt", "ability.heavy_strike", "ability.mend"],
            Catalog.Value.Abilities.Select(ability => ability.Id));
    }

    // A Melee weapon strike at the weapon's range: 150 % of the weapon roll and 40 % of Melee Power.
    [Fact]
    public void HeavyStrikeHitsHardWithTheMeleeWeapon()
    {
        var strike = Ability("ability.heavy_strike");

        Assert.Equal("melee", strike.CombatStyle);
        Assert.Equal("melee", strike.WeaponRequirement.CombatStyle);
        Assert.Empty(strike.WeaponRequirement.WeaponFamilies);
        Assert.Equal(AbilityTargetRuleIds.Hostile, strike.TargetRule);
        Assert.Equal(AbilityRangeKindIds.Weapon, strike.Range.Kind);
        Assert.Equal(0, strike.ManaCost);
        Assert.Equal(0f, strike.CastTimeSeconds);
        Assert.Equal(12f, strike.CooldownSeconds);
        Assert.True(strike.GlobalCooldown);
        Assert.False(strike.UsableWhileMoving);
        var effect = Assert.Single(strike.Effects);
        AssertEffect(effect, AbilityEffectKindIds.Damage, "normal", 0, 150, "melee_power", 40);
    }

    // A cast Magic bolt as far as the Oak Staff reaches: 30 + 80 % of Magic Power as fire.
    [Fact]
    public void FireBoltIsACastMagicBoltAtTheStaffsRange()
    {
        var bolt = Ability("ability.fire_bolt");
        var staff = ItemCatalogTestData.Compile().Definitions.Single(item => item.Id == "weapon.oak_staff");

        Assert.Equal("magic", bolt.CombatStyle);
        Assert.Equal("magic", bolt.WeaponRequirement.CombatStyle);
        Assert.Equal(AbilityTargetRuleIds.Hostile, bolt.TargetRule);
        Assert.Equal(AbilityRangeKindIds.Fixed, bolt.Range.Kind);
        Assert.Equal(staff.Weapon.Range, bolt.Range.Distance);
        Assert.Equal(10f, bolt.Range.Distance);
        Assert.Equal(12, bolt.ManaCost);
        Assert.Equal(2f, bolt.CastTimeSeconds);
        Assert.Equal(8f, bolt.CooldownSeconds);
        Assert.True(bolt.GlobalCooldown);
        Assert.False(bolt.UsableWhileMoving);
        var effect = Assert.Single(bolt.Effects);
        AssertEffect(effect, AbilityEffectKindIds.Damage, "fire", 30, 0, "magic_power", 80);
    }

    // A heal of a friend or oneself that any character can cast: 25 + 100 % of Healing Power.
    [Fact]
    public void MendHealsAFriendOrTheCasterWithoutAWeapon()
    {
        var mend = Ability("ability.mend");

        Assert.Equal(AbilityCombatStyleIds.None, mend.CombatStyle);
        Assert.Equal(string.Empty, mend.WeaponRequirement.CombatStyle);
        Assert.Empty(mend.WeaponRequirement.WeaponFamilies);
        Assert.Equal(AbilityTargetRuleIds.FriendlyOrSelf, mend.TargetRule);
        Assert.Equal(AbilityRangeKindIds.Fixed, mend.Range.Kind);
        Assert.Equal(10f, mend.Range.Distance);
        Assert.Equal(15, mend.ManaCost);
        Assert.Equal(2f, mend.CastTimeSeconds);
        Assert.Equal(10f, mend.CooldownSeconds);
        Assert.True(mend.GlobalCooldown);
        Assert.False(mend.UsableWhileMoving);
        var effect = Assert.Single(mend.Effects);
        AssertEffect(effect, AbilityEffectKindIds.Heal, string.Empty, 25, 0, "healing_power", 100);
    }

    // The two potions share the potion group's one-minute cooldown: the healing potion restores
    // 40 health and the mana potion 30 mana, to the one who drinks it.
    [Fact]
    public void ThePotionsRestoreHealthAndManaOnOneSharedCooldown()
    {
        Assert.Equal(
            ["potion.minor_healing", "potion.minor_mana"],
            Catalog.Value.Consumables.Select(consumable => consumable.ItemId));
        var items = ItemCatalogTestData.Compile();
        foreach (var consumable in Catalog.Value.Consumables)
        {
            Assert.Equal("potion", consumable.CooldownGroup);
            Assert.Equal(60f, consumable.CooldownSeconds);
            Assert.Contains(items.Definitions, item => item.Id == consumable.ItemId);
        }

        var heal = Assert.Single(Catalog.Value.Consumables[0].Effects);
        Assert.Equal(AbilityEffectKindIds.Heal, heal.Kind);
        Assert.Equal(AbilityEffectRecipientIds.Self, heal.Recipient);
        Assert.Equal(40, heal.Amount.Base);
        var mana = Assert.Single(Catalog.Value.Consumables[1].Effects);
        Assert.Equal(AbilityEffectKindIds.RestoreMana, mana.Kind);
        Assert.Equal(AbilityEffectRecipientIds.Self, mana.Recipient);
        Assert.Equal(30, mana.Amount.Base);
    }

    // Pace in the ability design: no ability exists only to fill the time between others, so no
    // damage ability is free of a cooldown. Content holds this rule, not the compiler, because
    // test catalogs and later Mob abilities may need a cooldown of 0.
    [Fact]
    public void EveryDamageAbilityHasACooldown()
    {
        var damaging = Catalog.Value.Abilities
            .Where(ability => ability.Effects.Any(effect => effect.Kind == AbilityEffectKindIds.Damage))
            .ToArray();

        Assert.NotEmpty(damaging);
        Assert.All(damaging, ability => Assert.True(
            ability.CooldownSeconds > 0f,
            ability.Id + " deals damage and has no cooldown."));
    }

    [Fact]
    public void EveryAbilityHasItsNameAndDescriptionInTheTextTable()
    {
        var table = ContentText.FromAbilityCatalog(AbilityCatalogTestData.LoadAuthoring());

        Assert.Equal(TextTableIds.Abilities, table.TableId);
        Assert.Equal(Catalog.Value.Abilities.Length * 2, table.Entries.Length);
        foreach (var ability in Catalog.Value.Abilities)
        {
            Assert.Contains(table.Entries, entry => entry.Key == TextKeys.AbilityName(ability.Id));
            Assert.Contains(table.Entries, entry => entry.Key == TextKeys.AbilityDescription(ability.Id));
        }

        Assert.Contains(table.Entries, entry => entry.Key == "ability/ability.heavy_strike/name" && entry.Text == "Heavy Strike");
    }

    private static AbilityDefinition Ability(string id)
    {
        return Catalog.Value.Abilities.Single(ability => ability.Id == id);
    }

    private static void AssertEffect(
        AbilityEffectDefinition effect,
        string kind,
        string damageType,
        int @base,
        int weaponPercent,
        string stat,
        int statPercent)
    {
        Assert.Equal(kind, effect.Kind);
        Assert.Equal(AbilityEffectRecipientIds.Target, effect.Recipient);
        Assert.Equal(damageType, effect.DamageType);
        Assert.Equal(@base, effect.Amount.Base);
        Assert.Equal(weaponPercent, effect.Amount.WeaponPercent);
        Assert.Equal(stat, effect.Amount.Stat);
        Assert.Equal(statPercent, effect.Amount.StatPercent);
    }
}
