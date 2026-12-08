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

        [Test]
        public void EveryMappedRoomHoldsTheLayoutsPiecesFromItsKit()
        {
            ForEveryRoom(room =>
            {
                var group = room.Group;
                Assert.That(group.parent.name, Is.EqualTo("Environment"), room.Name);
                Assert.That(group.rotation, Is.EqualTo(Quaternion.identity), room.Name);
                var kitPath = AssetDatabase.GetAssetPath(room.Kit);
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
                    Assert.That(meshes, Is.EqualTo(source.GetComponentsInChildren<MeshFilter>(true).Select(filter => filter.sharedMesh).ToArray()), clone.name);
                    foreach (var mesh in meshes)
                    {
                        Assert.That(AssetDatabase.GetAssetPath(mesh), Is.EqualTo(kitPath), clone.name);
                    }

                    if (IsStair(piece))
                    {
                        Assert.That(expected.Add(UndergroundRoomBuilder.DarkGroupName(piece, index)), Is.True);
                    }
                }

                // Besides the pieces and the dark of the stairs, the group holds only the floor's
                // meshes, the floor's colliders, and the black below raised walls.
                var built = new[] { "Floor_", "FloorBox_", "Foundation_" }.Select(part => group.name + part).ToArray();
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
        // layout's joins, and an outer wall's normal points away from the room's floor.
        [Test]
        public void EveryMappedRoomsCutawayHoldsEveryPieceThatItsKitCuts()
        {
            ForEveryRoom(room =>
            {
                var cutaway = room.Group.GetComponent<RoomCutaway>();
                Assert.That(cutaway.TryValidate(out var error), Is.True, room.Name + ": " + error);
                Assert.That(cutaway.Footprint, Is.EqualTo(room.Layout.Footprint), room.Name);
                var cut = Enumerable.Range(0, room.Layout.Pieces.Count).Where(index => room.KitPiece(index) != null).ToArray();
                Assert.That(cut, Is.Not.Empty, room.Name);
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
        // height, and nothing above it on a cell without a piece; the floor's meshes draw a quad of
        // the kit floor's material there, as static objects that cast no shadow.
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
                            var first = colliders.Select(collider => collider.Raycast(ray, out var hit, 10f) ? hit.point.y : float.NegativeInfinity).Max();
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

                Assert.That(triangles, Has.Count.EqualTo(flat * 2), room.Name + ": only flat cells have floor");
            });
        }

        // The volume of a stair's transition lies on the stair's two steps at its far end, two
        // highest of a stair up and two lowest of a stair down, and holds both their tops. The
        // stair names its opening with the pieces of the stair and its dark as the click area; a
        // stair up ends in three black one-sided panels on its top step, a stair down is closed by
        // five black collidable boxes below the floor's colliders. Its arrival stands on a free cell
        // of floor at the cell's height.
        [Test]
        public void EveryStairOfAMappedRoomHoldsItsVolumeOnItsStepsAndNamesItsOpening()
        {
            ForEveryRoom(room =>
            {
                var stairs = 0;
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
                    var pair = up ? steps.Skip(steps.Length - 2).ToArray() : steps.Take(2).ToArray();
                    var box = pair[0];
                    box.Encapsulate(pair[1]);
                    var volume = room.Places.Volume(transition, end);
                    Assert.That(volume.minimumX, Is.EqualTo(box.min.x).Within(0.01f), name);
                    Assert.That(volume.maximumX, Is.EqualTo(box.max.x).Within(0.01f), name);
                    Assert.That(volume.minimumZ, Is.EqualTo(box.min.z).Within(0.01f), name);
                    Assert.That(volume.maximumZ, Is.EqualTo(box.max.z).Within(0.01f), name);
                    Assert.That(volume.minimumY, Is.LessThanOrEqualTo(pair[0].max.y + 0.01f), name);
                    Assert.That(volume.maximumY, Is.GreaterThanOrEqualTo(pair[1].max.y - 0.01f), name);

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

                    var arrival = ends[end].arrival;
                    var local = room.Group.InverseTransformPoint(new Vector3(arrival.x, arrival.y, arrival.z));
                    var cell = new Vector2Int(
                        Mathf.FloorToInt(local.x / UndergroundRoomMap.CellSize),
                        room.Grid.Rows - 1 - Mathf.FloorToInt(local.z / UndergroundRoomMap.CellSize));
                    Assert.That(room.Grid.Kind(cell), Is.EqualTo(UndergroundRoomCellKind.Floor), name + ": the arrival's cell");
                    Assert.That(local.y, Is.EqualTo(UndergroundRoomLayout.Height(room.Grid.Level(cell))).Within(0.01f), name + ": the arrival's height");
                }

                Assert.That(stairs, Is.GreaterThan(0), room.Name);
            });
        }

        // Every light of a room is its kit's, a realtime point light without shadows or a cookie,
        // and at most MaximumLightsPerPiece of them reach any renderer of the room, so the player's
        // own light is the fourth of URP's four lights per object. A light reaches a renderer when
        // the sphere of its range meets the renderer's bounds.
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

                foreach (var renderer in room.Group.GetComponentsInChildren<Renderer>(true))
                {
                    var bounds = renderer.bounds;
                    var reaching = lights.Count(light => bounds.SqrDistance(light.transform.position) <= light.range * light.range);
                    Assert.That(reaching, Is.LessThanOrEqualTo(DevelopmentWorld2Builder.MaximumLightsPerPiece), room.Name + " " + renderer.name);
                }
            });
        }

        // Along every run of wall the stone runs on from piece to piece: where the faces toward
        // the room of two walls or partitions meet, their texture coordinates agree modulo one.
        // The kit's base stone, which the base and the coping are made of, is left out: its tile
        // does not fit a piece's length, so it breaks at every other seam.
        [Test]
        public void TheStoneOfEveryMappedRoomsWallsRunsOnFromPieceToPiece()
        {
            ForEveryRoom(room =>
            {
                var baseMaterial = room.Kit.transform.Find(UndergroundRoomBuilder.WallPiece + "/" + UndergroundRoomBuilder.WallPiece + UndergroundRoomBuilder.BaseSuffix)
                    .GetComponent<MeshRenderer>().sharedMaterial;
                var centers = room.FloorCenters().Select(center => room.Group.TransformPoint(new Vector3(center.x, 0f, center.y))).ToArray();
                var edges = new Dictionary<(Vector3Int Position, Vector3Int Normal), List<(int Piece, Vector2 Uv)>>();
                for (var index = 0; index < room.Layout.Pieces.Count; index++)
                {
                    var kind = room.Layout.Pieces[index].Kind;
                    if (kind != UndergroundRoomPieceKind.Wall && kind != UndergroundRoomPieceKind.Partition)
                    {
                        continue;
                    }

                    foreach (var renderer in room.Clone(index).GetComponentsInChildren<MeshRenderer>(true))
                    {
                        var mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                        var vertices = mesh.vertices;
                        var normals = mesh.normals;
                        var uvs = mesh.uv;
                        for (var submesh = 0; submesh < mesh.subMeshCount; submesh++)
                        {
                            if (renderer.sharedMaterials[submesh] == baseMaterial)
                            {
                                continue;
                            }

                            foreach (var vertex in mesh.GetTriangles(submesh).Distinct())
                            {
                                var position = renderer.transform.TransformPoint(vertices[vertex]);
                                var normal = renderer.transform.TransformDirection(normals[vertex]);
                                var nearest = centers.OrderBy(center => (center - position).sqrMagnitude).First();
                                if (Mathf.Abs(normal.y) > 0.01f || Vector3.Dot(normal, nearest - position) <= 0f)
                                {
                                    continue;
                                }

                                var key = (Vector3Int.RoundToInt(position * 1000f), Vector3Int.RoundToInt(normal));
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

        // The builder's measures of a StairUp and a StairDown are those of every kit a map uses,
        // read from the kit's step, cheek, and curb colliders in the piece's own frame.
        [Test]
        public void TheBuildersStairMeasuresAreTheKits()
        {
            var kits = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (_, file) in MapFiles())
            {
                kits.Add(UndergroundRoomMap.Load(file).Kit);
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

            // The centers of the floor's cells in room space, x east and y for z north.
            public IEnumerable<Vector2> FloorCenters()
            {
                var half = UndergroundRoomMap.CellSize * 0.5f;
                return Layout.Floor.Select(cell => UndergroundRoomLayout.CellCorner(cell.Cell, Grid.Rows) + new Vector2(half, half));
            }
        }
    }
}
