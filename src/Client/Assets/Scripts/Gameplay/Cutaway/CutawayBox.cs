using System.Collections.Generic;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // An oriented box in world space: the space that a collider of a building part takes.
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

        // Whether the straight line between the two points passes through the box or no farther
        // than the margin outside a face of it. The box grows by the margin along every axis,
        // so beside an edge or a corner it reaches a little farther than the margin.
        public bool Touches(Vector3 from, Vector3 to, float margin)
        {
            return SegmentTouches(from, to, margin, 1);
        }

        // Whether the line between the two points passes the box or no farther than the margin
        // outside a side of it, seen from above: as Touches, but as if the box reached
        // infinitely far up and down. It reads the box's own X and Z axes, so it expects an
        // upright box whose Y axis is vertical; for a tilted box it projects along the box's Y.
        public bool TouchesInPlan(Vector3 from, Vector3 to, float margin)
        {
            return SegmentTouches(from, to, margin, 2);
        }

        // The box with its axes along the world's that holds every one of the boxes.
        public static CutawayBox Around(IReadOnlyList<CutawayBox> boxes)
        {
            if (boxes == null || boxes.Count == 0)
            {
                return new CutawayBox(Vector3.zero, Quaternion.identity, Vector3.zero);
            }

            var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            for (var index = 0; index < boxes.Count; index++)
            {
                var box = boxes[index];
                var right = box.Rotation * Vector3.right;
                var up = box.Rotation * Vector3.up;
                var forward = box.Rotation * Vector3.forward;
                var reach = new Vector3(
                    (Mathf.Abs(right.x) * box.HalfExtents.x) + (Mathf.Abs(up.x) * box.HalfExtents.y) + (Mathf.Abs(forward.x) * box.HalfExtents.z),
                    (Mathf.Abs(right.y) * box.HalfExtents.x) + (Mathf.Abs(up.y) * box.HalfExtents.y) + (Mathf.Abs(forward.y) * box.HalfExtents.z),
                    (Mathf.Abs(right.z) * box.HalfExtents.x) + (Mathf.Abs(up.z) * box.HalfExtents.y) + (Mathf.Abs(forward.z) * box.HalfExtents.z));
                min = Vector3.Min(min, box.Center - reach);
                max = Vector3.Max(max, box.Center + reach);
            }

            return new CutawayBox((min + max) * 0.5f, Quaternion.identity, (max - min) * 0.5f);
        }

        // The distance along the ray at which it leaves the box. False when the ray misses the box
        // or leaves it behind its origin. The direction must be a unit vector.
        public bool TryGetExit(Vector3 origin, Vector3 direction, out float distance)
        {
            return TryGetSpan(origin, direction, 0f, out _, out distance);
        }

        // The distances along the ray at which its line enters and leaves the box shrunk by the
        // inset on every side; the entry lies behind the origin when the origin is inside. False
        // when the line misses that box, leaves it behind its origin, or the inset leaves no box.
        // The direction must be a unit vector.
        public bool TryGetSpan(Vector3 origin, Vector3 direction, float inset, out float entry, out float exit)
        {
            var localOrigin = inverseRotation * (origin - Center);
            var localDirection = inverseRotation * direction;
            entry = float.NegativeInfinity;
            exit = float.PositiveInfinity;
            for (var axis = 0; axis < 3; axis++)
            {
                var start = localOrigin[axis];
                var step = localDirection[axis];
                var half = HalfExtents[axis] - inset;
                if (half < 0f)
                {
                    return false;
                }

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

            return exit >= 0f;
        }

        // The segment test of Touches over the box's axes 0, 1, 2 with a stride of 1, or of
        // TouchesInPlan over X and Z with a stride of 2.
        private bool SegmentTouches(Vector3 from, Vector3 to, float margin, int axisStride)
        {
            var start = inverseRotation * (from - Center);
            var step = inverseRotation * (to - from);
            var entry = 0f;
            var exit = 1f;
            for (var axis = 0; axis < 3; axis += axisStride)
            {
                var half = HalfExtents[axis] + margin;
                if (Mathf.Abs(step[axis]) < ParallelEpsilon)
                {
                    if (Mathf.Abs(start[axis]) > half)
                    {
                        return false;
                    }

                    continue;
                }

                var near = (-half - start[axis]) / step[axis];
                var far = (half - start[axis]) / step[axis];
                entry = Mathf.Max(entry, Mathf.Min(near, far));
                exit = Mathf.Min(exit, Mathf.Max(near, far));
                if (entry > exit)
                {
                    return false;
                }
            }

            return true;
        }

        // The box with the center and size in the transform's own space, in world space now.
        public static CutawayBox FromLocal(Transform transform, Vector3 localCenter, Vector3 localSize)
        {
            return new CutawayBox(
                transform.TransformPoint(localCenter),
                transform.rotation,
                Vector3.Scale(localSize, transform.lossyScale) * 0.5f);
        }
    }
}
