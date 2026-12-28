using System.Text.RegularExpressions;
using Mmorpg.GameService.Testing;

namespace Mmorpg.GameService.Tests.Architecture;

// Enforces the data access rules in docs/GAME_SERVICE_MODULES.md. A module reads,
// writes, or locks another module's table only through the owner's contract or a
// published SQL fragment. The compiler cannot check SQL strings, so this scans them.
public sealed partial class TableOwnershipTests
{
    internal static readonly IReadOnlyDictionary<string, string> TableOwners =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["schema_migrations"] = GameServiceSourceMap.Platform,
            ["accounts"] = GameServiceSourceMap.Accounts,
            ["account_sessions"] = GameServiceSourceMap.Accounts,
            ["account_characters"] = GameServiceSourceMap.Accounts,
            ["account_character_previews"] = GameServiceSourceMap.Accounts,
            ["character_moves"] = GameServiceSourceMap.Accounts,
            ["character_holds"] = GameServiceSourceMap.Accounts,
            ["closed_databases"] = GameServiceSourceMap.Accounts,
            ["account_notes"] = GameServiceSourceMap.Accounts,
            ["account_plays"] = GameServiceSourceMap.Accounts,
            ["account_bans"] = GameServiceSourceMap.Accounts,
            ["operator_actions"] = GameServiceSourceMap.Accounts,
            ["operator_orders"] = GameServiceSourceMap.Operators,
            ["directory_imports"] = GameServiceSourceMap.DirectoryHost,
            ["retiring_shard_groups"] = GameServiceSourceMap.Accounts,
            ["shard_group_contacts"] = GameServiceSourceMap.Accounts,
            ["shard_group_reports"] = GameServiceSourceMap.Accounts,
            ["social_tickets"] = GameServiceSourceMap.Accounts,
            ["social_block_filters"] = GameServiceSourceMap.Accounts,
            ["social_account_changes"] = GameServiceSourceMap.Accounts,
            ["characters"] = GameServiceSourceMap.Characters,
            ["character_arrivals"] = GameServiceSourceMap.Characters,
            ["character_departures"] = GameServiceSourceMap.Characters,
            ["character_currency_ledger"] = GameServiceSourceMap.Characters,
            ["character_appearances"] = GameServiceSourceMap.Characters,
            ["character_ability_bars"] = GameServiceSourceMap.Characters,
            ["character_action_bars"] = GameServiceSourceMap.Characters,
            ["character_simulation_states"] = GameServiceSourceMap.Characters,
            ["character_data_steps"] = GameServiceSourceMap.Characters,
            ["world_definitions"] = GameServiceSourceMap.Placement,
            ["fleets"] = GameServiceSourceMap.Placement,
            ["simulation_nodes"] = GameServiceSourceMap.Placement,
            ["shards"] = GameServiceSourceMap.Placement,
            ["simulation_workers"] = GameServiceSourceMap.Placement,
            ["simulation_assignments"] = GameServiceSourceMap.Placement,
            ["simulation_accounts"] = GameServiceSourceMap.Placement,
            ["shard_group_identity"] = GameServiceSourceMap.Placement,
            ["simulation_ended_logins"] = GameServiceSourceMap.Placement,
            ["simulation_plays"] = GameServiceSourceMap.Placement,
            ["simulation_join_tickets"] = GameServiceSourceMap.Placement,
            ["character_simulation_sessions"] = GameServiceSourceMap.Placement,
            ["simulation_session_notes"] = GameServiceSourceMap.Placement,
            ["item_catalog_revisions"] = GameServiceSourceMap.Items,
            ["item_categories"] = GameServiceSourceMap.Items,
            ["item_tags"] = GameServiceSourceMap.Items,
            ["equipment_slots"] = GameServiceSourceMap.Items,
            ["item_definitions"] = GameServiceSourceMap.Items,
            ["item_definition_tags"] = GameServiceSourceMap.Items,
            ["item_definition_equipment_slots"] = GameServiceSourceMap.Items,
            ["item_definition_blocked_equipment_slots"] = GameServiceSourceMap.Items,
            ["item_definition_default_policies"] = GameServiceSourceMap.Items,
            ["bag_definitions"] = GameServiceSourceMap.Items,
            ["bag_definition_slots"] = GameServiceSourceMap.Items,
            ["bag_definition_slot_tags"] = GameServiceSourceMap.Items,
            ["item_system_settings"] = GameServiceSourceMap.Items,
            ["item_containers"] = GameServiceSourceMap.Items,
            ["item_container_slots"] = GameServiceSourceMap.Items,
            ["item_container_slot_tags"] = GameServiceSourceMap.Items,
            ["character_item_states"] = GameServiceSourceMap.Items,
            ["item_instances"] = GameServiceSourceMap.Items,
            ["item_instance_policies"] = GameServiceSourceMap.Items,
            ["recovery_deliveries"] = GameServiceSourceMap.Items,
            ["recovery_delivery_items"] = GameServiceSourceMap.Items,
            ["item_operations"] = GameServiceSourceMap.Items,
            ["item_operation_changes"] = GameServiceSourceMap.Items,
            ["item_destructions"] = GameServiceSourceMap.Items,
            ["set_aside_items"] = GameServiceSourceMap.Items,
            ["corpses"] = GameServiceSourceMap.Items,
            ["corpse_sections"] = GameServiceSourceMap.Items,
            ["corpse_snapshots"] = GameServiceSourceMap.Items,
            ["death_events"] = GameServiceSourceMap.Items,
            ["item_tool_kinds"] = GameServiceSourceMap.Items,
            ["item_definition_tool_kinds"] = GameServiceSourceMap.Items,
            ["vendor_profiles"] = GameServiceSourceMap.Items,
            ["vendor_offers"] = GameServiceSourceMap.Items,
            ["vendor_sale_categories"] = GameServiceSourceMap.Items,
            ["live_mob_loot_grants"] = GameServiceSourceMap.Items,
            ["item_data_steps"] = GameServiceSourceMap.Items,
            ["quest_catalogs"] = GameServiceSourceMap.Quests,
            ["quest_definitions"] = GameServiceSourceMap.Quests,
            ["character_quest_logs"] = GameServiceSourceMap.Quests,
            ["character_active_quests"] = GameServiceSourceMap.Quests,
            ["character_quest_progress"] = GameServiceSourceMap.Quests,
            ["character_completed_quests"] = GameServiceSourceMap.Quests
        };

    // Takes the directory's tables over from the database of a game, so it reads the tables of both
    // sides. GameDatabaseImportTests pin what it does.
    internal const string ImportFile = "DirectoryService/Database/GameDatabaseImport.cs";

    // R4: frozen migration history. Its SQL may touch any table and is pinned by
    // MigrationHistoryTests instead.
    private static readonly IReadOnlySet<string> FrozenFiles = new HashSet<string>(StringComparer.Ordinal)
    {
        "GameService/Database/Migrations/LegacyBaselineMigrations.cs",
        // The directory's tables from when GameService held them.
        "GameService/Database/Migrations/AccountCharacterMigration.cs",
        "GameService/Database/Migrations/AccountNoteMigration.cs",
        "GameService/Database/Migrations/AccountPlayMigration.cs",
        "GameService/Database/Migrations/AccountSessionRetentionIndexMigration.cs",
        "GameService/Database/Migrations/CharacterBirthMigration.cs",
        "GameService/Database/Migrations/CharacterMoveConfirmationMigration.cs",
        "GameService/Database/Migrations/ChatMuteMigration.cs",
        "GameService/Database/Migrations/DirectoryMovedOutMigration.cs",
        "GameService/Database/Migrations/OpeningCheckMigration.cs",
        "GameService/Database/Migrations/ShardGroupReportMigration.cs",
        "GameService.Items/Persistence/ItemPersistenceFoundationMigration.cs",
        "GameService.Items/Persistence/PlayerCorpsePersistenceMigration.cs",
        "GameService.Items/Persistence/PlayerDeathCarryOverflowMigration.cs",
        "GameService.Items/Persistence/ItemOperationsHardeningMigration.cs",
        // Their triggers crossed the directory seam until its tables moved out.
        "GameService.Characters/Persistence/CharacterDirectoryEntryMigration.cs",
        "GameService.Placement/Persistence/EndedLoginTicketMigration.cs",
        "GameService.Placement/Persistence/DevelopmentWorldIdentityMigration.cs",
        "GameService.Placement/Persistence/WorkerSelectedWorldBindingMigration.cs",
        "GameService.Items/Persistence/ReleaseRetryableOperationClaimsMigration.cs",
        "GameService.Items/Persistence/EquippedItemLookupIndexMigration.cs",
        "GameService.Items/Persistence/SecureContainerRemovalMigration.cs",
        "GameService.Items/Persistence/CloakEquipmentRemovalMigration.cs",
        "GameService.Items/Persistence/PermanentInventoryExpansionMigration.cs",
        "GameService.Items/Persistence/PermanentInventoryReductionMigration.cs",
        "GameService.Items/Persistence/CharacterItemStateBackfillMigration.cs",
        "GameService.Items/Persistence/IronSwordOffHandMigration.cs"
    };

    [Fact]
    public void ModulesOnlyTouchForeignTablesThroughOwnerContracts()
    {
        var found = FindForeignAccess()
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            found.Length == 0,
            "Foreign table access must go through the owner module's contract or SQL fragment:"
            + Environment.NewLine + string.Join(Environment.NewLine, found));
    }

    [Fact]
    public void EveryScannedTableHasAnOwner()
    {
        var unknown = GameServiceSourceMap.LoadSourceFiles()
            .Where(file => !FrozenFiles.Contains(file.RelativePath))
            .SelectMany(file => TableReferencePattern().Matches(file.Text)
                .Select(match => match.Groups["table"].Value))
            .Where(table => table.Contains('_', StringComparison.Ordinal)
                && !TableOwners.ContainsKey(table)
                && !NonTableIdentifiers.Contains(table))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.True(
            unknown.Length == 0,
            "Add these tables to the ownership map: " + string.Join(", ", unknown));
    }

    [Fact]
    public void ExemptFilesExist()
    {
        var files = GameServiceSourceMap.LoadSourceFiles()
            .Select(file => file.RelativePath)
            .ToHashSet(StringComparer.Ordinal);

        Assert.All(FrozenFiles.Append(ImportFile), file => Assert.Contains(file, files));
    }

    private static HashSet<string> FindForeignAccess()
    {
        return GameServiceSourceMap.LoadSourceFiles()
            .Where(file => !FrozenFiles.Contains(file.RelativePath) && file.RelativePath != ImportFile)
            .SelectMany(file => TableReferencePattern().Matches(file.Text)
                .Select(match => match.Groups["table"].Value)
                .Where(table => TableOwners.TryGetValue(table, out var owner)
                    && !string.Equals(owner, file.Module, StringComparison.Ordinal))
                .Select(table => $"{file.RelativePath} -> {table}"))
            .ToHashSet(StringComparer.Ordinal);
    }

    // Common table expressions, set-returning functions, and system catalogs that follow
    // from, join, into, or update but are not tables of a module.
    private static readonly IReadOnlySet<string> NonTableIdentifiers = new HashSet<string>(StringComparer.Ordinal)
    {
        "account_facts_revisions",
        "carried_containers",
        "container_claim",
        "container_place",
        "definition_change",
        "ended_session",
        "extended_session",
        "found_session",
        "generate_series",
        "item_change",
        "item_place",
        "jsonb_populate_recordset",
        "locked_session",
        "marked_session",
        "missing_session",
        "noted_account",
        "pg_attribute",
        "pg_index",
        "pg_stat_activity",
        "recalculated",
        "refreshed_session",
        "released_session",
        "settled_session"
    };

    [GeneratedRegex(@"\b(?:from|join|into|update)\s+(?<table>[a-z][a-z0-9_]*)\b")]
    private static partial Regex TableReferencePattern();
}
