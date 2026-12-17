using System;

namespace Mmorpg.Client.Editor
{
    // The file of an underground room's map, content/worlds/<world-id>/rooms/<place-id>.json, as
    // JsonUtility reads it. Underground Room Maps in content/README.md describes every field.
    [Serializable]
    internal sealed class UndergroundRoomDocument
    {
        public int formatVersion;
        public string kit = string.Empty;
        public string atmosphere = string.Empty;
        public bool roundCorners;

        // The world x and z of the room's south-west corner.
        public UndergroundRoomPointDocument origin = new UndergroundRoomPointDocument();

        // The cells, the first row the north row and the first character the west column.
        public string[] rows = Array.Empty<string>();

        // Optional: one digit per cell, its height in steps of UndergroundRoomMap.LevelHeight.
        public string[] levels = Array.Empty<string>();

        // Optional: one character per cell for a partition or a gateway on its west or south edge.
        public string[] partitions = Array.Empty<string>();
        public UndergroundRoomPieceDocument[] pieces = Array.Empty<UndergroundRoomPieceDocument>();
        public UndergroundRoomOpeningDocument[] openings = Array.Empty<UndergroundRoomOpeningDocument>();

        // Optional: the arrival points of transitions that only lead into the room.
        public UndergroundRoomDropDocument[] drops = Array.Empty<UndergroundRoomDropDocument>();

        // Optional: one character per cell, '.' for no water, the mark of a body of waterBodies,
        // or on a rock cell the mark of a water wall of waterWalls.
        public string[] water = Array.Empty<string>();
        public UndergroundRoomWaterBodyDocument[] waterBodies = Array.Empty<UndergroundRoomWaterBodyDocument>();

        // Optional: the rock walls that water comes into the room through or leaves it through.
        public UndergroundRoomWaterWallDocument[] waterWalls = Array.Empty<UndergroundRoomWaterWallDocument>();
    }

    // A point in world meters on the ground's plane.
    [Serializable]
    internal sealed class UndergroundRoomPointDocument
    {
        public float x;
        public float z;
    }

    // A piece of the kit that stands on every cell with its mark.
    [Serializable]
    internal sealed class UndergroundRoomPieceDocument
    {
        public string mark = string.Empty;
        public string piece = string.Empty;

        // Clockwise seen from above; 0 is as modeled.
        public int turnDegrees;

        // Meters from the cell's center.
        public float east;
        public float north;
    }

    // A way out of the room, a transition of the World, on the cells with its mark.
    [Serializable]
    internal sealed class UndergroundRoomOpeningDocument
    {
        public string mark = string.Empty;
        public string piece = string.Empty;

        // The way the opening leads away from its entry edge.
        public string toward = string.Empty;
        public string transition = string.Empty;

        // Optional: both (the default) or out.
        public string way = string.Empty;

        // Optional: the entrance of the library at the transition's other end, on the surface;
        // null when the other end is an opening of another room's map.
        public UndergroundRoomSurfaceDocument surface;
    }

    // An arrival point of a transition that only leads into the room, on the one cell with its
    // mark.
    [Serializable]
    internal sealed class UndergroundRoomDropDocument
    {
        public string mark = string.Empty;

        // The way a character faces when it arrives.
        public string facing = string.Empty;
        public string transition = string.Empty;
        public UndergroundRoomSurfaceDocument surface;
    }

    // A body of water on the cells of the water layer with its mark.
    [Serializable]
    internal sealed class UndergroundRoomWaterBodyDocument
    {
        public string mark = string.Empty;

        // The body's id in the room; the World's body id is <place-id>-<id>.
        public string id = string.Empty;

        // Lake or River.
        public string kind = string.Empty;

        // The water's height in meters in the room's heights, where level N lies N x 0.5 m up.
        public float surface;

        // Only on a River: the mark of the body it flows into, or of the Outlet it ends in.
        public string to = string.Empty;

        // Optional on a River: m/s in the middle; UndergroundRoomWater.DefaultRiverSpeed when left
        // out.
        public float speed;
    }

    // A rock wall of the kit that water comes through, on the one rock cell of the water layer
    // with its mark, beside one cell of its body.
    [Serializable]
    internal sealed class UndergroundRoomWaterWallDocument
    {
        public string mark = string.Empty;

        // Spout or Outlet.
        public string piece = string.Empty;

        // The mark of the body of waterBodies that the water pours into or leaves.
        public string body = string.Empty;
    }

    // An entrance of the library on the surface: its name, and but for Custom its anchor in world
    // meters and the way a character walks out of it.
    [Serializable]
    internal sealed class UndergroundRoomSurfaceDocument
    {
        public string entrance = string.Empty;
        public float x;
        public float z;
        public string facing = string.Empty;
    }
}
