using System;
using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    // A wall of a storey that is cut down while it stands between the camera and the character.
    // An outer wall also holds the plane it faces the outside with, in the building's local
    // space; a partition between two rooms has none. A curved outer wall is several pieces, each
    // with the tangent plane at its middle.
    [Serializable]
    public sealed class BuildingCutawayWall
    {
        [SerializeField] private Transform cutRoot;
        [SerializeField] private bool exterior;
        [SerializeField] private Vector3 outsidePoint;
        [SerializeField] private Vector3 outwardNormal;

        // A partition.
        public BuildingCutawayWall(Transform cutRoot)
        {
            this.cutRoot = cutRoot;
        }

        // An outer wall.
        public BuildingCutawayWall(Transform cutRoot, Vector3 outsidePoint, Vector3 outwardNormal)
        {
            this.cutRoot = cutRoot;
            exterior = true;
            this.outsidePoint = outsidePoint;
            this.outwardNormal = outwardNormal;
        }

        // What the cut hides: the wall above the base that stays. Its colliders are the space
        // the wall takes in plan.
        public Transform CutRoot
        {
            get { return cutRoot; }
        }

        // Whether the wall faces the outside of the building.
        public bool Exterior
        {
            get { return exterior; }
        }

        // A point on the outer face of an outer wall.
        public Vector3 OutsidePoint
        {
            get { return outsidePoint; }
        }

        // The unit normal of an outer wall's outer face, pointing out of the building.
        public Vector3 OutwardNormal
        {
            get { return outwardNormal; }
        }
    }

    // One storey of a building, or its roof: everything below the root is hidden as one while
    // the building is open and the character is level with a storey below it.
    [Serializable]
    public sealed class BuildingCutawayStorey
    {
        [SerializeField] private Transform root;
        [SerializeField] private float floorHeight;
        [SerializeField] private Vector2[] footprint = Array.Empty<Vector2>();
        [SerializeField] private BuildingCutawayWall[] walls = Array.Empty<BuildingCutawayWall>();
        [SerializeField] private Vector3[] colliderTriangles = Array.Empty<Vector3>();

        public BuildingCutawayStorey(
            Transform root,
            float floorHeight,
            Vector2[] footprint,
            BuildingCutawayWall[] walls,
            Vector3[] colliderTriangles = null)
        {
            this.root = root;
            this.floorHeight = floorHeight;
            this.footprint = footprint ?? Array.Empty<Vector2>();
            this.walls = walls ?? Array.Empty<BuildingCutawayWall>();
            this.colliderTriangles = colliderTriangles ?? Array.Empty<Vector3>();
        }

        public Transform Root
        {
            get { return root; }
        }

        // The height of the floor a character stands on, in the building's local space. For a
        // roof, the height of its underside.
        public float FloorHeight
        {
            get { return floorHeight; }
        }

        // The storey's outline seen from above, out to the outer faces of its walls, without
        // overhangs and with the openings in its floor, as triangles in the building's local XZ
        // plane: three points per triangle, x for local X and y for local Z, in any winding.
        public Vector2[] Footprint
        {
            get { return footprint ?? Array.Empty<Vector2>(); }
        }

        public BuildingCutawayWall[] Walls
        {
            get { return walls ?? Array.Empty<BuildingCutawayWall>(); }
        }

        // The triangles of the storey's own mesh colliders, those below its root and below no
        // wall's cut root, as three points per triangle in the building's local space, or none.
        // A collider's mesh is not readable at runtime, so the import stores what the test of
        // whether the storey covers the character needs.
        public Vector3[] ColliderTriangles
        {
            get { return colliderTriangles ?? Array.Empty<Vector3>(); }
        }
    }

    // A building that opens above the storey the player's character is level with, while the
    // character stands in it or it stands in the camera's way, as Buildings And Underground in
    // docs/GAME_DESIGN.md decides. It holds values only and does nothing in the game:
    // BuildingCutawayController reads it.
    [DisallowMultipleComponent]
    public sealed class BuildingCutaway : MonoBehaviour
    {
        [SerializeField] private BuildingCutawayStorey[] storeys = Array.Empty<BuildingCutawayStorey>();

        // The storeys from the ground up, the roof last.
        public BuildingCutawayStorey[] Storeys
        {
            get { return storeys ?? Array.Empty<BuildingCutawayStorey>(); }
        }

        public void Configure(BuildingCutawayStorey[] storeysFromTheGroundUp)
        {
            storeys = storeysFromTheGroundUp ?? Array.Empty<BuildingCutawayStorey>();
        }

        public bool TryValidate(out string error)
        {
            var all = Storeys;
            if (all.Length < 2)
            {
                error = "A building needs a storey and something above it, such as a roof.";
                return false;
            }

            for (var index = 0; index < all.Length; index++)
            {
                var storey = all[index];
                if (storey == null || storey.Root == null || !storey.Root.IsChildOf(transform))
                {
                    error = "Storey " + index + " needs a root below the building.";
                    return false;
                }

                if (index > 0 && storey.FloorHeight <= all[index - 1].FloorHeight)
                {
                    error = "Storey " + index + " must lie above the storey below it.";
                    return false;
                }

                var footprint = storey.Footprint;
                if (footprint.Length == 0 || footprint.Length % 3 != 0)
                {
                    error = "Storey " + index + " needs a footprint of whole triangles.";
                    return false;
                }

                if (storey.ColliderTriangles.Length % 3 != 0)
                {
                    error = "Storey " + index + " needs collider triangles of three points each.";
                    return false;
                }

                foreach (var wall in storey.Walls)
                {
                    if (!TryValidateWall(wall, storey, index, out error))
                    {
                        return false;
                    }
                }
            }

            error = string.Empty;
            return true;
        }

        private static bool TryValidateWall(BuildingCutawayWall wall, BuildingCutawayStorey storey, int index, out string error)
        {
            if (wall == null || wall.CutRoot == null || !wall.CutRoot.IsChildOf(storey.Root))
            {
                error = "A wall of storey " + index + " needs a cut root below the storey.";
                return false;
            }

            if (wall.Exterior && Mathf.Abs(wall.OutwardNormal.sqrMagnitude - 1f) > 0.001f)
            {
                error = "An outer wall of storey " + index + " needs a unit normal.";
                return false;
            }

            foreach (var collider in wall.CutRoot.GetComponentsInChildren<Collider>(true))
            {
                if (collider.enabled && !collider.isTrigger)
                {
                    error = string.Empty;
                    return true;
                }
            }

            error = "A wall of storey " + index + " needs an enabled collider below its cut root.";
            return false;
        }
    }
}
