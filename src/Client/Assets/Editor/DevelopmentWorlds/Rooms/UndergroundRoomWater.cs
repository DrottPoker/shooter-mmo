using System;
using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using Mmorpg.GameSimulation;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // A body of water that a room's map declares: its mark in the water layer, its id in the room
    // and in the World, its kind, the height of its surface in room space, the index of the body
    // a river flows into or of the Outlet it ends in, and a river's speed in m/s.
    internal sealed class UndergroundRoomWaterBody
    {
        public UndergroundRoomWaterBody(char mark, string id, string bodyId, WaterBodyKind kind, float surface, int to, float speed, int outlet = -1)
        {
            Mark = mark;
            Id = id;
            BodyId = bodyId;
            Kind = kind;
            Surface = surface;
            To = to;
            Speed = speed;
            Outlet = outlet;
        }

        public char Mark { get; }

        // The id in the map.
        public string Id { get; }

        // The id in the World: <place-id>-<id>.
        public string BodyId { get; }

        public WaterBodyKind Kind { get; }

        public float Surface { get; }

        // The index in the grid's WaterBodies of the body a river flows into; -1 for a lake and for
        // a river that ends in an Outlet.
        public int To { get; }

        public float Speed { get; }

        // The index in the grid's WaterWalls of the Outlet a river ends in, which its to names; -1
        // for every other body.
        public int Outlet { get; }

        public bool IsRiver
        {
            get { return Kind == WaterBodyKind.River; }
        }
    }

    // The two kinds of a water wall, each named as its piece of the kit.
    internal enum UndergroundRoomWaterWallKind
    {
        // Water pours into the room from a mouth high in the wall.
        Spout,

        // Water leaves the room through a mouth at the wall's foot.
        Outlet
    }

    internal static class UndergroundRoomWaterWallKinds
    {
        // The kit's piece of the water wall, as the file names it.
        public static string Piece(UndergroundRoomWaterWallKind kind)
        {
            return kind.ToString();
        }

        public static bool TryParse(string piece, out UndergroundRoomWaterWallKind kind)
        {
            foreach (UndergroundRoomWaterWallKind candidate in Enum.GetValues(typeof(UndergroundRoomWaterWallKind)))
            {
                if (string.Equals(piece, Piece(candidate), StringComparison.Ordinal))
                {
                    kind = candidate;
                    return true;
                }
            }

            kind = UndergroundRoomWaterWallKind.Spout;
            return false;
        }
    }

    // A rock wall that water comes into the room through or leaves it through, a water wall of a
    // map whose file passes the first checks of Validate(): its mark, its piece, the index of its
    // body in the grid's WaterBodies, its rock cell, and the ways from that cell to the cells of its
    // body that share an edge with it, exactly one in a valid map, where the layout sets its piece.
    internal sealed class UndergroundRoomWaterWall
    {
        public UndergroundRoomWaterWall(char mark, UndergroundRoomWaterWallKind kind, int body, Vector2Int cell, IReadOnlyList<UndergroundRoomDirection> sides)
        {
            Mark = mark;
            Kind = kind;
            Body = body;
            Cell = cell;
            Sides = sides;
        }

        public char Mark { get; }

        public UndergroundRoomWaterWallKind Kind { get; }

        public int Body { get; }

        // The rock cell of its mark.
        public Vector2Int Cell { get; }

        public IReadOnlyList<UndergroundRoomDirection> Sides { get; }

        // In a valid map, the way from the rock cell to the one cell of its body beside it.
        public UndergroundRoomDirection Toward
        {
            get { return Sides[0]; }
        }

        // In a valid map, the cell of its body in front of it.
        public Vector2Int Water
        {
            get { return Cell + UndergroundRoomDirections.Step(Toward); }
        }

        // Whether it stands on the edge between the rock cell and the open cell.
        public bool Stands(Vector2Int rock, Vector2Int open)
        {
            return rock == Cell && Sides.Count == 1 && open == Water;
        }
    }

    // The surface of one body of water: its cells, and the mesh that covers exactly them, in the
    // space of an object at the body's surface above the room's origin, with 1 m quads, the flow
    // in world X and Z, and the turbulence that foams in the vertex color's red.
    internal sealed class UndergroundRoomWaterSurface
    {
        public UndergroundRoomWaterSurface(int index, UndergroundRoomWaterBody body, IReadOnlyList<Vector2Int> cells, WaterSurfaceMesh mesh)
        {
            Index = index;
            Body = body;
            Cells = cells;
            Mesh = mesh;
        }

        // The index of the body in the grid's WaterBodies.
        public int Index { get; }

        public UndergroundRoomWaterBody Body { get; }

        public IReadOnlyList<Vector2Int> Cells { get; }

        public WaterSurfaceMesh Mesh { get; }
    }

    // Where a river falls over the edge of its cells into the lower body it flows into: its fall
    // in room space, x and z in plan and the heights in the room's heights.
    internal sealed class UndergroundRoomWaterfall
    {
        public UndergroundRoomWaterfall(int river, int landing, WaterfallFall fall)
        {
            River = river;
            Landing = landing;
            Fall = fall;
        }

        // The indices in the grid's WaterBodies of the river and of the body it falls into.
        public int River { get; }

        public int Landing { get; }

        public WaterfallFall Fall { get; }

        // The fall in world space for a room whose origin lies at the point.
        public WaterfallFall FallFrom(Vector3 origin)
        {
            return InWorld(Fall, origin);
        }

        // A fall of room space in world space for a room whose origin lies at the point.
        public static WaterfallFall InWorld(WaterfallFall fall, Vector3 origin)
        {
            var offset = new Vector2(origin.x, origin.z);
            return new WaterfallFall(
                fall.Lip + offset,
                fall.Downstream,
                fall.HalfWidth,
                fall.Surface + origin.y,
                fall.Depth,
                fall.LandingLevel + origin.y,
                fall.Speed);
        }
    }

    // Where the water of a Spout falls from the end of its lip into its body: its fall in room
    // space, x and z in plan and the heights in the room's heights.
    internal sealed class UndergroundRoomSpoutFall
    {
        public UndergroundRoomSpoutFall(int wall, int landing, WaterfallFall fall)
        {
            Wall = wall;
            Landing = landing;
            Fall = fall;
        }

        // The index of the Spout in the grid's WaterWalls, and of its body in WaterBodies.
        public int Wall { get; }

        public int Landing { get; }

        public WaterfallFall Fall { get; }

        // The fall in world space for a room whose origin lies at the point.
        public WaterfallFall FallFrom(Vector3 origin)
        {
            return UndergroundRoomWaterfall.InWorld(Fall, origin);
        }
    }

    // The edges over which a river falls into the body it flows into: one straight unbroken run
    // in a valid map, its ends in plan, the way the water falls, and the river's cells along it.
    internal sealed class UndergroundRoomFallRun
    {
        public UndergroundRoomFallRun(UndergroundRoomDirection toward, Vector2 start, Vector2 end, IReadOnlyList<Vector2Int> riverCells)
        {
            Toward = toward;
            Start = start;
            End = end;
            RiverCells = riverCells;
        }

        // The way from the river's cells to the lower body's.
        public UndergroundRoomDirection Toward { get; }

        public Vector2 Start { get; }

        public Vector2 End { get; }

        public IReadOnlyList<Vector2Int> RiverCells { get; }

        public Vector2 Middle
        {
            get { return (Start + End) * 0.5f; }
        }

        public float Length
        {
            get { return Vector2.Distance(Start, End); }
        }
    }

    // The water of a valid room map: the surface of every body, every waterfall, and the fall of
    // every Spout, everything derived from the cells and the water walls, as Underground Room
    // Maps in content/README.md describes, and the
    // rules of the map's water that the map and the layout share. The numbers of the look are
    // named here, in one place.
    internal sealed class UndergroundRoomWater
    {
        // A river's speed in the middle of its cells when its map leaves it out (m/s).
        public const float DefaultRiverSpeed = 0.8f;

        // Two surfaces this close in height are the same, a junction where they meet.
        public const float SurfaceTolerance = 0.001f;

        // A river falls into a lower body by at least this much (m): more than
        // WaterValidation.MeetingHeight, below which two surfaces that touch must agree.
        public const float MinimumFall = 0.3f;

        // A dry floor beside water lies at least this far above its surface (m), so a baked deep
        // water edge, which reaches this high above the surface, never stands above a floor beside
        // the water. It mirrors DeepWaterEdges.HeightAboveSurface of the shared simulation, which
        // is internal; an EditMode test holds the two equal.
        public const float BankHeightAboveSurface = 0.3f;

        // The quads of a surface (m).
        public const float QuadSize = 1f;

        // Within this distance of a junction's edge a surface's flow and turbulence ease to 0 (m).
        public const float JunctionEaseDistance = 2f;

        // Shallow flowing water foams: a river's turbulence is at least ShallowFoam times
        // clamp01((ShallowFoamDepth - depth) / ShallowFoamFade), full at 0.5 m deep or less and
        // none from 0.9 m.
        public const float ShallowFoam = 0.5f;
        public const float ShallowFoamDepth = 0.9f;
        public const float ShallowFoamFade = 0.4f;

        // A waterfall: its speed (m/s), how far inside the run's ends its sheet stays (m), the foam
        // that rises to LipFoam along the last LipFoamLength before the lip (the defaults of
        // WaterfallShape), and the numbers of its column and of the churn where it lands.
        public const float WaterfallSpeed = 1.6f;
        public const float WaterfallEdgeInset = 0.1f;
        public const float LipFoam = 0.8f;
        public const float LipFoamLength = 1.5f;
        public const float ColumnApproach = 0.6f;
        public const float ColumnPastLip = 0.05f;
        public const float ColumnSpreadWidth = 0.15f;
        public const float ColumnFootHalfThickness = 0.3f;
        public const float ChurnRadius = 1f;
        public const float ChurnFade = 2f;
        public const float SpreadSpeed = 0.5f;

        // A Spout's water: it leaves the end of the lip at SpoutSpeed (m/s), SpoutDepth deep on
        // the lip (m), its sheet SpoutEdgeInset inside the mouth's jambs at each side (m). Its
        // column runs from the wall's line over the lip, the kit's reach, starts to fall at the
        // lip's end, and spreads by SpoutSpreadWidth to a foot SpoutFootHalfThickness thick (m),
        // less than a river's fall, as a thin stream does.
        public const float SpoutSpeed = 1f;
        public const float SpoutDepth = 0.06f;
        public const float SpoutEdgeInset = 0.05f;
        public const float SpoutPastLip = 0f;
        public const float SpoutSpreadWidth = 0.1f;
        public const float SpoutFootHalfThickness = 0.12f;

        // A Lake's water within OutletFlowDistance (m) of the mouth of its Outlet flows toward
        // the mouth, at OutletSpeed (m/s) at it, and foams up to OutletFoam along it, the foam
        // gone OutletFoamLength (m) out.
        public const float OutletFlowDistance = 3f;
        public const float OutletSpeed = 0.6f;
        public const float OutletFoam = 0.6f;
        public const float OutletFoamLength = 1f;

        private const float Epsilon = 0.0001f;

        private UndergroundRoomWater(
            IReadOnlyList<UndergroundRoomWaterSurface> surfaces,
            IReadOnlyList<UndergroundRoomWaterfall> waterfalls,
            IReadOnlyList<UndergroundRoomSpoutFall> spouts)
        {
            Surfaces = surfaces;
            Waterfalls = waterfalls;
            Spouts = spouts;
        }

        // One per body of the map, in the order of waterBodies.
        public IReadOnlyList<UndergroundRoomWaterSurface> Surfaces { get; }

        // One per river that falls into a lower body.
        public IReadOnlyList<UndergroundRoomWaterfall> Waterfalls { get; }

        // One per Spout, in the order of waterWalls.
        public IReadOnlyList<UndergroundRoomSpoutFall> Spouts { get; }

        public static UndergroundRoomWater Create(UndergroundRoomGrid grid)
        {
            var bodies = grid.WaterBodies;
            var runs = new UndergroundRoomFallRun[bodies.Count];
            var waterfalls = new List<UndergroundRoomWaterfall>();
            for (var index = 0; index < bodies.Count; index++)
            {
                var body = bodies[index];
                if (!body.IsRiver || !Falls(bodies, index, body.To))
                {
                    continue;
                }

                if (!TryFindFallRun(grid, index, out runs[index], out var problem))
                {
                    throw new InvalidOperationException(problem);
                }

                waterfalls.Add(new UndergroundRoomWaterfall(index, body.To, Fall(grid, body, bodies[body.To], runs[index])));
            }

            var spouts = new List<UndergroundRoomSpoutFall>();
            for (var index = 0; index < grid.WaterWalls.Count; index++)
            {
                var wall = grid.WaterWalls[index];
                if (wall.Kind == UndergroundRoomWaterWallKind.Spout)
                {
                    spouts.Add(new UndergroundRoomSpoutFall(index, wall.Body, Fall(grid, wall)));
                }
            }

            var surfaces = new List<UndergroundRoomWaterSurface>();
            for (var index = 0; index < bodies.Count; index++)
            {
                surfaces.Add(BuildSurface(grid, index, runs, waterfalls, spouts));
            }

            return new UndergroundRoomWater(surfaces, waterfalls, spouts);
        }

        // The Outlet of the body, or null: the one water wall of the kind Outlet whose body it is.
        public static UndergroundRoomWaterWall OutletOf(UndergroundRoomGrid grid, int body)
        {
            foreach (var wall in grid.WaterWalls)
            {
                if (wall.Kind == UndergroundRoomWaterWallKind.Outlet && wall.Body == body)
                {
                    return wall;
                }
            }

            return null;
        }

        // Whether the edge between cells of the two bodies is a junction: the same surface.
        public static bool IsJunction(UndergroundRoomWaterBody first, UndergroundRoomWaterBody second)
        {
            return Mathf.Abs(first.Surface - second.Surface) <= SurfaceTolerance;
        }

        // Whether the edge between cells of the two bodies is a waterfall edge, either way.
        public static bool IsWaterfallEdge(IReadOnlyList<UndergroundRoomWaterBody> bodies, int first, int second)
        {
            return Falls(bodies, first, second) || Falls(bodies, second, first);
        }

        // Whether the river falls into the landing: the body it flows into, at least MinimumFall
        // lower.
        public static bool Falls(IReadOnlyList<UndergroundRoomWaterBody> bodies, int river, int landing)
        {
            return bodies[river].IsRiver && bodies[river].To == landing && landing >= 0
                && bodies[river].Surface - bodies[landing].Surface >= MinimumFall - SurfaceTolerance;
        }

        // The water's deepest depth along the water cell's edge in the direction, at its ends; below
        // a bridge, down to its bed.
        public static float DeepestAt(UndergroundRoomGrid grid, Vector2Int water, UndergroundRoomDirection direction)
        {
            grid.BedEdgeLevels(water, direction, out var start, out var end);
            return grid.WaterBodies[grid.WaterBody(water)].Surface - UndergroundRoomLayout.Height(Math.Min(start, end));
        }

        // Whether the dry flat cell has a curb on its edge toward the water cell across it: the
        // water reaches WaterRules.BlockDepth at an end of that edge. A bridge's end has none,
        // since the walk goes on over the bridge.
        public static bool NeedsCurb(UndergroundRoomGrid grid, Vector2Int floor, UndergroundRoomDirection towardWater)
        {
            var water = floor + UndergroundRoomDirections.Step(towardWater);
            return grid.IsFlat(floor) && !grid.IsWater(floor) && grid.IsWater(water) && !grid.IsWaterBridge(water)
                && DeepestAt(grid, water, UndergroundRoomDirections.Opposite(towardWater)) >= WaterRules.BlockDepth;
        }

        // The water cell's bank level: the lowest level whose floor lies at least
        // BankHeightAboveSurface above its body's surface, the lowest a dry floor beside the water
        // may lie, where a wall beside the water stands.
        public static int BankLevel(UndergroundRoomGrid grid, Vector2Int water)
        {
            var surface = grid.WaterBodies[grid.WaterBody(water)].Surface;
            return Mathf.CeilToInt((surface + BankHeightAboveSurface - SurfaceTolerance) / UndergroundRoomMap.LevelHeight);
        }

        // How far above the surface the deck of a bridge over water lies at least, so the kit's
        // bridge keeps its structure out of the water and its deck above the baked deep water
        // edges, which reach BankHeightAboveSurface above the surface.
        public static float BridgeClearance(UndergroundRoomKit kit)
        {
            return Mathf.Max(BankHeightAboveSurface, kit.BridgeStructureDepth);
        }

        // The room between the bed below a bridge over water and the underside of its deck's
        // collider (m).
        public static float BedHeadroom(UndergroundRoomGrid grid, Vector2Int bridge)
        {
            return UndergroundRoomLayout.Height(grid.Level(bridge)) - UndergroundRoomLayout.Height(grid.BedLevel(bridge)) - grid.Kit.BridgeDeckThickness;
        }

        // Whether a walker in the water passes below the bridge over water: the bridge leaves a
        // character's height, the shared simulation's CharacterCollisionSettings.Default.Height,
        // above its bed. Below a lower bridge the water is closed to a walker in it.
        public static bool IsBedOpen(UndergroundRoomGrid grid, Vector2Int bridge)
        {
            return BedHeadroom(grid, bridge) >= CharacterCollisionSettings.Default.Height - SurfaceTolerance;
        }

        // The floor's height in a flat cell or a ramp cell at a point of room space in plan; below
        // a bridge, its bed's.
        public static float FloorAt(UndergroundRoomGrid grid, Vector2Int cell, Vector2 point)
        {
            var low = UndergroundRoomLayout.Height(grid.BedLevel(cell));
            if (!grid.IsRamp(cell))
            {
                return low;
            }

            var up = UndergroundRoomDirections.Plan(grid.StairDirection(cell));
            var center = UndergroundRoomLayout.CellCenter(cell, grid.Rows);
            var along = Mathf.Clamp01((Vector2.Dot(point - center, up) / UndergroundRoomMap.CellSize) + 0.5f);
            return Mathf.Lerp(low, UndergroundRoomLayout.Height(grid.Level(cell) + grid.Rise(cell)), along);
        }

        // The edges between the river's cells and the cells of the body it flows into, each as a
        // river cell and the way across the edge; for a river that ends in an Outlet, the edge
        // between the Outlet and the cell in front of it.
        public static List<(Vector2Int Cell, UndergroundRoomDirection Toward)> MouthEdges(UndergroundRoomGrid grid, int river)
        {
            var edges = new List<(Vector2Int, UndergroundRoomDirection)>();
            var outlet = grid.WaterBodies[river].Outlet;
            if (outlet >= 0)
            {
                var wall = grid.WaterWalls[outlet];
                foreach (var side in wall.Sides)
                {
                    var cell = wall.Cell + UndergroundRoomDirections.Step(side);
                    if (grid.WaterBody(cell) == river)
                    {
                        edges.Add((cell, UndergroundRoomDirections.Opposite(side)));
                    }
                }

                return edges;
            }

            var to = grid.WaterBodies[river].To;
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    if (grid.WaterBody(cell) != river)
                    {
                        continue;
                    }

                    foreach (var direction in UndergroundRoomDirections.All)
                    {
                        if (grid.WaterBody(cell + UndergroundRoomDirections.Step(direction)) == to)
                        {
                            edges.Add((cell, direction));
                        }
                    }
                }
            }

            return edges;
        }

        // The run of edges over which the river falls into the body it flows into, or the
        // problem: no edge, or edges that are not one straight unbroken run with the river on
        // one side.
        public static bool TryFindFallRun(UndergroundRoomGrid grid, int river, out UndergroundRoomFallRun run, out string problem)
        {
            run = null;
            var edges = MouthEdges(grid, river);
            if (edges.Count == 0)
            {
                problem = "it touches no cell of that body";
                return false;
            }

            var toward = edges[0].Toward;
            var acrossLine = UndergroundRoomDirections.SameAxis(toward, UndergroundRoomDirection.East);
            var along = new List<int>();
            foreach (var (cell, direction) in edges)
            {
                var sameLine = acrossLine ? cell.x == edges[0].Cell.x : cell.y == edges[0].Cell.y;
                if (direction != toward || !sameLine)
                {
                    problem = "its edges with that body at " + UndergroundRoomMap.CellName(edges[0].Cell) + " and "
                        + UndergroundRoomMap.CellName(cell) + " do not lie on one straight line";
                    return false;
                }

                along.Add(acrossLine ? cell.y : cell.x);
            }

            along.Sort();
            for (var index = 1; index < along.Count; index++)
            {
                if (along[index] != along[index - 1] + 1)
                {
                    problem = "its edges with that body break off between " + UndergroundRoomMap.CellName(Cell(acrossLine, edges[0].Cell, along[index - 1]))
                        + " and " + UndergroundRoomMap.CellName(Cell(acrossLine, edges[0].Cell, along[index]));
                    return false;
                }
            }

            var first = Cell(acrossLine, edges[0].Cell, along[0]);
            var last = Cell(acrossLine, edges[0].Cell, along[along.Count - 1]);
            EdgeEnds(grid, first, toward, out var firstStart, out var firstEnd);
            EdgeEnds(grid, last, toward, out var lastStart, out var lastEnd);
            var cells = new List<Vector2Int>();
            foreach (var position in along)
            {
                cells.Add(Cell(acrossLine, edges[0].Cell, position));
            }

            var ends = new[] { firstStart, firstEnd, lastStart, lastEnd };
            var minimum = Vector2.Min(Vector2.Min(ends[0], ends[1]), Vector2.Min(ends[2], ends[3]));
            var maximum = Vector2.Max(Vector2.Max(ends[0], ends[1]), Vector2.Max(ends[2], ends[3]));
            run = new UndergroundRoomFallRun(toward, minimum, maximum, cells);
            problem = null;
            return true;
        }

        // The ends of the edge between the cell and its neighbor in the direction, in plan.
        public static void EdgeEnds(UndergroundRoomGrid grid, Vector2Int cell, UndergroundRoomDirection direction, out Vector2 start, out Vector2 end)
        {
            var plan = UndergroundRoomDirections.Plan(direction);
            var middle = UndergroundRoomLayout.CellCenter(cell, grid.Rows) + (plan * (UndergroundRoomMap.CellSize * 0.5f));
            var along = new Vector2(Mathf.Abs(plan.y), Mathf.Abs(plan.x)) * (UndergroundRoomMap.CellSize * 0.5f);
            start = middle - along;
            end = middle + along;
        }

        private static Vector2Int Cell(bool acrossLine, Vector2Int onLine, int along)
        {
            return acrossLine ? new Vector2Int(onLine.x, along) : new Vector2Int(along, onLine.y);
        }

        // The river's fall from the middle of its run: as wide as the run but for an inset at
        // both ends, as deep as the river is there, down to the landing's surface.
        public static WaterfallFall Fall(UndergroundRoomGrid grid, UndergroundRoomWaterBody river, UndergroundRoomWaterBody landing, UndergroundRoomFallRun run)
        {
            var lip = run.Middle;
            var floor = float.MinValue;
            foreach (var cell in run.RiverCells)
            {
                EdgeEnds(grid, cell, run.Toward, out var start, out var end);
                if (DistanceToSegment(lip, start, end) <= Epsilon)
                {
                    floor = Mathf.Max(floor, FloorAt(grid, cell, lip));
                }
            }

            return new WaterfallFall(
                lip,
                UndergroundRoomDirections.Plan(run.Toward),
                (run.Length * 0.5f) - WaterfallEdgeInset,
                river.Surface,
                river.Surface - floor,
                landing.Surface,
                WaterfallSpeed);
        }

        // A Spout's fall from the end of its lip: the kit's reach out from the middle of its edge
        // and the kit's sill above its wall's foot, which stands at the bank level of the cell in
        // front of it, with the water SpoutDepth deep on the lip, as wide as the mouth but
        // SpoutEdgeInset at each side, leaving at SpoutSpeed, down to its body's surface.
        public static WaterfallFall Fall(UndergroundRoomGrid grid, UndergroundRoomWaterWall spout)
        {
            var measures = grid.Kit.Spout;
            var outward = UndergroundRoomDirections.Plan(spout.Toward);
            EdgeEnds(grid, spout.Cell, spout.Toward, out var start, out var end);
            var lip = ((start + end) * 0.5f) + (outward * measures.Reach);
            var sill = UndergroundRoomLayout.Height(BankLevel(grid, spout.Water)) + measures.Sill;
            return new WaterfallFall(
                lip,
                outward,
                (measures.Width * 0.5f) - SpoutEdgeInset,
                sill + SpoutDepth,
                SpoutDepth,
                grid.WaterBodies[spout.Body].Surface,
                SpoutSpeed);
        }

        private static UndergroundRoomWaterSurface BuildSurface(
            UndergroundRoomGrid grid,
            int index,
            UndergroundRoomFallRun[] runs,
            List<UndergroundRoomWaterfall> waterfalls,
            List<UndergroundRoomSpoutFall> spouts)
        {
            var body = grid.WaterBodies[index];
            var cells = new List<Vector2Int>();
            for (var row = 0; row < grid.Rows; row++)
            {
                for (var column = 0; column < grid.Columns; column++)
                {
                    var cell = new Vector2Int(column, row);
                    if (grid.WaterBody(cell) == index)
                    {
                        cells.Add(cell);
                    }
                }
            }

            var flows = body.IsRiver ? CellFlows(grid, index, cells) : new Dictionary<Vector2Int, Vector2>();
            var junctions = JunctionEdges(grid, index, cells);
            var landings = waterfalls.FindAll(waterfall => waterfall.Landing == index).ConvertAll(waterfall => waterfall.Fall.Landing);
            landings.AddRange(spouts.FindAll(spout => spout.Landing == index).ConvertAll(spout => spout.Fall.Landing));
            var fall = waterfalls.Find(waterfall => waterfall.River == index);
            var run = runs[index];
            var outlet = body.IsRiver ? null : OutletOf(grid, index);
            var mesh = new WaterSurfaceMesh();
            var vertices = new Dictionary<Vector2Int, int>();
            int Vertex(Vector2Int point)
            {
                if (!vertices.TryGetValue(point, out var vertex))
                {
                    vertex = AddVertex(grid, mesh, index, point, flows, junctions, landings, fall, run, outlet);
                    vertices.Add(point, vertex);
                }

                return vertex;
            }

            var quads = Mathf.RoundToInt(UndergroundRoomMap.CellSize / QuadSize);
            foreach (var cell in cells)
            {
                var corner = UndergroundRoomLayout.CellCorner(cell, grid.Rows);
                var cornerX = Mathf.RoundToInt(corner.x / QuadSize);
                var cornerZ = Mathf.RoundToInt(corner.y / QuadSize);
                for (var quadZ = 0; quadZ < quads; quadZ++)
                {
                    for (var quadX = 0; quadX < quads; quadX++)
                    {
                        var x = cornerX + quadX;
                        var z = cornerZ + quadZ;
                        var a = Vertex(new Vector2Int(x, z));
                        var b = Vertex(new Vector2Int(x + 1, z));
                        var c = Vertex(new Vector2Int(x + 1, z + 1));
                        var d = Vertex(new Vector2Int(x, z + 1));
                        mesh.Triangle(a, d, c);
                        mesh.Triangle(a, c, b);
                    }
                }
            }

            return new UndergroundRoomWaterSurface(index, body, cells, mesh);
        }

        // A vertex at a corner of the quads, in quads from the room's origin: the flow of the
        // body's cells around it, slower at a bank, but on the lip, where the water runs on over
        // the waterfall's edge; the foam of shallow flowing water, of the waterfall's lip, and of
        // the churn where waterfalls and spouts land; a lake's flow toward the mouth of its Outlet
        // and its foam along it; all of it easing to nothing toward a junction, but along the lip.
        private static int AddVertex(
            UndergroundRoomGrid grid,
            WaterSurfaceMesh mesh,
            int index,
            Vector2Int corner,
            Dictionary<Vector2Int, Vector2> flows,
            List<(Vector2 Start, Vector2 End)> junctions,
            List<Vector2> landings,
            UndergroundRoomWaterfall fall,
            UndergroundRoomFallRun run,
            UndergroundRoomWaterWall outlet)
        {
            var body = grid.WaterBodies[index];
            var point = new Vector2(corner.x, corner.y) * QuadSize;
            var flow = Vector2.zero;
            var highestFloor = float.MinValue;
            for (var offsetZ = -1; offsetZ <= 0; offsetZ++)
            {
                for (var offsetX = -1; offsetX <= 0; offsetX++)
                {
                    var quadCenter = point + (new Vector2(offsetX + 0.5f, offsetZ + 0.5f) * QuadSize);
                    var cell = CellAt(grid, quadCenter);
                    if (grid.WaterBody(cell) == index)
                    {
                        highestFloor = Mathf.Max(highestFloor, FloorAt(grid, cell, point));
                        flow += flows.TryGetValue(cell, out var cellFlow) ? cellFlow : Vector2.zero;
                    }
                    else if (run != null && TryFindAcrossLip(run, cell, out var river))
                    {
                        flow += flows[river];
                    }
                }
            }

            flow /= 4f;
            var turbulence = 0f;
            if (body.IsRiver)
            {
                var depth = body.Surface - highestFloor;
                turbulence = ShallowFoam * Mathf.Clamp01((ShallowFoamDepth - depth) / ShallowFoamFade);
            }

            var churn = 0f;
            foreach (var landing in landings)
            {
                WaterfallChurn.Add(point, landing, ChurnRadius, ChurnFade, SpreadSpeed, ref flow, ref churn);
            }

            turbulence = Mathf.Max(turbulence, churn);
            if (outlet != null)
            {
                OutletPull(grid, outlet, point, out var pull, out var foam);
                flow += pull;
                turbulence = Mathf.Max(turbulence, foam);
            }

            var onLip = false;
            if (fall != null)
            {
                var downstream = fall.Fall.Downstream;
                var upstream = Vector2.Dot(fall.Fall.Lip - point, downstream);
                var across = Mathf.Abs(Vector2.Dot(point - fall.Fall.Lip, new Vector2(downstream.y, -downstream.x)));
                if (upstream >= -Epsilon && upstream <= LipFoamLength + Epsilon && across <= (run.Length * 0.5f) + Epsilon)
                {
                    onLip = true;
                    turbulence = Mathf.Max(turbulence, LipFoam * (1f - WorldBuilderGeometry.Smooth01(upstream / LipFoamLength)));
                }
            }

            if (junctions.Count > 0)
            {
                var distance = float.MaxValue;
                foreach (var (start, end) in junctions)
                {
                    distance = Mathf.Min(distance, DistanceToSegment(point, start, end));
                }

                if (distance <= Epsilon)
                {
                    flow = Vector2.zero;
                    turbulence = 0f;
                }
                else if (!onLip)
                {
                    var ease = Mathf.Clamp01(distance / JunctionEaseDistance);
                    flow *= ease;
                    turbulence *= ease;
                }
            }

            return mesh.Add(new Vector3(point.x, 0f, point.y), flow, turbulence, 0f, 0f);
        }

        // Whether the cell lies across the run's lip from one of the river's cells along it.
        private static bool TryFindAcrossLip(UndergroundRoomFallRun run, Vector2Int cell, out Vector2Int river)
        {
            foreach (var candidate in run.RiverCells)
            {
                if (candidate + UndergroundRoomDirections.Step(run.Toward) == cell)
                {
                    river = candidate;
                    return true;
                }
            }

            river = default;
            return false;
        }

        // A lake's flow and foam at the point of its surface from its Outlet. The mouth spans the
        // kit's Outlet width of the middle of the wall's line; within OutletFlowDistance of it the
        // water flows toward the mouth's nearest point, straight into the wall on the mouth
        // itself, faster as it nears the mouth, to OutletSpeed at it, and foams up to OutletFoam
        // along it. Water on the rock's side of the wall's line lies around the wall from the
        // mouth and does neither.
        public static void OutletPull(UndergroundRoomGrid grid, UndergroundRoomWaterWall outlet, Vector2 point, out Vector2 flow, out float foam)
        {
            var into = UndergroundRoomDirections.Opposite(outlet.Toward);
            EdgeEnds(grid, outlet.Water, into, out var start, out var end);
            var middle = (start + end) * 0.5f;
            if (Vector2.Dot(point - middle, UndergroundRoomDirections.Plan(outlet.Toward)) < -Epsilon)
            {
                flow = Vector2.zero;
                foam = 0f;
                return;
            }

            var half = (end - start).normalized * (grid.Kit.Outlet.Width * 0.5f);
            var nearest = NearestOnSegment(point, middle - half, middle + half);
            var toward = nearest - point;
            var distance = toward.magnitude;
            var direction = distance <= Epsilon ? UndergroundRoomDirections.Plan(into) : toward / distance;
            flow = direction * (OutletSpeed * (1f - WorldBuilderGeometry.Smooth01(distance / OutletFlowDistance)));
            foam = OutletFoam * (1f - WorldBuilderGeometry.Smooth01(distance / OutletFoamLength));
        }

        // Every cell's flow of a river: from its mouth cells, which share an edge with the body it
        // flows into, or for a river that ends in an Outlet the cell in front of it, a
        // breadth-first distance in cells; a cell flows toward its neighbors in the river that lie
        // nearer the mouth, a mouth cell across its mouth edges, at the river's speed.
        private static Dictionary<Vector2Int, Vector2> CellFlows(UndergroundRoomGrid grid, int index, List<Vector2Int> cells)
        {
            var body = grid.WaterBodies[index];
            var distances = new Dictionary<Vector2Int, int>();
            var queue = new Queue<Vector2Int>();
            var flows = new Dictionary<Vector2Int, Vector2>();
            var mouths = MouthEdges(grid, index);
            foreach (var cell in cells)
            {
                var mouth = Vector2.zero;
                foreach (var (mouthCell, toward) in mouths)
                {
                    if (mouthCell == cell)
                    {
                        mouth += UndergroundRoomDirections.Plan(toward);
                    }
                }

                if (mouth != Vector2.zero)
                {
                    distances.Add(cell, 0);
                    queue.Enqueue(cell);
                    flows.Add(cell, mouth.normalized * body.Speed);
                }
            }

            while (queue.Count > 0)
            {
                var cell = queue.Dequeue();
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var neighbor = cell + UndergroundRoomDirections.Step(direction);
                    if (grid.WaterBody(neighbor) == index && !distances.ContainsKey(neighbor))
                    {
                        distances.Add(neighbor, distances[cell] + 1);
                        queue.Enqueue(neighbor);
                    }
                }
            }

            foreach (var cell in cells)
            {
                if (flows.ContainsKey(cell) || !distances.TryGetValue(cell, out var distance))
                {
                    continue;
                }

                var toward = Vector2.zero;
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    var neighbor = cell + UndergroundRoomDirections.Step(direction);
                    if (distances.TryGetValue(neighbor, out var nearer) && nearer < distance)
                    {
                        toward += UndergroundRoomDirections.Plan(direction);
                    }
                }

                flows.Add(cell, toward == Vector2.zero ? Vector2.zero : toward.normalized * body.Speed);
            }

            return flows;
        }

        // Where the body meets another body of the same surface: the edges they share, and as a
        // point each corner where they touch across a diagonal, since the surfaces meet there too.
        private static List<(Vector2 Start, Vector2 End)> JunctionEdges(UndergroundRoomGrid grid, int index, List<Vector2Int> cells)
        {
            var edges = new List<(Vector2, Vector2)>();
            var body = grid.WaterBodies[index];
            bool Meets(Vector2Int cell)
            {
                var other = grid.WaterBody(cell);
                return other >= 0 && other != index && IsJunction(body, grid.WaterBodies[other]);
            }

            foreach (var cell in cells)
            {
                foreach (var direction in UndergroundRoomDirections.All)
                {
                    if (Meets(cell + UndergroundRoomDirections.Step(direction)))
                    {
                        EdgeEnds(grid, cell, direction, out var start, out var end);
                        edges.Add((start, end));
                    }
                }

                var center = UndergroundRoomLayout.CellCenter(cell, grid.Rows);
                foreach (var step in new[] { new Vector2Int(1, 1), new Vector2Int(1, -1), new Vector2Int(-1, 1), new Vector2Int(-1, -1) })
                {
                    if (Meets(cell + step))
                    {
                        var corner = center + (new Vector2(step.x, -step.y) * (UndergroundRoomMap.CellSize * 0.5f));
                        edges.Add((corner, corner));
                    }
                }
            }

            return edges;
        }

        // The cell under a point of room space in plan.
        public static Vector2Int CellAt(UndergroundRoomGrid grid, Vector2 point)
        {
            return new Vector2Int(
                Mathf.FloorToInt(point.x / UndergroundRoomMap.CellSize),
                grid.Rows - 1 - Mathf.FloorToInt(point.y / UndergroundRoomMap.CellSize));
        }

        private static float DistanceToSegment(Vector2 point, Vector2 start, Vector2 end)
        {
            return Vector2.Distance(point, NearestOnSegment(point, start, end));
        }

        private static Vector2 NearestOnSegment(Vector2 point, Vector2 start, Vector2 end)
        {
            var along = end - start;
            if (along.sqrMagnitude <= Epsilon * Epsilon)
            {
                return start;
            }

            var amount = Mathf.Clamp01(Vector2.Dot(point - start, along) / along.sqrMagnitude);
            return start + (along * amount);
        }
    }
}
