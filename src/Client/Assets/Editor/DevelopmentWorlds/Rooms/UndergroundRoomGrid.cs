using System;
using System.Collections.Generic;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The four ways on a room's map. North is toward row 0, east toward the last column.
    internal enum UndergroundRoomDirection
    {
        North,
        East,
        South,
        West
    }

    internal enum UndergroundRoomCellKind
    {
        Rock,
        Floor,
        Stair,
        Prop,
        StairUp,
        StairDown
    }

    // What lies on the edge between two cells.
    internal enum UndergroundRoomEdgeMark
    {
        None,
        Partition,
        Gateway
    }

    internal static class UndergroundRoomDirections
    {
        public static readonly UndergroundRoomDirection[] All =
        {
            UndergroundRoomDirection.North,
            UndergroundRoomDirection.East,
            UndergroundRoomDirection.South,
            UndergroundRoomDirection.West
        };

        private static readonly string[] Names = { "north", "east", "south", "west" };

        // The step on the map, in columns and rows.
        public static Vector2Int Step(UndergroundRoomDirection direction)
        {
            switch (direction)
            {
                case UndergroundRoomDirection.North:
                    return new Vector2Int(0, -1);
                case UndergroundRoomDirection.East:
                    return new Vector2Int(1, 0);
                case UndergroundRoomDirection.South:
                    return new Vector2Int(0, 1);
                default:
                    return new Vector2Int(-1, 0);
            }
        }

        // The unit step in room space, x east and y for z north.
        public static Vector2 Plan(UndergroundRoomDirection direction)
        {
            var step = Step(direction);
            return new Vector2(step.x, -step.y);
        }

        public static UndergroundRoomDirection Opposite(UndergroundRoomDirection direction)
        {
            return (UndergroundRoomDirection)(((int)direction + 2) % 4);
        }

        // The yaw that turns a piece's local +Z this way.
        public static int Yaw(UndergroundRoomDirection direction)
        {
            return (int)direction * 90;
        }

        public static string Name(UndergroundRoomDirection direction)
        {
            return Names[(int)direction];
        }

        public static bool TryParse(string name, out UndergroundRoomDirection direction)
        {
            for (var index = 0; index < Names.Length; index++)
            {
                if (string.Equals(name, Names[index], StringComparison.Ordinal))
                {
                    direction = (UndergroundRoomDirection)index;
                    return true;
                }
            }

            direction = UndergroundRoomDirection.North;
            return false;
        }

        // The direction of a stair cell's character, n, e, s, or w.
        public static bool TryParseStair(char character, out UndergroundRoomDirection direction)
        {
            for (var index = 0; index < Names.Length; index++)
            {
                if (character == Names[index][0])
                {
                    direction = (UndergroundRoomDirection)index;
                    return true;
                }
            }

            direction = UndergroundRoomDirection.North;
            return false;
        }
    }

    // An opening of a valid map: its two cells, First the one at its entry edge, and the entry cell
    // across that edge.
    internal sealed class UndergroundRoomOpening
    {
        public UndergroundRoomOpening(
            string mark,
            bool stairUp,
            UndergroundRoomDirection toward,
            string transitionId,
            Vector2Int first)
        {
            Mark = mark;
            StairUp = stairUp;
            Toward = toward;
            TransitionId = transitionId;
            First = first;
        }

        public string Mark { get; }

        // A StairUp, or else a StairDown.
        public bool StairUp { get; }

        public UndergroundRoomDirection Toward { get; }

        public string TransitionId { get; }

        public Vector2Int First { get; }

        public Vector2Int Second
        {
            get { return First + UndergroundRoomDirections.Step(Toward); }
        }

        public Vector2Int Entry
        {
            get { return First - UndergroundRoomDirections.Step(Toward); }
        }

        public bool Holds(Vector2Int cell)
        {
            return cell == First || cell == Second;
        }
    }

    // The cells of a map whose file has the right shape, characters, and marks, as
    // UndergroundRoomMap.Validate checks them first. A cell outside the map is rock.
    internal sealed class UndergroundRoomGrid
    {
        private readonly UndergroundRoomCellKind[,] kinds;
        private readonly int[,] levels;
        private readonly UndergroundRoomDirection[,] stairs;

        // The index of a prop's entry in the document's pieces, or of an opening in Openings.
        private readonly int[,] declarations;
        private readonly UndergroundRoomEdgeMark[,] westMarks;
        private readonly UndergroundRoomEdgeMark[,] southMarks;

        public UndergroundRoomGrid(
            UndergroundRoomCellKind[,] kinds,
            int[,] levels,
            UndergroundRoomDirection[,] stairs,
            int[,] declarations,
            UndergroundRoomEdgeMark[,] westMarks,
            UndergroundRoomEdgeMark[,] southMarks,
            IReadOnlyList<UndergroundRoomOpening> openings)
        {
            this.kinds = kinds;
            this.levels = levels;
            this.stairs = stairs;
            this.declarations = declarations;
            this.westMarks = westMarks;
            this.southMarks = southMarks;
            Openings = openings;
        }

        public int Columns
        {
            get { return kinds.GetLength(0); }
        }

        public int Rows
        {
            get { return kinds.GetLength(1); }
        }

        public IReadOnlyList<UndergroundRoomOpening> Openings { get; }

        public bool Contains(Vector2Int cell)
        {
            return cell.x >= 0 && cell.x < Columns && cell.y >= 0 && cell.y < Rows;
        }

        public UndergroundRoomCellKind Kind(Vector2Int cell)
        {
            return Contains(cell) ? kinds[cell.x, cell.y] : UndergroundRoomCellKind.Rock;
        }

        // Rock, a cell of a StairUp, or outside the map.
        public bool IsSolid(Vector2Int cell)
        {
            var kind = Kind(cell);
            return kind == UndergroundRoomCellKind.Rock || kind == UndergroundRoomCellKind.StairUp;
        }

        public bool IsOpen(Vector2Int cell)
        {
            return !IsSolid(cell);
        }

        // A cell of floor, with or without a piece on it.
        public bool IsFlat(Vector2Int cell)
        {
            var kind = Kind(cell);
            return kind == UndergroundRoomCellKind.Floor || kind == UndergroundRoomCellKind.Prop;
        }

        // The cell's level; a stair cell's low end.
        public int Level(Vector2Int cell)
        {
            return Contains(cell) ? levels[cell.x, cell.y] : 0;
        }

        public UndergroundRoomDirection StairDirection(Vector2Int cell)
        {
            return stairs[cell.x, cell.y];
        }

        // The index of the cell's entry in the document's pieces.
        public int PieceDeclaration(Vector2Int cell)
        {
            return declarations[cell.x, cell.y];
        }

        // The opening that the cell is one of the two cells of, or null.
        public UndergroundRoomOpening Opening(Vector2Int cell)
        {
            var kind = Kind(cell);
            return kind == UndergroundRoomCellKind.StairUp || kind == UndergroundRoomCellKind.StairDown
                ? Openings[declarations[cell.x, cell.y]]
                : null;
        }

        // Whether the stair cell's low end or high end is the neighbor.
        public bool IsStairEnd(Vector2Int stair, Vector2Int neighbor)
        {
            var step = UndergroundRoomDirections.Step(StairDirection(stair));
            return neighbor == stair - step || neighbor == stair + step;
        }

        public UndergroundRoomEdgeMark WestMark(Vector2Int cell)
        {
            return Contains(cell) ? westMarks[cell.x, cell.y] : UndergroundRoomEdgeMark.None;
        }

        public UndergroundRoomEdgeMark SouthMark(Vector2Int cell)
        {
            return Contains(cell) ? southMarks[cell.x, cell.y] : UndergroundRoomEdgeMark.None;
        }

        // What lies on the edge between the cell and its neighbor in the direction.
        public UndergroundRoomEdgeMark EdgeMark(Vector2Int cell, UndergroundRoomDirection direction)
        {
            switch (direction)
            {
                case UndergroundRoomDirection.North:
                    return SouthMark(cell + UndergroundRoomDirections.Step(direction));
                case UndergroundRoomDirection.East:
                    return WestMark(cell + UndergroundRoomDirections.Step(direction));
                case UndergroundRoomDirection.South:
                    return SouthMark(cell);
                default:
                    return WestMark(cell);
            }
        }
    }
}
