using Mmorpg.Server.Common.Abilities;
using Mmorpg.Testing;
using Mmorpg.WorldData.Content;

namespace Mmorpg.Server.Common.Tests;

public sealed class AbilityCatalogFileLoaderTests
{
    private static string CatalogPath => ContentLayout.GeneratedAbilityCatalogPath(RepositoryPaths.Generated);

    [Fact]
    public void TheCheckedInCatalogLoads()
    {
        var catalog = AbilityCatalogFileLoader.Load(CatalogPath);

        Assert.Equal("core", catalog.CatalogId);
        Assert.Equal(1.5f, catalog.GlobalCooldownSeconds);
        Assert.Equal(
            ["ability.fire_bolt", "ability.heavy_strike", "ability.mend"],
            catalog.Abilities.Select(ability => ability.Id));
    }

    [Fact]
    public void AMissingFileIsRejected()
    {
        Assert.Throws<FileNotFoundException>(
            () => AbilityCatalogFileLoader.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".json")));
    }

    [Theory]
    [InlineData("", "empty")]
    [InlineData("{", "malformed")]
    [InlineData("""{ "formatVersion": 1, "formatVersion": 1 }""", "duplicate property")]
    [InlineData("""{ "formatVersion": 1, "talents": [] }""", "malformed")]
    [InlineData("""{ "formatVersion": "1" }""", "malformed")]
    public void BrokenJsonIsRejected(string json, string reason)
    {
        var exception = Assert.Throws<InvalidDataException>(() => AbilityCatalogFileLoader.Parse(json));

        Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
    }

    // The loader trusts the revision only after computing it again.
    [Fact]
    public void AnEditedCatalogIsRejected()
    {
        var json = File.ReadAllText(CatalogPath)
            .Replace("\"manaCost\": 12", "\"manaCost\": 0", StringComparison.Ordinal);

        var exception = Assert.Throws<InvalidDataException>(() => AbilityCatalogFileLoader.Parse(json));

        Assert.Contains("revision does not match", exception.Message, StringComparison.Ordinal);
    }

    // A catalog that breaks a rule of the compiler is refused, also with a matching revision.
    [Fact]
    public void ACatalogThatBreaksARuleIsRejected()
    {
        var json = File.ReadAllText(CatalogPath)
            .Replace("\"castTimeSeconds\": 2", "\"castTimeSeconds\": 31", StringComparison.Ordinal);

        var exception = Assert.Throws<InvalidDataException>(() => AbilityCatalogFileLoader.Parse(json));

        Assert.Contains("The compiled ability catalog is invalid:", exception.Message, StringComparison.Ordinal);
        Assert.Contains("castTimeSeconds must be between 0 and 30.", exception.Message, StringComparison.Ordinal);
    }
}
