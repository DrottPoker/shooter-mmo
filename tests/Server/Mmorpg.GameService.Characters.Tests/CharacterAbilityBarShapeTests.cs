using Mmorpg.GameService.Characters;

namespace Mmorpg.GameService.Characters.Tests;

// GameService checks only the shape of a bar: exactly ten slots, each empty or a definition id.
// Whether the ability exists is the SimulationWorker's check against its catalog.
public sealed class CharacterAbilityBarShapeTests
{
    [Fact]
    public void ABarOfTenEmptyOrWellFormedSlotsHasTheShape()
    {
        Assert.Null(CharacterAbilityBars.ShapeError(new string?[10]));
        Assert.Null(CharacterAbilityBars.ShapeError(
            ["ability.mend", "ability.mend", null, "ability.not_in_any_catalog", null, null, null, null, null, "ability.fire_bolt"]));
        Assert.Null(CharacterAbilityBars.ShapeError(
            [new string('a', 128), null, null, null, null, null, null, null, null, null]));
    }

    [Fact]
    public void ABarOfAnotherLengthIsRefused()
    {
        Assert.NotNull(CharacterAbilityBars.ShapeError(null));
        Assert.NotNull(CharacterAbilityBars.ShapeError([]));
        Assert.NotNull(CharacterAbilityBars.ShapeError(new string?[9]));
        Assert.NotNull(CharacterAbilityBars.ShapeError(new string?[11]));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Ability.Mend")]
    [InlineData("ability mend")]
    [InlineData(".ability")]
    [InlineData("ability.")]
    public void ASlotThatIsNoDefinitionIdIsRefusedNamingIt(string slot)
    {
        var error = CharacterAbilityBars.ShapeError([null, null, slot, null, null, null, null, null, null, null]);

        Assert.Equal("Slot 3 holds no valid ability id.", error);
    }

    [Fact]
    public void ASlotLongerThanADefinitionIdIsRefused()
    {
        Assert.NotNull(CharacterAbilityBars.ShapeError(
            [new string('a', 129), null, null, null, null, null, null, null, null, null]));
    }
}
