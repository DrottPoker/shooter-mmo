namespace Mmorpg.GameService.Placement.Contracts;

// The immutable content of this GameService process, including the catalogs it serves.
public interface IServedContent
{
    string Revision { get; }

    string ItemCatalogRevision { get; }

    string QuestCatalogRevision { get; }

    string AbilityCatalogRevision { get; }
}
