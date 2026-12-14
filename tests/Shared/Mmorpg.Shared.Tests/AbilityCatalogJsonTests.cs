using System.Text.Json;
using System.Text.Json.Serialization;
using Mmorpg.Testing;
using Mmorpg.WorldData.Abilities;

namespace Mmorpg.Shared.Tests;

// A Unity client reads the compiled ability catalog through the camelCase JSON shape, so that
// shape must name every field the compiler writes and convert to a catalog that validates.
public sealed class AbilityCatalogJsonTests
{
    // The field names Unity's JsonUtility matches exactly, with nothing in the JSON left over.
    private static readonly JsonSerializerOptions ExactFields = new()
    {
        IncludeFields = true,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    [Fact]
    public void TheJsonShapeReadsTheCompiledCatalogIntoAValidCatalog()
    {
        var json = File.ReadAllText(Path.Combine(
            RepositoryPaths.Root,
            "src/Shared/WorldData/Generated/Abilities/core.ability-catalog.json"));

        var runtime = JsonSerializer.Deserialize<AbilityCatalogJsonDocument>(json, ExactFields)!.ToRuntime();

        AbilityCatalogCompiler.ValidateRuntime(runtime);
        Assert.NotEmpty(runtime.Abilities);
        Assert.NotEmpty(runtime.Consumables);
        // The compiled catalog carries no text.
        Assert.DoesNotContain("displayName", json, StringComparison.Ordinal);
        Assert.DoesNotContain("description", json, StringComparison.Ordinal);
    }
}
