using UnityEngine;

namespace Mmorpg.Client.Combat
{
    // What the walk toward a friend sees each frame.
    public readonly struct FriendWalkInput
    {
        public FriendWalkInput(
            int navigationIntentId,
            Vector3 position,
            Vector3? friendPosition,
            float friendRadius,
            float friendHeight,
            bool isMoving,
            bool isCasting,
            float time)
        {
            NavigationIntentId = navigationIntentId;
            Position = position;
            FriendPosition = friendPosition;
            FriendRadius = friendRadius;
            FriendHeight = friendHeight;
            IsMoving = isMoving;
            IsCasting = isCasting;
            Time = time;
        }

        // The character's newest walk, approach, or stop request.
        public int NavigationIntentId { get; }

        // The authoritative position of the character.
        public Vector3 Position { get; }

        // The presented position of the friend, or null when it has no presentation.
        public Vector3? FriendPosition { get; }

        // How far the friend's presented bounds reach along the ground, and their height, which
        // the ability bar's slot measures to.
        public float FriendRadius { get; }

        public float FriendHeight { get; }

        // Whether the character follows a path or waits for a planned one.
        public bool IsMoving { get; }

        // Whether a step would cancel a cast: while the character casts, and while a cast that
        // the worker accepted has not started yet.
        public bool IsCasting { get; }

        public float Time { get; }
    }

    // The walk toward a friend that a friendly ability's waiting use started, beside the attack's
    // CombatApproachPlanner and apart from it, so neither moves the other's target. It measures
    // as the ability bar's slot does, AbilityTargetDistance from the character to the friend's
    // bounds, so a friend above or below the character is walked closer on the ground until that
    // measure comes within the ability's range, less the approach's RangeMargin. The walk is the
    // planner's only while the character's newest navigation request is its own: a move the
    // player orders since, or any other request, ends it and is never stopped. While it walks, a
    // friend that moved more than CombatApproachPlanner.ReplanDistance from the goal gets a new
    // route, and a friend that walked out of range after the character arrived is walked to
    // again, both at most once per CombatApproachPlanner.RetrySeconds; a friend that no ground
    // distance brings into range is not walked to again. A cast ends it and stops a walk that
    // still runs, since a step would cancel the cast. End stops it when the waiting use drops for
    // another reason than its send.
    public sealed class FriendWalkPlanner
    {
        private ulong friendEntityId;
        private float range;
        private Vector3 goal;
        private int intentId;
        private float requestedAt = float.NegativeInfinity;

        // The friend walked to, or 0 without a walk.
        public ulong FriendEntityId
        {
            get { return friendEntityId; }
        }

        // The ability's range that the walk brings the friend into.
        public float Range
        {
            get { return range; }
        }

        // The planar range to walk to, from the friend's root, for a character at the position:
        // the ground distance at which the slot's measure equals the ability's range, less the
        // approach margin as CombatApproachPlanner.ApproachRange keeps it. Null when no ground
        // distance brings the friend into range, so no walk starts.
        public static float? WalkRange(float abilityRange, Vector3 position, Vector3 friendPosition, float friendRadius, float friendHeight)
        {
            var reach = AbilityTargetDistance.GroundReach(abilityRange, position.y, friendPosition, friendRadius, friendHeight);
            return reach.HasValue ? CombatApproachPlanner.ApproachRange(reach.Value) : (float?)null;
        }

        // The walk toward the friend into the ability's range started with the navigation request
        // intentId.
        public void Started(ulong friend, float abilityRange, Vector3 friendPosition, int navigationIntentId, float time)
        {
            friendEntityId = friend;
            range = abilityRange;
            goal = friendPosition;
            intentId = navigationIntentId;
            requestedAt = time;
        }

        // The walk was planned again toward the friend's new position.
        public void Replanned(Vector3 friendPosition, int navigationIntentId, float time)
        {
            goal = friendPosition;
            intentId = navigationIntentId;
            requestedAt = time;
        }

        public CombatApproachDecision Update(FriendWalkInput input)
        {
            if (friendEntityId == 0)
            {
                return default(CombatApproachDecision);
            }

            if (intentId == 0 || input.NavigationIntentId != intentId)
            {
                Reset();
                return default(CombatApproachDecision);
            }

            if (input.IsCasting)
            {
                Reset();
                return input.IsMoving
                    ? new CombatApproachDecision(CombatApproachAction.Stop, 0f)
                    : default(CombatApproachDecision);
            }

            if (!input.FriendPosition.HasValue || input.Time - requestedAt < CombatApproachPlanner.RetrySeconds)
            {
                return default(CombatApproachDecision);
            }

            var friend = input.FriendPosition.Value;
            var reach = AbilityTargetDistance.GroundReach(range, input.Position.y, friend, input.FriendRadius, input.FriendHeight);
            if (!reach.HasValue)
            {
                return default(CombatApproachDecision);
            }

            var replan = input.IsMoving
                ? CombatApproachPlanner.PlanarDistance(goal, friend) > CombatApproachPlanner.ReplanDistance
                : CombatApproachPlanner.PlanarDistance(input.Position, friend) > reach.Value;
            return replan
                ? new CombatApproachDecision(CombatApproachAction.Approach, CombatApproachPlanner.ApproachRange(reach.Value))
                : default(CombatApproachDecision);
        }

        // Ends the walk. Stop when it should halt a walk that is still its own and runs; a move
        // the player ordered since is never stopped.
        public CombatApproachDecision End(int navigationIntentId, bool isMoving)
        {
            var owns = friendEntityId != 0 && intentId != 0 && navigationIntentId == intentId;
            Reset();
            return owns && isMoving
                ? new CombatApproachDecision(CombatApproachAction.Stop, 0f)
                : default(CombatApproachDecision);
        }

        public void Reset()
        {
            friendEntityId = 0;
            range = 0f;
            intentId = 0;
            requestedAt = float.NegativeInfinity;
        }
    }
}
