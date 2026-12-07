using System;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Worlds;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The underground area of Development World 2, north of the manifest's undergroundStartZ,
    // and its way in: the stone stair down through the floor of the pilot keep's east room, the
    // upper cellar, a storeroom with a stairwell down through its floor, and the lower cellar, a
    // crypt with a raised part, joined by the transitions keep-cellar-entry and
    // keep-cellar-stair of world.json. Each cellar is an underground room from Blender, whose
    // walls are drawn toward the room only and which brings its stone, wood, and lights; the
    // builder places it on its place and adds the black around it, so nothing of a place shows
    // the other.
    public static partial class DevelopmentWorld2Builder
    {
        public const string CellarPlaceId = "keep-cellar-upper";
        public const string LowerCellarPlaceId = "keep-cellar-lower";

        // The models of the two cellars, underground rooms of the art pipeline built by
        // tools/art/blender/underground_build/keep_cellar.py.
        public const string CellarAsset = "art/Underground/KeepCellarUpper";
        public const string LowerCellarAsset = "art/Underground/KeepCellarLower";

        // The transition of world.json between the keep's cellar stair and the upper cellar's
        // stair.
        public const string CellarTransitionId = "keep-cellar-entry";

        // The transition of world.json between the upper cellar's stairwell and the lower
        // cellar's stair.
        public const string CellarStairTransitionId = "keep-cellar-stair";

        // The groups of the two cellars below the Environment root, which hold the room's model
        // and the dark the builder adds, and the prefixes of the names of that dark.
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

        // An underground room's walls are 3 m high and 0.5 m thick, and every drawn floor, wall,
        // or platform piece is at most 8 m on a side. These mirror WALL_HEIGHT, WALL_THICKNESS,
        // and MAXIMUM_PIECE of tools/art/blender/underground_build/room.py.
        public const float CellarWallHeight = 3f;
        public const float CellarWallThickness = 0.5f;
        public const float CellarMaximumPiece = 8f;

        // The stair against a cellar's west wall rises north to the north wall's top: nine
        // 0.33 m steps with 0.5 m treads, 2 m wide, its top step against the north wall. These
        // mirror STAIR_STEPS, STAIR_RISE, TREAD, and STAIR_WIDTH of keep_cellar.py.
        public const int CellarStairSteps = 9;
        public const float CellarStairRise = 0.33f;
        public const float CellarStairTread = 0.5f;
        public const float CellarStairWidth = 2f;

        // The stairwell in the upper cellar's floor against its east wall, entered from the
        // north: six steps of the stair's rise and tread descend toward -Z, the sixth 1.98 m
        // below the floor at the well's south end, each solid down to StairwellBottom. The
        // transition volume covers the two lowest. These mirror the well and the steps of
        // build_upper in keep_cellar.py through the place's south-west corner.
        public static readonly Rect CellarStairwell = Rect.MinMaxRect(17.5f, 1002f, 19.5f, 1005f);
        public const int StairwellSteps = 6;
        private const float StairwellBottom = -2.5f;
        private const float StairwellVoidThickness = 0.2f;

        // At most MaximumLightsPerPiece lights reach any lit piece of an underground room, so the
        // player's own light is the fourth of URP's four lights per object; it mirrors
        // MAXIMUM_LIGHTS of room.py.
        public const int MaximumLightsPerPiece = 3;

        // The curb of a stairwell or of the shaft's top, higher than a step. The stairwell's
        // mirror its curbs in keep_cellar.py.
        public const float HatchCurbWidth = 0.3f;
        public const float HatchCurbHeight = 0.5f;

        // An opening's click area reaches this far above the top of its pieces, and the area of an
        // opening on the floor, such as the shaft's top, this far below the floor too.
        public const float OpeningAreaClearance = 0.1f;

        // The black skin outside the walls reaches from this far below the floor up to the
        // floor's top, and is this thick.
        private const float VoidDepth = 30f;
        private const float VoidSkin = 0.05f;

        // The floor's colliders reach 0.5 m below its top at the ground height; this mirrors
        // FLOOR_THICKNESS of room.py.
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

        // The upper cellar below the keep, its model a storeroom west of a wall with an arched
        // gateway and east of it a stairwell down to the lower cellar. Here the stairwell's dark
        // and its opening.
        private static void BuildKeepCellarUpper(DevelopmentWorldBuilder builder)
        {
            var cellar = BuildUndergroundRoom(
                builder, CellarGroupName, CellarAsset, CellarPrefix, CellarPlaceId, CellarTransitionId, CellarStairwell);
            BuildStairwell(builder, cellar, Place(builder.Manifest, CellarPlaceId).bounds);
        }

        // The stairwell in the upper cellar's floor, which the model leaves open and fills with
        // six steps down toward -Z from its north end and a curb higher than a step along its
        // west side and its south end. Here its black collidable sides and bottom below the
        // floor's colliders, so nobody leaves the steps and nothing shows the room's underside,
        // and its opening.
        private static void BuildStairwell(DevelopmentWorldBuilder builder, Transform cellar, WorldBoundsDocument place)
        {
            var well = CellarStairwell;
            var centerX = well.center.x;
            if (!Mathf.Approximately(well.height, StairwellSteps * CellarStairTread)
                || !Mathf.Approximately(well.xMax, place.maximumX - CellarWallThickness))
            {
                throw new InvalidOperationException("The stairwell must hold its steps against the cellar's east wall.");
            }

            // The black sides from the floor's underside down past the bottom, and the bottom
            // under the steps, all collidable.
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

            // The click area: the well with the model's curbs and the black sides, from the black
            // bottom to above the curbs.
            var curbSouth = well.yMin - HatchCurbWidth;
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

        // The lower cellar, a crypt, its model with a raised part at its east end reached by
        // three steps from the west, an altar on it, four tombs, and two pillars.
        private static void BuildKeepCellarLower(DevelopmentWorldBuilder builder)
        {
            BuildUndergroundRoom(
                builder, LowerCellarGroupName, LowerCellarAsset, LowerCellarPrefix, LowerCellarPlaceId, CellarStairTransitionId, null);
        }

        // An underground room on its place, open at the top: the room's model from Blender, whose
        // root stands on the place's south-west corner, with its floor, its outer walls drawn
        // toward the room only, its stair up against the west wall, its furniture, and its
        // lights, as Underground Rooms in docs/ART_PIPELINE.md describes. Here the dark around
        // it: black panels that close the stair's top, a black skin around the room up to the
        // floor's top and under it, with an optional hole for a stairwell, and the stair's
        // opening. The transition volume of the stair covers its top two steps. Every object the
        // builder adds is named with the prefix, and the room's group lies below the Environment
        // root.
        private static Transform BuildUndergroundRoom(
            DevelopmentWorldBuilder builder,
            string groupName,
            string asset,
            string prefix,
            string placeId,
            string stairTransitionId,
            Rect? floorHole)
        {
            var place = Place(builder.Manifest, placeId).bounds;
            var room = builder.Group(builder.Environment, groupName);
            var minX = place.minimumX;
            var maxX = place.maximumX;
            var minZ = place.minimumZ;
            var maxZ = place.maximumZ;
            const float wall = CellarWallThickness;
            const float height = CellarWallHeight;

            PlaceRoomModel(room, asset, place, true);

            // The model's stair rises north from its foot to the north wall's inner face, where its
            // top step ends at the wall top.
            var stairWest = minX + wall;
            var stairEast = stairWest + CellarStairWidth;
            var stairTop = maxZ - wall;
            var stairFoot = stairTop - (CellarStairSteps * CellarStairTread);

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
            // floor's top, and a slab under the floor's colliders, so the room is black from
            // outside and below while the walls on the camera's side are not drawn.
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
            VoidSlab(builder, room, prefix + "VoidBelow",
                Rect.MinMaxRect(minX - VoidSkin, minZ - VoidSkin, maxX + VoidSkin, maxZ + VoidSkin),
                floorHole, -FloorThickness - VoidSkin, -FloorThickness);
            return room;
        }

        // An underground room's model from Blender, placed whole in the room's group with its root
        // on the place's south-west corner at the World's ground height, not turned, and staying
        // as it is imported. A walled room must bring a OneSidedWall, or it was not imported as an
        // underground room; a room over a World's terrain, such as the mine, has no wall.
        private static void PlaceRoomModel(Transform group, string asset, WorldBoundsDocument place, bool walled)
        {
            var path = ArtAssetManifests.LoadAsset(asset).UnityTargetPath;
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (model == null || (walled && model.GetComponentInChildren<OneSidedWall>(true) == null))
            {
                throw new InvalidOperationException(path + " must be imported as an underground room.");
            }

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, group);
            instance.transform.localPosition = new Vector3(place.minimumX, 0f, place.minimumZ);
            instance.transform.localRotation = Quaternion.identity;
        }

        // A black horizontal slab between two heights, without colliders or shadows, around an
        // optional hole: the parts west and east of the hole over the whole depth, and those
        // south and north of it between them, each in equal pieces of at most CellarMaximumPiece.
        private static void VoidSlab(
            DevelopmentWorldBuilder builder,
            Transform parent,
            string name,
            Rect area,
            Rect? hole,
            float bottom,
            float top)
        {
            if (hole == null)
            {
                VoidSlabPart(builder, parent, name, area, bottom, top);
                return;
            }

            var cut = hole.Value;
            if (cut.xMin <= area.xMin || cut.xMax >= area.xMax || cut.yMin <= area.yMin || cut.yMax >= area.yMax)
            {
                throw new InvalidOperationException("The hole in " + name + " must lie inside it.");
            }

            VoidSlabPart(builder, parent, name + "West", Rect.MinMaxRect(area.xMin, area.yMin, cut.xMin, area.yMax), bottom, top);
            VoidSlabPart(builder, parent, name + "East", Rect.MinMaxRect(cut.xMax, area.yMin, area.xMax, area.yMax), bottom, top);
            VoidSlabPart(builder, parent, name + "South", Rect.MinMaxRect(cut.xMin, area.yMin, cut.xMax, cut.yMin), bottom, top);
            VoidSlabPart(builder, parent, name + "North", Rect.MinMaxRect(cut.xMin, cut.yMax, cut.xMax, area.yMax), bottom, top);
        }

        private static void VoidSlabPart(
            DevelopmentWorldBuilder builder,
            Transform parent,
            string name,
            Rect area,
            float bottom,
            float top)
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
                    builder.VoidBox(parent, name + "_" + column + "_" + row, center, new Vector3(width, top - bottom, depth));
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
