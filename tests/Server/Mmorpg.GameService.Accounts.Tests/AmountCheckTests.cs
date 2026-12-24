using System.Text.Json;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Accounts.Opening;

namespace Mmorpg.GameService.Accounts.Tests;

// Which differences between two packages of a character hold it.
public sealed class AmountCheckTests
{
    private static readonly PackedItem Sword = new(Guid.NewGuid(), "sword", IsStack: false, 1, 0);

    private static readonly PackageContents Before = Package(100, Sword, Stack("arrow", 40), Stack("arrow", 15));

    [Fact]
    public void WhatCountsTheSameIsTheSame()
    {
        Assert.Null(AmountCheck.Compare(Before, Before));

        // Stacks are split and merged, and an item that can be followed may be new.
        Assert.Null(AmountCheck.Compare(
            Before,
            Package(100, Sword, Stack("arrow", 55), new PackedItem(Guid.NewGuid(), "sword", IsStack: false, 1, 0))));
    }

    [Fact]
    public void EveryOtherDifferenceIsNamed()
    {
        Assert.Contains("\"after\":101", Difference(Package(101, Sword, Stack("arrow", 55))), StringComparison.Ordinal);
        Assert.Contains(
            """{"definitionId":"arrow","before":55,"after":54}""",
            Difference(Package(100, Sword, Stack("arrow", 54))),
            StringComparison.Ordinal);
        Assert.Contains(
            """{"definitionId":"potion","before":0,"after":2}""",
            Difference(Package(100, Sword, Stack("arrow", 55), Stack("potion", 2))),
            StringComparison.Ordinal);
        Assert.Contains(
            Sword.ItemId.ToString(), Difference(Package(100, Stack("arrow", 55))), StringComparison.Ordinal);
    }

    // Without an earlier package nobody can say what the character should have.
    [Fact]
    public void AnUnknownPastIsADifference()
    {
        Assert.NotNull(AmountCheck.Compare(null, Before));
        Assert.NotNull(AmountCheck.Compare(Before, null));
    }

    private static string Difference(PackageContents arrived)
    {
        var difference = AmountCheck.Compare(Before, arrived);
        Assert.NotNull(difference);
        return JsonSerializer.Serialize(difference, JsonSerializerOptions.Web);
    }

    private static PackageContents Package(long currency, params PackedItem[] items)
    {
        return new PackageContents(Guid.NewGuid(), currency, items);
    }

    private static PackedItem Stack(string definitionId, int quantity)
    {
        return new PackedItem(Guid.NewGuid(), definitionId, IsStack: true, quantity, 0);
    }
}
