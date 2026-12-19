using System;
using System.Collections.Generic;
using Mmorpg.Client.Worlds;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // Development World 2, the test-everything World: 384 by 384 meters with a walled town
    // in the center and one test zone in each direction, 30 to 110 m from the town. North is
    // the movement course, northeast the highlands terrain, east the combat range, west the
    // interest road to a distant outpost, southwest the wolf woods and the alpha lair,
    // southeast the quarry, south an open meadow, and northwest the waterside with a lake, a
    // river, and the sea that ends the World in its corner. Far north, in the underground
    // area, lie the rooms that UndergroundRoomBuilder builds from the World's room maps, such
    // as the two storeys of the cellar below the pilot keep and the mine below the quarry,
    // whose shaft comes up in the World's south-east corner.
    public static partial class DevelopmentWorld2Builder
    {
        public const string MenuPath =
            "MMORPG/Tools/Development Worlds/Rebuild Development World 2 Environment";
        public const string WorldId = "development-world-2";
        public const string ScenePath = "Assets/Scenes/DevelopmentWorld2.unity";
        public const float GroundSize = 384f;

        // The town wall's inner faces and the gate width in each side.
        private const float TownHalfSize = 36f;
        private const float TownGateWidth = 10f;

        // The pilot keep in the town's northwest corner: where its model's origin stands, in
        // the keep's hall, and its turn.
        public const string KeepAsset = "art/Buildings/PilotKeep";
        public const float KeepYaw = 180f;
        public static readonly Vector3 KeepOrigin = new Vector3(-22f, 0f, 23f);

        [MenuItem(MenuPath)]
        public static void RebuildFromMenu()
        {
            if (EditorUtility.DisplayDialog(
                    "Rebuild Development World 2",
                    "This replaces the generated layout and resets PlayerSpawn from the manifest. World Builder groups and actor content are kept.",
                    "Rebuild",
                    "Cancel"))
            {
                RebuildForAutomation();
            }
        }

        [MenuItem(MenuPath, true)]
        private static bool ValidateRebuildFromMenu()
        {
            return !EditorApplication.isPlayingOrWillChangePlaymode;
        }

        public static void RebuildForAutomation()
        {
            var builder = DevelopmentWorldBuilder.Begin(ScenePath, WorldId, GroundSize);
            if (builder == null)
            {
                return;
            }

            // The waterside rebuilds its water once all of its shapes stand.
            WorldBuilderLive.Paused = true;
            try
            {
                builder.BuildGroundAndBoundaries(GroundSize, 6f, NorthWallStartX, WestWallEndZ, KeepCellarHole);
                BuildTown(builder);
                BuildRoads(builder);
                BuildMovementCourse(builder);
                BuildHighlands(builder);
                BuildCombatRange(builder);
                BuildInterestRoad(builder);
                BuildWolfWoods(builder);
                BuildQuarry(builder);
                BuildMeadow(builder);
                BuildWaterside(builder);
                EnsureTerrainDirectory();
                UndergroundRoomBuilder.BuildRooms(builder, TerrainDirectory);
                builder.Finish("DEVELOPMENT WORLD 2");
            }
            finally
            {
                WorldBuilderLive.Paused = false;
            }
        }

        // The spawn is at (0, 0, -12) facing Mira at (0, 0, 6); two guards stand inside the
        // south gate. The corner buildings test a keep from Blender, a roof to walk under, and
        // a house to walk into; the test house east of the spawn has two storeys. All but the
        // service hall open above the character.
        private static void BuildTown(DevelopmentWorldBuilder builder)
        {
            var town = builder.Group(builder.Environment, "Town");
            var palette = builder.Palette;
            // The square is open over the keep's cellar stair, as the ground below it is.
            builder.DecalAroundHole(
                town, "TownSquare", Vector2.zero, new Vector2(TownHalfSize * 2f, TownHalfSize * 2f), palette.Plaza, KeepCellarHole);
            builder.Decal(town, "SpawnPad", new Vector2(0f, -12f), new Vector2(6f, 6f), palette.Marker, 1);
            builder.FloorLabel(town, "SpawnLabel", new Vector2(0f, -16f), 0f, "SPAWN", 0.8f);
            BuildTownWalls(builder, town);

            builder.Box(town, "ServiceHall", new Vector3(0f, 3f, 16f), new Vector3(18f, 6f, 8f), palette.Structure);
            builder.Box(town, "ServiceHallRoof", new Vector3(0f, 6.25f, 16f), new Vector3(20f, 0.5f, 10f), palette.Roof);
            builder.Sign(town, "MiraSign", new Vector3(-6f, 0f, 3f), 0f, "MIRA\nTrade, bank, recovery,\ninsurance, quests");

            BuildKeep(builder, town);
            BuildKeepCellarEntry(builder, town);
            BuildArcade(builder, town);
            BuildOpenHouse(builder, town);
            BuildTestHouse(builder, town);

            // The camera passes every crate.
            var crates = builder.Group(town, "Crates");
            foreach (var crate in new[]
                     {
                         builder.Box(crates, "Crate01", new Vector3(20f, 1f, -20f), new Vector3(2f, 2f, 2f), palette.Traversal),
                         builder.Box(crates, "Crate02", new Vector3(23f, 0.75f, -21f), new Vector3(1.5f, 1.5f, 1.5f), palette.Traversal, true, 20f),
                         builder.Box(crates, "Crate03", new Vector3(21f, 0.5f, -24f), new Vector3(1f, 1f, 1f), palette.Traversal, true, -15f),
                         builder.Box(crates, "Crate04", new Vector3(26f, 1f, -26f), new Vector3(2f, 2f, 2f), palette.Traversal, true, 10f)
                     })
            {
                DevelopmentWorldBuilder.CameraPasses(crate);
            }
        }

        // The pilot keep, a building from Blender that opens, as its imported model: its
        // colliders and its cutaway come with the model, see Buildings in docs/ART_PIPELINE.md.
        // It stands turned 180 degrees, so its gate, the north side of the model, faces south
        // across the town square with room behind the camera.
        private static void BuildKeep(DevelopmentWorldBuilder builder, Transform town)
        {
            var path = ArtAssetManifests.LoadAsset(KeepAsset).UnityTargetPath;
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (model == null || model.GetComponent<BuildingCutaway>() == null)
            {
                throw new InvalidOperationException(path + " must be imported as a building that opens.");
            }

            var keep = (GameObject)PrefabUtility.InstantiatePrefab(model, town);
            keep.transform.localPosition = KeepOrigin;
            keep.transform.localRotation = Quaternion.Euler(0f, KeepYaw, 0f);
            builder.Sign(town, "KeepSign", new Vector3(-18f, 0f, 14f), 0f, "KEEP\nWalk in, climb the tower");
        }

        // Four pillars carry a roof with 4 m of headroom: camera and roof clicks. The roof
        // fades while the character stands below it. The camera passes the pillars but stops at
        // the roof.
        private static void BuildArcade(DevelopmentWorldBuilder builder, Transform town)
        {
            var palette = builder.Palette;
            var arcade = builder.Group(town, "Arcade");
            var pillars = builder.Group(arcade, "Pillars");
            foreach (var corner in new[] { new Vector2(16f, 16f), new Vector2(28f, 16f), new Vector2(16f, 28f), new Vector2(28f, 28f) })
            {
                DevelopmentWorldBuilder.CameraPasses(builder.Box(pillars, "Pillar" + corner.x + "_" + corner.y,
                    new Vector3(corner.x, 2f, corner.y), new Vector3(1f, 4f, 1f), palette.Structure));
            }

            var roof = builder.Group(arcade, "Roof");
            builder.Box(roof, "Slab", new Vector3(22f, 4.25f, 22f), new Vector3(14f, 0.5f, 14f), palette.Roof);
            builder.Sign(arcade, "ArcadeSign", new Vector3(22f, 0f, 12f), 0f, "ARCADE\nWalk under a roof");
            DevelopmentWorldBuilder.OpenBuilding(
                arcade,
                new Bounds(new Vector3(22f, 2.25f, 22f), new Vector3(14f, 4.5f, 14f)),
                new CutawayStorey(pillars, 0f),
                new CutawayStorey(roof, 4f));
        }

        // A 10 by 10 m room with a 2.4 m doorway in its east wall and a roof. Its walls are cut
        // down to their base on the camera's side.
        private static void BuildOpenHouse(DevelopmentWorldBuilder builder, Transform town)
        {
            var palette = builder.Palette;
            var house = builder.Group(town, "OpenHouse");
            var ground = builder.Group(house, "Ground");
            var walls = new[]
            {
                DevelopmentWorldBuilder.OuterCutawayWall(ground, "NorthWall", new Vector2(-27.5f, -16.75f), new Vector2(-16.5f, -16.75f),
                    0f, 4f, 0.5f, palette.Structure, Vector3.forward),
                DevelopmentWorldBuilder.OuterCutawayWall(ground, "SouthWall", new Vector2(-27.5f, -27.25f), new Vector2(-16.5f, -27.25f),
                    0f, 4f, 0.5f, palette.Structure, Vector3.back),
                DevelopmentWorldBuilder.OuterCutawayWall(ground, "WestWall", new Vector2(-27.25f, -27f), new Vector2(-27.25f, -17f),
                    0f, 4f, 0.5f, palette.Structure, Vector3.left),
                DevelopmentWorldBuilder.OuterCutawayWall(ground, "EastWall", new Vector2(-16.75f, -27f), new Vector2(-16.75f, -17f),
                    0f, 4f, 0.5f, palette.Structure, Vector3.right, new CutawayDoorway(-23.2f, -20.8f, 4f))
            };

            var roof = builder.Group(house, "Roof");
            builder.Box(roof, "Slab", new Vector3(-22f, 4.25f, -22f), new Vector3(11.5f, 0.5f, 11.5f), palette.Roof);
            builder.Sign(house, "OpenHouseSign", new Vector3(-13f, 0f, -26f), 90f, "HOUSE\nWalk inside");
            DevelopmentWorldBuilder.OpenBuilding(
                house,
                new Bounds(new Vector3(-22f, 2.25f, -22f), new Vector3(11f, 4.5f, 11f)),
                new CutawayStorey(ground, 0f, walls),
                new CutawayStorey(roof, 4f));
        }

        // A two-storey house, 12 m along X and 8 m along Z, for the building cutaway: a door
        // in the east wall, a partition with a doorway between two ground floor rooms, stairs
        // along the west wall up through an opening with a railing, one upper room, and a
        // roof. Coordinates are in the house's local space. The house is turned 180 degrees,
        // so its door faces west toward the spawn. The stairs' 0.5 m treads hold one cell center
        // of the route planner each: their edges lie at world Z -8.3 and every 0.5 m from
        // there, 0.05 m from the centers on odd multiples of 0.25 m. The floor cell in front
        // of the first step keeps its clearance from the second step and the south wall.
        private static void BuildTestHouse(DevelopmentWorldBuilder builder, Transform town)
        {
            const float thickness = 0.3f;
            const float upperFloor = 3.3f;
            const float groundWallTop = 3.05f;
            const float roofUnderside = 6.6f;
            var palette = builder.Palette;
            var structure = palette.Structure;
            var house = builder.Group(town, "TestHouse", new Vector3(22f, 0f, -11.5f), 180f);

            var ground = builder.Group(house, "GroundStorey");
            var groundWalls = new List<BuildingCutawayWall>(ExteriorWalls(ground, 0f, groundWallTop, thickness, structure,
                new CutawayDoorway(-2.3f, -0.7f, 2.3f)));
            groundWalls.Add(DevelopmentWorldBuilder.CutawayPartition(ground, "Partition", new Vector2(0f, -3.7f), new Vector2(0f, 3.7f),
                0f, groundWallTop, thickness, structure, new CutawayDoorway(1.2f, 2.8f, 2.3f)));
            builder.Stairs(ground, "Stair", -5f, 1.4f, -3.2f, 10, 0.33f, 0.5f, palette.Traversal);
            builder.Decal(ground, "Floor", Vector2.zero, new Vector2(11.4f, 7.4f), palette.Path, 1);

            // The floor slab leaves an opening above the stairs, X -5.7 to -4.2 and Z -3.7 to
            // 1.8, with a railing along its east side.
            var upper = builder.Group(house, "UpperStorey");
            var slabY = upperFloor - 0.125f;
            builder.Box(upper, "FloorEast", new Vector3(0.9f, slabY, 0f), new Vector3(10.2f, 0.25f, 8f), structure);
            builder.Box(upper, "FloorNorthWest", new Vector3(-5.1f, slabY, 2.9f), new Vector3(1.8f, 0.25f, 2.2f), structure);
            builder.Box(upper, "FloorWestEdge", new Vector3(-5.85f, slabY, -1.1f), new Vector3(0.3f, 0.25f, 5.8f), structure);
            builder.Box(upper, "FloorSouthEdge", new Vector3(-4.95f, slabY, -3.85f), new Vector3(1.5f, 0.25f, 0.3f), structure);
            builder.Box(upper, "Railing", new Vector3(-4.15f, upperFloor + 0.5f, -0.95f), new Vector3(0.1f, 1f, 5.5f), palette.Traversal);
            var upperWalls = ExteriorWalls(upper, upperFloor, roofUnderside, thickness, structure);

            var roof = builder.Group(house, "Roof");
            builder.Box(roof, "Slab", new Vector3(0f, roofUnderside + 0.2f, 0f), new Vector3(13f, 0.4f, 9f), palette.Roof);

            builder.Sign(house, "TestHouseSign", new Vector3(8.5f, 0f, 2.5f), 90f, "TEST HOUSE\nOpens above you");
            DevelopmentWorldBuilder.OpenBuilding(
                house,
                new Bounds(new Vector3(0f, 3.5f, 0f), new Vector3(12f, 7f, 8f)),
                new CutawayStorey(ground, 0f, groundWalls.ToArray()),
                new CutawayStorey(upper, upperFloor, upperWalls),
                new CutawayStorey(roof, roofUnderside));
        }

        // The four outer walls of a test house storey; the east wall has the doorways.
        private static BuildingCutawayWall[] ExteriorWalls(
            Transform storey,
            float bottom,
            float top,
            float thickness,
            Material material,
            params CutawayDoorway[] eastDoorways)
        {
            return new[]
            {
                DevelopmentWorldBuilder.OuterCutawayWall(storey, "NorthWall", new Vector2(-6f, 3.85f), new Vector2(6f, 3.85f),
                    bottom, top, thickness, material, Vector3.forward),
                DevelopmentWorldBuilder.OuterCutawayWall(storey, "SouthWall", new Vector2(-6f, -3.85f), new Vector2(6f, -3.85f),
                    bottom, top, thickness, material, Vector3.back),
                DevelopmentWorldBuilder.OuterCutawayWall(storey, "WestWall", new Vector2(-5.85f, -3.7f), new Vector2(-5.85f, 3.7f),
                    bottom, top, thickness, material, Vector3.left),
                DevelopmentWorldBuilder.OuterCutawayWall(storey, "EastWall", new Vector2(5.85f, -3.7f), new Vector2(5.85f, 3.7f),
                    bottom, top, thickness, material, Vector3.right, eastDoorways)
            };
        }

        private static void BuildTownWalls(DevelopmentWorldBuilder builder, Transform town)
        {
            var walls = builder.Group(town, "TownWalls");
            var palette = builder.Palette;
            var center = TownHalfSize + 0.5f;
            var segmentLength = TownHalfSize + 1f - (TownGateWidth * 0.5f);
            var segmentCenter = (TownGateWidth * 0.5f) + (segmentLength * 0.5f);
            foreach (var side in new[] { -1f, 1f })
            {
                foreach (var half in new[] { -1f, 1f })
                {
                    var suffix = (side < 0f ? "South" : "North") + (half < 0f ? "West" : "East");
                    builder.Box(walls, "Wall" + suffix, new Vector3(half * segmentCenter, 1.5f, side * center),
                        new Vector3(segmentLength, 3f, 1f), palette.Structure);
                    suffix = (side < 0f ? "West" : "East") + (half < 0f ? "South" : "North");
                    builder.Box(walls, "Wall" + suffix, new Vector3(side * center, 1.5f, half * segmentCenter),
                        new Vector3(1f, 3f, segmentLength), palette.Structure);
                    builder.Box(walls, "Tower" + (side < 0f ? "South" : "North") + (half < 0f ? "West" : "East"),
                        new Vector3(half * center, 3f, side * center), new Vector3(4f, 6f, 4f), palette.Structure);
                }
            }
        }

        // Visual roads from the four gates to the zones; nothing on them collides.
        private static void BuildRoads(DevelopmentWorldBuilder builder)
        {
            var roads = builder.Group(builder.Environment, "Roads");
            var path = builder.Palette.Path;
            builder.Decal(roads, "NorthRoad", new Vector2(0f, 51f), new Vector2(6f, 28f), path);
            builder.Decal(roads, "EastRoad", new Vector2(51f, 0f), new Vector2(28f, 6f), path);
            builder.Decal(roads, "WestRoad", new Vector2(-106f, 0f), new Vector2(138f, 6f), path);

            // The south road and its verges are one painting, from the gate into the meadow.
            const string painting = "Assets/Art/Ground/M_SouthRoad.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(painting);
            if (material == null)
            {
                throw new InvalidOperationException("Missing " + painting);
            }

            // Feather the paving into the square, one layer above it to avoid z-fighting.
            const float overlap = 3f;
            var size = new Vector2(48f, 80f + overlap);
            var center = new Vector2(0f, -TownHalfSize + overlap - size.y * 0.5f);
            builder.Decal(roads, "SouthRoad", center, size, material, layer: 1);
        }
    }
}
