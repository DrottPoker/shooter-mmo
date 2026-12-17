using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.WorldData.Worlds;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class WorldBuilderCaveTests
    {
        private const string Id = "brush-test";
        private const string World = "development-world-2";
        private static readonly Vector2 Anchor = new Vector2(62, -138);

        private static CaveMapEdit Starter(bool hatch = false, int size = 32)
        {
            var manifest = DevelopmentWorldBuilder.LoadManifest(World);
            return Edit(CaveMapEdit.Create(manifest, Id, size, size, hatch, Anchor, UndergroundRoomDirection.North));
        }

        private static CaveMapEdit Edit(string json) => new CaveMapEdit(Id + ".json", json);

        [TestCase(true, 12)]
        [TestCase(false, 32)]
        [TestCase(true, 128)]
        public void StarterHasOneValidWayAndSpaceBetweenRooms(bool hatch, int size)
        {
            var edit = Starter(hatch, size);
            Assert.That(edit.Map.Validate(), Is.Empty);
            Assert.That(edit.RoundCorners, Is.True);
            Assert.That(edit.Map.Openings.Single().surface.entrance, Is.EqualTo(hatch ? "Hatch" : "Mouth"));
            Assert.That(edit.Grid.Columns, Is.EqualTo(size));
            Assert.That(edit.Grid.Rows, Is.EqualTo(size));
            var directory = UndergroundRoomBuilder.WorldDirectory(World);
            var result = CaveRoomBuild.Plan(directory, Id, null, edit.Text, out var plan);
            var manifest = JsonUtility.FromJson<WorldManifestDocument>(result.ManifestText);
            var room = manifest.places.Single(p => p.id == Id);
            Assert.That(room.bounds.maximumZ, Is.LessThanOrEqualTo(manifest.bounds.maximumZ));
            Assert.That(plan.Rooms.Count(r => r.PlaceId == Id), Is.EqualTo(1));
            StringAssert.Contains(Id, result.RoomListText);
            Assert.That(result.Removals, Is.Empty);
            foreach (var other in manifest.places.Where(p => p.kind == WorldPlaceKinds.Underground && p.id != Id))
            {
                Assert.That(UndergroundRoomSync.Distance(room.bounds, other.bounds),
                    Is.GreaterThanOrEqualTo(WorldPlaceRules.MinimumUndergroundSpacing));
            }

            Assert.That(File.Exists(CaveRoomBuild.MapPath(World, Id)), Is.False);
        }

        [Test]
        public void FirstRoomGrowsTheUndergroundBandWithoutMovingTheSurface()
        {
            const string empty = "development-world-1";
            var manifest = DevelopmentWorldBuilder.LoadManifest(empty);
            var text = CaveMapEdit.Create(manifest, Id, 20, 20, false, new Vector2(10, 10), UndergroundRoomDirection.North);
            var result = CaveRoomBuild.Plan(UndergroundRoomBuilder.WorldDirectory(empty), Id, null, text, out _);
            var after = JsonUtility.FromJson<WorldManifestDocument>(result.ManifestText);
            Assert.That(after.bounds.maximumZ, Is.GreaterThanOrEqualTo(manifest.undergroundStartZ + 40));
            Assert.That(after.places[0].bounds.maximumZ, Is.EqualTo(manifest.places[0].bounds.maximumZ));
            Assert.That(after.transitions.Length, Is.EqualTo(manifest.transitions.Length + 1));
            Assert.Throws<InvalidOperationException>(() => CaveMapEdit.FindOrigin(manifest, 300, 24));
        }

        [Test]
        public void EntranceCannotOverlapSpawn()
        {
            const string empty = "development-world-1";
            var manifest = DevelopmentWorldBuilder.LoadManifest(empty);
            var spawn = new Vector2(manifest.spawn.x, manifest.spawn.z);
            var text = CaveMapEdit.Create(manifest, Id, 20, 20, false, spawn, UndergroundRoomDirection.North);
            var error = Assert.Throws<InvalidOperationException>(() =>
                CaveRoomBuild.Plan(UndergroundRoomBuilder.WorldDirectory(empty), Id, null, text, out _));
            StringAssert.Contains("Spawn", error.Message);
        }

        [TestCase("A room")]
        [TestCase("../other")]
        [TestCase("nul")]
        [TestCase("room.json")]
        [TestCase("a--b")]
        public void RoomNamesStayInsideTheMapDirectory(string name)
        {
            Assert.Throws<ArgumentException>(() => CaveMapEdit.FileName(name));
        }

        [Test]
        public void PreviewAndPickingAgreeInEveryCornerAndOutsideTheMap()
        {
            foreach (var cell in new[] { Vector2Int.zero, new Vector2Int(37, 0), new Vector2Int(0, 18),
                new Vector2Int(37, 18), new Vector2Int(-1, 19) })
            {
                Assert.That(CavePreview.Cell(CavePreview.Center(cell, 19), 19), Is.EqualTo(cell));
            }
        }

        [Test]
        public void SparseDragConnectsEvenAtMinimumWidthAndFillRestoresRock()
        {
            var cells = new HashSet<Vector2Int>();
            CaveDraft.Extend(cells, new Vector2Int(9, 16), new Vector2Int(22, 3), 0);
            Assert.That(cells.Count, Is.EqualTo(27));
            var edit = Starter();
            var carved = Edit(edit.Paint(cells, false, 0));
            Assert.That(cells.All(p => carved.Mark(p) == '.'), Is.True);
            Assert.That(carved.Map.Validate(), Is.Empty);
            var filled = Edit(carved.Paint(cells, true, 0));
            Assert.That(cells.All(p => filled.Mark(p) == '#'), Is.True);
            Assert.That(filled.Map.Validate(), Is.Empty);
            Assert.That(filled.Text, Is.EqualTo(edit.Text));
        }

        [Test]
        public void BrushSkipsTheRimOpeningAndLanding()
        {
            var edit = Starter();
            var mouth = new Vector2Int(0, 16);
            var rock = new Vector2Int(31, 16);
            Assert.That(edit.CanPaint(rock, false), Is.False);
            Assert.That(edit.CanPaint(mouth, true), Is.False);
            Assert.That(edit.CanPaint(mouth + Vector2Int.right, true), Is.False);
            Assert.That(edit.CanPaint(mouth + Vector2Int.right * 2, true), Is.True);
            Assert.That(edit.Paint(new[] { rock, mouth, mouth + Vector2Int.right }, true, 0), Is.EqualTo(edit.Text));
        }

        [Test]
        public void OrganicCornersDoNotReplaceTheSourceMarksOrTheWaterLayer()
        {
            var path = CaveRoomBuild.MapPath(World, "meadow-rift");
            var edit = new CaveMapEdit(path, File.ReadAllText(path));
            var source = JsonUtility.FromJson<UndergroundRoomDocument>(edit.Text);
            var cells = Enumerable.Range(0, edit.Grid.Rows)
                .SelectMany(y => Enumerable.Range(0, edit.Grid.Columns).Select(x => new Vector2Int(x, y))).ToArray();
            Assert.That(cells.Any(edit.Grid.IsWater), Is.True);
            foreach (var p in cells.Where(p => edit.Grid.IsWater(p) || (edit.Mark(p) != '.' && edit.Mark(p) != '#')))
            {
                Assert.That(edit.CanPaint(p, true) || edit.CanPaint(p, false), Is.False);
            }

            var changed = JsonUtility.FromJson<UndergroundRoomDocument>(edit.Round(false));
            Assert.That(changed.roundCorners, Is.False);
            Assert.That(changed.rows, Is.EqualTo(source.rows));
            Assert.That(changed.water, Is.EqualTo(source.water));
            Assert.That(changed.levels, Is.EqualTo(source.levels));
            Assert.That(changed.atmosphere, Is.EqualTo(source.atmosphere));
        }

        [Test]
        public void ExtraHatchCanMoveWithoutChangingTheMouthOrCreatingAnotherTransition()
        {
            var edit = Starter();
            Assert.Throws<InvalidOperationException>(() =>
                edit.AddEntrance(Vector2Int.zero, true, Anchor, UndergroundRoomDirection.North));
            var added = Edit(edit.AddEntrance(new Vector2Int(9, 16), true, new Vector2(80, -138), UndergroundRoomDirection.East));
            var moved = Edit(added.MoveEntrance(1, new Vector2(80, -142), UndergroundRoomDirection.South));
            Assert.That(moved.Map.Validate(), Is.Empty);
            Assert.That(CaveRoomBuild.InteriorChanged(edit.Text, added.Text), Is.True);
            Assert.That(CaveRoomBuild.InteriorChanged(added.Text, moved.Text), Is.False);
            Assert.That(CaveRoomBuild.InteriorChanged(added.Text, moved.Round(false)), Is.True);
            Assert.That(moved.Map.Openings.Count, Is.EqualTo(2));
            Assert.That(moved.Map.Openings[0].surface.x, Is.EqualTo(Anchor.x));
            Assert.That(moved.Map.Openings[1].transition, Is.EqualTo(added.Map.Openings[1].transition));
            var result = CaveRoomBuild.Plan(UndergroundRoomBuilder.WorldDirectory(World), Id, null, moved.Text, out _);
            var manifest = JsonUtility.FromJson<WorldManifestDocument>(result.ManifestText);
            var hatch = manifest.transitions.Single(t => t.id == moved.Map.Openings[1].transition);
            Assert.That(hatch.ends.Single(e => e.placeId == "surface").arrival.z, Is.EqualTo(-144f));
        }

        [Test]
        public void StaleDraftAndNameCollisionsCannotOverwriteAnotherRoom()
        {
            var manifest = DevelopmentWorldBuilder.LoadManifest(World);
            Assert.Throws<InvalidOperationException>(() => CaveRoomBuild.CheckNewId(manifest, "meadow-rift"));
            Assert.Throws<InvalidOperationException>(() => CaveRoomBuild.CheckNewId(manifest, "meadowrift"));
            Assert.Throws<InvalidOperationException>(() =>
                CaveRoomBuild.Plan(UndergroundRoomBuilder.WorldDirectory(World), "meadow-rift", "stale", "unused", out _));
        }

        [Test]
        public void OneUndoStepRestoresTheWholeStrokeAndRedoReplaysIt()
        {
            var edit = Starter();
            var draft = CaveDraft.Create(edit.Text);
            try
            {
                var cells = new HashSet<Vector2Int>();
                CaveDraft.Extend(cells, new Vector2Int(6, 16), new Vector2Int(20, 16), 2);
                var painted = edit.Paint(cells, false, 0);
                Assert.That(painted, Is.Not.EqualTo(edit.Text));
                draft.Change(painted, "Test cave stroke");
                Undo.PerformUndo();
                Assert.That(draft.Text, Is.EqualTo(edit.Text));
                Undo.PerformRedo();
                Assert.That(draft.Text, Is.EqualTo(painted));
            }
            finally
            {
                Undo.ClearUndo(draft);
                Object.DestroyImmediate(draft);
            }
        }
    }
}
