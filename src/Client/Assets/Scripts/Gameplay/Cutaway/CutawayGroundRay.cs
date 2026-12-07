using Mmorpg.GameSimulation;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // A ray into the baked collision that passes what is not drawn: the hidden parts of an open
    // building, so a click reaches the floor below a hidden roof or behind a cut wall, and the
    // one-sided walls of an underground room wherever it does not meet their drawn face. The
    // baked collision still holds those parts: they stop movement for everyone alike.
    public static class CutawayGroundRay
    {
        // How often a ray goes on behind a part that is not drawn before it gives up.
        public const int MaximumPasses = 8;

        // Where the ray meets the collision of the layers, nearest first, past every hidden part
        // and every one-sided wall seen from behind. Without a cutaway that hides something and
        // without walls it is one raycast.
        public static bool TryCast(
            ICollisionWorld collisionWorld,
            WorldCutaway cutaway,
            OneSidedWalls walls,
            Ray ray,
            float maximumDistance,
            uint layerMask,
            CollisionQueryBuffer queryBuffer,
            out Vector3 point)
        {
            point = default(Vector3);
            var direction = ray.direction.normalized;
            var travelled = 0f;
            for (var pass = 0; pass <= MaximumPasses; pass++)
            {
                var origin = ray.origin + (direction * travelled);
                if (!CollisionRaycast.TryRaycast(
                        collisionWorld,
                        new SimulationVector3(origin.x, origin.y, origin.z),
                        new SimulationVector3(direction.x, direction.y, direction.z),
                        maximumDistance - travelled,
                        layerMask,
                        queryBuffer,
                        out var hit))
                {
                    return false;
                }

                var distance = travelled + hit.Distance;
                var resume = 0f;
                var passes = cutaway != null
                    && cutaway.HidesAnything
                    && cutaway.TryPassHiddenPart(ray.origin, direction, distance, out resume);
                if (!passes)
                {
                    passes = walls != null && walls.TryPass(ray.origin, direction, distance, out resume);
                }

                if (!passes)
                {
                    point = new Vector3(hit.Point.X, hit.Point.Y, hit.Point.Z);
                    return true;
                }

                travelled = resume;
                if (travelled >= maximumDistance)
                {
                    return false;
                }
            }

            return false;
        }
    }
}
