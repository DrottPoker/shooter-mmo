using System;

namespace Mmorpg.GameSimulation
{
    public static class CollisionRaycast
    {
        // The length of the first stretch of a ray that is searched; each next one doubles.
        public const float FirstStretchLength = 16f;

        // Finds the nearest shape a ray enters. Equal distances keep the lower stable id.
        public static bool TryRaycast(
            ICollisionWorld collisionWorld,
            SimulationVector3 origin,
            SimulationVector3 direction,
            float maximumDistance,
            uint layerMask,
            CollisionQueryBuffer queryBuffer,
            out CollisionRayHit hit)
        {
            return TryRaycast(
                collisionWorld,
                origin,
                direction,
                maximumDistance,
                layerMask,
                queryBuffer,
                out hit,
                out _);
        }

        // The same, and also the shape the ray enters.
        public static bool TryRaycast(
            ICollisionWorld collisionWorld,
            SimulationVector3 origin,
            SimulationVector3 direction,
            float maximumDistance,
            uint layerMask,
            CollisionQueryBuffer queryBuffer,
            out CollisionRayHit hit,
            out CollisionShape shape)
        {
            shape = null;
            if (collisionWorld == null)
            {
                throw new ArgumentNullException(nameof(collisionWorld));
            }

            if (queryBuffer == null)
            {
                throw new ArgumentNullException(nameof(queryBuffer));
            }

            hit = default(CollisionRayHit);
            if (!SimulationVector3.IsFinite(origin)
                || !SimulationVector3.IsFinite(direction)
                || float.IsNaN(maximumDistance)
                || float.IsInfinity(maximumDistance)
                || maximumDistance <= 0f)
            {
                return false;
            }

            var normalizedDirection = direction.Normalized();
            if (normalizedDirection.LengthSquared <= 0f)
            {
                return false;
            }

            // The ray is searched in stretches, nearest first, and the search ends in the
            // stretch that holds the nearest entry. One query over the whole ray would ask
            // for every shape in the box around it, which over terrain is every triangle
            // below a long slanting ray. Each stretch is twice as long as the one before, so
            // a ray that meets nothing still asks only a few times.
            var stretchStart = 0f;
            var stretchLength = FirstStretchLength;
            while (stretchStart < maximumDistance)
            {
                var stretchEnd = Math.Min(stretchStart + stretchLength, maximumDistance);
                var from = origin + (normalizedDirection * stretchStart);
                var to = origin + (normalizedDirection * stretchEnd);
                var bounds = new CollisionAabb(
                    SimulationVector3.Min(from, to),
                    SimulationVector3.Max(from, to)).Expanded(0.001f);
                queryBuffer.Clear();
                collisionWorld.QueryShapes(bounds, layerMask, queryBuffer);
                queryBuffer.SortByStableId();

                var found = false;
                for (var index = 0; index < queryBuffer.Shapes.Count; index++)
                {
                    // A ray that starts inside a box or on a triangle has no entry and is
                    // ignored. An entry beyond the stretch is left to the stretch it lies in,
                    // whose query holds every shape that could be entered before it.
                    if (!queryBuffer.Shapes[index].TryRaycast(
                            origin,
                            normalizedDirection,
                            maximumDistance,
                            out var candidate)
                        || candidate.Distance <= 0f
                        || candidate.Distance > stretchEnd
                        || (found && candidate.Distance >= hit.Distance))
                    {
                        continue;
                    }

                    hit = candidate;
                    shape = queryBuffer.Shapes[index];
                    found = true;
                }

                if (found)
                {
                    return true;
                }

                stretchStart = stretchEnd;
                stretchLength *= 2f;
            }

            return false;
        }
    }
}
