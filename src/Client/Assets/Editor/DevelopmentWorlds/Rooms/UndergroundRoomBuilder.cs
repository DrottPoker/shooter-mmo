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
    // Builds an underground room in a World's scene from its map and the map's kit, as Underground
    // Room Authoring in docs/DEVELOPMENT_WORLDS.md describes: the kit's pieces where the layout
    // sets them, the room's cutaway, the floor's meshes and colliders, the black below raised walls
    // and around the stairs, and the openings of its stairs. It checks the map against the World's
    // manifest, the transitions of its stairs against the pieces, and the light rule, and throws
    // with every error it finds. Room space is the group's local space: x east, z north, y up
    // from the World's ground height, with the origin at the place's south-west corner.
    internal static class UndergroundRoomBuilder
    {
        // The floor's meshes are chunks of this many cells on a side, counted from the map's
        // south-west corner.
        public const int FloorChunkCells = 2;

        // The floor's colliders reach this far below the room's lowest base, so a raised floor
        // is solid down to the lowest floor.
        public const float FloorDepth = 0.5f;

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

        // The black panels that close a StairUp's top reach this high above the flight's top, and
        // the one behind its highest step is this thick.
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

        // The black collidable boxes around a StairDown's well below the floor are this thick.
        public const float StairDownVoidThickness = 0.2f;

        // The kit's pieces whose meshes give the floor its materials and its texture's scale.
        public const string FloorPiece = "Floor";
        public const string WallPiece = "Wall";
        public const string BaseSuffix = "_Base";

        // Within this, in meters, a transition's volume and arrival match the room's pieces.
        private const float Tolerance = 0.01f;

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

        public static string FloorChunkName(string groupName, int chunkX, int chunkZ)
        {
            return groupName + "Floor_" + chunkX.ToString(CultureInfo.InvariantCulture) + "_" + chunkZ.ToString(CultureInfo.InvariantCulture);
        }

        // The path of a room's map in its World's content.
        public static string MapPath(string worldId, string placeId)
        {
            var world = ContentLayout.WorldDirectory(RepositoryLayout.ContentRoot(RepositoryLayout.FindRoot()), worldId);
            return Path.Combine(UndergroundRoomMap.Directory(world), placeId + ".json");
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

        public static Transform Build(DevelopmentWorldBuilder builder, string groupName, string placeId, string meshDirectory)
        {
            var manifest = builder.Manifest;
            var path = MapPath(manifest.worldId, placeId);
            var map = UndergroundRoomMap.Load(path);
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
            room.BuildCutaway();
            room.BuildFloor(meshDirectory);
            room.BuildFloorColliders();
            room.BuildFoundations();
            room.BuildStairs();
            room.CheckLights();
            return group;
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

            // Every piece that the kit cuts becomes a piece of the room's cutaway: an outer wall's
            // with the plane of its back face in room space, another's with its joins. The kit's
            // own description of the piece is import data and leaves the scene.
            public void BuildCutaway()
            {
                var cutIndices = new int[clones.Length];
                var count = 0;
                for (var index = 0; index < clones.Length; index++)
                {
                    cutIndices[index] = clones[index].GetComponent<UndergroundKitPiece>() != null ? count++ : -1;
                }

                var pieces = new List<RoomCutawayPiece>();
                for (var index = 0; index < clones.Length; index++)
                {
                    var clone = clones[index];
                    var kitPiece = clone.GetComponent<UndergroundKitPiece>();
                    if (kitPiece == null)
                    {
                        continue;
                    }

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
            }

            // The floor's meshes, one per chunk that holds a flat cell or the higher cell of a
            // ledge: the flat cells with the kit floor's material, and the ledges with the
            // material of the kit wall's base. Their texture runs on across cells and chunks, at
            // the scale of the kit's own pieces. A chunk mesh that no chunk makes any more is
            // deleted.
            public void BuildFloor(string meshDirectory)
            {
                var floorRenderer = KitRenderer(kit.transform.Find(FloorPiece));
                var baseRenderer = KitRenderer(kit.transform.Find(WallPiece + "/" + WallPiece + BaseSuffix));
                var floorScale = UvPerMeter(floorRenderer.GetComponent<MeshFilter>().sharedMesh, Vector3.up);
                var baseScale = UvPerMeter(baseRenderer.GetComponent<MeshFilter>().sharedMesh, Vector3.forward);

                var chunks = new SortedDictionary<(int X, int Z), FloorChunk>();
                FloorChunk Chunk(Vector2Int cell)
                {
                    var key = (cell.x / FloorChunkCells, (grid.Rows - 1 - cell.y) / FloorChunkCells);
                    if (!chunks.TryGetValue(key, out var chunk))
                    {
                        var size = FloorChunkCells * UndergroundRoomMap.CellSize;
                        chunk = new FloorChunk(new Vector3(key.Item1 * size, 0f, key.Item2 * size));
                        chunks.Add(key, chunk);
                    }

                    return chunk;
                }

                foreach (var floorCell in layout.Floor)
                {
                    var corner = UndergroundRoomLayout.CellCorner(floorCell.Cell, grid.Rows);
                    Chunk(floorCell.Cell).AddFloor(corner, UndergroundRoomMap.CellSize, UndergroundRoomLayout.Height(floorCell.Level), floorScale);
                }

                foreach (var ledge in layout.Ledges)
                {
                    var middle = (ledge.Start + ledge.End) * 0.5f;
                    var high = middle - (ledge.Normal * (UndergroundRoomMap.CellSize * 0.5f));
                    var cell = new Vector2Int(
                        Mathf.FloorToInt(high.x / UndergroundRoomMap.CellSize),
                        grid.Rows - 1 - Mathf.FloorToInt(high.y / UndergroundRoomMap.CellSize));
                    Chunk(cell).AddFace(ledge, baseScale);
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
                        ? new[] { floorRenderer.sharedMaterial, baseRenderer.sharedMaterial }
                        : new[] { floorRenderer.sharedMaterial };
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

            // Box colliders under the flat cells, one per run of cells of one level along a row,
            // from the cells' height down to below the room's lowest base. Stair cells and the
            // cells of a StairDown have none: their pieces collide.
            public void BuildFloorColliders()
            {
                var bottom = FloorUnderside;
                for (var row = 0; row < grid.Rows; row++)
                {
                    var column = 0;
                    while (column < grid.Columns)
                    {
                        var cell = new Vector2Int(column, row);
                        if (!grid.IsFlat(cell))
                        {
                            column++;
                            continue;
                        }

                        var level = grid.Level(cell);
                        var first = column;
                        while (column < grid.Columns && grid.IsFlat(new Vector2Int(column, row)) && grid.Level(new Vector2Int(column, row)) == level)
                        {
                            column++;
                        }

                        var corner = UndergroundRoomLayout.CellCorner(new Vector2Int(first, row), grid.Rows);
                        var width = (column - first) * UndergroundRoomMap.CellSize;
                        var top = UndergroundRoomLayout.Height(level);
                        var box = new GameObject(groupName + "FloorBox_" + first.ToString(CultureInfo.InvariantCulture) + "_"
                            + (grid.Rows - 1 - row).ToString(CultureInfo.InvariantCulture))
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
                }
            }

            // Black below every wall above the room's lowest base: 2 m along the edge, a wall's
            // thickness behind it, from the lowest base up to the wall.
            public void BuildFoundations()
            {
                for (var index = 0; index < layout.Foundations.Count; index++)
                {
                    var face = layout.Foundations[index];
                    var middle = ((face.Start + face.End) * 0.5f) + (face.Normal * (UndergroundRoomMap.WallThickness * 0.5f));
                    var along = face.End - face.Start;
                    var thickness = UndergroundRoomMap.WallThickness;
                    var size = Mathf.Abs(along.x) > Mathf.Abs(along.y)
                        ? new Vector3(Mathf.Abs(along.x), face.Top - face.Bottom, thickness)
                        : new Vector3(thickness, face.Top - face.Bottom, Mathf.Abs(along.y));
                    builder.VoidBox(group, groupName + "Foundation_" + index.ToString(CultureInfo.InvariantCulture),
                        new Vector3(middle.x, (face.Bottom + face.Top) * 0.5f, middle.y), size);
                }
            }

            public void BuildStairs()
            {
                for (var index = 0; index < layout.Pieces.Count; index++)
                {
                    var piece = layout.Pieces[index];
                    if (piece.Kind == UndergroundRoomPieceKind.StairUp)
                    {
                        BuildStairUp(piece, index);
                    }
                    else if (piece.Kind == UndergroundRoomPieceKind.StairDown)
                    {
                        BuildStairDown(piece, index);
                    }
                }
            }

            // Three black panels close a StairUp's top, so nobody steps off it: one behind its
            // highest step, drawn toward the room, and one on each cheek along its four highest
            // steps, drawn toward the flight. Its transition's volume lies on its two highest
            // steps.
            private void BuildStairUp(UndergroundRoomPiece piece, int index)
            {
                var dark = builder.Group(group, DarkGroupName(piece, index), piece.Position, piece.YawDegrees);
                var flightTop = StairUpSteps * StairUpRise;
                var panelY = flightTop + (StairPanelHeight * 0.5f);
                var cheekX = (StairUpWidth + StairUpCheek) * 0.5f;
                var cheekLength = 4f * StairUpTread;
                var panels = new[]
                {
                    Panel(dark, "EndPanel",
                        new Vector3(0f, panelY, -(StairUpLength + (StairPanelThickness * 0.5f))),
                        new Vector3(StairUpWidth + (2f * StairUpCheek), StairPanelHeight, StairPanelThickness),
                        Vector3.forward),
                    Panel(dark, "WestCheekPanel",
                        new Vector3(-cheekX, panelY, -(StairUpLength - (cheekLength * 0.5f))),
                        new Vector3(StairUpCheek, StairPanelHeight, cheekLength),
                        Vector3.right),
                    Panel(dark, "EastCheekPanel",
                        new Vector3(cheekX, panelY, -(StairUpLength - (cheekLength * 0.5f))),
                        new Vector3(StairUpCheek, StairPanelHeight, cheekLength),
                        Vector3.left)
                };

                var half = StairUpWidth * 0.5f;
                var volume = PieceBox(piece,
                    new Vector3(-half, 0f, -StairUpLength),
                    new Vector3(half, 0f, -(StairUpLength - (2f * StairUpTread))));
                var end = RequireEnd(piece, volume, (StairUpSteps - 1) * StairUpRise, flightTop);

                var area = RendererBounds(clones[index], panels);
                area.max += Vector3.up * DevelopmentWorld2Builder.OpeningAreaClearance;
                var ground = PieceWorld(piece, new Vector3(0f, flightTop, -(StairUpLength - (StairUpTread * 0.5f))));
                builder.NameOpening(piece.TransitionId, new Vector2(ground.x, ground.z), TransitionOpeningKind.StairsUp, area);
                RequireArrival(piece, end);
            }

            // Black collidable boxes around a StairDown's well below the floor's colliders, on its
            // four sides down past its bottom and under its steps, so nobody leaves the steps
            // sideways and nothing shows through from outside. Its transition's volume lies on its
            // two lowest steps.
            private void BuildStairDown(UndergroundRoomPiece piece, int index)
            {
                var dark = builder.Group(group, DarkGroupName(piece, index), piece.Position, piece.YawDegrees);
                const float t = StairDownVoidThickness;
                var half = StairDownWellWidth * 0.5f;
                var length = StairDownWellLength;
                var bottom = -StairDownDepth;
                var sideTop = FloorUnderside - piece.Position.y;
                var sideBottom = bottom - t;
                if (sideTop <= sideBottom)
                {
                    throw new InvalidOperationException(map.FilePath + ": the well of " + clones[index].name
                        + " ends above the floor's colliders.");
                }

                var sideY = (sideTop + sideBottom) * 0.5f;
                var sideHeight = sideTop - sideBottom;
                var boxes = new[]
                {
                    builder.VoidBox(dark, "VoidWest", new Vector3(-(half + (t * 0.5f)), sideY, -length * 0.5f),
                        new Vector3(t, sideHeight, length + (2f * t)), true),
                    builder.VoidBox(dark, "VoidEast", new Vector3(half + (t * 0.5f), sideY, -length * 0.5f),
                        new Vector3(t, sideHeight, length + (2f * t)), true),
                    builder.VoidBox(dark, "VoidNorth", new Vector3(0f, sideY, t * 0.5f),
                        new Vector3(StairDownWellWidth, sideHeight, t), true),
                    builder.VoidBox(dark, "VoidSouth", new Vector3(0f, sideY, -(length + (t * 0.5f))),
                        new Vector3(StairDownWellWidth, sideHeight, t), true),
                    builder.VoidBox(dark, "VoidBottom", new Vector3(0f, bottom - (t * 0.5f), -length * 0.5f),
                        new Vector3(StairDownWellWidth, t, length), true)
                };

                var tread = StairDownTread;
                var volume = PieceBox(piece,
                    new Vector3(-half, 0f, -length),
                    new Vector3(half, 0f, -(length - (2f * tread))));
                var end = RequireEnd(piece, volume, -StairDownSteps * StairDownRise, -(StairDownSteps - 1) * StairDownRise);

                var area = RendererBounds(clones[index], boxes);
                area.max += Vector3.up * DevelopmentWorld2Builder.OpeningAreaClearance;
                var ground = PieceWorld(piece, new Vector3(0f, -(StairDownSteps - 1) * StairDownRise, -(length - tread)));
                builder.NameOpening(piece.TransitionId, new Vector2(ground.x, ground.z), TransitionOpeningKind.StairsDown, area);
                RequireArrival(piece, end);
            }

            private GameObject Panel(Transform parent, string name, Vector3 center, Vector3 size, Vector3 face)
            {
                return DevelopmentWorldBuilder.CastNoShadows(builder.OneSidedBox(parent, name, center, size, face, builder.Palette.Void));
            }

            // The end of the piece's transition in this room, whose volume must lie on the box of
            // two steps in x and z and hold both their tops, given above the piece's base.
            private WorldTransitionEndDocument RequireEnd(UndergroundRoomPiece piece, Bounds steps, float lowerTop, float upperTop)
            {
                var manifest = builder.Manifest;
                var transition = manifest.transitions.FirstOrDefault(candidate => string.Equals(candidate.id, piece.TransitionId, StringComparison.Ordinal));
                var end = transition?.ends.FirstOrDefault(candidate => string.Equals(candidate.placeId, map.PlaceId, StringComparison.Ordinal));
                if (end == null)
                {
                    throw new InvalidOperationException(map.FilePath + ": the transition " + piece.TransitionId + " has no end in " + map.PlaceId + ".");
                }

                var baseY = group.position.y + piece.Position.y;
                var volume = end.volume;
                if (Mathf.Abs(volume.minimumX - steps.min.x) > Tolerance
                    || Mathf.Abs(volume.maximumX - steps.max.x) > Tolerance
                    || Mathf.Abs(volume.minimumZ - steps.min.z) > Tolerance
                    || Mathf.Abs(volume.maximumZ - steps.max.z) > Tolerance
                    || volume.minimumY > baseY + lowerTop + Tolerance
                    || volume.maximumY < baseY + upperTop - Tolerance)
                {
                    throw new InvalidOperationException(string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}: the volume of {1} in {2} must be x {3:0.###} to {4:0.###} and z {5:0.###} to {6:0.###}, and its y must hold {7:0.###} and {8:0.###}.",
                        map.FilePath, piece.TransitionId, map.PlaceId,
                        steps.min.x, steps.max.x, steps.min.z, steps.max.z, baseY + lowerTop, baseY + upperTop));
                }

                return end;
            }

            // The end's arrival stands on a cell of floor without a piece, at the cell's height.
            private void RequireArrival(UndergroundRoomPiece piece, WorldTransitionEndDocument end)
            {
                var arrival = end.arrival;
                var room = new Vector3(arrival.x, arrival.y, arrival.z) - group.position;
                var cell = new Vector2Int(
                    Mathf.FloorToInt(room.x / UndergroundRoomMap.CellSize),
                    grid.Rows - 1 - Mathf.FloorToInt(room.z / UndergroundRoomMap.CellSize));
                if (grid.Kind(cell) != UndergroundRoomCellKind.Floor
                    || Mathf.Abs(room.y - UndergroundRoomLayout.Height(grid.Level(cell))) > Tolerance)
                {
                    throw new InvalidOperationException(string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}: the arrival ({1:0.###}, {2:0.###}, {3:0.###}) of {4} in {5} must stand on a free cell of floor at its height.",
                        map.FilePath, arrival.x, arrival.y, arrival.z, piece.TransitionId, map.PlaceId));
                }
            }

            // At most MaximumLightsPerPiece lights of the room reach any renderer of it, a light
            // reaching a renderer when the sphere of its range touches the renderer's bounds.
            public void CheckLights()
            {
                var lights = group.GetComponentsInChildren<Light>(true);
                var errors = new List<string>();
                foreach (var renderer in group.GetComponentsInChildren<Renderer>(true))
                {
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

            // An upright face toward its normal, its texture running to the right of a viewer who
            // faces it, as on the kit's walls, and up, both in room-space meters.
            public void AddFace(UndergroundRoomFace face, float scale)
            {
                var right = new Vector2(-face.Normal.y, face.Normal.x);
                var left = Vector2.Dot(face.Start, right) <= Vector2.Dot(face.End, right) ? face.Start : face.End;
                var rightEnd = left == face.Start ? face.End : face.Start;
                var normal = new Vector3(face.Normal.x, 0f, face.Normal.y);
                var first = Vertices.Count;
                foreach (var (point, height) in new[] { (left, face.Bottom), (left, face.Top), (rightEnd, face.Top), (rightEnd, face.Bottom) })
                {
                    Vertices.Add(new Vector3(point.x, height, point.y) - Origin);
                    Normals.Add(normal);
                    Uvs.Add(new Vector2(Vector2.Dot(point, right), height) * scale);
                }

                FaceTriangles.AddRange(new[] { first, first + 1, first + 2, first, first + 2, first + 3 });
            }
        }
    }
}
