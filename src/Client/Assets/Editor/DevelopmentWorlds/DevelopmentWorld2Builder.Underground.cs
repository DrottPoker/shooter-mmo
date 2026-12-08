using System;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The keep's way into the underground area of Development World 2, north of the manifest's
    // undergroundStartZ: the stone stair down through the floor of the pilot keep's east room to
    // the upper cellar, the end on the surface of the transition keep-cellar-entry of
    // world.json. The cellars themselves, the upper cellar, a storeroom with a stair down
    // through its floor, and the lower cellar, a crypt with a raised part, are underground rooms
    // that UndergroundRoomBuilder builds from their room maps and the underground kit, so
    // nothing of a place shows the other.
    public static partial class DevelopmentWorld2Builder
    {
        public const string CellarPlaceId = "keep-cellar-upper";

        // The transition of world.json between the keep's cellar stair and the upper cellar's
        // stair.
        public const string CellarTransitionId = "keep-cellar-entry";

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

        // An opening's click area reaches this far above the top of its pieces, and the area of an
        // opening on the floor, such as a hatch, this far below the floor too.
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
    }
}
