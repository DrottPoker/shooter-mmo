using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.WorldData.Characters;

namespace Mmorpg.GameService.Accounts.Contracts;

// A character that the directory gave its id, its account and its unique name.
public sealed record NewCharacter(
    Guid Id,
    Guid AccountId,
    string Name,
    string NormalizedName,
    string BodyModel,
    IReadOnlyList<CharacterAppearanceChoice> Choices);

// The look that a character is created with, or why it cannot be.
public sealed record NewCharacterLook(
    string BodyModel,
    IReadOnlyList<CharacterAppearanceChoice> Choices,
    ErrorResponse? Error);

// Only the visual identity of a worn item belongs on the account screen.
public sealed record CharacterPreviewItem(string EquipmentSlotId, string DefinitionId);

// What character select shows of a character beside its name.
public sealed record CharacterPreview(
    Guid CharacterId,
    long Currency,
    int Level,
    string BodyModel,
    IReadOnlyList<CharacterAppearanceChoice> Choices,
    bool HeadwearLowered,
    IReadOnlyList<CharacterPreviewItem> Equipment);

// A character's part in the group that is its home. Exactly one implementation is registered.
public interface IGroupCharacters
{
    // Checks the requested look against the appearance content and fills in what the request left
    // out: the default body model, and its default look. Reads no database.
    NewCharacterLook ResolveLook(string? bodyModel, IReadOnlyList<CharacterAppearanceChoice>? choices);

    // Creates the character with its look and its starting items in the directory's transaction, so
    // it never exists without them. The birth record of step 4 in docs/SCALING_DESIGN.md replaces
    // it.
    Task<CharacterPreview> CreateAsync(
        PostgresTransactionScope scope,
        NewCharacter character,
        CancellationToken cancellationToken);

    // The previews of the characters that the group has, from one snapshot.
    Task<IReadOnlyDictionary<Guid, CharacterPreview>> ReadPreviewsAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken);
}
