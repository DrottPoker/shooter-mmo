using Mmorpg.GameService.Placement.Contracts;

namespace Mmorpg.GameService.Content;

internal sealed class ServedContent(ContentFileStore store) : IServedContent
{
    public string Revision => store.Revision;

    public string ItemCatalogRevision { get; } = store.FindCatalog(ContentFileKinds.ItemCatalog)!.Revision;

    public string QuestCatalogRevision { get; } = store.FindCatalog(ContentFileKinds.QuestCatalog)!.Revision;

    public string AbilityCatalogRevision { get; } = store.FindCatalog(ContentFileKinds.AbilityCatalog)!.Revision;
}
