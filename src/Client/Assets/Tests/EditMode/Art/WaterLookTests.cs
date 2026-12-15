using Mmorpg.Client.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // A zone gives its water its own colors with a variant of the water material that overrides
    // only them. Rebuilding the water assets keeps the variant's colors and passes every other
    // part of the look on to it.
    public sealed class WaterLookTests
    {
        private const string VariantPath = WaterAssets.Directory + "/M_Water_TestLook.mat";

        [TearDown]
        public void DeleteVariant()
        {
            AssetDatabase.DeleteAsset(VariantPath);
        }

        [Test]
        public void TheNearestSurfaceAndItsLitSprayUseTheGeneratedPasses()
        {
            var surface = AssetDatabase.LoadAssetAtPath<Material>(WaterAssets.SurfaceMaterialPath);
            var falls = AssetDatabase.LoadAssetAtPath<Material>(WaterAssets.WaterfallMaterialPath);
            var ring = AssetDatabase.LoadAssetAtPath<Material>(WaterAssets.RingMaterialPath);
            var spray = AssetDatabase.LoadAssetAtPath<Material>(WaterAssets.SprayMaterialPath);
            Assert.That(surface.FindPass("WaterDepth"), Is.GreaterThanOrEqualTo(0));
            Assert.That(surface.FindPass("WaterForward"), Is.GreaterThanOrEqualTo(0));
            Assert.That(falls.FindPass("ReflectedWaterfall"), Is.GreaterThanOrEqualTo(0));
            Assert.That(falls.FindPass("WaterfallForward"), Is.GreaterThanOrEqualTo(0));
            Assert.That(spray.FindPass("WaterParticles"), Is.GreaterThanOrEqualTo(0));
            Assert.That(spray.renderQueue, Is.GreaterThan(surface.renderQueue));
            Assert.That(ring.GetFloat("_Mist"), Is.Zero);
            Assert.That(spray.GetFloat("_Mist"), Is.EqualTo(1f));
            Assert.That(spray.GetTexture("_Masks"), Is.SameAs(surface.GetTexture("_Masks")));
        }

        [Test]
        public void AWaterLookVariantKeepsItsColorsWhenTheWaterAssetsAreRebuilt()
        {
            var water = AssetDatabase.LoadAssetAtPath<Material>(WaterAssets.SurfaceMaterialPath);
            var deep = new Color(0.01f, 0.07f, 0.13f, 1f);
            var variant = new Material(water)
            {
                parent = water
            };
            variant.SetColor("_DeepColor", deep);
            AssetDatabase.CreateAsset(variant, VariantPath);

            WaterAssets.CreateOrUpdate();

            var rebuilt = AssetDatabase.LoadAssetAtPath<Material>(VariantPath);
            Assert.That(rebuilt.parent, Is.EqualTo(water));
            Assert.That(rebuilt.shader.name, Is.EqualTo(WaterAssets.ShaderName));
            Assert.That(rebuilt.IsPropertyOverriden("_DeepColor"), Is.True);
            Assert.That(((Vector4)(rebuilt.GetColor("_DeepColor") - deep)).magnitude, Is.LessThan(0.0001f));
            Assert.That(rebuilt.IsPropertyOverriden("_ShallowColor"), Is.False);
            Assert.That(
                ((Vector4)(rebuilt.GetColor("_ShallowColor") - water.GetColor("_ShallowColor"))).magnitude,
                Is.LessThan(0.0001f));
            Assert.That(rebuilt.GetTexture("_Masks"), Is.EqualTo(water.GetTexture("_Masks")));
        }
    }
}
