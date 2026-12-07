using System;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The underground area of Development World 2, north of the manifest's undergroundStartZ,
    // and its way in: a cellar hatch in the pilot keep's east room and the empty upper cellar,
    // joined by the transition keep-cellar-hatch of world.json. Nothing of a place shows the
    // other, so the cellar is a closed masonry room whose outside is black from every side.
    public static partial class DevelopmentWorld2Builder
    {
        public const string CellarPlaceId = "keep-cellar-upper";

        // The transition of world.json between the hatch and the cellar's stair.
        public const string CellarTransitionId = "keep-cellar-hatch";

        // The hatch square on the floor of the keep's east room, open toward +Z. The
        // transition volume of the hatch is this square inset by 0.3 m.
        public static readonly Rect CellarHatch = Rect.MinMaxRect(-19.8f, 19f, -17.8f, 21f);

        // An underground room's walls are 3 m high and 0.5 m thick, and every masonry piece is
        // at most 8 m on a side.
        public const float CellarWallHeight = 3f;
        public const float CellarWallThickness = 0.5f;
        public const float CellarMaximumPiece = 8f;

        // The stair against the cellar's west wall rises north to the north wall's top: nine
        // 0.33 m steps with 0.5 m treads, 2 m wide, its foot 9 m north of the south face.
        public const int CellarStairSteps = 9;
        public const float CellarStairRise = 0.33f;
        public const float CellarStairTread = 0.5f;
        public const float CellarStairWidth = 2f;
        public const float CellarStairFootOffset = 9f;

        private const float HatchCurbWidth = 0.3f;
        private const float HatchCurbHeight = 0.5f;

        // The black skin outside the walls reaches this far below the floor and stops this far
        // below the wall top, so the top of the walls stays masonry.
        private const float VoidDepth = 30f;
        private const float VoidSkin = 0.05f;
        private const float VoidBelowWallTop = 0.05f;

        // The panels that close the top of the stair reach this high above the wall top.
        private const float StairPanelHeight = 2.2f;
        private const float StairPanelThickness = 0.2f;

        // The hatch of the keep's cellar, on the floor of the keep's east room, which is the
        // World's ground box: a black square with a stone curb, higher than a step, on its
        // west, south, and east sides. The keep's model stays as it is imported.
        private static void BuildKeepCellarHatch(DevelopmentWorldBuilder builder, Transform town)
        {
            var hatch = builder.Group(town, "KeepCellarHatch");
            var masonry = builder.Palette.Masonry;
            var square = CellarHatch;
            DevelopmentWorldBuilder.CastNoShadows(
                builder.Decal(hatch, "CellarHatchOpening", square.center, square.size, builder.Palette.Void, 2));
            var south = square.yMin - HatchCurbWidth;
            var curbZ = (south + square.yMax) * 0.5f;
            var curbLength = square.yMax - south;
            builder.Box(hatch, "CellarHatchCurbWest",
                new Vector3(square.xMin - (HatchCurbWidth * 0.5f), HatchCurbHeight * 0.5f, curbZ),
                new Vector3(HatchCurbWidth, HatchCurbHeight, curbLength), masonry);
            builder.Box(hatch, "CellarHatchCurbSouth",
                new Vector3(square.center.x, HatchCurbHeight * 0.5f, square.yMin - (HatchCurbWidth * 0.5f)),
                new Vector3(square.width, HatchCurbHeight, HatchCurbWidth), masonry);
            builder.Box(hatch, "CellarHatchCurbEast",
                new Vector3(square.xMax + (HatchCurbWidth * 0.5f), HatchCurbHeight * 0.5f, curbZ),
                new Vector3(HatchCurbWidth, HatchCurbHeight, curbLength), masonry);
            builder.NameOpening(CellarTransitionId, square.center, TransitionOpeningKind.HatchDown);
        }

        // The upper cellar below the keep, empty: a masonry room whose walls' outer faces lie on
        // the rectangle of its place, a stair up against its west wall, closed at the top by
        // black panels, and a black skin around it and under it. The transition volume of the
        // stair covers its top two steps.
        private static void BuildKeepCellarUpper(DevelopmentWorldBuilder builder)
        {
            var place = Place(builder.Manifest, CellarPlaceId).bounds;
            var cellar = builder.Group(builder.Environment, "KeepCellarUpper");
            var masonry = builder.Palette.Masonry;
            var minX = place.minimumX;
            var maxX = place.maximumX;
            var minZ = place.minimumZ;
            var maxZ = place.maximumZ;
            const float wall = CellarWallThickness;
            const float height = CellarWallHeight;

            // The floor, its top at the ground height, under the whole room and its walls.
            var floorColumns = Pieces(maxX - minX);
            var floorRows = Pieces(maxZ - minZ);
            var floorWidth = (maxX - minX) / floorColumns;
            var floorDepth = (maxZ - minZ) / floorRows;
            for (var row = 0; row < floorRows; row++)
            {
                for (var column = 0; column < floorColumns; column++)
                {
                    builder.Box(cellar, "CellarFloor_" + column + "_" + row,
                        new Vector3(minX + (floorWidth * (column + 0.5f)), -0.25f, minZ + (floorDepth * (row + 0.5f))),
                        new Vector3(floorWidth, 0.5f, floorDepth), masonry);
                }
            }

            // The north and south walls run the full width, the west and east walls between them.
            WallPieces(builder, cellar, "CellarWallNorth", true, maxZ - (wall * 0.5f), minX, maxX, masonry);
            WallPieces(builder, cellar, "CellarWallSouth", true, minZ + (wall * 0.5f), minX, maxX, masonry);
            WallPieces(builder, cellar, "CellarWallWest", false, minX + (wall * 0.5f), minZ + wall, maxZ - wall, masonry);
            WallPieces(builder, cellar, "CellarWallEast", false, maxX - (wall * 0.5f), minZ + wall, maxZ - wall, masonry);

            // The stair rises north from its foot to the north wall's inner face, where its top
            // step ends at the wall top. Its step edges lie on multiples of 0.5 m.
            var stairWest = minX + wall;
            var stairEast = stairWest + CellarStairWidth;
            var stairFoot = minZ + CellarStairFootOffset;
            var stairTop = stairFoot + (CellarStairSteps * CellarStairTread);
            var topStep = CellarStairSteps * CellarStairRise;
            if (!Mathf.Approximately(stairTop, maxZ - wall)
                || topStep > height
                || height - topStep >= DevelopmentWorldBuilder.StepHeight)
            {
                throw new InvalidOperationException("The cellar stair must end at the north wall's top.");
            }

            builder.Stairs(cellar, "CellarStair", (stairWest + stairEast) * 0.5f, CellarStairWidth, stairFoot,
                CellarStairSteps, CellarStairRise, CellarStairTread, masonry);
            builder.NameOpening(
                CellarTransitionId,
                new Vector2((stairWest + stairEast) * 0.5f, stairTop - (CellarStairTread * 0.5f)),
                TransitionOpeningKind.StairsUp);

            // Black panels close the stair's top: one on the north wall above it, one on the west
            // wall beside its upper steps, and one along their open east side, so no character or
            // Mob steps off the top onto a wall.
            var panelTop = height + StairPanelHeight;
            var panelSouth = stairTop - (4f * CellarStairTread);
            var panelEast = stairEast + StairPanelThickness;
            builder.VoidBox(cellar, "CellarStairEndPanel",
                new Vector3((minX + panelEast) * 0.5f, (height + panelTop) * 0.5f, maxZ - (wall * 0.5f)),
                new Vector3(panelEast - minX, StairPanelHeight, wall), true);
            builder.VoidBox(cellar, "CellarStairWestPanel",
                new Vector3(minX + (wall * 0.5f), (height + panelTop) * 0.5f, (panelSouth + stairTop) * 0.5f),
                new Vector3(wall, StairPanelHeight, stairTop - panelSouth), true);
            builder.VoidBox(cellar, "CellarStairEastPanel",
                new Vector3(stairEast + (StairPanelThickness * 0.5f), panelTop * 0.5f, (panelSouth + stairTop) * 0.5f),
                new Vector3(StairPanelThickness, panelTop, stairTop - panelSouth), true);

            // The black skin: around the walls' outer faces from far below the floor to just below
            // the wall top, and a slab under the floor, so the room is black from outside.
            var skinBottom = -VoidDepth;
            var skinTop = height - VoidBelowWallTop;
            var skinHeight = skinTop - skinBottom;
            var skinY = (skinBottom + skinTop) * 0.5f;
            var outerWidth = maxX - minX + (VoidSkin * 2f);
            var outerDepth = maxZ - minZ + (VoidSkin * 2f);
            var centerX = (minX + maxX) * 0.5f;
            var centerZ = (minZ + maxZ) * 0.5f;
            builder.VoidBox(cellar, "CellarVoidNorth", new Vector3(centerX, skinY, maxZ + (VoidSkin * 0.5f)),
                new Vector3(outerWidth, skinHeight, VoidSkin));
            builder.VoidBox(cellar, "CellarVoidSouth", new Vector3(centerX, skinY, minZ - (VoidSkin * 0.5f)),
                new Vector3(outerWidth, skinHeight, VoidSkin));
            builder.VoidBox(cellar, "CellarVoidWest", new Vector3(minX - (VoidSkin * 0.5f), skinY, centerZ),
                new Vector3(VoidSkin, skinHeight, maxZ - minZ));
            builder.VoidBox(cellar, "CellarVoidEast", new Vector3(maxX + (VoidSkin * 0.5f), skinY, centerZ),
                new Vector3(VoidSkin, skinHeight, maxZ - minZ));
            builder.VoidBox(cellar, "CellarVoidBelow", new Vector3(centerX, -0.5f - (VoidSkin * 0.5f), centerZ),
                new Vector3(outerWidth, VoidSkin, outerDepth));
        }

        // One straight wall of the cellar along X or Z, from one end to the other, in equal
        // pieces of at most CellarMaximumPiece.
        private static void WallPieces(
            DevelopmentWorldBuilder builder,
            Transform parent,
            string name,
            bool alongX,
            float line,
            float from,
            float to,
            Material material)
        {
            var count = Pieces(to - from);
            var length = (to - from) / count;
            for (var index = 0; index < count; index++)
            {
                var middle = from + (length * (index + 0.5f));
                builder.Box(parent, name + "_" + index,
                    alongX
                        ? new Vector3(middle, CellarWallHeight * 0.5f, line)
                        : new Vector3(line, CellarWallHeight * 0.5f, middle),
                    alongX
                        ? new Vector3(length, CellarWallHeight, CellarWallThickness)
                        : new Vector3(CellarWallThickness, CellarWallHeight, length),
                    material);
            }
        }

        private static int Pieces(float length)
        {
            return Mathf.Max(1, Mathf.CeilToInt((length / CellarMaximumPiece) - 0.0001f));
        }

        private static WorldPlaceDocument Place(WorldManifestDocument manifest, string placeId)
        {
            foreach (var place in manifest.places)
            {
                if (string.Equals(place.id, placeId, StringComparison.Ordinal))
                {
                    return place;
                }
            }

            throw new InvalidOperationException("World '" + manifest.worldId + "' has no place '" + placeId + "'.");
        }
    }
}
