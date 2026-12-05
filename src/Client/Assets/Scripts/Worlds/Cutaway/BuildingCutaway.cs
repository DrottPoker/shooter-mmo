using System;
using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    // A wall of a storey that is cut down while it stands between the camera and the
    // character. Its plane is in the building's local space.
    [Serializable]
    public sealed class BuildingCutawayWall
    {
        [SerializeField] private Transform cutRoot;
        [SerializeField] private Vector3 planePoint;
        [SerializeField] private Vector3 planeNormal = Vector3.forward;
        [SerializeField] private float thickness;
        [SerializeField] private bool exterior = true;

        public BuildingCutawayWall(Transform cutRoot, Vector3 planePoint, Vector3 planeNormal, float thickness, bool exterior)
        {
            this.cutRoot = cutRoot;
            this.planePoint = planePoint;
            this.planeNormal = planeNormal;
            this.thickness = thickness;
            this.exterior = exterior;
        }

        // What the cut hides: the wall above the base that stays.
        public Transform CutRoot
        {
            get { return cutRoot; }
        }

        // A point on the plane through the middle of the wall.
        public Vector3 PlanePoint
        {
            get { return planePoint; }
        }

        // The unit normal of the wall's plane; it points out of the building for an exterior wall.
        public Vector3 PlaneNormal
        {
            get { return planeNormal; }
        }

        // How thick the wall is, from face to face; the plane lies halfway between the faces.
        public float Thickness
        {
            get { return thickness; }
        }

        // An exterior wall has the outside on one side; any other wall parts two rooms.
        public bool Exterior
        {
            get { return exterior; }
        }
    }

    // One storey of a building, or its roof: everything below the root is hidden as one while
    // the character stands on a storey below it.
    [Serializable]
    public sealed class BuildingCutawayStorey
    {
        [SerializeField] private Transform root;
        [SerializeField] private float floorHeight;
        [SerializeField] private BuildingCutawayWall[] walls = Array.Empty<BuildingCutawayWall>();

        public BuildingCutawayStorey(Transform root, float floorHeight, BuildingCutawayWall[] walls)
        {
            this.root = root;
            this.floorHeight = floorHeight;
            this.walls = walls ?? Array.Empty<BuildingCutawayWall>();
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

        public BuildingCutawayWall[] Walls
        {
            get { return walls ?? Array.Empty<BuildingCutawayWall>(); }
        }
    }

    // A building that opens above the storey the player's character stands on, as Buildings
    // And Underground in docs/GAME_DESIGN.md decides. It holds values only and does nothing
    // in the game: BuildingCutawayController reads it.
    [DisallowMultipleComponent]
    public sealed class BuildingCutaway : MonoBehaviour
    {
        [SerializeField] private Bounds interior;
        [SerializeField] private BuildingCutawayStorey[] storeys = Array.Empty<BuildingCutawayStorey>();

        // The space of the building in its local space, out to the outer faces of its walls
        // and up to its top. A character in it is inside the building.
        public Bounds Interior
        {
            get { return interior; }
        }

        // The storeys from the ground up, the roof last.
        public BuildingCutawayStorey[] Storeys
        {
            get { return storeys ?? Array.Empty<BuildingCutawayStorey>(); }
        }

        public void Configure(Bounds interiorBounds, BuildingCutawayStorey[] storeysFromTheGroundUp)
        {
            interior = interiorBounds;
            storeys = storeysFromTheGroundUp ?? Array.Empty<BuildingCutawayStorey>();
        }

        public bool TryValidate(out string error)
        {
            if (interior.size.x <= 0f || interior.size.y <= 0f || interior.size.z <= 0f)
            {
                error = "The interior needs a size.";
                return false;
            }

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

                foreach (var wall in storey.Walls)
                {
                    if (wall == null || wall.CutRoot == null || !wall.CutRoot.IsChildOf(storey.Root))
                    {
                        error = "A wall of storey " + index + " needs a cut root below the storey.";
                        return false;
                    }

                    if (Mathf.Abs(wall.PlaneNormal.sqrMagnitude - 1f) > 0.001f)
                    {
                        error = "A wall of storey " + index + " needs a unit normal.";
                        return false;
                    }

                    if (!(wall.Thickness > 0f))
                    {
                        error = "A wall of storey " + index + " needs a thickness.";
                        return false;
                    }
                }
            }

            error = string.Empty;
            return true;
        }
    }
}
