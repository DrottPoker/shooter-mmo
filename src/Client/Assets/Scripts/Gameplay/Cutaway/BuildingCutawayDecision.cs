using System;
using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // The frame's decision of the building cutaway: from where the local player's character
    // stands and where the camera wants to be, which parts of the World's buildings are hidden.
    // A part is a storey root or the cut root of a wall, numbered building by building, each
    // storey before its walls. The rules themselves are BuildingCutawayRules; this class only
    // keeps what they need from the frame before, the storey and the walls that were cut.
    public sealed class BuildingCutawayDecision
    {
        private readonly Building[] buildings;
        private readonly Transform[] partRoots;
        private readonly int[] partParents;
        private readonly bool[] hidden;
        private int openBuilding = -1;
        private int playerStorey = -1;

        // Only valid buildings; see BuildingCutaway.TryValidate.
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

        public int PartCount
        {
            get { return partRoots.Length; }
        }

        // The building the character stands in, or null.
        public BuildingCutaway OpenBuilding
        {
            get { return openBuilding >= 0 ? buildings[openBuilding].Component : null; }
        }

        // The storey of the open building the character stands on, or -1.
        public int PlayerStorey
        {
            get { return playerStorey; }
        }

        // Whether any part is hidden.
        public bool HidesAnything { get; private set; }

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

        // Decides the frame for the character's rendered position and the camera's desired
        // position. True when the hidden set changed.
        public bool Decide(Vector3 characterPosition, Vector3 cameraPosition)
        {
            var open = -1;
            var localCharacter = Vector3.zero;
            for (var index = 0; index < buildings.Length; index++)
            {
                var building = buildings[index];
                var local = building.Transform.InverseTransformPoint(characterPosition);
                if (open < 0 && BuildingCutawayRules.Contains(building.Interior, local))
                {
                    open = index;
                    localCharacter = local;
                }
                else
                {
                    // A building entered again starts from no storey.
                    building.PreviousStorey = -1;
                }
            }

            if (open < 0)
            {
                return Clear();
            }

            var opened = buildings[open];
            var storey = BuildingCutawayRules.StoreyAt(opened.FloorHeights, localCharacter.y, opened.PreviousStorey);
            opened.PreviousStorey = storey;
            var localCamera = opened.Transform.InverseTransformPoint(cameraPosition);
            var changed = open != openBuilding || storey != playerStorey;
            openBuilding = open;
            playerStorey = storey;
            var hidesAnything = false;
            for (var index = 0; index < buildings.Length; index++)
            {
                var building = buildings[index];
                var isOpen = index == open;
                for (var storeyIndex = 0; storeyIndex < building.StoreyParts.Length; storeyIndex++)
                {
                    var storeyHidden = isOpen && storeyIndex > storey;
                    changed |= SetHidden(building.StoreyParts[storeyIndex], storeyHidden);
                    hidesAnything |= storeyHidden;
                    var walls = building.Walls[storeyIndex];
                    for (var wallIndex = 0; wallIndex < walls.Length; wallIndex++)
                    {
                        var wall = walls[wallIndex];
                        var cut = isOpen
                            && storeyIndex == storey
                            && BuildingCutawayRules.IsWallCut(
                                wall.PlanePoint,
                                wall.PlaneNormal,
                                wall.Thickness,
                                wall.Exterior,
                                localCharacter,
                                localCamera,
                                wall.WasCut);
                        wall.WasCut = cut;
                        changed |= SetHidden(wall.Part, cut);
                        hidesAnything |= cut;
                    }
                }
            }

            HidesAnything = hidesAnything;
            return changed;
        }

        // Shows everything, as outside every building. True when the hidden set changed.
        public bool Clear()
        {
            var changed = openBuilding >= 0;
            openBuilding = -1;
            playerStorey = -1;
            HidesAnything = false;
            for (var index = 0; index < hidden.Length; index++)
            {
                changed |= SetHidden(index, false);
            }

            for (var index = 0; index < buildings.Length; index++)
            {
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
            public Building(BuildingCutaway component, List<Transform> roots, List<int> parents)
            {
                Component = component;
                Transform = component.transform;
                Interior = component.Interior;
                var storeys = component.Storeys;
                FloorHeights = new float[storeys.Length];
                StoreyParts = new int[storeys.Length];
                Walls = new Wall[storeys.Length][];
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
                        Walls[storeyIndex][wallIndex] = new Wall(wall, roots.Count);
                        roots.Add(wall.CutRoot);
                        parents.Add(storeyPart);
                    }
                }
            }

            public BuildingCutaway Component { get; }

            public Transform Transform { get; }

            public Bounds Interior { get; }

            public float[] FloorHeights { get; }

            public int[] StoreyParts { get; }

            public Wall[][] Walls { get; }

            public int PreviousStorey { get; set; } = -1;

            public void Reset()
            {
                PreviousStorey = -1;
                foreach (var walls in Walls)
                {
                    foreach (var wall in walls)
                    {
                        wall.WasCut = false;
                    }
                }
            }
        }

        private sealed class Wall
        {
            public Wall(BuildingCutawayWall wall, int part)
            {
                PlanePoint = wall.PlanePoint;
                PlaneNormal = wall.PlaneNormal;
                Thickness = wall.Thickness;
                Exterior = wall.Exterior;
                Part = part;
            }

            public Vector3 PlanePoint { get; }

            public Vector3 PlaneNormal { get; }

            public float Thickness { get; }

            public bool Exterior { get; }

            public int Part { get; }

            public bool WasCut { get; set; }
        }
    }
}
