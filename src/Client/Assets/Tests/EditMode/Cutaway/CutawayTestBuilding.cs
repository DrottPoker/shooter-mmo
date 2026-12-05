using System;
using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // A small building of cube primitives for the cutaway tests: a ground storey and an upper
    // storey of 3 m, each with four exterior walls whose upper 2 m are cut down, a partition
    // across the ground storey at local x 0, and a roof slab from 6 m to 6.2 m that overhangs the
    // walls by 0.2 m. The building is 10 m along x and 8 m along z; its interior reaches from the
    // ground to 8 m. Every cube draws with one URP Lit material and has its box collider.
    internal sealed class CutawayTestBuilding : IDisposable
    {
        public const float UpperFloor = 3f;
        public const float RoofUnderside = 6f;
        public const string LitShaderName = "Universal Render Pipeline/Lit";

        // How far above the feet the player's camera orbits, as the LocalPlayer prefab's pivot.
        public const float CameraPivotHeight = 1.45f;

        private readonly Dictionary<string, Transform> cutRoots = new Dictionary<string, Transform>();
        private readonly Dictionary<string, Renderer> cubes = new Dictionary<string, Renderer>();

        public CutawayTestBuilding(Vector3 position, Quaternion rotation)
        {
            Material = new Material(Shader.Find(LitShaderName));
            Root = new GameObject("TestBuilding");
            Root.transform.SetPositionAndRotation(position, rotation);
            Building = Root.AddComponent<BuildingCutaway>();

            Ground = Storey("Ground");
            Cube(Ground, "GroundFloor", new Vector3(0f, -0.1f, 0f), new Vector3(10f, 0.2f, 8f));
            var groundWalls = new List<BuildingCutawayWall>();
            AddExteriorWalls(Ground, "Ground", 0f, groundWalls);
            groundWalls.Add(Wall(Ground, "GroundPartition", 0f, Vector3.zero, new Vector3(0.2f, 0f, 8f), Vector3.right));

            Upper = Storey("Upper");
            Cube(Upper, "UpperFloor", new Vector3(0f, UpperFloor - 0.1f, 0f), new Vector3(10f, 0.2f, 8f));
            var upperWalls = new List<BuildingCutawayWall>();
            AddExteriorWalls(Upper, "Upper", UpperFloor, upperWalls);

            Roof = Storey("Roof");
            Cube(Roof, "RoofSlab", new Vector3(0f, RoofUnderside + 0.1f, 0f), new Vector3(10.4f, 0.2f, 8.4f));

            Building.Configure(
                Interior,
                new[]
                {
                    new BuildingCutawayStorey(Ground, 0f, groundWalls.ToArray()),
                    new BuildingCutawayStorey(Upper, UpperFloor, upperWalls.ToArray()),
                    new BuildingCutawayStorey(Roof, RoofUnderside, Array.Empty<BuildingCutawayWall>())
                });
        }

        public CutawayTestBuilding()
            : this(Vector3.zero, Quaternion.identity)
        {
        }

        public static Bounds Interior
        {
            get { return new Bounds(new Vector3(0f, 4f, 0f), new Vector3(10f, 8f, 8f)); }
        }

        public GameObject Root { get; }

        public BuildingCutaway Building { get; }

        public Material Material { get; }

        public Transform Ground { get; }

        public Transform Upper { get; }

        public Transform Roof { get; }

        // A wall's cut root, such as GroundSouth, UpperWest, or GroundPartition.
        public Transform CutRoot(string wall)
        {
            return cutRoots[wall];
        }

        // A cube by name: GroundFloor, UpperFloor, RoofSlab, a wall's cut part such as
        // GroundSouthWall, or the base that stays, such as GroundSouthBase.
        public Renderer Cube(string name)
        {
            return cubes[name];
        }

        public Collider ColliderOf(string name)
        {
            return cubes[name].GetComponent<Collider>();
        }

        // The point the camera orbits for a character whose feet are at the position.
        public static Vector3 Focus(Vector3 character)
        {
            return character + (Vector3.up * CameraPivotHeight);
        }

        // A position in world space from one in the building's local space.
        public Vector3 World(Vector3 local)
        {
            return Root.transform.TransformPoint(local);
        }

        public void Dispose()
        {
            UnityEngine.Object.DestroyImmediate(Root);
            UnityEngine.Object.DestroyImmediate(Material);
        }

        private Transform Storey(string name)
        {
            var storey = new GameObject(name).transform;
            storey.SetParent(Root.transform, false);
            return storey;
        }

        private void AddExteriorWalls(Transform storey, string prefix, float floor, List<BuildingCutawayWall> walls)
        {
            walls.Add(Wall(storey, prefix + "North", floor, new Vector3(0f, 0f, 3.9f), new Vector3(10f, 0f, 0.2f), Vector3.forward));
            walls.Add(Wall(storey, prefix + "South", floor, new Vector3(0f, 0f, -3.9f), new Vector3(10f, 0f, 0.2f), Vector3.back));
            walls.Add(Wall(storey, prefix + "East", floor, new Vector3(4.9f, 0f, 0f), new Vector3(0.2f, 0f, 8f), Vector3.right));
            walls.Add(Wall(storey, prefix + "West", floor, new Vector3(-4.9f, 0f, 0f), new Vector3(0.2f, 0f, 8f), Vector3.left));
        }

        // A wall of 3 m on the floor: a base of 1 m that stays and 2 m above it that the cut hides.
        private BuildingCutawayWall Wall(
            Transform storey,
            string name,
            float floor,
            Vector3 center,
            Vector3 footprint,
            Vector3 normal)
        {
            Cube(storey, name + "Base", new Vector3(center.x, floor + 0.5f, center.z), new Vector3(footprint.x, 1f, footprint.z));
            var cutRoot = new GameObject(name + "Cut").transform;
            cutRoot.SetParent(storey, false);
            Cube(cutRoot, name + "Wall", new Vector3(center.x, floor + 2f, center.z), new Vector3(footprint.x, 2f, footprint.z));
            cutRoots.Add(name, cutRoot);
            var thickness = Mathf.Abs(Vector3.Dot(footprint, normal));
            return new BuildingCutawayWall(cutRoot, new Vector3(center.x, floor, center.z), normal, thickness);
        }

        // A cube whose local position and size are in the building's local space.
        private void Cube(Transform parent, string name, Vector3 center, Vector3 size)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            cube.transform.SetParent(parent, false);
            cube.transform.position = Root.transform.TransformPoint(center);
            cube.transform.rotation = Root.transform.rotation;
            cube.transform.localScale = size;
            var renderer = cube.GetComponent<Renderer>();
            renderer.sharedMaterial = Material;
            cubes.Add(name, renderer);
        }
    }
}
