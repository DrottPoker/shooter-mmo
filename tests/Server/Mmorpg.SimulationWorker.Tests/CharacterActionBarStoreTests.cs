using Mmorpg.SimulationWorker.Combat;
using Mmorpg.WorldData.Abilities;

namespace Mmorpg.SimulationWorker.Tests;

// The action bars of the active characters: the empty bar of a character without a stored one,
// the stored bar with every item that is no longer a consumable emptied, the bar a change stores,
// which keeps such an item, and the fence of the session and its token that a change passes. The fences are the shared ones of the ability bar,
// which CharacterAbilityBarStoreTests pins in full.
public sealed class CharacterActionBarStoreTests
{
    private const string Healing = "potion.minor_healing";
    private const string Mana = "potion.minor_mana";
    private const string Token = "session-token";
    private static readonly Guid CharacterId = Guid.NewGuid();
    private static readonly Guid SessionId = Guid.NewGuid();

    [Fact]
    public void ACharacterWithoutAStoredBarHasAnEmptyBar()
    {
        var store = new CharacterActionBarStore(Catalog(Healing, Mana));

        store.Register(CharacterId, SessionId, Token, null);

        Assert.True(store.TryGet(CharacterId, SessionId, out var bar));
        Assert.Equal(new string?[CharacterActionBarStore.SlotCount], bar);
    }

    [Fact]
    public void AStoredBarIsKeptAndAnItemThatIsNoLongerAConsumableLeavesAnEmptySlot()
    {
        var store = new CharacterActionBarStore(Catalog(Healing, Mana));

        store.Register(
            CharacterId,
            SessionId,
            Token,
            [Healing, null, "potion.removed", Mana, null, null, null, null, null, Healing]);

        Assert.True(store.TryGet(CharacterId, SessionId, out var bar));
        Assert.Equal([Healing, null, null, Mana, null, null, null, null, null, Healing], bar);
        Assert.True(store.IsInCatalog(Mana));
        Assert.False(store.IsInCatalog("potion.removed"));
        Assert.False(store.IsInCatalog("ability.mend"));
    }

    [Fact]
    public void TheBarToStoreKeepsAStoredItemThatIsNoConsumableInASlotTheChangeLeavesEmpty()
    {
        var store = new CharacterActionBarStore(Catalog(Healing, Mana));
        store.Register(CharacterId, SessionId, Token, [Healing, "potion.removed", Mana, null, null, null, null, null, null, null]);

        Assert.Equal(
            [Healing, "potion.removed", Healing, null, null, null, null, null, null, null],
            store.ToStore(CharacterId, SessionId, [Healing, null, Healing, null, null, null, null, null, null, null]));
        Assert.Equal(
            [Healing, Mana, Mana, null, null, null, null, null, null, null],
            store.ToStore(CharacterId, SessionId, [Healing, Mana, Mana, null, null, null, null, null, null, null]));
        Assert.True(store.TryGet(CharacterId, SessionId, out var bar));
        Assert.Equal([Healing, null, Mana, null, null, null, null, null, null, null], bar);
    }

    [Fact]
    public void AChangeAppliesOnlyForTheSessionAndTheTokenThatAskedForIt()
    {
        var store = new CharacterActionBarStore(Catalog(Healing, Mana));
        store.Register(CharacterId, SessionId, Token, null);
        string?[] changed = [Mana, Mana, null, null, null, null, null, null, null, null];

        Assert.False(store.TryApply(CharacterId, Guid.NewGuid(), Token, changed));
        Assert.False(store.TryApply(CharacterId, SessionId, "rotated-token", changed));

        Assert.True(store.TryApply(CharacterId, SessionId, Token, changed));
        Assert.True(store.TryGet(CharacterId, SessionId, out var bar));
        Assert.Equal(changed, bar);

        store.Remove(CharacterId, SessionId);
        Assert.False(store.TryGet(CharacterId, SessionId, out _));
    }

    private static AbilityCatalogRuntimeDocument Catalog(params string[] itemIds)
    {
        return new AbilityCatalogRuntimeDocument
        {
            FormatVersion = AbilityCatalogFormat.Version,
            CatalogId = "test",
            Revision = string.Empty,
            GlobalCooldownSeconds = 0f,
            Abilities = [new AbilityDefinition { Id = "ability.mend" }],
            Consumables = itemIds.Select(id => new ConsumableDefinition { ItemId = id, CooldownGroup = "potion" }).ToArray()
        };
    }
}
