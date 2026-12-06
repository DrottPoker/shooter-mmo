using System;
using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // The frame's decision of the building cutaway: from where the local player's character
    // stands and where the camera wants to be, which buildings of the World are open and which
    // of their parts are hidden. A building is open while the character is at it, under a
    // storey's footprint or close to one, or while it stands in the camera's way: the line from
    // the camera's focus to where the camera wants to be touches one of its colliders. An open
    // building hides the storeys above the highest one that shows: the one the character stands
    // on, or the one above it while the character climbs toward it and sees over its floor, as
    // long as nothing of that storey but its walls comes between the camera and the character. A
    // wall of a storey from the one the character stands on up to the highest one that shows is
    // cut while it is an outer wall that faces the camera, or while, seen from above, it lies on
    // the line between the character and the camera. A part is a storey root or the cut root of
    // a wall, numbered building by building, each storey before its walls. This class only keeps
    // what the rules need from the frame before: each building's level and the walls that were
    // cut.
    public sealed class BuildingCutawayDecision
    {
        private readonly Building[] buildings;
        private readonly Transform[] partRoots;
        private readonly int[] partParents;
        private readonly bool[] hidden;
        private readonly bool[] passable;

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
            passable = new bool[partRoots.Length];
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

        // Whether the building is open: the character is at it, or it stands in the camera's
        // way.
        public bool IsOpen(int building)
        {
            return buildings[building].Storey >= 0;
        }

        // The highest storey of an open building that shows, or -1 for a building that is not
        // open. The storeys above it are hidden.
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

        // Whether the camera and the pointer pass the part itself: it is hidden, or it is a
        // storey that shows early, above the one the character stands on. Such a storey is over
        // the head of a character that does not stand on it yet, so its floor, railings, and
        // props would come between the camera and the character. A wall of such a storey passes
        // with its storey without passing itself.
        public bool IsPassable(int part)
        {
            return passable[part];
        }

        // The first part with the root, or -1.
        public int IndexOf(Transform root)
        {
            return Array.IndexOf(partRoots, root);
        }

        // Decides the frame for the character's rendered position, the point the camera orbits,
        // and the position the camera wants. True when an open building, its storey, the hidden
        // set, or the passable set changed.
        public bool Decide(Vector3 characterPosition, Vector3 cameraFocus, Vector3 cameraPosition)
        {
            var changed = false;
            var hidesAnything = false;
            for (var index = 0; index < buildings.Length; index++)
            {
                var building = buildings[index];
                var localCharacter = building.Transform.InverseTransformPoint(characterPosition);

                // A building that opens again starts from no level.
                var level = BuildingCutawayRules.LevelAt(building.FloorHeights, building.Storeys, localCharacter, building.Level);
                if (level.Shown > level.Standing && building.Covers(level.Shown, cameraFocus, cameraPosition))
                {
                    // The storey above would cover the character from this side of the camera.
                    level = new BuildingCutawayLevel(level.Standing, level.Standing, level.CameDown);
                }

                var open = BuildingCutawayRules.IsNear(building.Storeys, level.Standing, localCharacter, building.Storey >= 0)
                    || building.StandsInTheWay(cameraFocus, cameraPosition);
                var storey = open ? level.Shown : -1;
                changed |= storey != building.Storey;
                building.Level = open ? level : BuildingCutawayLevel.None;
                var localCamera = open ? building.Transform.InverseTransformPoint(cameraPosition) : Vector3.zero;
                for (var storeyIndex = 0; storeyIndex < building.StoreyParts.Length; storeyIndex++)
                {
                    var storeyHidden = open && storeyIndex > storey;
                    changed |= SetHidden(building.StoreyParts[storeyIndex], storeyHidden);
                    changed |= SetPassable(building.StoreyParts[storeyIndex], open && storeyIndex > level.Standing);
                    hidesAnything |= storeyHidden;
                    var walls = building.Walls[storeyIndex];
                    for (var wallIndex = 0; wallIndex < walls.Length; wallIndex++)
                    {
                        var wall = walls[wallIndex];
                        var cut = open
                            && storeyIndex >= level.Standing
                            && storeyIndex <= storey
                            && ((wall.Exterior
                                    && BuildingCutawayRules.IsOuterWallFacingCamera(
                                        wall.OutsidePoint,
                                        wall.OutwardNormal,
                                        localCamera,
                                        wall.WasCut))
                                || wall.LiesBetweenInPlan(cameraFocus, cameraPosition));
                        wall.WasCut = cut;
                        changed |= SetHidden(wall.Part, cut);
                        changed |= SetPassable(wall.Part, cut);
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
                changed |= SetPassable(index, false);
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

        private bool SetPassable(int part, bool value)
        {
            if (passable[part] == value)
            {
                return false;
            }

            passable[part] = value;
            return true;
        }

        private sealed class Building
        {
            private readonly CutawayBox[] boxes;
            private readonly CutawayBox reach;

            // Per storey, the boxes of its own colliders, without those of its walls' cut parts:
            // its floor, the bases of its walls, its railings, and its props. A mesh collider is
            // among them only for a storey without collider triangles, by the box of its mesh's
            // bounds, which is conservative: it fills a stair opening.
            private readonly CutawayBox[][] ownBoxes;

            // Per storey, its collider triangles in world space: the exact shape of its own mesh
            // colliders.
            private readonly CutawayTriangles[] ownTriangles;

            public Building(BuildingCutaway component, List<Transform> roots, List<int> parents)
            {
                Component = component;
                Transform = component.transform;
                var storeys = component.Storeys;
                Storeys = storeys;
                FloorHeights = new float[storeys.Length];
                StoreyParts = new int[storeys.Length];
                Walls = new Wall[storeys.Length][];
                ownBoxes = new CutawayBox[storeys.Length][];
                ownTriangles = new CutawayTriangles[storeys.Length];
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
                    var cut = new HashSet<Collider>();
                    for (var wallIndex = 0; wallIndex < walls.Length; wallIndex++)
                    {
                        var wall = walls[wallIndex];
                        Walls[storeyIndex][wallIndex] = new Wall(wall, roots.Count, CollectBoxes(wall.CutRoot, null));
                        cut.UnionWith(wall.CutRoot.GetComponentsInChildren<Collider>(true));
                        roots.Add(wall.CutRoot);
                        parents.Add(storeyPart);
                    }

                    var triangles = storey.ColliderTriangles;
                    ownTriangles[storeyIndex] = new CutawayTriangles(triangles, Transform);
                    ownBoxes[storeyIndex] = CollectBoxes(storey.Root, cut, triangles.Length == 0);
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

            // The character's level while the building is open, or none.
            public BuildingCutawayLevel Level { get; set; } = BuildingCutawayLevel.None;

            // The highest storey that shows while the building is open, or -1.
            public int Storey
            {
                get { return Level.Shown; }
            }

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

            // Whether the storey, shown early, would come between the camera and the character:
            // the camera's path from its focus to the position it wants passes within
            // StoreyCoverMargin of one of the storey's own boxes or collider triangles, or within
            // StoreyCoverLeaveMargin for the storey that showed early the frame before. Its walls'
            // cut parts do not count: the walls on that line are cut.
            public bool Covers(int storey, Vector3 cameraFocus, Vector3 cameraPosition)
            {
                var margin = Level.Shown == storey && Level.Standing < storey
                    ? BuildingCutawayRules.StoreyCoverLeaveMargin
                    : BuildingCutawayRules.StoreyCoverMargin;
                var own = ownBoxes[storey];
                for (var index = 0; index < own.Length; index++)
                {
                    if (own[index].Touches(cameraFocus, cameraPosition, margin))
                    {
                        return true;
                    }
                }

                return ownTriangles[storey].Touches(cameraFocus, cameraPosition, margin);
            }

            public void Reset()
            {
                Level = BuildingCutawayLevel.None;
                foreach (var walls in Walls)
                {
                    foreach (var wall in walls)
                    {
                        wall.WasCut = false;
                    }
                }
            }

            // The boxes of the enabled non-trigger colliders below the root, mesh colliders only
            // when asked. With a set, a collider already in it is skipped and each new one is
            // added.
            private static CutawayBox[] CollectBoxes(Transform root, HashSet<Collider> seen, bool meshColliders = true)
            {
                var collected = new List<CutawayBox>();
                foreach (var collider in root.GetComponentsInChildren<Collider>(true))
                {
                    if (collider.enabled
                        && !collider.isTrigger
                        && (meshColliders || !(collider is MeshCollider))
                        && (seen == null || seen.Add(collider)))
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
