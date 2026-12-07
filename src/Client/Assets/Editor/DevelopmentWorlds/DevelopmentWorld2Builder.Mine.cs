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
    // The top itself is a terrain hole, so only the walls' sides collide. The terrain is the
    // collision only and is not drawn: meshes generated from the same heights draw the floor.
    // What stands on the terrain is the mine's model from Blender, art/Underground/QuarryMine, which
    // tools/art/blender/underground_build/quarry_mine.py builds from the plan in mine_plan.py:
    // the rock's face along the open area, the pillars, the bridge and the chasm's curbs, the
    // timber of the framed openings and of the sets along the passages, and the torches. The
    // plan mirrors the constants and MineGround here. Its parts are the entry, a lit passage to a
    // hall with pillars and a ledge up a ramp, a dark passage that climbs to a hairpin bend, a
    // chasm with a bridge, a side drift with Iron Veins, and the shaft. Every coordinate is in
    // world meters.
    public static partial class DevelopmentWorld2Builder
    {
        public const string MinePlaceId = "quarry-mine";
        public const string MineMouthTransitionId = "quarry-mine-mouth";
        public const string MineShaftTransitionId = "quarry-mine-shaft";

        // The model of what stands on the mine's terrain, an underground room of the art
        // pipeline without walls.
        public const string MineAsset = "art/Underground/QuarryMine";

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
        // MineTerrainBottom and MineTerrainHeight high, so the chasm can go deep. It is not
        // drawn, so its terrain data holds no layers and the smallest paint a terrain allows.
        public const int MineTiles = 4;
        public const float MineTileSize = 32f;
        public const int MineHeightmapResolution = 65;
        public const float MineTerrainBottom = -20f;
        public const float MineTerrainHeight = 40f;
        private const int MineSmallestAlphamapResolution = 16;
        private const float MineSampleSpacing = 0.5f;

        // A step of the rock's foot line is cut straight over at most this length, as STEP_CUT
        // of mine_plan.py. Grid points are exact; MineFootTolerance only absorbs rounding.
        private const float MineStepCut = 2f * MineSampleSpacing;
        private const float MineFootTolerance = 1e-4f;

        // A cell of the open area steeper than this, at the ledge's edge or the ramp's side, is
        // no floor.
        private const float MineSteepDegrees = 40f;

        // The entry at the west edge, against whose west face the frame of quarry-mine-mouth's
        // end 1 stands.
        public const float MineEntryFloor = 4f;
        public static readonly Rect MineEntry = Rect.MinMaxRect(304f, 1061.5f, 315f, 1066.5f);

        // The hall with four pillars, and its ledge along the north wall, MineWallHeight above
        // the floor, reached by a ramp against the east wall. The pillars are the model's; they
        // mirror PILLARS and PILLAR_SIZE of mine_plan.py, and the builder closes each one's top
        // in black.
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

        // The chasm across the passage east of the hairpin, and the top of the model's bridge
        // over it, which lies on the floor beyond each rim. These mirror CHASM_WEST, CHASM_EAST,
        // CHASM_DEPTH, and BRIDGE_TOP of mine_plan.py.
        public const float MineChasmWestX = 403.25f;
        public const float MineChasmEastX = 409.25f;
        public const float MineChasmDepth = 15f;
        public const float MineBridgeDeckTop = MineUpperFloor + 0.05f;

        // A framed opening against a rock face: a black panel on the face, black cheeks that
        // make a niche MineNicheDepth deep in front of it, timber posts and a lintel at the
        // niche's mouth, and a black decal on its floor. The niche's floor is the transition
        // volume, MineNicheVolumeHeight high. Inside the mine the model holds the timber; these
        // mirror FRAME_WIDTH, FRAME_HEIGHT, FRAME_POST, FRAME_LINTEL, and NICHE_DEPTH of
        // mine_plan.py.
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

        // The middle of each frame's panel front on the floor, and the way the frame faces. The
        // entry's and the shaft's mirror ENTRY_FRAME and SHAFT_FRAME of mine_plan.py.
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

        // What a 0.5 m cell of the mine's terrain is, from its four samples, in this order: a
        // cell with a sample in the chasm, a cell with a sample outside the open area (the
        // rock's rising side or its top), floor, or a steep cell of the open area, steep across X
        // (the ramp's side), across Z (the ledge's edge), or else a corner of the two.
        internal enum MineCellKind
        {
            Floor,
            Chasm,
            Rock,
            SteepAcrossX,
            SteepAcrossZ,
            SteepCorner
        }

        // The mine: its terrain, its floor, the model on it, the black tops of the model's
        // pillars, and the dark of the entry's and the shaft's frames, whose timber is the model's.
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
            var tiles = BuildMineTerrain(mine, place, ground);
            BuildMineFloor(mine, place, ground, tiles, builder.Palette.MineFloor);

            // The model's root stands on the place's south-west corner on the World's ground
            // height, as the plan's origin does. It brings the lit part's five torches; none
            // stands in the drift or the far passages.
            PlaceRoomModel(mine, MineAsset, place, false);

            // Each pillar's top is black, as the rock's top beside it is a hole.
            for (var index = 0; index < MinePillars.Length; index++)
            {
                var pillar = MinePillars[index];
                builder.VoidBox(mine, MinePrefix + "Pillar" + (index + 1).ToString("00") + "Top",
                    new Vector3(pillar.x, MineHallFloor + MineWallHeight + 0.01f, pillar.y),
                    new Vector3(MinePillarSize, 0.02f, MinePillarSize));
            }

            var entry = MineFrame(builder, mine, MineEntryPrefix, MineEntryPanel, MineEntryYaw, false, MineVolumeBelowFloor, MineMouthTransitionId, 1);
            builder.NameOpening(MineMouthTransitionId, entry.Ground, TransitionOpeningKind.MineExit, entry.Area);
            var shaft = MineFrame(builder, mine, MineShaftPrefix, MineShaftPanel, MineShaftYaw, false, MineVolumeBelowFloor, MineShaftTransitionId, 0);
            builder.NameOpening(MineShaftTransitionId, shaft.Ground, TransitionOpeningKind.LadderUp, shaft.Area);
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

        // The kind of every 0.5 m cell of the mine's place, by column from the west and row from
        // the south. Only a floor cell is drawn.
        internal static MineCellKind[,] MineCells(WorldBoundsDocument place)
        {
            return new MineGround(place).CellKinds();
        }

        // The foot lines of the rock's side in world X and Z, closed, with the open area on their
        // left: the line the model's rock face stands on, and where the drawn floor ends.
        internal static List<Vector2[]> MineFootLines(WorldBoundsDocument place)
        {
            var origin = new Vector2(place.minimumX, place.minimumZ);
            var lines = new MineGround(place).FootLines(out _);
            foreach (var line in lines)
            {
                for (var index = 0; index < line.Length; index++)
                {
                    line[index] += origin;
                }
            }

            return lines;
        }

        // The mine mouth against the inner face of the quarry's east rock wall.
        private static void BuildQuarryMineMouth(DevelopmentWorldBuilder builder, Transform quarry)
        {
            var mouth = builder.Group(quarry, MineMouthGroupName);
            var frame = MineFrame(builder, mouth, MineMouthPrefix, MineMouthPanel, MineMouthYaw, true, 0f, MineMouthTransitionId, 0);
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

        private struct MineFramePlacement
        {
            public Vector2 Ground;
            public Bounds Area;
        }

        // A framed opening on the floor at the middle of its panel's front, facing out of the
        // rock along the yaw: the black panel, cheeks, and floor decal. Its niche's floor must be
        // the volume of the transition's end, from the given depth below the floor. Underground
        // the mine's model holds the timber at the niche's mouth and the shaft's ladder, and the
        // panel and the cheeks are drawn toward the niche only, like a room's walls, so they hide
        // nothing while the camera is behind the opening. The mouth in daylight builds its own
        // timber and a rock casing around its niche, which covers the panel and the cheeks, so
        // they stand whole. The click area covers the panel as it is drawn, the cheeks, the
        // timber, and the floor, from below the floor to above the frame, but not the casing.
        private static MineFramePlacement MineFrame(
            DevelopmentWorldBuilder builder,
            Transform parent,
            string prefix,
            Vector3 panelFront,
            float yaw,
            bool inDaylight,
            float volumeBelowFloor,
            string transitionId,
            int endIndex)
        {
            var frame = builder.Group(parent, prefix + "Frame", panelFront, yaw);
            const float width = MineFrameWidth;
            const float height = MineFrameHeight;
            const float post = MineFramePost;
            const float depth = MineNicheDepth;
            var inside = width - (post * 2f);
            var side = (width - post) * 0.5f;
            void Dark(string name, Vector3 center, Vector3 size, Vector3 towardNiche)
            {
                if (inDaylight)
                {
                    builder.VoidBox(frame, name, center, size, true);
                }
                else
                {
                    DevelopmentWorldBuilder.CastNoShadows(builder.OneSidedBox(frame, name, center, size, towardNiche, builder.Palette.Void));
                }
            }

            Dark(prefix + "Panel", new Vector3(0f, height * 0.5f, -MinePanelThickness * 0.5f),
                new Vector3(width, height, MinePanelThickness), Vector3.forward);
            Dark(prefix + "CheekLeft", new Vector3(-side, height * 0.5f, depth * 0.5f), new Vector3(post, height, depth), Vector3.right);
            Dark(prefix + "CheekRight", new Vector3(side, height * 0.5f, depth * 0.5f), new Vector3(post, height, depth), Vector3.left);
            DevelopmentWorldBuilder.CastNoShadows(builder.Box(frame, prefix + "Floor", new Vector3(0f, 0.02f, depth * 0.5f),
                new Vector3(inside, 0.02f, depth), builder.Palette.Void, false));

            if (inDaylight)
            {
                var wood = builder.Palette.Trunk;
                builder.Box(frame, prefix + "PostLeft", new Vector3(-side, (height - MineFrameLintel) * 0.5f, depth + (post * 0.5f)),
                    new Vector3(post, height - MineFrameLintel, post), wood);
                builder.Box(frame, prefix + "PostRight", new Vector3(side, (height - MineFrameLintel) * 0.5f, depth + (post * 0.5f)),
                    new Vector3(post, height - MineFrameLintel, post), wood);
                builder.Box(frame, prefix + "Lintel", new Vector3(0f, height - (MineFrameLintel * 0.5f), depth + (post * 0.5f)),
                    new Vector3(width, MineFrameLintel, post), wood, false);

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

            // The panel is drawn whole in daylight and on its front only underground; the
            // timber reaches the niche's mouth, MineFramePost beyond the cheeks.
            var back = inDaylight ? -MinePanelThickness : 0f;
            var area = new Bounds(panelFront + (rotation * new Vector3(-width * 0.5f, -OpeningAreaClearance, back)), Vector3.zero);
            area.Encapsulate(panelFront + (rotation * new Vector3(width * 0.5f, height + OpeningAreaClearance, depth + post)));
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

        // The terrain tiles, the mine's collision: each a TerrainCollider with its terrain data
        // asset, its heights from the mine's ground, and a hole on every cell of the rock's top.
        // Neighbors share their edge samples, so they meet without a seam. No Terrain draws
        // them: a terrain's rising side would stand over the floor wherever the triangles of
        // its stepped samples do not face along the rock, and back-face culling would not hide
        // them. The floor meshes draw the floor instead.
        private static TerrainData[,] BuildMineTerrain(Transform mine, WorldBoundsDocument place, MineGround ground)
        {
            EnsureTerrainDirectory();
            if ((MineHeightmapResolution - 1) * MineTiles != ground.Cells)
            {
                throw new InvalidOperationException("The mine's tiles must hold its ground's cells exactly.");
            }

            var tiles = new TerrainData[MineTiles, MineTiles];
            for (var tileZ = 0; tileZ < MineTiles; tileZ++)
            {
                for (var tileX = 0; tileX < MineTiles; tileX++)
                {
                    var data = CreateOrUpdateMineTerrainData(tileX, tileZ, ground);
                    var tile = new GameObject(MinePrefix + "Terrain_" + tileX + "_" + tileZ)
                    {
                        isStatic = true
                    };
                    tile.transform.SetParent(mine, false);
                    tile.transform.localPosition = MineTileOrigin(place, tileX, tileZ);
                    tile.AddComponent<TerrainCollider>().terrainData = data;
                    tiles[tileX, tileZ] = data;
                }
            }

            return tiles;
        }

        // The south-west corner of a tile of the mine's terrain at the terrain's bottom.
        private static Vector3 MineTileOrigin(WorldBoundsDocument place, int tileX, int tileZ)
        {
            return new Vector3(
                place.minimumX + (tileX * MineTileSize),
                MineTerrainBottom,
                place.minimumZ + (tileZ * MineTileSize));
        }

        private static TerrainData CreateOrUpdateMineTerrainData(int tileX, int tileZ, MineGround ground)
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
            data.terrainLayers = Array.Empty<TerrainLayer>();
            data.alphamapResolution = MineSmallestAlphamapResolution;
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

            // Every cell on the top of the rock is a hole, one per heightmap cell, so nothing
            // collides over the rock's top and a click reaches the floor behind a wall. The steep
            // sides stay.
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
            EditorUtility.SetDirty(data);
            return data;
        }

        // The floor, one mesh per tile that holds floor, MineFloor_<x>_<z> at the tile's origin.
        // Every floor cell is drawn with the two triangles the collision splits it into, at the
        // heights the terrain data stores, so the drawn floor is the surface a character stands
        // on. A cell that the foot line cuts a step's corner off is cut on that line, so the
        // floor ends where the model's rock face stands. The meshes receive shadows, cast none,
        // and have no collider: the terrain is the collision.
        private static void BuildMineFloor(
            Transform mine,
            WorldBoundsDocument place,
            MineGround ground,
            TerrainData[,] tiles,
            Material material)
        {
            var floor = new MineFloor(ground, tiles);
            for (var tileZ = 0; tileZ < MineTiles; tileZ++)
            {
                for (var tileX = 0; tileX < MineTiles; tileX++)
                {
                    var name = "M_DevelopmentWorld2_MineFloor_" + tileX + "_" + tileZ;
                    var path = TerrainDirectory + "/" + name + ".asset";
                    var origin = MineTileOrigin(place, tileX, tileZ);
                    var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                    if (!floor.Build(tileX, tileZ, new Vector2(origin.x, origin.z), out var vertices, out var normals, out var uvs, out var triangles))
                    {
                        if (mesh != null)
                        {
                            AssetDatabase.DeleteAsset(path);
                        }

                        continue;
                    }

                    if (mesh == null)
                    {
                        mesh = new Mesh
                        {
                            name = name
                        };
                        AssetDatabase.CreateAsset(mesh, path);
                    }

                    mesh.Clear();
                    mesh.indexFormat = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
                    mesh.SetVertices(vertices);
                    mesh.SetNormals(normals);
                    mesh.SetUVs(0, uvs);
                    mesh.SetTriangles(triangles, 0);
                    mesh.RecalculateBounds();
                    EditorUtility.SetDirty(mesh);

                    var floorObject = new GameObject(MinePrefix + "Floor_" + tileX + "_" + tileZ)
                    {
                        isStatic = true
                    };
                    floorObject.transform.SetParent(mine, false);
                    floorObject.transform.localPosition = origin;
                    floorObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var renderer = floorObject.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = material;
                    renderer.shadowCastingMode = ShadowCastingMode.Off;
                    renderer.receiveShadows = true;
                }
            }
        }

        // The mine's floor as triangles: the heights the terrain data stores over the whole
        // place, normals at every sample as a terrain has them, the kind of every cell, and the
        // corners the foot line cuts off, each with the cells of its bounding box.
        private sealed class MineFloor
        {
            // Within this of the cut, in meters, a corner of a triangle lies on it.
            private const float OnCut = 1e-5f;

            private readonly int samples;
            private readonly float[,] heights;
            private readonly Vector3[,] normals;
            private readonly MineCellKind[,] kinds;
            private readonly List<Vector2[]> cutOff;
            private readonly Dictionary<(int X, int Z), List<int>> cutsByCell = new Dictionary<(int X, int Z), List<int>>();

            public MineFloor(MineGround ground, TerrainData[,] tiles)
            {
                samples = ground.Cells + 1;
                kinds = ground.CellKinds();
                ground.FootLines(out cutOff);

                // The heights as the bake reads them, above the terrain's bottom; neighboring
                // tiles store their shared edge alike.
                var cellsPerTile = MineHeightmapResolution - 1;
                heights = new float[samples, samples];
                for (var tileZ = 0; tileZ < MineTiles; tileZ++)
                {
                    for (var tileX = 0; tileX < MineTiles; tileX++)
                    {
                        var stored = tiles[tileX, tileZ].GetHeights(0, 0, MineHeightmapResolution, MineHeightmapResolution);
                        for (var z = 0; z < MineHeightmapResolution; z++)
                        {
                            for (var x = 0; x < MineHeightmapResolution; x++)
                            {
                                heights[(tileX * cellsPerTile) + x, (tileZ * cellsPerTile) + z] = stored[z, x] * MineTerrainHeight;
                            }
                        }
                    }
                }

                // A sample's normal is the mean of the floor triangles around it, weighted by
                // their area and taken over the whole place, so tiles agree along their shared
                // edges and a slope shades evenly. Only floor cells count: the rock's side and
                // the chasm beside the floor must not tilt its edge.
                normals = new Vector3[samples, samples];
                Vector3 Point(int x, int z) => new Vector3(x * MineSampleSpacing, heights[x, z], z * MineSampleSpacing);
                for (var z = 0; z < ground.Cells; z++)
                {
                    for (var x = 0; x < ground.Cells; x++)
                    {
                        if (kinds[x, z] != MineCellKind.Floor)
                        {
                            continue;
                        }

                        var lowLow = Point(x, z);
                        var highHigh = Point(x + 1, z + 1);
                        var first = Vector3.Cross(Point(x, z + 1) - lowLow, highHigh - lowLow);
                        var second = Vector3.Cross(highHigh - lowLow, Point(x + 1, z) - lowLow);
                        normals[x, z] += first + second;
                        normals[x + 1, z + 1] += first + second;
                        normals[x, z + 1] += first;
                        normals[x + 1, z] += second;
                    }
                }

                for (var z = 0; z < samples; z++)
                {
                    for (var x = 0; x < samples; x++)
                    {
                        normals[x, z] = normals[x, z].normalized;
                    }
                }

                // Each cut-off triangle's corners lie on samples, so its bounding box holds
                // whole cells, and inside it the floor beyond the cut is exactly the triangle.
                for (var index = 0; index < cutOff.Count; index++)
                {
                    var triangle = cutOff[index];
                    var minimum = Vector2.Min(Vector2.Min(triangle[0], triangle[1]), triangle[2]) / MineSampleSpacing;
                    var maximum = Vector2.Max(Vector2.Max(triangle[0], triangle[1]), triangle[2]) / MineSampleSpacing;
                    foreach (var corner in triangle)
                    {
                        var sample = corner / MineSampleSpacing;
                        if (Mathf.Abs(sample.x - Mathf.Round(sample.x)) > MineFootTolerance
                            || Mathf.Abs(sample.y - Mathf.Round(sample.y)) > MineFootTolerance)
                        {
                            throw new InvalidOperationException("A corner the mine's foot line cuts off does not lie on its samples: " + corner + ".");
                        }
                    }

                    for (var z = Mathf.RoundToInt(minimum.y); z < Mathf.RoundToInt(maximum.y); z++)
                    {
                        for (var x = Mathf.RoundToInt(minimum.x); x < Mathf.RoundToInt(maximum.x); x++)
                        {
                            if (!cutsByCell.TryGetValue((x, z), out var cuts))
                            {
                                cutsByCell[(x, z)] = cuts = new List<int>();
                            }

                            cuts.Add(index);
                        }
                    }
                }
            }

            // The floor of a tile in meters from its origin, whose world X and Z are given:
            // false when the tile holds no floor.
            public bool Build(
                int tileX,
                int tileZ,
                Vector2 origin,
                out List<Vector3> vertices,
                out List<Vector3> vertexNormals,
                out List<Vector2> uvs,
                out List<int> triangles)
            {
                var cellsPerTile = MineHeightmapResolution - 1;
                var firstX = tileX * cellsPerTile;
                var firstZ = tileZ * cellsPerTile;
                var meshVertices = new List<Vector3>();
                var meshNormals = new List<Vector3>();
                var meshUvs = new List<Vector2>();
                var meshTriangles = new List<int>();
                var sampleIndices = new Dictionary<(int X, int Z), int>();
                vertices = meshVertices;
                vertexNormals = meshNormals;
                uvs = meshUvs;
                triangles = meshTriangles;

                int Add(Vector3 position, Vector3 normal)
                {
                    meshVertices.Add(position);
                    meshNormals.Add(normal);
                    meshUvs.Add(new Vector2(origin.x + position.x, origin.y + position.z));
                    return meshVertices.Count - 1;
                }

                // A corner on a sample is shared by every triangle that uses it.
                FloorCorner Sample(int x, int z)
                {
                    if (!sampleIndices.TryGetValue((x, z), out var index))
                    {
                        var position = new Vector3((x - firstX) * MineSampleSpacing, heights[x, z], (z - firstZ) * MineSampleSpacing);
                        sampleIndices[(x, z)] = index = Add(position, normals[x, z]);
                    }

                    return new FloorCorner(meshVertices[index], meshNormals[index], index);
                }

                var tileOffset = new Vector2(firstX, firstZ) * MineSampleSpacing;
                for (var z = firstZ; z < firstZ + cellsPerTile; z++)
                {
                    for (var x = firstX; x < firstX + cellsPerTile; x++)
                    {
                        if (kinds[x, z] != MineCellKind.Floor)
                        {
                            continue;
                        }

                        // The collision splits every cell along the diagonal from its lowest to
                        // its highest sample coordinates, the triangles (x, z), (x, z + 1),
                        // (x + 1, z + 1) and (x, z), (x + 1, z + 1), (x + 1, z), wound clockwise
                        // seen from above: CollisionHeightfieldAuthoringEntry.ToCollisionTriangles
                        // in src/Shared/GameSimulation/Runtime/Collision/CollisionWorldCompiler.cs.
                        cutsByCell.TryGetValue((x, z), out var cuts);
                        var lowLow = Sample(x, z);
                        var lowHigh = Sample(x, z + 1);
                        var highHigh = Sample(x + 1, z + 1);
                        var highLow = Sample(x + 1, z);
                        foreach (var corners in new[] { new[] { lowLow, lowHigh, highHigh }, new[] { lowLow, highHigh, highLow } })
                        {
                            var polygon = new List<FloorCorner>(corners);
                            for (var index = 0; cuts != null && index < cuts.Count && polygon.Count >= 3; index++)
                            {
                                polygon = Cut(polygon, cutOff[cuts[index]], tileOffset);
                            }

                            // The cut polygon is convex and keeps the triangle's winding.
                            for (var corner = 1; corner + 1 < polygon.Count; corner++)
                            {
                                var a = polygon[0];
                                var b = polygon[corner];
                                var c = polygon[corner + 1];
                                var area = ((b.Position.z - a.Position.z) * (c.Position.x - b.Position.x))
                                    - ((b.Position.x - a.Position.x) * (c.Position.z - b.Position.z));
                                if (area <= OnCut * OnCut)
                                {
                                    continue;
                                }

                                meshTriangles.Add(a.Index >= 0 ? a.Index : Add(a.Position, a.Normal));
                                meshTriangles.Add(b.Index >= 0 ? b.Index : Add(b.Position, b.Normal));
                                meshTriangles.Add(c.Index >= 0 ? c.Index : Add(c.Position, c.Normal));
                            }
                        }
                    }
                }

                return meshTriangles.Count > 0;
            }

            // The part of a convex polygon on the open side of a cut-off triangle's third side,
            // the foot line from its first to its last corner, which has the open area on its
            // left. A new corner lies on the polygon's side, so it keeps the height of its
            // triangle's plane, and takes the normal interpolated along that side.
            private static List<FloorCorner> Cut(List<FloorCorner> polygon, Vector2[] triangle, Vector2 tileOffset)
            {
                var from = triangle[0] - tileOffset;
                var to = triangle[2] - tileOffset;
                var length = Vector2.Distance(from, to);
                float Side(FloorCorner corner)
                {
                    var point = new Vector2(corner.Position.x, corner.Position.z);
                    var distance = (((to.x - from.x) * (point.y - to.y)) - ((to.y - from.y) * (point.x - to.x))) / length;
                    return Mathf.Abs(distance) <= OnCut ? 0f : distance;
                }

                var kept = new List<FloorCorner>(polygon.Count + 1);
                for (var index = 0; index < polygon.Count; index++)
                {
                    var current = polygon[index];
                    var next = polygon[(index + 1) % polygon.Count];
                    var currentSide = Side(current);
                    var nextSide = Side(next);
                    if (currentSide >= 0f)
                    {
                        kept.Add(current);
                    }

                    if ((currentSide > 0f && nextSide < 0f) || (currentSide < 0f && nextSide > 0f))
                    {
                        var t = currentSide / (currentSide - nextSide);
                        kept.Add(new FloorCorner(
                            Vector3.Lerp(current.Position, next.Position, t),
                            Vector3.Lerp(current.Normal, next.Normal, t).normalized,
                            -1));
                    }
                }

                return kept;
            }
        }

        // A corner of the floor in meters from its tile's origin, with its normal and its index
        // in the mesh, or -1 before it is added.
        private readonly struct FloorCorner
        {
            public FloorCorner(Vector3 position, Vector3 normal, int index)
            {
                Position = position;
                Normal = normal;
                Index = index;
            }

            public Vector3 Position { get; }

            public Vector3 Normal { get; }

            public int Index { get; }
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

            // The kind of every cell, as MineCellKind orders them. A cell is steep when its
            // corners' heights differ by more than MineSteepDegrees allows, and steep across X or
            // across Z when only the samples along that axis do.
            public MineCellKind[,] CellKinds()
            {
                var steep = MineSampleSpacing * Mathf.Tan(MineSteepDegrees * Mathf.Deg2Rad);
                var cells = new MineCellKind[Cells, Cells];
                for (var z = 0; z < Cells; z++)
                {
                    for (var x = 0; x < Cells; x++)
                    {
                        var anyChasm = false;
                        var allOpen = true;
                        var lowest = float.MaxValue;
                        var highest = float.MinValue;
                        for (var corner = 0; corner < 4; corner++)
                        {
                            var cornerX = x + (corner & 1);
                            var cornerZ = z + (corner >> 1);
                            anyChasm |= chasm[cornerX, cornerZ];
                            allOpen &= kinds[cornerX, cornerZ] == MineSampleKind.Open;
                            lowest = Mathf.Min(lowest, heights[cornerX, cornerZ]);
                            highest = Mathf.Max(highest, heights[cornerX, cornerZ]);
                        }

                        if (anyChasm)
                        {
                            cells[x, z] = MineCellKind.Chasm;
                        }
                        else if (!allOpen)
                        {
                            cells[x, z] = MineCellKind.Rock;
                        }
                        else if (highest - lowest <= steep)
                        {
                            cells[x, z] = MineCellKind.Floor;
                        }
                        else
                        {
                            var acrossX = Mathf.Max(
                                Mathf.Abs(heights[x + 1, z] - heights[x, z]),
                                Mathf.Abs(heights[x + 1, z + 1] - heights[x, z + 1])) > steep;
                            var acrossZ = Mathf.Max(
                                Mathf.Abs(heights[x, z + 1] - heights[x, z]),
                                Mathf.Abs(heights[x + 1, z + 1] - heights[x + 1, z])) > steep;
                            cells[x, z] = acrossX == acrossZ
                                ? MineCellKind.SteepCorner
                                : acrossX ? MineCellKind.SteepAcrossX : MineCellKind.SteepAcrossZ;
                        }
                    }
                }

                return cells;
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

            // The foot of the rock's side as closed lines with the open area on their left, in
            // meters from the place's south-west corner, and the triangles each line cuts off. This
            // mirrors contours() and STEP_CUT of mine_plan.py, on whose lines the model's rock face
            // stands: the edge of the level cells, whose four samples lie in the open area, without
            // its collinear points, and each step's convex corner cut straight.
            public List<Vector2[]> FootLines(out List<Vector2[]> cutOff)
            {
                // Each side of a level cell that has no level cell beyond it, run with the cell on
                // its left.
                var following = new Dictionary<(int X, int Z), List<(int X, int Z)>>();
                void Side(int beyondX, int beyondZ, (int X, int Z) start, (int X, int Z) end)
                {
                    if (IsLevel(beyondX, beyondZ))
                    {
                        return;
                    }

                    if (!following.TryGetValue(start, out var ends))
                    {
                        following[start] = ends = new List<(int X, int Z)>();
                    }

                    ends.Add(end);
                }

                for (var x = 0; x < Cells; x++)
                {
                    for (var z = 0; z < Cells; z++)
                    {
                        if (IsLevel(x, z))
                        {
                            Side(x, z - 1, (x, z), (x + 1, z));
                            Side(x + 1, z, (x + 1, z), (x + 1, z + 1));
                            Side(x, z + 1, (x + 1, z + 1), (x, z + 1));
                            Side(x - 1, z, (x, z + 1), (x, z));
                        }
                    }
                }

                Vector2 Point((int X, int Z) sample) => new Vector2(sample.X, sample.Z) * MineSampleSpacing;
                var lines = new List<Vector2[]>();
                cutOff = new List<Vector2[]>();
                while (following.Count > 0)
                {
                    var start = (X: int.MaxValue, Z: int.MaxValue);
                    foreach (var key in following.Keys)
                    {
                        start = key.CompareTo(start) < 0 ? key : start;
                    }

                    var traced = new List<Vector2>();
                    (int X, int Z)? previous = null;
                    var current = start;
                    do
                    {
                        traced.Add(Point(current));
                        var ends = following[current];

                        // Where two level cells touch at a corner only, the line stays with its own
                        // cell: it turns left.
                        var choice = 0;
                        for (var index = 1; previous.HasValue && index < ends.Count; index++)
                        {
                            var from = Point(previous.Value);
                            if (Turn(from, Point(current), Point(ends[index])) > Turn(from, Point(current), Point(ends[choice])))
                            {
                                choice = index;
                            }
                        }

                        var next = ends[choice];
                        ends.RemoveAt(choice);
                        if (ends.Count == 0)
                        {
                            following.Remove(current);
                        }

                        previous = current;
                        current = next;
                    }
                    while (current != start);

                    var line = Corners(traced);
                    var cut = new List<Vector2>();
                    var removed = false;
                    for (var index = 0; index < line.Count; index++)
                    {
                        var point = line[index];
                        var before = line[(index + line.Count - 1) % line.Count];
                        var after = line[(index + 1) % line.Count];
                        var sideBefore = Vector2.Distance(before, point);
                        var sideAfter = Vector2.Distance(point, after);
                        removed = Turn(before, point, after) > 0f
                            && Mathf.Min(sideBefore, sideAfter) <= MineSampleSpacing + MineFootTolerance
                            && !removed;
                        if (!removed)
                        {
                            cut.Add(point);
                            continue;
                        }

                        // The corner of a step: the line leaves its sides at most MineStepCut from
                        // the corner, and the triangle between is cut off.
                        Vector2 Leave(Vector2 end, float side)
                        {
                            if (side <= MineStepCut + MineFootTolerance)
                            {
                                return end;
                            }

                            var left = point + ((end - point) / side * MineStepCut);
                            cut.Add(left);
                            return left;
                        }

                        var first = Leave(before, sideBefore);
                        cutOff.Add(new[] { first, point, Leave(after, sideAfter) });
                    }

                    lines.Add(Corners(cut).ToArray());
                }

                return lines;
            }

            // A cell whose four samples lie in the open area, where the terrain is level unless it
            // steps inside the open area.
            private bool IsLevel(int x, int z)
            {
                return x >= 0 && x < Cells && z >= 0 && z < Cells
                    && kinds[x, z] == MineSampleKind.Open
                    && kinds[x + 1, z] == MineSampleKind.Open
                    && kinds[x, z + 1] == MineSampleKind.Open
                    && kinds[x + 1, z + 1] == MineSampleKind.Open;
            }

            // A closed line without the points where it runs straight on.
            private static List<Vector2> Corners(List<Vector2> line)
            {
                var corners = new List<Vector2>();
                for (var index = 0; index < line.Count; index++)
                {
                    var turn = Turn(line[(index + line.Count - 1) % line.Count], line[index], line[(index + 1) % line.Count]);
                    if (Mathf.Abs(turn) > MineFootTolerance)
                    {
                        corners.Add(line[index]);
                    }
                }

                return corners;
            }

            // Positive where the way from a over b to c turns left: twice the triangle's area.
            private static float Turn(Vector2 a, Vector2 b, Vector2 c)
            {
                return ((b.x - a.x) * (c.y - b.y)) - ((b.y - a.y) * (c.x - b.x));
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
