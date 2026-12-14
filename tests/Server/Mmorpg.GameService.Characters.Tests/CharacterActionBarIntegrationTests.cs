using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;
using Npgsql;

namespace Mmorpg.GameService.Characters.Tests;

// The stored action bars, as the ability bars: none until a character changes its bar, the whole
// bar on every save, the shape that GameService checks and the table enforces, and the deletion
// with the character.
public sealed class CharacterActionBarIntegrationTests
{
    [PostgresIntegrationFact]
    public async Task ANewCharacterHasNoStoredBar()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();

        Assert.Null(await ReadAsync(context, player.Character.Id));
        Assert.Equal(
            0,
            await context.ExecuteScalarIntAsync(
                $"select count(*) from character_action_bars where character_id = '{player.Character.Id}';"));
    }

    [PostgresIntegrationFact]
    public async Task ASavedBarIsReadBackSlotForSlotAndASecondSaveReplacesIt()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        string?[] first = ["potion.minor_healing", null, "potion.minor_mana", null, null, null, null, null, null, "potion.minor_healing"];
        string?[] second = [null, null, null, null, null, null, null, null, null, "potion.minor_mana"];

        var stored = await SaveAsync(context, player.Character.Id, first);
        Assert.Null(stored.ErrorCode);
        Assert.Equal(first, stored.ActionBar!.Slots);
        Assert.Equal(first, (await ReadAsync(context, player.Character.Id))!.Slots);

        Assert.Null((await SaveAsync(context, player.Character.Id, second)).ErrorCode);
        Assert.Equal(second, (await ReadAsync(context, player.Character.Id))!.Slots);
        Assert.Equal(
            1,
            await context.ExecuteScalarIntAsync(
                $"select count(*) from character_action_bars where character_id = '{player.Character.Id}';"));
    }

    [PostgresIntegrationFact]
    public async Task ABarOfAnotherShapeOrForAMissingCharacterIsRefusedAndNothingIsStored()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();

        var shortBar = await SaveAsync(context, player.Character.Id, new string?[9]);
        var badId = await SaveAsync(context, player.Character.Id, ["Minor Healing", null, null, null, null, null, null, null, null, null]);
        var missing = await SaveAsync(context, Guid.NewGuid(), new string?[10]);
        await context.ExecuteAsync($"update characters set deleted_at = now() where id = '{player.Character.Id}';");
        var deleted = await SaveAsync(context, player.Character.Id, new string?[10]);

        Assert.Equal("invalid_action_bar", shortBar.ErrorCode);
        Assert.Equal("invalid_action_bar", badId.ErrorCode);
        Assert.Equal("character_not_found", missing.ErrorCode);
        Assert.Equal("character_not_found", deleted.ErrorCode);
        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from character_action_bars;"));
    }

    [PostgresIntegrationFact]
    public async Task TheTableRefusesABarOfAnotherShape()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();

        foreach (var slots in new[]
        {
            "[]",
            "[null, null, null, null, null, null, null, null, null]",
            "[1, null, null, null, null, null, null, null, null, null]",
            "[[\"potion.minor_healing\"], null, null, null, null, null, null, null, null, null]",
            "{\"slot\": \"potion.minor_healing\"}"
        })
        {
            await Assert.ThrowsAsync<PostgresException>(() => context.ExecuteAsync(
                $"insert into character_action_bars (character_id, slots) values ('{player.Character.Id}', '{slots}'::jsonb);"));
        }

        Assert.Equal(0, await context.ExecuteScalarIntAsync("select count(*) from character_action_bars;"));
    }

    [PostgresIntegrationFact]
    public async Task TheBarOfADeletedCharacterIsNotReadAndDeletingTheRowDeletesTheBar()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var player = await context.RegisterPlayerAsync();
        await SaveAsync(context, player.Character.Id, ["potion.minor_healing", null, null, null, null, null, null, null, null, null]);

        await context.ExecuteAsync($"update characters set deleted_at = now() where id = '{player.Character.Id}';");
        Assert.Null(await ReadAsync(context, player.Character.Id));

        await context.ExecuteAsync($"delete from characters where id = '{player.Character.Id}';");
        Assert.Equal(
            0,
            await context.ExecuteScalarIntAsync(
                $"select count(*) from character_action_bars where character_id = '{player.Character.Id}';"));
    }

    private static async Task<CharacterActionBarState?> ReadAsync(PostgresIntegrationTestContext context, Guid characterId)
    {
        var bars = context.Services.GetRequiredService<ICharacterActionBars>();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        return await bars.ReadAsync(new PostgresTransactionScope(connection, transaction), characterId, CancellationToken.None);
    }

    private static async Task<CharacterActionBarChange> SaveAsync(
        PostgresIntegrationTestContext context,
        Guid characterId,
        IReadOnlyList<string?> slots)
    {
        var bars = context.Services.GetRequiredService<ICharacterActionBars>();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var result = await bars.SaveAsync(new PostgresTransactionScope(connection, transaction), characterId, slots, CancellationToken.None);
        await transaction.CommitAsync();
        return result;
    }
}
