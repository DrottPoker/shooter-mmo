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
    // Frame and Shaft are the underground ends of the two transitions, and the room builder also
    // builds the shaft's top, the hatch of the Shaft. Here is the mouth's framed niche, the end
    // of the mouth on the surface. Every coordinate is in world meters.
    public static partial class DevelopmentWorld2Builder
    {
        public const string MinePlaceId = "quarry-mine";
        public const string MineMouthTransitionId = "quarry-mine-mouth";
        public const string MineShaftTransitionId = "quarry-mine-shaft";

        // The group of the mine's mouth below the quarry's group and the prefix of its objects'
        // names.
        public const string MineMouthGroupName = "QuarryMineMouth";
        public const string MineMouthPrefix = "MineMouth";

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

        // The mine mouth against the inner face of the quarry's east rock wall.
        private static void BuildQuarryMineMouth(DevelopmentWorldBuilder builder, Transform quarry)
        {
            var mouth = builder.Group(quarry, MineMouthGroupName);
            var frame = MineFrame(builder, mouth, MineMouthPrefix, MineMouthPanel, MineMouthYaw, MineMouthTransitionId, 0);
            builder.NameOpening(MineMouthTransitionId, frame.Ground, TransitionOpeningKind.MineEntrance, frame.Area);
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
