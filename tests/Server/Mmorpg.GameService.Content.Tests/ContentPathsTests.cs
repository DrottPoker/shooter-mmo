using Mmorpg.WorldData.Content;

namespace Mmorpg.GameService.Content.Tests;

public sealed class ContentPathsTests
{
    public static TheoryData<string> AcceptedIds =>
    [
        "core",
        "a",
        "ui",
        "core-2",
        "core_2",
        "core.v2",
        "core-",
        "core.",
        "con",
        new string('a', 64)
    ];

    public static TheoryData<string> RefusedIds =>
    [
        "",
        "Core",
        "cOre",
        "1core",
        "-core",
        "_core",
        ".core",
        " core",
        "core ",
        "core/abilities",
        "core\\abilities",
        "core!",
        "kärna",
        new string('a', 65)
    ];

    // The compilers check a catalog id with the shared rule and GameService serves the catalog under
    // it with its own, so an id that compiles never stops GameService at start.
    [Theory]
    [MemberData(nameof(AcceptedIds))]
    public void BothRulesAcceptACatalogId(string id)
    {
        Assert.True(ContentPaths.IsValidId(id));
        Assert.True(ContentLayout.IsValidCatalogId(id));
    }

    [Theory]
    [MemberData(nameof(RefusedIds))]
    public void BothRulesRefuseACatalogId(string id)
    {
        Assert.False(ContentPaths.IsValidId(id));
        Assert.False(ContentLayout.IsValidCatalogId(id));
    }

    [Fact]
    public void BothRulesRefuseNoCatalogId()
    {
        Assert.False(ContentPaths.IsValidId(null));
        Assert.False(ContentLayout.IsValidCatalogId(null!));
    }

    // Every id of one or two characters from the first 256 code points, so a character that only
    // one rule allows shows up.
    [Fact]
    public void BothRulesAgreeOnEveryShortId()
    {
        var disagreements = new List<string>();
        for (var first = 0; first < 256; first++)
        {
            Compare(((char)first).ToString(), disagreements);
            for (var second = 0; second < 256; second++)
            {
                Compare(new string([(char)first, (char)second]), disagreements);
            }
        }

        Assert.Empty(disagreements);
    }

    private static void Compare(string id, List<string> disagreements)
    {
        if (ContentPaths.IsValidId(id) != ContentLayout.IsValidCatalogId(id))
        {
            disagreements.Add(string.Join(" ", id.Select(character => ((int)character).ToString("x4", System.Globalization.CultureInfo.InvariantCulture))));
        }
    }
}
