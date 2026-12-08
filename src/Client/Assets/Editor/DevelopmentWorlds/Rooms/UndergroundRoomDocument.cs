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

        // The cells, the first row the north row and the first character the west column.
        public string[] rows = Array.Empty<string>();

        // Optional: one digit per cell, its height in steps of UndergroundRoomMap.LevelHeight.
        public string[] levels = Array.Empty<string>();

        // Optional: one character per cell for a partition or a gateway on its west or south edge.
        public string[] partitions = Array.Empty<string>();
        public UndergroundRoomPieceDocument[] pieces = Array.Empty<UndergroundRoomPieceDocument>();
        public UndergroundRoomOpeningDocument[] openings = Array.Empty<UndergroundRoomOpeningDocument>();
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

    // A stair out of the room, a transition of the World, on the two cells with its mark.
    [Serializable]
    internal sealed class UndergroundRoomOpeningDocument
    {
        public string mark = string.Empty;
        public string piece = string.Empty;

        // The way the stair leads away from its entry edge.
        public string toward = string.Empty;
        public string transition = string.Empty;
    }
}
