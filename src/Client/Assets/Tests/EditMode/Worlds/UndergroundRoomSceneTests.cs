using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mmorpg.Client.Core;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using Mmorpg.GameSimulation;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Editor;
using Mmorpg.WorldData.Worlds;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    // The underground rooms that UndergroundRoomBuilder built from the room maps of the content,
    // in the scenes of their Worlds. Every room that has a map is checked, and no room is named:
    // its group is the RoomCutaway on its place's south-west corner.
    public sealed class UndergroundRoomSceneTests
    {
        private const float Tolerance = 0.001f;

        // A click comes from the orbit camera's default pitch, from this far away.
        private const float ClickPitch = 40f;
        private const float ClickDistance = 20f;

        // A ray for what stands on the floor starts this high above it: below a timber set's
        // cap, which lies overhead.
        private const float HeadRoom = 2f;

        // The stones on the kit's curb, which the bank at a water's edge replaces.
        private const string CurbStones = "Curb_Stones";

        // The dark rock of the cave kit, on the lid over cut rock and below raised walls.
        private const string CaveRockPath = "Assets/Art/Materials/UndergroundKits/M_Cave_RockDark.mat";

        [Test]
        public void WorldScenesOnlyReferenceTheirUndergroundRoomsByAddress()
        {
            ForEveryWorld((world, scene, rooms) =>
            {
                var dependencies = AssetDatabase.GetDependencies(scene.path);
                Assert.That(dependencies.Where(path => path.StartsWith("Assets/Prefabs/UndergroundRooms/", StringComparison.Ordinal)
                    || path.StartsWith(CaveRelief.Directory + "/", StringComparison.Ordinal)), Is.Empty, world);
                var addresses = new HashSet<string>();
                foreach (var room in rooms)
                {
                    var place = room.Places.FindPlace(room.Group.position);
                    var address = room.Places.RoomAddress(place);
                    Assert.That(address, Is.EqualTo("UndergroundRooms/" + scene.name + "/" + room.Group.name));
                    Assert.That(addresses.Add(address), Is.True, address);
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/" + address + ".prefab");
                    Assert.That(prefab.GetComponentsInChildren<RoomCutaway>(true), Has.Length.EqualTo(1));
                    Assert.That(prefab.transform.position, Is.EqualTo(room.Group.position));
                }
            });
        }

        // The World Builder skips a room whose prefab has the stamp of its map, so a map that
        // changed without a rebuild must not keep it.
        [Test]
        public void EveryRoomIsBuiltFromItsMap()
        {
            ForEveryRoom(room => Assert.That(UndergroundRoomAssets.BuiltStamp(room.Group.gameObject.scene.name, room.Map.PlaceId),
                Is.EqualTo(UndergroundRoomAssets.InteriorStamp(File.ReadAllText(room.Map.FilePath))),
                room.Name + " was not built since its map changed. Apply it in the World Builder or rebuild the World."));
        }

        [Test]
        public void CaveRockFollowsTheCutAndOnlyDeepBanksReplaceTheRim()
        {
            var banks = 0;
            var outcrops = new HashSet<Mesh>();
            var joins = 0;
            ForEveryRoom(room =>
            {
                var heights = new Dictionary<Vector3Int, float>();
                var cuts = room.Group.GetComponent<RoomCutaway>().Pieces.Select(piece => piece.CutRoot).ToHashSet();
                for (var index = 0; index < room.Layout.Pieces.Count; index++)
                {
                    var piece = room.Layout.Pieces[index];
                    var clone = room.Clone(index);
                    if (piece.Kind == UndergroundRoomPieceKind.Curb)
                    {
                        var bank = room.IsBank(piece);
                        var stones = room.KitParts(index).Single(part => part.Name == CurbStones);
                        Assert.That(room.Draws(stones.Mesh, stones.Materials, stones.Place), Is.EqualTo(!bank), clone.name);
                        if (bank)
                        {
                            banks++;
                            Assert.That(room.StandingPoints().Select(clone.InverseTransformPoint).Any(point => Mathf.Abs(point.x) < 1f
                                && Mathf.Abs(point.y) < 0.6f && point.z < -UndergroundRoomBuilder.CurbDepth && point.z > -1f), Is.True, clone.name + " has no shelf");
                        }
                    }

                    if (room.Grid.Kit != UndergroundRoomKit.Cave || piece.Kind != UndergroundRoomPieceKind.Wall
                        || piece.Slope != 0f || (!room.Grid.Kit.WallVariants.Contains(piece.Name) && piece.Name != "WallDiagonal"))
                    {
                        continue;
                    }

                    // The rock follows the wall's own upper part in the one mesh that the cut hides.
                    var relief = clone.GetComponentsInChildren<MeshFilter>(true).Single(filter => cuts.Contains(filter.transform));
                    var wall = room.KitParts(index).Single(part => part.Name == relief.name).Mesh;
                    Assert.That(AssetDatabase.GetAssetPath(relief.sharedMesh), Does.StartWith(CaveRelief.Directory + "/" + wall.name + "_"), clone.name);
                    Assert.That(relief.GetComponent<Renderer>().shadowCastingMode, Is.EqualTo(UnityEngine.Rendering.ShadowCastingMode.On));
                    outcrops.Add(relief.sharedMesh);
                    var vertices = relief.sharedMesh.vertices.Skip(wall.vertexCount)
                        .Select(point => clone.InverseTransformPoint(relief.transform.TransformPoint(point))).ToArray();
                    foreach (var side in new[] { -1f, 1f })
                    {
                        var end = side * (piece.Name == "WallDiagonal" ? Mathf.Sqrt(2f) : 1f);
                        var peak = vertices.Where(point => Mathf.Abs(point.x - end) < Tolerance && Mathf.Abs(point.z) < Tolerance)
                            .OrderByDescending(point => point.y).First();
                        var vertex = clone.TransformPoint(peak);
                        var corner = clone.TransformPoint(Vector3.right * end);
                        Assert.That(peak.y, Is.GreaterThan(2.5f));
                        Assert.That(vertex.x, Is.EqualTo(corner.x).Within(Tolerance));
                        Assert.That(vertex.z, Is.EqualTo(corner.z).Within(Tolerance));
                        var key = Vector3Int.RoundToInt(corner * 2f);
                        if (heights.TryGetValue(key, out var neighbor))
                        {
                            Assert.That(vertex.y, Is.EqualTo(neighbor).Within(Tolerance), room.Name + " at " + corner);
                            joins++;
                        }

                        heights[key] = vertex.y;
                    }
                }
            });

            Assert.That(outcrops.Count, Is.InRange(2, 64));
            Assert.That(joins, Is.Positive);
            Assert.That(banks, Is.Positive);
        }

        [Test]
        public void EveryMappedRoomHoldsTheLayoutsPiecesFromItsKit()
        {
            ForEveryRoom(room =>
            {
                var group = room.Group;
                Assert.That(group.parent.name, Is.EqualTo("Environment"), room.Name);
                Assert.That(group.rotation, Is.EqualTo(Quaternion.identity), room.Name);
                var kitPath = AssetDatabase.GetAssetPath(room.Kit);
                var meshDirectory = room.MeshDirectory;
                var expected = new HashSet<string>(StringComparer.Ordinal);
                var names = new HashSet<string>(StringComparer.Ordinal);
                for (var index = 0; index < room.Layout.Pieces.Count; index++)
                {
                    var piece = room.Layout.Pieces[index];
                    var clone = room.Clone(index);
                    Assert.That(names.Add(clone.name), Is.True, clone.name + " is not unique");

                    // A lining stands below the cut root of the piece it lines, in its own place.
                    if (piece.Kind != UndergroundRoomPieceKind.Lining)
                    {
                        expected.Add(clone.name);
                        Assert.That(clone.parent, Is.EqualTo(group), clone.name);
                    }

                    Assert.That(Vector3.Distance(clone.position, group.TransformPoint(piece.Position)), Is.LessThan(Tolerance), clone.name);
                    Assert.That(Quaternion.Angle(clone.rotation, group.rotation * Quaternion.Euler(0f, piece.YawDegrees, 0f)), Is.LessThan(0.01f), clone.name);
                    Assert.That(Vector3.Distance(clone.lossyScale, Vector3.one), Is.LessThan(Tolerance), clone.name);
                    Assert.That(clone.GetComponentsInChildren<UndergroundKitPiece>(true), Is.Empty, clone.name + " keeps the kit's import data");

                    var source = room.Kit.transform.Find(piece.Name);
                    Assert.That(source, Is.Not.Null, piece.Name);
                    Assert.That(room.Parts<Collider>(clone).Select(collider => collider.name).OrderBy(name => name, StringComparer.Ordinal),
                        Is.EqualTo(source.GetComponentsInChildren<Collider>(true).Select(collider => collider.name).OrderBy(name => name, StringComparer.Ordinal)),
                        clone.name + " keeps the kit's colliders");
                    var cutRoot = room.KitPiece(index)?.CutRoot;
                    foreach (var part in room.KitParts(index))
                    {
                        // The stones that the bank at a water's edge replaces have a test of their own.
                        if (part.Name == CurbStones && room.IsBank(piece))
                        {
                            continue;
                        }

                        var name = clone.name + " " + part.Name;
                        Assert.That(room.Draws(part.Mesh, part.Materials, part.Place), Is.True, name + " is not drawn as the kit has it");
                        var own = room.Parts<MeshFilter>(clone).Where(filter => filter.name == part.Name).ToArray();
                        if (piece.Kind != UndergroundRoomPieceKind.Lining && (cutRoot == null || !part.Source.IsChildOf(cutRoot)))
                        {
                            Assert.That(own, Is.Empty, name + " always stands, so a merged mesh draws it");
                            continue;
                        }

                        // What the cut hides, with a lining as a whole, draws the kit's own mesh,
                        // a wall of the cave one with its rock, and a leaning piece sheared copies.
                        Assert.That(own, Has.Length.EqualTo(1), name);
                        var path = AssetDatabase.GetAssetPath(own[0].sharedMesh);
                        if (piece.Slope != 0f)
                        {
                            Assert.That(Path.GetDirectoryName(path), Is.EqualTo(meshDirectory), name);
                            Assert.That(own[0].sharedMesh.name, Does.Contain("Sheared_" + part.Mesh.name + "_"), name);
                        }
                        else if (!path.StartsWith(CaveRelief.Directory + "/", StringComparison.Ordinal))
                        {
                            Assert.That(own[0].sharedMesh, Is.EqualTo(part.Mesh), name);
                            Assert.That(path, Is.EqualTo(kitPath), name);
                        }
                    }

                    if (IsStair(piece))
                    {
                        Assert.That(names.Add(UndergroundRoomBuilder.DarkGroupName(piece, index)), Is.True);
                        expected.Add(UndergroundRoomBuilder.DarkGroupName(piece, index));
                    }
                }

                // Besides the pieces other than the linings and the dark of the stairs, the group
                // holds only the merged meshes, the floor's colliders, the ramps' colliders, the
                // colliders under a chasm, the water, its waterfalls, and the falling water of its
                // Spouts, and the movement barriers above low walls and over chasms.
                var built = new[] { UndergroundRoomMerge.Part, "FloorBox_", "Ramp_", "RampBox_", "ChasmBottom_", "Water_", "Waterfall_", "Spout_", "Barrier_", "ChasmBarrier_" }
                    .Select(part => group.name + part)
                    .ToArray();
                var found = 0;
                foreach (Transform child in group)
                {
                    if (expected.Contains(child.name))
                    {
                        found++;
                        continue;
                    }

                    Assert.That(built.Any(part => child.name.StartsWith(part, StringComparison.Ordinal)), Is.True, room.Name + " holds " + child.name);
                }

                Assert.That(found, Is.EqualTo(expected.Count), room.Name);

                // The dark below raised walls and linings is boxes without colliders. In the masonry
                // kit the black under a chasm and around a stair down shares its material.
                var cave = room.Grid.Kit == UndergroundRoomKit.Cave;
                var dark = AssetDatabase.LoadAssetAtPath<Material>(cave ? CaveRockPath : DevelopmentWorldPalette.VoidMaterialPath);
                var boxes = room.Layout.Foundations.Count + (cave ? 0
                    : group.Cast<Transform>().Count(child => child.name.StartsWith(group.name + "ChasmBottom_", StringComparison.Ordinal))
                        + (room.Layout.Pieces.Count(piece => piece.Kind == UndergroundRoomPieceKind.StairDown) * 5));
                var shadowless = room.Merged().Where(renderer => !renderer.receiveShadows).ToArray();
                Assert.That(shadowless.Select(renderer => renderer.shadowCastingMode), Has.All.EqualTo(UnityEngine.Rendering.ShadowCastingMode.Off), room.Name);
                Assert.That(shadowless.Sum(renderer => TriangleCount(renderer, dark)), Is.EqualTo(boxes * 12), room.Name);
            });
        }

        // The lid over a cave's cut rock draws every triangle of CaveRockCap in the kit's dark rock.
        // It always stands, outside the cutaway, and nothing collides with it.
        [Test]
        public void EveryCaveHasALidOverItsCutRock()
        {
            var caves = 0;
            ForEveryRoom(room =>
            {
                var material = room.Merged().SelectMany(renderer => renderer.sharedMaterials).Distinct()
                    .SingleOrDefault(candidate => candidate.name.EndsWith(room.Group.name + "RockCap", StringComparison.Ordinal));
                if (room.Grid.Kit != UndergroundRoomKit.Cave)
                {
                    Assert.That(material, Is.Null, room.Name);
                    return;
                }

                caves++;
                var rock = AssetDatabase.LoadAssetAtPath<Material>(CaveRockPath);
                Assert.That(material, Is.Not.Null, room.Name);
                var triangles = 0;
                foreach (var renderer in room.Merged().Where(renderer => renderer.sharedMaterials.Contains(material)))
                {
                    Assert.That(renderer.shadowCastingMode, Is.EqualTo(UnityEngine.Rendering.ShadowCastingMode.Off), renderer.name);
                    triangles += TriangleCount(renderer, material);
                }

                Assert.That(material.GetTexture("_BaseMap"), Is.EqualTo(rock.GetTexture("_BaseMap")), room.Name);
                Assert.That(material.IsKeywordEnabled("_DETAIL_MULX2"), Is.True, room.Name);
                Assert.That(material.GetTexture("_DetailAlbedoMap").wrapMode, Is.EqualTo(TextureWrapMode.Clamp), room.Name);
                Assert.That(triangles, Is.EqualTo(CaveRockCap.Create(room.Grid, room.Layout).Triangles.Count), room.Name);
            });
            Assert.That(caves, Is.Positive);
        }

        // The cutaway validates, holds every piece that the kit cuts in the layout's order with the
        // layout's joins, and an outer wall's normal points away from the room's floor. A lining
        // below a chasm's floor is in no cutaway.
        [Test]
        public void EveryMappedRoomsCutawayHoldsEveryPieceThatItsKitCuts()
        {
            ForEveryRoom(room =>
            {
                var cutaway = room.Group.GetComponent<RoomCutaway>();
                Assert.That(cutaway.TryValidate(out var error), Is.True, room.Name + ": " + error);
                Assert.That(cutaway.Footprint, Is.EqualTo(room.Layout.Footprint), room.Name);
                var cut = Enumerable.Range(0, room.Layout.Pieces.Count)
                    .Where(index => room.KitPiece(index) != null && room.Layout.Pieces[index].Kind != UndergroundRoomPieceKind.Lining)
                    .ToArray();
                Assert.That(cut, Is.Not.Empty, room.Name);
                for (var index = 0; index < room.Layout.Pieces.Count; index++)
                {
                    if (room.Layout.Pieces[index].Kind == UndergroundRoomPieceKind.Lining)
                    {
                        var lining = room.Clone(index);
                        Assert.That(cutaway.Pieces.Any(piece => piece.CutRoot.IsChildOf(lining)), Is.False, room.Name + " " + lining.name + " is cut");
                    }
                }

                Assert.That(cutaway.Pieces, Has.Length.EqualTo(cut.Length), room.Name);
                var exterior = 0;
                for (var number = 0; number < cut.Length; number++)
                {
                    var index = cut[number];
                    var kitPiece = room.KitPiece(index);
                    var piece = cutaway.Pieces[number];
                    var clone = room.Clone(index);
                    Assert.That(piece.CutRoot.IsChildOf(clone), Is.True, clone.name);
                    Assert.That(piece.CutRoot.name, Is.EqualTo(kitPiece.CutRoot.name), clone.name);
                    Assert.That(piece.Exterior, Is.EqualTo(kitPiece.Exterior), clone.name);
                    if (piece.Exterior)
                    {
                        exterior++;
                        var outside = new Vector2(piece.OutsidePoint.x, piece.OutsidePoint.z);
                        var normal = new Vector2(piece.OutwardNormal.x, piece.OutwardNormal.z);
                        var nearest = room.FloorCenters().OrderBy(center => (center - outside).sqrMagnitude).First();
                        Assert.That(Vector2.Dot(nearest - outside, normal), Is.LessThan(-0.1f), clone.name + "'s normal points into the room");
                        Assert.That(piece.OutwardNormal.y, Is.EqualTo(0f).Within(Tolerance), clone.name);
                    }
                    else
                    {
                        var joins = room.Layout.Pieces[index].Joins.Select(join => Array.IndexOf(cut, join)).ToArray();
                        Assert.That(piece.Joins, Is.EqualTo(joins), clone.name);
                    }
                }

                Assert.That(exterior, Is.GreaterThan(0), room.Name);
            });
        }

        // A ray down at the center of every flat cell, and of every bed below a bridge over water,
        // meets the floor's collider at the cell's height, and nothing above it up to a head's
        // height on a cell without a piece, since a timber set's cap lies overhead; the floor's
        // meshes draw a quad of the kit floor's material there, as static objects that cast no
        // shadow. Besides those cells they draw only the ramps' slopes, the half cells' open
        // halves, and the margins under the walls.
        [Test]
        public void EveryFlatCellOfAMappedRoomHasItsFloorAndItsFloorsCollider()
        {
            ForEveryRoom(room =>
            {
                Physics.SyncTransforms();
                var group = room.Group;
                var colliders = group.GetComponentsInChildren<Collider>(true).Where(collider => collider.enabled && !collider.isTrigger).ToArray();
                var floorBoxes = colliders.Where(collider => collider.name.StartsWith(group.name + "FloorBox_", StringComparison.Ordinal)).ToArray();
                Assert.That(floorBoxes, Is.Not.Empty, room.Name);
                if (room.Grid.Kit == UndergroundRoomKit.Cave)
                {
                    var floorMaterial = room.Kit.transform.Find(UndergroundRoomBuilder.FloorPiece).GetComponentInChildren<MeshRenderer>(true).sharedMaterial;
                    var shaded = room.FloorMaterial;
                    Assert.That(shaded.GetTexture("_BaseMap"), Is.EqualTo(floorMaterial.GetTexture("_BaseMap")));
                    Assert.That(shaded.IsKeywordEnabled("_DETAIL_MULX2"), Is.True);
                    var detail = shaded.GetTexture("_DetailAlbedoMap");
                    Assert.That(detail, Is.Not.Null);
                    Assert.That(detail.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
                    Assert.That(detail.width * room.Grid.Rows, Is.EqualTo(detail.height * room.Grid.Columns));
                }

                foreach (var chunk in room.Merged())
                {
                    Assert.That(chunk, Is.Not.Null, room.Name);
                    Assert.That(chunk.gameObject.isStatic, Is.True, chunk.name);
                    Assert.That(chunk.GetComponent<Collider>(), Is.Null, chunk.name);
                    if (chunk.sharedMaterials.Contains(room.FloorMaterial) && room.Grid.Kit == UndergroundRoomKit.Cave)
                    {
                        Assert.That(chunk.shadowCastingMode, Is.EqualTo(UnityEngine.Rendering.ShadowCastingMode.Off), chunk.name);
                        Assert.That(chunk.receiveShadows, Is.True, chunk.name);
                    }

                    var mesh = chunk.GetComponent<MeshFilter>().sharedMesh;
                    Assert.That(AssetDatabase.Contains(mesh), Is.True, chunk.name + " keeps its mesh as an asset");
                    Assert.That(mesh.subMeshCount, Is.EqualTo(chunk.sharedMaterials.Length), chunk.name);
                }

                var triangles = room.FloorTriangles();
                var flat = 0;
                for (var row = 0; row < room.Grid.Rows; row++)
                {
                    for (var column = 0; column < room.Grid.Columns; column++)
                    {
                        var cell = new Vector2Int(column, row);
                        if (!room.Grid.IsFlat(cell) && !room.Grid.IsWaterBridge(cell))
                        {
                            continue;
                        }

                        flat++;
                        var name = room.Name + " " + UndergroundRoomMap.CellName(cell);
                        var corner = UndergroundRoomLayout.CellCorner(cell, room.Grid.Rows);
                        var height = group.position.y + UndergroundRoomLayout.Height(room.Grid.BedLevel(cell));
                        var size = UndergroundRoomMap.CellSize;
                        var center = group.TransformPoint(new Vector3(corner.x + (size * 0.5f), 0f, corner.y + (size * 0.5f)));
                        var ray = new Ray(new Vector3(center.x, height + 5f, center.z), Vector3.down);
                        var floorHit = floorBoxes.Select(box => box.Raycast(ray, out var hit, 10f) ? hit.point.y : float.NegativeInfinity).Max();
                        Assert.That(floorHit, Is.EqualTo(height).Within(Tolerance), name + ": the floor's collider");
                        if (room.Grid.Kind(cell) == UndergroundRoomCellKind.Floor)
                        {
                            var low = new Ray(new Vector3(center.x, height + HeadRoom, center.z), Vector3.down);
                            var first = colliders.Select(collider => collider.Raycast(low, out var hit, 10f) ? hit.point.y : float.NegativeInfinity).Max();
                            Assert.That(first, Is.EqualTo(height).Within(Tolerance), name + ": nothing stands on a free cell");
                        }

                        var minimum = group.TransformPoint(new Vector3(corner.x, 0f, corner.y));
                        var quad = triangles.Count(triangle => new[] { triangle.A, triangle.B, triangle.C }.All(point =>
                            point.x >= minimum.x - Tolerance && point.x <= minimum.x + size + Tolerance
                            && point.z >= minimum.z - Tolerance && point.z <= minimum.z + size + Tolerance
                            && Mathf.Abs(point.y - height) < Tolerance)
                            && Vector3.Dot(Vector3.Cross(triangle.B - triangle.A, triangle.C - triangle.A), Vector3.up) > 0f);
                        Assert.That(quad, Is.EqualTo(2), name + ": the floor's quad, facing up");
                    }
                }

                var slopes = 0;
                foreach (var slope in room.Layout.Slopes)
                {
                    var body = room.Grid.WaterBody(slope.Cell);
                    var beach = room.Grid.Kit == UndergroundRoomKit.Cave && body >= 0
                        && room.Grid.WaterBodies[body].Surface > UndergroundRoomLayout.Height(slope.Level)
                        && room.Grid.WaterBodies[body].Surface < UndergroundRoomLayout.Height(slope.Level + slope.Rise);
                    slopes += beach ? 8 * 8 * 2 : 2;
                }

                var expected = (flat * 2) + slopes + room.Layout.HalfFloors.Count + (room.Layout.Margins.Count * 2);
                Assert.That(triangles, Has.Length.EqualTo(expected), room.Name + ": only flat cells, beds below bridges, slopes, open halves, and margins have floor");
            });
        }

        // A ray down at the middle of every ramp cell meets the ramp's collider at the slope's
        // height there, and one at the middle of every half cell's open half the floor's collider
        // at its height; the floor's meshes draw both. A ray down at a chasm cell meets nothing
        // above the chasm's black bottom, ChasmDepth below its level, and at a bridge cell the
        // bridge's deck at the cell's level. Below a bridge over water a ray down from under the
        // deck's underside meets the bed's collider at the bed's level, where the floor's meshes
        // draw it.
        [Test]
        public void EveryRampHalfCellChasmAndBridgeOfAMappedRoomHasItsFloor()
        {
            var counts = new int[5];
            ForEveryRoom(room =>
            {
                Physics.SyncTransforms();
                var group = room.Group;
                var colliders = group.GetComponentsInChildren<Collider>(true).Where(collider => collider.enabled && !collider.isTrigger).ToArray();
                float Highest(Vector3 point, float above)
                {
                    var ray = new Ray(new Vector3(point.x, point.y + above, point.z), Vector3.down);
                    return colliders.Select(collider => collider.Raycast(ray, out var hit, 30f) ? hit.point.y : float.NegativeInfinity).Max();
                }

                // The height of the drawn floor at a point, from the triangles of the floor's meshes.
                float Drawn(Vector3 point)
                {
                    var best = float.NegativeInfinity;
                    var ray = new Ray(new Vector3(point.x, point.y + 5f, point.z), Vector3.down);
                    foreach (var (a, b, c) in room.FloorTriangles())
                    {
                        if (new Plane(a, b, c).Raycast(ray, out var distance) && InTriangle(ray.GetPoint(distance), a, b, c))
                        {
                            best = Mathf.Max(best, ray.GetPoint(distance).y);
                        }
                    }

                    return best;
                }

                foreach (var slope in room.Layout.Slopes)
                {
                    counts[0]++;
                    var name = room.Name + " ramp " + UndergroundRoomMap.CellName(slope.Cell);
                    var middle = UndergroundRoomLayout.CellCenter(slope.Cell, room.Grid.Rows);
                    var height = (UndergroundRoomLayout.Height(slope.Level) + UndergroundRoomLayout.Height(slope.Level + slope.Rise)) * 0.5f;
                    var point = group.TransformPoint(new Vector3(middle.x, height, middle.y));
                    Assert.That(Highest(point, HeadRoom), Is.EqualTo(point.y).Within(Tolerance), name + ": the ramp's collider");
                    Assert.That(Drawn(point), Is.EqualTo(point.y).Within(Tolerance), name + ": the drawn slope");
                }

                foreach (var half in room.Layout.HalfFloors)
                {
                    counts[1]++;
                    var name = room.Name + " half cell " + UndergroundRoomMap.CellName(half.Cell);
                    var center = UndergroundRoomLayout.CellCenter(half.Cell, room.Grid.Rows);
                    // The open half's middle: its triangle's centroid, a sixth of the cell's
                    // diagonal from the center toward the half's corner.
                    var toward = UndergroundRoomLayout.Forward(UndergroundRoomHalves.Yaw(half.OpenHalf));
                    var middle = center + (toward * (UndergroundRoomMap.CellSize * Mathf.Sqrt(2f) / 6f));
                    var point = group.TransformPoint(new Vector3(middle.x, UndergroundRoomLayout.Height(half.Level), middle.y));
                    Assert.That(Highest(point, HeadRoom), Is.EqualTo(point.y).Within(Tolerance), name + ": the floor's collider");
                    Assert.That(Drawn(point), Is.EqualTo(point.y).Within(Tolerance), name + ": the drawn open half");
                }

                foreach (var chasm in room.Layout.Chasms)
                {
                    var bridge = room.Grid.Kind(chasm.Cell) == UndergroundRoomCellKind.Bridge;
                    counts[bridge ? 3 : 2]++;
                    var name = room.Name + (bridge ? " bridge " : " chasm ") + UndergroundRoomMap.CellName(chasm.Cell);
                    var center = UndergroundRoomLayout.CellCenter(chasm.Cell, room.Grid.Rows);
                    var level = group.TransformPoint(new Vector3(center.x, UndergroundRoomLayout.Height(chasm.Level), center.y));
                    var hit = Highest(level, HeadRoom);
                    if (bridge)
                    {
                        Assert.That(hit, Is.EqualTo(level.y).Within(0.01f), name + ": the deck");
                    }
                    else
                    {
                        Assert.That(hit, Is.EqualTo(level.y - UndergroundRoomBuilder.ChasmDepth).Within(Tolerance), name + ": the chasm's bottom");
                    }
                }

                for (var row = 0; row < room.Grid.Rows; row++)
                {
                    for (var column = 0; column < room.Grid.Columns; column++)
                    {
                        var cell = new Vector2Int(column, row);
                        if (!room.Grid.IsWaterBridge(cell))
                        {
                            continue;
                        }

                        counts[4]++;
                        var name = room.Name + " bridge over water " + UndergroundRoomMap.CellName(cell);
                        var center = UndergroundRoomLayout.CellCenter(cell, room.Grid.Rows);
                        var deck = group.TransformPoint(new Vector3(center.x, UndergroundRoomLayout.Height(room.Grid.Level(cell)), center.y));
                        Assert.That(Highest(deck, HeadRoom), Is.EqualTo(deck.y).Within(0.01f), name + ": the deck");
                        var bed = group.TransformPoint(new Vector3(center.x, UndergroundRoomLayout.Height(room.Grid.BedLevel(cell)), center.y));
                        var underside = UndergroundRoomWater.BedHeadroom(room.Grid, cell);
                        Assert.That(Highest(bed, underside - 0.05f), Is.EqualTo(bed.y).Within(Tolerance), name + ": the bed's collider");
                        Assert.That(Drawn(bed), Is.EqualTo(bed.y).Within(Tolerance), name + ": the drawn bed");
                    }
                }
            });

            Assert.That(counts, Has.All.GreaterThan(0), "no room has a ramp, a half cell, a chasm, a bridge, or a bridge over water");
        }

        // A wall beside a ramp follows the ramp: the lowest point that it draws at each end of its
        // length lies on the floor's collider in front of it there, and its box collider reaches
        // from the lower of those heights to the kit wall's height above the higher one.
        [Test]
        public void EveryLeaningWallOfAMappedRoomStandsOnTheRamp()
        {
            var leaning = 0;
            ForEveryRoom(room =>
            {
                Physics.SyncTransforms();
                var group = room.Group;
                var floorColliders = group.Cast<Transform>()
                    .Where(child => new[] { "FloorBox_", "Ramp_", "RampBox_" }.Any(part => child.name.StartsWith(group.name + part, StringComparison.Ordinal)))
                    .Select(child => child.GetComponent<Collider>())
                    .ToArray();
                for (var index = 0; index < room.Layout.Pieces.Count; index++)
                {
                    var piece = room.Layout.Pieces[index];
                    if (piece.Slope == 0f)
                    {
                        continue;
                    }

                    leaning++;
                    var clone = room.Clone(index);
                    var name = room.Name + " " + clone.name;
                    var half = UndergroundRoomMap.CellSize * 0.5f;
                    var points = room.KitParts(index).SelectMany(part => part.Mesh.vertices.Select(part.Place.MultiplyPoint3x4)).ToArray();
                    var floors = new List<float>();
                    foreach (var end in new[] { -half, half })
                    {
                        var origin = clone.TransformPoint(new Vector3(end * 0.999f, 0f, 0.3f));
                        var ray = new Ray(new Vector3(origin.x, origin.y + 5f, origin.z), Vector3.down);
                        var floor = floorColliders.Select(collider => collider.Raycast(ray, out var hit, 10f) ? hit.point.y : float.NegativeInfinity).Max();
                        floors.Add(floor);
                        var lowest = points.Where(point => Mathf.Abs(clone.InverseTransformPoint(point).x - end) < 0.02f).Min(point => point.y);
                        Assert.That(lowest, Is.EqualTo(floor).Within(0.02f), name + " at its " + (end > 0f ? "+X" : "-X") + " end");
                    }

                    var kitBox = room.Kit.transform.Find(piece.Name).GetComponentsInChildren<BoxCollider>(true).Single();
                    var wallHeight = kitBox.transform.localPosition.y + kitBox.center.y + (kitBox.size.y * 0.5f);
                    var bounds = clone.GetComponentsInChildren<BoxCollider>(true).Single().bounds;
                    Assert.That(bounds.min.y, Is.LessThanOrEqualTo(floors.Min() + 0.02f), name + "'s collider at the low end");
                    Assert.That(bounds.max.y, Is.GreaterThanOrEqualTo(floors.Max() + wallHeight - 0.02f), name + "'s collider at the high end");
                }
            });

            Assert.That(leaning, Is.GreaterThan(0), "no room has a wall beside a ramp");
        }

        // Whether a point lies in a triangle seen from above.
        private static bool InTriangle(Vector3 point, Vector3 a, Vector3 b, Vector3 c)
        {
            float Side(Vector3 from, Vector3 to) => ((to.x - from.x) * (point.z - from.z)) - ((to.z - from.z) * (point.x - from.x));
            var first = Side(a, b);
            var second = Side(b, c);
            var third = Side(c, a);
            return (first >= -1e-5f && second >= -1e-5f && third >= -1e-5f) || (first <= 1e-5f && second <= 1e-5f && third <= 1e-5f);
        }

        // The volume of a stair's transition lies on the stair's steps at its far end, the two
        // highest of a stair up and the three lowest of a stair down, and holds their tops. The
        // stair names its opening with the pieces of the stair and its drawn dark as the click
        // area; a stair up ends in three undrawn one-sided panels on its top step, a stair down
        // is closed by five black collidable boxes below the floor's colliders, each
        // StairDownVoidGap behind the kit's well. Its arrival stands on a free cell of floor at
        // the cell's height.
        [Test]
        public void EveryStairOfAMappedRoomHoldsItsVolumeOnItsStepsAndNamesItsOpening()
        {
            var stairs = 0;
            ForEveryRoom(room =>
            {
                for (var index = 0; index < room.Layout.Pieces.Count; index++)
                {
                    var piece = room.Layout.Pieces[index];
                    if (!IsStair(piece))
                    {
                        continue;
                    }

                    stairs++;
                    var up = piece.Kind == UndergroundRoomPieceKind.StairUp;
                    var clone = room.Clone(index);
                    var name = room.Name + " " + clone.name;
                    var transition = room.Places.TransitionIndex(piece.TransitionId);
                    Assert.That(transition, Is.GreaterThanOrEqualTo(0), name);
                    var ends = room.Places.Transition(transition).ends;
                    var end = Array.FindIndex(ends, candidate => candidate.placeId == room.Map.PlaceId);
                    Assert.That(end, Is.GreaterThanOrEqualTo(0), name);

                    var steps = clone.GetComponentsInChildren<BoxCollider>(true)
                        .Where(collider => collider.name.Contains("_Step"))
                        .Select(collider => collider.bounds)
                        .OrderBy(bounds => bounds.max.y)
                        .ToArray();
                    Assert.That(steps, Has.Length.EqualTo(up ? UndergroundRoomBuilder.StairUpSteps : UndergroundRoomBuilder.StairDownSteps), name);
                    var covered = up ? steps.Skip(steps.Length - 2).ToArray() : steps.Take(3).ToArray();
                    var box = covered[0];
                    foreach (var step in covered)
                    {
                        box.Encapsulate(step);
                    }

                    var volume = room.Places.Volume(transition, end);
                    Assert.That(volume.minimumX, Is.EqualTo(box.min.x).Within(0.01f), name);
                    Assert.That(volume.maximumX, Is.EqualTo(box.max.x).Within(0.01f), name);
                    Assert.That(volume.minimumZ, Is.EqualTo(box.min.z).Within(0.01f), name);
                    Assert.That(volume.maximumZ, Is.EqualTo(box.max.z).Within(0.01f), name);
                    Assert.That(volume.minimumY, Is.LessThanOrEqualTo(covered[0].max.y + 0.01f), name);
                    Assert.That(volume.maximumY, Is.GreaterThanOrEqualTo(covered[covered.Length - 1].max.y - 0.01f), name);

                    var dark = room.Group.Find(UndergroundRoomBuilder.DarkGroupName(piece, index));
                    Assert.That(dark, Is.Not.Null, name);
                    var boxes = dark.Cast<Transform>().ToArray();
                    Assert.That(boxes, Has.Length.EqualTo(up ? 3 : 5), name);
                    foreach (var part in boxes)
                    {
                        Assert.That(part.GetComponent<BoxCollider>(), Is.Not.Null, part.name);
                        Assert.That(part.GetComponent<OneSidedWall>() != null, Is.EqualTo(up), part.name);
                        var bounds = part.GetComponent<BoxCollider>().bounds;
                        if (up)
                        {
                            // A stair up's panels are not drawn: from beyond the stair they would
                            // cover the lit room.
                            Assert.That(part.GetComponent<Renderer>(), Is.Null, part.name + " is drawn");
                            Assert.That(part.GetComponent<MeshFilter>(), Is.Null, part.name + " has a mesh");
                            Assert.That(bounds.min.y, Is.EqualTo(steps[steps.Length - 1].max.y).Within(Tolerance), part.name + " stands on the top step");
                        }
                        else
                        {
                            var black = AssetDatabase.LoadAssetAtPath<Material>(DevelopmentWorldPalette.VoidMaterialPath);
                            Assert.That(room.Draws(Resources.GetBuiltinResource<Mesh>("Cube.fbx"), new[] { black }, part.localToWorldMatrix), Is.True, part.name + " is drawn black");
                            Assert.That(bounds.max.y, Is.LessThanOrEqualTo(room.FloorUnderside + Tolerance), part.name + " stays below the floor's colliders");
                        }
                    }

                    if (!up)
                    {
                        AssertWellGap(room.KitParts(index), dark, name);
                    }

                    Assert.That(room.Places.OpeningKind(transition, end), Is.EqualTo(up ? TransitionOpeningKind.StairsUp : TransitionOpeningKind.StairsDown), name);
                    var area = Around(room.KitParts(index).Select(part => part.Bounds)
                        .Concat(boxes.Where(_ => !up).Select(part => part.GetComponent<BoxCollider>().bounds)));
                    area.max += Vector3.up * DevelopmentWorld2Builder.OpeningAreaClearance;
                    var opening = room.Places.OpeningArea(transition, end);
                    Assert.That(Vector3.Distance(opening.min, area.min), Is.LessThan(Tolerance), name + ": the area's minimum " + opening.min.ToString("F3"));
                    Assert.That(Vector3.Distance(opening.max, area.max), Is.LessThan(Tolerance), name + ": the area's maximum " + opening.max.ToString("F3"));
                    AssertArrival(room, ends[end], name);
                }
            });

            Assert.That(stairs, Is.GreaterThan(0), "no room has a stair");
        }

        // Every black box around a stair down's well keeps StairDownVoidGap behind the face of
        // the kit's well that it backs, the well's sides, its far end, its flight's near end,
        // and its bottom, read from the bounds of the well's and the steps' meshes in the
        // piece's frame, and the boxes meet at their corners.
        private static void AssertWellGap(IEnumerable<KitPart> parts, Transform dark, string name)
        {
            var points = parts
                .Where(part => part.Name.EndsWith("_Well", StringComparison.Ordinal) || part.Name.EndsWith("_Steps", StringComparison.Ordinal))
                .SelectMany(part => part.Mesh.vertices.Select(vertex => dark.InverseTransformPoint(part.Place.MultiplyPoint3x4(vertex))))
                .ToArray();
            Assert.That(points, Is.Not.Empty, name + " has no well");
            var well = new Bounds(points[0], Vector3.zero);
            foreach (var point in points)
            {
                well.Encapsulate(point);
            }

            Bounds Local(string part)
            {
                var box = dark.Find(part);
                Assert.That(box, Is.Not.Null, name + " " + part);
                var bounds = box.GetComponent<BoxCollider>().bounds;
                var local = new Bounds(dark.InverseTransformPoint(bounds.min), Vector3.zero);
                local.Encapsulate(dark.InverseTransformPoint(bounds.max));
                return local;
            }

            const float gap = UndergroundRoomBuilder.StairDownVoidGap;
            var west = Local("VoidWest");
            var east = Local("VoidEast");
            var north = Local("VoidNorth");
            var south = Local("VoidSouth");
            var bottom = Local("VoidBottom");
            Assert.That(west.max.x, Is.EqualTo(well.min.x - gap).Within(Tolerance), name + " VoidWest");
            Assert.That(east.min.x, Is.EqualTo(well.max.x + gap).Within(Tolerance), name + " VoidEast");
            Assert.That(north.min.z, Is.EqualTo(well.max.z + gap).Within(Tolerance), name + " VoidNorth");
            Assert.That(south.max.z, Is.EqualTo(well.min.z - gap).Within(Tolerance), name + " VoidSouth");
            Assert.That(bottom.max.y, Is.EqualTo(well.min.y - gap).Within(Tolerance), name + " VoidBottom");

            // The sides reach past the ends and down past the bottom; the ends and the bottom
            // reach from side to side, and the bottom from end to end.
            foreach (var side in new[] { west, east })
            {
                Assert.That(side.min.z, Is.LessThanOrEqualTo(south.min.z + Tolerance), name + " a side at the far end");
                Assert.That(side.max.z, Is.GreaterThanOrEqualTo(north.max.z - Tolerance), name + " a side at the near end");
                Assert.That(side.min.y, Is.LessThanOrEqualTo(bottom.min.y + Tolerance), name + " a side at the bottom");
            }

            foreach (var across in new[] { north, south, bottom })
            {
                Assert.That(across.min.x, Is.EqualTo(west.max.x).Within(Tolerance), name + " from the west side");
                Assert.That(across.max.x, Is.EqualTo(east.min.x).Within(Tolerance), name + " to the east side");
            }

            Assert.That(bottom.min.z, Is.EqualTo(south.max.z).Within(Tolerance), name + " the bottom at the far end");
            Assert.That(bottom.max.z, Is.EqualTo(north.min.z).Within(Tolerance), name + " the bottom at the near end");
            Assert.That(north.min.y, Is.LessThanOrEqualTo(bottom.min.y + Tolerance), name + " the near end at the bottom");
            Assert.That(south.min.y, Is.LessThanOrEqualTo(bottom.min.y + Tolerance), name + " the far end at the bottom");
        }

        // A lining stands below the cut root of its lined wall, at its own place, so the cut hides
        // it with that wall: a wall's lining below the wall it copies, a post's lining below a
        // lined wall that the post joins, whose lining it ends, each straight below the wall or
        // post, or below the lining above it. Every chasm's black bottom reaches past
        // its cells on every side into the body of the walls around it, beyond the floor's
        // margin and short of the wall's back, where it would poke through a lining's ragged
        // lower edge.
        [Test]
        public void EveryLiningIsCutWithItsPieceAndEveryChasmBottomEndsInsideTheWallsAroundIt()
        {
            var linings = 0;
            var bottoms = 0;
            ForEveryRoom(room =>
            {
                var cutaway = room.Group.GetComponent<RoomCutaway>();
                for (var index = 0; index < room.Layout.Pieces.Count; index++)
                {
                    var piece = room.Layout.Pieces[index];
                    if (piece.Kind != UndergroundRoomPieceKind.Lining)
                    {
                        continue;
                    }

                    linings++;
                    var lined = room.Layout.Pieces[piece.LinedPiece];
                    var lining = room.Clone(index);
                    var name = room.Name + " " + lining.name;
                    Assert.That(lined.Kind, Is.EqualTo(UndergroundRoomPieceKind.Wall), name);
                    // The piece or lining straight above: a lining of the same piece one drop up,
                    // else the post or the lined wall itself.
                    var above = piece.Position + (Vector3.up * UndergroundRoomLayout.ChasmLiningDrop);
                    var liningAbove = room.Layout.Pieces.Any(candidate => candidate.Kind == UndergroundRoomPieceKind.Lining
                        && candidate.LinedPiece == piece.LinedPiece && candidate.Name == piece.Name
                        && Vector3.Distance(candidate.Position, above) < Tolerance);
                    if (piece.Name == "Post")
                    {
                        if (!liningAbove)
                        {
                            var post = room.Layout.Pieces.Single(candidate => candidate.Kind == UndergroundRoomPieceKind.Post
                                && Vector3.Distance(candidate.Position, above) < Tolerance);
                            Assert.That(post.Joins, Has.Member(piece.LinedPiece), name);
                        }
                    }
                    else
                    {
                        // A Spout or an Outlet is lined with the wall variant it stands for.
                        var liningName = lined.Name;
                        foreach (UndergroundRoomWaterWallKind kind in Enum.GetValues(typeof(UndergroundRoomWaterWallKind)))
                        {
                            foreach (var variant in room.Grid.Kit.WallVariants)
                            {
                                if (room.Grid.Kit.Has(kind) && room.Grid.Kit.WaterWallPiece(kind, variant) == lined.Name)
                                {
                                    liningName = variant;
                                }
                            }
                        }

                        Assert.That(piece.Name, Is.EqualTo(liningName), name);
                        Assert.That(liningAbove || Vector3.Distance(lined.Position, above) < Tolerance, Is.True,
                            name + " stands below neither its wall nor a lining of it");
                    }

                    var cutRoot = cutaway.Pieces.Single(candidate => candidate.CutRoot.IsChildOf(room.Clone(piece.LinedPiece))).CutRoot;
                    Assert.That(lining.parent, Is.EqualTo(cutRoot), name + " lies below " + lining.parent.name);
                    Assert.That(Vector3.Distance(lining.position, room.Group.TransformPoint(piece.Position)), Is.LessThan(Tolerance), name);
                }

                var kit = room.Grid.Kit;
                var size = UndergroundRoomMap.CellSize;
                foreach (Transform child in room.Group)
                {
                    if (!child.name.StartsWith(room.Group.name + "ChasmBottom_", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    bottoms++;
                    var bounds = child.GetComponent<BoxCollider>().bounds;
                    var box = new Bounds(room.Group.InverseTransformPoint(bounds.center), bounds.size);
                    var cells = room.Layout.Chasms
                        .Select(chasm => UndergroundRoomLayout.CellCenter(chasm.Cell, room.Grid.Rows))
                        .Where(center => box.Contains(new Vector3(center.x, box.center.y, center.y)))
                        .ToArray();
                    Assert.That(cells, Is.Not.Empty, child.name);
                    var minimum = new Vector2(cells.Min(center => center.x), cells.Min(center => center.y)) - (Vector2.one * (size * 0.5f));
                    var maximum = new Vector2(cells.Max(center => center.x), cells.Max(center => center.y)) + (Vector2.one * (size * 0.5f));
                    foreach (var overhang in new[] { minimum.x - box.min.x, box.max.x - maximum.x, minimum.y - box.min.z, box.max.z - maximum.y })
                    {
                        Assert.That(overhang, Is.GreaterThan(kit.FloorMargin + Tolerance), child.name + " ends in front of the walls' bodies");
                        Assert.That(overhang, Is.LessThan(kit.WallThickness - Tolerance), child.name + " reaches the walls' back");
                    }
                }
            });

            Assert.That(linings, Is.GreaterThan(0), "no room has a lining");
            Assert.That(bottoms, Is.GreaterThan(0), "no room has a chasm");
        }

        // The volume of a Frame's or a Shaft's transition lies on the floor of its niche, the kit's
        // collider behind the opening, and holds the floor and the opening's height above it. The
        // piece names its opening, a passage's exit or a ladder up, with its renderers as the click
        // area, and its arrival stands on a free cell of floor at the cell's height.
        [Test]
        public void EveryFrameAndShaftOfAMappedRoomHoldsItsVolumeOnItsNichesFloorAndNamesItsOpening()
        {
            var frames = 0;
            ForEveryRoom(room =>
            {
                for (var index = 0; index < room.Layout.Pieces.Count; index++)
                {
                    var piece = room.Layout.Pieces[index];
                    if (piece.Kind != UndergroundRoomPieceKind.Frame && piece.Kind != UndergroundRoomPieceKind.Shaft)
                    {
                        continue;
                    }

                    frames++;
                    var clone = room.Clone(index);
                    var name = room.Name + " " + clone.name;
                    var transition = room.Places.TransitionIndex(piece.TransitionId);
                    Assert.That(transition, Is.GreaterThanOrEqualTo(0), name);
                    var ends = room.Places.Transition(transition).ends;
                    var end = Array.FindIndex(ends, candidate => candidate.placeId == room.Map.PlaceId);
                    Assert.That(end, Is.GreaterThanOrEqualTo(0), name);

                    var niche = clone.GetComponentsInChildren<BoxCollider>(true).Single(collider => collider.name.Contains("_NicheFloor")).bounds;
                    var volume = room.Places.Volume(transition, end);
                    Assert.That(volume.minimumX, Is.EqualTo(niche.min.x).Within(0.01f), name);
                    Assert.That(volume.maximumX, Is.EqualTo(niche.max.x).Within(0.01f), name);
                    Assert.That(volume.minimumZ, Is.EqualTo(niche.min.z).Within(0.01f), name);
                    Assert.That(volume.maximumZ, Is.EqualTo(niche.max.z).Within(0.01f), name);
                    Assert.That(volume.minimumY, Is.LessThanOrEqualTo(niche.max.y + 0.01f), name);
                    Assert.That(volume.maximumY, Is.GreaterThanOrEqualTo(niche.max.y + UndergroundRoomBuilder.FrameOpeningHeight - 0.01f), name);

                    var kind = piece.Kind == UndergroundRoomPieceKind.Frame ? TransitionOpeningKind.PassageExit : TransitionOpeningKind.LadderUp;
                    Assert.That(room.Places.OpeningKind(transition, end), Is.EqualTo(kind), name);
                    var area = Around(room.KitParts(index).Select(part => part.Bounds));
                    area.max += Vector3.up * DevelopmentWorld2Builder.OpeningAreaClearance;
                    var opening = room.Places.OpeningArea(transition, end);
                    Assert.That(Vector3.Distance(opening.min, area.min), Is.LessThan(Tolerance), name + ": the area's minimum " + opening.min.ToString("F3"));
                    Assert.That(Vector3.Distance(opening.max, area.max), Is.LessThan(Tolerance), name + ": the area's maximum " + opening.max.ToString("F3"));
                    AssertArrival(room, ends[end], name);
                }
            });

            Assert.That(frames, Is.GreaterThan(0), "no room has a Frame or a Shaft");
        }

        // The opening of every Frame and Shaft is free for its whole width: a box across it, the
        // kit's opening less 0.02 m wide, from 0.05 m above the floor to 0.05 m below the
        // opening's top, and from 0.5 m in front of the wall's line to 0.05 m in front of the
        // niche's back, meets no collider of the scene.
        [Test]
        public void EveryFrameAndShaftOfAMappedRoomHasAFreeOpening()
        {
            var openings = 0;
            ForEveryWorld((worldId, scene, rooms) =>
            {
                Physics.SyncTransforms();
                var colliders = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<Collider>(true))
                    .Where(collider => collider.enabled && collider.gameObject.activeInHierarchy && !collider.isTrigger)
                    .ToArray();
                var probe = new GameObject("OpeningProbe");
                try
                {
                    var box = probe.AddComponent<BoxCollider>();
                    const float front = 0.5f;
                    var back = UndergroundRoomBuilder.FrameNiche - 0.05f;
                    box.size = new Vector3(UndergroundRoomBuilder.FrameOpening - 0.02f, UndergroundRoomBuilder.FrameOpeningHeight - 0.1f, front + back);
                    box.center = new Vector3(0f, UndergroundRoomBuilder.FrameOpeningHeight * 0.5f, (front - back) * 0.5f);
                    foreach (var room in rooms)
                    {
                        for (var index = 0; index < room.Layout.Pieces.Count; index++)
                        {
                            var kind = room.Layout.Pieces[index].Kind;
                            if (kind != UndergroundRoomPieceKind.Frame && kind != UndergroundRoomPieceKind.Shaft)
                            {
                                continue;
                            }

                            openings++;
                            var clone = room.Clone(index);
                            probe.transform.SetPositionAndRotation(clone.position, clone.rotation);
                            Physics.SyncTransforms();
                            var bounds = box.bounds;
                            foreach (var collider in colliders.Where(candidate => candidate.bounds.Intersects(bounds)))
                            {
                                var overlaps = Physics.ComputePenetration(
                                    box, probe.transform.position, probe.transform.rotation,
                                    collider, collider.transform.position, collider.transform.rotation,
                                    out _, out var depth);
                                Assert.That(overlaps && depth > 0.0001f, Is.False,
                                    room.Name + " " + clone.name + ": " + collider.name + " reaches " + depth.ToString("F3") + " m into the opening");
                            }
                        }
                    }
                }
                finally
                {
                    Object.DestroyImmediate(probe);
                }
            });

            Assert.That(openings, Is.GreaterThan(0), "no room has a Frame or a Shaft");
        }

        // Every entrance of the library that a map names on the surface stands in the scene as
        // the library plans it, in its group UndergroundRoomEntrance.GroupName of its transition
        // below Environment at the plan's place and turn: one object per box of the plan, named
        // by the group and the box's role, drawn where the box lies, unlit black where the box is
        // black, and with a collider exactly where the box collides; and the opening of its end
        // with the plan's kind and click area. Every entrance group below Environment is one of
        // the plan's.
        [Test]
        public void EveryPlannedEntranceStandsOnTheSurface()
        {
            var entrances = 0;
            ForEveryWorld((worldId, scene, rooms) =>
            {
                var manifest = DevelopmentWorldBuilder.LoadManifest(worldId);
                var plan = UndergroundRoomSync.Plan(UndergroundRoomBuilder.WorldDirectory(worldId), manifest);
                var environment = scene.GetRootGameObjects().Single(root => root.name == "Environment").transform;
                var places = rooms[0].Places;
                var planned = new HashSet<string>(StringComparer.Ordinal);
                foreach (var transition in plan.Transitions)
                {
                    foreach (var end in transition.Ends.Where(candidate => candidate.Entrance != null))
                    {
                        entrances++;
                        var entrance = end.Entrance;
                        var groupName = UndergroundRoomEntrance.GroupName(transition.Id);
                        var name = worldId + " " + groupName;
                        planned.Add(groupName);
                        var group = environment.Find(groupName);
                        Assert.That(group, Is.Not.Null, name);
                        Assert.That(Vector3.Distance(group.position, entrance.GroupPosition), Is.LessThan(Tolerance), name);
                        Assert.That(Quaternion.Angle(group.rotation, Quaternion.Euler(0f, entrance.GroupYaw, 0f)), Is.LessThan(0.01f), name);
                        Assert.That(group.Cast<Transform>().Select(child => child.name),
                            Is.EquivalentTo(entrance.Boxes.Select(box => groupName + box.Role)), name);
                        foreach (var box in entrance.Boxes)
                        {
                            var part = group.Find(groupName + box.Role);
                            var expected = EntranceBox(group, box);
                            var drawn = part.GetComponent<Renderer>().bounds;
                            if (box.Decal)
                            {
                                Assert.That(drawn.center.x, Is.EqualTo(expected.center.x).Within(Tolerance), part.name);
                                Assert.That(drawn.center.z, Is.EqualTo(expected.center.z).Within(Tolerance), part.name);
                                Assert.That(drawn.size.x, Is.EqualTo(expected.size.x).Within(Tolerance), part.name);
                                Assert.That(drawn.size.z, Is.EqualTo(expected.size.z).Within(Tolerance), part.name);
                                Assert.That(drawn.max.y, Is.InRange(entrance.GroupPosition.y, entrance.GroupPosition.y + 0.1f), part.name);
                            }
                            else
                            {
                                AssertBounds(drawn, expected, part.name);
                            }

                            // In daylight an entrance stands whole: nothing of it is drawn from one side only.
                            Assert.That(part.GetComponent<OneSidedWall>(), Is.Null, part.name);
                            var black = AssetDatabase.GetAssetPath(part.GetComponent<Renderer>().sharedMaterial) == DevelopmentWorldPalette.VoidMaterialPath;
                            Assert.That(black, Is.EqualTo(box.Material == UndergroundRoomEntranceMaterial.Void), part.name + " is black");
                            var collider = part.GetComponent<Collider>();
                            Assert.That(collider != null && collider.enabled, Is.EqualTo(box.Collides), part.name + " collides");
                            if (box.Collides)
                            {
                                AssertBounds(collider.bounds, expected, part.name + "'s collider");
                            }
                        }

                        var index = places.TransitionIndex(transition.Id);
                        Assert.That(index, Is.GreaterThanOrEqualTo(0), name);
                        var endIndex = Array.FindIndex(places.Transition(index).ends, candidate => candidate.placeId == end.PlaceId);
                        Assert.That(endIndex, Is.GreaterThanOrEqualTo(0), name);
                        Assert.That(places.OpeningKind(index, endIndex), Is.EqualTo(entrance.OpeningKind), name);
                        AssertBounds(places.OpeningArea(index, endIndex), entrance.Area, name + "'s click area");
                    }
                }

                var built = environment.Cast<Transform>().Select(child => child.name).Where(child => child.EndsWith("Entrance", StringComparison.Ordinal));
                Assert.That(built, Is.EquivalentTo(planned), worldId);
            });

            Assert.That(entrances, Is.GreaterThan(0), "no map names an entrance of the library");
        }

        // The world box of an entrance's box in its group.
        private static Bounds EntranceBox(Transform group, UndergroundRoomEntranceBox box)
        {
            var bounds = new Bounds(group.TransformPoint(box.Center), Vector3.zero);
            for (var corner = 0; corner < 8; corner++)
            {
                var offset = new Vector3(
                    (corner & 1) == 0 ? -0.5f : 0.5f,
                    (corner & 2) == 0 ? -0.5f : 0.5f,
                    (corner & 4) == 0 ? -0.5f : 0.5f);
                bounds.Encapsulate(group.TransformPoint(box.Center + Vector3.Scale(offset, box.Size)));
            }

            return bounds;
        }

        private static void AssertBounds(Bounds actual, Bounds expected, string name)
        {
            Assert.That(Vector3.Distance(actual.min, expected.min), Is.LessThan(Tolerance), name + ": the minimum " + actual.min.ToString("F3") + ", not " + expected.min.ToString("F3"));
            Assert.That(Vector3.Distance(actual.max, expected.max), Is.LessThan(Tolerance), name + ": the maximum " + actual.max.ToString("F3") + ", not " + expected.max.ToString("F3"));
        }

        // An arrival stands on a free cell of floor at the cell's height.
        private static void AssertArrival(Room room, WorldTransitionEndDocument end, string name)
        {
            var arrival = end.arrival;
            var local = room.Group.InverseTransformPoint(new Vector3(arrival.x, arrival.y, arrival.z));
            var cell = new Vector2Int(
                Mathf.FloorToInt(local.x / UndergroundRoomMap.CellSize),
                room.Grid.Rows - 1 - Mathf.FloorToInt(local.z / UndergroundRoomMap.CellSize));
            Assert.That(room.Grid.Kind(cell), Is.EqualTo(UndergroundRoomCellKind.Floor), name + ": the arrival's cell");
            Assert.That(local.y, Is.EqualTo(UndergroundRoomLayout.Height(room.Grid.Level(cell))).Within(0.01f), name + ": the arrival's height");
        }

        // Every light of a room is its kit's, a realtime point light without shadows or a cookie,
        // and at most MaximumLightsPerPiece of them reach any lit renderer of the room, so the
        // player's own light is the fourth of URP's four lights per object. A light reaches a
        // renderer when the sphere of its range meets the renderer's bounds; the unlit black, the
        // water, the falling water, and the spray take no light of the room.
        [Test]
        public void EveryMappedRoomKeepsTheLightRule()
        {
            ForEveryRoom(room =>
            {
                var lights = room.Group.GetComponentsInChildren<Light>(true);
                Assert.That(lights, Is.Not.Empty, room.Name);
                var clones = Enumerable.Range(0, room.Layout.Pieces.Count).Select(room.Clone).ToArray();
                foreach (var light in lights)
                {
                    var name = room.Name + " " + light.transform.parent.name;
                    Assert.That(clones.Any(clone => light.transform.IsChildOf(clone)), Is.True, name + " is not a piece's light");
                    Assert.That(light.type, Is.EqualTo(LightType.Point), name);
                    Assert.That(light.shadows, Is.EqualTo(LightShadows.None), name);
                    Assert.That(light.cookie, Is.Null, name);
                    Assert.That(light.lightmapBakeType, Is.EqualTo(LightmapBakeType.Realtime), name);
                }

                foreach (var renderer in room.Group.GetComponentsInChildren<Renderer>(true).Where(renderer => !UndergroundRoomBuilder.TakesNoRoomLight(renderer)))
                {
                    var bounds = renderer.bounds;
                    var reaching = lights.Count(light => bounds.SqrDistance(light.transform.position) <= light.range * light.range);
                    Assert.That(reaching, Is.LessThanOrEqualTo(DevelopmentWorld2Builder.MaximumLightsPerPiece), room.Name + " " + renderer.name);
                }
            });
        }

        // Every body of a room's water is an object of the room's group at the body's surface
        // with its WaterBody: the layout's surface in a readable mesh beside the floor's meshes,
        // every triangle facing up, drawn with the water material without shadows, and no
        // collider or static batching. Every waterfall and the fall of every Spout is an object
        // with the waterfall material, the column of its falling water from the lip down to the
        // water below, and its spray. The water of every World with rooms, the rooms' and the
        // surface's, validates.
        [Test]
        public void EveryMappedRoomHoldsTheWaterOfItsLayout()
        {
            var surfaceMaterial = AssetDatabase.LoadAssetAtPath<Material>(WaterAssets.SurfaceMaterialPath);
            var waterfallMaterial = AssetDatabase.LoadAssetAtPath<Material>(WaterAssets.WaterfallMaterialPath);
            var bodies = 0;
            ForEveryWorld((worldId, scene, rooms) =>
            {
                foreach (var room in rooms)
                {
                    var group = room.Group;
                    var water = room.Layout.Water;
                    var meshDirectory = room.MeshDirectory;
                    Assert.That(
                        group.Cast<Transform>().Count(child => child.name.StartsWith(group.name + "Water_", StringComparison.Ordinal)),
                        Is.EqualTo(water.Surfaces.Count),
                        room.Name);
                    Assert.That(
                        group.Cast<Transform>().Count(child => child.name.StartsWith(group.name + "Waterfall_", StringComparison.Ordinal)),
                        Is.EqualTo(water.Waterfalls.Count),
                        room.Name);
                    foreach (var surface in water.Surfaces)
                    {
                        var body = surface.Body;
                        var name = room.Name + " " + body.Id;
                        var owner = group.Find(UndergroundRoomBuilder.WaterObjectName(group.name, body.Id));
                        Assert.That(owner, Is.Not.Null, name);
                        Assert.That(Vector3.Distance(owner.localPosition, new Vector3(0f, body.Surface, 0f)), Is.LessThan(Tolerance), name);
                        Assert.That(owner.localRotation, Is.EqualTo(Quaternion.identity), name);
                        Assert.That(owner.localScale, Is.EqualTo(Vector3.one), name);
                        var waterBody = owner.GetComponent<WaterBody>();
                        Assert.That(waterBody, Is.Not.Null, name);
                        Assert.That(waterBody.BodyId, Is.EqualTo(body.BodyId), name);
                        Assert.That(waterBody.Kind, Is.EqualTo(body.Kind), name);
                        Assert.That(waterBody.TryValidate(out var error), Is.True, error);

                        var mesh = owner.GetComponent<MeshFilter>().sharedMesh;
                        Assert.That(mesh.isReadable, Is.True, name);
                        Assert.That(Path.GetDirectoryName(AssetDatabase.GetAssetPath(mesh)), Is.EqualTo(meshDirectory), name);
                        Assert.That(mesh.vertexCount, Is.EqualTo(surface.Mesh.VertexCount).And.GreaterThan(0), name);
                        Assert.That(mesh.vertices, Is.EqualTo(surface.Mesh.Vertices.ToArray()), name);
                        Assert.That(mesh.triangles, Is.EqualTo(surface.Mesh.Triangles.ToArray()), name);
                        AssertFacesUp(owner, mesh, name);

                        var renderer = owner.GetComponent<MeshRenderer>();
                        Assert.That(renderer.sharedMaterial, Is.EqualTo(surfaceMaterial), name);
                        Assert.That(renderer.shadowCastingMode, Is.EqualTo(UnityEngine.Rendering.ShadowCastingMode.Off), name);
                        Assert.That(owner.GetComponents<Collider>(), Is.Empty, name);
                        Assert.That(GameObjectUtility.AnyStaticEditorFlagsSet(owner.gameObject, StaticEditorFlags.BatchingStatic), Is.False, name);
                        Assert.That(GameObjectUtility.AnyStaticEditorFlagsSet(owner.gameObject, WaterValidation.BakedOccluder), Is.False, name);
                        bodies++;
                    }

                    Assert.That(
                        group.Cast<Transform>().Count(child => child.name.StartsWith(group.name + "Spout_", StringComparison.Ordinal)),
                        Is.EqualTo(water.Spouts.Count),
                        room.Name);
                    foreach (var waterfall in water.Waterfalls)
                    {
                        var river = room.Grid.WaterBodies[waterfall.River];
                        AssertFall(
                            group,
                            UndergroundRoomBuilder.WaterfallObjectName(group.name, river.Id),
                            waterfall.FallFrom(group.position),
                            waterfallMaterial,
                            meshDirectory,
                            room.Name + " " + river.Id + "'s waterfall");
                    }

                    // A Spout's falling water stands in the group, not below the piece, so a cut
                    // wall leaves it in view.
                    foreach (var spout in water.Spouts)
                    {
                        var cell = room.Grid.WaterWalls[spout.Wall].Cell;
                        AssertFall(
                            group,
                            UndergroundRoomBuilder.SpoutObjectName(group.name, cell),
                            spout.FallFrom(group.position),
                            waterfallMaterial,
                            meshDirectory,
                            room.Name + " Spout at " + UndergroundRoomMap.CellName(cell));
                    }
                }

                var all = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<WaterBody>(true)).ToArray();
                var issues = WaterValidation.Validate(all).Where(issue => issue.Severity == WorldBuilderIssueSeverity.Error);
                Assert.That(issues.Select(issue => issue.ToString()), Is.Empty, worldId);
            });

            Assert.That(bodies, Is.GreaterThan(0), "No room has water.");
        }

        // The waterside cave of Development World 2 holds its five bodies of water, the upper
        // pond and the brook on the terrace, and below it the spring pool, the river, and the
        // lake, the brook's waterfall into the spring pool, the bridge over the river, the Spout
        // in the north wall that pours into the upper pond, and the Outlet in the south wall that
        // the lake leaves through.
        [Test]
        public void TheWatersideCaveHoldsItsFiveBodiesAndItsWaterfall()
        {
            var found = false;
            ForEveryRoom(room =>
            {
                if (room.Name != "waterside-cave")
                {
                    return;
                }

                found = true;
                var bodies = room.Group.GetComponentsInChildren<WaterBody>(true);
                Assert.That(
                    bodies.Select(body => body.BodyId + ":" + body.Kind),
                    Is.EquivalentTo(new[]
                    {
                        "waterside-cave-upper-pond:" + WaterBodyKind.Lake,
                        "waterside-cave-brook:" + WaterBodyKind.River,
                        "waterside-cave-spring-pool:" + WaterBodyKind.Lake,
                        "waterside-cave-river:" + WaterBodyKind.River,
                        "waterside-cave-lake:" + WaterBodyKind.Lake
                    }));
                foreach (var body in bodies)
                {
                    Assert.That(body.Surface.isReadable, Is.True, body.BodyId);
                    Assert.That(body.Surface.vertexCount, Is.GreaterThan(0), body.BodyId);
                    AssertFacesUp(body.transform, body.Surface, body.BodyId);
                }

                var waterfalls = room.Group.Cast<Transform>()
                    .Where(child => child.name.StartsWith(room.Group.name + "Waterfall_", StringComparison.Ordinal))
                    .ToArray();
                Assert.That(waterfalls.Select(waterfall => waterfall.name), Is.EqualTo(new[] { room.Group.name + "Waterfall_Brook" }));
                Assert.That(waterfalls[0].GetComponent<MeshFilter>().sharedMesh.vertexCount, Is.GreaterThan(0));

                // Its one bridge, over the river at column 9, row 5, on its deck's level, with the
                // bed below it as floor, which a walker in the river passes below.
                var cell = new Vector2Int(9, 5);
                Assert.That(room.Grid.IsWaterBridge(cell), Is.True);
                Assert.That(UndergroundRoomWater.IsBedOpen(room.Grid, cell), Is.True);
                var bridges = Enumerable.Range(0, room.Layout.Pieces.Count)
                    .Where(index => room.Layout.Pieces[index].Kind == UndergroundRoomPieceKind.Bridge)
                    .ToArray();
                Assert.That(bridges, Has.Length.EqualTo(1));
                var center = UndergroundRoomLayout.CellCenter(cell, room.Grid.Rows);
                var deck = room.Group.TransformPoint(new Vector3(center.x, UndergroundRoomLayout.Height(room.Grid.Level(cell)), center.y));
                Assert.That(Vector3.Distance(room.Clone(bridges[0]).position, deck), Is.LessThan(Tolerance));
                Assert.That(room.Layout.Floor.Single(floor => floor.Cell == cell).Level, Is.EqualTo(room.Grid.BedLevel(cell)));
                Assert.That(room.Layout.Chasms, Is.Empty);

                // The water walls: each the kit's piece at its water's bank level, facing its water.
                Assert.That(
                    room.Grid.WaterWalls.Select(wall => wall.Kind + ":" + wall.Cell + ":" + room.Grid.WaterBodies[wall.Body].Id),
                    Is.EqualTo(new[]
                    {
                        UndergroundRoomWaterWallKind.Spout + ":" + new Vector2Int(16, 0) + ":upper-pond",
                        UndergroundRoomWaterWallKind.Outlet + ":" + new Vector2Int(15, 18) + ":lake"
                    }));
                foreach (var wall in room.Grid.WaterWalls)
                {
                    var bank = UndergroundRoomLayout.Height(UndergroundRoomWater.BankLevel(room.Grid, wall.Water));
                    var pieces = Enumerable.Range(0, room.Layout.Pieces.Count)
                        .Where(index => room.Grid.Kit.WaterWallPieces(wall.Kind).Contains(room.Layout.Pieces[index].Name))
                        .ToArray();
                    Assert.That(pieces, Has.Length.EqualTo(1), wall.Kind.ToString());
                    Assert.That(room.Layout.Pieces[pieces[0]].Position.y, Is.EqualTo(bank).Within(Tolerance), wall.Kind.ToString());
                    Assert.That(room.Clone(pieces[0]).name, Does.StartWith(wall.Kind.ToString()), wall.Kind.ToString());
                }

                // The Spout's water falls 2.31 m from its lip into the upper pond.
                var spout = room.Layout.Water.Spouts.Single();
                Assert.That(spout.Fall.Surface - spout.Fall.LandingLevel, Is.EqualTo(2.31f).Within(0.001f));
                Assert.That(room.Group.Find(UndergroundRoomBuilder.SpoutObjectName(room.Group.name, new Vector2Int(16, 0))), Is.Not.Null);
            });

            Assert.That(found, Is.True, "Development World 2 has no waterside cave.");
        }

        // Along every run of wall the stone runs on from piece to piece: where the faces toward
        // the room of two walls or partitions meet, their texture coordinates agree modulo one.
        // A face toward the room may lean and turn, as a rock face's does, but not lie flat as a
        // top or look along the wall as an end, so faces are matched by the side of the wall they
        // look to, not by their own normals. Only the wall's face material is checked, the one that
        // most of the kit's Wall shows the room: the masonry kit's base stone, which its base and
        // coping are made of, does not fit a piece's length, so it breaks at every other seam. Two
        // walls run on where their feet lie at one height at the corner they share: a piece's v
        // counts from its own foot, so where walls of two levels meet at a step the stone does not
        // run on, but a wall that leans beside a ramp runs on into the walls at both of its ends,
        // since its shear keeps its texture coordinates. A run is also straight along x or z: a
        // diagonal wall's length is no whole number of its tile, and a kit has only one diagonal.
        [Test]
        public void TheStoneOfEveryMappedRoomsWallsRunsOnFromPieceToPiece()
        {
            ForEveryRoom(room =>
            {
                var faceMaterial = FaceMaterial(room.Kit.transform.Find(UndergroundRoomBuilder.WallPiece));
                var centers = room.FloorCenters().Select(center => room.Group.TransformPoint(new Vector3(center.x, 0f, center.y))).ToArray();
                var edges = new Dictionary<(Vector3Int Position, Vector3Int Normal, int Foot), List<(int Piece, Vector2 Uv)>>();
                for (var index = 0; index < room.Layout.Pieces.Count; index++)
                {
                    var kind = room.Layout.Pieces[index].Kind;
                    if (kind != UndergroundRoomPieceKind.Wall && kind != UndergroundRoomPieceKind.Partition)
                    {
                        continue;
                    }

                    var forward = room.Clone(index).forward;
                    if (Mathf.Abs(forward.x) > Tolerance && Mathf.Abs(forward.z) > Tolerance)
                    {
                        continue;
                    }

                    var clone = room.Clone(index);
                    var slope = room.Layout.Pieces[index].Slope / UndergroundRoomMap.CellSize;
                    foreach (var part in room.KitParts(index))
                    {
                        var mesh = part.Mesh;
                        var vertices = mesh.vertices;
                        var normals = mesh.normals;
                        var uvs = mesh.uv;
                        for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
                        {
                            if (part.Materials[submesh] != faceMaterial)
                            {
                                continue;
                            }

                            foreach (var vertex in mesh.GetTriangles(submesh).Distinct())
                            {
                                var position = part.Place.MultiplyPoint3x4(vertices[vertex]);
                                var normal = part.Place.inverse.transpose.MultiplyVector(normals[vertex]).normalized;
                                var nearest = centers.OrderBy(center => (center - position).sqrMagnitude).First();
                                var facing = Vector3.Dot(normal, forward);
                                if (Mathf.Abs(normal.y) > 0.5f || Mathf.Abs(facing) < 0.5f || Vector3.Dot(normal, nearest - position) <= 0f)
                                {
                                    continue;
                                }

                                // The wall's foot below the vertex: at an end, the height at which
                                // the wall ends there, which a leaning wall shares with the next.
                                var foot = Mathf.RoundToInt((clone.position.y + (slope * clone.InverseTransformPoint(position).x)) * 1000f);
                                var key = (Vector3Int.RoundToInt(position * 1000f), Vector3Int.RoundToInt(Mathf.Sign(facing) * forward * 10f), foot);
                                if (!edges.TryGetValue(key, out var entries))
                                {
                                    entries = new List<(int Piece, Vector2 Uv)>();
                                    edges.Add(key, entries);
                                }

                                entries.Add((index, uvs[vertex]));
                            }
                        }
                    }
                }

                var shared = 0;
                foreach (var entry in edges)
                {
                    var pieces = entry.Value.Select(item => item.Piece).Distinct().ToArray();
                    if (pieces.Length < 2)
                    {
                        continue;
                    }

                    shared++;
                    var first = entry.Value[0];
                    foreach (var other in entry.Value.Where(item => item.Piece != first.Piece))
                    {
                        var at = room.Name + " " + room.Clone(first.Piece).name + " and " + room.Clone(other.Piece).name + " at "
                            + ((Vector3)entry.Key.Position / 1000f).ToString("F2");
                        Assert.That(Mathf.Abs(Mathf.Repeat(first.Uv.x - other.Uv.x + 0.5f, 1f) - 0.5f), Is.LessThan(Tolerance), at + ": u " + first.Uv.x + " and " + other.Uv.x);
                        Assert.That(Mathf.Abs(Mathf.Repeat(first.Uv.y - other.Uv.y + 0.5f, 1f) - 0.5f), Is.LessThan(Tolerance), at + ": v " + first.Uv.y + " and " + other.Uv.y);
                    }
                }

                Assert.That(shared, Is.GreaterThan(0), room.Name + " has no two walls that meet");
            });
        }

        // The builder's measures of a StairUp and a StairDown are those of every kit with stairs
        // that a map uses, read from the kit's step, cheek, and curb colliders in the piece's own frame.
        [Test]
        public void TheBuildersStairMeasuresAreTheKits()
        {
            var kits = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (_, file) in MapFiles())
            {
                var kitName = UndergroundRoomMap.Load(file).Kit;
                if (UndergroundRoomKit.TryFind(kitName, out var profile)
                    && profile.Allows(UndergroundRoomOpeningKind.StairUp)
                    && profile.Allows(UndergroundRoomOpeningKind.StairDown))
                {
                    kits.Add(kitName);
                }
            }

            Assert.That(kits, Is.Not.Empty);
            foreach (var kitName in kits)
            {
                var kit = UndergroundRoomBuilder.LoadKit(kitName);
                var up = kit.transform.Find("StairUp");
                Assert.That(up, Is.Not.Null, kitName);
                var upSteps = Boxes(up, "_Step");
                Assert.That(upSteps, Has.Length.EqualTo(UndergroundRoomBuilder.StairUpSteps), kitName);
                var tread = UndergroundRoomBuilder.StairUpTread;
                for (var step = 0; step < upSteps.Length; step++)
                {
                    var bounds = upSteps[step].Bounds;
                    var name = kitName + " " + upSteps[step].Name;
                    Assert.That(bounds.size.x, Is.EqualTo(UndergroundRoomBuilder.StairUpWidth).Within(Tolerance), name);
                    Assert.That(bounds.center.x, Is.EqualTo(0f).Within(Tolerance), name);
                    Assert.That(bounds.max.z, Is.EqualTo(-tread * step).Within(Tolerance), name);
                    Assert.That(bounds.min.z, Is.EqualTo(-tread * (step + 1)).Within(Tolerance), name);
                    Assert.That(bounds.max.y, Is.EqualTo(UndergroundRoomBuilder.StairUpRise * (step + 1)).Within(Tolerance), name);
                }

                Assert.That(upSteps[upSteps.Length - 1].Bounds.min.z, Is.EqualTo(-UndergroundRoomBuilder.StairUpLength).Within(Tolerance), kitName);
                var cheeks = Boxes(up, "StairUp_").Where(box => !box.Name.Contains("_Step")).ToArray();
                Assert.That(cheeks, Has.Length.EqualTo(2), kitName);
                foreach (var cheek in cheeks)
                {
                    var bounds = cheek.Bounds;
                    var name = kitName + " " + cheek.Name;
                    Assert.That(bounds.size.x, Is.EqualTo(UndergroundRoomBuilder.StairUpCheek).Within(Tolerance), name);
                    var inner = bounds.center.x > 0f ? bounds.min.x : -bounds.max.x;
                    Assert.That(inner, Is.EqualTo(UndergroundRoomBuilder.StairUpWidth * 0.5f).Within(Tolerance), name);
                    Assert.That(bounds.max.y, Is.EqualTo(UndergroundRoomBuilder.StairUpSteps * UndergroundRoomBuilder.StairUpRise).Within(Tolerance), name);
                    Assert.That(bounds.min.z, Is.EqualTo(-UndergroundRoomBuilder.StairUpLength).Within(Tolerance), name);
                }

                var down = kit.transform.Find("StairDown");
                Assert.That(down, Is.Not.Null, kitName);
                var downSteps = Boxes(down, "_Step");
                Assert.That(downSteps, Has.Length.EqualTo(UndergroundRoomBuilder.StairDownSteps), kitName);
                var downTread = UndergroundRoomBuilder.StairDownTread;
                for (var step = 0; step < downSteps.Length; step++)
                {
                    var bounds = downSteps[step].Bounds;
                    var name = kitName + " " + downSteps[step].Name;
                    Assert.That(bounds.size.x, Is.EqualTo(UndergroundRoomBuilder.StairDownWellWidth).Within(Tolerance), name);
                    Assert.That(bounds.center.x, Is.EqualTo(0f).Within(Tolerance), name);
                    Assert.That(bounds.max.z, Is.EqualTo(-downTread * step).Within(Tolerance), name);
                    Assert.That(bounds.min.z, Is.EqualTo(-downTread * (step + 1)).Within(Tolerance), name);
                    Assert.That(bounds.max.y, Is.EqualTo(-UndergroundRoomBuilder.StairDownRise * (step + 1)).Within(Tolerance), name);
                    Assert.That(bounds.min.y, Is.EqualTo(-UndergroundRoomBuilder.StairDownDepth).Within(Tolerance), name);
                }

                Assert.That(downSteps[downSteps.Length - 1].Bounds.min.z, Is.EqualTo(-UndergroundRoomBuilder.StairDownWellLength).Within(Tolerance), kitName);
                var half = UndergroundRoomBuilder.StairDownWellWidth * 0.5f;
                Assert.That(Box(down, "CurbWest").max.x, Is.EqualTo(-half).Within(Tolerance), kitName);
                Assert.That(Box(down, "CurbEast").min.x, Is.EqualTo(half).Within(Tolerance), kitName);
                Assert.That(Box(down, "CurbEnd").max.z, Is.EqualTo(-UndergroundRoomBuilder.StairDownWellLength).Within(Tolerance), kitName);

                // The well's riser closes it below the floor's edge, from the first step's top
                // up to the floor across the well's width, and faces into the well.
                var well = down.Find("StairDown_Well");
                Assert.That(well, Is.Not.Null, kitName + " StairDown_Well");
                var wellMesh = well.GetComponent<MeshFilter>().sharedMesh;
                var riserFoot = wellMesh.vertices
                    .Select((vertex, index) => (
                        Point: down.InverseTransformPoint(well.TransformPoint(vertex)),
                        Normal: down.InverseTransformDirection(well.TransformDirection(wellMesh.normals[index]))))
                    .Where(vertex => Mathf.Abs(vertex.Point.z) < Tolerance
                        && Mathf.Abs(vertex.Point.y + UndergroundRoomBuilder.StairDownRise) < Tolerance)
                    .ToArray();
                var riserEnds = riserFoot.Select(vertex => vertex.Point.x).OrderBy(x => x).ToArray();
                Assert.That(riserEnds, Has.Length.EqualTo(2), kitName + " riser");
                Assert.That(riserEnds[0], Is.EqualTo(-half).Within(Tolerance), kitName + " riser");
                Assert.That(riserEnds[1], Is.EqualTo(half).Within(Tolerance), kitName + " riser");
                Assert.That(riserFoot.Select(vertex => vertex.Normal.z), Has.All.EqualTo(-1f).Within(Tolerance), kitName + " riser");
            }
        }

        // The builder's measures of a Frame's and a Shaft's niche are those of every kit with them
        // that a map uses, read from the niche's floor and the lintel's colliders in the piece's
        // own frame, a chasm's depth is where the kit's Curb ends below the floor, a curb's depth
        // is where its collider and the top of its rock face stand out from the floor's edge, and
        // the kit's bridge measures are where the Bridge's deck collider and its beams end below
        // the floor.
        [Test]
        public void TheBuildersFrameAndChasmMeasuresAreTheKits()
        {
            var kits = new HashSet<string>(StringComparer.Ordinal);
            var chasmKits = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (_, file) in MapFiles())
            {
                var kitName = UndergroundRoomMap.Load(file).Kit;
                if (UndergroundRoomKit.TryFind(kitName, out var profile))
                {
                    if (profile.Allows(UndergroundRoomOpeningKind.Frame) && profile.Allows(UndergroundRoomOpeningKind.Shaft))
                    {
                        kits.Add(kitName);
                    }

                    if (profile.AllowsChasms)
                    {
                        chasmKits.Add(kitName);
                    }
                }
            }

            Assert.That(kits, Is.Not.Empty);
            foreach (var kitName in kits)
            {
                var kit = UndergroundRoomBuilder.LoadKit(kitName);
                foreach (var pieceName in new[] { UndergroundRoomMap.FramePiece, UndergroundRoomMap.ShaftPiece })
                {
                    var piece = kit.transform.Find(pieceName);
                    var name = kitName + " " + pieceName;
                    Assert.That(piece, Is.Not.Null, name);
                    var floor = Box(piece, "_NicheFloor");
                    Assert.That(floor.size.x, Is.EqualTo(UndergroundRoomBuilder.FrameOpening).Within(Tolerance), name);
                    Assert.That(floor.center.x, Is.EqualTo(0f).Within(Tolerance), name);
                    Assert.That(floor.max.z, Is.EqualTo(0f).Within(Tolerance), name);
                    Assert.That(floor.min.z, Is.EqualTo(-UndergroundRoomBuilder.FrameNiche).Within(Tolerance), name);
                    Assert.That(floor.max.y, Is.EqualTo(0f).Within(Tolerance), name);
                    var lintel = Boxes(piece, "_Lintel").Single().Bounds;
                    Assert.That(lintel.min.y, Is.EqualTo(UndergroundRoomBuilder.FrameOpeningHeight).Within(Tolerance), name);
                    Assert.That(lintel.size.x, Is.EqualTo(UndergroundRoomBuilder.FrameOpening).Within(Tolerance), name);
                }
            }

            Assert.That(chasmKits, Is.Not.Empty);
            foreach (var kitName in chasmKits)
            {
                var curb = UndergroundRoomBuilder.LoadKit(kitName).transform.Find("Curb");
                Assert.That(curb, Is.Not.Null, kitName);
                var lowest = curb.GetComponentsInChildren<MeshFilter>(true)
                    .SelectMany(filter => filter.sharedMesh.vertices.Select(vertex => curb.InverseTransformPoint(filter.transform.TransformPoint(vertex)).y))
                    .Min();
                Assert.That(lowest, Is.EqualTo(-UndergroundRoomBuilder.ChasmDepth).Within(Tolerance), kitName + " Curb");

                // The piece's +Z points to the floor, so the curb stands out toward -Z.
                var colliders = curb.GetComponentsInChildren<BoxCollider>(true);
                Assert.That(colliders, Has.Length.EqualTo(1), kitName + " Curb");
                var box = Box(curb, colliders[0].name);
                Assert.That(box.min.z, Is.EqualTo(-UndergroundRoomBuilder.CurbDepth).Within(Tolerance), kitName + " Curb collider");
                Assert.That(box.max.z, Is.EqualTo(0f).Within(Tolerance), kitName + " Curb collider");
                var rock = curb.Find("Curb_Rock");
                Assert.That(rock, Is.Not.Null, kitName + " Curb_Rock");
                var top = rock.GetComponent<MeshFilter>().sharedMesh.vertices
                    .Select(vertex => curb.InverseTransformPoint(rock.TransformPoint(vertex)))
                    .Where(point => point.y > -Tolerance)
                    .ToArray();
                Assert.That(top, Is.Not.Empty, kitName + " Curb_Rock");
                Assert.That(top.Select(point => point.z), Has.All.EqualTo(-UndergroundRoomBuilder.CurbDepth).Within(Tolerance), kitName + " Curb_Rock's top row");

                // The deck's collider reaches the kit's BridgeDeckThickness down from the floor's
                // height, and the beams below it, the lowest that the piece draws, its
                // BridgeStructureDepth.
                Assert.That(UndergroundRoomKit.TryFind(kitName, out var profile), Is.True, kitName);
                var bridge = UndergroundRoomBuilder.LoadKit(kitName).transform.Find("Bridge");
                Assert.That(bridge, Is.Not.Null, kitName + " Bridge");
                var deck = Box(bridge, "Bridge_Deck");
                Assert.That(deck.min.y, Is.EqualTo(-profile.BridgeDeckThickness).Within(Tolerance), kitName + " Bridge_Deck collider");
                Assert.That(deck.max.y, Is.EqualTo(0f).Within(Tolerance), kitName + " Bridge_Deck collider");
                var bottom = bridge.GetComponentsInChildren<MeshFilter>(true)
                    .SelectMany(filter => filter.sharedMesh.vertices.Select(vertex => bridge.InverseTransformPoint(filter.transform.TransformPoint(vertex)).y))
                    .Min();
                Assert.That(bottom, Is.EqualTo(-profile.BridgeStructureDepth).Within(Tolerance), kitName + " Bridge's beams");
            }
        }

        // The kit's wall height and thickness are those of every kit that a map uses: the top of
        // the colliders of its walls, its diagonal wall, its Frame, and its Shaft above their
        // foot, and how deep a wall's and a lintel's collider reach behind the piece's line,
        // where a movement barrier stands on them.
        [Test]
        public void TheKitsWallHeightAndThicknessAreItsColliders()
        {
            var kits = MapFiles().Select(entry => UndergroundRoomMap.Load(entry.File).Kit).Distinct(StringComparer.Ordinal).ToArray();
            Assert.That(kits, Is.Not.Empty);
            foreach (var kitName in kits)
            {
                Assert.That(UndergroundRoomKit.TryFind(kitName, out var profile), Is.True, kitName);
                var kit = UndergroundRoomBuilder.LoadKit(kitName);
                var walls = profile.WallVariants.Select(variant => (Name: variant, Length: UndergroundRoomMap.CellSize)).ToList();
                if (profile.AllowsDiagonals)
                {
                    walls.Add(("WallDiagonal", UndergroundRoomMap.CellSize * Mathf.Sqrt(2f)));
                }

                foreach (var (pieceName, length) in walls)
                {
                    var piece = kit.transform.Find(pieceName);
                    var name = kitName + " " + pieceName;
                    Assert.That(piece, Is.Not.Null, name);
                    var boxes = Boxes(piece, string.Empty).Select(box => box.Bounds).ToArray();
                    Assert.That(boxes, Is.Not.Empty, name);
                    Assert.That(boxes.Max(box => box.max.y), Is.EqualTo(profile.WallHeight).Within(Tolerance), name);
                    Assert.That(boxes.Min(box => box.min.y), Is.EqualTo(0f).Within(Tolerance), name);
                    Assert.That(boxes.Min(box => box.min.z), Is.EqualTo(-profile.WallThickness).Within(Tolerance), name);
                    Assert.That(boxes.Max(box => box.max.z), Is.EqualTo(0f).Within(Tolerance), name);
                    Assert.That(boxes.Max(box => box.max.x) - boxes.Min(box => box.min.x), Is.EqualTo(length).Within(Tolerance), name);
                }

                foreach (var kind in new[] { UndergroundRoomOpeningKind.Frame, UndergroundRoomOpeningKind.Shaft })
                {
                    if (!profile.Allows(kind))
                    {
                        continue;
                    }

                    var pieceName = kind == UndergroundRoomOpeningKind.Frame ? UndergroundRoomMap.FramePiece : UndergroundRoomMap.ShaftPiece;
                    var piece = kit.transform.Find(pieceName);
                    var name = kitName + " " + pieceName;
                    Assert.That(piece, Is.Not.Null, name);
                    Assert.That(Boxes(piece, string.Empty).Max(box => box.Bounds.max.y), Is.EqualTo(profile.WallHeight).Within(Tolerance), name);
                    var lintel = Boxes(piece, "_Lintel").Single().Bounds;
                    Assert.That(lintel.max.y, Is.EqualTo(profile.WallHeight).Within(Tolerance), name);
                    Assert.That(lintel.min.z, Is.EqualTo(-profile.WallThickness).Within(Tolerance), name);
                    Assert.That(lintel.max.z, Is.EqualTo(0f).Within(Tolerance), name);
                }
            }
        }

        // Above every piece on a room's edge whose collider ends below the room's containment
        // height stands the layout's movement barrier: an object without a collider, so only
        // walking meets it, from the top of the piece's colliders up to that height.
        [Test]
        public void EveryMappedRoomHoldsTheBarriersOfItsLayout()
        {
            var total = 0;
            ForEveryRoom(room =>
            {
                var prefix = room.Group.name + "Barrier_";
                var found = room.Group.Cast<Transform>().Count(child => child.name.StartsWith(prefix, StringComparison.Ordinal));
                Assert.That(found, Is.EqualTo(room.Layout.Barriers.Count), room.Name);
                var containment = room.Group.TransformPoint(new Vector3(0f, room.Layout.ContainmentHeight, 0f)).y;
                foreach (var barrier in room.Layout.Barriers)
                {
                    var piece = room.Layout.Pieces[barrier.Piece];
                    var name = UndergroundRoomBuilder.BarrierObjectName(room.Group.name, piece, barrier.Piece);
                    var owner = room.Group.Find(name);
                    Assert.That(owner, Is.Not.Null, name);
                    Assert.That(owner.GetComponentsInChildren<Collider>(true), Is.Empty, name + " has a collider");
                    var component = owner.GetComponent<MovementBarrier>();
                    Assert.That(component, Is.Not.Null, name);
                    Assert.That(component.isActiveAndEnabled, Is.True, name);
                    Assert.That(Vector3.Distance(owner.position, room.Group.TransformPoint(barrier.Center)), Is.LessThan(Tolerance), name);
                    Assert.That(Quaternion.Angle(owner.rotation, room.Group.rotation * Quaternion.Euler(0f, barrier.YawDegrees, 0f)), Is.LessThan(0.01f), name);
                    Assert.That(Vector3.Distance(owner.lossyScale, Vector3.one), Is.LessThan(Tolerance), name);
                    Assert.That(component.Center, Is.EqualTo(Vector3.zero), name);
                    Assert.That(Vector3.Distance(component.Size, barrier.Size), Is.LessThan(Tolerance), name);

                    // From the top of the piece's colliders, a leaning wall's high end, up to the
                    // containment height.
                    var top = ColliderTop(room.Clone(barrier.Piece));
                    Assert.That(owner.position.y - (component.Size.y * 0.5f), Is.EqualTo(top).Within(0.005f), name + " stands on its piece");
                    Assert.That(owner.position.y + (component.Size.y * 0.5f), Is.EqualTo(containment).Within(0.005f), name + " reaches the containment height");
                }

                total += found;
            });
            Assert.That(total, Is.GreaterThan(0), "No mapped room has a barrier.");
        }

        // Every chasm cell is closed for walking, from its bottom up to the containment height, by
        // an object without a collider, and no bridge cell is: nobody falls to a bottom that has no
        // way out, also not from a higher floor, and the way over the bridge stays open.
        [Test]
        public void EveryChasmCellOfAMappedRoomIsClosedForWalking()
        {
            var total = 0;
            ForEveryRoom(room =>
            {
                var prefix = room.Group.name + "ChasmBarrier_";
                var cells = room.Layout.Chasms.Where(chasm => room.Grid.Kind(chasm.Cell) == UndergroundRoomCellKind.Chasm).ToArray();
                Assert.That(room.Group.Cast<Transform>().Count(child => child.name.StartsWith(prefix, StringComparison.Ordinal)), Is.EqualTo(cells.Length), room.Name);
                foreach (var chasm in cells)
                {
                    var name = UndergroundRoomBuilder.ChasmBarrierName(room.Group.name, chasm.Cell, room.Grid.Rows);
                    var owner = room.Group.Find(name);
                    Assert.That(owner, Is.Not.Null, name);
                    Assert.That(owner.GetComponentsInChildren<Collider>(true), Is.Empty, name + " has a collider");
                    var barrier = owner.GetComponent<MovementBarrier>();
                    Assert.That(barrier, Is.Not.Null, name);
                    Assert.That(barrier.isActiveAndEnabled, Is.True, name);
                    var corner = UndergroundRoomLayout.CellCorner(chasm.Cell, room.Grid.Rows);
                    var bottom = UndergroundRoomLayout.Height(chasm.Level) - UndergroundRoomBuilder.ChasmDepth;
                    var top = room.Layout.ContainmentHeight;
                    var center = new Vector3(corner.x + (UndergroundRoomMap.CellSize * 0.5f), (bottom + top) * 0.5f, corner.y + (UndergroundRoomMap.CellSize * 0.5f));
                    Assert.That(Vector3.Distance(owner.TransformPoint(barrier.Center), room.Group.TransformPoint(center)), Is.LessThan(Tolerance), name);
                    Assert.That(Vector3.Distance(barrier.Size, new Vector3(UndergroundRoomMap.CellSize, top - bottom, UndergroundRoomMap.CellSize)), Is.LessThan(Tolerance), name);
                }

                total += cells.Length;
            });
            Assert.That(total, Is.GreaterThan(0), "No mapped room has a chasm.");
        }

        // The highest corner of the box colliders below the transform, in world space.
        private static float ColliderTop(Transform owner)
        {
            var top = float.MinValue;
            foreach (var collider in owner.GetComponentsInChildren<BoxCollider>(true))
            {
                for (var corner = 0; corner < 8; corner++)
                {
                    var sign = new Vector3((corner & 1) == 0 ? -0.5f : 0.5f, (corner & 2) == 0 ? -0.5f : 0.5f, (corner & 4) == 0 ? -0.5f : 0.5f);
                    top = Mathf.Max(top, collider.transform.TransformPoint(collider.center + Vector3.Scale(collider.size, sign)).y);
                }
            }

            Assert.That(top, Is.GreaterThan(float.MinValue), owner.name + " has no box collider");
            return top;
        }

        // A click from the camera outside an outer wall reaches the floor behind it: with the baked
        // collision of the World, a ray from the orbit camera's default pitch toward the center of
        // the free cell inside the wall finds that cell's floor while the room's cutaway cuts the
        // wall, and stops on the wall's back face without the cutaway.
        [Test]
        public void AClickReachesTheFloorBehindEveryOuterWallOfAMappedRoom()
        {
            var fadeShader = AssetDatabase.LoadAssetAtPath<Shader>(BuildingCutawayControllerTests.FadeShaderPath);
            ForEveryWorld((worldId, scene, rooms) =>
            {
                Assert.That(UnityWorldCollisionLoader.TryLoad(worldId, out var collisionWorld, out var error), Is.True, error);
                var roots = scene.GetRootGameObjects();
                var walls = new UndrawnBoxes(
                    roots.SelectMany(root => root.GetComponentsInChildren<OneSidedWall>(true)).ToArray(),
                    roots.SelectMany(root => root.GetComponentsInChildren<MovementBarrier>(true)).ToArray());
                var buffer = new CollisionQueryBuffer();
                var host = new GameObject("BuildingCutaway");
                var controller = host.AddComponent<BuildingCutawayController>();
                try
                {
                    controller.Initialize(new WorldCutaway(), null, null, rooms.Select(room => room.Group.GetComponent<RoomCutaway>()).ToArray(), fadeShader);
                    foreach (var room in rooms)
                    {
                        var cutaway = room.Group.GetComponent<RoomCutaway>();
                        var clicks = 0;
                        foreach (var piece in cutaway.Pieces)
                        {
                            var index = Enumerable.Range(0, room.Layout.Pieces.Count).Single(candidate => piece.CutRoot.IsChildOf(room.Clone(candidate)));
                            if (room.Layout.Pieces[index].Kind != UndergroundRoomPieceKind.Wall)
                            {
                                continue;
                            }

                            // The cell inside the wall, when nothing stands on it.
                            var normal = piece.OutwardNormal;
                            var inside = room.Layout.Pieces[index].Position - (normal * (UndergroundRoomMap.CellSize * 0.5f));
                            var cell = new Vector2Int(
                                Mathf.FloorToInt(inside.x / UndergroundRoomMap.CellSize),
                                room.Grid.Rows - 1 - Mathf.FloorToInt(inside.z / UndergroundRoomMap.CellSize));
                            if (room.Grid.Kind(cell) != UndergroundRoomCellKind.Floor)
                            {
                                continue;
                            }

                            clicks++;
                            var name = room.Name + " " + room.Clone(index).name;
                            var target = room.Group.TransformPoint(new Vector3(inside.x, UndergroundRoomLayout.Height(room.Grid.Level(cell)), inside.z));
                            var worldNormal = room.Group.TransformDirection(normal);
                            var yaw = Mathf.Atan2(-worldNormal.x, -worldNormal.z) * Mathf.Rad2Deg;
                            var direction = Quaternion.Euler(ClickPitch, yaw, 0f) * Vector3.forward;
                            var camera = target - (direction * ClickDistance);
                            controller.Present(target, CutawayTestBuilding.Focus(target), camera, 0f);
                            Assert.That(controller.IsPartHidden(controller.Decision.PartCount + controller.Rooms.IndexOf(piece.CutRoot)), Is.True, name + " is not cut");

                            var ray = new Ray(camera, direction);
                            Assert.That(
                                CutawayGroundRay.TryCast(collisionWorld, controller.State, walls, ray, 100f, CollisionLayers.CharacterMovement, buffer, out var point),
                                Is.True,
                                name);
                            Assert.That(Vector3.Distance(point, target), Is.LessThan(0.01f), name + ": the floor behind it, not " + point.ToString("F3"));

                            Assert.That(
                                CutawayGroundRay.TryCast(collisionWorld, null, walls, ray, 100f, CollisionLayers.CharacterMovement, buffer, out point),
                                Is.True,
                                name);
                            var backFace = room.Group.TransformPoint(piece.OutsidePoint);
                            Assert.That(Vector3.Dot(point - backFace, worldNormal), Is.EqualTo(0f).Within(0.01f), name + " without the cutaway: its back face, not " + point.ToString("F3"));
                        }

                        Assert.That(clicks, Is.GreaterThan(0), room.Name);
                    }
                }
                finally
                {
                    controller.ShowEverything();
                    Object.DestroyImmediate(host);
                }
            });
        }

        private static bool IsStair(UndergroundRoomPiece piece)
        {
            return piece.Kind == UndergroundRoomPieceKind.StairUp || piece.Kind == UndergroundRoomPieceKind.StairDown;
        }

        // The material of the most area that a kit's piece turns toward the room, its +Z side.
        private static Material FaceMaterial(Transform piece)
        {
            var areas = new Dictionary<Material, float>();
            foreach (var renderer in piece.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                var vertices = mesh.vertices.Select(vertex => renderer.transform.TransformPoint(vertex)).ToArray();
                for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
                {
                    var triangles = mesh.GetTriangles(submesh);
                    var area = 0f;
                    for (var corner = 0; corner < triangles.Length; corner += 3)
                    {
                        var a = vertices[triangles[corner]];
                        var cross = Vector3.Cross(vertices[triangles[corner + 1]] - a, vertices[triangles[corner + 2]] - a);
                        area += Mathf.Max(0f, Vector3.Dot(cross, piece.forward)) * 0.5f;
                    }

                    var material = renderer.sharedMaterials[submesh];
                    areas[material] = (areas.TryGetValue(material, out var sum) ? sum : 0f) + area;
                }
            }

            Assert.That(areas, Is.Not.Empty, piece.name);
            return areas.OrderByDescending(entry => entry.Value).First().Key;
        }

        private static Bounds Around(IEnumerable<Bounds> boxes)
        {
            var all = boxes.ToArray();
            Assert.That(all, Is.Not.Empty);
            var bounds = all[0];
            foreach (var box in all.Skip(1))
            {
                bounds.Encapsulate(box);
            }

            return bounds;
        }

        private static int TriangleCount(MeshRenderer renderer, Material material)
        {
            var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
            return Enumerable.Range(0, mesh.subMeshCount).Where(submesh => renderer.sharedMaterials[submesh] == material)
                .Sum(submesh => (int)mesh.GetIndexCount(submesh) / 3);
        }

        // The falling water of a fall in world space is the named object of the group at the room's
        // origin, with the waterfall material and its column in a mesh beside the floor's meshes,
        // no collider and not an occluder; the column reaches from the water's surface at the lip
        // down to the surface below, and over the lip and the landing in plan; and it has its
        // spray.
        private static void AssertFall(Transform group, string objectName, WaterfallFall fall, Material waterfallMaterial, string meshDirectory, string name)
        {
            var owner = group.Find(objectName);
            Assert.That(owner, Is.Not.Null, name);
            Assert.That(owner.localPosition, Is.EqualTo(Vector3.zero), name);
            var column = owner.GetComponent<MeshFilter>().sharedMesh;
            Assert.That(column.vertexCount, Is.GreaterThan(0), name);
            Assert.That(Path.GetDirectoryName(AssetDatabase.GetAssetPath(column)), Is.EqualTo(meshDirectory), name);
            var renderer = owner.GetComponent<MeshRenderer>();
            Assert.That(renderer.sharedMaterial, Is.EqualTo(waterfallMaterial), name);
            Assert.That(owner.GetComponents<Collider>(), Is.Empty, name);
            Assert.That(GameObjectUtility.AnyStaticEditorFlagsSet(owner.gameObject, WaterValidation.BakedOccluder), Is.False, name);

            var bounds = renderer.bounds;
            Assert.That(bounds.max.y, Is.GreaterThanOrEqualTo(fall.Surface - 0.05f), name);
            Assert.That(bounds.min.y, Is.LessThanOrEqualTo(fall.LandingLevel + 0.05f), name);
            foreach (var point in new[] { fall.Lip, fall.Landing })
            {
                Assert.That(point.x, Is.InRange(bounds.min.x - 0.05f, bounds.max.x + 0.05f), name);
                Assert.That(point.y, Is.InRange(bounds.min.z - 0.05f, bounds.max.z + 0.05f), name);
            }

            foreach (var spray in new[] { WaterfallBuilder.BoilName, WaterfallBuilder.MistName, WaterfallBuilder.SplashName })
            {
                var emitter = owner.Find(spray);
                Assert.That(emitter, Is.Not.Null, name + " " + spray);
                Assert.That(emitter.GetComponent<ParticleSystem>(), Is.Not.Null, name + " " + spray);
            }
        }

        // The box colliders below a kit's piece whose names hold the part, in the piece's own
        // frame, by name.
        private static (string Name, Bounds Bounds)[] Boxes(Transform piece, string part)
        {
            return piece.GetComponentsInChildren<BoxCollider>(true)
                .Where(collider => collider.name.Contains(part))
                .OrderBy(collider => collider.name, StringComparer.Ordinal)
                .Select(collider =>
                {
                    var center = piece.InverseTransformPoint(collider.transform.TransformPoint(collider.center));
                    var size = Vector3.Scale(collider.size, collider.transform.lossyScale);
                    return (collider.name, new Bounds(center, size));
                })
                .ToArray();
        }

        private static Bounds Box(Transform piece, string part)
        {
            var boxes = Boxes(piece, part);
            Assert.That(boxes, Has.Length.EqualTo(1), piece.name + " " + part);
            return boxes[0].Bounds;
        }

        // Every triangle of the mesh faces up in world space, as Unity's clockwise front faces do.
        private static void AssertFacesUp(Transform owner, Mesh mesh, string name)
        {
            var vertices = mesh.vertices.Select(owner.TransformPoint).ToArray();
            var triangles = mesh.triangles;
            for (var index = 0; index < triangles.Length; index += 3)
            {
                var a = vertices[triangles[index]];
                var normal = Vector3.Cross(vertices[triangles[index + 1]] - a, vertices[triangles[index + 2]] - a);
                Assert.That(normal.y, Is.GreaterThan(0f), name + " triangle " + (index / 3));
            }
        }

        // Every room map of the content, with its World.
        private static IEnumerable<(string World, string File)> MapFiles()
        {
            var worlds = ContentLayout.WorldsDirectory(RepositoryLayout.ContentRoot(RepositoryLayout.FindRoot()));
            foreach (var world in ContentLayout.ListWorldIds(worlds))
            {
                var directory = UndergroundRoomMap.Directory(Path.Combine(worlds, world));
                if (!Directory.Exists(directory))
                {
                    continue;
                }

                foreach (var file in Directory.GetFiles(directory, "*.json").OrderBy(file => file, StringComparer.Ordinal))
                {
                    yield return (world, file);
                }
            }
        }

        private static void ForEveryRoom(Action<Room> assertions)
        {
            ForEveryWorld((worldId, scene, rooms) =>
            {
                foreach (var room in rooms)
                {
                    assertions(room);
                }
            });
        }

        // Opens the scene of every World that has room maps once, with its rooms.
        private static void ForEveryWorld(Action<string, Scene, IReadOnlyList<Room>> assertions)
        {
            var rooms = 0;
            foreach (var world in MapFiles().GroupBy(entry => entry.World, StringComparer.Ordinal))
            {
                var manifest = DevelopmentWorldBuilder.LoadManifest(world.Key);
                WithScene(ScenePath(world.Key), scene =>
                {
                    var places = scene.GetRootGameObjects()
                        .SelectMany(root => root.GetComponentsInChildren<WorldPlacesAuthoring>(true))
                        .Single();
                    var built = world.Select(entry => new Room(scene, manifest, places, UndergroundRoomMap.Load(entry.File))).ToArray();
                    rooms += built.Length;
                    assertions(world.Key, scene, built);
                });
            }

            Assert.That(rooms, Is.GreaterThan(0), "No World has a room map.");
        }

        // The World's scene in the client's World scene catalog.
        private static string ScenePath(string worldId)
        {
            var catalogAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(ClientAddresses.ContentRoot + ClientAddresses.WorldSceneCatalog);
            Assert.That(catalogAsset, Is.Not.Null);
            Assert.That(WorldSceneCatalog.TryParse(catalogAsset.text, out var catalog, out var error), Is.True, error);
            var entry = catalog.entries.SingleOrDefault(candidate => candidate.worldId == worldId);
            Assert.That(entry, Is.Not.Null, worldId);
            var path = "Assets/Scenes/" + entry.sceneName + ".unity";
            Assert.That(AssetDatabase.LoadAssetAtPath<SceneAsset>(path), Is.Not.Null, path);
            return path;
        }

        private static void WithScene(string scenePath, Action<Scene> assertions)
        {
            var scene = SceneManager.GetSceneByPath(scenePath);
            var openedForTest = !scene.IsValid() || !scene.isLoaded;
            if (openedForTest)
            {
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
            }

            try
            {
                using var rooms = UndergroundRoomAssets.Attach(scene);
                assertions(scene);
            }
            finally
            {
                if (openedForTest)
                {
                    EditorSceneManager.CloseScene(scene, true);
                }
            }
        }

        // A drawn part of a kit's piece and its place in the World.
        private sealed class KitPart
        {
            public KitPart(MeshRenderer source, Matrix4x4 place)
            {
                Source = source.transform;
                Mesh = source.GetComponent<MeshFilter>().sharedMesh;
                Materials = source.sharedMaterials;
                Place = place * source.localToWorldMatrix;
            }

            public Transform Source { get; }

            public string Name
            {
                get { return Source.name; }
            }

            public Mesh Mesh { get; }

            public Material[] Materials { get; }

            public Matrix4x4 Place { get; }

            // The bounds of the mesh's own box, as a renderer's are.
            public Bounds Bounds
            {
                get
                {
                    var box = Mesh.bounds;
                    var bounds = new Bounds(Place.MultiplyPoint3x4(box.center), Vector3.zero);
                    for (var corner = 0; corner < 8; corner++)
                    {
                        var side = new Vector3((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f);
                        bounds.Encapsulate(Place.MultiplyPoint3x4(box.center + Vector3.Scale(box.extents, side)));
                    }

                    return bounds;
                }
            }
        }

        // A room of a scene with its map, its layout, and its group: the one RoomCutaway on its
        // place's south-west corner at the World's ground height.
        private sealed class Room
        {
            // Found on first use: the objects of the linings, the merged renderers, the points of
            // those that cast shadows, the floor's triangles, and all that the room draws.
            private Transform[] linings;
            private MeshRenderer[] merged;
            private Vector3[] standing;
            private (Vector3 A, Vector3 B, Vector3 C)[] floor;
            private Dictionary<(Material Material, Vector3Int Cell), List<(Vector3 Middle, Vector2 Uv)>> drawn;

            public Room(Scene scene, WorldManifestDocument manifest, WorldPlacesAuthoring places, UndergroundRoomMap map)
            {
                Map = map;
                Places = places;
                Grid = map.CreateGrid();
                Layout = UndergroundRoomLayout.Create(map);
                Kit = UndergroundRoomBuilder.LoadKit(map.Kit);
                var place = manifest.places.Single(candidate => candidate.id == map.PlaceId).bounds;
                var placeIndex = places.FindPlace(new Vector3(place.minimumX, 0f, place.minimumZ));
                Assert.That(places.Atmosphere(placeIndex), Is.EqualTo(map.Atmosphere), map.PlaceId);
                var groups = scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<RoomCutaway>(true))
                    .Where(room => Mathf.Abs(room.transform.position.x - place.minimumX) < Tolerance
                        && Mathf.Abs(room.transform.position.z - place.minimumZ) < Tolerance)
                    .ToArray();
                Assert.That(groups, Has.Length.EqualTo(1), map.PlaceId + " has one room on its place's south-west corner");
                Group = groups[0].transform;
                Assert.That(Group.position.y, Is.EqualTo(manifest.groundHeight).Within(Tolerance), map.PlaceId);
            }

            public string Name
            {
                get { return Map.PlaceId; }
            }

            public UndergroundRoomMap Map { get; }

            public WorldPlacesAuthoring Places { get; }

            public UndergroundRoomGrid Grid { get; }

            public UndergroundRoomLayout Layout { get; }

            public GameObject Kit { get; }

            public Transform Group { get; }

            // The bottom of the floor's colliders in world space: below the room's lowest base.
            public float FloorUnderside
            {
                get
                {
                    var lowest = int.MaxValue;
                    for (var row = 0; row < Grid.Rows; row++)
                    {
                        for (var column = 0; column < Grid.Columns; column++)
                        {
                            var cell = new Vector2Int(column, row);
                            if (Grid.IsOpen(cell))
                            {
                                lowest = Math.Min(lowest, Grid.Level(cell));
                            }
                        }
                    }

                    return Group.position.y + UndergroundRoomLayout.Height(lowest) - UndergroundRoomBuilder.FloorDepth;
                }
            }

            // The object of the layout's piece at the index: below the room's group, or for a
            // lining below its lined wall.
            public Transform Clone(int index)
            {
                var piece = Layout.Pieces[index];
                var name = UndergroundRoomBuilder.PieceObjectName(piece, index);
                var clone = piece.Kind == UndergroundRoomPieceKind.Lining
                    ? Clone(piece.LinedPiece).GetComponentsInChildren<Transform>(true).SingleOrDefault(candidate => candidate.name == name)
                    : Group.Find(name);
                Assert.That(clone, Is.Not.Null, Name + " has no object for piece " + index + ", " + piece.Name);
                return clone;
            }

            // The components of the piece itself, without those of the linings that hang below it.
            public T[] Parts<T>(Transform clone)
                where T : Component
            {
                if (linings == null)
                {
                    linings = Enumerable.Range(0, Layout.Pieces.Count)
                        .Where(index => Layout.Pieces[index].Kind == UndergroundRoomPieceKind.Lining)
                        .Select(Clone)
                        .ToArray();
                }

                return clone.GetComponentsInChildren<T>(true)
                    .Where(part => !linings.Any(lining => lining != clone && part.transform.IsChildOf(lining)))
                    .ToArray();
            }

            // What the kit draws of the layout's piece at the index, where the room has the piece.
            // A piece with a slope leans, y + k x in its own frame.
            public KitPart[] KitParts(int index)
            {
                var piece = Layout.Pieces[index];
                var source = Kit.transform.Find(piece.Name);
                var lean = Matrix4x4.identity;
                lean.m10 = piece.Slope / UndergroundRoomMap.CellSize;
                var place = Clone(index).localToWorldMatrix * lean * source.worldToLocalMatrix;
                return source.GetComponentsInChildren<MeshRenderer>(true).Select(renderer => new KitPart(renderer, place)).ToArray();
            }

            // Whether the curb stands at a water's edge.
            public bool IsBank(UndergroundRoomPiece curb)
            {
                return Grid.IsWater(curb.Cell - UndergroundRoomDirections.Step((UndergroundRoomDirection)(curb.YawDegrees / 90)));
            }

            public MeshRenderer[] Merged()
            {
                return merged ??= Group.Cast<Transform>()
                    .Where(child => child.name.StartsWith(Group.name + UndergroundRoomMerge.Part, StringComparison.Ordinal))
                    .Select(child => child.GetComponent<MeshRenderer>())
                    .ToArray();
            }

            // The folder of the meshes that the room's build makes.
            public string MeshDirectory
            {
                get { return Path.GetDirectoryName(AssetDatabase.GetAssetPath(Merged()[0].GetComponent<MeshFilter>().sharedMesh)); }
            }

            // The kit floor's material, which each cave has a shaded copy of.
            public Material FloorMaterial
            {
                get
                {
                    return Grid.Kit == UndergroundRoomKit.Cave
                        ? Merged().SelectMany(renderer => renderer.sharedMaterials).First(material => material.name.EndsWith(Group.name + "Ground", StringComparison.Ordinal))
                        : Kit.transform.Find(UndergroundRoomBuilder.FloorPiece).GetComponentInChildren<MeshRenderer>(true).sharedMaterial;
                }
            }

            // The triangles in world space that merged meshes draw with the floor's material.
            public (Vector3 A, Vector3 B, Vector3 C)[] FloorTriangles()
            {
                if (floor != null)
                {
                    return floor;
                }

                var triangles = new List<(Vector3 A, Vector3 B, Vector3 C)>();
                foreach (var renderer in Merged())
                {
                    var submesh = Array.IndexOf(renderer.sharedMaterials, FloorMaterial);
                    if (submesh < 0)
                    {
                        continue;
                    }

                    var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                    var points = mesh.vertices.Select(renderer.transform.TransformPoint).ToArray();
                    var corners = mesh.GetTriangles(submesh);
                    for (var corner = 0; corner < corners.Length; corner += 3)
                    {
                        triangles.Add((points[corners[corner]], points[corners[corner + 1]], points[corners[corner + 2]]));
                    }
                }

                return floor = triangles.ToArray();
            }

            // Every point in world space of what always stands and casts a shadow.
            public Vector3[] StandingPoints()
            {
                return standing ??= Merged().Where(renderer => renderer.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.On)
                    .SelectMany(renderer => renderer.GetComponent<MeshFilter>().sharedMesh.vertices.Select(renderer.transform.TransformPoint))
                    .ToArray();
            }

            // Whether the room draws every triangle of the mesh at the place, with the material and
            // the texture coordinates it has there, whichever mesh holds it.
            public bool Draws(Mesh mesh, Material[] materials, Matrix4x4 place)
            {
                if (drawn == null)
                {
                    drawn = new Dictionary<(Material Material, Vector3Int Cell), List<(Vector3 Middle, Vector2 Uv)>>();
                    foreach (var renderer in Group.GetComponentsInChildren<MeshRenderer>(true).Where(renderer => renderer.enabled))
                    {
                        foreach (var (material, middle, uv) in Triangles(renderer.GetComponent<MeshFilter>().sharedMesh, renderer.sharedMaterials, renderer.localToWorldMatrix))
                        {
                            var key = (material, Vector3Int.RoundToInt(middle * 10f));
                            if (!drawn.TryGetValue(key, out var list))
                            {
                                drawn.Add(key, list = new List<(Vector3 Middle, Vector2 Uv)>());
                            }

                            list.Add((middle, uv));
                        }
                    }
                }

                // A middle at the edge of a cell of a decimeter may lie in the next one.
                var steps = new[] { -Tolerance, Tolerance };
                return Triangles(mesh, materials, place).All(triangle => steps.SelectMany(x => steps.SelectMany(y => steps.Select(z => new Vector3(x, y, z))))
                    .Select(step => Vector3Int.RoundToInt((triangle.Middle + step) * 10f)).Distinct()
                    .Any(cell => drawn.TryGetValue((triangle.Material, cell), out var list)
                        && list.Any(found => (found.Middle - triangle.Middle).sqrMagnitude < Tolerance * Tolerance
                            && (found.Uv - triangle.Uv).sqrMagnitude < Tolerance * Tolerance)));
            }

            private static IEnumerable<(Material Material, Vector3 Middle, Vector2 Uv)> Triangles(Mesh mesh, Material[] materials, Matrix4x4 place)
            {
                var points = mesh.vertices.Select(place.MultiplyPoint3x4).ToArray();
                var uvs = mesh.uv;
                for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
                {
                    var corners = mesh.GetTriangles(submesh);
                    for (var corner = 0; corner < corners.Length; corner += 3)
                    {
                        var (a, b, c) = (corners[corner], corners[corner + 1], corners[corner + 2]);
                        yield return (materials[submesh], (points[a] + points[b] + points[c]) / 3f, uvs.Length > 0 ? (uvs[a] + uvs[b] + uvs[c]) / 3f : Vector2.zero);
                    }
                }
            }

            // The kit's description of the cut of the layout's piece at the index, or null.
            public UndergroundKitPiece KitPiece(int index)
            {
                return Kit.transform.Find(Layout.Pieces[index].Name).GetComponent<UndergroundKitPiece>();
            }

            // The centers of the room's cells in room space, x east and y for z north: the flat
            // floor's, the ramps', the half cells', and the chasms'.
            public IEnumerable<Vector2> FloorCenters()
            {
                var half = UndergroundRoomMap.CellSize * 0.5f;
                return Layout.Floor.Select(cell => cell.Cell)
                    .Concat(Layout.Slopes.Select(cell => cell.Cell))
                    .Concat(Layout.HalfFloors.Select(cell => cell.Cell))
                    .Concat(Layout.Chasms.Select(cell => cell.Cell))
                    .Select(cell => UndergroundRoomLayout.CellCorner(cell, Grid.Rows) + new Vector2(half, half));
            }
        }
    }
}
