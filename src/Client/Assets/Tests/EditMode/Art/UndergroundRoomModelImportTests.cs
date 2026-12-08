using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    // An underground room's model imports as a room that collides and shines:
    // UndergroundRoomModelImport turns its collider proxies into colliders without a renderer and
    // gives its light objects the lights of its export record. The hierarchy is built here as the
    // FBX import leaves it; see docs/ART_PIPELINE.md, Underground Rooms.
    public sealed class UndergroundRoomModelImportTests
    {
        private static readonly ArtLightRecord Torch = new ArtLightRecord { name = "Light_Torch", color = "#FF8040", intensity = 1.5f, range = 3f };

        private readonly List<Object> created = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var item in created)
            {
                if (item != null)
                {
                    Object.DestroyImmediate(item);
                }
            }

            created.Clear();
        }

        // A room as its FBX imports: the model root, the room's root, a floor with its box
        // collider, a mesh collider for a stair, and a torch.
        private GameObject Room()
        {
            var model = new GameObject("Mine_Room");
            created.Add(model);
            var room = Child(model.transform, "Mine", Vector3.zero, Quaternion.identity);
            var floor = Child(room, "Floor", new Vector3(2f, 0f, 2f), Quaternion.identity);
            Draw(floor, Quad(4f, 4f));
            var floorBox = Child(room, "Col_Box_Floor", new Vector3(2f, -0.05f, 2f), Quaternion.identity);
            Draw(floorBox, Box(new Vector3(4f, 0.1f, 4f)));
            var stair = Child(room, "Col_Mesh_Stair", new Vector3(1f, 0f, 1f), Quaternion.identity);
            Draw(stair, Box(new Vector3(1f, 0.5f, 2f)));
            Child(room, "Light_Torch", new Vector3(2f, 2f, 3.5f), Quaternion.identity);
            return model;
        }

        private static Transform Child(Transform parent, string name, Vector3 position, Quaternion rotation)
        {
            var child = new GameObject(name).transform;
            child.SetParent(parent, false);
            child.localPosition = position;
            child.localRotation = rotation;
            return child;
        }

        private void Draw(Transform transform, Mesh mesh)
        {
            created.Add(mesh);
            transform.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            transform.gameObject.AddComponent<MeshRenderer>();
        }

        // A flat face on the plane z = 0 toward +Z, from the floor up.
        private static Mesh Quad(float width, float height)
        {
            var mesh = new Mesh
            {
                vertices = new[]
                {
                    new Vector3(-width / 2f, 0f, 0f), new Vector3(width / 2f, 0f, 0f),
                    new Vector3(width / 2f, height, 0f), new Vector3(-width / 2f, height, 0f),
                },
                triangles = new[] { 0, 2, 1, 0, 3, 2 },
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh Box(Vector3 size)
        {
            var half = size / 2f;
            var mesh = new Mesh
            {
                vertices = Enumerable.Range(0, 8)
                    .Select(corner => new Vector3(
                        (corner & 1) == 0 ? -half.x : half.x,
                        (corner & 2) == 0 ? -half.y : half.y,
                        (corner & 4) == 0 ? -half.z : half.z))
                    .ToArray(),
                triangles = new[] { 0, 2, 1, 1, 2, 3, 4, 5, 6, 5, 7, 6, 0, 1, 4, 1, 5, 4, 2, 6, 3, 3, 6, 7, 0, 4, 2, 2, 4, 6, 1, 3, 5, 3, 7, 5 },
            };
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Transform Find(GameObject model, string name)
        {
            return model.GetComponentsInChildren<Transform>(true).Single(transform => transform.name == name);
        }

        [Test]
        public void ColliderProxiesBecomeCollidersAndLightsTakeTheirRecord()
        {
            var model = Room();
            Assert.That(UndergroundRoomModelImport.Apply(model, new[] { Torch }), Is.Empty);

            foreach (var name in new[] { "Col_Box_Floor", "Col_Mesh_Stair" })
            {
                var proxy = Find(model, name);
                Assert.That(proxy.GetComponent<Renderer>(), Is.Null, name);
                Assert.That(proxy.GetComponent<MeshFilter>(), Is.Null, name);
            }

            Assert.That(Find(model, "Col_Box_Floor").GetComponent<BoxCollider>().size, Is.EqualTo(new Vector3(4f, 0.1f, 4f)));
            var stair = Find(model, "Col_Mesh_Stair").GetComponent<MeshCollider>();
            Assert.That(stair, Is.Not.Null);
            Assert.That(stair.convex, Is.False);
            Assert.That(stair.sharedMesh, Is.Not.Null);

            var light = Find(model, "Light_Torch").GetComponent<Light>();
            Assert.That(light, Is.Not.Null);
            Assert.That(ColorUtility.TryParseHtmlString(Torch.color, out var color), Is.True);
            Assert.That(light.type, Is.EqualTo(LightType.Point));
            Assert.That(light.color, Is.EqualTo(color));
            Assert.That(light.intensity, Is.EqualTo(Torch.intensity));
            Assert.That(light.range, Is.EqualTo(Torch.range));
            Assert.That(light.shadows, Is.EqualTo(LightShadows.None));
            Assert.That(light.lightmapBakeType, Is.EqualTo(LightmapBakeType.Realtime));
            Assert.That(light.renderMode, Is.EqualTo(LightRenderMode.Auto));
        }

        [Test]
        public void ADrawnMeshKeepsItsRendererWithoutAColliderAndARoomHasNoCutawayOrOneSidedWall()
        {
            var model = Room();
            Assert.That(UndergroundRoomModelImport.Apply(model, new[] { Torch }), Is.Empty);

            var floor = Find(model, "Floor");
            Assert.That(floor.GetComponent<MeshRenderer>(), Is.Not.Null);
            Assert.That(floor.GetComponent<MeshFilter>(), Is.Not.Null);
            Assert.That(floor.GetComponent<Collider>(), Is.Null);
            Assert.That(model.GetComponentsInChildren<BuildingCutaway>(true), Is.Empty);
            Assert.That(model.GetComponentsInChildren<OneSidedWall>(true), Is.Empty);
        }

        [Test]
        public void ALightWithoutARecordOrARecordWithoutALightFailsTheImport()
        {
            Assert.That(UndergroundRoomModelImport.Apply(Room(), Array.Empty<ArtLightRecord>()),
                Does.Contain("Light_Torch has no record").And.Contain("export the underground room again"));
            var lantern = new ArtLightRecord { name = "Light_Lantern", color = "#FFFFFF", intensity = 1f, range = 2f };
            Assert.That(UndergroundRoomModelImport.Apply(Room(), new[] { Torch, lantern }), Does.Contain("Light_Lantern"));
        }

        [Test]
        public void ARoomWithMoreThanOneRootObjectFailsTheImport()
        {
            var model = Room();
            Child(model.transform, "Other", Vector3.zero, Quaternion.identity);
            Assert.That(UndergroundRoomModelImport.Apply(model, new[] { Torch }), Does.Contain("one root object"));
        }

        // Every exported underground room imports with its colliders on its proxies, without a
        // renderer, and without a cutaway or a one-sided wall.
        [Test]
        public void EveryUndergroundRoomImportsWithItsColliders()
        {
            foreach (var manifest in ArtAssetManifests.UndergroundRooms())
            {
                var path = manifest.UnityTargetPath;
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.That(model, Is.Not.Null, path);
                Assert.That(model.GetComponentsInChildren<BuildingCutaway>(true), Is.Empty, path);
                Assert.That(model.GetComponentsInChildren<OneSidedWall>(true), Is.Empty, path);
                foreach (var collider in model.GetComponentsInChildren<Collider>(true))
                {
                    var name = path + " " + collider.name;
                    var box = collider.name.StartsWith(StaticModelParts.BoxPrefix, StringComparison.Ordinal);
                    var mesh = collider.name.StartsWith(StaticModelParts.MeshPrefix, StringComparison.Ordinal);
                    Assert.That(box ? collider is BoxCollider : mesh && collider is MeshCollider meshCollider && !meshCollider.convex,
                        Is.True, name);
                    Assert.That(collider.GetComponent<Renderer>(), Is.Null, name);
                }
            }
        }

        // The quarry mine's model, a room over a World's terrain, imports with the colliders and
        // lights that quarry_mine.py builds: box colliders for its pillars, the bridge, the chasm's
        // curbs, the timber's posts, and the torch stands, no mesh collider, and the five torches'
        // lights.
        [Test]
        public void TheQuarryMineImportsWithItsCollidersAndLights()
        {
            var path = ArtAssetManifests.LoadAsset("art/Underground/QuarryMine").UnityTargetPath;
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.That(model, Is.Not.Null, path);
            var boxes = model.GetComponentsInChildren<BoxCollider>(true).Select(box => box.name).ToArray();
            Assert.That(boxes, Has.Length.EqualTo(44), path);
            Assert.That(model.GetComponentsInChildren<MeshCollider>(true), Is.Empty, path);
            Assert.That(model.GetComponentsInChildren<Light>(true), Has.Length.EqualTo(5), path);
            Assert.That(model.GetComponentsInChildren<OneSidedWall>(true), Is.Empty, path);
            Assert.That(boxes, Is.SupersetOf(new[]
            {
                "Col_Box_EntryPostLeft", "Col_Box_EntryPostRight", "Col_Box_ShaftPostLeft", "Col_Box_ShaftPostRight",
                "Col_Box_BridgeDeck", "Col_Box_BridgeRailSouth", "Col_Box_BridgeRailNorth",
                "Col_Box_ChasmCurbWestSouth", "Col_Box_ChasmCurbWestNorth", "Col_Box_ChasmCurbEastSouth", "Col_Box_ChasmCurbEastNorth"
            }), path);
        }
    }
}
