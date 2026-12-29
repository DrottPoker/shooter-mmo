using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Editor
{
    // One low-frequency detail map across all chunks of the floor, and one across the cut rock
    // beside it. The base texture keeps its kit texel density. Rasterize the actual wall segments
    // so diagonal walls shade the open half too.
    internal static class CaveFloorShading
    {
        private const int SamplesPerCell = 12;
        private const float Size = UndergroundRoomMap.CellSize;
        private const float Density = SamplesPerCell / Size;

        // The cut rock's map only holds a soft fade to black.
        private const float CapDensity = 2f;

        // How much of the kit's dark rock shows beside a wall, so nobody takes the lid for floor.
        private const float CapTone = 0.55f;

        public static Material Build(string path, Material source, float scale, UndergroundRoomGrid grid, UndergroundRoomLayout layout)
        {
            var width = grid.Columns * SamplesPerCell;
            var height = grid.Rows * SamplesPerCell;
            var contact = new float[width * height];
            foreach (var piece in layout.Pieces)
            {
                var rim = piece.Kind == UndergroundRoomPieceKind.Curb;
                if (!rim && piece.Kind != UndergroundRoomPieceKind.Wall)
                {
                    continue;
                }

                var center = new Vector2(piece.Position.x, piece.Position.z);
                var angle = piece.YawDegrees * Mathf.Deg2Rad;
                var axis = new Vector2(Mathf.Cos(angle), -Mathf.Sin(angle));
                var half = Size * 0.5f * (piece.YawDegrees % 90 == 0 ? 1f : Mathf.Sqrt(2f));
                var reach = rim ? 0.94f : 1.95f;
                var bound = half + reach;
                var maxX = Mathf.Min(width, Mathf.CeilToInt((center.x + bound) * Density));
                var maxZ = Mathf.Min(height, Mathf.CeilToInt((center.y + bound) * Density));
                for (var z = Mathf.Max(0, Mathf.FloorToInt((center.y - bound) * Density)); z < maxZ; z++)
                {
                    for (var x = Mathf.Max(0, Mathf.FloorToInt((center.x - bound) * Density)); x < maxX; x++)
                    {
                        var local = Sample(x, z) - center;
                        var along = Mathf.Clamp(Vector2.Dot(axis, local), -half, half);
                        var falloff = Mathf.Clamp01(1f - (local - axis * along).magnitude / reach);
                        var index = z * width + x;
                        contact[index] = Mathf.Max(contact[index], falloff * falloff * (rim ? 0.55f : 0.8f));
                    }
                }
            }

            var pixels = new Color32[contact.Length];
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var p = Sample(x, z);
                    var index = z * width + x;
                    var grain = Mathf.PerlinNoise(p.x * 1.7f, p.y * 1.7f) - 0.5f;
                    var vein = Mathf.PerlinNoise(3f + p.x * 0.18f, 7f + p.y * 0.25f + grain * 0.19f) - 0.5f;
                    var wet = Wetness(grid, p, grain + vein);
                    var tint = Color.Lerp(new Color(1.14f, 1.08f, 1.03f), new Color(0.42f, 0.64f, 0.77f), wet);
                    var value = (1f - contact[index]) * (1.08f + 0.62f * vein + 0.28f * grain);
                    // URP Lit multiplies albedo by twice the linear detail value.
                    var color = tint * (0.5f * value);
                    color.a = 1f;
                    pixels[index] = color;
                }
            }

            var detail = SaveTexture(path + ".png", pixels, width, height);
            return SaveMaterial(path, source, detail, new Vector2(Density / (width * scale), Density / (height * scale)), Vector2.zero);
        }

        // The material of the cut rock: the kit's dark rock, black from the cap's reach on. It has
        // no highlights, so its far edge does not show against the dark around the room.
        public static Material BuildCap(string path, Material source, float scale, UndergroundRoomGrid grid, CaveRockCap cap)
        {
            var margin = CaveRockCap.MarginCells * Size;
            var width = Mathf.RoundToInt(((grid.Columns * Size) + (2f * margin)) * CapDensity);
            var height = Mathf.RoundToInt(((grid.Rows * Size) + (2f * margin)) * CapDensity);
            var pixels = new Color32[width * height];
            for (var z = 0; z < height; z++)
            {
                for (var x = 0; x < width; x++)
                {
                    var shade = cap.Shade((new Vector2(x + 0.5f, z + 0.5f) / CapDensity) - (Vector2.one * margin));
                    var value = 0.5f * CapTone * shade;
                    pixels[(z * width) + x] = new Color(value, value, value);
                }
            }

            var material = SaveMaterial(path, source, SaveTexture(path + ".png", pixels, width, height),
                new Vector2(CapDensity / (width * scale), CapDensity / (height * scale)),
                new Vector2(margin * CapDensity / width, margin * CapDensity / height));
            material.SetFloat("_WorkflowMode", 0f);
            material.SetColor("_SpecColor", Color.black);
            material.SetFloat("_Smoothness", 0f);
            material.EnableKeyword("_SPECULAR_SETUP");
            return material;
        }

        private static Material SaveMaterial(string path, Material source, Texture detail, Vector2 scale, Vector2 offset)
        {
            var material = AssetDatabase.LoadAssetAtPath<Material>(path + ".mat");
            if (material == null)
            {
                material = new Material(source);
                AssetDatabase.CreateAsset(material, path + ".mat");
            }

            material.CopyPropertiesFromMaterial(source);
            material.name = Path.GetFileName(path);
            material.SetTexture("_DetailAlbedoMap", detail);
            material.SetTextureScale("_DetailAlbedoMap", scale);
            material.SetTextureOffset("_DetailAlbedoMap", offset);
            material.EnableKeyword("_DETAIL_MULX2");
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Vector2 Sample(int x, int z)
        {
            return new Vector2(x + 0.5f, z + 0.5f) / Density;
        }

        // Distance to the union of wet cells, with capillary darkening onto the dry bank.
        private static float Wetness(UndergroundRoomGrid grid, Vector2 p, float noise)
        {
            if (grid.WaterBodies.Count == 0)
            {
                return 0f;
            }

            var column = Mathf.FloorToInt(p.x / Size);
            var row = grid.Rows - 1 - Mathf.FloorToInt(p.y / Size);
            var nearest = Size;
            for (var y = row - 1; y <= row + 1; y++)
            {
                for (var x = column - 1; x <= column + 1; x++)
                {
                    var cell = new Vector2Int(x, y);
                    if (grid.IsWater(cell))
                    {
                        var d = p - UndergroundRoomLayout.CellCenter(cell, grid.Rows);
                        var offset = new Vector2(Mathf.Max(0f, Mathf.Abs(d.x) - Size * 0.5f), Mathf.Max(0f, Mathf.Abs(d.y) - Size * 0.5f));
                        nearest = Mathf.Min(nearest, offset.magnitude);
                    }
                }
            }

            return Mathf.SmoothStep(1f, 0f, (nearest + 0.52f * noise) / 1.45f);
        }

        private static Texture SaveTexture(string path, Color32[] pixels, int width, int height)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false, true);
            try
            {
                texture.SetPixels32(pixels);
                texture.Apply();
                var png = texture.EncodeToPNG();
                if (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(png))
                {
                    File.WriteAllBytes(path, png);
                    AssetDatabase.ImportAsset(path);
                }
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }

            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            if (importer.sRGBTexture || importer.npotScale != TextureImporterNPOTScale.None || importer.wrapMode != TextureWrapMode.Clamp)
            {
                importer.sRGBTexture = false;
                importer.npotScale = TextureImporterNPOTScale.None;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }
    }
}
