using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Mmorpg.GameService.Characters.Contracts;
using Mmorpg.GameService.Characters.Moves;
using Mmorpg.GameService.Testing;
using Mmorpg.Testing;

namespace Mmorpg.GameService.Tests.Architecture;

// A character can move to another Shard Group, so somebody must have decided about every table of a
// group: its rows move with the character, or they stay behind for a reason, or it holds nothing of
// a character. A table without an answer fails here, and so does a new column of a table that
// moves, because the package would lose it without a word. The rule is in docs/SCALING_DESIGN.md
// under Rules For New Systems.
public sealed class CharacterTableTests
{
    // What the group keeps when a character leaves, and why.
    private static readonly IReadOnlyDictionary<string, string> Stays = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["characters"] = "The history here names the row, which says that the character moved away. "
            + "Its own values are in the package, as TheValuesOfTheCharacterItselfHaveAnAnswer lists.",
        ["character_appearances"] = "It moves too, but the corpses that stay show the look.",
        ["character_arrivals"] = "How the character came to this group.",
        ["character_departures"] = "How the character left this group.",
        ["character_currency_ledger"] = "The history of its gold here, which ends with a transfer_out of all of it.",
        ["character_simulation_sessions"] = "The history of its sessions here. Nobody leaves with a live one.",
        ["simulation_session_notes"] = "For a session here, which reads and deletes them.",
        ["simulation_join_tickets"] = "Only for a Shard of this group.",
        ["simulation_plays"] = "The group's side of its plays here. Nobody leaves with an open one.",
        ["operator_orders"] = "What operators ordered for it here. An order that is still open fails, because nobody finds the character.",
        ["item_operations"] = "What happened to its items here, which ends with a transfer_out.",
        ["item_operation_changes"] = "What happened to its items here, which ends with a transfer_out.",
        ["item_destructions"] = "The items that ended here.",
        ["set_aside_items"] = "The copies that the opening check took out of the game here.",
        ["death_events"] = "A death belongs to the Shard where it happened.",
        ["corpses"] = "A corpse lies in its Shard, with what is left in it.",
        ["corpse_sections"] = "A corpse lies in its Shard, with what is left in it.",
        ["corpse_snapshots"] = "A corpse lies in its Shard, with what is left in it.",
        ["live_mob_loot_grants"] = "Loot of a Mob that lies in a Shard of this group."
    };

    // Holds nothing of a character.
    private static readonly string[] WithoutCharacters =
    [
        "bag_definition_slot_tags",
        "bag_definition_slots",
        "bag_definitions",
        "character_data_steps",
        "equipment_slots",
        "fleets",
        "item_catalog_revisions",
        "item_categories",
        "item_data_steps",
        "item_definition_blocked_equipment_slots",
        "item_definition_default_policies",
        "item_definition_equipment_slots",
        "item_definition_tags",
        "item_definition_tool_kinds",
        "item_definitions",
        "item_system_settings",
        "item_tags",
        "item_tool_kinds",
        "quest_catalogs",
        "quest_definitions",
        "schema_migrations",
        "shard_group_identity",
        "shards",
        "simulation_accounts",
        "simulation_assignments",
        "simulation_ended_logins",
        "simulation_nodes",
        "simulation_workers",
        "vendor_offers",
        "vendor_profiles",
        "vendor_sale_categories",
        "world_definitions"
    ];

    // The columns of characters, and how each comes to the next group.
    private static readonly IReadOnlyDictionary<string, string> CharacterColumns = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["id"] = "The directory says it with every arrival.",
        ["account_id"] = "The directory says it with every arrival.",
        ["name"] = "The directory says it with every arrival.",
        ["normalized_name"] = "The directory says it with every arrival.",
        ["home_number"] = "The directory gives a new one.",
        ["level"] = "In the package.",
        ["experience"] = "In the package.",
        ["currency"] = "In the package, with a row in the ledger on both sides.",
        ["created_at"] = "In the package.",
        ["deleted_at"] = "Only a character that is not deleted moves.",
        ["moved_away_at"] = "Says that the character left this group."
    };

    [PostgresIntegrationFact]
    public async Task EveryTableOfAGroupSaysWhetherItMovesWithACharacter()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var moving = MovingTables(context);
        var tables = (await ReadColumnsAsync(context)).Keys.Except(SplitGameService.DirectoryTables).ToArray();

        var undecided = tables
            .Where(table => !moving.ContainsKey(table) && !Stays.ContainsKey(table) && !WithoutCharacters.Contains(table))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.True(
            undecided.Length == 0,
            $"Nobody has decided what happens to {string.Join(", ", undecided)} when a character moves to another Shard "
            + "Group. Add the table to the ICharacterPackagePart of its module, or to the lists in CharacterTableTests "
            + "with the reason, as docs/GAME_SERVICE_MODULES.md describes under Moves.");
        Assert.All(moving.Keys.Concat(Stays.Keys).Concat(WithoutCharacters), table => Assert.Contains(table, tables));
        Assert.All(WithoutCharacters, table => Assert.True(
            !moving.ContainsKey(table) && !Stays.ContainsKey(table), $"{table} has two answers."));
        Assert.Equal(
            moving.Values.Where(table => table.StaysToo).Select(table => table.Name),
            moving.Keys.Intersect(Stays.Keys));
    }

    // By its columns and its foreign keys, so nobody can say it by mistake.
    [PostgresIntegrationFact]
    public async Task ATableWithoutCharactersNamesNone()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var columns = await ReadColumnsAsync(context);
        var ofCharacters = MovingTables(context).Keys.Concat(Stays.Keys).ToHashSet(StringComparer.Ordinal);
        await using var connection = await context.DataSource.OpenConnectionAsync();
        var parents = (await connection.QueryAsync<(string Child, string Parent)>(
            """
            select conrelid::regclass::text, confrelid::regclass::text
            from pg_constraint
            where contype = 'f' and connamespace = 'public'::regnamespace;
            """)).ToLookup(key => key.Child, key => key.Parent, StringComparer.Ordinal);

        Assert.All(WithoutCharacters, table =>
        {
            Assert.DoesNotContain(columns[table], column => column.Contains("character_id", StringComparison.Ordinal));
            Assert.DoesNotContain(parents[table], ofCharacters.Contains);
        });
    }

    [PostgresIntegrationFact]
    public async Task APackageHoldsEveryColumnOfATableThatMoves()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var columns = await ReadColumnsAsync(context);
        await using var connection = await context.DataSource.OpenConnectionAsync();
        var keys = (await connection.QueryAsync<(string Table, string Column)>(
            """
            select constraint_row.conrelid::regclass::text, attribute.attname::text
            from pg_constraint constraint_row
            join pg_attribute attribute
              on attribute.attrelid = constraint_row.conrelid and attribute.attnum = any(constraint_row.conkey)
            where constraint_row.contype = 'p' and constraint_row.connamespace = 'public'::regnamespace;
            """)).ToLookup(key => key.Table, key => key.Column, StringComparer.Ordinal);

        Assert.All(MovingTables(context).Values, table =>
        {
            Assert.Equal(columns[table.Name].Order(StringComparer.Ordinal), table.Columns.Order(StringComparer.Ordinal));
            Assert.Equal(keys[table.Name].Order(StringComparer.Ordinal), table.Key.Order(StringComparer.Ordinal));
            Assert.All(table.OnArrival.Keys, column => Assert.Contains(column, table.Columns));
        });
    }

    [PostgresIntegrationFact]
    public async Task TheValuesOfTheCharacterItselfHaveAnAnswer()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var columns = (await ReadColumnsAsync(context))["characters"];

        Assert.Equal(columns.Order(StringComparer.Ordinal), CharacterColumns.Keys.Order(StringComparer.Ordinal));
    }

    // A group that runs another version reads the packages of this one by the number of their
    // format, so a format never changes: another list of tables or columns is another format.
    [PostgresIntegrationFact]
    public async Task TheFormatOfAPackageNeverChanges()
    {
        await using var context = await PostgresIntegrationTestContext.CreateAsync(heartbeatSeedShard: false);
        var text = string.Join(
            "\n",
            context.Services.GetServices<ICharacterPackagePart>().SelectMany(part => part.Tables).Select(table =>
                $"table {table.Name}: {string.Join(", ", table.Columns)}")
            .Concat(context.Services.GetServices<ICharacterPackagePart>().SelectMany(part => part.Catalogs).Select(catalog =>
                $"catalog {catalog.Name}"))
            .Concat(typeof(PackedCharacter).GetProperties().Select(property => $"value {property.Name}")));

        GoldenFiles.ForProject(typeof(CharacterTableTests).Assembly, "Golden")
            .AssertMatches($"character-package-{PackedCharacter.Format}", text);
    }

    private static IReadOnlyDictionary<string, PackedTable> MovingTables(PostgresIntegrationTestContext context)
    {
        return context.Services
            .GetServices<ICharacterPackagePart>()
            .SelectMany(part => part.Tables)
            .ToDictionary(table => table.Name, StringComparer.Ordinal);
    }

    private static async Task<IReadOnlyDictionary<string, string[]>> ReadColumnsAsync(PostgresIntegrationTestContext context)
    {
        await using var connection = await context.DataSource.OpenConnectionAsync();
        return (await connection.QueryAsync<(string Table, string Column)>(
            "select table_name::text, column_name::text from information_schema.columns where table_schema = 'public';"))
            .GroupBy(row => row.Table, row => row.Column, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
    }
}
