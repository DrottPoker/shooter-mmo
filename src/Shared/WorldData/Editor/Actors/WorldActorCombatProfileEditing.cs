using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Items;

namespace Mmorpg.WorldData.Editor.Actors
{
    // What the Actor Studio computes for a combat profile while it is edited: its final values and
    // its Mob Power, and the switch between writing it with values and writing it from a Power.
    // Every number comes from the shared compiler, MobPower, and MobPowerAuthoring, which the actor
    // compiler and the Mob table use too; nothing here computes a Power or a value itself.
    public static class WorldActorCombatProfileEditing
    {
        // The largest weight a switch to a Power writes, the top of the weight handles.
        public const int HandleMaximumWeight = 100;

        // The profile as the actor compiler compiles it, with the multiplier applied, or null
        // while it has a problem, which live validation names.
        public static WorldActorCombatProfileDefinition Compile(
            WorldActorEditorCombatProfile profile,
            ItemCatalogRuntimeDocument itemCatalog)
        {
            return profile == null || itemCatalog == null
                ? null
                : TryCompile(profile.ToDomain(), itemCatalog, out _);
        }

        // The Mob Power of the compiled profile in tenths, or null while it has a problem.
        public static long? MobPowerTenths(
            WorldActorCombatProfileDefinition compiled,
            ItemCatalogRuntimeDocument itemCatalog)
        {
            return compiled == null || itemCatalog == null
                ? (long?)null
                : MobPower.OfProfile(compiled, itemCatalog.Stats, itemCatalog.StatRules);
        }

        // Writes a profile written from a Power with the values its Power gives before the
        // multiplier, so the compiled profile stays the same. Returns false, with the reason, and
        // leaves the profile as it was when the profile has a problem.
        public static bool TryWriteWithValues(
            WorldActorEditorCombatProfile profile,
            ItemCatalogRuntimeDocument itemCatalog,
            out string error)
        {
            error = string.Empty;
            if (!profile.IsWrittenFromPower)
            {
                return true;
            }

            var authored = profile.ToDomain();
            if (TryCompile(authored, itemCatalog, out error) == null)
            {
                return false;
            }

            var problems = new List<string>();
            var values = MobPowerAuthoring.ToValues(authored, itemCatalog.Stats, itemCatalog.StatRules, problems);
            if (values == null)
            {
                error = string.Join(" ", problems);
                return false;
            }

            profile.maximumHealth = values.MaximumHealth;
            profile.minimumDamage = values.MinimumDamage;
            profile.maximumDamage = values.MaximumDamage;
            profile.stats = values.Stats
                .OrderBy(stat => Array.IndexOf(GearStatIds.MobStats, stat.StatId))
                .Select(stat => new WorldActorEditorStatValue { statId = stat.StatId, value = stat.Value })
                .ToArray();
            profile.power = null;
            return true;
        }

        // Writes a profile written with values from a Power: the Mob Power of its values before
        // the multiplier, rounded to a whole number, the spread of its damage range, and weights
        // in proportion to each part's value in Gear Power, at most HandleMaximumWeight. Of the
        // scales up to HandleMaximumWeight it takes the one whose computed values come closest to
        // the written ones. Returns false, with the reason, and leaves the profile as it was when
        // the profile has a problem, its Mob Power rounds below the lowest Power, or no Power
        // gives it values.
        public static bool TryWriteFromPower(
            WorldActorEditorCombatProfile profile,
            ItemCatalogRuntimeDocument itemCatalog,
            out string error)
        {
            error = string.Empty;
            if (profile.IsWrittenFromPower)
            {
                return true;
            }

            if (TryCompile(profile.ToDomain(), itemCatalog, out error) == null)
            {
                return false;
            }

            // The values as written: the profile compiled without its multiplier.
            var written = profile.ToDomain();
            written.StatMultiplierPercent = 100;
            var unscaled = TryCompile(written, itemCatalog, out error);
            if (unscaled == null)
            {
                return false;
            }

            // A Mob below the lowest Power, such as one that any armed character beats, has no
            // Power that gives its values back.
            var roundedPower = (MobPower.OfProfile(unscaled, itemCatalog.Stats, itemCatalog.StatRules) + 5L) / 10L;
            if (roundedPower < WorldActorCombatRules.MinimumPower)
            {
                error = "A Mob that any armed character beats has Power "
                    + roundedPower.ToString(CultureInfo.InvariantCulture)
                    + ", so it cannot be written from a Power.";
                return false;
            }

            var power = (int)Math.Min(WorldActorCombatRules.MaximumPower, roundedPower);
            var spread = (int)Math.Min(
                WorldActorCombatRules.MaximumDamageSpreadPercent,
                ((200L * (unscaled.MaximumDamage - unscaled.MinimumDamage)) + unscaled.MaximumDamage + unscaled.MinimumDamage)
                    / (2L * (unscaled.MaximumDamage + unscaled.MinimumDamage)));
            var parts = PartValueTenths(unscaled, itemCatalog);
            var largest = parts.Max(part => part.Tenths);
            WorldActorEditorCombatPower best = null;
            var bestDistance = double.MaxValue;
            for (var scale = HandleMaximumWeight; scale >= 1 && largest > 0; scale--)
            {
                var candidate = new WorldActorEditorCombatPower
                {
                    value = power,
                    damageSpreadPercent = spread,
                    weights = parts
                        .Select(part => new WorldActorEditorCombatPowerWeight
                        {
                            part = part.Part,
                            weight = (int)Math.Max(
                                IsRequired(part.Part) ? 1L : 0L,
                                ((part.Tenths * scale * 2L) + largest) / (2L * largest))
                        })
                        .Where(weight => weight.weight > 0)
                        .ToArray()
                };
                var values = ValuesOf(profile, candidate, itemCatalog);
                if (values == null)
                {
                    continue;
                }

                var distance = Distance(values, unscaled);
                if (distance < bestDistance)
                {
                    best = candidate;
                    bestDistance = distance;
                }
            }

            if (best == null)
            {
                error = "No Power of 1 to " + WorldActorCombatRules.MaximumPower + " gives this profile valid values.";
                return false;
            }

            profile.maximumHealth = 0;
            profile.minimumDamage = 0;
            profile.maximumDamage = 0;
            profile.stats = Array.Empty<WorldActorEditorStatValue>();
            profile.power = best;
            return true;
        }

        // The weight of a part in a profile written from a Power; 0 for a part it does not list.
        public static int WeightOf(WorldActorEditorCombatProfile profile, string part)
        {
            return profile?.power?.weights?
                .FirstOrDefault(weight => string.Equals(weight?.part, part, StringComparison.Ordinal))?.weight ?? 0;
        }

        // Health and damage are always listed, because a Mob without either has no Power.
        public static bool IsRequired(string part)
        {
            return string.Equals(part, WorldActorPowerPartIds.Health, StringComparison.Ordinal)
                || string.Equals(part, WorldActorPowerPartIds.Damage, StringComparison.Ordinal);
        }

        // Sets a part's weight. A weight of 0 removes a stat from the list; health and damage keep
        // at least 1. A part keeps its place, and a new one goes in the order of the parts.
        public static void SetWeight(WorldActorEditorCombatProfile profile, string part, int weight)
        {
            if (profile?.power == null || !WorldActorPowerPartIds.IsKnown(part))
            {
                return;
            }

            weight = Math.Max(IsRequired(part) ? 1 : 0, Math.Min(WorldActorCombatRules.MaximumPowerWeight, weight));
            var weights = (profile.power.weights ?? Array.Empty<WorldActorEditorCombatPowerWeight>())
                .Where(entry => entry != null)
                .ToList();
            var existing = weights.FindIndex(entry => string.Equals(entry.part, part, StringComparison.Ordinal));
            if (existing >= 0)
            {
                if (weight == 0)
                {
                    weights.RemoveAt(existing);
                }
                else
                {
                    weights[existing].weight = weight;
                }
            }
            else if (weight > 0)
            {
                var order = Array.IndexOf(WorldActorPowerPartIds.All, part);
                var position = weights.FindIndex(entry => Array.IndexOf(WorldActorPowerPartIds.All, entry.part) > order);
                weights.Insert(
                    position < 0 ? weights.Count : position,
                    new WorldActorEditorCombatPowerWeight { part = part, weight = weight });
            }

            profile.power.weights = weights.ToArray();
        }

        private static WorldActorCombatProfileDefinition TryCompile(
            WorldActorCombatProfileAuthoringEntry profile,
            ItemCatalogRuntimeDocument itemCatalog,
            out string error)
        {
            try
            {
                error = string.Empty;
                return WorldActorCompiler.CompileSingleCombatProfile(profile, itemCatalog);
            }
            catch (WorldActorValidationException exception)
            {
                error = "Fix the profile first: " + string.Join(" ", exception.Errors);
                return null;
            }
            catch (ArgumentException exception)
            {
                // Content the compilers would refuse, such as a stat catalog without a stat.
                error = exception.Message;
                return null;
            }
            catch (OverflowException exception)
            {
                error = exception.Message;
                return null;
            }
        }

        // Each part's value in tenths of Gear Power, as MobPower counts it: the profile's side of
        // that part with only that part in it.
        private static List<(string Part, long Tenths)> PartValueTenths(
            WorldActorCombatProfileDefinition profile,
            ItemCatalogRuntimeDocument itemCatalog)
        {
            var parts = new List<(string Part, long Tenths)>
            {
                (WorldActorPowerPartIds.Health, MobPower.DefensiveTenths(
                    PartOf(profile, profile.MaximumHealth, 0, 0, null), itemCatalog.Stats, itemCatalog.StatRules)),
                (WorldActorPowerPartIds.Damage, MobPower.OffensiveTenths(
                    PartOf(profile, 0, profile.MinimumDamage, profile.MaximumDamage, null), itemCatalog.Stats, itemCatalog.StatRules))
            };
            foreach (var stat in (profile.Stats ?? Array.Empty<ItemStatValueEntry>())
                         .OrderBy(stat => Array.IndexOf(WorldActorPowerPartIds.All, stat.StatId)))
            {
                var alone = PartOf(profile, 0, 0, 0, stat);
                parts.Add((stat.StatId, WorldActorPowerPartIds.IsDefensive(stat.StatId)
                    ? MobPower.DefensiveTenths(alone, itemCatalog.Stats, itemCatalog.StatRules)
                    : MobPower.OffensiveTenths(alone, itemCatalog.Stats, itemCatalog.StatRules)));
            }

            return parts;
        }

        private static WorldActorCombatProfileDefinition PartOf(
            WorldActorCombatProfileDefinition profile,
            int health,
            int minimumDamage,
            int maximumDamage,
            ItemStatValueEntry stat)
        {
            return new WorldActorCombatProfileDefinition
            {
                Id = profile.Id,
                MaximumHealth = health,
                AttackStyle = profile.AttackStyle,
                AttackDamageType = profile.AttackDamageType,
                MinimumDamage = minimumDamage,
                MaximumDamage = maximumDamage,
                AttackIntervalSeconds = profile.AttackIntervalSeconds,
                AttackRange = profile.AttackRange,
                Stats = stat == null ? Array.Empty<ItemStatValueEntry>() : new[] { stat }
            };
        }

        // The values a power gives the profile before its multiplier, or null when a part gives
        // no valid value.
        private static WorldActorCombatProfileAuthoringEntry ValuesOf(
            WorldActorEditorCombatProfile profile,
            WorldActorEditorCombatPower power,
            ItemCatalogRuntimeDocument itemCatalog)
        {
            var authored = profile.ToDomain();
            authored.MaximumHealth = 0;
            authored.MinimumDamage = 0;
            authored.MaximumDamage = 0;
            authored.Stats = Array.Empty<ItemStatValueEntry>();
            authored.Power = power.ToDomain();
            try
            {
                var values = MobPowerAuthoring.ToValues(authored, itemCatalog.Stats, itemCatalog.StatRules, new List<string>());

                // The multiplier scales the computed values toward the content limits, so a
                // candidate also has to pass the compiler with the profile's own multiplier.
                return values != null && TryCompile(authored, itemCatalog, out _) != null ? values : null;
            }
            catch (OverflowException)
            {
                return null;
            }
        }

        // How far computed values are from written ones: the sum of each value's difference
        // relative to the written value.
        private static double Distance(
            WorldActorCombatProfileAuthoringEntry values,
            WorldActorCombatProfileDefinition written)
        {
            var distance = Relative(values.MaximumHealth, written.MaximumHealth)
                + Relative(values.MinimumDamage, written.MinimumDamage)
                + Relative(values.MaximumDamage, written.MaximumDamage);
            var computed = (values.Stats ?? Array.Empty<ItemStatValueEntry>()).ToDictionary(stat => stat.StatId, stat => stat.Value);
            var authored = (written.Stats ?? Array.Empty<ItemStatValueEntry>()).ToDictionary(stat => stat.StatId, stat => stat.Value);
            foreach (var statId in computed.Keys.Union(authored.Keys))
            {
                distance += Relative(
                    computed.TryGetValue(statId, out var value) ? value : 0,
                    authored.TryGetValue(statId, out var wanted) ? wanted : 0);
            }

            return distance;
        }

        private static double Relative(int value, int wanted)
        {
            return Math.Abs(value - wanted) / (double)Math.Max(1, wanted);
        }
    }
}
