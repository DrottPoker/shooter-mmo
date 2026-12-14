using Mmorpg.SimulationWorker.Combat;
using Mmorpg.WorldData.Abilities;

namespace Mmorpg.SimulationWorker.Tests;

// The ability bars of the active characters: the default bar of a character without a stored
// one, the stored bar with what left the catalog emptied, the bar a change stores, which keeps what
// left the catalog, and the fence of the session and its token that a change and a removal pass.
public sealed class CharacterAbilityBarStoreTests
{
    private static readonly Guid CharacterId = Guid.NewGuid();
    private static readonly Guid SessionId = Guid.NewGuid();
    private const string Token = "session-token";

    [Fact]
    public void TheDefaultBarHoldsTheCatalogInOrdinalIdOrderFromTheFirstSlot()
    {
        var store = new CharacterAbilityBarStore(Catalog("ability.mend", "ability.fire_bolt", "ability.heavy_strike"));

        store.Register(CharacterId, SessionId, Token, null);

        Assert.True(store.TryGet(CharacterId, SessionId, out var bar));
        Assert.Equal(
            ["ability.fire_bolt", "ability.heavy_strike", "ability.mend", null, null, null, null, null, null, null],
            bar);
        Assert.Equal(bar, CharacterAbilityBarStore.DefaultBar(["ability.mend", "ability.heavy_strike", "ability.fire_bolt"]));
    }

    [Fact]
    public void ADefaultBarOfMoreAbilitiesThanSlotsKeepsTheFirstTen()
    {
        var ids = Enumerable.Range(0, 12).Select(index => $"ability.test_{index:00}").Reverse().ToArray();

        var bar = CharacterAbilityBarStore.DefaultBar(ids);

        Assert.Equal(Enumerable.Range(0, 10).Select(index => $"ability.test_{index:00}"), bar);
        Assert.Equal(new string?[10], CharacterAbilityBarStore.DefaultBar([]));
    }

    [Fact]
    public void AStoredBarIsKeptAndAnAbilityThatLeftTheCatalogLeavesAnEmptySlot()
    {
        var store = new CharacterAbilityBarStore(Catalog("ability.mend", "ability.fire_bolt"));

        store.Register(
            CharacterId,
            SessionId,
            Token,
            [null, "ability.mend", "ability.removed", null, null, null, null, null, null, "ability.mend"]);

        Assert.True(store.TryGet(CharacterId, SessionId, out var bar));
        Assert.Equal([null, "ability.mend", null, null, null, null, null, null, null, "ability.mend"], bar);
        Assert.True(store.IsOnBar(CharacterId, SessionId, "ability.mend"));
        Assert.False(store.IsOnBar(CharacterId, SessionId, "ability.fire_bolt"));
        Assert.False(store.IsOnBar(CharacterId, Guid.NewGuid(), "ability.mend"));
        Assert.True(store.IsInCatalog("ability.fire_bolt"));
        Assert.False(store.IsInCatalog("ability.removed"));
    }

    // A slot that the change leaves empty keeps a stored id outside the catalog; a slot it fills
    // replaces it, and a stored id of the catalog that the change leaves out goes.
    [Fact]
    public void TheBarToStoreKeepsAStoredIdThatTheCatalogLacksInASlotTheChangeLeavesEmpty()
    {
        var store = new CharacterAbilityBarStore(Catalog("ability.a", "ability.b", "ability.c", "ability.d"));
        store.Register(CharacterId, SessionId, Token, ["ability.a", "ability.x", "ability.b", null, null, null, null, null, null, null]);

        Assert.Equal(
            ["ability.a", "ability.x", "ability.c", null, null, null, null, null, null, null],
            store.ToStore(CharacterId, SessionId, ["ability.a", null, "ability.c", null, null, null, null, null, null, null]));
        Assert.Equal(
            ["ability.a", "ability.d", "ability.b", null, null, null, null, null, null, null],
            store.ToStore(CharacterId, SessionId, ["ability.a", "ability.d", "ability.b", null, null, null, null, null, null, null]));
        Assert.Equal(
            [null, "ability.x", null, null, null, null, null, null, null, null],
            store.ToStore(CharacterId, SessionId, new string?[10]));

        // The bar the worker runs and sends never holds it.
        Assert.True(store.TryGet(CharacterId, SessionId, out var bar));
        Assert.Equal(["ability.a", null, "ability.b", null, null, null, null, null, null, null], bar);

        // The bar GameService returned is the stored bar from then on.
        Assert.True(store.TryApply(CharacterId, SessionId, Token, ["ability.a", null, "ability.c", "ability.y", null, null, null, null, null, null]));
        Assert.Equal(
            [null, null, null, "ability.y", null, null, null, null, null, null],
            store.ToStore(CharacterId, SessionId, new string?[10]));

        // Another session's change, or one of a session the store does not hold, is stored as
        // asked.
        string?[] requested = ["ability.a", null, null, null, null, null, null, null, null, null];
        Assert.Equal(requested, store.ToStore(CharacterId, Guid.NewGuid(), requested));
        Assert.Equal(requested, store.ToStore(Guid.NewGuid(), SessionId, requested));
    }

    [Fact]
    public void AChangeAppliesOnlyForTheSessionAndTheTokenThatAskedForIt()
    {
        var store = new CharacterAbilityBarStore(Catalog("ability.mend", "ability.fire_bolt"));
        store.Register(CharacterId, SessionId, Token, null);
        string?[] changed = ["ability.mend", null, null, null, null, null, null, null, null, null];

        Assert.False(store.TryApply(CharacterId, Guid.NewGuid(), Token, changed));
        Assert.False(store.TryApply(CharacterId, SessionId, "rotated-token", changed));
        Assert.False(store.TryApply(Guid.NewGuid(), SessionId, Token, changed));
        Assert.True(store.IsOnBar(CharacterId, SessionId, "ability.fire_bolt"));

        Assert.True(store.TryApply(CharacterId, SessionId, Token, changed));
        Assert.True(store.TryGet(CharacterId, SessionId, out var bar));
        Assert.Equal(changed, bar);
        Assert.False(store.IsOnBar(CharacterId, SessionId, "ability.fire_bolt"));

        // A reconnect registers the bar of its own token, which the old token no longer changes.
        store.Register(CharacterId, SessionId, "rotated-token", changed);
        Assert.False(store.TryApply(CharacterId, SessionId, Token, new string?[10]));
        Assert.True(store.IsOnBar(CharacterId, SessionId, "ability.mend"));
    }

    [Fact]
    public void ABarIsACopyThatTheCallerCannotChange()
    {
        var store = new CharacterAbilityBarStore(Catalog("ability.mend"));
        store.Register(CharacterId, SessionId, Token, null);

        Assert.True(store.TryGet(CharacterId, SessionId, out var bar));
        bar[0] = null;

        Assert.True(store.IsOnBar(CharacterId, SessionId, "ability.mend"));
    }

    [Fact]
    public void RemovalPassesTheSessionFenceAndClearTakesEveryBar()
    {
        var store = new CharacterAbilityBarStore(Catalog("ability.mend"));
        var other = Guid.NewGuid();
        var otherSession = Guid.NewGuid();
        store.Register(CharacterId, SessionId, Token, null);
        store.Register(other, otherSession, Token, null);

        store.Remove(CharacterId, Guid.NewGuid());
        Assert.True(store.TryGet(CharacterId, SessionId, out _));
        store.Remove(CharacterId, SessionId);
        Assert.False(store.TryGet(CharacterId, SessionId, out var none));
        Assert.Empty(none);
        Assert.False(store.IsOnBar(CharacterId, SessionId, "ability.mend"));

        Assert.True(store.TryGet(other, otherSession, out _));
        store.Clear();
        Assert.False(store.TryGet(other, otherSession, out _));
    }

    private static AbilityCatalogRuntimeDocument Catalog(params string[] abilityIds)
    {
        return new AbilityCatalogRuntimeDocument
        {
            FormatVersion = AbilityCatalogFormat.Version,
            CatalogId = "test",
            Revision = string.Empty,
            GlobalCooldownSeconds = 0f,
            Abilities = abilityIds.Select(id => new AbilityDefinition { Id = id }).ToArray(),
            Consumables = []
        };
    }
}
