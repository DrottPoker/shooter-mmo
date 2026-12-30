namespace Mmorpg.Client.Combat
{
    public enum QueuedAbilityDecision
    {
        // Nothing is queued, or the queued use still waits.
        None,

        // Send the queued ability now; the queue is empty again.
        Use,

        // The queued use was dropped because the character no longer goes for its target or died;
        // the queue is empty again.
        Drop,

        // The character did not reach the range within TimeoutSeconds, so the use was dropped;
        // the queue is empty again, and the bar says that the target is out of range.
        TimedOut
    }

    // At most one ability that waits for the character to walk into range of its target:
    // pressing a slot that shows Out of range attacks a hostile target, whose approach walks the
    // character in, or walks toward a friend for a friendly ability, and the ability is used once
    // it is in range and standing still. The use is dropped when the character no longer goes for
    // the target, because the target changed or the player ordered something else, such as a walk
    // elsewhere, when another slot is pressed, when the character dies, or after TimeoutSeconds.
    //
    // The attack's approach walks to the weapon's range. A hostile ability whose fixed range is
    // shorter than the weapon's stops short: the slot stays Out of range, and the queued use drops
    // at the timeout without being sent.
    public sealed class QueuedAbilityUse
    {
        public const float TimeoutSeconds = 5f;

        // The worker sees the character stop a few ticks after the client's prediction does, so
        // the use waits until the character has stood still this long.
        public const float SettleSeconds = 0.2f;

        private float queuedAt;
        private float stillSince = -1f;

        public bool IsQueued { get; private set; }

        // The slot of the queued ability, or -1 without one.
        public int SlotIndex { get; private set; } = -1;

        public string AbilityId { get; private set; }

        public ulong TargetEntityId { get; private set; }

        // Whether the queued use is this ability of this slot on this target.
        public bool IsFor(int slotIndex, string abilityId, ulong targetEntityId)
        {
            return IsQueued
                && SlotIndex == slotIndex
                && TargetEntityId == targetEntityId
                && string.Equals(AbilityId, abilityId, System.StringComparison.Ordinal);
        }

        // Queues the ability in place of any queued before.
        public void Queue(int slotIndex, string abilityId, ulong targetEntityId, float now)
        {
            IsQueued = true;
            SlotIndex = slotIndex;
            AbilityId = abilityId;
            TargetEntityId = targetEntityId;
            queuedAt = now;
            stillSince = -1f;
        }

        public void Clear()
        {
            IsQueued = false;
            SlotIndex = -1;
            AbilityId = null;
            TargetEntityId = 0;
            stillSince = -1f;
        }

        // Called every frame with the target the character goes for, 0 for none, whether the
        // character is dead or moving, and what the queued ability's slot shows now.
        public QueuedAbilityDecision Update(
            ulong pursuedTarget,
            bool isDead,
            bool isMoving,
            AbilitySlotStatus status,
            float now)
        {
            if (!IsQueued)
            {
                return QueuedAbilityDecision.None;
            }

            if (isDead || pursuedTarget != TargetEntityId)
            {
                Clear();
                return QueuedAbilityDecision.Drop;
            }

            if (now - queuedAt > TimeoutSeconds)
            {
                Clear();
                return QueuedAbilityDecision.TimedOut;
            }

            if (isMoving)
            {
                stillSince = -1f;
                return QueuedAbilityDecision.None;
            }

            if (stillSince < 0f)
            {
                stillSince = now;
            }

            // A use that is still out of range or waits for the global cooldown keeps waiting;
            // in range it is sent as a press would be, and the worker answers it.
            if (status == AbilitySlotStatus.OutOfRange
                || status == AbilitySlotStatus.GlobalCooldown
                || now - stillSince < SettleSeconds)
            {
                return QueuedAbilityDecision.None;
            }

            Clear();
            return QueuedAbilityDecision.Use;
        }
    }
}
