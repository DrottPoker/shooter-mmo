using System.Data;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Quests.Contracts;
using Mmorpg.GameService.Testing;

namespace Mmorpg.GameService.Placement.Tests;

// Characters with something in every table that moves, and what tests compare before and after a
// move.
internal static class MovingHeroes
{
    // What changes with a move on purpose, or is only the time of a change.
    private static readonly IReadOnlyDictionary<string, string[]> ChangesWithAMove =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["item_instances"] = ["move_count"],
            ["character_item_states"] = ["revision"]
        };

    // A player whose character lives in the first group and has something of everything.
    public static async Task<(AuthenticatedAccount Account, Guid CharacterId)> CreateHeroAsync(
        SplitGameService game,
        string name)
    {
        var account = await game.RegisterAsync(name);
        var hero = await game.CreateCharacterAsync(account, game.First, name);
        await FurnishAsync(game.First, hero);
        return (account, hero);
    }

    public static async Task LeaveAsync(SplitShardGroup group, ConsumedSimulationJoinTicketResponse session)
    {
        await group.ReleaseAsync(session);
        await group.Context.ReportPlaysAsync();
    }

    public static Task AgeMovesAsync(SplitGameService game)
    {
        return game.Directory.ExecuteAsync("update character_moves set started_at = started_at - interval '11 seconds';");
    }

    // A corpse with an item in it, worn equipment, a worn bag and a bag in the bank with items in
    // both, a delivery that waits and one that was claimed, a policy, gold, quests, bars and a
    // saved place.
    public static async Task FurnishAsync(SplitShardGroup home, Guid characterId)
    {
        var context = home.Context;
        var world = new ItemScenarioWorld(context);
        var state = await world.LoadStateAsync(characterId);
        await world.GrantAsync(characterId, "fixture.ore", 7, state.PermanentInventoryContainerId, 0);
        await world.ProcessDeathAsync(characterId, home.ShardId);

        await world.EquipAsync(characterId, await world.GrantAsync(
            characterId, "fixture.pack", 1, state.PermanentInventoryContainerId, 0), "bag");
        await world.EquipAsync(characterId, await world.GrantAsync(
            characterId, "fixture.sword", 1, state.PermanentInventoryContainerId, 0), "main_hand");
        await world.EquipAsync(characterId, await world.GrantAsync(
            characterId, "fixture.arrow", 40, state.PermanentInventoryContainerId, 0), "ammunition");
        var worn = await world.LoadItemAsync(await FindWornAsync(context, characterId, "bag"));
        await world.GrantAsync(characterId, "fixture.potion", 9, worn.BagContentsContainerId!.Value, 4);
        await world.GrantAsync(characterId, "fixture.ore", 3, worn.BagContentsContainerId.Value, 5);
        await world.GrantAsync(characterId, "fixture.letter", 1, state.PermanentInventoryContainerId, 1);
        var insured = await world.GrantAsync(characterId, "fixture.ring", 1, state.PermanentInventoryContainerId, 2);
        await world.ApplyPolicyAsync(characterId, insured, "insured");
        var stored = await world.LoadItemAsync(await world.GrantAsync(
            characterId, "fixture.pack", 1, state.BankContainerId, 3));
        await world.GrantAsync(characterId, "fixture.arrow", 55, state.BankContainerId, 4);
        Assert.NotNull(stored.BagContentsContainerId);
        await world.AddRecoveryDeliveryAsync(characterId, await world.GrantAsync(
            characterId, "fixture.shield", 1, state.PermanentInventoryContainerId, 5));
        await context.ExecuteAsync(
            $"""
            insert into recovery_deliveries (
                id, character_id, recovery_storage_container_id, source_kind, source_event_id, claimed_at)
            values (gen_random_uuid(), '{characterId}', '{state.RecoveryStorageContainerId}', 'fixture', 'claimed', now());
            """);

        await context.SetCurrencyAsync(characterId, 12_345);
        await WriteQuestsAsync(context, characterId);
        await context.ExecuteAsync(
            $$"""
            update characters set level = 4, experience = 77 where id = '{{characterId}}';
            insert into character_ability_bars (character_id, slots) values ('{{characterId}}', '{{Bar("ability.one")}}')
            on conflict (character_id) do nothing;
            insert into character_action_bars (character_id, slots) values ('{{characterId}}', '{{Bar("fixture.potion")}}')
            on conflict (character_id) do nothing;
            insert into character_simulation_states (
                character_id, world_id, collision_revision, position_x, position_y, position_z, yaw_degrees, health, mana,
                simulation_session_id, session_sequence)
            values ('{{characterId}}', 'development', 'revision', 12.34, -5.6789, 0.1, 271.5, 60, 20, gen_random_uuid(), 9);
            """);
    }

    // Everything that the characters of the game have, wherever they are now: every row of every
    // table that moves, in both groups, without what a move changes on purpose. It reads whole
    // tables, so it does not depend on how a package finds its rows.
    public static async Task<string> InventoryAsync(SplitGameService game)
    {
        var parts = game.First.Context.Services.GetServices<ICharacterPackagePart>();
        var lines = new List<string>();
        foreach (var table in parts.SelectMany(part => part.Tables))
        {
            string[] ignored = ["updated_at", .. ChangesWithAMove.GetValueOrDefault(table.Name) ?? []];

            // The look of a character that moved away stays for its corpses.
            var condition = table.StaysToo
                ? "exists (select 1 from characters where id = character_id and moved_away_at is null)"
                : "true";
            lines.AddRange(await ReadAsync(
                game,
                $"""
                select '{table.Name} ' || (to_jsonb(row) - array[{string.Join(", ", ignored.Select(name => $"'{name}'"))}])::text
                from {table.Name} row
                where {condition};
                """));
        }

        lines.AddRange(await ReadAsync(
            game,
            """
            select 'character ' || jsonb_build_array(id, account_id, name, normalized_name, level, experience, currency, created_at)::text
            from characters
            where moved_away_at is null;
            """));
        return string.Join("\n", lines.Order(StringComparer.Ordinal));
    }

    // Requires that no move is open, that every character lives once and where the directory says,
    // that nothing of it is anywhere else, that the books of both groups are right, and that the
    // audit across the groups finds nothing.
    public static async Task AssertAtHomeAsync(SplitGameService game)
    {
        Assert.Equal(0, await game.Directory.ExecuteScalarIntAsync("select count(*) from character_moves where ended_at is null;"));
        foreach (var group in game.Groups)
        {
            const string columns = "string_agg(concat_ws(' ', id, account_id, name, normalized_name, home_number), ', ' order by id)";
            Assert.Equal(
                await game.Directory.ExecuteScalarStringAsync(
                    $"select {columns} from account_characters where home_group = '{group.Id}' and home_number > 0;"),
                await group.Context.ExecuteScalarStringAsync($"select {columns} from characters where moved_away_at is null;"));
            Assert.Equal(0, await group.Context.ExecuteScalarIntAsync(
                """
                select count(*)
                from characters character
                where character.moved_away_at is not null
                  and (character.currency <> 0
                      or exists (select 1 from character_item_states where character_id = character.id)
                      or exists (select 1 from item_containers where owner_character_id = character.id)
                      or exists (select 1 from item_instances where equipped_character_id = character.id)
                      or exists (select 1 from recovery_deliveries where character_id = character.id)
                      or exists (select 1 from character_quest_logs where character_id = character.id)
                      or exists (select 1 from character_simulation_states where character_id = character.id));
                """));
            await EconomyAudit.AssertCleanAsync(group.Context);
        }

        var items = await ReadAsync(game, "select id::text from item_instances;");
        Assert.Equal(items.Count, items.Distinct(StringComparer.Ordinal).Count());
        Assert.Empty(await game.Opening.AuditAsync(CancellationToken.None));
    }

    public static Task<string?> HomeAsync(SplitGameService game, Guid characterId)
    {
        return game.Directory.ExecuteScalarStringAsync(
            $"select home_group || ' ' || home_number from account_characters where id = '{characterId}';");
    }

    private static async Task<IReadOnlyList<string>> ReadAsync(SplitGameService game, string sql)
    {
        var rows = new List<string>();
        foreach (var group in game.Groups)
        {
            await using var connection = await group.Context.DataSource.OpenConnectionAsync();
            rows.AddRange(await connection.QueryAsync<string>(sql));
        }

        return rows;
    }

    // Ten slots, as the tables of the bars require.
    private static string Bar(string first)
    {
        return $"[\"{first}\"{string.Concat(Enumerable.Repeat(", null", 9))}]";
    }

    private static async Task<Guid> FindWornAsync(PostgresIntegrationTestContext context, Guid characterId, string slotId)
    {
        return Guid.Parse((await context.ExecuteScalarStringAsync(
            $"""
            select id::text from item_instances
            where equipped_character_id = '{characterId}' and equipment_slot_id = '{slotId}';
            """))!);
    }

    // One quest completed twice and active again, one completed, and one with progress.
    private static async Task WriteQuestsAsync(PostgresIntegrationTestContext context, Guid characterId)
    {
        var log = context.Services.GetRequiredService<ICharacterQuestLog>();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        var scope = new PostgresTransactionScope(connection, transaction);
        for (var time = 0; time < 2; time++)
        {
            await log.AcceptAsync(scope, characterId, "quest.fixture.ore_run", "deliver", [], CancellationToken.None);
            await log.CompleteAsync(scope, characterId, "quest.fixture.ore_run", CancellationToken.None);
        }

        await log.AcceptAsync(scope, characterId, "quest.fixture.ore_run", "deliver", [], CancellationToken.None);
        await log.AcceptAsync(scope, characterId, "quest.fixture.wolves", "hunt", ["wolves"], CancellationToken.None);
        await log.SetProgressAsync(
            scope,
            characterId,
            "quest.fixture.wolves",
            new Dictionary<string, int>(StringComparer.Ordinal) { ["wolves"] = 1 },
            CancellationToken.None);
        await transaction.CommitAsync();
    }
}
