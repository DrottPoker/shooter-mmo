using System;
using System.Collections.Generic;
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

        public static UndergroundRoomDocument Document(string[] rows, params UndergroundRoomOpeningDocument[] openings)
        {
            return new UndergroundRoomDocument
            {
                formatVersion = UndergroundRoomMap.FormatVersion,
                kit = "Masonry",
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
