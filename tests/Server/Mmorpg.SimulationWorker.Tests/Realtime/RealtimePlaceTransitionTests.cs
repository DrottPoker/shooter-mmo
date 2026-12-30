using LiteNetLib;
using Mmorpg.GameProtocol;
using Mmorpg.SimulationWorker.Config;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Realtime;
using Mmorpg.WorldData.Actors;
using static Mmorpg.SimulationWorker.Tests.Realtime.RealtimeCombatTests;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// Transitions between places over real UDP: a living player that steps into the volume of a
// transition end stands at the other end's arrival in the same tick, its owner hears of it, the
// viewers of its old place lose it, the viewers at the arrival get it, and its fights and world
// interactions of the old place end. A respawn or an admin teleport into another place leaves
// the old place the same way, and a Mob fights only players in its own place. The transitions of
// PlaceTestLayouts lie on the flat ground of the harness World.
[Collection(nameof(RealtimePlaceTransitionTests))]
public sealed class RealtimePlaceTransitionTests
{
    private const string FailedArrivalTemplate =
        "[SIMULATION] Transition {TransitionId} has no walkable ground at the arrival of end {ArrivalEnd}, so no player goes through it to that end.";

    [Fact]
    public async Task AColdDestinationHoldsTheWalkerInTheVolumeUntilItLoads()
    {
        using var streamed = new StreamedTestCollision(new Mmorpg.GameSimulation.SimulationVector3(0f, 0f, -1f));
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            StreamedCollision = streamed,
            Places = PlaceTestLayouts.Surface(PlaceTestLayouts.Door)
        });
        var character = harness.AddCharacter("Door Walker");
        await harness.StartAsync();
        streamed.HoldReads();
        try
        {
            var client = await harness.JoinAsync(character);
            // The path continues past the door. A late load cannot let it cross the far edge.
            await new Walker(harness, client).WalkUntilAsync(1, 4f, -3f, () =>
                client.OwnerSnapshots.Any(snapshot => snapshot.State.PositionX >= 1.5f));
            await harness.PollForAsync(TimeSpan.FromMilliseconds(400));
            Assert.Empty(Transitions(client));
            Assert.InRange(client.OwnerSnapshots[^1].State.PositionX, 1.5f, 2.5f);
            Assert.True(harness.PerformanceMetrics!.CaptureAndReset().CollisionPendingSteps > 0);

            streamed.ReleaseReads();
            await harness.PollUntilAsync(
                () => Transitions(client).Count > 0 && client.OwnerSnapshots[^1].State.PositionX < -8f,
                "the loaded arrival");
            Assert.Equal(PlaceTestLayouts.DoorId, Assert.Single(Transitions(client)).TransitionId);
            AssertAt(client.OwnerSnapshots[^1].State, -9f, 10f, 0f);
        }
        finally
        {
            streamed.ReleaseReads();
        }
    }

    [Fact]
    public async Task APlayerThatStepsIntoAVolumeStandsAtTheOtherEndsArrivalInTheSameTickAndCanWalkBack()
    {
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            Places = PlaceTestLayouts.Surface(PlaceTestLayouts.Stairs)
        });
        var character = harness.AddCharacter("Stair Walker") with { SavedState = Saved(harness, 6f, -9f) };
        harness.GameService.AddCharacter(character);
        await harness.StartAsync();
        var owner = await harness.JoinAsync(character);
        var entityId = owner.JoinAccepted!.ControlledEntityId;
        var walker = new Walker(harness, owner);

        await walker.WalkUntilAsync(1, 9f, -9f, () => Transitions(owner).Count == 1);
        var down = Assert.Single(Transitions(owner));
        Assert.Equal((PlaceTestLayouts.StairsId, (byte)1), (down.TransitionId, down.ArrivalEnd));
        await harness.PollUntilAsync(
            () => owner.OwnerSnapshots.Any(snapshot => snapshot.ServerTick >= down.ServerTick),
            "an owner snapshot of the transition's tick or later");

        // Every snapshot before the tick shows the character on its way to the volume, and the
        // first one from the tick on shows it standing at the arrival with the arrival's facing.
        Assert.All(
            owner.OwnerSnapshots.Where(snapshot => snapshot.ServerTick < down.ServerTick),
            snapshot => Assert.True(snapshot.State.PositionX > 5f && snapshot.State.PositionZ < -8f));
        AssertAt(owner.OwnerSnapshots.First(snapshot => snapshot.ServerTick >= down.ServerTick).State, -6f, 9f, 90f);

        // The arrival lies outside every volume, so the character stays there.
        await harness.PollForAsync(TimeSpan.FromMilliseconds(500));
        Assert.Single(Transitions(owner));
        AssertAt(owner.OwnerSnapshots[^1].State, -6f, 9f, 90f);
        var metrics = harness.PerformanceMetrics!.CaptureAndReset();
        Assert.Equal((1, 0), (metrics.PlaceTransitionsMoved, metrics.PlaceTransitionsFailed));

        await walker.WalkUntilAsync(2, -9f, 9f, () => Transitions(owner).Count == 2);
        var up = Transitions(owner)[1];
        Assert.Equal((PlaceTestLayouts.StairsId, (byte)0), (up.TransitionId, up.ArrivalEnd));
        Assert.True(up.ServerTick > down.ServerTick);
        await harness.PollUntilAsync(
            () => owner.OwnerSnapshots.Any(snapshot => snapshot.ServerTick >= up.ServerTick),
            "an owner snapshot after the way back");
        AssertAt(owner.OwnerSnapshots.First(snapshot => snapshot.ServerTick >= up.ServerTick).State, 6f, -9f, 180f);
        Assert.DoesNotContain(owner.Despawns, despawn => despawn.EntityId == entityId);
    }

    // A one-way transition leads to its arrival-only end and never away from it: the traveller
    // that stands at that end's arrival, and a player at (0, 0, 0), where the all-zero volume of
    // the end's document lies, stay where they are.
    [Fact]
    public async Task AOneWayTransitionLeadsToItsArrivalOnlyEndAndNeverAwayFromIt()
    {
        var places = PlaceTestLayouts.Surface(PlaceTestLayouts.OneWay);
        Assert.True(places.TryFindTransitionEnd(9f, 0f, -9f, out var entered, out var enteredEnd));
        Assert.Equal((0, 0), (entered, enteredEnd));
        Assert.False(places.TryFindTransitionEnd(0f, 0f, 0f, out _, out _));
        Assert.False(places.TryFindTransitionEnd(-6f, 0f, 9f, out _, out _));

        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions { Places = places });
        var traveller = harness.AddCharacter("One Way Walker") with { SavedState = Saved(harness, 6f, -9f) };
        var stander = harness.AddCharacter("Origin Stander") with { SavedState = Saved(harness, 0f, 0f) };
        harness.GameService.AddCharacter(traveller);
        harness.GameService.AddCharacter(stander);
        await harness.StartAsync();
        var standerClient = await harness.JoinAsync(stander);
        var owner = await harness.JoinAsync(traveller);

        await new Walker(harness, owner).WalkUntilAsync(1, 9f, -9f, () => Transitions(owner).Count == 1);
        var arrived = Assert.Single(Transitions(owner));
        Assert.Equal((PlaceTestLayouts.OneWayId, (byte)1), (arrived.TransitionId, arrived.ArrivalEnd));
        await harness.PollUntilAsync(
            () => owner.OwnerSnapshots.Any(snapshot => snapshot.ServerTick >= arrived.ServerTick),
            "an owner snapshot of the transition's tick or later");
        AssertAt(owner.OwnerSnapshots.First(snapshot => snapshot.ServerTick >= arrived.ServerTick).State, -6f, 9f, 90f);

        await harness.PollForAsync(TimeSpan.FromMilliseconds(500));
        Assert.Single(Transitions(owner));
        AssertAt(owner.OwnerSnapshots[^1].State, -6f, 9f, 90f);
        Assert.Empty(Transitions(standerClient));
        AssertAt(standerClient.OwnerSnapshots[^1].State, 0f, 0f, 0f);
        var metrics = harness.PerformanceMetrics!.CaptureAndReset();
        Assert.Equal((1, 0), (metrics.PlaceTransitionsMoved, metrics.PlaceTransitionsFailed));
    }

    [Fact]
    public async Task TheViewersOfTheOldPlaceLoseThePlayerOnceAndTheViewersAtTheArrivalGetIt()
    {
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            Places = PlaceTestLayouts.Surface(PlaceTestLayouts.Stairs),
            InterestManagement = new InterestManagementConfig(4f, 8f, 10f)
        });
        var traveller = harness.AddCharacter("Travelling Hero") with { SavedState = Saved(harness, 6f, -9f) };
        var stayer = harness.AddCharacter("Staying Hero") with { SavedState = Saved(harness, 4f, -6f) };
        var greeter = harness.AddCharacter("Greeting Hero") with { SavedState = Saved(harness, -5f, 7f) };
        harness.GameService.AddCharacter(traveller);
        harness.GameService.AddCharacter(stayer);
        harness.GameService.AddCharacter(greeter);
        await harness.StartAsync();
        var greeterClient = await harness.JoinAsync(greeter);
        var stayerClient = await harness.JoinAsync(stayer);
        var owner = await harness.JoinAsync(traveller);
        var entityId = owner.JoinAccepted!.ControlledEntityId;
        await harness.PollUntilAsync(
            () => stayerClient.Spawns.Any(spawn => spawn.EntityId == entityId),
            "the staying hero to see the traveller");
        Assert.DoesNotContain(greeterClient.Spawns, spawn => spawn.EntityId == entityId);

        await new Walker(harness, owner).WalkUntilAsync(1, 9f, -9f, () => Transitions(owner).Count == 1);
        await harness.PollUntilAsync(
            () => greeterClient.Spawns.Any(spawn => spawn.EntityId == entityId),
            "the greeting hero to see the traveller arrive");
        await harness.PollForAsync(TimeSpan.FromMilliseconds(500));

        var despawn = Assert.Single(stayerClient.Despawns, value => value.EntityId == entityId);
        Assert.Equal(PlaceTransitionTickPhase.DespawnReason, despawn.Reason);
        Assert.Single(stayerClient.Spawns, spawn => spawn.EntityId == entityId);
        var arrived = Assert.Single(greeterClient.Spawns, spawn => spawn.EntityId == entityId).InitialState;
        Assert.Equal((-6f, 9f), (arrived.PositionX, arrived.PositionZ));
        Assert.DoesNotContain(greeterClient.Despawns, value => value.EntityId == entityId);
        Assert.DoesNotContain(owner.Despawns, value => value.EntityId == entityId);
    }

    [Fact]
    public async Task APlayerThatChangesPlaceLosesItsTargetAndTheMobThatFoughtItTurnsHome()
    {
        var wolves = RealtimeMobAiTests.WolvesAt([6f], damage: 1, aggression: WorldActorAggressionIds.Defensive);
        // Neither the leash nor the give-up time ends this fight within the test.
        foreach (var brain in wolves.Catalog.BrainProfiles)
        {
            brain.GiveUpSeconds = WorldActorCombatRules.MaximumGiveUpSeconds;
        }

        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            EnableWorldActors = true,
            WorldActorDocument = wolves,
            ItemCatalog = TestCatalog(minimumDamage: 1, maximumDamage: 1),
            CombatRules = TestRules(respawnSeconds: 30f),
            PlayerVersusPlayer = true,
            CombatRandom = new LowestRoll(),
            Places = PlaceTestLayouts.Surface(PlaceTestLayouts.Stairs)
        });
        var archer = harness.AddCharacter("Fleeing Archer") with { Equipment = ArcherEquipment(50) };
        harness.GameService.AddCharacter(archer);
        await harness.StartAsync();
        var client = await harness.JoinAsync(archer);
        var archerEntityId = client.JoinAccepted!.ControlledEntityId;
        var wolf = await WaitForWolfAsync(harness, client);
        client.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(
            () => States(client).Any(value => value.EntityId == wolf.EntityId && value.TargetEntityId == archerEntityId),
            "the wolf to fight back");

        Assert.DoesNotContain(States(client), value => value.LifeState == RealtimeCombatLifeState.Evading);
        await new Walker(harness, client).WalkUntilAsync(1, 9f, -9f, () => Transitions(client).Count == 1);

        // The Mob may turn in the very tick of the transition, so its state can come with it.
        await harness.PollUntilAsync(
            () => States(client).Any(value => value.EntityId == wolf.EntityId
                && value.LifeState == RealtimeCombatLifeState.Evading
                && value.TargetEntityId == 0),
            "the wolf to turn home");
        var archerState = States(client).Last(value => value.EntityId == archerEntityId);
        Assert.Equal(0ul, archerState.TargetEntityId);
    }

    [Fact]
    public async Task AnArrowThatLandsAfterItsShooterChangedPlaceHurtsTheMobWhichFightsOnlyInItsOwnPlace()
    {
        var wolves = RealtimeMobAiTests.WolvesAt(
            [9f],
            damage: 1,
            aggression: WorldActorAggressionIds.Defensive,
            positionsZ: [12f]);
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            EnableWorldActors = true,
            WorldActorDocument = wolves,
            ItemCatalog = TestCatalog(minimumDamage: 1, maximumDamage: 1, range: 25f),
            CombatRules = TestRules(respawnSeconds: 30f),
            PlayerVersusPlayer = true,
            CombatRandom = new LowestRoll(),
            Places = PlaceTestLayouts.WestAndEast(PlaceTestLayouts.Gate)
        });
        var shooter = harness.AddCharacter("Leaving Shooter") with
        {
            Equipment = ArcherEquipment(50),
            SavedState = Saved(harness, 9f, -7.5f)
        };
        var guard = harness.AddCharacter("Staying Guard") with
        {
            Equipment = ArcherEquipment(50),
            SavedState = Saved(harness, 7f, 12f)
        };
        harness.GameService.AddCharacter(shooter);
        harness.GameService.AddCharacter(guard);
        await harness.StartAsync();
        var guardClient = await harness.JoinAsync(guard);
        var shooterClient = await harness.JoinAsync(shooter);
        var shooterEntityId = shooterClient.JoinAccepted!.ControlledEntityId;
        var guardEntityId = guardClient.JoinAccepted!.ControlledEntityId;
        var wolf = await WaitForWolfAsync(harness, guardClient);

        // The arrow flies 19.5 m at 30 m/s, about 20 ticks, while the shooter steps 0.5 m into
        // the gate and leaves for the west.
        shooterClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(
            () => Events(shooterClient).Any(value => value.Kind == RealtimeCombatEventKind.AttackReleased
                && value.SourceEntityId == shooterEntityId),
            "the shooter's arrow");
        await new Walker(harness, shooterClient).WalkUntilAsync(1, 9f, -9f, () => Transitions(shooterClient).Count == 1);
        var transitionTick = Transitions(shooterClient)[0].ServerTick;
        await harness.PollUntilAsync(
            () => Events(guardClient).Any(value => IsHitOn(value, shooterEntityId, wolf.EntityId)),
            "the arrow to hit the wolf");
        var hit = EventBatches(guardClient)
            .First(batch => batch.Events.Any(value => IsHitOn(value, shooterEntityId, wolf.EntityId)));
        Assert.True(hit.ServerTick > transitionTick);
        Assert.Equal(1, hit.Events.First(value => IsHitOn(value, shooterEntityId, wolf.EntityId)).Damage);

        // The shooter stands in another place, so the wolf neither takes it as its target nor
        // chases it.
        await harness.PollForAsync(TimeSpan.FromMilliseconds(500));
        Assert.DoesNotContain(
            States(guardClient),
            value => value.EntityId == wolf.EntityId && value.TargetEntityId == shooterEntityId);

        // An attacker beside it in its own place becomes its target.
        guardClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(
            () => States(guardClient).Any(value => value.EntityId == wolf.EntityId && value.TargetEntityId == guardEntityId),
            "the wolf to fight the guard");
        Assert.DoesNotContain(
            States(guardClient),
            value => value.EntityId == wolf.EntityId && value.TargetEntityId == shooterEntityId);
    }

    // The Mob fights the shooter when it leaves, so it walks home while the arrow still flies.
    [Theory]
    [InlineData(1, false)]
    [InlineData(30, true)]
    public async Task AnArrowInFlightHitsTheMobThatWalksHomeBecauseItsShooterChangedPlace(int damage, bool kills)
    {
        var wolves = RealtimeMobAiTests.WolvesAt(
            [9f],
            damage: 1,
            aggression: WorldActorAggressionIds.Defensive,
            positionsZ: [12f]);
        // The first arrow brings the wolf about 9 m toward the shooter before the second leaves,
        // which then flies for about a second, while the walk home takes two.
        await using var harness = LongShotHarness(wolves, damage, attackIntervalSeconds: 4f);
        var (shooterClient, watcherClient) = await JoinShooterAndWatcherAsync(harness);
        var shooterEntityId = shooterClient.JoinAccepted!.ControlledEntityId;
        var wolf = await WaitForWolfAsync(harness, watcherClient);
        shooterClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(() => Releases(shooterClient, shooterEntityId) == 2, "the shooter's second arrow");
        await new Walker(harness, shooterClient).WalkUntilAsync(1, 9f, -9f, () => Transitions(shooterClient).Count == 1);
        await harness.PollUntilAsync(() => HitTicks(watcherClient, shooterEntityId, wolf.EntityId).Count == 2, "the second arrow to hit");

        Assert.Equal(2, Releases(watcherClient, shooterEntityId));
        Assert.True(HitTicks(watcherClient, shooterEntityId, wolf.EntityId)[1] > Transitions(shooterClient)[0].ServerTick);
        if (kills)
        {
            await harness.PollUntilAsync(
                () => WolfStates(watcherClient, wolf.EntityId).Any(value => value.LifeState == RealtimeCombatLifeState.Dead),
                "the wolf to die");
        }
        else
        {
            await harness.PollUntilAsync(
                () => WolfStates(watcherClient, wolf.EntityId)[^1].LifeState == RealtimeCombatLifeState.Alive,
                "the wolf to come home");
            var home = WolfStates(watcherClient, wolf.EntityId)[^1];
            Assert.Equal((home.MaximumHealth, 0ul), (home.Health, home.TaggedByEntityId));
        }

        // The hit landed on its way home.
        var states = WolfStates(watcherClient, wolf.EntityId);
        var before = states.First(value => value.LifeState == RealtimeCombatLifeState.Evading);
        Assert.Equal(before.MaximumHealth - damage, before.Health);
        var after = states.First(value => value.StateRevision > before.StateRevision && value.Health != before.Health);
        Assert.Equal(
            (Math.Max(0, before.Health - damage), kills ? RealtimeCombatLifeState.Dead : RealtimeCombatLifeState.Evading),
            (after.Health, after.LifeState));
    }

    [Fact]
    public async Task AMobHurtByAShooterWhoLeftRecoversWhenItGivesUpAndIsFreeForEveryone()
    {
        var wolves = RealtimeMobAiTests.WolvesAt(
            [9f],
            damage: 1,
            aggression: WorldActorAggressionIds.Defensive,
            positionsZ: [12f]);
        foreach (var brain in wolves.Catalog.BrainProfiles)
        {
            brain.GiveUpSeconds = 1f;
        }

        await using var harness = LongShotHarness(wolves, damage: 7);
        var (shooterClient, watcherClient) = await JoinShooterAndWatcherAsync(harness);
        var shooterEntityId = shooterClient.JoinAccepted!.ControlledEntityId;
        var wolf = await WaitForWolfAsync(harness, watcherClient);
        shooterClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), wolf.EntityId));
        await harness.PollUntilAsync(() => Releases(shooterClient, shooterEntityId) == 1, "the shooter's arrow");
        await new Walker(harness, shooterClient).WalkUntilAsync(1, 9f, -9f, () => Transitions(shooterClient).Count == 1);
        await harness.PollUntilAsync(
            () => WolfStates(watcherClient, wolf.EntityId).Any(value => value.Health < value.MaximumHealth),
            "the arrow to hurt the wolf");
        var hurt = WolfStates(watcherClient, wolf.EntityId).First(value => value.Health < value.MaximumHealth);
        Assert.True(HitTicks(watcherClient, shooterEntityId, wolf.EntityId)[0] > Transitions(shooterClient)[0].ServerTick);
        Assert.Equal(
            (hurt.MaximumHealth - 7, shooterEntityId, RealtimeCombatLifeState.Alive),
            (hurt.Health, hurt.TaggedByEntityId, hurt.LifeState));

        await harness.PollUntilAsync(
            () => WolfStates(watcherClient, wolf.EntityId)[^1] is { TaggedByEntityId: 0 } state && state.Health == state.MaximumHealth,
            "the wolf to recover");
        Assert.All(WolfStates(watcherClient, wolf.EntityId), value => Assert.Equal(0ul, value.TargetEntityId));
    }

    [Fact]
    public async Task AnArrowInFlightHitsThePlayerWhoChangedPlaceAndNoOtherFollows()
    {
        await using var harness = LongShotHarness(null, damage: 7);
        var (travellerClient, hunterClient) = await JoinShooterAndWatcherAsync(harness);
        var travellerEntityId = travellerClient.JoinAccepted!.ControlledEntityId;
        var hunterEntityId = hunterClient.JoinAccepted!.ControlledEntityId;
        await harness.PollUntilAsync(
            () => hunterClient.Spawns.Any(spawn => spawn.EntityId == travellerEntityId),
            "the hunter to see the traveller");
        hunterClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), travellerEntityId));
        await harness.PollUntilAsync(() => Releases(hunterClient, hunterEntityId) == 1, "the hunter's arrow");
        await new Walker(harness, travellerClient).WalkUntilAsync(1, 9f, -9f, () => Transitions(travellerClient).Count == 1);
        var transitionTick = Transitions(travellerClient)[0].ServerTick;
        var released = Releases(hunterClient, hunterEntityId);
        await harness.PollUntilAsync(
            () => HitTicks(hunterClient, hunterEntityId, travellerEntityId).Count >= released,
            "every arrow in flight to hit the traveller");
        await harness.PollForAsync(TimeSpan.FromSeconds(1));

        // The arrows that flew when the traveller left hurt it in its new place, and both sides
        // hear of it; the hunter shoots no more.
        Assert.Equal(released, Releases(hunterClient, hunterEntityId));
        var hits = HitTicks(hunterClient, hunterEntityId, travellerEntityId);
        Assert.Equal(released, hits.Count);
        Assert.All(hits, tick => Assert.True(tick > transitionTick));
        Assert.Equal(hits, HitTicks(travellerClient, hunterEntityId, travellerEntityId));
        var state = OwnerStates(travellerClient)[^1];
        Assert.Equal(state.MaximumHealth - (7 * released), state.Health);
        AssertAt(travellerClient.OwnerSnapshots[^1].State, -6f, 9f, 90f);
    }

    [Fact]
    public async Task TheViewersOfAPlayerWhoRespawnsInAnotherPlaceLoseItOnceAndGetNoSpawn()
    {
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            ItemCatalog = TestCatalog(minimumDamage: 500, maximumDamage: 500),
            CombatRules = TestRules(respawnSeconds: 0.5f),
            PlayerVersusPlayer = true,
            CombatRandom = new LowestRoll(),
            Places = PlaceTestLayouts.WestAndEast(),
            InterestManagement = new InterestManagementConfig(4f, 8f, 10f)
        });
        var victim = harness.AddCharacter("Eastern Victim") with { SavedState = Saved(harness, 10f, 0f) };
        var watcher = harness.AddCharacter("Eastern Watcher") with { SavedState = Saved(harness, 10f, 2f) };
        var archer = harness.AddCharacter("Eastern Archer") with
        {
            Equipment = ArcherEquipment(50),
            SavedState = Saved(harness, 10f, -2f)
        };
        harness.GameService.AddCharacter(victim);
        harness.GameService.AddCharacter(watcher);
        harness.GameService.AddCharacter(archer);
        await harness.StartAsync();
        var watcherClient = await harness.JoinAsync(watcher);
        var archerClient = await harness.JoinAsync(archer);
        var victimClient = await harness.JoinAsync(victim);
        var victimEntityId = victimClient.JoinAccepted!.ControlledEntityId;
        await harness.PollUntilAsync(
            () => watcherClient.Spawns.Any(spawn => spawn.EntityId == victimEntityId)
                && archerClient.Spawns.Any(spawn => spawn.EntityId == victimEntityId),
            "the watcher and the archer to see the victim");

        archerClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), victimEntityId));
        await harness.PollUntilAsync(
            () => OwnerStates(victimClient).Any(value => value.LifeState == RealtimeCombatLifeState.Alive && value.LifeSequence == 2),
            "the victim to respawn at the spawn in the west");
        await harness.PollForAsync(TimeSpan.FromMilliseconds(500));

        var respawned = victimClient.OwnerSnapshots[^1].State;
        Assert.Equal((0f, -1f), (respawned.PositionX, respawned.PositionZ));
        foreach (var viewer in new[] { watcherClient, archerClient })
        {
            var despawn = Assert.Single(viewer.Despawns, value => value.EntityId == victimEntityId);
            Assert.Equal(CombatSystem.RespawnedReason, despawn.Reason);
            Assert.Single(viewer.Spawns, spawn => spawn.EntityId == victimEntityId);
        }
    }

    [Fact]
    public async Task TheViewersOfAPlayerWhomAnAdminTeleportMovesIntoAnotherPlaceLoseItOnceAndGetNoSpawn()
    {
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            EnableAdminTools = true,
            Places = PlaceTestLayouts.WestAndEast(),
            InterestManagement = new InterestManagementConfig(4f, 8f, 10f)
        });
        var traveller = harness.AddCharacter("Teleported Traveller") with { SavedState = Saved(harness, -2f, 0f) };
        var watcher = harness.AddCharacter("Western Watcher") with { SavedState = Saved(harness, -2f, 2f) };
        harness.GameService.AddCharacter(traveller);
        harness.GameService.AddCharacter(watcher);
        await harness.StartAsync();
        var watcherClient = await harness.JoinAsync(watcher);
        var owner = await harness.JoinAsync(traveller);
        var entityId = owner.JoinAccepted!.ControlledEntityId;
        await harness.PollUntilAsync(
            () => watcherClient.Spawns.Any(spawn => spawn.EntityId == entityId),
            "the watcher to see the traveller");

        owner.Send(RealtimeProtocol.EncodeAdminIntent(RealtimeAdminIntent.CreateTeleport(Guid.NewGuid(), 10f, 0.05f, 6f)));
        await harness.PollUntilAsync(
            () => watcherClient.Despawns.Any(despawn => despawn.EntityId == entityId)
                && owner.OwnerSnapshots.Any(snapshot => Math.Abs(snapshot.State.PositionX - 10f) < 0.001f),
            "the teleport into the east");
        await harness.PollForAsync(TimeSpan.FromMilliseconds(500));

        var despawn = Assert.Single(watcherClient.Despawns, value => value.EntityId == entityId);
        Assert.Equal(AdminIntentHandler.TeleportedReason, despawn.Reason);
        Assert.Single(watcherClient.Spawns, spawn => spawn.EntityId == entityId);
        Assert.DoesNotContain(owner.Despawns, value => value.EntityId == entityId);
    }

    [Fact]
    public async Task APlayerThatAttacksAPlayerWhoChangesPlaceLosesItsTarget()
    {
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            ItemCatalog = TestCatalog(minimumDamage: 1, maximumDamage: 1),
            CombatRules = TestRules(respawnSeconds: 30f),
            PlayerVersusPlayer = true,
            CombatRandom = new LowestRoll(),
            Places = PlaceTestLayouts.Surface(PlaceTestLayouts.Stairs)
        });
        var traveller = harness.AddCharacter("Hunted Traveller") with { SavedState = Saved(harness, 6f, -9f) };
        var hunter = harness.AddCharacter("Staying Hunter") with
        {
            Equipment = ArcherEquipment(50),
            SavedState = Saved(harness, 4f, -6f)
        };
        harness.GameService.AddCharacter(traveller);
        harness.GameService.AddCharacter(hunter);
        await harness.StartAsync();
        var hunterClient = await harness.JoinAsync(hunter);
        var travellerClient = await harness.JoinAsync(traveller);
        var travellerEntityId = travellerClient.JoinAccepted!.ControlledEntityId;
        await harness.PollUntilAsync(
            () => hunterClient.Spawns.Any(spawn => spawn.EntityId == travellerEntityId),
            "the hunter to see the traveller");
        hunterClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), travellerEntityId));
        await harness.PollUntilAsync(
            () => OwnerStates(travellerClient).Any(value => value.Health < value.MaximumHealth),
            "the hunter to hit the traveller");

        await new Walker(harness, travellerClient).WalkUntilAsync(1, 9f, -9f, () => Transitions(travellerClient).Count == 1);
        var transitionTick = Transitions(travellerClient)[0].ServerTick;

        // Up to the transition the hunter attacks the traveller; from its tick on the hunter
        // holds no target, as when its target died.
        await harness.PollUntilAsync(
            () => OwnerStates(hunterClient).Any(value => value.ServerTick >= transitionTick),
            "the hunter's combat state of the transition");
        Assert.Equal(
            travellerEntityId,
            OwnerStates(hunterClient).Last(value => value.ServerTick < transitionTick).TargetEntityId);
        var cleared = OwnerStates(hunterClient).First(value => value.ServerTick >= transitionTick);
        Assert.Equal(transitionTick, cleared.ServerTick);
        Assert.Equal(
            (0ul, RealtimeCombatAttackStatus.Idle, RealtimeCombatLifeState.Alive),
            (cleared.TargetEntityId, cleared.AttackStatus, cleared.LifeState));
        await harness.PollForAsync(TimeSpan.FromMilliseconds(300));
        Assert.All(
            OwnerStates(hunterClient).Where(value => value.ServerTick >= transitionTick),
            value => Assert.Equal(0ul, value.TargetEntityId));
        Assert.All(OwnerStates(travellerClient), value => Assert.Equal(RealtimeCombatLifeState.Alive, value.LifeState));
    }

    [Fact]
    public async Task AnOpenWorldInteractionClosesOutOfRangeWhenThePlayerChangesPlace()
    {
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            EnableWorldActors = true,
            Places = PlaceTestLayouts.Surface(PlaceTestLayouts.Door)
        });
        var character = harness.AddCharacter("Door Visitor");
        await harness.StartAsync();
        var client = await harness.JoinAsync(character);
        var services = await RealtimeWorldActorInteractionTests.WaitForServicesAsync(harness, client);
        client.SendWorldIntent(RealtimeWorldActorInteractionTests.CreateOpen(character.SimulationSessionId, services));
        await harness.PollUntilAsync(() => client.WorldOpened.Count == 1, "the open");

        await new Walker(harness, client).WalkUntilAsync(
            1,
            2f,
            -2f,
            () => Transitions(client).Count == 1 && client.WorldClosures.Count == 1);

        var closed = Assert.Single(client.WorldClosures);
        Assert.Equal("world_interaction_out_of_range", closed.Code);
        Assert.True(
            client.IndexOfFirst(RealtimeMessageType.OwnerPlaceTransition)
                < client.IndexOfFirst(RealtimeMessageType.WorldInteractionClosed));
    }

    [Fact]
    public async Task AnArrivalWithoutGroundMovesNobodyAndADeadPlayerOrABodyInTheVolumeIsLeftAlone()
    {
        await using var harness = RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            ItemCatalog = TestCatalog(minimumDamage: 500, maximumDamage: 500),
            CombatRules = TestRules(respawnSeconds: 60f),
            PlayerVersusPlayer = true,
            CombatRandom = new LowestRoll(),
            Places = PlaceTestLayouts.Surface(PlaceTestLayouts.Broken)
        });
        var victim = harness.AddCharacter("Stranded Victim") with { SavedState = Saved(harness, 6f, 9f) };
        var lingerer = harness.AddCharacter("Stranded Lingerer") with { SavedState = Saved(harness, 6f, 8.5f) };
        var archer = harness.AddCharacter("Waiting Archer") with
        {
            Equipment = ArcherEquipment(50),
            SavedState = Saved(harness, 5f, 5f)
        };
        harness.GameService.AddCharacter(victim);
        harness.GameService.AddCharacter(lingerer);
        harness.GameService.AddCharacter(archer);
        await harness.StartAsync();
        var archerClient = await harness.JoinAsync(archer);
        var victimClient = await harness.JoinAsync(victim);
        var victimEntityId = victimClient.JoinAccepted!.ControlledEntityId;
        var metrics = harness.PerformanceMetrics!;

        // A living player in the volume stays, every tick counts a failure, and the warning is
        // logged once.
        await new Walker(harness, victimClient).WalkUntilAsync(1, 9f, 9f, () => IsInBrokenVolume(victimClient));
        await harness.PollForAsync(TimeSpan.FromMilliseconds(300));
        var living = metrics.CaptureAndReset();
        Assert.True(living.PlaceTransitionsFailed > 0);
        Assert.Equal(0, living.PlaceTransitionsMoved);
        Assert.Empty(Transitions(victimClient));
        Assert.True(IsInBrokenVolume(victimClient));
        var warning = Assert.Single(harness.Logger.Entries, entry => entry.Template == FailedArrivalTemplate);
        Assert.Contains(PlaceTestLayouts.BrokenId, warning.Message, StringComparison.Ordinal);

        // A dead player in the volume is left alone.
        archerClient.SendCombatIntent(RealtimeCombatIntent.CreateAttackTarget(Guid.NewGuid(), victimEntityId));
        await harness.PollUntilAsync(
            () => OwnerStates(victimClient).Any(value => value.LifeState == RealtimeCombatLifeState.Dead),
            "the victim to die");
        metrics.CaptureAndReset();
        await harness.PollForAsync(TimeSpan.FromMilliseconds(300));
        Assert.Equal(0, metrics.CaptureAndReset().PlaceTransitionsFailed);

        // So is a lingering body.
        var lingererClient = await harness.JoinAsync(lingerer);
        var lingererEntityId = lingererClient.JoinAccepted!.ControlledEntityId;
        await new Walker(harness, lingererClient).WalkUntilAsync(1, 9.5f, 8.5f, () => IsInBrokenVolume(lingererClient));
        await harness.PollForAsync(TimeSpan.FromMilliseconds(200));
        Assert.True(metrics.CaptureAndReset().PlaceTransitionsFailed > 0);
        lingererClient.Stop();
        await harness.PollUntilAsync(
            () => !harness.Bindings.TryGetConnectionId(lingererEntityId, out _),
            "the body to stay without a connection");
        metrics.CaptureAndReset();
        await harness.PollForAsync(TimeSpan.FromMilliseconds(300));
        Assert.Equal(0, metrics.CaptureAndReset().PlaceTransitionsFailed);
        Assert.Single(harness.Logger.Entries, entry => entry.Template == FailedArrivalTemplate);
    }

    internal static IReadOnlyList<RealtimeOwnerPlaceTransition> Transitions(RealtimeRecordingClient client)
    {
        return client.Decode<RealtimeOwnerPlaceTransition>(
            RealtimeMessageType.OwnerPlaceTransition,
            RealtimeProtocol.TryDecodeOwnerPlaceTransition);
    }

    // A state that GameService saved on the ground of the harness World with its collision.
    internal static SimulationSavedCharacterState Saved(RealtimeServerHarness harness, float x, float z)
    {
        return new SimulationSavedCharacterState(
            RealtimeServerHarness.WorldId,
            harness.StaticCollisionWorld.Revision,
            x,
            0f,
            z,
            0f,
            100,
            100);
    }

    // Two archers 19.5 m apart in the east place, one of them half a meter from the gate, whose
    // arrows fly at 10 m/s, so one is in the air for two seconds.
    private static RealtimeServerHarness LongShotHarness(
        WorldActorRuntime? actors,
        int damage,
        float attackIntervalSeconds = 0.5f)
    {
        var items = TestCatalog(minimumDamage: damage, maximumDamage: damage, range: 25f, attackIntervalSeconds: attackIntervalSeconds);
        items.WeaponFamilies.Single(family => family.Id == "bow").ProjectileSpeed = 10f;
        return RealtimeServerHarness.Create(new RealtimeServerHarnessOptions
        {
            EnableWorldActors = actors is not null,
            WorldActorDocument = actors,
            ItemCatalog = items,
            CombatRules = TestRules(respawnSeconds: 30f),
            PlayerVersusPlayer = true,
            CombatRandom = new LowestRoll(),
            Places = PlaceTestLayouts.WestAndEast(PlaceTestLayouts.Gate)
        });
    }

    private static async Task<(RealtimeRecordingClient AtTheGate, RealtimeRecordingClient Watcher)> JoinShooterAndWatcherAsync(
        RealtimeServerHarness harness)
    {
        var leaver = harness.AddCharacter("Leaving Archer") with
        {
            Equipment = ArcherEquipment(50),
            SavedState = Saved(harness, 9f, -7.5f)
        };
        var watcher = harness.AddCharacter("Staying Archer") with
        {
            Equipment = ArcherEquipment(50),
            SavedState = Saved(harness, 7f, 12f)
        };
        harness.GameService.AddCharacter(leaver);
        harness.GameService.AddCharacter(watcher);
        await harness.StartAsync();
        var watcherClient = await harness.JoinAsync(watcher);
        return (await harness.JoinAsync(leaver), watcherClient);
    }

    private static int Releases(RealtimeRecordingClient client, ulong sourceEntityId)
    {
        return Events(client).Count(value => value.Kind == RealtimeCombatEventKind.AttackReleased && value.SourceEntityId == sourceEntityId);
    }

    private static IReadOnlyList<uint> HitTicks(RealtimeRecordingClient client, ulong sourceEntityId, ulong targetEntityId)
    {
        return EventBatches(client)
            .SelectMany(batch => batch.Events.Where(value => IsHitOn(value, sourceEntityId, targetEntityId)).Select(_ => batch.ServerTick))
            .ToArray();
    }

    private static IReadOnlyList<RealtimeCombatantState> WolfStates(RealtimeRecordingClient client, ulong entityId)
    {
        return States(client).Where(value => value.EntityId == entityId).ToArray();
    }

    private static IReadOnlyList<RealtimeCombatEventBatch> EventBatches(RealtimeRecordingClient client)
    {
        return client.Decode<RealtimeCombatEventBatch>(
            RealtimeMessageType.CombatEventBatch,
            RealtimeProtocol.TryDecodeCombatEventBatch);
    }

    private static bool IsHitOn(RealtimeCombatEvent value, ulong sourceEntityId, ulong targetEntityId)
    {
        return value.Kind == RealtimeCombatEventKind.Hit
            && value.SourceEntityId == sourceEntityId
            && value.TargetEntityId == targetEntityId;
    }

    private static bool IsInBrokenVolume(RealtimeRecordingClient client)
    {
        return client.OwnerSnapshots.Count > 0
            && client.OwnerSnapshots[^1].State is { PositionX: >= 8.2f and <= 9.8f, PositionZ: >= 8.2f and <= 9.8f };
    }

    private static void AssertAt(RealtimePlayerState state, float x, float z, float yaw)
    {
        Assert.Equal(x, state.PositionX, 3);
        Assert.Equal(0f, state.PositionY, 3);
        Assert.Equal(z, state.PositionZ, 3);
        Assert.Equal(yaw, state.YawDegrees, 3);
    }

    // Sends movement inputs along a one-waypoint path as a client does, one about every tick,
    // until the condition holds; a new path needs a new path id.
    private sealed class Walker(RealtimeServerHarness harness, RealtimeRecordingClient client)
    {
        private uint sequence;

        public async Task WalkUntilAsync(uint pathId, float x, float z, Func<bool> done)
        {
            using var timeout = RealtimeServerHarness.CreateTimeout();
            harness.PollClients();
            while (!done())
            {
                sequence++;
                client.Send(
                    RealtimeProtocol.EncodeMovementInputBatch(new RealtimeMovementInputBatch(
                        [new RealtimeMovementInput(sequence, sequence, pathId)],
                        new RealtimeMovementPath(pathId, [new RealtimeMovementPathWaypoint(x, 0f, z)]))),
                    DeliveryMethod.Sequenced,
                    RealtimeProtocol.MovementInputChannel);
                await Task.Delay(30, timeout.Token);
                harness.PollClients();
            }
        }
    }
}
