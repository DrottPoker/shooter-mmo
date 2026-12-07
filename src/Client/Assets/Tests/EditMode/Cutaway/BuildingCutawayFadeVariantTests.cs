using System;
using System.Linq;
using Mmorpg.Client.Core;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Gameplay;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // ClientConfig references one material on the fade shader per keyword set of the materials that
    // can fade, so a player build keeps the variants the cutaway's runtime copies draw with; see
    // BuildingCutawayFadeVariants and docs/UNITY_CLIENT_ARCHITECTURE.md, Building Cutaway.
    public sealed class BuildingCutawayFadeVariantTests
    {
        private static ClientConfig Config()
        {
            var config = AssetDatabase.LoadAssetAtPath<ClientConfig>(BuildingCutawayFadeVariants.ClientConfigPath);
            Assert.That(config, Is.Not.Null);
            return config;
        }

        [Test]
        public void EveryKeywordSetHasItsVariantMaterialInTheClientConfiguration()
        {
            var config = Config();
            var fadeShader = BuildingCutawayFadeVariants.FadeShaderOf(config);
            var sets = BuildingCutawayFadeVariants.KeywordSets(fadeShader);

            // The keep's candles glow, and its walls and the palette have no keyword. The set
            // without keywords needs its material too: the shader's own reference keeps no variant
            // once a material in the build uses another one.
            Assert.That(sets.Keys, Does.Contain("_EMISSION"));
            Assert.That(sets.Keys, Does.Contain(string.Empty));
            Assert.That(
                config.BuildingCutawayFadeVariants.Select(AssetDatabase.GetAssetPath),
                Is.EqualTo(sets.Keys.Select(BuildingCutawayFadeVariants.PathOf)),
                "run " + BuildingCutawayFadeVariants.MenuPath);
            foreach (var set in sets.Keys)
            {
                var material = AssetDatabase.LoadAssetAtPath<Material>(BuildingCutawayFadeVariants.PathOf(set));
                Assert.That(material, Is.Not.Null, set);
                Assert.That(material.shader, Is.SameAs(fadeShader), set);
                Assert.That(string.Join(" ", BuildingCutawayFadeVariants.KeywordsOf(material, fadeShader)), Is.EqualTo(set));
                // A variant holds no base map, so the client content holds no building texture.
                Assert.That(material.GetTexture("_BaseMap"), Is.Null, set);
            }
        }

        // The pieces of an underground kit fade in a room's cutaway as a building's walls do, so the
        // Lit materials of every exported building and kit can fade.
        [Test]
        public void TheLitMaterialsOfEveryExportedBuildingAndUndergroundKitCanFade()
        {
            var fading = BuildingCutawayFadeVariants.FadingMaterials();
            foreach (var manifest in ArtAssetManifests.Buildings().Concat(ArtAssetManifests.UndergroundKits()))
            {
                foreach (var record in manifest.export.materials)
                {
                    var material = ArtModelImportRules.FindProjectMaterial(record.name);
                    if (material != null && material.shader != null && material.shader.name == BuildingCutawayController.FadingShaderName)
                    {
                        Assert.That(fading, Does.Contain(material), manifest.AssetPath + " " + record.name);
                    }
                }
            }
        }

        [Test]
        public void NoVariantMaterialIsLeftThatNoKeywordSetNeeds()
        {
            var fadeShader = BuildingCutawayFadeVariants.FadeShaderOf(Config());
            var wanted = BuildingCutawayFadeVariants.KeywordSets(fadeShader).Keys
                .Select(BuildingCutawayFadeVariants.PathOf)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            var present = AssetDatabase.IsValidFolder(BuildingCutawayFadeVariants.Folder)
                ? AssetDatabase.FindAssets("t:Material", new[] { BuildingCutawayFadeVariants.Folder })
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray()
                : Array.Empty<string>();
            Assert.That(present, Is.EqualTo(wanted));
        }
    }
}
