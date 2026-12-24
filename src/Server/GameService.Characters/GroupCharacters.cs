using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Http;
using Mmorpg.WorldData.Characters;

namespace Mmorpg.GameService.Characters;

// What the directory asks the group about characters. The name and the account of a characters row
// are copies of the directory's entry.
internal sealed class GroupCharacters(
    ICharacterLifecycleHandler lifecycleHandler,
    ICharacterPreviews previews,
    CharacterAppearances appearances) : IGroupCharacters
{
    // The default look of the default body model when none is requested, and of the requested body
    // model when it names no choices.
    public async Task<NewCharacterAnswer> PrepareAsync(
        string? bodyModel,
        IReadOnlyList<CharacterLookChoice>? choices,
        CancellationToken cancellationToken)
    {
        var catalog = appearances.Catalog;
        var resolvedBodyModel = string.IsNullOrWhiteSpace(bodyModel) ? catalog.DefaultBodyModel : bodyModel;
        IReadOnlyList<CharacterAppearanceChoice> resolvedChoices;
        string? error;
        if (choices is null)
        {
            var exists = catalog.HasBodyModel(resolvedBodyModel);
            resolvedChoices = exists ? catalog.DefaultChoices(resolvedBodyModel) : [];
            error = exists ? null : $"The body model '{resolvedBodyModel}' does not exist.";
        }
        else
        {
            resolvedChoices = CharacterAppearances.ToCatalog(choices);
            error = catalog.CreationError(resolvedBodyModel, resolvedChoices);
        }

        var look = new CharacterLook(resolvedBodyModel, CharacterAppearances.ToContract(resolvedChoices));
        if (error is not null)
        {
            return new NewCharacterAnswer(
                look, 0, 0, new ErrorResponse(CharacterAppearances.InvalidAppearanceCode, error));
        }

        return new NewCharacterAnswer(
            look,
            CharacterProgression.StartingLevel,
            await lifecycleHandler.ReadStartingCurrencyAsync(cancellationToken),
            null);
    }

    public Task<IReadOnlyList<CharacterPreview>> ReadPreviewsAsync(
        IReadOnlyCollection<Guid> characterIds,
        CancellationToken cancellationToken)
    {
        return previews.ReadAsync(characterIds, cancellationToken);
    }
}
