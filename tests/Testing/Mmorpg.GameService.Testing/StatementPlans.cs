using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dapper;
using Mmorpg.Testing;
using Npgsql;
using Xunit;

namespace Mmorpg.GameService.Testing;

// Asks PostgreSQL how it runs every statement of a project's item transaction goldens, or of a
// trace, in a database with many players, and fails for one that reads a whole table of their rows. Such a
// statement costs more for every item in the game, and no other test shows it, because their
// databases hold a handful of items.
internal static partial class StatementPlans
{
    private const int Characters = 4_000;

    // Content and server tables, which do not grow with the players, so reading all of one is fine.
    // Every other table does, and FillAsync gives it the rows of many players.
    private static readonly string[] SmallTables =
    [
        "bag_definitions",
        "equipment_slots",
        "item_definition_blocked_equipment_slots",
        "item_definition_default_policies",
        "item_definition_equipment_slots",
        "item_definition_tags",
        "item_definition_tool_kinds",
        "item_definitions",
        "item_system_settings",
        "item_tool_kinds",
        "quest_definitions",
        "shards",
        "simulation_assignments",
        "simulation_workers",
        "vendor_offers",
        "vendor_profiles",
        "vendor_sale_categories"
    ];

    public static Task AssertGoldensReadNoWholeTableAsync(Assembly testAssembly)
    {
        return AssertReadNoWholeTableAsync(
            Directory.EnumerateFiles(GoldenFiles.ForProject(testAssembly, "Golden", "ItemTransactions").FolderPath, "*.txt")
                .SelectMany(File.ReadLines),
            onlyWithoutIndex: false);
    }

    // The lines are those of traces, as SqlTraceRecorder writes them with two spaces before each.
    // The planner expects many rows of a statement that takes them as JSON, and then reads a table
    // of this size faster as a whole. For such statements the test asks only whether an index could
    // serve them, which the planner chooses when the tables are large.
    public static async Task AssertReadNoWholeTableAsync(IEnumerable<string> traceLines, bool onlyWithoutIndex)
    {
        var statements = ReadStatements(traceLines);
        Assert.NotEmpty(statements);
        await using var context = await PostgresIntegrationTestContext.CreateAsync();
        await using var connection = await context.DataSource.OpenConnectionAsync();
        await FillAsync(connection);
        if (onlyWithoutIndex)
        {
            await connection.ExecuteAsync(
                "set enable_seqscan = off; set enable_hashjoin = off; set enable_mergejoin = off;");
        }

        var findings = new List<string>();
        foreach (var statement in statements)
        {
            findings.AddRange((await FindWholeReadsAsync(connection, statement))
                .Select(finding => $"{finding}: {statement}"));
        }

        Assert.True(
            findings.Count == 0,
            $"These statements read a whole table of players' rows, or have no plan:\n{string.Join("\n\n", findings)}");
    }

    // The plan for any values, as an item transaction uses it.
    private static async Task<IReadOnlyList<string>> FindWholeReadsAsync(
        NpgsqlConnection connection,
        string statement)
    {
        try
        {
            await connection.ExecuteAsync($"prepare examined as {statement}");
        }
        catch (PostgresException exception)
        {
            // Only the text of the statement is known here, so a parameter whose type PostgreSQL
            // cannot tell from it needs a cast there.
            return [$"No plan, because {exception.MessageText}"];
        }

        var parameterCount = await connection.ExecuteScalarAsync<int>(
            "select cardinality(parameter_types) from pg_prepared_statements where name = 'examined';");
        var arguments = parameterCount == 0
            ? string.Empty
            : $"({string.Join(", ", Enumerable.Repeat("null", parameterCount))})";
        var json = await connection.ExecuteScalarAsync<string>(
            $"explain (format json) execute examined{arguments};");
        await connection.ExecuteAsync("deallocate examined;");
        using var plan = JsonDocument.Parse(json!);
        var findings = new List<string>();
        CollectWholeReads(plan.RootElement[0].GetProperty("Plan"), table: null, findings);
        return findings;
    }

    // A bitmap scan names its table in the parent of the nodes that read the index.
    private static void CollectWholeReads(
        JsonElement node,
        string? table,
        List<string> findings)
    {
        table = node.TryGetProperty("Relation Name", out var relation) ? relation.GetString() : table;
        var type = node.GetProperty("Node Type").GetString();
        if (type is "Seq Scan" or "Index Scan" or "Index Only Scan" or "Bitmap Index Scan"
            && !node.TryGetProperty("Index Cond", out _)
            && !SmallTables.Contains(table, StringComparer.Ordinal))
        {
            findings.Add($"{type} of {table}");
        }

        if (node.TryGetProperty("Plans", out var children))
        {
            foreach (var child in children.EnumerateArray())
            {
                CollectWholeReads(child, table, findings);
            }
        }
    }

    private static string[] ReadStatements(IEnumerable<string> lines)
    {
        return lines
            .Select(line => StatementLinePattern().Match(line))
            .Where(match => match.Success)
            .Select(match => match.Groups["statement"].Value)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    // Rows for the planner's statistics only, so they skip the triggers and foreign keys.
    private static Task FillAsync(NpgsqlConnection connection)
    {
        return connection.ExecuteAsync(
            $"""
            set session_replication_role = replica;
            insert into characters (id, account_id, name, normalized_name)
            select md5('character' || n)::uuid, md5('account' || n)::uuid, 'Fill' || n, 'fill' || n
            from generate_series(1, {Characters}) n;
            insert into item_containers (id, container_type, owner_character_id, slot_capacity)
            select md5('inventory' || n)::uuid, 'permanent_inventory', md5('character' || n)::uuid, 20
            from generate_series(1, {Characters}) n;
            insert into item_containers (id, container_type, owner_character_id, slot_capacity)
            select md5('bank' || n)::uuid, 'bank', md5('character' || n)::uuid, 20
            from generate_series(1, {Characters}) n;
            insert into item_containers (id, container_type, bound_bag_item_instance_id, slot_capacity)
            select md5('bag' || n)::uuid, 'bag_contents', md5('item' || n || '-0')::uuid, 20
            from generate_series(1, {Characters}) n;
            insert into item_container_slots (container_id, slot_index, slot_kind)
            select md5('inventory' || n)::uuid, slot, 'general'
            from generate_series(1, {Characters}) n, generate_series(0, 19) slot;
            insert into character_item_states (
                character_id, base_carry_capacity, carry_capacity,
                permanent_inventory_container_id, bank_container_id, recovery_storage_container_id)
            select md5('character' || n)::uuid, 1000, 1000,
                md5('inventory' || n)::uuid, md5('bank' || n)::uuid, md5('recovery' || n)::uuid
            from generate_series(1, {Characters}) n;
            insert into item_instances (id, definition_id, quantity, container_id, container_slot_index)
            select md5('item' || n || '-' || slot)::uuid, (select min(id) from item_definitions), 1,
                md5('inventory' || n)::uuid, slot
            from generate_series(1, {Characters}) n, generate_series(0, 9) slot;
            insert into item_instance_policies (id, item_instance_id, policy_kind, source_kind, source_id)
            select md5('policy' || n || '-' || slot)::uuid, md5('item' || n || '-' || slot)::uuid,
                'insured', 'fill', 'fill'
            from generate_series(1, {Characters}) n, generate_series(0, 4) slot;
            insert into item_operations (operation_id, operation_kind, request_hash, request_payload, status)
            select md5('operation' || n)::uuid, 'relocate', repeat(md5('operation' || n), 2), '{"{}"}', 'pending'
            from generate_series(1, 10 * {Characters}) n;
            insert into item_operation_changes (
                operation_id, change_index, item_instance_id, change_kind, after_state)
            select md5('operation' || n)::uuid, 0, md5('item' || (n % {Characters} + 1) || '-1')::uuid, 'fill',
                '{"{}"}'
            from generate_series(1, 10 * {Characters}) n;
            insert into character_simulation_sessions (
                id, session_token_hash, account_id, character_id, shard_id, expires_at,
                simulation_worker_id, worker_runtime_id)
            select md5('session' || n)::uuid, repeat(md5('session' || n), 2), md5('account' || n)::uuid,
                md5('character' || n)::uuid, (select min(id) from shards), now() + interval '1 day',
                'fill', 'fill'
            from generate_series(1, {Characters}) n;
            insert into accounts (
                id, email, normalized_email, username, normalized_username, password_hash)
            select md5('account' || n)::uuid, 'fill' || n, 'fill' || n, 'fill' || n, 'fill' || n, 'fill'
            from generate_series(1, {Characters}) n;
            insert into account_sessions (id, account_id, token_hash, expires_at)
            select md5('login' || n)::uuid, md5('account' || n)::uuid, 'fill' || n, now() + interval '1 day'
            from generate_series(1, {Characters}) n;
            insert into character_currency_ledger (character_id, source_kind, source_id, delta, balance_after)
            select md5('character' || (n % {Characters} + 1))::uuid, 'mob_kill', 'fill' || n, 1, n
            from generate_series(1, 10 * {Characters}) n;
            insert into item_container_slot_tags (container_id, slot_index, tag_id)
            select md5('inventory' || n)::uuid, 0, 'fill'
            from generate_series(1, {Characters}) n;
            insert into corpses (
                id, source_type, source_character_id, source_character_name, shard_id,
                position_x, position_y, position_z, rotation_x, rotation_y, rotation_z, rotation_w,
                persistence_mode, presentation_key, created_at, expires_at, expiry_operation_id)
            select md5('corpse' || n)::uuid, 'player', md5('character' || n)::uuid, 'Fill' || n,
                (select min(id) from shards), n, 0, 0, 0, 0, 0, 1,
                'durable', 'fill', now(), now() + interval '5 minutes', md5('expiry' || n)::uuid
            from generate_series(1, {Characters}) n;
            insert into corpse_sections (corpse_id, section_kind, container_id)
            select md5('corpse' || n)::uuid, 'general_inventory', md5('section' || n)::uuid
            from generate_series(1, {Characters}) n;
            insert into death_events (id, character_id, corpse_id, operation_id, request_hash, result_payload)
            select md5('death' || n)::uuid, md5('character' || n)::uuid, md5('corpse' || n)::uuid,
                md5('operation' || n)::uuid, repeat(md5('death' || n), 2), '{"{}"}'
            from generate_series(1, {Characters}) n;
            insert into item_destructions (
                item_instance_id, definition_id, source_operation_id, quantity, reason)
            select md5('destroyed' || n)::uuid, 'fill', md5('operation' || n)::uuid, 1, 'fill'
            from generate_series(1, 10 * {Characters}) n;
            insert into live_mob_loot_grants (grant_id, operation_id, character_id, source_corpse_id)
            select md5('grant' || n)::uuid, md5('operation' || n)::uuid,
                md5('character' || (n % {Characters} + 1))::uuid, md5('mob' || n)::uuid
            from generate_series(1, 10 * {Characters}) n;
            insert into recovery_deliveries (
                id, character_id, recovery_storage_container_id, source_kind, source_event_id)
            select md5('delivery' || n)::uuid, md5('character' || n)::uuid, md5('recovery' || n)::uuid,
                'fill', 'fill' || n
            from generate_series(1, {Characters}) n;
            insert into recovery_delivery_items (recovery_delivery_id, item_instance_id, item_order)
            select md5('delivery' || n)::uuid, md5('item' || n || '-2')::uuid, 0
            from generate_series(1, {Characters}) n;
            insert into character_appearances (character_id, body_model, choices)
            select md5('character' || n)::uuid, 'fill', '[]'
            from generate_series(1, {Characters}) n;
            insert into character_ability_bars (character_id, slots)
            select md5('character' || n)::uuid, '[null, null, null, null, null, null, null, null, null, null]'
            from generate_series(1, {Characters}) n;
            insert into character_action_bars (character_id, slots)
            select md5('character' || n)::uuid, '[null, null, null, null, null, null, null, null, null, null]'
            from generate_series(1, {Characters}) n;
            insert into character_simulation_states (
                character_id, world_id, collision_revision, position_x, position_y, position_z, yaw_degrees,
                health, mana, simulation_session_id, session_sequence)
            select md5('character' || n)::uuid, 'fill', 'fill', 0, 0, 0, 0, 1, 0, md5('session' || n)::uuid, 1
            from generate_series(1, {Characters}) n;
            insert into character_quest_logs (character_id, revision)
            select md5('character' || n)::uuid, 1
            from generate_series(1, {Characters}) n;
            insert into character_active_quests (character_id, quest_id, step_id)
            select md5('character' || n)::uuid, 'fill' || quest, 'fill'
            from generate_series(1, {Characters}) n, generate_series(1, 5) quest;
            insert into character_quest_progress (character_id, quest_id, objective_id, progress)
            select md5('character' || n)::uuid, 'fill' || quest, 'fill', 1
            from generate_series(1, {Characters}) n, generate_series(1, 5) quest;
            insert into character_completed_quests (character_id, quest_id, completion_count, last_completed_at)
            select md5('character' || n)::uuid, 'fill' || quest, 1, now()
            from generate_series(1, {Characters}) n, generate_series(6, 10) quest;
            insert into simulation_plays (id, account_id, character_id, shard_id, attempt)
            select md5('play' || n)::uuid, md5('account' || n)::uuid, md5('character' || n)::uuid, 'fill', 1
            from generate_series(1, {Characters}) n;
            insert into character_departures (
                move_id, character_id, home_number, to_group, format, content, checksum, needs)
            select md5('move' || n)::uuid, md5('character' || n)::uuid, 1, 'fill', 1, 'fill', 'fill', '{"{}"}'
            from generate_series(1, {Characters}) n;
            insert into character_arrivals (
                move_id, character_id, home_number, kind, format, content, checksum)
            select md5('move' || n)::uuid, md5('character' || n)::uuid, 1, 'birth', 1, 'fill', 'fill'
            from generate_series(1, {Characters}) n;
            set session_replication_role = origin;
            analyze;
            set plan_cache_mode = force_generic_plan;
            """);
    }

    // A statement of a trace, alone or in a command of several. A savepoint has no plan.
    [GeneratedRegex(@"^  (c\d+ sql|  >) (?<statement>(select|with|insert|update|delete)\b.*)$")]
    private static partial Regex StatementLinePattern();
}
