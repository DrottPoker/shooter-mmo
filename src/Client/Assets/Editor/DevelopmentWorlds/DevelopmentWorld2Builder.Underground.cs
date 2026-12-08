using System;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Worlds;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The underground area of Development World 2, north of the manifest's undergroundStartZ,
    // and its way in: the stone stair down through the floor of the pilot keep's east room, the
    // upper cellar, a storeroom with a stair down through its floor, and the lower cellar, a
    // crypt with a raised part, joined by the transitions keep-cellar-entry and
    // keep-cellar-stair of world.json. Each cellar is an underground room that
    // UndergroundRoomBuilder builds from its room map and the underground kit, so nothing of a
    // place shows the other.
    public static partial class DevelopmentWorld2Builder
    {
        public const string CellarPlaceId = "keep-cellar-upper";
        public const string LowerCellarPlaceId = "keep-cellar-lower";

        // The transition of world.json between the keep's cellar stair and the upper cellar's
        // stair.
        public const string CellarTransitionId = "keep-cellar-entry";

        // The groups of the two cellars below the Environment root, which hold the room's pieces
        // and the dark the room builder adds.
        public const string CellarGroupName = "KeepCellarUpper";
        public const string LowerCellarGroupName = "KeepCellarLower";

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

        // The steps of the keep's cellar stair: 0.33 m rises with 0.5 m treads. These mirror
        // CELLAR_RISE and TREAD of pilot_keep.py.
        public const float CellarStairRise = 0.33f;
        public const float CellarStairTread = 0.5f;

        // At most MaximumLightsPerPiece lights reach any renderer of an underground room, so the
        // player's own light is the fourth of URP's four lights per object. UndergroundRoomBuilder
        // checks it on every room it builds.
        public const int MaximumLightsPerPiece = 3;

        // The curb around the mine shaft's top, higher than a step.
        public const float HatchCurbWidth = 0.3f;
        public const float HatchCurbHeight = 0.5f;

        // An opening's click area reaches this far above the top of its pieces, and the area of an
        // opening on the floor, such as the shaft's top, this far below the floor too.
        public const float OpeningAreaClearance = 0.1f;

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

        // The upper cellar below the keep, a storeroom west of a partition with an arched gateway
        // and east of it a stair down to the lower cellar, built from its map.
        private static void BuildKeepCellarUpper(DevelopmentWorldBuilder builder)
        {
            EnsureTerrainDirectory();
            UndergroundRoomBuilder.Build(builder, CellarGroupName, CellarPlaceId, TerrainDirectory);
        }

        // The lower cellar, a crypt with a raised part at its east end reached by a stair from the
        // west, an altar on it, four tombs, and two pillars, built from its map.
        private static void BuildKeepCellarLower(DevelopmentWorldBuilder builder)
        {
            EnsureTerrainDirectory();
            UndergroundRoomBuilder.Build(builder, LowerCellarGroupName, LowerCellarPlaceId, TerrainDirectory);
        }

        // An underground room's model from Blender, placed whole in the room's group with its root
        // on the place's south-west corner at the World's ground height, not turned, and staying
        // as it is imported, such as the mine over its terrain.
        private static void PlaceRoomModel(Transform group, string asset, WorldBoundsDocument place)
        {
            var path = ArtAssetManifests.LoadAsset(asset).UnityTargetPath;
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (model == null)
            {
                throw new InvalidOperationException(path + " must be imported as an underground room.");
            }

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, group);
            instance.transform.localPosition = new Vector3(place.minimumX, 0f, place.minimumZ);
            instance.transform.localRotation = Quaternion.identity;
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
