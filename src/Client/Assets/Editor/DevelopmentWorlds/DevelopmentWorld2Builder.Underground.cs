using System;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The underground area of Development World 2, north of the manifest's undergroundStartZ,
    // and its way in: the stone stair down through the floor of the pilot keep's east room, the
    // upper cellar, a storeroom with a stairwell down through its floor, and the lower cellar, a
    // crypt with a raised part, joined by the transitions keep-cellar-entry and
    // keep-cellar-stair of world.json. Nothing of a place shows the other, so each cellar is a
    // masonry room whose outside is black, whose walls are drawn toward the room only, and
    // which is lit by torches and candles.
    public static partial class DevelopmentWorld2Builder
    {
        public const string CellarPlaceId = "keep-cellar-upper";
        public const string LowerCellarPlaceId = "keep-cellar-lower";

        // The transition of world.json between the keep's cellar stair and the upper cellar's
        // stair.
        public const string CellarTransitionId = "keep-cellar-entry";

        // The transition of world.json between the upper cellar's stairwell and the lower
        // cellar's stair.
        public const string CellarStairTransitionId = "keep-cellar-stair";

        // The groups of the two cellars below the Environment root, and the prefixes of their
        // objects' names.
        public const string CellarGroupName = "KeepCellarUpper";
        public const string LowerCellarGroupName = "KeepCellarLower";
        public const string CellarPrefix = "Cellar";
        public const string LowerCellarPrefix = "LowerCellar";

        // The cellar stair of the keep's model in the floor of its east room, the model's west
        // room, in world space. These mirror the CELLAR_ constants of
        // tools/art/blender/building_build/pilot_keep.py through the keep's place and turn, which
        // put a point (x, y) of the model at (-22 - x, 23 - y): the well holds six steps of the
        // cellar's rise and tread that descend toward +Z from its head at yMin, the sixth 1.98 m
        // below the ground at its foot, each solid down to KeepCellarBottom. Before the head lies
        // a sill whose top is the ground's, west of the well the model's curb, east of it the
        // lining below the keep's wall, and past the foot the far curb, each KeepCellarLining
        // wide; the curbs stand KeepCellarCurbHeight above the floor. The transition volume
        // covers the two lowest steps.
        public static readonly Rect KeepCellarWell = Rect.MinMaxRect(-17.6f, 20.4f, -15.6f, 23.4f);
        public const int KeepCellarSteps = 6;
        public const float KeepCellarBottom = -2.5f;
        public const float KeepCellarLining = 0.3f;
        public const float KeepCellarSill = 0.2f;
        public const float KeepCellarCurbHeight = 0.5f;

        // The hole in the World's ground over the well, its sill, its curbs, and its lining, which
        // the model's colliders and the dark at the far end fill.
        public static Rect KeepCellarHole => Rect.MinMaxRect(
            KeepCellarWell.xMin - KeepCellarLining,
            KeepCellarWell.yMin - KeepCellarSill,
            KeepCellarWell.xMax + KeepCellarLining,
            KeepCellarWell.yMax + KeepCellarLining);

        // An underground room's walls are 3 m high and 0.5 m thick, and every masonry piece is
        // at most 8 m on a side.
        public const float CellarWallHeight = 3f;
        public const float CellarWallThickness = 0.5f;
        public const float CellarMaximumPiece = 8f;

        // The stair against a cellar's west wall rises north to the north wall's top: nine
        // 0.33 m steps with 0.5 m treads, 2 m wide, its top step against the north wall.
        public const int CellarStairSteps = 9;
        public const float CellarStairRise = 0.33f;
        public const float CellarStairTread = 0.5f;
        public const float CellarStairWidth = 2f;

        // The upper cellar's partition, a masonry wall along Z between the storeroom in the
        // west and the stairwell's part in the east, with a gateway open from the floor to the
        // wall top, and the gate's two leaves swung open against its east side.
        public const float CellarPartitionX = 12f;
        public const float CellarGatewaySouthZ = 1006f;
        public const float CellarGatewayNorthZ = 1008f;
        private const float GateLeafLength = 1f;
        private const float GateLeafHeight = 2f;
        private const float GateLeafThickness = 0.1f;

        // The stairwell in the upper cellar's floor against its east wall, entered from the
        // north: six steps of the stair's rise and tread descend toward -Z, the sixth 1.98 m
        // below the floor at the well's south end. The transition volume covers the two lowest.
        public static readonly Rect CellarStairwell = Rect.MinMaxRect(17.5f, 1002f, 19.5f, 1005f);
        public const int StairwellSteps = 6;
        private const float StairwellBottom = -2.5f;
        private const float StairwellVoidThickness = 0.2f;

        // The lower cellar's raised part at its east end, whose top is three steps up, and the
        // stair that leads onto it from the west, 6 m wide in the middle of the room.
        public const float PlatformWestX = 16f;
        public const int PlatformSteps = 3;
        public const float PlatformStairSouthZ = 1223f;
        public const float PlatformStairNorthZ = 1229f;

        // Every light of a cellar: wall torches and candles, warm point lights without shadows.
        // At most MaximumLightsPerPiece of them reach any lit piece of a room, so the player's
        // own light is the fourth of URP's four lights per object.
        public static readonly Color TorchColor = new Color(1.00f, 0.62f, 0.30f);
        public const float TorchRange = 7f;
        public const float TorchIntensity = 3f;
        public const float TorchHeight = 1.9f;
        public const float TorchArmLength = 0.3f;
        public const float CandleRange = 3.5f;
        public const float CandleIntensity = 1.5f;
        public const int MaximumLightsPerPiece = 3;

        // The curb of a stairwell or of the shaft's top, higher than a step.
        public const float HatchCurbWidth = 0.3f;
        public const float HatchCurbHeight = 0.5f;

        // An opening's click area reaches this far above the top of its pieces, and the area of an
        // opening on the floor, such as the shaft's top, this far below the floor too.
        public const float OpeningAreaClearance = 0.1f;

        // The black skin outside the walls reaches from this far below the floor up to the
        // floor's top, and is this thick.
        private const float VoidDepth = 30f;
        private const float VoidSkin = 0.05f;

        // The floor is a 0.5 m slab whose top is at the ground height.
        private const float FloorThickness = 0.5f;

        // The panels that close the top of the stair reach this high above the wall top.
        private const float StairPanelHeight = 2.2f;
        private const float StairPanelThickness = 0.2f;

        // The game side of the keep's cellar stair, which the keep's model builds with its
        // colliders: the World's ground leaves KeepCellarHole open for it, and here the dark that
        // the stair ends in, a black box that collides below the model's far curb, from the
        // well's bottom up to the ground, and the stair's opening. The keep's model stays as it
        // is imported.
        private static void BuildKeepCellarEntry(DevelopmentWorldBuilder builder, Transform town)
        {
            var well = KeepCellarWell;
            if (!Mathf.Approximately(well.height, KeepCellarSteps * CellarStairTread))
            {
                throw new InvalidOperationException("The keep's cellar well must hold its steps.");
            }

            var entry = builder.Group(town, "KeepCellarEntry");
            builder.VoidBox(entry, "CellarEntryDark",
                new Vector3(well.center.x, KeepCellarBottom * 0.5f, well.yMax + (KeepCellarLining * 0.5f)),
                new Vector3(well.width, -KeepCellarBottom, KeepCellarLining),
                true);

            // The click area: the well with the model's curb west of it, its sill, and its far
            // curb, from the well's bottom to above the curbs. Its ground point is the edge
            // between the two lowest steps.
            var hole = KeepCellarHole;
            var area = new Bounds();
            area.SetMinMax(
                new Vector3(hole.xMin, KeepCellarBottom, hole.yMin),
                new Vector3(well.xMax, KeepCellarCurbHeight + OpeningAreaClearance, hole.yMax));
            builder.NameOpening(
                CellarTransitionId,
                new Vector2(well.center.x, well.yMax - CellarStairTread),
                TransitionOpeningKind.StairsDown,
                area);
        }

        // The upper cellar below the keep: the room with its stair up to the keep, a storeroom
        // west of a partition with a gateway, and east of it a stairwell down to the lower
        // cellar. Lanes stay free from the stair's foot to the gateway and from the gateway to
        // the stairwell's entry, and nothing stands within 1.5 m of an arrival.
        private static void BuildKeepCellarUpper(DevelopmentWorldBuilder builder)
        {
            var cellar = BuildUndergroundRoom(
                builder, CellarGroupName, CellarPrefix, CellarPlaceId, CellarTransitionId, CellarStairwell);
            var palette = builder.Palette;
            var masonry = palette.Masonry;
            var wood = palette.Trunk;
            var place = Place(builder.Manifest, CellarPlaceId).bounds;
            const float wall = CellarWallThickness;

            // The partition from the south wall to the north wall, open at the gateway.
            var half = wall * 0.5f;
            WallPieces(builder, cellar, CellarPrefix + "PartitionSouth", false, CellarPartitionX,
                place.minimumZ + wall, CellarGatewaySouthZ, masonry);
            WallPieces(builder, cellar, CellarPrefix + "PartitionNorth", false, CellarPartitionX,
                CellarGatewayNorthZ, place.maximumZ - wall, masonry);
            var leafX = CellarPartitionX + half + (GateLeafThickness * 0.5f);
            builder.Box(cellar, CellarPrefix + "GateLeafSouth",
                new Vector3(leafX, GateLeafHeight * 0.5f, CellarGatewaySouthZ - (GateLeafLength * 0.5f)),
                new Vector3(GateLeafThickness, GateLeafHeight, GateLeafLength), wood);
            builder.Box(cellar, CellarPrefix + "GateLeafNorth",
                new Vector3(leafX, GateLeafHeight * 0.5f, CellarGatewayNorthZ + (GateLeafLength * 0.5f)),
                new Vector3(GateLeafThickness, GateLeafHeight, GateLeafLength), wood);

            // The storeroom: barrels in its south-west corner and along the north wall, stacked
            // crates, and a table with two stools, all of wood and collidable.
            var barrel = new Vector3(0.8f, 1f, 0.8f);
            var barrels = new[]
            {
                new Vector2(0.95f, 1000.95f), new Vector2(1.85f, 1000.95f), new Vector2(0.95f, 1001.85f),
                new Vector2(4.6f, 1013f), new Vector2(5.5f, 1013f), new Vector2(5.05f, 1012.1f)
            };
            for (var index = 0; index < barrels.Length; index++)
            {
                builder.Box(cellar, CellarPrefix + "Barrel" + (index + 1).ToString("00"),
                    new Vector3(barrels[index].x, barrel.y * 0.5f, barrels[index].y), barrel, wood);
            }

            builder.Box(cellar, CellarPrefix + "Crate01", new Vector3(8f, 0.6f, 1012.8f), new Vector3(1.2f, 1.2f, 1.2f), wood);
            builder.Box(cellar, CellarPrefix + "Crate02", new Vector3(8.05f, 1.65f, 1012.85f), new Vector3(0.9f, 0.9f, 0.9f), wood, true, 15f);
            builder.Box(cellar, CellarPrefix + "Crate03", new Vector3(9.5f, 0.5f, 1012.9f), Vector3.one, wood, true, -10f);
            builder.Box(cellar, CellarPrefix + "Crate04", new Vector3(10.6f, 0.6f, 1001.2f), new Vector3(1.2f, 1.2f, 1.2f), wood);
            builder.Box(cellar, CellarPrefix + "Crate05", new Vector3(10.6f, 1.6f, 1001.2f), new Vector3(0.8f, 0.8f, 0.8f), wood, true, -20f);

            const float tableTop = 0.84f;
            const float topThickness = 0.08f;
            var table = new Vector2(6f, 1002.5f);
            builder.Box(cellar, CellarPrefix + "TableTop", new Vector3(table.x, tableTop - (topThickness * 0.5f), table.y),
                new Vector3(2f, topThickness, 1f), wood);
            var legHeight = tableTop - topThickness;
            var legs = new[] { new Vector2(-0.9f, -0.4f), new Vector2(0.9f, -0.4f), new Vector2(-0.9f, 0.4f), new Vector2(0.9f, 0.4f) };
            for (var index = 0; index < legs.Length; index++)
            {
                builder.Box(cellar, CellarPrefix + "TableLeg" + (index + 1).ToString("00"),
                    new Vector3(table.x + legs[index].x, legHeight * 0.5f, table.y + legs[index].y),
                    new Vector3(0.1f, legHeight, 0.1f), wood);
            }

            builder.Box(cellar, CellarPrefix + "Stool01", new Vector3(5.6f, 0.225f, 1003.45f), new Vector3(0.4f, 0.45f, 0.4f), wood);
            builder.Box(cellar, CellarPrefix + "Stool02", new Vector3(6.4f, 0.225f, 1001.55f), new Vector3(0.4f, 0.45f, 0.4f), wood);

            BuildStairwell(builder, cellar, place);

            // Two torches in the storeroom, one in the east part beside the stairwell, and a
            // candle on the table.
            Torch(builder, cellar, CellarPrefix + "Torch01", new Vector2(3.5f, place.minimumZ + wall), Vector3.forward);
            Torch(builder, cellar, CellarPrefix + "Torch02", new Vector2(6.8f, place.maximumZ - wall), Vector3.back);
            Torch(builder, cellar, CellarPrefix + "Torch03", new Vector2(place.maximumX - wall, 1008.5f), Vector3.left);
            builder.Candle(cellar, CellarPrefix + "Candle01", new Vector3(6.5f, tableTop, 1002.6f), TorchColor, CandleRange, CandleIntensity);
        }

        // The stairwell in the upper cellar's floor, which the room leaves open: six masonry
        // steps down toward -Z from its north end, black collidable sides and bottom below the
        // floor, so nobody leaves the steps and nothing shows the room's underside, and a stone
        // curb higher than a step along its west side and its south end on the floor.
        private static void BuildStairwell(DevelopmentWorldBuilder builder, Transform cellar, WorldBoundsDocument place)
        {
            var well = CellarStairwell;
            var masonry = builder.Palette.Masonry;
            var centerX = well.center.x;
            if (!Mathf.Approximately(well.height, StairwellSteps * CellarStairTread)
                || !Mathf.Approximately(well.xMax, place.maximumX - CellarWallThickness))
            {
                throw new InvalidOperationException("The stairwell must hold its steps against the cellar's east wall.");
            }

            for (var index = 0; index < StairwellSteps; index++)
            {
                var top = -CellarStairRise * (index + 1);
                var north = well.yMax - (CellarStairTread * index);
                builder.Box(cellar, CellarPrefix + "StairDown" + (index + 1).ToString("00"),
                    new Vector3(centerX, (top + StairwellBottom) * 0.5f, north - (CellarStairTread * 0.5f)),
                    new Vector3(well.width, top - StairwellBottom, CellarStairTread), masonry);
            }

            // The black sides from the floor slab's underside down past the bottom, and the
            // bottom under the steps, all collidable.
            const float t = StairwellVoidThickness;
            var sideTop = -FloorThickness;
            var sideBottom = StairwellBottom - t;
            var sideY = (sideTop + sideBottom) * 0.5f;
            var sideHeight = sideTop - sideBottom;
            var outerDepth = well.height + (t * 2f);
            builder.VoidBox(cellar, CellarPrefix + "StairwellVoidWest",
                new Vector3(well.xMin - (t * 0.5f), sideY, well.center.y), new Vector3(t, sideHeight, outerDepth), true);
            builder.VoidBox(cellar, CellarPrefix + "StairwellVoidEast",
                new Vector3(well.xMax + (t * 0.5f), sideY, well.center.y), new Vector3(t, sideHeight, outerDepth), true);
            builder.VoidBox(cellar, CellarPrefix + "StairwellVoidSouth",
                new Vector3(centerX, sideY, well.yMin - (t * 0.5f)), new Vector3(well.width, sideHeight, t), true);
            builder.VoidBox(cellar, CellarPrefix + "StairwellVoidNorth",
                new Vector3(centerX, sideY, well.yMax + (t * 0.5f)), new Vector3(well.width, sideHeight, t), true);
            builder.VoidBox(cellar, CellarPrefix + "StairwellVoidBottom",
                new Vector3(centerX, StairwellBottom - (t * 0.5f), well.center.y), new Vector3(well.width, t, well.height), true);

            // The curb on the floor, along the west side from the south end to the entry, and
            // along the south end to the east wall.
            var curbSouth = well.yMin - HatchCurbWidth;
            builder.Box(cellar, CellarPrefix + "StairwellCurbWest",
                new Vector3(well.xMin - (HatchCurbWidth * 0.5f), HatchCurbHeight * 0.5f, (curbSouth + well.yMax) * 0.5f),
                new Vector3(HatchCurbWidth, HatchCurbHeight, well.yMax - curbSouth), masonry);
            builder.Box(cellar, CellarPrefix + "StairwellCurbSouth",
                new Vector3((well.xMin + well.xMax) * 0.5f, HatchCurbHeight * 0.5f, well.yMin - (HatchCurbWidth * 0.5f)),
                new Vector3(well.width, HatchCurbHeight, HatchCurbWidth), masonry);

            // The click area: the well with its curbs and its black sides, from the black bottom
            // to above the curbs.
            var area = new Bounds();
            area.SetMinMax(
                new Vector3(Mathf.Min(well.xMin - HatchCurbWidth, well.xMin - t), sideBottom, Mathf.Min(curbSouth, well.yMin - t)),
                new Vector3(well.xMax + t, HatchCurbHeight + OpeningAreaClearance, well.yMax + t));
            builder.NameOpening(
                CellarStairTransitionId,
                new Vector2(centerX, well.yMin + CellarStairTread),
                TransitionOpeningKind.StairsDown,
                area);
        }

        // The lower cellar, a crypt: the room with its stair up to the stairwell, a raised part
        // at its east end with three steps up to it from the west and a ledge beside them, an
        // altar on it, four tombs along the walls of the lower part, and two pillars.
        private static void BuildKeepCellarLower(DevelopmentWorldBuilder builder)
        {
            var crypt = BuildUndergroundRoom(
                builder, LowerCellarGroupName, LowerCellarPrefix, LowerCellarPlaceId, CellarStairTransitionId, null);
            var masonry = builder.Palette.Masonry;
            var place = Place(builder.Manifest, LowerCellarPlaceId).bounds;
            const float wall = CellarWallThickness;
            var innerSouth = place.minimumZ + wall;
            var innerNorth = place.maximumZ - wall;
            var innerEast = place.maximumX - wall;
            var platformTop = PlatformSteps * CellarStairRise;

            // The platform across the room's whole depth, in pieces of at most 8 m.
            var platformRows = Pieces(innerNorth - innerSouth);
            var platformDepth = (innerNorth - innerSouth) / platformRows;
            for (var row = 0; row < platformRows; row++)
            {
                builder.Box(crypt, LowerCellarPrefix + "Platform_" + row,
                    new Vector3((PlatformWestX + innerEast) * 0.5f, platformTop * 0.5f, innerSouth + (platformDepth * (row + 0.5f))),
                    new Vector3(innerEast - PlatformWestX, platformTop, platformDepth), masonry);
            }

            // Its steps rise toward +X, their edges on multiples of 0.5 m; the top step is at the
            // platform's height.
            var stairFoot = PlatformWestX - (PlatformSteps * CellarStairTread);
            var stairWidth = PlatformStairNorthZ - PlatformStairSouthZ;
            for (var index = 0; index < PlatformSteps; index++)
            {
                var top = CellarStairRise * (index + 1);
                builder.Box(crypt, LowerCellarPrefix + "PlatformStep" + (index + 1).ToString("00"),
                    new Vector3(stairFoot + (CellarStairTread * (index + 0.5f)), top * 0.5f, (PlatformStairSouthZ + PlatformStairNorthZ) * 0.5f),
                    new Vector3(CellarStairTread, top, stairWidth), masonry);
            }

            // The altar on the platform, the tombs along the north and south walls of the lower
            // part, and two pillars to judge how much a pillar hides.
            var altar = new Vector3(20f, platformTop, (innerSouth + innerNorth) * 0.5f);
            var altarSize = new Vector3(1f, 0.9f, 2.2f);
            builder.Box(crypt, LowerCellarPrefix + "Altar",
                altar + new Vector3(0f, altarSize.y * 0.5f, 0f), altarSize, masonry);
            var tomb = new Vector3(2.2f, 0.8f, 1f);
            var tombs = new[]
            {
                new Vector2(5f, innerSouth + 0.6f), new Vector2(11.5f, innerSouth + 0.6f),
                new Vector2(5f, innerNorth - 0.6f), new Vector2(11.5f, innerNorth - 0.6f)
            };
            for (var index = 0; index < tombs.Length; index++)
            {
                builder.Box(crypt, LowerCellarPrefix + "Tomb" + (index + 1).ToString("00"),
                    new Vector3(tombs[index].x, tomb.y * 0.5f, tombs[index].y), tomb, masonry);
            }

            var pillar = new Vector3(0.8f, CellarWallHeight, 0.8f);
            builder.Box(crypt, LowerCellarPrefix + "Pillar01", new Vector3(8f, pillar.y * 0.5f, 1223.5f), pillar, masonry);
            builder.Box(crypt, LowerCellarPrefix + "Pillar02", new Vector3(8f, pillar.y * 0.5f, 1228.5f), pillar, masonry);

            // Two torches in the lower part, one on each long wall, and two candles on the altar.
            Torch(builder, crypt, LowerCellarPrefix + "Torch01", new Vector2(9f, innerSouth), Vector3.forward);
            Torch(builder, crypt, LowerCellarPrefix + "Torch02", new Vector2(9f, innerNorth), Vector3.back);
            var altarTop = altar.y + altarSize.y;
            builder.Candle(crypt, LowerCellarPrefix + "Candle01", new Vector3(altar.x, altarTop, altar.z - 0.6f),
                TorchColor, CandleRange, CandleIntensity);
            builder.Candle(crypt, LowerCellarPrefix + "Candle02", new Vector3(altar.x, altarTop, altar.z + 0.6f),
                TorchColor, CandleRange, CandleIntensity);
        }

        // A torch on a wall's inner face, its flame TorchHeight above the floor and
        // TorchArmLength out into the room along the wall's normal.
        private static void Torch(DevelopmentWorldBuilder builder, Transform room, string name, Vector2 wallFace, Vector3 normal)
        {
            var flame = new Vector3(wallFace.x, TorchHeight, wallFace.y) + (normal * TorchArmLength);
            builder.WallTorch(room, name, flame, normal, TorchArmLength, TorchColor, TorchRange, TorchIntensity);
        }

        // An underground room on its place, open at the top: a masonry floor whose top is at the
        // ground height, with an optional hole for a stairwell, walls whose outer faces lie on
        // the place's rectangle, a stair up against the west wall to the given transition,
        // closed at the top by black panels, and a black skin around it up to the floor's top and
        // under it. The walls and the panels are drawn toward the room only, so the camera's side
        // of the room is open. The transition volume of the stair covers its top two steps. Every
        // object's name starts with the prefix, and the room's group lies below the Environment
        // root.
        private static Transform BuildUndergroundRoom(
            DevelopmentWorldBuilder builder,
            string groupName,
            string prefix,
            string placeId,
            string stairTransitionId,
            Rect? floorHole)
        {
            var place = Place(builder.Manifest, placeId).bounds;
            var room = builder.Group(builder.Environment, groupName);
            var masonry = builder.Palette.Masonry;
            var minX = place.minimumX;
            var maxX = place.maximumX;
            var minZ = place.minimumZ;
            var maxZ = place.maximumZ;
            const float wall = CellarWallThickness;
            const float height = CellarWallHeight;

            // The floor, its top at the ground height, under the whole room and its walls.
            Slab(builder, room, prefix + "Floor", Rect.MinMaxRect(minX, minZ, maxX, maxZ), floorHole, -FloorThickness, 0f, false);

            // The north and south walls run the full width, the west and east walls between them.
            // Each is drawn on its face toward the room only, so it hides nothing while the camera
            // is behind it.
            WallPieces(builder, room, prefix + "WallNorth", true, maxZ - (wall * 0.5f), minX, maxX, masonry, Vector3.back);
            WallPieces(builder, room, prefix + "WallSouth", true, minZ + (wall * 0.5f), minX, maxX, masonry, Vector3.forward);
            WallPieces(builder, room, prefix + "WallWest", false, minX + (wall * 0.5f), minZ + wall, maxZ - wall, masonry, Vector3.right);
            WallPieces(builder, room, prefix + "WallEast", false, maxX - (wall * 0.5f), minZ + wall, maxZ - wall, masonry, Vector3.left);

            // The stair rises north from its foot to the north wall's inner face, where its top
            // step ends at the wall top. Its step edges lie on multiples of 0.5 m.
            var stairWest = minX + wall;
            var stairEast = stairWest + CellarStairWidth;
            var stairTop = maxZ - wall;
            var stairFoot = stairTop - (CellarStairSteps * CellarStairTread);
            var topStep = CellarStairSteps * CellarStairRise;
            if (topStep > height
                || height - topStep >= DevelopmentWorldBuilder.StepHeight
                || !Mathf.Approximately(stairFoot * 2f, Mathf.Round(stairFoot * 2f)))
            {
                throw new InvalidOperationException("The stair of " + placeId + " must end at the north wall's top.");
            }

            builder.Stairs(room, prefix + "Stair", (stairWest + stairEast) * 0.5f, CellarStairWidth, stairFoot,
                CellarStairSteps, CellarStairRise, CellarStairTread, masonry);

            // Black panels close the stair's top: one on the north wall above it, one on the west
            // wall beside its upper steps, and one along their open east side, so no character or
            // Mob steps off the top onto a wall. Each is drawn on its face toward the room only,
            // the east one on its face away from the stair.
            var panelTop = height + StairPanelHeight;
            var panelSouth = stairTop - (4f * CellarStairTread);
            var panelEast = stairEast + StairPanelThickness;
            StairPanel(builder, room, prefix + "StairEndPanel",
                new Vector3((minX + panelEast) * 0.5f, (height + panelTop) * 0.5f, maxZ - (wall * 0.5f)),
                new Vector3(panelEast - minX, StairPanelHeight, wall), Vector3.back);
            StairPanel(builder, room, prefix + "StairWestPanel",
                new Vector3(minX + (wall * 0.5f), (height + panelTop) * 0.5f, (panelSouth + stairTop) * 0.5f),
                new Vector3(wall, StairPanelHeight, stairTop - panelSouth), Vector3.right);
            StairPanel(builder, room, prefix + "StairEastPanel",
                new Vector3(stairEast + (StairPanelThickness * 0.5f), panelTop * 0.5f, (panelSouth + stairTop) * 0.5f),
                new Vector3(StairPanelThickness, panelTop, stairTop - panelSouth), Vector3.right);

            // The click area: the whole stair with the black panels it ends in, from its first
            // step's front to the room's north edge and from the floor to above the panels. A
            // pointer on the stair's upper part ends on a panel as often as on a step.
            var area = new Bounds();
            area.SetMinMax(
                new Vector3(minX, 0f, stairFoot),
                new Vector3(panelEast, panelTop + OpeningAreaClearance, maxZ));
            builder.NameOpening(
                stairTransitionId,
                new Vector2((stairWest + stairEast) * 0.5f, stairTop - (CellarStairTread * 0.5f)),
                TransitionOpeningKind.StairsUp,
                area);

            // The black skin: around the walls' outer faces from far below the floor up to the
            // floor's top, and a slab under the floor, so the room is black from outside and below
            // while the walls on the camera's side are not drawn.
            var skinBottom = -VoidDepth;
            const float skinTop = 0f;
            var skinHeight = skinTop - skinBottom;
            var skinY = (skinBottom + skinTop) * 0.5f;
            var outerWidth = maxX - minX + (VoidSkin * 2f);
            var centerX = (minX + maxX) * 0.5f;
            var centerZ = (minZ + maxZ) * 0.5f;
            builder.VoidBox(room, prefix + "VoidNorth", new Vector3(centerX, skinY, maxZ + (VoidSkin * 0.5f)),
                new Vector3(outerWidth, skinHeight, VoidSkin));
            builder.VoidBox(room, prefix + "VoidSouth", new Vector3(centerX, skinY, minZ - (VoidSkin * 0.5f)),
                new Vector3(outerWidth, skinHeight, VoidSkin));
            builder.VoidBox(room, prefix + "VoidWest", new Vector3(minX - (VoidSkin * 0.5f), skinY, centerZ),
                new Vector3(VoidSkin, skinHeight, maxZ - minZ));
            builder.VoidBox(room, prefix + "VoidEast", new Vector3(maxX + (VoidSkin * 0.5f), skinY, centerZ),
                new Vector3(VoidSkin, skinHeight, maxZ - minZ));
            Slab(builder, room, prefix + "VoidBelow",
                Rect.MinMaxRect(minX - VoidSkin, minZ - VoidSkin, maxX + VoidSkin, maxZ + VoidSkin),
                floorHole, -FloorThickness - VoidSkin, -FloorThickness, true);
            return room;
        }

        // A horizontal slab over the area between two heights, around an optional hole: the
        // parts west and east of the hole over the whole depth, and those south and north of it
        // between them, each in equal pieces of at most CellarMaximumPiece. A void slab is
        // black, without colliders or shadows; any other is collidable masonry.
        private static void Slab(
            DevelopmentWorldBuilder builder,
            Transform parent,
            string name,
            Rect area,
            Rect? hole,
            float bottom,
            float top,
            bool isVoid)
        {
            if (hole == null)
            {
                SlabPart(builder, parent, name, area, bottom, top, isVoid);
                return;
            }

            var cut = hole.Value;
            if (cut.xMin <= area.xMin || cut.xMax >= area.xMax || cut.yMin <= area.yMin || cut.yMax >= area.yMax)
            {
                throw new InvalidOperationException("The hole in " + name + " must lie inside it.");
            }

            SlabPart(builder, parent, name + "West", Rect.MinMaxRect(area.xMin, area.yMin, cut.xMin, area.yMax), bottom, top, isVoid);
            SlabPart(builder, parent, name + "East", Rect.MinMaxRect(cut.xMax, area.yMin, area.xMax, area.yMax), bottom, top, isVoid);
            SlabPart(builder, parent, name + "South", Rect.MinMaxRect(cut.xMin, area.yMin, cut.xMax, cut.yMin), bottom, top, isVoid);
            SlabPart(builder, parent, name + "North", Rect.MinMaxRect(cut.xMin, cut.yMax, cut.xMax, area.yMax), bottom, top, isVoid);
        }

        private static void SlabPart(
            DevelopmentWorldBuilder builder,
            Transform parent,
            string name,
            Rect area,
            float bottom,
            float top,
            bool isVoid)
        {
            if (area.width <= 0.0001f || area.height <= 0.0001f)
            {
                return;
            }

            var columns = Pieces(area.width);
            var rows = Pieces(area.height);
            var width = area.width / columns;
            var depth = area.height / rows;
            for (var row = 0; row < rows; row++)
            {
                for (var column = 0; column < columns; column++)
                {
                    var center = new Vector3(area.xMin + (width * (column + 0.5f)), (bottom + top) * 0.5f, area.yMin + (depth * (row + 0.5f)));
                    var size = new Vector3(width, top - bottom, depth);
                    var pieceName = name + "_" + column + "_" + row;
                    if (isVoid)
                    {
                        builder.VoidBox(parent, pieceName, center, size);
                    }
                    else
                    {
                        builder.Box(parent, pieceName, center, size, builder.Palette.Masonry);
                    }
                }
            }
        }

        // One straight wall of a cellar along X or Z, from one end to the other, in equal
        // pieces of at most CellarMaximumPiece. A wall on the room's boundary names the face it
        // is drawn on, the one toward the room; a wall inside the room, such as the partition,
        // stands whole.
        private static void WallPieces(
            DevelopmentWorldBuilder builder,
            Transform parent,
            string name,
            bool alongX,
            float line,
            float from,
            float to,
            Material material,
            Vector3? drawnFace = null)
        {
            var count = Pieces(to - from);
            var length = (to - from) / count;
            for (var index = 0; index < count; index++)
            {
                var middle = from + (length * (index + 0.5f));
                var center = alongX
                    ? new Vector3(middle, CellarWallHeight * 0.5f, line)
                    : new Vector3(line, CellarWallHeight * 0.5f, middle);
                var size = alongX
                    ? new Vector3(length, CellarWallHeight, CellarWallThickness)
                    : new Vector3(CellarWallThickness, CellarWallHeight, length);
                if (drawnFace.HasValue)
                {
                    builder.OneSidedBox(parent, name + "_" + index, center, size, drawnFace.Value, material);
                }
                else
                {
                    builder.Box(parent, name + "_" + index, center, size, material);
                }
            }
        }

        // A black panel of the dark that closes a stair's top: collidable, without shadows, and
        // drawn on the given face only.
        private static void StairPanel(
            DevelopmentWorldBuilder builder,
            Transform room,
            string name,
            Vector3 center,
            Vector3 size,
            Vector3 drawnFace)
        {
            DevelopmentWorldBuilder.CastNoShadows(builder.OneSidedBox(room, name, center, size, drawnFace, builder.Palette.Void));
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
