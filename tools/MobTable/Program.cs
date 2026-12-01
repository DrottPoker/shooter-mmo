using System.Globalization;
using Mmorpg.Tools.ContentPipeline;
using Mmorpg.Tools.MobTable;
using Mmorpg.Tools.WorldActorCompiler;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Items;

// Prints every Mob of the checked-in actor catalog with its level and its Mob Power for
// balancing, sorted by Power, and how its combat profile is written: with values, or from a Power. It compiles the authored actors in memory against the compiled
// item catalog, as the actor compiler does, and writes nothing.
if (args.Length > 0)
{
    Console.Error.WriteLine("Usage: MobTable");
    return 1;
}

IReadOnlyList<MobTableRow> rows;
try
{
    var repositoryRoot = ContentLayout.FindRepositoryRoot(Directory.GetCurrentDirectory());
    var actors = WorldActorContent.LoadCatalog(
        ContentLayout.ActorsDirectory(ContentLayout.ContentRoot(repositoryRoot)));
    var itemCatalog = ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(
        StrictContentJson.DeserializeFile<ItemCatalogRuntimeDocument>(
            ContentLayout.GeneratedItemCatalogPath(ContentLayout.GeneratedRoot(repositoryRoot)),
            "Compiled item catalog"));
    rows = MobTableRows.Build(actors, itemCatalog);
}
catch (Exception exception)
{
    Console.Error.WriteLine("Could not build the Mob table: " + exception.Message);
    return 1;
}

var header = new[]
{
    "Mob", "Level", "Combat profile", "Health", "Damage", "Interval", "DPS", "Stats", "Multiplier", "Written", "Mob Power"
};
var cells = rows.Select(row => row.Cells()).ToArray();
var widths = header
    .Select((title, column) => Math.Max(title.Length, cells.Select(row => row[column].Length).DefaultIfEmpty(0).Max()))
    .ToArray();
Console.WriteLine(Format(header, widths));
Console.WriteLine(string.Join("  ", widths.Select(width => new string('-', width))));
foreach (var row in cells)
{
    Console.WriteLine(Format(row, widths));
}

Console.WriteLine();
Console.WriteLine(
    $"{rows.Count.ToString(CultureInfo.InvariantCulture)} Mobs. Mob Power is the Gear Power a balanced character "
    + "needs for an even auto attack fight; players never see it.");
return 0;

static string Format(string[] cells, int[] widths)
{
    return string.Join("  ", cells.Select((cell, column) => column is 0 or 2 or 7 or 9
        ? cell.PadRight(widths[column])
        : cell.PadLeft(widths[column]))).TrimEnd();
}

namespace Mmorpg.Tools.MobTable
{
    using Mmorpg.WorldData.Actors;

    // One row of the table: a Mob definition with the final values of its combat profile, and the
    // Power its profile is written from, or null for a profile written with values.
    public sealed record MobTableRow(
        string ActorId,
        int Level,
        string CombatProfileId,
        int MaximumHealth,
        int MinimumDamage,
        int MaximumDamage,
        float AttackIntervalSeconds,
        IReadOnlyList<ItemStatValueEntry> Stats,
        int StatMultiplierPercent,
        int? WrittenPower,
        long MobPowerTenths)
    {
        // Damage per second: the middle of the damage range over the attack interval.
        public decimal DamagePerSecond =>
            (MinimumDamage + MaximumDamage) / (2m * (decimal)AttackIntervalSeconds);

        public string[] Cells()
        {
            var culture = CultureInfo.InvariantCulture;
            return
            [
                ActorId,
                Level.ToString(culture),
                CombatProfileId,
                MaximumHealth.ToString(culture),
                MinimumDamage.ToString(culture) + "-" + MaximumDamage.ToString(culture),
                AttackIntervalSeconds.ToString(culture) + " s",
                DamagePerSecond.ToString("0.00", culture),
                Stats.Count == 0
                    ? "-"
                    : string.Join(", ", Stats.Select(stat => stat.StatId + " " + stat.Value.ToString(culture))),
                StatMultiplierPercent.ToString(culture) + " %",
                WrittenPower == null ? "values" : "power " + WrittenPower.Value.ToString(culture),
                (MobPowerTenths / 10m).ToString("0.0", culture)
            ];
        }
    }

    public static class MobTableRows
    {
        // Compiles the authored actors, checks them against the item catalog as the actor
        // compiler does, and returns one row per Mob with a combat profile, sorted by Mob Power
        // and then by actor id.
        public static IReadOnlyList<MobTableRow> Build(
            WorldActorCatalogAuthoringDocument actors,
            ItemCatalogRuntimeDocument itemCatalog)
        {
            ArgumentNullException.ThrowIfNull(actors);
            ArgumentNullException.ThrowIfNull(itemCatalog);
            var catalog = WorldActorCompiler.CompileCatalog(actors, itemCatalog);
            WorldActorItemReferences.Validate(catalog, itemCatalog);
            var profiles = catalog.CombatProfiles.ToDictionary(profile => profile.Id, StringComparer.Ordinal);
            var authored = actors.CombatProfiles.ToDictionary(profile => profile.Id, StringComparer.Ordinal);
            return catalog.Actors
                .Where(actor => actor.Kind == WorldActorKindIds.Mob && !string.IsNullOrEmpty(actor.CombatProfileId))
                .Select(actor =>
                {
                    var profile = profiles[actor.CombatProfileId];
                    return new MobTableRow(
                        actor.Id,
                        actor.Level,
                        profile.Id,
                        profile.MaximumHealth,
                        profile.MinimumDamage,
                        profile.MaximumDamage,
                        profile.AttackIntervalSeconds,
                        profile.Stats,
                        authored[profile.Id].StatMultiplierPercent,
                        authored[profile.Id].Power?.Value,
                        MobPower.OfProfile(profile, itemCatalog.Stats, itemCatalog.StatRules));
                })
                .OrderBy(row => row.MobPowerTenths)
                .ThenBy(row => row.ActorId, StringComparer.Ordinal)
                .ToArray();
        }
    }
}
