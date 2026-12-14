#nullable disable
using System.Linq;
using Mmorpg.GameProtocol;

namespace Mmorpg.SharedTests
{
    // Ability intents, their results, the owner's ability cooldowns, the ability events of a
    // combat event batch, and the owner's ability bar and action bar with the intents that change
    // them.
    public static partial class RealtimeProtocolGolden
    {
        private const string HeavyStrike = "ability.heavy_strike";
        private const string FireBolt = "ability.fire_bolt";
        private const string Mend = "ability.mend";
        private const string HealingPotion = "potion.minor_healing";
        private const string ManaPotion = "potion.minor_mana";

        private static void RegisterAbilities(Registry r)
        {
            RegisterAbilityVectors(r);
            RegisterAbilityIntentCases(r);
            RegisterOwnerAbilityStateCases(r);
            RegisterAbilityEventCases(r);
            RegisterAbilityBarCases(r);
            RegisterActionBarCases(r);
        }

        private static void RegisterAbilityVectors(Registry r)
        {
            const RealtimeMessageType intent = RealtimeMessageType.AbilityIntent;
            const RealtimeMessageType result = RealtimeMessageType.AbilityIntentResult;
            const RealtimeMessageType state = RealtimeMessageType.OwnerAbilityState;
            const RealtimeMessageType events = RealtimeMessageType.CombatEventBatch;

            r.Vector(
                "Combat/AbilityIntent/on a target",
                intent,
                () => RealtimeProtocol.EncodeAbilityIntent(new RealtimeAbilityIntent(G(1), HeavyStrike, CombatTargetEntityId)));
            r.Vector(
                "Combat/AbilityIntent/without a target",
                intent,
                () => RealtimeProtocol.EncodeAbilityIntent(new RealtimeAbilityIntent(G(1), "ability.mend", 0)));
            r.Vector(
                "Combat/AbilityIntentResult/used",
                result,
                () => RealtimeProtocol.EncodeAbilityIntentResult(new RealtimeAbilityIntentResult(G(1), HeavyStrike, true, null)));
            r.Vector(
                "Combat/AbilityIntentResult/rejected",
                result,
                () => RealtimeProtocol.EncodeAbilityIntentResult(new RealtimeAbilityIntentResult(
                    G(1),
                    HeavyStrike,
                    false,
                    new RealtimeError(RealtimeAbilityErrorCodes.OnCooldown, "Förmågan vilar ännu ✓"))));
            r.Vector(
                "Combat/OwnerAbilityState/cooldowns",
                state,
                () => RealtimeProtocol.EncodeOwnerAbilityState(new RealtimeOwnerAbilityState(
                    0x01020304,
                    0x01020331,
                    new[]
                    {
                        new RealtimeAbilityCooldown(FireBolt, 0x010203f4),
                        new RealtimeAbilityCooldown(HeavyStrike, 0x01020468)
                    },
                    new RealtimeConsumableCooldown[0])));
            r.Vector(
                "Combat/OwnerAbilityState/none",
                state,
                () => RealtimeProtocol.EncodeOwnerAbilityState(new RealtimeOwnerAbilityState(
                    uint.MaxValue,
                    0,
                    new RealtimeAbilityCooldown[0],
                    new RealtimeConsumableCooldown[0])));
            r.Vector(
                "Combat/OwnerAbilityState/consumable cooldowns",
                state,
                () => RealtimeProtocol.EncodeOwnerAbilityState(new RealtimeOwnerAbilityState(
                    0x01020304,
                    0,
                    new[] { new RealtimeAbilityCooldown(HeavyStrike, 0x01020468) },
                    new[]
                    {
                        new RealtimeConsumableCooldown("elixir", 0x01020400),
                        new RealtimeConsumableCooldown("potion", 0x01021234)
                    })));
            r.Vector(
                "Combat/CombatEventBatch/ability release and hit",
                events,
                () => RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                    0x01020304,
                    new[]
                    {
                        AbilityModel(RealtimeCombatEventKind.AbilityReleased, 0x01020304),
                        HitModel(damage: 31, healthAfter: 19)
                    })));
            r.Vector(
                "Combat/CombatEventBatch/ability release and heal",
                events,
                () => RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                    0x01020304,
                    new[]
                    {
                        AbilityModel(RealtimeCombatEventKind.AbilityReleased, 0x01020304, abilityId: Mend),
                        HealedModel(restored: 25, healthAfter: 44)
                    })));
            r.Vector(
                "Combat/CombatEventBatch/ability start and cancel",
                events,
                () => RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                    0x01020304,
                    new[]
                    {
                        AbilityModel(RealtimeCombatEventKind.AbilityStarted, 0x01020340, RealtimeCombatAttackStyle.Magic, FireBolt),
                        AbilityModel(RealtimeCombatEventKind.AbilityCancelled, 0, RealtimeCombatAttackStyle.Magic, FireBolt)
                    })));
        }

        private static void RegisterAbilityIntentCases(Registry r)
        {
            r.Accepts("Combat/AbilityIntent/baseline", AbilityIntentWire());
            r.Accepts("Combat/AbilityIntent/without a target", AbilityIntentWire(targetEntityId: 0));
            r.Accepts(
                "Combat/AbilityIntent/the longest ability id",
                AbilityIntentWire(abilityId: Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength)));
            r.Rejects("Combat/AbilityIntent/empty operation id", AbilityIntentWire(operationId: System.Guid.Empty));
            r.Rejects("Combat/AbilityIntent/empty ability id", AbilityIntentWire(abilityId: string.Empty));
            r.Rejects("Combat/AbilityIntent/blank ability id", AbilityIntentWire(abilityId: " "));
            r.Rejects(
                "Combat/AbilityIntent/ability id above its limit",
                AbilityIntentWire(abilityId: Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength + 1)));
            r.Rejects(
                "Combat/AbilityIntent/without a target field",
                Wire.Message(RealtimeMessageType.AbilityIntent).Guid(G(1)).Text(HeavyStrike));
            r.RejectsEncode(
                "Combat/AbilityIntent/empty operation id",
                () => RealtimeProtocol.EncodeAbilityIntent(new RealtimeAbilityIntent(System.Guid.Empty, HeavyStrike, 1)));
            r.RejectsEncode(
                "Combat/AbilityIntent/empty ability id",
                () => RealtimeProtocol.EncodeAbilityIntent(new RealtimeAbilityIntent(G(1), string.Empty, 1)));

            r.Accepts("Combat/AbilityIntentResult/used baseline", AbilityIntentResultWire());
            r.Accepts(
                "Combat/AbilityIntentResult/rejected baseline",
                AbilityIntentResultWire(succeeded: 0, error: ErrorFragment("ability_out_of_range", "The target is out of range.")));
            r.Rejects("Combat/AbilityIntentResult/empty operation id", AbilityIntentResultWire(operationId: System.Guid.Empty));
            r.Rejects("Combat/AbilityIntentResult/empty ability id", AbilityIntentResultWire(abilityId: string.Empty));
            r.Rejects("Combat/AbilityIntentResult/rejected without error", AbilityIntentResultWire(succeeded: 0));
            r.Rejects(
                "Combat/AbilityIntentResult/used with an error",
                AbilityIntentResultWire(error: ErrorFragment("ability_on_cooldown", "message")));
            r.Rejects(
                "Combat/AbilityIntentResult/blank error code",
                AbilityIntentResultWire(succeeded: 0, error: ErrorFragment(" ", "message")));
            r.RejectsEncode(
                "Combat/AbilityIntentResult/rejected without error",
                () => RealtimeProtocol.EncodeAbilityIntentResult(new RealtimeAbilityIntentResult(G(1), HeavyStrike, false, null)));
            r.RejectsEncode(
                "Combat/AbilityIntentResult/used with an error",
                () => RealtimeProtocol.EncodeAbilityIntentResult(new RealtimeAbilityIntentResult(
                    G(1),
                    HeavyStrike,
                    true,
                    new RealtimeError(RealtimeAbilityErrorCodes.OnCooldown, "message"))));
        }

        private static void RegisterOwnerAbilityStateCases(Registry r)
        {
            r.Accepts("Combat/OwnerAbilityState/baseline", OwnerAbilityStateWire((FireBolt, 0x010203f4), (HeavyStrike, 0x01020468)));
            r.Accepts("Combat/OwnerAbilityState/no cooldowns", OwnerAbilityStateWire());

            // Ended cooldowns are not listed, but a listed end tick is any tick: the state's own
            // tick, one it passed, or one after a wrap.
            r.Accepts("Combat/OwnerAbilityState/global cooldown at tick 0", OwnerAbilityStateWire(globalCooldownEndTick: 0));
            r.Accepts("Combat/OwnerAbilityState/end tick after a wrap", OwnerAbilityStateWire((HeavyStrike, 5)));
            r.Accepts(
                "Combat/OwnerAbilityState/the most cooldowns",
                OwnerAbilityStateWire(Enumerable.Range(0, RealtimeProtocolLimits.MaximumAbilityCooldowns)
                    .Select(index => ("a." + index.ToString("D2"), (uint)index))
                    .ToArray()));
            r.Rejects(
                "Combat/OwnerAbilityState/too many cooldowns",
                OwnerAbilityStateWire(Enumerable.Range(0, RealtimeProtocolLimits.MaximumAbilityCooldowns + 1)
                    .Select(index => ("a." + index.ToString("D2"), (uint)index))
                    .ToArray()));
            r.Rejects(
                "Combat/OwnerAbilityState/a duplicate ability",
                OwnerAbilityStateWire((HeavyStrike, 1), (HeavyStrike, 2)));
            r.Rejects(
                "Combat/OwnerAbilityState/out of ordinal order",
                OwnerAbilityStateWire((HeavyStrike, 1), (FireBolt, 2)));
            r.Rejects(
                "Combat/OwnerAbilityState/ordinal not culture order",
                OwnerAbilityStateWire(("ability.b", 1), ("ability.B", 2)));
            r.Rejects("Combat/OwnerAbilityState/an empty ability id", OwnerAbilityStateWire((string.Empty, 1)));
            r.Rejects("Combat/OwnerAbilityState/a blank ability id", OwnerAbilityStateWire((" ", 1)));
            r.Rejects(
                "Combat/OwnerAbilityState/an ability id above its limit",
                OwnerAbilityStateWire((Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength + 1), 1)));
            r.RejectsEncode(
                "Combat/OwnerAbilityState/out of ordinal order",
                () => RealtimeProtocol.EncodeOwnerAbilityState(new RealtimeOwnerAbilityState(
                    1,
                    0,
                    new[] { new RealtimeAbilityCooldown(HeavyStrike, 1), new RealtimeAbilityCooldown(FireBolt, 2) },
                    new RealtimeConsumableCooldown[0])));
            r.RejectsEncode(
                "Combat/OwnerAbilityState/a duplicate ability",
                () => RealtimeProtocol.EncodeOwnerAbilityState(new RealtimeOwnerAbilityState(
                    1,
                    0,
                    new[] { new RealtimeAbilityCooldown(HeavyStrike, 1), new RealtimeAbilityCooldown(HeavyStrike, 2) },
                    new RealtimeConsumableCooldown[0])));
            r.RejectsEncode(
                "Combat/OwnerAbilityState/too many cooldowns",
                () => RealtimeProtocol.EncodeOwnerAbilityState(new RealtimeOwnerAbilityState(
                    1,
                    0,
                    Enumerable.Range(0, RealtimeProtocolLimits.MaximumAbilityCooldowns + 1)
                        .Select(index => new RealtimeAbilityCooldown("a." + index.ToString("D2"), 1))
                        .ToArray(),
                    new RealtimeConsumableCooldown[0])));
            r.RejectsOversize(
                "Combat/OwnerAbilityState/cooldowns above the packet size",
                () => RealtimeProtocol.EncodeOwnerAbilityState(new RealtimeOwnerAbilityState(
                    1,
                    0,
                    Enumerable.Range(0, RealtimeProtocolLimits.MaximumAbilityCooldowns)
                        .Select(index => new RealtimeAbilityCooldown(
                            index.ToString("D2") + Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength - 2),
                            1))
                        .ToArray(),
                    new RealtimeConsumableCooldown[0])));

            // The running consumable cooldown groups follow the ability cooldowns, each group once
            // in the ordinal order of the groups.
            r.Accepts("Combat/OwnerAbilityState/consumable baseline", ConsumableStateWire(("elixir", 1), ("potion", 2)));
            r.Accepts(
                "Combat/OwnerAbilityState/the most consumable cooldowns",
                ConsumableStateWire(Enumerable.Range(0, RealtimeProtocolLimits.MaximumConsumableCooldowns)
                    .Select(index => ("g" + index.ToString("D2"), (uint)index))
                    .ToArray()));
            r.Accepts(
                "Combat/OwnerAbilityState/the longest cooldown group",
                ConsumableStateWire((Repeat("g", RealtimeProtocolLimits.MaximumCooldownGroupLength), 1)));
            r.Rejects(
                "Combat/OwnerAbilityState/too many consumable cooldowns",
                ConsumableStateWire(Enumerable.Range(0, RealtimeProtocolLimits.MaximumConsumableCooldowns + 1)
                    .Select(index => ("g" + index.ToString("D2"), (uint)index))
                    .ToArray()));
            r.Rejects("Combat/OwnerAbilityState/a duplicate cooldown group", ConsumableStateWire(("potion", 1), ("potion", 2)));
            r.Rejects("Combat/OwnerAbilityState/cooldown groups out of order", ConsumableStateWire(("potion", 1), ("elixir", 2)));
            r.Rejects("Combat/OwnerAbilityState/an empty cooldown group", ConsumableStateWire((string.Empty, 1)));
            r.Rejects("Combat/OwnerAbilityState/a blank cooldown group", ConsumableStateWire((" ", 1)));
            r.Rejects(
                "Combat/OwnerAbilityState/a cooldown group above its limit",
                ConsumableStateWire((Repeat("g", RealtimeProtocolLimits.MaximumCooldownGroupLength + 1), 1)));
            r.Rejects(
                "Combat/OwnerAbilityState/without the consumable cooldown count",
                Wire.Message(RealtimeMessageType.OwnerAbilityState).U32(0x01020304).U32(0).U8(0));
            r.RejectsEncode(
                "Combat/OwnerAbilityState/cooldown groups out of ordinal order",
                () => RealtimeProtocol.EncodeOwnerAbilityState(new RealtimeOwnerAbilityState(
                    1,
                    0,
                    new RealtimeAbilityCooldown[0],
                    new[] { new RealtimeConsumableCooldown("potion", 1), new RealtimeConsumableCooldown("elixir", 2) })));
        }

        private static void RegisterAbilityEventCases(Registry r)
        {
            r.Accepts("Combat/CombatEventBatch/ability started", CombatEventBatchWire(AbilityEventWire(6, tick: 0x01020340)));
            r.Accepts("Combat/CombatEventBatch/ability released", CombatEventBatchWire(AbilityEventWire(7, tick: 0x01020304)));
            r.Accepts("Combat/CombatEventBatch/ability cancelled", CombatEventBatchWire(AbilityEventWire(8)));
            r.Accepts(
                "Combat/CombatEventBatch/ability on the caster itself",
                CombatEventBatchWire(AbilityEventWire(7, target: CombatAttackerEntityId, tick: 0x01020304)));
            r.Accepts(
                "Combat/CombatEventBatch/magic ability started",
                CombatEventBatchWire(AbilityEventWire(6, tick: 0x01020340, attackStyle: 3, abilityId: FireBolt)));
            r.Accepts(
                "Combat/CombatEventBatch/ability release and hit",
                CombatEventBatchWire(AbilityEventWire(7, tick: 0x01020304), HitWire()));
            r.Accepts(
                "Combat/CombatEventBatch/the longest ability id",
                CombatEventBatchWire(AbilityEventWire(7, abilityId: Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength))));
            // No ability is written as absent, never as present and empty.
            r.Rejects(
                "Combat/CombatEventBatch/a present empty ability id",
                CombatEventBatchWire(HitWire(), CombatEventWire(3, abilityId: string.Empty)));
            r.Rejects("Combat/CombatEventBatch/ability without an id", CombatEventBatchWire(CombatEventWire(7, tick: 1)));
            r.Rejects("Combat/CombatEventBatch/ability with an empty id", CombatEventBatchWire(AbilityEventWire(7, abilityId: string.Empty)));
            r.Rejects("Combat/CombatEventBatch/ability with a blank id", CombatEventBatchWire(AbilityEventWire(7, abilityId: " ")));
            r.Rejects(
                "Combat/CombatEventBatch/ability id above its limit",
                CombatEventBatchWire(AbilityEventWire(7, abilityId: Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength + 1))));
            r.Rejects(
                "Combat/CombatEventBatch/attack with an ability id",
                CombatEventBatchWire(CombatEventWire(1, tick: 1, abilityId: HeavyStrike)));
            r.Rejects("Combat/CombatEventBatch/hit with an ability id", CombatEventBatchWire(CombatEventWire(2, damage: 3, abilityId: HeavyStrike)));
            r.Rejects("Combat/CombatEventBatch/death with an ability id", CombatEventBatchWire(CombatEventWire(3, abilityId: HeavyStrike)));
            r.Rejects("Combat/CombatEventBatch/ability without a caster", CombatEventBatchWire(AbilityEventWire(7, source: 0)));
            r.Rejects("Combat/CombatEventBatch/ability without a target", CombatEventBatchWire(AbilityEventWire(7, target: 0)));
            r.Rejects("Combat/CombatEventBatch/ability cancel with a tick", CombatEventBatchWire(AbilityEventWire(8, tick: 1)));
            r.Rejects("Combat/CombatEventBatch/ability with damage", CombatEventBatchWire(AbilityEventWire(7, damage: 3)));
            r.Rejects("Combat/CombatEventBatch/ability with health after", CombatEventBatchWire(AbilityEventWire(7, healthAfter: 3)));
            r.Rejects("Combat/CombatEventBatch/ability with a damage type", CombatEventBatchWire(AbilityEventWire(7, damageType: 2)));
            r.Rejects("Combat/CombatEventBatch/ability with an outcome", CombatEventBatchWire(AbilityEventWire(7, outcome: 1)));
            r.Rejects("Combat/CombatEventBatch/off-hand ability", CombatEventBatchWire(AbilityEventWire(7, attackHand: 2)));
            r.Accepts("Combat/CombatEventBatch/heal", CombatEventBatchWire(HealedWire()));
            r.Accepts("Combat/CombatEventBatch/heal of the healer itself", CombatEventBatchWire(HealedWire(target: CombatAttackerEntityId)));
            r.Accepts("Combat/CombatEventBatch/heal on full health", CombatEventBatchWire(HealedWire(restored: 0)));
            r.Accepts("Combat/CombatEventBatch/heal to 1 health", CombatEventBatchWire(HealedWire(restored: 1, healthAfter: 1)));
            r.Accepts(
                "Combat/CombatEventBatch/ability release and heal",
                CombatEventBatchWire(AbilityEventWire(7, tick: 0x01020304, abilityId: Mend), HealedWire()));
            r.Rejects("Combat/CombatEventBatch/heal without a healer", CombatEventBatchWire(HealedWire(source: 0)));
            r.Rejects("Combat/CombatEventBatch/heal without a target", CombatEventBatchWire(HealedWire(target: 0)));
            r.Rejects("Combat/CombatEventBatch/heal with a tick", CombatEventBatchWire(HealedWire(tick: 1)));
            r.Rejects("Combat/CombatEventBatch/heal with a negative amount", CombatEventBatchWire(HealedWire(restored: -1)));
            r.Rejects("Combat/CombatEventBatch/heal with a damage type", CombatEventBatchWire(HealedWire(damageType: 2)));
            r.Rejects("Combat/CombatEventBatch/heal to no health", CombatEventBatchWire(HealedWire(healthAfter: 0)));
            r.Rejects("Combat/CombatEventBatch/heal with a combat style", CombatEventBatchWire(HealedWire(attackStyle: 3)));
            r.Rejects("Combat/CombatEventBatch/off-hand heal", CombatEventBatchWire(HealedWire(attackHand: 2)));
            r.Rejects("Combat/CombatEventBatch/critical heal", CombatEventBatchWire(HealedWire(outcome: 1)));
            r.Rejects("Combat/CombatEventBatch/blocked heal", CombatEventBatchWire(HealedWire(outcome: 2)));
            r.Rejects("Combat/CombatEventBatch/dodged heal", CombatEventBatchWire(HealedWire(outcome: 4)));
            r.Rejects("Combat/CombatEventBatch/heal with an ability id", CombatEventBatchWire(HealedWire(abilityId: Mend)));
            r.RejectsEncode(
                "Combat/CombatEventBatch/heal to no health",
                () => RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                    1,
                    new[] { HealedModel(restored: 0, healthAfter: 0) })));
            r.RejectsEncode(
                "Combat/CombatEventBatch/ability without an id",
                () => RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                    1,
                    new[] { AbilityModel(RealtimeCombatEventKind.AbilityReleased, 1, abilityId: string.Empty) })));
            r.RejectsEncode(
                "Combat/CombatEventBatch/attack with an ability id",
                () => RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                    1,
                    new[]
                    {
                        new RealtimeCombatEvent(
                            RealtimeCombatEventKind.AttackReleased,
                            CombatAttackerEntityId,
                            CombatTargetEntityId,
                            1,
                            0,
                            RealtimeCombatDamageType.Normal,
                            0,
                            RealtimeCombatAttackStyle.Melee,
                            RealtimeCombatAttackHand.MainHand,
                            false,
                            false,
                            false,
                            HeavyStrike)
                    })));
            r.RejectsOversize(
                "Combat/CombatEventBatch/ability events above the packet size",
                () => RealtimeProtocol.EncodeCombatEventBatch(new RealtimeCombatEventBatch(
                    1,
                    Enumerable.Range(0, RealtimeProtocolLimits.MaximumCombatEventsPerBatch)
                        .Select(_ => AbilityModel(
                            RealtimeCombatEventKind.AbilityReleased,
                            1,
                            abilityId: Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength)))
                        .ToArray())));
        }

        private static void RegisterAbilityBarCases(Registry r)
        {
            const RealtimeMessageType intent = RealtimeMessageType.AbilityBarIntent;
            const RealtimeMessageType result = RealtimeMessageType.AbilityBarIntentResult;
            const RealtimeMessageType bar = RealtimeMessageType.OwnerAbilityBar;

            r.Vector(
                "Combat/AbilityBarIntent/two abilities",
                intent,
                () => RealtimeProtocol.EncodeAbilityBarIntent(new RealtimeAbilityBarIntent(G(1), BarSlots(HeavyStrike, FireBolt))));
            r.Vector(
                "Combat/AbilityBarIntentResult/stored",
                result,
                () => RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(G(1), true, null)));
            r.Vector(
                "Combat/AbilityBarIntentResult/rejected",
                result,
                () => RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(
                    G(1),
                    false,
                    new RealtimeError(RealtimeAbilityBarErrorCodes.Busy, "Raden sparas ännu ✓"))));
            r.Vector(
                "Combat/OwnerAbilityBar/two abilities",
                bar,
                () => RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(BarSlots(HeavyStrike, FireBolt))));
            r.Vector(
                "Combat/OwnerAbilityBar/empty",
                bar,
                () => RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(BarSlots())));

            r.Accepts("Combat/AbilityBarIntent/baseline", AbilityBarIntentWire(BarSlots(HeavyStrike)));
            r.Accepts("Combat/AbilityBarIntent/empty bar", AbilityBarIntentWire(BarSlots()));
            r.Accepts("Combat/AbilityBarIntent/an ability twice", AbilityBarIntentWire(BarSlots(HeavyStrike, HeavyStrike)));
            r.Accepts(
                "Combat/AbilityBarIntent/the longest ability id",
                AbilityBarIntentWire(BarSlots(Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength))));
            r.Rejects("Combat/AbilityBarIntent/empty operation id", AbilityBarIntentWire(BarSlots(), System.Guid.Empty));
            r.Rejects("Combat/AbilityBarIntent/nine slots", AbilityBarIntentWire(BarSlots().Take(9).ToArray()));
            r.Rejects(
                "Combat/AbilityBarIntent/eleven slots",
                AbilityBarIntentWire(BarSlots().Concat(new[] { string.Empty }).ToArray()));
            r.Rejects(
                "Combat/AbilityBarIntent/an ability id above its limit",
                AbilityBarIntentWire(BarSlots(Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength + 1))));
            r.Rejects(
                "Combat/AbilityBarIntent/without slots",
                Wire.Message(RealtimeMessageType.AbilityBarIntent).Guid(G(1)));
            r.RejectsEncode(
                "Combat/AbilityBarIntent/empty operation id",
                () => RealtimeProtocol.EncodeAbilityBarIntent(new RealtimeAbilityBarIntent(System.Guid.Empty, BarSlots())));
            r.RejectsEncode(
                "Combat/AbilityBarIntent/nine slots",
                () => RealtimeProtocol.EncodeAbilityBarIntent(new RealtimeAbilityBarIntent(G(1), BarSlots().Take(9).ToArray())));
            r.RejectsEncode(
                "Combat/AbilityBarIntent/a null slot",
                () => RealtimeProtocol.EncodeAbilityBarIntent(new RealtimeAbilityBarIntent(G(1), new string[RealtimeProtocolLimits.AbilityBarSlotCount])));

            r.Accepts("Combat/AbilityBarIntentResult/stored baseline", AbilityBarIntentResultWire());
            r.Accepts(
                "Combat/AbilityBarIntentResult/rejected baseline",
                AbilityBarIntentResultWire(succeeded: 0, error: ErrorFragment("ability_bar_invalid", "That ability cannot go on your bar.")));
            r.Rejects("Combat/AbilityBarIntentResult/empty operation id", AbilityBarIntentResultWire(System.Guid.Empty));
            r.Rejects("Combat/AbilityBarIntentResult/rejected without error", AbilityBarIntentResultWire(succeeded: 0));
            r.Rejects(
                "Combat/AbilityBarIntentResult/stored with an error",
                AbilityBarIntentResultWire(error: ErrorFragment("ability_bar_busy", "message")));
            r.RejectsEncode(
                "Combat/AbilityBarIntentResult/rejected without error",
                () => RealtimeProtocol.EncodeAbilityBarIntentResult(new RealtimeAbilityBarIntentResult(G(1), false, null)));

            r.Accepts("Combat/OwnerAbilityBar/baseline", OwnerAbilityBarWire(BarSlots(HeavyStrike, FireBolt)));
            r.Rejects("Combat/OwnerAbilityBar/nine slots", OwnerAbilityBarWire(BarSlots().Take(9).ToArray()));
            r.Rejects(
                "Combat/OwnerAbilityBar/an ability id above its limit",
                OwnerAbilityBarWire(BarSlots(Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength + 1))));
            r.RejectsEncode(
                "Combat/OwnerAbilityBar/a null slot",
                () => RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(new string[RealtimeProtocolLimits.AbilityBarSlotCount])));

            // Ten of the longest ids do not fit a packet, which the sender checks before it encodes.
            r.RejectsOversize(
                "Combat/OwnerAbilityBar/slots above the packet size",
                () => RealtimeProtocol.EncodeOwnerAbilityBar(new RealtimeOwnerAbilityBar(
                    Enumerable.Repeat(Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength), RealtimeProtocolLimits.AbilityBarSlotCount).ToArray())));
            r.RejectsOversize(
                "Combat/AbilityBarIntent/slots above the packet size",
                () => RealtimeProtocol.EncodeAbilityBarIntent(new RealtimeAbilityBarIntent(
                    G(1),
                    Enumerable.Repeat(Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength), RealtimeProtocolLimits.AbilityBarSlotCount).ToArray())));
        }

        private static void RegisterActionBarCases(Registry r)
        {
            const RealtimeMessageType intent = RealtimeMessageType.ActionBarIntent;
            const RealtimeMessageType result = RealtimeMessageType.ActionBarIntentResult;
            const RealtimeMessageType bar = RealtimeMessageType.OwnerActionBar;

            r.Vector(
                "Combat/ActionBarIntent/two potions",
                intent,
                () => RealtimeProtocol.EncodeActionBarIntent(new RealtimeActionBarIntent(G(1), BarSlots(HealingPotion, ManaPotion))));
            r.Vector(
                "Combat/ActionBarIntentResult/stored",
                result,
                () => RealtimeProtocol.EncodeActionBarIntentResult(new RealtimeActionBarIntentResult(G(1), true, null)));
            r.Vector(
                "Combat/ActionBarIntentResult/rejected",
                result,
                () => RealtimeProtocol.EncodeActionBarIntentResult(new RealtimeActionBarIntentResult(
                    G(1),
                    false,
                    new RealtimeError(RealtimeActionBarErrorCodes.Busy, "Raden sparas ännu ✓"))));
            r.Vector(
                "Combat/OwnerActionBar/two potions",
                bar,
                () => RealtimeProtocol.EncodeOwnerActionBar(new RealtimeOwnerActionBar(BarSlots(HealingPotion, ManaPotion))));
            r.Vector(
                "Combat/OwnerActionBar/empty",
                bar,
                () => RealtimeProtocol.EncodeOwnerActionBar(new RealtimeOwnerActionBar(BarSlots())));

            r.Accepts("Combat/ActionBarIntent/baseline", ActionBarIntentWire(BarSlots(HealingPotion)));
            r.Accepts("Combat/ActionBarIntent/empty bar", ActionBarIntentWire(BarSlots()));
            r.Accepts("Combat/ActionBarIntent/an item twice", ActionBarIntentWire(BarSlots(HealingPotion, HealingPotion)));
            r.Accepts(
                "Combat/ActionBarIntent/the longest item id",
                ActionBarIntentWire(BarSlots(Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength))));
            r.Rejects("Combat/ActionBarIntent/empty operation id", ActionBarIntentWire(BarSlots(), System.Guid.Empty));
            r.Rejects("Combat/ActionBarIntent/nine slots", ActionBarIntentWire(BarSlots().Take(9).ToArray()));
            r.Rejects(
                "Combat/ActionBarIntent/eleven slots",
                ActionBarIntentWire(BarSlots().Concat(new[] { string.Empty }).ToArray()));
            r.Rejects(
                "Combat/ActionBarIntent/an item id above its limit",
                ActionBarIntentWire(BarSlots(Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength + 1))));
            r.Rejects(
                "Combat/ActionBarIntent/without slots",
                Wire.Message(RealtimeMessageType.ActionBarIntent).Guid(G(1)));
            r.RejectsEncode(
                "Combat/ActionBarIntent/empty operation id",
                () => RealtimeProtocol.EncodeActionBarIntent(new RealtimeActionBarIntent(System.Guid.Empty, BarSlots())));
            r.RejectsEncode(
                "Combat/ActionBarIntent/nine slots",
                () => RealtimeProtocol.EncodeActionBarIntent(new RealtimeActionBarIntent(G(1), BarSlots().Take(9).ToArray())));
            r.RejectsEncode(
                "Combat/ActionBarIntent/a null slot",
                () => RealtimeProtocol.EncodeActionBarIntent(new RealtimeActionBarIntent(G(1), new string[RealtimeProtocolLimits.ActionBarSlotCount])));

            r.Accepts("Combat/ActionBarIntentResult/stored baseline", ActionBarIntentResultWire());
            r.Accepts(
                "Combat/ActionBarIntentResult/rejected baseline",
                ActionBarIntentResultWire(succeeded: 0, error: ErrorFragment("action_bar_invalid", "That item cannot go on your action bar.")));
            r.Rejects("Combat/ActionBarIntentResult/empty operation id", ActionBarIntentResultWire(System.Guid.Empty));
            r.Rejects("Combat/ActionBarIntentResult/rejected without error", ActionBarIntentResultWire(succeeded: 0));
            r.Rejects(
                "Combat/ActionBarIntentResult/stored with an error",
                ActionBarIntentResultWire(error: ErrorFragment("action_bar_busy", "message")));
            r.RejectsEncode(
                "Combat/ActionBarIntentResult/rejected without error",
                () => RealtimeProtocol.EncodeActionBarIntentResult(new RealtimeActionBarIntentResult(G(1), false, null)));

            r.Accepts("Combat/OwnerActionBar/baseline", OwnerActionBarWire(BarSlots(HealingPotion, ManaPotion)));
            r.Rejects("Combat/OwnerActionBar/nine slots", OwnerActionBarWire(BarSlots().Take(9).ToArray()));
            r.Rejects(
                "Combat/OwnerActionBar/an item id above its limit",
                OwnerActionBarWire(BarSlots(Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength + 1))));
            r.RejectsEncode(
                "Combat/OwnerActionBar/a null slot",
                () => RealtimeProtocol.EncodeOwnerActionBar(new RealtimeOwnerActionBar(new string[RealtimeProtocolLimits.ActionBarSlotCount])));

            // Ten of the longest ids do not fit a packet, which the sender checks before it encodes.
            r.RejectsOversize(
                "Combat/OwnerActionBar/slots above the packet size",
                () => RealtimeProtocol.EncodeOwnerActionBar(new RealtimeOwnerActionBar(
                    Enumerable.Repeat(Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength), RealtimeProtocolLimits.ActionBarSlotCount).ToArray())));
            r.RejectsOversize(
                "Combat/ActionBarIntent/slots above the packet size",
                () => RealtimeProtocol.EncodeActionBarIntent(new RealtimeActionBarIntent(
                    G(1),
                    Enumerable.Repeat(Repeat("a", RealtimeProtocolLimits.MaximumDefinitionIdLength), RealtimeProtocolLimits.ActionBarSlotCount).ToArray())));
        }

        // A bar of ten slots whose first slots hold the ids and the rest are empty strings.
        private static string[] BarSlots(params string[] ids)
        {
            return ids
                .Concat(Enumerable.Repeat(string.Empty, RealtimeProtocolLimits.AbilityBarSlotCount - ids.Length))
                .ToArray();
        }

        private static Wire AbilityBarIntentWire(string[] slots, System.Guid? operationId = null)
        {
            var wire = Wire.Message(RealtimeMessageType.AbilityBarIntent)
                .Guid(operationId ?? G(1))
                .U8((byte)slots.Length);
            foreach (var slot in slots)
            {
                wire.Text(slot);
            }

            return wire;
        }

        private static Wire AbilityBarIntentResultWire(System.Guid? operationId = null, byte succeeded = 1, Wire error = null)
        {
            var wire = Wire.Message(RealtimeMessageType.AbilityBarIntentResult)
                .Guid(operationId ?? G(1))
                .U8(succeeded);
            return error == null ? wire : wire.Append(error);
        }

        private static Wire ActionBarIntentWire(string[] slots, System.Guid? operationId = null)
        {
            var wire = Wire.Message(RealtimeMessageType.ActionBarIntent)
                .Guid(operationId ?? G(1))
                .U8((byte)slots.Length);
            foreach (var slot in slots)
            {
                wire.Text(slot);
            }

            return wire;
        }

        private static Wire ActionBarIntentResultWire(System.Guid? operationId = null, byte succeeded = 1, Wire error = null)
        {
            var wire = Wire.Message(RealtimeMessageType.ActionBarIntentResult)
                .Guid(operationId ?? G(1))
                .U8(succeeded);
            return error == null ? wire : wire.Append(error);
        }

        private static Wire OwnerActionBarWire(string[] slots)
        {
            var wire = Wire.Message(RealtimeMessageType.OwnerActionBar).U8((byte)slots.Length);
            foreach (var slot in slots)
            {
                wire.Text(slot);
            }

            return wire;
        }

        private static Wire OwnerAbilityBarWire(string[] slots)
        {
            var wire = Wire.Message(RealtimeMessageType.OwnerAbilityBar).U8((byte)slots.Length);
            foreach (var slot in slots)
            {
                wire.Text(slot);
            }

            return wire;
        }

        private static RealtimeCombatEvent AbilityModel(
            RealtimeCombatEventKind kind,
            uint tick,
            RealtimeCombatAttackStyle attackStyle = RealtimeCombatAttackStyle.Melee,
            string abilityId = HeavyStrike)
        {
            return new RealtimeCombatEvent(
                kind,
                CombatAttackerEntityId,
                CombatTargetEntityId,
                tick,
                0,
                RealtimeCombatDamageType.Normal,
                0,
                attackStyle,
                RealtimeCombatAttackHand.MainHand,
                false,
                false,
                false,
                abilityId);
        }

        private static RealtimeCombatEvent HealedModel(int restored, int healthAfter)
        {
            return new RealtimeCombatEvent(
                RealtimeCombatEventKind.Healed,
                CombatAttackerEntityId,
                CombatTargetEntityId,
                0,
                restored,
                RealtimeCombatDamageType.Normal,
                healthAfter,
                RealtimeCombatAttackStyle.Melee,
                RealtimeCombatAttackHand.MainHand,
                false,
                false,
                false,
                string.Empty);
        }

        private static Wire HealedWire(
            byte kind = 9,
            ulong source = CombatAttackerEntityId,
            ulong target = CombatTargetEntityId,
            uint tick = 0,
            int restored = 25,
            byte damageType = 1,
            int healthAfter = 44,
            byte attackStyle = 1,
            byte outcome = 0,
            byte attackHand = 1,
            WireText abilityId = null)
        {
            return CombatEventWire(kind, source, target, tick, restored, damageType, healthAfter, attackStyle, outcome, attackHand, abilityId);
        }

        private static Wire AbilityEventWire(
            byte kind,
            ulong source = CombatAttackerEntityId,
            ulong target = CombatTargetEntityId,
            uint tick = 0,
            int damage = 0,
            byte damageType = 1,
            int healthAfter = 0,
            byte attackStyle = 1,
            byte outcome = 0,
            byte attackHand = 1,
            string abilityId = HeavyStrike)
        {
            return CombatEventWire(kind, source, target, tick, damage, damageType, healthAfter, attackStyle, outcome, attackHand, abilityId);
        }

        private static Wire AbilityIntentWire(
            System.Guid? operationId = null,
            string abilityId = HeavyStrike,
            ulong targetEntityId = CombatTargetEntityId)
        {
            return Wire.Message(RealtimeMessageType.AbilityIntent)
                .Guid(operationId ?? G(1))
                .Text(abilityId)
                .U64(targetEntityId);
        }

        private static Wire AbilityIntentResultWire(
            System.Guid? operationId = null,
            string abilityId = HeavyStrike,
            byte succeeded = 1,
            Wire error = null)
        {
            var wire = Wire.Message(RealtimeMessageType.AbilityIntentResult)
                .Guid(operationId ?? G(1))
                .Text(abilityId)
                .U8(succeeded);
            return error == null ? wire : wire.Append(error);
        }

        private static Wire OwnerAbilityStateWire(params (string AbilityId, uint EndTick)[] cooldowns)
        {
            return OwnerAbilityStateWire(0x01020331, cooldowns);
        }

        private static Wire OwnerAbilityStateWire(uint globalCooldownEndTick, params (string AbilityId, uint EndTick)[] cooldowns)
        {
            var wire = Wire.Message(RealtimeMessageType.OwnerAbilityState)
                .U32(0x01020304)
                .U32(globalCooldownEndTick)
                .U8((byte)cooldowns.Length);
            foreach (var cooldown in cooldowns)
            {
                wire.Text(cooldown.AbilityId).U32(cooldown.EndTick);
            }

            return wire.U8(0);
        }

        // An owner ability state with no ability cooldown and the given consumable cooldowns.
        private static Wire ConsumableStateWire(params (string Group, uint EndTick)[] cooldowns)
        {
            var wire = Wire.Message(RealtimeMessageType.OwnerAbilityState)
                .U32(0x01020304)
                .U32(0)
                .U8(0)
                .U8((byte)cooldowns.Length);
            foreach (var cooldown in cooldowns)
            {
                wire.Text(cooldown.Group).U32(cooldown.EndTick);
            }

            return wire;
        }
    }
}
