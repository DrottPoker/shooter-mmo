using System.Diagnostics;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.Testing;
using Mmorpg.Tools.SimulationBotClient;
using Mmorpg.Tools.StackStressGenerator;
using static Mmorpg.Tools.Tests.PlayingTestWorld;

namespace Mmorpg.Tools.Tests;

// What a soak adds: the churn's schedule, safety, and rejoin check, the growth of the tables,
// the memory trend and its rule, the service log classes and their rule, and the report that
// the judge reads back.
public sealed class StressSoakTests
{
    private static readonly int[] Bots = Enumerable.Range(1, 20).ToArray();
    private static readonly DateTime LeftAt = new(2026, 11, 14, 12, 0, 0, DateTimeKind.Utc);
    private static readonly SimulationVector3 Spot = new(10f, 2f, -30f);
    private static readonly Guid Session = Guid.Parse("8c1f9e0d-0000-4000-8000-000000000001");
    private static readonly SimulationVector3 WorldSpawn = new(0f, 0f, -12f);
    private const ulong BodyEntity = 5982;

    private static string BoundaryPath => Path.Combine(RepositoryPaths.Root, "tools", "load", "quality-boundary.json");

    [Fact]
    public void TheChurnScheduleIsTheSameForTheSameSeedAndAnotherForAnother()
    {
        var settings = new PlayingChurnSettings(10);
        var steady = TimeSpan.FromMinutes(10);

        var first = PlayingChurnSchedule.Create(settings, Bots, steady, 1337);
        var again = PlayingChurnSchedule.Create(settings, Bots.Reverse().ToArray(), steady, 1337);
        var other = PlayingChurnSchedule.Create(settings, Bots, steady, 7);

        Assert.Equal(first, again);
        Assert.NotEqual(first, other);
        // Two of 20 bots a minute over the ten minutes without the quiet tail, 525 seconds; the
        // jitter decides whether the last one falls inside.
        Assert.InRange(first.Count, 17, 18);
        Assert.All(first, churn => Assert.True(churn.Offset < steady - PlayingChurnSchedule.QuietTail));
        Assert.Equal(first.OrderBy(churn => churn.Offset), first);
    }

    [Fact]
    public void TheChurnTakesEveryBotOnceBeforeAnyTwiceAndCoversEveryKindOfReturn()
    {
        var schedule = PlayingChurnSchedule.Create(new PlayingChurnSettings(20), Bots, TimeSpan.FromMinutes(30), 1337);

        Assert.Equal(Bots.Length, schedule.Take(Bots.Length).Select(churn => churn.BotIndex).Distinct().Count());
        for (var start = 0; start + 4 <= schedule.Count; start += 4)
        {
            var block = schedule.Skip(start).Take(4).Select(churn => (churn.Kind, churn.Logout)).ToHashSet();
            Assert.Equal(4, block.Count);
        }

        Assert.All(schedule.Where(churn => churn.Kind == PlayingChurnKind.Body), churn =>
            Assert.InRange(churn.Delay, PlayingChurnSchedule.MinimumBodyDelay, PlayingChurnSchedule.MaximumBodyDelay));
        Assert.All(schedule.Where(churn => churn.Kind == PlayingChurnKind.Saved), churn =>
            Assert.InRange(churn.Delay, PlayingChurnSchedule.MinimumSavedDelay, PlayingChurnSchedule.MaximumSavedDelay));
    }

    [Fact]
    public void AShortSteadyIntervalHasNoChurnAfterItsQuietTail()
    {
        Assert.Empty(PlayingChurnSchedule.Create(new PlayingChurnSettings(50), Bots, PlayingChurnSchedule.QuietTail, 1));
        Assert.Empty(PlayingChurnSchedule.Create(new PlayingChurnSettings(50), [], TimeSpan.FromMinutes(10), 1));
    }

    [Theory]
    [InlineData("{ \"percentPerMinute\": 10 }", null)]
    [InlineData("{ \"percentPerMinute\": 0 }", "between 1 and 50")]
    [InlineData("{ \"percentPerMinute\": 10, \"kind\": \"body\" }", "unknown property 'kind'")]
    [InlineData("{ }", "needs 'percentPerMinute'")]
    public void TheChurnSectionIsReadStrictly(string churn, string? error)
    {
        var json = $$"""
            {
              "roles": { "walker": 100 },
              "grounds": [ { "name": "road", "kind": "walking", "minimumX": 0, "minimumZ": 0, "maximumX": 10, "maximumZ": 10 } ],
              "churn": {{churn}}
            }
            """;
        using var document = System.Text.Json.JsonDocument.Parse(json);

        if (error is null)
        {
            Assert.Equal(10, PlayingScenario.Parse(document.RootElement, "test").Churn!.PercentPerMinute);
            return;
        }

        var exception = Assert.Throws<StressGeneratorOptionException>(() => PlayingScenario.Parse(document.RootElement, "test"));
        Assert.Contains(error, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSoakScenariosChurnTheReferenceMix()
    {
        var ten = LoadScenario("soak-10min");
        var thirty = LoadScenario("soak-30min");
        var target = LoadScenario("soak-500-30min");

        Assert.Equal((100, 600), (ten.Generator["bots"], ten.Generator["duration-seconds"]));
        Assert.Equal((250, 1800), (thirty.Generator["bots"], thirty.Generator["duration-seconds"]));
        Assert.Equal((500, 1800), (target.Generator["bots"], target.Generator["duration-seconds"]));
        // The soak at the Scale Target is playing-500 with churn; the others play playing-250's variant.
        Assert.Equal(LoadScenario("playing-500").Generator["poll-threads"], target.Generator["poll-threads"]);
        foreach (var (soak, reference) in new[]
                 {
                     (ten, LoadScenario("playing-250")),
                     (thirty, LoadScenario("playing-250")),
                     (target, LoadScenario("playing-500"))
                 })
        {
            Assert.NotNull(soak.Playing!.Churn);
            Assert.Equal(reference.Playing!.RoleShares, soak.Playing.RoleShares);
            Assert.Equal(reference.Playing.Grounds, soak.Playing.Grounds);
            Assert.Equal(reference.WorldVariant!.Areas, soak.WorldVariant!.Areas);
            Assert.Equal(reference.WorldVariant.Groups, soak.WorldVariant.Groups);
        }
    }

    private static StressLoadScenario LoadScenario(string name)
    {
        return StressLoadScenario.Load(Path.Combine(RepositoryPaths.Root, "tools", "load", "scenarios", name + ".json"));
    }

    [Fact]
    public void ABodyTakenOverStandsWhereItLeftWithAtMostWhatItRegenerated()
    {
        var leave = Leave(health: 60);

        Assert.True(Judge(leave, Rejoin(reconnect: true, health: 62, after: 5)).Passed);
        // A hit while the body stood is possible and invisible to the bot.
        Assert.True(Judge(leave, Rejoin(reconnect: true, health: 40, after: 5)).Passed);
        Assert.Equal("rejoin_place_mismatch", Judge(leave, Rejoin(reconnect: true, health: 62, after: 5, x: 11f)).Code);
        Assert.Equal("rejoin_health_mismatch", Judge(leave, Rejoin(reconnect: true, health: 100, after: 5)).Code);
    }

    [Fact]
    public void ACharacterFromItsSavedPlaceComesBackAsItLeftPlusWhatItsBodyRegenerated()
    {
        var leave = Leave(health: 60);
        var restored = Judge(leave, Rejoin(reconnect: false, health: 80, after: 30), Facts(health: 80, standing: 20.4));

        Assert.True(restored.Passed, restored.Detail);
        Assert.Equal(PlayingRejoinCheck.Restored, restored.Outcome);
    }

    [Fact]
    public void LostHealthWithoutAHitFailsAndWithALateReleaseCountsAsAHit()
    {
        var leave = Leave(health: 60);

        var lost = Judge(leave, Rejoin(reconnect: false, health: 50, after: 30), Facts(health: 50, standing: 20.4));
        var hit = Judge(leave, Rejoin(reconnect: false, health: 50, after: 40), Facts(health: 50, standing: 31));

        Assert.False(lost.Passed);
        Assert.Equal("rejoin_health_mismatch", lost.Code);
        Assert.Contains("lost health", lost.Detail, StringComparison.Ordinal);
        Assert.True(hit.Passed, hit.Detail);
        Assert.True(hit.BodyWasHit);
    }

    [Fact]
    public void TheSavedPlaceMustBeWhereTheBotLeftAndTheJoinMustRestoreIt()
    {
        var leave = Leave(health: 60);

        Assert.Equal(
            "rejoin_place_mismatch",
            Judge(leave, Rejoin(reconnect: false, health: 80, after: 30, x: 0f), Facts(health: 80, standing: 20.4, x: 0f)).Code);
        Assert.Equal(
            "rejoin_restore_mismatch",
            Judge(leave, Rejoin(reconnect: false, health: 100, after: 30), Facts(health: 80, standing: 20.4)).Code);
        Assert.Equal(
            "rejoin_health_mismatch",
            Judge(leave, Rejoin(reconnect: false, health: 100, after: 30), Facts(health: 100, standing: 20.4)).Code);
        Assert.Equal(
            "rejoin_state_not_saved",
            Judge(leave, Rejoin(reconnect: false, health: 80, after: 30), Facts(health: 80, standing: 20.4) with
            {
                Saved = new PlayingSavedState(Spot, 80, 100, Guid.NewGuid())
            }).Code);
        Assert.Equal("rejoin_state_not_saved", Judge(leave, Rejoin(reconnect: false, health: 80, after: 30), null).Code);
    }

    [Fact]
    public void ABodyThatDiedBringsTheCharacterBackWithFullHealth()
    {
        var leave = Leave(health: 60);
        var died = Facts(health: 100, standing: 12, x: 0f) with { LastDeathAt = LeftAt.AddSeconds(11) };

        var verdict = Judge(leave, Rejoin(reconnect: false, health: 100, after: 30, x: 0f), died);
        var wounded = Judge(
            leave,
            Rejoin(reconnect: false, health: 70, after: 30, x: 0f),
            died with { Saved = died.Saved! with { Health = 70 } });

        Assert.True(verdict.Passed, verdict.Detail);
        Assert.True(verdict.BodyDied);
        Assert.Equal("rejoin_health_mismatch", wounded.Code);
    }

    // A reconnect that keeps the body's entity took the body over and is judged as one.
    [Fact]
    public void AReconnectThatKeepsItsEntityIsJudgedAsTheBodyTakenOver()
    {
        var leave = Leave(health: 60);

        Assert.False(PlayingRejoinCheck.FoundBodyGone(leave, Rejoin(reconnect: true, health: 62, after: 5)));
        Assert.Equal(PlayingRejoinCheck.Resumed, Judge(leave, Rejoin(reconnect: true, health: 62, after: 5)).Outcome);
        Assert.Equal(
            "rejoin_place_mismatch",
            Judge(leave, Rejoin(reconnect: true, health: 100, after: 30, at: WorldSpawn)).Code);
    }

    // Bot 121 of the first 30-minute soak at 500 players: its body died and went before
    // GameService released its session, so the reconnect got a new entity at the World spawn with
    // full health, as designed.
    [Fact]
    public void AReconnectWithANewEntityAfterADeathComesBackAtTheWorldSpawnWithFullHealth()
    {
        var leave = new PlayingLeaveSnapshot(
            new SimulationVector3(-135.682f, 0f, -44.618f), 96, 100, 100, LeftAt, Session.ToString("D"), 20, BodyEntity);
        var rejoin = new PlayingRejoinObservation(
            true, WorldSpawn, 100, 100, RealtimeCombatLifeState.Alive, LeftAt.AddSeconds(29.8), 8668);
        var died = new PlayingRejoinFacts(null, LeftAt.AddSeconds(27), null);

        var verdict = Judge(leave, rejoin, died);
        var wounded = Judge(leave, rejoin with { Health = 70 }, died);
        var elsewhere = Judge(leave, rejoin with { Position = new SimulationVector3(5f, 0f, -12f) }, died);

        Assert.True(PlayingRejoinCheck.FoundBodyGone(leave, rejoin));
        Assert.True(verdict.Passed, verdict.Detail);
        Assert.Equal(PlayingRejoinCheck.RespawnedAfterDeathBeforeRelease, verdict.Outcome);
        Assert.True(verdict.BodyDiedBeforeRelease);
        Assert.False(verdict.BodyDied);
        Assert.Contains("entity 8668 instead of the body's 5982", verdict.Detail, StringComparison.Ordinal);
        Assert.Equal("rejoin_health_mismatch", wounded.Code);
        Assert.Equal("rejoin_place_mismatch", elsewhere.Code);
    }

    // A body whose time ended before its release, without a death, brings the character back from
    // the state its session saved, judged like any return from the saved place.
    [Fact]
    public void AReconnectWithANewEntityWithoutADeathIsJudgedByTheSavedState()
    {
        var leave = Leave(health: 60);
        var rejoin = Rejoin(reconnect: true, health: 80, after: 30, entityId: 8668);

        var restored = Judge(leave, rejoin, Facts(health: 80, standing: 20.4) with { ReleasedAt = null });
        var earlierDeath = Judge(
            leave,
            rejoin,
            Facts(health: 80, standing: 20.4) with { ReleasedAt = null, LastDeathAt = LeftAt.AddMinutes(-5) });
        var moved = Judge(leave, rejoin, Facts(health: 80, standing: 20.4, x: 0f) with { ReleasedAt = null });

        Assert.True(restored.Passed, restored.Detail);
        Assert.Equal(PlayingRejoinCheck.RestoredAfterHit, restored.Outcome);
        Assert.True(earlierDeath.Passed, earlierDeath.Detail);
        Assert.False(earlierDeath.BodyDiedBeforeRelease);
        Assert.Equal("rejoin_restore_mismatch", moved.Code);
        Assert.Equal("rejoin_state_not_saved", Judge(leave, rejoin, null).Code);
    }

    [Fact]
    public void ABotLeavesOnlyCalmAndAwayFromAggressiveMobsAndWalksAwayFromThemFirst()
    {
        var body = new FakePlayingBody(SwordKit);
        body.View.ApplyOwnerCombatState(OwnCombat(1));
        Assert.Equal(PlayingLeaveReadiness.Busy, PlayingLeaveSafety.Evaluate(body, roleSetUp: false));
        Assert.Equal(PlayingLeaveReadiness.Ready, PlayingLeaveSafety.Evaluate(body, roleSetUp: true));

        // A defensive Grey Wolf nearby does not matter; an aggressive Feral Wolf does.
        body.View.ApplyWorldActorSpawn(Mob(100, 0f, -10f));
        body.View.ApplyCombatantState(Combatant(100, 1));
        Assert.Equal(PlayingLeaveReadiness.Ready, PlayingLeaveSafety.Evaluate(body, roleSetUp: true));
        body.View.ApplyWorldActorSpawn(Mob(101, 0f, -6f, "mob.feral_wolf"));
        body.View.ApplyCombatantState(Combatant(101, 1));
        Assert.Equal(PlayingLeaveReadiness.TooCloseToMobs, PlayingLeaveSafety.Evaluate(body, roleSetUp: true));
        var point = PlayingLeaveSafety.RetreatPoint(body)!.Value;
        Assert.True(point.Z < -12f - PlayingLeaveSafety.SafeMobDistance);

        // A Mob after the bot, combat, or an intent in flight keeps it in the game.
        body.View.ApplyCombatantState(Combatant(101, 2, target: OwnEntity));
        Assert.Equal(PlayingLeaveReadiness.Busy, PlayingLeaveSafety.Evaluate(body, roleSetUp: true));
        body.View.ApplyCombatantState(Combatant(101, 3));
        body.View.ApplyOwnerCombatState(new RealtimeOwnerCombatState(
            2, 2, 90, 100, 100, 100, RealtimeCombatLifeState.Alive, 1, 0, true, 0, RealtimeCombatAttackStatus.Idle, 0, 0, Guid.Empty, 0,
            fallsForward: false));
        Assert.Equal(PlayingLeaveReadiness.Busy, PlayingLeaveSafety.Evaluate(body, roleSetUp: true));
    }

    [Fact]
    public void ABotStandsOnlyOnTheGroundWithoutSpeed()
    {
        var body = new FakePlayingBody(SwordKit);
        Assert.True(PlayingLeaveSafety.IsStanding(body));

        // A grounded character keeps a small downward velocity that holds it to the ground.
        body.View.ApplyOwnerSnapshot(new RealtimeOwnerSimulationSnapshot(
            1, 2, 1, new RealtimePlayerState(0f, 0f, -12f, 0f, -2f, 0f, 0f, true), new RealtimeMovementPathProgress(0, 0, 0)));
        Assert.True(PlayingLeaveSafety.IsStanding(body));
        body.View.ApplyOwnerSnapshot(new RealtimeOwnerSimulationSnapshot(
            2, 4, 2, new RealtimePlayerState(0f, 0f, -12f, 0f, -2f, 0f, 0f, false), new RealtimeMovementPathProgress(0, 0, 0)));
        Assert.False(PlayingLeaveSafety.IsStanding(body));

        body.View.ApplyOwnerSnapshot(new RealtimeOwnerSimulationSnapshot(
            3, 6, 3, new RealtimePlayerState(0f, 0f, -12f, 4.9f, -2f, 0.5f, 0f, true), new RealtimeMovementPathProgress(1, 0, 0)));

        Assert.False(PlayingLeaveSafety.IsStanding(body));
    }

    // A role that the bot leaves for a while ends what it was in the middle of and decides again.
    [Fact]
    public void ARoleResumedAfterARejoinEndsItsTripAndItsFight()
    {
        var body = new FakePlayingBody(SwordKit);
        body.View.Items.Load(Inventory(4, Worn("weapon.iron_sword", "main_hand")));
        body.View.ApplyOwnerCombatState(OwnCombat(1));
        var fighter = new FighterRole(
            new PlayingGround("field", PlayingGroundKind.Hunting, new PlayingRectangle(-150, -50, -120, -20)),
            teleport: false,
            new Random(5),
            new PlayingGround("town", PlayingGroundKind.Town, new PlayingRectangle(-24, -24, 24, 4)));
        fighter.Think(body, TimeSpan.FromSeconds(1));
        Assert.True(fighter.IsSetUp);
        body.MoveTo(-131.5f, -35f);
        body.View.ApplyWorldActorSpawn(Mob(100, -130f, -35f));
        body.View.ApplyCombatantState(Combatant(100, 1));
        fighter.Think(body, TimeSpan.FromSeconds(2));
        Assert.Equal(PlayingOperations.Attack, body.Pending);
        body.Answer();

        fighter.Resume(TimeSpan.FromSeconds(3));

        Assert.Equal("seek", fighter.State);
        Assert.Equal(0ul, fighter.Target);
        Assert.False(fighter.IsSetUp);
        fighter.Think(body, TimeSpan.FromSeconds(4));
        Assert.True(fighter.IsSetUp);
    }

    [Fact]
    public void TheTablesGrowPerHourAndPerPlayerHourSortedByBytes()
    {
        var start = new StressTableSnapshot(LeftAt, 12, [new("accounts", 100, 64_000), new("item_operations", 1_000, 1_000_000), new("corpses", 10, 8_000)], 200_000);
        var end = new StressTableSnapshot(
            LeftAt.AddMinutes(30),
            15,
            [new("accounts", 100, 64_000), new("item_operations", 4_000, 4_000_000), new("corpses", 60, 48_000), new("death_events", 50, 16_000)],
            1_200_000);

        var growth = StressStorageGrowthSummary.Create(
            start,
            end,
            new StressRedisSnapshot(LeftAt, 200, 1_000_000),
            new StressRedisSnapshot(LeftAt.AddMinutes(30), 250, 1_500_000),
            players: 100);

        Assert.Equal(0.5, growth.Hours, 6);
        Assert.Equal(["item_operations", "corpses", "death_events", "accounts"], growth.Tables.Select(table => table.Table));
        var operations = growth.Tables[0];
        Assert.Equal(6_000, operations.RowsPerHour, 6);
        Assert.Equal(6_000_000, operations.BytesPerHour, 6);
        Assert.Equal(60, operations.RowsPerPlayerHour, 6);
        Assert.Equal(60_000, operations.BytesPerPlayerHour, 6);
        Assert.Equal(20_000, growth.ItemResultBytesPerPlayerHour, 6);
        Assert.Equal((0, 50), (growth.Tables[2].StartRows, growth.Tables[2].EndRows));
        Assert.Equal(100, growth.Redis!.KeysPerHour, 6);
        Assert.Equal(1_000_000, growth.Redis.UsedMemoryBytesPerHour, 6);
    }

    [Fact]
    public void TheTrendIsALeastSquaresSlopeAndTheAveragesOfFiveEqualParts()
    {
        var start = 1_000L;
        var trend = new StressTrendAccumulator(start, TimeSpan.FromSeconds(100), frequency: 1);
        for (var second = 0; second < 100; second++)
        {
            // 36 units per second is 129,600 per hour.
            trend.Add(start + second, 500 + (36 * second));
        }

        Assert.Equal(129_600, trend.SlopePerHour(), 3);
        Assert.Equal([500 + (36 * 9.5), 500 + (36 * 29.5), 500 + (36 * 49.5), 500 + (36 * 69.5), 500 + (36 * 89.5)], trend.Fifths().Select(value => value!.Value));
        Assert.Null(new StressTrendAccumulator(0, TimeSpan.FromSeconds(10)).Fifths()[0]);
    }

    [Fact]
    public void TheWorkerMemoryComesFromItsOwnIntervals()
    {
        var steadyStart = LeftAt;
        var intervals = Enumerable.Range(0, 60)
            .Select(index => WorkerInterval(steadyStart.AddSeconds(index * 10), heapMiB: 100 + index, workingSetMiB: 300))
            .ToArray();

        var trend = StressWorkerMemory.Create(intervals, steadyStart, steadyStart.AddMinutes(10))!;

        Assert.Equal(60, trend.Samples);
        Assert.Equal(0, trend.WorkingSetSlopeMiBPerHour, 3);
        // One MiB every ten seconds is 360 MiB per hour.
        Assert.Equal(360, trend.ManagedHeapSlopeMiBPerHour!.Value, 3);
        Assert.Equal(3 * 360d, trend.Generation2CollectionsPerHour!.Value, 3);
        Assert.Equal(1_000_000 / 10d, trend.AllocatedBytesPerSecond!.Value, 3);
        Assert.Equal(0, trend.WorkingSetGrowthMiB!.Value, 6);
    }

    [Fact]
    public void ARemoteGeneratorUsesTheServerWorkingSetOnlyDuringSteadyLoad()
    {
        var boundary = StressQualityBoundary.Load(BoundaryPath);
        var complete = SoakReport(minutes: 30, workerGrowth: 0);
        var report = complete with
        {
            Soak = complete.Soak! with { Memory = [.. complete.Soak.Memory.Where(trend => trend.Process is "worker" or "generator")] }
        };
        long[] Sample(int minutes, int mib) => [LeftAt.AddMinutes(minutes).Ticks, mib * 1048576L];
        long[][] samples = [Sample(-1, 900), Sample(1, 100), Sample(7, 100), Sample(13, 100),
            Sample(19, 100), Sample(25, 100), Sample(31, 900)];
        const string rule = "process_memory_growth";
        Assert.False(Rule(boundary, report, rule).Passed);
        var withGame = StressServerMemory.Apply(report, "gameService", samples);
        Assert.False(Rule(boundary, withGame, rule).Passed);
        var judged = StressServerMemory.Apply(withGame, "directoryService", samples);
        Assert.True(Rule(boundary, judged, rule).Passed);
        Assert.Equal(5, judged.Soak!.Memory.Single(t => t.Process == "gameService").Samples);
        Assert.False(Rule(boundary, StressServerMemory.Apply(judged, "gameService", samples[..5]), rule).Passed);
        samples[5] = Sample(25, 150);
        var leak = Rule(boundary, StressServerMemory.Apply(judged, "directoryService", samples), rule);
        Assert.False(leak.Passed);
        Assert.Equal(50d, leak.Measured);
        Assert.Throws<InvalidDataException>(() => StressServerMemory.Apply(report, "gameService", samples.Reverse()));
    }

    [Fact]
    public void TheMemoryRuleJudgesOnlyALongSteadyIntervalAndTheWorstProcess()
    {
        var boundary = StressQualityBoundary.Load(BoundaryPath);
        var limit = boundary.Rules.Single(rule => rule.Rule == "process_memory_growth").Limit;
        var report = SoakReport(minutes: 9, workerGrowth: limit + 10);

        var shortRun = Rule(boundary, report, "process_memory_growth");
        var leak = Rule(boundary, SoakReport(minutes: 10, workerGrowth: limit + 10), "process_memory_growth");
        var clean = Rule(boundary, SoakReport(minutes: 30, workerGrowth: limit - 1), "process_memory_growth");
        var unmeasured = Rule(
            boundary,
            SoakReport(minutes: 30, workerGrowth: 0) with { Soak = new StressSoakSummary(null, null, []) },
            "process_memory_growth");

        Assert.True(shortRun.Passed);
        Assert.StartsWith("Not applicable", shortRun.Note, StringComparison.Ordinal);
        Assert.False(leak.Passed);
        Assert.Equal(limit + 10, leak.Measured!.Value, 6);
        Assert.Contains("worst worker", leak.Note, StringComparison.Ordinal);
        Assert.True(clean.Passed);
        Assert.False(unmeasured.Passed);
        Assert.Null(unmeasured.Measured);
    }

    // The generator runs with server GC, whose working set follows the collector's commit
    // decisions on a flat heap, so its managed heap is judged; the services keep their
    // working set.
    [Fact]
    public void TheMemoryRuleJudgesTheGeneratorByItsManagedHeap()
    {
        var boundary = StressQualityBoundary.Load(BoundaryPath);
        var limit = boundary.Rules.Single(rule => rule.Rule == "process_memory_growth").Limit;
        StressRunReport WithGenerator(double workingSetGrowth, double heapGrowth, double gameServiceGrowth = 0)
        {
            var report = SoakReport(minutes: 30, workerGrowth: 0);
            return report with
            {
                Soak = report.Soak! with
                {
                    Memory =
                    [
                        report.Soak.Memory[0],
                        new StressMemoryTrend("gameService", 100, 0, [300, 300, 300, 300, 300 + gameServiceGrowth]),
                        report.Soak.Memory.Single(trend => trend.Process == "directoryService"),
                        new StressMemoryTrend("generator", 100, 0, [300, 300, 340, 300, 300 + workingSetGrowth], 0, [160, 160, 160, 160, 160 + heapGrowth])
                    ]
                }
            };
        }

        var flatHeap = Rule(boundary, WithGenerator(workingSetGrowth: limit + 60, heapGrowth: 1), "process_memory_growth");
        var growingHeap = Rule(boundary, WithGenerator(workingSetGrowth: 0, heapGrowth: limit + 5), "process_memory_growth");
        var gameService = Rule(boundary, WithGenerator(workingSetGrowth: 0, heapGrowth: 0, gameServiceGrowth: limit + 1), "process_memory_growth");
        var noHeap = SoakReport(minutes: 30, workerGrowth: 0);
        noHeap = noHeap with
        {
            Soak = noHeap.Soak! with
            {
                Memory = [.. noHeap.Soak.Memory.Where(trend => trend.Process != "generator"), new StressMemoryTrend("generator", 100, 0, [300, 300, 300, 300, 300])]
            }
        };
        var unmeasured = Rule(boundary, noHeap, "process_memory_growth");

        Assert.True(flatHeap.Passed);
        Assert.Equal(1, flatHeap.Measured!.Value, 6);
        Assert.Contains("generator managed heap +1.0 MiB", flatHeap.Note, StringComparison.Ordinal);
        Assert.Contains(FormattableString.Invariant($"working set +{limit + 60:0.0} MiB"), flatHeap.Note, StringComparison.Ordinal);
        Assert.False(growingHeap.Passed);
        Assert.Equal(limit + 5, growingHeap.Measured!.Value, 6);
        Assert.Contains("worst generator", growingHeap.Note, StringComparison.Ordinal);
        Assert.False(gameService.Passed);
        Assert.Contains("worst gameService", gameService.Note, StringComparison.Ordinal);
        Assert.False(unmeasured.Passed);
        Assert.Contains("the managed heap of generator", unmeasured.Note, StringComparison.Ordinal);
    }

    // The sample comes once the window and two passes went by, and only when two minutes of the
    // planned steady interval are left after it.
    [Fact]
    public void TheRetentionSampleWaitsForTheWindowAndTwoPasses()
    {
        var soak = StressRetentionPlan.Create(240, 15, TimeSpan.FromMinutes(10))!;
        var tooShort = StressRetentionPlan.Create(240, 15, TimeSpan.FromSeconds(389))!;
        var production = StressRetentionPlan.Create(1_209_600, 60, TimeSpan.FromMinutes(30))!;

        Assert.Equal(270, soak.SampleOffsetSeconds);
        Assert.Null(tooShort.SampleOffsetSeconds);
        Assert.Null(production.SampleOffsetSeconds);
        Assert.Null(StressRetentionPlan.Create(null, 15, TimeSpan.FromMinutes(10)));
    }

    [Fact]
    public void TheRetentionRulesJudgeTheOperationTablesAndTheLagOfARunWhoseWindowPassed()
    {
        var boundary = StressQualityBoundary.Load(BoundaryPath);
        var growthLimit = boundary.Rules.Single(rule => rule.Rule == "retained_table_growth").Limit;
        var lagLimit = boundary.Rules.Single(rule => rule.Rule == "retention_lag").Limit;

        var keepsUp = RetentionReport(operations: (1_000, 1_100), changes: (5_000, 5_200), lag: lagLimit - 1);
        var grows = RetentionReport(operations: (1_000, 1_000 + (int)(10 * (growthLimit + 1))), changes: (5_000, 5_000), lag: 1);
        var behind = RetentionReport(operations: (1_000, 1_000), changes: (5_000, 5_000), lag: lagLimit + 1);
        var sampled = RetentionReport(operations: (1_000, 1_000), changes: (5_000, 5_000), lag: 1);
        var unsampled = sampled with { Soak = sampled.Soak! with { Retention = null } };
        var notPlanned = SoakReport(minutes: 10, workerGrowth: 0);

        Assert.True(Rule(boundary, keepsUp, "retained_table_growth").Passed);
        Assert.Equal(10, Rule(boundary, keepsUp, "retained_table_growth").Measured!.Value, 6);
        Assert.True(Rule(boundary, keepsUp, "retention_lag").Passed);
        Assert.False(Rule(boundary, grows, "retained_table_growth").Passed);
        Assert.Contains("item_operations 1000 to", Rule(boundary, grows, "retained_table_growth").Note, StringComparison.Ordinal);
        Assert.False(Rule(boundary, behind, "retention_lag").Passed);
        Assert.False(Rule(boundary, unsampled, "retained_table_growth").Passed);
        Assert.Null(Rule(boundary, unsampled, "retained_table_growth").Measured);
        Assert.True(Rule(boundary, notPlanned, "retained_table_growth").Passed);
        Assert.StartsWith("Not applicable", Rule(boundary, notPlanned, "retention_lag").Note, StringComparison.Ordinal);
    }

    [Fact]
    public void TheGeneratorTakesTheRetentionSettings()
    {
        var options = StressGeneratorOptions.Parse(
            ["--retention-item-history-seconds", "240", "--retention-interval-seconds", "15"],
            Directory.GetCurrentDirectory());

        Assert.Equal(240, options.RetentionItemHistorySeconds);
        Assert.Equal(15, options.RetentionIntervalSeconds);
        Assert.Throws<StressGeneratorOptionException>(() => StressGeneratorOptions.Parse(
            ["--retention-item-history-seconds", "59"],
            Directory.GetCurrentDirectory()));
    }

    // A planned ten-minute interval is judged even when its measured end falls a little short.
    [Fact]
    public void APlannedSixHundredSecondIntervalAlwaysAppliesTheMemoryRule()
    {
        var boundary = StressQualityBoundary.Load(BoundaryPath);
        var report = SoakReport(minutes: 10, workerGrowth: 1);
        var shortened = report with { SteadyEndedAt = report.SteadyStartedAt!.Value.AddSeconds(599.98) };

        var rule = Rule(boundary, shortened, "process_memory_growth");

        Assert.Equal(600, shortened.Configuration.SteadyDurationSeconds);
        Assert.True(rule.Passed);
        Assert.NotNull(rule.Measured);
        Assert.DoesNotContain("Not applicable", rule.Note ?? string.Empty, StringComparison.Ordinal);
    }

    // A bot on its way out of or back into the game may hold a session but does not certainly
    // hold one; a playing bot holds one either way; a failed bot holds none.
    [Theory]
    [InlineData(PlayingChurnPhase.None, StressBotState.Joined, false, true, true)]
    [InlineData(PlayingChurnPhase.Waiting, StressBotState.Joined, false, true, true)]
    [InlineData(PlayingChurnPhase.Retreating, StressBotState.Joined, false, true, true)]
    [InlineData(PlayingChurnPhase.Settling, StressBotState.Joined, false, true, true)]
    [InlineData(PlayingChurnPhase.Leaving, StressBotState.Leaving, false, false, true)]
    [InlineData(PlayingChurnPhase.Leaving, StressBotState.Completed, false, false, true)]
    [InlineData(PlayingChurnPhase.Away, StressBotState.Completed, false, false, true)]
    [InlineData(PlayingChurnPhase.Rejoining, StressBotState.Connecting, false, false, true)]
    [InlineData(PlayingChurnPhase.Rejoining, StressBotState.Joined, false, false, true)]
    [InlineData(PlayingChurnPhase.Rejoining, StressBotState.Joined, true, false, false)]
    [InlineData(PlayingChurnPhase.None, StressBotState.Failed, false, false, false)]
    [InlineData(PlayingChurnPhase.None, StressBotState.Leaving, false, false, true)]
    public void AChurningBotCountsOnTheRightSideOfTheSessionDrift(
        PlayingChurnPhase phase,
        StressBotState connection,
        bool failed,
        bool certainly,
        bool possibly)
    {
        Assert.Equal(new StressSessionHolding(certainly, possibly), PlayingStressBot.SessionHoldingOf(phase, connection, failed));
    }

    // 100 bots, three of them churning: one leaving, whose body holds its session, one away after
    // its body expired, and one rejoining, whose new session exists. Both drift numbers stay 0.
    [Fact]
    public void ARunWithChurnHasNoDrift()
    {
        var holding = Enumerable.Repeat(PlayingStressBot.SessionHoldingOf(PlayingChurnPhase.None, StressBotState.Joined, false), 97)
            .Append(PlayingStressBot.SessionHoldingOf(PlayingChurnPhase.Leaving, StressBotState.Leaving, false))
            .Append(PlayingStressBot.SessionHoldingOf(PlayingChurnPhase.Away, StressBotState.Completed, false))
            .Append(PlayingStressBot.SessionHoldingOf(PlayingChurnPhase.Rejoining, StressBotState.Joined, false))
            .ToArray();
        var drift = new StressDriftAccumulator(10, 30, 64);

        drift.Add(Drift(holding, activeSessions: 99));
        drift.Add(Drift(holding, activeSessions: 97));
        drift.Add(Drift(holding, activeSessions: 100));
        var summary = drift.Capture()!;

        Assert.Equal(0, summary.MaximumSessionsWithoutBot);
        Assert.Equal(0, summary.MaximumBotsWithoutSession);
    }

    [Fact]
    public void ASessionThatIsReallyMissingOrLeftOverStillShows()
    {
        var holding = Enumerable.Repeat(StressSessionHolding.Holds, 99).Append(StressSessionHolding.None).ToArray();
        var drift = new StressDriftAccumulator(10, 30, 64);

        // A playing bot lost its session, and later a failed bot's session stayed behind.
        drift.Add(Drift(holding, activeSessions: 98));
        drift.Add(Drift(holding, activeSessions: 100));
        var summary = drift.Capture()!;

        Assert.Equal(1, summary.MaximumBotsWithoutSession);
        Assert.Equal(1, summary.MaximumSessionsWithoutBot);
    }

    [Fact]
    public void TheServiceLogsCountByMessageClassAndTheAllowListExcusesOnlyItsClasses()
    {
        const string log = """
            info: Microsoft.Hosting.Lifetime[0]
                  Application started. Press Ctrl+C to shut down.
            warn: Mmorpg.SimulationWorker.Sessions.SimulationSessionComparisonService[0]
                  Invalidated simulation session 0b6f2c1e-2b1a-4c47-9c55-1f0b8b0e6c11 with code session_revoked after a comparison refused it: invalid_simulation_session.
            warn: Mmorpg.SimulationWorker.Sessions.SimulationSessionComparisonService[0]
                  Invalidated simulation session 77aa2c1e-2b1a-4c47-9c55-1f0b8b0e6c12 with code session_revoked after a comparison refused it: invalid_simulation_session.
            fail: Mmorpg.GameService.Items.ItemTransactionService[0]
                  Item transaction relocate 7aebcfdd-d296-4cbd-a064-dce065822f97 failed unexpectedly for correlation 7bd0bb285bcf9385da4662c2e49df09f.
                  System.OperationCanceledException: The operation was canceled.
                     at System.Threading.CancellationToken.ThrowOperationCanceledException()
            crit: Mmorpg.SimulationWorker.Registry.SimulationWorkerRegistrationLeaseMonitor[0]
                  Simulation worker registration lease expired at 11/13/2026 23:28:42 +00:00. Stopping the process to prevent split-brain simulation.
            """;
        var folder = Path.Combine(Path.GetTempPath(), "stress-logs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "worker.log"), log);
            File.WriteAllText(Path.Combine(folder, "worker.err.log"), "Unhandled exception. System.InvalidOperationException: broken\n   at Somewhere()\n");
            var allowance = new StressLogAllowance(
                "simulation-worker",
                StressServiceLogs.Critical,
                "Mmorpg.SimulationWorker.Registry.SimulationWorkerRegistrationLeaseMonitor",
                "Simulation worker registration lease expired",
                "A test reason.");

            var logs = StressServiceLogs.Read(
                [("simulation-worker", Path.Combine(folder, "worker.log"), false), ("simulation-worker", Path.Combine(folder, "worker.err.log"), true)],
                [allowance]);

            Assert.Equal(5, logs.Files[0].Entries);
            Assert.Equal((2L, 1L, 1L), (logs.Files[0].Warnings, logs.Files[0].Errors, logs.Files[0].Critical));
            var revoked = Assert.Single(logs.Classes, entry => entry.Level == StressServiceLogs.Warning);
            Assert.Equal(2, revoked.Count);
            Assert.Equal("Invalidated simulation session <id> with code session_revoked after a comparison refused it: invalid_simulation_session.", revoked.Message);
            Assert.True(Assert.Single(logs.Classes, entry => entry.Level == StressServiceLogs.Critical).Allowed);
            Assert.Contains(logs.Classes, entry => entry.Category == StressServiceLogs.StandardErrorCategory);
            // The error line and the standard error line count; the allowed critical line does not.
            Assert.Equal(2, logs.UnallowedErrors);
            Assert.Equal(StressServiceLogs.Critical, logs.Classes[0].Level);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // Each case replaces the allow list of service_log_errors with its own, or adds one to
    // another rule.
    [Theory]
    [InlineData("service_log_errors", "[ { \"service\": \"game-service\", \"level\": \"error\", \"category\": \"C\", \"message\": \"M\", \"reason\": \"R\" } ]", null)]
    [InlineData("service_log_errors", "[ { \"service\": \"game-service\", \"level\": \"warning\", \"category\": \"C\", \"message\": \"M\", \"reason\": \"R\" } ]", "only error and critical")]
    [InlineData("service_log_errors", "[ { \"service\": \"game-service\", \"level\": \"error\", \"category\": \"C\", \"message\": \"M\" } ]", "needs the text 'reason'")]
    [InlineData("deadlocks", "[]", "unknown property 'allow'")]
    public void TheAllowListBelongsToTheLogRuleAndNamesAReason(string rule, string allow, string? error)
    {
        var boundary = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(BoundaryPath))!;
        boundary["rules"]!.AsArray().Single(entry => entry!["rule"]!.GetValue<string>() == rule)!["allow"] =
            System.Text.Json.Nodes.JsonNode.Parse(allow);
        var json = boundary.ToJsonString();

        if (error is null)
        {
            Assert.Single(StressQualityBoundary.Parse(json, "boundary").LogAllowances);
            return;
        }

        var exception = Assert.Throws<StressGeneratorOptionException>(() => StressQualityBoundary.Parse(json, "boundary"));
        Assert.Contains(error, exception.Message, StringComparison.Ordinal);
    }

    // No class is allowed in every run; the checked-in entries hold only inside a GameService
    // outage.
    [Fact]
    public void TheCheckedInAllowListHoldsOnlyDuringAnOutage()
    {
        var allowances = StressQualityBoundary.Load(BoundaryPath).LogAllowances;

        Assert.NotEmpty(allowances);
        Assert.All(allowances, allowance => Assert.True(allowance.DuringOutage, allowance.Message));
    }

    // The judge reads the report the generator wrote, adds the logs, and judges it again.
    [Fact]
    public void AReportReadsBackAsItWasWritten()
    {
        var report = SoakReport(minutes: 30, workerGrowth: 3) with
        {
            PostgresLog = new StressPostgresLogSummary("postgres.log", 1, 2)
        };

        var back = StressRunReport.Parse(report.ToJson());

        Assert.Equal(report.ToJson(), back.ToJson());
        Assert.Equal(
            StressQualityBoundary.Load(BoundaryPath).Evaluate(report),
            StressQualityBoundary.Load(BoundaryPath).Evaluate(back),
            new VerdictComparer());
    }

    [Fact]
    public void TheDeadlockRuleNamesTheKeptPostgresLog()
    {
        var report = SoakReport(minutes: 30, workerGrowth: 0) with
        {
            PostgresLog = new StressPostgresLogSummary(@"C:\run\postgres.log", 1, 4)
        };

        var deadlocks = Rule(StressQualityBoundary.Load(BoundaryPath), report, "deadlocks");

        Assert.Contains(@"C:\run\postgres.log", deadlocks.Note, StringComparison.Ordinal);
        Assert.Contains("4 lock waits", deadlocks.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePostgresLogCountsItsDeadlocksAndLockWaits()
    {
        var path = Path.Combine(Path.GetTempPath(), "postgres-" + Guid.NewGuid().ToString("N") + ".log");
        try
        {
            File.WriteAllLines(path,
            [
                "2026-11-14 12:00:00.001 UTC [81] LOG:  process 81 still waiting for ShareLock on transaction 900 after 1000.123 ms",
                "2026-11-14 12:00:00.500 UTC [82] ERROR:  deadlock detected",
                "2026-11-14 12:00:00.500 UTC [82] DETAIL:  Process 82 waits for ShareLock on transaction 900; blocked by process 81."
            ]);

            var log = StressRunJudge.ReadPostgresLog(path);

            Assert.Equal((1L, 1L), (log.DeadlockReports, log.LockWaitReports));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TheDeathsOfEveryRoleArePerBotAndTenMinutesOfTheSteadyInterval()
    {
        var deaths = PlayingMetrics.DeathsPerBotPerTenMinutes(
            new Dictionary<string, int> { ["fighter"] = 40, ["walker"] = 30, ["trader"] = 0 },
            new Dictionary<string, long> { ["fighterDeaths"] = 120, ["walkerDeaths"] = 3 },
            steadySeconds: 1800);

        Assert.Equal(1d, deaths["fighter"], 6);
        Assert.Equal(1d / 30d, deaths["walker"], 6);
        Assert.False(deaths.ContainsKey("trader"));
    }

    [Fact]
    public void RedisReportsItsUsedMemoryInItsInfo()
    {
        Assert.Equal(1_234_567, StressRedisSampler.ParseUsedMemory("# Memory\r\nused_memory:1234567\r\nused_memory_human:1.18M\r\n"));
        Assert.Throws<StressGeneratorOptionException>(() => StressRedisSampler.ParseEndpoint("10.0.0.5:6379"));
        Assert.Equal(56379, StressRedisSampler.ParseEndpoint("127.0.0.1:56379").Port);
    }

    // Every stay of a remote player in the bot's interest folds into the bot's totals when it
    // ends, so what a bot keeps does not grow with the length of the run, the players it meets,
    // or the churn that gives a player a new entity.
    [Fact]
    public void VisitsFoldIntoTheTotalsWhenTheyEnd()
    {
        var second = Stopwatch.Frequency;
        var cadence = new SimulationBotRemoteCadence();
        cadence.BeginWindow(0);
        for (var visit = 0; visit < 3; visit++)
        {
            cadence.OnSpawn(5, visit * 10 * second);
            cadence.OnRecord(5, (uint)(visit + 1), (visit * 10 * second) + 1);
            cadence.OnDespawn(5, ((visit * 10) + 2) * second);
        }

        cadence.EndWindow(40 * second);

        var summary = cadence.Capture()!;
        Assert.Equal(3, summary.Visits);
        Assert.Equal(3, summary.Updates);
        Assert.Equal(6d, summary.VisibleSeconds, 6);
        var combined = SimulationBotRemoteCadenceSummary.Combine(summary, summary)!;
        Assert.Equal(6, combined.Visits);
        Assert.Equal(6, combined.Updates);
        Assert.Equal(12d, combined.VisibleSeconds, 6);
    }

    [Fact]
    public void TheGeneratorTakesTheSoakOptions()
    {
        var options = StressGeneratorOptions.Parse(
            ["--redis-endpoint", "127.0.0.1:56379", "--database-pool-size", "64", "--worker-heartbeat-timeout-seconds", "30"],
            Directory.GetCurrentDirectory());

        Assert.Equal("127.0.0.1:56379", options.RedisEndpoint);
        Assert.Equal(64, options.DatabasePoolSize);
        Assert.Equal(30, options.WorkerHeartbeatTimeoutSeconds);
        Assert.Throws<StressGeneratorOptionException>(() => StressGeneratorOptions.Parse(
            ["--redis-endpoint", "example.com:6379"],
            Directory.GetCurrentDirectory()));
    }

    private static PlayingRejoinVerdict Judge(
        PlayingLeaveSnapshot leave,
        PlayingRejoinObservation rejoin,
        PlayingRejoinFacts? facts = null)
    {
        return PlayingRejoinCheck.Judge(leave, rejoin, facts, healthPerSecond: 1, WorldSpawn);
    }

    private static PlayingLeaveSnapshot Leave(int health)
    {
        return new PlayingLeaveSnapshot(Spot, health, 100, 100, LeftAt, Session.ToString("D"), 20, BodyEntity);
    }

    private static PlayingRejoinObservation Rejoin(
        bool reconnect,
        int health,
        double after,
        float x = 10f,
        ulong entityId = BodyEntity,
        SimulationVector3? at = null)
    {
        return new PlayingRejoinObservation(
            reconnect,
            at ?? new SimulationVector3(x, Spot.Y, Spot.Z),
            health,
            100,
            RealtimeCombatLifeState.Alive,
            LeftAt.AddSeconds(after),
            entityId);
    }

    private static PlayingRejoinFacts Facts(int health, double standing, float x = 10f)
    {
        return new PlayingRejoinFacts(
            LeftAt.AddSeconds(standing),
            null,
            new PlayingSavedState(new SimulationVector3(x, Spot.Y, Spot.Z), health, 100, Session));
    }

    private static StressDriftSample Drift(IReadOnlyCollection<StressSessionHolding> bots, int activeSessions)
    {
        return new StressDriftSample(
            LeftAt,
            bots.Count(bot => bot.Certainly),
            bots.Count(bot => bot.Possibly),
            activeSessions,
            0,
            25,
            3,
            0,
            10,
            1,
            0);
    }

    private static StressVerdictEntry Rule(StressQualityBoundary boundary, StressRunReport report, string rule)
    {
        return boundary.Evaluate(report).Rules.Single(entry => entry.Rule == rule);
    }

    private static StressRunReport SoakReport(int minutes, double workerGrowth)
    {
        var start = LeftAt;
        var latency = new StressLatencySummary(10, 1, 2, 3, 4, 5, 2);
        return new StressRunReport(
            start.AddMinutes(-2),
            start.AddMinutes(minutes + 1),
            (minutes + 3) * 60,
            new StressRunConfiguration(
                "full-stack", "playing", "http://127.0.0.1:5520/", "127.0.0.1", 27025, "worker", "fleet", "node",
                "local-shard-2", "development-world-2", 10, 1, 10, 0, 6, minutes * 60, 8, 3, 1337),
            null,
            null,
            null,
            null,
            new StressPostgresSummary("db", 10, 1, 13, 1, 5, 3, 0, 10, 0, 1000, 10, 40, 1000, 0, 100, 100, 0, 0, 0, 1, 0, 0, null),
            null,
            new StressGameplaySummary(
                "playing",
                null,
                0,
                new Dictionary<string, StressGameplayOperationSummary>
                {
                    ["leave"] = new(5, 5, 0, 0, 0, latency, new Dictionary<string, long> { ["success"] = 5 })
                }),
            new StressBotAggregate(10, 10, 10, 0, 0, 1, 1, 1, 1, 1, 0, 1, 1, 0, 1, latency, latency, new Dictionary<string, int>()),
            null)
        {
            SteadyStartedAt = start,
            SteadyEndedAt = start.AddMinutes(minutes),
            Soak = new StressSoakSummary(
                null,
                null,
                [
                    new StressMemoryTrend("worker", 100, 10, [200, 200, 200, 200, 200 + workerGrowth], 1, [50, 50, 50, 50, 51], 12, 1_000_000),
                    new StressMemoryTrend("gameService", 100, 0, [300, 300, 300, 300, 300]),
                    new StressMemoryTrend("directoryService", 100, 0, [250, 250, 250, 250, 250]),
                    new StressMemoryTrend("generator", 100, 0, [400, 400, 400, 400, 400], 0, [100, 100, 100, 100, 100])
                ]),
            ServiceLogs = new StressServiceLogSummary([], [])
        };
    }

    // A ten-minute soak with the soak scenarios' retention window of four minutes, its retention
    // sample, and the worst lag of its drift checks.
    private static StressRunReport RetentionReport((long Sample, long End) operations, (long Sample, long End) changes, double lag)
    {
        var report = SoakReport(minutes: 10, workerGrowth: 0);
        var drift = new StressDriftAccumulator(10, 30, 64);
        drift.Add(Drift([], 0) with { RetentionLagSeconds = lag });
        return report with
        {
            Configuration = report.Configuration with
            {
                Retention = StressRetentionPlan.Create(240, 15, TimeSpan.FromMinutes(10))
            },
            Soak = report.Soak! with
            {
                Drift = drift.Capture(),
                Retention = new StressRetentionSummary(270, operations.Sample, operations.End, changes.Sample, changes.End, lag)
            }
        };
    }

    private static StressWorkerInterval WorkerInterval(DateTime start, double heapMiB, double workingSetMiB)
    {
        return new StressWorkerInterval(
            start, start.AddSeconds(10), 10, 10, 0, 10, 0, 11, 2, 30, (long)(workingSetMiB * 1024 * 1024),
            null, null, 0, 0,
            null, null, null, null, null, null, null, null,
            0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0,
            0, 0, 0, 0, 0, 0, 0, 0, 0, 1_000_000, 1, 0, 3, (long)(heapMiB * 1024 * 1024), 0, 0);
    }

    private sealed class VerdictComparer : IEqualityComparer<StressVerdict>
    {
        public bool Equals(StressVerdict? x, StressVerdict? y)
        {
            return x is not null
                && y is not null
                && x.Passed == y.Passed
                && x.Valid == y.Valid
                && x.Rules.SequenceEqual(y.Rules);
        }

        public int GetHashCode(StressVerdict obj) => obj.Rules.Count;
    }
}
