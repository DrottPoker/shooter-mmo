using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mmorpg.Client.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.EditMode
{
    public sealed class WorldBuilderCaveBrushTests
    {
        private const string World = "development-world-2";
        private const string Id = "brush-cavern";
        private static readonly Vector2Int Center = new Vector2Int(14, 16);

        private static CaveMapEdit Read(string text) => new CaveMapEdit(Id + ".json", text);

        private static CaveMapEdit Chamber(int size = 32)
        {
            var room = Read(CaveMapEdit.Create(DevelopmentWorldBuilder.LoadManifest(World), Id, size, size, false,
                new Vector2(62, -138), UndergroundRoomDirection.North));
            return Read(room.Paint(Rectangle(2, 6, size - 4, size - 6), CaveBrush.Carve, 0));
        }

        private static IEnumerable<Vector2Int> Rectangle(int x, int y, int endX, int endY)
        {
            for (var row = y; row <= endY; row++)
            {
                for (var column = x; column <= endX; column++)
                {
                    yield return new Vector2Int(column, row);
                }
            }
        }

        private static CaveMapEdit Paint(CaveMapEdit room, CaveBrush brush, IEnumerable<Vector2Int> stroke, int level = 0)
        {
            var after = Read(room.Paint(stroke, brush, level));
            Assert.That(after.Text, Is.Not.EqualTo(room.Text), brush.ToString());
            Assert.That(after.Map.ValidateGrid(after.Grid), Is.Empty, brush.ToString());
            Assert.That(after.Map.Validate(), Is.Empty, brush.ToString());
            return after;
        }

        // A stroke that sinks the floor all around leaves a trap until a ramp leads out of it.
        private static CaveMapEdit Sink(CaveMapEdit room, CaveBrush brush, IEnumerable<Vector2Int> stroke, int level = 0)
        {
            var after = Read(room.Paint(stroke, brush, level));
            Assert.That(after.Text, Is.Not.EqualTo(room.Text), brush.ToString());
            Assert.That(after.Map.ValidateGrid(after.Grid), Is.EqualTo(after.Map.Validate()), brush.ToString());
            Assert.That(after.Map.Validate().Single(), Does.Contain("traps a walker"), brush.ToString());
            return after;
        }

        [Test]
        public void EverySignedCaveLevelRoundTripsAndStopsAtTheLimits()
        {
            for (var i = UndergroundRoomMap.LowestCaveLevel; i <= UndergroundRoomMap.HighestLevel; i++)
            {
                Assert.That(UndergroundRoomMap.ParseLevel(UndergroundRoomMap.LevelMark(i)), Is.EqualTo(i));
            }

            var room = Chamber();
            foreach (var level in new[] { UndergroundRoomMap.LowestCaveLevel, UndergroundRoomMap.HighestLevel })
            {
                var center = new[] { Center };
                var changed = level > 0 ? Paint(room, CaveBrush.Level, center, level) : Sink(room, CaveBrush.Level, center, level);
                var blocked = level > 0 ? CaveBrush.Raise : CaveBrush.Lower;
                Assert.That(changed.Paint(new[] { Center }, blocked, level), Is.EqualTo(changed.Text));
            }

            Assert.Throws<ArgumentOutOfRangeException>(() => UndergroundRoomMap.LevelMark(-27));
            Assert.That(UndergroundRoomMap.ParseLevel('?'), Is.LessThan(UndergroundRoomMap.LowestCaveLevel));
        }

        [Test]
        public void StrokeChangesHeightOnceAndLevelCopiesTheStartingFloor()
        {
            var cells = new HashSet<Vector2Int>();
            CaveDraft.Extend(cells, Center, Center + Vector2Int.right * 5, 2);
            CaveDraft.Extend(cells, Center + Vector2Int.right * 5, Center, 2);
            var raised = Paint(Chamber(), CaveBrush.Raise, cells);
            Assert.That(cells.All(p => raised.Grid.Level(p) == 1), Is.True);
            var flat = Paint(raised, CaveBrush.Level, cells, raised.Sample(new Vector2Int(4, 16), CaveBrush.Level));
            var lower = Sink(flat, CaveBrush.Lower, cells);
            Assert.That(cells.All(p => lower.Grid.Level(p) == -1), Is.True);
            var ramp = new Vector2Int(cells.Min(p => p.x), Center.y);
            var open = Paint(lower, CaveBrush.Ramp, new[] { ramp });
            Assert.That(open.Mark(ramp), Is.EqualTo('w'));
            Assert.That(UndergroundRoomLayout.Create(open.Map).Ledges, Is.Not.Empty);
            Assert.That(lower.Grid.Level(new Vector2Int(1, 16)), Is.Zero);
        }

        [TestCase(1)]
        [TestCase(2)]
        public void RampFacesUphillAndCanBeFlattened(int rise)
        {
            var room = Paint(Chamber(), CaveBrush.Level, Rectangle(15, 13, 19, 19), rise);
            var ramp = Paint(room, CaveBrush.Ramp, Rectangle(13, 15, 15, 17));
            Assert.That(ramp.Mark(Center), Is.EqualTo('e'));
            Assert.That(ramp.Mark(Center + Vector2Int.up), Is.EqualTo('e'));
            Assert.That(ramp.Mark(Center + Vector2Int.right), Is.EqualTo('.'));
            Assert.That(ramp.Grid.Rise(Center), Is.EqualTo(rise));
            var flattened = Paint(ramp, CaveBrush.Level, Rectangle(14, 15, 14, 17));
            Assert.That(flattened.Text, Is.EqualTo(room.Text));
        }

        [Test]
        public void ChasmBuildsCurbsAndRestoresTheRaisedFloor()
        {
            var room = Paint(Chamber(), CaveBrush.Raise, Rectangle(8, 10, 20, 20));
            var area = Rectangle(11, 12, 16, 18).ToArray();
            var cut = Paint(room, CaveBrush.Chasm, area);
            var layout = UndergroundRoomLayout.Create(cut.Map);
            Assert.That(layout.Chasms.Count, Is.EqualTo(area.Length));
            Assert.That(layout.Pieces.Any(piece => piece.Name == "Curb"), Is.True);
            Assert.That(cut.Paint(area, CaveBrush.Water, 1), Is.EqualTo(cut.Text));
            Assert.That(Paint(cut, CaveBrush.Restore, area).Text, Is.EqualTo(room.Text));
        }

        [Test]
        public void PondOnStarterFloorCreatesABeachAndDrainsCleanly()
        {
            var room = Read(CaveMapEdit.Create(DevelopmentWorldBuilder.LoadManifest(World), Id, 32, 32, false,
                new Vector2(62, -138), UndergroundRoomDirection.North));
            var stroke = new HashSet<Vector2Int>();
            var point = new Vector2Int(5, 16);
            CaveDraft.Extend(stroke, point, point, 1);
            var pond = Paint(room, CaveBrush.Water, stroke);
            Assert.That(pond.Grid.Level(point), Is.EqualTo(-2));
            Assert.That(pond.Grid.WaterBodies.Single().Surface, Is.EqualTo(-0.35f).Within(0.001f));
            Assert.That(stroke.Count(pond.Grid.IsRamp), Is.EqualTo(1));
            Assert.That(UndergroundRoomLayout.Create(pond.Map).Water.Surfaces.Count, Is.EqualTo(1));
            var dry = Paint(pond, CaveBrush.Drain, stroke);
            Assert.That(dry.Grid.WaterBodies, Is.Empty);
            Assert.That(stroke.All(p => dry.Grid.Level(p) == 0 && dry.Mark(p) == '.'), Is.True);
        }

        [Test]
        public void SplitAndJoinReuseTheOriginalWaterIdAndPreserveUnrelatedPonds()
        {
            var area = Rectangle(7, 12, 19, 16);
            var original = Paint(Chamber(), CaveBrush.Water, area);
            var withSecond = Paint(original, CaveBrush.Water, Rectangle(21, 21, 24, 23));
            var gap = Rectangle(14, 12, 14, 16);
            var split = Paint(withSecond, CaveBrush.Drain, gap);
            Assert.That(split.Grid.WaterBodies.Count, Is.EqualTo(3));
            var joined = Paint(split, CaveBrush.Water, gap);
            Assert.That(joined.Grid.WaterBodies.Select(b => b.Id), Is.EqualTo(withSecond.Grid.WaterBodies.Select(b => b.Id)));
            Assert.That(joined.Grid.IsWater(new Vector2Int(23, 22)), Is.True);
            Assert.That(joined.Sample(Center, CaveBrush.Water), Is.Zero);
        }

        [Test]
        public void AnIsolatedClickGetsAnExitAndExtensionKeepsItsBank()
        {
            var room = Paint(Chamber(), CaveBrush.Level, Rectangle(7, 9, 20, 22), 5);
            var pond = Paint(room, CaveBrush.Water, new[] { Center }, 5);
            var expanded = Paint(pond, CaveBrush.Water, Rectangle(12, 14, 17, 18), pond.Sample(Center, CaveBrush.Water));
            Assert.That(expanded.Grid.WaterBodies.Single().Id, Is.EqualTo(pond.Grid.WaterBodies.Single().Id));
            Assert.That(expanded.Grid.Level(Center), Is.EqualTo(3));
            Assert.That(expanded.Grid.WaterBodies.Single().Surface, Is.EqualTo(2.15f).Within(0.001f));
            var drained = Paint(pond, CaveBrush.Drain, new[] { Center });
            Assert.That(drained.Grid.WaterBodies, Is.Empty);
            Assert.That(drained.Grid.Level(Center), Is.EqualTo(5));
        }

        [Test]
        public void AuthoredWaterBridgesAndEntryCellsStayProtected()
        {
            var path = CaveRoomBuild.MapPath(World, "meadow-rift");
            var room = new CaveMapEdit(path, File.ReadAllText(path));
            var protectedCells = Rectangle(0, 0, room.Grid.Columns - 1, room.Grid.Rows - 1)
                .Where(p => room.Grid.IsWater(p) || room.Grid.Kind(p) == UndergroundRoomCellKind.Bridge).ToList();
            Assert.That(protectedCells, Is.Not.Empty);
            foreach (var opening in room.Grid.Openings)
            {
                protectedCells.Add(opening.First);
                protectedCells.AddRange(UndergroundRoomDirections.All.Select(d => opening.First + UndergroundRoomDirections.Step(d)));
            }

            foreach (CaveBrush brush in Enum.GetValues(typeof(CaveBrush)))
            {
                Assert.That(room.Paint(protectedCells, brush, 0), Is.EqualTo(room.Text), brush.ToString());
            }
        }

        [Test]
        public void ChasmAcrossTheOnlyPassageFailsValidationUntilRestored()
        {
            var wide = Chamber();
            var linked = Read(wide.AddEntrance(DevelopmentWorldBuilder.LoadManifest(World), new Vector2Int(29, 16), true,
                new Vector2(80, -142), UndergroundRoomDirection.North));
            Assert.That(linked.Map.Validate(), Is.Empty);
            var line = Rectangle(14, 6, 14, 26).ToArray();
            var cut = Read(linked.Paint(line, CaveBrush.Chasm, 0));
            Assert.That(cut.Map.Validate(), Is.Not.Empty);
            Assert.That(cut.Map.ValidateGrid(cut.Grid), Is.EqualTo(cut.Map.Validate()));
            Assert.That(Paint(cut, CaveBrush.Restore, line).Text, Is.EqualTo(linked.Text));
        }

        [Test]
        public void PondGrowthRespectsExistingWaterNamesAndWalls()
        {
            var room = Paint(Chamber(), CaveBrush.Water, Rectangle(10, 12, 14, 16));
            var custom = Read(room.Text.Replace("pond-1", "pond-spring"));
            Assert.That(custom.Paint(new[] { Center }, CaveBrush.Drain, 0), Is.EqualTo(custom.Text));
            var next = Paint(custom, CaveBrush.Water, Rectangle(19, 13, 22, 16));
            Assert.That(next.Grid.WaterBodies.Select(b => b.Id), Is.EquivalentTo(new[] { "pond-spring", "pond-1" }));
            Assert.That(next.Grid.WaterBodies.Select(b => b.Mark).Distinct().Count(), Is.EqualTo(2));
            Assert.That(next.Paint(new[] { Center }, CaveBrush.Lower, 0), Is.EqualTo(next.Text));
        }

        [Test]
        public void LargeRoomStrokeIsOneUndoAndUsesOnlyTheDraft()
        {
            var room = Chamber(128);
            var cells = new HashSet<Vector2Int>();
            var visited = 0;
            CaveDraft.Extend(cells, new Vector2Int(15, 15), new Vector2Int(110, 110), 5, _ => visited++);
            Assert.That(visited, Is.EqualTo(cells.Count));
            var draft = CaveDraft.Create(room.Text);
            try
            {
                var pond = Paint(room, CaveBrush.Water, cells);
                draft.Change(pond.Text, "Water stroke");
                Undo.PerformUndo();
                Assert.That(draft.Text, Is.EqualTo(room.Text));
                Undo.PerformRedo();
                Assert.That(draft.Text, Is.EqualTo(pond.Text));
                Assert.That(pond.Grid.WaterBodies.Count, Is.EqualTo(1));
                Assert.That(File.Exists(CaveRoomBuild.MapPath(World, Id)), Is.False);
            }
            finally
            {
                Undo.ClearUndo(draft);
                Object.DestroyImmediate(draft);
            }
        }
    }
}
