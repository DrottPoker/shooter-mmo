using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.WorldData.Characters;

namespace Mmorpg.GameService.Characters;

internal static class CharacterAppearanceEndpoints
{
    // What character creation offers: the body models and the options of every kind of look.
    public static IEndpointRouteBuilder MapCharacterAppearanceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/character-appearance", (CharacterAppearances appearances) =>
                Results.Ok(CharacterAppearanceCatalogResponse.From(appearances.Catalog)))
            .RequireAuthorization(AuthenticationConstants.AccountSessionPolicy)
            .RequireRateLimiting(AccountRateLimitPolicies.Read);
        return app;
    }
}

// What character creation offers, from the appearance content: the kinds of a look with their
// rules, and every body model, the default first, with its options per kind and slot, the first
// option of each its default.
internal sealed record CharacterAppearanceCatalogResponse(
    CharacterAppearanceKindResponse[] Kinds,
    CharacterBodyModelResponse[] BodyModels)
{
    public static CharacterAppearanceCatalogResponse From(CharacterAppearanceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return new CharacterAppearanceCatalogResponse(
            catalog.Kinds.Select(kind => new CharacterAppearanceKindResponse(kind.Id, kind.Required, kind.ChangesInGame)).ToArray(),
            catalog.BodyModels.Select(bodyModel => new CharacterBodyModelResponse(
                bodyModel,
                catalog.OffersFor(bodyModel)
                    .Select(offer => new CharacterAppearanceOfferResponse(offer.Kind, offer.Slot, offer.Options.ToArray()))
                    .ToArray())).ToArray());
    }
}

internal sealed record CharacterAppearanceKindResponse(string Id, bool Required, bool ChangesInGame);

internal sealed record CharacterBodyModelResponse(string Id, CharacterAppearanceOfferResponse[] Offers);

internal sealed record CharacterAppearanceOfferResponse(string Kind, string Slot, string[] Options);
