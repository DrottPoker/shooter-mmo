using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Editor;
using Mmorpg.WorldData.Worlds;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Editor
{
    // Builds every underground room of a World's scene from its map and the map's kit, as
    // Underground Room Authoring in docs/DEVELOPMENT_WORLDS.md describes: the kit's pieces where
    // the layout sets them, the room's cutaway, the floor's meshes and colliders, the black below
    // raised walls, around the stairs, and under a chasm, the room's openings, and the entrance of
    // the library on the surface of each opening and drop that names one. It checks that the
    // World's manifest holds every place and transition end as the planner gives them from the
    // maps, and the light rule, and throws with every error it finds. Room space is the group's local space: x east, z north, y
    // up from the World's ground height, with the origin at the place's south-west corner.
    internal static class UndergroundRoomBuilder
    {
        // The floor's colliders reach this far below the room's lowest base, so a raised floor
        // is solid down to the lowest floor.
        public const float FloorDepth = 0.5f;

        // A Frame's or a Shaft's opening and the niche behind it, whose floor holds the
        // transition's volume: 1.4 m wide, 2.1 m high, and 1.2 m deep from the wall's line into
        // the rock. These mirror OPENING, OPENING_HEIGHT, and NICHE of
        // tools/art/blender/underground_build/cave_kit.py.
        public const float FrameOpening = UndergroundRoomKit.FrameOpening;
        public const float FrameOpeningHeight = 2.1f;
        public const float FrameNiche = 1.2f;

        // The black box that closes a chasm from below has its top this far below the chasm's
        // level, as CHASM_DEPTH of cave_kit.py, where the curbs' rock face ends, and is this thick.
        public const float ChasmDepth = 2f;
        public const float ChasmBottomThickness = 0.2f;

        // A Curb's stones and the top of its rock face stand this far out from the floor's edge
        // into the chasm cell, as CURB_DEPTH of cave_kit.py.
        public const float CurbDepth = 0.4f;

        // A StairUp's flight, which rises along the piece's -Z from the room's edge: eight steps
        // of 0.5 m tread and 0.3125 m rise, 2 m wide between two cheeks 0.4 m thick that reach the
        // flight's top. These mirror FLIGHT_STEPS, FLIGHT_TREAD, FLIGHT_RISE, CELL, and T of
        // tools/art/blender/underground_build/masonry_kit.py.
        public const int StairUpSteps = 8;
        public const float StairUpTread = 0.5f;
        public const float StairUpRise = 0.3125f;
        public const float StairUpWidth = 2f;
        public const float StairUpCheek = 0.4f;
        public const float StairUpLength = StairUpSteps * StairUpTread;

        // The undrawn panels that close a StairUp's top reach this high above the flight's top,
        // and the one behind its highest step is this thick.
        public const float StairPanelHeight = 2.2f;
        public const float StairPanelThickness = 0.2f;

        // A StairDown's well, which descends along the piece's -Z from the room's edge: 1.4 m wide
        // and 3.7 m long inside its curbs, eight steps of 0.3125 m rise, its body reaching 2.8 m
        // below the floor. These mirror WELL_CURB, FLIGHT_STEPS, FLIGHT_RISE, and WELL_DEPTH of
        // masonry_kit.py.
        public const int StairDownSteps = 8;
        public const float StairDownRise = 0.3125f;
        public const float StairDownWellWidth = 1.4f;
        public const float StairDownWellLength = 3.7f;
        public const float StairDownDepth = 2.8f;

        // The black collidable boxes around a StairDown's well below the floor are this thick, and
        // each lies this far behind the kit's face in the plane of its face toward the well, so
        // the two never share a plane and flicker.
        public const float StairDownVoidThickness = 0.2f;
        public const float StairDownVoidGap = 0.02f;

        // The kit's pieces whose meshes give the floor its materials and its texture's scale.
        public const string FloorPiece = "Floor";
        public const string WallPiece = "Wall";
        public const string BaseSuffix = "_Base";

        // Within this, in meters, two heights or two coordinates of the room's geometry are equal.
        private const float Tolerance = 0.01f;

        // The layer of a hatch's or a pit's black square among the decals on the ground.
        private const int EntranceDecalLayer = 2;

        public static float StairDownTread
        {
            get { return StairDownWellLength / StairDownSteps; }
        }

        // The name of the object of the layout's piece at the index below the room's group.
        public static string PieceObjectName(UndergroundRoomPiece piece, int index)
        {
            return piece.Name + "_" + index.ToString(CultureInfo.InvariantCulture);
        }

        // The group of the black panels or boxes of the stair at the index, at the piece's place
        // and turn.
        public static string DarkGroupName(UndergroundRoomPiece piece, int index)
        {
            return PieceObjectName(piece, index) + "Dark";
        }

        // The object of the movement barrier above the layout's piece at the index.
        public static string BarrierObjectName(string groupName, UndergroundRoomPiece piece, int index)
        {
            return groupName + "Barrier_" + PieceObjectName(piece, index);
        }

        // The object of the movement barrier that closes a chasm cell, by its column and its row
        // from the south, as the chasm's bottoms are named.
        public static string ChasmBarrierName(string groupName, Vector2Int cell, int rows)
        {
            return groupName + "ChasmBarrier_" + cell.x.ToString(CultureInfo.InvariantCulture) + "_"
                + (rows - 1 - cell.y).ToString(CultureInfo.InvariantCulture);
        }

        // The object of a chunk of the lid over a cave's cut rock, by the chunk's place among the
        // floor's chunks.
        public static string RockCapName(string groupName, int chunkX, int chunkZ)
        {
            return groupName + "RockCap_" + chunkX.ToString(CultureInfo.InvariantCulture) + "_" + chunkZ.ToString(CultureInfo.InvariantCulture);
        }

        public static string FloorChunkName(string groupName, int chunkX, int chunkZ)
        {
            return groupName + "Floor_" + chunkX.ToString(CultureInfo.InvariantCulture) + "_" + chunkZ.ToString(CultureInfo.InvariantCulture);
        }

        // The object of a body of the room's water, by the body's id in the map.
        public static string WaterObjectName(string groupName, string bodyId)
        {
            return groupName + "Water_" + PascalCase(bodyId);
        }

        // The object of the waterfall of a river of the room's water, by the river's id in the map.
        public static string WaterfallObjectName(string groupName, string riverId)
        {
            return groupName + "Waterfall_" + PascalCase(riverId);
        }

        // The object of the falling water of a Spout of the room's water, by the Spout's cell: two
        // marks may differ only in case, which the names of mesh files on Windows do not tell apart.
        public static string SpoutObjectName(string groupName, Vector2Int cell)
        {
            return groupName + "Spout_" + SpoutCellName(cell);
        }

        // A Spout's cell in its names, its column and its row: 15_0.
        private static string SpoutCellName(Vector2Int cell)
        {
            return cell.x.ToString(CultureInfo.InvariantCulture) + "_" + cell.y.ToString(CultureInfo.InvariantCulture);
        }

        // The group of a room below Environment: its place id in Pascal case, so keep-cellar-upper
        // gives KeepCellarUpper.
        public static string GroupName(string placeId)
        {
            return PascalCase(placeId);
        }

        // The directory of a World's room maps.
        public static string MapDirectory(string worldId)
        {
            return UndergroundRoomMap.Directory(WorldDirectory(worldId));
        }

        // The place ids of every room map of the World, in ordinal order; none when the World has
        // no room map directory.
        public static IReadOnlyList<string> MappedPlaceIds(string worldId)
        {
            var directory = MapDirectory(worldId);
            if (!Directory.Exists(directory))
            {
                return Array.Empty<string>();
            }

            return Directory.GetFiles(directory, "*.json")
                .Select(Path.GetFileNameWithoutExtension)
                .OrderBy(placeId => placeId, StringComparer.Ordinal)
                .ToArray();
        }

        // An id in Pascal case: each part between hyphens with its first letter in upper case.
        public static string PascalCase(string id)
        {
            return string.Concat(id.Split('-')
                .Where(part => part.Length > 0)
                .Select(part => char.ToUpperInvariant(part[0]) + part.Substring(1)));
        }

        // The model of a kit, imported from art/UndergroundKits/<kit>.
        public static GameObject LoadKit(string kit)
        {
            var path = ArtAssetManifests.LoadAsset(ArtAssetManifests.UndergroundKitFolder + "/" + kit).UnityTargetPath;
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (model == null)
            {
                throw new InvalidOperationException("The underground kit " + kit + " has no model at " + path + ".");
            }

            return model;
        }

        // How far the texture runs per meter on the first face of the mesh whose normal is the
        // given one, measured along that face's first edge.
        public static float UvPerMeter(Mesh mesh, Vector3 normal)
        {
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var uvs = mesh.uv;
            var triangles = mesh.triangles;
            for (var corner = 0; corner < triangles.Length; corner += 3)
            {
                var a = triangles[corner];
                var b = triangles[corner + 1];
                var c = triangles[corner + 2];
                if (Vector3.Dot(normals[a], normal) > 0.999f && Vector3.Dot(normals[b], normal) > 0.999f && Vector3.Dot(normals[c], normal) > 0.999f)
                {
                    return Vector2.Distance(uvs[a], uvs[b]) / Vector3.Distance(vertices[a], vertices[b]);
                }
            }

            throw new InvalidOperationException(mesh.name + " has no face toward " + normal + ".");
        }

        // Whether every material of the renderer is unlit, so no light reaches it.
        public static bool IsUnlit(Renderer renderer)
        {
            return renderer.sharedMaterials.All(material => material != null && material.shader.name == DevelopmentWorldPalette.UnlitShaderName);
        }

        // Whether no light of the room reaches the renderer, so it does not count for the light
        // rule: it is unlit, or it is water, falling water, or spray. The water and waterfall
        // shaders read only the main light, never an additional light such as a torch, and the
        // spray's particle shader is unlit.
        public static bool TakesNoRoomLight(Renderer renderer)
        {
            return IsUnlit(renderer) || renderer.sharedMaterials.All(material => material != null
                && (material.shader.name == WaterAssets.ShaderName
                    || material.shader.name == WaterAssets.WaterfallShaderName
                    || material.shader.name == WaterAssets.ParticleShaderName));
        }

        // Builds every room of the builder's World that has a map, in the ordinal order of their
        // place ids, each in its group, GroupName of its place id, and then the entrance on the
        // surface of every opening and drop that names one of the library, in its group,
        // UndergroundRoomEntrance.GroupName of its transition. The World's manifest must hold
        // every transition end as the planner gives it. A World without a room map directory
        // builds no room. The rooms' meshes go to the mesh directory.
        public static void BuildRooms(DevelopmentWorldBuilder builder, string meshDirectory)
        {
            var manifest = builder.Manifest;
            var plan = UndergroundRoomSync.Plan(WorldDirectory(manifest.worldId), manifest);
            RequirePlannedEnds(manifest, plan);
            var relief = new CaveRelief();
            foreach (var room in plan.Rooms)
            {
                Build(builder, room.Map, meshDirectory, relief);
                builder.SetAtmosphere(room.Map.PlaceId, room.Map.Atmosphere);
            }

            foreach (var transition in plan.Transitions)
            {
                foreach (var end in transition.Ends)
                {
                    if (end.Entrance != null)
                    {
                        BuildEntrance(builder, transition.Id, end);
                    }
                }
            }
        }

        // The content directory of a World.
        public static string WorldDirectory(string worldId)
        {
            return ContentLayout.WorldDirectory(RepositoryLayout.ContentRoot(RepositoryLayout.FindRoot()), worldId);
        }

        // Every end of the plan stands in the manifest as the planner gives it, but for a custom
        // one, which is written by hand.
        private static void RequirePlannedEnds(WorldManifestDocument manifest, UndergroundRoomWorldPlan plan)
        {
            var errors = new List<string>();
            foreach (var planned in plan.Transitions)
            {
                var transition = manifest.transitions.FirstOrDefault(candidate => string.Equals(candidate.id, planned.Id, StringComparison.Ordinal));
                foreach (var end in planned.Ends)
                {
                    if (end.IsCustom)
                    {
                        continue;
                    }

                    var found = transition?.ends.FirstOrDefault(candidate => string.Equals(candidate.placeId, end.PlaceId, StringComparison.Ordinal));
                    if (found == null)
                    {
                        errors.Add(end.Source + ": world.json has no end of the transition '" + planned.Id + "' in '" + end.PlaceId + "'; "
                            + UndergroundRoomSync.RunTheSync + ".");
                    }
                    else if (!UndergroundRoomSync.Matches(found, end))
                    {
                        errors.Add(end.Source + ": the end of the transition '" + planned.Id + "' in '" + end.PlaceId
                            + "' in world.json differs from the map's, " + UndergroundRoomSync.Describe(end) + "; "
                            + UndergroundRoomSync.RunTheSync + ".");
                    }
                }
            }

            if (errors.Count > 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
            }
        }

        // The entrance of a surface end in its group below Environment, its boxes named by the
        // group and their roles, with its opening named: by its volume when it stands open, by
        // its end when it is closed, an arrival-only end.
        internal static void BuildEntrance(DevelopmentWorldBuilder builder, string transitionId, UndergroundRoomPlannedEnd end)
        {
            var plan = end.Entrance;
            var groupName = UndergroundRoomEntrance.GroupName(transitionId);
            var group = builder.Group(builder.Environment, groupName, plan.GroupPosition, plan.GroupYaw);
            foreach (var box in plan.Boxes)
            {
                var name = groupName + box.Role;
                if (box.Decal)
                {
                    DevelopmentWorldBuilder.CastNoShadows(builder.Decal(
                        group, name, new Vector2(box.Center.x, box.Center.z), new Vector2(box.Size.x, box.Size.z), builder.Palette.Void, EntranceDecalLayer));
                    continue;
                }

                switch (box.Material)
                {
                    case UndergroundRoomEntranceMaterial.Void:
                        builder.VoidBox(group, name, box.Center, box.Size, box.Collides);
                        break;
                    case UndergroundRoomEntranceMaterial.Rock:
                        builder.Box(group, name, box.Center, box.Size, builder.Palette.Rock, box.Collides);
                        break;
                    default:
                        builder.Box(group, name, box.Center, box.Size, builder.Palette.Trunk, box.Collides);
                        break;
                }
            }

            if (!plan.Closed)
            {
                builder.NameOpening(transitionId, plan.GroundPoint, plan.OpeningKind, plan.Area);
                return;
            }

            var transition = builder.Manifest.transitions.First(candidate => string.Equals(candidate.id, transitionId, StringComparison.Ordinal));
            var endIndex = Array.FindIndex(transition.ends, candidate => string.Equals(candidate.placeId, end.PlaceId, StringComparison.Ordinal));
            builder.NameArrivalOpening(transitionId, endIndex, plan.OpeningKind, plan.Area);
        }

        internal static void Build(DevelopmentWorldBuilder builder, UndergroundRoomMap map, string meshDirectory, CaveRelief relief)
        {
            var placeId = map.PlaceId;
            var groupName = GroupName(placeId);
            var manifest = builder.Manifest;
            var path = map.FilePath;
            var errors = map.Validate(manifest);
            if (errors.Count > 0)
            {
                throw new InvalidOperationException(
                    path + " is no valid room map:" + Environment.NewLine + string.Join(Environment.NewLine, errors));
            }

            if (!AssetDatabase.IsValidFolder(meshDirectory))
            {
                throw new InvalidOperationException("The room's meshes need the folder " + meshDirectory + ".");
            }

            var place = FindPlace(manifest, placeId);
            var group = builder.Group(
                builder.Environment,
                groupName,
                new Vector3(place.bounds.minimumX, manifest.groundHeight, place.bounds.minimumZ));
            var room = new Room(builder, map, group, groupName);
            room.PlacePieces();
            room.ShearPieces(meshDirectory);
            room.BuildCutaway(relief);
            room.BuildFloor(meshDirectory);
            room.BuildRockCap(meshDirectory);
            room.BuildFloorColliders();
            room.BuildFoundations();
            room.BuildChasmBottoms();
            room.BuildOpenings();
            room.BuildBarriers();
            room.BuildChasmBarriers();
            room.BuildWater(meshDirectory);
            room.CheckLights();
        }

        private static WorldPlaceDocument FindPlace(WorldManifestDocument manifest, string placeId)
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

        private sealed class Room
        {
            private readonly DevelopmentWorldBuilder builder;
            private readonly UndergroundRoomMap map;
            private readonly UndergroundRoomGrid grid;
            private readonly UndergroundRoomLayout layout;
            private readonly Transform group;
            private readonly string groupName;
            private readonly GameObject kit;
            private readonly int lowestBase;
            private readonly GameObject[] clones;

            public Room(DevelopmentWorldBuilder builder, UndergroundRoomMap map, Transform group, string groupName)
            {
                this.builder = builder;
                this.map = map;
                this.group = group;
                this.groupName = groupName;
                grid = map.CreateGrid();
                layout = UndergroundRoomLayout.Create(map);
                kit = LoadKit(map.Kit);
                clones = new GameObject[layout.Pieces.Count];
                lowestBase = int.MaxValue;
                for (var row = 0; row < grid.Rows; row++)
                {
                    for (var column = 0; column < grid.Columns; column++)
                    {
                        var cell = new Vector2Int(column, row);
                        if (grid.IsOpen(cell))
                        {
                            lowestBase = Math.Min(lowestBase, grid.Level(cell));
                        }
                    }
                }
            }

            // The bottom of the floor's colliders and of the black around a well, in room space.
            private float FloorUnderside
            {
                get { return UndergroundRoomLayout.Height(lowestBase) - FloorDepth; }
            }

            // A clone of the kit's piece for every piece of the layout, at its place and turn.
            public void PlacePieces()
            {
                var missing = new List<string>();
                for (var index = 0; index < layout.Pieces.Count; index++)
                {
                    var piece = layout.Pieces[index];
                    var source = kit.transform.Find(piece.Name);
                    if (source == null)
                    {
                        missing.Add(map.FilePath + ": the kit " + map.Kit + " has no piece " + piece.Name + " for "
                            + UndergroundRoomMap.CellName(piece.Cell) + ".");
                        continue;
                    }

                    var clone = Object.Instantiate(source.gameObject, group, false);
                    clone.name = PieceObjectName(piece, index);
                    clone.transform.localPosition = piece.Position;
                    clone.transform.localRotation = Quaternion.Euler(0f, piece.YawDegrees, 0f);
                    clone.transform.localScale = Vector3.one;
                    clones[index] = clone;
                }

                if (missing.Count > 0)
                {
                    throw new InvalidOperationException(string.Join(Environment.NewLine, missing));
                }
            }

            // A piece with a slope, a wall beside a ramp, leans along its length: every mesh below
            // it is sheared upright, y + k x in the piece's own frame with k its slope per meter,
            // so its ends keep their profile and meet the next piece's ends at their heights, and
            // its texture coordinates stay. One mesh asset per source mesh and slope is shared by
            // every piece that leans by it; an asset that no piece uses any more is deleted. A box
            // collider keeps its footprint and grows to reach from the low end's bottom to the
            // high end's top. The cutaway's data does not move under a vertical shear.
            public void ShearPieces(string meshDirectory)
            {
                var prefix = "M_" + builder.Scene.name + "_" + groupName + "Sheared_";
                var made = new Dictionary<string, (Mesh Mesh, Matrix4x4 ToPiece)>(StringComparer.Ordinal);
                for (var index = 0; index < layout.Pieces.Count; index++)
                {
                    var piece = layout.Pieces[index];
                    if (piece.Slope == 0f)
                    {
                        continue;
                    }

                    var shear = piece.Slope / UndergroundRoomMap.CellSize;
                    var root = clones[index].transform;
                    foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
                    {
                        var toPiece = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                        var source = filter.sharedMesh;
                        var path = meshDirectory + "/" + prefix + source.name + "_" + SlopeName(piece.Slope) + ".asset";
                        if (!made.TryGetValue(path, out var sheared))
                        {
                            sheared = (ShearedMesh(path, source, toPiece, shear), toPiece);
                            made.Add(path, sheared);
                        }
                        else if (!Same(sheared.ToPiece, toPiece))
                        {
                            throw new InvalidOperationException(map.FilePath + ": the kit " + map.Kit + " places the mesh "
                                + source.name + " in two ways, so its sheared copy cannot be shared.");
                        }

                        filter.sharedMesh = sheared.Mesh;
                    }

                    foreach (var box in root.GetComponentsInChildren<BoxCollider>(true))
                    {
                        Lean(root, box, shear);
                    }
                }

                foreach (var stale in Directory.GetFiles(meshDirectory, prefix + "*.asset"))
                {
                    var path = stale.Replace('\\', '/');
                    if (!made.ContainsKey(path))
                    {
                        AssetDatabase.DeleteAsset(path);
                    }
                }
            }

            // Rise50 for a slope of 0.5 m, Fall50 for -0.5 m, in centimeters.
            private static string SlopeName(float slope)
            {
                var centimeters = Mathf.RoundToInt(Mathf.Abs(slope) * 100f).ToString(CultureInfo.InvariantCulture);
                return (slope > 0f ? "Rise" : "Fall") + centimeters;
            }

            private static bool Same(Matrix4x4 first, Matrix4x4 second)
            {
                for (var element = 0; element < 16; element++)
                {
                    if (Mathf.Abs(first[element] - second[element]) > 0.0001f)
                    {
                        return false;
                    }
                }

                return true;
            }

            // The source mesh sheared in the piece's frame: a vertex v of a part placed by
            // toPiece becomes toPiece^-1 S toPiece v, with S: y += k x. Normals take the inverse
            // transpose, tangents the shear itself.
            private static Mesh ShearedMesh(string path, Mesh source, Matrix4x4 toPiece, float shear)
            {
                var fromPiece = toPiece.inverse;
                var vertices = source.vertices;
                var normals = source.normals;
                var tangents = source.tangents;
                for (var vertex = 0; vertex < vertices.Length; vertex++)
                {
                    var point = toPiece.MultiplyPoint3x4(vertices[vertex]);
                    point.y += shear * point.x;
                    vertices[vertex] = fromPiece.MultiplyPoint3x4(point);
                }

                for (var vertex = 0; vertex < normals.Length; vertex++)
                {
                    var normal = fromPiece.transpose.MultiplyVector(normals[vertex]);
                    normal.x -= shear * normal.y;
                    normals[vertex] = toPiece.transpose.MultiplyVector(normal).normalized;
                }

                for (var vertex = 0; vertex < tangents.Length; vertex++)
                {
                    var tangent = tangents[vertex];
                    var direction = toPiece.MultiplyVector(tangent);
                    direction.y += shear * direction.x;
                    direction = fromPiece.MultiplyVector(direction).normalized;
                    tangents[vertex] = new Vector4(direction.x, direction.y, direction.z, tangent.w);
                }

                return BuiltMeshes.CreateOrUpdateCopy(path, source, vertices, normals, tangents);
            }

            // A box collider of a leaning piece keeps its footprint and grows in height by what the
            // shear lifts and lowers it across its length.
            private static void Lean(Transform root, BoxCollider box, float shear)
            {
                var toPiece = root.worldToLocalMatrix * box.transform.localToWorldMatrix;
                var up = toPiece.MultiplyVector(Vector3.up);
                if (Mathf.Abs(up.x) > 0.0001f || Mathf.Abs(up.z) > 0.0001f || up.y <= 0f)
                {
                    throw new InvalidOperationException(box.name + " is not upright in its piece, so it cannot lean.");
                }

                var half = box.size * 0.5f;
                var lowest = float.PositiveInfinity;
                var highest = float.NegativeInfinity;
                foreach (var x in new[] { -half.x, half.x })
                {
                    foreach (var z in new[] { -half.z, half.z })
                    {
                        var lift = shear * toPiece.MultiplyPoint3x4(box.center + new Vector3(x, 0f, z)).x;
                        lowest = Mathf.Min(lowest, lift);
                        highest = Mathf.Max(highest, lift);
                    }
                }

                box.center += Vector3.up * ((lowest + highest) * 0.5f / up.y);
                box.size += Vector3.up * ((highest - lowest) / up.y);
            }

            // Every piece that the kit cuts becomes a piece of the room's cutaway: an outer wall's
            // with the plane of its back face in room space, another's with its joins. A lining
            // below a chasm's floor is no piece of its own: it moves below the cut root of its
            // lined wall, the wall it lines or, for a post's lining, the wall whose lining it
            // ends, where it stays in place, so the cut hides it with that wall and a click
            // passes it with that wall. The kit's own description of a piece is
            // import data and leaves the scene.
            public void BuildCutaway(CaveRelief relief)
            {
                var cutIndices = new int[clones.Length];
                var count = 0;
                for (var index = 0; index < clones.Length; index++)
                {
                    cutIndices[index] = IsCut(index) ? count++ : -1;
                }

                var pieces = new List<RoomCutawayPiece>();
                var cutRoots = new Transform[clones.Length];
                for (var index = 0; index < clones.Length; index++)
                {
                    var clone = clones[index];
                    var kitPiece = clone.GetComponent<UndergroundKitPiece>();
                    if (grid.Kit == UndergroundRoomKit.Cave)
                    {
                        relief.Build(grid, layout.Pieces[index], clone.transform, kitPiece != null ? kitPiece.CutRoot : null);
                    }

                    if (kitPiece == null)
                    {
                        continue;
                    }

                    if (!IsCut(index))
                    {
                        Object.DestroyImmediate(kitPiece);
                        continue;
                    }

                    cutRoots[index] = kitPiece.CutRoot;
                    if (kitPiece.Exterior)
                    {
                        var transform = clone.transform;
                        pieces.Add(new RoomCutawayPiece(
                            kitPiece.CutRoot,
                            transform.localPosition + (transform.localRotation * kitPiece.OutsidePoint),
                            transform.localRotation * kitPiece.OutwardNormal));
                    }
                    else
                    {
                        var joins = new List<int>();
                        foreach (var join in layout.Pieces[index].Joins)
                        {
                            if (cutIndices[join] < 0)
                            {
                                throw new InvalidOperationException(map.FilePath + ": " + clone.name + " joins " + clones[join].name
                                    + ", which the kit does not cut.");
                            }

                            joins.Add(cutIndices[join]);
                        }

                        pieces.Add(new RoomCutawayPiece(kitPiece.CutRoot, joins.ToArray()));
                    }

                    Object.DestroyImmediate(kitPiece);
                }

                var cutaway = group.gameObject.AddComponent<RoomCutaway>();
                cutaway.Configure(layout.Footprint, pieces.ToArray());
                if (!cutaway.TryValidate(out var error))
                {
                    throw new InvalidOperationException(map.FilePath + ": the room's cutaway is invalid: " + error);
                }

                for (var index = 0; index < clones.Length; index++)
                {
                    var piece = layout.Pieces[index];
                    if (piece.Kind != UndergroundRoomPieceKind.Lining)
                    {
                        continue;
                    }

                    var root = piece.LinedPiece >= 0 ? cutRoots[piece.LinedPiece] : null;
                    if (root == null)
                    {
                        throw new InvalidOperationException(map.FilePath + ": " + clones[index].name
                            + " lines no piece that the kit cuts.");
                    }

                    clones[index].transform.SetParent(root, true);
                }
            }

            private bool IsCut(int index)
            {
                return layout.Pieces[index].Kind != UndergroundRoomPieceKind.Lining
                    && clones[index].GetComponent<UndergroundKitPiece>() != null;
            }

            // The floor's meshes, one per chunk of the kit's chunk size that holds floor: the flat
            // cells, the slopes of the ramps, the open halves of the half cells, and the margins
            // that reach in under the walls with the kit floor's material, and the ledges with the
            // material of the kit wall's base. Their texture runs on across cells and chunks, at
            // the scale of the kit's own pieces. A chunk mesh that no chunk makes any more is
            // deleted.
            public void BuildFloor(string meshDirectory)
            {
                var floorRenderer = KitRenderer(kit.transform.Find(FloorPiece));
                var baseRenderer = KitRenderer(kit.transform.Find(WallPiece + "/" + WallPiece + BaseSuffix));
                var floorScale = UvPerMeter(floorRenderer.GetComponent<MeshFilter>().sharedMesh, Vector3.up);
                var floorMaterial = grid.Kit == UndergroundRoomKit.Cave
                    ? CaveFloorShading.Build(meshDirectory + "/M_" + builder.Scene.name + "_" + groupName + "Ground",
                        floorRenderer.sharedMaterial, floorScale, grid, layout)
                    : floorRenderer.sharedMaterial;
                var baseScale = UvPerMeter(baseRenderer.GetComponent<MeshFilter>().sharedMesh, Vector3.forward);
                var chunkCells = grid.Kit.FloorChunkCells;
                const float cellSize = UndergroundRoomMap.CellSize;

                var chunks = new SortedDictionary<(int X, int Z), FloorChunk>();
                FloorChunk Chunk(Vector2Int cell)
                {
                    var key = (cell.x / chunkCells, (grid.Rows - 1 - cell.y) / chunkCells);
                    if (!chunks.TryGetValue(key, out var chunk))
                    {
                        var size = chunkCells * cellSize;
                        chunk = new FloorChunk(new Vector3(key.Item1 * size, 0f, key.Item2 * size));
                        chunks.Add(key, chunk);
                    }

                    return chunk;
                }

                foreach (var floorCell in layout.Floor)
                {
                    var corner = UndergroundRoomLayout.CellCorner(floorCell.Cell, grid.Rows);
                    Chunk(floorCell.Cell).AddFloor(corner, cellSize, UndergroundRoomLayout.Height(floorCell.Level), floorScale);
                }

                foreach (var slope in layout.Slopes)
                {
                    var corner = UndergroundRoomLayout.CellCorner(slope.Cell, grid.Rows);
                    var center = corner + (Vector2.one * (cellSize * 0.5f));
                    var step = UndergroundRoomDirections.Step(slope.Direction);
                    var up = new Vector2(step.x, -step.y);
                    var low = UndergroundRoomLayout.Height(slope.Level);
                    var high = UndergroundRoomLayout.Height(slope.Level + slope.Rise);
                    var points = CellCorners(corner, cellSize)
                        .Select(point => new Vector3(point.x, Mathf.Lerp(low, high, (Vector2.Dot(point - center, up) / cellSize) + 0.5f), point.y))
                        .ToArray();
                    var normal = new Vector3(-up.x * (high - low), cellSize, -up.y * (high - low)).normalized;
                    var body = grid.WaterBody(slope.Cell);
                    if (grid.Kit == UndergroundRoomKit.Cave && body >= 0
                        && grid.WaterBodies[body].Surface > low && grid.WaterBodies[body].Surface < high)
                    {
                        Chunk(slope.Cell).AddBeach(points, normal, floorScale, grid.WaterBodies[body].Surface);
                    }
                    else
                    {
                        Chunk(slope.Cell).AddFloorPolygon(points, normal, floorScale);
                    }
                }

                foreach (var half in layout.HalfFloors)
                {
                    // The corners of the cell but the one across from the open half's corner.
                    var corner = UndergroundRoomLayout.CellCorner(half.Cell, grid.Rows);
                    var height = UndergroundRoomLayout.Height(half.Level);
                    var corners = CellCorners(corner, cellSize);
                    var points = Enumerable.Range(0, corners.Length)
                        .Where(index => index != (int)half.OpenHalf)
                        .Select(index => new Vector3(corners[index].x, height, corners[index].y))
                        .ToArray();
                    Chunk(half.Cell).AddFloorPolygon(points, Vector3.up, floorScale);
                }

                foreach (var margin in layout.Margins)
                {
                    var inward = margin.Normal * grid.Kit.FloorMargin;
                    var points = new[]
                    {
                        new Vector3(margin.Start.x, margin.StartTop, margin.Start.y),
                        new Vector3(margin.End.x, margin.EndTop, margin.End.y),
                        new Vector3(margin.End.x + inward.x, margin.EndTop, margin.End.y + inward.y),
                        new Vector3(margin.Start.x + inward.x, margin.StartTop, margin.Start.y + inward.y)
                    };
                    var along = points[1] - points[0];
                    var normal = Vector3.Cross(new Vector3(inward.x, 0f, inward.y), along).normalized;
                    if (normal.y < 0f)
                    {
                        normal = -normal;
                    }

                    Chunk(CellAt(((margin.Start + margin.End) * 0.5f) - (margin.Normal * (cellSize * 0.5f)))).AddFloorPolygon(points, normal, floorScale);
                }

                foreach (var ledge in layout.Ledges)
                {
                    var middle = (ledge.Start + ledge.End) * 0.5f;
                    var upper = CellAt(middle - (ledge.Normal * (cellSize * 0.5f)));
                    var lower = CellAt(middle + (ledge.Normal * (cellSize * 0.5f)));
                    var chunk = Chunk(upper);
                    chunk.AddFace(ledge, baseScale);
                    if (grid.Kit == UndergroundRoomKit.Cave && !grid.IsWater(upper)
                        && grid.Kind(lower) != UndergroundRoomCellKind.Bridge && grid.Kind(lower) != UndergroundRoomCellKind.Chasm
                        && grid.Kind(upper) != UndergroundRoomCellKind.Bridge && (ledge.End - ledge.Start).magnitude >= cellSize)
                    {
                        chunk.AddShelf(ledge, baseScale, grid.IsWater(lower));
                    }
                }

                var prefix = "M_" + builder.Scene.name + "_" + groupName + "Floor_";
                var made = new HashSet<string>(StringComparer.Ordinal);
                foreach (var entry in chunks)
                {
                    var chunk = entry.Value;
                    var path = meshDirectory + "/" + prefix + entry.Key.X.ToString(CultureInfo.InvariantCulture) + "_"
                        + entry.Key.Z.ToString(CultureInfo.InvariantCulture) + ".asset";
                    made.Add(path);
                    var submeshes = chunk.HasFaces
                        ? new[] { chunk.FloorTriangles, chunk.FaceTriangles }
                        : new[] { chunk.FloorTriangles };
                    var mesh = BuiltMeshes.CreateOrUpdate(path, chunk.Vertices, chunk.Normals, chunk.Uvs, submeshes, true);
                    var materials = chunk.HasFaces
                        ? new[] { floorMaterial, baseRenderer.sharedMaterial }
                        : new[] { floorMaterial };
                    BuiltMeshes.AddFloorObject(group, FloorChunkName(groupName, entry.Key.X, entry.Key.Z), chunk.Origin, mesh, materials);
                }

                foreach (var stale in Directory.GetFiles(meshDirectory, prefix + "*.asset"))
                {
                    var path = stale.Replace('\\', '/');
                    if (!made.Contains(path))
                    {
                        AssetDatabase.DeleteAsset(path);
                    }
                }
            }

            // The lid over the cut rock of a cave, one mesh per chunk of the floor's size; rock
            // beyond the map's edge goes to the chunk beside it. It has no collider, so a click
            // passes it as it passes the dark, and it lies outside the cutaway, below the bases that
            // stay. A chunk mesh that no chunk makes any more is deleted.
            public void BuildRockCap(string meshDirectory)
            {
                if (grid.Kit != UndergroundRoomKit.Cave)
                {
                    return;
                }

                var cap = CaveRockCap.Create(grid, layout);
                var baseFilter = kit.transform.Find(WallPiece + "/" + WallPiece + BaseSuffix).GetComponent<MeshFilter>();
                var scale = UvPerMeter(baseFilter.sharedMesh, Vector3.forward);
                var path = meshDirectory + "/M_" + builder.Scene.name + "_" + groupName + "RockCap";
                var material = CaveFloorShading.BuildCap(path, CaveRelief.Stone("RockDark"), scale, grid, cap);
                var made = new HashSet<string>(StringComparer.Ordinal);
                var chunkCells = grid.Kit.FloorChunkCells;
                foreach (var chunk in cap.Triangles
                    .GroupBy(triangle => (X: Mathf.Clamp(triangle.Cell.x, 0, grid.Columns - 1) / chunkCells,
                        Z: (grid.Rows - 1 - Mathf.Clamp(triangle.Cell.y, 0, grid.Rows - 1)) / chunkCells))
                    .OrderBy(chunk => chunk.Key))
                {
                    var origin = new Vector3(chunk.Key.X, 0f, chunk.Key.Z) * (chunkCells * UndergroundRoomMap.CellSize);
                    var indices = new Dictionary<Vector2Int, int>();
                    var vertices = new List<Vector3>();
                    var normals = new List<Vector3>();
                    var uvs = new List<Vector2>();
                    var triangles = new List<int>();
                    foreach (var corner in chunk.SelectMany(triangle => triangle.Corners))
                    {
                        if (!indices.TryGetValue(corner, out var index))
                        {
                            var point = cap.Point(corner);
                            index = vertices.Count;
                            indices.Add(corner, index);
                            vertices.Add(point - origin);
                            normals.Add(cap.Normal(corner));
                            uvs.Add(new Vector2(point.x, point.z) * scale);
                        }

                        triangles.Add(index);
                    }

                    var name = RockCapName(groupName, chunk.Key.X, chunk.Key.Z);
                    var meshPath = meshDirectory + "/M_" + builder.Scene.name + "_" + name + ".asset";
                    made.Add(meshPath);
                    var mesh = BuiltMeshes.CreateOrUpdate(meshPath, vertices, normals, uvs, new[] { triangles }, true);
                    BuiltMeshes.AddFloorObject(group, name, origin, mesh, material);
                }

                foreach (var stale in Directory.GetFiles(meshDirectory, Path.GetFileName(path) + "_*.asset"))
                {
                    var stalePath = stale.Replace('\\', '/');
                    if (!made.Contains(stalePath))
                    {
                        AssetDatabase.DeleteAsset(stalePath);
                    }
                }
            }

            // Box colliders under the flat cells and the half cells, one per run of cells of one
            // level along a row, from the cells' height down to below the room's lowest base; a
            // half cell's box is the whole cell, since the diagonal wall's collider closes its
            // rock half. The bed below a bridge over water has its box at the bed's height, like a
            // flat cell. A ramp has a tilted box per run of its cells along a row, its top face the
            // slope, over an upright box down to below the lowest base. Stair cells, the cells of a
            // StairDown, chasm cells, and the decks of bridges have none: their pieces collide.
            public void BuildFloorColliders()
            {
                var bottom = FloorUnderside;
                bool IsFloor(Vector2Int cell) => grid.IsFlat(cell) || grid.Kind(cell) == UndergroundRoomCellKind.Half || grid.IsWaterBridge(cell);
                bool IsRamp(Vector2Int cell) => grid.Kit.HasRamps && grid.Kind(cell) == UndergroundRoomCellKind.Stair;
                for (var row = 0; row < grid.Rows; row++)
                {
                    var column = 0;
                    while (column < grid.Columns)
                    {
                        var cell = new Vector2Int(column, row);
                        if (IsFloor(cell))
                        {
                            var level = grid.BedLevel(cell);
                            var first = column;
                            while (column < grid.Columns && IsFloor(new Vector2Int(column, row)) && grid.BedLevel(new Vector2Int(column, row)) == level)
                            {
                                column++;
                            }

                            var top = UndergroundRoomLayout.Height(level);
                            UprightBox("FloorBox_", first, column, row, top, bottom);
                        }
                        else if (IsRamp(cell))
                        {
                            var level = grid.Level(cell);
                            var direction = grid.StairDirection(cell);
                            var rise = grid.Rise(cell);
                            var first = column;
                            while (column < grid.Columns && IsRamp(new Vector2Int(column, row))
                                && grid.Level(new Vector2Int(column, row)) == level
                                && grid.StairDirection(new Vector2Int(column, row)) == direction
                                && grid.Rise(new Vector2Int(column, row)) == rise)
                            {
                                column++;
                            }

                            var low = UndergroundRoomLayout.Height(level);
                            RampBox(first, column, row, direction, low, UndergroundRoomLayout.Height(level + rise));
                            if (low - bottom > Tolerance)
                            {
                                UprightBox("RampBox_", first, column, row, low, bottom);
                            }
                        }
                        else
                        {
                            column++;
                        }
                    }
                }
            }

            // An upright box under the cells from the first column up to the end of the row, from
            // the top down to the bottom.
            private void UprightBox(string part, int first, int end, int row, float top, float bottom)
            {
                var corner = UndergroundRoomLayout.CellCorner(new Vector2Int(first, row), grid.Rows);
                var width = (end - first) * UndergroundRoomMap.CellSize;
                var box = new GameObject(CollidersName(part, first, row))
                {
                    isStatic = true
                };
                box.transform.SetParent(group, false);
                box.transform.localPosition = new Vector3(
                    corner.x + (width * 0.5f),
                    (top + bottom) * 0.5f,
                    corner.y + (UndergroundRoomMap.CellSize * 0.5f));
                box.transform.localScale = new Vector3(width, top - bottom, UndergroundRoomMap.CellSize);
                box.AddComponent<BoxCollider>();
            }

            // A tilted box under the ramp cells from the first column up to the end of the row:
            // its top face the slope from the low to the high height along the direction, and as
            // thick as the slope rises, so below it the upright box under the low height closes it.
            private void RampBox(int first, int end, int row, UndergroundRoomDirection direction, float low, float high)
            {
                var corner = UndergroundRoomLayout.CellCorner(new Vector2Int(first, row), grid.Rows);
                var width = (end - first) * UndergroundRoomMap.CellSize;
                var step = UndergroundRoomDirections.Step(direction);
                var along = step.x != 0 ? width : UndergroundRoomMap.CellSize;
                var across = step.x != 0 ? UndergroundRoomMap.CellSize : width;
                var rise = high - low;
                var slope = Mathf.Atan2(rise, along) * Mathf.Rad2Deg;
                var yaw = (int)direction * 90f;
                var rotation = Quaternion.Euler(-slope, yaw, 0f);
                var surface = new Vector3(corner.x + (width * 0.5f), (low + high) * 0.5f, corner.y + (UndergroundRoomMap.CellSize * 0.5f));
                var box = new GameObject(CollidersName("Ramp_", first, row))
                {
                    isStatic = true
                };
                box.transform.SetParent(group, false);
                box.transform.localPosition = surface - (rotation * Vector3.up * (rise * 0.5f));
                box.transform.localRotation = rotation;
                box.transform.localScale = new Vector3(across, rise, Mathf.Sqrt((along * along) + (rise * rise)));
                box.AddComponent<BoxCollider>();
            }

            private string CollidersName(string part, int first, int row)
            {
                return groupName + part + first.ToString(CultureInfo.InvariantCulture) + "_"
                    + (grid.Rows - 1 - row).ToString(CultureInfo.InvariantCulture);
            }

            // The dark below every wall above the room's lowest base, black in the masonry kit and
            // the dark rock in the cave kit, whose rough stones let it show: along the wall, from the
            // kit's floor margin behind the wall's line to its thickness behind it, from the lowest
            // base up to the wall, turned with the wall when it runs across a cell. Below a wall that
            // leans beside a ramp the box leans with it: its top runs from the wall's foot at one
            // end to its foot at the other, and it reaches down to the lowest base at the high end
            // and further down at the low end; its ends lean too, but only below the floor.
            public void BuildFoundations()
            {
                var margin = grid.Kit.FloorMargin;
                var thickness = grid.Kit.WallThickness - margin;
                var material = grid.Kit == UndergroundRoomKit.Cave ? CaveRelief.Stone("RockDark") : builder.Palette.Void;
                for (var index = 0; index < layout.Foundations.Count; index++)
                {
                    var face = layout.Foundations[index];
                    var middle = ((face.Start + face.End) * 0.5f) + (face.Normal * (margin + (thickness * 0.5f)));
                    var along = face.End - face.Start;
                    var height = face.StartTop - face.StartBottom;
                    var center = new Vector3(middle.x, (face.StartBottom + face.StartTop) * 0.5f, middle.y);
                    var name = groupName + "Foundation_" + index.ToString(CultureInfo.InvariantCulture);
                    if (Mathf.Abs(face.EndTop - face.StartTop) > Tolerance)
                    {
                        var length = new Vector3(along.x, face.EndTop - face.StartTop, along.y);
                        var normal = new Vector3(face.Normal.x, 0f, face.Normal.y);
                        var up = Vector3.Cross(normal, length.normalized);
                        if (up.y < 0f)
                        {
                            up = -up;
                        }

                        var cosine = along.magnitude / length.magnitude;
                        var depth = (Mathf.Max(face.StartTop, face.EndTop) - face.StartBottom) * cosine;
                        var top = new Vector3(middle.x, (face.StartTop + face.EndTop) * 0.5f, middle.y);
                        DevelopmentWorldBuilder.CastNoShadows(builder.Box(
                            group,
                            name,
                            top - (up * (depth * 0.5f)),
                            new Vector3(length.magnitude, depth, thickness),
                            material,
                            false,
                            Quaternion.LookRotation(normal, up)));
                    }
                    else if (Mathf.Abs(along.x) < Tolerance || Mathf.Abs(along.y) < Tolerance)
                    {
                        var size = Mathf.Abs(along.x) > Mathf.Abs(along.y)
                            ? new Vector3(Mathf.Abs(along.x), height, thickness)
                            : new Vector3(thickness, height, Mathf.Abs(along.y));
                        DevelopmentWorldBuilder.CastNoShadows(builder.Box(group, name, center, size, material, false));
                    }
                    else
                    {
                        var rotation = Quaternion.LookRotation(new Vector3(face.Normal.x, 0f, face.Normal.y), Vector3.up);
                        DevelopmentWorldBuilder.CastNoShadows(builder.Box(
                            group, name, center, new Vector3(along.magnitude, height, thickness), material, false, rotation));
                    }
                }
            }

            // A black collidable box under every run of chasm cells and cells of bridges over a
            // chasm of one level along a row, ChasmDepth below their level, grown on every side to the middle of a wall's
            // body, between the floor's margin and the wall's back: its sides end inside the
            // linings, so they never show through a lining's ragged lower edge.
            public void BuildChasmBottoms()
            {
                var levels = new Dictionary<Vector2Int, int>();
                foreach (var chasm in layout.Chasms)
                {
                    levels.Add(chasm.Cell, chasm.Level);
                }

                var grow = (grid.Kit.FloorMargin + grid.Kit.WallThickness) * 0.5f;
                for (var row = 0; row < grid.Rows; row++)
                {
                    var column = 0;
                    while (column < grid.Columns)
                    {
                        if (!levels.TryGetValue(new Vector2Int(column, row), out var level))
                        {
                            column++;
                            continue;
                        }

                        var first = column;
                        while (levels.TryGetValue(new Vector2Int(column, row), out var next) && next == level)
                        {
                            column++;
                        }

                        var corner = UndergroundRoomLayout.CellCorner(new Vector2Int(first, row), grid.Rows);
                        var width = (column - first) * UndergroundRoomMap.CellSize;
                        var top = UndergroundRoomLayout.Height(level) - ChasmDepth;
                        builder.VoidBox(group, CollidersName("ChasmBottom_", first, row),
                            new Vector3(corner.x + (width * 0.5f), top - (ChasmBottomThickness * 0.5f), corner.y + (UndergroundRoomMap.CellSize * 0.5f)),
                            new Vector3(width + (2f * grow), ChasmBottomThickness, UndergroundRoomMap.CellSize + (2f * grow)),
                            true);
                    }
                }
            }

            // A movement barrier above every piece on the room's edge whose collider ends below
            // the containment height: an object without a collider at the barrier's center and
            // turn, so only walking meets it.
            public void BuildBarriers()
            {
                foreach (var barrier in layout.Barriers)
                {
                    var box = new GameObject(BarrierObjectName(groupName, layout.Pieces[barrier.Piece], barrier.Piece))
                    {
                        isStatic = true
                    };
                    box.transform.SetParent(group, false);
                    box.transform.localPosition = barrier.Center;
                    box.transform.localRotation = Quaternion.Euler(0f, barrier.YawDegrees, 0f);
                    box.AddComponent<MovementBarrier>().Configure(Vector3.zero, barrier.Size);
                }
            }

            // Every chasm cell is closed for walking from its bottom up to the containment height, so
            // nobody falls into it, also not from a higher floor over a curb or a bridge's rail: its
            // bottom has no way out. The camera, the pointer, sight, and a click pass it.
            public void BuildChasmBarriers()
            {
                foreach (var chasm in layout.Chasms)
                {
                    if (grid.Kind(chasm.Cell) != UndergroundRoomCellKind.Chasm)
                    {
                        continue;
                    }

                    var corner = UndergroundRoomLayout.CellCorner(chasm.Cell, grid.Rows);
                    var bottom = UndergroundRoomLayout.Height(chasm.Level) - ChasmDepth;
                    var height = layout.ContainmentHeight - bottom;
                    var half = UndergroundRoomMap.CellSize * 0.5f;
                    var box = new GameObject(ChasmBarrierName(groupName, chasm.Cell, grid.Rows))
                    {
                        isStatic = true
                    };
                    box.transform.SetParent(group, false);
                    box.transform.localPosition = new Vector3(corner.x + half, bottom + (height * 0.5f), corner.y + half);
                    box.AddComponent<MovementBarrier>().Configure(
                        Vector3.zero, new Vector3(UndergroundRoomMap.CellSize, height, UndergroundRoomMap.CellSize));
                }
            }

            public void BuildOpenings()
            {
                for (var index = 0; index < layout.Pieces.Count; index++)
                {
                    var piece = layout.Pieces[index];
                    switch (piece.Kind)
                    {
                        case UndergroundRoomPieceKind.StairUp:
                            BuildStairUp(piece, index);
                            break;
                        case UndergroundRoomPieceKind.StairDown:
                            BuildStairDown(piece, index);
                            break;
                        case UndergroundRoomPieceKind.Frame:
                        case UndergroundRoomPieceKind.Shaft:
                            BuildFrame(piece, index);
                            break;
                        default:
                            break;
                    }
                }
            }

            // A Frame or a Shaft brings its black niche. Its transition's volume lies on the
            // niche's floor, across the opening and from the wall's line to the niche's back, and
            // holds the floor and the opening's height above it, as UndergroundRoomPlanner gives
            // it.
            private void BuildFrame(UndergroundRoomPiece piece, int index)
            {
                var area = RendererBounds(clones[index], Array.Empty<GameObject>());
                area.max += Vector3.up * DevelopmentWorld2Builder.OpeningAreaClearance;
                var ground = PieceWorld(piece, new Vector3(0f, 0f, -FrameNiche * 0.5f));
                var kind = piece.Kind == UndergroundRoomPieceKind.Frame ? TransitionOpeningKind.PassageExit : TransitionOpeningKind.LadderUp;
                builder.NameOpening(piece.TransitionId, new Vector2(ground.x, ground.z), kind, area);
            }

            // Three panels close a StairUp's top, so nobody steps off it: one behind its highest
            // step, facing the room, and one on each cheek along its four highest steps, facing
            // the flight. They are not drawn: against the void they would not show, and from the
            // far side of the stair they would cover the lit room. Its transition's volume lies
            // on its two highest steps, as UndergroundRoomPlanner gives it.
            private void BuildStairUp(UndergroundRoomPiece piece, int index)
            {
                var dark = builder.Group(group, DarkGroupName(piece, index), piece.Position, piece.YawDegrees);
                var flightTop = StairUpSteps * StairUpRise;
                var panelY = flightTop + (StairPanelHeight * 0.5f);
                var cheekX = (StairUpWidth + StairUpCheek) * 0.5f;
                var cheekLength = 4f * StairUpTread;
                Panel(dark, "EndPanel",
                    new Vector3(0f, panelY, -(StairUpLength + (StairPanelThickness * 0.5f))),
                    new Vector3(StairUpWidth + (2f * StairUpCheek), StairPanelHeight, StairPanelThickness),
                    Vector3.forward);
                Panel(dark, "WestCheekPanel",
                    new Vector3(-cheekX, panelY, -(StairUpLength - (cheekLength * 0.5f))),
                    new Vector3(StairUpCheek, StairPanelHeight, cheekLength),
                    Vector3.right);
                Panel(dark, "EastCheekPanel",
                    new Vector3(cheekX, panelY, -(StairUpLength - (cheekLength * 0.5f))),
                    new Vector3(StairUpCheek, StairPanelHeight, cheekLength),
                    Vector3.left);

                var area = RendererBounds(clones[index], Array.Empty<GameObject>());
                area.max += Vector3.up * DevelopmentWorld2Builder.OpeningAreaClearance;
                var ground = PieceWorld(piece, new Vector3(0f, flightTop, -(StairUpLength - (StairUpTread * 0.5f))));
                builder.NameOpening(piece.TransitionId, new Vector2(ground.x, ground.z), TransitionOpeningKind.StairsUp, area);
            }

            // Black collidable boxes around a StairDown's well below the floor's colliders, on its
            // four sides down past its bottom and under its steps, so nobody leaves the steps
            // sideways and nothing shows through from outside. The kit draws the well's sides, its
            // far end, its flight's near end, and its bottom, so each box keeps StairDownVoidGap
            // behind that face, and the boxes meet at their corners. Its transition's volume lies
            // on its three lowest steps, as UndergroundRoomPlanner gives it, so the ground under
            // the volume's middle lies inside it.
            private void BuildStairDown(UndergroundRoomPiece piece, int index)
            {
                var dark = builder.Group(group, DarkGroupName(piece, index), piece.Position, piece.YawDegrees);
                const float t = StairDownVoidThickness;
                const float gap = StairDownVoidGap;
                var half = StairDownWellWidth * 0.5f;
                var length = StairDownWellLength;
                var bottom = -StairDownDepth;
                var sideTop = FloorUnderside - piece.Position.y;
                var sideBottom = bottom - gap - t;
                if (sideTop <= sideBottom)
                {
                    throw new InvalidOperationException(map.FilePath + ": the well of " + clones[index].name
                        + " ends above the floor's colliders.");
                }

                var sideY = (sideTop + sideBottom) * 0.5f;
                var sideHeight = sideTop - sideBottom;
                var sideX = half + gap + (t * 0.5f);
                var inside = StairDownWellWidth + (2f * gap);
                var boxes = new[]
                {
                    builder.VoidBox(dark, "VoidWest", new Vector3(-sideX, sideY, -length * 0.5f),
                        new Vector3(t, sideHeight, length + (2f * (gap + t))), true),
                    builder.VoidBox(dark, "VoidEast", new Vector3(sideX, sideY, -length * 0.5f),
                        new Vector3(t, sideHeight, length + (2f * (gap + t))), true),
                    builder.VoidBox(dark, "VoidNorth", new Vector3(0f, sideY, gap + (t * 0.5f)),
                        new Vector3(inside, sideHeight, t), true),
                    builder.VoidBox(dark, "VoidSouth", new Vector3(0f, sideY, -(length + gap + (t * 0.5f))),
                        new Vector3(inside, sideHeight, t), true),
                    builder.VoidBox(dark, "VoidBottom", new Vector3(0f, bottom - gap - (t * 0.5f), -length * 0.5f),
                        new Vector3(inside, t, length + (2f * gap)), true)
                };

                var tread = StairDownTread;
                var area = RendererBounds(clones[index], boxes);
                area.max += Vector3.up * DevelopmentWorld2Builder.OpeningAreaClearance;
                var ground = PieceWorld(piece, new Vector3(0f, -(StairDownSteps - 1) * StairDownRise, -(length - tread)));
                builder.NameOpening(piece.TransitionId, new Vector2(ground.x, ground.z), TransitionOpeningKind.StairsDown, area);
            }

            private static void Panel(Transform parent, string name, Vector3 center, Vector3 size, Vector3 face)
            {
                DevelopmentWorldBuilder.UndrawnOneSidedBox(parent, name, center, size, face);
            }

            // The surface of every body of the room's water in its object, at the surface's height
            // and with its WaterBody, which the bake reads, and the falling water and spray of
            // every waterfall and every Spout in its object at the room's origin, in the group and
            // not below a piece, so a cut wall leaves it in view. The meshes are written only where
            // they change, and those of water the map no longer has are removed.
            public void BuildWater(string meshDirectory)
            {
                var water = layout.Water;
                var surfacePrefix = "M_" + builder.Scene.name + "_" + groupName + "Water_";
                var waterfallPrefix = "M_" + builder.Scene.name + "_" + groupName + "Waterfall_";
                var spoutPrefix = "M_" + builder.Scene.name + "_" + groupName + "Spout_";
                var made = new HashSet<string>(StringComparer.Ordinal);
                if (water.Surfaces.Count > 0)
                {
                    var surfaceMaterial = WaterAssets.LoadMaterial(WaterAssets.SurfaceMaterialPath);
                    foreach (var surface in water.Surfaces)
                    {
                        var body = surface.Body;
                        var path = meshDirectory + "/" + surfacePrefix + PascalCase(body.Id) + ".asset";
                        made.Add(path);
                        var mesh = MeshAsset(path);
                        if (surface.Mesh.WriteTo(mesh))
                        {
                            EditorUtility.SetDirty(mesh);
                        }

                        var owner = WaterObject(WaterObjectName(groupName, body.Id), new Vector3(0f, body.Surface, 0f), mesh, surfaceMaterial);
                        var serialized = new SerializedObject(owner.AddComponent<WaterBody>());
                        serialized.FindProperty("bodyId").stringValue = body.BodyId;
                        serialized.FindProperty("kind").enumValueIndex = (int)body.Kind;
                        serialized.ApplyModifiedPropertiesWithoutUndo();
                    }
                }

                if (water.Waterfalls.Count > 0 || water.Spouts.Count > 0)
                {
                    var waterfallMaterial = WaterAssets.LoadMaterial(WaterAssets.WaterfallMaterialPath);
                    var sprayMaterial = AssetDatabase.LoadAssetAtPath<Material>(WaterAssets.SprayMaterialPath);
                    foreach (var waterfall in water.Waterfalls)
                    {
                        var river = grid.WaterBodies[waterfall.River];
                        var path = meshDirectory + "/" + waterfallPrefix + PascalCase(river.Id) + ".asset";
                        made.Add(path);
                        BuildFall(
                            WaterfallObjectName(groupName, river.Id),
                            path,
                            waterfall.FallFrom(group.position),
                            UndergroundRoomWater.ColumnApproach,
                            UndergroundRoomWater.ColumnPastLip,
                            UndergroundRoomWater.ColumnSpreadWidth,
                            UndergroundRoomWater.ColumnFootHalfThickness,
                            waterfallMaterial,
                            sprayMaterial);
                    }

                    // A Spout's water runs from the wall's line over the lip, the kit's reach,
                    // before it falls.
                    foreach (var spout in water.Spouts)
                    {
                        var cell = grid.WaterWalls[spout.Wall].Cell;
                        var path = meshDirectory + "/" + spoutPrefix + SpoutCellName(cell) + ".asset";
                        made.Add(path);
                        BuildFall(
                            SpoutObjectName(groupName, cell),
                            path,
                            spout.FallFrom(group.position),
                            grid.Kit.Spout.Reach,
                            UndergroundRoomWater.SpoutPastLip,
                            UndergroundRoomWater.SpoutSpreadWidth,
                            UndergroundRoomWater.SpoutFootHalfThickness,
                            waterfallMaterial,
                            sprayMaterial);
                    }
                }

                foreach (var prefix in new[] { surfacePrefix, waterfallPrefix, spoutPrefix })
                {
                    foreach (var stale in Directory.GetFiles(meshDirectory, prefix + "*.asset"))
                    {
                        var path = stale.Replace('\\', '/');
                        if (!made.Contains(path))
                        {
                            AssetDatabase.DeleteAsset(path);
                        }
                    }
                }
            }

            // The falling water of a fall in world space in its object at the room's origin: its
            // column in the mesh asset at the path, written only where it changes, and its spray.
            private void BuildFall(
                string name,
                string path,
                WaterfallFall fall,
                float approach,
                float pastLip,
                float spreadWidth,
                float footHalfThickness,
                Material waterfallMaterial,
                Material sprayMaterial)
            {
                var mesh = MeshAsset(path);
                var owner = WaterObject(name, Vector3.zero, mesh, waterfallMaterial);
                var column = new Mesh();
                WaterfallBuilder.BuildColumn(fall, approach, pastLip, spreadWidth, footHalfThickness, owner.transform, column);
                if (!WaterBuilder.SameMesh(column, mesh))
                {
                    EditorUtility.CopySerialized(column, mesh);
                    EditorUtility.SetDirty(mesh);
                }

                Object.DestroyImmediate(column);
                WaterfallBuilder.BuildSpray(fall, owner.transform, sprayMaterial);
            }

            // The mesh asset at the path, made empty when there is none.
            private static Mesh MeshAsset(string path)
            {
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (mesh == null)
                {
                    mesh = new Mesh
                    {
                        name = Path.GetFileNameWithoutExtension(path)
                    };
                    AssetDatabase.CreateAsset(mesh, path);
                }

                return mesh;
            }

            // An object of water in the group, drawn with the material without shadows, with no
            // collider.
            private GameObject WaterObject(string name, Vector3 position, Mesh mesh, Material material)
            {
                var owner = new GameObject(name);
                owner.transform.SetParent(group, false);
                owner.transform.localPosition = position;
                owner.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = owner.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                return owner;
            }

            // At most MaximumLightsPerPiece lights of the room reach any lit renderer of it, a light
            // reaching a renderer when the sphere of its range touches the renderer's bounds. A
            // renderer that takes no light of the room, such as the black below the floor or the
            // water, does not count.
            public void CheckLights()
            {
                var lights = group.GetComponentsInChildren<Light>(true);
                var errors = new List<string>();
                foreach (var renderer in group.GetComponentsInChildren<Renderer>(true))
                {
                    if (TakesNoRoomLight(renderer))
                    {
                        continue;
                    }

                    var bounds = renderer.bounds;
                    var reaching = lights
                        .Where(light => bounds.SqrDistance(light.transform.position) <= light.range * light.range)
                        .ToArray();
                    if (reaching.Length > DevelopmentWorld2Builder.MaximumLightsPerPiece)
                    {
                        errors.Add(RelativePath(renderer.transform) + " is reached by " + reaching.Length + " lights: "
                            + string.Join(", ", reaching.Select(light => RelativePath(light.transform))) + ".");
                    }
                }

                if (errors.Count > 0)
                {
                    throw new InvalidOperationException(map.FilePath + " breaks the light rule:" + Environment.NewLine
                        + string.Join(Environment.NewLine, errors));
                }
            }

            // The corners of a cell from its south-west corner, around it clockwise seen from above:
            // south-west, north-west, north-east, and south-east, so the corner across from a
            // half's corner has the half's index.
            private static Vector2[] CellCorners(Vector2 corner, float size)
            {
                return new[] { corner, corner + new Vector2(0f, size), corner + new Vector2(size, size), corner + new Vector2(size, 0f) };
            }

            // The cell that holds a point of room space.
            private Vector2Int CellAt(Vector2 point)
            {
                return new Vector2Int(
                    Mathf.FloorToInt(point.x / UndergroundRoomMap.CellSize),
                    grid.Rows - 1 - Mathf.FloorToInt(point.y / UndergroundRoomMap.CellSize));
            }

            private string RelativePath(Transform transform)
            {
                var names = new List<string>();
                for (var current = transform; current != null && current != group; current = current.parent)
                {
                    names.Add(current.name);
                }

                names.Reverse();
                return string.Join("/", names);
            }

            // A point of the piece's own frame in world space.
            private Vector3 PieceWorld(UndergroundRoomPiece piece, Vector3 local)
            {
                return group.position + piece.Position + UndergroundRoomLayout.Turn(local, piece.YawDegrees);
            }

            // The world box between two points of the piece's own frame.
            private Bounds PieceBox(UndergroundRoomPiece piece, Vector3 first, Vector3 second)
            {
                var box = new Bounds(PieceWorld(piece, first), Vector3.zero);
                box.Encapsulate(PieceWorld(piece, second));
                return box;
            }

            private static Bounds RendererBounds(GameObject piece, GameObject[] added)
            {
                var renderers = piece.GetComponentsInChildren<Renderer>(true).Concat(added.Select(item => item.GetComponent<Renderer>()));
                var bounds = default(Bounds);
                var first = true;
                foreach (var renderer in renderers)
                {
                    if (first)
                    {
                        bounds = renderer.bounds;
                        first = false;
                    }
                    else
                    {
                        bounds.Encapsulate(renderer.bounds);
                    }
                }

                return bounds;
            }

            private MeshRenderer KitRenderer(Transform piece)
            {
                var renderer = piece != null ? piece.GetComponentInChildren<MeshRenderer>(true) : null;
                if (renderer == null || renderer.GetComponent<MeshFilter>() == null)
                {
                    throw new InvalidOperationException("The underground kit " + map.Kit + " needs its "
                        + (piece == null ? "piece" : piece.name) + " with a mesh for the floor.");
                }

                return renderer;
            }
        }

        // The vertices of one chunk of the floor, relative to its south-west corner, and the
        // triangles of its flat cells and of its upright faces.
        private sealed class FloorChunk
        {
            // A face's end lower than this has no height.
            private const float FlatFace = 0.001f;

            public FloorChunk(Vector3 origin)
            {
                Origin = origin;
            }

            public Vector3 Origin { get; }

            public List<Vector3> Vertices { get; } = new List<Vector3>();

            public List<Vector3> Normals { get; } = new List<Vector3>();

            public List<Vector2> Uvs { get; } = new List<Vector2>();

            public List<int> FloorTriangles { get; } = new List<int>();

            public List<int> FaceTriangles { get; } = new List<int>();

            public bool HasFaces
            {
                get { return FaceTriangles.Count > 0; }
            }

            // Only ramps that cross the waterline need finer triangles. Keep cell edges and the
            // center exact, and limit the visual displacement from the collision plane to 4 cm.
            public void AddBeach(Vector3[] corners, Vector3 normal, float scale, float surface)
            {
                const int steps = 8;
                var first = Vertices.Count;
                for (var z = 0; z <= steps; z++)
                {
                    for (var x = 0; x <= steps; x++)
                    {
                        var point = corners[0] + (corners[1] - corners[0]) * (z / (float)steps)
                            + (corners[3] - corners[0]) * (x / (float)steps);
                        if (x != 0 && z != 0 && x != steps && z != steps && (x != steps / 2 || z != steps / 2))
                        {
                            var band = Mathf.Clamp01(1f - Mathf.Abs(surface - point.y) / 0.24f);
                            var noise = Mathf.PerlinNoise(point.x * 0.91f, point.z * 0.91f);
                            point.y += Mathf.Clamp((noise - 0.5f) * 0.16f, -0.04f, 0.04f) * band;
                        }

                        Vertices.Add(point - Origin);
                        Normals.Add(normal);
                        Uvs.Add(new Vector2(point.x, point.z) * scale);
                        if (x > 0 && z > 0)
                        {
                            var a = first + (z - 1) * (steps + 1) + x - 1;
                            var b = a + steps + 1;
                            FloorTriangles.AddRange(new[] { a, b, b + 1, a, b + 1, a + 1 });
                        }
                    }
                }
            }

            // A broken lip runs from just inside the upper floor down to the toe of a ledge.
            // It shares the chunk's rock submesh and pinches shut at both ends.
            public void AddShelf(UndergroundRoomFace face, float scale, bool water)
            {
                const int steps = 7;
                var along = new Vector2(-face.Normal.y, face.Normal.x);
                var forward = Vector2.Dot(face.End - face.Start, along) > 0f;
                var first = Vertices.Count;
                for (var i = 0; i <= steps; i++)
                {
                    var t = (forward ? i : steps - i) / (float)steps;
                    var p = Vector2.Lerp(face.Start, face.End, t);
                    var bottom = Mathf.Lerp(face.StartBottom, face.EndBottom, t);
                    var top = Mathf.Lerp(face.StartTop, face.EndTop, t);
                    var grain = Mathf.PerlinNoise(p.x * 1.65f + 2.4f, p.y * 1.65f);
                    var weight = Mathf.Min(1f, (top - bottom) * 3f) * Mathf.Clamp01(Mathf.Min(t, 1f - t) * 5f);
                    var reach = (water ? 0.75f : 0.31f) * weight * (0.52f + grain);
                    AddPoint(reach, bottom - 0.015f);
                    AddPoint(reach * (0.43f + grain * 0.49f), Mathf.Lerp(bottom, top, 0.32f + grain * 0.41f));
                    AddPoint(reach * 0.19f, top + weight * (0.02f + grain * 0.06f));
                    AddPoint(-reach * 0.9f, top - 0.025f);

                    void AddPoint(float offset, float y)
                    {
                        var plan = p + face.Normal * offset;
                        Vertices.Add(new Vector3(plan.x, y, plan.y) - Origin);
                        Normals.Add(Vector3.zero);
                        Uvs.Add(new Vector2(Vector2.Dot(along, p), y - offset) * scale);
                    }

                    if (i > 0)
                    {
                        for (var row = 0; row < 3; row++)
                        {
                            var index = first + (i - 1) * 4 + row;
                            Triangle(index, index + 1, index + 5);
                            Triangle(index, index + 5, index + 4);
                        }
                    }
                }

                for (var index = first; index < Vertices.Count; index++)
                {
                    Normals[index] = Normals[index].normalized;
                }

                void Triangle(int a, int b, int c)
                {
                    var normal = Vector3.Cross(Vertices[b] - Vertices[a], Vertices[c] - Vertices[a]);
                    if (normal.sqrMagnitude < 0.0000001f)
                    {
                        return;
                    }

                    FaceTriangles.AddRange(new[] { a, b, c });
                    Normals[a] += normal;
                    Normals[b] += normal;
                    Normals[c] += normal;
                }
            }

            // A cell's quad at its height, facing up, its texture in room-space meters.
            public void AddFloor(Vector2 corner, float size, float height, float scale)
            {
                var first = Vertices.Count;
                foreach (var point in new[]
                         {
                             corner, corner + new Vector2(0f, size), corner + new Vector2(size, size), corner + new Vector2(size, 0f)
                         })
                {
                    Vertices.Add(new Vector3(point.x, height, point.y) - Origin);
                    Normals.Add(Vector3.up);
                    Uvs.Add(point * scale);
                }

                FloorTriangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
            }

            // A convex polygon of the floor in room space, wound to face along its normal, with
            // its texture in room-space meters seen from above.
            public void AddFloorPolygon(IReadOnlyList<Vector3> points, Vector3 normal, float scale)
            {
                var first = Vertices.Count;
                var facing = Vector3.Dot(Vector3.Cross(points[1] - points[0], points[2] - points[0]), normal) >= 0f;
                for (var index = 0; index < points.Count; index++)
                {
                    var point = points[facing ? index : points.Count - 1 - index];
                    Vertices.Add(point - Origin);
                    Normals.Add(normal);
                    Uvs.Add(new Vector2(point.x, point.z) * scale);
                }

                for (var corner = 1; corner + 1 < points.Count; corner++)
                {
                    FloorTriangles.AddRange(new[] { first, first + corner, first + corner + 1 });
                }
            }

            // An upright face toward its normal, its texture running to the right of a viewer who
            // faces it, as on the kit's walls, and up, both in room-space meters: a quad, or a
            // triangle where one end has no height, as beside a ramp.
            public void AddFace(UndergroundRoomFace face, float scale)
            {
                var right = new Vector2(-face.Normal.y, face.Normal.x);
                var startLeft = Vector2.Dot(face.Start, right) <= Vector2.Dot(face.End, right);
                var left = startLeft ? face.Start : face.End;
                var rightEnd = startLeft ? face.End : face.Start;
                var leftBottom = startLeft ? face.StartBottom : face.EndBottom;
                var leftTop = startLeft ? face.StartTop : face.EndTop;
                var rightBottom = startLeft ? face.EndBottom : face.StartBottom;
                var rightTop = startLeft ? face.EndTop : face.StartTop;
                var normal = new Vector3(face.Normal.x, 0f, face.Normal.y);
                var first = Vertices.Count;
                foreach (var (point, height) in new[] { (left, leftBottom), (left, leftTop), (rightEnd, rightTop), (rightEnd, rightBottom) })
                {
                    Vertices.Add(new Vector3(point.x, height, point.y) - Origin);
                    Normals.Add(normal);
                    Uvs.Add(new Vector2(Vector2.Dot(point, right), height) * scale);
                }

                if (leftTop - leftBottom > FlatFace)
                {
                    FaceTriangles.AddRange(new[] { first, first + 1, first + 2 });
                }

                if (rightTop - rightBottom > FlatFace)
                {
                    FaceTriangles.AddRange(new[] { first, first + 2, first + 3 });
                }
            }
        }
    }
}
