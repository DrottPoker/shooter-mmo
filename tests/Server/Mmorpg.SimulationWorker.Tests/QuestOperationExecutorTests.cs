using Mmorpg.SimulationWorker.Combat;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Quests;
using Mmorpg.SimulationWorker.Sessions;
using Mmorpg.SimulationWorker.Tests.Realtime;

namespace Mmorpg.SimulationWorker.Tests;

// A kill credit whose answer was lost while GameService is away, as the last kills before an outage
// are: only one that may have counted for a quest leaves the quest log stale.
public sealed class QuestOperationExecutorTests
{
    private const string Wolf = "mob.feral_wolf";

    [Fact]
    public async Task ALostKillCreditThatNoStepAsksForLeavesTheQuestLogAndTheNextCorpseAlone()
    {
        using var context = new Context([]);

        var outcome = await context.CreditKillAsync();

        // The worker asks again later with the same operation, for the experience.
        Assert.True(outcome.Uncertain);
        Assert.Null(outcome.QuestLogChange);
        Assert.False(context.QuestLogs.IsStale(context.Session.CharacterId, context.Session.SimulationSessionId));
        Assert.Empty(context.GameService.QuestLogReads);

        // So the next wolf's corpse rolls no quest drop, which would wait for GameService.
        var roller = new QuestDropRoller(context.QuestLogs, RealtimeServerHarness.QuestCatalog);
        Assert.Empty(roller.Roll(context.Session, Wolf, new LowestRoll()));
    }

    [Fact]
    public async Task ALostKillCreditThatACurrentStepAsksForLeavesTheQuestLogStale()
    {
        using var context = new Context(
        [
            new SimulationActiveQuest(
                "quest.fixture.wolves",
                "hunt",
                DateTime.UtcNow,
                [new SimulationQuestObjectiveProgress("wolves", 1)])
        ]);

        var outcome = await context.CreditKillAsync();

        Assert.True(outcome.Uncertain);
        Assert.True(context.QuestLogs.IsStale(context.Session.CharacterId, context.Session.SimulationSessionId));
        Assert.Single(context.GameService.QuestLogReads);
    }

    private sealed class LowestRoll : ICombatRandom
    {
        public int NextInclusive(int minimum, int maximum) => minimum;
    }

    private sealed class Context : IDisposable
    {
        private readonly HttpClient httpClient;
        private readonly QuestOperationExecutor executor;

        public Context(IReadOnlyList<SimulationActiveQuest> active)
        {
            GameService.OnQuestOperation = (_, _, _) => throw new HttpRequestException("GameService is down.");
            GameService.OnQuestLog = (_, _, _) => throw new HttpRequestException("GameService is down.");
            httpClient = new HttpClient(GameService) { BaseAddress = new Uri("http://game-service.test") };
            executor = new QuestOperationExecutor(
                new GameServiceClient(httpClient),
                new CharacterItemStateStore(),
                new ActiveSimulationSessionStore(),
                QuestLogs,
                RealtimeServerHarness.QuestCatalog);
            QuestLogs.Register(
                Session.CharacterId,
                Session.SimulationSessionId,
                CharacterQuestLog.From(new SimulationQuestLogResponse(
                    Session.CharacterId,
                    RealtimeServerHarness.QuestCatalog.Revision,
                    3,
                    active,
                    [])));
        }

        public ScriptedGameServiceHandler GameService { get; } = new();

        public CharacterQuestLogStore QuestLogs { get; } = new();

        public ActiveSimulationSession Session { get; } = RealtimeTestSessions.Create();

        public Task<QuestOperationOutcome> CreditKillAsync()
        {
            return executor.ExecuteAsync(
                Session,
                new QuestOperation(
                    Guid.NewGuid(),
                    QuestOperationKinds.CreditMobKill,
                    null,
                    MobActorId: Wolf,
                    MobTags: ["wolf"],
                    ClientIntent: false,
                    MobLevel: 2,
                    MobExperiencePercent: 100),
                CancellationToken.None);
        }

        public void Dispose()
        {
            httpClient.Dispose();
        }
    }
}
