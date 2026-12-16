using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // The undrawn boxes of the surface and its current underground room. A one-sided wall has a front face
    // toward the room, and the movement barriers that close the rock above a room's low walls. A
    // pointer ray stops on a one-sided wall only where it meets the front face from its front,
    // which is where the room ends for the player, and never on a barrier, which the player does
    // not see; anywhere else the ray goes on behind the box. The composition root makes one per
    // World scene.
    public sealed class UndrawnBoxes
    {
        // A hit this close to a box lies in it, and one this close to a front face's plane lies
        // on that face.
        public const float Tolerance = 0.05f;

        // A ray that passes a wall goes on this far behind it.
        public const float ResumeBeyondBox = 0.01f;

        // A ray that passes a barrier goes on where it leaves the barrier's box shrunk by this
        // much on every side: a point that a raycast counts as inside the barrier despite
        // rounding, so it ignores the barrier and meets what lies at the barrier's far face,
        // such as the top of the wall below it.
        public const float InsideBarrier = 0.005f;

        private readonly List<Undrawn> boxes = new List<Undrawn>();
        private readonly int surfaceCount;

        public UndrawnBoxes()
        {
        }

        public UndrawnBoxes(IReadOnlyList<OneSidedWall> sceneWalls, IReadOnlyList<MovementBarrier> sceneBarriers)
        {
            Append(sceneWalls, sceneBarriers);
            surfaceCount = boxes.Count;
        }

        public void SetStreamedRoom(RoomCutaway room)
        {
            boxes.RemoveRange(surfaceCount, boxes.Count - surfaceCount);
            if (room != null)
            {
                Append(room.GetComponentsInChildren<OneSidedWall>(true), room.GetComponentsInChildren<MovementBarrier>(true));
            }
        }

        private void Append(IReadOnlyList<OneSidedWall> sceneWalls, IReadOnlyList<MovementBarrier> sceneBarriers)
        {
            for (var index = 0; sceneWalls != null && index < sceneWalls.Count; index++)
            {
                var wall = sceneWalls[index];
                var collider = wall != null ? wall.GetComponent<BoxCollider>() : null;
                if (collider != null)
                {
                    AddWall(CutawayBox.FromCollider(collider), wall.transform.rotation * wall.Face);
                }
            }

            for (var index = 0; sceneBarriers != null && index < sceneBarriers.Count; index++)
            {
                var barrier = sceneBarriers[index];
                if (barrier != null)
                {
                    AddBarrier(CutawayBox.FromLocal(barrier.transform, barrier.Center, barrier.Size));
                }
            }
        }

        public int Count
        {
            get { return boxes.Count; }
        }

        // Adds a one-sided wall: its box and the outward normal of its front face, along one of
        // the box's axes, both in world space.
        public void AddWall(CutawayBox box, Vector3 face)
        {
            var normal = face.normalized;
            var local = Quaternion.Inverse(box.Rotation) * normal;
            var reach = (Mathf.Abs(local.x) * box.HalfExtents.x)
                + (Mathf.Abs(local.y) * box.HalfExtents.y)
                + (Mathf.Abs(local.z) * box.HalfExtents.z);
            boxes.Add(new Undrawn(box, normal, reach));
        }

        // Adds a movement barrier's box in world space, which has no front face.
        public void AddBarrier(CutawayBox box)
        {
            boxes.Add(new Undrawn(box, Vector3.zero, 0f));
        }

        // When the point at the hit distance along the ray lies in an undrawn box but not on a
        // wall's front face met from the front, the distance from which a query goes on: a
        // little beyond where the ray leaves a wall, and just inside where it leaves a barrier.
        // A barrier that the ray crosses only within InsideBarrier of its surface is not passed.
        // Each box's resume distance is fixed along the ray and lies beyond the hit, so a ray
        // passes each box at most once. The direction need not be a unit vector.
        public bool TryPass(Vector3 origin, Vector3 direction, float hitDistance, out float resumeDistance)
        {
            resumeDistance = 0f;
            if (boxes.Count == 0)
            {
                return false;
            }

            var unit = direction.normalized;
            if (unit.sqrMagnitude <= 0f)
            {
                return false;
            }

            var point = origin + (unit * hitDistance);
            var found = false;
            for (var index = 0; index < boxes.Count; index++)
            {
                var undrawn = boxes[index];
                if (!undrawn.Box.Contains(point, Tolerance))
                {
                    continue;
                }

                float resume;
                if (undrawn.HasFace)
                {
                    // A wall's front face stops the ray where the ray comes from its front.
                    var depth = Vector3.Dot(point - undrawn.Box.Center, undrawn.Face) - undrawn.Reach;
                    if (Mathf.Abs(depth) <= Tolerance && Vector3.Dot(unit, undrawn.Face) < 0f)
                    {
                        return false;
                    }

                    if (!undrawn.Box.TryGetExit(origin, unit, out var exit))
                    {
                        continue;
                    }

                    resume = exit + ResumeBeyondBox;
                }
                else
                {
                    // Beyond the barrier the ray could start inside the wall below it, which a
                    // raycast would then ignore, so it resumes just inside the barrier instead.
                    if (!undrawn.Box.TryGetSpan(origin, unit, InsideBarrier, out _, out var insideExit))
                    {
                        continue;
                    }

                    resume = insideExit;
                }

                if (resume > hitDistance && (!found || resume > resumeDistance))
                {
                    resumeDistance = resume;
                    found = true;
                }
            }

            return found;
        }

        private readonly struct Undrawn
        {
            public Undrawn(CutawayBox box, Vector3 face, float reach)
            {
                Box = box;
                Face = face;
                Reach = reach;
            }

            public CutawayBox Box { get; }

            // The outward normal of a wall's front face; zero for a barrier, which has none.
            public Vector3 Face { get; }

            public bool HasFace
            {
                get { return Face.sqrMagnitude > 0f; }
            }

            // How far a wall's front face lies from the box's center along its normal.
            public float Reach { get; }
        }
    }
}
