using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    // An underground room's model imports as a room that collides, shines, and draws its outer walls
    // toward the room only: UndergroundRoomModelImport turns its collider proxies into colliders
    // without a renderer, gives its light objects the lights of its export record, and gives the box
    // of every outer wall a OneSidedWall that names the wall's drawn face. The hierarchy is built here
    // as the FBX import leaves it, a wall's Blender +Y its local +Z; see docs/ART_PIPELINE.md,
    // Underground Rooms.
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

        // A room as its FBX imports: the model root, the room's root, a north wall at Z 4 whose
        // Blender +Y, its local +Z, points south into the room, with its box behind its face, a
        // floor with its box collider, a mesh collider for a stair, and a torch.
        private GameObject Room(Quaternion? boxTurn = null, int boxes = 1)
        {
            var model = new GameObject("Cellar_Room");
            created.Add(model);
            var room = Child(model.transform, "Cellar", Vector3.zero, Quaternion.identity);
            var wall = Child(room, "Wall_North", new Vector3(2f, 0f, 4f), Quaternion.Euler(0f, 180f, 0f));
            Draw(wall, Quad(4f, 3f));
            for (var index = 0; index < boxes; index++)
            {
                // The box is 4.5 m long, 3 m high, and 0.5 m deep, from the face's plane back.
                var box = Child(wall, index == 0 ? "Col_Box_North" : "Col_Box_North" + index, new Vector3(0f, 1.5f, -0.25f),
                    boxTurn ?? Quaternion.identity);
                Draw(box, Box(new Vector3(4.5f, 3f, 0.5f)));
            }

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
        public void AWallKeepsItsRendererAndItsBoxGetsAOneSidedWallOnTheFaceTowardTheRoom()
        {
            var model = Room();
            Assert.That(UndergroundRoomModelImport.Apply(model, new[] { Torch }), Is.Empty);

            var wall = Find(model, "Wall_North");
            Assert.That(wall.GetComponent<MeshRenderer>(), Is.Not.Null);
            Assert.That(wall.GetComponent<MeshFilter>(), Is.Not.Null);
            Assert.That(wall.GetComponent<Collider>(), Is.Null);

            var box = Find(model, "Col_Box_North");
            var collider = box.GetComponent<BoxCollider>();
            Assert.That(collider, Is.Not.Null);
            Assert.That(collider.size, Is.EqualTo(new Vector3(4.5f, 3f, 0.5f)));
            Assert.That(box.GetComponent<Renderer>(), Is.Null);
            Assert.That(box.GetComponent<MeshFilter>(), Is.Null);

            // The box is not turned in its wall's space, so the face is its own +Z, which points south
            // into the room in the World.
            var oneSided = box.GetComponent<OneSidedWall>();
            Assert.That(oneSided, Is.Not.Null);
            Assert.That(oneSided.Face, Is.EqualTo(Vector3.forward));
            Assert.That(Vector3.Distance(box.rotation * oneSided.Face, Vector3.back), Is.LessThan(0.0001f));

            // Only the walls' boxes are one-sided, and a room has no cutaway.
            Assert.That(model.GetComponentsInChildren<OneSidedWall>(true), Has.Length.EqualTo(1));
            Assert.That(model.GetComponentsInChildren<BuildingCutaway>(true), Is.Empty);
        }

        [Test]
        public void APointerRayStopsOnTheDrawnFaceFromTheRoomAndPassesTheWallFromBehind()
        {
            var model = Room();
            Assert.That(UndergroundRoomModelImport.Apply(model, new[] { Torch }), Is.Empty);
            var walls = new OneSidedWalls(model.GetComponentsInChildren<OneSidedWall>(true));

            // The drawn face lies on the box's south face at Z 4, and the box reaches back to Z 4.5.
            Assert.That(walls.TryPass(new Vector3(2f, 1.5f, 0f), Vector3.forward, 4f, out _), Is.False);
            Assert.That(walls.TryPass(new Vector3(2f, 1.5f, 10f), Vector3.back, 5.5f, out var resume), Is.True);
            Assert.That(resume, Is.EqualTo(6f + OneSidedWalls.ResumeBeyondWall).Within(0.0001f));
        }

        [Test]
        public void ABoxTurnedAQuarterInItsWallNamesTheAxisThatTheWallsFaceLiesOn()
        {
            var model = Room(Quaternion.Euler(0f, 90f, 0f));
            Assert.That(UndergroundRoomModelImport.Apply(model, new[] { Torch }), Is.Empty);

            // The wall's +Z is the box's -X when the box is turned 90 degrees about its Y.
            var box = Find(model, "Col_Box_North");
            Assert.That(box.GetComponent<OneSidedWall>().Face, Is.EqualTo(Vector3.left));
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
            Assert.That(Find(model, "Floor").GetComponent<MeshRenderer>(), Is.Not.Null);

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
        public void ALightWithoutARecordOrARecordWithoutALightFailsTheImport()
        {
            Assert.That(UndergroundRoomModelImport.Apply(Room(), Array.Empty<ArtLightRecord>()),
                Does.Contain("Light_Torch has no record").And.Contain("export the underground room again"));
            var lantern = new ArtLightRecord { name = "Light_Lantern", color = "#FFFFFF", intensity = 1f, range = 2f };
            Assert.That(UndergroundRoomModelImport.Apply(Room(), new[] { Torch, lantern }), Does.Contain("Light_Lantern"));
        }

        [Test]
        public void AWallWithoutExactlyOneBoxFailsTheImport()
        {
            Assert.That(UndergroundRoomModelImport.Apply(Room(boxes: 0), new[] { Torch }), Does.Contain("Wall_North needs exactly one child"));
            Assert.That(UndergroundRoomModelImport.Apply(Room(boxes: 2), new[] { Torch }), Does.Contain("Wall_North needs exactly one child"));

            // A child that is no box collider proxy is no box.
            var model = Room(boxes: 0);
            Draw(Child(Find(model, "Wall_North"), "Sconce", Vector3.zero, Quaternion.identity), Box(Vector3.one));
            Assert.That(UndergroundRoomModelImport.Apply(model, new[] { Torch }), Does.Contain("Wall_North needs exactly one child"));
        }

        [Test]
        public void ABoxTurnedAgainstItsWallFailsTheImport()
        {
            var model = Room(Quaternion.Euler(0f, 30f, 0f));
            Assert.That(UndergroundRoomModelImport.Apply(model, new[] { Torch }), Does.Contain("Col_Box_North of Wall_North is turned"));
        }

        [Test]
        public void TheAxisOfADirectionLiesWithinTheTolerance()
        {
            Assert.That(UndergroundRoomModelImport.TryAxis(new Vector3(0f, 0f, -1f), out var axis), Is.True);
            Assert.That(axis, Is.EqualTo(Vector3.back));
            Assert.That(UndergroundRoomModelImport.TryAxis(new Vector3(0.0005f, 1f, 0f), out axis), Is.True);
            Assert.That(axis, Is.EqualTo(Vector3.up));
            Assert.That(UndergroundRoomModelImport.TryAxis(new Vector3(0.01f, 1f, 0f), out _), Is.False);
        }

        // Every exported underground room imports with a OneSidedWall on the box of every outer
        // wall, its colliders on its proxies, the lights of its record, and no cutaway.
        [Test]
        public void EveryUndergroundRoomImportsWithOneSidedWalls()
        {
            foreach (var manifest in ArtAssetManifests.UndergroundRooms())
            {
                var path = manifest.UnityTargetPath;
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                Assert.That(model, Is.Not.Null, path);
                Assert.That(model.GetComponentsInChildren<BuildingCutaway>(true), Is.Empty, path);
                var walls = model.GetComponentsInChildren<Transform>(true)
                    .Where(transform => transform.name.StartsWith(UndergroundRoomModelImport.WallPrefix, StringComparison.Ordinal))
                    .ToArray();
                foreach (var wall in walls)
                {
                    var name = path + " " + wall.name;
                    Assert.That(wall.GetComponent<MeshRenderer>(), Is.Not.Null, name);
                    Assert.That(wall.childCount, Is.EqualTo(1), name);
                    var oneSided = wall.GetChild(0).GetComponent<OneSidedWall>();
                    Assert.That(oneSided, Is.Not.Null, name);
                    Assert.That(Vector3.Distance(wall.GetChild(0).rotation * oneSided.Face, StaticModelParts.PlusYOf(wall)), Is.LessThan(0.001f), name);
                }

                Assert.That(model.GetComponentsInChildren<OneSidedWall>(true), Has.Length.EqualTo(walls.Length), path);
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

        // The two rooms of the keep's cellar import with the colliders, lights, and one-sided
        // walls that keep_cellar.py builds, and the face of every wall points into the room: from
        // the wall's box toward the middle of the room's colliders, its root standing at the
        // origin.
        [TestCase("art/Underground/KeepCellarUpper", 68, 4, 10)]
        [TestCase("art/Underground/KeepCellarLower", 39, 4, 10)]
        public void TheKeepsCellarRoomsImportWithTheirPartsAndWallsFacingIntoTheRoom(string asset, int boxes, int lights, int walls)
        {
            var path = ArtAssetManifests.LoadAsset(asset).UnityTargetPath;
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.That(model, Is.Not.Null, path);
            var colliders = model.GetComponentsInChildren<BoxCollider>(true);
            Assert.That(colliders, Has.Length.EqualTo(boxes), path);
            Assert.That(model.GetComponentsInChildren<MeshCollider>(true), Is.Empty, path);
            Assert.That(model.GetComponentsInChildren<Light>(true), Has.Length.EqualTo(lights), path);
            var oneSided = model.GetComponentsInChildren<OneSidedWall>(true);
            Assert.That(oneSided, Has.Length.EqualTo(walls), path);

            // A prefab asset's colliders have no bounds of their own, so the room's middle is that
            // of the corners of its boxes.
            var corners = colliders.SelectMany(BoxCorners).ToArray();
            var middle = (new Vector3(corners.Min(corner => corner.x), 0f, corners.Min(corner => corner.z))
                + new Vector3(corners.Max(corner => corner.x), 0f, corners.Max(corner => corner.z))) * 0.5f;
            foreach (var wall in oneSided)
            {
                var name = path + " " + wall.name;
                var face = wall.transform.rotation * wall.Face;
                Assert.That(Mathf.Abs(face.y), Is.LessThan(0.001f), name);
                var box = wall.GetComponent<BoxCollider>();
                var center = wall.transform.TransformPoint(box.center);
                var toMiddle = middle - new Vector3(center.x, 0f, center.z);
                Assert.That(Vector3.Dot(face, toMiddle), Is.GreaterThan(0f), name + " faces away from the room");
            }
        }

        // The quarry mine's model, a room over a World's terrain, imports without a wall and with
        // the colliders and lights that quarry_mine.py builds: box colliders for its pillars, the
        // bridge, the chasm's curbs, the timber's posts, and the torch stands, no mesh collider,
        // and the five torches' lights.
        [Test]
        public void TheQuarryMineImportsWithItsCollidersAndLightsAndNoWall()
        {
            var path = ArtAssetManifests.LoadAsset("art/Underground/QuarryMine").UnityTargetPath;
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.That(model, Is.Not.Null, path);
            var boxes = model.GetComponentsInChildren<BoxCollider>(true).Select(box => box.name).ToArray();
            Assert.That(boxes, Has.Length.EqualTo(44), path);
            Assert.That(model.GetComponentsInChildren<MeshCollider>(true), Is.Empty, path);
            Assert.That(model.GetComponentsInChildren<Light>(true), Has.Length.EqualTo(5), path);
            Assert.That(model.GetComponentsInChildren<OneSidedWall>(true), Is.Empty, path);
            Assert.That(
                model.GetComponentsInChildren<Transform>(true).Where(transform => transform.name.StartsWith(UndergroundRoomModelImport.WallPrefix, StringComparison.Ordinal)),
                Is.Empty,
                path);
            Assert.That(boxes, Is.SupersetOf(new[]
            {
                "Col_Box_EntryPostLeft", "Col_Box_EntryPostRight", "Col_Box_ShaftPostLeft", "Col_Box_ShaftPostRight",
                "Col_Box_BridgeDeck", "Col_Box_BridgeRailSouth", "Col_Box_BridgeRailNorth",
                "Col_Box_ChasmCurbWestSouth", "Col_Box_ChasmCurbWestNorth", "Col_Box_ChasmCurbEastSouth", "Col_Box_ChasmCurbEastNorth"
            }), path);
        }

        // The eight corners of a box collider in the model root's space.
        private static IEnumerable<Vector3> BoxCorners(BoxCollider box)
        {
            var half = box.size * 0.5f;
            for (var corner = 0; corner < 8; corner++)
            {
                var sign = new Vector3((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f);
                yield return box.transform.TransformPoint(box.center + Vector3.Scale(half, sign));
            }
        }
    }
}
