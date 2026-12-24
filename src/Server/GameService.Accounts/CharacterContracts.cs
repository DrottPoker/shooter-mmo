using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.WorldData.Characters;

namespace Mmorpg.GameService.Accounts;

// A new character with its look, or the default look of the default body model without one.
internal sealed record CreateCharacterRequest(string? Name, CharacterAppearanceRequest? Appearance = null);

internal sealed record CharacterAppearanceRequest(string? BodyModel, CharacterAppearanceChoiceRequest[]? Choices);

internal sealed record CharacterAppearanceChoiceRequest(string? Kind, string? Slot, string? Option);

// Level is the character's level, which quest availability and level requirements read.
internal sealed record CharacterResponse(
    Guid Id,
    string Name,
    long Currency,
    DateTime CreatedAt,
    string BodyModel,
    int Level)
{
    public CharacterPreviewResponse? Preview { get; init; }
}

internal sealed record CharacterPreviewResponse(
    IReadOnlyList<CharacterAppearanceChoice> Choices,
    bool HeadwearLowered,
    IReadOnlyList<CharacterPreviewItem> Equipment);
