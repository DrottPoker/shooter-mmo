using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Quests.Contracts;
using Mmorpg.GameService.Testing;
using Mmorpg.Server.Common.Quests;
using Mmorpg.Testing;
using Mmorpg.WorldData.Quests;

namespace Mmorpg.GameService.Quests.Tests;

// The quest catalog mirror at startup: what it stores, and the catalog changes that stored
// quest state depends on, which stop the start instead of breaking the stored progress.
public sealed class QuestCatalogSeederIntegrationTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [PostgresIntegrationFact]
    public async Task TheStartMirrorsTheRevisionAndEveryQuestIdentity()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var definitions = context.Services.GetRequiredService<IQuestDefinitions>();

        await using var connection = await context.DataSource.OpenConnectionAsync();
        Assert.Equal(
            definitions.Revision,
            await connection.QuerySingleAsync<string>(
                "select revision from quest_catalogs where catalog_id = 'core';"));
        Assert.Equal(
            definitions.Quests.Select(quest => $"{quest.Id} {quest.StructuralFingerprint} active"),
            await MirroredQuestsAsync(context));
    }

    [PostgresIntegrationFact]
    public async Task ARestructuredQuestThatNobodyHasActiveIsMirroredAgain()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var catalog = FixtureCatalog();
        Quest(catalog, "quest.fixture.wolves").StructuralFingerprint = new string('a', 64);
        catalog.Revision = new string('b', 64);

        await SeedAsync(context, catalog);

        await using var connection = await context.DataSource.OpenConnectionAsync();
        Assert.Equal(
            new string('b', 64),
            await connection.QuerySingleAsync<string>("select revision from quest_catalogs where catalog_id = 'core';"));
        Assert.Contains($"quest.fixture.wolves {new string('a', 64)} active", await MirroredQuestsAsync(context));
    }

    [PostgresIntegrationFact]
    public async Task ARestructuredQuestThatACharacterHasActiveStopsTheStart()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await AcceptAsync(context, "quest.fixture.wolves", "hunt", ["wolves"]);
        var mirrored = await MirroredQuestsAsync(context);
        var catalog = FixtureCatalog();
        Quest(catalog, "quest.fixture.wolves").StructuralFingerprint = new string('a', 64);
        catalog.Revision = new string('b', 64);

        var exception = await Assert.ThrowsAsync<QuestCatalogCompatibilityException>(() => SeedAsync(context, catalog));

        Assert.Contains("'quest.fixture.wolves' changed its steps or objectives", exception.Message, StringComparison.Ordinal);
        Assert.Equal(mirrored, await MirroredQuestsAsync(context));
    }

    [PostgresIntegrationFact]
    public async Task ARemovedQuestMustBeRetiredAndNeverReturns()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var removed = FixtureCatalog();
        removed.Quests = removed.Quests.Where(quest => quest.Id != "quest.fixture.ore_run").ToArray();
        removed.Revision = new string('b', 64);
        var retired = FixtureCatalog();
        retired.Quests = retired.Quests.Where(quest => quest.Id != "quest.fixture.ore_run").ToArray();
        retired.RetiredQuestIds = ["quest.fixture.ore_run"];
        retired.Revision = new string('c', 64);

        var missing = await Assert.ThrowsAsync<QuestCatalogCompatibilityException>(() => SeedAsync(context, removed));
        await SeedAsync(context, retired);
        var reused = await Assert.ThrowsAsync<QuestCatalogCompatibilityException>(() => SeedAsync(context, FixtureCatalog()));

        Assert.Contains("'quest.fixture.ore_run' is missing from the quest catalog", missing.Message, StringComparison.Ordinal);
        Assert.Contains(
            $"quest.fixture.ore_run {Quest(FixtureCatalog(), "quest.fixture.ore_run").StructuralFingerprint} retired",
            await MirroredQuestsAsync(context));
        Assert.Contains("Retired quest id 'quest.fixture.ore_run' cannot be reused", reused.Message, StringComparison.Ordinal);
    }

    [PostgresIntegrationFact]
    public async Task RetiringAQuestThatACharacterHasActiveStopsTheStart()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await AcceptAsync(context, "quest.fixture.ore_run", "deliver", []);
        var retired = FixtureCatalog();
        retired.Quests = retired.Quests.Where(quest => quest.Id != "quest.fixture.ore_run").ToArray();
        retired.RetiredQuestIds = ["quest.fixture.ore_run"];
        retired.Revision = new string('c', 64);

        var exception = await Assert.ThrowsAsync<QuestCatalogCompatibilityException>(() => SeedAsync(context, retired));

        Assert.Contains("'quest.fixture.ore_run' is retired while characters have it active", exception.Message, StringComparison.Ordinal);
    }

    // A database that first sees a quest after its retirement keeps a tombstone, so the id
    // can never return there either.
    [PostgresIntegrationFact]
    public async Task ARetiredIdThatWasNeverMirroredBecomesATombstone()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var retiredBeforeThisDatabase = FixtureCatalog();
        retiredBeforeThisDatabase.RetiredQuestIds = ["quest.fixture.legacy"];
        retiredBeforeThisDatabase.Revision = new string('b', 64);
        var returning = FixtureCatalog();
        var legacy = Quest(FixtureCatalog(), "quest.fixture.wolves");
        legacy.Id = "quest.fixture.legacy";
        returning.Quests = [.. returning.Quests, legacy];
        returning.Revision = new string('c', 64);

        await SeedAsync(context, retiredBeforeThisDatabase);
        var reused = await Assert.ThrowsAsync<QuestCatalogCompatibilityException>(() => SeedAsync(context, returning));

        Assert.Contains("quest.fixture.legacy - retired", await MirroredQuestsAsync(context));
        Assert.Contains("Retired quest id 'quest.fixture.legacy' cannot be reused", reused.Message, StringComparison.Ordinal);
    }

    // The revision covers every quest identity, so an unchanged one is neither checked nor
    // written, even when the catalog in hand would be refused.
    [PostgresIntegrationFact]
    public async Task AnUnchangedRevisionIsNeitherCheckedNorWritten()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var mirrored = await MirroredQuestsAsync(context);
        var removed = FixtureCatalog();
        removed.Quests = removed.Quests.Where(quest => quest.Id != "quest.fixture.ore_run").ToArray();

        await SeedAsync(context, removed);

        Assert.Equal(mirrored, await MirroredQuestsAsync(context));
    }

    // Only new progress moves a quest on, so the start moves a quest whose step a lowered count
    // completes, which no later kill or talk would do.
    [PostgresIntegrationFact]
    public async Task ALoweredCountMovesAQuestPastTheStepItCompletes()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var questLog = context.Services.GetRequiredService<ICharacterQuestLog>();
        var characterId = await AcceptErrandAsync(context, questLog, ore: 1);
        var revisionBefore = (await QuestLogTestDatabase.ReadAsync(context, questLog, characterId)).Revision;
        var catalog = FixtureCatalog();
        Objective(catalog, "quest.fixture.errand", "ore").Count = 1;
        catalog.Revision = new string('c', 64);

        await SeedAsync(context, catalog);

        var state = await QuestLogTestDatabase.ReadAsync(context, questLog, characterId);
        var errand = Assert.Single(state.ActiveQuests);
        Assert.Equal("return", errand.StepId);
        Assert.Empty(errand.Progress);
        Assert.True(state.Revision > revisionBefore);
    }

    [PostgresIntegrationFact]
    public async Task AStepThatTheChangedCatalogLeavesOpenKeepsItsProgress()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var questLog = context.Services.GetRequiredService<ICharacterQuestLog>();
        var characterId = await AcceptErrandAsync(context, questLog, ore: 1);
        var before = await QuestLogTestDatabase.ReadAsync(context, questLog, characterId);
        var catalog = FixtureCatalog();
        Objective(catalog, "quest.fixture.errand", "report").Text = "Report the mining to the Quartermaster";
        catalog.Revision = new string('c', 64);

        await SeedAsync(context, catalog);

        var state = await QuestLogTestDatabase.ReadAsync(context, questLog, characterId);
        var errand = Assert.Single(state.ActiveQuests);
        Assert.Equal("work", errand.StepId);
        Assert.Equal(1, errand.Progress["ore"]);
        Assert.Equal(before.Revision, state.Revision);
    }

    // A character that left with an active quest may come back with it.
    [PostgresIntegrationFact]
    public async Task AQuestThatIsActiveInAPackageStopsTheStart()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await AcceptAsync(context, "quest.fixture.wolves", "hunt", []);
        await MovedCharacters.LeaveAsync(context, player);
        var restructured = FixtureCatalog();
        Quest(restructured, "quest.fixture.wolves").StructuralFingerprint = new string('a', 64);
        restructured.Revision = new string('b', 64);
        var retired = FixtureCatalog();
        retired.Quests = retired.Quests.Where(quest => quest.Id != "quest.fixture.wolves").ToArray();
        retired.RetiredQuestIds = ["quest.fixture.wolves"];
        retired.Revision = new string('c', 64);

        var changed = await Assert.ThrowsAsync<QuestCatalogCompatibilityException>(() => SeedAsync(context, restructured));
        var gone = await Assert.ThrowsAsync<QuestCatalogCompatibilityException>(() => SeedAsync(context, retired));
        Assert.Contains("'quest.fixture.wolves' changed its steps or objectives", changed.Message, StringComparison.Ordinal);
        Assert.Contains("'quest.fixture.wolves' is retired while characters have it active", gone.Message, StringComparison.Ordinal);

        await MovedCharacters.ForgetPackagesAsync(context);
        await SeedAsync(context, restructured);
    }

    // The group that the character comes to counts less for the step than the one that it left.
    [PostgresIntegrationFact]
    public async Task ACharacterThatArrivesMovesPastAStepThatALoweredCountCompletes()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var questLog = context.Services.GetRequiredService<ICharacterQuestLog>();
        var player = await context.RegisterPlayerAsync();
        await AcceptErrandAsync(context, questLog, player.Character.Id, ore: 1);
        var package = await MovedCharacters.LeaveAsync(context, player);

        // The definitions of this context alone.
        context.Services.GetRequiredService<IQuestDefinitions>().Find("quest.fixture.errand")!
            .Steps.SelectMany(step => step.Objectives).Single(objective => objective.Id == "ore").Count = 1;

        await MovedCharacters.ComeBackAsync(context, player, package);

        var errand = Assert.Single((await QuestLogTestDatabase.ReadAsync(context, questLog, player.Character.Id)).ActiveQuests);
        Assert.Equal("return", errand.StepId);
        Assert.Empty(errand.Progress);
    }

    private static async Task<Guid> AcceptErrandAsync(
        PostgresIntegrationTestContext context,
        ICharacterQuestLog questLog,
        int ore)
    {
        var characterId = (await context.RegisterPlayerAsync()).Character.Id;
        await AcceptErrandAsync(context, questLog, characterId, ore);
        return characterId;
    }

    private static async Task AcceptErrandAsync(
        PostgresIntegrationTestContext context,
        ICharacterQuestLog questLog,
        Guid characterId,
        int ore)
    {
        await QuestLogTestDatabase.WriteAsync(context, scope => questLog.AcceptAsync(
            scope, characterId, "quest.fixture.errand", "work", ["ore", "hand_over", "report"], None));
        await QuestLogTestDatabase.WriteAsync(context, scope => questLog.SetProgressAsync(
            scope,
            characterId,
            "quest.fixture.errand",
            new Dictionary<string, int>(StringComparer.Ordinal) { ["ore"] = ore, ["hand_over"] = 1, ["report"] = 1 },
            None));
    }

    private static QuestObjectiveDefinition Objective(
        QuestCatalogRuntimeDocument catalog,
        string questId,
        string objectiveId)
    {
        return Quest(catalog, questId).Steps.SelectMany(step => step.Objectives).Single(objective => objective.Id == objectiveId);
    }

    private static QuestCatalogRuntimeDocument FixtureCatalog()
    {
        return QuestCatalogFileLoader.Load(RepositoryPaths.QuestCatalogFixtureRuntimePath);
    }

    private static QuestDefinition Quest(QuestCatalogRuntimeDocument catalog, string questId)
    {
        return catalog.Quests.Single(quest => quest.Id == questId);
    }

    // The seeder trusts the loaded catalog, so a test may hand it changed hashes directly. A
    // changed catalog gets another revision, because the seeder skips an unchanged revision.
    private static Task SeedAsync(PostgresIntegrationTestContext context, QuestCatalogRuntimeDocument catalog)
    {
        var definitions = new QuestDefinitions(catalog);
        return new QuestCatalogSeeder(
            context.DataSource,
            definitions,
            new CompletedQuestSteps(definitions, new CharacterQuestLog()),
            context.Services.GetRequiredService<ICharacterProgression>(),
            NullLogger<QuestCatalogSeeder>.Instance).SeedAsync(None);
    }

    private static async Task<IntegrationPlayer> AcceptAsync(
        PostgresIntegrationTestContext context,
        string questId,
        string stepId,
        string[] objectiveIds)
    {
        var player = await context.RegisterPlayerAsync();
        var questLog = context.Services.GetRequiredService<ICharacterQuestLog>();
        await QuestLogTestDatabase.WriteAsync(context, scope => questLog.AcceptAsync(
            scope, player.Character.Id, questId, stepId, objectiveIds, None));
        return player;
    }

    private static async Task<IReadOnlyList<string>> MirroredQuestsAsync(PostgresIntegrationTestContext context)
    {
        await using var connection = await context.DataSource.OpenConnectionAsync();
        return (await connection.QueryAsync<string>(
                """
                select id || ' ' || coalesce(structural_fingerprint, '-') || ' '
                       || case when retired_at is null then 'active' else 'retired' end
                from quest_definitions
                order by id;
                """))
            .ToArray();
    }
}
