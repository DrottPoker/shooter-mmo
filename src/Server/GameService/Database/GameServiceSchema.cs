using Mmorpg.GameService.Platform.Database;
using Mmorpg.GameService.Platform.Modules;

namespace Mmorpg.GameService.Database;

// The complete migration list: the host's migrations and every module's own, merged
// by ordinal id. That reproduces the original application order exactly.
public sealed class GameServiceSchema
{
    // Every migration that has shipped, in application order. A new migration must sort
    // after the last one; append its id here and its SQL hash to MigrationHistoryTests.
    internal static readonly IReadOnlyList<string> FrozenHistory =
    [
        "202607071600_auth_character_world_join",
        "202607101200_character_world_sessions",
        "202607121200_session_ticket_ownership",
        "202607121500_world_session_ownership",
        "202607131000_world_registry_heartbeat",
        "202607131900_single_active_account_session",
        "202607132100_world_runtime_registration",
        "202607141200_simulation_topology",
        "202607141300_single_active_account_simulation_session",
        "202607151200_item_persistence_foundation",
        "202607171200_player_corpse_persistence",
        "202607171210_player_death_carry_overflow",
        "202607181800_item_operations_hardening",
        "202607182100_development_world_identity",
        "202607191200_worker_selected_world_binding",
        "202610141800_release_retryable_operation_claims",
        "202610151000_equipped_item_lookup_index",
        "202610171200_item_catalog_alignment",
        "202610181200_character_level",
        "202610181210_item_level_requirement",
        "202610181220_death_event_killer",
        "202610181230_worker_item_catalog_revision",
        "202610181240_character_currency_ledger",
        "202610181250_item_economy",
        "202610251200_character_appearance",
        "202610261800_live_mob_loot_grants",
        "202611011200_remove_secure_container",
        "202611021200_remove_cloak_equipment",
        "202611021300_expand_permanent_inventory",
        "202611021700_reduce_permanent_inventory",
        "202611041800_mob_corpse_ownership",
        "202611042200_quest_log",
        "202611050900_quest_reward_currency",
        "202611051200_worker_quest_catalog_revision",
        "202611051300_remove_placeholder_quest_items",
        "202611101200_corpse_source_character_name",
        "202611101300_item_catalog_names_removal",
        "202611121200_character_simulation_states",
        "202611131200_simulation_session_account_end",
        "202611141200_character_foreign_key_indexes",
        "202611141210_placement_foreign_key_indexes",
        "202611141220_item_foreign_keys_and_indexes",
        "202611141300_item_retention_indexes",
        "202611141310_placement_retention_indexes",
        "202611141320_account_session_retention_index",
        "202611141400_character_data_steps",
        "202611141410_item_data_steps",
        "202611141420_character_item_state_backfill",
        "202611171400_join_ticket_transport_key",
        "202611181200_simulation_session_generation",
        "202611281200_character_experience",
        "202612111200_iron_sword_off_hand",
        "202612131200_admin_grant_currency",
        "202612131300_character_ability_bars",
        "202612141200_character_action_bars",
        "202612151200_mob_kill_currency",
        "202612160900_account_chat_mute",
        "202612161500_social_access",
        "202612181200_worker_ability_catalog_revision",
        "202612181800_join_ticket_protocol",
        "202612231200_worker_session_lease",
        "202612240900_account_characters",
        "202612240910_character_directory_entries",
        "202612240920_simulation_accounts",
        "202612240930_item_operation_actor_account",
        "202612240940_ended_login_tickets",
        "202612250900_account_notes",
        "202612250910_simulation_ended_logins",
        "202612251000_account_plays",
        "202612251005_join_ticket_plays",
        "202612251010_simulation_plays",
        "202612251100_character_births",
        "202612251110_character_homes",
        "202612251120_play_reservations",
        "202612251200_item_ends",
        "202612251300_character_departures",
        "202612251305_currency_transfer_kinds",
        "202612251310_character_move_confirmations",
        "202612251320_open_play_characters",
        "202612251400_opening_checks",
        "202612251410_set_aside_departures",
        "202612251420_set_aside_items",
        "202612251421_moved_item_index",
        "202612251422_moved_item_end_index",
        "202612251500_shard_group_reports",
        "202612251510_play_logins",
        "202612251511_play_login_index"
    ];

    private GameServiceSchema(IReadOnlyList<DatabaseMigration> migrations)
    {
        Migrations = migrations;
    }

    public IReadOnlyList<DatabaseMigration> Migrations { get; }

    public static GameServiceSchema Create(
        IEnumerable<DatabaseMigration> hostMigrations,
        IEnumerable<IGameServiceModule> modules)
    {
        ArgumentNullException.ThrowIfNull(hostMigrations);
        ArgumentNullException.ThrowIfNull(modules);

        var migrations = hostMigrations
            .Concat(modules.SelectMany(module => module.Migrations))
            .OrderBy(migration => migration.Id, StringComparer.Ordinal)
            .ToArray();
        Validate(migrations);
        return new GameServiceSchema(migrations);
    }

    private static void Validate(IReadOnlyList<DatabaseMigration> migrations)
    {
        var errors = migrations
            .GroupBy(migration => migration.Id, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => $"- Migration id {group.Key} is defined more than once.")
            .ToList();

        // A sorted list that starts with the frozen history also places every newer id
        // after the last shipped migration.
        for (var index = 0; index < FrozenHistory.Count; index++)
        {
            if (index >= migrations.Count
                || !string.Equals(migrations[index].Id, FrozenHistory[index], StringComparison.Ordinal))
            {
                errors.Add(
                    $"- Migration {index + 1} must be {FrozenHistory[index]}, the shipped history cannot change.");
                break;
            }
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException(
                "GameService migration history is invalid:" + Environment.NewLine
                + string.Join(Environment.NewLine, errors));
        }
    }
}
