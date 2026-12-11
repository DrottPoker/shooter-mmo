using Mmorpg.Testing;
using Mmorpg.Testing.Content;
using Mmorpg.Tools.AbilityCatalogCompiler;
using Mmorpg.Tools.ContentPipeline;
using Mmorpg.Tools.ItemCatalogCompiler;
using Mmorpg.Tools.QuestCatalogCompiler;
using Mmorpg.Tools.WorldActorCompiler;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Text;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.Tools.Tests;

public sealed class ContentPipelineTests
{
    [Theory]
    [InlineData("weapon.training_shortbow")]
    [InlineData("mob.feral_wolf")]
    [InlineData("a")]
    [InlineData("quest_item.sealed-letter2")]
    [InlineData("console.panel")]
    public void PortableDefinitionIdsNameContentFiles(string definitionId)
    {
        Assert.True(ContentLayout.IsValidDefinitionId(definitionId));
        Assert.Equal(definitionId + ".json", ContentLayout.DefinitionFileName(definitionId));
    }

    [Theory]
    [InlineData("")]
    [InlineData("..")]
    [InlineData(".hidden")]
    [InlineData("trailing.")]
    [InlineData("-leading")]
    [InlineData("Weapon.bow")]
    [InlineData("weapon/bow")]
    [InlineData("weapon\\bow")]
    [InlineData("weapon bow")]
    [InlineData("con")]
    [InlineData("nul.item")]
    [InlineData("lpt1.tool")]
    public void UnsafeDefinitionIdsCannotNameContentFiles(string definitionId)
    {
        Assert.False(ContentLayout.IsValidDefinitionId(definitionId));
        Assert.Throws<InvalidDataException>(() => ContentLayout.DefinitionFileName(definitionId));
    }

    [Fact]
    public void CheckedInDefinitionFilesAreListedInIdOrder()
    {
        var items = ContentLayout.ListDefinitionFiles(ItemCatalogTestData.ItemsDirectory);
        var actors = ContentLayout.ListDefinitionFiles(WorldActorTestData.ActorsDirectory);
        var quests = ContentLayout.ListDefinitionFiles(QuestCatalogTestData.QuestsDirectory);
        var abilities = ContentLayout.ListDefinitionFiles(AbilityCatalogTestData.AbilitiesDirectory);

        Assert.NotEmpty(items);
        Assert.Equal(items.Select(file => file.Id).Order(StringComparer.Ordinal), items.Select(file => file.Id));
        Assert.Equal(
            [
                "mob.feral_alpha",
                "mob.feral_wolf",
                "mob.grey_wolf",
                "npc.city_guard",
                "npc.city_services",
                "npc.outpost_sergeant",
                "resource.iron_vein",
                "resource.oak_tree"
            ],
            actors.Select(file => file.Id));
        Assert.Equal(
            [
                "quest.letter_for_the_outpost",
                "quest.ore_for_the_quartermaster",
                "quest.pelts_and_fangs",
                "quest.sergeants_request",
                "quest.the_alpha",
                "quest.wolves_at_the_gate"
            ],
            quests.Select(file => file.Id));
        Assert.Equal(
            ["ability.fire_bolt", "ability.heavy_strike", "ability.mend"],
            abilities.Select(file => file.Id));
    }

    [Fact]
    public void QuestDefinitionFileMustContainItsOwnId()
    {
        using var content = TemporaryContent.CopyOf(QuestCatalogTestData.QuestsDirectory);
        var source = ContentLayout.DefinitionPath(content.Path, "quest.the_alpha");
        File.Move(source, ContentLayout.DefinitionPath(content.Path, "quest.the_beta"));

        var exception = Assert.Throws<InvalidDataException>(
            () => QuestContent.LoadCatalog(content.Path));

        Assert.Contains("must contain id 'quest.the_beta'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AbilityDefinitionFileMustContainItsOwnId()
    {
        using var content = TemporaryContent.CopyOf(AbilityCatalogTestData.AbilitiesDirectory);
        var source = ContentLayout.DefinitionPath(content.Path, "ability.mend");
        File.Move(source, ContentLayout.DefinitionPath(content.Path, "ability.renew"));

        var exception = Assert.Throws<InvalidDataException>(
            () => AbilityContent.LoadCatalog(content.Path));

        Assert.Contains("must contain id 'ability.renew'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AbilityFilesRejectUnknownProperties()
    {
        using var content = TemporaryContent.CopyOf(AbilityCatalogTestData.AbilitiesDirectory);
        var path = ContentLayout.DefinitionPath(content.Path, "ability.fire_bolt");
        File.WriteAllText(
            path,
            File.ReadAllText(path).Replace(
                "\"manaCost\": 12,",
                "\"manaCost\": 12,\n    \"rageCost\": 5,",
                StringComparison.Ordinal));

        var exception = Assert.Throws<InvalidDataException>(
            () => AbilityContent.LoadCatalog(content.Path));

        Assert.Contains("rageCost", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"manaCost\": 12,", "\"manaCost\": \"12\",")]
    [InlineData("\"globalCooldown\": true,", "\"globalCooldown\": 1,")]
    [InlineData("\"distance\": 10", "\"distance\": \"far\"")]
    public void AbilityFilesRejectValuesOfTheWrongType(string field, string wrongType)
    {
        using var content = TemporaryContent.CopyOf(AbilityCatalogTestData.AbilitiesDirectory);
        var path = ContentLayout.DefinitionPath(content.Path, "ability.fire_bolt");
        var json = File.ReadAllText(path);
        Assert.Contains(field, json, StringComparison.Ordinal);
        File.WriteAllText(path, json.Replace(field, wrongType, StringComparison.Ordinal));

        var exception = Assert.Throws<InvalidDataException>(
            () => AbilityContent.LoadCatalog(content.Path));

        Assert.Contains("ability.fire_bolt", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AbilityCatalogRejectsUnknownProperties()
    {
        using var content = TemporaryContent.CopyOf(AbilityCatalogTestData.AbilitiesDirectory);
        var path = ContentLayout.CatalogPath(content.Path);
        File.WriteAllText(
            path,
            File.ReadAllText(path).Replace(
                "\"catalogId\": \"core\",",
                "\"catalogId\": \"core\",\n    \"maximumRage\": 100,",
                StringComparison.Ordinal));

        var exception = Assert.Throws<InvalidDataException>(
            () => AbilityContent.LoadCatalog(content.Path));

        Assert.Contains("maximumRage", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void QuestFilesRejectUnknownProperties()
    {
        using var content = TemporaryContent.CopyOf(QuestCatalogTestData.QuestsDirectory);
        var path = ContentLayout.DefinitionPath(content.Path, "quest.the_alpha");
        File.WriteAllText(
            path,
            File.ReadAllText(path).Replace(
                "\"rewardGold\": 50,",
                "\"rewardGold\": 50,\n    \"rewardReputation\": 100,",
                StringComparison.Ordinal));

        var exception = Assert.Throws<InvalidDataException>(
            () => QuestContent.LoadCatalog(content.Path));

        Assert.Contains("rewardReputation", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DefinitionFileMustContainItsOwnId()
    {
        using var content = TemporaryContent.CopyOf(ItemCatalogTestData.FixtureItemsDirectory);
        var source = ContentLayout.DefinitionPath(content.Path, "fixture.tunic");
        File.Move(source, ContentLayout.DefinitionPath(content.Path, "fixture.renamed_tunic"));

        var exception = Assert.Throws<InvalidDataException>(
            () => ItemCatalogContent.Load(content.Path));

        Assert.Contains("must contain id 'fixture.renamed_tunic'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UnexpectedFilesInDefinitionsDirectoryFail()
    {
        using var content = TemporaryContent.CopyOf(WorldActorTestData.ActorsDirectory);
        File.WriteAllText(
            Path.Combine(ContentLayout.DefinitionsDirectory(content.Path), "notes.txt"),
            "not a definition");

        Assert.Throws<InvalidDataException>(() => WorldActorContent.LoadCatalog(content.Path));
    }

    [Fact]
    public void HiddenFilesInDefinitionsDirectoryAreIgnored()
    {
        using var content = TemporaryContent.CopyOf(ItemCatalogTestData.FixtureItemsDirectory);
        File.WriteAllText(
            Path.Combine(ContentLayout.DefinitionsDirectory(content.Path), ".DS_Store"),
            "operating system metadata");

        Assert.Equal(
            ContentLayout.ListDefinitionFiles(ItemCatalogTestData.FixtureItemsDirectory).Length,
            ItemCatalogContent.Load(content.Path).Definitions.Length);
    }

    // The fixture catalog is checked in compiled, so .NET and Unity tests read the same file.
    [Fact]
    public void CompiledFixtureCatalogMatchesItsAuthoring()
    {
        Assert.Equal(
            ItemCatalogJson.SerializeRuntime(ItemCatalogTestData.CompileFixture()),
            StrictContentJson.NormalizeLineEndings(ItemCatalogTestData.FixtureRuntimeJson));
    }

    // The item catalog compiler prints one line per warning to standard output, with the
    // definition id for the person who reads it, and still succeeds.
    [Fact]
    public void TheItemCatalogCompilerPrintsOneLinePerWarning()
    {
        var authoring = ItemCatalogTestData.LoadFixtureAuthoring();
        Assert.Empty(ItemCatalogWarningOutput.Lines(authoring, Mmorpg.WorldData.Items.ItemCatalogCompiler.Compile(authoring)));

        authoring.Definitions.Single(definition => definition.Id == "fixture.bow").Weapon.MaximumDamage = 40;
        authoring.Definitions.Single(definition => definition.Id == "fixture.tunic").Stats[0].Value = 200;

        Assert.Equal(
            [
                "Warning: fixture.bow: required level 1 allows Gear Power 60, and the item has 62.5.",
                "Warning: fixture.tunic: required level 1 allows Gear Power 60, and the item has 204."
            ],
            ItemCatalogWarningOutput.Lines(authoring, Mmorpg.WorldData.Items.ItemCatalogCompiler.Compile(authoring)));
    }

    // The fixture quest catalog is checked in compiled, so GameService tests load it as the
    // service loads the real one. MMORPG_UPDATE_GOLDENS=1 rewrites it after a fixture change.
    [Fact]
    public void CompiledFixtureQuestCatalogMatchesItsAuthoring()
    {
        var expected = QuestJson.SerializeRuntime(QuestCatalogTestData.CompileFixture());
        if (string.Equals(
                Environment.GetEnvironmentVariable(GoldenFiles.UpdateVariable),
                "1",
                StringComparison.Ordinal))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(RepositoryPaths.QuestCatalogFixtureRuntimePath)!);
            File.WriteAllText(
                RepositoryPaths.QuestCatalogFixtureRuntimePath,
                expected,
                new System.Text.UTF8Encoding(false));
        }

        Assert.Equal(expected, StrictContentJson.NormalizeLineEndings(QuestCatalogTestData.FixtureRuntimeJson));
    }

    // The compiled fixture catalog carries no text, so the texts of the fixture quests are
    // checked in as their own table, which the Unity tests read as the client reads the real
    // one. MMORPG_UPDATE_GOLDENS=1 rewrites it after a fixture change.
    [Fact]
    public void FixtureQuestTextTableMatchesItsAuthoring()
    {
        var expected = TextTableOutput.Serialize(
            ContentText.FromQuestCatalog(QuestCatalogTestData.LoadFixtureAuthoring()));
        var path = ContentLayout.GeneratedTextTablePath(
            RepositoryPaths.QuestCatalogFixtureGenerated,
            TextTableFormat.SourceLocale,
            TextTableIds.Quests);
        if (string.Equals(
                Environment.GetEnvironmentVariable(GoldenFiles.UpdateVariable),
                "1",
                StringComparison.Ordinal))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, expected, new System.Text.UTF8Encoding(false));
        }

        Assert.Equal(expected, StrictContentJson.NormalizeLineEndings(File.ReadAllText(path)));
    }

    // The strict reader of world.json: an arrival-only end leaves its volume out and reads as a
    // valid end without one, and an unknown field in an end still fails.
    [Fact]
    public void AWorldManifestReadsAnArrivalOnlyEndWithoutAVolumeAndRejectsAnUnknownField()
    {
        const string Json = """
            {
              "formatVersion": 4,
              "worldId": "test-world",
              "displayName": "Test World",
              "clientSceneName": "TestWorld",
              "groundHeight": 0.0,
              "bounds": { "minimumX": -14.0, "maximumX": 14.0, "minimumZ": -14.0, "maximumZ": 1000.0 },
              "undergroundStartZ": 700.0,
              "places": [
                { "id": "surface", "kind": "surface", "bounds": { "minimumX": -14.0, "maximumX": 14.0, "minimumZ": -14.0, "maximumZ": 14.0 } }
              ],
              "transitions": [
                {
                  "id": "one-way",
                  "ends": [
                    {
                      "placeId": "surface",
                      "volume": { "minimumX": 8.0, "maximumX": 10.0, "minimumY": -1.0, "maximumY": 2.0, "minimumZ": -10.0, "maximumZ": -8.0 },
                      "arrival": { "x": 6.0, "y": 0.0, "z": -9.0, "yawDegrees": 180.0 }
                    },
                    {
                      "placeId": "surface",
                      "arrivalOnly": true,
                      "arrival": { "x": -6.0, "y": 0.0, "z": 9.0, "yawDegrees": 90.0 }
                    }
                  ]
                }
              ],
              "spawn": { "x": 0.0, "y": 0.0, "z": -1.0, "yawDegrees": 0.0 }
            }
            """;

        var manifest = StrictContentJson.Deserialize<WorldManifestDocument>(Json, "World manifest");
        WorldManifestValidator.Validate(manifest);
        var end = manifest.transitions.Single().ends[1];
        Assert.True(end.arrivalOnly);
        Assert.False(WorldPlaces.CanBeEntered(end));
        Assert.Equal((0f, 0f), (end.volume.minimumX, end.volume.maximumY));

        var exception = Assert.Throws<InvalidDataException>(() => StrictContentJson.Deserialize<WorldManifestDocument>(
            Json.Replace("\"arrivalOnly\": true,", "\"arrivalOnly\": true, \"enteredOnly\": true,", StringComparison.Ordinal),
            "World manifest"));
        Assert.Contains("enteredOnly", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void SpawnFileMustDeclareItsWorldDirectory()
    {
        using var content = TemporaryContent.CopyOf(RepositoryPaths.Content);
        var path = ContentLayout.ActorSpawnsPath(content.Path, "development-world-2");
        File.WriteAllText(
            path,
            File.ReadAllText(path).Replace(
                "\"worldId\": \"development-world-2\"",
                "\"worldId\": \"development-world-1\"",
                StringComparison.Ordinal));

        var exception = Assert.Throws<InvalidDataException>(
            () => WorldActorContent.LoadSpawns(content.Path, "development-world-2"));

        Assert.Contains("must declare worldId", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WorldsAreListedInIdOrderAndHiddenDirectoriesAreIgnored()
    {
        using var worlds = TemporaryContent.CopyOf(RepositoryPaths.Worlds);
        Directory.CreateDirectory(Path.Combine(worlds.Path, ".staging"));

        Assert.Equal(
            ["development-world-1", "development-world-2"],
            ContentLayout.ListWorldIds(worlds.Path));
        Assert.Equal(
            ContentLayout.ListWorldIds(RepositoryPaths.Worlds),
            WorldActorContent.ListWorldIds(RepositoryPaths.Content));
    }

    // Both World compilers list Worlds this way, so neither can skip an incomplete World
    // that the SimulationWorker would then fail to load.
    [Theory]
    [InlineData(WorldManifestFormat.FileName)]
    [InlineData(ContentLayout.ActorSpawnsFileName)]
    [InlineData(ContentLayout.CollisionSourceFileName)]
    public void AWorldWithoutARequiredFileFailsTheListing(string fileName)
    {
        Assert.Contains(fileName, ContentLayout.RequiredWorldFileNames);
        using var content = TemporaryContent.CopyOf(RepositoryPaths.Content);
        File.Delete(Path.Combine(
            ContentLayout.WorldDirectory(content.Path, "development-world-2"),
            fileName));

        var exception = Assert.Throws<InvalidDataException>(
            () => WorldActorContent.ListWorldIds(content.Path));

        Assert.Contains("'development-world-2'", exception.Message, StringComparison.Ordinal);
        Assert.Contains(fileName, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingWorldRootListsNoWorlds()
    {
        using var content = TemporaryContent.Empty();

        Assert.Empty(ContentLayout.ListWorldIds(ContentLayout.WorldsDirectory(content.Path)));
    }

    [Fact]
    public void ToolOptionsDefaultToRepositoryContentAndGeneratedData()
    {
        Assert.True(ContentToolOptions.TryParse([], out var options, out var error), error);

        Assert.Equal(RepositoryPaths.Content, options!.ContentRoot);
        Assert.Equal(RepositoryPaths.Generated, options.GeneratedRoot);
        Assert.False(options.VerifyOnly);
    }

    [Fact]
    public void ToolOptionsAcceptExplicitRootsAndVerify()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), "content-root");
        var generatedRoot = Path.Combine(Path.GetTempPath(), "generated-root");

        Assert.True(
            ContentToolOptions.TryParse(
                ["--verify", "--content-root", contentRoot, "--generated-root", generatedRoot],
                out var options,
                out var error),
            error);

        Assert.Equal(contentRoot, options!.ContentRoot);
        Assert.Equal(generatedRoot, options.GeneratedRoot);
        Assert.True(options.VerifyOnly);
    }

    // Every content compiler writes its text table through this, so --verify fails for a
    // missing or stale table exactly as it does for stale compiled data.
    [Fact]
    public void ATextTableIsWrittenWhereItsLocaleAndIdSayAndVerifiedLikeCompiledData()
    {
        using var generated = TemporaryContent.Empty();
        var table = TextTable.Create(
            TextTableIds.Items,
            TextTableFormat.SourceLocale,
            [new TextTableEntry { Key = TextKeys.ItemName("fixture.sword"), Text = "Fixture Sword" }]);
        var path = ContentLayout.GeneratedTextTablePath(generated.Path, "en", TextTableIds.Items);

        Assert.Throws<InvalidDataException>(() => TextTableOutput.WriteOrVerify(generated.Path, table, true));
        TextTableOutput.WriteOrVerify(generated.Path, table, false);
        TextTableOutput.WriteOrVerify(generated.Path, table, true);

        Assert.EndsWith(
            Path.Combine("Text", "en", "items.text-table.json"),
            path,
            StringComparison.Ordinal);
        Assert.Equal(table.Revision, TextTableOutput.Deserialize(File.ReadAllText(path)).Revision);
        File.WriteAllText(path, File.ReadAllText(path).Replace("Fixture Sword", "Fixture Blade", StringComparison.Ordinal));
        var stale = Assert.Throws<InvalidDataException>(
            () => TextTableOutput.WriteOrVerify(generated.Path, table, true));
        Assert.Contains("is stale", stale.Message, StringComparison.Ordinal);
        Assert.Throws<TextTableValidationException>(() => TextTableOutput.Deserialize(File.ReadAllText(path)));
    }

    [Theory]
    [InlineData("--unknown")]
    [InlineData("--verify", "--verify")]
    [InlineData("--content-root")]
    [InlineData("--content-root", "--verify")]
    [InlineData("--generated-root", "one", "--generated-root", "two")]
    public void ToolOptionsRejectInvalidArguments(params string[] arguments)
    {
        Assert.False(ContentToolOptions.TryParse(arguments, out var options, out var error));
        Assert.Null(options);
        Assert.NotEmpty(error);
    }

    [Fact]
    public void VerifyRejectsStaleOrMissingGeneratedFiles()
    {
        using var output = TemporaryContent.Empty();
        var path = Path.Combine(output.Path, "Items", "catalog.json");

        Assert.Throws<InvalidDataException>(
            () => GeneratedOutput.WriteOrVerifyText(path, "{}\n", true, "Generated test file"));
        GeneratedOutput.WriteOrVerifyText(path, "{}\n", false, "Generated test file");
        GeneratedOutput.WriteOrVerifyText(path, "{}\n", true, "Generated test file");
        Assert.Throws<InvalidDataException>(
            () => GeneratedOutput.WriteOrVerifyText(path, "[]\n", true, "Generated test file"));
    }

    [Fact]
    public void StaleGeneratedOutputIsRejectedInVerifyAndDeletedWithMetaInCompile()
    {
        using var output = TemporaryContent.Empty();
        var worldDirectory = Path.Combine(output.Path, "Worlds", "removed-world");
        var stale = Path.Combine(worldDirectory, ContentLayout.WorldActorSpawnsFileName);
        Directory.CreateDirectory(worldDirectory);
        File.WriteAllText(stale, "{}\n");
        File.WriteAllText(stale + ".meta", "guid");
        File.WriteAllText(worldDirectory + ".meta", "guid");

        Assert.Throws<InvalidDataException>(
            () => GeneratedOutput.RemoveOrRejectStale([stale], true, "Compiled world actors"));
        Assert.True(File.Exists(stale));

        GeneratedOutput.RemoveOrRejectStale([stale], false, "Compiled world actors");

        Assert.False(File.Exists(stale));
        Assert.False(File.Exists(stale + ".meta"));
        Assert.False(Directory.Exists(worldDirectory));
        Assert.False(File.Exists(worldDirectory + ".meta"));
    }

    // The actor compiler writes the shared catalog and one spawn file per World. Anything else in
    // those folders, such as a world-actors.json of the older format, a World that no longer
    // exists, or a stray file next to the catalog, is stale; the .meta files of written files are not.
    [Fact]
    public void WorldActorOutputOutsideTheCatalogAndTheSpawnFilesIsStale()
    {
        using var output = TemporaryContent.Empty();
        var worldIds = new[] { "development-world-1", "development-world-2" };
        var catalog = ContentLayout.GeneratedActorCatalogPath(output.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(catalog)!);
        File.WriteAllText(catalog, "{}\n");
        File.WriteAllText(catalog + ".meta", "guid");
        foreach (var worldId in worldIds)
        {
            var spawns = ContentLayout.GeneratedWorldActorSpawnsPath(output.Path, worldId);
            Directory.CreateDirectory(Path.GetDirectoryName(spawns)!);
            File.WriteAllText(spawns, "{}\n");
            File.WriteAllText(spawns + ".meta", "guid");
            File.WriteAllText(Path.GetDirectoryName(spawns) + ".meta", "guid");
        }

        Assert.Empty(WorldActorContent.FindStaleOutputs(output.Path, worldIds));

        var worldDirectory = Path.GetDirectoryName(
            ContentLayout.GeneratedWorldActorSpawnsPath(output.Path, worldIds[0]))!;
        var oldFormat = Path.Combine(worldDirectory, "world-actors.json");
        File.WriteAllText(oldFormat, "{}\n");
        File.WriteAllText(oldFormat + ".meta", "guid");
        var removedWorld = Path.Combine(ContentLayout.GeneratedWorldsDirectory(output.Path), "removed-world");
        Directory.CreateDirectory(removedWorld);
        File.WriteAllText(removedWorld + ".meta", "guid");
        var strayCatalogFile = Path.Combine(ContentLayout.GeneratedActorsDirectory(output.Path), "old.actor-catalog.json");
        File.WriteAllText(strayCatalogFile, "{}\n");

        Assert.Equal(
            new[] { strayCatalogFile, removedWorld, oldFormat }.Order(StringComparer.Ordinal),
            WorldActorContent.FindStaleOutputs(output.Path, worldIds));
    }

    // A combat profile of content/actors/catalog.json written from a Power reads strictly, and the
    // actor compiler turns it into values: the Feral Wolf with Power 180 split evenly has 177
    // health and a hit of 15.92 every 1.8 s, 10-22 with the spread 40 %.
    [Fact]
    public void TheActorCatalogReadsACombatProfileWrittenFromAPower()
    {
        using var content = TemporaryContent.CopyOf(WorldActorTestData.ActorsDirectory);
        WriteFeralWolfPower(content.Path, string.Empty);

        var actors = WorldActorContent.LoadCatalog(content.Path);
        var power = actors.CombatProfiles.Single(profile => profile.Id == "mob.feral_wolf").Power;
        var compiled = Mmorpg.WorldData.Actors.WorldActorCompiler.CompileCatalog(actors, WorldActorTestData.ItemCatalog)
            .CombatProfiles.Single(profile => profile.Id == "mob.feral_wolf");

        Assert.NotNull(power);
        Assert.Equal((180, 40), (power.Value, power.DamageSpreadPercent));
        Assert.Equal([("health", 50), ("damage", 50)], power.Weights.Select(weight => (weight.Part, weight.Weight)));
        Assert.Null(actors.CombatProfiles.Single(profile => profile.Id == "mob.feral_alpha").Power);
        Assert.Equal((177, 10, 22), (compiled.MaximumHealth, compiled.MinimumDamage, compiled.MaximumDamage));
    }

    [Fact]
    public void APowerWithAnUnknownPropertyFailsToRead()
    {
        using var content = TemporaryContent.CopyOf(WorldActorTestData.ActorsDirectory);
        WriteFeralWolfPower(content.Path, "\n                \"shares\": 3,");

        var exception = Assert.Throws<InvalidDataException>(() => WorldActorContent.LoadCatalog(content.Path));

        Assert.Contains("shares", exception.Message, StringComparison.Ordinal);
    }

    // Rewrites the Feral Wolf's combat profile from its values to Power 180 split evenly, with
    // the extra text at the start of the power object.
    private static void WriteFeralWolfPower(string actorsDirectory, string extra)
    {
        var path = ContentLayout.CatalogPath(actorsDirectory);
        const string Values = "\"maximumHealth\": 50,";
        const string Damage = "\"minimumDamage\": 4,\n            \"maximumDamage\": 9,";
        const string Tail = "\"attackRange\": 1.5,\n            \"stats\": [],\n            \"statMultiplierPercent\": 100";
        var json = StrictContentJson.NormalizeLineEndings(File.ReadAllText(path));
        Assert.Contains(Values, json, StringComparison.Ordinal);
        Assert.Contains(Damage, json, StringComparison.Ordinal);
        Assert.Contains(Tail, json, StringComparison.Ordinal);
        json = json
            .Replace(Values, "\"maximumHealth\": 0,", StringComparison.Ordinal)
            .Replace(Damage, "\"minimumDamage\": 0,\n            \"maximumDamage\": 0,", StringComparison.Ordinal)
            .Replace(
                Tail,
                Tail + ",\n            \"power\": {" + extra
                + "\n                \"value\": 180,\n                \"damageSpreadPercent\": 40,"
                + "\n                \"weights\": [\n                    { \"part\": \"health\", \"weight\": 50 },"
                + "\n                    { \"part\": \"damage\", \"weight\": 50 }\n                ]\n            }",
                StringComparison.Ordinal);
        File.WriteAllText(path, json, new System.Text.UTF8Encoding(false));
    }

    private sealed class TemporaryContent : IDisposable
    {
        private TemporaryContent(string path)
        {
            Path = path;
        }

        public string Path { get; }

        public static TemporaryContent Empty()
        {
            var path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "MmorpgContentPipelineTests",
                Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(path);
            return new TemporaryContent(path);
        }

        public static TemporaryContent CopyOf(string sourceDirectory)
        {
            var content = Empty();
            foreach (var source in Directory.EnumerateFiles(
                         sourceDirectory,
                         "*",
                         SearchOption.AllDirectories))
            {
                var target = System.IO.Path.Combine(
                    content.Path,
                    System.IO.Path.GetRelativePath(sourceDirectory, source));
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target)!);
                File.Copy(source, target);
            }

            return content;
        }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, true);
            }
        }
    }
}
