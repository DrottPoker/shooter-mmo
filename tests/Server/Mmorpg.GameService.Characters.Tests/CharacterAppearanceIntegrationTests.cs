using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using Mmorpg.WorldData.Characters;

namespace Mmorpg.GameService.Characters.Tests;

// Character looks against the checked-in appearance content: creation, the catalog that the
// creation screen reads, the changes a worker stores, and the check at start.
public sealed class CharacterAppearanceIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task ACharacterCreatedWithoutALookGetsTheDefaultLookOfTheDefaultBody()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();

        var player = await context.RegisterPlayerAsync();

        Assert.Equal("Human_Male", player.Character.BodyModel);
        var stored = await ReadAsync(context, player.Character.Id);
        Assert.NotNull(stored);
        Assert.Equal("Human_Male", stored.BodyModel);
        Assert.Equal(["face=Stubble", "eyes=Teal", "underwear(legs)=Briefs"], stored.Choices.Select(choice => choice.ToString()));
        Assert.False(stored.HeadwearLowered);
    }

    [PostgresIntegrationFact]
    public async Task ACharacterCreatedWithALookKeepsItsBodyAndChoicesInOrder()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();

        var created = await context.CharacterService.CreateAsync(
            player.Registration.AccountId,
            new CreateCharacterRequest(
                "Woad Weaver",
                new CharacterAppearanceRequest(
                    "Human_Female",
                    [
                        new CharacterAppearanceChoiceRequest("face", "", "Freckles"),
                        new CharacterAppearanceChoiceRequest("eyes", null, "Hazel"),
                        new CharacterAppearanceChoiceRequest("tattoo", "", "ForearmRunes"),
                        new CharacterAppearanceChoiceRequest("underwear", "body", "Bra"),
                        new CharacterAppearanceChoiceRequest("underwear", "legs", "Briefs")
                    ])),
            CancellationToken.None);

        Assert.True(created.Succeeded, created.Error?.Message);
        Assert.Equal("Human_Female", created.Value!.BodyModel);
        var listed = await context.CharacterService.ListAsync(player.Registration.AccountId, CancellationToken.None);
        Assert.Equal(["Human_Male", "Human_Female"], listed.Value!.Select(character => character.BodyModel));
        var preview = Assert.IsType<CharacterPreviewResponse>(listed.Value!.Last().Preview);
        Assert.Equal(created.Value.Preview!.Choices, preview.Choices);
        Assert.Equal(["Freckles", "Hazel", "ForearmRunes", "Bra", "Briefs"],
            preview.Choices.Select(choice => choice.Option));
        Assert.Empty(preview.Equipment);
        Assert.False(preview.HeadwearLowered);
        var stored = await ReadAsync(context, created.Value.Id);
        Assert.NotNull(stored);
        // No hair: a bald character is a look of its own.
        Assert.Equal(
            ["face=Freckles", "eyes=Hazel", "tattoo=ForearmRunes", "underwear(body)=Bra", "underwear(legs)=Briefs"],
            stored.Choices.Select(choice => choice.ToString()));
    }

    [PostgresIntegrationFact]
    public async Task ABodyModelWithoutChoicesGetsItsOwnDefaultLook()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();

        var created = await context.CharacterService.CreateAsync(
            player.Registration.AccountId,
            new CreateCharacterRequest("Default Female", new CharacterAppearanceRequest("Human_Female", null)),
            CancellationToken.None);

        Assert.True(created.Succeeded, created.Error?.Message);
        var stored = await ReadAsync(context, created.Value!.Id);
        Assert.Equal(
            ["face=Blush", "eyes=Teal", "underwear(body)=Bra", "underwear(legs)=Briefs"],
            stored!.Choices.Select(choice => choice.ToString()));
    }

    [PostgresIntegrationFact]
    public async Task ALookCreationDoesNotOfferIsRejectedWithoutCreatingTheCharacter()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        var player = await context.RegisterPlayerAsync();
        CharacterAppearanceRequest[] invalidLooks =
        [
            new("Human_Giant", null),
            // Another body's face.
            new("Human_Male", [Choice("face", "Freckles"), Choice("eyes", "Teal"), Choice("underwear", "Briefs", "legs")]),
            // Required underwear left out.
            new("Human_Male", [Choice("face", "Clean"), Choice("eyes", "Teal")]),
            new("Human_Male", [Choice("face", "Clean"), Choice("face", "Stubble"), Choice("eyes", "Teal"), Choice("underwear", "Briefs", "legs")]),
            new("Human_Male", [Choice("face", "Clean"), Choice("eyes", "Teal"), Choice("underwear", "Briefs", "legs"), Choice("beard", "Long")])
        ];

        foreach (var look in invalidLooks)
        {
            var created = await context.CharacterService.CreateAsync(
                player.Registration.AccountId,
                new CreateCharacterRequest("Rejected Look", look),
                CancellationToken.None);

            Assert.False(created.Succeeded);
            Assert.Equal(StatusCodes.Status400BadRequest, created.StatusCode);
            Assert.Equal("invalid_character_appearance", created.Error!.Code);
        }

        Assert.Equal(1, await context.ExecuteScalarIntAsync("select count(*) from characters;"));
        Assert.Equal(1, await context.ExecuteScalarIntAsync("select count(*) from character_appearances;"));
    }

    [PostgresIntegrationFact]
    public async Task TheCreationCatalogListsTheKindsAndEveryBodyModelWithItsOffers()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);

        var catalog = CharacterAppearanceCatalogResponse.From(
            context.Services.GetRequiredService<CharacterAppearances>().Catalog);

        Assert.Equal(["face", "eyes", "scar", "tattoo", "underwear", "hair"], catalog.Kinds.Select(kind => kind.Id));
        var underwear = Assert.Single(catalog.Kinds, kind => kind.Id == "underwear");
        Assert.True(underwear.Required);
        Assert.True(underwear.ChangesInGame);
        Assert.Equal(["Human_Male", "Human_Female"], catalog.BodyModels.Select(body => body.Id));
        var female = catalog.BodyModels[1];
        Assert.Equal(["Blush", "Freckles"], Assert.Single(female.Offers, offer => offer.Kind == "face").Options);
        Assert.Equal(["body", "legs"], female.Offers.Where(offer => offer.Kind == "underwear").Select(offer => offer.Slot));
    }

    [PostgresIntegrationFact]
    public async Task HeadwearAndADevelopmentLookAreStoredForTheCharacter()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        var appearances = context.Services.GetRequiredService<ICharacterAppearances>();

        var lowered = await ChangeAsync(context, scope => appearances.SetHeadwearLoweredAsync(
            scope,
            player.Character.Id,
            true,
            CancellationToken.None));
        Assert.True(lowered.Appearance!.HeadwearLowered);

        // One look serves every body, so a face of the other body is kept for a body swap.
        var developmentLook = await ChangeAsync(context, scope => appearances.SetDevelopmentLookAsync(
            scope,
            player.Character.Id,
            "Human_Female",
            [
                new CharacterAppearanceChoice("face", "", "Stubble"),
                new CharacterAppearanceChoice("hair", "", "DarkBrownHair")
            ],
            CancellationToken.None));
        Assert.Equal("Human_Female", developmentLook.Appearance!.BodyModel);
        Assert.Equal(["face=Stubble", "hair=DarkBrownHair"], developmentLook.Appearance.Choices.Select(choice => choice.ToString()));
        // The headwear stays as the player left it.
        Assert.True(developmentLook.Appearance.HeadwearLowered);

        var unknownOption = await ChangeAsync(context, scope => appearances.SetDevelopmentLookAsync(
            scope,
            player.Character.Id,
            "Human_Female",
            [new CharacterAppearanceChoice("hair", "", "Mohawk")],
            CancellationToken.None));
        Assert.Equal("invalid_character_appearance", unknownOption.ErrorCode);

        var missing = await ChangeAsync(context, scope => appearances.SetHeadwearLoweredAsync(
            scope,
            Guid.NewGuid(),
            false,
            CancellationToken.None));
        Assert.Equal("character_not_found", missing.ErrorCode);
    }

    [PostgresIntegrationFact]
    public async Task TheLooksOfDeletedCharactersStayReadableForTheirCorpses()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        var appearances = context.Services.GetRequiredService<ICharacterAppearances>();
        await context.ExecuteAsync($"update characters set deleted_at = now() where id = '{player.Character.Id}';");

        Assert.Null(await ReadAsync(context, player.Character.Id));
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var looks = await appearances.ReadManyAsync(
            new PostgresTransactionScope(connection, transaction),
            [player.Character.Id, Guid.NewGuid()],
            CancellationToken.None);
        Assert.Equal("Human_Male", Assert.Single(looks).Value.BodyModel);
    }

    // The stored looks are checked when the content they are checked against changed, here
    // since the last check ran for other content. A refused check records nothing, so the next
    // start checks again.
    [PostgresIntegrationFact]
    public async Task StartIsRefusedWhenTheContentNoLongerOffersAStoredLook()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        await BreakLookAsync(context, player.Character.Id);
        await context.ExecuteAsync(
            "update character_data_steps set revision = 'older-appearance-content' where id = 'appearance_verification';");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => context.DatabaseInitializer.InitializeAsync(CancellationToken.None));
        var plan = await context.DatabaseInitializer.PlanAsync(CancellationToken.None);

        Assert.Contains(player.Character.Id.ToString(), exception.Message);
        Assert.Contains("No body model offers hair=Mohawk.", exception.Message);
        Assert.Contains(plan.SeedChanges, change => change.StartsWith("Character looks: check every stored look", StringComparison.Ordinal));
    }

    // The look of a character that never joined waits in the directory.
    [PostgresIntegrationFact]
    public async Task StartIsRefusedWhenTheContentNoLongerOffersTheLookOfACharacterWithoutAHome()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        await context.ExecuteAsync(
            $$"""
            insert into account_characters (id, account_id, name, normalized_name, home_group, home_number, birth_look)
            values (gen_random_uuid(), '{{player.Account.AccountId}}', 'Unborn', 'unborn', null, 0,
                '{"bodyModel": "Human_Male", "choices": [{"kind": "hair", "slot": "", "option": "Mohawk"}]}'::jsonb);

            update character_data_steps set revision = 'older-appearance-content' where id = 'appearance_verification';
            """);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => context.DatabaseInitializer.InitializeAsync(CancellationToken.None));

        Assert.Contains("the stored looks of 1 characters", exception.Message);
        Assert.Contains("a character without a home: No body model offers hair=Mohawk.", exception.Message);
    }

    // The look of a character that is on its way to another group is in its package only.
    [PostgresIntegrationFact]
    public async Task AStartAlsoChecksTheLooksInPackages()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        await BreakLookAsync(context, player.Character.Id);
        await MovedCharacters.LeaveAsync(context, player);
        await context.ExecuteAsync("delete from character_appearances; delete from character_data_steps;");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => context.DatabaseInitializer.InitializeAsync(CancellationToken.None));

        Assert.Contains("a character in a package: No body model offers hair=Mohawk.", exception.Message);
    }

    // A look is checked when it is stored, so with unchanged content a start reads no look; a
    // look broken behind the service's back stays unseen until the content changes.
    [PostgresIntegrationFact]
    public async Task AStartWithUnchangedContentDoesNotCheckTheStoredLooks()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        await BreakLookAsync(context, player.Character.Id);

        var changes = await context.DatabaseInitializer.InitializeAsync(CancellationToken.None);

        Assert.Empty(changes.SeedChanges);
        Assert.Empty((await context.DatabaseInitializer.PlanAsync(CancellationToken.None)).SeedChanges);
    }

    private static Task BreakLookAsync(PostgresIntegrationTestContext context, Guid characterId)
    {
        return context.ExecuteAsync(
            $$"""
            update character_appearances
            set choices = '[{"kind": "hair", "slot": "", "option": "Mohawk"}]'::jsonb
            where character_id = '{{characterId}}';
            """);
    }

    private static CharacterAppearanceChoiceRequest Choice(string kind, string option, string slot = "")
    {
        return new CharacterAppearanceChoiceRequest(kind, slot, option);
    }

    private static async Task<CharacterAppearanceState?> ReadAsync(PostgresIntegrationTestContext context, Guid characterId)
    {
        var appearances = context.Services.GetRequiredService<ICharacterAppearances>();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        return await appearances.ReadAsync(new PostgresTransactionScope(connection, transaction), characterId, CancellationToken.None);
    }

    private static async Task<CharacterAppearanceChange> ChangeAsync(
        PostgresIntegrationTestContext context,
        Func<PostgresTransactionScope, Task<CharacterAppearanceChange>> change)
    {
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var result = await change(new PostgresTransactionScope(connection, transaction));
        await transaction.CommitAsync();
        return result;
    }
}
