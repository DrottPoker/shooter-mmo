using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Random = System.Random;

namespace Mmorpg.Client.Editor
{
    // A small library per rebuild. The same meshes serve every cave, including the diagonals.
    internal sealed class CaveRelief
    {
        public const string Directory = "Assets/Art/Terrain/CaveRelief";
        public const string Outcrop = "RockOutcrop";
        public const string Bank = "RockBank";

        private readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>();
        private readonly Material rock = Stone("Rock");
        private readonly Material dark = Stone("RockDark");
        private readonly Material stone = Stone("Stone");

        private static Material Stone(string name)
        {
            var path = "Assets/Art/Materials/UndergroundKits/M_Cave_" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            return material != null ? material : throw new InvalidOperationException("Missing cave material " + path);
        }

        public void Build(UndergroundRoomGrid grid, UndergroundRoomPiece piece, Transform root, Transform cut)
        {
            var bank = piece.Kind == UndergroundRoomPieceKind.Curb;
            var diagonal = piece.Name == "WallDiagonal";
            if (bank)
            {
                var towardFloor = (UndergroundRoomDirection)(piece.YawDegrees / 90);
                if (!grid.IsWater(piece.Cell - UndergroundRoomDirections.Step(towardFloor)))
                {
                    return;
                }

                // Keep the kit's solid rim and the underwater face. Only replace the stones it draws.
                root.Find("Curb_Stones").GetComponent<MeshRenderer>().enabled = false;
            }
            else if (piece.Kind != UndergroundRoomPieceKind.Wall || piece.Slope != 0f
                || (!diagonal && !grid.Kit.WallVariants.Contains(piece.Name)))
            {
                return;
            }

            // Stable under layout reordering. Nearby walls vary in height across a broader ridge.
            var p = piece.Position;
            var seed = (Mathf.RoundToInt(p.x * 2f) * 73856093) ^ (Mathf.RoundToInt(p.z * 2f) * 19349663)
                ^ (piece.YawDegrees * 83492791);
            var variant = (seed ^ (seed >> 13)) & 15;
            var name = bank ? Bank : Outcrop;
            var key = name + "_" + variant;
            if (!meshes.TryGetValue(key, out var mesh))
            {
                if (!AssetDatabase.IsValidFolder(Directory))
                {
                    AssetDatabase.CreateFolder("Assets/Art/Terrain", "CaveRelief");
                }

                mesh = new Formation(variant).Build(Directory + "/" + key + ".asset", bank);
                meshes.Add(key, mesh);
            }

            var material = bank ? (variant % 3 == 0 ? dark : rock) : (variant % 5 == 0 ? stone : rock);
            var renderer = BuiltMeshes.AddFloorObject(root, name, Vector3.zero, mesh, material);
            renderer.shadowCastingMode = ShadowCastingMode.On;
            if (!bank)
            {
                var ridge = Mathf.PerlinNoise(7f + p.x * 0.095f, 19f + p.z * 0.095f);
                renderer.transform.localScale = new Vector3(diagonal ? Mathf.Sqrt(2f) : 1f, 0.81f + 0.58f * ridge, 1f);
                renderer.transform.SetParent(cut, true);
            }
        }

        // Tilted, tapered rings form overlapping slabs. The shoulders project farther over the
        // floor above head height, while bank shelves widen below the waterline.
        private sealed class Formation
        {
            private const int Sides = 8;
            private readonly Random random;
            private readonly List<Vector3> vertices = new List<Vector3>();
            private readonly List<Vector3> normals = new List<Vector3>();
            private readonly List<Vector2> uvs = new List<Vector2>();
            private readonly List<int> triangles = new List<int>();

            public Formation(int seed)
            {
                random = new Random(1733 + seed);
            }

            private float Range(float min, float max)
            {
                return Mathf.Lerp(min, max, (float)random.NextDouble());
            }

            public Mesh Build(string path, bool bank)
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
                    Slab(Range(-0.28f, 0.28f), -0.46f, Range(0.84f, 1.1f), 0.74f, -0.08f, Range(2.85f, 4.1f), false);
                    Slab(Range(-0.75f, -0.3f), -0.26f, Range(0.43f, 0.72f), 0.44f, -0.07f, Range(1.4f, 3.4f), false);
                    Slab(Range(0.24f, 0.72f), -0.2f, Range(0.35f, 0.64f), 0.41f, -0.06f, Range(0.9f, 3.6f), false);
                    Slab(Range(-0.4f, 0.4f), -0.11f, Range(0.5f, 0.95f), 0.46f, -0.15f, Range(0.3f, 1.06f), false);
                }

                return BuiltMeshes.CreateOrUpdate(path, vertices, normals, uvs, new[] { triangles }, true);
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
