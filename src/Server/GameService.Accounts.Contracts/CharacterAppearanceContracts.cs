namespace Mmorpg.GameService.Accounts.Contracts;

// What character creation offers: the kinds of a look with their rules, and every body model, the
// default first, with its options per kind and slot, the first option of each its default.
public sealed record CharacterAppearanceCatalogResponse(
    IReadOnlyList<CharacterAppearanceKindResponse> Kinds,
    IReadOnlyList<CharacterBodyModelResponse> BodyModels);

public sealed record CharacterAppearanceKindResponse(string Id, bool Required, bool ChangesInGame);

public sealed record CharacterBodyModelResponse(string Id, IReadOnlyList<CharacterAppearanceOfferResponse> Offers);

public sealed record CharacterAppearanceOfferResponse(string Kind, string Slot, IReadOnlyList<string> Options);
