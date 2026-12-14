using Mmorpg.GameService.Characters;

namespace Mmorpg.GameService.Characters.Tests;

// GameService checks only the shape of an action bar: exactly ten slots, each empty or a
// definition id. Whether the item is a consumable is the SimulationWorker's check against its
// catalog.
public sealed class CharacterActionBarShapeTests
{
    [Fact]
    public void ABarOfTenEmptyOrWellFormedSlotsHasTheShape()
    {
        Assert.Null(CharacterActionBars.ShapeError(new string?[10]));
        Assert.Null(CharacterActionBars.ShapeError(
            ["potion.minor_healing", "potion.minor_healing", null, "item.not_in_any_catalog", null, null, null, null, null, "potion.minor_mana"]));
        Assert.Null(CharacterActionBars.ShapeError(
            [new string('a', 128), null, null, null, null, null, null, null, null, null]));
    }

    [Fact]
    public void ABarOfAnotherLengthIsRefused()
    {
        Assert.NotNull(CharacterActionBars.ShapeError(null));
        Assert.NotNull(CharacterActionBars.ShapeError([]));
        Assert.NotNull(CharacterActionBars.ShapeError(new string?[9]));
        Assert.NotNull(CharacterActionBars.ShapeError(new string?[11]));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Potion.Minor_Healing")]
    [InlineData("potion minor_healing")]
    [InlineData(".potion")]
    [InlineData("potion.")]
    public void ASlotThatIsNoDefinitionIdIsRefusedNamingIt(string slot)
    {
        var error = CharacterActionBars.ShapeError([null, null, slot, null, null, null, null, null, null, null]);

        Assert.Equal("Slot 3 holds no valid item id.", error);
    }

    [Fact]
    public void ASlotLongerThanADefinitionIdIsRefused()
    {
        Assert.NotNull(CharacterActionBars.ShapeError(
            [new string('a', 129), null, null, null, null, null, null, null, null, null]));
    }
}
