using System;
using System.Collections.Generic;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using Mmorpg.WorldData.Actors;
using UnityEngine;

namespace Mmorpg.Client.Combat
{
    // A hostile that Tab may pick, with its distance from the character.
    public readonly struct TabTargetCandidate
    {
        public TabTargetCandidate(ulong entityId, float distance)
        {
            EntityId = entityId;
            Distance = distance;
        }

        public ulong EntityId { get; }

        public float Distance { get; }
    }

    // Which combatants Tab may pick: a living hostile that the character may attack, as the
    // Attack option decides, within MaximumDistance of the character, in front of the camera,
    // and in line of sight from the character's eye to the target's center.
    public static class TabTargetRules
    {
        public const float MaximumDistance = 40f;

        // The cheap checks first, the line of sight last.
        public static bool IsCandidate(
            CombatClickTarget target,
            RealtimeOwnerCombatState owner,
            bool playerVersusPlayer,
            RealtimeCombatantState targetState,
            Vector3 characterPosition,
            Vector3 targetPosition,
            Vector3 targetCenter,
            Vector3 viewportPoint,
            Func<Vector3, Vector3, bool> hasLineOfSight)
        {
            return CombatClickRules.CanAttack(target, owner, playerVersusPlayer, targetState)
                && (targetPosition - characterPosition).sqrMagnitude <= MaximumDistance * MaximumDistance
                && IsInFrontOfCamera(viewportPoint)
                && hasLineOfSight != null
                && hasLineOfSight(EyeOf(characterPosition), targetCenter);
        }

        // A viewport point inside the picture with positive depth.
        public static bool IsInFrontOfCamera(Vector3 viewportPoint)
        {
            return viewportPoint.z > 0f
                && viewportPoint.x >= 0f
                && viewportPoint.x <= 1f
                && viewportPoint.y >= 0f
                && viewportPoint.y <= 1f;
        }

        // The eye the worker measures line of sight from.
        public static Vector3 EyeOf(Vector3 characterPosition)
        {
            return characterPosition + (Vector3.up * WorldInteractionRules.AuthoritativeEyeHeight);
        }

        // The worker's line of sight rule on the client's copy of the static World collision: a
        // ray through the CombatQueries layer that no shape stops before the target.
        public static bool HasLineOfSight(
            ICollisionWorld collisionWorld,
            CollisionQueryBuffer queryBuffer,
            Vector3 eye,
            Vector3 target)
        {
            if (collisionWorld == null || queryBuffer == null)
            {
                return false;
            }

            var origin = new SimulationVector3(eye.x, eye.y, eye.z);
            var end = new SimulationVector3(target.x, target.y, target.z);
            var direction = end - origin;
            var distance = direction.Length;
            if (distance <= 0.001f)
            {
                return true;
            }

            var bounds = new CollisionAabb(
                SimulationVector3.Min(origin, end),
                SimulationVector3.Max(origin, end)).Expanded(0.01f);
            queryBuffer.Clear();
            collisionWorld.QueryShapes(bounds, CollisionLayers.CombatQueries, queryBuffer);
            var shapes = queryBuffer.Shapes;
            for (var index = 0; index < shapes.Count; index++)
            {
                if (shapes[index].TryRaycast(origin, direction, distance, out var hit)
                    && hit.Distance < distance - 0.05f)
                {
                    return false;
                }
            }

            return true;
        }
    }

    // The order in which Tab goes through the candidates: nearest first, ties by entity id. A
    // press picks the nearest candidate that this cycle has not visited and that is not the
    // current target; when none is left the cycle starts again from the nearest candidate that
    // is not the current target. The cycle starts again when the target changed by anything
    // other than Tab.
    public sealed class TabTargetCycle
    {
        private static readonly CandidateOrder Order = new CandidateOrder();

        private readonly HashSet<ulong> visited = new HashSet<ulong>();
        private ulong lastPicked;

        // Sorts the candidates and returns the next target, or 0 when the target stays, such as
        // without candidates or with only the current target.
        public ulong Next(List<TabTargetCandidate> candidates, ulong currentTarget)
        {
            if (candidates == null)
            {
                return 0;
            }

            if (currentTarget != lastPicked)
            {
                visited.Clear();
                lastPicked = currentTarget;
                if (currentTarget != 0)
                {
                    visited.Add(currentTarget);
                }
            }

            candidates.Sort(Order);
            var picked = Nearest(candidates, currentTarget, true);
            if (picked == 0)
            {
                picked = Nearest(candidates, currentTarget, false);
                if (picked == 0)
                {
                    return 0;
                }

                visited.Clear();
            }

            visited.Add(picked);
            lastPicked = picked;
            return picked;
        }

        public void Reset()
        {
            visited.Clear();
            lastPicked = 0;
        }

        private ulong Nearest(List<TabTargetCandidate> candidates, ulong currentTarget, bool skipVisited)
        {
            for (var index = 0; index < candidates.Count; index++)
            {
                var entityId = candidates[index].EntityId;
                if (entityId != 0
                    && entityId != currentTarget
                    && (!skipVisited || !visited.Contains(entityId)))
                {
                    return entityId;
                }
            }

            return 0;
        }

        private sealed class CandidateOrder : IComparer<TabTargetCandidate>
        {
            public int Compare(TabTargetCandidate left, TabTargetCandidate right)
            {
                var distance = left.Distance.CompareTo(right.Distance);
                return distance != 0 ? distance : left.EntityId.CompareTo(right.EntityId);
            }
        }
    }
}
