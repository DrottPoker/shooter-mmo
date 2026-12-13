using Mmorpg.SimulationWorker.Items;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;

namespace Mmorpg.SimulationWorker.Combat;

public enum CombatLoadoutStatus
{
    Ready,
    WeaponMissing,
    AmmunitionMissing,
    AmmunitionIncompatible
}

// One attack a combatant can release: its damage roll, interval, range, and, for a
// projectile, its speed. A Ranged attack also names the ammunition family it fires, and a
// Magic attack the mana it costs. An attack releases WindupTicks after it starts, when the
// body's attack clip strikes or looses; 0 releases at once. DamagePercent is the share of the
// strike the attack deals, below 100 for a weapon in the off hand. WeaponFamily names the
// weapon's family, which an ability's weapon requirement may ask for; a Mob's attack has none.
public sealed record CombatAttackProfile(
    string SourceId,
    string CombatStyle,
    string DamageType,
    int MinimumDamage,
    int MaximumDamage,
    uint IntervalTicks,
    float Range,
    float ProjectileSpeed,
    string? AmmunitionFamily,
    int ManaCost,
    uint WindupTicks = 0,
    int DamagePercent = 100,
    string? WeaponFamily = null)
{
    public bool ConsumesAmmunition => AmmunitionFamily is not null;

    public bool CostsMana => ManaCost > 0;
}

// The equipped ammunition stack as GameService last committed it, with the damage range every
// shot rolls and adds to the weapon's roll.
public sealed record EquippedAmmunition(
    Guid ItemInstanceId,
    string DefinitionId,
    string AmmunitionFamily,
    int MinimumDamage,
    int MaximumDamage,
    int Quantity,
    long Revision);

// OffHandAttack is the attack of a second Melee weapon in the off hand, which a dual wielder
// makes on that weapon's own interval. Both attacks then share the shorter range of the two.
public sealed record PlayerCombatLoadout(
    CombatLoadoutStatus Status,
    CombatAttackProfile? Attack,
    EquippedAmmunition? Ammunition,
    CombatAttackProfile? OffHandAttack = null);

// Reads a character's attack and stats from its committed equipment and the item catalog the
// worker loaded. Unknown definitions count as missing; the catalog lockstep with
// GameService makes them impossible in practice.
public sealed class CombatItemCatalog
{
    private readonly Dictionary<string, ItemDefinition> definitions;
    private readonly Dictionary<string, ItemWeaponFamilyEntry> weaponFamilies;
    private readonly ItemWeaponFamilyEntry[] weaponFamilyList;
    private readonly Dictionary<string, int> statIndexes;
    private readonly GearStatEntry[] stats;
    private readonly GearStatRulesEntry gearStatRules;
    private readonly int tickRateHz;

    public CombatItemCatalog(ItemCatalogRuntimeDocument catalog, int tickRateHz)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        if (tickRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tickRateHz));
        }

        definitions = (catalog.Definitions ?? Array.Empty<ItemDefinition>())
            .ToDictionary(definition => definition.Id, StringComparer.Ordinal);
        weaponFamilyList = catalog.WeaponFamilies ?? Array.Empty<ItemWeaponFamilyEntry>();
        weaponFamilies = weaponFamilyList.ToDictionary(family => family.Id, StringComparer.Ordinal);

        // Every stat whose effect is coded comes from the stat catalog; a catalog without one is
        // broken, never a reason to guess a base value.
        var catalogStats = catalog.Stats ?? Array.Empty<GearStatEntry>();
        stats = new GearStatEntry[GearStatIds.All.Length];
        statIndexes = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var index = 0; index < GearStatIds.All.Length; index++)
        {
            var id = GearStatIds.All[index];
            stats[index] = catalogStats.FirstOrDefault(stat => stat is not null && string.Equals(stat.Id, id, StringComparison.Ordinal))
                ?? throw new ArgumentException($"The item catalog's stat catalog has no stat '{id}'.", nameof(catalog));
            statIndexes.Add(id, index);
        }

        // How the stats count in a hit; a catalog without its stat rules is broken as well.
        var statRules = catalog.StatRules
            ?? throw new ArgumentException("The item catalog has no stat rules.", nameof(catalog));
        gearStatRules = statRules;
        StatRules = new CombatStatRules(
            statRules.PowerPerDamagePerSecond,
            statRules.CriticalDamageBonusPercent,
            statRules.BlockReductionPercent,
            statRules.ArmorHitFactor,
            statRules.OffHandDamagePercent);

        this.tickRateHz = tickRateHz;
        BaseStats = Build(stats.Select(stat => (long)stat.BaseValue).ToArray());
    }

    // The stats of a character without gear.
    public CombatStats BaseStats { get; }

    // How the stats of attacker and target count in a hit, from the item catalog's stat rules.
    public CombatStatRules StatRules { get; }

    // The base values plus the stats of every equipped item, once per item whatever its quantity.
    // A stat with a highest value never passes it, a chance never falls below 0, the maximum
    // health stays at least 1 and the maximum mana at least 0, and both stay within content.
    public CombatStats ResolveStats(CharacterItemState itemState)
    {
        ArgumentNullException.ThrowIfNull(itemState);
        var sums = stats.Select(stat => (long)stat.BaseValue).ToArray();
        foreach (var item in itemState.Equipment)
        {
            if (!definitions.TryGetValue(item.DefinitionId, out var definition) || definition.Stats is null)
            {
                continue;
            }

            foreach (var stat in definition.Stats)
            {
                if (stat is not null && stat.StatId is not null && statIndexes.TryGetValue(stat.StatId, out var index))
                {
                    sums[index] += stat.Value;
                }
            }
        }

        return Build(sums);
    }

    // The character's Gear Power in tenths: the sum of the compiled Gear Power of every equipped
    // item, once per item whatever its quantity, plus the equipped ammunition with the weapon
    // that fires it, kept within an int. A weapon in the off hand counts its own damage at the
    // off-hand share. An unknown definition adds nothing, as it adds no stat.
    public int ResolveGearPowerTenths(CharacterItemState itemState)
    {
        ArgumentNullException.ThrowIfNull(itemState);
        long sum = 0;
        foreach (var item in itemState.Equipment)
        {
            if (definitions.TryGetValue(item.DefinitionId, out var definition))
            {
                sum += definition.Weapon is not null
                    && string.Equals(item.EquipmentSlotId, ItemEquipmentSlotIds.OffHand, StringComparison.Ordinal)
                    ? GearPower.OfOffHandWeapon(definition, stats, gearStatRules)
                    : definition.GearPowerTenths;
            }
        }

        sum += AmmunitionGearPowerTenths(itemState);
        return (int)Math.Clamp(sum, int.MinValue, int.MaxValue);
    }

    // Ammunition counts with the Ranged weapon in the main hand that fires its family, as damage
    // per second at that weapon's speed. With any other weapon, or none, it counts nothing.
    private long AmmunitionGearPowerTenths(CharacterItemState itemState)
    {
        var ammunitionItem = itemState.FindEquipped(ItemEquipmentSlotIds.Ammunition);
        var weaponItem = itemState.FindEquipped(ItemEquipmentSlotIds.MainHand);
        return ammunitionItem is not null
            && weaponItem is not null
            && definitions.TryGetValue(ammunitionItem.DefinitionId, out var ammunition)
            && definitions.TryGetValue(weaponItem.DefinitionId, out var weapon)
            ? GearPower.OfEquippedAmmunition(ammunition, weapon, weaponFamilyList, gearStatRules)
            : 0;
    }

    public PlayerCombatLoadout Resolve(CharacterItemState itemState)
    {
        ArgumentNullException.ThrowIfNull(itemState);
        var ammunition = ResolveAmmunition(itemState);
        var weaponItem = itemState.FindEquipped(ItemEquipmentSlotIds.MainHand);
        if (weaponItem is null
            || !definitions.TryGetValue(weaponItem.DefinitionId, out var weapon)
            || weapon.Weapon is null
            || !weaponFamilies.TryGetValue(weapon.Weapon.WeaponFamily, out var family))
        {
            return new PlayerCombatLoadout(CombatLoadoutStatus.WeaponMissing, null, ammunition);
        }

        var attack = Profile(weapon, family, 100);
        if (!attack.ConsumesAmmunition)
        {
            return ResolveOffHand(itemState, attack) is { } offHand
                ? new PlayerCombatLoadout(
                    CombatLoadoutStatus.Ready,
                    attack with { Range = Math.Min(attack.Range, offHand.Range) },
                    ammunition,
                    offHand with { Range = Math.Min(attack.Range, offHand.Range) })
                : new PlayerCombatLoadout(CombatLoadoutStatus.Ready, attack, ammunition);
        }

        if (ammunition is null || ammunition.Quantity <= 0)
        {
            return new PlayerCombatLoadout(CombatLoadoutStatus.AmmunitionMissing, attack, ammunition);
        }

        return string.Equals(ammunition.AmmunitionFamily, attack.AmmunitionFamily, StringComparison.Ordinal)
            ? new PlayerCombatLoadout(CombatLoadoutStatus.Ready, attack, ammunition)
            : new PlayerCombatLoadout(CombatLoadoutStatus.AmmunitionIncompatible, attack, ammunition);
    }

    // The off hand attacks only next to a Melee weapon in the main hand, and only with a Melee
    // weapon of its own; a shield or anything else there attacks nothing.
    private CombatAttackProfile? ResolveOffHand(CharacterItemState itemState, CombatAttackProfile mainHand)
    {
        var item = itemState.FindEquipped(ItemEquipmentSlotIds.OffHand);
        return string.Equals(mainHand.CombatStyle, CombatStyleIds.Melee, StringComparison.Ordinal)
            && item is not null
            && definitions.TryGetValue(item.DefinitionId, out var weapon)
            && weapon.Weapon is not null
            && weaponFamilies.TryGetValue(weapon.Weapon.WeaponFamily, out var family)
            && string.Equals(family.CombatStyle, CombatStyleIds.Melee, StringComparison.Ordinal)
            ? Profile(weapon, family, StatRules.OffHandDamagePercent)
            : null;
    }

    private CombatAttackProfile Profile(ItemDefinition weapon, ItemWeaponFamilyEntry family, int damagePercent)
    {
        var ranged = string.Equals(family.CombatStyle, CombatStyleIds.Ranged, StringComparison.Ordinal);
        var magic = string.Equals(family.CombatStyle, CombatStyleIds.Magic, StringComparison.Ordinal);
        return new CombatAttackProfile(
            weapon.Id,
            family.CombatStyle,
            weapon.Weapon!.DamageType,
            weapon.Weapon.MinimumDamage,
            weapon.Weapon.MaximumDamage,
            Math.Max(1u, CombatTicks.FromSeconds(weapon.Weapon.AttackIntervalSeconds, tickRateHz)),
            weapon.Weapon.Range,
            Math.Max(0f, family.ProjectileSpeed),
            ranged && !string.IsNullOrEmpty(family.AmmunitionFamily) ? family.AmmunitionFamily : null,
            magic ? Math.Max(0, weapon.Weapon.ManaCost) : 0,
            family.WindupSeconds > 0f ? CombatTicks.FromSeconds(family.WindupSeconds, tickRateHz) : 0u,
            damagePercent,
            family.Id);
    }

    private EquippedAmmunition? ResolveAmmunition(CharacterItemState itemState)
    {
        var item = itemState.FindEquipped(ItemEquipmentSlotIds.Ammunition);
        if (item is null
            || !definitions.TryGetValue(item.DefinitionId, out var definition)
            || definition.Ammunition is null)
        {
            return null;
        }

        return new EquippedAmmunition(
            item.ItemInstanceId,
            item.DefinitionId,
            definition.Ammunition.AmmunitionFamily,
            definition.Ammunition.MinimumDamage,
            definition.Ammunition.MaximumDamage,
            item.Quantity,
            item.Revision);
    }

    private CombatStats Build(long[] sums)
    {
        return new CombatStats(
            (int)Math.Clamp(Value(GearStatIds.Health), 1, CombatContentRules.MaximumHealth),
            (int)Math.Clamp(Value(GearStatIds.Mana), 0, CombatContentRules.MaximumMana),
            (int)Value(GearStatIds.MeleePower),
            (int)Value(GearStatIds.RangedPower),
            (int)Value(GearStatIds.MagicPower),
            (int)Value(GearStatIds.HealingPower),
            (int)Value(GearStatIds.CriticalChance),
            (int)Value(GearStatIds.Armor),
            (int)Value(GearStatIds.MagicDefense),
            (int)Value(GearStatIds.Penetration),
            (int)Value(GearStatIds.BlockChance),
            (int)Value(GearStatIds.DodgeChance));

        // The sum of one stat within its highest value, a chance at least 0, and within an int.
        long Value(string id)
        {
            var index = statIndexes[id];
            var value = sums[index];
            var highest = stats[index].HighestValue;
            if (highest > 0)
            {
                value = Math.Min(value, highest);
            }

            if (GearStatIds.IsChance(id))
            {
                value = Math.Max(value, 0);
            }

            return Math.Clamp(value, int.MinValue, int.MaxValue);
        }
    }
}
