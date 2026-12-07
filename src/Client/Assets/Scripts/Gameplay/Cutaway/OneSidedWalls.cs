using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // The one-sided walls of one World scene, which never change while it is loaded: the walls
    // and panels of dark on the boundary of an underground room, each drawn on its face toward
    // the room only. A pointer ray stops on such a wall only where it meets the drawn face from
    // its front, which is where the player sees the wall; anywhere else the wall is not drawn,
    // so the ray goes on behind its box. The composition root makes one per World scene.
    public sealed class OneSidedWalls
    {
        // A hit this close to a wall's box lies in it, and one this close to the drawn face's
        // plane lies on that face.
        public const float Tolerance = 0.05f;

        // A ray that passes a wall goes on this far behind its box.
        public const float ResumeBeyondWall = 0.01f;

        private readonly List<Wall> walls = new List<Wall>();

        public OneSidedWalls()
        {
        }

        public OneSidedWalls(IReadOnlyList<OneSidedWall> sceneWalls)
        {
            for (var index = 0; sceneWalls != null && index < sceneWalls.Count; index++)
            {
                var wall = sceneWalls[index];
                var collider = wall != null ? wall.GetComponent<BoxCollider>() : null;
                if (collider != null)
                {
                    Add(CutawayBox.FromCollider(collider), wall.transform.rotation * wall.Face);
                }
            }
        }

        public int Count
        {
            get { return walls.Count; }
        }

        // Adds a wall: its box and the outward normal of its drawn face, along one of the box's
        // axes, both in world space.
        public void Add(CutawayBox box, Vector3 face)
        {
            var normal = face.normalized;
            var local = Quaternion.Inverse(box.Rotation) * normal;
            var reach = (Mathf.Abs(local.x) * box.HalfExtents.x)
                + (Mathf.Abs(local.y) * box.HalfExtents.y)
                + (Mathf.Abs(local.z) * box.HalfExtents.z);
            walls.Add(new Wall(box, normal, reach));
        }

        // When the point at the hit distance along the ray lies in a wall's box but not on its
        // drawn face met from the front, the distance at which the ray leaves that box, a little
        // beyond it, so a query can go on from there. The direction need not be a unit vector.
        public bool TryPass(Vector3 origin, Vector3 direction, float hitDistance, out float resumeDistance)
        {
            resumeDistance = 0f;
            if (walls.Count == 0)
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
            for (var index = 0; index < walls.Count; index++)
            {
                var wall = walls[index];
                if (!wall.Box.Contains(point, Tolerance))
                {
                    continue;
                }

                // The drawn face stops the ray where the ray comes from its front.
                var depth = Vector3.Dot(point - wall.Box.Center, wall.Face) - wall.Reach;
                if (Mathf.Abs(depth) <= Tolerance && Vector3.Dot(unit, wall.Face) < 0f)
                {
                    return false;
                }

                if (!wall.Box.TryGetExit(origin, unit, out var exit))
                {
                    continue;
                }

                var resume = exit + ResumeBeyondWall;
                if (resume > hitDistance && (!found || resume > resumeDistance))
                {
                    resumeDistance = resume;
                    found = true;
                }
            }

            return found;
        }

        private readonly struct Wall
        {
            public Wall(CutawayBox box, Vector3 face, float reach)
            {
                Box = box;
                Face = face;
                Reach = reach;
            }

            public CutawayBox Box { get; }

            public Vector3 Face { get; }

            // How far the drawn face lies from the box's center along its normal.
            public float Reach { get; }
        }
    }
}
