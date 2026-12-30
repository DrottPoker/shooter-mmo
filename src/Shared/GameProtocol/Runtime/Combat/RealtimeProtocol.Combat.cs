namespace Mmorpg.GameProtocol
{
    // Cross-field rules of the Combat family, its intent error codes, and the health rule of
    // its combatant state. The schema in Schema~ describes the messages, and the generator
    // writes their models and codecs.
    public static partial class RealtimeProtocol
    {
        // Each event kind carries only its own fields. A cancelled attack or ability ended before
        // its release and names no tick. Only a Melee attack is made with the off hand, and a hit,
        // a death, and an ability name the main hand. Only a hit has an outcome: a dodged hit
        // deals nothing and is neither critical nor blocked, and any other hit deals at least 1.
        // Only an ability event names an ability, and its target is the caster itself when the
        // ability lands on the caster; the damage it deals comes in Hit events and its healing in
        // Healed events. A heal names its healer, restores at least 0, leaves at least 1 health,
        // and is never critical, blocked, or dodged.
        private static bool SatisfiesRules(RealtimeCombatEvent value)
        {
            var hasOutcome = value.Critical || value.Blocked || value.Dodged;
            var isAbility = value.Kind == RealtimeCombatEventKind.AbilityStarted
                || value.Kind == RealtimeCombatEventKind.AbilityReleased
                || value.Kind == RealtimeCombatEventKind.AbilityCancelled;
            if (isAbility == (value.AbilityId.Length == 0)
                || (isAbility && string.IsNullOrWhiteSpace(value.AbilityId)))
            {
                return false;
            }

            switch (value.Kind)
            {
                case RealtimeCombatEventKind.AbilityStarted:
                case RealtimeCombatEventKind.AbilityReleased:
                case RealtimeCombatEventKind.AbilityCancelled:
                    return value.SourceEntityId != 0
                        && value.TargetEntityId != 0
                        && (value.Kind != RealtimeCombatEventKind.AbilityCancelled || value.Tick == 0)
                        && value.Damage == 0
                        && value.DamageType == RealtimeCombatDamageType.Normal
                        && value.HealthAfter == 0
                        && value.AttackHand == RealtimeCombatAttackHand.MainHand
                        && !hasOutcome;
                case RealtimeCombatEventKind.AttackStarted:
                case RealtimeCombatEventKind.AttackReleased:
                case RealtimeCombatEventKind.AttackCancelled:
                    return value.SourceEntityId != 0
                        && value.SourceEntityId != value.TargetEntityId
                        && (value.Kind != RealtimeCombatEventKind.AttackCancelled || value.Tick == 0)
                        && value.Damage == 0
                        && value.DamageType == RealtimeCombatDamageType.Normal
                        && value.HealthAfter == 0
                        && (value.AttackHand == RealtimeCombatAttackHand.MainHand
                            || value.AttackStyle == RealtimeCombatAttackStyle.Melee)
                        && !hasOutcome;
                case RealtimeCombatEventKind.Hit:
                    return value.Tick == 0
                        && value.AttackStyle == RealtimeCombatAttackStyle.Melee
                        && value.AttackHand == RealtimeCombatAttackHand.MainHand
                        && (value.Dodged
                            ? value.Damage == 0 && !value.Critical && !value.Blocked
                            : value.Damage >= 1);
                case RealtimeCombatEventKind.Healed:
                    return value.SourceEntityId != 0
                        && value.Tick == 0
                        && value.DamageType == RealtimeCombatDamageType.Normal
                        && value.HealthAfter >= 1
                        && value.AttackStyle == RealtimeCombatAttackStyle.Melee
                        && value.AttackHand == RealtimeCombatAttackHand.MainHand
                        && !hasOutcome;
                case RealtimeCombatEventKind.Died:
                    return value.Tick == 0
                        && value.Damage == 0
                        && value.DamageType == RealtimeCombatDamageType.Normal
                        && value.HealthAfter == 0
                        && value.AttackStyle == RealtimeCombatAttackStyle.Melee
                        && value.AttackHand == RealtimeCombatAttackHand.MainHand
                        && !hasOutcome;
                default:
                    return false;
            }
        }

        // A dead combatant has no health, no target, and no regeneration, and nobody targets or
        // tags itself. Without a regeneration amount there is no regeneration tick.
        private static bool SatisfiesRules(RealtimeCombatantState value)
        {
            return value.Health <= value.MaximumHealth
                && (!value.FallsForward || value.LifeState == RealtimeCombatLifeState.Dead)
                && (value.LifeState != RealtimeCombatLifeState.Dead
                    || (value.Health == 0
                        && value.TargetEntityId == 0
                        && value.HealthRegenerationAmount == 0))
                && value.TargetEntityId != value.EntityId
                && value.TaggedByEntityId != value.EntityId
                && (value.HealthRegenerationAmount != 0 || value.HealthRegenerationTick == 0);
        }

        // A character is never evading; while dead it waits for its respawn tick.
        private static bool SatisfiesRules(RealtimeOwnerCombatState value)
        {
            if (value.Health > value.MaximumHealth
                || value.Mana > value.MaximumMana
                || value.LifeState == RealtimeCombatLifeState.Evading)
            {
                return false;
            }

            if (value.LifeState == RealtimeCombatLifeState.Dead)
            {
                return value.Health == 0
                    && value.TargetEntityId == 0
                    && value.AttackStatus == RealtimeCombatAttackStatus.Dead;
            }

            return value.RespawnTick == 0
                && !value.FallsForward
                && value.AttackStatus != RealtimeCombatAttackStatus.Dead
                && (value.TargetEntityId != 0
                    || value.AttackStatus == RealtimeCombatAttackStatus.Idle)
                && (value.AmmunitionItemInstanceId != System.Guid.Empty
                    || value.AmmunitionQuantity == 0);
        }

        // Each running cooldown names a different ability, in the ordinal order of the ids, and
        // each running consumable cooldown a different group, in the ordinal order of the groups.
        private static bool SatisfiesRules(RealtimeOwnerAbilityState value)
        {
            for (var index = 1; index < value.Cooldowns.Length; index++)
            {
                if (string.CompareOrdinal(value.Cooldowns[index - 1].AbilityId, value.Cooldowns[index].AbilityId) >= 0)
                {
                    return false;
                }
            }

            for (var index = 1; index < value.ConsumableCooldowns.Length; index++)
            {
                if (string.CompareOrdinal(value.ConsumableCooldowns[index - 1].Group, value.ConsumableCooldowns[index].Group) >= 0)
                {
                    return false;
                }
            }

            return true;
        }

        // Whether the state is valid and its packet fits the packet size, which long ability ids
        // can pass before the cooldown count reaches its limit.
        public static bool CanEncodeOwnerAbilityState(RealtimeOwnerAbilityState state)
        {
            return IsValidOwnerAbilityState(state)
                && HeaderSize + SizeOfOwnerAbilityState(state) <= MaximumPacketSize;
        }

        // Whether the intent is valid and its packet fits the packet size, which ten long ability
        // ids can pass.
        public static bool CanEncodeAbilityBarIntent(RealtimeAbilityBarIntent intent)
        {
            return IsValidAbilityBarIntent(intent)
                && HeaderSize + SizeOfAbilityBarIntent(intent) <= MaximumPacketSize;
        }

        // Whether the bar is valid and its packet fits the packet size, which ten long ability ids
        // can pass.
        public static bool CanEncodeOwnerAbilityBar(RealtimeOwnerAbilityBar bar)
        {
            return IsValidOwnerAbilityBar(bar)
                && HeaderSize + SizeOfOwnerAbilityBar(bar) <= MaximumPacketSize;
        }

        // Whether the intent is valid and its packet fits the packet size, which ten long item ids
        // can pass.
        public static bool CanEncodeActionBarIntent(RealtimeActionBarIntent intent)
        {
            return IsValidActionBarIntent(intent)
                && HeaderSize + SizeOfActionBarIntent(intent) <= MaximumPacketSize;
        }

        // Whether the bar is valid and its packet fits the packet size, which ten long item ids can
        // pass.
        public static bool CanEncodeOwnerActionBar(RealtimeOwnerActionBar bar)
        {
            return IsValidOwnerActionBar(bar)
                && HeaderSize + SizeOfOwnerActionBar(bar) <= MaximumPacketSize;
        }

        // The bytes that one event adds to a combat event batch, so the worker can split the
        // events of a tick into batches that each fit one packet.
        public static int CombatEventBatchEntrySize(RealtimeCombatEvent value)
        {
            if (value == null)
            {
                throw new System.ArgumentNullException(nameof(value));
            }

            return SizeOfCombatEvent(value);
        }
    }

    // The health that a combatant state describes at a server tick. The worker sends a new
    // state only when something other than the regeneration changes, and every receiver
    // follows the regeneration between states with this one rule.
    public static class RealtimeCombatHealth
    {
        // The state's health plus its regeneration amount for every step whose tick the server
        // tick reached, one step every tickRateHz ticks from HealthRegenerationTick, at most the
        // maximum health. The state's own health when it regenerates nothing, the combatant is
        // not alive, or the tick rate is unknown. Ticks wrap, so a step tick up to half the tick
        // range behind the server tick counts as reached.
        public static int At(RealtimeCombatantState state, uint serverTick, int tickRateHz)
        {
            if (state == null)
            {
                throw new System.ArgumentNullException(nameof(state));
            }

            if (state.HealthRegenerationAmount <= 0
                || state.LifeState != RealtimeCombatLifeState.Alive
                || tickRateHz <= 0
                || state.Health >= state.MaximumHealth)
            {
                return state.Health;
            }

            var ticksSinceFirstStep = unchecked((int)(serverTick - state.HealthRegenerationTick));
            if (ticksSinceFirstStep < 0)
            {
                return state.Health;
            }

            var steps = ((long)ticksSinceFirstStep / tickRateHz) + 1;
            var health = state.Health + (steps * state.HealthRegenerationAmount);
            return health >= state.MaximumHealth ? state.MaximumHealth : (int)health;
        }
    }

    // The stable error codes of combat intents. Conditions that change every tick are
    // attack statuses, not errors.
    public static class RealtimeCombatErrorCodes
    {
        public const string TargetNotFound = "combat_target_not_found";
        public const string TargetNotAttackable = "combat_target_not_attackable";
        public const string TargetDead = "combat_target_dead";
        public const string TargetSelf = "combat_target_self";
        public const string PlayerVersusPlayerDisabled = "combat_player_versus_player_disabled";
        public const string CharacterDead = "combat_character_dead";
        public const string IntentInvalid = "combat_intent_invalid";
    }

    // The stable error codes of ability intents. A bad target answers with the target codes of
    // RealtimeCombatErrorCodes, and a dead caster with its CharacterDead.
    public static class RealtimeAbilityErrorCodes
    {
        public const string Unknown = "ability_unknown";
        public const string NotAvailable = "ability_not_available";
        public const string OnCooldown = "ability_on_cooldown";
        public const string GlobalCooldown = "ability_global_cooldown";
        public const string WeaponRequired = "ability_weapon_required";
        public const string AmmunitionMissing = "ability_ammunition_missing";
        public const string NotEnoughMana = "ability_not_enough_mana";
        public const string TargetRequired = "ability_target_required";
        public const string OutOfRange = "ability_out_of_range";
        public const string LineOfSightBlocked = "ability_line_of_sight_blocked";
        public const string Moving = "ability_moving";
        public const string EquipmentLockout = "ability_equipment_lockout";
        public const string NotOnBar = "ability_not_on_bar";
        public const string Casting = "ability_casting";

        // The use waited for the global cooldown, or for its phase, when a newer use or another
        // order of the player took its place. The player asked for that, so a client says nothing.
        public const string Replaced = "ability_replaced";
    }

    // The stable error codes that refuse the use of a consumable item. A use is an item operation,
    // so they come in its item operation result.
    public static class RealtimeConsumableErrorCodes
    {
        public const string Unknown = "consumable_unknown";
        public const string OnCooldown = "consumable_on_cooldown";
        public const string Busy = "consumable_busy";
        public const string NoEffect = "consumable_no_effect";

        // GameService found no carried item of the definition to spend.
        public const string NotCarried = "item_not_carried";
    }

    // The stable error codes of ability bar intents.
    public static class RealtimeAbilityBarErrorCodes
    {
        public const string Invalid = "ability_bar_invalid";
        public const string Unavailable = "ability_bar_unavailable";
        public const string Busy = "ability_bar_busy";
        public const string RateLimited = "ability_bar_rate_limited";
    }

    // The stable error codes of action bar intents, with the meanings of the ability bar's codes:
    // an item on the bar that is not a consumable is Invalid.
    public static class RealtimeActionBarErrorCodes
    {
        public const string Invalid = "action_bar_invalid";
        public const string Unavailable = "action_bar_unavailable";
        public const string Busy = "action_bar_busy";
        public const string RateLimited = "action_bar_rate_limited";
    }
}
