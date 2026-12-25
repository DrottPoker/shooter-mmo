using Mmorpg.SimulationWorker.GameServiceApi;

namespace Mmorpg.Tools.StackStressGenerator;

// What a worker knows of one character's permanent inventory, with the revisions that its next
// item operation must name. Each committed answer moves it forward, so one operation of a player
// goes at a time.
public sealed class ShardsItemState
{
    // A Mob drop without a policy that stacks, so the grants top up a stack for over an hour
    // before they need another slot.
    public const string LootActorId = "mob.grey_wolf";
    public const string LootDefinitionId = "material.wolf_pelt";

    private readonly Dictionary<Guid, Item> items = [];
    private readonly IReadOnlyList<int> slots;
    private readonly int lootStackSize;

    public ShardsItemState(FullStackCharacterInventoryResponse inventory, int lootStackSize)
    {
        this.lootStackSize = lootStackSize;
        CharacterRevision = inventory.ItemStateRevision;
        ContainerId = inventory.PermanentInventory.ContainerId;
        ContainerRevision = inventory.PermanentInventory.Revision;
        slots = inventory.PermanentInventory.Slots.Select(slot => slot.SlotIndex).Order().ToArray();
        foreach (var slot in inventory.PermanentInventory.Slots)
        {
            if (slot.Item is { } item)
            {
                items[item.ItemInstanceId] = new Item(item.ItemInstanceId, item.DefinitionId, item.Quantity, item.Revision, slot.SlotIndex);
            }
        }
    }

    public long CharacterRevision { get; private set; }

    public Guid ContainerId { get; }

    public long ContainerRevision { get; private set; }

    // The kit's item and the free slot after it, so it walks through the inventory.
    public (Item Item, int Slot) NextMove()
    {
        var item = items.Values.FirstOrDefault(candidate => candidate.DefinitionId != LootDefinitionId)
            ?? throw new InvalidOperationException("The character has no item to move.");
        return (item, FreeSlot(item.Slot));
    }

    // The stack that takes the next piece of loot, or a free slot for a new stack.
    public (Item? Stack, int Slot) NextLoot()
    {
        var stack = items.Values.FirstOrDefault(item => item.DefinitionId == LootDefinitionId && item.Quantity < lootStackSize);
        return (stack, stack?.Slot ?? FreeSlot(-1));
    }

    public void Apply(SimulationItemTransactionResponse committed)
    {
        CharacterRevision = committed.CharacterRevisions[0].Revision;
        ContainerRevision = committed.ContainerRevisions
            .FirstOrDefault(container => container.ContainerId == ContainerId)?.Revision ?? ContainerRevision;
        foreach (var change in committed.ItemChanges
            ?? throw new InvalidOperationException("The committed item operation names no changes."))
        {
            if (change.Removed || change.ContainerId != ContainerId)
            {
                items.Remove(change.ItemInstanceId);
                continue;
            }

            items[change.ItemInstanceId] = new Item(
                change.ItemInstanceId,
                change.DefinitionId!,
                change.Quantity,
                change.Revision,
                change.ContainerSlotIndex!.Value);
        }
    }

    // Whether the other state has the same items with the same stacks in the same slots. Revisions may
    // differ: a move raises them.
    public bool HasSameItemsAs(ShardsItemState other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return items.Count == other.items.Count
            && items.Values.All(item => other.items.TryGetValue(item.Id, out var found)
                && found with { Revision = item.Revision } == item);
    }

    private int FreeSlot(int after)
    {
        var taken = items.Values.Select(item => item.Slot).ToHashSet();
        var free = slots.Where(slot => !taken.Contains(slot)).ToArray();
        return free.Length == 0
            ? throw new InvalidOperationException("The character's inventory is full.")
            : free.FirstOrDefault(slot => slot > after, free[0]);
    }

    public sealed record Item(Guid Id, string DefinitionId, int Quantity, long Revision, int Slot);
}
