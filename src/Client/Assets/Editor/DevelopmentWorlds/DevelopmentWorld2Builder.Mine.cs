using System;
using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Worlds;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mmorpg.Client.Editor
{
    // The mine below the quarry, the underground place quarry-mine of world.json, and its two
    // ways out: the mine mouth in the quarry's east rock wall (quarry-mine-mouth) and a shaft
    // with a ladder up to the open ground in the World's south-east corner (quarry-mine-shaft).
    // The mine is a natural room: its ground is a terrain of 4 x 4 tiles whose heights come from
    // one height function of world X and Z, the floor of an open area of halls and passages,
    // and outside it the top of the rock, MineWallHeight higher, whose steep side is the wall.
    // The top itself is a terrain hole, so only the walls' sides are drawn and collide.
    // Its parts are the entry, a lit passage to a hall with pillars and a ledge up a ramp, a
    // dark passage that climbs to a hairpin bend, a chasm with a bridge, a side drift with Iron
    // Veins, and the shaft. Every coordinate is in world meters.
    public static partial class DevelopmentWorld2Builder
    {
        public const string MinePlaceId = "quarry-mine";
        public const string MineMouthTransitionId = "quarry-mine-mouth";
        public const string MineShaftTransitionId = "quarry-mine-shaft";

        // The groups of the mine, of its mouth below the quarry's group, and of the shaft's top,
        // and the prefixes of their objects' names.
        public const string MineGroupName = "QuarryMine";
        public const string MineMouthGroupName = "QuarryMineMouth";
        public const string MineShaftTopGroupName = "QuarryMineShaftTop";
        public const string MinePrefix = "Mine";
        public const string MineMouthPrefix = "MineMouth";
        public const string MineEntryPrefix = "MineEntry";
        public const string MineShaftPrefix = "MineShaft";
        public const string MineShaftTopPrefix = "MineShaftTop";

        // The top of the rock stands MineWallHeight above the floor beside it, and its side
        // rises over MineWallRise, steeper than 60 degrees even where two passages meet at a
        // sharp angle. The pillars and the ledge take their height from it. The outer
        // MineClosedRim of the place is always top of the rock.
        public const float MineWallHeight = 2.5f;
        public const float MineWallRise = 0.5f;
        public const float MineClosedRim = 3f;
        public const float MinePassageWidth = 5f;

        // The floor along a passage and its ramp is never steeper than these.
        public const float MinePassageSlopeDegrees = 20f;
        public const float MineRampSlopeDegrees = 25f;

        // The terrain: tiles of MineTileSize with a sample every 0.5 m, their origins at
        // MineTerrainBottom and MineTerrainHeight high, so the chasm can go deep.
        public const int MineTiles = 4;
        public const float MineTileSize = 32f;
        public const int MineHeightmapResolution = 65;
        public const float MineTerrainBottom = -20f;
        public const float MineTerrainHeight = 40f;
        private const int MineAlphamapResolution = 128;
        private const float MineSampleSpacing = 0.5f;
        private const int MineTerrainGroupingId = 2;

        // A cell steeper than this is painted as rock.
        private const float MineRockSteepnessDegrees = 40f;

        // The entry at the west edge, against whose west face the frame of quarry-mine-mouth's
        // end 1 stands.
        public const float MineEntryFloor = 4f;
        public static readonly Rect MineEntry = Rect.MinMaxRect(304f, 1061.5f, 315f, 1066.5f);

        // The hall with four pillars, and its ledge along the north wall, MineWallHeight above
        // the floor, reached by a ramp against the east wall.
        public const float MineHallFloor = 4f;
        public static readonly Rect MineHall = Rect.MinMaxRect(334f, 1034f, 362f, 1056f);
        public const float MineLedgeEdgeZ = 1051.25f;
        public static readonly Rect MineRamp = Rect.MinMaxRect(356.75f, 1044.25f, 362f, 1051.25f);
        public const float MinePillarSize = 1.6f;
        public static readonly Vector2[] MinePillars =
        {
            new Vector2(340f, 1039f), new Vector2(348f, 1039f), new Vector2(340f, 1046f), new Vector2(348f, 1046f)
        };

        // The side drift's room, a dead end with five Iron Veins on its flat floor.
        public const float MineDriftFloor = 2f;
        public static readonly Rect MineDriftRoom = Rect.MinMaxRect(362f, 1006f, 386f, 1018f);

        // The upper passages beyond the climb, and the shaft's room in the far north-east.
        public const float MineUpperFloor = 9f;
        public const float MineShaftFloor = 7f;
        public static readonly Rect MineShaftRoom = Rect.MinMaxRect(408f, 1110f, 422f, 1122f);

        // The chasm across the passage east of the hairpin, its bridge, the stone curbs on both
        // rims, and the bridge's rails, as high as the curbs. The deck lies on the floor 1 m
        // beyond each rim.
        public const float MineChasmWestX = 403.25f;
        public const float MineChasmEastX = 409.25f;
        public const float MineChasmDepth = 15f;
        public const float MineBridgeWestX = 402f;
        public const float MineBridgeEastX = 410.5f;
        public const float MineBridgeSouthZ = 1064.5f;
        public const float MineBridgeNorthZ = 1067.5f;
        public const float MineBridgeDeckTop = MineUpperFloor + 0.05f;
        private const float MineBridgeDeckThickness = 0.2f;
        public const float MineCurbHeight = 0.5f;
        public const float MineCurbWidth = 0.5f;
        public const float MineRailThickness = 0.1f;

        // A framed opening against a rock face: a black panel on the face, black cheeks that
        // make a niche MineNicheDepth deep in front of it, timber posts and a lintel at the
        // niche's mouth, and a black decal on its floor. The niche's floor is the transition
        // volume, MineNicheVolumeHeight high.
        public const float MineFrameWidth = 2.4f;
        public const float MineFrameHeight = 2.6f;
        public const float MineFramePost = 0.25f;
        public const float MineFrameLintel = 0.2f;
        public const float MineNicheDepth = 1.4f;
        public const float MineNicheVolumeHeight = 2.2f;
        private const float MinePanelThickness = 0.7f;

        // A terrain stores its heights in 16 bits, so a character on the mine's floor stands up
        // to a millimeter below the authored height; a volume on the terrain reaches this far
        // below the floor.
        public const float MineVolumeBelowFloor = 0.2f;

        // The middle of each frame's panel front on the floor, and the way the frame faces.
        public static readonly Vector3 MineMouthPanel = new Vector3(115.75f, 0f, -90f);
        public const float MineMouthYaw = 270f;
        public static readonly Vector3 MineEntryPanel = new Vector3(304.25f, MineEntryFloor, 1064f);
        public const float MineEntryYaw = 90f;
        public static readonly Vector3 MineShaftPanel = new Vector3(415f, MineShaftFloor, 1121.75f);
        public const float MineShaftYaw = 180f;

        // The shaft's top on the surface: a black square with a timber curb on its west, south,
        // and east sides and a low sill on its open north side, and a ladder's top. Its volume is
        // the square inset by 0.3 m.
        public static readonly Rect MineShaftTop = Rect.MinMaxRect(164f, -166f, 166f, -164f);
        private const float MineShaftTopSill = 0.06f;
        private const float MineShaftTopLadder = 1f;

        // The passages: center lines MinePassageWidth wide, with their floor's control points as
        // (distance along the line, height). The floor is flat before the first and after the
        // last point and eases between two points, never steeper than MinePassageSlopeDegrees.
        private static readonly MinePassage[] MinePassages =
        {
            // Lit, from the entry to the hall's west side.
            new MinePassage(
                "EntryToHall",
                new[] { new Vector2(313f, 1064f), new Vector2(326f, 1064f), new Vector2(326f, 1044.5f), new Vector2(336f, 1044.5f) },
                new Vector2(0f, MineEntryFloor)),

            // Dark, from the hall's east side north and up 5 m to the hairpin.
            new MinePassage(
                "Climb",
                new[] { new Vector2(360f, 1038f), new Vector2(380f, 1038f), new Vector2(380f, 1082f) },
                new Vector2(26f, MineHallFloor), new Vector2(50f, MineUpperFloor)),

            // The side drift, south from the climb's foot and down 2 m into its room.
            new MinePassage(
                "Drift",
                new[] { new Vector2(370f, 1038f), new Vector2(370f, 1016f) },
                new Vector2(6f, MineHallFloor), new Vector2(18f, MineDriftFloor)),

            // The hairpin turns 135 degrees back to the south-east.
            new MinePassage(
                "Hairpin",
                new[] { new Vector2(380f, 1082f), new Vector2(396f, 1066f) },
                new Vector2(0f, MineUpperFloor)),

            // East across the chasm.
            new MinePassage(
                "Chasm",
                new[] { new Vector2(396f, 1066f), new Vector2(416f, 1066f) },
                new Vector2(0f, MineUpperFloor)),

            // North and down 2 m to the shaft's room.
            new MinePassage(
                "ToShaft",
                new[] { new Vector2(416f, 1066f), new Vector2(416f, 1112f) },
                new Vector2(8f, MineUpperFloor), new Vector2(28f, MineShaftFloor))
        };

        // The passage across which the chasm lies.
        private const int MineChasmPassage = 4;

        private enum MineSampleKind
        {
            Open,
            Wall,
            Top
        }

        // The mine: its terrain, the hall's pillars, the chasm's bridge and curbs, the frames of
        // the entry and the shaft, and the torches of its lit part.
        private static void BuildQuarryMine(DevelopmentWorldBuilder builder)
        {
            var place = Place(builder.Manifest, MinePlaceId).bounds;
            if (!Mathf.Approximately(place.maximumX - place.minimumX, MineTiles * MineTileSize)
                || !Mathf.Approximately(place.maximumZ - place.minimumZ, MineTiles * MineTileSize))
            {
                throw new InvalidOperationException("The mine's tiles must cover its place exactly.");
            }

            var mine = builder.Group(builder.Environment, MineGroupName);
            var ground = new MineGround(place);
            ground.Validate();
            BuildMineTerrain(mine, place, ground);

            var palette = builder.Palette;
            for (var index = 0; index < MinePillars.Length; index++)
            {
                var pillar = MinePillars[index];
                var name = MinePrefix + "Pillar" + (index + 1).ToString("00");
                builder.Box(mine, name, new Vector3(pillar.x, MineHallFloor + (MineWallHeight * 0.5f), pillar.y),
                    new Vector3(MinePillarSize, MineWallHeight, MinePillarSize), palette.Rock);
                builder.VoidBox(mine, name + "Top", new Vector3(pillar.x, MineHallFloor + MineWallHeight + 0.01f, pillar.y),
                    new Vector3(MinePillarSize, 0.02f, MinePillarSize));
            }

            BuildMineChasm(builder, mine);

            var entry = MineFrame(
                builder, mine, MineEntryPrefix, MineEntryPanel, MineEntryYaw, false, false, MineVolumeBelowFloor, MineMouthTransitionId, 1);
            builder.NameOpening(MineMouthTransitionId, entry.Ground, TransitionOpeningKind.MineExit, entry.Area);
            var shaft = MineFrame(
                builder, mine, MineShaftPrefix, MineShaftPanel, MineShaftYaw, true, false, MineVolumeBelowFloor, MineShaftTransitionId, 0);
            builder.NameOpening(MineShaftTransitionId, shaft.Ground, TransitionOpeningKind.LadderUp, shaft.Area);

            // The lit part: one torch at the entry, one in the passage to the hall, and three in
            // the hall, the last above the ledge. Each sits on a wall face where the rock's side
            // reaches the torch's height; none in the drift or the far passages.
            MineTorch(builder, mine, MinePrefix + "Torch01", new Vector2(311f, MineEntry.yMax), Vector3.back, MineEntryFloor);
            MineTorch(builder, mine, MinePrefix + "Torch02", new Vector2(326f - (MinePassageWidth * 0.5f), 1050f), Vector3.right, MineEntryFloor);
            MineTorch(builder, mine, MinePrefix + "Torch03", new Vector2(344f, MineHall.yMin), Vector3.forward, MineHallFloor);
            MineTorch(builder, mine, MinePrefix + "Torch04", new Vector2(MineHall.xMax, 1042.5f), Vector3.left, MineHallFloor);
            MineTorch(builder, mine, MinePrefix + "Torch05", new Vector2(345f, MineHall.yMax), Vector3.back, MineHallFloor + MineWallHeight);
        }

        // Which 0.5 m cells of the mine's place, by column from the west and row from the south,
        // lie on the top of the rock, where the terrain is a hole.
        internal static bool[,] MineRockTopCells(WorldBoundsDocument place)
        {
            var ground = new MineGround(place);
            var cells = new bool[ground.Cells, ground.Cells];
            for (var z = 0; z < ground.Cells; z++)
            {
                for (var x = 0; x < ground.Cells; x++)
                {
                    cells[x, z] = ground.IsRockTop(x, z);
                }
            }

            return cells;
        }

        // The mine mouth against the inner face of the quarry's east rock wall.
        private static void BuildQuarryMineMouth(DevelopmentWorldBuilder builder, Transform quarry)
        {
            var mouth = builder.Group(quarry, MineMouthGroupName);
            var frame = MineFrame(builder, mouth, MineMouthPrefix, MineMouthPanel, MineMouthYaw, false, true, 0f, MineMouthTransitionId, 0);
            builder.NameOpening(MineMouthTransitionId, frame.Ground, TransitionOpeningKind.MineEntrance, frame.Area);
        }

        // The shaft's top on the open ground in the World's south-east corner, a
        // hatch: a black square with a timber curb higher than a step on three sides, open
        // toward +Z, a low sill on that side, and the top of the ladder against the south curb.
        private static void BuildQuarryMineShaftTop(DevelopmentWorldBuilder builder)
        {
            var top = builder.Group(builder.Environment, MineShaftTopGroupName);
            var wood = builder.Palette.Trunk;
            var square = MineShaftTop;
            DevelopmentWorldBuilder.CastNoShadows(
                builder.Decal(top, MineShaftTopPrefix + "Opening", square.center, square.size, builder.Palette.Void, 2));
            var south = square.yMin - HatchCurbWidth;
            var curbZ = (south + square.yMax) * 0.5f;
            var curbLength = square.yMax - south;
            builder.Box(top, MineShaftTopPrefix + "CurbWest",
                new Vector3(square.xMin - (HatchCurbWidth * 0.5f), HatchCurbHeight * 0.5f, curbZ),
                new Vector3(HatchCurbWidth, HatchCurbHeight, curbLength), wood);
            builder.Box(top, MineShaftTopPrefix + "CurbSouth",
                new Vector3(square.center.x, HatchCurbHeight * 0.5f, square.yMin - (HatchCurbWidth * 0.5f)),
                new Vector3(square.width, HatchCurbHeight, HatchCurbWidth), wood);
            builder.Box(top, MineShaftTopPrefix + "CurbEast",
                new Vector3(square.xMax + (HatchCurbWidth * 0.5f), HatchCurbHeight * 0.5f, curbZ),
                new Vector3(HatchCurbWidth, HatchCurbHeight, curbLength), wood);
            var outerWidth = square.width + (HatchCurbWidth * 2f);
            builder.Box(top, MineShaftTopPrefix + "Sill",
                new Vector3(square.center.x, MineShaftTopSill * 0.5f, square.yMax + (HatchCurbWidth * 0.5f)),
                new Vector3(outerWidth, MineShaftTopSill, HatchCurbWidth), wood, false);

            // The ladder's top rises above the square at its south side.
            const float railX = 0.42f;
            const float rail = 0.06f;
            var ladderZ = square.yMin + (rail * 0.5f);
            builder.Box(top, MineShaftTopPrefix + "LadderRailWest",
                new Vector3(square.center.x - railX, MineShaftTopLadder * 0.5f, ladderZ), new Vector3(rail, MineShaftTopLadder, rail), wood, false);
            builder.Box(top, MineShaftTopPrefix + "LadderRailEast",
                new Vector3(square.center.x + railX, MineShaftTopLadder * 0.5f, ladderZ), new Vector3(rail, MineShaftTopLadder, rail), wood, false);
            for (var rung = 1; rung <= 3; rung++)
            {
                builder.Box(top, MineShaftTopPrefix + "LadderRung" + rung.ToString("00"),
                    new Vector3(square.center.x, 0.3f * rung, ladderZ), new Vector3((railX * 2f) - rail, 0.05f, 0.04f), wood, false);
            }

            var volume = new Bounds();
            volume.SetMinMax(
                new Vector3(square.xMin + HatchCurbWidth, 0f, square.yMin + HatchCurbWidth),
                new Vector3(square.xMax - HatchCurbWidth, 2f, square.yMax - HatchCurbWidth));
            RequireVolume(builder.Manifest, MineShaftTransitionId, 1, volume);

            // The click area: the square with its curb, its sill, and the ladder's top.
            var area = new Bounds();
            area.SetMinMax(
                new Vector3(square.xMin - HatchCurbWidth, -OpeningAreaClearance, south),
                new Vector3(square.xMax + HatchCurbWidth, MineShaftTopLadder + OpeningAreaClearance, square.yMax + HatchCurbWidth));
            builder.NameOpening(MineShaftTransitionId, square.center, TransitionOpeningKind.LadderDown, area);
        }

        // The chasm's bridge: a wooden deck from floor to floor with rails along both sides, and
        // a stone curb on each rim from the deck's rails into the rock on both sides.
        private static void BuildMineChasm(DevelopmentWorldBuilder builder, Transform mine)
        {
            var wood = builder.Palette.Trunk;
            var masonry = builder.Palette.Masonry;
            var middleX = (MineBridgeWestX + MineBridgeEastX) * 0.5f;
            var length = MineBridgeEastX - MineBridgeWestX;
            builder.Box(mine, MinePrefix + "BridgeDeck",
                new Vector3(middleX, MineBridgeDeckTop - (MineBridgeDeckThickness * 0.5f), (MineBridgeSouthZ + MineBridgeNorthZ) * 0.5f),
                new Vector3(length, MineBridgeDeckThickness, MineBridgeNorthZ - MineBridgeSouthZ), wood);
            var railY = MineBridgeDeckTop + (MineCurbHeight * 0.5f);
            builder.Box(mine, MinePrefix + "BridgeRailSouth",
                new Vector3(middleX, railY, MineBridgeSouthZ + (MineRailThickness * 0.5f)),
                new Vector3(length, MineCurbHeight, MineRailThickness), wood);
            builder.Box(mine, MinePrefix + "BridgeRailNorth",
                new Vector3(middleX, railY, MineBridgeNorthZ - (MineRailThickness * 0.5f)),
                new Vector3(length, MineCurbHeight, MineRailThickness), wood);

            // Each curb runs from a rail 1 m into the rock, where the rock's side has risen above
            // it, and reaches 0.5 m below the floor.
            var passage = MinePassages[MineChasmPassage].Points[0].y;
            var half = MinePassageWidth * 0.5f;
            var southEnd = passage - half - 1f;
            var northEnd = passage + half + 1f;
            var curbBottom = MineUpperFloor - 0.5f;
            var curbTop = MineUpperFloor + MineCurbHeight;
            var curbs = new[]
            {
                ("West", MineChasmWestX - 0.25f - MineCurbWidth),
                ("East", MineChasmEastX + 0.25f)
            };
            foreach (var (side, westX) in curbs)
            {
                var x = westX + (MineCurbWidth * 0.5f);
                builder.Box(mine, MinePrefix + "ChasmCurb" + side + "South",
                    new Vector3(x, (curbBottom + curbTop) * 0.5f, (southEnd + MineBridgeSouthZ) * 0.5f),
                    new Vector3(MineCurbWidth, curbTop - curbBottom, MineBridgeSouthZ - southEnd), masonry);
                builder.Box(mine, MinePrefix + "ChasmCurb" + side + "North",
                    new Vector3(x, (curbBottom + curbTop) * 0.5f, (MineBridgeNorthZ + northEnd) * 0.5f),
                    new Vector3(MineCurbWidth, curbTop - curbBottom, northEnd - MineBridgeNorthZ), masonry);
            }
        }

        // A torch on a wall of the mine's rock, at the point of the open area's edge and facing
        // into the room along the normal. The rock's side reaches the torch's height this far
        // behind the edge, and the flame stands TorchArmLength in front of that.
        private static void MineTorch(DevelopmentWorldBuilder builder, Transform mine, string name, Vector2 edge, Vector3 normal, float floor)
        {
            var behindTheEdge = MineWallRise * TorchHeight / MineWallHeight;
            var flame = new Vector3(edge.x, floor + TorchHeight, edge.y) + (normal * (TorchArmLength - behindTheEdge));
            builder.WallTorch(mine, name, flame, normal, TorchArmLength, TorchColor, TorchRange, TorchIntensity);
        }

        private struct MineFramePlacement
        {
            public Vector2 Ground;
            public Bounds Area;
        }

        // A framed opening on the floor at the middle of its panel's front, facing out of the
        // rock along the yaw. Its niche's floor must be the volume of the transition's end, from
        // the given depth below the floor. The click area covers the panel, the cheeks, the
        // frame, the decal, and the ladder, from below the floor to above the frame. A frame in
        // daylight takes a rock casing around its niche, which is not part of the click area.
        // Underground the panel and the cheeks are drawn toward the niche only, like a room's
        // walls, so they hide nothing while the camera is behind the opening; in daylight the
        // casing covers them and they stand whole.
        private static MineFramePlacement MineFrame(
            DevelopmentWorldBuilder builder,
            Transform parent,
            string prefix,
            Vector3 panelFront,
            float yaw,
            bool ladder,
            bool rockCasing,
            float volumeBelowFloor,
            string transitionId,
            int endIndex)
        {
            var frame = builder.Group(parent, prefix + "Frame", panelFront, yaw);
            var wood = builder.Palette.Trunk;
            const float width = MineFrameWidth;
            const float height = MineFrameHeight;
            const float post = MineFramePost;
            const float depth = MineNicheDepth;
            var inside = width - (post * 2f);
            var side = (width - post) * 0.5f;
            GameObject Dark(string name, Vector3 center, Vector3 size, Vector3 towardNiche)
            {
                return rockCasing
                    ? builder.VoidBox(frame, name, center, size, true)
                    : DevelopmentWorldBuilder.CastNoShadows(builder.OneSidedBox(frame, name, center, size, towardNiche, builder.Palette.Void));
            }

            var pieces = new List<GameObject>
            {
                Dark(prefix + "Panel", new Vector3(0f, height * 0.5f, -MinePanelThickness * 0.5f),
                    new Vector3(width, height, MinePanelThickness), Vector3.forward),
                Dark(prefix + "CheekLeft", new Vector3(-side, height * 0.5f, depth * 0.5f),
                    new Vector3(post, height, depth), Vector3.right),
                Dark(prefix + "CheekRight", new Vector3(side, height * 0.5f, depth * 0.5f),
                    new Vector3(post, height, depth), Vector3.left),
                builder.Box(frame, prefix + "PostLeft", new Vector3(-side, (height - MineFrameLintel) * 0.5f, depth + (post * 0.5f)),
                    new Vector3(post, height - MineFrameLintel, post), wood),
                builder.Box(frame, prefix + "PostRight", new Vector3(side, (height - MineFrameLintel) * 0.5f, depth + (post * 0.5f)),
                    new Vector3(post, height - MineFrameLintel, post), wood),
                builder.Box(frame, prefix + "Lintel", new Vector3(0f, height - (MineFrameLintel * 0.5f), depth + (post * 0.5f)),
                    new Vector3(width, MineFrameLintel, post), wood, false),
                DevelopmentWorldBuilder.CastNoShadows(builder.Box(frame, prefix + "Floor", new Vector3(0f, 0.02f, depth * 0.5f),
                    new Vector3(inside, 0.02f, depth), builder.Palette.Void, false))
            };
            if (ladder)
            {
                const float railX = 0.42f;
                const float rail = 0.06f;
                const float ladderZ = 0.04f;
                pieces.Add(builder.Box(frame, prefix + "LadderRailLeft", new Vector3(-railX, height * 0.5f, ladderZ),
                    new Vector3(rail, height, rail), wood, false));
                pieces.Add(builder.Box(frame, prefix + "LadderRailRight", new Vector3(railX, height * 0.5f, ladderZ),
                    new Vector3(rail, height, rail), wood, false));
                for (var rung = 1; rung * 0.3f < height - 0.1f; rung++)
                {
                    pieces.Add(builder.Box(frame, prefix + "LadderRung" + rung.ToString("00"), new Vector3(0f, rung * 0.3f, ladderZ),
                        new Vector3((railX * 2f) - rail, 0.05f, 0.04f), wood, false));
                }
            }

            if (rockCasing)
            {
                // Rock around the niche's sides and over it, so in daylight the opening reads as
                // a mouth in an outcrop of the rock face and not as a black box. It has no
                // collider: the panel and the cheeks inside it collide.
                const float casing = 0.4f;
                var rock = builder.Palette.Rock;
                var casingLength = MinePanelThickness + depth;
                var casingZ = (depth - MinePanelThickness) * 0.5f;
                var casingSide = (width + casing) * 0.5f;
                builder.Box(frame, prefix + "CasingLeft", new Vector3(-casingSide, (height + casing) * 0.5f, casingZ),
                    new Vector3(casing, height + casing, casingLength), rock, false);
                builder.Box(frame, prefix + "CasingRight", new Vector3(casingSide, (height + casing) * 0.5f, casingZ),
                    new Vector3(casing, height + casing, casingLength), rock, false);
                builder.Box(frame, prefix + "CasingTop", new Vector3(0f, height + (casing * 0.5f), casingZ),
                    new Vector3(width, casing, casingLength), rock, false);
            }

            var rotation = Quaternion.Euler(0f, yaw, 0f);
            var volume = new Bounds(panelFront + (rotation * new Vector3(0f, MineNicheVolumeHeight * 0.5f, depth * 0.5f)), Vector3.zero);
            volume.Encapsulate(panelFront + (rotation * new Vector3(-inside * 0.5f, -volumeBelowFloor, 0f)));
            volume.Encapsulate(panelFront + (rotation * new Vector3(inside * 0.5f, MineNicheVolumeHeight, depth)));
            RequireVolume(builder.Manifest, transitionId, endIndex, volume);

            var area = pieces[0].GetComponent<Renderer>().bounds;
            foreach (var piece in pieces)
            {
                area.Encapsulate(piece.GetComponent<Renderer>().bounds);
            }

            area.SetMinMax(
                new Vector3(area.min.x, panelFront.y - OpeningAreaClearance, area.min.z),
                new Vector3(area.max.x, panelFront.y + height + OpeningAreaClearance, area.max.z));
            return new MineFramePlacement
            {
                Ground = new Vector2(volume.center.x, volume.center.z),
                Area = area
            };
        }

        // Fails the rebuild unless the transition end's volume in world.json is the expected box.
        private static void RequireVolume(WorldManifestDocument manifest, string transitionId, int endIndex, Bounds expected)
        {
            foreach (var transition in manifest.transitions)
            {
                if (!string.Equals(transition.id, transitionId, StringComparison.Ordinal))
                {
                    continue;
                }

                var volume = transition.ends[endIndex].volume;
                const float tolerance = 0.01f;
                if (Mathf.Abs(volume.minimumX - expected.min.x) > tolerance
                    || Mathf.Abs(volume.maximumX - expected.max.x) > tolerance
                    || Mathf.Abs(volume.minimumY - expected.min.y) > tolerance
                    || Mathf.Abs(volume.maximumY - expected.max.y) > tolerance
                    || Mathf.Abs(volume.minimumZ - expected.min.z) > tolerance
                    || Mathf.Abs(volume.maximumZ - expected.max.z) > tolerance)
                {
                    throw new InvalidOperationException(
                        "The volume of " + transitionId + " end " + endIndex + " must be " + expected.min + " to " + expected.max + ".");
                }

                return;
            }

            throw new InvalidOperationException("World '" + manifest.worldId + "' has no transition '" + transitionId + "'.");
        }

        // The terrain tiles, each with its terrain data asset, their heights from the mine's
        // ground, a hole on every cell of the rock's top, and the floor, rock, and black layers
        // painted per cell; neighbors join them without a seam.
        private static void BuildMineTerrain(Transform mine, WorldBoundsDocument place, MineGround ground)
        {
            EnsureTerrainDirectory();

            // The black layer has no albedo and is fully metallic, so it has neither a diffuse nor a
            // specular answer to any light and stays as black as the dark beyond the place.
            var layers = new[]
            {
                CreateOrUpdateTerrainLayer("TL_DevelopmentWorld2_MineFloor", new Color(0.40f, 0.35f, 0.29f)),
                CreateOrUpdateTerrainLayer("TL_DevelopmentWorld2_Rock", RockLayerColor),
                CreateOrUpdateTerrainLayer("TL_DevelopmentWorld2_MineBlack", Color.black, 1f)
            };
            var cellLayers = ground.PaintCells();
            var tiles = new Terrain[MineTiles, MineTiles];
            var cellsPerTile = MineHeightmapResolution - 1;
            for (var tileZ = 0; tileZ < MineTiles; tileZ++)
            {
                for (var tileX = 0; tileX < MineTiles; tileX++)
                {
                    var data = CreateOrUpdateMineTerrainData(tileX, tileZ, ground, cellLayers, layers);
                    var terrainObject = Terrain.CreateTerrainGameObject(data);
                    terrainObject.name = MinePrefix + "Terrain_" + tileX + "_" + tileZ;
                    terrainObject.transform.SetParent(mine, false);
                    terrainObject.transform.localPosition = new Vector3(
                        place.minimumX + (tileX * MineTileSize),
                        MineTerrainBottom,
                        place.minimumZ + (tileZ * MineTileSize));
                    var terrain = terrainObject.GetComponent<Terrain>();
                    if (GraphicsSettings.currentRenderPipeline != null)
                    {
                        terrain.materialTemplate = GraphicsSettings.currentRenderPipeline.defaultTerrainMaterial;
                    }

                    terrain.groupingID = MineTerrainGroupingId;
                    terrain.allowAutoConnect = true;
                    terrain.heightmapPixelError = 1f;
                    tiles[tileX, tileZ] = terrain;
                }
            }

            if (cellsPerTile * MineTiles != ground.Cells)
            {
                throw new InvalidOperationException("The mine's tiles must hold its ground's cells exactly.");
            }

            for (var tileZ = 0; tileZ < MineTiles; tileZ++)
            {
                for (var tileX = 0; tileX < MineTiles; tileX++)
                {
                    tiles[tileX, tileZ].SetNeighbors(
                        tileX > 0 ? tiles[tileX - 1, tileZ] : null,
                        tileZ < MineTiles - 1 ? tiles[tileX, tileZ + 1] : null,
                        tileX < MineTiles - 1 ? tiles[tileX + 1, tileZ] : null,
                        tileZ > 0 ? tiles[tileX, tileZ - 1] : null);
                }
            }
        }

        private static TerrainData CreateOrUpdateMineTerrainData(
            int tileX,
            int tileZ,
            MineGround ground,
            int[,] cellLayers,
            TerrainLayer[] layers)
        {
            var name = "TD_DevelopmentWorld2_Mine_" + tileX + "_" + tileZ;
            var path = TerrainDirectory + "/" + name + ".asset";
            var data = AssetDatabase.LoadAssetAtPath<TerrainData>(path);
            if (data == null)
            {
                data = new TerrainData
                {
                    name = name
                };
                AssetDatabase.CreateAsset(data, path);
            }

            data.heightmapResolution = MineHeightmapResolution;
            data.alphamapResolution = MineAlphamapResolution;
            data.size = new Vector3(MineTileSize, MineTerrainHeight, MineTileSize);

            // Neighboring tiles share their edge samples, so they meet without a seam.
            var cellsPerTile = MineHeightmapResolution - 1;
            var firstX = tileX * cellsPerTile;
            var firstZ = tileZ * cellsPerTile;
            var heights = new float[MineHeightmapResolution, MineHeightmapResolution];
            for (var z = 0; z < MineHeightmapResolution; z++)
            {
                for (var x = 0; x < MineHeightmapResolution; x++)
                {
                    heights[z, x] = (ground.Height(firstX + x, firstZ + z) - MineTerrainBottom) / MineTerrainHeight;
                }
            }

            data.SetHeights(0, 0, heights);

            // Every cell on the top of the rock is a hole, one per heightmap cell, so nothing of
            // the rock stands over its walls: a wall on the camera's side hides no floor, and a
            // click reaches the floor behind it. The steep sides stay.
            if (data.holesResolution != cellsPerTile)
            {
                throw new InvalidOperationException("The mine's terrain holes must match its heightmap cells.");
            }

            var solid = new bool[cellsPerTile, cellsPerTile];
            for (var z = 0; z < cellsPerTile; z++)
            {
                for (var x = 0; x < cellsPerTile; x++)
                {
                    solid[z, x] = !ground.IsRockTop(firstX + x, firstZ + z);
                }
            }

            data.SetHoles(0, 0, solid);
            data.terrainLayers = layers;

            // Each 0.5 m cell holds texelsPerCell by texelsPerCell texels of its layer.
            var texelsPerCell = MineAlphamapResolution / cellsPerTile;
            var alphamaps = new float[MineAlphamapResolution, MineAlphamapResolution, layers.Length];
            for (var z = 0; z < MineAlphamapResolution; z++)
            {
                for (var x = 0; x < MineAlphamapResolution; x++)
                {
                    alphamaps[z, x, cellLayers[firstX + (x / texelsPerCell), firstZ + (z / texelsPerCell)]] = 1f;
                }
            }

            data.SetAlphamaps(0, 0, alphamaps);
            EditorUtility.SetDirty(data);
            return data;
        }

        // A passage of the mine: its center line and its floor's control points.
        private sealed class MinePassage
        {
            public MinePassage(string name, Vector2[] points, params Vector2[] floor)
            {
                Name = name;
                Points = points;
                Floor = floor;
            }

            public string Name { get; }

            public Vector2[] Points { get; }

            public Vector2[] Floor { get; }

            // The distance from the center line, and the floor height where it is nearest.
            public float Distance(Vector2 point, out float floor)
            {
                var best = float.MaxValue;
                var station = 0f;
                var travelled = 0f;
                for (var index = 0; index < Points.Length - 1; index++)
                {
                    var from = Points[index];
                    var along = Points[index + 1] - from;
                    var length = along.magnitude;
                    var t = Mathf.Clamp01(Vector2.Dot(point - from, along) / (length * length));
                    var distance = Vector2.Distance(point, from + (along * t));
                    if (distance < best)
                    {
                        best = distance;
                        station = travelled + (t * length);
                    }

                    travelled += length;
                }

                floor = FloorAt(station);
                return best;
            }

            private float FloorAt(float station)
            {
                if (station <= Floor[0].x)
                {
                    return Floor[0].y;
                }

                for (var index = 0; index < Floor.Length - 1; index++)
                {
                    if (station <= Floor[index + 1].x)
                    {
                        var t = (station - Floor[index].x) / (Floor[index + 1].x - Floor[index].x);
                        return Mathf.Lerp(Floor[index].y, Floor[index + 1].y, t * t * (3f - (2f * t)));
                    }
                }

                return Floor[Floor.Length - 1].y;
            }
        }

        // The mine's ground on one grid of samples 0.5 m apart over the whole place: which part
        // of the open area is nearest to each sample, how far outside it the sample lies, and
        // the height that follows. A rectangle's floor is read where the rectangle is nearest, a
        // passage's where its center line is nearest, so the rock's top follows the floor.
        private sealed class MineGround
        {
            private readonly WorldBoundsDocument place;
            private readonly float[,] heights;
            private readonly MineSampleKind[,] kinds;
            private readonly bool[,] chasm;

            public MineGround(WorldBoundsDocument place)
            {
                this.place = place;
                Cells = Mathf.RoundToInt((place.maximumX - place.minimumX) / MineSampleSpacing);
                var samples = Cells + 1;
                heights = new float[samples, samples];
                kinds = new MineSampleKind[samples, samples];
                chasm = new bool[samples, samples];
                for (var z = 0; z < samples; z++)
                {
                    for (var x = 0; x < samples; x++)
                    {
                        var point = Position(x, z);
                        var distance = NearestPart(point, out var floor, out var part);
                        if (distance <= 0f)
                        {
                            kinds[x, z] = MineSampleKind.Open;
                            chasm[x, z] = part == MineChasmPassage && point.x > MineChasmWestX && point.x < MineChasmEastX;
                            heights[x, z] = chasm[x, z] ? floor - MineChasmDepth : floor;
                        }
                        else
                        {
                            kinds[x, z] = distance >= MineWallRise ? MineSampleKind.Top : MineSampleKind.Wall;
                            heights[x, z] = floor + (MineWallHeight * Mathf.Clamp01(distance / MineWallRise));
                        }
                    }
                }
            }

            public int Cells { get; }

            public float Height(int x, int z)
            {
                return heights[x, z];
            }

            // Fails the rebuild unless the ground keeps the rules of an underground terrain room:
            // the outer rim is top of the rock, the floor between two open samples rises no
            // steeper than a passage or the ramp allows apart from the ledge's edge and the
            // ramp's side, the chasm is deep enough, and every height fits the terrain.
            public void Validate()
            {
                var samples = Cells + 1;
                var passageRise = MineSampleSpacing * Mathf.Tan(MinePassageSlopeDegrees * Mathf.Deg2Rad);
                var rampRise = MineSampleSpacing * Mathf.Tan(MineRampSlopeDegrees * Mathf.Deg2Rad);
                for (var z = 0; z < samples; z++)
                {
                    for (var x = 0; x < samples; x++)
                    {
                        var point = Position(x, z);
                        var height = heights[x, z];
                        if (height < MineTerrainBottom || height > MineTerrainBottom + MineTerrainHeight)
                        {
                            throw new InvalidOperationException("The mine's ground at " + point + " lies outside its terrain's height.");
                        }

                        var rim = Mathf.Min(
                            Mathf.Min(point.x - place.minimumX, place.maximumX - point.x),
                            Mathf.Min(point.y - place.minimumZ, place.maximumZ - point.y));
                        if (rim <= MineClosedRim && kinds[x, z] != MineSampleKind.Top)
                        {
                            throw new InvalidOperationException("The mine's outer rim at " + point + " is not top of the rock.");
                        }

                        if (chasm[x, z] && height > MineUpperFloor - 14f)
                        {
                            throw new InvalidOperationException("The mine's chasm at " + point + " is not 14 m deep.");
                        }

                        if (x + 1 < samples)
                        {
                            CheckFloorStep(x, z, x + 1, z, passageRise, rampRise);
                        }

                        if (z + 1 < samples)
                        {
                            CheckFloorStep(x, z, x, z + 1, passageRise, rampRise);
                        }
                    }
                }
            }

            // The layer of every cell: black where the chasm or the rock's top is, rock where
            // the cell is steep, and floor elsewhere in the open area.
            public int[,] PaintCells()
            {
                var steep = MineSampleSpacing * Mathf.Tan(MineRockSteepnessDegrees * Mathf.Deg2Rad);
                var layers = new int[Cells, Cells];
                for (var z = 0; z < Cells; z++)
                {
                    for (var x = 0; x < Cells; x++)
                    {
                        var anyChasm = false;
                        var anyOpen = false;
                        var lowest = float.MaxValue;
                        var highest = float.MinValue;
                        for (var corner = 0; corner < 4; corner++)
                        {
                            var cornerX = x + (corner & 1);
                            var cornerZ = z + (corner >> 1);
                            anyChasm |= chasm[cornerX, cornerZ];
                            anyOpen |= kinds[cornerX, cornerZ] == MineSampleKind.Open;
                            lowest = Mathf.Min(lowest, heights[cornerX, cornerZ]);
                            highest = Mathf.Max(highest, heights[cornerX, cornerZ]);
                        }

                        if (anyChasm || IsRockTop(x, z))
                        {
                            layers[x, z] = 2;
                        }
                        else
                        {
                            layers[x, z] = anyOpen && highest - lowest <= steep ? 0 : 1;
                        }
                    }
                }

                return layers;
            }

            // Whether the cell lies on the top of the rock: all four of its corners do. The
            // terrain leaves such a cell out as a hole.
            public bool IsRockTop(int x, int z)
            {
                return kinds[x, z] == MineSampleKind.Top
                    && kinds[x + 1, z] == MineSampleKind.Top
                    && kinds[x, z + 1] == MineSampleKind.Top
                    && kinds[x + 1, z + 1] == MineSampleKind.Top;
            }

            private void CheckFloorStep(int x, int z, int nextX, int nextZ, float passageRise, float rampRise)
            {
                if (kinds[x, z] != MineSampleKind.Open || kinds[nextX, nextZ] != MineSampleKind.Open
                    || chasm[x, z] || chasm[nextX, nextZ])
                {
                    return;
                }

                var first = Position(x, z);
                var second = Position(nextX, nextZ);
                var rise = Mathf.Abs(heights[x, z] - heights[nextX, nextZ]);
                var allowed = passageRise;
                if (InHall(first) && InHall(second))
                {
                    var acrossTheLedge = Crosses(first.y, second.y, MineLedgeEdgeZ) && first.x < MineRamp.xMin;
                    var acrossTheRampSide = Crosses(first.x, second.x, MineRamp.xMin)
                        && first.y > MineRamp.yMin && first.y < MineRamp.yMax;
                    allowed = acrossTheLedge || acrossTheRampSide ? MineWallHeight + 0.001f : rampRise;
                }

                if (rise > allowed)
                {
                    throw new InvalidOperationException(
                        "The mine's floor rises " + rise + " m between " + first + " and " + second + ".");
                }
            }

            // In the hall or on its edge.
            private static bool InHall(Vector2 point)
            {
                return point.x >= MineHall.xMin && point.x <= MineHall.xMax && point.y >= MineHall.yMin && point.y <= MineHall.yMax;
            }

            private static bool Crosses(float first, float second, float line)
            {
                return (first - line) * (second - line) < 0f;
            }

            private Vector2 Position(int x, int z)
            {
                return new Vector2(place.minimumX + (x * MineSampleSpacing), place.minimumZ + (z * MineSampleSpacing));
            }

            // The signed distance from the open area, negative inside, with the floor of the
            // nearest part and its index among the passages, or -1 for a rectangle.
            private static float NearestPart(Vector2 point, out float floor, out int part)
            {
                var best = RectangleDistance(point, MineEntry);
                floor = MineEntryFloor;
                part = -1;
                Consider(RectangleDistance(point, MineHall), HallFloor(Clamp(point, MineHall)), -1, ref best, ref floor, ref part);
                Consider(RectangleDistance(point, MineDriftRoom), MineDriftFloor, -1, ref best, ref floor, ref part);
                Consider(RectangleDistance(point, MineShaftRoom), MineShaftFloor, -1, ref best, ref floor, ref part);
                for (var index = 0; index < MinePassages.Length; index++)
                {
                    var distance = MinePassages[index].Distance(point, out var passageFloor) - (MinePassageWidth * 0.5f);
                    Consider(distance, passageFloor, index, ref best, ref floor, ref part);
                }

                return best;
            }

            private static void Consider(float distance, float partFloor, int index, ref float best, ref float floor, ref int part)
            {
                if (distance < best)
                {
                    best = distance;
                    floor = partFloor;
                    part = index;
                }
            }

            // The hall's floor, the ledge along its north wall, and the ramp up to the ledge.
            private static float HallFloor(Vector2 point)
            {
                if (point.y >= MineLedgeEdgeZ)
                {
                    return MineHallFloor + MineWallHeight;
                }

                if (point.x >= MineRamp.xMin && point.y >= MineRamp.yMin)
                {
                    return MineHallFloor + (MineWallHeight * (point.y - MineRamp.yMin) / MineRamp.height);
                }

                return MineHallFloor;
            }

            private static Vector2 Clamp(Vector2 point, Rect rectangle)
            {
                return new Vector2(
                    Mathf.Clamp(point.x, rectangle.xMin, rectangle.xMax),
                    Mathf.Clamp(point.y, rectangle.yMin, rectangle.yMax));
            }

            private static float RectangleDistance(Vector2 point, Rect rectangle)
            {
                var outsideX = Mathf.Max(rectangle.xMin - point.x, point.x - rectangle.xMax);
                var outsideZ = Mathf.Max(rectangle.yMin - point.y, point.y - rectangle.yMax);
                var outside = new Vector2(Mathf.Max(outsideX, 0f), Mathf.Max(outsideZ, 0f)).magnitude;
                return outside > 0f ? outside : Mathf.Max(outsideX, outsideZ);
            }
        }
    }
}
