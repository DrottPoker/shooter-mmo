using System.Net;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.WorldData.Actors;
using Mmorpg.WorldData.Quests;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// A credited kill of a Mob that gives experience, or that the player's quest log asks for, commits
// in the player's lane, at the place it took at the kill, also across a reconnect and for the
// lingering body of a player who left. It names the Mob's level and experience percent, asks again
// with the same operation after an uncertain answer, and commits before the player's session or
// the worker ends. The quests it advanced reach the player without an operation.
[Collection(nameof(RealtimeQuestCreditTests))]
public sealed class RealtimeQuestCreditTests
{
    private const string Wolves = "quest.fixture.wolves";

    [Fact]
    public async Task ACreditedKillCountsForTheTaggersQuestAndReachesThePlayer()
    {
        await using var harness = Create();
        var archer = AddArcher(harness, "Quest Hunter");
        harness.GameService.OnQuestLog = (_, request, _) => Task.FromResult(
            ScriptedGameServiceHandler.QuestLog(request.CharacterId, 3, Hunting(0)));
        harness.GameService.OnQuestOperation = (_, request, _) => Task.FromResult(KillCounted(request, 4, 1));
        await harness.StartAsync();
        var client = await harness.JoinAsync(archer);
        var wolf = await WaitForWolfAsync(harness, client);

        client.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(() => QuestChanges(client).Count == 1, "the counted kill");

        var credit = Assert.Single(harness.GameService.QuestOperations);
        Assert.Equal(("credit_mob_kill", "mob.feral_wolf"), (credit.OperationKind, credit.MobActorId));
        Assert.Null(credit.QuestId);
        Assert.Null(credit.QuestNpcActorId);
        var definition = harness.WorldActorDocument!.Catalog.Actors.Single(actor => actor.Id == "mob.feral_wolf");
        Assert.Equal(definition.Tags, credit.MobTags);
        Assert.Equal((definition.Level, definition.ExperiencePercent), (credit.MobLevel, credit.MobExperiencePercent));
        Assert.Equal(4, credit.OperationId.Version);
        var change = QuestChanges(client)[0];
        Assert.Equal((Guid.Empty, 3L, 4L, false), (change.OperationId, change.PreviousQuestLogRevision, change.QuestLogRevision, change.ReloadRequired));
        Assert.Equal(1, change.Quests[0].Objectives[0].Progress);
    }

    // GameService grants the kill's experience and changes no quest, so the quest log keeps its
    // revision and the client hears of no quest change.
    [Fact]
    public async Task AKillThatNoQuestAsksForSendsACreditForItsExperience()
    {
        await using var harness = Create();
        var archer = AddArcher(harness, "Questless Hunter");
        harness.GameService.OnQuestOperation = (_, request, _) => Task.FromResult(
            ScriptedGameServiceHandler.CommittedQuestOperation(request, 0, 0));
        await harness.StartAsync();
        var client = await harness.JoinAsync(archer);
        var wolf = await WaitForWolfAsync(harness, client);

        client.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(() => harness.GameService.QuestOperations.Count == 1, "the credit of the kill");
        await harness.PollForAsync(TimeSpan.FromMilliseconds(300));

        var credit = Assert.Single(harness.GameService.QuestOperations);
        var definition = harness.WorldActorDocument!.Catalog.Actors.Single(actor => actor.Id == "mob.feral_wolf");
        Assert.True(definition.ExperiencePercent > 0);
        Assert.Equal(
            ("credit_mob_kill", "mob.feral_wolf", definition.Level, definition.ExperiencePercent),
            (credit.OperationKind, credit.MobActorId, credit.MobLevel, credit.MobExperiencePercent));
        Assert.Empty(QuestChanges(client));
    }

    [Fact]
    public async Task AKillOfAMobWithoutExperienceThatNoQuestAsksForSendsNoCredit()
    {
        await using var harness = Create(wolfExperiencePercent: 0);
        var archer = AddArcher(harness, "Questless Pacifist");
        await harness.StartAsync();
        var client = await harness.JoinAsync(archer);
        var wolf = await WaitForWolfAsync(harness, client);

        client.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(
            () => Events(client).Any(value => value.Kind == RealtimeCombatEventKind.Died && value.TargetEntityId == wolf.EntityId),
            "the wolf to die");
        await harness.PollForAsync(TimeSpan.FromMilliseconds(300));

        Assert.Empty(harness.GameService.QuestOperations);
        Assert.Empty(QuestChanges(client));
    }

    // A kill of a Mob that gives no experience still counts for a quest that asks for it.
    [Fact]
    public async Task AKillOfAMobWithoutExperienceStillCountsForTheQuest()
    {
        await using var harness = Create(wolfExperiencePercent: 0);
        var archer = AddArcher(harness, "Dutiful Pacifist");
        harness.GameService.OnQuestLog = (_, request, _) => Task.FromResult(
            ScriptedGameServiceHandler.QuestLog(request.CharacterId, 3, Hunting(0)));
        harness.GameService.OnQuestOperation = (_, request, _) => Task.FromResult(KillCounted(request, 4, 1));
        await harness.StartAsync();
        var client = await harness.JoinAsync(archer);
        var wolf = await WaitForWolfAsync(harness, client);

        client.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(() => QuestChanges(client).Count == 1, "the counted kill");

        var credit = Assert.Single(harness.GameService.QuestOperations);
        Assert.Equal(("credit_mob_kill", 0), (credit.OperationKind, credit.MobExperiencePercent));
    }

    [Fact]
    public async Task AnUncertainCreditAsksAgainWithTheSameOperationUntilItCommits()
    {
        await using var harness = Create();
        var archer = AddArcher(harness, "Patient Hunter");
        harness.GameService.OnQuestLog = (_, request, _) => Task.FromResult(
            ScriptedGameServiceHandler.QuestLog(request.CharacterId, 3, Hunting(0)));
        var calls = 0;
        harness.GameService.OnQuestOperation = (_, request, _) => Interlocked.Increment(ref calls) <= 3
            ? throw new HttpRequestException("The answer was lost.")
            : Task.FromResult(KillCounted(request, 4, 1));
        await harness.StartAsync();
        var client = await harness.JoinAsync(archer);
        var wolf = await WaitForWolfAsync(harness, client);

        client.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(
            () => QuestChanges(client).Any(change => !change.ReloadRequired),
            "the kill to count after the retries");

        Assert.Equal(4, harness.GameService.QuestOperations.Count);
        Assert.Single(harness.GameService.QuestOperations.Select(operation => operation.OperationId).Distinct());
        var counted = QuestChanges(client).Single(change => !change.ReloadRequired);
        Assert.Equal((3L, 4L), (counted.PreviousQuestLogRevision, counted.QuestLogRevision));
        Assert.True(harness.QuestLogs!.TryGet(archer.CharacterId, archer.SimulationSessionId, out var log));
        Assert.Equal(1, log!.ActiveQuests[Wolves].Progress["wolves"]);
    }

    // GameService rolls a transaction back when concurrent database work times it out and
    // releases the operation, so the credit asks again with the same operation until it commits.
    [Fact]
    public async Task ACreditThatTheDatabaseRolledBackAsksAgainUntilItCommits()
    {
        await using var harness = Create();
        var archer = AddArcher(harness, "Contended Hunter");
        harness.GameService.OnQuestLog = (_, request, _) => Task.FromResult(
            ScriptedGameServiceHandler.QuestLog(request.CharacterId, 3, Hunting(0)));
        var calls = 0;
        harness.GameService.OnQuestOperation = (_, request, _) => Task.FromResult(
            Interlocked.Increment(ref calls) <= 3
                ? ScriptedGameServiceHandler.Problem(
                    HttpStatusCode.Conflict,
                    "item_transaction_timeout",
                    "The item transaction was aborted by concurrent database work. Retry it.")
                : KillCounted(request, 4, 1));
        await harness.StartAsync();
        var client = await harness.JoinAsync(archer);
        var wolf = await WaitForWolfAsync(harness, client);

        client.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(
            () => QuestChanges(client).Any(change => !change.ReloadRequired),
            "the kill to count after the rolled back attempts");

        Assert.Equal(4, harness.GameService.QuestOperations.Count);
        Assert.Single(harness.GameService.QuestOperations.Select(operation => operation.OperationId).Distinct());
        Assert.True(harness.QuestLogs!.TryGet(archer.CharacterId, archer.SimulationSessionId, out var log));
        Assert.Equal(1, log!.ActiveQuests[Wolves].Progress["wolves"]);
    }

    // A leave is accepted at once and leaves a body; the credit of the last kill still commits
    // without a peer, and the session is not released before it.
    [Fact]
    public async Task ALeaveIsAcceptedAtOnceAndTheCreditOfTheLastKillStillCommits()
    {
        await using var harness = Create();
        var archer = AddArcher(harness, "Leaving Hunter");
        var gate = new TestGate();
        var releasesAtCredit = -1;
        harness.GameService.OnQuestLog = (_, request, _) => Task.FromResult(
            ScriptedGameServiceHandler.QuestLog(request.CharacterId, 3, Hunting(0)));
        harness.GameService.OnQuestOperation = async (_, request, _) =>
        {
            await gate.WaitAsync();
            releasesAtCredit = harness.GameService.ReleaseCount;
            return KillCounted(request, 4, 1);
        };
        await harness.StartAsync();
        try
        {
            var client = await harness.JoinAsync(archer);
            var wolf = await WaitForWolfAsync(harness, client);
            client.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
            await harness.PollUntilAsync(() => gate.HasEntered, "the credit to reach GameService");

            client.SendLeave(client.JoinAccepted!.SimulationSessionId);
            await harness.PollUntilAsync(() => client.Has(RealtimeMessageType.LeaveAccepted), "the leave");
            Assert.Equal(0, harness.GameService.ReleaseCount);

            gate.Release();
            await harness.PollUntilAsync(() => Volatile.Read(ref releasesAtCredit) >= 0, "the credit to commit");
            await harness.PollForAsync(TimeSpan.FromMilliseconds(300));
            Assert.Equal(0, releasesAtCredit);
            Assert.Single(harness.GameService.QuestOperations);
            Assert.Equal(0, harness.GameService.ReleaseCount);
        }
        finally
        {
            gate.Release();
        }
    }

    // A player who left stays in the world as a body, so a wolf that it tagged and another player
    // killed counts for its quests, committed after the arrows it shot.
    [Fact]
    public async Task AKillOfAMobThatALingeringBodyTaggedCountsForTheBody()
    {
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            EnableWorldActors = true,
            EnableQuests = true,
            WorldActorDocument = WolfNextToTheSpawn(respawnSeconds: 30f),
            ItemCatalog = TestCatalog(minimumDamage: 10, maximumDamage: 10, attackIntervalSeconds: 1f),
            CombatRules = TestRules(respawnSeconds: 30f),
            CombatRandom = new LowestRoll()
        });
        var tagger = AddArcher(harness, "Departing Tagger");
        var finisher = AddArcher(harness, "Staying Finisher");
        var gate = new TestGate();
        harness.GameService.OnQuestLog = (_, request, _) => Task.FromResult(
            ScriptedGameServiceHandler.QuestLog(request.CharacterId, 3, Hunting(0)));
        harness.GameService.OnQuestOperation = (_, request, _) => Task.FromResult(KillCounted(request, 4, 1));

        // The arrows of the tagger commit only once the gate opens, so the credit waits for them.
        harness.GameService.OnAmmunitionConsumption = async (simulationSessionId, request, _) =>
        {
            if (simulationSessionId == tagger.SimulationSessionId)
            {
                await gate.WaitAsync();
            }

            return harness.GameService.DefaultAmmunitionConsumption(request);
        };
        await harness.StartAsync();
        try
        {
            var taggerClient = await harness.JoinAsync(tagger);
            var finisherClient = await harness.JoinAsync(finisher);
            var wolf = await WaitForWolfAsync(harness, taggerClient);
            var taggerEntityId = taggerClient.JoinAccepted!.ControlledEntityId;

            taggerClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
            await harness.PollUntilAsync(
                () => States(finisherClient).Any(value => value.EntityId == wolf.EntityId && value.TaggedByEntityId == taggerEntityId),
                "the tagger to tag the wolf");
            taggerClient.SendLeave(taggerClient.JoinAccepted!.SimulationSessionId);
            await harness.PollUntilAsync(() => taggerClient.Has(RealtimeMessageType.LeaveAccepted), "the leave");
            await harness.PollUntilAsync(() => gate.HasEntered, "the body to commit the arrows of the tagger");

            finisherClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
            await harness.PollUntilAsync(
                () => Events(finisherClient).Any(value => value.Kind == RealtimeCombatEventKind.Died && value.TargetEntityId == wolf.EntityId),
                "the finisher to kill the wolf");
            await harness.PollForAsync(TimeSpan.FromMilliseconds(300));
            Assert.Empty(harness.GameService.QuestOperations);

            gate.Release();
            await harness.PollUntilAsync(() => harness.GameService.QuestOperations.Count == 1, "the credit of the body");
            var credit = Assert.Single(harness.GameService.QuestOperations);
            Assert.Equal(("credit_mob_kill", tagger.CharacterId), (credit.OperationKind, credit.CharacterId));
            Assert.Equal(0, harness.GameService.ReleaseCount);
        }
        finally
        {
            gate.Release();
        }
    }

    // An abandon that the player sends after a kill waits for the kill's credit, so a kill of the
    // abandoned run never counts for the next one.
    [Fact]
    public async Task AQuestIntentSentAfterAKillWaitsForItsCredit()
    {
        await using var harness = Create(wolfRespawnSeconds: 0.5f);
        var archer = AddArcher(harness, "Orderly Hunter");
        var gate = new TestGate();
        ScriptGatedCredits(harness, gate);
        await harness.StartAsync();
        try
        {
            var client = await harness.JoinAsync(archer);
            await KillTwoWolvesAsync(harness, client, gate);
            client.Send(RealtimeProtocol.EncodeQuestIntent(
                RealtimeQuestIntent.CreateAbandon(Guid.NewGuid(), Wolves)));
            await harness.PollForAsync(TimeSpan.FromMilliseconds(300));

            gate.Release();
            await harness.PollUntilAsync(() => harness.GameService.QuestOperations.Count == 3, "every quest operation");

            Assert.Equal(
                ["credit_mob_kill", "credit_mob_kill", "abandon_quest"],
                harness.GameService.QuestOperations.Select(operation => operation.OperationKind));
        }
        finally
        {
            gate.Release();
        }
    }

    // A kill while the accept of its quest is in flight waits for the accept, and then counts by
    // the quest log the accept left.
    [Fact]
    public async Task AKillDuringAnAcceptCountsForTheAcceptedQuest()
    {
        await using var harness = Create();
        var archer = AddArcher(harness, "Eager Hunter");
        var gate = new TestGate();
        ScriptGatedAccept(harness, gate);
        await harness.StartAsync();
        try
        {
            var client = await harness.JoinAsync(archer);
            await AcceptTheHuntAtMiraAsync(harness, client, archer);
            await harness.PollUntilAsync(() => gate.HasEntered, "the accept to reach GameService");
            await KillTheWolfAsync(harness, client);
            await harness.PollForAsync(TimeSpan.FromMilliseconds(300));
            Assert.Single(harness.GameService.QuestOperations);

            gate.Release();
            await harness.PollUntilAsync(() => harness.GameService.QuestOperations.Count == 2, "the credit after the accept");

            Assert.Equal(
                ["accept_quest", "credit_mob_kill"],
                harness.GameService.QuestOperations.Select(operation => operation.OperationKind));
            await harness.PollUntilAsync(
                () => QuestChanges(client).Any(change => change.OperationId == Guid.Empty),
                "the counted kill on the client");
        }
        finally
        {
            gate.Release();
        }
    }

    // A reconnect while the credits wait behind a quest intent of the old client keeps the new
    // client's lane closed until that intent ends, and then starts the credits there.
    [Fact]
    public async Task AReconnectKeepsTheCreditsBehindTheOldClientsIntent()
    {
        await using var harness = Create(wolfRespawnSeconds: 0.5f);
        var archer = AddArcher(harness, "Hasty Hunter");
        var gate = new TestGate();
        var kills = 0;
        harness.GameService.OnQuestLog = (_, request, _) => Task.FromResult(
            ScriptedGameServiceHandler.QuestLog(request.CharacterId, 3, Hunting(0)));
        harness.GameService.OnQuestOperation = async (_, request, _) =>
        {
            if (request.OperationKind != "abandon_quest")
            {
                var kill = Interlocked.Increment(ref kills);
                return KillCounted(request, 3 + kill, kill);
            }

            await gate.WaitAsync();
            return ScriptedGameServiceHandler.Problem(HttpStatusCode.Conflict, "quest_not_active", "The quest is not active.");
        };
        await harness.StartAsync();
        try
        {
            var first = await harness.JoinAsync(archer, "first");
            first.Send(RealtimeProtocol.EncodeQuestIntent(
                RealtimeQuestIntent.CreateAbandon(Guid.NewGuid(), Wolves)));
            await harness.PollUntilAsync(() => gate.HasEntered, "the abandon to reach GameService");
            await KillTwoWolvesAsync(harness, first, gate);
            Assert.Single(harness.GameService.QuestOperations);

            var second = await ReconnectAsync(harness, archer);
            await harness.PollForAsync(TimeSpan.FromMilliseconds(300));
            Assert.Single(harness.GameService.QuestOperations);

            gate.Release();
            await harness.PollUntilAsync(() => harness.GameService.QuestOperations.Count == 3, "both credits");

            Assert.Equal(
                ["abandon_quest", "credit_mob_kill", "credit_mob_kill"],
                harness.GameService.QuestOperations.Select(operation => operation.OperationKind));
            Assert.Null(second.ServerDisconnect);
        }
        finally
        {
            gate.Release();
        }
    }

    // A reconnect while an accept is in flight keeps the kill's credit behind it, so the kill
    // counts for the accepted quest on the new client's lane.
    [Fact]
    public async Task AReconnectDuringAnAcceptKeepsTheKillsCreditBehindIt()
    {
        await using var harness = Create();
        var archer = AddArcher(harness, "Restless Taker");
        var gate = new TestGate();
        ScriptGatedAccept(harness, gate);
        await harness.StartAsync();
        try
        {
            var first = await harness.JoinAsync(archer, "first");
            await AcceptTheHuntAtMiraAsync(harness, first, archer);
            await harness.PollUntilAsync(() => gate.HasEntered, "the accept to reach GameService");
            await KillTheWolfAsync(harness, first);

            var second = await ReconnectAsync(harness, archer);
            await harness.PollForAsync(TimeSpan.FromMilliseconds(300));
            Assert.Single(harness.GameService.QuestOperations);

            gate.Release();
            await harness.PollUntilAsync(() => harness.GameService.QuestOperations.Count == 2, "the credit after the accept");

            Assert.Equal(
                ["accept_quest", "credit_mob_kill"],
                harness.GameService.QuestOperations.Select(operation => operation.OperationKind));
            await harness.PollUntilAsync(
                () => QuestChanges(second).Any(change => change.OperationId == Guid.Empty),
                "the counted kill on the new client");
        }
        finally
        {
            gate.Release();
        }
    }

    // A reconnect from another client keeps both credits ahead of the new client's operations:
    // the one in flight holds the new client's lane, and the one that waited behind it keeps its
    // place.
    [Fact]
    public async Task AReconnectKeepsThePendingCreditsAheadOfTheNewClient()
    {
        await using var harness = Create(wolfRespawnSeconds: 0.5f);
        var archer = AddArcher(harness, "Restless Hunter");
        var gate = new TestGate();
        ScriptGatedCredits(harness, gate);
        await harness.StartAsync();
        try
        {
            var first = await harness.JoinAsync(archer, "first");
            await KillTwoWolvesAsync(harness, first, gate);
            var second = await ReconnectAsync(harness, archer);
            second.Send(RealtimeProtocol.EncodeQuestIntent(
                RealtimeQuestIntent.CreateAbandon(Guid.NewGuid(), Wolves)));
            await harness.PollForAsync(TimeSpan.FromMilliseconds(300));
            Assert.Single(harness.GameService.QuestOperations);

            gate.Release();
            await harness.PollUntilAsync(() => harness.GameService.QuestOperations.Count == 3, "every quest operation");

            Assert.Equal(
                ["credit_mob_kill", "credit_mob_kill", "abandon_quest"],
                harness.GameService.QuestOperations.Select(operation => operation.OperationKind));
            await harness.PollUntilAsync(
                () => QuestChanges(second).Count(change => change.OperationId == Guid.Empty) == 2,
                "both credits on the new client");
        }
        finally
        {
            gate.Release();
        }
    }

    // A body that dies while the credit of its last kill is in flight commits the credit and then
    // its death, in the order of its lane, and goes once its death committed.
    [Fact]
    public async Task ABodyThatDiesWhileItsCreditIsInFlightCommitsBothAndGoes()
    {
        await using var harness = Create(playerVersusPlayer: true);
        var hunter = AddArcher(harness, "Doomed Hunter");
        var rival = AddArcher(harness, "Rival Archer");
        var gate = new TestGate();
        harness.GameService.OnQuestLog = (_, request, _) => Task.FromResult(request.CharacterId == hunter.CharacterId
            ? ScriptedGameServiceHandler.QuestLog(request.CharacterId, 3, Hunting(0))
            : ScriptedGameServiceHandler.QuestLog(request.CharacterId, 0));
        harness.GameService.OnQuestOperation = async (_, request, _) =>
        {
            await gate.WaitAsync();
            return KillCounted(request, 4, 1);
        };
        await harness.StartAsync();
        try
        {
            var hunterClient = await harness.JoinAsync(hunter);
            var rivalClient = await harness.JoinAsync(rival);
            var wolf = await WaitForWolfAsync(harness, hunterClient);
            hunterClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
            await harness.PollUntilAsync(() => gate.HasEntered, "the credit to reach GameService");
            hunterClient.SendLeave(hunterClient.JoinAccepted!.SimulationSessionId);
            await harness.PollUntilAsync(() => hunterClient.Has(RealtimeMessageType.LeaveAccepted), "the leave");
            var hunterEntityId = hunterClient.JoinAccepted.ControlledEntityId;
            await harness.PollUntilAsync(
                () => States(rivalClient).Any(value => value.EntityId == hunterEntityId),
                "the hunter to appear for the rival");

            rivalClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), hunterEntityId));
            await harness.PollUntilAsync(
                () => Events(rivalClient).Any(value => value.Kind == RealtimeCombatEventKind.Died && value.TargetEntityId == hunterEntityId),
                "the body to die");
            await harness.PollForAsync(TimeSpan.FromMilliseconds(300));
            Assert.Empty(harness.GameService.PlayerDeaths);
            Assert.DoesNotContain(rivalClient.Despawns, despawn => despawn.EntityId == hunterEntityId);

            gate.Release();
            await harness.PollUntilAsync(
                () => rivalClient.Despawns.Any(despawn => despawn.EntityId == hunterEntityId),
                "the dead body to go");
            await harness.PollUntilAsync(
                () => harness.GameService.Releases.Any(release => release.SimulationSessionId == hunter.SimulationSessionId),
                "the release of the hunter");
            Assert.Single(harness.GameService.PlayerDeaths);
            Assert.Single(harness.GameService.QuestOperations);
            Assert.Equal("died", rivalClient.Despawns.Single(despawn => despawn.EntityId == hunterEntityId).Reason);
        }
        finally
        {
            gate.Release();
        }
    }

    [Fact]
    public async Task AStoppingWorkerCountsTheKillsThatWaitInTheLane()
    {
        await using var harness = Create(wolfRespawnSeconds: 0.5f);
        var archer = AddArcher(harness, "Last Call Hunter");
        var gate = new TestGate();
        ScriptGatedCredits(harness, gate);
        await harness.StartAsync();
        try
        {
            var client = await harness.JoinAsync(archer);
            await KillTwoWolvesAsync(harness, client, gate);
            Assert.Single(harness.GameService.QuestOperations);

            // The first credit's answer arrives while the worker stops, so only the second one
            // waits in the lane.
            var stopping = harness.StopAsync();
            gate.Release();
            await stopping;

            Assert.Equal(2, harness.GameService.QuestOperations.Count);
            Assert.Equal(2, harness.GameService.QuestOperations.Select(operation => operation.OperationId).Distinct().Count());
            Assert.All(harness.GameService.QuestOperations, operation => Assert.Equal("mob.feral_wolf", operation.MobActorId));
        }
        finally
        {
            gate.Release();
        }
    }

    // A stopping worker decides each waiting credit by the quest log that the credits before it
    // left: the Feral Wolf finishes the chain's first step, so the Grey Wolf behind it counts for
    // the second.
    [Fact]
    public async Task AStoppingWorkerDecidesEachWaitingCreditAfterTheOneBefore()
    {
        var chain = ChainCatalog();
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            EnableWorldActors = true,
            EnableQuests = true,
            QuestCatalog = chain,
            WorldActorDocument = WolvesNextToTheSpawn(),
            ItemCatalog = TestCatalog(minimumDamage: 100, maximumDamage: 100),
            CombatRules = TestRules(respawnSeconds: 30f),
            CombatRandom = new LowestRoll()
        });
        var archer = AddArcher(harness, "Chain Hunter");
        var gate = new TestGate();
        harness.GameService.OnQuestLog = (_, request, _) => Task.FromResult(ScriptedGameServiceHandler.Json(
            new SimulationQuestLogResponse(
                request.CharacterId,
                chain.Revision,
                3,
                [new SimulationActiveQuest(Chain, "first", DateTime.UtcNow, [new SimulationQuestObjectiveProgress("feral", 0)])],
                [])));
        harness.GameService.OnQuestOperation = async (_, request, _) =>
        {
            if (request.OperationKind == "abandon_quest")
            {
                await gate.WaitAsync();
                return ScriptedGameServiceHandler.Problem(HttpStatusCode.Conflict, "quest_not_active", "The quest is not active.");
            }

            return request.MobActorId == "mob.feral_wolf"
                ? ScriptedGameServiceHandler.CommittedQuestOperation(
                    request,
                    0,
                    4,
                    new SimulationQuestChange(Chain, "second", [new SimulationQuestObjectiveProgress("grey", 0)], 0))
                : ScriptedGameServiceHandler.CommittedQuestOperation(
                    request,
                    0,
                    5,
                    new SimulationQuestChange(Chain, "second", [new SimulationQuestObjectiveProgress("grey", 1)], 0));
        };
        await harness.StartAsync();
        try
        {
            var client = await harness.JoinAsync(archer);
            client.Send(RealtimeProtocol.EncodeQuestIntent(
                RealtimeQuestIntent.CreateAbandon(Guid.NewGuid(), Chain)));
            await harness.PollUntilAsync(() => gate.HasEntered, "the abandon to reach GameService");
            foreach (var actorId in new[] { "mob.feral_wolf", "mob.grey_wolf" })
            {
                var mob = await WaitForMobAsync(harness, client, actorId);
                client.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), mob.EntityId));
                await harness.PollUntilAsync(
                    () => Events(client).Any(value => value.Kind == RealtimeCombatEventKind.Died && value.TargetEntityId == mob.EntityId),
                    "the " + actorId + " to die");
            }

            Assert.Single(harness.GameService.QuestOperations);

            // The worker stops while the player stays connected, and the abandon answers only
            // once the loop is gone, so both credits still wait in the lane.
            var stopping = harness.Service.StopAsync(CancellationToken.None);
            await Task.Delay(TimeSpan.FromMilliseconds(300), TestContext.Current.CancellationToken);
            gate.Release();
            await stopping;

            Assert.Equal(
                ["abandon_quest", "mob.feral_wolf", "mob.grey_wolf"],
                harness.GameService.QuestOperations.Select(operation => operation.MobActorId ?? operation.OperationKind));
        }
        finally
        {
            gate.Release();
        }
    }

    private const string Chain = "quest.test.chain";

    // One quest whose first step asks for a Feral Wolf and whose second for a Grey Wolf.
    private static QuestCatalogRuntimeDocument ChainCatalog()
    {
        static QuestObjectiveDefinition Kill(string id, string actorId)
        {
            return new QuestObjectiveDefinition
            {
                Id = id,
                Kind = QuestObjectiveKindIds.Kill,
                Text = id,
                Count = 1,
                ActorIds = [actorId],
                ActorTag = string.Empty,
                ItemId = string.Empty,
                NpcActorId = string.Empty,
                Line = string.Empty,
                DropSources = []
            };
        }

        return new QuestCatalogRuntimeDocument
        {
            FormatVersion = RealtimeServerHarness.QuestCatalog.FormatVersion,
            CatalogId = "test.chain",
            Revision = "test-chain-revision",
            MaximumActiveQuests = 25,
            RetiredQuestIds = [],
            Quests =
            [
                new QuestDefinition
                {
                    Id = Chain,
                    Title = "Chain",
                    GiverActorId = "npc.city_services",
                    TurnInActorId = "npc.city_services",
                    MinimumLevel = 1,
                    RequiredQuestIds = [],
                    Tags = [],
                    OfferText = "Hunt.",
                    ProgressText = "Hunt.",
                    CompletionText = "Done.",
                    StartItems = [],
                    Steps =
                    [
                        new QuestStepDefinition { Id = "first", Objectives = [Kill("feral", "mob.feral_wolf")] },
                        new QuestStepDefinition { Id = "second", Objectives = [Kill("grey", "mob.grey_wolf")] }
                    ],
                    RewardItems = [],
                    RewardChoiceItems = [],
                    StructuralFingerprint = "test-chain"
                }
            ]
        };
    }

    // The Feral Wolf next to the spawn and a Grey Wolf on its other side.
    private static WorldActorRuntime WolvesNextToTheSpawn()
    {
        var document = WolfNextToTheSpawn(respawnSeconds: 30f);
        var wolf = document.Spawns.SpawnInstances.Single(spawn => spawn.ActorId == "mob.feral_wolf");
        document.Spawns.SpawnInstances =
        [
            .. document.Spawns.SpawnInstances,
            new WorldActorSpawnInstanceDefinition
            {
                Id = wolf.Id + ".grey",
                SpawnDefinitionId = wolf.SpawnDefinitionId,
                ActorId = "mob.grey_wolf",
                X = -4f,
                Y = wolf.Y,
                Z = -1f,
                YawDegrees = wolf.YawDegrees,
                PatrolPathId = string.Empty,
                StructuralFingerprint = wolf.StructuralFingerprint
            }
        ];
        return document;
    }

    private static async Task<RealtimeWorldActorSpawn> WaitForMobAsync(
        RealtimeServerHarness harness,
        RealtimeRecordingClient client,
        string actorId)
    {
        RealtimeWorldActorSpawn? Spawn() => client
            .Decode<RealtimeWorldActorSpawn>(RealtimeMessageType.WorldActorSpawn, RealtimeProtocol.TryDecodeWorldActorSpawn)
            .FirstOrDefault(value => value.ActorDefinitionId == actorId);
        await harness.PollUntilAsync(
            () => Spawn() is { } spawn && States(client).Any(value => value.EntityId == spawn.EntityId),
            "the " + actorId + " and its combat state");
        return Spawn()!;
    }

    internal static RealtimeServerHarness Create(
        float wolfRespawnSeconds = 30f,
        bool playerVersusPlayer = false,
        int? wolfExperiencePercent = null)
    {
        var document = WolfNextToTheSpawn(respawnSeconds: wolfRespawnSeconds);
        if (wolfExperiencePercent is { } percent)
        {
            document.Catalog.Actors.Single(actor => actor.Id == "mob.feral_wolf").ExperiencePercent = percent;
        }

        return RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            EnableWorldActors = true,
            EnableQuests = true,
            WorldActorDocument = document,
            ItemCatalog = TestCatalog(minimumDamage: 100, maximumDamage: 100),
            CombatRules = TestRules(respawnSeconds: 30f),
            PlayerVersusPlayer = playerVersusPlayer,
            CombatRandom = new LowestRoll()
        });
    }

    // The first quest operation waits for the gate. Every kill credit counts one more wolf, and
    // an abandon ends the hunt.
    private static void ScriptGatedCredits(RealtimeServerHarness harness, TestGate gate)
    {
        var calls = 0;
        var kills = 0;
        harness.GameService.OnQuestLog = (_, request, _) => Task.FromResult(
            ScriptedGameServiceHandler.QuestLog(request.CharacterId, 3, Hunting(0)));
        harness.GameService.OnQuestOperation = async (_, request, _) =>
        {
            var call = Interlocked.Increment(ref calls);
            if (call == 1)
            {
                await gate.WaitAsync();
            }

            return request.OperationKind == "abandon_quest"
                ? ScriptedGameServiceHandler.CommittedQuestOperation(
                    request,
                    0,
                    3 + call,
                    new SimulationQuestChange(Wolves, null, [], 0))
                : KillCounted(request, 3 + call, Interlocked.Increment(ref kills));
        };
    }

    // The accept of the hunt waits for the gate, and a kill credit then counts the first wolf.
    private static void ScriptGatedAccept(RealtimeServerHarness harness, TestGate gate)
    {
        harness.GameService.OnQuestLog = (_, request, _) => Task.FromResult(
            ScriptedGameServiceHandler.QuestLog(request.CharacterId, 0));
        harness.GameService.OnQuestOperation = async (_, request, _) =>
        {
            if (request.OperationKind != "accept_quest")
            {
                return KillCounted(request, 2, 1);
            }

            await gate.WaitAsync();
            return ScriptedGameServiceHandler.CommittedQuestOperation(
                request,
                0,
                1,
                new SimulationQuestChange(Wolves, "hunt", [new SimulationQuestObjectiveProgress("wolves", 0)], 0));
        };
    }

    // Opens the quests of Mira and asks to accept the hunt, without waiting for the answer.
    private static async Task AcceptTheHuntAtMiraAsync(
        RealtimeServerHarness harness,
        RealtimeRecordingClient client,
        RealtimeTestCharacter character)
    {
        var services = await RealtimeWorldActorInteractionTests.WaitForServicesAsync(harness, client);
        client.SendWorldIntent(RealtimeWorldActorInteractionTests.CreateOpen(character.SimulationSessionId, services));
        await harness.PollUntilAsync(() => client.WorldOpened.Count == 1, "the open");
        var opened = client.WorldOpened[0];
        var quests = opened.Capabilities.Single(value => value.Kind == RealtimeWorldActorCapabilityKind.Quests);
        client.SendWorldIntent(RealtimeWorldInteractionIntent.CreateCapabilityAction(
            Guid.NewGuid(),
            character.SimulationSessionId,
            opened.InteractionSessionId,
            RealtimeWorldInteractionTargetKind.WorldActor,
            services.EntityId,
            services.RuntimeActorId,
            services.InteractionRevision,
            quests.Id,
            quests.Kind,
            quests.Revision,
            RealtimeCapabilityActionKind.AcceptQuest,
            questId: Wolves));
    }

    private static async Task KillTheWolfAsync(RealtimeServerHarness harness, RealtimeRecordingClient client)
    {
        var wolf = await WaitForWolfAsync(harness, client);
        client.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(
            () => Events(client).Any(value => value.Kind == RealtimeCombatEventKind.Died && value.TargetEntityId == wolf.EntityId),
            "the wolf to die");
    }

    // The same session joins again from a second client, which detaches the first.
    private static Task<RealtimeRecordingClient> ReconnectAsync(RealtimeServerHarness harness, RealtimeTestCharacter character)
    {
        var reconnect = character with
        {
            Ticket = "ticket-reconnect",
            SimulationSessionToken = "reconnected-session-token"
        };
        harness.GameService.AddCharacter(reconnect);
        return harness.JoinAsync(reconnect, "second");
    }

    // Kills the wolf, waits until the first quest operation holds the gate, and kills the
    // respawned wolf too.
    private static async Task KillTwoWolvesAsync(
        RealtimeServerHarness harness,
        RealtimeRecordingClient client,
        TestGate gate)
    {
        var wolf = await WaitForWolfAsync(harness, client);
        client.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(() => gate.HasEntered, "the first quest operation to hold the gate");
        await harness.PollUntilAsync(
            () => WolfSpawns(client).Any(value => value.EntityId != wolf.EntityId && value.SpawnDefinitionId == wolf.SpawnDefinitionId),
            "the wolf to respawn");
        var respawned = WolfSpawns(client).Last(value => value.SpawnDefinitionId == wolf.SpawnDefinitionId);
        await harness.PollUntilAsync(
            () => States(client).Any(value => value.EntityId == respawned.EntityId),
            "the respawned wolf's state");
        client.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), respawned.EntityId));
        await harness.PollUntilAsync(
            () => Events(client).Any(value => value.Kind == RealtimeCombatEventKind.Died && value.TargetEntityId == respawned.EntityId),
            "the respawned wolf to die");
    }

    internal static RealtimeTestCharacter AddArcher(RealtimeServerHarness harness, string name)
    {
        var archer = harness.AddCharacter(name) with { Equipment = ArcherEquipment(50) };
        harness.GameService.AddCharacter(archer);
        return archer;
    }

    internal static SimulationActiveQuest Hunting(int progress)
    {
        return new SimulationActiveQuest(
            Wolves,
            "hunt",
            DateTime.UtcNow,
            [new SimulationQuestObjectiveProgress("wolves", progress)]);
    }

    internal static HttpResponseMessage KillCounted(
        SimulationQuestOperationRequest request,
        long questLogRevision,
        int progress)
    {
        return ScriptedGameServiceHandler.CommittedQuestOperation(
            request,
            0,
            questLogRevision,
            new SimulationQuestChange(Wolves, "hunt", [new SimulationQuestObjectiveProgress("wolves", progress)], 0));
    }

    internal static IReadOnlyList<RealtimeQuestLogChanged> QuestChanges(RealtimeRecordingClient client)
    {
        return client.Decode<RealtimeQuestLogChanged>(
            RealtimeMessageType.QuestLogChanged,
            RealtimeProtocol.TryDecodeQuestLogChanged);
    }
}
