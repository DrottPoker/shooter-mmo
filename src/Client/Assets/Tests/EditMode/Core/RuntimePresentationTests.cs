using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Mmorpg.Client.Core;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Ui;
using Mmorpg.Client.WorldActors;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class RuntimePresentationTests
    {
        private const string ClientConfigPath = "Assets/Content/Config/ClientConfig.asset";

        // A player build has no default material for URP, so every primitive created at runtime
        // needs the authored material, or it renders with the pink error shader.
        [Test]
        public void TheClientConfigurationCarriesAUrpMaterialForRuntimePrimitives()
        {
            var config = AssetDatabase.LoadAssetAtPath<ClientConfig>(ClientConfigPath);

            Assert.That(config, Is.Not.Null);
            Assert.That(config.RuntimePrimitiveMaterial, Is.Not.Null);
            Assert.That(
                config.RuntimePrimitiveMaterial.shader.name,
                Does.StartWith("Universal Render Pipeline/"));
            Assert.That(config.RuntimePrimitiveMaterial.shader.isSupported, Is.True);
        }

        // The Debug menu draws its lines with this material, color by color, so it must be an
        // unlit URP material with a base color.
        [Test]
        public void TheClientConfigurationCarriesAnUnlitUrpMaterialForDebugLines()
        {
            var config = AssetDatabase.LoadAssetAtPath<ClientConfig>(ClientConfigPath);

            Assert.That(config, Is.Not.Null);
            Assert.That(config.DebugLineMaterial, Is.Not.Null);
            Assert.That(config.DebugLineMaterial.shader.name, Is.EqualTo("Universal Render Pipeline/Unlit"));
            Assert.That(config.DebugLineMaterial.shader.isSupported, Is.True);
            Assert.That(config.DebugLineMaterial.HasProperty("_BaseColor"), Is.True);
        }

        // Players and Mobs leave rings and spray in water, drawn with the water's own particle
        // materials.
        [Test]
        public void TheClientConfigurationCarriesTheWaterWakeMaterials()
        {
            var config = AssetDatabase.LoadAssetAtPath<ClientConfig>(ClientConfigPath);

            Assert.That(config, Is.Not.Null);
            Assert.That(config.WaterRingMaterial, Is.EqualTo(AssetDatabase.LoadAssetAtPath<Material>(WaterAssets.RingMaterialPath)));
            Assert.That(config.WaterSprayMaterial, Is.EqualTo(AssetDatabase.LoadAssetAtPath<Material>(WaterAssets.SprayMaterialPath)));
            foreach (var material in new[] { config.WaterRingMaterial, config.WaterSprayMaterial })
            {
                Assert.That(material.shader.name, Is.EqualTo(WaterAssets.ParticleShaderName), material.name);
                Assert.That(material.shader.isSupported, Is.True, material.name);
                Assert.That(material.GetTexture("_BaseMap"), Is.Not.Null, material.name);
            }
        }

        // The building cutaway fades a part through runtime copies of its URP Lit materials on
        // this shader, so it must take every property of Lit and add the fade.
        [Test]
        public void TheClientConfigurationCarriesTheBuildingCutawayFadeShader()
        {
            var config = AssetDatabase.LoadAssetAtPath<ClientConfig>(ClientConfigPath);
            var lit = Shader.Find(BuildingCutawayController.FadingShaderName);

            Assert.That(config, Is.Not.Null);
            var shader = config.BuildingCutawayFadeShader;
            Assert.That(shader, Is.EqualTo(AssetDatabase.LoadAssetAtPath<Shader>(BuildingCutawayControllerTests.FadeShaderPath)));
            Assert.That(shader.isSupported, Is.True);
            Assert.That(ShaderUtil.ShaderHasError(shader), Is.False);
            Assert.That(shader.FindPropertyIndex(BuildingCutawayController.FadeProperty), Is.GreaterThanOrEqualTo(0));
            Assert.That(lit, Is.Not.Null);
            for (var index = 0; index < lit.GetPropertyCount(); index++)
            {
                var property = lit.GetPropertyName(index);
                Assert.That(shader.FindPropertyIndex(property), Is.GreaterThanOrEqualTo(0), property);
            }
        }

        [Test]
        public void RuntimeScriptsCreatePrimitivesOnlyThroughRuntimePrimitives()
        {
            var scriptsRoot = Path.Combine(Application.dataPath, "Scripts");
            var offenders = Directory
                .EnumerateFiles(scriptsRoot, "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.EndsWith(
                    Path.DirectorySeparatorChar + "RuntimePrimitives.cs",
                    StringComparison.Ordinal))
                .Where(path => File.ReadAllText(path).Contains("GameObject.CreatePrimitive("))
                .Select(path => path.Substring(scriptsRoot.Length + 1))
                .ToArray();

            Assert.That(offenders, Is.Empty);
        }

        [Test]
        public void RuntimePrimitivesUseTheGivenMaterial()
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            var primitive = RuntimePrimitives.Create(PrimitiveType.Cube, material);
            try
            {
                Assert.That(primitive.GetComponent<Renderer>().sharedMaterial, Is.SameAs(material));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(primitive);
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        // Characters move in Update, the camera follows in LateUpdate, and the health bars,
        // nameplates, and quest markers are placed after the camera, so a bar never trails the
        // head it belongs to.
        [Test]
        public void HealthBarsArePlacedAfterTheCameraFollowedThePlayer()
        {
            var cameraOrder = ExecutionOrder(typeof(OrbitCameraController));
            var hudOrder = ExecutionOrder(typeof(TemporaryCombatHud));
            var nameplateOrder = ExecutionOrder(typeof(WorldNameplates));
            var questMarkerOrder = ExecutionOrder(typeof(WorldQuestMarkers));

            Assert.That(cameraOrder, Is.GreaterThan(0));
            Assert.That(hudOrder, Is.GreaterThan(cameraOrder));
            Assert.That(nameplateOrder, Is.GreaterThan(cameraOrder));
            Assert.That(questMarkerOrder, Is.GreaterThan(cameraOrder));
        }

        // The building cutaway decides before the camera moves, so the camera passes the walls
        // it cut, and the characters on a hidden storey are concealed after it decided and
        // before anything is placed over their heads.
        [Test]
        public void TheCutawayDecidesBeforeTheCameraAndConcealsBeforeTheHeadsAreMarked()
        {
            var cutawayOrder = ExecutionOrder(typeof(BuildingCutawayController));
            var concealmentOrder = ExecutionOrder(typeof(CutawayConcealment));

            Assert.That(cutawayOrder, Is.GreaterThan(ExecutionOrder(typeof(CharacterLocomotionAnimator))));
            Assert.That(cutawayOrder, Is.LessThan(ExecutionOrder(typeof(OrbitCameraController))));
            Assert.That(concealmentOrder, Is.GreaterThan(cutawayOrder));
            Assert.That(concealmentOrder, Is.LessThan(ExecutionOrder(typeof(WorldNameplates))));
            Assert.That(concealmentOrder, Is.LessThan(ExecutionOrder(typeof(WorldQuestMarkers))));
        }

        // The place presenter and its environment act after the characters moved and before the
        // cutaway and the camera, so the camera turns and passes walls in the frame of the change,
        // and the cover draws the presenter's alpha of the same frame.
        [Test]
        public void ThePlaceIsPresentedBeforeTheCutawayAndTheCamera()
        {
            var placeOrder = ExecutionOrder(typeof(PlaceTransitionPresenter));

            Assert.That(ExecutionOrder(typeof(WorldPlaceEnvironment)), Is.EqualTo(placeOrder));
            Assert.That(placeOrder, Is.GreaterThan(ExecutionOrder(typeof(CharacterLocomotionAnimator))));
            Assert.That(placeOrder, Is.LessThan(ExecutionOrder(typeof(BuildingCutawayController))));
            Assert.That(placeOrder, Is.LessThan(ExecutionOrder(typeof(OrbitCameraController))));
            Assert.That(ExecutionOrder(typeof(WorldCover)), Is.GreaterThan(placeOrder));
        }

        private static int ExecutionOrder(Type type)
        {
            var attribute = type.GetCustomAttribute<DefaultExecutionOrder>();
            Assert.That(attribute, Is.Not.Null, type.Name + " has no fixed execution order.");
            return attribute.order;
        }
    }
}
