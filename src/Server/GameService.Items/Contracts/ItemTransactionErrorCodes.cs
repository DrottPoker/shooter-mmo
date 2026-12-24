using Mmorpg.GameService.Accounts.Contracts;
using Mmorpg.GameService.Placement.Contracts;

namespace Mmorpg.GameService.Items.Contracts;

// The error codes of item transactions. Their values are client and worker protocol. The
// modules above Items add the codes of their own commands.
public static class ItemTransactionErrorCodes
{
    public const string AuthorityRequired = "item_authority_required";
    public const string CharacterMoved = GroupMoveCodes.Moved;
    public const string ItemNotFound = "item_not_found";
    public const string ItemNotOwned = "item_not_owned";
    public const string ItemStateConflict = "item_state_conflict";
    public const string ItemOperationConflict = "item_operation_conflict";
    public const string ItemOperationIdInvalid = "item_operation_id_invalid";
    public const string ItemTransactionTimeout = "item_transaction_timeout";
    public const string ItemCommandPayloadTooLarge = "item_command_payload_too_large";
    public const string OfflineAccessRequired = "item_offline_access_required";
    public const string ItemSlotOccupied = "item_slot_occupied";
    public const string ItemSlotIncompatible = "item_slot_incompatible";
    public const string ItemStackIncompatible = "item_stack_incompatible";
    public const string ItemStackLimitExceeded = "item_stack_limit_exceeded";
    public const string ItemPolicyRestricted = "item_policy_restricted";
    public const string ItemPolicyNotFound = "item_policy_not_found";
    public const string QuestGrantInvalid = "quest_grant_invalid";
    public const string QuestItemNotNeeded = "quest_item_not_needed";
    public const string CurrencyInsufficient = "currency_insufficient";
    public const string CurrencyLimitExceeded = "currency_limit_exceeded";
    public const string VendorUnavailable = "vendor_unavailable";
    public const string InventoryFull = "inventory_full";
    public const string ItemDestroyForbidden = "item_destroy_forbidden";
    public const string BagNotEmpty = "bag_not_empty";
    public const string BagStateChanged = "bag_state_changed";
    public const string CarryWeightLimitExceeded = "carry_weight_limit_exceeded";
    public const string EquipmentSlotOccupied = "equipment_slot_occupied";
    public const string EquipmentSlotIncompatible = "equipment_slot_incompatible";
    public const string EquipmentSlotBlocked = "equipment_slot_blocked";
    public const string EquipmentLevelRequirementNotMet = "equipment_level_requirement_not_met";
    public const string AmmunitionNotEquipped = "ammunition_not_equipped";
    public const string ItemNotCarried = "item_not_carried";
    public const string BankAccessRequired = "bank_access_required";
    public const string RecoveryAccessRequired = "recovery_access_required";
    public const string RecoveryDeliveryNotFound = "recovery_delivery_not_found";
    public const string RecoveryDeliveryNotExpired = "recovery_delivery_not_expired";
    public const string DeathEventConflict = "death_event_conflict";
    public const string MobCorpseInvalid = "mob_corpse_invalid";
    public const string MobCorpseEmpty = "mob_corpse_empty";
    public const string MobLootGrantInvalid = "mob_loot_grant_invalid";
    public const string CorpseNotFound = "corpse_not_found";
    public const string CorpseNotExpired = "corpse_not_expired";
    public const string CorpseStateChanged = "corpse_state_changed";
    public const string CorpseExpired = "corpse_expired";
    public const string CorpseInvalidated = "corpse_invalidated";
    public const string CorpseNotLootable = "corpse_not_lootable";
    public const string CorpseWholeItemsOnly = "corpse_whole_items_only";
    public const string ItemAlreadyLooted = "item_already_looted";
    public const string ItemQuantityChanged = "item_quantity_changed";
    public const string WrongSimulationWorker = "wrong_simulation_worker";
    public const string WorkerRuntimeChanged = "worker_runtime_changed";
    public const string SimulationSessionInvalid = "simulation_session_invalid";

    // A client's operation on a session whose account session a new login replaced or that
    // otherwise ended; the session goes on for the character's body.
    public const string AccountSessionReplaced = SimulationAccountSessionEndCodes.Replaced;
    public const string AccountSessionEnded = SimulationAccountSessionEndCodes.Ended;
    public const string SimulationOperationInvalid = "item_simulation_operation_invalid";
}
