using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // An oriented box in world space: the space that a collider of a hidden building part takes.
    // A box collider gives its box exactly, a mesh collider the local bounds of its mesh, and any
    // other collider its world bounds.
    public readonly struct CutawayBox
    {
        private const float ParallelEpsilon = 0.000001f;

        private readonly Quaternion inverseRotation;

        public CutawayBox(Vector3 center, Quaternion rotation, Vector3 halfExtents)
        {
            Center = center;
            Rotation = rotation;
            HalfExtents = new Vector3(Mathf.Abs(halfExtents.x), Mathf.Abs(halfExtents.y), Mathf.Abs(halfExtents.z));
            inverseRotation = Quaternion.Inverse(rotation);
        }

        public Vector3 Center { get; }

        public Quaternion Rotation { get; }

        public Vector3 HalfExtents { get; }

        // The box a collider takes now, in world space.
        public static CutawayBox FromCollider(Collider collider)
        {
            if (collider is BoxCollider box)
            {
                return FromLocal(box.transform, box.center, box.size);
            }

            if (collider is MeshCollider meshCollider && meshCollider.sharedMesh != null)
            {
                var bounds = meshCollider.sharedMesh.bounds;
                return FromLocal(meshCollider.transform, bounds.center, bounds.size);
            }

            var worldBounds = collider.bounds;
            return new CutawayBox(worldBounds.center, Quaternion.identity, worldBounds.extents);
        }

        // Whether the point lies in the box or no farther than the tolerance outside it.
        public bool Contains(Vector3 point, float tolerance)
        {
            var local = inverseRotation * (point - Center);
            return Mathf.Abs(local.x) <= HalfExtents.x + tolerance
                && Mathf.Abs(local.y) <= HalfExtents.y + tolerance
                && Mathf.Abs(local.z) <= HalfExtents.z + tolerance;
        }

        // The distance along the ray at which it leaves the box. False when the ray misses the box
        // or leaves it behind its origin. The direction must be a unit vector.
        public bool TryGetExit(Vector3 origin, Vector3 direction, out float distance)
        {
            distance = 0f;
            var localOrigin = inverseRotation * (origin - Center);
            var localDirection = inverseRotation * direction;
            var entry = float.NegativeInfinity;
            var exit = float.PositiveInfinity;
            for (var axis = 0; axis < 3; axis++)
            {
                var start = localOrigin[axis];
                var step = localDirection[axis];
                var half = HalfExtents[axis];
                if (Mathf.Abs(step) < ParallelEpsilon)
                {
                    if (Mathf.Abs(start) > half)
                    {
                        return false;
                    }

                    continue;
                }

                var near = (-half - start) / step;
                var far = (half - start) / step;
                if (near > far)
                {
                    var swap = near;
                    near = far;
                    far = swap;
                }

                entry = Mathf.Max(entry, near);
                exit = Mathf.Min(exit, far);
                if (entry > exit)
                {
                    return false;
                }
            }

            if (exit < 0f)
            {
                return false;
            }

            distance = exit;
            return true;
        }

        private static CutawayBox FromLocal(Transform transform, Vector3 localCenter, Vector3 localSize)
        {
            return new CutawayBox(
                transform.TransformPoint(localCenter),
                transform.rotation,
                Vector3.Scale(localSize, transform.lossyScale) * 0.5f);
        }
    }
}
