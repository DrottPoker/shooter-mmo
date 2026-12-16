using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Progression;

namespace Mmorpg.WorldData.Actors
{
    public sealed class WorldActorValidationException : Exception
    {
        public WorldActorValidationException(IReadOnlyCollection<string> errors)
            : base(CreateMessage(errors))
        {
            Errors = errors.ToArray();
        }

        public IReadOnlyList<string> Errors { get; }

        private static string CreateMessage(IReadOnlyCollection<string> errors)
        {
            return "World actor validation failed:"
                + Environment.NewLine
                + string.Join(Environment.NewLine, errors.Select(error => "- " + error));
        }
    }

    public static partial class WorldActorCompiler
    {
        private const int MaximumIdentifierLength = 128;
        private const int MaximumDisplayNameLength = 128;
        private const int MaximumInstancesPerSource = 256;
        private const int MaximumRuntimeInstances = 32768;
        private const int MaximumDefinitionsPerCollection = 4096;
        private const int MaximumSpawnSources = 8192;
        private const int MaximumPatrolPoints = 256;
        private const int MaximumCapabilitiesPerActor = 16;
        // Shared with the services that receive an actor's tags, such as a kill credit.
        public const int MaximumTagsPerActor = 32;
        private const float MaximumWorldCoordinateMagnitude = 1_000_000f;
        private const float MaximumInteractionBoundsSize = 1_000_000f;
        private const float MaximumActivityRange = 2000f;
        private const float MaximumActiveTickRateHz = 30f;
        private const float MaximumDormantTickRateHz = 2f;

        private static readonly HashSet<string> SupportedActorKinds =
            new HashSet<string>(StringComparer.Ordinal)
            {
                WorldActorKindIds.Npc,
                WorldActorKindIds.Mob,
                WorldActorKindIds.ResourceNode
            };

        private static readonly HashSet<string> SupportedDispositions =
            new HashSet<string>(StringComparer.Ordinal)
            {
                WorldActorDispositionIds.Friendly,
                WorldActorDispositionIds.Neutral,
                WorldActorDispositionIds.Hostile
            };

        private static readonly HashSet<string> SupportedDamagePolicies =
            new HashSet<string>(StringComparer.Ordinal)
            {
                WorldActorDamagePolicyIds.Invulnerable,
                WorldActorDamagePolicyIds.Damageable
            };

        private static readonly HashSet<string> SupportedCorpsePersistenceModes =
            new HashSet<string>(StringComparer.Ordinal)
            {
                WorldActorCorpsePersistenceModeIds.Live,
                WorldActorCorpsePersistenceModeIds.Durable
            };

        private static readonly HashSet<string> SupportedKillCredits =
            new HashSet<string>(StringComparer.Ordinal)
            {
                WorldActorKillCreditIds.Tag,
                WorldActorKillCreditIds.Contributors
            };

        private static readonly HashSet<string> SupportedCapabilityKinds =
            new HashSet<string>(StringComparer.Ordinal)
            {
                WorldActorCapabilityKindIds.Dialogue,
                WorldActorCapabilityKindIds.Vendor,
                WorldActorCapabilityKindIds.Quests,
                WorldActorCapabilityKindIds.Crafting,
                WorldActorCapabilityKindIds.Insurance,
                WorldActorCapabilityKindIds.Trainer,
                WorldActorCapabilityKindIds.Bank,
                WorldActorCapabilityKindIds.RecoveryStorage,
                WorldActorCapabilityKindIds.Gathering
            };

        private static readonly HashSet<string> SupportedAggressions =
            new HashSet<string>(StringComparer.Ordinal)
            {
                WorldActorAggressionIds.Aggressive,
                WorldActorAggressionIds.Defensive,
                WorldActorAggressionIds.Passive
            };

        private static readonly HashSet<string> SupportedSpawnKinds =
            new HashSet<string>(StringComparer.Ordinal)
            {
                WorldActorSpawnKindIds.Point,
                WorldActorSpawnKindIds.Group,
                WorldActorSpawnKindIds.Area
            };

        // Compiles the shared actor catalog once. Every World's spawns compile against it. A
        // combat profile written from a Power takes its values from the stat catalog and the stat
        // rules of the compiled item catalog; the item references are checked separately, by
        // WorldActorItemReferences.
        public static WorldActorCatalogRuntimeDocument CompileCatalog(
            WorldActorCatalogAuthoringDocument actorAuthoring,
            ItemCatalogRuntimeDocument itemCatalog)
        {
            if (actorAuthoring == null)
            {
                throw new ArgumentNullException(nameof(actorAuthoring));
            }

            if (itemCatalog == null)
            {
                throw new ArgumentNullException(nameof(itemCatalog));
            }

            if (itemCatalog.Stats == null || itemCatalog.StatRules == null)
            {
                throw new ArgumentException(
                    "The item catalog needs its stat catalog and stat rules.",
                    nameof(itemCatalog));
            }

            var combatProfiles = ValidateCatalogAuthoring(actorAuthoring, itemCatalog);

            var catalog = new WorldActorCatalogRuntimeDocument
            {
                FormatVersion = WorldActorDataFormat.Version,
                CatalogId = actorAuthoring.CatalogId,
                Revision = string.Empty,
                Factions = actorAuthoring.Factions
                    .Select(CompileFaction)
                    .OrderBy(value => value.Id, StringComparer.Ordinal)
                    .ToArray(),
                PresentationArchetypes = actorAuthoring.PresentationArchetypes
                    .Select(CompilePresentation)
                    .OrderBy(value => value.Id, StringComparer.Ordinal)
                    .ToArray(),
                ActivityProfiles = actorAuthoring.ActivityProfiles
                    .Select(CompileActivityProfile)
                    .OrderBy(value => value.Id, StringComparer.Ordinal)
                    .ToArray(),
                RespawnProfiles = actorAuthoring.RespawnProfiles
                    .Select(CompileRespawnProfile)
                    .OrderBy(value => value.Id, StringComparer.Ordinal)
                    .ToArray(),
                ResourceProfiles = actorAuthoring.ResourceProfiles
                    .Select(CompileResourceProfile)
                    .OrderBy(value => value.Id, StringComparer.Ordinal)
                    .ToArray(),
                CombatProfiles = combatProfiles
                    .Select(CompileCombatProfile)
                    .OrderBy(value => value.Id, StringComparer.Ordinal)
                    .ToArray(),
                BrainProfiles = actorAuthoring.BrainProfiles
                    .Select(CompileBrainProfile)
                    .OrderBy(value => value.Id, StringComparer.Ordinal)
                    .ToArray(),
                LocomotionProfiles = actorAuthoring.LocomotionProfiles
                    .Select(CompileLocomotionProfile)
                    .OrderBy(value => value.Id, StringComparer.Ordinal)
                    .ToArray(),
                LootProfiles = actorAuthoring.LootProfiles
                    .Select(CompileLootProfile)
                    .OrderBy(value => value.Id, StringComparer.Ordinal)
                    .ToArray(),
                Actors = actorAuthoring.Actors
                    .Select(CompileActor)
                    .OrderBy(value => value.Id, StringComparer.Ordinal)
                    .ToArray()
            };
            StampCatalog(catalog);
            ValidateRuntime(catalog);
            return catalog;
        }

        // Compiles one World's spawns against the compiled catalog, whose actors they place.
        public static WorldActorSpawnRuntimeDocument CompileSpawns(
            WorldActorCatalogRuntimeDocument catalog,
            WorldActorSpawnAuthoringDocument spawnAuthoring)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException(nameof(catalog));
            }

            if (spawnAuthoring == null)
            {
                throw new ArgumentNullException(nameof(spawnAuthoring));
            }

            ValidateSpawnAuthoring(catalog, spawnAuthoring);

            var spawns = new WorldActorSpawnRuntimeDocument
            {
                FormatVersion = WorldActorDataFormat.Version,
                CatalogId = catalog.CatalogId,
                WorldId = spawnAuthoring.WorldId,
                Revision = string.Empty,
                PatrolPaths = spawnAuthoring.PatrolPaths
                    .Select(CompilePatrolPath)
                    .OrderBy(value => value.Id, StringComparer.Ordinal)
                    .ToArray()
            };

            var spawnSources = new List<WorldActorSpawnSourceDefinition>();
            var spawnInstances = new List<WorldActorSpawnInstanceDefinition>();
            foreach (var point in spawnAuthoring.SpawnPoints)
            {
                CompilePoint(point, spawnSources, spawnInstances);
            }

            foreach (var group in spawnAuthoring.SpawnGroups)
            {
                CompileGroup(group, spawnSources, spawnInstances);
            }

            foreach (var area in spawnAuthoring.SpawnAreas)
            {
                CompileArea(area, spawnSources, spawnInstances);
            }

            spawns.SpawnSources = spawnSources
                .OrderBy(value => value.Id, StringComparer.Ordinal)
                .ToArray();
            spawns.SpawnInstances = spawnInstances
                .OrderBy(value => value.Id, StringComparer.Ordinal)
                .ToArray();
            StampSpawns(spawns);
            ValidateRuntime(new WorldActorRuntime(catalog, spawns));
            return spawns;
        }

        // The catalog and one World's spawns, for tools and tests that need a single World.
        public static WorldActorRuntime Compile(
            WorldActorCatalogAuthoringDocument actorAuthoring,
            WorldActorSpawnAuthoringDocument spawnAuthoring,
            ItemCatalogRuntimeDocument itemCatalog)
        {
            var catalog = CompileCatalog(actorAuthoring, itemCatalog);
            return new WorldActorRuntime(catalog, CompileSpawns(catalog, spawnAuthoring));
        }

        // Compiles one combat profile as CompileCatalog compiles it, without the rest of the
        // catalog, for the content tools that show a profile's final values while it is edited.
        // Its problems name it as the first profile, "combatProfiles[0]...", and throw.
        public static WorldActorCombatProfileDefinition CompileSingleCombatProfile(
            WorldActorCombatProfileAuthoringEntry profile,
            ItemCatalogRuntimeDocument itemCatalog)
        {
            if (profile == null)
            {
                throw new ArgumentNullException(nameof(profile));
            }

            if (itemCatalog?.Stats == null || itemCatalog.StatRules == null)
            {
                throw new ArgumentException(
                    "The item catalog needs its stat catalog and stat rules.",
                    nameof(itemCatalog));
            }

            var errors = new List<string>();
            var resolved = new WorldActorCombatProfileAuthoringEntry[1];
            ValidateCombatProfiles(new[] { profile }, itemCatalog, resolved, errors);
            if (errors.Count > 0)
            {
                throw new WorldActorValidationException(errors);
            }

            return CompileCombatProfile(resolved[0]);
        }

        public static string ComputeSha256Hex(byte[] bytes)
        {
            if (bytes == null)
            {
                throw new ArgumentNullException(nameof(bytes));
            }

            using (var sha256 = SHA256.Create())
            {
                return ToHex(sha256.ComputeHash(bytes));
            }
        }

        // Returns the combat profiles as values, each in the place of its authored profile: a
        // profile written from a Power with the values that its Power gives.
        private static WorldActorCombatProfileAuthoringEntry[] ValidateCatalogAuthoring(
            WorldActorCatalogAuthoringDocument actors,
            ItemCatalogRuntimeDocument itemCatalog)
        {
            var errors = new List<string>();
            if (actors.FormatVersion != WorldActorDataFormat.Version)
            {
                errors.Add("actor formatVersion is unsupported.");
            }

            ValidateIdentifier(actors.CatalogId, "catalogId", errors);
            ValidateCollectionLimit(
                actors.Factions,
                MaximumDefinitionsPerCollection,
                "factions",
                errors);
            ValidateCollectionLimit(
                actors.PresentationArchetypes,
                MaximumDefinitionsPerCollection,
                "presentationArchetypes",
                errors);
            ValidateCollectionLimit(
                actors.ActivityProfiles,
                MaximumDefinitionsPerCollection,
                "activityProfiles",
                errors);
            ValidateCollectionLimit(
                actors.RespawnProfiles,
                MaximumDefinitionsPerCollection,
                "respawnProfiles",
                errors);
            ValidateCollectionLimit(
                actors.ResourceProfiles,
                MaximumDefinitionsPerCollection,
                "resourceProfiles",
                errors);
            ValidateCollectionLimit(
                actors.CombatProfiles,
                MaximumDefinitionsPerCollection,
                "combatProfiles",
                errors);
            ValidateCollectionLimit(
                actors.BrainProfiles,
                MaximumDefinitionsPerCollection,
                "brainProfiles",
                errors);
            ValidateCollectionLimit(
                actors.LocomotionProfiles,
                MaximumDefinitionsPerCollection,
                "locomotionProfiles",
                errors);
            ValidateCollectionLimit(
                actors.LootProfiles,
                MaximumDefinitionsPerCollection,
                "lootProfiles",
                errors);
            ValidateCollectionLimit(
                actors.Actors,
                MaximumDefinitionsPerCollection,
                "actors",
                errors);

            var factionIds = ValidateFactions(actors.Factions, errors);
            var presentationIds = ValidatePresentations(
                actors.PresentationArchetypes,
                errors);
            var activityProfileIds = ValidateActivityProfiles(
                actors.ActivityProfiles,
                errors);
            var respawnProfileIds = ValidateRespawnProfiles(
                actors.RespawnProfiles,
                errors);
            var resourceProfileIds = ValidateResourceProfiles(
                actors.ResourceProfiles,
                errors);
            var combatProfiles = new WorldActorCombatProfileAuthoringEntry[actors.CombatProfiles?.Length ?? 0];
            var mobProfiles = new MobProfileIds(
                activityProfileIds,
                respawnProfileIds,
                ValidateCombatProfiles(actors.CombatProfiles, itemCatalog, combatProfiles, errors),
                ValidateBrainProfiles(actors.BrainProfiles, errors),
                ValidateLocomotionProfiles(actors.LocomotionProfiles, errors),
                ValidateLootProfiles(actors.LootProfiles, errors));
            ValidateActors(
                actors.Actors,
                factionIds,
                presentationIds,
                mobProfiles,
                resourceProfileIds,
                errors);

            if (errors.Count > 0)
            {
                throw new WorldActorValidationException(errors);
            }

            return combatProfiles;
        }

        private static void ValidateSpawnAuthoring(
            WorldActorCatalogRuntimeDocument catalog,
            WorldActorSpawnAuthoringDocument spawns)
        {
            var errors = new List<string>();
            if (spawns.FormatVersion != WorldActorDataFormat.Version)
            {
                errors.Add("spawn formatVersion is unsupported.");
            }

            ValidateIdentifier(spawns.WorldId, "worldId", errors);
            ValidateIdentifier(spawns.ActorCatalogId, "actorCatalogId", errors);
            if (!string.IsNullOrWhiteSpace(catalog.CatalogId)
                && !string.Equals(
                    catalog.CatalogId,
                    spawns.ActorCatalogId,
                    StringComparison.Ordinal))
            {
                errors.Add("actorCatalogId must match catalogId.");
            }

            ValidateCollectionLimit(
                spawns.PatrolPaths,
                MaximumSpawnSources,
                "patrolPaths",
                errors);

            var actorKinds = ToRuntimeMap(
                catalog.Actors ?? Array.Empty<WorldActorDefinition>(),
                value => value.Id,
                value => value.Kind);
            var patrolPathIds = ValidatePatrolPaths(spawns.PatrolPaths, errors);
            ValidateSpawns(spawns, actorKinds, patrolPathIds, errors);

            if (errors.Count > 0)
            {
                throw new WorldActorValidationException(errors);
            }
        }

        private static HashSet<string> ValidateFactions(
            WorldActorFactionAuthoringEntry[] values,
            ICollection<string> errors)
        {
            var ids = RequireCollection(values, "factions", errors);
            if (values == null)
            {
                return ids;
            }

            for (var index = 0; index < values.Length; index++)
            {
                var value = values[index];
                var path = "factions[" + index + "]";
                if (value == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                AddIdentifier(ids, value.Id, path + ".id", errors);
                ValidateDisplayName(value.DisplayName, path + ".displayName", errors);
                ValidateSupported(
                    value.DefaultDisposition,
                    SupportedDispositions,
                    path + ".defaultDisposition",
                    errors);
            }

            return ids;
        }

        private static Dictionary<string, string> ValidatePresentations(
            WorldActorPresentationAuthoringEntry[] values,
            ICollection<string> errors)
        {
            var kindsById = new Dictionary<string, string>(StringComparer.Ordinal);
            if (values == null || values.Length == 0)
            {
                errors.Add("presentationArchetypes must contain at least one entry.");
                return kindsById;
            }

            for (var index = 0; index < values.Length; index++)
            {
                var value = values[index];
                var path = "presentationArchetypes[" + index + "]";
                if (value == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                ValidateIdentifier(value.Id, path + ".id", errors);
                ValidateDisplayName(value.DisplayName, path + ".displayName", errors);
                ValidateSupported(value.ActorKind, SupportedActorKinds, path + ".actorKind", errors);
                if (!string.IsNullOrWhiteSpace(value.Id)
                    && !kindsById.TryAdd(value.Id, value.ActorKind))
                {
                    errors.Add("presentationArchetypes contains duplicate id '" + value.Id + "'.");
                }
            }

            return kindsById;
        }

        private static HashSet<string> ValidateActivityProfiles(
            WorldActorActivityProfileAuthoringEntry[] values,
            ICollection<string> errors)
        {
            var ids = RequireCollection(values, "activityProfiles", errors);
            if (values == null)
            {
                return ids;
            }

            for (var index = 0; index < values.Length; index++)
            {
                var value = values[index];
                var path = "activityProfiles[" + index + "]";
                if (value == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                AddIdentifier(ids, value.Id, path + ".id", errors);
                ValidatePositiveFinite(value.ActivationRange, path + ".activationRange", errors);
                ValidatePositiveFinite(value.DormancyRange, path + ".dormancyRange", errors);
                ValidatePositiveFinite(value.ActiveTickRateHz, path + ".activeTickRateHz", errors);
                ValidatePositiveFinite(value.DormantTickRateHz, path + ".dormantTickRateHz", errors);
                if (IsFinite(value.ActivationRange)
                    && IsFinite(value.DormancyRange)
                    && value.DormancyRange <= value.ActivationRange)
                {
                    errors.Add(path + ".dormancyRange must be greater than activationRange.");
                }

                if (value.ActivationRange > MaximumActivityRange
                    || value.DormancyRange > MaximumActivityRange
                    || value.ActiveTickRateHz > MaximumActiveTickRateHz
                    || value.DormantTickRateHz > MaximumDormantTickRateHz
                    || value.DormantTickRateHz > value.ActiveTickRateHz)
                {
                    errors.Add(path + " exceeds the supported scheduler bounds.");
                }
            }

            return ids;
        }

        private static HashSet<string> ValidateRespawnProfiles(
            WorldActorRespawnProfileAuthoringEntry[] values,
            ICollection<string> errors)
        {
            var ids = RequireCollection(values, "respawnProfiles", errors);
            if (values == null)
            {
                return ids;
            }

            for (var index = 0; index < values.Length; index++)
            {
                var value = values[index];
                var path = "respawnProfiles[" + index + "]";
                if (value == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                AddIdentifier(ids, value.Id, path + ".id", errors);
                if (!IsFinite(value.DelaySeconds) || value.DelaySeconds < 0f)
                {
                    errors.Add(path + ".delaySeconds must be finite and non-negative.");
                }

                if (value.PopulationLimit < 1
                    || value.PopulationLimit > MaximumInstancesPerSource)
                {
                    errors.Add(path + ".populationLimit must be between 1 and "
                        + MaximumInstancesPerSource + ".");
                }
            }

            return ids;
        }

        // Resource profiles may be empty: a World without resource nodes needs none.
        private static HashSet<string> ValidateResourceProfiles(
            WorldActorResourceProfileAuthoringEntry[] values,
            ICollection<string> errors)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (values == null)
            {
                errors.Add("resourceProfiles is required. Use an empty array when no actor gathers.");
                return ids;
            }

            for (var index = 0; index < values.Length; index++)
            {
                var value = values[index];
                var path = "resourceProfiles[" + index + "]";
                if (value == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                AddIdentifier(ids, value.Id, path + ".id", errors);
                ValidateResourceProfileValues(
                    value.RequiredToolKind,
                    value.YieldDefinitionId,
                    value.YieldQuantity,
                    value.CycleSeconds,
                    value.Charges,
                    value.RespawnSeconds,
                    path,
                    errors);
            }

            return ids;
        }

        private static void ValidateResourceProfileValues(
            string requiredToolKind,
            string yieldDefinitionId,
            int yieldQuantity,
            float cycleSeconds,
            int charges,
            float respawnSeconds,
            string path,
            ICollection<string> errors)
        {
            ValidateIdentifier(requiredToolKind, path + ".requiredToolKind", errors);
            ValidateIdentifier(yieldDefinitionId, path + ".yieldDefinitionId", errors);
            if (yieldQuantity < 1)
            {
                errors.Add(path + ".yieldQuantity must be at least 1.");
            }

            if (!IsFinite(cycleSeconds)
                || cycleSeconds < WorldActorResourceRules.MinimumCycleSeconds
                || cycleSeconds > WorldActorResourceRules.MaximumCycleSeconds)
            {
                errors.Add(path + ".cycleSeconds must be between "
                    + WorldActorResourceRules.MinimumCycleSeconds
                    + " and "
                    + WorldActorResourceRules.MaximumCycleSeconds
                    + ".");
            }

            if (charges < 1 || charges > WorldActorResourceRules.MaximumCharges)
            {
                errors.Add(path + ".charges must be between 1 and "
                    + WorldActorResourceRules.MaximumCharges
                    + ".");
            }

            if (!IsFinite(respawnSeconds)
                || respawnSeconds < WorldActorResourceRules.MinimumRespawnSeconds
                || respawnSeconds > WorldActorResourceRules.MaximumRespawnSeconds)
            {
                errors.Add(path + ".respawnSeconds must be between "
                    + WorldActorResourceRules.MinimumRespawnSeconds
                    + " and "
                    + WorldActorResourceRules.MaximumRespawnSeconds
                    + ".");
            }
        }

        // Which capabilities each actor kind may expose, and which need a profile. NPCs
        // compose service capabilities, a resource node has exactly one gathering capability,
        // and a Mob has none yet.
        private static void ValidateCapabilityKindRules(
            string actorKind,
            IReadOnlyList<KeyValuePair<string, string>> kindAndProfileIds,
            ISet<string> resourceProfileIds,
            string path,
            ICollection<string> errors)
        {
            if (string.Equals(actorKind, WorldActorKindIds.Mob, StringComparison.Ordinal))
            {
                if (kindAndProfileIds.Count > 0)
                {
                    errors.Add(path + " must be empty for a Mob.");
                }

                return;
            }

            var isResourceNode = string.Equals(
                actorKind,
                WorldActorKindIds.ResourceNode,
                StringComparison.Ordinal);
            if (isResourceNode
                && (kindAndProfileIds.Count != 1
                    || !string.Equals(
                        kindAndProfileIds[0].Key,
                        WorldActorCapabilityKindIds.Gathering,
                        StringComparison.Ordinal)))
            {
                errors.Add(path + " must contain exactly one gathering capability for a resource node.");
            }

            for (var index = 0; index < kindAndProfileIds.Count; index++)
            {
                var kind = kindAndProfileIds[index].Key;
                var profileId = kindAndProfileIds[index].Value;
                var profilePath = path + "[" + index + "].profileId";
                if (string.Equals(kind, WorldActorCapabilityKindIds.Gathering, StringComparison.Ordinal))
                {
                    if (!isResourceNode)
                    {
                        errors.Add(path + "[" + index + "] gathering is only available on a resource node.");
                    }

                    ValidateReference(profileId, resourceProfileIds, profilePath, errors);
                }
                else if (string.Equals(kind, WorldActorCapabilityKindIds.Vendor, StringComparison.Ordinal))
                {
                    // The item catalog owns vendor profiles, so WorldActorItemReferences checks them.
                    ValidateIdentifier(profileId, profilePath, errors);
                }
                else
                {
                    ValidateOptionalEmpty(profileId, profilePath, errors);
                }
            }
        }

        // Fills resolved with each profile as values: a profile written with values as it is, and
        // one written from a Power with the values its Power gives, before the multiplier.
        private static HashSet<string> ValidateCombatProfiles(
            WorldActorCombatProfileAuthoringEntry[] values,
            ItemCatalogRuntimeDocument itemCatalog,
            WorldActorCombatProfileAuthoringEntry[] resolved,
            ICollection<string> errors)
        {
            var ids = RequireProfileCollection(values, "combatProfiles", errors);
            for (var index = 0; values != null && index < values.Length; index++)
            {
                var value = values[index];
                var path = "combatProfiles[" + index + "]";
                if (value == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                AddIdentifier(ids, value.Id, path + ".id", errors);
                resolved[index] = value.Power == null
                    ? ValidateValueCombatProfile(value, path, errors)
                    : ValidatePowerCombatProfile(value, path, itemCatalog, errors);
            }

            return ids;
        }

        // A profile written with values. Returns it when it is valid.
        private static WorldActorCombatProfileAuthoringEntry ValidateValueCombatProfile(
            WorldActorCombatProfileAuthoringEntry value,
            string path,
            ICollection<string> errors)
        {
            var problem = CombatProfileProblem(
                value.MaximumHealth,
                value.AttackStyle,
                value.AttackDamageType,
                value.MinimumDamage,
                value.MaximumDamage,
                value.AttackIntervalSeconds,
                value.AttackRange);
            AddProblem(problem, path, errors);
            var statsValid = ValidateCombatProfileStats(value.Stats, path, errors);
            var multiplierValid = ValidateStatMultiplier(value, path, errors);

            // The products are checked only on valid values, so one mistake gives one error.
            if (problem == null && statsValid && multiplierValid)
            {
                return ValidateScaledCombatProfile(value, null, path, errors) ? value : null;
            }

            return null;
        }

        // A profile written from a Power: the attack and the multiplier as for values, the value
        // fields left at 0 and empty, a valid power, and then the values it gives, which must fit
        // the limits before and after the multiplier. Returns the profile as those values.
        private static WorldActorCombatProfileAuthoringEntry ValidatePowerCombatProfile(
            WorldActorCombatProfileAuthoringEntry value,
            string path,
            ItemCatalogRuntimeDocument itemCatalog,
            ICollection<string> errors)
        {
            var problem = AttackStyleProblem(value.AttackStyle, value.AttackDamageType)
                ?? AttackTimingProblem(value.AttackIntervalSeconds, value.AttackRange);
            AddProblem(problem, path, errors);
            var valuesEmpty = ValidateValuesLeftToThePower(value, path, errors);
            var powerValid = ValidatePower(value.Power, path + ".power", errors);
            var multiplierValid = ValidateStatMultiplier(value, path, errors);
            if (problem != null || !valuesEmpty || !powerValid || !multiplierValid)
            {
                return null;
            }

            var problems = new List<string>();
            var values = MobPowerAuthoring.ToValues(value, itemCatalog.Stats, itemCatalog.StatRules, problems);
            foreach (var partProblem in problems)
            {
                errors.Add(path + "." + partProblem);
            }

            return values != null && ValidateScaledCombatProfile(values, value.Power, path, errors)
                ? values
                : null;
        }

        private static bool ValidateStatMultiplier(
            WorldActorCombatProfileAuthoringEntry value,
            string path,
            ICollection<string> errors)
        {
            if (value.StatMultiplierPercent >= WorldActorCombatRules.MinimumStatMultiplierPercent
                && value.StatMultiplierPercent <= WorldActorCombatRules.MaximumStatMultiplierPercent)
            {
                return true;
            }

            errors.Add(path + ".statMultiplierPercent must be between "
                + WorldActorCombatRules.MinimumStatMultiplierPercent.ToString(CultureInfo.InvariantCulture)
                + " and "
                + WorldActorCombatRules.MaximumStatMultiplierPercent.ToString(CultureInfo.InvariantCulture)
                + ".");
            return false;
        }

        // A profile is written with values or from a Power, never both, so its numbers never
        // disagree: with a power, the health and the damage stay 0 and the stats empty.
        private static bool ValidateValuesLeftToThePower(
            WorldActorCombatProfileAuthoringEntry value,
            string path,
            ICollection<string> errors)
        {
            var errorCount = errors.Count;
            const string Reason = " must be 0 when power is set, because the Power gives the values.";
            if (value.MaximumHealth != 0)
            {
                errors.Add(path + ".maximumHealth" + Reason);
            }

            if (value.MinimumDamage != 0)
            {
                errors.Add(path + ".minimumDamage" + Reason);
            }

            if (value.MaximumDamage != 0)
            {
                errors.Add(path + ".maximumDamage" + Reason);
            }

            if (value.Stats == null)
            {
                errors.Add(path + ".stats is required.");
            }
            else if (value.Stats.Length > 0)
            {
                errors.Add(path + ".stats must be empty when power is set, because the Power gives the values.");
            }

            return errors.Count == errorCount;
        }

        // The Power, its damage spread, and its weights: each a part of WorldActorPowerPartIds at
        // most once with a weight in the limits, and health and damage among them, since a Mob
        // without either has no Power. Returns whether the power is valid.
        private static bool ValidatePower(
            WorldActorCombatPowerAuthoringEntry power,
            string path,
            ICollection<string> errors)
        {
            var errorCount = errors.Count;
            if (power.Value < WorldActorCombatRules.MinimumPower || power.Value > WorldActorCombatRules.MaximumPower)
            {
                errors.Add(path + ".value must be between "
                    + WorldActorCombatRules.MinimumPower.ToString(CultureInfo.InvariantCulture) + " and "
                    + WorldActorCombatRules.MaximumPower.ToString(CultureInfo.InvariantCulture) + ".");
            }

            if (power.DamageSpreadPercent < 0
                || power.DamageSpreadPercent > WorldActorCombatRules.MaximumDamageSpreadPercent)
            {
                errors.Add(path + ".damageSpreadPercent must be between 0 and "
                    + WorldActorCombatRules.MaximumDamageSpreadPercent.ToString(CultureInfo.InvariantCulture) + ".");
            }

            if (power.Weights == null)
            {
                errors.Add(path + ".weights is required.");
                return false;
            }

            var parts = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < power.Weights.Length; index++)
            {
                var weight = power.Weights[index];
                var weightPath = path + ".weights[" + index + "]";
                if (weight == null)
                {
                    errors.Add(weightPath + " must not be null.");
                    continue;
                }

                if (!WorldActorPowerPartIds.IsKnown(weight.Part))
                {
                    errors.Add(weightPath + ".part must be one of "
                        + string.Join(", ", WorldActorPowerPartIds.All) + ".");
                }
                else if (!parts.Add(weight.Part))
                {
                    errors.Add(path + ".weights contains duplicate part '" + weight.Part + "'.");
                }

                if (weight.Weight < WorldActorCombatRules.MinimumPowerWeight
                    || weight.Weight > WorldActorCombatRules.MaximumPowerWeight)
                {
                    errors.Add(weightPath + ".weight must be between "
                        + WorldActorCombatRules.MinimumPowerWeight.ToString(CultureInfo.InvariantCulture) + " and "
                        + WorldActorCombatRules.MaximumPowerWeight.ToString(CultureInfo.InvariantCulture) + ".");
                }
            }

            foreach (var required in new[] { WorldActorPowerPartIds.Health, WorldActorPowerPartIds.Damage })
            {
                if (!parts.Contains(required))
                {
                    errors.Add(path + ".weights must list " + required
                        + ", because a Mob without " + required + " has no Power.");
                }
            }

            return errors.Count == errorCount;
        }

        // A profile's stats: each a stat of GearStatIds.MobStats at most once, with a value from 1
        // to the largest stat value, and a chance at most 100. Returns whether they are valid.
        private static bool ValidateCombatProfileStats(
            ItemStatValueEntry[] stats,
            string path,
            ICollection<string> errors)
        {
            if (stats == null)
            {
                errors.Add(path + ".stats is required.");
                return false;
            }

            var errorCount = errors.Count;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < stats.Length; index++)
            {
                var stat = stats[index];
                var statPath = path + ".stats[" + index + "]";
                if (stat == null)
                {
                    errors.Add(statPath + " must not be null.");
                    continue;
                }

                if (!IsMobStat(stat.StatId))
                {
                    errors.Add(statPath + ".statId must be one of "
                        + string.Join(", ", GearStatIds.MobStats) + ".");
                }
                else if (!seen.Add(stat.StatId))
                {
                    errors.Add(path + ".stats contains duplicate stat '" + stat.StatId + "'.");
                }

                AddProblem(StatValueProblem(stat.StatId, stat.Value), statPath, errors);
            }

            return errors.Count == errorCount;
        }

        // The multiplied values must stay within the content limits. The values of a profile
        // written from a Power are named by the part of the power that gives them. Returns
        // whether they do.
        private static bool ValidateScaledCombatProfile(
            WorldActorCombatProfileAuthoringEntry value,
            WorldActorCombatPowerAuthoringEntry power,
            string path,
            ICollection<string> errors)
        {
            var errorCount = errors.Count;
            var percent = value.StatMultiplierPercent;
            if (Scale(value.MaximumHealth, percent) > CombatContentRules.MaximumHealth)
            {
                errors.Add(ScaledPath(path, power, WorldActorPowerPartIds.Health, ".maximumHealth", Number(value.MaximumHealth) + " health")
                    + " times statMultiplierPercent must be at most "
                    + CombatContentRules.MaximumHealth.ToString(CultureInfo.InvariantCulture) + ".");
            }

            var maximumDamage = Scale(value.MaximumDamage, percent);
            if (maximumDamage < 1 || maximumDamage > CombatContentRules.MaximumDamage)
            {
                errors.Add(ScaledPath(path, power, WorldActorPowerPartIds.Damage, ".maximumDamage", "a maximum damage of " + Number(value.MaximumDamage))
                    + " times statMultiplierPercent must be between 1 and "
                    + CombatContentRules.MaximumDamage.ToString(CultureInfo.InvariantCulture) + ".");
            }

            for (var index = 0; index < value.Stats.Length; index++)
            {
                var stat = value.Stats[index];
                if (!IsScaledStat(stat.StatId))
                {
                    continue;
                }

                var scaled = Scale(stat.Value, percent);
                if (scaled < 1 || scaled > ItemCatalogFormat.MaximumStatValue)
                {
                    errors.Add(ScaledPath(path, power, stat.StatId, ".stats[" + index + "].value", Number(stat.Value))
                        + " times statMultiplierPercent must be between 1 and "
                        + ItemCatalogFormat.MaximumStatValue.ToString(CultureInfo.InvariantCulture) + ".");
                }
            }

            return errors.Count == errorCount;
        }

        // The field of a profile written with values, such as "combatProfiles[0].maximumDamage",
        // or, for one written from a Power, the part and what it gives, such as
        // "combatProfiles[0].power.weights[1] (damage) gives a maximum damage of 9, which".
        private static string ScaledPath(
            string path,
            WorldActorCombatPowerAuthoringEntry power,
            string part,
            string field,
            string gives)
        {
            if (power == null)
            {
                return path + field;
            }

            var index = Array.FindIndex(power.Weights, weight => string.Equals(weight.Part, part, StringComparison.Ordinal));
            return path + "." + MobPowerAuthoring.PartPath(power, index) + " gives " + gives + ", which";
        }

        private static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static bool IsMobStat(string statId)
        {
            return statId != null && Array.IndexOf(GearStatIds.MobStats, statId) >= 0;
        }

        // The chances are percents with a highest value, so the multiplier leaves them.
        private static bool IsScaledStat(string statId)
        {
            return IsMobStat(statId) && !GearStatIds.IsChance(statId);
        }

        // value x percent / 100, rounded to the nearest whole number, halves away from zero. Neither
        // is negative here.
        private static long Scale(int value, int percent)
        {
            return (((long)value * percent) + 50L) / 100L;
        }

        // The field and reason of a stat value's problem, or null when it is valid.
        private static string StatValueProblem(string statId, int value)
        {
            if (value < 1 || value > ItemCatalogFormat.MaximumStatValue)
            {
                return "value must be between 1 and "
                    + ItemCatalogFormat.MaximumStatValue.ToString(CultureInfo.InvariantCulture) + ".";
            }

            return GearStatIds.IsChance(statId) && value > ItemCatalogFormat.MaximumChancePercent
                ? "value must be at most "
                    + ItemCatalogFormat.MaximumChancePercent.ToString(CultureInfo.InvariantCulture)
                    + " for a chance."
                : null;
        }

        private static HashSet<string> ValidateBrainProfiles(
            WorldActorBrainProfileAuthoringEntry[] values,
            ICollection<string> errors)
        {
            var ids = RequireProfileCollection(values, "brainProfiles", errors);
            for (var index = 0; values != null && index < values.Length; index++)
            {
                var value = values[index];
                var path = "brainProfiles[" + index + "]";
                if (value == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                AddIdentifier(ids, value.Id, path + ".id", errors);
                AddProblem(
                    BrainProfileProblem(
                        value.Aggression,
                        value.DetectionRange,
                        value.LeashRange,
                        value.GiveUpSeconds),
                    path,
                    errors);
            }

            return ids;
        }

        private static HashSet<string> ValidateLocomotionProfiles(
            WorldActorLocomotionProfileAuthoringEntry[] values,
            ICollection<string> errors)
        {
            var ids = RequireProfileCollection(values, "locomotionProfiles", errors);
            for (var index = 0; values != null && index < values.Length; index++)
            {
                var value = values[index];
                var path = "locomotionProfiles[" + index + "]";
                if (value == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                AddIdentifier(ids, value.Id, path + ".id", errors);
                AddProblem(
                    LocomotionProfileProblem(
                        value.WalkSpeed,
                        value.PatrolSpeed,
                        value.CollisionRadius,
                        value.CollisionHeight),
                    path,
                    errors);
            }

            return ids;
        }

        private static HashSet<string> ValidateLootProfiles(
            WorldActorLootProfileAuthoringEntry[] values,
            ICollection<string> errors)
        {
            var ids = RequireProfileCollection(values, "lootProfiles", errors);
            for (var index = 0; values != null && index < values.Length; index++)
            {
                var value = values[index];
                var path = "lootProfiles[" + index + "]";
                if (value == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                AddIdentifier(ids, value.Id, path + ".id", errors);
                if (value.Gold < 0)
                {
                    errors.Add(path + ".gold cannot be negative.");
                }

                if (value.Entries == null
                    || (value.Entries.Length == 0 && value.Gold == 0)
                    || value.Entries.Length > WorldActorCorpseRules.MaximumLootEntries)
                {
                    errors.Add(path + ".entries must contain between 1 and "
                        + WorldActorCorpseRules.MaximumLootEntries + " entries.");
                    continue;
                }

                var definitionIds = new HashSet<string>(StringComparer.Ordinal);
                for (var entryIndex = 0; entryIndex < value.Entries.Length; entryIndex++)
                {
                    var entry = value.Entries[entryIndex];
                    var entryPath = path + ".entries[" + entryIndex + "]";
                    if (entry == null)
                    {
                        errors.Add(entryPath + " must not be null.");
                        continue;
                    }

                    AddIdentifier(definitionIds, entry.DefinitionId, entryPath + ".definitionId", errors);
                    AddProblem(
                        LootEntryProblem(
                            entry.MinimumQuantity,
                            entry.MaximumQuantity,
                            entry.ChanceBasisPoints),
                        entryPath,
                        errors);
                }
            }

            return ids;
        }

        // The rules shared by compilation and runtime validation. Each returns the field and
        // reason of the first problem, or null when the profile is valid.
        private static string CombatProfileProblem(
            int maximumHealth,
            string attackStyle,
            string attackDamageType,
            int minimumDamage,
            int maximumDamage,
            float attackIntervalSeconds,
            float attackRange)
        {
            if (maximumHealth < 1 || maximumHealth > CombatContentRules.MaximumHealth)
            {
                return "maximumHealth must be between 1 and "
                    + CombatContentRules.MaximumHealth.ToString(CultureInfo.InvariantCulture) + ".";
            }

            var style = AttackStyleProblem(attackStyle, attackDamageType);
            if (style != null)
            {
                return style;
            }

            if (!CombatContentRules.IsValidDamageRange(minimumDamage, maximumDamage)
                || maximumDamage < 1)
            {
                return "minimumDamage and maximumDamage must satisfy 0 <= minimum <= maximum, "
                    + "with a maximum between 1 and "
                    + CombatContentRules.MaximumDamage.ToString(CultureInfo.InvariantCulture) + ".";
            }

            return AttackTimingProblem(attackIntervalSeconds, attackRange);
        }

        private static string AttackStyleProblem(string attackStyle, string attackDamageType)
        {
            if (!CombatStyleIds.IsKnown(attackStyle))
            {
                return "attackStyle must be melee, ranged, or magic.";
            }

            return DamageTypeIds.IsKnown(attackDamageType)
                ? null
                : "attackDamageType must be normal, fire, cold, nature, or shadow.";
        }

        private static string AttackTimingProblem(float attackIntervalSeconds, float attackRange)
        {
            if (!CombatContentRules.IsValidAttackInterval(attackIntervalSeconds))
            {
                return "attackIntervalSeconds must be between "
                    + Float(CombatContentRules.MinimumAttackIntervalSeconds) + " and "
                    + Float(CombatContentRules.MaximumAttackIntervalSeconds) + ".";
            }

            return CombatContentRules.IsValidAttackRange(attackRange)
                ? null
                : "attackRange must be above 0 and at most "
                    + Float(CombatContentRules.MaximumAttackRangeMetres) + ".";
        }

        private static string BrainProfileProblem(
            string aggression,
            float detectionRange,
            float leashRange,
            float giveUpSeconds)
        {
            if (aggression == null || !SupportedAggressions.Contains(aggression))
            {
                return "aggression must be aggressive, defensive, or passive.";
            }

            if (!IsFinite(detectionRange)
                || detectionRange < 0f
                || detectionRange > WorldActorCombatRules.MaximumDetectionRange
                || (aggression == WorldActorAggressionIds.Aggressive && detectionRange <= 0f))
            {
                return "detectionRange must be at most "
                    + Float(WorldActorCombatRules.MaximumDetectionRange)
                    + ", and above 0 for an aggressive brain.";
            }

            if (!IsFinite(leashRange)
                || leashRange <= detectionRange
                || leashRange > WorldActorCombatRules.MaximumLeashRange)
            {
                return "leashRange must exceed detectionRange and be at most "
                    + Float(WorldActorCombatRules.MaximumLeashRange) + ".";
            }

            return IsFinite(giveUpSeconds)
                && giveUpSeconds >= WorldActorCombatRules.MinimumGiveUpSeconds
                && giveUpSeconds <= WorldActorCombatRules.MaximumGiveUpSeconds
                ? null
                : "giveUpSeconds must be between "
                    + Float(WorldActorCombatRules.MinimumGiveUpSeconds) + " and "
                    + Float(WorldActorCombatRules.MaximumGiveUpSeconds) + ".";
        }

        private static string LocomotionProfileProblem(
            float walkSpeed,
            float patrolSpeed,
            float collisionRadius,
            float collisionHeight)
        {
            if (!IsFinite(walkSpeed)
                || walkSpeed <= 0f
                || walkSpeed > WorldActorCombatRules.MaximumWalkSpeed)
            {
                return "walkSpeed must be above 0 and at most "
                    + Float(WorldActorCombatRules.MaximumWalkSpeed) + ".";
            }

            if (!IsFinite(patrolSpeed) || patrolSpeed <= 0f || patrolSpeed > walkSpeed)
            {
                return "patrolSpeed must be above 0 and at most the walkSpeed.";
            }

            if (!IsFinite(collisionRadius)
                || collisionRadius <= 0f
                || collisionRadius > WorldActorCombatRules.MaximumCollisionRadius)
            {
                return "collisionRadius must be above 0 and at most "
                    + Float(WorldActorCombatRules.MaximumCollisionRadius) + ".";
            }

            return IsFinite(collisionHeight)
                && collisionHeight >= (float)((collisionRadius + WorldActorCombatRules.MobClearanceMargin) * 2f)
                && collisionHeight <= WorldActorCombatRules.MaximumCollisionHeight
                ? null
                : "collisionHeight must fit twice the sum of collisionRadius and the clearance margin ("
                    + Float(WorldActorCombatRules.MobClearanceMargin) + ") and be at most "
                    + Float(WorldActorCombatRules.MaximumCollisionHeight) + ".";
        }

        private static string LootEntryProblem(
            int minimumQuantity,
            int maximumQuantity,
            int chanceBasisPoints)
        {
            if (minimumQuantity < 1
                || maximumQuantity < minimumQuantity
                || maximumQuantity > WorldActorCombatRules.MaximumLootQuantity)
            {
                return "minimumQuantity and maximumQuantity must satisfy 1 <= minimum <= maximum <= "
                    + WorldActorCombatRules.MaximumLootQuantity.ToString(CultureInfo.InvariantCulture)
                    + ".";
            }

            return chanceBasisPoints >= 1
                && chanceBasisPoints <= WorldActorCombatRules.MaximumLootChanceBasisPoints
                ? null
                : "chanceBasisPoints must be between 1 and "
                    + WorldActorCombatRules.MaximumLootChanceBasisPoints.ToString(
                        CultureInfo.InvariantCulture)
                    + ".";
        }

        private static Dictionary<string, string> ValidateActors(
            WorldActorAuthoringEntry[] values,
            ISet<string> factionIds,
            IReadOnlyDictionary<string, string> presentationKinds,
            MobProfileIds mobProfiles,
            ISet<string> resourceProfileIds,
            ICollection<string> errors)
        {
            var kindsById = new Dictionary<string, string>(StringComparer.Ordinal);
            if (values == null || values.Length == 0)
            {
                errors.Add("actors must contain at least one entry.");
                return kindsById;
            }

            for (var index = 0; index < values.Length; index++)
            {
                var actor = values[index];
                var path = "actors[" + index + "]";
                if (actor == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                ValidateIdentifier(actor.Id, path + ".id", errors);
                ValidateDisplayName(actor.DisplayName, path + ".displayName", errors);
                ValidateExamineText(actor.ExamineText, path + ".examineText", errors);
                ValidateSupported(actor.Kind, SupportedActorKinds, path + ".kind", errors);
                ValidateReference(actor.FactionId, factionIds, path + ".factionId", errors);
                ValidateSupported(actor.Disposition, SupportedDispositions, path + ".disposition", errors);
                ValidateReference(
                    actor.PresentationArchetypeId,
                    presentationKinds.Keys,
                    path + ".presentationArchetypeId",
                    errors);
                if (presentationKinds.TryGetValue(actor.PresentationArchetypeId ?? string.Empty, out var presentationKind)
                    && !string.Equals(presentationKind, actor.Kind, StringComparison.Ordinal))
                {
                    errors.Add(path + ".presentationArchetypeId must support actor kind '" + actor.Kind + "'.");
                }

                ValidateSupported(actor.DamagePolicy, SupportedDamagePolicies, path + ".damagePolicy", errors);
                if (!string.Equals(actor.Kind, WorldActorKindIds.Mob, StringComparison.Ordinal)
                    && !string.Equals(
                        actor.DamagePolicy,
                        WorldActorDamagePolicyIds.Invulnerable,
                        StringComparison.Ordinal))
                {
                    errors.Add(path + " NPC and resource node definitions must be invulnerable.");
                }

                ValidateTags(actor.Tags, path + ".tags", errors);
                ValidateBounds(actor.InteractionBounds, path + ".interactionBounds", errors);
                ValidateCollisionBounds(actor.Kind, actor.CollisionBounds, path + ".collisionBounds", errors);
                ValidateCapabilities(actor.Capabilities, path + ".capabilities", errors);
                if (actor.Capabilities != null)
                {
                    ValidateCapabilityKindRules(
                        actor.Kind,
                        actor.Capabilities
                            .Where(capability => capability != null)
                            .Select(capability => new KeyValuePair<string, string>(
                                capability.Kind,
                                capability.ProfileId))
                            .ToArray(),
                        resourceProfileIds,
                        path + ".capabilities",
                        errors);
                }

                if (string.Equals(actor.Kind, WorldActorKindIds.Mob, StringComparison.Ordinal))
                {
                    ValidateReference(
                        actor.ActivityProfileId,
                        mobProfiles.Activity,
                        path + ".activityProfileId",
                        errors);
                    ValidateReference(
                        actor.RespawnProfileId,
                        mobProfiles.Respawn,
                        path + ".respawnProfileId",
                        errors);
                    ValidateReference(
                        actor.CombatProfileId,
                        mobProfiles.Combat,
                        path + ".combatProfileId",
                        errors);
                    ValidateReference(
                        actor.BrainProfileId,
                        mobProfiles.Brain,
                        path + ".brainProfileId",
                        errors);
                    ValidateReference(
                        actor.LocomotionProfileId,
                        mobProfiles.Locomotion,
                        path + ".locomotionProfileId",
                        errors);
                    if (!string.IsNullOrEmpty(actor.LootProfileId))
                    {
                        ValidateReference(
                            actor.LootProfileId,
                            mobProfiles.Loot,
                            path + ".lootProfileId",
                            errors);
                    }
                    ValidateSupported(
                        actor.CorpsePersistenceMode,
                        SupportedCorpsePersistenceModes,
                        path + ".corpsePersistenceMode",
                        errors);
                    ValidateSupported(
                        actor.KillCredit,
                        SupportedKillCredits,
                        path + ".killCredit",
                        errors);
                    if (!IsFinite(actor.CorpseLifetimeSeconds)
                        || actor.CorpseLifetimeSeconds
                            < WorldActorCorpseRules.MinimumLifetimeSeconds
                        || actor.CorpseLifetimeSeconds
                            > WorldActorCorpseRules.MaximumLifetimeSeconds)
                    {
                        errors.Add(path + ".corpseLifetimeSeconds must be between "
                            + WorldActorCorpseRules.MinimumLifetimeSeconds
                            + " and "
                            + WorldActorCorpseRules.MaximumLifetimeSeconds
                            + ".");
                    }

                    if (actor.Level < WorldActorCombatRules.MinimumLevel
                        || actor.Level > WorldActorCombatRules.MaximumLevel)
                    {
                        errors.Add(path + ".level must be between "
                            + WorldActorCombatRules.MinimumLevel.ToString(CultureInfo.InvariantCulture)
                            + " and "
                            + WorldActorCombatRules.MaximumLevel.ToString(CultureInfo.InvariantCulture)
                            + " for a Mob.");
                    }

                    if (actor.ExperiencePercent < 0
                        || actor.ExperiencePercent > ProgressionRulesFormat.MaximumMobExperiencePercent)
                    {
                        errors.Add(path + ".experiencePercent must be between 0 and "
                            + ProgressionRulesFormat.MaximumMobExperiencePercent.ToString(CultureInfo.InvariantCulture)
                            + " for a Mob.");
                    }
                }
                else
                {
                    ValidateOptionalEmpty(actor.ActivityProfileId, path + ".activityProfileId", errors);
                    ValidateOptionalEmpty(actor.RespawnProfileId, path + ".respawnProfileId", errors);
                    ValidateOptionalEmpty(actor.CombatProfileId, path + ".combatProfileId", errors);
                    ValidateOptionalEmpty(actor.BrainProfileId, path + ".brainProfileId", errors);
                    ValidateOptionalEmpty(
                        actor.LocomotionProfileId,
                        path + ".locomotionProfileId",
                        errors);
                    ValidateOptionalEmpty(actor.LootProfileId, path + ".lootProfileId", errors);
                    ValidateOptionalEmpty(
                        actor.CorpsePersistenceMode,
                        path + ".corpsePersistenceMode",
                        errors);
                    ValidateOptionalEmpty(actor.KillCredit, path + ".killCredit", errors);
                    if (actor.CorpseLifetimeSeconds != 0f)
                    {
                        errors.Add(path + ".corpseLifetimeSeconds must be zero for an NPC or resource node.");
                    }

                    if (actor.Level != 0)
                    {
                        errors.Add(path + ".level must be zero for an NPC or resource node.");
                    }

                    if (actor.ExperiencePercent != 0)
                    {
                        errors.Add(path + ".experiencePercent must be zero for an NPC or resource node.");
                    }
                }

                if (!string.IsNullOrWhiteSpace(actor.Id)
                    && !kindsById.TryAdd(actor.Id, actor.Kind))
                {
                    errors.Add("actors contains duplicate id '" + actor.Id + "'.");
                }
            }

            return kindsById;
        }

        private static void ValidateBounds(
            WorldActorBoundsAuthoringEntry bounds,
            string path,
            ICollection<string> errors)
        {
            if (bounds == null)
            {
                errors.Add(path + " is required.");
                return;
            }

            ValidateCoordinate(bounds.CenterX, path + ".centerX", errors);
            ValidateCoordinate(bounds.CenterY, path + ".centerY", errors);
            ValidateCoordinate(bounds.CenterZ, path + ".centerZ", errors);
            ValidatePositiveFinite(
                bounds.SizeX,
                MaximumInteractionBoundsSize,
                path + ".sizeX",
                errors);
            ValidatePositiveFinite(
                bounds.SizeY,
                MaximumInteractionBoundsSize,
                path + ".sizeY",
                errors);
            ValidatePositiveFinite(
                bounds.SizeZ,
                MaximumInteractionBoundsSize,
                path + ".sizeZ",
                errors);
        }

        // A resource node blocks movement with a box of positive size; every other actor kind
        // leaves every value at zero.
        private static void ValidateCollisionBounds(
            string kind,
            WorldActorBoundsAuthoringEntry bounds,
            string path,
            ICollection<string> errors)
        {
            if (bounds == null)
            {
                errors.Add(path + " is required.");
                return;
            }

            if (!string.Equals(kind, WorldActorKindIds.ResourceNode, StringComparison.Ordinal))
            {
                if (bounds.CenterX != 0f
                    || bounds.CenterY != 0f
                    || bounds.CenterZ != 0f
                    || bounds.SizeX != 0f
                    || bounds.SizeY != 0f
                    || bounds.SizeZ != 0f)
                {
                    errors.Add(path + " must be zero for an NPC or Mob; only resource nodes collide.");
                }

                return;
            }

            ValidateCoordinate(bounds.CenterX, path + ".centerX", errors);
            ValidateCoordinate(bounds.CenterY, path + ".centerY", errors);
            ValidateCoordinate(bounds.CenterZ, path + ".centerZ", errors);
            ValidatePositiveFinite(bounds.SizeX, WorldActorCollisionRules.MaximumSize, path + ".sizeX", errors);
            ValidatePositiveFinite(bounds.SizeY, WorldActorCollisionRules.MaximumSize, path + ".sizeY", errors);
            ValidatePositiveFinite(bounds.SizeZ, WorldActorCollisionRules.MaximumSize, path + ".sizeZ", errors);
        }

        private static void ValidateCapabilities(
            WorldActorCapabilityAuthoringEntry[] values,
            string path,
            ICollection<string> errors)
        {
            if (values == null)
            {
                errors.Add(path + " is required. Use an empty array when the actor has no capabilities.");
                return;
            }

            if (values.Length > MaximumCapabilitiesPerActor)
            {
                errors.Add(path + " cannot contain more than "
                    + MaximumCapabilitiesPerActor + " capabilities.");
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < values.Length; index++)
            {
                var value = values[index];
                var capabilityPath = path + "[" + index + "]";
                if (value == null)
                {
                    errors.Add(capabilityPath + " must not be null.");
                    continue;
                }

                AddIdentifier(ids, value.Id, capabilityPath + ".id", errors);
                ValidateSupported(value.Kind, SupportedCapabilityKinds, capabilityPath + ".kind", errors);
                ValidateDisplayName(value.DisplayName, capabilityPath + ".displayName", errors);
                ValidateMenuOption(value.MenuOption, capabilityPath + ".menuOption", errors);
            }
        }

        private static void ValidateTags(
            string[] values,
            string path,
            ICollection<string> errors)
        {
            if (values == null)
            {
                errors.Add(path + " is required. Use an empty array when the actor has no tags.");
                return;
            }

            if (values.Length > MaximumTagsPerActor)
            {
                errors.Add(path + " cannot contain more than "
                    + MaximumTagsPerActor + " tags.");
            }

            var unique = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < values.Length; index++)
            {
                AddIdentifier(unique, values[index], path + "[" + index + "]", errors);
            }
        }

        private static HashSet<string> ValidatePatrolPaths(
            WorldActorPatrolPathAuthoringEntry[] values,
            ICollection<string> errors)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            if (values == null)
            {
                errors.Add("patrolPaths is required. Use an empty array when no paths exist.");
                return ids;
            }

            for (var index = 0; index < values.Length; index++)
            {
                var value = values[index];
                var path = "patrolPaths[" + index + "]";
                if (value == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                AddIdentifier(ids, value.Id, path + ".id", errors);
                if (value.Points == null || value.Points.Length < 2)
                {
                    errors.Add(path + ".points must contain at least two points.");
                    continue;
                }

                if (value.Points.Length > MaximumPatrolPoints)
                {
                    errors.Add(path + ".points cannot contain more than "
                        + MaximumPatrolPoints + " points.");
                }

                for (var pointIndex = 0; pointIndex < value.Points.Length; pointIndex++)
                {
                    var point = value.Points[pointIndex];
                    var pointPath = path + ".points[" + pointIndex + "]";
                    if (point == null)
                    {
                        errors.Add(pointPath + " must not be null.");
                        continue;
                    }

                    ValidateTransform(point.X, point.Y, point.Z, pointPath, errors);
                    if (!IsFinite(point.WaitSeconds) || point.WaitSeconds < 0f)
                    {
                        errors.Add(pointPath + ".waitSeconds must be finite and non-negative.");
                    }
                }
            }

            return ids;
        }

        private static void ValidateSpawns(
            WorldActorSpawnAuthoringDocument spawns,
            IReadOnlyDictionary<string, string> actorKinds,
            ISet<string> patrolPathIds,
            ICollection<string> errors)
        {
            if (spawns.SpawnPoints == null
                || spawns.SpawnGroups == null
                || spawns.SpawnAreas == null)
            {
                errors.Add("spawnPoints, spawnGroups, and spawnAreas are required arrays.");
                return;
            }


            var sourceCount = (long)spawns.SpawnPoints.Length
                + spawns.SpawnGroups.Length
                + spawns.SpawnAreas.Length;
            if (sourceCount > MaximumSpawnSources)
            {
                errors.Add("World actor spawn content cannot contain more than "
                    + MaximumSpawnSources + " sources.");
            }

            var instanceCount = (long)spawns.SpawnPoints.Length;
            foreach (var group in spawns.SpawnGroups)
            {
                if (group == null || group.Rows <= 0 || group.Columns <= 0)
                {
                    continue;
                }

                var groupCount = (long)group.Rows * group.Columns;
                instanceCount = groupCount > MaximumRuntimeInstances
                    || instanceCount > MaximumRuntimeInstances - groupCount
                    ? MaximumRuntimeInstances + 1L
                    : instanceCount + groupCount;
            }

            foreach (var area in spawns.SpawnAreas)
            {
                if (area == null || area.Count <= 0)
                {
                    continue;
                }

                instanceCount = instanceCount > MaximumRuntimeInstances - (long)area.Count
                    ? MaximumRuntimeInstances + 1L
                    : instanceCount + area.Count;
            }
            if (instanceCount > MaximumRuntimeInstances)
            {
                errors.Add("World actor spawn content cannot compile more than "
                    + MaximumRuntimeInstances + " runtime instances.");
            }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < spawns.SpawnPoints.Length; index++)
            {
                var value = spawns.SpawnPoints[index];
                var path = "spawnPoints[" + index + "]";
                if (value == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                ValidateSpawnIdentity(ids, value.Id, value.ActorId, actorKinds, path, errors);
                ValidateTransform(value.X, value.Y, value.Z, path, errors);
                ValidateYaw(value.YawDegrees, path + ".yawDegrees", errors);
                ValidatePatrolReference(value.ActorId, value.PatrolPathId, actorKinds, patrolPathIds, path, errors);
            }

            for (var index = 0; index < spawns.SpawnGroups.Length; index++)
            {
                var value = spawns.SpawnGroups[index];
                var path = "spawnGroups[" + index + "]";
                if (value == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                ValidateSpawnIdentity(ids, value.Id, value.ActorId, actorKinds, path, errors);
                ValidateTransform(value.CenterX, value.CenterY, value.CenterZ, path, errors);
                ValidateYaw(value.YawDegrees, path + ".yawDegrees", errors);
                if (value.Rows <= 0 || value.Columns <= 0
                    || (long)value.Rows * value.Columns > MaximumInstancesPerSource)
                {
                    errors.Add(path + " rows and columns must produce between 1 and "
                        + MaximumInstancesPerSource + " instances.");
                }

                ValidatePositiveFinite(value.Spacing, path + ".spacing", errors);
                ValidatePatrolReference(value.ActorId, value.PatrolPathId, actorKinds, patrolPathIds, path, errors);
            }

            for (var index = 0; index < spawns.SpawnAreas.Length; index++)
            {
                var value = spawns.SpawnAreas[index];
                var path = "spawnAreas[" + index + "]";
                if (value == null)
                {
                    errors.Add(path + " must not be null.");
                    continue;
                }

                ValidateSpawnIdentity(ids, value.Id, value.ActorId, actorKinds, path, errors);
                ValidateTransform(value.MinimumX, value.Y, value.MinimumZ, path + ".minimum", errors);
                ValidateTransform(value.MaximumX, value.Y, value.MaximumZ, path + ".maximum", errors);
                ValidateYaw(value.YawDegrees, path + ".yawDegrees", errors);
                if (IsFinite(value.MinimumX)
                    && IsFinite(value.MaximumX)
                    && IsFinite(value.MinimumZ)
                    && IsFinite(value.MaximumZ)
                    && (value.MaximumX <= value.MinimumX || value.MaximumZ <= value.MinimumZ))
                {
                    errors.Add(path + " bounds must have positive X and Z size.");
                }

                if (value.Count <= 0 || value.Count > MaximumInstancesPerSource)
                {
                    errors.Add(path + ".count must be between 1 and " + MaximumInstancesPerSource + ".");
                }

                ValidatePatrolReference(value.ActorId, value.PatrolPathId, actorKinds, patrolPathIds, path, errors);
            }

            if (ids.Count == 0)
            {
                errors.Add("At least one spawn point, group, or area is required.");
            }
        }

        private static void ValidateSpawnIdentity(
            ISet<string> ids,
            string id,
            string actorId,
            IReadOnlyDictionary<string, string> actorKinds,
            string path,
            ICollection<string> errors)
        {
            AddIdentifier(ids, id, path + ".id", errors);
            ValidateReference(actorId, actorKinds.Keys, path + ".actorId", errors);
        }

        private static void ValidatePatrolReference(
            string actorId,
            string patrolPathId,
            IReadOnlyDictionary<string, string> actorKinds,
            ISet<string> patrolPathIds,
            string path,
            ICollection<string> errors)
        {
            if (string.IsNullOrEmpty(patrolPathId))
            {
                return;
            }

            ValidateReference(patrolPathId, patrolPathIds, path + ".patrolPathId", errors);
            if (actorKinds.TryGetValue(actorId ?? string.Empty, out var kind)
                && !string.Equals(kind, WorldActorKindIds.Mob, StringComparison.Ordinal))
            {
                errors.Add(path + ".patrolPathId can only be assigned to a Mob spawn.");
            }
        }

        private static void ValidateCollectionLimit<T>(
            T[] values,
            int maximum,
            string path,
            ICollection<string> errors)
        {
            if (values != null && values.Length > maximum)
            {
                errors.Add(path + " cannot contain more than " + maximum + " entries.");
            }
        }

        // Writes every hash of a compiled catalog from its content: each element's structural
        // fingerprint, then the revision, which covers the fingerprints. The hash coverage tests
        // require every serialized field to change the revision.
        public static void StampCatalog(WorldActorCatalogRuntimeDocument catalog)
        {
            if (catalog == null)
            {
                throw new ArgumentNullException(nameof(catalog));
            }

            foreach (var value in catalog.Factions)
            {
                value.StructuralFingerprint = FactionFingerprint(value);
            }

            foreach (var value in catalog.PresentationArchetypes)
            {
                value.StructuralFingerprint = PresentationFingerprint(value);
            }

            foreach (var value in catalog.ActivityProfiles)
            {
                value.StructuralFingerprint = ActivityProfileFingerprint(value);
            }

            foreach (var value in catalog.RespawnProfiles)
            {
                value.StructuralFingerprint = RespawnProfileFingerprint(value);
            }

            foreach (var value in catalog.ResourceProfiles)
            {
                value.StructuralFingerprint = ResourceProfileFingerprint(value);
            }

            foreach (var value in catalog.CombatProfiles)
            {
                value.StructuralFingerprint = CombatProfileFingerprint(value);
            }

            foreach (var value in catalog.BrainProfiles)
            {
                value.StructuralFingerprint = BrainProfileFingerprint(value);
            }

            foreach (var value in catalog.LocomotionProfiles)
            {
                value.StructuralFingerprint = LocomotionProfileFingerprint(value);
            }

            foreach (var value in catalog.LootProfiles)
            {
                value.StructuralFingerprint = LootProfileFingerprint(value);
            }

            foreach (var value in catalog.Actors)
            {
                foreach (var capability in value.Capabilities)
                {
                    capability.StructuralFingerprint = CapabilityFingerprint(capability);
                }

                value.StructuralFingerprint = ActorFingerprint(value);
            }

            catalog.Revision = ComputeCatalogRevision(catalog);
        }

        // Writes every hash of one World's compiled spawns, as StampCatalog does for the catalog.
        public static void StampSpawns(WorldActorSpawnRuntimeDocument spawns)
        {
            if (spawns == null)
            {
                throw new ArgumentNullException(nameof(spawns));
            }

            foreach (var value in spawns.SpawnSources)
            {
                value.StructuralFingerprint = SpawnSourceFingerprint(value);
            }

            foreach (var value in spawns.SpawnInstances)
            {
                value.StructuralFingerprint = SpawnInstanceFingerprint(value);
            }

            foreach (var value in spawns.PatrolPaths)
            {
                value.StructuralFingerprint = PatrolPathFingerprint(value);
            }

            spawns.Revision = ComputeSpawnRevision(spawns);
        }

        private static WorldActorFactionDefinition CompileFaction(
            WorldActorFactionAuthoringEntry value)
        {
            return new WorldActorFactionDefinition
            {
                Id = value.Id,
                DefaultDisposition = value.DefaultDisposition
            };
        }

        private static string FactionFingerprint(WorldActorFactionDefinition value)
        {
            return Fingerprint(value.Id, value.DefaultDisposition);
        }

        private static WorldActorPresentationDefinition CompilePresentation(
            WorldActorPresentationAuthoringEntry value)
        {
            return new WorldActorPresentationDefinition
            {
                Id = value.Id,
                ActorKind = value.ActorKind
            };
        }

        private static string PresentationFingerprint(WorldActorPresentationDefinition value)
        {
            return Fingerprint(value.Id, value.ActorKind);
        }

        private static WorldActorActivityProfileDefinition CompileActivityProfile(
            WorldActorActivityProfileAuthoringEntry value)
        {
            return new WorldActorActivityProfileDefinition
            {
                Id = value.Id,
                ActivationRange = value.ActivationRange,
                DormancyRange = value.DormancyRange,
                ActiveTickRateHz = value.ActiveTickRateHz,
                DormantTickRateHz = value.DormantTickRateHz
            };
        }

        private static string ActivityProfileFingerprint(WorldActorActivityProfileDefinition value)
        {
            return Fingerprint(
                value.Id,
                Float(value.ActivationRange),
                Float(value.DormancyRange),
                Float(value.ActiveTickRateHz),
                Float(value.DormantTickRateHz));
        }

        private static WorldActorRespawnProfileDefinition CompileRespawnProfile(
            WorldActorRespawnProfileAuthoringEntry value)
        {
            return new WorldActorRespawnProfileDefinition
            {
                Id = value.Id,
                DelaySeconds = value.DelaySeconds,
                PopulationLimit = value.PopulationLimit
            };
        }

        private static string RespawnProfileFingerprint(WorldActorRespawnProfileDefinition value)
        {
            return Fingerprint(
                value.Id,
                Float(value.DelaySeconds),
                value.PopulationLimit.ToString(CultureInfo.InvariantCulture));
        }

        private static WorldActorResourceProfileDefinition CompileResourceProfile(
            WorldActorResourceProfileAuthoringEntry value)
        {
            return new WorldActorResourceProfileDefinition
            {
                Id = value.Id,
                RequiredToolKind = value.RequiredToolKind,
                YieldDefinitionId = value.YieldDefinitionId,
                YieldQuantity = value.YieldQuantity,
                CycleSeconds = value.CycleSeconds,
                Charges = value.Charges,
                RespawnSeconds = value.RespawnSeconds
            };
        }

        private static string ResourceProfileFingerprint(WorldActorResourceProfileDefinition value)
        {
            return Fingerprint(
                value.Id,
                value.RequiredToolKind,
                value.YieldDefinitionId,
                value.YieldQuantity.ToString(CultureInfo.InvariantCulture),
                Float(value.CycleSeconds),
                value.Charges.ToString(CultureInfo.InvariantCulture),
                Float(value.RespawnSeconds));
        }

        private static string CapabilityFingerprint(WorldActorCapabilityDefinition value)
        {
            return Fingerprint(value.Id, value.Kind, value.ProfileId);
        }

        // Applies the stat multiplier, so the compiled profile holds the values a Mob fights with.
        // Validation has checked that every product fits the content limits.
        private static WorldActorCombatProfileDefinition CompileCombatProfile(
            WorldActorCombatProfileAuthoringEntry value)
        {
            var percent = value.StatMultiplierPercent;
            return new WorldActorCombatProfileDefinition
            {
                Id = value.Id,
                MaximumHealth = (int)Math.Max(1L, Scale(value.MaximumHealth, percent)),
                AttackStyle = value.AttackStyle,
                AttackDamageType = value.AttackDamageType,
                MinimumDamage = (int)Scale(value.MinimumDamage, percent),
                MaximumDamage = (int)Scale(value.MaximumDamage, percent),
                AttackIntervalSeconds = value.AttackIntervalSeconds,
                AttackRange = value.AttackRange,
                Stats = value.Stats
                    .OrderBy(stat => Array.IndexOf(GearStatIds.All, stat.StatId))
                    .Select(stat => new ItemStatValueEntry
                    {
                        StatId = stat.StatId,
                        Value = IsScaledStat(stat.StatId) ? (int)Scale(stat.Value, percent) : stat.Value
                    })
                    .ToArray()
            };
        }

        private static WorldActorBrainProfileDefinition CompileBrainProfile(
            WorldActorBrainProfileAuthoringEntry value)
        {
            return new WorldActorBrainProfileDefinition
            {
                Id = value.Id,
                Aggression = value.Aggression,
                DetectionRange = value.DetectionRange,
                LeashRange = value.LeashRange,
                GiveUpSeconds = value.GiveUpSeconds
            };
        }

        private static WorldActorLocomotionProfileDefinition CompileLocomotionProfile(
            WorldActorLocomotionProfileAuthoringEntry value)
        {
            return new WorldActorLocomotionProfileDefinition
            {
                Id = value.Id,
                WalkSpeed = value.WalkSpeed,
                PatrolSpeed = value.PatrolSpeed,
                CollisionRadius = value.CollisionRadius,
                CollisionHeight = value.CollisionHeight
            };
        }

        // Loot entries keep their authored order: it decides the order of the rolls and
        // therefore the corpse slots.
        private static WorldActorLootProfileDefinition CompileLootProfile(
            WorldActorLootProfileAuthoringEntry value)
        {
            return new WorldActorLootProfileDefinition
            {
                Id = value.Id,
                Gold = value.Gold,
                Entries = value.Entries
                    .Select(entry => new WorldActorLootEntryDefinition
                    {
                        DefinitionId = entry.DefinitionId,
                        MinimumQuantity = entry.MinimumQuantity,
                        MaximumQuantity = entry.MaximumQuantity,
                        ChanceBasisPoints = entry.ChanceBasisPoints,
                        Rare = entry.Rare
                    })
                    .ToArray()
            };
        }

        private static string CombatProfileFingerprint(WorldActorCombatProfileDefinition value)
        {
            return Fingerprint(
                value.Id,
                value.MaximumHealth.ToString(CultureInfo.InvariantCulture),
                value.AttackStyle,
                value.AttackDamageType,
                value.MinimumDamage.ToString(CultureInfo.InvariantCulture),
                value.MaximumDamage.ToString(CultureInfo.InvariantCulture),
                Float(value.AttackIntervalSeconds),
                Float(value.AttackRange),
                string.Join(",", (value.Stats ?? Array.Empty<ItemStatValueEntry>()).Select(stat => stat == null
                    ? string.Empty
                    : stat.StatId + ":" + stat.Value.ToString(CultureInfo.InvariantCulture))));
        }

        private static string BrainProfileFingerprint(WorldActorBrainProfileDefinition value)
        {
            return Fingerprint(
                value.Id,
                value.Aggression,
                Float(value.DetectionRange),
                Float(value.LeashRange),
                Float(value.GiveUpSeconds));
        }

        private static string LocomotionProfileFingerprint(
            WorldActorLocomotionProfileDefinition value)
        {
            return Fingerprint(
                value.Id,
                Float(value.WalkSpeed),
                Float(value.PatrolSpeed),
                Float(value.CollisionRadius),
                Float(value.CollisionHeight));
        }

        private static string LootProfileFingerprint(WorldActorLootProfileDefinition value)
        {
            return Fingerprint(
                value.Id,
                value.Gold.ToString(CultureInfo.InvariantCulture),
                string.Join(",", value.Entries.Select(entry => string.Join(
                    ":",
                    entry.DefinitionId,
                    entry.MinimumQuantity.ToString(CultureInfo.InvariantCulture),
                    entry.MaximumQuantity.ToString(CultureInfo.InvariantCulture),
                    entry.ChanceBasisPoints.ToString(CultureInfo.InvariantCulture),
                    entry.Rare ? "1" : "0"))));
        }

        // Capabilities keep their authored order, which is the order of the right-click menu.
        private static WorldActorDefinition CompileActor(WorldActorAuthoringEntry value)
        {
            var capabilities = value.Capabilities
                .Select(capability => new WorldActorCapabilityDefinition
                {
                    Id = capability.Id,
                    Kind = capability.Kind,
                    ProfileId = capability.ProfileId ?? string.Empty
                })
                .ToArray();
            var bounds = CompileBounds(value.InteractionBounds);
            var collisionBounds = CompileBounds(value.CollisionBounds);
            return new WorldActorDefinition
            {
                Id = value.Id,
                Kind = value.Kind,
                FactionId = value.FactionId,
                Disposition = value.Disposition,
                PresentationArchetypeId = value.PresentationArchetypeId,
                DamagePolicy = value.DamagePolicy,
                Tags = value.Tags.OrderBy(tag => tag, StringComparer.Ordinal).ToArray(),
                InteractionBounds = bounds,
                CollisionBounds = collisionBounds,
                Capabilities = capabilities,
                ActivityProfileId = value.ActivityProfileId ?? string.Empty,
                RespawnProfileId = value.RespawnProfileId ?? string.Empty,
                CorpsePersistenceMode = value.CorpsePersistenceMode ?? string.Empty,
                CorpseLifetimeSeconds = value.CorpseLifetimeSeconds,
                Level = value.Level,
                ExperiencePercent = value.ExperiencePercent,
                CombatProfileId = value.CombatProfileId ?? string.Empty,
                BrainProfileId = value.BrainProfileId ?? string.Empty,
                LocomotionProfileId = value.LocomotionProfileId ?? string.Empty,
                LootProfileId = value.LootProfileId ?? string.Empty,
                KillCredit = value.KillCredit ?? string.Empty
            };
        }

        private static WorldActorBoundsDefinition CompileBounds(WorldActorBoundsAuthoringEntry value)
        {
            return new WorldActorBoundsDefinition
            {
                CenterX = value.CenterX,
                CenterY = value.CenterY,
                CenterZ = value.CenterZ,
                SizeX = value.SizeX,
                SizeY = value.SizeY,
                SizeZ = value.SizeZ
            };
        }

        // Covers the fingerprint of every capability, so a capability change changes the actor's.
        private static string ActorFingerprint(WorldActorDefinition value)
        {
            var bounds = value.InteractionBounds;
            var collision = value.CollisionBounds;
            var capabilityFingerprints = value.Capabilities
                .Where(capability => capability != null)
                .Select(CapabilityFingerprint);
            return Fingerprint(
                value.Id,
                value.Kind,
                value.FactionId,
                value.Disposition,
                value.PresentationArchetypeId,
                value.DamagePolicy,
                string.Join(",", value.Tags),
                Float(bounds.CenterX),
                Float(bounds.CenterY),
                Float(bounds.CenterZ),
                Float(bounds.SizeX),
                Float(bounds.SizeY),
                Float(bounds.SizeZ),
                Float(collision.CenterX),
                Float(collision.CenterY),
                Float(collision.CenterZ),
                Float(collision.SizeX),
                Float(collision.SizeY),
                Float(collision.SizeZ),
                value.ActivityProfileId,
                value.RespawnProfileId,
                value.CorpsePersistenceMode,
                Float(value.CorpseLifetimeSeconds),
                value.Level.ToString(CultureInfo.InvariantCulture),
                value.ExperiencePercent.ToString(CultureInfo.InvariantCulture),
                string.Join(",", capabilityFingerprints),
                value.CombatProfileId,
                value.BrainProfileId,
                value.LocomotionProfileId,
                value.LootProfileId,
                value.KillCredit);
        }

        private static WorldActorPatrolPathDefinition CompilePatrolPath(
            WorldActorPatrolPathAuthoringEntry value)
        {
            return new WorldActorPatrolPathDefinition
            {
                Id = value.Id,
                Points = value.Points.Select(point => new WorldActorPatrolPointDefinition
                {
                    X = point.X,
                    Y = point.Y,
                    Z = point.Z,
                    WaitSeconds = point.WaitSeconds
                }).ToArray()
            };
        }

        // A null point is reported by runtime validation, so the fingerprint skips it.
        private static string PatrolPathFingerprint(WorldActorPatrolPathDefinition value)
        {
            return Fingerprint(
                value.Id,
                string.Join(",", value.Points
                    .Where(point => point != null)
                    .Select(point => string.Join(
                        ":",
                        Float(point.X),
                        Float(point.Y),
                        Float(point.Z),
                        Float(point.WaitSeconds)))));
        }

        private static void CompilePoint(
            WorldActorSpawnPointAuthoringEntry point,
            ICollection<WorldActorSpawnSourceDefinition> sources,
            ICollection<WorldActorSpawnInstanceDefinition> instances)
        {
            var source = CreateSpawnSource(
                point.Id,
                WorldActorSpawnKindIds.Point,
                point.ActorId,
                1,
                point.PatrolPathId,
                point.X,
                point.Y,
                point.Z,
                point.X,
                point.Z,
                point.X,
                point.Z,
                point.YawDegrees,
                1,
                1,
                0f,
                0);
            sources.Add(source);
            instances.Add(CreateSpawnInstance(
                point.Id + ":0000",
                point.Id,
                point.ActorId,
                point.X,
                point.Y,
                point.Z,
                point.YawDegrees,
                point.PatrolPathId));
        }

        private static void CompileGroup(
            WorldActorSpawnGroupAuthoringEntry group,
            ICollection<WorldActorSpawnSourceDefinition> sources,
            ICollection<WorldActorSpawnInstanceDefinition> instances)
        {
            var count = group.Rows * group.Columns;
            var halfWidth = GroupHalfSize(group.Columns, group.Spacing);
            var halfDepth = GroupHalfSize(group.Rows, group.Spacing);
            sources.Add(CreateSpawnSource(
                group.Id,
                WorldActorSpawnKindIds.Group,
                group.ActorId,
                count,
                group.PatrolPathId,
                group.CenterX,
                group.CenterY,
                group.CenterZ,
                (float)(group.CenterX - halfWidth),
                (float)(group.CenterZ - halfDepth),
                (float)(group.CenterX + halfWidth),
                (float)(group.CenterZ + halfDepth),
                group.YawDegrees,
                group.Rows,
                group.Columns,
                group.Spacing,
                0));

            var instanceIndex = 0;
            for (var row = 0; row < group.Rows; row++)
            {
                for (var column = 0; column < group.Columns; column++)
                {
                    instances.Add(CreateSpawnInstance(
                        group.Id + ":" + instanceIndex.ToString("D4", CultureInfo.InvariantCulture),
                        group.Id,
                        group.ActorId,
                        GroupCoordinate(group.CenterX, column, group.Spacing, halfWidth),
                        group.CenterY,
                        GroupCoordinate(group.CenterZ, row, group.Spacing, halfDepth),
                        group.YawDegrees,
                        group.PatrolPathId));
                    instanceIndex++;
                }
            }
        }

        private static void CompileArea(
            WorldActorSpawnAreaAuthoringEntry area,
            ICollection<WorldActorSpawnSourceDefinition> sources,
            ICollection<WorldActorSpawnInstanceDefinition> instances)
        {
            sources.Add(CreateSpawnSource(
                area.Id,
                WorldActorSpawnKindIds.Area,
                area.ActorId,
                area.Count,
                area.PatrolPathId,
                AreaCenter(area.MinimumX, area.MaximumX),
                area.Y,
                AreaCenter(area.MinimumZ, area.MaximumZ),
                area.MinimumX,
                area.MinimumZ,
                area.MaximumX,
                area.MaximumZ,
                area.YawDegrees,
                0,
                0,
                0f,
                area.Seed));
            for (var index = 0; index < area.Count; index++)
            {
                var unitX = DeterministicUnit(area.Id, area.Seed, index, "x");
                var unitZ = DeterministicUnit(area.Id, area.Seed, index, "z");
                instances.Add(CreateSpawnInstance(
                    area.Id + ":" + index.ToString("D4", CultureInfo.InvariantCulture),
                    area.Id,
                    area.ActorId,
                    AreaCoordinate(area.MinimumX, area.MaximumX, unitX),
                    area.Y,
                    AreaCoordinate(area.MinimumZ, area.MaximumZ, unitZ),
                    area.YawDegrees,
                    area.PatrolPathId));
            }
        }

        private static WorldActorSpawnSourceDefinition CreateSpawnSource(
            string id,
            string kind,
            string actorId,
            int count,
            string patrolPathId,
            float originX,
            float originY,
            float originZ,
            float minimumX,
            float minimumZ,
            float maximumX,
            float maximumZ,
            float yaw,
            int rows,
            int columns,
            float spacing,
            int seed)
        {
            return new WorldActorSpawnSourceDefinition
            {
                Id = id,
                Kind = kind,
                ActorId = actorId,
                InstanceCount = count,
                PatrolPathId = patrolPathId ?? string.Empty,
                OriginX = originX,
                OriginY = originY,
                OriginZ = originZ,
                MinimumX = minimumX,
                MinimumZ = minimumZ,
                MaximumX = maximumX,
                MaximumZ = maximumZ,
                YawDegrees = yaw,
                Rows = rows,
                Columns = columns,
                Spacing = spacing,
                Seed = seed
            };
        }

        private static string SpawnSourceFingerprint(WorldActorSpawnSourceDefinition value)
        {
            return Fingerprint(
                value.Id,
                value.Kind,
                value.ActorId,
                value.InstanceCount.ToString(CultureInfo.InvariantCulture),
                value.PatrolPathId,
                Float(value.OriginX),
                Float(value.OriginY),
                Float(value.OriginZ),
                Float(value.MinimumX),
                Float(value.MinimumZ),
                Float(value.MaximumX),
                Float(value.MaximumZ),
                Float(value.YawDegrees),
                value.Rows.ToString(CultureInfo.InvariantCulture),
                value.Columns.ToString(CultureInfo.InvariantCulture),
                Float(value.Spacing),
                value.Seed.ToString(CultureInfo.InvariantCulture));
        }

        private static WorldActorSpawnInstanceDefinition CreateSpawnInstance(
            string id,
            string spawnId,
            string actorId,
            float x,
            float y,
            float z,
            float yaw,
            string patrolPathId)
        {
            return new WorldActorSpawnInstanceDefinition
            {
                Id = id,
                SpawnDefinitionId = spawnId,
                ActorId = actorId,
                X = x,
                Y = y,
                Z = z,
                YawDegrees = yaw,
                PatrolPathId = patrolPathId ?? string.Empty
            };
        }

        private static string SpawnInstanceFingerprint(WorldActorSpawnInstanceDefinition value)
        {
            return Fingerprint(
                value.Id,
                value.SpawnDefinitionId,
                value.ActorId,
                Float(value.X),
                Float(value.Y),
                Float(value.Z),
                Float(value.YawDegrees),
                value.PatrolPathId);
        }

        private static string ComputeCatalogRevision(WorldActorCatalogRuntimeDocument catalog)
        {
            return Fingerprint(
                catalog.FormatVersion.ToString(CultureInfo.InvariantCulture),
                catalog.CatalogId,
                Join(catalog.Factions.Select(value => value.StructuralFingerprint)),
                Join(catalog.PresentationArchetypes.Select(value => value.StructuralFingerprint)),
                Join(catalog.ActivityProfiles.Select(value => value.StructuralFingerprint)),
                Join(catalog.RespawnProfiles.Select(value => value.StructuralFingerprint)),
                Join(catalog.ResourceProfiles.Select(value => value.StructuralFingerprint)),
                Join(catalog.CombatProfiles.Select(value => value.StructuralFingerprint)),
                Join(catalog.BrainProfiles.Select(value => value.StructuralFingerprint)),
                Join(catalog.LocomotionProfiles.Select(value => value.StructuralFingerprint)),
                Join(catalog.LootProfiles.Select(value => value.StructuralFingerprint)),
                Join(catalog.Actors.Select(value => value.StructuralFingerprint)));
        }

        private static string ComputeSpawnRevision(WorldActorSpawnRuntimeDocument spawns)
        {
            return Fingerprint(
                spawns.FormatVersion.ToString(CultureInfo.InvariantCulture),
                spawns.CatalogId,
                spawns.WorldId,
                Join(spawns.SpawnSources.Select(value => value.StructuralFingerprint)),
                Join(spawns.SpawnInstances.Select(value => value.StructuralFingerprint)),
                Join(spawns.PatrolPaths.Select(value => value.StructuralFingerprint)));
        }

        private static string Join(IEnumerable<string> values)
        {
            return string.Join(",", values);
        }

        // Spawn placement shared by compilation and runtime validation. Every float step is
        // rounded to float on its own, because Mono keeps intermediates in double and the
        // Unity editor must place exactly what the .NET tools place.
        private static float GroupHalfSize(int count, float spacing)
        {
            return (float)((float)((count - 1) * spacing) * 0.5f);
        }

        private static float GroupCoordinate(float origin, int cell, float spacing, float halfSize)
        {
            return (float)((float)(origin + (float)(cell * spacing)) - halfSize);
        }

        private static float AreaCenter(float minimum, float maximum)
        {
            return (float)((float)(minimum + maximum) * 0.5f);
        }

        private static float AreaCoordinate(float minimum, float maximum, float unit)
        {
            return (float)(minimum + (float)((float)(maximum - minimum) * unit));
        }

        private static float DeterministicUnit(
            string id,
            int seed,
            int index,
            string axis)
        {
            var input = string.Join(
                "|",
                id,
                seed.ToString(CultureInfo.InvariantCulture),
                index.ToString(CultureInfo.InvariantCulture),
                axis);
            byte[] hash;
            using (var sha256 = SHA256.Create())
            {
                hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(input));
            }

            var value = (uint)hash[0]
                | ((uint)hash[1] << 8)
                | ((uint)hash[2] << 16)
                | ((uint)hash[3] << 24);
            return (float)((float)value / (float)uint.MaxValue);
        }

        private static HashSet<string> RequireCollection<T>(
            T[] values,
            string name,
            ICollection<string> errors)
        {
            if (values == null || values.Length == 0)
            {
                errors.Add(name + " must contain at least one entry.");
            }

            return new HashSet<string>(StringComparer.Ordinal);
        }

        private static void AddProblem(string problem, string path, ICollection<string> errors)
        {
            if (problem != null)
            {
                errors.Add(path + "." + problem);
            }
        }

        // Mob profiles may be empty collections, because a catalog without Mobs needs none.
        private static HashSet<string> RequireProfileCollection<T>(
            T[] values,
            string name,
            ICollection<string> errors)
        {
            if (values == null)
            {
                errors.Add(name + " is required.");
            }

            return new HashSet<string>(StringComparer.Ordinal);
        }

        private readonly struct MobProfileIds
        {
            public MobProfileIds(
                ISet<string> activity,
                ISet<string> respawn,
                ISet<string> combat,
                ISet<string> brain,
                ISet<string> locomotion,
                ISet<string> loot)
            {
                Activity = activity;
                Respawn = respawn;
                Combat = combat;
                Brain = brain;
                Locomotion = locomotion;
                Loot = loot;
            }

            public ISet<string> Activity { get; }

            public ISet<string> Respawn { get; }

            public ISet<string> Combat { get; }

            public ISet<string> Brain { get; }

            public ISet<string> Locomotion { get; }

            public ISet<string> Loot { get; }
        }

        private static void AddIdentifier(
            ISet<string> ids,
            string value,
            string path,
            ICollection<string> errors)
        {
            ValidateIdentifier(value, path, errors);
            if (!string.IsNullOrWhiteSpace(value) && !ids.Add(value))
            {
                errors.Add(path + " duplicates id '" + value + "'.");
            }
        }

        private static void ValidateReference(
            string value,
            IEnumerable<string> allowed,
            string path,
            ICollection<string> errors)
        {
            ValidateIdentifier(value, path, errors);
            if (!string.IsNullOrWhiteSpace(value)
                && !allowed.Contains(value, StringComparer.Ordinal))
            {
                errors.Add(path + " references missing id '" + value + "'.");
            }
        }

        private static void ValidateSupported(
            string value,
            ISet<string> allowed,
            string path,
            ICollection<string> errors)
        {
            ValidateIdentifier(value, path, errors);
            if (!string.IsNullOrWhiteSpace(value) && !allowed.Contains(value))
            {
                errors.Add(path + " has unsupported value '" + value + "'.");
            }
        }

        private static void ValidateIdentifier(
            string value,
            string path,
            ICollection<string> errors)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                errors.Add(path + " is required.");
                return;
            }

            if (value.Length > MaximumIdentifierLength || !string.Equals(value, value.Trim(), StringComparison.Ordinal))
            {
                errors.Add(path + " must be a trimmed identifier no longer than " + MaximumIdentifierLength + " characters.");
                return;
            }

            for (var index = 0; index < value.Length; index++)
            {
                var character = value[index];
                if ((character >= 'a' && character <= 'z')
                    || (character >= '0' && character <= '9')
                    || character == '.'
                    || character == '_'
                    || character == '-')
                {
                    continue;
                }

                errors.Add(path + " must contain only lower-case letters, numbers, '.', '_', or '-'.");
                return;
            }
        }

        private static void ValidateDisplayName(
            string value,
            string path,
            ICollection<string> errors)
        {
            if (string.IsNullOrWhiteSpace(value)
                || value.Length > MaximumDisplayNameLength
                || !string.Equals(value, value.Trim(), StringComparison.Ordinal))
            {
                errors.Add(path + " must be trimmed and between 1 and "
                    + MaximumDisplayNameLength + " characters.");
            }
        }

        private static void ValidateExamineText(
            string value,
            string path,
            ICollection<string> errors)
        {
            ValidatePlayerText(value, WorldActorTextRules.MaximumExamineTextLength, path, errors);
        }

        private static void ValidateMenuOption(
            string value,
            string path,
            ICollection<string> errors)
        {
            ValidatePlayerText(value, WorldActorTextRules.MaximumMenuOptionLength, path, errors);
        }

        // One trimmed line of text without control characters.
        private static void ValidatePlayerText(
            string value,
            int maximumLength,
            string path,
            ICollection<string> errors)
        {
            if (string.IsNullOrWhiteSpace(value)
                || value.Length > maximumLength
                || !string.Equals(value, value.Trim(), StringComparison.Ordinal)
                || value.Any(char.IsControl))
            {
                errors.Add(path + " must be one trimmed line of 1 to "
                    + maximumLength + " characters.");
            }
        }

        private static void ValidateOptionalEmpty(
            string value,
            string path,
            ICollection<string> errors)
        {
            if (!string.IsNullOrEmpty(value))
            {
                errors.Add(path + " must be empty.");
            }
        }

        private static void ValidateTransform(
            float x,
            float y,
            float z,
            string path,
            ICollection<string> errors)
        {
            ValidateCoordinate(x, path + ".x", errors);
            ValidateCoordinate(y, path + ".y", errors);
            ValidateCoordinate(z, path + ".z", errors);
        }

        private static void ValidateYaw(float yaw, string path, ICollection<string> errors)
        {
            if (!IsFinite(yaw) || yaw < -360f || yaw > 360f)
            {
                errors.Add(path + " must be finite and between -360 and 360 degrees.");
            }
        }

        private static void ValidateFinite(float value, string path, ICollection<string> errors)
        {
            if (!IsFinite(value))
            {
                errors.Add(path + " must be finite.");
            }
        }

        private static void ValidateCoordinate(
            float value,
            string path,
            ICollection<string> errors)
        {
            if (!IsSupportedCoordinate(value))
            {
                errors.Add(path + " must be finite and within the supported World bounds.");
            }
        }

        private static void ValidatePositiveFinite(
            float value,
            string path,
            ICollection<string> errors)
        {
            if (!IsFinite(value) || value <= 0f)
            {
                errors.Add(path + " must be finite and positive.");
            }
        }

        private static void ValidatePositiveFinite(
            float value,
            float maximum,
            string path,
            ICollection<string> errors)
        {
            if (!IsFinite(value) || value <= 0f || value > maximum)
            {
                errors.Add(path + " must be finite, positive, and within the supported bound.");
            }
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsSupportedCoordinate(float value)
        {
            return IsFinite(value)
                && value >= -MaximumWorldCoordinateMagnitude
                && value <= MaximumWorldCoordinateMagnitude;
        }

        private static string Float(float value)
        {
            var bits = unchecked((uint)BitConverter.ToInt32(BitConverter.GetBytes(value), 0));
            return bits.ToString("x8", CultureInfo.InvariantCulture);
        }

        private static string Fingerprint(params string[] values)
        {
            var bytes = Encoding.UTF8.GetBytes(string.Join("\n", values));
            return ComputeSha256Hex(bytes);
        }

        private static string ToHex(byte[] value)
        {
            var builder = new StringBuilder(value.Length * 2);
            for (var index = 0; index < value.Length; index++)
            {
                builder.Append(value[index].ToString("x2", CultureInfo.InvariantCulture));
            }

            return builder.ToString();
        }
    }
}
