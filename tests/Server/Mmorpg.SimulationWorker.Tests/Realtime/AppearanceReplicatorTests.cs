using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.SimulationWorker.Appearance;
using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.SimulationWorker.Items;
using Mmorpg.SimulationWorker.Realtime;

namespace Mmorpg.SimulationWorker.Tests.Realtime;

// The appearance replicator, driven tick by tick in memory, so the order of spawns, changes,
// and broadcasts is exact.
public sealed class AppearanceReplicatorTests
{
    [Fact]
    public void AChangeBeforeTheFirstBroadcastReachesTheViewersTheSpawnReached()
    {
        using var fixture = new RealtimeLoopFixture();
        var looks = new CharacterLookStore();
        var replicator = new AppearanceReplicator(
            fixture.Registry,
            fixture.Sender,
            fixture.Presence,
            fixture.Entities,
            fixture.Bindings,
            fixture.CharacterItemStateStore,
            looks,
            AppearanceReplicationSettings.Default,
            fixture.FailureIsolation);
        fixture.Presence.Appearances = replicator;
        var hooded = fixture.ConnectPlayer(1, "Hooded");
        var viewer = fixture.ConnectPlayer(2, "Viewer");
        foreach (var player in new[] { hooded, viewer })
        {
            looks.Register(
                player.Session.CharacterId,
                player.Session.SimulationSessionId,
                player.Session.SimulationSessionToken,
                new CharacterLook(CharacterStateTestData.Appearance));
        }

        // The viewer sees the player spawn with the hood up before any broadcast ran.
        SpawnEveryoneForEveryone(fixture);
        var spawn = Decode<RealtimeEntitySpawn>(viewer.Peer, RealtimeMessageType.EntitySpawn, RealtimeProtocol.TryDecodeEntitySpawn)
            .Single(candidate => candidate.EntityId == hooded.Entity.NetworkEntityId);
        Assert.False(spawn.Appearance.HeadwearLowered);

        Assert.True(looks.TryApply(
            hooded.Session.CharacterId,
            hooded.Session.SimulationSessionId,
            hooded.Session.SimulationSessionToken,
            CharacterStateTestData.Appearance with { HeadwearLowered = true }));
        replicator.Broadcast();

        var seen = Decode<RealtimeEntityAppearanceChanged>(
            viewer.Peer,
            RealtimeMessageType.EntityAppearanceChanged,
            RealtimeProtocol.TryDecodeEntityAppearanceChanged);
        Assert.True(Assert.Single(seen, change => change.EntityId == hooded.Entity.NetworkEntityId).Appearance.HeadwearLowered);
        var own = Decode<RealtimeEntityAppearanceChanged>(
            hooded.Peer,
            RealtimeMessageType.EntityAppearanceChanged,
            RealtimeProtocol.TryDecodeEntityAppearanceChanged);
        Assert.True(Assert.Single(own, change => change.EntityId == hooded.Entity.NetworkEntityId).Appearance.HeadwearLowered);

        // Nothing changed since: the next broadcast sends nothing more.
        var sent = hooded.Peer.Sent.Count + viewer.Peer.Sent.Count;
        replicator.Broadcast();
        Assert.Equal(sent, hooded.Peer.Sent.Count + viewer.Peer.Sent.Count);
    }

    [Fact]
    public void ThePlayersToolInUseReachesTheViewersAndTheOwnerAndLeavesWithIt()
    {
        using var fixture = new RealtimeLoopFixture();
        var looks = new CharacterLookStore();
        var replicator = new AppearanceReplicator(
            fixture.Registry,
            fixture.Sender,
            fixture.Presence,
            fixture.Entities,
            fixture.Bindings,
            fixture.CharacterItemStateStore,
            looks,
            AppearanceReplicationSettings.Default,
            fixture.FailureIsolation);
        fixture.Presence.Appearances = replicator;
        var miner = fixture.ConnectPlayer(1, "Miner");
        var viewer = fixture.ConnectPlayer(2, "Viewer");
        foreach (var player in new[] { miner, viewer })
        {
            looks.Register(
                player.Session.CharacterId,
                player.Session.SimulationSessionId,
                player.Session.SimulationSessionToken,
                new CharacterLook(CharacterStateTestData.Appearance));
        }

        var carry = miner.Session.CarryState;
        Assert.Equal(ItemStateApplyResult.Applied, fixture.CharacterItemStateStore.ApplyCommitted(
            miner.Session.CharacterId,
            miner.Session.SimulationSessionId,
            CharacterStateTestData.ItemState(
                new PlayerCarryState(carry.ItemStateRevision + 1, carry.CarriedWeight, carry.CarryCapacity),
                new SimulationEquippedItem("tool", Guid.NewGuid(), "tool.starter_pickaxe", 1, 1)),
            out _));
        SpawnEveryoneForEveryone(fixture);
        replicator.Broadcast();
        // The Tool slot is no visible slot, so others see the pickaxe only while it is used.
        var spawn = Decode<RealtimeEntitySpawn>(viewer.Peer, RealtimeMessageType.EntitySpawn, RealtimeProtocol.TryDecodeEntitySpawn)
            .Single(candidate => candidate.EntityId == miner.Entity.NetworkEntityId);
        Assert.Equal(string.Empty, spawn.Appearance.ToolInUse);
        Assert.DoesNotContain(spawn.Appearance.Equipment, item => item.EquipmentSlotId == "tool");

        // Only the tool goes out, and a client of the previous version gets the look it knows.
        var older = fixture.ConnectPlayer(3, "Older Viewer");
        older.Peer.WireVersion = RealtimeCompatibility.Previous;
        SpawnEveryoneForEveryone(fixture);
        var looksBefore = LooksOf(miner, miner).Count;
        miner.Entity.UsedEquipmentSlot = "tool";
        replicator.Broadcast();
        miner.Entity.UsedEquipmentSlot = string.Empty;
        replicator.Broadcast();

        foreach (var player in new[] { viewer, miner })
        {
            Assert.Equal(["tool.starter_pickaxe", string.Empty], ToolsOf(player, miner));
        }

        Assert.Empty(LooksOf(viewer, miner));
        Assert.Equal(looksBefore, LooksOf(miner, miner).Count);
        Assert.Empty(ToolsOf(older, miner));
        Assert.Equal(["tool.starter_pickaxe", string.Empty], LooksOf(older, miner).Select(look => look.ToolInUse));
    }

    // Out of detail only the newest tool arrives, on the player's slot, and the whole look when the
    // viewer missed another change too or speaks the previous version.
    [Fact]
    public void AViewerBeyondTheDetailRadiusGetsTheNewestToolAloneUnlessItMissedTheLook()
    {
        using var fixture = new RealtimeLoopFixture();
        var looks = new CharacterLookStore();
        var replicator = new AppearanceReplicator(
            fixture.Registry,
            fixture.Sender,
            fixture.Presence,
            fixture.Entities,
            fixture.Bindings,
            fixture.CharacterItemStateStore,
            looks,
            AppearanceReplicationSettings.Default,
            fixture.FailureIsolation);
        fixture.Presence.Appearances = replicator;
        var miner = fixture.ConnectPlayer(1, "Miner");
        var far = fixture.ConnectPlayer(2, "Viewer At 90 Metres");
        var older = fixture.ConnectPlayer(3, "Older Viewer At 90 Metres");
        older.Peer.WireVersion = RealtimeCompatibility.Previous;
        foreach (var player in new[] { miner, far, older })
        {
            looks.Register(
                player.Session.CharacterId,
                player.Session.SimulationSessionId,
                player.Session.SimulationSessionToken,
                new CharacterLook(CharacterStateTestData.Appearance));
        }

        var carry = miner.Session.CarryState;
        Assert.Equal(ItemStateApplyResult.Applied, fixture.CharacterItemStateStore.ApplyCommitted(
            miner.Session.CharacterId,
            miner.Session.SimulationSessionId,
            CharacterStateTestData.ItemState(
                new PlayerCarryState(carry.ItemStateRevision + 1, carry.CarriedWeight, carry.CarryCapacity),
                new SimulationEquippedItem("tool", Guid.NewGuid(), "tool.starter_pickaxe", 1, 1)),
            out _));
        Place(miner, 0f, 0f);
        Place(far, 90f, 0f);
        Place(older, -90f, 0f);
        SpawnEveryoneForEveryone(fixture);
        replicator.Broadcast();
        var refresher = new FarStateRefresher(
            fixture.Presence,
            fixture.Registry,
            fixture.Sender,
            fixture.FailureIsolation,
            fixture.Config.SnapshotRateHz);
        var slot = (uint)(miner.Entity.NetworkEntityId % (uint)fixture.Config.SnapshotRateHz);

        miner.Entity.UsedEquipmentSlot = "tool";
        replicator.Broadcast();
        Assert.Empty(ToolsOf(far, miner));
        refresher.Send(slot);
        refresher.Send(slot);
        Assert.Equal(["tool.starter_pickaxe"], ToolsOf(far, miner));
        Assert.Empty(LooksOf(far, miner));
        Assert.Empty(ToolsOf(older, miner));
        Assert.Equal("tool.starter_pickaxe", Assert.Single(LooksOf(older, miner)).ToolInUse);

        Assert.True(looks.TryApply(
            miner.Session.CharacterId,
            miner.Session.SimulationSessionId,
            miner.Session.SimulationSessionToken,
            CharacterStateTestData.Appearance with { HeadwearLowered = true }));
        replicator.Broadcast();
        miner.Entity.UsedEquipmentSlot = string.Empty;
        replicator.Broadcast();
        refresher.Send(slot);
        Assert.Single(ToolsOf(far, miner));
        var look = Assert.Single(LooksOf(far, miner));
        Assert.Equal((true, string.Empty), (look.HeadwearLowered, look.ToolInUse));
    }

    // Every spawn of a player carries one look that is built once, and a change of the look, the
    // items, or the used slot replaces it, also when the broadcast saw the change first.
    [Fact]
    public void TheSpawnLookIsBuiltOnceAndReplacedWhenTheAppearanceChanges()
    {
        using var fixture = new RealtimeLoopFixture();
        var looks = new CharacterLookStore();
        var replicator = new AppearanceReplicator(
            fixture.Registry,
            fixture.Sender,
            fixture.Presence,
            fixture.Entities,
            fixture.Bindings,
            fixture.CharacterItemStateStore,
            looks,
            AppearanceReplicationSettings.Default,
            fixture.FailureIsolation);
        var player = fixture.ConnectPlayer(1, "Looker");
        looks.Register(
            player.Session.CharacterId,
            player.Session.SimulationSessionId,
            player.Session.SimulationSessionToken,
            new CharacterLook(CharacterStateTestData.Appearance));

        var first = replicator.SpawnAppearanceOf(player.Entity);
        Assert.Same(first, replicator.SpawnAppearanceOf(player.Entity));
        Assert.False(first.HeadwearLowered);

        Assert.True(looks.TryApply(
            player.Session.CharacterId,
            player.Session.SimulationSessionId,
            player.Session.SimulationSessionToken,
            CharacterStateTestData.Appearance with { HeadwearLowered = true }));
        var lowered = replicator.SpawnAppearanceOf(player.Entity);
        Assert.NotSame(first, lowered);
        Assert.True(lowered.HeadwearLowered);
        Assert.Same(lowered, replicator.SpawnAppearanceOf(player.Entity));

        var carry = player.Session.CarryState;
        Assert.Equal(ItemStateApplyResult.Applied, fixture.CharacterItemStateStore.ApplyCommitted(
            player.Session.CharacterId,
            player.Session.SimulationSessionId,
            CharacterStateTestData.ItemState(
                new PlayerCarryState(carry.ItemStateRevision + 1, carry.CarriedWeight, carry.CarryCapacity),
                new SimulationEquippedItem("tool", Guid.NewGuid(), "tool.starter_pickaxe", 1, 1)),
            out _));
        player.Entity.UsedEquipmentSlot = "tool";
        var gathering = replicator.SpawnAppearanceOf(player.Entity);
        Assert.Equal("tool.starter_pickaxe", gathering.ToolInUse);

        // The broadcast builds the look of a change itself, and the spawns take that one.
        player.Entity.UsedEquipmentSlot = string.Empty;
        replicator.Broadcast();
        var stopped = replicator.SpawnAppearanceOf(player.Entity);
        Assert.Equal(string.Empty, stopped.ToolInUse);
        Assert.Same(stopped, replicator.SpawnAppearanceOf(player.Entity));
    }

    // A viewer within 70 m gets a changed look at once; one at 90 m gets the newest look once, on
    // the player's slot, and nothing before.
    [Fact]
    public void AChangedLookReachesAViewerBeyondTheDetailRadiusOnThePlayersSlot()
    {
        using var fixture = new RealtimeLoopFixture();
        var looks = new CharacterLookStore();
        var replicator = new AppearanceReplicator(
            fixture.Registry,
            fixture.Sender,
            fixture.Presence,
            fixture.Entities,
            fixture.Bindings,
            fixture.CharacterItemStateStore,
            looks,
            AppearanceReplicationSettings.Default,
            fixture.FailureIsolation);
        fixture.Presence.Appearances = replicator;
        var hooded = fixture.ConnectPlayer(1, "Hooded At The Centre");
        var near = fixture.ConnectPlayer(2, "Viewer At 60 Metres");
        var far = fixture.ConnectPlayer(3, "Viewer At 90 Metres");
        foreach (var player in new[] { hooded, near, far })
        {
            looks.Register(
                player.Session.CharacterId,
                player.Session.SimulationSessionId,
                player.Session.SimulationSessionToken,
                new CharacterLook(CharacterStateTestData.Appearance));
        }

        Place(hooded, 0f, 0f);
        Place(near, 60f, 0f);
        Place(far, -90f, 0f);
        SpawnEveryoneForEveryone(fixture);
        replicator.Broadcast();
        Assert.True(fixture.Presence.IsVisibleTo(far.Context.PeerId, hooded.Entity.NetworkEntityId));

        Assert.True(looks.TryApply(
            hooded.Session.CharacterId,
            hooded.Session.SimulationSessionId,
            hooded.Session.SimulationSessionToken,
            CharacterStateTestData.Appearance with { HeadwearLowered = true }));
        replicator.Broadcast();
        Assert.True(Assert.Single(LooksOf(near, hooded)).HeadwearLowered);
        Assert.Empty(LooksOf(far, hooded));

        var refresher = new FarStateRefresher(
            fixture.Presence,
            fixture.Registry,
            fixture.Sender,
            fixture.FailureIsolation,
            fixture.Config.SnapshotRateHz);
        var slots = (uint)fixture.Config.SnapshotRateHz;
        var slot = (uint)(hooded.Entity.NetworkEntityId % slots);
        refresher.Send((slot + 1) % slots);
        Assert.Empty(LooksOf(far, hooded));
        refresher.Send(slot);
        Assert.True(Assert.Single(LooksOf(far, hooded)).HeadwearLowered);
        refresher.Send(slot);
        Assert.Single(LooksOf(far, hooded));
        Assert.Single(LooksOf(near, hooded));
    }

    private static IReadOnlyList<RealtimeCharacterAppearance> LooksOf(ConnectedPlayer viewer, ConnectedPlayer player)
    {
        return Decode<RealtimeEntityAppearanceChanged>(
                viewer.Peer,
                RealtimeMessageType.EntityAppearanceChanged,
                RealtimeProtocol.TryDecodeEntityAppearanceChanged)
            .Where(change => change.EntityId == player.Entity.NetworkEntityId)
            .Select(change => change.Appearance)
            .ToArray();
    }

    private static IReadOnlyList<string> ToolsOf(ConnectedPlayer viewer, ConnectedPlayer player)
    {
        return Decode<RealtimeEntityToolChanged>(
                viewer.Peer,
                RealtimeMessageType.EntityToolChanged,
                RealtimeProtocol.TryDecodeEntityToolChanged)
            .Where(change => change.EntityId == player.Entity.NetworkEntityId)
            .Select(change => change.ToolInUse)
            .ToArray();
    }

    private static void Place(ConnectedPlayer player, float x, float z)
    {
        player.Entity.Movement.Teleport(new PlayerMovementState(x, 0f, z, 0f, 0f, 0f, 0f, true));
    }

    private static void SpawnEveryoneForEveryone(RealtimeLoopFixture fixture)
    {
        var players = new List<Mmorpg.SimulationWorker.Entities.PlayerSimulationEntity>();
        fixture.Entities.CopyPlayersTo(players);
        fixture.Presence.SynchronizeInterestIndex(players);
        for (var refresh = 0; refresh < 64; refresh++)
        {
            fixture.Presence.RefreshInterests();
        }
    }

    private static IReadOnlyList<T> Decode<T>(RecordingPeerConnection peer, RealtimeMessageType type, RealtimeTestDecoder<T> decoder)
    {
        return peer.Sent
            .Where(send => send.Type == type)
            .Select(send =>
            {
                Assert.True(decoder(send.Data, out var value, out var error), error);
                return value;
            })
            .ToArray();
    }
}
