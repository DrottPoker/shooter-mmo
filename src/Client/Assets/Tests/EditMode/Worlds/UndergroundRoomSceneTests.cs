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

        [Test]
        public void EveryMappedRoomHoldsTheLayoutsPiecesFromItsKit()
        {
            ForEveryRoom(room =>
            {
                var group = room.Group;
                Assert.That(group.parent.name, Is.EqualTo("Environment"), room.Name);
                Assert.That(group.rotation, Is.EqualTo(Quaternion.identity), room.Name);
                var kitPath = AssetDatabase.GetAssetPath(room.Kit);
                var floorChunk = group.Cast<Transform>().First(child => child.name.StartsWith(group.name + "Floor_", StringComparison.Ordinal));
                var meshDirectory = Path.GetDirectoryName(AssetDatabase.GetAssetPath(floorChunk.GetComponent<MeshFilter>().sharedMesh));
                var expected = new HashSet<string>(StringComparer.Ordinal);
                for (var index = 0; index < room.Layout.Pieces.Count; index++)
                {
                    var piece = room.Layout.Pieces[index];
                    var clone = room.Clone(index);
                    Assert.That(expected.Add(clone.name), Is.True, clone.name + " is not unique");
                    Assert.That(clone.parent, Is.EqualTo(group), clone.name);
                    Assert.That(Vector3.Distance(clone.localPosition, piece.Position), Is.LessThan(Tolerance), clone.name);
                    Assert.That(Quaternion.Angle(clone.localRotation, Quaternion.Euler(0f, piece.YawDegrees, 0f)), Is.LessThan(0.01f), clone.name);
                    Assert.That(clone.localScale, Is.EqualTo(Vector3.one), clone.name);
                    Assert.That(clone.GetComponentsInChildren<UndergroundKitPiece>(true), Is.Empty, clone.name + " keeps the kit's import data");

                    var source = room.Kit.transform.Find(piece.Name);
                    Assert.That(source, Is.Not.Null, piece.Name);
                    var meshes = clone.GetComponentsInChildren<MeshFilter>(true).Select(filter => filter.sharedMesh).ToArray();
                    var sourceMeshes = source.GetComponentsInChildren<MeshFilter>(true).Select(filter => filter.sharedMesh).ToArray();
                    if (piece.Slope == 0f)
                    {
                        Assert.That(meshes, Is.EqualTo(sourceMeshes), clone.name);
                        foreach (var mesh in meshes)
                        {
                            Assert.That(AssetDatabase.GetAssetPath(mesh), Is.EqualTo(kitPath), clone.name);
                        }
                    }
                    else
                    {
                        // A leaning piece draws sheared copies of the kit's meshes, kept beside
                        // the room's floor meshes.
                        Assert.That(meshes, Has.Length.EqualTo(sourceMeshes.Length), clone.name);
                        for (var part = 0; part < meshes.Length; part++)
                        {
                            var name = clone.name + " " + sourceMeshes[part].name;
                            Assert.That(Path.GetDirectoryName(AssetDatabase.GetAssetPath(meshes[part])), Is.EqualTo(meshDirectory), name);
                            Assert.That(meshes[part].name, Does.Contain("Sheared_" + sourceMeshes[part].name + "_"), name);
                            Assert.That(meshes[part].vertexCount, Is.EqualTo(sourceMeshes[part].vertexCount), name);
                            Assert.That(meshes[part].subMeshCount, Is.EqualTo(sourceMeshes[part].subMeshCount), name);
                        }
                    }

                    if (IsStair(piece))
                    {
                        Assert.That(expected.Add(UndergroundRoomBuilder.DarkGroupName(piece, index)), Is.True);
                    }
                }

                // Besides the pieces and the dark of the stairs, the group holds only the floor's
                // meshes, the floor's colliders, the ramps' colliders, the black below raised
                // walls, and the black under a chasm.
                var built = new[] { "Floor_", "FloorBox_", "Foundation_", "Ramp_", "RampBox_", "ChasmBottom_" }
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
                var foundations = group.Cast<Transform>().Where(child => child.name.StartsWith(built[2], StringComparison.Ordinal)).ToArray();
                Assert.That(foundations, Has.Length.EqualTo(room.Layout.Foundations.Count), room.Name);
                foreach (var foundation in foundations)
                {
                    Assert.That(AssetDatabase.GetAssetPath(foundation.GetComponent<MeshRenderer>().sharedMaterial), Is.EqualTo(DevelopmentWorldPalette.VoidMaterialPath), foundation.name);
                    Assert.That(foundation.GetComponent<Collider>(), Is.Null, foundation.name);
                }
            });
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

        // A ray down at the center of every flat cell meets the floor's collider at the cell's
        // height, and nothing above it up to a head's height on a cell without a piece, since a
        // timber set's cap lies overhead; the floor's meshes draw a quad of the kit floor's
        // material there, as static objects that cast no shadow. Besides the flat cells they draw
        // only the ramps' slopes, the half cells' open halves, and the margins under the walls.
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
                var chunks = group.Cast<Transform>()
                    .Where(child => child.name.StartsWith(group.name + "Floor_", StringComparison.Ordinal))
                    .Select(child => child.GetComponent<MeshRenderer>())
                    .ToArray();
                Assert.That(chunks, Is.Not.Empty, room.Name);
                var floorMaterial = room.Kit.transform.Find(UndergroundRoomBuilder.FloorPiece).GetComponentInChildren<MeshRenderer>(true).sharedMaterial;
                var triangles = new List<(Vector3 A, Vector3 B, Vector3 C)>();
                foreach (var chunk in chunks)
                {
                    Assert.That(chunk, Is.Not.Null, room.Name);
                    Assert.That(chunk.gameObject.isStatic, Is.True, chunk.name);
                    Assert.That(chunk.GetComponent<Collider>(), Is.Null, chunk.name);
                    Assert.That(chunk.shadowCastingMode, Is.EqualTo(UnityEngine.Rendering.ShadowCastingMode.Off), chunk.name);
                    Assert.That(chunk.sharedMaterials[0], Is.EqualTo(floorMaterial), chunk.name);
                    var mesh = chunk.GetComponent<MeshFilter>().sharedMesh;
                    Assert.That(AssetDatabase.Contains(mesh), Is.True, chunk.name + " keeps its mesh as an asset");
                    Assert.That(mesh.subMeshCount, Is.EqualTo(chunk.sharedMaterials.Length), chunk.name);
                    var vertices = mesh.vertices.Select(vertex => chunk.transform.TransformPoint(vertex)).ToArray();
                    var indices = mesh.GetTriangles(0);
                    for (var corner = 0; corner < indices.Length; corner += 3)
                    {
                        triangles.Add((vertices[indices[corner]], vertices[indices[corner + 1]], vertices[indices[corner + 2]]));
                    }
                }

                var flat = 0;
                for (var row = 0; row < room.Grid.Rows; row++)
                {
                    for (var column = 0; column < room.Grid.Columns; column++)
                    {
                        var cell = new Vector2Int(column, row);
                        if (!room.Grid.IsFlat(cell))
                        {
                            continue;
                        }

                        flat++;
                        var name = room.Name + " " + UndergroundRoomMap.CellName(cell);
                        var corner = UndergroundRoomLayout.CellCorner(cell, room.Grid.Rows);
                        var height = group.position.y + UndergroundRoomLayout.Height(room.Grid.Level(cell));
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

                var expected = (flat * 2) + (room.Layout.Slopes.Count * 2) + room.Layout.HalfFloors.Count + (room.Layout.Margins.Count * 2);
                Assert.That(triangles, Has.Count.EqualTo(expected), room.Name + ": only flat cells, slopes, open halves, and margins have floor");
            });
        }

        // A ray down at the middle of every ramp cell meets the ramp's collider at the slope's
        // height there, and one at the middle of every half cell's open half the floor's collider
        // at its height; the floor's meshes draw both. A ray down at a chasm cell meets nothing
        // above the chasm's black bottom, ChasmDepth below its level, and at a bridge cell the
        // bridge's deck at the cell's level.
        [Test]
        public void EveryRampHalfCellChasmAndBridgeOfAMappedRoomHasItsFloor()
        {
            var counts = new int[4];
            ForEveryRoom(room =>
            {
                Physics.SyncTransforms();
                var group = room.Group;
                var colliders = group.GetComponentsInChildren<Collider>(true).Where(collider => collider.enabled && !collider.isTrigger).ToArray();
                var floor = group.Cast<Transform>()
                    .Where(child => child.name.StartsWith(group.name + "Floor_", StringComparison.Ordinal))
                    .Select(child => child.GetComponent<MeshFilter>())
                    .ToArray();
                float Highest(Vector3 point, float above)
                {
                    var ray = new Ray(new Vector3(point.x, point.y + above, point.z), Vector3.down);
                    return colliders.Select(collider => collider.Raycast(ray, out var hit, 30f) ? hit.point.y : float.NegativeInfinity).Max();
                }

                // The height of the drawn floor at a point, from the triangles of the floor's meshes.
                float Drawn(Vector3 point)
                {
                    var best = float.NegativeInfinity;
                    foreach (var filter in floor)
                    {
                        var mesh = filter.sharedMesh;
                        var vertices = mesh.vertices.Select(vertex => filter.transform.TransformPoint(vertex)).ToArray();
                        var indices = mesh.GetTriangles(0);
                        for (var corner = 0; corner < indices.Length; corner += 3)
                        {
                            var plane = new Plane(vertices[indices[corner]], vertices[indices[corner + 1]], vertices[indices[corner + 2]]);
                            var ray = new Ray(new Vector3(point.x, point.y + 5f, point.z), Vector3.down);
                            if (plane.Raycast(ray, out var distance) && InTriangle(ray.GetPoint(distance), vertices[indices[corner]], vertices[indices[corner + 1]], vertices[indices[corner + 2]]))
                            {
                                best = Mathf.Max(best, ray.GetPoint(distance).y);
                            }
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
            });

            Assert.That(counts, Has.All.GreaterThan(0), "no room has a ramp, a half cell, a chasm, or a bridge");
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
                    var points = clone.GetComponentsInChildren<MeshFilter>(true)
                        .SelectMany(filter => filter.sharedMesh.vertices.Select(vertex => filter.transform.TransformPoint(vertex)))
                        .ToArray();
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
        // stair names its opening with the pieces of the stair and its dark as the click area; a
        // stair up ends in three black one-sided panels on its top step, a stair down is closed by
        // five black collidable boxes below the floor's colliders. Its arrival stands on a free cell
        // of floor at the cell's height.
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
                        Assert.That(AssetDatabase.GetAssetPath(part.GetComponent<MeshRenderer>().sharedMaterial), Is.EqualTo(DevelopmentWorldPalette.VoidMaterialPath), part.name);
                        Assert.That(part.GetComponent<BoxCollider>(), Is.Not.Null, part.name);
                        Assert.That(part.GetComponent<OneSidedWall>() != null, Is.EqualTo(up), part.name);
                        var bounds = part.GetComponent<BoxCollider>().bounds;
                        if (up)
                        {
                            Assert.That(bounds.min.y, Is.EqualTo(steps[steps.Length - 1].max.y).Within(Tolerance), part.name + " stands on the top step");
                        }
                        else
                        {
                            Assert.That(bounds.max.y, Is.LessThanOrEqualTo(room.FloorUnderside + Tolerance), part.name + " stays below the floor's colliders");
                        }
                    }

                    Assert.That(room.Places.OpeningKind(transition, end), Is.EqualTo(up ? TransitionOpeningKind.StairsUp : TransitionOpeningKind.StairsDown), name);
                    var area = RendererBounds(clone.GetComponentsInChildren<Renderer>(true).Concat(dark.GetComponentsInChildren<Renderer>(true)));
                    area.max += Vector3.up * DevelopmentWorld2Builder.OpeningAreaClearance;
                    var opening = room.Places.OpeningArea(transition, end);
                    Assert.That(Vector3.Distance(opening.min, area.min), Is.LessThan(Tolerance), name + ": the area's minimum " + opening.min.ToString("F3"));
                    Assert.That(Vector3.Distance(opening.max, area.max), Is.LessThan(Tolerance), name + ": the area's maximum " + opening.max.ToString("F3"));
                    AssertArrival(room, ends[end], name);
                }
            });

            Assert.That(stairs, Is.GreaterThan(0), "no room has a stair");
        }

        // The volume of a Frame's or a Shaft's transition lies on the floor of its niche, the kit's
        // collider behind the opening, and holds the floor and the opening's height above it. The
        // piece names its opening, a mine's exit or a ladder up, with its renderers as the click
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

                    var kind = piece.Kind == UndergroundRoomPieceKind.Frame ? TransitionOpeningKind.MineExit : TransitionOpeningKind.LadderUp;
                    Assert.That(room.Places.OpeningKind(transition, end), Is.EqualTo(kind), name);
                    var area = RendererBounds(clone.GetComponentsInChildren<Renderer>(true));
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

        // Every opening that its kit gives a hatch has the hatch at its transition's other end when
        // that end lies on the surface, in the group HatchGroupName of the transition below
        // Environment at the World's ground height: the black square around the middle of the
        // end's volume, which does not collide, the volume the square inset by the curb's width
        // from the ground up; on the open side, the side the end's arrival lies on, a sill lower
        // than a step that does not collide, and on each of the three other sides a curb higher
        // than a step that does, named by its side seen from the open side; the ladder's top
        // against the curb across from the open side; and the opening, a ladder down, whose click
        // area covers all of them from below the ground to above the ladder. An opening whose
        // transition leads to another underground place has no hatch.
        [Test]
        public void EveryOpeningWithAHatchHasItOnTheSurface()
        {
            var hatches = 0;
            ForEveryWorld((worldId, scene, rooms) =>
            {
                var manifest = DevelopmentWorldBuilder.LoadManifest(worldId);
                var ground = manifest.groundHeight;
                var environment = scene.GetRootGameObjects().Single(root => root.name == "Environment").transform;
                const float curb = UndergroundRoomHatch.CurbWidth;
                foreach (var room in rooms)
                {
                    foreach (var piece in room.Layout.Pieces.Where(candidate => UndergroundRoomBuilder.HasHatch(room.Grid.Kit, candidate)))
                    {
                        var name = room.Name + " " + piece.TransitionId;
                        var transition = room.Places.TransitionIndex(piece.TransitionId);
                        Assert.That(transition, Is.GreaterThanOrEqualTo(0), name);
                        var ends = room.Places.Transition(transition).ends;
                        var end = Array.FindIndex(ends, candidate => candidate.placeId != room.Map.PlaceId);
                        Assert.That(end, Is.GreaterThanOrEqualTo(0), name);
                        var groupName = UndergroundRoomBuilder.HatchGroupName(piece.TransitionId);
                        var group = environment.Find(groupName);
                        if (manifest.places.Single(candidate => candidate.id == ends[end].placeId).kind != WorldPlaceKinds.Surface)
                        {
                            Assert.That(group, Is.Null, name + " leads underground and has no hatch");
                            continue;
                        }

                        hatches++;
                        Assert.That(group, Is.Not.Null, name);
                        Assert.That(Vector3.Distance(group.position, new Vector3(0f, ground, 0f)), Is.LessThan(Tolerance), name);
                        Assert.That(group.rotation, Is.EqualTo(Quaternion.identity), name);

                        // The square around the volume.
                        var opening = group.Find(groupName + "Opening");
                        Assert.That(opening, Is.Not.Null, name);
                        Assert.That(opening.GetComponent<Collider>(), Is.Null, name);
                        Assert.That(AssetDatabase.GetAssetPath(opening.GetComponent<MeshRenderer>().sharedMaterial), Is.EqualTo(DevelopmentWorldPalette.VoidMaterialPath), name);
                        var drawn = opening.GetComponent<Renderer>().bounds;
                        Assert.That(drawn.max.y, Is.InRange(ground, ground + 0.1f), name);
                        var square = Rect.MinMaxRect(drawn.min.x, drawn.min.z, drawn.max.x, drawn.max.z);
                        Assert.That(square.width, Is.EqualTo(UndergroundRoomHatch.Size).Within(Tolerance), name);
                        Assert.That(square.height, Is.EqualTo(UndergroundRoomHatch.Size).Within(Tolerance), name);
                        var volume = ends[end].volume;
                        Assert.That(volume.minimumX, Is.EqualTo(square.xMin + curb).Within(0.01f), name);
                        Assert.That(volume.maximumX, Is.EqualTo(square.xMax - curb).Within(0.01f), name);
                        Assert.That(volume.minimumZ, Is.EqualTo(square.yMin + curb).Within(0.01f), name);
                        Assert.That(volume.maximumZ, Is.EqualTo(square.yMax - curb).Within(0.01f), name);
                        Assert.That(volume.minimumY, Is.EqualTo(ground).Within(0.01f), name);
                        Assert.That(volume.maximumY, Is.EqualTo(ground + UndergroundRoomHatch.VolumeHeight).Within(0.01f), name);

                        // The open side toward the arrival, the curbs on the others, each named by its
                        // side for someone who steps in from the open side.
                        var outward = OpenSide(square, new Vector2(ends[end].arrival.x, ends[end].arrival.z), name);
                        var right = new Vector2(-outward.y, outward.x);
                        var curbs = group.GetComponentsInChildren<BoxCollider>(true);
                        Assert.That(curbs.Select(collider => collider.name), Is.EquivalentTo(new[] { "CurbRight", "CurbBack", "CurbLeft" }.Select(side => groupName + side)), name);
                        foreach (var side in new[] { Vector2.up, Vector2.right, Vector2.down, Vector2.left })
                        {
                            var strip = Strip(square, side, curb);
                            var covering = curbs.Where(collider => Covers(collider.bounds, strip)).ToArray();
                            if (side == outward)
                            {
                                Assert.That(curbs.Where(collider => OverlapDepth(collider.bounds, strip) > Tolerance), Is.Empty, name + ": a curb on the open side");
                                var sill = group.Find(groupName + "Sill");
                                Assert.That(sill, Is.Not.Null, name);
                                Assert.That(sill.GetComponent<Collider>(), Is.Null, name);
                                Assert.That(Covers(sill.GetComponent<Renderer>().bounds, strip), Is.True, name + ": the sill");
                                Assert.That(sill.GetComponent<Renderer>().bounds.max.y, Is.LessThan(ground + DevelopmentWorldBuilder.StepHeight), name);
                                continue;
                            }

                            Assert.That(covering, Has.Length.EqualTo(1), name + ": the curb toward " + side);
                            var bounds = covering[0].bounds;
                            Assert.That(bounds.min.y, Is.EqualTo(ground).Within(Tolerance), covering[0].name);
                            Assert.That(bounds.max.y, Is.GreaterThan(ground + DevelopmentWorldBuilder.StepHeight), covering[0].name);
                            var role = side == -outward ? "CurbBack" : Vector2.Dot(side, right) > 0f ? "CurbRight" : "CurbLeft";
                            Assert.That(covering[0].name, Is.EqualTo(groupName + role), name + ": the curb toward " + side);
                        }

                        // The ladder's top rises inside the square against the back curb.
                        var back = square.center - (outward * (UndergroundRoomHatch.Size * 0.5f));
                        var ladder = group.Cast<Transform>().Where(child => child.name.StartsWith(groupName + "Ladder", StringComparison.Ordinal)).ToArray();
                        Assert.That(ladder.Select(part => part.name), Does.Contain(groupName + "LadderRailRight").And.Contain(groupName + "LadderRailLeft"), name);
                        foreach (var part in ladder)
                        {
                            Assert.That(part.GetComponent<Collider>(), Is.Null, part.name);
                            var bounds = part.GetComponent<Renderer>().bounds;
                            var center = new Vector2(bounds.center.x, bounds.center.z);
                            Assert.That(Vector2.Dot(center - back, outward), Is.InRange(0f, 0.1f), part.name + " stands against the back curb");
                            Assert.That(Mathf.Abs(Vector2.Dot(center - square.center, right)), Is.LessThan(UndergroundRoomHatch.Size * 0.5f), part.name);
                            Assert.That(bounds.max.y, Is.LessThanOrEqualTo(ground + UndergroundRoomHatch.LadderHeight + Tolerance), part.name);
                        }

                        Assert.That(group.Find(groupName + "LadderRailRight").GetComponent<Renderer>().bounds.max.y, Is.EqualTo(ground + UndergroundRoomHatch.LadderHeight).Within(Tolerance), name);

                        // The opening, a ladder down, whose click area covers every piece.
                        Assert.That(room.Places.OpeningKind(transition, end), Is.EqualTo(TransitionOpeningKind.LadderDown), name);
                        var pieces = RendererBounds(group.GetComponentsInChildren<Renderer>(true));
                        var area = room.Places.OpeningArea(transition, end);
                        var clearance = DevelopmentWorld2Builder.OpeningAreaClearance;
                        Assert.That(area.min.x, Is.EqualTo(pieces.min.x).Within(Tolerance), name);
                        Assert.That(area.max.x, Is.EqualTo(pieces.max.x).Within(Tolerance), name);
                        Assert.That(area.min.z, Is.EqualTo(pieces.min.z).Within(Tolerance), name);
                        Assert.That(area.max.z, Is.EqualTo(pieces.max.z).Within(Tolerance), name);
                        Assert.That(area.min.y, Is.EqualTo(pieces.min.y - clearance).Within(Tolerance), name);
                        Assert.That(area.max.y, Is.EqualTo(pieces.max.y + clearance).Within(Tolerance), name);
                    }
                }
            });

            Assert.That(hatches, Is.GreaterThan(0), "no opening has a hatch on the surface");
        }

        // The side of the square, outward, that the arrival lies beyond: beyond it on exactly one
        // axis and within the square's width on the other.
        private static Vector2 OpenSide(Rect square, Vector2 arrival, string name)
        {
            var beyondX = arrival.x < square.xMin || arrival.x > square.xMax;
            var beyondZ = arrival.y < square.yMin || arrival.y > square.yMax;
            Assert.That(beyondX != beyondZ, Is.True, name + ": the arrival " + arrival + " lies beyond one side of the square " + square);
            if (beyondZ)
            {
                return arrival.y > square.yMax ? Vector2.up : Vector2.down;
            }

            return arrival.x > square.xMax ? Vector2.right : Vector2.left;
        }

        // The strip of the given width outside the square along its side toward the direction, x
        // and z in a rectangle.
        private static Rect Strip(Rect square, Vector2 side, float width)
        {
            if (side == Vector2.up)
            {
                return Rect.MinMaxRect(square.xMin, square.yMax, square.xMax, square.yMax + width);
            }

            if (side == Vector2.down)
            {
                return Rect.MinMaxRect(square.xMin, square.yMin - width, square.xMax, square.yMin);
            }

            return side == Vector2.right
                ? Rect.MinMaxRect(square.xMax, square.yMin, square.xMax + width, square.yMax)
                : Rect.MinMaxRect(square.xMin - width, square.yMin, square.xMin, square.yMax);
        }

        // Whether the bounds cover the rectangle of x and z.
        private static bool Covers(Bounds bounds, Rect rect)
        {
            return bounds.min.x <= rect.xMin + Tolerance && bounds.max.x >= rect.xMax - Tolerance
                && bounds.min.z <= rect.yMin + Tolerance && bounds.max.z >= rect.yMax - Tolerance;
        }

        // How far the bounds reach into the rectangle of x and z: the narrower side of their
        // overlap, 0 when they only touch.
        private static float OverlapDepth(Bounds bounds, Rect rect)
        {
            var width = Mathf.Min(bounds.max.x, rect.xMax) - Mathf.Max(bounds.min.x, rect.xMin);
            var depth = Mathf.Min(bounds.max.z, rect.yMax) - Mathf.Max(bounds.min.z, rect.yMin);
            return width > 0f && depth > 0f ? Mathf.Min(width, depth) : 0f;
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
        // renderer when the sphere of its range meets the renderer's bounds; the unlit black takes
        // no light.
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

                foreach (var renderer in room.Group.GetComponentsInChildren<Renderer>(true).Where(renderer => !UndergroundRoomBuilder.IsUnlit(renderer)))
                {
                    var bounds = renderer.bounds;
                    var reaching = lights.Count(light => bounds.SqrDistance(light.transform.position) <= light.range * light.range);
                    Assert.That(reaching, Is.LessThanOrEqualTo(DevelopmentWorld2Builder.MaximumLightsPerPiece), room.Name + " " + renderer.name);
                }
            });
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
                    foreach (var renderer in clone.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                        var vertices = mesh.vertices;
                        var normals = mesh.normals;
                        var uvs = mesh.uv;
                        for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
                        {
                            if (renderer.sharedMaterials[submesh] != faceMaterial)
                            {
                                continue;
                            }

                            foreach (var vertex in mesh.GetTriangles(submesh).Distinct())
                            {
                                var position = renderer.transform.TransformPoint(vertices[vertex]);
                                var normal = renderer.transform.TransformDirection(normals[vertex]);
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
            }
        }

        // The builder's measures of a Frame's and a Shaft's niche are those of every kit with them
        // that a map uses, read from the niche's floor and the lintel's colliders in the piece's
        // own frame, and a chasm's depth is where the kit's Curb ends below the floor.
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
            }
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
                var walls = new OneSidedWalls(scene.GetRootGameObjects()
                    .SelectMany(root => root.GetComponentsInChildren<OneSidedWall>(true))
                    .ToArray());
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

        private static Bounds RendererBounds(IEnumerable<Renderer> renderers)
        {
            var all = renderers.ToArray();
            Assert.That(all, Is.Not.Empty);
            var bounds = all[0].bounds;
            foreach (var renderer in all.Skip(1))
            {
                bounds.Encapsulate(renderer.bounds);
            }

            return bounds;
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

        // A room of a scene with its map, its layout, and its group: the one RoomCutaway on its
        // place's south-west corner at the World's ground height.
        private sealed class Room
        {
            public Room(Scene scene, WorldManifestDocument manifest, WorldPlacesAuthoring places, UndergroundRoomMap map)
            {
                Map = map;
                Places = places;
                Grid = map.CreateGrid();
                Layout = UndergroundRoomLayout.Create(map);
                Kit = UndergroundRoomBuilder.LoadKit(map.Kit);
                var place = manifest.places.Single(candidate => candidate.id == map.PlaceId).bounds;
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

            // The object of the layout's piece at the index.
            public Transform Clone(int index)
            {
                var clone = Group.Find(UndergroundRoomBuilder.PieceObjectName(Layout.Pieces[index], index));
                Assert.That(clone, Is.Not.Null, Name + " has no object for piece " + index + ", " + Layout.Pieces[index].Name);
                return clone;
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
