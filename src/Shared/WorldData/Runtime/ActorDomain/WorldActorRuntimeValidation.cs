using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Progression;

namespace Mmorpg.WorldData.Actors
{
    public static partial class WorldActorCompiler
    {
        // Checks a compiled actor catalog on its own: shapes, references inside it, every
        // structural fingerprint, and the revision.
        public static void ValidateRuntime(WorldActorCatalogRuntimeDocument catalog)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException(nameof(catalog));
            }

            var errors = new List<string>();
            if (catalog.FormatVersion != WorldActorDataFormat.Version)
            {
                errors.Add("runtime formatVersion is unsupported.");
            }

            ValidateIdentifier(catalog.CatalogId, "runtime.catalogId", errors);
            if (!HasCatalogCollections(catalog, errors))
            {
                throw new WorldActorValidationException(errors);
            }

            var factionIds = ValidateOrderedRuntimeIds(
                catalog.Factions.Select(value => value.Id).ToArray(),
                "runtime.factions",
                errors);
            ValidateOrderedRuntimeIds(
                catalog.PresentationArchetypes.Select(value => value.Id).ToArray(),
                "runtime.presentationArchetypes",
                errors);
            var presentationKinds = ToRuntimeMap(
                catalog.PresentationArchetypes,
                value => value.Id,
                value => value.ActorKind);
            var activityIds = ValidateOrderedRuntimeIds(
                catalog.ActivityProfiles.Select(value => value.Id).ToArray(),
                "runtime.activityProfiles",
                errors);
            var respawnIds = ValidateOrderedRuntimeIds(
                catalog.RespawnProfiles.Select(value => value.Id).ToArray(),
                "runtime.respawnProfiles",
                errors);
            var resourceIds = ValidateOrderedRuntimeIds(
                catalog.ResourceProfiles.Select(value => value.Id).ToArray(),
                "runtime.resourceProfiles",
                errors);
            var mobProfiles = new MobProfileIds(
                activityIds,
                respawnIds,
                ValidateOrderedRuntimeIds(
                    catalog.CombatProfiles.Select(value => value.Id).ToArray(),
                    "runtime.combatProfiles",
                    errors),
                ValidateOrderedRuntimeIds(
                    catalog.BrainProfiles.Select(value => value.Id).ToArray(),
                    "runtime.brainProfiles",
                    errors),
                ValidateOrderedRuntimeIds(
                    catalog.LocomotionProfiles.Select(value => value.Id).ToArray(),
                    "runtime.locomotionProfiles",
                    errors),
                ValidateOrderedRuntimeIds(
                    catalog.LootProfiles.Select(value => value.Id).ToArray(),
                    "runtime.lootProfiles",
                    errors));
            ValidateOrderedRuntimeIds(
                catalog.Actors.Select(value => value.Id).ToArray(),
                "runtime.actors",
                errors);

            ValidateRuntimeFactions(catalog.Factions, errors);
            ValidateRuntimePresentations(catalog.PresentationArchetypes, errors);
            ValidateRuntimeActivityProfiles(catalog.ActivityProfiles, errors);
            ValidateRuntimeRespawnProfiles(catalog.RespawnProfiles, errors);
            ValidateRuntimeResourceProfiles(catalog.ResourceProfiles, errors);
            ValidateRuntimeMobProfiles(catalog, errors);
            ValidateRuntimeActors(
                catalog.Actors,
                factionIds,
                presentationKinds,
                mobProfiles,
                resourceIds,
                errors);

            if (!string.Equals(
                    catalog.Revision,
                    ComputeCatalogRevision(catalog),
                    StringComparison.Ordinal))
            {
                errors.Add("runtime revision does not match its structural fingerprints.");
            }

            if (errors.Count > 0)
            {
                throw new WorldActorValidationException(errors);
            }
        }

        // Checks one World's compiled spawns on their own. The actors they place are checked
        // against a catalog by ValidateRuntime(WorldActorRuntime).
        public static void ValidateRuntime(WorldActorSpawnRuntimeDocument spawns)
        {
            if (spawns == null)
            {
                throw new ArgumentNullException(nameof(spawns));
            }

            var errors = new List<string>();
            if (spawns.FormatVersion != WorldActorDataFormat.Version)
            {
                errors.Add("runtime formatVersion is unsupported.");
            }

            ValidateIdentifier(spawns.CatalogId, "runtime.catalogId", errors);
            ValidateIdentifier(spawns.WorldId, "runtime.worldId", errors);
            if (!HasSpawnCollections(spawns, errors))
            {
                throw new WorldActorValidationException(errors);
            }

            var sourceIds = ValidateOrderedRuntimeIds(
                spawns.SpawnSources.Select(value => value.Id).ToArray(),
                "runtime.spawnSources",
                errors);
            var sourcesById = ToRuntimeMap(
                spawns.SpawnSources,
                value => value.Id,
                value => value);
            var patrolIds = ValidateOrderedRuntimeIds(
                spawns.PatrolPaths.Select(value => value.Id).ToArray(),
                "runtime.patrolPaths",
                errors);
            ValidateOrderedRuntimeIds(
                spawns.SpawnInstances.Select(value => value.Id).ToArray(),
                "runtime.spawnInstances",
                errors,
                true);

            ValidateRuntimePatrols(spawns.PatrolPaths, errors);
            ValidateRuntimeSources(spawns.SpawnSources, patrolIds, errors);
            ValidateRuntimeInstances(
                spawns.SpawnInstances,
                sourceIds,
                sourcesById,
                patrolIds,
                errors);

            if (!string.Equals(
                    spawns.Revision,
                    ComputeSpawnRevision(spawns),
                    StringComparison.Ordinal))
            {
                errors.Add("runtime revision does not match its structural fingerprints.");
            }

            if (errors.Count > 0)
            {
                throw new WorldActorValidationException(errors);
            }
        }

        // Checks both documents of one World and that its spawns fit the catalog: the same
        // catalog id, actors the catalog defines, and patrols only on Mobs.
        public static void ValidateRuntime(WorldActorRuntime runtime)
        {
            if (runtime == null)
            {
                throw new ArgumentNullException(nameof(runtime));
            }

            ValidateRuntime(runtime.Catalog);
            ValidateRuntime(runtime.Spawns);
            var errors = new List<string>();
            if (!string.Equals(
                    runtime.Spawns.CatalogId,
                    runtime.Catalog.CatalogId,
                    StringComparison.Ordinal))
            {
                errors.Add("runtime spawn catalogId '" + runtime.Spawns.CatalogId
                    + "' does not match actor catalog '" + runtime.Catalog.CatalogId + "'.");
            }

            var actorKinds = ToRuntimeMap(
                runtime.Catalog.Actors,
                value => value.Id,
                value => value.Kind);
            var actorIds = new HashSet<string>(actorKinds.Keys, StringComparer.Ordinal);
            foreach (var value in runtime.Spawns.SpawnSources)
            {
                ValidateReference(value.ActorId, actorIds, "runtime spawn actorId", errors);
                if (!string.IsNullOrEmpty(value.PatrolPathId)
                    && actorKinds.TryGetValue(value.ActorId ?? string.Empty, out var actorKind)
                    && actorKind != WorldActorKindIds.Mob)
                {
                    errors.Add("runtime spawn " + value.Id
                        + " assigns a patrol to a non-Mob actor.");
                }
            }

            foreach (var value in runtime.Spawns.SpawnInstances)
            {
                ValidateReference(value.ActorId, actorIds, "runtime instance actorId", errors);
            }

            if (errors.Count > 0)
            {
                throw new WorldActorValidationException(errors);
            }
        }

        private static bool HasCatalogCollections(
            WorldActorCatalogRuntimeDocument catalog,
            ICollection<string> errors)
        {
            var valid = true;
            valid &= RequireRuntimeCollection(catalog.Factions, "runtime.factions", errors, true);
            valid &= RequireRuntimeCollection(
                catalog.PresentationArchetypes,
                "runtime.presentationArchetypes",
                errors,
                true);
            valid &= RequireRuntimeCollection(
                catalog.ActivityProfiles,
                "runtime.activityProfiles",
                errors,
                true);
            valid &= RequireRuntimeCollection(
                catalog.RespawnProfiles,
                "runtime.respawnProfiles",
                errors,
                true);
            valid &= RequireRuntimeCollection(
                catalog.ResourceProfiles,
                "runtime.resourceProfiles",
                errors,
                false);
            valid &= RequireRuntimeCollection(
                catalog.CombatProfiles,
                "runtime.combatProfiles",
                errors,
                false);
            valid &= RequireRuntimeCollection(
                catalog.BrainProfiles,
                "runtime.brainProfiles",
                errors,
                false);
            valid &= RequireRuntimeCollection(
                catalog.LocomotionProfiles,
                "runtime.locomotionProfiles",
                errors,
                false);
            valid &= RequireRuntimeCollection(
                catalog.LootProfiles,
                "runtime.lootProfiles",
                errors,
                false);
            valid &= RequireRuntimeCollection(catalog.Actors, "runtime.actors", errors, true);
            if (catalog.Factions != null
                && catalog.Factions.Length > MaximumDefinitionsPerCollection
                || catalog.PresentationArchetypes != null
                && catalog.PresentationArchetypes.Length > MaximumDefinitionsPerCollection
                || catalog.ActivityProfiles != null
                && catalog.ActivityProfiles.Length > MaximumDefinitionsPerCollection
                || catalog.RespawnProfiles != null
                && catalog.RespawnProfiles.Length > MaximumDefinitionsPerCollection
                || catalog.ResourceProfiles != null
                && catalog.ResourceProfiles.Length > MaximumDefinitionsPerCollection
                || catalog.CombatProfiles != null
                && catalog.CombatProfiles.Length > MaximumDefinitionsPerCollection
                || catalog.BrainProfiles != null
                && catalog.BrainProfiles.Length > MaximumDefinitionsPerCollection
                || catalog.LocomotionProfiles != null
                && catalog.LocomotionProfiles.Length > MaximumDefinitionsPerCollection
                || catalog.LootProfiles != null
                && catalog.LootProfiles.Length > MaximumDefinitionsPerCollection
                || catalog.Actors != null
                && catalog.Actors.Length > MaximumDefinitionsPerCollection)
            {
                errors.Add("runtime definition collections exceed the supported bound.");
                valid = false;
            }

            return valid;
        }

        private static bool HasSpawnCollections(
            WorldActorSpawnRuntimeDocument spawns,
            ICollection<string> errors)
        {
            var valid = true;
            valid &= RequireRuntimeCollection(
                spawns.SpawnSources,
                "runtime.spawnSources",
                errors,
                true);
            valid &= RequireRuntimeCollection(
                spawns.SpawnInstances,
                "runtime.spawnInstances",
                errors,
                true);
            valid &= RequireRuntimeCollection(
                spawns.PatrolPaths,
                "runtime.patrolPaths",
                errors,
                false);
            if (spawns.SpawnSources != null
                && spawns.SpawnSources.Length > MaximumSpawnSources
                || spawns.SpawnInstances != null
                && spawns.SpawnInstances.Length > MaximumRuntimeInstances
                || spawns.PatrolPaths != null
                && spawns.PatrolPaths.Length > MaximumSpawnSources)
            {
                errors.Add("runtime actor population exceeds the supported bound.");
                valid = false;
            }

            return valid;
        }

        private static bool RequireRuntimeCollection<T>(
            T[] values,
            string path,
            ICollection<string> errors,
            bool requireEntries)
        {
            if (values == null || (requireEntries && values.Length == 0))
            {
                errors.Add(path + (requireEntries
                    ? " must contain at least one entry."
                    : " is required."));
                return false;
            }

            if (values.Any(value => ReferenceEquals(value, null)))
            {
                errors.Add(path + " must not contain null entries.");
                return false;
            }

            return true;
        }

        private static HashSet<string> ValidateOrderedRuntimeIds(
            string[] values,
            string path,
            ICollection<string> errors,
            bool allowInstanceSeparator = false)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < values.Length; index++)
            {
                if (allowInstanceSeparator)
                {
                    ValidateRuntimeInstanceId(
                        ids,
                        values[index],
                        path + "[" + index + "].id",
                        errors);
                }
                else
                {
                    AddIdentifier(ids, values[index], path + "[" + index + "].id", errors);
                }
                if (index > 0
                    && string.CompareOrdinal(values[index - 1], values[index]) >= 0)
                {
                    errors.Add(path + " must be strictly ordered by id.");
                }
            }

            return ids;
        }

        private static Dictionary<string, TValue> ToRuntimeMap<TEntry, TValue>(
            IEnumerable<TEntry> values,
            Func<TEntry, string> idSelector,
            Func<TEntry, TValue> valueSelector)
        {
            var result = new Dictionary<string, TValue>(StringComparer.Ordinal);
            foreach (var value in values)
            {
                var id = idSelector(value);
                if (!string.IsNullOrWhiteSpace(id))
                {
                    result.TryAdd(id, valueSelector(value));
                }
            }

            return result;
        }

        private static void ValidateRuntimeInstanceId(
            ISet<string> ids,
            string value,
            string path,
            ICollection<string> errors)
        {
            if (string.IsNullOrWhiteSpace(value)
                || value.Length > MaximumIdentifierLength + 5
                || !string.Equals(value, value.Trim(), StringComparison.Ordinal)
                || value.Count(character => character == ':') != 1
                || value.Any(character => !(
                    (character >= 'a' && character <= 'z')
                    || (character >= '0' && character <= '9')
                    || character == '.'
                    || character == '_'
                    || character == '-'
                    || character == ':')))
            {
                errors.Add(path + " is not a valid compiled runtime instance id.");
                return;
            }

            if (!ids.Add(value))
            {
                errors.Add(path + " duplicates runtime instance id '" + value + "'.");
            }
        }

        private static void ValidateRuntimeFactions(
            WorldActorFactionDefinition[] values,
            ICollection<string> errors)
        {
            foreach (var value in values)
            {
                ValidateSupported(
                    value.DefaultDisposition,
                    SupportedDispositions,
                    "runtime faction defaultDisposition",
                    errors);
                CheckRuntimeFingerprint(
                    value.StructuralFingerprint,
                    FactionFingerprint(value),
                    "runtime faction " + value.Id,
                    errors);
            }
        }

        private static void ValidateRuntimePresentations(
            WorldActorPresentationDefinition[] values,
            ICollection<string> errors)
        {
            foreach (var value in values)
            {
                ValidateSupported(
                    value.ActorKind,
                    SupportedActorKinds,
                    "runtime presentation actorKind",
                    errors);
                CheckRuntimeFingerprint(
                    value.StructuralFingerprint,
                    PresentationFingerprint(value),
                    "runtime presentation " + value.Id,
                    errors);
            }
        }

        private static void ValidateRuntimeActivityProfiles(
            WorldActorActivityProfileDefinition[] values,
            ICollection<string> errors)
        {
            foreach (var value in values)
            {
                if (!IsFinite(value.ActivationRange)
                    || !IsFinite(value.DormancyRange)
                    || value.ActivationRange <= 0f
                    || value.DormancyRange <= value.ActivationRange
                    || !IsFinite(value.ActiveTickRateHz)
                    || !IsFinite(value.DormantTickRateHz)
                    || value.ActiveTickRateHz <= 0f
                    || value.DormantTickRateHz <= 0f
                    || value.ActivationRange > MaximumActivityRange
                    || value.DormancyRange > MaximumActivityRange
                    || value.ActiveTickRateHz > MaximumActiveTickRateHz
                    || value.DormantTickRateHz > MaximumDormantTickRateHz
                    || value.DormantTickRateHz > value.ActiveTickRateHz)
                {
                    errors.Add("runtime activity profile " + value.Id + " is invalid.");
                }

                CheckRuntimeFingerprint(
                    value.StructuralFingerprint,
                    ActivityProfileFingerprint(value),
                    "runtime activity profile " + value.Id,
                    errors);
            }
        }

        private static void ValidateRuntimeRespawnProfiles(
            WorldActorRespawnProfileDefinition[] values,
            ICollection<string> errors)
        {
            foreach (var value in values)
            {
                if (!IsFinite(value.DelaySeconds)
                    || value.DelaySeconds < 0f
                    || value.PopulationLimit < 1
                    || value.PopulationLimit > MaximumInstancesPerSource)
                {
                    errors.Add("runtime respawn profile " + value.Id + " is invalid.");
                }

                CheckRuntimeFingerprint(
                    value.StructuralFingerprint,
                    RespawnProfileFingerprint(value),
                    "runtime respawn profile " + value.Id,
                    errors);
            }
        }

        private static void ValidateRuntimeResourceProfiles(
            WorldActorResourceProfileDefinition[] values,
            ICollection<string> errors)
        {
            foreach (var value in values)
            {
                ValidateResourceProfileValues(
                    value.RequiredToolKind,
                    value.YieldDefinitionId,
                    value.YieldQuantity,
                    value.CycleSeconds,
                    value.Charges,
                    value.RespawnSeconds,
                    "runtime resource profile " + value.Id,
                    errors);
                CheckRuntimeFingerprint(
                    value.StructuralFingerprint,
                    ResourceProfileFingerprint(value),
                    "runtime resource profile " + value.Id,
                    errors);
            }
        }

        private static void ValidateRuntimeMobProfiles(
            WorldActorCatalogRuntimeDocument catalog,
            ICollection<string> errors)
        {
            foreach (var value in catalog.CombatProfiles)
            {
                var path = "runtime combat profile " + value.Id;
                AddRuntimeProblem(
                    CombatProfileProblem(
                        value.MaximumHealth,
                        value.AttackStyle,
                        value.AttackDamageType,
                        value.MinimumDamage,
                        value.MaximumDamage,
                        value.AttackIntervalSeconds,
                        value.AttackRange),
                    path,
                    errors);
                AddRuntimeProblem(CompiledStatsProblem(value.Stats), path, errors);
                CheckRuntimeFingerprint(
                    value.StructuralFingerprint,
                    CombatProfileFingerprint(value),
                    path,
                    errors);
            }

            foreach (var value in catalog.BrainProfiles)
            {
                var path = "runtime brain profile " + value.Id;
                AddRuntimeProblem(
                    BrainProfileProblem(
                        value.Aggression,
                        value.DetectionRange,
                        value.LeashRange,
                        value.GiveUpSeconds),
                    path,
                    errors);
                CheckRuntimeFingerprint(
                    value.StructuralFingerprint,
                    BrainProfileFingerprint(value),
                    path,
                    errors);
            }

            foreach (var value in catalog.LocomotionProfiles)
            {
                var path = "runtime locomotion profile " + value.Id;
                AddRuntimeProblem(
                    LocomotionProfileProblem(
                        value.WalkSpeed,
                        value.PatrolSpeed,
                        value.CollisionRadius,
                        value.CollisionHeight),
                    path,
                    errors);
                CheckRuntimeFingerprint(
                    value.StructuralFingerprint,
                    LocomotionProfileFingerprint(value),
                    path,
                    errors);
            }

            foreach (var value in catalog.LootProfiles)
            {
                var path = "runtime loot profile " + value.Id;
                if (value.Gold < 0 || value.Entries == null
                    || (value.Entries.Length == 0 && value.Gold == 0)
                    || value.Entries.Length > WorldActorCorpseRules.MaximumLootEntries
                    || value.Entries.Any(entry => entry == null))
                {
                    errors.Add(path + " has an invalid entry list.");
                    continue;
                }

                var definitionIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in value.Entries)
                {
                    AddIdentifier(definitionIds, entry.DefinitionId, path + " definitionId", errors);
                    AddRuntimeProblem(
                        LootEntryProblem(
                            entry.MinimumQuantity,
                            entry.MaximumQuantity,
                            entry.ChanceBasisPoints),
                        path,
                        errors);
                }

                CheckRuntimeFingerprint(
                    value.StructuralFingerprint,
                    LootProfileFingerprint(value),
                    path,
                    errors);
            }
        }

        // A compiled profile's stats: Mob stats in the order of GearStatIds.All, each once, with a
        // valid value. Null when they are valid.
        private static string CompiledStatsProblem(ItemStatValueEntry[] stats)
        {
            if (stats == null)
            {
                return "stats are required.";
            }

            var previousIndex = -1;
            foreach (var stat in stats)
            {
                if (stat == null || !IsMobStat(stat.StatId))
                {
                    return "stats may only name " + string.Join(", ", GearStatIds.MobStats) + ".";
                }

                var index = Array.IndexOf(GearStatIds.All, stat.StatId);
                if (index <= previousIndex)
                {
                    return "stats must name each stat once, in the order of the stat catalog.";
                }

                previousIndex = index;
                var problem = StatValueProblem(stat.StatId, stat.Value);
                if (problem != null)
                {
                    return "stat " + stat.StatId + " " + problem;
                }
            }

            return null;
        }

        private static void AddRuntimeProblem(
            string problem,
            string path,
            ICollection<string> errors)
        {
            if (problem != null)
            {
                errors.Add(path + " is invalid: " + problem);
            }
        }

        private static void ValidateRuntimeActors(
            WorldActorDefinition[] values,
            ISet<string> factionIds,
            IReadOnlyDictionary<string, string> presentationKinds,
            MobProfileIds mobProfiles,
            ISet<string> resourceIds,
            ICollection<string> errors)
        {
            foreach (var value in values)
            {
                ValidateSupported(value.Kind, SupportedActorKinds, "runtime actor kind", errors);
                ValidateReference(value.FactionId, factionIds, "runtime actor factionId", errors);
                ValidateSupported(
                    value.Disposition,
                    SupportedDispositions,
                    "runtime actor disposition",
                    errors);
                ValidateReference(
                    value.PresentationArchetypeId,
                    presentationKinds.Keys,
                    "runtime actor presentationArchetypeId",
                    errors);
                if (presentationKinds.TryGetValue(
                        value.PresentationArchetypeId ?? string.Empty,
                        out var presentationKind)
                    && !string.Equals(presentationKind, value.Kind, StringComparison.Ordinal))
                {
                    errors.Add("runtime actor " + value.Id
                        + " uses a presentation for another actor kind.");
                }
                ValidateSupported(
                    value.DamagePolicy,
                    SupportedDamagePolicies,
                    "runtime actor damagePolicy",
                    errors);
                if (value.Kind != WorldActorKindIds.Mob
                    && value.DamagePolicy != WorldActorDamagePolicyIds.Invulnerable)
                {
                    errors.Add("runtime actor " + value.Id + " must be invulnerable.");
                }

                if (value.Kind == WorldActorKindIds.Mob)
                {
                    ValidateReference(
                        value.ActivityProfileId,
                        mobProfiles.Activity,
                        "runtime actor activityProfileId",
                        errors);
                    ValidateReference(
                        value.RespawnProfileId,
                        mobProfiles.Respawn,
                        "runtime actor respawnProfileId",
                        errors);
                    ValidateReference(
                        value.CombatProfileId,
                        mobProfiles.Combat,
                        "runtime actor combatProfileId",
                        errors);
                    ValidateReference(
                        value.BrainProfileId,
                        mobProfiles.Brain,
                        "runtime actor brainProfileId",
                        errors);
                    ValidateReference(
                        value.LocomotionProfileId,
                        mobProfiles.Locomotion,
                        "runtime actor locomotionProfileId",
                        errors);
                    if (!string.IsNullOrEmpty(value.LootProfileId))
                    {
                        ValidateReference(
                            value.LootProfileId,
                            mobProfiles.Loot,
                            "runtime actor lootProfileId",
                            errors);
                    }
                    ValidateSupported(
                        value.CorpsePersistenceMode,
                        SupportedCorpsePersistenceModes,
                        "runtime actor corpsePersistenceMode",
                        errors);
                    ValidateSupported(
                        value.KillCredit,
                        SupportedKillCredits,
                        "runtime actor killCredit",
                        errors);
                    if (!IsFinite(value.CorpseLifetimeSeconds)
                        || value.CorpseLifetimeSeconds
                            < WorldActorCorpseRules.MinimumLifetimeSeconds
                        || value.CorpseLifetimeSeconds
                            > WorldActorCorpseRules.MaximumLifetimeSeconds)
                    {
                        errors.Add("runtime actor " + value.Id
                            + " has an invalid corpse lifetime.");
                    }

                    if (value.Level < WorldActorCombatRules.MinimumLevel
                        || value.Level > WorldActorCombatRules.MaximumLevel)
                    {
                        errors.Add("runtime actor " + value.Id + " has an invalid level.");
                    }

                    if (value.ExperiencePercent < 0
                        || value.ExperiencePercent > ProgressionRulesFormat.MaximumMobExperiencePercent)
                    {
                        errors.Add("runtime actor " + value.Id + " has an invalid experience percent.");
                    }
                }
                else
                {
                    ValidateOptionalEmpty(
                        value.ActivityProfileId,
                        "runtime actor activityProfileId",
                        errors);
                    ValidateOptionalEmpty(
                        value.RespawnProfileId,
                        "runtime actor respawnProfileId",
                        errors);
                    ValidateOptionalEmpty(
                        value.CorpsePersistenceMode,
                        "runtime actor corpsePersistenceMode",
                        errors);
                    ValidateOptionalEmpty(
                        value.KillCredit,
                        "runtime actor killCredit",
                        errors);
                    ValidateOptionalEmpty(
                        value.CombatProfileId,
                        "runtime actor combatProfileId",
                        errors);
                    ValidateOptionalEmpty(
                        value.BrainProfileId,
                        "runtime actor brainProfileId",
                        errors);
                    ValidateOptionalEmpty(
                        value.LocomotionProfileId,
                        "runtime actor locomotionProfileId",
                        errors);
                    ValidateOptionalEmpty(
                        value.LootProfileId,
                        "runtime actor lootProfileId",
                        errors);
                    if (value.CorpseLifetimeSeconds != 0f)
                    {
                        errors.Add("runtime actor " + value.Id
                            + " must not define a corpse lifetime.");
                    }

                    if (value.Level != 0)
                    {
                        errors.Add("runtime actor " + value.Id + " must not define a level.");
                    }

                    if (value.ExperiencePercent != 0)
                    {
                        errors.Add("runtime actor " + value.Id + " must not define an experience percent.");
                    }
                }

                if (value.InteractionBounds == null
                    || !IsSupportedCoordinate(value.InteractionBounds.CenterX)
                    || !IsSupportedCoordinate(value.InteractionBounds.CenterY)
                    || !IsSupportedCoordinate(value.InteractionBounds.CenterZ)
                    || !IsFinite(value.InteractionBounds.SizeX)
                    || !IsFinite(value.InteractionBounds.SizeY)
                    || !IsFinite(value.InteractionBounds.SizeZ)
                    || value.InteractionBounds.SizeX <= 0f
                    || value.InteractionBounds.SizeY <= 0f
                    || value.InteractionBounds.SizeZ <= 0f
                    || value.InteractionBounds.SizeX > MaximumInteractionBoundsSize
                    || value.InteractionBounds.SizeY > MaximumInteractionBoundsSize
                    || value.InteractionBounds.SizeZ > MaximumInteractionBoundsSize)
                {
                    errors.Add("runtime actor " + value.Id + " has invalid bounds.");
                    continue;
                }

                if (!HasValidCollisionBounds(value))
                {
                    errors.Add("runtime actor " + value.Id + " has invalid collision bounds.");
                    continue;
                }

                if (value.Tags == null
                    || value.Capabilities == null
                    || value.Tags.Length > MaximumTagsPerActor
                    || value.Capabilities.Length > MaximumCapabilitiesPerActor)
                {
                    errors.Add("runtime actor " + value.Id + " has invalid tags or capabilities.");
                    continue;
                }

                var tagIds = new HashSet<string>(StringComparer.Ordinal);
                for (var tagIndex = 0; tagIndex < value.Tags.Length; tagIndex++)
                {
                    AddIdentifier(
                        tagIds,
                        value.Tags[tagIndex],
                        "runtime actor tag",
                        errors);
                    if (tagIndex > 0
                        && string.CompareOrdinal(
                            value.Tags[tagIndex - 1],
                            value.Tags[tagIndex]) >= 0)
                    {
                        errors.Add("runtime actor " + value.Id
                            + " tags must be strictly ordered.");
                    }
                }

                ValidateCapabilityKindRules(
                    value.Kind,
                    value.Capabilities
                        .Where(capability => capability != null)
                        .Select(capability => new KeyValuePair<string, string>(
                            capability.Kind,
                            capability.ProfileId))
                        .ToArray(),
                    resourceIds,
                    "runtime actor " + value.Id + " capabilities",
                    errors);

                var capabilityIds = new HashSet<string>(StringComparer.Ordinal);
                for (var capabilityIndex = 0;
                     capabilityIndex < value.Capabilities.Length;
                     capabilityIndex++)
                {
                    var capability = value.Capabilities[capabilityIndex];
                    if (capability == null)
                    {
                        errors.Add("runtime actor " + value.Id + " has a null capability.");
                        continue;
                    }

                    AddIdentifier(
                        capabilityIds,
                        capability.Id,
                        "runtime capability id",
                        errors);
                    ValidateSupported(
                        capability.Kind,
                        SupportedCapabilityKinds,
                        "runtime capability kind",
                        errors);
                    CheckRuntimeFingerprint(
                        capability.StructuralFingerprint,
                        CapabilityFingerprint(capability),
                        "runtime capability " + capability.Id,
                        errors);
                }

                CheckRuntimeFingerprint(
                    value.StructuralFingerprint,
                    ActorFingerprint(value),
                    "runtime actor " + value.Id,
                    errors);
            }
        }

        private static void ValidateRuntimePatrols(
            WorldActorPatrolPathDefinition[] values,
            ICollection<string> errors)
        {
            foreach (var value in values)
            {
                if (value.Points == null || value.Points.Length < 2)
                {
                    errors.Add("runtime patrol " + value.Id + " must contain two points.");
                    continue;
                }

                if (value.Points.Length > MaximumPatrolPoints)
                {
                    errors.Add("runtime patrol " + value.Id
                        + " points exceed the supported bound.");
                }

                for (var pointIndex = 0; pointIndex < value.Points.Length; pointIndex++)
                {
                    var point = value.Points[pointIndex];
                    if (point == null)
                    {
                        errors.Add("runtime patrol " + value.Id
                            + " contains a null point.");
                        continue;
                    }

                    ValidateTransform(
                        point.X,
                        point.Y,
                        point.Z,
                        "runtime patrol point",
                        errors);
                    if (!IsFinite(point.WaitSeconds) || point.WaitSeconds < 0f)
                    {
                        errors.Add("runtime patrol " + value.Id
                            + " has an invalid wait duration.");
                    }
                }

                CheckRuntimeFingerprint(
                    value.StructuralFingerprint,
                    PatrolPathFingerprint(value),
                    "runtime patrol " + value.Id,
                    errors);
            }
        }

        private static void ValidateRuntimeSources(
            WorldActorSpawnSourceDefinition[] values,
            ISet<string> patrolIds,
            ICollection<string> errors)
        {
            foreach (var value in values)
            {
                ValidateSupported(
                    value.Kind,
                    SupportedSpawnKinds,
                    "runtime spawn kind",
                    errors);
                ValidateIdentifier(value.ActorId, "runtime spawn actorId", errors);
                if (!string.IsNullOrEmpty(value.PatrolPathId))
                {
                    ValidateReference(
                        value.PatrolPathId,
                        patrolIds,
                        "runtime spawn patrolPathId",
                        errors);
                }

                ValidateTransform(
                    value.OriginX,
                    value.OriginY,
                    value.OriginZ,
                    "runtime spawn origin",
                    errors);
                ValidateCoordinate(value.MinimumX, "runtime spawn minimumX", errors);
                ValidateCoordinate(value.MinimumZ, "runtime spawn minimumZ", errors);
                ValidateCoordinate(value.MaximumX, "runtime spawn maximumX", errors);
                ValidateCoordinate(value.MaximumZ, "runtime spawn maximumZ", errors);
                ValidateYaw(value.YawDegrees, "runtime spawn yawDegrees", errors);
                if (value.InstanceCount < 1
                    || value.InstanceCount > MaximumInstancesPerSource)
                {
                    errors.Add("runtime spawn " + value.Id
                        + " has an invalid instance count.");
                }

                if (value.Kind == WorldActorSpawnKindIds.Point
                    && (value.InstanceCount != 1
                        || value.Rows != 1
                        || value.Columns != 1
                        || value.Spacing != 0f
                        || value.Seed != 0
                        || value.MinimumX != value.OriginX
                        || value.MaximumX != value.OriginX
                        || value.MinimumZ != value.OriginZ
                        || value.MaximumZ != value.OriginZ))
                {
                    errors.Add("runtime point spawn " + value.Id + " is invalid.");
                }
                else if (value.Kind == WorldActorSpawnKindIds.Group
                    && (value.Rows < 1
                        || value.Columns < 1
                        || (long)value.Rows * value.Columns != value.InstanceCount
                        || !IsFinite(value.Spacing)
                        || value.Spacing <= 0f
                        || value.MaximumX < value.MinimumX
                        || value.MaximumZ < value.MinimumZ))
                {
                    errors.Add("runtime group spawn " + value.Id + " is invalid.");
                }
                else if (value.Kind == WorldActorSpawnKindIds.Area
                    && (value.Rows != 0
                        || value.Columns != 0
                        || value.Spacing != 0f
                        || value.MaximumX <= value.MinimumX
                        || value.MaximumZ <= value.MinimumZ))
                {
                    errors.Add("runtime area spawn " + value.Id + " is invalid.");
                }

                if (value.Kind == WorldActorSpawnKindIds.Group)
                {
                    var halfWidth = GroupHalfSize(value.Columns, value.Spacing);
                    var halfDepth = GroupHalfSize(value.Rows, value.Spacing);
                    if (value.Seed != 0
                        || value.MinimumX != (float)(value.OriginX - halfWidth)
                        || value.MaximumX != (float)(value.OriginX + halfWidth)
                        || value.MinimumZ != (float)(value.OriginZ - halfDepth)
                        || value.MaximumZ != (float)(value.OriginZ + halfDepth))
                    {
                        errors.Add("runtime group spawn " + value.Id
                            + " bounds do not match its grid.");
                    }
                }
                else if (value.Kind == WorldActorSpawnKindIds.Area
                    && (value.OriginX != AreaCenter(value.MinimumX, value.MaximumX)
                        || value.OriginZ != AreaCenter(value.MinimumZ, value.MaximumZ)))
                {
                    errors.Add("runtime area spawn " + value.Id
                        + " origin does not match its bounds.");
                }

                CheckRuntimeFingerprint(
                    value.StructuralFingerprint,
                    SpawnSourceFingerprint(value),
                    "runtime spawn source " + value.Id,
                    errors);
            }
        }

        private static void ValidateRuntimeInstances(
            WorldActorSpawnInstanceDefinition[] values,
            ISet<string> sourceIds,
            IReadOnlyDictionary<string, WorldActorSpawnSourceDefinition> sourcesById,
            ISet<string> patrolIds,
            ICollection<string> errors)
        {
            foreach (var value in values)
            {
                ValidateReference(
                    value.SpawnDefinitionId,
                    sourceIds,
                    "runtime instance spawnDefinitionId",
                    errors);
                if (!string.IsNullOrEmpty(value.PatrolPathId))
                {
                    ValidateReference(
                        value.PatrolPathId,
                        patrolIds,
                        "runtime instance patrolPathId",
                        errors);
                }

                ValidateTransform(
                    value.X,
                    value.Y,
                    value.Z,
                    "runtime spawn instance",
                    errors);
                ValidateYaw(
                    value.YawDegrees,
                    "runtime spawn instance yawDegrees",
                    errors);
                if (sourcesById.TryGetValue(value.SpawnDefinitionId ?? string.Empty, out var source)
                    && (!string.Equals(source.ActorId, value.ActorId, StringComparison.Ordinal)
                        || !string.Equals(
                            source.PatrolPathId,
                            value.PatrolPathId,
                            StringComparison.Ordinal)
                        || value.Id == null
                        || !value.Id.StartsWith(source.Id + ":", StringComparison.Ordinal)))
                {
                    errors.Add("runtime spawn instance " + value.Id
                        + " does not match its source.");
                }

                CheckRuntimeFingerprint(
                    value.StructuralFingerprint,
                    SpawnInstanceFingerprint(value),
                    "runtime spawn instance " + value.Id,
                    errors);
            }


            var instancesBySource = new Dictionary<
                string,
                List<WorldActorSpawnInstanceDefinition>>(StringComparer.Ordinal);
            foreach (var value in values)
            {
                if (string.IsNullOrWhiteSpace(value.SpawnDefinitionId))
                {
                    continue;
                }

                if (!instancesBySource.TryGetValue(
                        value.SpawnDefinitionId,
                        out var sourceInstances))
                {
                    sourceInstances = new List<WorldActorSpawnInstanceDefinition>();
                    instancesBySource.Add(value.SpawnDefinitionId, sourceInstances);
                }

                sourceInstances.Add(value);
            }
            foreach (var source in sourcesById.Values)
            {
                instancesBySource.TryGetValue(source.Id, out var sourceInstances);
                sourceInstances ??= new List<WorldActorSpawnInstanceDefinition>();
                sourceInstances.Sort((left, right) =>
                    string.CompareOrdinal(left.Id, right.Id));
                if (sourceInstances.Count != source.InstanceCount)
                {
                    errors.Add("runtime spawn source " + source.Id
                        + " does not match its compiled instance count.");
                    continue;
                }

                for (var index = 0; index < sourceInstances.Count; index++)
                {
                    ValidateRuntimeInstancePlacement(
                        source,
                        sourceInstances[index],
                        index,
                        errors);
                }
            }
        }

        private static void ValidateRuntimeInstancePlacement(
            WorldActorSpawnSourceDefinition source,
            WorldActorSpawnInstanceDefinition instance,
            int index,
            ICollection<string> errors)
        {
            var expectedId = source.Id + ":"
                + index.ToString("D4", CultureInfo.InvariantCulture);
            var expectedX = source.OriginX;
            var expectedY = source.OriginY;
            var expectedZ = source.OriginZ;
            if (source.Kind == WorldActorSpawnKindIds.Group)
            {
                if (source.Rows <= 0 || source.Columns <= 0)
                {
                    return;
                }

                var row = index / source.Columns;
                var column = index % source.Columns;
                expectedX = GroupCoordinate(source.OriginX, column, source.Spacing, GroupHalfSize(source.Columns, source.Spacing));
                expectedZ = GroupCoordinate(source.OriginZ, row, source.Spacing, GroupHalfSize(source.Rows, source.Spacing));
            }
            else if (source.Kind == WorldActorSpawnKindIds.Area)
            {
                expectedX = AreaCoordinate(
                    source.MinimumX,
                    source.MaximumX,
                    DeterministicUnit(source.Id, source.Seed, index, "x"));
                expectedZ = AreaCoordinate(
                    source.MinimumZ,
                    source.MaximumZ,
                    DeterministicUnit(source.Id, source.Seed, index, "z"));
            }

            if (!string.Equals(instance.Id, expectedId, StringComparison.Ordinal)
                || instance.X != expectedX
                || instance.Y != expectedY
                || instance.Z != expectedZ
                || instance.YawDegrees != source.YawDegrees)
            {
                errors.Add("runtime spawn instance " + instance.Id
                    + " does not match deterministic source placement.");
            }
        }

        // A resource node has a box of positive size; every other actor kind has none.
        private static bool HasValidCollisionBounds(WorldActorDefinition value)
        {
            var bounds = value.CollisionBounds;
            if (bounds == null)
            {
                return false;
            }

            if (!string.Equals(value.Kind, WorldActorKindIds.ResourceNode, StringComparison.Ordinal))
            {
                return bounds.CenterX == 0f
                    && bounds.CenterY == 0f
                    && bounds.CenterZ == 0f
                    && bounds.SizeX == 0f
                    && bounds.SizeY == 0f
                    && bounds.SizeZ == 0f;
            }

            return IsSupportedCoordinate(bounds.CenterX)
                && IsSupportedCoordinate(bounds.CenterY)
                && IsSupportedCoordinate(bounds.CenterZ)
                && IsFinite(bounds.SizeX)
                && IsFinite(bounds.SizeY)
                && IsFinite(bounds.SizeZ)
                && bounds.SizeX > 0f
                && bounds.SizeY > 0f
                && bounds.SizeZ > 0f
                && bounds.SizeX <= WorldActorCollisionRules.MaximumSize
                && bounds.SizeY <= WorldActorCollisionRules.MaximumSize
                && bounds.SizeZ <= WorldActorCollisionRules.MaximumSize;
        }

        private static void CheckRuntimeFingerprint(
            string actual,
            string expected,
            string path,
            ICollection<string> errors)
        {
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                errors.Add(path + " structural fingerprint is invalid.");
            }
        }
    }
}
