using Mmorpg.Testing.Content;
using Mmorpg.Tools.WorldActorCompiler;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Combat;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Progression;

namespace Mmorpg.Shared.Tests;

public sealed class WorldActorCompilerTests
{
    public static TheoryData<string> CheckedInWorldIds => new(WorldActorTestData.CheckedInWorldIds());

    [Fact]
    public void FixtureCompilesToTheExpectedRuntime()
    {
        var runtime = WorldActorTestData.Compile();

        Assert.Equal(WorldActorDataFormat.Version, runtime.Catalog.FormatVersion);
        Assert.Equal(WorldActorDataFormat.Version, runtime.Spawns.FormatVersion);
        Assert.Equal("core", runtime.Catalog.CatalogId);
        Assert.Equal("core", runtime.Spawns.CatalogId);
        Assert.Equal(WorldActorTestData.FixtureWorldId, runtime.Spawns.WorldId);
        Assert.Equal(64, runtime.Catalog.Revision.Length);
        Assert.Equal(64, runtime.Spawns.Revision.Length);
        Assert.Equal(11, runtime.Catalog.Actors.Length);
        Assert.Equal(6, runtime.Spawns.SpawnInstances.Length);
    }

    [Fact]
    public void CheckedInActorCatalogMatchesItsGeneratedRuntime()
    {
        Assert.Equal(
            WorldActorJson.SerializeCatalogRuntime(WorldActorTestData.CompileCatalog()),
            NormalizeLineEndings(WorldActorTestData.CatalogRuntimeJson));
    }

    [Theory]
    [MemberData(nameof(CheckedInWorldIds))]
    public void CheckedInWorldAuthoringMatchesItsGeneratedRuntime(string worldId)
    {
        var runtime = WorldActorTestData.CompileWorld(worldId);

        Assert.Equal(worldId, runtime.Spawns.WorldId);
        Assert.NotEmpty(runtime.Spawns.SpawnInstances);
        Assert.Equal(
            WorldActorJson.SerializeSpawnRuntime(runtime.Spawns),
            NormalizeLineEndings(WorldActorTestData.SpawnRuntimeJsonFor(worldId)));
    }

    // The point of the split: a changed actor changes the one compiled catalog and no World file.
    [Fact]
    public void AnActorChangeChangesTheCatalogAndNoWorldSpawns()
    {
        var actors = WorldActorTestData.LoadActors();
        var before = CompileCheckedIn(actors, WorldActorTestData.LoadWorldSpawns);

        actors.Actors.Single(value => value.Id == "mob.feral_wolf").Level++;
        var after = CompileCheckedIn(actors, WorldActorTestData.LoadWorldSpawns);

        Assert.NotEqual(before.Catalog.Revision, after.Catalog.Revision);
        Assert.NotEmpty(before.Spawns);
        Assert.Equal(before.Spawns.Keys, after.Spawns.Keys);
        foreach (var worldId in before.Spawns.Keys)
        {
            Assert.Equal(
                WorldActorJson.SerializeSpawnRuntime(before.Spawns[worldId]),
                WorldActorJson.SerializeSpawnRuntime(after.Spawns[worldId]));
        }
    }

    [Fact]
    public void ASpawnChangeInOneWorldChangesOnlyThatWorld()
    {
        var actors = WorldActorTestData.LoadActors();
        var before = CompileCheckedIn(actors, WorldActorTestData.LoadWorldSpawns);
        var changedWorldId = before.Spawns.Keys.First();

        var after = CompileCheckedIn(actors, worldId =>
        {
            var spawns = WorldActorTestData.LoadWorldSpawns(worldId);
            if (worldId == changedWorldId)
            {
                spawns.SpawnPoints[0].YawDegrees = spawns.SpawnPoints[0].YawDegrees == 0f ? 90f : 0f;
            }

            return spawns;
        });

        Assert.True(before.Spawns.Count > 1);
        Assert.Equal(
            WorldActorJson.SerializeCatalogRuntime(before.Catalog),
            WorldActorJson.SerializeCatalogRuntime(after.Catalog));
        foreach (var worldId in before.Spawns.Keys)
        {
            var beforeJson = WorldActorJson.SerializeSpawnRuntime(before.Spawns[worldId]);
            var afterJson = WorldActorJson.SerializeSpawnRuntime(after.Spawns[worldId]);
            if (worldId == changedWorldId)
            {
                Assert.NotEqual(before.Spawns[worldId].Revision, after.Spawns[worldId].Revision);
                Assert.NotEqual(beforeJson, afterJson);
            }
            else
            {
                Assert.Equal(beforeJson, afterJson);
            }
        }
    }

    // The spawns compile against the catalog they place actors of.
    [Fact]
    public void SpawnsOfAnActorTheCatalogLacksDoNotCompile()
    {
        var catalog = WorldActorTestData.CompileCatalog();
        var spawns = WorldActorTestData.LoadSpawns();
        spawns.SpawnPoints[0].ActorId = "npc.missing";

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.CompileSpawns(catalog, spawns));

        Assert.Contains(
            "spawnPoints[0].actorId references missing id 'npc.missing'.",
            exception.Errors);
    }

    [Fact]
    public void DevelopmentWorldTwoPlacesEveryActorKind()
    {
        var runtime = WorldActorTestData.CompileWorld("development-world-2");

        Assert.Equal(11, runtime.Catalog.Actors.Length);
        Assert.Equal(37, runtime.Spawns.SpawnInstances.Length);
        Assert.Single(runtime.Spawns.SpawnInstances, value => value.ActorId == "mob.rabbit");
        var rabbit = runtime.Catalog.Actors.Single(value => value.Id == "mob.rabbit");
        Assert.Equal(WorldActorAggressionIds.Passive,
            runtime.Catalog.BrainProfiles.Single(value => value.Id == rabbit.BrainProfileId).Aggression);
        Assert.Single(runtime.Spawns.SpawnInstances, value => value.ActorId == "mob.scorpion");
        Assert.Single(runtime.Spawns.SpawnInstances, value => value.ActorId == "mob.reef_crab");
        var crab = runtime.Catalog.Actors.Single(value => value.Id == "mob.reef_crab");
        Assert.Equal("mob.defensive", crab.BrainProfileId);
        Assert.Equal("mob.reef_crab", crab.PresentationArchetypeId);
        Assert.Contains(runtime.Spawns.SpawnInstances, value => value.ActorId == "mob.feral_alpha");
        Assert.Equal(3, runtime.Spawns.SpawnInstances.Count(value => value.ActorId == "mob.grey_wolf"));
        Assert.Contains(runtime.Spawns.SpawnInstances, value => value.ActorId == "resource.iron_vein");
        Assert.Equal(4, runtime.Spawns.SpawnInstances.Count(value => value.ActorId == "resource.oak_tree"));
        Assert.Contains(runtime.Spawns.SpawnInstances, value => value.ActorId == "npc.outpost_sergeant");
    }

    [Fact]
    public void EquivalentAuthoringOrderProducesSameRevisionAndOutput()
    {
        var actors = WorldActorTestData.LoadActors();
        var spawns = WorldActorTestData.LoadSpawns();
        var expected = WorldActorCompiler.Compile(actors, spawns, WorldActorTestData.ItemCatalog);

        Array.Reverse(actors.Factions);
        Array.Reverse(actors.PresentationArchetypes);
        Array.Reverse(actors.ActivityProfiles);
        Array.Reverse(actors.RespawnProfiles);
        Array.Reverse(actors.ResourceProfiles);
        Array.Reverse(actors.CombatProfiles);
        Array.Reverse(actors.BrainProfiles);
        Array.Reverse(actors.LocomotionProfiles);
        Array.Reverse(actors.LootProfiles);
        Array.Reverse(actors.Actors);
        foreach (var actor in actors.Actors)
        {
            Array.Reverse(actor.Tags);
        }

        Array.Reverse(spawns.SpawnPoints);
        Array.Reverse(spawns.SpawnGroups);
        Array.Reverse(spawns.SpawnAreas);
        Array.Reverse(spawns.PatrolPaths);
        var reordered = WorldActorCompiler.Compile(actors, spawns, WorldActorTestData.ItemCatalog);

        Assert.Equal(expected.Catalog.Revision, reordered.Catalog.Revision);
        Assert.Equal(expected.Spawns.Revision, reordered.Spawns.Revision);
        Assert.Equal(
            WorldActorJson.SerializeCatalogRuntime(expected.Catalog),
            WorldActorJson.SerializeCatalogRuntime(reordered.Catalog));
        Assert.Equal(
            WorldActorJson.SerializeSpawnRuntime(expected.Spawns),
            WorldActorJson.SerializeSpawnRuntime(reordered.Spawns));
    }

    // The authored capability order is the right-click menu order, so it is content.
    [Fact]
    public void CapabilitiesKeepTheirAuthoredMenuOrder()
    {
        var actors = WorldActorTestData.LoadActors();
        var spawns = WorldActorTestData.LoadSpawns();
        var expected = WorldActorCompiler.Compile(actors, spawns, WorldActorTestData.ItemCatalog);
        var mira = expected.Catalog.Actors.Single(value => value.Id == "npc.city_services");

        // The capabilities keep the authored order, which is the order of the menu.
        Assert.Equal(
            actors.Actors.Single(value => value.Id == "npc.city_services").Capabilities.Select(value => value.Id),
            mira.Capabilities.Select(value => value.Id));
        Assert.Equal(
            ["Quests", "Talk-to", "Trade", "Bank", "Recover", "Insure", "Craft"],
            actors.Actors.Single(value => value.Id == "npc.city_services").Capabilities.Select(value => value.MenuOption));

        Array.Reverse(actors.Actors.Single(value => value.Id == "npc.city_services").Capabilities);
        var reordered = WorldActorCompiler.Compile(actors, spawns, WorldActorTestData.ItemCatalog);

        Assert.NotEqual(expected.Catalog.Revision, reordered.Catalog.Revision);
        Assert.Equal(
            mira.Capabilities.Select(value => value.Id).Reverse(),
            reordered.Catalog.Actors.Single(value => value.Id == "npc.city_services")
                .Capabilities.Select(value => value.Id));
        WorldActorCompiler.ValidateRuntime(reordered);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" A wolf.")]
    [InlineData("A wolf.\nIt howls.")]
    public void ExamineTextMustBeOneTrimmedLine(string? examineText)
    {
        var actors = WorldActorTestData.LoadActors();
        actors.Actors[0].ExamineText = examineText!;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog));

        Assert.Contains(exception.Errors, value => value.Contains("examineText", StringComparison.Ordinal));
    }

    [Fact]
    public void ExamineTextAndMenuOptionsHaveLengthLimits()
    {
        var actors = WorldActorTestData.LoadActors();
        var npc = actors.Actors.First(value => value.Capabilities.Length > 0);
        npc.ExamineText = new string('e', WorldActorTextRules.MaximumExamineTextLength);
        npc.Capabilities[0].MenuOption = new string('m', WorldActorTextRules.MaximumMenuOptionLength);
        _ = WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog);

        npc.ExamineText += "e";
        npc.Capabilities[0].MenuOption += "m";
        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog));

        Assert.Contains(exception.Errors, value => value.Contains("examineText", StringComparison.Ordinal));
        Assert.Contains(exception.Errors, value => value.Contains("menuOption", StringComparison.Ordinal));
    }

    [Fact]
    public void EveryCapabilityNeedsAMenuOption()
    {
        var actors = WorldActorTestData.LoadActors();
        actors.Actors.First(value => value.Capabilities.Length > 0).Capabilities[0].MenuOption = " ";

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog));

        Assert.Contains(exception.Errors, value => value.Contains("menuOption", StringComparison.Ordinal));
    }

    [Fact]
    public void InvalidTagsAndPopulationLimitsFailValidation()
    {
        var actors = WorldActorTestData.LoadActors();
        actors.Actors[0].Tags = ["wild", "wild"];
        actors.RespawnProfiles[0].PopulationLimit = 0;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog));

        Assert.Contains(exception.Errors, value => value.Contains("tags", StringComparison.Ordinal));
        Assert.Contains(
            exception.Errors,
            value => value.Contains("populationLimit", StringComparison.Ordinal));
    }

    [Fact]
    public void NpcComposesCapabilitiesWithoutActorSubclass()
    {
        var runtime = WorldActorTestData.Compile();
        var actor = runtime.Catalog.Actors.Single(value => value.Id == "npc.city_services");

        Assert.Equal(WorldActorKindIds.Npc, actor.Kind);
        Assert.Equal(7, actor.Capabilities.Length);
        Assert.Equal(WorldActorCapabilityKindIds.Quests, actor.Capabilities[0].Kind);
        Assert.Contains(actor.Capabilities, value => value.Kind == WorldActorCapabilityKindIds.Dialogue);
        Assert.Contains(actor.Capabilities, value => value.Kind == WorldActorCapabilityKindIds.Vendor);
        Assert.Contains(actor.Capabilities, value => value.Kind == WorldActorCapabilityKindIds.Quests);
        Assert.Contains(actor.Capabilities, value => value.Kind == WorldActorCapabilityKindIds.Crafting);
        Assert.All(runtime.Catalog.Actors, value => Assert.IsType<WorldActorDefinition>(value));
    }

    [Fact]
    public void MobCorpseLifetimeAndPersistenceAreContentControlledPerDefinition()
    {
        var runtime = WorldActorTestData.Compile();
        var normalMob = runtime.Catalog.Actors.Single(value => value.Id == "mob.feral_wolf");
        var bossMob = runtime.Catalog.Actors.Single(value => value.Id == "mob.feral_alpha");

        Assert.Equal(WorldActorCorpsePersistenceModeIds.Live, normalMob.CorpsePersistenceMode);
        Assert.Equal(120f, normalMob.CorpseLifetimeSeconds);
        Assert.Equal(WorldActorCorpsePersistenceModeIds.Durable, bossMob.CorpsePersistenceMode);
        Assert.Equal(600f, bossMob.CorpseLifetimeSeconds);
    }

    [Fact]
    public void MobLevelsAndAggressionAreContentControlledPerDefinition()
    {
        var runtime = WorldActorTestData.Compile();
        var brains = runtime.Catalog.BrainProfiles.ToDictionary(value => value.Id, StringComparer.Ordinal);

        Assert.Equal(2, runtime.Catalog.Actors.Single(value => value.Id == "mob.feral_wolf").Level);
        Assert.Equal(5, runtime.Catalog.Actors.Single(value => value.Id == "mob.feral_alpha").Level);
        var greyWolf = runtime.Catalog.Actors.Single(value => value.Id == "mob.grey_wolf");
        Assert.Equal(1, greyWolf.Level);
        Assert.Equal(WorldActorAggressionIds.Defensive, brains[greyWolf.BrainProfileId].Aggression);
        var scorpion = runtime.Catalog.Actors.Single(value => value.Id == "mob.scorpion");
        Assert.Equal(2, scorpion.Level);
        Assert.Equal(WorldActorAggressionIds.Aggressive, brains[scorpion.BrainProfileId].Aggression);
        Assert.All(
            runtime.Catalog.Actors.Where(value => value.Kind != WorldActorKindIds.Mob),
            value => Assert.Equal(0, value.Level));
    }

    [Fact]
    public void MobLevelOutsideItsBoundsAndNpcLevelFailValidation()
    {
        var actors = WorldActorTestData.LoadActors();
        actors.Actors.Single(value => value.Id == "mob.feral_wolf").Level = 0;
        actors.Actors.Single(value => value.Id == "mob.feral_alpha").Level =
            WorldActorCombatRules.MaximumLevel + 1;
        actors.Actors.Single(value => value.Id == "npc.city_guard").Level = 1;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog));

        Assert.Equal(
            2,
            exception.Errors.Count(value => value.Contains(".level must be between", StringComparison.Ordinal)));
        Assert.Contains(
            exception.Errors,
            value => value.Contains(".level must be zero for an NPC", StringComparison.Ordinal));
    }

    [Fact]
    public void MobExperiencePercentsAreContentControlledPerDefinition()
    {
        var runtime = WorldActorTestData.Compile();

        Assert.Equal(500, runtime.Catalog.Actors.Single(value => value.Id == "mob.feral_alpha").ExperiencePercent);
        Assert.Equal(
            ProgressionRulesFormat.DefaultMobExperiencePercent,
            runtime.Catalog.Actors.Single(value => value.Id == "mob.feral_wolf").ExperiencePercent);
        Assert.All(
            runtime.Catalog.Actors.Where(value => value.Kind != WorldActorKindIds.Mob),
            value => Assert.Equal(0, value.ExperiencePercent));
    }

    [Fact]
    public void MobExperiencePercentOutsideItsBoundsAndNpcExperiencePercentFailValidation()
    {
        var actors = WorldActorTestData.LoadActors();
        actors.Actors.Single(value => value.Id == "mob.feral_wolf").ExperiencePercent = -1;
        actors.Actors.Single(value => value.Id == "mob.feral_alpha").ExperiencePercent =
            ProgressionRulesFormat.MaximumMobExperiencePercent + 1;
        actors.Actors.Single(value => value.Id == "mob.grey_wolf").ExperiencePercent = 0;
        actors.Actors.Single(value => value.Id == "npc.city_guard").ExperiencePercent = 100;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog));

        Assert.Equal(
            2,
            exception.Errors.Count(value => value.Contains(".experiencePercent must be between", StringComparison.Ordinal)));
        Assert.Contains(
            exception.Errors,
            value => value.Contains(".experiencePercent must be zero for an NPC", StringComparison.Ordinal));
    }

    [Fact]
    public void AnExperiencePercentChangeChangesTheActorFingerprint()
    {
        var actors = WorldActorTestData.LoadActors();
        var before = WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog);

        actors.Actors.Single(value => value.Id == "mob.feral_wolf").ExperiencePercent++;
        var after = WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog);

        Assert.NotEqual(
            before.Catalog.Actors.Single(value => value.Id == "mob.feral_wolf").StructuralFingerprint,
            after.Catalog.Actors.Single(value => value.Id == "mob.feral_wolf").StructuralFingerprint);
        Assert.NotEqual(before.Catalog.Revision, after.Catalog.Revision);
    }

    [Fact]
    public void RuntimeValidationRejectsATamperedMobExperiencePercent()
    {
        var runtime = WorldActorTestData.Compile();
        runtime.Catalog.Actors.Single(value => value.Id == "mob.feral_wolf").ExperiencePercent = -1;
        runtime.Catalog.Actors.Single(value => value.Id == "npc.city_guard").ExperiencePercent = 100;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.ValidateRuntime(runtime));

        Assert.Contains(
            exception.Errors,
            value => value.Contains("has an invalid experience percent", StringComparison.Ordinal));
        Assert.Contains(
            exception.Errors,
            value => value.Contains("must not define an experience percent", StringComparison.Ordinal));
    }

    [Fact]
    public void RuntimeValidationRejectsATamperedMobLevel()
    {
        var runtime = WorldActorTestData.Compile();
        runtime.Catalog.Actors.Single(value => value.Id == "mob.feral_wolf").Level = 0;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.ValidateRuntime(runtime));

        Assert.Contains(
            exception.Errors,
            value => value.Contains("has an invalid level", StringComparison.Ordinal));
    }

    [Fact]
    public void MobsReferenceTheirCombatBrainLocomotionAndLootProfiles()
    {
        var runtime = WorldActorTestData.Compile();
        var wolf = runtime.Catalog.Actors.Single(value => value.Id == "mob.feral_wolf");
        var guard = runtime.Catalog.Actors.Single(value => value.Id == "npc.city_guard");
        var combat = runtime.Catalog.CombatProfiles.Single(value => value.Id == wolf.CombatProfileId);
        var brain = runtime.Catalog.BrainProfiles.Single(value => value.Id == wolf.BrainProfileId);
        var locomotion = runtime.Catalog.LocomotionProfiles.Single(value => value.Id == wolf.LocomotionProfileId);
        var loot = runtime.Catalog.LootProfiles.Single(value => value.Id == wolf.LootProfileId);

        Assert.Equal(
            (50, CombatStyleIds.Melee, DamageTypeIds.Normal, 4, 9, 1.8f, 1.5f),
            (combat.MaximumHealth, combat.AttackStyle, combat.AttackDamageType, combat.MinimumDamage,
                combat.MaximumDamage, combat.AttackIntervalSeconds, combat.AttackRange));
        Assert.Equal(
            (WorldActorAggressionIds.Aggressive, 8f, 30f, 10f),
            (brain.Aggression, brain.DetectionRange, brain.LeashRange, brain.GiveUpSeconds));
        Assert.Equal(4.5f, locomotion.WalkSpeed);
        Assert.Equal(
            ["material.wolf_pelt", "ammunition.bronze_arrow"],
            loot.Entries.Select(entry => entry.DefinitionId));
        Assert.Equal(
            (string.Empty, string.Empty, string.Empty, string.Empty),
            (guard.CombatProfileId, guard.BrainProfileId, guard.LocomotionProfileId, guard.LootProfileId));
    }

    [Theory]
    [InlineData("combat-health", "combatProfiles[0].maximumHealth")]
    [InlineData("combat-style", "combatProfiles[0].attackStyle")]
    [InlineData("combat-damage-type", "combatProfiles[0].attackDamageType")]
    [InlineData("combat-damage", "combatProfiles[0].minimumDamage and maximumDamage")]
    [InlineData("combat-interval", "combatProfiles[0].attackIntervalSeconds")]
    [InlineData("combat-range", "combatProfiles[0].attackRange")]
    [InlineData("brain-aggression", "brainProfiles[0].aggression")]
    [InlineData("brain-detection", "brainProfiles[0].detectionRange")]
    [InlineData("brain-leash", "brainProfiles[0].leashRange")]
    [InlineData("brain-give-up", "brainProfiles[0].giveUpSeconds")]
    [InlineData("locomotion-speed", "locomotionProfiles[0].walkSpeed")]
    [InlineData("locomotion-patrol", "locomotionProfiles[0].patrolSpeed")]
    [InlineData("locomotion-clearance", "locomotionProfiles[0].collisionHeight")]
    [InlineData("locomotion-height", "locomotionProfiles[0].collisionHeight")]
    [InlineData("loot-gold", "lootProfiles[0].gold")]
    [InlineData("loot-empty", "lootProfiles[0].entries must contain")]
    [InlineData("loot-chance", "lootProfiles[0].entries[0].chanceBasisPoints")]
    [InlineData("loot-quantity", "lootProfiles[0].entries[0].minimumQuantity and maximumQuantity")]
    [InlineData("loot-duplicate", "lootProfiles[0].entries[1].definitionId duplicates id")]
    [InlineData("mob-without-combat", ".combatProfileId is required")]
    [InlineData("mob-unknown-loot", ".lootProfileId references missing id")]
    [InlineData("npc-with-brain", ".brainProfileId must be empty")]
    [InlineData("missing-combat-profiles", "combatProfiles is required")]
    public void InvalidMobProfilesFailValidation(string mutation, string expectedError)
    {
        var actors = WorldActorTestData.LoadActors();
        var wolf = actors.Actors.Single(value => value.Id == "mob.feral_wolf");
        var guard = actors.Actors.Single(value => value.Id == "npc.city_guard");
        var combat = actors.CombatProfiles[0];
        var brain = actors.BrainProfiles[0];
        var locomotion = actors.LocomotionProfiles[0];
        var loot = actors.LootProfiles[0];
        switch (mutation)
        {
            case "combat-health":
                combat.MaximumHealth = 0;
                break;
            case "combat-style":
                combat.AttackStyle = "siege";
                break;
            case "combat-damage-type":
                combat.AttackDamageType = "lightning";
                break;
            case "combat-damage":
                combat.MinimumDamage = combat.MaximumDamage + 1;
                break;
            case "combat-interval":
                combat.AttackIntervalSeconds = 0.1f;
                break;
            case "combat-range":
                combat.AttackRange = 0f;
                break;
            case "brain-aggression":
                brain.Aggression = "curious";
                break;
            case "brain-detection":
                brain.DetectionRange = 0f;
                break;
            case "brain-leash":
                brain.LeashRange = brain.DetectionRange;
                break;
            case "brain-give-up":
                brain.GiveUpSeconds = 0f;
                break;
            case "locomotion-speed":
                locomotion.WalkSpeed = float.NaN;
                break;
            case "locomotion-patrol":
                locomotion.PatrolSpeed = locomotion.WalkSpeed + 0.5f;
                break;
            case "locomotion-clearance":
                locomotion.CollisionHeight = (locomotion.CollisionRadius * 2f) + WorldActorCombatRules.MobClearanceMargin;
                break;
            case "locomotion-height":
                locomotion.CollisionHeight = locomotion.CollisionRadius * 2f;
                break;
            case "loot-gold":
                loot.Gold = -1;
                break;
            case "loot-empty":
                loot.Entries = [];
                break;
            case "loot-chance":
                loot.Entries[0].ChanceBasisPoints = 0;
                break;
            case "loot-quantity":
                loot.Entries[0].MinimumQuantity = 0;
                break;
            case "loot-duplicate":
                loot.Entries[1].DefinitionId = loot.Entries[0].DefinitionId;
                break;
            case "mob-without-combat":
                wolf.CombatProfileId = string.Empty;
                break;
            case "mob-unknown-loot":
                wolf.LootProfileId = "mob.missing";
                break;
            case "npc-with-brain":
                guard.BrainProfileId = brain.Id;
                break;
            case "missing-combat-profiles":
                actors.CombatProfiles = null;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog));

        Assert.Contains(
            exception.Errors,
            value => value.Contains(expectedError, StringComparison.Ordinal));
    }

    [Fact]
    public void MobWithoutLootProfileCompiles()
    {
        var actors = WorldActorTestData.LoadActors();
        actors.Actors.Single(value => value.Id == "mob.feral_wolf").LootProfileId = string.Empty;

        var runtime = WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog);

        Assert.Empty(runtime.Catalog.Actors.Single(value => value.Id == "mob.feral_wolf").LootProfileId);
    }

    // The combat profile at index 0 is the Feral Alpha's: 240 health, 7-12 damage.
    [Theory]
    [InlineData("stat-health", "combatProfiles[0].stats[0].statId must be one of critical_chance, armor, magic_defense, penetration, block_chance, dodge_chance.")]
    [InlineData("stat-mana", "combatProfiles[0].stats[0].statId must be one of critical_chance, armor, magic_defense, penetration, block_chance, dodge_chance.")]
    [InlineData("stat-power", "combatProfiles[0].stats[0].statId must be one of critical_chance, armor, magic_defense, penetration, block_chance, dodge_chance.")]
    [InlineData("stat-unknown", "combatProfiles[0].stats[0].statId must be one of critical_chance, armor, magic_defense, penetration, block_chance, dodge_chance.")]
    [InlineData("stat-duplicate", "combatProfiles[0].stats contains duplicate stat 'armor'.")]
    [InlineData("stat-null", "combatProfiles[0].stats[0] must not be null.")]
    [InlineData("stat-zero", "combatProfiles[0].stats[1].value must be between 1 and 1000000.")]
    [InlineData("stat-negative", "combatProfiles[0].stats[0].value must be between 1 and 1000000.")]
    [InlineData("stat-too-large", "combatProfiles[0].stats[0].value must be between 1 and 1000000.")]
    [InlineData("chance-above-100", "combatProfiles[0].stats[0].value must be at most 100 for a chance.")]
    [InlineData("stats-missing", "combatProfiles[0].stats is required.")]
    [InlineData("multiplier-missing", "combatProfiles[0].statMultiplierPercent must be between 1 and 10000.")]
    [InlineData("multiplier-too-large", "combatProfiles[0].statMultiplierPercent must be between 1 and 10000.")]
    [InlineData("product-health", "combatProfiles[0].maximumHealth times statMultiplierPercent must be at most 1000000.")]
    [InlineData("product-damage", "combatProfiles[0].maximumDamage times statMultiplierPercent must be between 1 and 100000.")]
    [InlineData("product-damage-zero", "combatProfiles[0].maximumDamage times statMultiplierPercent must be between 1 and 100000.")]
    [InlineData("product-stat", "combatProfiles[0].stats[1].value times statMultiplierPercent must be between 1 and 1000000.")]
    [InlineData("product-stat-zero", "combatProfiles[0].stats[0].value times statMultiplierPercent must be between 1 and 1000000.")]
    public void InvalidCombatProfileStatsFailValidation(string mutation, string expectedError)
    {
        var actors = WorldActorTestData.LoadActors();
        var combat = actors.CombatProfiles[0];
        Assert.Equal("mob.feral_alpha", combat.Id);
        switch (mutation)
        {
            case "stat-health":
                combat.Stats = Stats((GearStatIds.Health, 5));
                break;
            case "stat-mana":
                combat.Stats = Stats((GearStatIds.Mana, 5));
                break;
            case "stat-power":
                combat.Stats = Stats((GearStatIds.MeleePower, 5));
                break;
            case "stat-unknown":
                combat.Stats = Stats(("strength", 5));
                break;
            case "stat-duplicate":
                combat.Stats = Stats((GearStatIds.Armor, 1), (GearStatIds.Armor, 2));
                break;
            case "stat-null":
                combat.Stats = [null!];
                break;
            case "stat-zero":
                combat.Stats = Stats((GearStatIds.Armor, 1), (GearStatIds.Penetration, 0));
                break;
            case "stat-negative":
                combat.Stats = Stats((GearStatIds.Armor, -1));
                break;
            case "stat-too-large":
                combat.Stats = Stats((GearStatIds.MagicDefense, 1_000_001));
                break;
            case "chance-above-100":
                combat.Stats = Stats((GearStatIds.DodgeChance, 101));
                break;
            case "stats-missing":
                combat.Stats = null;
                break;
            case "multiplier-missing":
                combat.StatMultiplierPercent = 0;
                break;
            case "multiplier-too-large":
                combat.StatMultiplierPercent = 10_001;
                break;
            case "product-health":
                combat.MaximumHealth = 1_000_000;
                combat.StatMultiplierPercent = 101;
                break;
            case "product-damage":
                combat.MaximumDamage = 100_000;
                combat.StatMultiplierPercent = 101;
                break;
            case "product-damage-zero":
                combat.MinimumDamage = 0;
                combat.MaximumDamage = 1;
                combat.StatMultiplierPercent = 49;
                break;
            case "product-stat":
                combat.Stats = Stats((GearStatIds.DodgeChance, 100), (GearStatIds.Armor, 1_000_000));
                combat.StatMultiplierPercent = 101;
                break;
            case "product-stat-zero":
                combat.Stats = Stats((GearStatIds.Penetration, 1));
                combat.StatMultiplierPercent = 49;
                combat.MaximumDamage = 100;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog));

        Assert.Contains(expectedError, exception.Errors);
    }

    // A combat profile in content/actors/catalog.json without the two fields reads as no stats
    // and multiplier 0, which validation refuses.
    [Fact]
    public void ACombatProfileWithoutStatsOrMultiplierIsRefused()
    {
        var json = NormalizeLineEndings(WorldActorTestData.ActorCatalogJson);
        const string Fields = ",\n            \"stats\": [],\n            \"statMultiplierPercent\": 100";
        Assert.Contains(Fields, json, StringComparison.Ordinal);
        var header = WorldActorJson.DeserializeCatalog(json.Replace(Fields, string.Empty, StringComparison.Ordinal));
        var actors = WorldActorTestData.LoadActors();
        actors.CombatProfiles = header.CombatProfiles;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog));

        Assert.Contains("combatProfiles[0].stats is required.", exception.Errors);
        Assert.Contains("combatProfiles[0].statMultiplierPercent must be between 1 and 10000.", exception.Errors);
        Assert.Contains("combatProfiles[1].stats is required.", exception.Errors);
    }

    // The highest values pass: a chance of 100 and every stat at the largest value.
    [Fact]
    public void ACombatProfileWithEveryStatAtItsHighestValueCompiles()
    {
        var actors = WorldActorTestData.LoadActors();
        actors.CombatProfiles[0].Stats = Stats(
            (GearStatIds.DodgeChance, 100),
            (GearStatIds.Armor, 1_000_000),
            (GearStatIds.CriticalChance, 100),
            (GearStatIds.Penetration, 1),
            (GearStatIds.BlockChance, 1),
            (GearStatIds.MagicDefense, 1));
        actors.CombatProfiles[0].StatMultiplierPercent = 100;

        var profile = WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog).CombatProfiles.Single(value => value.Id == "mob.feral_alpha");

        Assert.Equal(6, profile.Stats.Length);
    }

    // 250 % makes the Feral Wolf's 50 health 125 and its 4-9 damage 10-23 (22.5 rounds away from
    // zero); Armor, Magic Defense, and Penetration scale the same way, the chances, the attack
    // interval, and the range stay. The compiled stats follow the order of the stat catalog.
    [Fact]
    public void TheStatMultiplierScalesTheValuesWhenTheCatalogCompiles()
    {
        var actors = WorldActorTestData.LoadActors();
        var authored = actors.CombatProfiles.Single(value => value.Id == "mob.feral_wolf");
        authored.StatMultiplierPercent = 250;
        authored.Stats = Stats(
            (GearStatIds.DodgeChance, 5),
            (GearStatIds.BlockChance, 4),
            (GearStatIds.Penetration, 1),
            (GearStatIds.MagicDefense, 2),
            (GearStatIds.Armor, 3),
            (GearStatIds.CriticalChance, 7));

        var profile = WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog).CombatProfiles.Single(value => value.Id == "mob.feral_wolf");

        Assert.Equal(
            (125, 10, 23, 1.8f, 1.5f),
            (profile.MaximumHealth, profile.MinimumDamage, profile.MaximumDamage, profile.AttackIntervalSeconds, profile.AttackRange));
        Assert.Equal(
            [
                (GearStatIds.CriticalChance, 7),
                (GearStatIds.Armor, 8),
                (GearStatIds.MagicDefense, 5),
                (GearStatIds.Penetration, 3),
                (GearStatIds.BlockChance, 4),
                (GearStatIds.DodgeChance, 5)
            ],
            profile.Stats.Select(stat => (stat.StatId, stat.Value)));
    }

    // 90 % weakens the wolf: 45 health and 4-8 damage (3.6 and 8.1 round to the nearest), and 1 %
    // still leaves a health of 1.
    [Theory]
    [InlineData(90, 50, 4, 9, 45, 4, 8)]
    [InlineData(150, 50, 3, 7, 75, 5, 11)]
    [InlineData(1, 1, 0, 100, 1, 0, 1)]
    [InlineData(1, 149, 0, 150, 1, 0, 2)]
    [InlineData(100, 50, 4, 9, 50, 4, 9)]
    [InlineData(10_000, 100, 100, 1000, 10_000, 10_000, 100_000)]
    public void TheMultiplierRoundsHalvesAwayFromZeroAndKeepsOneHealth(
        int percent,
        int health,
        int minimumDamage,
        int maximumDamage,
        int expectedHealth,
        int expectedMinimum,
        int expectedMaximum)
    {
        var actors = WorldActorTestData.LoadActors();
        var authored = actors.CombatProfiles.Single(value => value.Id == "mob.feral_wolf");
        (authored.StatMultiplierPercent, authored.MaximumHealth, authored.MinimumDamage, authored.MaximumDamage) =
            (percent, health, minimumDamage, maximumDamage);

        var profile = WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog).CombatProfiles.Single(value => value.Id == "mob.feral_wolf");

        Assert.Equal(
            (expectedHealth, expectedMinimum, expectedMaximum),
            (profile.MaximumHealth, profile.MinimumDamage, profile.MaximumDamage));
    }

    // Each compiled stat's id and value is part of the profile's fingerprint and of the catalog
    // revision, and so is every value that the multiplier changes.
    [Theory]
    [InlineData("add-stat")]
    [InlineData("stat-value")]
    [InlineData("stat-id")]
    [InlineData("multiplier")]
    public void TheStatsAndTheMultiplierChangeTheFingerprintAndTheRevision(string mutation)
    {
        var before = CompileWolfStats(100, (GearStatIds.Armor, 4));
        var after = mutation switch
        {
            "add-stat" => CompileWolfStats(100, (GearStatIds.Armor, 4), (GearStatIds.DodgeChance, 1)),
            "stat-value" => CompileWolfStats(100, (GearStatIds.Armor, 5)),
            "stat-id" => CompileWolfStats(100, (GearStatIds.MagicDefense, 4)),
            "multiplier" => CompileWolfStats(110, (GearStatIds.Armor, 4)),
            _ => throw new ArgumentOutOfRangeException(nameof(mutation))
        };

        Assert.NotEqual(Wolf(before).StructuralFingerprint, Wolf(after).StructuralFingerprint);
        Assert.NotEqual(before.Revision, after.Revision);
    }

    [Fact]
    public void RuntimeValidationRejectsTamperedCombatProfileStats()
    {
        var unordered = CompileWolfStats(100, (GearStatIds.Armor, 4), (GearStatIds.DodgeChance, 1));
        Array.Reverse(Wolf(unordered).Stats);
        WorldActorCompiler.StampCatalog(unordered);
        var health = CompileWolfStats(100, (GearStatIds.Armor, 4));
        Wolf(health).Stats[0].StatId = GearStatIds.Health;
        WorldActorCompiler.StampCatalog(health);
        var chance = CompileWolfStats(100, (GearStatIds.DodgeChance, 4));
        Wolf(chance).Stats[0].Value = 101;
        WorldActorCompiler.StampCatalog(chance);
        var unstamped = CompileWolfStats(100, (GearStatIds.Armor, 4));
        Wolf(unstamped).Stats[0].Value++;

        Assert.Contains(
            "runtime combat profile mob.feral_wolf is invalid: stats must name each stat once, in the order of the stat catalog.",
            Assert.Throws<WorldActorValidationException>(() => WorldActorCompiler.ValidateRuntime(unordered)).Errors);
        Assert.Contains(
            "runtime combat profile mob.feral_wolf is invalid: stats may only name critical_chance, armor, magic_defense, penetration, block_chance, dodge_chance.",
            Assert.Throws<WorldActorValidationException>(() => WorldActorCompiler.ValidateRuntime(health)).Errors);
        Assert.Contains(
            "runtime combat profile mob.feral_wolf is invalid: stat dodge_chance value must be at most 100 for a chance.",
            Assert.Throws<WorldActorValidationException>(() => WorldActorCompiler.ValidateRuntime(chance)).Errors);
        Assert.Contains(
            Assert.Throws<WorldActorValidationException>(() => WorldActorCompiler.ValidateRuntime(unstamped)).Errors,
            value => value.Contains("runtime combat profile mob.feral_wolf", StringComparison.Ordinal));
    }

    // A chance stays within the highest value of the stat catalog: Critical Chance 40, Block
    // Chance 30, and Dodge Chance 10. The highest value itself passes.
    [Theory]
    [InlineData(GearStatIds.CriticalChance, 40, null)]
    [InlineData(GearStatIds.CriticalChance, 41, "combat profile mob.feral_wolf stat 'critical_chance' is 41, above the highest value 40 of the stat catalog.")]
    [InlineData(GearStatIds.BlockChance, 30, null)]
    [InlineData(GearStatIds.BlockChance, 31, "combat profile mob.feral_wolf stat 'block_chance' is 31, above the highest value 30 of the stat catalog.")]
    [InlineData(GearStatIds.DodgeChance, 10, null)]
    [InlineData(GearStatIds.DodgeChance, 11, "combat profile mob.feral_wolf stat 'dodge_chance' is 11, above the highest value 10 of the stat catalog.")]
    [InlineData(GearStatIds.Armor, 1_000_000, null)]
    public void AMobsChanceStaysWithinTheHighestValueOfTheStatCatalog(string statId, int value, string? expectedError)
    {
        var catalog = CompileWolfStats(100, (statId, value));
        var items = ItemCatalogTestData.Compile();

        if (expectedError == null)
        {
            WorldActorItemReferences.Validate(catalog, items);
            return;
        }

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorItemReferences.Validate(catalog, items));
        Assert.Equal([expectedError], exception.Errors);
    }

    // Weights health 50 and damage 50 split Power 180 evenly: T = 180 + 50 base health, and the
    // factor (20 + 6) / 20 = 1.3 makes each side 230 / 1.3 = 176.9, which gives 177 health and
    // 8.85 damage per second, a hit of 17.69 every 2 s, and 11-25 with the spread 40 %. Its Power
    // is 1.3 x sqrt(177 x 180) - 50 = 182.0 after the rounding.
    [Fact]
    public void ABalancedPowerGivesBothSidesTheSameValue()
    {
        var profile = CompileWolfPower(180, 40, 2f, 100, ("health", 50), ("damage", 50));

        Assert.Equal((177, 11, 25), (profile.MaximumHealth, profile.MinimumDamage, profile.MaximumDamage));
        Assert.Empty(profile.Stats);
        Assert.Equal(1820, PowerOf(profile, WorldActorTestData.ItemCatalog));
        AssertNearPower(180, PowerOf(profile, WorldActorTestData.ItemCatalog));
    }

    // With a weapon damage value equal to P the factor is 2, and the Power writes the values of
    // 2 x sqrt(D x O) - B: each side 115, so 115 health and 7-16, at exactly Power 180.
    [Fact]
    public void AWeaponDamageValueEqualToThePowerWritesTheValuesOfTheFactorTwo()
    {
        var items = ItemCatalogTestData.Compile();
        items.StatRules.WeaponDamageGearPowerValueHundredths = 2000;
        var actors = WorldActorTestData.LoadActors();
        WritePower(Wolf(actors), 180, 40, 2f, ("health", 50), ("damage", 50));

        var profile = Wolf(WorldActorCompiler.CompileCatalog(actors, items));

        Assert.Equal((115, 7, 16), (profile.MaximumHealth, profile.MinimumDamage, profile.MaximumDamage));
        Assert.Equal(1800, PowerOf(profile, items));
    }

    // Lopsided weights change how the Mob feels and keep its Power, apart from the rounding of
    // whole values. Power 600 with WD 80 and WO 20 gives each weight point 650 / (1.3 x 40) =
    // 12.5 Gear Power: 875 health, Armor 125 / 2 = 62.5 rounds to 63, Critical Chance
    // 62.5 / 3 to 21, and the damage 187.5 / 20 = 9.38 per second, a hit of 22.5 every 2.4 s,
    // to 16-29.
    [Fact]
    public void ALopsidedPowerOfDefenseKeepsItsPower()
    {
        var profile = CompileWolfPower(
            600,
            30,
            2.4f,
            100,
            ("health", 70),
            ("damage", 15),
            (GearStatIds.Armor, 10),
            (GearStatIds.CriticalChance, 5));

        Assert.Equal((875, 16, 29), (profile.MaximumHealth, profile.MinimumDamage, profile.MaximumDamage));
        Assert.Equal(
            [(GearStatIds.CriticalChance, 21), (GearStatIds.Armor, 63)],
            profile.Stats.Select(stat => (stat.StatId, stat.Value)));
        Assert.Equal(6010, PowerOf(profile, WorldActorTestData.ItemCatalog));
        AssertNearPower(600, PowerOf(profile, WorldActorTestData.ItemCatalog));
    }

    // A glass cannon: Power 1000 with WD 3 and WO 12 gives each weight point 1050 / (1.3 x 6) =
    // 134.62 Gear Power, so 135 health, Magic Defense 135, Penetration 202, and 1211.5 Gear Power
    // of damage, 60.58 per second, a hit of 181.73 every 3 s, 136-227 with the spread 25 %.
    [Fact]
    public void ALopsidedPowerOfOffenseKeepsItsPower()
    {
        var profile = CompileWolfPower(
            1000,
            25,
            3f,
            100,
            ("health", 1),
            ("damage", 9),
            (GearStatIds.Penetration, 3),
            (GearStatIds.MagicDefense, 2));

        Assert.Equal((135, 136, 227), (profile.MaximumHealth, profile.MinimumDamage, profile.MaximumDamage));
        Assert.Equal(
            [(GearStatIds.MagicDefense, 135), (GearStatIds.Penetration, 202)],
            profile.Stats.Select(stat => (stat.StatId, stat.Value)));
        Assert.Equal(10010, PowerOf(profile, WorldActorTestData.ItemCatalog));
        AssertNearPower(1000, PowerOf(profile, WorldActorTestData.ItemCatalog));
    }

    // A stat part gets its share as stat points: Armor 10 of the weights 50, 40, and 10 of
    // Power 300 is worth 350 x 10 / (1.3 x sqrt(60 x 40)) = 55.0 Gear Power, 27 points at 2 each.
    [Fact]
    public void AStatPartGetsItsShareAsStatPoints()
    {
        var profile = CompileWolfPower(300, 20, 2f, 100, ("health", 50), ("damage", 40), (GearStatIds.Armor, 10));

        Assert.Equal((275, 18, 26), (profile.MaximumHealth, profile.MinimumDamage, profile.MaximumDamage));
        Assert.Equal([(GearStatIds.Armor, 27)], profile.Stats.Select(stat => (stat.StatId, stat.Value)));
        Assert.Equal(2998, PowerOf(profile, WorldActorTestData.ItemCatalog));
        AssertNearPower(300, PowerOf(profile, WorldActorTestData.ItemCatalog));
    }

    // The average hit of 17.69 stays, and the spread sets the range around it. The whole numbers
    // move the Power a little: 18-18 and 11-25 are a little more damage than 17.69 on average,
    // and 0-35 a little less.
    [Theory]
    [InlineData(0, 18, 18, 1820)]
    [InlineData(40, 11, 25, 1820)]
    [InlineData(100, 0, 35, 1788)]
    public void TheDamageSpreadSetsTheRangeAroundTheAverageHit(int spreadPercent, int minimum, int maximum, long powerTenths)
    {
        var profile = CompileWolfPower(180, spreadPercent, 2f, 100, ("health", 50), ("damage", 50));

        Assert.Equal((minimum, maximum), (profile.MinimumDamage, profile.MaximumDamage));
        Assert.Equal(powerTenths, PowerOf(profile, WorldActorTestData.ItemCatalog));
        AssertNearPower(180, PowerOf(profile, WorldActorTestData.ItemCatalog));
    }

    // The multiplier scales the values that the Power gives, as it scales written values: 250 %
    // makes 177 health and 11-25 into 443 and 28-63.
    [Fact]
    public void TheMultiplierScalesTheValuesThatThePowerGives()
    {
        var profile = CompileWolfPower(180, 40, 2f, 250, ("health", 50), ("damage", 50));

        Assert.Equal((443, 28, 63), (profile.MaximumHealth, profile.MinimumDamage, profile.MaximumDamage));
        Assert.Equal(5336, PowerOf(profile, WorldActorTestData.ItemCatalog));
    }

    // The content tools compile one profile on its own: the values the catalog compiles it to,
    // written with values or from a Power, and its problems named as the first profile.
    [Fact]
    public void OneCombatProfileCompilesOnItsOwnAsTheCatalogCompilesIt()
    {
        var actors = WorldActorTestData.LoadActors();
        WritePower(Wolf(actors), 180, 40, 2f, ("health", 50), ("damage", 50), (GearStatIds.Armor, 10));
        Wolf(actors).StatMultiplierPercent = 250;
        var catalog = WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog);

        foreach (var authored in actors.CombatProfiles)
        {
            var single = WorldActorCompiler.CompileSingleCombatProfile(authored, WorldActorTestData.ItemCatalog);
            var compiled = catalog.CombatProfiles.Single(value => value.Id == authored.Id);
            Assert.Equal(
                (compiled.MaximumHealth, compiled.MinimumDamage, compiled.MaximumDamage, compiled.AttackIntervalSeconds, compiled.AttackRange),
                (single.MaximumHealth, single.MinimumDamage, single.MaximumDamage, single.AttackIntervalSeconds, single.AttackRange));
            Assert.Equal(
                compiled.Stats.Select(stat => (stat.StatId, stat.Value)),
                single.Stats.Select(stat => (stat.StatId, stat.Value)));
            Assert.Equal(PowerOf(compiled, WorldActorTestData.ItemCatalog), PowerOf(single, WorldActorTestData.ItemCatalog));
        }

        Wolf(actors).StatMultiplierPercent = 0;
        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.CompileSingleCombatProfile(Wolf(actors), WorldActorTestData.ItemCatalog));
        Assert.Contains("combatProfiles[0].statMultiplierPercent must be between 1 and 10000.", exception.Errors);
    }

    // The compiled profile holds the values alone: the same as the profile written with them,
    // with the same fingerprint and catalog revision, and no power in the compiled catalog.
    [Fact]
    public void AProfileWrittenFromAPowerCompilesToItsValuesOnly()
    {
        var fromPower = WorldActorTestData.LoadActors();
        WritePower(Wolf(fromPower), 300, 20, 2f, ("health", 50), ("damage", 40), (GearStatIds.Armor, 10));
        var fromValues = WorldActorTestData.LoadActors();
        var wolf = Wolf(fromValues);
        (wolf.MaximumHealth, wolf.MinimumDamage, wolf.MaximumDamage, wolf.AttackIntervalSeconds) = (275, 18, 26, 2f);
        wolf.Stats = Stats((GearStatIds.Armor, 27));

        var powerCatalog = WorldActorCompiler.CompileCatalog(fromPower, WorldActorTestData.ItemCatalog);
        var valueCatalog = WorldActorCompiler.CompileCatalog(fromValues, WorldActorTestData.ItemCatalog);

        Assert.Equal(Wolf(valueCatalog).StructuralFingerprint, Wolf(powerCatalog).StructuralFingerprint);
        Assert.Equal(valueCatalog.Revision, powerCatalog.Revision);
        var json = WorldActorJson.SerializeCatalogRuntime(powerCatalog);
        Assert.DoesNotContain("power\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("weights", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("damageSpreadPercent", json, StringComparison.OrdinalIgnoreCase);
    }

    // The rule of the design: a changed Gear Power value of a stat gives a Mob written from a
    // Power new values at the same Power, and a Mob written with values a new Power. Armor worth
    // 4 instead of 2 halves the Armor of the Power 600 Mob, 62.5 to 31.25, which round to 63 and
    // 31, and keeps its Power near 600, at 601.0 and 600.3, while a wolf written with Armor 20
    // rises from 54.8 to 76.
    [Fact]
    public void AChangedStatValueGivesAPowerNewValuesAndValuesANewPower()
    {
        var items = ItemCatalogTestData.Compile();
        var changed = ItemCatalogTestData.Compile();
        changed.Stats.Single(stat => stat.Id == GearStatIds.Armor).GearPowerValueHundredths = 400;
        var fromPower = WorldActorTestData.LoadActors();
        WritePower(
            Wolf(fromPower),
            600,
            30,
            2.4f,
            ("health", 70),
            ("damage", 15),
            (GearStatIds.Armor, 10),
            (GearStatIds.CriticalChance, 5));
        var fromValues = WorldActorTestData.LoadActors();
        Wolf(fromValues).Stats = Stats((GearStatIds.Armor, 20));

        var before = Wolf(WorldActorCompiler.CompileCatalog(fromPower, items));
        var after = Wolf(WorldActorCompiler.CompileCatalog(fromPower, changed));
        var valuesBefore = Wolf(WorldActorCompiler.CompileCatalog(fromValues, items));
        var valuesAfter = Wolf(WorldActorCompiler.CompileCatalog(fromValues, changed));

        Assert.Equal(63, before.Stats.Single(stat => stat.StatId == GearStatIds.Armor).Value);
        Assert.Equal(31, after.Stats.Single(stat => stat.StatId == GearStatIds.Armor).Value);
        Assert.Equal((before.MaximumHealth, before.MinimumDamage, before.MaximumDamage), (after.MaximumHealth, after.MinimumDamage, after.MaximumDamage));
        Assert.Equal(6010, PowerOf(before, items));
        Assert.Equal(6003, PowerOf(after, changed));
        AssertNearPower(600, PowerOf(before, items));
        AssertNearPower(600, PowerOf(after, changed));
        Assert.Equal(20, valuesAfter.Stats.Single().Value);
        Assert.Equal(548, PowerOf(valuesBefore, items));
        Assert.Equal(760, PowerOf(valuesAfter, changed));
    }

    // Every rule of a profile written from a Power, at the Feral Alpha's profile, index 0. The
    // base case is Power 180 with health 50, damage 50, and Armor 10 every 2 s.
    [Theory]
    [InlineData("value-zero", "combatProfiles[0].power.value must be between 1 and 10000000.")]
    [InlineData("value-too-large", "combatProfiles[0].power.value must be between 1 and 10000000.")]
    [InlineData("spread-missing", "combatProfiles[0].power.damageSpreadPercent must be between 0 and 100.")]
    [InlineData("spread-too-large", "combatProfiles[0].power.damageSpreadPercent must be between 0 and 100.")]
    [InlineData("weights-missing", "combatProfiles[0].power.weights is required.")]
    [InlineData("weight-null", "combatProfiles[0].power.weights[1] must not be null.")]
    [InlineData("part-unknown", "combatProfiles[0].power.weights[2].part must be one of health, damage, critical_chance, armor, magic_defense, penetration, block_chance, dodge_chance.")]
    [InlineData("part-power-stat", "combatProfiles[0].power.weights[2].part must be one of health, damage, critical_chance, armor, magic_defense, penetration, block_chance, dodge_chance.")]
    [InlineData("part-duplicate", "combatProfiles[0].power.weights contains duplicate part 'armor'.")]
    [InlineData("weight-zero", "combatProfiles[0].power.weights[1].weight must be between 1 and 1000000.")]
    [InlineData("weight-too-large", "combatProfiles[0].power.weights[1].weight must be between 1 and 1000000.")]
    [InlineData("health-missing", "combatProfiles[0].power.weights must list health, because a Mob without health has no Power.")]
    [InlineData("damage-missing", "combatProfiles[0].power.weights must list damage, because a Mob without damage has no Power.")]
    [InlineData("both-health", "combatProfiles[0].maximumHealth must be 0 when power is set, because the Power gives the values.")]
    [InlineData("both-minimum", "combatProfiles[0].minimumDamage must be 0 when power is set, because the Power gives the values.")]
    [InlineData("both-maximum", "combatProfiles[0].maximumDamage must be 0 when power is set, because the Power gives the values.")]
    [InlineData("both-stats", "combatProfiles[0].stats must be empty when power is set, because the Power gives the values.")]
    [InlineData("stats-missing", "combatProfiles[0].stats is required.")]
    [InlineData("attack-style", "combatProfiles[0].attackStyle must be melee, ranged, or magic.")]
    [InlineData("multiplier-missing", "combatProfiles[0].statMultiplierPercent must be between 1 and 10000.")]
    [InlineData("health-too-large", "combatProfiles[0].power.weights[0] (health) gives 7692346154 health; it must be at most 1000000.")]
    [InlineData("damage-zero", "combatProfiles[0].power.weights[1] (damage) gives a maximum damage of 0; it must be between 1 and 100000.")]
    [InlineData("stat-zero", "combatProfiles[0].power.weights[2] (armor) gives 0; a listed stat must give between 1 and 1000000.")]
    [InlineData("chance-above-highest", "combatProfiles[0].power.weights[2] (dodge_chance) gives 404, above the highest value 10 of the stat catalog.")]
    [InlineData("scaled-health", "combatProfiles[0].power.weights[0] (health) gives 600000 health, which times statMultiplierPercent must be at most 1000000.")]
    [InlineData("scaled-damage", "combatProfiles[0].power.weights[1] (damage) gives a maximum damage of 23, which times statMultiplierPercent must be between 1 and 100000.")]
    [InlineData("scaled-stat", "combatProfiles[0].power.weights[2] (armor) gives 16, which times statMultiplierPercent must be between 1 and 1000000.")]
    public void InvalidPowerProfilesFailValidation(string mutation, string expectedError)
    {
        var actors = WorldActorTestData.LoadActors();
        var combat = actors.CombatProfiles[0];
        Assert.Equal("mob.feral_alpha", combat.Id);
        WritePower(combat, 180, 40, 2f, ("health", 50), ("damage", 50), (GearStatIds.Armor, 10));
        var power = combat.Power;
        switch (mutation)
        {
            case "value-zero":
                power.Value = 0;
                break;
            case "value-too-large":
                power.Value = 10_000_001;
                break;
            case "spread-missing":
                power.DamageSpreadPercent = -1;
                break;
            case "spread-too-large":
                power.DamageSpreadPercent = 101;
                break;
            case "weights-missing":
                power.Weights = null!;
                break;
            case "weight-null":
                power.Weights[1] = null!;
                break;
            case "part-unknown":
                power.Weights[2].Part = "mana";
                break;
            case "part-power-stat":
                power.Weights[2].Part = GearStatIds.MeleePower;
                break;
            case "part-duplicate":
                power.Weights = [.. power.Weights, Weight(GearStatIds.Armor, 5)];
                break;
            case "weight-zero":
                power.Weights[1].Weight = 0;
                break;
            case "weight-too-large":
                power.Weights[1].Weight = 1_000_001;
                break;
            case "health-missing":
                power.Weights = [power.Weights[1], power.Weights[2]];
                break;
            case "damage-missing":
                power.Weights = [power.Weights[0], power.Weights[2]];
                break;
            case "both-health":
                combat.MaximumHealth = 240;
                break;
            case "both-minimum":
                combat.MinimumDamage = 7;
                break;
            case "both-maximum":
                combat.MaximumDamage = 12;
                break;
            case "both-stats":
                combat.Stats = Stats((GearStatIds.Armor, 1));
                break;
            case "stats-missing":
                combat.Stats = null;
                break;
            case "attack-style":
                combat.AttackStyle = "sword";
                break;
            case "multiplier-missing":
                combat.StatMultiplierPercent = 0;
                break;
            case "health-too-large":
                // T = 10,000,050, and a millionth of the weight on the offensive side.
                (power.Value, power.Weights) = (10_000_000, [Weight("health", 1_000_000), Weight("damage", 1)]);
                break;
            case "damage-zero":
                (power.Value, power.Weights) = (1, [Weight("health", 1_000_000), Weight("damage", 1)]);
                break;
            case "stat-zero":
                (power.Value, power.Weights) = (10, [Weight("health", 1000), Weight("damage", 1000), Weight(GearStatIds.Armor, 1)]);
                break;
            case "chance-above-highest":
                // Each weight point is worth 1050 / (1.3 x 20) = 40.38 Gear Power, so Dodge Chance
                // 1211.5 / 3.
                (power.Value, power.Weights) = (1000, [Weight("health", 10), Weight("damage", 10), Weight(GearStatIds.DodgeChance, 30)]);
                break;
            case "scaled-health":
                // T = 780,000, so 600,000 health and 15,000 damage a hit every 0.5 s, doubled.
                (power.Value, power.DamageSpreadPercent, power.Weights) = (779_950, 0, [Weight("health", 50), Weight("damage", 50)]);
                combat.AttackIntervalSeconds = 0.5f;
                combat.StatMultiplierPercent = 200;
                break;
            case "scaled-damage":
                combat.StatMultiplierPercent = 1;
                break;
            case "scaled-stat":
                // The multiplier 1 also leaves too little damage; the Armor of 16 is named as well.
                combat.StatMultiplierPercent = 1;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog));

        Assert.Contains(expectedError, exception.Errors);
    }

    // The base case of the rules above compiles, so each rule alone refuses its mutation.
    [Fact]
    public void TheBaseCaseOfThePowerRulesCompiles()
    {
        var actors = WorldActorTestData.LoadActors();
        WritePower(actors.CombatProfiles[0], 180, 40, 2f, ("health", 50), ("damage", 50), (GearStatIds.Armor, 10));

        var profile = WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog)
            .CombatProfiles.Single(value => value.Id == "mob.feral_alpha");

        Assert.Equal([(GearStatIds.Armor, 16)], profile.Stats.Select(stat => (stat.StatId, stat.Value)));
    }

    // A part's points are its value over its stat's value, so a stat without a value cannot take
    // a share, nor can the damage when the Power stat of the attack style has none.
    [Theory]
    [InlineData(GearStatIds.Armor, "combatProfiles[0].power.weights[2] (armor) cannot take a share, because armor has no Gear Power value in the stat catalog.")]
    [InlineData(GearStatIds.MeleePower, "combatProfiles[0].power.weights[1] (damage) cannot take a share, because melee_power has no Gear Power value in the stat catalog.")]
    public void APartWhoseStatHasNoValueTakesNoShare(string statId, string expectedError)
    {
        var items = ItemCatalogTestData.Compile();
        items.Stats.Single(stat => stat.Id == statId).GearPowerValueHundredths = 0;
        var actors = WorldActorTestData.LoadActors();
        WritePower(actors.CombatProfiles[0], 180, 40, 2f, ("health", 50), ("damage", 50), (GearStatIds.Armor, 10));

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.CompileCatalog(actors, items));

        Assert.Equal([expectedError], exception.Errors);
    }

    [Fact]
    public void CommittedLootReferencesFitTheCompiledItemCatalog()
    {
        WorldActorItemReferences.Validate(WorldActorTestData.CompileCatalog(), ItemCatalogTestData.Compile());
    }

    [Theory]
    [InlineData("unknown", "references an unknown item definition")]
    [InlineData("quest", "cannot drop a quest item")]
    [InlineData("stack", "drops more than one stack")]
    public void LootThatTheItemCatalogCannotHoldFailsValidation(string mutation, string expectedError)
    {
        var runtime = WorldActorTestData.Compile();
        var entry = runtime.Catalog.LootProfiles.Single(value => value.Id == "mob.feral_wolf").Entries[0];
        var items = ItemCatalogTestData.Compile();
        switch (mutation)
        {
            case "unknown":
                entry.DefinitionId = "material.dragon_scale";
                break;
            case "quest":
                entry.DefinitionId = items.Definitions
                    .First(value => value.Category == ItemCategoryIds.QuestItem)
                    .Id;
                break;
            case "stack":
                entry.MaximumQuantity = items.Definitions
                    .Single(value => value.Id == entry.DefinitionId)
                    .MaximumStackSize + 1;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mutation));
        }

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorItemReferences.Validate(runtime.Catalog, items));

        Assert.Contains(
            exception.Errors,
            value => value.Contains(expectedError, StringComparison.Ordinal));
    }

    [Fact]
    public void RuntimeValidationRejectsATamperedMobProfile()
    {
        var runtime = WorldActorTestData.Compile();
        runtime.Catalog.CombatProfiles[0].MaximumHealth++;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.ValidateRuntime(runtime));

        Assert.Contains(
            exception.Errors,
            value => value.Contains("runtime combat profile", StringComparison.Ordinal));
    }

    [Fact]
    public void InvalidMobCorpseSettingsAndNpcCorpseSettingsFailValidation()
    {
        var actors = WorldActorTestData.LoadActors();
        var mob = actors.Actors.Single(value => value.Id == "mob.feral_wolf");
        var npc = actors.Actors.Single(value => value.Id == "npc.city_guard");
        mob.CorpsePersistenceMode = "unsupported";
        mob.CorpseLifetimeSeconds = 0f;
        npc.CorpsePersistenceMode = WorldActorCorpsePersistenceModeIds.Live;
        npc.CorpseLifetimeSeconds = 120f;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog));

        Assert.Contains(
            exception.Errors,
            value => value.Contains("corpsePersistenceMode", StringComparison.Ordinal));
        Assert.Contains(
            exception.Errors,
            value => value.Contains("corpseLifetimeSeconds", StringComparison.Ordinal));
    }

    [Fact]
    public void AMobNeedsAKillCreditAndOtherActorsHaveNone()
    {
        var actors = WorldActorTestData.LoadActors();
        var wolf = actors.Actors.Single(value => value.Id == "mob.feral_wolf");
        var alpha = actors.Actors.Single(value => value.Id == "mob.feral_alpha");
        var npc = actors.Actors.Single(value => value.Id == "npc.city_guard");
        wolf.KillCredit = string.Empty;
        alpha.KillCredit = "everyone";
        npc.KillCredit = WorldActorKillCreditIds.Tag;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog));

        Assert.Contains(exception.Errors, value => value.EndsWith(".killCredit is required.", StringComparison.Ordinal));
        Assert.Contains(exception.Errors, value => value.Contains("killCredit has unsupported value 'everyone'", StringComparison.Ordinal));
        Assert.Contains(exception.Errors, value => value.Contains("killCredit must be empty", StringComparison.Ordinal));
    }

    [Fact]
    public void TheCheckedInMobsCreditTheirTaggerAndTheBossItsContributors()
    {
        var runtime = WorldActorTestData.Compile();

        Assert.All(
            runtime.Catalog.Actors.Where(actor => actor.Kind == WorldActorKindIds.Mob),
            actor => Assert.Equal(
                actor.Id == "mob.feral_alpha" ? WorldActorKillCreditIds.Contributors : WorldActorKillCreditIds.Tag,
                actor.KillCredit));
        Assert.All(
            runtime.Catalog.Actors.Where(actor => actor.Kind != WorldActorKindIds.Mob),
            actor => Assert.Equal(string.Empty, actor.KillCredit));
    }

    [Fact]
    public void DuplicateContentAndSpawnIdsFailValidation()
    {
        var actors = WorldActorTestData.LoadActors();
        var spawns = WorldActorTestData.LoadSpawns();
        actors.Actors[1].Id = actors.Actors[0].Id;
        spawns.SpawnGroups[0].Id = spawns.SpawnPoints[0].Id;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.Compile(actors, spawns, WorldActorTestData.ItemCatalog));

        Assert.Contains(exception.Errors, value => value.Contains("duplicate", StringComparison.Ordinal));
    }

    [Fact]
    public void MissingReferencesFailValidation()
    {
        var actors = WorldActorTestData.LoadActors();
        var spawns = WorldActorTestData.LoadSpawns();
        var catalog = WorldActorTestData.CompileCatalog();
        actors.Actors[0].FactionId = "missing.faction";
        spawns.SpawnPoints[0].ActorId = "missing.actor";
        spawns.SpawnAreas[0].PatrolPathId = "missing.path";

        var catalogException = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog));
        var spawnException = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.CompileSpawns(catalog, spawns));

        Assert.Contains(catalogException.Errors, value => value.Contains("missing id", StringComparison.Ordinal));
        Assert.True(spawnException.Errors.Count(value => value.Contains("missing id", StringComparison.Ordinal)) >= 2);
    }

    [Fact]
    public void InvalidTransformAndBoundsFailValidation()
    {
        var actors = WorldActorTestData.LoadActors();
        var spawns = WorldActorTestData.LoadSpawns();
        var catalog = WorldActorTestData.CompileCatalog();
        actors.Actors[0].InteractionBounds.SizeX = 0f;
        spawns.SpawnPoints[0].X = float.NaN;
        spawns.SpawnAreas[0].MaximumZ = spawns.SpawnAreas[0].MinimumZ;

        var catalogException = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog));
        var spawnException = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.CompileSpawns(catalog, spawns));

        Assert.Contains(catalogException.Errors, value => value.Contains("sizeX", StringComparison.Ordinal));
        Assert.Contains(spawnException.Errors, value => value.Contains("spawnPoints[0].x", StringComparison.Ordinal));
        Assert.Contains(spawnException.Errors, value => value.Contains("positive X and Z size", StringComparison.Ordinal));
    }

    [Fact]
    public void WorldCoordinatesAndInteractionBoundsAreExplicitlyBounded()
    {
        var actors = WorldActorTestData.LoadActors();
        var spawns = WorldActorTestData.LoadSpawns();
        var catalog = WorldActorTestData.CompileCatalog();
        actors.Actors[0].InteractionBounds.SizeX = 1_000_001f;
        spawns.SpawnPoints[0].X = 1_000_001f;

        var catalogException = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog));
        var spawnException = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.CompileSpawns(catalog, spawns));

        Assert.Contains(
            catalogException.Errors,
            value => value.Contains("supported bound", StringComparison.Ordinal));
        Assert.Contains(
            spawnException.Errors,
            value => value.Contains("supported World bounds", StringComparison.Ordinal));
    }

    [Fact]
    public void ExcessiveSpawnDimensionsFailBeforeInstanceExpansion()
    {
        var spawns = WorldActorTestData.LoadSpawns();
        spawns.SpawnGroups[0].Rows = int.MaxValue;
        spawns.SpawnGroups[0].Columns = int.MaxValue;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.Compile(WorldActorTestData.LoadActors(), spawns, WorldActorTestData.ItemCatalog));

        Assert.Contains(
            exception.Errors,
            value => value.Contains("instances", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("unsupported", "invulnerable")]
    [InlineData("npc", "damageable")]
    public void UnsupportedKindOrDamageableNpcFailsValidation(string kind, string damagePolicy)
    {
        var actors = WorldActorTestData.LoadActors();
        var actor = actors.Actors.Single(value => value.Id == "npc.city_guard");
        actor.Kind = kind;
        actor.DamagePolicy = damagePolicy;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.Compile(actors, WorldActorTestData.LoadSpawns(), WorldActorTestData.ItemCatalog));

        Assert.NotEmpty(exception.Errors);
    }

    [Fact]
    public void UnknownJsonMemberAndDuplicatePropertyFailStrictParsing()
    {
        var unknown = WorldActorTestData.ActorCatalogJson.Replace(
            "\"catalogId\": \"core\",",
            "\"catalogId\": \"core\",\n  \"unknown\": true,",
            StringComparison.Ordinal);
        var duplicate = WorldActorTestData.SpawnAuthoringJson.Replace(
            "\"worldId\": \"development-world-1\",",
            "\"worldId\": \"development-world-1\",\n  \"worldId\": \"duplicate\",",
            StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() => WorldActorJson.DeserializeCatalog(unknown));
        Assert.Throws<InvalidDataException>(() => WorldActorJson.DeserializeSpawns(duplicate));
    }

    [Fact]
    public void ClosestPointDistanceUsesServerOwnedBounds()
    {
        var distanceSquared = WorldInteractionRules.DistanceSquaredToBounds(
            0f,
            0f,
            0f,
            3f,
            1f,
            0f,
            2f,
            2f,
            2f);

        Assert.Equal(4f, distanceSquared, 4);
    }

    [Fact]
    public void RuntimeInstanceMustMatchItsDeterministicSpawnSource()
    {
        var runtime = WorldActorTestData.Compile();
        runtime.Spawns.SpawnInstances[0].X += 0.5f;

        var exception = Assert.Throws<WorldActorValidationException>(
            () => WorldActorCompiler.ValidateRuntime(runtime));

        Assert.Contains(
            exception.Errors,
            value => value.Contains(
                "deterministic source placement",
                StringComparison.Ordinal));
    }

    // The catalog and the spawns of every checked-in World, as the actor compiler writes them.
    private static (WorldActorCatalogRuntimeDocument Catalog, SortedDictionary<string, WorldActorSpawnRuntimeDocument> Spawns)
        CompileCheckedIn(
            WorldActorCatalogAuthoringDocument actors,
            Func<string, WorldActorSpawnAuthoringDocument> loadSpawns)
    {
        var catalog = WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog);
        var spawns = new SortedDictionary<string, WorldActorSpawnRuntimeDocument>(StringComparer.Ordinal);
        foreach (var worldId in WorldActorTestData.CheckedInWorldIds())
        {
            spawns.Add(worldId, WorldActorCompiler.CompileSpawns(catalog, loadSpawns(worldId)));
        }

        return (catalog, spawns);
    }

    private static string NormalizeLineEndings(string value)
    {
        return value.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal);
    }

    private static ItemStatValueEntry[] Stats(params (string StatId, int Value)[] stats)
    {
        return stats.Select(stat => new ItemStatValueEntry { StatId = stat.StatId, Value = stat.Value }).ToArray();
    }

    // The checked-in catalog with the Feral Wolf's profile given these stats and multiplier.
    private static WorldActorCatalogRuntimeDocument CompileWolfStats(
        int statMultiplierPercent,
        params (string StatId, int Value)[] stats)
    {
        var actors = WorldActorTestData.LoadActors();
        var wolf = actors.CombatProfiles.Single(value => value.Id == "mob.feral_wolf");
        wolf.Stats = Stats(stats);
        wolf.StatMultiplierPercent = statMultiplierPercent;
        return WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog);
    }

    private static WorldActorCombatProfileDefinition Wolf(WorldActorCatalogRuntimeDocument catalog)
    {
        return catalog.CombatProfiles.Single(value => value.Id == "mob.feral_wolf");
    }

    private static WorldActorCombatProfileAuthoringEntry Wolf(WorldActorCatalogAuthoringDocument actors)
    {
        return actors.CombatProfiles.Single(value => value.Id == "mob.feral_wolf");
    }

    // Writes the profile from a Power: its values left at 0 and empty, and this attack interval.
    private static void WritePower(
        WorldActorCombatProfileAuthoringEntry profile,
        int power,
        int damageSpreadPercent,
        float attackIntervalSeconds,
        params (string Part, int Weight)[] weights)
    {
        (profile.MaximumHealth, profile.MinimumDamage, profile.MaximumDamage) = (0, 0, 0);
        profile.Stats = [];
        profile.AttackIntervalSeconds = attackIntervalSeconds;
        profile.Power = new WorldActorCombatPowerAuthoringEntry
        {
            Value = power,
            DamageSpreadPercent = damageSpreadPercent,
            Weights = weights.Select(weight => Weight(weight.Part, weight.Weight)).ToArray()
        };
    }

    private static WorldActorCombatPowerWeightAuthoringEntry Weight(string part, int weight)
    {
        return new WorldActorCombatPowerWeightAuthoringEntry { Part = part, Weight = weight };
    }

    // The Feral Wolf's melee profile written from a Power with this multiplier, compiled against
    // the checked-in item catalog.
    private static WorldActorCombatProfileDefinition CompileWolfPower(
        int power,
        int damageSpreadPercent,
        float attackIntervalSeconds,
        int statMultiplierPercent,
        params (string Part, int Weight)[] weights)
    {
        var actors = WorldActorTestData.LoadActors();
        WritePower(Wolf(actors), power, damageSpreadPercent, attackIntervalSeconds, weights);
        Wolf(actors).StatMultiplierPercent = statMultiplierPercent;
        return Wolf(WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog));
    }

    private static long PowerOf(WorldActorCombatProfileDefinition profile, ItemCatalogRuntimeDocument items)
    {
        return MobPower.OfProfile(profile, items.Stats, items.StatRules);
    }

    // Rounding the values to whole numbers moves the Power a little: less than 1 percent of the
    // wanted Power plus 1, which in tenths is wanted / 10 + 10.
    private static void AssertNearPower(int wanted, long tenths)
    {
        var differenceTenths = Math.Abs(tenths - (wanted * 10L));
        Assert.True(
            differenceTenths * 10L < wanted + 100L,
            "Power " + tenths + " tenths is too far from the wanted " + wanted + ".");
    }
}
