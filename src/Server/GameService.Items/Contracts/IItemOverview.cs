using Mmorpg.GameService.Platform.Database;

namespace Mmorpg.GameService.Items.Contracts;

// IsGrantable says whether CarriedAcquisition can place the item in carried storage.
public sealed record ItemDefinitionSummary(
    string DefinitionId,
    string Category,
    int MaximumStackSize,
    bool IsGrantable);

// Place is the kind of the container, bag_contents for the equipped Bag, or equipment.
public sealed record CharacterItemSummary(string Place, string DefinitionId, long Quantity);

// Items as an operator looks at them, read without a lock.
public interface IItemOverview
{
    // Every active definition, by id.
    Task<IReadOnlyList<ItemDefinitionSummary>> ListDefinitionsAsync(
        PostgresTransactionScope scope,
        CancellationToken cancellationToken);

    // What the character owns, summed for each place and definition.
    Task<IReadOnlyList<CharacterItemSummary>> ListOwnedAsync(
        PostgresTransactionScope scope,
        Guid characterId,
        CancellationToken cancellationToken);
}
