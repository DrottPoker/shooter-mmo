using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.Client.WorldActors;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class WorldBuilderVegetationTests
    {
        private Scene scene;
        private string scenePath;
        private GameObject ground;
        private VegetationBrush brush;
        private readonly Vector3[] path = { new Vector3(-9f, 0f, 0f), new Vector3(9f, 0f, 0f) };
        private GameObject selection;

        [SetUp]
        public void SetUp()
        {
            selection = Selection.activeGameObject;
            scenePath = "Assets/VegetationTest" + System.Guid.NewGuid().ToString("N") + ".unity";
            Assert.That(AssetDatabase.CopyAsset("Assets/Scenes/CharacterSelect.unity", scenePath), Is.True);
            scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            ground = new GameObject("Ground");
            SceneManager.MoveGameObjectToScene(ground, scene);
            var floor = ground.AddComponent<BoxCollider>();
            floor.center = Vector3.down * 0.5f;
            floor.size = new Vector3(32f, 1f, 12f);
            Physics.SyncTransforms();
            brush = new VegetationBrush { radius = 2f, density = 0.4f, flowerDensity = 0.25f };
        }

        [TearDown]
        public void TearDown()
        {
            if (scene.IsValid() && scene.isLoaded)
            {
                EditorSceneManager.CloseScene(scene, true);
            }

            AssetDatabase.DeleteAsset(scenePath);
            Selection.activeGameObject = selection;
        }

        private VegetationPlant[] Plants()
        {
            return WorldBuilder.Shapes<VegetationPatch>(scene).SelectMany(patch => patch.Plants)
                .OrderBy(item => item.root.x).ThenBy(item => item.root.z).ToArray();
        }

        [Test]
        public void DensityKeepsSharedRootsAndAStrokeDoesNotAccumulate()
        {
            brush.layer = VegetationLayer.Grass;
            Assert.That(WorldBuilderCreate.PaintVegetation(scene, path, brush), Is.GreaterThan(2));
            var first = Plants();
            Assert.That(first.Length, Is.GreaterThan(30));
            var crossing = new[] { path[1], Vector3.zero, path[0], path[1] };
            Assert.That(WorldBuilderCreate.PaintVegetation(scene, crossing, brush), Is.Zero);
            brush.density = 0.9f;
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            var dense = Plants();
            Assert.That(dense.Length, Is.GreaterThan(first.Length));
            Assert.That(first, Is.SubsetOf(dense));
            brush.density = 0.4f;
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            Assert.That(Plants(), Is.EqualTo(first));
            brush.width *= 0.5f;
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            var thin = Plants();
            Assert.That(thin.Select(p => p.root), Is.EqualTo(first.Select(p => p.root)));
            Assert.That(thin.Select(p => p.width), Is.EqualTo(first.Select(p => p.width * 0.5f)));
            Assert.That(thin.All(p => Mathf.Abs(p.root.y) < 0.001f), Is.True);
            Assert.That(WorldBuilder.Shapes<Collider>(scene).Count, Is.EqualTo(1));
        }

        [Test]
        public void LawnFillsBetweenStableRootsAndThinsBackToTheOriginalGrass()
        {
            brush.layer = VegetationLayer.Grass;
            brush.SetPreset(VegetationPreset.Lawn);
            Assert.That(brush.shortFill, Is.EqualTo(1f));
            brush.shortFill = 0f;
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            var original = Plants();
            brush.shortFill = 0.5f;
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            var half = Plants();
            brush.shortFill = 1f;
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            var full = Plants();
            Assert.That(full.Length, Is.GreaterThan(original.Length * 4));
            Assert.That(full.Where(p => !p.IsShortFill), Is.EqualTo(original));
            Assert.That(full.Where(p => p.IsShortFill).All(p => p.height < brush.height && p.width < brush.width), Is.True);
            Assert.That(half, Is.SubsetOf(full));
            Assert.That(WorldBuilderCreate.PaintVegetation(scene, path, brush), Is.Zero);
            brush.shortFill = 0f;
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            Assert.That(Plants(), Is.EqualTo(original));
            brush.SetPreset(VegetationPreset.Lawn);
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            brush.SetPreset(VegetationPreset.Meadow);
            Assert.That(brush.shortFill, Is.Zero);
            WorldBuilderCreate.PaintVegetation(scene, path, brush, erase: true);
            Assert.That(Plants(), Is.Empty);
        }

        [Test]
        public void WindKeysVaryByClumpAndCanBeDisabledWithoutMovingRoots()
        {
            brush.layer = VegetationLayer.Grass;
            brush.height = 0.03f;
            brush.width = 0.004f;
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            var original = Plants();
            Assert.That(original.Select(p => p.WindKey).Distinct().Count(), Is.GreaterThan(30));
            brush.wind = false;
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            Assert.That(Plants().All(p => p.WindKey == 0f), Is.True);
            Assert.That(Plants().Select(p => p.root), Is.EqualTo(original.Select(p => p.root)));
            brush.wind = true;
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            Assert.That(Plants(), Is.EqualTo(original));
        }

        [Test]
        public void ErasingOneFlowerLeavesTheOthersAndGrassAlone()
        {
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            var all = Plants();
            Assert.That(all.Select(p => p.kind).Distinct().Count(), Is.EqualTo(5));
            brush.layer = VegetationLayer.Flowers;
            brush.flower = FlowerChoice.Violet;
            WorldBuilderCreate.PaintVegetation(scene, path, brush, erase: true);
            Assert.That(Plants(), Is.EqualTo(all.Where(p => p.kind != PlantKind.Violet)));
            brush.flower = FlowerChoice.Wildflowers;
            brush.flowerDensity = 0f;
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            Assert.That(Plants(), Is.EqualTo(all.Where(p => p.kind == PlantKind.Grass)));
            brush.flower = FlowerChoice.Cornflower;
            brush.flowerDensity = 1f;
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            Assert.That(Plants().Any(p => p.kind == PlantKind.Cornflower), Is.True);
            brush.layer = VegetationLayer.Grass;
            WorldBuilderCreate.PaintVegetation(scene, path, brush, erase: true);
            Assert.That(Plants().All(p => p.kind == PlantKind.Cornflower), Is.True);
        }

        [Test]
        public void OneUndoRestoresTheWholeDragAndRedoRestoresTheMaterial()
        {
            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            WorldBuilderCreate.PaintVegetation(scene, path, brush);
            var painted = Plants();
            Undo.FlushUndoRecordObjects();
            Undo.CollapseUndoOperations(group);
            Undo.PerformUndo();
            Assert.That(Plants(), Is.Empty);
            Undo.PerformRedo();
            Assert.That(Plants(), Is.EqualTo(painted));
            var field = WorldBuilder.Shapes<VegetationField>(scene).Single();
            Assert.That(field.GetComponentsInChildren<Transform>().All(t => t.gameObject.isStatic), Is.True);
            Assert.That(field.Material.shader.name, Is.EqualTo("Mmorpg/Vegetation"));
            Assert.That(ShaderUtil.ShaderHasError(field.Material.shader), Is.False);
            Undo.IncrementCurrentGroup();
            WorldBuilderCreate.PaintVegetation(scene, path, brush, erase: true);
            Assert.That(Plants(), Is.Empty);
            Undo.PerformUndo();
            Assert.That(Plants(), Is.EqualTo(painted));
        }

        [Test]
        public void MissesAndInvalidBrushesLeaveNoGroup()
        {
            Assert.That(WorldBuilderCreate.PaintVegetation(scene, new[] { Vector3.right * 100f }, brush), Is.Zero);
            brush.width = float.NaN;
            Assert.Throws<System.ArgumentException>(() => WorldBuilderCreate.PaintVegetation(scene, path, brush));
            Assert.That(WorldBuilder.Shapes<VegetationField>(scene), Is.Empty);
        }

        [Test]
        public void DisablingTheWaterAndRoadFiltersAllowsDeliberatePlacement()
        {
            var water = new GameObject("Water", typeof(MeshFilter), typeof(MeshRenderer), typeof(WaterBody));
            water.transform.SetParent(ground.transform);
            var mesh = new Mesh
            {
                vertices = new[] { new Vector3(-12, 1, -6), new Vector3(-12, 1, 6), new Vector3(0, 1, 6), new Vector3(0, 1, -6) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 }
            };
            water.GetComponent<MeshFilter>().sharedMesh = mesh;
            var roads = new GameObject("Roads");
            roads.transform.SetParent(ground.transform);
            var road = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(road.GetComponent<Collider>());
            road.transform.SetParent(roads.transform);
            road.transform.position = Vector3.right * 6f;
            road.transform.localScale = new Vector3(12f, 0.01f, 12f);
            try
            {
                WorldBuilderCreate.PaintVegetation(scene, path, brush);
                Assert.That(Plants(), Is.Empty);
                brush.avoidWater = false;
                WorldBuilderCreate.PaintVegetation(scene, path, brush);
                Assert.That(Plants().Any(p => p.root.x < 0f), Is.True);
                Assert.That(Plants().Any(p => p.root.x > 0f), Is.False);
                brush.avoidRoads = false;
                WorldBuilderCreate.PaintVegetation(scene, path, brush);
                Assert.That(Plants().Any(p => p.root.x > 0f), Is.True);
                brush.avoidWater = true;
                brush.avoidRoads = true;
                brush.density = 0f;
                brush.flowerDensity = 0f;
                Assert.That(WorldBuilderCreate.PaintVegetation(scene, path, brush), Is.Zero);
                WorldBuilderCreate.PaintVegetation(scene, path, brush, erase: true);
                Assert.That(Plants(), Is.Empty);
            }
            finally
            {
                Object.DestroyImmediate(mesh);
            }
        }

        [Test]
        public void OnlyRootsOnTerrainFollowLaterSculpting()
        {
            var data = new TerrainData { heightmapResolution = 33, size = new Vector3(12, 8, 12) };
            var tile = Terrain.CreateTerrainGameObject(data);
            SceneManager.MoveGameObjectToScene(tile, scene);
            tile.transform.position = new Vector3(-12f, 0.5f, -6f);
            try
            {
                Physics.SyncTransforms();
                WorldBuilderCreate.PaintVegetation(scene, path, brush);
                Assert.That(Plants().Any(p => p.onTerrain), Is.True);
                Assert.That(Plants().Any(p => !p.onTerrain), Is.True);
                var heights = new float[33, 33];
                for (var z = 0; z < 33; z++)
                {
                    for (var x = 0; x < 33; x++)
                    {
                        heights[z, x] = 0.25f;
                    }
                }

                data.SetHeights(0, 0, heights);
                Assert.That(VegetationSurface.FollowTerrain(scene), Is.True);
                foreach (var plant in Plants())
                {
                    Assert.That(plant.root.y, Is.EqualTo(plant.onTerrain ? 2.5f : 0f).Within(0.001f));
                }

                Assert.That(VegetationSurface.FollowTerrain(scene), Is.False);
            }
            finally
            {
                Object.DestroyImmediate(tile);
                Object.DestroyImmediate(data);
            }
        }

        [Test]
        public void BrushOptionsExposeIndependentDensitiesAndWidth()
        {
            var root = new VisualElement();
            _ = new WorldBuilderPlacement(root, () => { }, () => { }, () => { }, new WorldBuilderCaves());
            root.Q<WorldBuilderPlacement.ChoiceButton>("tab-Vegetation").Choose();
            Assert.That(root.Q<Button>("place-in-scene").text, Is.EqualTo("Paint in Scene"));
            var sliders = root.Query<Slider>().ToList().Select(slider => slider.label).ToArray();
            Assert.That(sliders, Does.Contain("Grass %"));
            Assert.That(sliders, Does.Contain("Short fill %"));
            Assert.That(sliders, Does.Contain("Flowers %"));
            Assert.That(sliders, Does.Contain("Width (mm)"));
            root.Q<WorldBuilderPlacement.ChoiceButton>("tool-Grass").Choose();
            Assert.That(root.Q<EnumField>("flower-type"), Is.Null);
            root.Q<WorldBuilderPlacement.ChoiceButton>("tool-Flowers").Choose();
            Assert.That(root.Q<EnumField>("flower-type"), Is.Not.Null);
            Assert.That(root.Query<Slider>().ToList().Any(slider => slider.label == "Grass %" || slider.label == "Short fill %"), Is.False);
        }

        [Test]
        public void TramplingFollowsMotionRecoversAndDoesNotBridgeTeleports()
        {
            var bend = ground.AddComponent<VegetationPresentation>();
            var actor = new GameObject("Walker").transform;
            actor.SetParent(ground.transform);
            void Step(float x, float seconds)
            {
                actor.position = Vector3.right * x;
                bend.Consider(actor, actor.position);
                bend.Publish(seconds);
            }

            try
            {
                Step(0f, 0.1f);
                Step(1f, 0.1f);
                Assert.That(Shader.GetGlobalVectorArray("_VegetationTrails")[0].x, Is.InRange(0.1f, 0.9f));
                Step(1f, 1f);
                Assert.That(Shader.GetGlobalVectorArray("_VegetationTrails")[0].x, Is.EqualTo(1f).Within(0.005f));
                Step(20f, 0.02f);
                Assert.That(Shader.GetGlobalVectorArray("_VegetationTrails")[0].x, Is.EqualTo(20f));
            }
            finally
            {
                Shader.SetGlobalInteger("_VegetationCount", 0);
            }
        }
    }
}
