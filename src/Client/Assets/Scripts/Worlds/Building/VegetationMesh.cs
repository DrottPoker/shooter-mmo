using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;

namespace Mmorpg.Client.Worlds
{
    // Strips taper and lean at the tips. UVs carry the common root and the wind setting.
    internal sealed class VegetationMesh
    {
        private readonly List<Vector3> vertices = new List<Vector3>();
        private readonly List<Vector4> roots = new List<Vector4>();
        private readonly List<Color32> colors = new List<Color32>();
        private readonly List<int> triangles = new List<int>();
        private VegetationPlant plant;
        private uint random;

        public static Mesh Build(VegetationPlant[] plants)
        {
            using (GenericPool<VegetationMesh>.Get(out var builder))
            {
                foreach (var item in plants)
                {
                    builder.plant = item;
                    builder.random = item.seed | 1u;
                    builder.Grow();
                }

                var mesh = new Mesh { name = "Vegetation", hideFlags = HideFlags.HideAndDontSave };
                if (builder.vertices.Count > ushort.MaxValue)
                {
                    mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                }
                mesh.SetVertices(builder.vertices);
                mesh.SetColors(builder.colors);
                mesh.SetUVs(0, builder.roots);
                mesh.SetTriangles(builder.triangles, 0);
                var bounds = mesh.bounds;
                bounds.Expand(1.6f);
                mesh.bounds = bounds;
                mesh.UploadMeshData(true);
                builder.vertices.Clear();
                builder.colors.Clear();
                builder.roots.Clear();
                builder.triangles.Clear();
                return mesh;
            }
        }

        private float Next()
        {
            random ^= random << 13;
            random ^= random >> 17;
            random ^= random << 5;
            return (random >> 8) * (1f / 16777216f);
        }

        private void Grow()
        {
            var angle = Next() * Mathf.PI * 2f;
            Color green = plant.tint;
            var grass = plant.kind == PlantKind.Grass;
            // Softer contrast keeps subpixel tips from sparkling on a dense lawn.
            var shortGrass = grass && plant.height <= 0.15f;
            var tipColor = new Color(1f, 0.99f, 0.43f);
            var count = grass ? 8 + (int)(Next() * 3f) : 6;
            if (plant.IsShortFill)
            {
                count += 3;
            }
            for (var i = 0; i < count; i++)
            {
                angle += 2.4f + (Next() - 0.5f) * 0.65f;
                var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                var side = Vector3.Cross(Vector3.up, outward);
                var height = plant.height * (grass ? 0.58f + Next() * 0.55f : 0.27f + 0.21f * Next());
                var lean = outward * height * (grass ? 0.38f + Next() * 0.78f : 1.1f);
                var width = side * plant.width * (0.42f + Next() * 0.16f) * (grass ? 1f : 1.55f);
                var foot = outward * (Next() * (plant.IsShortFill ? 0.085f : 0.045f));
                var rise = Vector3.up * height;
                var middle = foot + rise * 0.71f + lean * 0.32f;
                var tone = green * (0.86f + Next() * 0.25f);
                var index = vertices.Count;
                if (plant.IsShortFill)
                {
                    // Keep the blade wide above ground so it reads from the game camera.
                    var shoulder = foot + rise * 0.52f + lean * 0.29f;
                    Vertex(foot - Vector3.up * 0.012f, tone * 0.60f);
                    Vertex(shoulder - width, tone * 0.88f);
                    Vertex(shoulder + width, tone);
                    Vertex(foot + rise + lean, Color.Lerp(tone, tipColor, 0.27f));
                    Quad(index);
                    continue;
                }

                var baseColor = tone * (shortGrass ? 0.55f : 0.39f);
                Vertex(foot - width * 0.84f - Vector3.up * 0.025f, baseColor);
                Vertex(foot + width * 0.84f - Vector3.up * 0.025f, baseColor);
                Vertex(middle - width, tone * 1.12f);
                Vertex(middle + width, tone * 0.96f);
                Vertex(foot + rise + lean, Color.Lerp(tone, tipColor, shortGrass ? 0.34f : 0.58f));
                Quad(index);
                Triangle(index + 2, index + 3, index + 4);
            }

            if (!grass)
            {
                Blossom(angle, green, 1f, 0.04f);
                Blossom(angle + 2.2f, green, 0.78f, 0.09f);
                Blossom(angle + 4.3f, green, 0.69f, 0.11f);
            }
        }

        private void Blossom(float angle, Color green, float scale, float spread)
        {
            var petal = plant.kind == PlantKind.Buttercup ? new Color(1f, 0.81f, 0.09f)
                : plant.kind == PlantKind.Violet ? new Color(0.78f, 0.48f, 1f)
                : plant.kind == PlantKind.Cornflower ? new Color(0.39f, 0.66f, 1f)
                : new Color(1f, 0.99f, 0.86f);
            var radius = Mathf.Min(0.078f, plant.height * 0.24f) * scale;
            var head = new Vector3(spread * Mathf.Cos(angle), plant.height * scale, spread * Mathf.Sin(angle));
            var petals = plant.kind == PlantKind.Daisy ? 8 : plant.kind == PlantKind.Cornflower ? 7 : 5;
            for (var i = 0; i < 2; i++)
            {
                var side = (i == 0 ? Vector3.right : Vector3.forward) * 0.006f;
                var start = vertices.Count;
                Vertex(-side, green * 0.4f);
                Vertex(side, green * 0.4f);
                Vertex(head - side, green);
                Vertex(head + side, green);
                Quad(start);
            }

            var gold = new Color(1f, 0.62f, 0.05f);
            for (var i = 0; i < petals; i++)
            {
                angle += Mathf.PI * 2f / petals;
                var end = new Vector3(Mathf.Sin(angle), 0.25f + Next() * 0.26f, Mathf.Cos(angle)) * radius;
                var side = Vector3.Cross(Vector3.up, end) * (2.4f / petals);
                var start = vertices.Count;
                Vertex(head, gold);
                Vertex(head + end * 0.58f - side, petal);
                Vertex(head + end * 0.58f + side, petal);
                Vertex(head + end, Color.Lerp(petal, Color.white, 0.22f));
                Quad(start);
            }
        }

        private void Vertex(Vector3 offset, Color color)
        {
            vertices.Add(plant.root + offset);
            roots.Add(new Vector4(plant.root.x, plant.root.y, plant.root.z, plant.WindKey));
            colors.Add(color.linear);
        }

        private void Quad(int start)
        {
            Triangle(start, start + 1, start + 2);
            Triangle(start + 2, start + 1, start + 3);
        }

        private void Triangle(int a, int b, int c)
        {
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }
    }
}
