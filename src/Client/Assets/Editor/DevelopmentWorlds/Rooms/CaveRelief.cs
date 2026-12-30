using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace Mmorpg.Client.Editor
{
    // Breaks up the even walls and rims of a cave. The rock over a wall is one mesh with the
    // wall's upper part, from a small library that serves every cave. The rock at a water's edge
    // always stands, so it is only an input of the room's merged meshes.
    internal sealed class CaveRelief
    {
        public const string Directory = "Assets/Art/Terrain/CaveRelief";
        private const string Diagonal = "WallDiagonal";

        private readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>();
        private readonly Material rock = Stone("Rock");
        private readonly Material dark = Stone("RockDark");
        private readonly Material stone = Stone("Stone");

        internal static Material Stone(string name)
        {
            var path = "Assets/Art/Materials/UndergroundKits/M_Cave_" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            return material != null ? material : throw new InvalidOperationException("Missing cave material " + path);
        }

        public void Build(UndergroundRoomGrid grid, UndergroundRoomPiece piece, Transform root, Transform cut)
        {
            if (piece.Kind == UndergroundRoomPieceKind.Curb)
            {
                var towardFloor = (UndergroundRoomDirection)(piece.YawDegrees / 90);
                if (grid.IsWater(piece.Cell - UndergroundRoomDirections.Step(towardFloor)))
                {
                    Bank(piece, root);
                }
            }
            else if (piece.Kind == UndergroundRoomPieceKind.Wall && piece.Slope == 0f
                && (piece.Name == Diagonal || grid.Kit.WallVariants.Contains(piece.Name)))
            {
                Crown(piece, root, cut);
            }
        }

        // Keeps the kit's solid rim and the underwater face, and only replaces the stones it draws.
        private void Bank(UndergroundRoomPiece piece, Transform root)
        {
            var stones = root.Find("Curb_Stones");
            Object.DestroyImmediate(stones.GetComponent<MeshRenderer>());
            Object.DestroyImmediate(stones.GetComponent<MeshFilter>());
            var p = piece.Position;
            var seed = (Mathf.RoundToInt(p.x * 2f) * 73856093) ^ (Mathf.RoundToInt(p.z * 2f) * 19349663)
                ^ (piece.YawDegrees * 83492791);
            var variant = (seed ^ (seed >> 13)) & 15;
            var renderer = BuiltMeshes.AddFloorObject(root, "RockBank", Vector3.zero, new Formation(variant).Build(true), variant % 3 == 0 ? dark : rock);
            renderer.shadowCastingMode = ShadowCastingMode.On;
        }

        // Draws the wall's upper part and the rock over it as one mesh.
        private void Crown(UndergroundRoomPiece piece, Transform root, Transform upper)
        {
            var width = piece.Name == Diagonal ? Mathf.Sqrt(2f) : 1f;
            var span = root.localRotation * (Vector3.right * width);
            var variant = RidgeBand(piece.Position - span) * 4 + RidgeBand(piece.Position + span);
            var filter = upper.GetComponent<MeshFilter>();
            var renderer = upper.GetComponent<MeshRenderer>();
            var kitMaterials = renderer.sharedMaterials;
            var material = variant == 15 ? stone : rock;
            var materials = kitMaterials.Union(new[] { material }).ToArray();
            var key = filter.sharedMesh.name + "_" + variant;
            if (!meshes.TryGetValue(key, out var mesh))
            {
                UndergroundRoomAssets.EnsureFolder(Directory);
                var formation = new Formation(variant).Build(false);
                var merged = new MergedMesh(materials.Length);
                merged.Add(filter.sharedMesh, Matrix4x4.identity, Enumerable.Range(0, kitMaterials.Length).ToArray());
                merged.Add(formation, upper.worldToLocalMatrix * root.localToWorldMatrix * Matrix4x4.Scale(new Vector3(width, 1f, 1f)),
                    new[] { Array.IndexOf(materials, material) });
                Object.DestroyImmediate(formation);
                mesh = merged.CreateOrUpdate(Directory + "/" + key + ".asset");
                meshes.Add(key, mesh);
            }

            filter.sharedMesh = mesh;
            renderer.sharedMaterials = materials;
        }

        // Sample the shared corner, never the piece index. Four heights at either end give
        // sixteen reusable profiles for both straight and diagonal runs.
        private static int RidgeBand(Vector3 end)
        {
            var x = Mathf.Round(end.x);
            var z = Mathf.Round(end.z);
            var ridge = Mathf.PerlinNoise(7.13f + x * 0.083f, 19.71f + z * 0.083f);
            return Mathf.Clamp(Mathf.FloorToInt(2f + (ridge - 0.5f) * 7f), 0, 3);
        }

        // Tilted, tapered rings form overlapping slabs. The shoulders project farther over the
        // floor above head height, while bank shelves widen below the waterline.
        private sealed class Formation
        {
            private const int Sides = 8;
            private readonly int variant;
            private readonly Random random;
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Vector2> uvs = new List<Vector2>();
            private readonly List<int> triangles = new List<int>();

            public Formation(int seed)
            {
                variant = seed;
                random = new Random(1733 + seed);
            }

            private float Range(float min, float max)
            {
                return Mathf.Lerp(min, max, (float)random.NextDouble());
            }

            public Mesh Build(bool bank)
            {
                if (bank)
                {
                    Slab(0f, -0.16f, 1.26f, 0.49f, -0.88f, Range(0.3f, 0.47f), true);
                    Slab(Range(-0.92f, -0.54f), -0.38f, Range(0.54f, 0.83f), 0.51f, -0.94f, Range(0.02f, 0.47f), true);
                    Slab(Range(0.24f, 0.87f), -0.54f, Range(0.52f, 0.79f), 0.5f, -0.95f, Range(-0.22f, 0.28f), true);
                    Slab(Range(-0.65f, 0.65f), -0.12f, 0.62f, 0.63f, -0.51f, Range(0.03f, 0.18f), true);
                }
                else
                {
                    Ridge();
                    Slab(Range(-0.35f, 0.2f), -0.27f, Range(0.68f, 1.03f), 0.49f, -0.07f, Range(1.5f, 2.71f), false);
                    Slab(Range(0.15f, 0.6f), -0.2f, Range(0.39f, 0.75f), 0.43f, -0.06f, Range(0.8f, 2.1f), false);
                    Slab(Range(-0.4f, 0.4f), -0.11f, Range(0.5f, 0.95f), 0.46f, -0.15f, Range(0.42f, 1.06f), false);
                }

                return BuiltMeshes.Fill(new Mesh(), vertices, normals, uvs, new[] { triangles }, true);
            }

            // The crest meets on the wall line, even at a turn. Only interior sections wander.
            private void Ridge()
            {
                const int sections = 4;
                Vector3[] previous = null;
                for (var i = 0; i <= sections; i++)
                {
                    var end = i == 0 || i == sections;
                    var x = -1f + i * 0.5f + (end ? 0f : Range(-0.16f, 0.16f));
                    var band = Mathf.Lerp(variant / 4, variant % 4, (x + 1f) * 0.5f);
                    var height = 2.86f + band * 0.47f + (end ? 0f : Range(-0.17f, 0.23f));
                    var inset = end ? 0f : Range(-0.34f, 0.06f);
                    var profile = new[]
                    {
                        new Vector3(x, 1.82f, -0.15f),
                        new Vector3(x, height - 0.68f, end ? 0.04f : Range(-0.12f, 0.24f)),
                        new Vector3(x, height, inset),
                        new Vector3(x, height - 0.22f, -0.64f + inset),
                        new Vector3(x, height - 0.64f, -0.94f + inset),
                        new Vector3(x, 1.82f, -0.52f)
                    };
                    if (previous != null)
                    {
                        for (var j = 0; j < profile.Length; j++)
                        {
                            var k = (j + 1) % profile.Length;
                            Face(previous[j], profile[j], profile[k]);
                            Face(previous[j], profile[k], previous[k]);
                        }
                    }

                    if (end)
                    {
                        for (var j = 1; j + 1 < profile.Length; j++)
                        {
                            Face(profile[0], profile[i == 0 ? j : j + 1], profile[i == 0 ? j + 1 : j]);
                        }
                    }

                    previous = profile;
                }
            }

            private void Slab(float x, float z, float width, float depth, float bottom, float top, bool bank)
            {
                var heel = new Vector3[Sides];
                var shoulder = new Vector3[Sides];
                var crown = new Vector3[Sides];
                var tilt = bank ? Range(-0.16f, 0.16f) : Range(-0.48f, 0.48f);
                var lean = Range(-0.23f, 0.23f);
                var taper = Range(0.52f, 0.87f);
                for (var i = 0; i < Sides; i++)
                {
                    var angle = (i + Range(-0.23f, 0.23f)) * (2f * Mathf.PI / Sides);
                    var dx = Mathf.Cos(angle) * width * Range(0.88f, 1.09f);
                    var dz = Mathf.Sin(angle) * depth * Range(0.93f, 1.08f);
                    var y = top + dx * tilt + Range(-0.1f, 0.1f);
                    heel[i] = new Vector3(x + dx, bottom, z + dz * (bank ? 1.3f : 1.05f));
                    shoulder[i] = new Vector3(x + dx + lean * 0.5f, Mathf.Lerp(bottom, y, Range(0.54f, 0.78f)),
                        z + dz * (bank ? 1.12f : 1f));
                    crown[i] = new Vector3(x + dx * taper + lean, y, z + dz * taper + (bank ? 0f : 0.07f));
                }

                for (var i = 0; i < Sides; i++)
                {
                    var j = (i + 1) % Sides;
                    Face(heel[i], shoulder[i], shoulder[j]);
                    Face(heel[i], shoulder[j], heel[j]);
                    Face(shoulder[i], crown[i], crown[j]);
                    Face(shoulder[i], crown[j], shoulder[j]);
                    Face(crown[i], new Vector3(x + lean, top + 0.09f, z), crown[j]);
                    Face(heel[i], heel[j], new Vector3(x, bottom, z));
                }
            }

            private void Face(Vector3 a, Vector3 b, Vector3 c)
            {
                var normal = Vector3.Cross(b - a, c - a).normalized;
                var axis = Mathf.Abs(normal.y) > 0.72f ? Vector3.forward : Vector3.up;
                var right = Vector3.Cross(axis, normal).normalized;
                var up = Vector3.Cross(normal, right);
                Add(a);
                Add(b);
                Add(c);

                void Add(Vector3 point)
                {
                    triangles.Add(vertices.Count);
                    vertices.Add(point);
                    normals.Add(normal);
                    uvs.Add(new Vector2(Vector3.Dot(point, right), Vector3.Dot(point, up)) / 3f);
                }
            }
        }
    }
}
