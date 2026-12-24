using Mmorpg.GameService.Platform.Http;

namespace Mmorpg.GameService.Accounts.Contracts;

// One choice of a look: an option of a kind, in a slot for a kind worn per slot.
public sealed record CharacterLookChoice(string Kind, string Slot, string Option);

// What a character looks like when it is created.
public sealed record CharacterLook(string BodyModel, IReadOnlyList<CharacterLookChoice> Choices);

// What a new character gets, or why it cannot be created.
public sealed record NewCharacterAnswer(CharacterLook Look, int Level, long Currency, ErrorResponse? Error);

// Only the visual identity of a worn item belongs on the account screen.
public sealed record CharacterPreviewItem(string EquipmentSlotId, string DefinitionId);

// What character select shows of a character beside its name, as its home read it. Of two previews
// the one from the higher home number counts, and of one home the one that it read later.
public sealed record CharacterPreview(
    Guid CharacterId,
    long HomeNumber,
    DateTime ReadAt,
    long Currency,
    int Level,
    string BodyModel,
    IReadOnlyList<CharacterLookChoice> Choices,
    bool HeadwearLowered,
    IReadOnlyList<CharacterPreviewItem> Equipment);

// What the directory asks a group about characters. Exactly one implementation is registered.
public interface IGroupCharacters
{
    // What character creation offers, from the appearance content that PrepareAsync checks with.
    Task<CharacterAppearanceCatalogResponse> ReadAppearancesAsync(CancellationToken cancellationToken);

    // Checks the requested look against the appearance content, fills in what the request left out
    // from the default look, and says what a character starts with. Changes nothing.
    Task<NewCharacterAnswer> PrepareAsync(
        string? bodyModel,
        IReadOnlyList<CharacterLookChoice>? choices,
        CancellationToken cancellationToken);

    // The previews of those of the characters that live in the group, from one snapshot.
    Task<IReadOnlyList<CharacterPreview>> ReadPreviewsAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken);
}
