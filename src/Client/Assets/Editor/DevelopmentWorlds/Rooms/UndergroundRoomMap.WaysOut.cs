using System;
using System.Collections.Generic;
using System.Globalization;
using Mmorpg.GameSimulation;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // Rule 14 of a room's map, as Underground Room Maps in content/README.md numbers them: nobody
    // gets stuck. It holds for every floor alike, dry or under water, whether or not a walk leads
    // there, so a fall, a push, or a later change of the room never finds a place without a way
    // out. A chasm has no floor to stand on: the builder closes it for walking.
    internal sealed partial class UndergroundRoomMap
    {
        // A walker below a bridge over water is on its bed or on its deck; elsewhere there is one
        // floor.
        private static readonly bool[] BothFloors = { false, true };
        private static readonly bool[] DeckOnly = { false };
        private static readonly bool[] BothDepths = { false, true };
        private static readonly bool[] ShallowOnly = { false };

        // Rule 14: from every floor a walk reaches an opening's entry cell by the steps of
        // TryLeave. One error for each trap, the neighboring floors without a way out, at its
        // lowest floor, which every other of its floors may drop to and which so needs the way out.
        private void CheckWaysOut(UndergroundRoomGrid grid, List<string> errors)
        {
            var entries = Entries(grid);
            if (entries.Count == 0)
            {
                return;
            }

            // Each trapped cell with the level of its lowest trapped floor, in the order of the rows.
            var leaves = WaysOut(grid, entries);
            var cells = new List<Vector2Int>();
            var trapped = new Dictionary<Vector2Int, int>();
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    if (IsTrapped(grid, leaves, cell, out var level))
                    {
                        cells.Add(cell);
                        trapped.Add(cell, level);
                    }
                }
            }

            var reported = new HashSet<Vector2Int>();
            foreach (var cell in cells)
            {
                if (!reported.Contains(cell))
                {
                    errors.Add(TrapError(grid, Trap(cell, trapped, reported), trapped));
                }
            }
        }

        // The trapped cells that touch along their edges from the first one on, in the order of
        // the rows, all marked as reported.
        private static List<Vector2Int> Trap(Vector2Int first, Dictionary<Vector2Int, int> trapped, HashSet<Vector2Int> reported)
        {
            var trap = new List<Vector2Int> { first };
            reported.Add(first);
            for (var index = 0; index < trap.Count; index++)
            {
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var next = trap[index] + UndergroundRoomDirections.Step(direction);
                    if (trapped.ContainsKey(next) && reported.Add(next))
                    {
                        trap.Add(next);
                    }
                }
            }

            trap.Sort((left, right) => left.y != right.y ? left.y.CompareTo(right.y) : left.x.CompareTo(right.x));
            return trap;
        }

        private string TrapError(UndergroundRoomGrid grid, List<Vector2Int> trap, Dictionary<Vector2Int, int> trapped)
        {
            var cell = trap[0];
            foreach (var other in trap)
            {
                cell = trapped[other] < trapped[cell] ? other : cell;
            }

            var wet = grid.IsWater(cell) && trapped[cell] == grid.BedLevel(cell);
            var others = trap.Count == 1
                ? string.Empty
                : " with " + (trap.Count - 1).ToString(CultureInfo.InvariantCulture) + " more trapped beside it";
            return Error((wet ? WaterName(grid, cell) : "the floor at " + CellName(cell) + " (" + LevelName(trapped[cell]) + ")") + others
                + " traps a walker: no walk from there that keeps level, follows a slope, or goes down"
                + (wet ? ", and never steps from shallower water into water " + Meters(WaterRules.BlockDepth) + " deep," : string.Empty)
                + " reaches an opening. A character steps up at most " + Meters(CharacterCollisionSettings.Default.StepHeight)
                + ", less than a level, "
                + (wet ? "and a deep water edge stops a walker in shallower water, " : string.Empty)
                + "so give the " + (wet ? "water" : "floor")
                + " a way out at its own level or lower, such as a ramp"
                + (wet ? ", that a walker there reaches without going deeper." + LowBridges(grid, grid.WaterBody(cell), trapped) : "."));
        }

        // What the trap of the body owes to bridges over it too low to pass below: one sentence
        // for each such bridge beside a trapped cell of the body.
        private static string LowBridges(UndergroundRoomGrid grid, int body, Dictionary<Vector2Int, int> trapped)
        {
            var text = string.Empty;
            foreach (var cell in WaterCellsOf(grid))
            {
                if (grid.WaterBody(cell) != body || !grid.IsWaterBridge(cell) || UndergroundRoomWater.IsBedOpen(grid, cell)
                    || !Array.Exists(BridgeSides(grid, cell), trapped.ContainsKey))
                {
                    continue;
                }

                text += " The bridge at " + CellName(cell) + " leaves " + Meters(UndergroundRoomWater.BedHeadroom(grid, cell))
                    + " of headroom and a walker needs " + Meters(CharacterCollisionSettings.Default.Height)
                    + ", so a walker in the water does not pass below it.";
            }

            return text;
        }

        // Whether a walker on one of the cell's floors has no way out, and the lowest such floor's
        // level. In water it starts at the depth that the whole cell has: on a ramp whose water
        // reaches WaterRules.BlockDepth only at its low end it may stand above that depth, so it
        // starts in the shallower part. The water below a bridge that leaves too little headroom is
        // closed, so nobody stands there.
        private static bool IsTrapped(UndergroundRoomGrid grid, bool[,,] leaves, Vector2Int cell, out int level)
        {
            level = grid.Level(cell);
            if (!IsFloor(grid, cell))
            {
                return false;
            }

            if (!grid.IsWaterBridge(cell))
            {
                return !leaves[cell.x, cell.y, WalkState(false, IsDeepThroughout(grid, cell))];
            }

            if (UndergroundRoomWater.IsBedOpen(grid, cell) && !leaves[cell.x, cell.y, WalkState(true, IsDeepThroughout(grid, cell))])
            {
                level = grid.BedLevel(cell);
                return true;
            }

            return !leaves[cell.x, cell.y, WalkState(false, false)];
        }

        // Every state of a walker, as ReachStates has them, from which it reaches an opening's
        // entry cell: from those cells back over the steps of TryLeave that the deep water lets
        // through, as CanWade says. A cell with a piece counts as open: the piece blocks a walk as
        // much on the way in as on the way out, so it traps nobody.
        private static bool[,,] WaysOut(UndergroundRoomGrid grid, List<UndergroundRoomOpening> entries)
        {
            var leaves = new bool[grid.Columns, grid.Rows, WalkStates];
            var queue = new Queue<(Vector2Int Cell, bool Bed, bool Deep)>();
            foreach (var opening in entries)
            {
                leaves[opening.Entry.x, opening.Entry.y, WalkState(false, false)] = true;
                queue.Enqueue((opening.Entry, false, false));
            }

            while (queue.Count > 0)
            {
                var (cell, bed, deep) = queue.Dequeue();
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var from = cell + UndergroundRoomDirections.Step(direction);
                    var toward = UndergroundRoomDirections.Opposite(direction);
                    if (!IsFloor(grid, from))
                    {
                        continue;
                    }

                    foreach (var fromBed in grid.IsWaterBridge(from) ? BothFloors : DeckOnly)
                    {
                        if (!TryLeave(grid, from, fromBed, toward, out var toBed) || toBed != bed)
                        {
                            continue;
                        }

                        var inWater = grid.IsWater(from) && (fromBed || !grid.IsWaterBridge(from));
                        foreach (var fromDeep in inWater ? BothDepths : ShallowOnly)
                        {
                            var state = WalkState(fromBed, fromDeep);
                            if (leaves[from.x, from.y, state] || !CanWade(grid, from, fromBed, fromDeep, toward, bed, out var arrivesDeep)
                                || arrivesDeep != deep)
                            {
                                continue;
                            }

                            leaves[from.x, from.y, state] = true;
                            queue.Enqueue((from, fromBed, fromDeep));
                        }
                    }
                }
            }

            return leaves;
        }

        // A cell with a floor that a walker may stand on, also one with a piece on it.
        private static bool IsFloor(UndergroundRoomGrid grid, Vector2Int cell)
        {
            switch (grid.Kind(cell))
            {
                case UndergroundRoomCellKind.Floor:
                case UndergroundRoomCellKind.Prop:
                case UndergroundRoomCellKind.Stair:
                case UndergroundRoomCellKind.Half:
                case UndergroundRoomCellKind.Bridge:
                    return true;
                default:
                    return false;
            }
        }

        // Whether a walk that keeps level or goes down leaves the cell's floor, the bed below a
        // bridge over water when bed is set, across its edge in the direction, and onto which floor
        // of the neighbor: the edge is open on both sides, no partition stands on it, and the
        // neighbor's floor lies at both of its ends no higher than the cell's. This rests on a
        // character's step height, the shared simulation's
        // CharacterCollisionSettings.Default.StepHeight of 0.35 m, being less than a level, 0.5 m,
        // so nobody climbs a ledge.
        private static bool TryLeave(UndergroundRoomGrid grid, Vector2Int cell, bool bed, UndergroundRoomDirection direction, out bool toBed)
        {
            var to = cell + UndergroundRoomDirections.Step(direction);
            var back = UndergroundRoomDirections.Opposite(direction);
            toBed = EntersBed(grid, to, bed, direction);
            if (bed && !UndergroundRoomWater.IsBedOpen(grid, cell) || toBed && !UndergroundRoomWater.IsBedOpen(grid, to)
                || !IsEdgeOpen(grid, cell, bed, direction) || !IsEdgeOpen(grid, to, toBed, back)
                || grid.EdgeMark(cell, direction) == UndergroundRoomEdgeMark.Partition)
            {
                return false;
            }

            FloorEdgeLevels(grid, cell, bed, direction, out var fromStart, out var fromEnd);
            FloorEdgeLevels(grid, to, toBed, back, out var toStart, out var toEnd);
            return toStart <= fromStart && toEnd <= fromEnd;
        }

        // As CanCross, but a walker also drops onto and off a ramp over its open sides, which the
        // path of rule 9 never does.
        private static bool IsEdgeOpen(UndergroundRoomGrid grid, Vector2Int cell, bool bed, UndergroundRoomDirection direction)
        {
            return grid.IsRamp(cell) || CanCross(grid, cell, bed, direction);
        }
    }
}
