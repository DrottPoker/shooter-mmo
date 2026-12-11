using System;
using System.Collections.Generic;

namespace Mmorpg.Client.Editor
{
    // The facts of an underground kit that a room map and its layout need, found by the map's kit
    // name. Underground Room Maps in content/README.md describes what each kit allows.
    internal sealed class UndergroundRoomKit
    {
        // The width of a Frame's or a Shaft's opening, in meters (OPENING in cave_kit.py).
        public const float FrameOpening = 1.4f;

        public static readonly UndergroundRoomKit Masonry = new UndergroundRoomKit(
            "Masonry",
            0.4f,
            new[] { "Wall", "WallB" },
            partitions: true,
            ramps: false,
            diagonals: false,
            chasms: false,
            curb: false,
            openings: new[] { UndergroundRoomOpeningKind.StairUp, UndergroundRoomOpeningKind.StairDown },
            floorMargin: 0f,
            floorChunkCells: 2);

        public static readonly UndergroundRoomKit Cave = new UndergroundRoomKit(
            "Cave",
            0.6f,
            new[] { "Wall", "WallB", "WallC" },
            partitions: false,
            ramps: true,
            diagonals: true,
            chasms: true,
            curb: true,
            openings: new[] { UndergroundRoomOpeningKind.Frame, UndergroundRoomOpeningKind.Shaft },
            floorMargin: 0.2f,
            floorChunkCells: 4);

        public static readonly IReadOnlyList<UndergroundRoomKit> All = new[] { Masonry, Cave };

        private readonly UndergroundRoomOpeningKind[] openings;

        private UndergroundRoomKit(
            string name,
            float wallThickness,
            string[] wallVariants,
            bool partitions,
            bool ramps,
            bool diagonals,
            bool chasms,
            bool curb,
            UndergroundRoomOpeningKind[] openings,
            float floorMargin,
            int floorChunkCells)
        {
            Name = name;
            WallThickness = wallThickness;
            WallVariants = wallVariants;
            AllowsPartitions = partitions;
            HasRamps = ramps;
            AllowsDiagonals = diagonals;
            AllowsChasms = chasms;
            HasCurb = curb;
            this.openings = openings;
            FloorMargin = floorMargin;
            FloorChunkCells = floorChunkCells;
        }

        public string Name { get; }

        // A wall's and a partition's thickness, in meters: T in masonry_kit.py, -SEAM_BACK in
        // cave_kit.py.
        public float WallThickness { get; }

        // The wall pieces that take turns along a run.
        public IReadOnlyList<string> WallVariants { get; }

        // Whether a map of the kit may have a partitions layer other than '.'.
        public bool AllowsPartitions { get; }

        // Whether the kit's slope cells are ramps, a sloped floor without a piece, rather than
        // stair pieces.
        public bool HasRamps { get; }

        // Whether a map of the kit may have half cells, / and \, with a WallDiagonal.
        public bool AllowsDiagonals { get; }

        // Whether a map of the kit may have chasm cells, ~, and bridge cells, = and |.
        public bool AllowsChasms { get; }

        // Whether the kit has a Curb piece, which lines a floor's edge toward a chasm or toward
        // water deep enough to block a walker.
        public bool HasCurb { get; }

        public IReadOnlyList<UndergroundRoomOpeningKind> Openings
        {
            get { return openings; }
        }

        // How far, in meters, the floor reaches in under a wall.
        public float FloorMargin { get; }

        // The floor's meshes are chunks of this many cells on a side.
        public int FloorChunkCells { get; }

        // The names of every kit, for messages: "Masonry and Cave".
        public static string KnownNames
        {
            get
            {
                var names = new List<string>();
                foreach (var kit in All)
                {
                    names.Add(kit.Name);
                }

                return UndergroundRoomText.List(names, "and");
            }
        }

        public static bool TryFind(string name, out UndergroundRoomKit kit)
        {
            foreach (var candidate in All)
            {
                if (string.Equals(candidate.Name, name, StringComparison.Ordinal))
                {
                    kit = candidate;
                    return true;
                }
            }

            kit = null;
            return false;
        }

        public bool Allows(UndergroundRoomOpeningKind kind)
        {
            return Array.IndexOf(openings, kind) >= 0;
        }

        // Whether a character of rows that the format knows may stand in a map of the kit.
        public bool AllowsCharacter(char character)
        {
            switch (character)
            {
                case '/':
                case '\\':
                    return AllowsDiagonals;
                case '~':
                case '=':
                case '|':
                    return AllowsChasms;
                default:
                    return true;
            }
        }
    }

    internal static class UndergroundRoomText
    {
        // "a", "a or b", "a, b, or c", with the given last word.
        public static string List(IReadOnlyList<string> items, string last)
        {
            if (items.Count == 1)
            {
                return items[0];
            }

            if (items.Count == 2)
            {
                return items[0] + " " + last + " " + items[1];
            }

            var head = new string[items.Count - 1];
            for (var index = 0; index < head.Length; index++)
            {
                head[index] = items[index];
            }

            return string.Join(", ", head) + ", " + last + " " + items[items.Count - 1];
        }
    }
}
