using System;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The mine below the quarry, the underground place quarry-mine of world.json, and its two
    // ways out: the mine mouth in the quarry's east rock wall (quarry-mine-mouth) and a shaft
    // with a ladder up to the open ground in the World's south-east corner (quarry-mine-shaft).
    // The mine itself is an underground room that UndergroundRoomBuilder builds of the cave kit
    // from its room map, content/worlds/development-world-2/rooms/quarry-mine.json; the kit's
    // Frame and Shaft are the underground ends of the two transitions. Here are the ends on the
    // surface: the mouth's framed niche and the shaft's top. Every coordinate is in world meters.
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
        public const string MineMouthPrefix = "MineMouth";
        public const string MineShaftTopPrefix = "MineShaftTop";

        // The mouth's framed opening against the rock face: a black panel on the face, black
        // cheeks that make a niche MineNicheDepth deep in front of it, timber posts and a lintel
        // at the niche's mouth, and a black decal on its floor. The niche's floor is the
        // transition volume, MineNicheVolumeHeight high.
        public const float MineFrameWidth = 2.4f;
        public const float MineFrameHeight = 2.6f;
        public const float MineFramePost = 0.25f;
        public const float MineFrameLintel = 0.2f;
        public const float MineNicheDepth = 1.4f;
        public const float MineNicheVolumeHeight = 2.2f;
        private const float MinePanelThickness = 0.7f;

        // The middle of the mouth's panel front on the quarry's floor, and the way it faces.
        public static readonly Vector3 MineMouthPanel = new Vector3(115.75f, 0f, -90f);
        public const float MineMouthYaw = 270f;

        // The shaft's top on the surface: a black square with a timber curb on its west, south,
        // and east sides and a low sill on its open north side, and a ladder's top. Its volume is
        // the square inset by 0.3 m.
        public static readonly Rect MineShaftTop = Rect.MinMaxRect(164f, -166f, 166f, -164f);
        private const float MineShaftTopSill = 0.06f;
        private const float MineShaftTopLadder = 1f;

        // The mine, built of the cave kit from its room map.
        private static void BuildQuarryMine(DevelopmentWorldBuilder builder)
        {
            EnsureTerrainDirectory();
            UndergroundRoomBuilder.Build(builder, MineGroupName, MinePlaceId, TerrainDirectory);
        }

        // The mine mouth against the inner face of the quarry's east rock wall.
        private static void BuildQuarryMineMouth(DevelopmentWorldBuilder builder, Transform quarry)
        {
            var mouth = builder.Group(quarry, MineMouthGroupName);
            var frame = MineFrame(builder, mouth, MineMouthPrefix, MineMouthPanel, MineMouthYaw, MineMouthTransitionId, 0);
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

        // A framed opening in daylight on the floor at the middle of its panel's front, facing
        // out of the rock along the yaw: the black panel, cheeks, and floor decal, its timber, and
        // a rock casing around its niche, which covers the panel and the cheeks. Its niche's floor
        // must be the volume of the transition's end. The click area covers the panel, the
        // cheeks, the timber, and the floor, from below the floor to above the frame, but not the
        // casing.
        private static MineFramePlacement MineFrame(
            DevelopmentWorldBuilder builder,
            Transform parent,
            string prefix,
            Vector3 panelFront,
            float yaw,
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
            builder.VoidBox(frame, prefix + "Panel", new Vector3(0f, height * 0.5f, -MinePanelThickness * 0.5f),
                new Vector3(width, height, MinePanelThickness), true);
            builder.VoidBox(frame, prefix + "CheekLeft", new Vector3(-side, height * 0.5f, depth * 0.5f), new Vector3(post, height, depth), true);
            builder.VoidBox(frame, prefix + "CheekRight", new Vector3(side, height * 0.5f, depth * 0.5f), new Vector3(post, height, depth), true);
            DevelopmentWorldBuilder.CastNoShadows(builder.Box(frame, prefix + "Floor", new Vector3(0f, 0.02f, depth * 0.5f),
                new Vector3(inside, 0.02f, depth), builder.Palette.Void, false));

            var wood = builder.Palette.Trunk;
            builder.Box(frame, prefix + "PostLeft", new Vector3(-side, (height - MineFrameLintel) * 0.5f, depth + (post * 0.5f)),
                new Vector3(post, height - MineFrameLintel, post), wood);
            builder.Box(frame, prefix + "PostRight", new Vector3(side, (height - MineFrameLintel) * 0.5f, depth + (post * 0.5f)),
                new Vector3(post, height - MineFrameLintel, post), wood);
            builder.Box(frame, prefix + "Lintel", new Vector3(0f, height - (MineFrameLintel * 0.5f), depth + (post * 0.5f)),
                new Vector3(width, MineFrameLintel, post), wood, false);

            // Rock around the niche's sides and over it, so in daylight the opening reads as a
            // mouth in an outcrop of the rock face and not as a black box. It has no collider: the
            // panel and the cheeks inside it collide.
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

            var rotation = Quaternion.Euler(0f, yaw, 0f);
            var volume = new Bounds(panelFront + (rotation * new Vector3(0f, MineNicheVolumeHeight * 0.5f, depth * 0.5f)), Vector3.zero);
            volume.Encapsulate(panelFront + (rotation * new Vector3(-inside * 0.5f, 0f, 0f)));
            volume.Encapsulate(panelFront + (rotation * new Vector3(inside * 0.5f, MineNicheVolumeHeight, depth)));
            RequireVolume(builder.Manifest, transitionId, endIndex, volume);

            // The panel is drawn whole; the timber reaches the niche's mouth, MineFramePost beyond
            // the cheeks.
            var area = new Bounds(panelFront + (rotation * new Vector3(-width * 0.5f, -OpeningAreaClearance, -MinePanelThickness)), Vector3.zero);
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
    }
}
