using Mmorpg.GameService.Characters.Contracts;

namespace Mmorpg.GameService.Items;

// The names of the item catalogs in the package of a character, and what the catalog seeder asks
// of the packages that the group keeps.
internal static class ItemPackageCatalogs
{
    public const string Definitions = "items";
    public const string EquipmentSlots = "equipment_slots";
    public const string CharacterSettings = "item_settings";

    // Whether a package names the definition @Id with another structure than @Fingerprint. Without
    // a fingerprint any package that names it counts.
    public static string NeedsDefinition { get; } = $"""
        select exists (
            select 1 from {CharacterPackagesSql.Definitions(Definitions)} needed
            where needed.id = @Id and needed.fingerprint is distinct from @Fingerprint);
        """;

    public static string NeedsEquipmentSlot { get; } = $"""
        select exists (
            select 1 from {CharacterPackagesSql.Definitions(EquipmentSlots)} needed
            where needed.id = @Id);
        """;

    public static string FillsEquipmentSlotAbove { get; } = $"""
        select exists (
            select 1 from {CharacterPackagesSql.Rows("item_instances")} item
            where item.packed ->> 'equipment_slot_id' = @Id
              and (item.packed ->> 'quantity')::integer > @MaximumQuantity);
        """;

    public static string NeedsCharacterSettings { get; } =
        $"select exists (select 1 from {CharacterPackagesSql.Definitions(CharacterSettings)} needed);";
}
