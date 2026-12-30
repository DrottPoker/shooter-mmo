using System;
using Mmorpg.Client.Combat;
using Mmorpg.GameProtocol;
using Mmorpg.WorldData.Abilities;
using Mmorpg.WorldData.Text;

namespace Mmorpg.Client.Ui
{
    // What a press of a slot of the ability bar does, and the use that waits to walk into range.
    // A press sends the ability on the target it lands on, as AbilityRecipientRules names it: the
    // selected target for a hostile ability, and the selected friend or the character itself for
    // a friendly one. A hostile ability whose slot shows Out of range with a hostile target
    // attacks that target instead, whose approach walks the character in, and waits in the queue;
    // it waits only when that attack was sent or already runs, and otherwise says that it was not
    // sent. A friendly ability whose slot shows Out of range with a friend walks toward the friend
    // into the ability's range, without an attack and without changing the target, and waits the
    // same way; a friendly ability on the character itself never walks. That walk is the flow's:
    // when its use drops for any reason but its send, because the friend died, left the view, or
    // may be attacked, the target changed or was released, the player ordered something else,
    // another slot was pressed, the time ran out, or the use could not be sent, the flow ends the
    // walk and halts it, unless the player ordered another move since. Pressing the slot of the
    // waiting use again changes nothing while its target stays. A waiting use that times
    // out says that the target is out of range. While the character casts, the worker would refuse
    // every ability, so a press and a waiting use that comes due send nothing and say that the
    // character is casting. The HUD hands in how to attack, walk to a friend and end that walk,
    // send, show a message, and whether the character casts, so the flow runs without a World.
    internal sealed class AbilityUseFlow
    {
        private readonly QueuedAbilityUse queue = new QueuedAbilityUse();
        private readonly Func<bool> attackSelectedTarget;
        private readonly Func<string, ulong, bool> send;
        private readonly Action<string> showMessage;
        private readonly TextCatalog texts;
        private readonly Func<bool> isCasting;
        private readonly Func<ulong, float, bool> walkToFriend;
        private readonly Action<bool> endFriendWalk;

        // Whether the waiting use walks toward a friend.
        private bool walkingToFriend;

        // attack returns whether the attack on the selected target was sent or already runs, send
        // whether the ability was sent on the entity it names, 0 for the character itself, casting
        // whether the character casts, without which it never does, and walk whether the walk
        // toward the friend into the range started, without which a friend is never walked to;
        // endWalk ends that walk, and halts it when its argument is true.
        public AbilityUseFlow(
            Func<bool> attack,
            Func<string, ulong, bool> sendAbility,
            Action<string> show,
            TextCatalog uiTexts,
            Func<bool> casting = null,
            Func<ulong, float, bool> walk = null,
            Action<bool> endWalk = null)
        {
            attackSelectedTarget = attack ?? throw new ArgumentNullException(nameof(attack));
            send = sendAbility ?? throw new ArgumentNullException(nameof(sendAbility));
            showMessage = show ?? throw new ArgumentNullException(nameof(show));
            texts = uiTexts ?? throw new ArgumentNullException(nameof(uiTexts));
            isCasting = casting ?? (() => false);
            walkToFriend = walk ?? ((target, range) => false);
            endFriendWalk = endWalk ?? (stop => { });
        }

        public bool IsQueued
        {
            get { return queue.IsQueued; }
        }

        // The slot of the waiting use, or -1 without one.
        public int QueuedSlotIndex
        {
            get { return queue.SlotIndex; }
        }

        // A press replaces any other waiting use.
        public void Press(int slotIndex, AbilityDefinition ability, AbilitySlotStatus status, ulong target, bool targetIsHostile, float now)
        {
            Press(slotIndex, ability, status, target, targetIsHostile, false, now);
        }

        public void Press(
            int slotIndex,
            AbilityDefinition ability,
            AbilitySlotStatus status,
            ulong target,
            bool targetIsHostile,
            bool targetIsFriend,
            float now)
        {
            // The use would otherwise start its wait over, or go before the character stands still.
            if (ability != null && !isCasting() && queue.IsFor(slotIndex, ability.Id, target))
            {
                return;
            }

            Clear();
            if (ability == null)
            {
                return;
            }

            if (isCasting())
            {
                showMessage(HudMessageLine.TextFor(texts, RealtimeAbilityErrorCodes.Casting, null, ability));
                return;
            }

            if (status == AbilitySlotStatus.OutOfRange
                && targetIsHostile
                && string.Equals(ability.TargetRule, AbilityTargetRuleIds.Hostile, StringComparison.Ordinal))
            {
                QueueAfter(attackSelectedTarget(), slotIndex, ability, target, now);
                return;
            }

            if (status == AbilitySlotStatus.OutOfRange
                && AbilityRecipientRules.LandsOnFriend(ability, target, targetIsFriend)
                && FixedRange(ability) is float range)
            {
                walkingToFriend = walkToFriend(target, range);
                QueueAfter(walkingToFriend, slotIndex, ability, target, now);
                return;
            }

            Send(ability.Id, AbilityRecipientRules.IntentTarget(ability, target, targetIsFriend));
        }

        // Called every frame with the target the character goes for, 0 for none, whether the
        // selected target is a friend, whether the character is dead or moving, and what the
        // waiting use's slot shows now. A walk toward a friend that is no longer one, because it
        // died, left the view, or may be attacked, drops its use. QueuedAbilityUse notes why a use
        // can time out although the character walked: the attack's approach stops at the weapon's
        // range.
        public void Update(ulong pursuedTarget, bool targetIsFriend, bool isDead, bool isMoving, AbilitySlotStatus queuedStatus, float now)
        {
            if (walkingToFriend && queue.IsQueued && !targetIsFriend)
            {
                Clear();
                return;
            }

            var abilityId = queue.AbilityId;
            switch (queue.Update(pursuedTarget, isDead, isMoving, queuedStatus, now))
            {
                case QueuedAbilityDecision.Use:
                    if (isCasting())
                    {
                        EndWalk(true);
                        showMessage(HudMessageLine.TextFor(texts, RealtimeAbilityErrorCodes.Casting, null, null));
                    }
                    else
                    {
                        // The queue waited on the target that the use lands on.
                        EndWalk(!Send(abilityId, pursuedTarget));
                    }

                    break;
                case QueuedAbilityDecision.Drop:
                    EndWalk(true);
                    break;
                case QueuedAbilityDecision.TimedOut:
                    EndWalk(true);
                    showMessage(HudMessageLine.TextFor(texts, RealtimeAbilityErrorCodes.OutOfRange, null, null));
                    break;
            }
        }

        // Drops the waiting use, and halts its walk toward a friend.
        public void Clear()
        {
            queue.Clear();
            EndWalk(true);
        }

        private void EndWalk(bool stop)
        {
            if (walkingToFriend)
            {
                walkingToFriend = false;
                endFriendWalk(stop);
            }
        }

        // The walk or attack that brings the character into range started, so the use waits for
        // it; otherwise nothing waits, and the line says that the ability was not sent.
        private void QueueAfter(bool walking, int slotIndex, AbilityDefinition ability, ulong target, float now)
        {
            if (walking)
            {
                queue.Queue(slotIndex, ability.Id, target, now);
            }
            else
            {
                showMessage(texts.Get("ui/abilities/not-sent"));
            }
        }

        private bool Send(string abilityId, ulong target)
        {
            if (send(abilityId, target))
            {
                return true;
            }

            showMessage(texts.Get("ui/abilities/not-sent"));
            return false;
        }

        private static float? FixedRange(AbilityDefinition ability)
        {
            return ability.Range != null
                && string.Equals(ability.Range.Kind, AbilityRangeKindIds.Fixed, StringComparison.Ordinal)
                    ? ability.Range.Distance
                    : (float?)null;
        }
    }
}
