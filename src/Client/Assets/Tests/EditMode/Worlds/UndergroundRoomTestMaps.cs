using System;
using System.Collections.Generic;
using System.IO;
using Mmorpg.Client.Editor;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // Small room maps built in code for the tests of the map and its layout.
    internal static class UndergroundRoomTestMaps
    {
        public const string FilePath = "rooms/test-room.json";
        public const string PlaceId = "test-room";
        public const string Transition = "test-entry";
        public const string DownTransition = "test-down";

        // Six by six cells: a room of four by three cells with a StairUp in the north wall.
        public static string[] Rows()
        {
            return new[]
            {
                "#A####",
                "#A####",
                "#....#",
                "#....#",
                "#....#",
                "######"
            };
        }

        // The world x and z of a test room's south-west corner, in the underground area.
        public static readonly Vector2 Origin = new Vector2(0f, 1000f);

        public static UndergroundRoomDocument Document(string[] rows, params UndergroundRoomOpeningDocument[] openings)
        {
            return new UndergroundRoomDocument
            {
                formatVersion = UndergroundRoomMap.FormatVersion,
                kit = "Masonry",
                origin = new UndergroundRoomPointDocument { x = Origin.x, z = Origin.y },
                rows = rows,
                openings = openings
            };
        }

        // The rows with a StairUp 'A' that leads north.
        public static UndergroundRoomDocument WithStairUp(params string[] rows)
        {
            return Document(rows, StairUp());
        }

        public static UndergroundRoomOpeningDocument StairUp(string mark = "A", string toward = "north")
        {
            return new UndergroundRoomOpeningDocument
            {
                mark = mark,
                piece = UndergroundRoomMap.StairUpPiece,
                toward = toward,
                transition = Transition
            };
        }

        public static UndergroundRoomOpeningDocument StairDown(string mark = "D", string toward = "south")
        {
            return new UndergroundRoomOpeningDocument
            {
                mark = mark,
                piece = UndergroundRoomMap.StairDownPiece,
                toward = toward,
                transition = DownTransition
            };
        }

        public static UndergroundRoomOpeningDocument Frame(string mark = "F", string toward = "west")
        {
            return new UndergroundRoomOpeningDocument
            {
                mark = mark,
                piece = UndergroundRoomMap.FramePiece,
                toward = toward,
                transition = Transition
            };
        }

        public static UndergroundRoomOpeningDocument Shaft(string mark = "L", string toward = "south")
        {
            return new UndergroundRoomOpeningDocument
            {
                mark = mark,
                piece = UndergroundRoomMap.ShaftPiece,
                toward = toward,
                transition = DownTransition
            };
        }

        // An entrance of the library on the surface, at an anchor in the surface place of the
        // planner's tests.
        public static UndergroundRoomSurfaceDocument Surface(string entrance, float x = 20f, float z = 20f, string facing = "north")
        {
            return new UndergroundRoomSurfaceDocument { entrance = entrance, x = x, z = z, facing = facing };
        }

        // A drop 'P' facing south, into which a Pit on the surface leads.
        public static UndergroundRoomDropDocument Drop(string mark = "P", string transition = "test-pit")
        {
            return new UndergroundRoomDropDocument { mark = mark, facing = "south", transition = transition, surface = Surface("Pit", 40f) };
        }

        // A map of the Cave kit with the given levels.
        public static UndergroundRoomDocument CaveDocument(string[] rows, string[] levels, params UndergroundRoomOpeningDocument[] openings)
        {
            var document = Document(rows, openings);
            document.kit = UndergroundRoomKit.Cave.Name;
            document.levels = levels ?? Array.Empty<string>();
            return document;
        }

        // Ten by nine cells of the Cave kit, all of it at level 1 but the south room: a Frame 'F'
        // that opens west at column 1, row 2, half cells at columns 1 and 6 of row 1, a chasm across
        // row 4 with a bridge at column 4, a ramp at column 4, row 6 that rises north from the south
        // room at level 0, and a Shaft 'L' at column 4, row 8 that opens to that room.
        public static UndergroundRoomDocument CaveRoom()
        {
            return CaveDocument(
                new[]
                {
                    "##########",
                    "#/....\\###",
                    "F......###",
                    "#......###",
                    "###~|~####",
                    "###...####",
                    "####n#####",
                    "###...####",
                    "####L#####"
                },
                new[]
                {
                    "0000000000",
                    "0111111000",
                    "0111111000",
                    "0111111000",
                    "0001110000",
                    "0001110000",
                    "0000000000",
                    "0000000000",
                    "0000000000"
                },
                Frame(),
                Shaft());
        }

        // The Cave room of the test maps with its Frame 'F' and Shaft 'L' as given, and a drop on
        // the floor at column 4, row 5, south of the bridge, when one is given.
        public static UndergroundRoomDocument CaveRoomWith(
            UndergroundRoomOpeningDocument frame = null,
            UndergroundRoomOpeningDocument shaft = null,
            UndergroundRoomDropDocument drop = null)
        {
            var document = CaveRoom();
            document.openings = new[] { frame ?? Frame(), shaft ?? Shaft() };
            if (drop != null)
            {
                SetCell(document.rows, 4, 5, drop.mark[0]);
                document.drops = new[] { drop };
            }

            return document;
        }

        // Replaces one character of a map's layer.
        public static void SetCell(string[] lines, int column, int row, char character)
        {
            lines[row] = lines[row].Substring(0, column) + character + lines[row].Substring(column + 1);
        }

        public static UndergroundRoomPieceDocument Piece(string mark, string piece, int turnDegrees = 0, float east = 0f, float north = 0f)
        {
            return new UndergroundRoomPieceDocument
            {
                mark = mark,
                piece = piece,
                turnDegrees = turnDegrees,
                east = east,
                north = north
            };
        }

        public static UndergroundRoomMap Map(UndergroundRoomDocument document)
        {
            return new UndergroundRoomMap(FilePath, document);
        }

        public static UndergroundRoomLayout Layout(UndergroundRoomDocument document)
        {
            return UndergroundRoomLayout.Create(Map(document));
        }

        // A map read from the text, as a file of the content is.
        public static UndergroundRoomMap LoadText(string text)
        {
            var path = Path.Combine(Path.GetTempPath(), "room-map-" + Guid.NewGuid().ToString("N"), PlaceId + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            try
            {
                File.WriteAllText(path, text);
                return UndergroundRoomMap.Load(path);
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(path), true);
            }
        }

        public static void AssertValid(UndergroundRoomMap map)
        {
            var errors = map.Validate();
            Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors));
        }

        // The map has exactly one error, which names the file and holds every fragment.
        public static void AssertError(UndergroundRoomMap map, params string[] fragments)
        {
            AssertError(map.Validate(), fragments);
        }

        public static void AssertError(IReadOnlyList<string> errors, params string[] fragments)
        {
            Assert.That(errors, Has.Count.EqualTo(1), string.Join(Environment.NewLine, errors));
            Assert.That(errors[0], Does.StartWith(FilePath + ": "));
            foreach (var fragment in fragments)
            {
                Assert.That(errors[0], Does.Contain(fragment));
            }
        }

        // One of the map's errors holds every fragment; for a map that breaks two rules at once.
        public static void AssertHasError(UndergroundRoomMap map, params string[] fragments)
        {
            var errors = map.Validate();
            foreach (var error in errors)
            {
                if (Array.TrueForAll(fragments, fragment => error.Contains(fragment)))
                {
                    return;
                }
            }

            Assert.Fail("No error holds " + string.Join(" and ", fragments) + ":" + Environment.NewLine + string.Join(Environment.NewLine, errors));
        }

        // Whether a point in plan lies in one of the triangles.
        public static bool Covers(Vector2[] triangles, Vector2 point)
        {
            for (var index = 0; index + 2 < triangles.Length; index += 3)
            {
                var a = triangles[index];
                var b = triangles[index + 1];
                var c = triangles[index + 2];
                var first = Cross(b - a, point - a);
                var second = Cross(c - b, point - b);
                var third = Cross(a - c, point - c);
                if (first >= 0f && second >= 0f && third >= 0f || first <= 0f && second <= 0f && third <= 0f)
                {
                    return true;
                }
            }

            return false;
        }

        private static float Cross(Vector2 first, Vector2 second)
        {
            return first.x * second.y - first.y * second.x;
        }
    }
}
