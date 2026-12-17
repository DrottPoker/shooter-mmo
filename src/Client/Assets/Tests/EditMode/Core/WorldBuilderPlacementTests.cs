using System.IO;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Editor;
using Mmorpg.WorldData.Worlds;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class WorldBuilderPlacementTests
    {
        private Scene scene;
        private GameObject environment;
        private string name;
        private string path;
        private bool hadFolder;

        [SetUp]
        public void SetUp()
        {
            name = "PlacementTest" + System.Guid.NewGuid().ToString("N");
            path = "Assets/" + name + ".unity";
            hadFolder = AssetDatabase.IsValidFolder(WorldBuilderAssets.Root);
            Assert.That(AssetDatabase.CopyAsset("Assets/Scenes/CharacterSelect.unity", path), Is.True);
            scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            environment = new GameObject("Environment");
            SceneManager.MoveGameObjectToScene(environment, scene);
            environment.AddComponent<WorldCollisionAuthoring>();
        }

        [TearDown]
        public void TearDown()
        {
            if (scene.IsValid() && scene.isLoaded)
            {
                EditorSceneManager.CloseScene(scene, true);
            }

            AssetDatabase.DeleteAsset(path);
            AssetDatabase.DeleteAsset(WorldBuilderAssets.Root + "/" + name);
            if (!hadFolder && AssetDatabase.IsValidFolder(WorldBuilderAssets.Root)
                && !Directory.EnumerateFileSystemEntries(WorldBuilderAssets.Root).Any())
            {
                AssetDatabase.DeleteAsset(WorldBuilderAssets.Root);
            }
        }

        [Test]
        public void HandBuiltGroupsSurviveReplacingTheDevelopmentLayout()
        {
            var generated = new GameObject("Props");
            generated.transform.SetParent(environment.transform);
            var position = new Vector3(15f, 4f, -6f);
            var tree = WorldBuilderCreate.AddProp(scene, WorldProp.Tree, position, 90f, 1.5f);
            Assert.That(tree.transform.parent.name, Is.Not.EqualTo(generated.name));
            tree.transform.parent.name = "My forest";
            var next = WorldBuilderCreate.AddProp(scene, WorldProp.Tree, position + Vector3.right * 5f);
            var stroke = WorldBuilderCreate.AddStroke(scene, new[] { position }, 4f, -2f);

            DevelopmentWorldBuilder.ClearLayout(environment.transform);

            Assert.That(generated == null, Is.True);
            Assert.That(tree.transform.position, Is.EqualTo(position));
            Assert.That(tree.transform.localScale, Is.EqualTo(Vector3.one * 1.5f));
            Assert.That(tree.transform.eulerAngles.y, Is.EqualTo(90f).Within(0.001f));
            Assert.That(tree.GetComponentsInChildren<Collider>().Single().name, Is.EqualTo("Trunk"));
            Assert.That(tree.GetComponent<CameraPassable>(), Is.Not.Null);
            Assert.That(next.name, Is.Not.EqualTo(tree.name), "distinct stable collision paths");
            Assert.That(next.transform.parent, Is.EqualTo(tree.transform.parent));
            Assert.That(tree.transform.parent.parent, Is.EqualTo(environment.transform));
            Assert.That(stroke.transform.parent.parent, Is.EqualTo(environment.transform));
        }

        [Test]
        public void AQuickDragSpacesPropsAcrossTheSurfaceAndSkipsGaps()
        {
            var ground = environment.AddComponent<BoxCollider>();
            ground.center = new Vector3(6f, -0.5f, 0f);
            ground.size = new Vector3(14f, 1f, 2f);
            var ledge = environment.AddComponent<BoxCollider>();
            ledge.center = new Vector3(20f, 0f, 0f);
            ledge.size = new Vector3(2f, 1f, 2f);
            Physics.SyncTransforms();
            var row = new System.Collections.Generic.List<Vector3> { Vector3.up * 0.25f };

            WorldBuilderPlacement.ExtendRow(scene, row, new Vector3(20f, 0.75f, 0f), 5f, 0f, 0.25f);

            Assert.That(row.Select(sample => sample.x), Is.EqualTo(new[] { 0f, 5f, 10f, 20f }));
            Assert.That(row.Select(sample => sample.y), Is.EqualTo(new[] { 0.25f, 0.25f, 0.25f, 0.75f }).Within(0.001f));
        }

        [Test]
        public void SnappingAndDraggingFindTheHillAboveThePickAndBelowTheRoof()
        {
            var tile = WorldBuilderCreate.AddTile(scene, Vector3.zero);
            var data = tile.terrainData;
            var heights = data.GetHeights(0, 0, data.heightmapResolution, data.heightmapResolution);
            for (var z = 63; z <= 65; z++)
            {
                for (var x = 63; x <= 65; x++)
                {
                    heights[z, x] = (6f - tile.GetPosition().y) / data.size.y;
                }
            }

            data.SetHeights(0, 0, heights);
            var roof = environment.AddComponent<BoxCollider>();
            roof.center = Vector3.up * 12f;
            roof.size = new Vector3(4f, 1f, 4f);
            Physics.SyncTransforms();

            var snap = new WorldBuilderPlacement.SurfaceProjection(scene, 8f);
            Assert.That(snap.TryProject(new Vector3(3f, 0f, 0f), out var hit), Is.True);
            Assert.That(hit.x, Is.Zero.Within(0.001f));
            Assert.That(hit.y, Is.EqualTo(6f).Within(0.002f));

            var row = new System.Collections.Generic.List<Vector3> { new Vector3(-5f, 0.25f, 0f) };
            WorldBuilderPlacement.ExtendRow(scene, row, new Vector3(5f, 0.25f, 0f), 5f, 0f, 0.25f);
            Assert.That(row.Select(point => point.y), Is.EqualTo(new[] { 0.25f, 6.25f, 0.25f }).Within(0.002f));
        }

        [Test]
        public void APropIsAnUndoablePrefabInstanceAndPickingIgnoresTriggersAndOtherScenes()
        {
            const string asset = "Assets/Prefabs/WorldActors/Resource_OakTree.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(asset);
            var ground = WorldBuilderCreate.AddProp(scene, WorldProp.Crate, Vector3.zero);
            var trigger = WorldBuilderCreate.AddProp(scene, WorldProp.Crate, Vector3.up * 3f);
            trigger.GetComponentInChildren<Collider>().isTrigger = true;
            var other = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                other.transform.position = Vector3.up * 5f;
                Physics.SyncTransforms();
                var ray = new Ray(Vector3.up * 20f, Vector3.down);
                Assert.That(WorldBuilderPlacement.Surface(scene, ray, false, out var hit), Is.True);
                Assert.That(hit.y, Is.EqualTo(1f).Within(0.001f));
                Assert.That(WorldBuilderPlacement.Surface(scene, ray, true, out _), Is.False);
                Assert.Throws<System.ArgumentException>(() => WorldBuilderCreate.AddProp(scene, WorldProp.Prefab, hit, prefab: ground));
                Undo.IncrementCurrentGroup();
                var instance = WorldBuilderCreate.AddProp(scene, WorldProp.Prefab, hit, prefab: prefab);
                Assert.That(instance.scene, Is.EqualTo(scene));
                Assert.That(PrefabUtility.GetCorrespondingObjectFromSource(instance), Is.EqualTo(prefab));
                Undo.PerformUndo();
                Assert.That(instance == null, Is.True);
                Assert.That(ground != null, Is.True);
            }
            finally
            {
                Object.DestroyImmediate(other);
            }
        }

        [Test]
        public void ANewTileKeepsItsLayersAndRefusesAnOverlap()
        {
            Assert.That(EditorSceneManager.SaveScene(scene, path), Is.True);
            var tile = WorldBuilderCreate.AddTile(scene, new Vector3(-125f, 2f, 1f));
            var data = tile.terrainData;
            Assert.That(tile.GetPosition(), Is.EqualTo(new Vector3(-192f, -14f, -64f)));
            Assert.That(data.GetHeight(64, 64) + tile.GetPosition().y, Is.EqualTo(2f).Within(0.002f));
            Assert.That(tile.GetComponent<TerrainCollider>().terrainData, Is.EqualTo(data));
            Assert.That(tile.GetComponent<WorldBuilderTerrain>().BedLayer, Is.EqualTo(data.terrainLayers[1]));
            Assert.Throws<System.InvalidOperationException>(() => WorldBuilderCreate.AddTile(scene, new Vector3(-129f, 0f, -1f)));
            Assert.That(WorldBuilderAssets.TerrainsOf(scene).Count(), Is.EqualTo(1));
            var dataPath = AssetDatabase.GetAssetPath(data);
            EditorSceneManager.SaveScene(scene);
            EditorSceneManager.CloseScene(scene, true);
            AssetDatabase.ImportAsset(dataPath, ImportAssetOptions.ForceSynchronousImport);
            var loaded = AssetDatabase.LoadAssetAtPath<TerrainData>(dataPath);
            Assert.That(loaded.terrainLayers.Length, Is.EqualTo(2));
            Assert.That(loaded.GetAlphamaps(0, 0, 1, 1)[0, 0, 0], Is.EqualTo(1f));
        }

        [TestCase("development-world-1")]
        [TestCase("development-world-2")]
        public void MovingThePlayerStartPreservesEverythingElseAndChecksTheSurface(string id)
        {
            var directory = ContentLayout.WorldDirectory(RepositoryLayout.ContentRoot(RepositoryLayout.FindRoot()), id);
            var original = File.ReadAllText(Path.Combine(directory, WorldManifestFormat.FileName));
            var spawn = JsonUtility.FromJson<WorldManifestDocument>(original).spawn;
            var text = WorldBuilderSpawns.WithPlayerStart(original, new Vector3(3.5f, 0f, 1f), 90f);
            var moved = JsonUtility.FromJson<WorldManifestDocument>(text).spawn;
            Assert.That(moved.x, Is.EqualTo(3.5f));
            Assert.That(moved.yawDegrees, Is.EqualTo(90f));
            Assert.That(WorldBuilderSpawns.WithPlayerStart(text, new Vector3(spawn.x, spawn.y, spawn.z), spawn.yawDegrees), Is.EqualTo(original));
            Assert.Throws<WorldManifestValidationException>(() => WorldBuilderSpawns.WithPlayerStart(original, new Vector3(0, 0, 1002), 0f));
            Assert.Throws<System.InvalidOperationException>(() => WorldBuilderSpawns.WorldId(scene), "an unrelated scene cannot edit a World");
        }
    }
}
