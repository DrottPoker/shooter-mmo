#if !UNITY_5_3_OR_NEWER || UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
using System;

namespace Mmorpg.GameProtocol
{
    // One joined player. Keep only correlation keys, never packets, credentials or session IDs.
    public sealed class BenchmarkPacketTrace
    {
        private readonly Action<string, string> record;
        private const int MovementLimit = 256;
        private uint firstMovement;
        private uint lastBatch;
        private int movementBatches;
        private int acknowledgements;
        private int hits;

        public BenchmarkPacketTrace(Action<string, string> record)
        {
            this.record = record;
        }

        public void Request(byte[] data)
        {
            if (!RealtimeProtocol.TryReadMessageType(data, out var type))
            {
                return;
            }
            switch (type)
            {
                case RealtimeMessageType.MovementInputBatch when acknowledgements == 0 && movementBatches < MovementLimit:
                    if (RealtimeProtocol.TryDecodeMovementInputBatch(data, out var batch, out _))
                    {
                        foreach (var input in batch.Inputs)
                        {
                            if (input.PathId != 0)
                            {
                                // The first batch to survive a burst may no longer contain the first input.
                                if (firstMovement == 0)
                                {
                                    firstMovement = input.InputSequence;
                                }
                                if (input.InputSequence != lastBatch)
                                {
                                    lastBatch = input.InputSequence;
                                    movementBatches++;
                                    record("move", lastBatch.ToString());
                                }
                                break;
                            }
                        }
                    }
                    break;
                case RealtimeMessageType.ItemOperationIntent:
                    if (RealtimeProtocol.TryDecodeItemOperationIntent(data, out var item, out _))
                    {
                        record("inventory", item.OperationId.ToString("N"));
                    }
                    break;
                case RealtimeMessageType.CorpseInteractionIntent:
                    if (RealtimeProtocol.TryDecodeCorpseInteractionIntent(data, out var loot, out _))
                    {
                        record("loot", loot.OperationId.ToString("N"));
                    }
                    break;
                case RealtimeMessageType.AbilityIntent:
                    if (RealtimeProtocol.TryDecodeAbilityIntent(data, out var ability, out _))
                    {
                        record("ability", ability.OperationId.ToString("N"));
                    }
                    break;
            }
        }

        public void Response(ReadOnlySpan<byte> data, ulong fighter)
        {
            if (!RealtimeProtocol.TryReadMessageType(data, out var type))
            {
                return;
            }
            switch (type)
            {
                case RealtimeMessageType.OwnerSimulationSnapshot when firstMovement > 0 && acknowledgements < MovementLimit:
                    if (RealtimeProtocol.TryDecodeOwnerSimulationSnapshot(data.ToArray(), out var snapshot, out _)
                        && snapshot.LastProcessedInputSequence >= firstMovement)
                    {
                        acknowledgements++;
                        record("ack", snapshot.LastProcessedInputSequence.ToString());
                    }
                    break;
                case RealtimeMessageType.ItemOperationResult:
                    if (RealtimeProtocol.TryDecodeItemOperationResult(data.ToArray(), out var item, out _) && item.Succeeded)
                    {
                        record("inventory", item.OperationId.ToString("N"));
                    }
                    break;
                case RealtimeMessageType.CorpseInteractionResult:
                    if (RealtimeProtocol.TryDecodeCorpseInteractionResult(data.ToArray(), out var loot, out _) && loot.Succeeded)
                    {
                        record("loot", loot.OperationId.ToString("N"));
                    }
                    break;
                case RealtimeMessageType.AbilityIntentResult:
                    if (RealtimeProtocol.TryDecodeAbilityIntentResult(data.ToArray(), out var ability, out _) && ability.Succeeded)
                    {
                        record("ability", ability.OperationId.ToString("N"));
                    }
                    break;
                case RealtimeMessageType.CombatEventBatch when fighter != 0 && hits < 32:
                    if (RealtimeProtocol.TryDecodeCombatEventBatch(data.ToArray(), out var batch, out _))
                    {
                        foreach (var hit in batch.Events)
                        {
                            if (hit.SourceEntityId == fighter && hit.Damage > 0)
                            {
                                hits++;
                                record("damage", DamageKey(hit));
                            }
                        }
                    }
                    break;
            }
        }
        public static string DamageKey(RealtimeCombatEvent hit) => FormattableString.Invariant(
            $"{hit.SourceEntityId}/{hit.TargetEntityId}/{hit.Tick}/{hit.Damage}/{hit.HealthAfter}/{hit.AbilityId}");
    }
}
#endif
