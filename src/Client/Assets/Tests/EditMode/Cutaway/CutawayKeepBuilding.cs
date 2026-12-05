using System;
using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // A building that is not rectangular, of cube primitives, for the cutaway tests. A keep of
    // one storey, X -6 to 2 and Z -4 to 4, has a flat roof at 3 m. An eight-sided tower with its
    // center at X 5 stands against its east side, 3 m from its center to the outer face of each
    // side, and is one storey taller, with a roof at 6 m. Between the keep and the tower, on the
    // tower's west side at X 2, a partition has a doorway, Z -0.6 to 0.6, under a lintel from
    // 2.2 m. Every other wall is an outer wall: the keep's, and the tower's pieces, four of them
    // at 45 degrees. Walls are 0.2 m thick, with a base of 1 m that stays and 2 m above it that the
    // cut hides. The keep's roof belongs to the upper storey, so the upper storey's footprint is
    // the keep and the tower, and the roof's is the tower. Every cube draws with one URP Lit
    // material and has its box collider.
    internal sealed class CutawayKeepBuilding : IDisposable
    {
        public const float UpperFloor = 3f;
        public const float RoofUnderside = 6f;

        // The tower's center in the building's local XZ plane, and how far each side's outer face
        // lies from it.
        public static readonly Vector2 TowerCenter = new Vector2(5f, 0f);
        public const float TowerApothem = 3f;

        private const float Thickness = 0.2f;
        private const float BaseHeight = 1f;

        private readonly Dictionary<string, Transform> cutRoots = new Dictionary<string, Transform>();
        private readonly Dictionary<string, Renderer> cubes = new Dictionary<string, Renderer>();

        public CutawayKeepBuilding(Vector3 position, Quaternion rotation)
        {
            Material = new Material(Shader.Find(CutawayTestBuilding.LitShaderName));
            Root = new GameObject("TestKeep");
            Root.transform.SetPositionAndRotation(position, rotation);
            Building = Root.AddComponent<BuildingCutaway>();

            Ground = Storey("Ground");
            Cube(Ground, "KeepFloor", new Vector3(-2f, -0.1f, 0f), new Vector3(8f, 0.2f, 8f), 0f);
            TowerSlab(Ground, "TowerFloor", -0.1f);
            var groundWalls = new List<BuildingCutawayWall>
            {
                Straight(Ground, "KeepNorth", 0f, new Vector2(-2f, 3.9f), 8f, Vector3.forward),
                Straight(Ground, "KeepSouth", 0f, new Vector2(-2f, -3.9f), 8f, Vector3.back),
                Straight(Ground, "KeepWest", 0f, new Vector2(-5.9f, 0f), 7.6f, Vector3.left),
                Straight(Ground, "KeepEastNorth", 0f, new Vector2(1.9f, 2.525f), 2.55f, Vector3.right),
                Straight(Ground, "KeepEastSouth", 0f, new Vector2(1.9f, -2.525f), 2.55f, Vector3.right),
                Partition()
            };

            // The tower's west side is the partition on the ground storey.
            for (var side = 0; side < 8; side++)
            {
                if (side != 4)
                {
                    groundWalls.Add(TowerSide(Ground, "Tower" + side, 0f, side));
                }
            }

            Upper = Storey("Upper");
            Cube(Upper, "KeepRoof", new Vector3(-2f, UpperFloor - 0.1f, 0f), new Vector3(8f, 0.2f, 8f), 0f);
            TowerSlab(Upper, "TowerUpperFloor", UpperFloor - 0.1f);
            var upperWalls = new List<BuildingCutawayWall>();
            for (var side = 0; side < 8; side++)
            {
                upperWalls.Add(TowerSide(Upper, "UpperTower" + side, UpperFloor, side));
            }

            Roof = Storey("Roof");
            TowerSlab(Roof, "TowerRoof", RoofUnderside + 0.1f);

            var keep = CutawayTestBuilding.Rectangle(-6f, -4f, 2f, 4f);
            var tower = Octagon();
            var both = new Vector2[keep.Length + tower.Length];
            keep.CopyTo(both, 0);
            tower.CopyTo(both, keep.Length);
            Building.Configure(
                new[]
                {
                    new BuildingCutawayStorey(Ground, 0f, both, groundWalls.ToArray()),
                    new BuildingCutawayStorey(Upper, UpperFloor, both, upperWalls.ToArray()),
                    new BuildingCutawayStorey(Roof, RoofUnderside, tower, Array.Empty<BuildingCutawayWall>())
                });
        }

        public CutawayKeepBuilding()
            : this(Vector3.zero, Quaternion.identity)
        {
        }

        public GameObject Root { get; }

        public BuildingCutaway Building { get; }

        public Material Material { get; }

        public Transform Ground { get; }

        public Transform Upper { get; }

        public Transform Roof { get; }

        // The outward direction of a tower side: 0 east, then every 45 degrees counterclockwise
        // seen from above, so 2 is north, 4 west, and 6 south.
        public static Vector3 SideNormal(int side)
        {
            var angle = side * 45f * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        }

        // A wall's cut root: KeepNorth, KeepEastSouth, Partition, Tower0 to Tower7 on the ground
        // storey without Tower4, or UpperTower0 to UpperTower7.
        public Transform CutRoot(string wall)
        {
            return cutRoots[wall];
        }

        public Renderer Cube(string name)
        {
            return cubes[name];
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

        // The tower's outline as a fan of eight triangles around its center.
        private static Vector2[] Octagon()
        {
            var radius = TowerApothem / Mathf.Cos(22.5f * Mathf.Deg2Rad);
            var triangles = new Vector2[24];
            for (var side = 0; side < 8; side++)
            {
                var from = (side * 45f) - 22.5f;
                triangles[side * 3] = TowerCenter;
                triangles[(side * 3) + 1] = TowerCenter + (radius * Direction(from));
                triangles[(side * 3) + 2] = TowerCenter + (radius * Direction(from + 45f));
            }

            return triangles;
        }

        private static Vector2 Direction(float degrees)
        {
            var radians = degrees * Mathf.Deg2Rad;
            return new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));
        }

        private Transform Storey(string name)
        {
            var storey = new GameObject(name).transform;
            storey.SetParent(Root.transform, false);
            return storey;
        }

        // A floor or roof of the tower: a cross of two slabs, which stays inside its outline.
        private void TowerSlab(Transform storey, string name, float centerHeight)
        {
            var side = 2f * TowerApothem * Mathf.Tan(22.5f * Mathf.Deg2Rad);
            var center = new Vector3(TowerCenter.x, centerHeight, TowerCenter.y);
            Cube(storey, name + "AlongX", center, new Vector3(2f * TowerApothem, 0.2f, side), 0f);
            Cube(storey, name + "AlongZ", center, new Vector3(side, 0.2f, 2f * TowerApothem), 0f);
        }

        // A side of the tower, as an outer wall whose center line lies half its thickness inside
        // the outline.
        private BuildingCutawayWall TowerSide(Transform storey, string name, float floor, int side)
        {
            var normal = SideNormal(side);
            var middle = TowerCenter + (new Vector2(normal.x, normal.z) * (TowerApothem - (Thickness * 0.5f)));
            var length = 2f * TowerApothem * Mathf.Tan(22.5f * Mathf.Deg2Rad);
            return Straight(storey, name, floor, middle, length + 0.05f, normal);
        }

        // An outer wall of 3 m on the floor, centered on its center line's middle and facing out
        // along the normal.
        private BuildingCutawayWall Straight(Transform storey, string name, float floor, Vector2 middle, float length, Vector3 normal)
        {
            var yaw = Quaternion.LookRotation(normal).eulerAngles.y;
            var size = new Vector3(length, BaseHeight, Thickness);
            Cube(storey, name + "Base", new Vector3(middle.x, floor + (BaseHeight * 0.5f), middle.y), size, yaw);
            var cutRoot = new GameObject(name + "Cut").transform;
            cutRoot.SetParent(storey, false);
            var upperHeight = 3f - BaseHeight;
            Cube(cutRoot, name + "Wall", new Vector3(middle.x, floor + BaseHeight + (upperHeight * 0.5f), middle.y), new Vector3(length, upperHeight, Thickness), yaw);
            cutRoots.Add(name, cutRoot);
            var outside = new Vector3(middle.x, floor, middle.y) + (normal * (Thickness * 0.5f));
            return new BuildingCutawayWall(cutRoot, outside, normal);
        }

        // The partition between the keep and the tower at X 2, from Z -1.25 to 1.25, with its
        // doorway from Z -0.6 to 0.6 under a lintel from 2.2 m to 3 m.
        private BuildingCutawayWall Partition()
        {
            foreach (var z in new[] { -0.925f, 0.925f })
            {
                Cube(Ground, "PartitionBase" + (z < 0f ? "South" : "North"), new Vector3(2f, BaseHeight * 0.5f, z), new Vector3(Thickness, BaseHeight, 0.65f), 0f);
            }

            var cutRoot = new GameObject("PartitionCut").transform;
            cutRoot.SetParent(Ground, false);
            foreach (var z in new[] { -0.925f, 0.925f })
            {
                Cube(cutRoot, "PartitionWall" + (z < 0f ? "South" : "North"), new Vector3(2f, 2f, z), new Vector3(Thickness, 2f, 0.65f), 0f);
            }

            Cube(cutRoot, "PartitionLintel", new Vector3(2f, 2.6f, 0f), new Vector3(Thickness, 0.8f, 1.2f), 0f);
            cutRoots.Add("Partition", cutRoot);
            return new BuildingCutawayWall(cutRoot);
        }

        // A cube whose center, size, and turn about the vertical are in the building's local
        // space.
        private void Cube(Transform parent, string name, Vector3 center, Vector3 size, float yaw)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            cube.transform.SetParent(parent, false);
            cube.transform.position = Root.transform.TransformPoint(center);
            cube.transform.rotation = Root.transform.rotation * Quaternion.Euler(0f, yaw, 0f);
            cube.transform.localScale = size;
            var renderer = cube.GetComponent<Renderer>();
            renderer.sharedMaterial = Material;
            cubes.Add(name, renderer);
        }
    }
}
