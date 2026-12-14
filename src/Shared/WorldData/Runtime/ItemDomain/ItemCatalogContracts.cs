using System;

namespace Mmorpg.WorldData.Items
{
    public static class ItemCatalogFormat
    {
        public const int Version = 16;

        // Hashed into every structural fingerprint instead of the format version, so a new
        // format that adds non-structural fields leaves persisted definitions compatible. It
        // changes only when the meaning of a structural field changes.
        public const int StructuralFingerprintVersion = 4;

        // Tags and equipment slot ids travel in realtime item and corpse messages, so
        // they must fit the protocol limits that RealtimeProtocolLimits defines.
        public const int MaximumIdentifierLength = 128;
        public const int MaximumTagLength = 64;
        public const int MaximumEquipmentSlotIdLength = 64;
        public const int MaximumAcceptedTagsPerSlot = 16;

        // An equipment slot quantity and a stack size both fit the protocol's i32 quantity.
        public const int MaximumQuantity = 1_000_000;
        public const int MaximumContainerSlotCapacity = 65535;

        // Base item value in currency units. A vendor price never exceeds the maximum balance.
        public const long MaximumItemValue = 1_000_000_000L;
        public const int MaximumCurrencyDisplayNameLength = 32;
        public const int MaximumOffersPerVendor = 32;
        public const int MaximumToolKindsPerDefinition = 8;

        // The largest stat value of the stat catalog and of an item, in either direction.
        public const int MaximumStatValue = 1_000_000;

        // The Gear Power value of one stat point is stored in hundredths: 100 is 1.
        public const int MaximumGearPowerValueHundredths = 100_000;

        // A chance counts whole percent points, so its highest value is at most 100.
        public const int MaximumChancePercent = 100;

        // The bounds of the stat rules.
        public const int MinimumPowerPerDamagePerSecond = 1;
        public const int MaximumPowerPerDamagePerSecond = 1000;
        public const int MaximumCriticalDamageBonusPercent = 1000;
        public const int MaximumBlockReductionPercent = 100;
        public const int MinimumArmorHitFactor = 1;
        public const int MaximumArmorHitFactor = 100;
        public const int MinimumOffHandDamagePercent = 1;
        public const int MaximumOffHandDamagePercent = 100;

        // A definition's Gear Power, in tenths, stays within this in either direction.
        public const long MaximumGearPowerTenths = 1_000_000_000L;

        // The bounds of the Gear Power ceiling, in whole Gear Power.
        public const int MaximumGearPowerCeilingAtLevelOne = 10_000_000;
        public const int MaximumGearPowerCeilingPerLevel = 10_000;
    }

    // The stats whose effect is coded. The stat catalog lists exactly these, in display order.
    public static class GearStatIds
    {
        public const string Health = "health";
        public const string Mana = "mana";
        public const string MeleePower = "melee_power";
        public const string RangedPower = "ranged_power";
        public const string MagicPower = "magic_power";
        public const string HealingPower = "healing_power";
        public const string CriticalChance = "critical_chance";
        public const string Armor = "armor";
        public const string MagicDefense = "magic_defense";
        public const string Penetration = "penetration";
        public const string BlockChance = "block_chance";
        public const string DodgeChance = "dodge_chance";

        public static readonly string[] All =
        {
            Health,
            Mana,
            MeleePower,
            RangedPower,
            MagicPower,
            HealingPower,
            CriticalChance,
            Armor,
            MagicDefense,
            Penetration,
            BlockChance,
            DodgeChance
        };

        // The stats a Mob's combat profile may carry, in display order. A Mob's health and damage
        // are fields of their own, and a Power stat would only be a second way to write its damage.
        public static readonly string[] MobStats =
        {
            CriticalChance,
            Armor,
            MagicDefense,
            Penetration,
            BlockChance,
            DodgeChance
        };

        // A chance is counted in whole percent points and always has a highest value.
        public static bool IsChance(string statId)
        {
            return string.Equals(statId, CriticalChance, StringComparison.Ordinal)
                || string.Equals(statId, BlockChance, StringComparison.Ordinal)
                || string.Equals(statId, DodgeChance, StringComparison.Ordinal);
        }
    }

    // Only the ids that rules give a meaning to. Every other category, tag, and
    // equipment slot is content.
    public static class ItemCategoryIds
    {
        // Weapons carry weapon combat data.
        public const string Weapon = "weapon";

        // Ammunition carries ammunition combat data.
        public const string Ammunition = "ammunition";

        // Bag definitions own a Bag layout.
        public const string Bag = "bag";

        // A protected quest item cannot be destroyed by the player.
        public const string QuestItem = "quest_item";

        // A consumable of the ability catalog names an item of one of these two categories.
        public const string Food = "food";
        public const string Potion = "potion";
    }

    public static class ItemEquipmentSlotIds
    {
        // The equipped Bag activates its contents and adds its carry-capacity bonus.
        public const string Bag = "bag";

        // Gathering requires a tool of the right kind equipped in this slot.
        public const string Tool = "tool";

        // The weapon in this slot attacks.
        public const string MainHand = "main_hand";

        // A shield, or a second one-handed Melee weapon, which attacks at a share of its damage.
        public const string OffHand = "off_hand";

        // A Ranged weapon fires the stack in this slot.
        public const string Ammunition = "ammunition";
    }

    public static class ItemPolicyIds
    {
        public const string ProtectedOnDeath = "protected_on_death";
        public const string Insured = "insured";
    }

    public static class BagSlotKindIds
    {
        public const string General = "general";
        public const string Specialized = "specialized";
    }

    [Serializable]
    public sealed class ItemCatalogAuthoringDocument
    {
        public int FormatVersion;
        public string CatalogId;
        public ItemCharacterSettingsEntry Character;
        public ItemEconomySettingsEntry Economy;
        public ItemCatalogIdentityEntry[] Categories;
        public ItemCatalogIdentityEntry[] Tags;
        public ItemCatalogIdentityEntry[] ToolKinds;
        public ItemEquipmentSlotEntry[] EquipmentSlots;
        public ItemWeaponFamilyEntry[] WeaponFamilies;
        public ItemCatalogIdentityEntry[] AmmunitionFamilies;
        public GearStatEntry[] Stats;
        public GearStatRulesEntry StatRules;
        public GearPowerCeilingEntry GearPowerCeiling;
        public ItemDefinitionAuthoringEntry[] Definitions;
        public VendorProfileAuthoringEntry[] Vendors;
        public ItemCatalogRetiredIdsEntry Retired;
    }

    // A stat of the stat catalog. Every character has the base value without gear. A highest
    // value of 0 means none. The Gear Power value of one point is stored in hundredths.
    [Serializable]
    public sealed class GearStatEntry
    {
        public string Id;
        public string DisplayName;
        public int BaseValue = -1;
        public int HighestValue = -1;
        public int GearPowerValueHundredths = -1;
    }

    // The tunables of the stat formulas: how much Power gives one damage per second, how much a
    // critical hit adds, how much a block takes off, how strongly the size of a hit counts
    // against Armor and Magic Defense, and the Gear Power of one point of damage per second of a
    // weapon's or ammunition's own damage, in hundredths, and the share of its damage, in percent,
    // that a weapon in the off hand deals.
    [Serializable]
    public sealed class GearStatRulesEntry
    {
        public int PowerPerDamagePerSecond = -1;
        public int CriticalDamageBonusPercent = -1;
        public int BlockReductionPercent = -1;
        public int ArmorHitFactor = -1;
        public int WeaponDamageGearPowerValueHundredths = -1;
        public int OffHandDamagePercent = -1;
    }

    // The most Gear Power an item of a required level should have before the content tools warn:
    // AtLevelOne for level 1 and PerLevel more for every level above it, in whole Gear Power.
    [Serializable]
    public sealed class GearPowerCeilingEntry
    {
        public int AtLevelOne = -1;
        public int PerLevel = -1;
    }

    // One stat that an item gives while equipped. A chance counts whole percent points.
    [Serializable]
    public sealed class ItemStatValueEntry
    {
        public string StatId;
        public int Value;
    }

    // Per-character item settings that every new character starts with.
    [Serializable]
    public sealed class ItemCharacterSettingsEntry
    {
        public long BaseCarryCapacity;
        public int InventorySlotCount;
        public int BankSlotCount;
    }

    // The character currency: its display name and the balance every new character starts
    // with. The balance itself is character state that GameService owns.
    [Serializable]
    public sealed class ItemEconomySettingsEntry
    {
        public string CurrencyDisplayName;
        public long StartingBalance = -1;
    }

    [Serializable]
    public sealed class ItemCatalogIdentityEntry
    {
        public string Id;
        public string DisplayName;
    }

    // Equipment slots are listed in display order. A slot holds one item instance whose
    // quantity is at most MaximumQuantity, so a stack only fits a slot that allows it.
    [Serializable]
    public sealed class ItemEquipmentSlotEntry
    {
        public string Id;
        public string DisplayName;
        public int MaximumQuantity;
    }

    // A weapon family names its combat style and, for Ranged, the ammunition family it
    // fires. Projectiles fly at the projectile speed; 0 hits at once and suits Melee. An
    // attack releases its blow, arrow, or bolt the windup after it starts, when the body's
    // attack clip strikes or looses; 0 releases at once.
    [Serializable]
    public sealed class ItemWeaponFamilyEntry
    {
        public string Id;
        public string DisplayName;
        public string CombatStyle;
        public string AmmunitionFamily;
        public float ProjectileSpeed = -1f;
        public float WindupSeconds = -1f;
    }

    // Weapon combat data: base damage roll, damage type, attack interval, range, and the mana
    // every attack of a Magic weapon costs.
    [Serializable]
    public sealed class ItemWeaponEntry
    {
        public string WeaponFamily;
        public string DamageType;
        public int MinimumDamage = -1;
        public int MaximumDamage = -1;
        public float AttackIntervalSeconds;
        public float Range;
        public int ManaCost = -1;
    }

    // Ammunition combat data: its family and the damage range every shot rolls and adds to the
    // weapon's roll.
    [Serializable]
    public sealed class ItemAmmunitionEntry
    {
        public string AmmunitionFamily;
        public int MinimumDamage = -1;
        public int MaximumDamage = -1;
    }

    // Ids that were released and removed. A retired id can never return with another
    // meaning, and GameService retires its rows once nothing references them.
    [Serializable]
    public sealed class ItemCatalogRetiredIdsEntry
    {
        public string[] Categories;
        public string[] Tags;
        public string[] EquipmentSlots;
        public string[] Definitions;
    }

    [Serializable]
    public sealed class ItemDefinitionAuthoringEntry
    {
        public string Id;
        public string DisplayName;
        public string Category;
        public string[] Tags;
        public string[] ToolKinds;
        public long UnitWeight = -1;
        public long Value = -1;
        public int MaximumStackSize;
        public string[] EquipmentSlots;
        public string[] BlockedEquipmentSlots;
#pragma warning disable UAC1001 // Never Unity-serialized; null marks a missing authoring field.
        public bool? PlayerDestroyable;
#pragma warning restore UAC1001
        public string[] DefaultPolicies;
        public BagDefinitionAuthoringEntry Bag;
        public int RequiredCharacterLevel;
        public ItemWeaponEntry Weapon;
        public ItemAmmunitionEntry Ammunition;
        public ItemStatValueEntry[] Stats;
    }

    [Serializable]
    public sealed class BagDefinitionAuthoringEntry
    {
        public long CarryCapacityBonus = -1;
        public BagSlotAuthoringEntry[] Slots;
    }

    [Serializable]
    public sealed class BagSlotAuthoringEntry
    {
        public int Index = -1;
        public string Kind;
        public string[] AcceptedTags;
    }

    // An NPC vendor's offers and prices. Rates are named from the player's side: the player
    // purchases offers at PurchasePriceBasisPoints of item value and sells items of the sale
    // categories at SalePriceBasisPoints.
    [Serializable]
    public sealed class VendorProfileAuthoringEntry
    {
        public string Id;
        public string DisplayName;
        public VendorOfferEntry[] Offers;
        public int PurchasePriceBasisPoints;
        public int SalePriceBasisPoints = -1;
        public string[] SaleCategories;
    }

    [Serializable]
    public sealed class VendorOfferEntry
    {
        public string DefinitionId;
    }

    // The compiled catalog carries no text: every DisplayName and the CurrencyDisplayName of
    // the entries it shares with the authoring document are null here, and the names are in
    // the item text table.
    [Serializable]
    public sealed class ItemCatalogRuntimeDocument
    {
        public int FormatVersion;
        public string CatalogId;
        public string Revision;
        public ItemCharacterSettingsEntry Character;
        public ItemEconomySettingsEntry Economy;
        public ItemCatalogIdentityEntry[] Categories;
        public ItemCatalogIdentityEntry[] Tags;
        public ItemCatalogIdentityEntry[] ToolKinds;
        public ItemEquipmentSlotEntry[] EquipmentSlots;
        public ItemWeaponFamilyEntry[] WeaponFamilies;
        public ItemCatalogIdentityEntry[] AmmunitionFamilies;
        public GearStatEntry[] Stats;
        public GearStatRulesEntry StatRules;
        public GearPowerCeilingEntry GearPowerCeiling;
        public ItemDefinition[] Definitions;
        public VendorProfileDefinition[] Vendors;
        public ItemCatalogRetiredIdsEntry Retired;
    }

    [Serializable]
    public sealed class ItemDefinition
    {
        public string Id;
        public string Category;
        public string[] Tags;
        public string[] ToolKinds;
        public long UnitWeight;
        public long Value;
        public int MaximumStackSize;
        public string[] EquipmentSlots;
        public string[] BlockedEquipmentSlots;
        public bool PlayerDestroyable;
        public string[] DefaultPolicies;
        public BagDefinition Bag;
        public int RequiredCharacterLevel;
        public ItemWeaponEntry Weapon;
        public ItemAmmunitionEntry Ammunition;

        // In the order of the stat catalog.
        public ItemStatValueEntry[] Stats;

        // Computed by the compiler from the stats and, for a weapon, its damage; never authored.
        // In tenths, so 1250 is a Gear Power of 125.
        public int GearPowerTenths;
        public string StructuralFingerprint;
    }

    [Serializable]
    public sealed class BagDefinition
    {
        public long CarryCapacityBonus;
        public BagSlotDefinition[] Slots;
    }

    [Serializable]
    public sealed class BagSlotDefinition
    {
        public int Index;
        public string Kind;
        public string[] AcceptedTags;
    }

    [Serializable]
    public sealed class VendorProfileDefinition
    {
        public string Id;
        public VendorOfferEntry[] Offers;
        public int PurchasePriceBasisPoints;
        public int SalePriceBasisPoints;
        public string[] SaleCategories;
    }
}
