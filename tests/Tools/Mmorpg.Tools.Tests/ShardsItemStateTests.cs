using Mmorpg.SimulationWorker.GameServiceApi;
using Mmorpg.Tools.StackStressGenerator;

namespace Mmorpg.Tools.Tests;

// What a player of the game-service mode knows of its items between two operations.
public sealed class ShardsItemStateTests
{
    private static readonly Guid Container = Guid.NewGuid();
    private static readonly Guid Sword = Guid.NewGuid();

    [Fact]
    public void AMoveTakesTheNextFreeSlotAndTheAnswerMovesTheStateForward()
    {
        var state = State(slots: 3);
        Assert.Equal((Sword, 1), (state.NextMove().Item.Id, state.NextMove().Slot));

        state.Apply(Committed(8, 21, Change(Sword, "weapon.iron_sword", 1, 5, slot: 1)));

        Assert.Equal(8, state.CharacterRevision);
        Assert.Equal(21, state.ContainerRevision);
        Assert.Equal((5, 2), (state.NextMove().Item.Revision, state.NextMove().Slot));
        state.Apply(Committed(9, 22, Change(Sword, "weapon.iron_sword", 1, 6, slot: 2)));
        Assert.Equal(0, state.NextMove().Slot);
    }

    [Fact]
    public void LootFillsAStackBeforeItTakesAnotherSlot()
    {
        var state = State(slots: 3);
        var pelts = Guid.NewGuid();
        Assert.Equal((null, 1), state.NextLoot());

        state.Apply(Committed(8, 21, Change(pelts, ShardsItemState.LootDefinitionId, 1, 1, slot: 1)));
        Assert.Equal((pelts, 1), (state.NextLoot().Stack!.Id, state.NextLoot().Slot));

        state.Apply(Committed(9, 22, Change(pelts, ShardsItemState.LootDefinitionId, 2, 2, slot: 1)));
        Assert.Equal((null, 2), state.NextLoot());
    }

    // What a move to another Shard Group must keep. It raises the revisions, so they do not count.
    [Fact]
    public void ItemsAreTheSameWithTheSameIdsStacksSlotsAndCountWhateverTheirRevisions()
    {
        var before = State(slots: 3);
        Assert.True(before.HasSameItemsAs(After(Change(Sword, "weapon.iron_sword", 1, 99, slot: 0))));

        Assert.False(before.HasSameItemsAs(After(Change(Sword, "weapon.iron_sword", 1, 4, slot: 1))));
        Assert.False(before.HasSameItemsAs(After(Change(Sword, "weapon.iron_sword", 2, 4, slot: 0))));
        Assert.False(before.HasSameItemsAs(After(Change(Guid.NewGuid(), "weapon.iron_sword", 1, 4, slot: 1))));
        Assert.False(before.HasSameItemsAs(After(Change(Sword, null, 0, 5, slot: 0) with { Removed = true })));

        static ShardsItemState After(SimulationItemChange change)
        {
            var state = State(slots: 3);
            state.Apply(Committed(8, 21, change));
            return state;
        }
    }

    private static ShardsItemState State(int slots)
    {
        var inventory = new FullStackItemContainerResponse(
            Container,
            "permanent_inventory",
            20,
            slots,
            Enumerable.Range(0, slots)
                .Select(index => new FullStackItemSlotResponse(
                    index,
                    "general",
                    [],
                    index == 0 ? new FullStackItemInstanceResponse(Sword, "weapon.iron_sword", 1, 4) : null))
                .ToArray());
        return new ShardsItemState(
            new FullStackCharacterInventoryResponse(
                Guid.NewGuid(),
                "revision",
                7,
                inventory,
                [],
                null,
                inventory with { ContainerId = Guid.NewGuid(), Slots = [] },
                new FullStackRecoveryStorageResponse(Guid.NewGuid(), 1, []),
                100,
                2000,
                0,
                10_000),
            lootStackSize: 2);
    }

    private static SimulationItemChange Change(Guid id, string? definition, int quantity, long revision, int slot)
    {
        return new SimulationItemChange(id, false, definition, quantity, revision, Container, slot, null, null, null);
    }

    private static SimulationItemTransactionResponse Committed(long character, long container, SimulationItemChange change)
    {
        return new SimulationItemTransactionResponse(
            Guid.NewGuid(),
            "relocate",
            true,
            null,
            [new SimulationItemCharacterRevision(Guid.NewGuid(), character, 100, 2000)],
            [new SimulationItemContainerRevision(Container, container)],
            [],
            [],
            ItemChanges: [change]);
    }
}
