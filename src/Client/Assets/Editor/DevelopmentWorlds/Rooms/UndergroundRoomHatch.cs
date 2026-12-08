using System;
using System.Collections.Generic;
using System.Globalization;
using Mmorpg.WorldData.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The hatch on the surface that is the other end of an opening with a hatch, such as the cave
    // kit's Shaft, as Underground Room Authoring in docs/DEVELOPMENT_WORLDS.md describes: a black
    // square around the middle of the end's volume, open on the side its arrival lies on, a timber
    // curb higher than a step on its three other sides, a low sill on its open side, and the top
    // of a ladder against the curb across from the open side. Plan checks the end against the
    // square and places the pieces. A piece's x and z are in world space and its y is above the
    // World's ground height, the height of the hatch's group.
    internal sealed class UndergroundRoomHatch
    {
        // The square's side, and the curb around it, CurbWidth wide and higher than a step.
        public const float Size = 2f;
        public const float CurbWidth = 0.3f;
        public const float CurbHeight = 0.5f;

        // The sill on the open side and the ladder's top.
        public const float SillHeight = 0.06f;
        public const float LadderHeight = 1f;

        // The end's volume is the square inset by CurbWidth, from the ground to this high above it.
        public const float VolumeHeight = 2f;

        // The ladder's two rails stand this far from the square's middle across the open side,
        // and its rungs rise every LadderRungSpacing.
        private const float LadderRailOffset = 0.42f;
        private const float LadderRail = 0.06f;
        private const float LadderRungSpacing = 0.3f;
        private const int LadderRungs = 3;
        private const float LadderRungHeight = 0.05f;
        private const float LadderRungDepth = 0.04f;

        // Within this, in meters, the end's volume matches the square.
        private const float Tolerance = 0.01f;

        private readonly List<UndergroundRoomHatchPiece> pieces = new List<UndergroundRoomHatchPiece>();

        private UndergroundRoomHatch(Rect square, UndergroundRoomDirection openSide, float groundHeight)
        {
            Square = square;
            OpenSide = openSide;
            var area = new Bounds();
            area.SetMinMax(
                new Vector3(square.xMin - CurbWidth, groundHeight - DevelopmentWorld2Builder.OpeningAreaClearance, square.yMin - CurbWidth),
                new Vector3(square.xMax + CurbWidth, groundHeight + LadderHeight + DevelopmentWorld2Builder.OpeningAreaClearance, square.yMax + CurbWidth));
            Area = area;
            PlacePieces();
        }

        // The black square, x and z in world space.
        public Rect Square { get; }

        // The side the end's arrival lies on, where nothing but the sill borders the square.
        public UndergroundRoomDirection OpenSide { get; }

        // The click area in world space: the square with its curb and its sill, from below the
        // ground to above the ladder's top.
        public Bounds Area { get; }

        // The pieces in the order the builder adds them.
        public IReadOnlyList<UndergroundRoomHatchPiece> Pieces
        {
            get { return pieces; }
        }

        // The ground point of the hatch's opening, the square's middle.
        public Vector2 GroundPoint
        {
            get { return Square.center; }
        }

        // The hatch of the transition's end on the surface: its square around the middle of the
        // end's volume, which must be the square inset by CurbWidth from the ground to
        // VolumeHeight above it, and its open side toward the end's arrival, which must lie beyond
        // the square on exactly one axis and within the square's width on the other.
        public static UndergroundRoomHatch Plan(string transitionId, WorldTransitionEndDocument end, float groundHeight)
        {
            if (!WorldPlaces.CanBeEntered(end))
            {
                throw new InvalidOperationException(
                    "The surface end of " + transitionId + " is arrival only; a room's hatch cannot express an arrival-only end yet.");
            }

            var volume = end.volume;
            var middle = new Vector2((volume.minimumX + volume.maximumX) * 0.5f, (volume.minimumZ + volume.maximumZ) * 0.5f);
            const float half = Size * 0.5f;
            var square = Rect.MinMaxRect(middle.x - half, middle.y - half, middle.x + half, middle.y + half);
            var inset = new Bounds();
            inset.SetMinMax(
                new Vector3(square.xMin + CurbWidth, groundHeight, square.yMin + CurbWidth),
                new Vector3(square.xMax - CurbWidth, groundHeight + VolumeHeight, square.yMax - CurbWidth));
            if (Mathf.Abs(volume.minimumX - inset.min.x) > Tolerance
                || Mathf.Abs(volume.maximumX - inset.max.x) > Tolerance
                || Mathf.Abs(volume.minimumY - inset.min.y) > Tolerance
                || Mathf.Abs(volume.maximumY - inset.max.y) > Tolerance
                || Mathf.Abs(volume.minimumZ - inset.min.z) > Tolerance
                || Mathf.Abs(volume.maximumZ - inset.max.z) > Tolerance)
            {
                throw new InvalidOperationException(string.Format(
                    CultureInfo.InvariantCulture,
                    "The surface end of {0} is a hatch, so its volume must be its square x {1:0.###} to {2:0.###} and z {3:0.###} to {4:0.###} inset by {5:0.###} m, "
                    + "from the ground up {6:0.###} m: x {7:0.###} to {8:0.###}, y {9:0.###} to {10:0.###}, and z {11:0.###} to {12:0.###}, "
                    + "not x {13:0.###} to {14:0.###}, y {15:0.###} to {16:0.###}, and z {17:0.###} to {18:0.###}.",
                    transitionId, square.xMin, square.xMax, square.yMin, square.yMax, CurbWidth, VolumeHeight,
                    inset.min.x, inset.max.x, inset.min.y, inset.max.y, inset.min.z, inset.max.z,
                    volume.minimumX, volume.maximumX, volume.minimumY, volume.maximumY, volume.minimumZ, volume.maximumZ));
            }

            var arrival = new Vector2(end.arrival.x, end.arrival.z);
            var beyondX = arrival.x < square.xMin || arrival.x > square.xMax;
            var beyondZ = arrival.y < square.yMin || arrival.y > square.yMax;
            if (beyondX == beyondZ)
            {
                throw new InvalidOperationException(string.Format(
                    CultureInfo.InvariantCulture,
                    "The surface end of {0} is a hatch, so its arrival ({1:0.###}, {2:0.###}) must lie beyond one side of its square x {3:0.###} to {4:0.###} "
                    + "and z {5:0.###} to {6:0.###}, within the square's width along that side.",
                    transitionId, arrival.x, arrival.y, square.xMin, square.xMax, square.yMin, square.yMax));
            }

            UndergroundRoomDirection openSide;
            if (beyondZ)
            {
                openSide = arrival.y > square.yMax ? UndergroundRoomDirection.North : UndergroundRoomDirection.South;
            }
            else
            {
                openSide = arrival.x > square.xMax ? UndergroundRoomDirection.East : UndergroundRoomDirection.West;
            }

            return new UndergroundRoomHatch(square, openSide, groundHeight);
        }

        // The pieces, measured along the axis toward the open side and across it: the square's
        // back edge and front edge on the first, its two edges and its middle on the second. Each
        // is named by its role, the curbs and the ladder's rails on the right or the left of
        // someone who steps in from the open side.
        private void PlacePieces()
        {
            var alongZ = OpenSide == UndergroundRoomDirection.North || OpenSide == UndergroundRoomDirection.South;
            var sign = OpenSide == UndergroundRoomDirection.North || OpenSide == UndergroundRoomDirection.East ? 1f : -1f;
            var low = alongZ ? Square.yMin : Square.xMin;
            var high = alongZ ? Square.yMax : Square.xMax;
            var back = sign > 0f ? low : high;
            var front = sign > 0f ? high : low;
            var acrossLow = alongZ ? Square.xMin : Square.yMin;
            var acrossHigh = alongZ ? Square.xMax : Square.yMax;
            var acrossMiddle = alongZ ? Square.center.x : Square.center.y;
            var width = alongZ ? Square.width : Square.height;

            // Seen from the open side, facing in, the right hand points along -across when the
            // low edge is on the right.
            var inward = -UndergroundRoomDirections.Plan(OpenSide);
            var right = new Vector2(inward.y, -inward.x);
            var lowIsRight = Vector2.Dot(right, alongZ ? Vector2.right : Vector2.up) < 0f;
            var lowSide = lowIsRight ? "Right" : "Left";
            var highSide = lowIsRight ? "Left" : "Right";

            Vector3 Point(float across, float y, float along) => alongZ ? new Vector3(across, y, along) : new Vector3(along, y, across);

            pieces.Add(new UndergroundRoomHatchPiece(
                "Opening",
                UndergroundRoomHatchPieceKind.Opening,
                new Vector3(Square.center.x, 0f, Square.center.y),
                new Vector3(Square.width, 0f, Square.height)));

            var curbOuter = back - (sign * CurbWidth);
            var sideMiddle = (curbOuter + front) * 0.5f;
            var sideLength = Mathf.Abs(front - curbOuter);
            var curbY = CurbHeight * 0.5f;
            pieces.Add(new UndergroundRoomHatchPiece(
                "Curb" + lowSide,
                UndergroundRoomHatchPieceKind.Curb,
                Point(acrossLow - (CurbWidth * 0.5f), curbY, sideMiddle),
                Point(CurbWidth, CurbHeight, sideLength)));
            pieces.Add(new UndergroundRoomHatchPiece(
                "CurbBack",
                UndergroundRoomHatchPieceKind.Curb,
                Point(acrossMiddle, curbY, back - (sign * (CurbWidth * 0.5f))),
                Point(width, CurbHeight, CurbWidth)));
            pieces.Add(new UndergroundRoomHatchPiece(
                "Curb" + highSide,
                UndergroundRoomHatchPieceKind.Curb,
                Point(acrossHigh + (CurbWidth * 0.5f), curbY, sideMiddle),
                Point(CurbWidth, CurbHeight, sideLength)));
            pieces.Add(new UndergroundRoomHatchPiece(
                "Sill",
                UndergroundRoomHatchPieceKind.Trim,
                Point(acrossMiddle, SillHeight * 0.5f, front + (sign * (CurbWidth * 0.5f))),
                Point(width + (CurbWidth * 2f), SillHeight, CurbWidth)));

            // The ladder's top rises above the square against the back curb.
            var ladder = back + (sign * (LadderRail * 0.5f));
            pieces.Add(new UndergroundRoomHatchPiece(
                "LadderRail" + lowSide,
                UndergroundRoomHatchPieceKind.Trim,
                Point(acrossMiddle - LadderRailOffset, LadderHeight * 0.5f, ladder),
                Point(LadderRail, LadderHeight, LadderRail)));
            pieces.Add(new UndergroundRoomHatchPiece(
                "LadderRail" + highSide,
                UndergroundRoomHatchPieceKind.Trim,
                Point(acrossMiddle + LadderRailOffset, LadderHeight * 0.5f, ladder),
                Point(LadderRail, LadderHeight, LadderRail)));
            for (var rung = 1; rung <= LadderRungs; rung++)
            {
                pieces.Add(new UndergroundRoomHatchPiece(
                    "LadderRung" + rung.ToString("00", CultureInfo.InvariantCulture),
                    UndergroundRoomHatchPieceKind.Trim,
                    Point(acrossMiddle, LadderRungSpacing * rung, ladder),
                    Point((LadderRailOffset * 2f) - LadderRail, LadderRungHeight, LadderRungDepth)));
            }
        }
    }

    internal enum UndergroundRoomHatchPieceKind
    {
        // The black square, a decal that does not collide.
        Opening,

        // A curb of timber that collides.
        Curb,

        // Timber that does not collide: the sill and the ladder's top.
        Trim
    }

    // A box of the hatch: its role, the end of its object's name, its center and its size, x and
    // z in world space and y above the World's ground height.
    internal readonly struct UndergroundRoomHatchPiece
    {
        public UndergroundRoomHatchPiece(string role, UndergroundRoomHatchPieceKind kind, Vector3 center, Vector3 size)
        {
            Role = role;
            Kind = kind;
            Center = center;
            Size = size;
        }

        public string Role { get; }

        public UndergroundRoomHatchPieceKind Kind { get; }

        public Vector3 Center { get; }

        public Vector3 Size { get; }
    }
}
