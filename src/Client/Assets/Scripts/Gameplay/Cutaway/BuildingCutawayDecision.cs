using System;
using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // The frame's decision of the building cutaway: from where the local player's character
    // stands and where the camera wants to be, which buildings of the World are open and which
    // of their parts are hidden. A building is open while the character is inside it, under a
    // storey's footprint, or while it stands in the camera's way: the line from the camera's
    // focus to where the camera wants to be touches one of its colliders. An open building hides
    // the storeys above the one the character is level with. A wall of that storey is cut while
    // it is an outer wall that faces the camera, or while, seen from above, it lies on the line
    // between the character and the camera. A part is a storey root or the cut root of a wall,
    // numbered building by building, each storey before its walls. This class only keeps what
    // the rules need from the frame before: each building's storey and the walls that were cut.
    public sealed class BuildingCutawayDecision
    {
        private readonly Building[] buildings;
        private readonly Transform[] partRoots;
        private readonly int[] partParents;
        private readonly bool[] hidden;

        // Only valid buildings; see BuildingCutaway.TryValidate. The colliders that are enabled
        // below a building's storeys now are the space it takes in the camera's way.
        public BuildingCutawayDecision(IReadOnlyList<BuildingCutaway> validBuildings)
        {
            var count = validBuildings != null ? validBuildings.Count : 0;
            buildings = new Building[count];
            var roots = new List<Transform>();
            var parents = new List<int>();
            for (var index = 0; index < count; index++)
            {
                buildings[index] = new Building(validBuildings[index], roots, parents);
            }

            partRoots = roots.ToArray();
            partParents = parents.ToArray();
            hidden = new bool[partRoots.Length];
        }

        public int BuildingCount
        {
            get { return buildings.Length; }
        }

        public int PartCount
        {
            get { return partRoots.Length; }
        }

        // Whether any part is hidden.
        public bool HidesAnything { get; private set; }

        public BuildingCutaway BuildingAt(int building)
        {
            return buildings[building].Component;
        }

        // Whether the building is open: the character stands in it, or it stands in the
        // camera's way.
        public bool IsOpen(int building)
        {
            return buildings[building].Storey >= 0;
        }

        // The storey of an open building that the character is level with, or -1 for a building
        // that is not open. The storeys above it are hidden.
        public int StoreyOf(int building)
        {
            return buildings[building].Storey;
        }

        public Transform PartRoot(int part)
        {
            return partRoots[part];
        }

        // The storey part a wall part belongs to, or -1 for a storey.
        public int ParentOf(int part)
        {
            return partParents[part];
        }

        // Whether the decision hides the part itself; a wall of a hidden storey is hidden with
        // its storey without being hidden itself.
        public bool IsHidden(int part)
        {
            return hidden[part];
        }

        // The first part with the root, or -1.
        public int IndexOf(Transform root)
        {
            return Array.IndexOf(partRoots, root);
        }

        // Decides the frame for the character's rendered position, the point the camera orbits,
        // and the position the camera wants. True when an open building, its storey, or the
        // hidden set changed.
        public bool Decide(Vector3 characterPosition, Vector3 cameraFocus, Vector3 cameraPosition)
        {
            var changed = false;
            var hidesAnything = false;
            for (var index = 0; index < buildings.Length; index++)
            {
                var building = buildings[index];
                var localCharacter = building.Transform.InverseTransformPoint(characterPosition);

                // A building that opens again starts from no storey.
                var level = BuildingCutawayRules.StoreyAt(building.FloorHeights, localCharacter.y, building.Storey);
                var open = BuildingCutawayRules.IsInside(building.Storeys, level, localCharacter)
                    || building.StandsInTheWay(cameraFocus, cameraPosition);
                var storey = open ? level : -1;
                changed |= storey != building.Storey;
                building.Storey = storey;
                var localCamera = open ? building.Transform.InverseTransformPoint(cameraPosition) : Vector3.zero;
                for (var storeyIndex = 0; storeyIndex < building.StoreyParts.Length; storeyIndex++)
                {
                    var storeyHidden = open && storeyIndex > storey;
                    changed |= SetHidden(building.StoreyParts[storeyIndex], storeyHidden);
                    hidesAnything |= storeyHidden;
                    var walls = building.Walls[storeyIndex];
                    for (var wallIndex = 0; wallIndex < walls.Length; wallIndex++)
                    {
                        var wall = walls[wallIndex];
                        var cut = open
                            && storeyIndex == storey
                            && ((wall.Exterior
                                    && BuildingCutawayRules.IsOuterWallFacingCamera(
                                        wall.OutsidePoint,
                                        wall.OutwardNormal,
                                        localCamera,
                                        wall.WasCut))
                                || wall.LiesBetweenInPlan(cameraFocus, cameraPosition));
                        wall.WasCut = cut;
                        changed |= SetHidden(wall.Part, cut);
                        hidesAnything |= cut;
                    }
                }
            }

            HidesAnything = hidesAnything;
            return changed;
        }

        // Closes every building and shows everything. True when anything changed.
        public bool Clear()
        {
            var changed = false;
            HidesAnything = false;
            for (var index = 0; index < hidden.Length; index++)
            {
                changed |= SetHidden(index, false);
            }

            for (var index = 0; index < buildings.Length; index++)
            {
                changed |= buildings[index].Storey >= 0;
                buildings[index].Reset();
            }

            return changed;
        }

        private bool SetHidden(int part, bool value)
        {
            if (hidden[part] == value)
            {
                return false;
            }

            hidden[part] = value;
            return true;
        }

        private sealed class Building
        {
            private readonly CutawayBox[] boxes;
            private readonly CutawayBox reach;

            public Building(BuildingCutaway component, List<Transform> roots, List<int> parents)
            {
                Component = component;
                Transform = component.transform;
                var storeys = component.Storeys;
                Storeys = storeys;
                FloorHeights = new float[storeys.Length];
                StoreyParts = new int[storeys.Length];
                Walls = new Wall[storeys.Length][];
                var colliders = new HashSet<Collider>();
                var collected = new List<CutawayBox>();
                for (var storeyIndex = 0; storeyIndex < storeys.Length; storeyIndex++)
                {
                    var storey = storeys[storeyIndex];
                    FloorHeights[storeyIndex] = storey.FloorHeight;
                    var storeyPart = roots.Count;
                    StoreyParts[storeyIndex] = storeyPart;
                    roots.Add(storey.Root);
                    parents.Add(-1);
                    var walls = storey.Walls;
                    Walls[storeyIndex] = new Wall[walls.Length];
                    for (var wallIndex = 0; wallIndex < walls.Length; wallIndex++)
                    {
                        var wall = walls[wallIndex];
                        Walls[storeyIndex][wallIndex] = new Wall(wall, roots.Count, CollectBoxes(wall.CutRoot, null));
                        roots.Add(wall.CutRoot);
                        parents.Add(storeyPart);
                    }

                    collected.AddRange(CollectBoxes(storey.Root, colliders));
                }

                boxes = collected.ToArray();
                reach = CutawayBox.Around(boxes);
            }

            public BuildingCutaway Component { get; }

            public Transform Transform { get; }

            public BuildingCutawayStorey[] Storeys { get; }

            public float[] FloorHeights { get; }

            public int[] StoreyParts { get; }

            public Wall[][] Walls { get; }

            // The storey the character is level with while the building is open, or -1.
            public int Storey { get; set; } = -1;

            // Whether the camera's path from its focus to the position it wants touches a
            // collider of the building.
            public bool StandsInTheWay(Vector3 cameraFocus, Vector3 cameraPosition)
            {
                if (boxes.Length == 0 || !reach.Touches(cameraFocus, cameraPosition, BuildingCutawayRules.CameraPathMargin))
                {
                    return false;
                }

                for (var index = 0; index < boxes.Length; index++)
                {
                    if (boxes[index].Touches(cameraFocus, cameraPosition, BuildingCutawayRules.CameraPathMargin))
                    {
                        return true;
                    }
                }

                return false;
            }

            public void Reset()
            {
                Storey = -1;
                foreach (var walls in Walls)
                {
                    foreach (var wall in walls)
                    {
                        wall.WasCut = false;
                    }
                }
            }

            // The boxes of the enabled non-trigger colliders below the root. With a set, a
            // collider already in it is skipped and each new one is added.
            private static CutawayBox[] CollectBoxes(Transform root, HashSet<Collider> seen)
            {
                var collected = new List<CutawayBox>();
                foreach (var collider in root.GetComponentsInChildren<Collider>(true))
                {
                    if (collider.enabled && !collider.isTrigger && (seen == null || seen.Add(collider)))
                    {
                        collected.Add(CutawayBox.FromCollider(collider));
                    }
                }

                return collected.ToArray();
            }
        }

        private sealed class Wall
        {
            private readonly CutawayBox[] boxes;

            public Wall(BuildingCutawayWall wall, int part, CutawayBox[] boxes)
            {
                Exterior = wall.Exterior;
                OutsidePoint = wall.OutsidePoint;
                OutwardNormal = wall.OutwardNormal;
                Part = part;
                this.boxes = boxes;
            }

            public bool Exterior { get; }

            public Vector3 OutsidePoint { get; }

            public Vector3 OutwardNormal { get; }

            public int Part { get; }

            public bool WasCut { get; set; }

            // Whether, seen from above, the camera's path from its focus to the position it
            // wants passes within CameraPathMargin of a collider of the wall's cut part: the wall
            // lies on the line between the character and the camera. A lintel lies over its
            // doorway in plan, so a character in the doorway is always on that line.
            public bool LiesBetweenInPlan(Vector3 cameraFocus, Vector3 cameraPosition)
            {
                for (var index = 0; index < boxes.Length; index++)
                {
                    if (boxes[index].TouchesInPlan(cameraFocus, cameraPosition, BuildingCutawayRules.CameraPathMargin))
                    {
                        return true;
                    }
                }

                return false;
            }
        }
    }
}
