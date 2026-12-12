using Mmorpg.Tools.AbilityCatalogCompiler;
using Mmorpg.Tools.ContentPipeline;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Items;
using Mmorpg.WorldData.Text;

if (!ContentToolOptions.TryParse(args, out var options, out var argumentError))
{
    Console.Error.WriteLine(argumentError);
    Console.Error.WriteLine("Usage: AbilityCatalogCompiler " + ContentToolOptions.Usage);
    return 1;
}

try
{
    var authoring = AbilityContent.LoadCatalog(ContentLayout.AbilitiesDirectory(options!.ContentRoot));
    var items = LoadItemCatalog(options.GeneratedRoot);
    var runtime = AbilityCatalogCompiler.Compile(authoring, items);
    GeneratedOutput.WriteOrVerifyText(
        ContentLayout.GeneratedAbilityCatalogPath(options.GeneratedRoot),
        AbilityJson.SerializeRuntime(runtime),
        options.VerifyOnly,
        "Compiled ability catalog");
    Console.WriteLine(
        "Ability catalog {0} for catalog {1} at revision {2} with {3} abilities.",
        options.VerifyOnly ? "verified" : "compiled",
        runtime.CatalogId,
        runtime.Revision,
        runtime.Abilities.Length);
    TextTableOutput.WriteOrVerify(
        options.GeneratedRoot,
        ContentText.FromAbilityCatalog(authoring),
        options.VerifyOnly);
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine("Ability catalog compilation failed: " + exception.Message);
    return 1;
}

// A weapon requirement names weapon families of the item catalog, so the item compiler must have
// run first.
static ItemCatalogRuntimeDocument LoadItemCatalog(string generatedRoot)
{
    var runtime = StrictContentJson.DeserializeFile<ItemCatalogRuntimeDocument>(
        ContentLayout.GeneratedItemCatalogPath(generatedRoot),
        "Compiled item catalog");
    return ItemCatalogRuntimeVerifier.VerifyAndCanonicalize(runtime);
}
