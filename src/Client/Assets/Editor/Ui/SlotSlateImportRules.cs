using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Editor.Ui
{
    // One small sprite shared by every occupied slot. Keep the rock faces at the
    // perimeter and leave the middle clear for the item and its shadow.
    public sealed class SlotSlateImportRules : AssetPostprocessor
    {
        private const string Source = UiSpriteImportRules.SpriteFolder + "SlotSlate.png";

        private void OnPreprocessTexture()
        {
            if (assetPath != Source)
            {
                return;
            }

            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.maxTextureSize = 128;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.alphaSource = TextureImporterAlphaSource.FromGrayScale;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteMeshType = SpriteMeshType.FullRect;
            importer.SetTextureSettings(settings);
        }

        private void OnPostprocessTexture(Texture2D texture)
        {
            if (assetPath != Source)
            {
                return;
            }

            var pixels = texture.GetPixels32();
            for (var y = 0; y < texture.height; y++)
            {
                for (var x = 0; x < texture.width; x++)
                {
                    var uv = new Vector2((x + 0.5f) / texture.width, (y + 0.5f) / texture.height);
                    var radius = (uv - Vector2.one * 0.5f).magnitude;
                    var edge = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.10f, 0.56f, radius));
                    pixels[y * texture.width + x].a = (byte)Mathf.RoundToInt(255f * edge);
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply();
        }
    }
}
