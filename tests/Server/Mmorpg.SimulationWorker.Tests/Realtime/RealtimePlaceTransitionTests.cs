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
// interactions of the old place end. The transitions of PlaceTestLayouts lie on the flat ground
// of the harness World.
public sealed class RealtimePlaceTransitionTests
{
    private const string FailedArrivalTemplate =
        "[SIMULATION] Transition {TransitionId} has no walkable ground at the arrival of end {ArrivalEnd}, so no player goes through it to that end.";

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
