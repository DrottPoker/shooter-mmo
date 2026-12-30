using System;
using System.Collections.Generic;
using System.IO;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Editor;
using Mmorpg.WorldData.Worlds;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Mmorpg.Client.Editor
{
    // Shared greybox toolkit for the development World builders. A builder keeps the hand-built
    // groups below Environment, replaces the layout, places PlayerSpawn, and writes the places and
    // transitions to Gameplay/Places from the World manifest, so the manifest stays the only
    // source of the spawn, the playable bounds, and the places. The look of every transition
    // end's opening is named by the builder that builds it. Other gameplay and actor content
    // are never changed.
    internal sealed class DevelopmentWorldBuilder
    {
        public const float ChunkSize = 32f;
        public const long CollisionLayerMask = 3L;

        // Movement limits of the shared simulation, so stations sit just inside or outside them.
        public const float StepHeight = 0.35f;
        public const float MaximumSlopeDegrees = 45f;

        // The base of a cut wall that stays, so the room keeps its outline.
        public const float WallBaseHeight = 0.3f;

        private const float RampThickness = 0.6f;
        private const float RampBurialDepth = 0.1f;
        private const float DecalHeight = 0.01f;

        // Label canvases use 4 mm units. A TextMesh Pro line of the UI font is about 1.15 times
        // its font size tall.
        private const float LabelMetersPerUnit = 0.004f;
        private const float LabelLineSpacing = 1.15f;

        // The name of the scene's places object below the Gameplay root.
        public const string PlacesName = "Places";

        // The faces a one-sided box can have: the four horizontal axes.
        private static readonly Vector3[] OneSidedFaces = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };

        // The World's ground below the Environment root, a box or the group of the pieces around
        // a hole, and its thickness below its top at 0.
        public const string GroundName = "Ground";
        public const float GroundThickness = 0.5f;

        // The look of every transition end's opening, which the World's builder names where it
        // builds the opening, at WorldPlacesAuthoring.OpeningIndex.
        private readonly TransitionOpeningKind[] openings;

        // The click area of every transition end's opening, named with its look.
        private readonly Bounds[] openingAreas;
        private readonly UndergroundAtmosphere[] atmospheres;

        private DevelopmentWorldBuilder(
            Scene scene,
            GameObject environment,
            WorldManifestDocument manifest,
            DevelopmentWorldPalette palette)
        {
            Scene = scene;
            Environment = environment.transform;
            Manifest = manifest;
            Palette = palette;
            openings = new TransitionOpeningKind[manifest.transitions.Length * WorldPlaces.TransitionEndCount];
            openingAreas = new Bounds[openings.Length];
            atmospheres = new UndergroundAtmosphere[manifest.places.Length];
        }

        public void SetAtmosphere(string placeId, UndergroundAtmosphere atmosphere)
        {
            atmospheres[Array.FindIndex(Manifest.places, place => place.id == placeId)] = atmosphere;
        }

        public Scene Scene { get; }

        public Transform Environment { get; }

        public WorldManifestDocument Manifest { get; }

        public DevelopmentWorldPalette Palette { get; }

        // Sync preserves the array order and appends new places and transitions. Keep the
        // untouched ends, including custom ones, exactly as they are in the active scene.
        internal static DevelopmentWorldBuilder ForRoom(Scene scene, GameObject staging, WorldManifestDocument manifest,
            WorldPlacesAuthoring current, out string[] addresses)
        {
            var builder = new DevelopmentWorldBuilder(scene, staging, manifest, DevelopmentWorldPalette.ForRoom());
            addresses = new string[manifest.places.Length];
            for (var i = 0; i < current.PlaceCount; i++)
            {
                if (i >= manifest.places.Length || current.Place(i).id != manifest.places[i].id)
                {
                    throw new InvalidOperationException("Rebuild the World to sync its places before editing rooms.");
                }

                builder.atmospheres[i] = current.Atmosphere(i);
                addresses[i] = current.RoomAddress(i);
            }

            for (var i = 0; i < current.TransitionCount; i++)
            {
                if (i >= manifest.transitions.Length || current.Transition(i).id != manifest.transitions[i].id)
                {
                    throw new InvalidOperationException("Rebuild the World to sync its transitions before editing rooms.");
                }

                for (var end = 0; end < WorldPlaces.TransitionEndCount; end++)
                {
                    var index = WorldPlacesAuthoring.OpeningIndex(i, end);
                    builder.openings[index] = current.OpeningKind(i, end);
                    builder.openingAreas[index] = current.OpeningArea(i, end);
                }
            }

            return builder;
        }

        // Syncs the World's underground rooms into its manifest, opens the scene, configures its
        // collision authoring for the World, clears the Environment root, and places
        // PlayerSpawn. Returns null when the user keeps unsaved scene changes.
        public static DevelopmentWorldBuilder Begin(
            string scenePath,
            string worldId,
            float groundSize)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException(
                    "A development World cannot be rebuilt while entering or running Play Mode.");
            }

            // Opening the scene replaces every open scene, so unsaved edits must be saved or
            // explicitly discarded by the user first.
            if (!Application.isBatchMode
                && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return null;
            }

            // The World's underground rooms are written into world.json from their maps first,
            // so the manifest holds what the room builder builds.
            UndergroundRoomSync.SyncWorld(worldId);
            var manifest = LoadManifest(worldId);
            var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            var environment = FindGameObject(scene, "Environment");
            var spawn = FindGameObject(scene, "PlayerSpawn");
            if (environment == null || spawn == null)
            {
                throw new InvalidOperationException(
                    scenePath + " must contain an Environment root and a Gameplay/PlayerSpawn.");
            }

            ConfigureAuthoring(environment, worldId);
            ClearLayout(environment.transform);

            spawn.transform.localPosition = new Vector3(
                manifest.spawn.x,
                manifest.spawn.y,
                manifest.spawn.z);
            spawn.transform.localRotation = Quaternion.Euler(0f, manifest.spawn.yawDegrees, 0f);
            return new DevelopmentWorldBuilder(
                scene,
                environment,
                manifest,
                DevelopmentWorldPalette.Create(worldId, groundSize));
        }

        internal static void ClearLayout(Transform environment)
        {
            for (var index = environment.childCount - 1; index >= 0; index--)
            {
                var child = environment.GetChild(index);
                if (!child.TryGetComponent<WorldBuilderGroup>(out _))
                {
                    UnityEngine.Object.DestroyImmediate(child.gameObject);
                }
            }
        }

        public static WorldManifestDocument LoadManifest(string worldId)
        {
            var path = Path.Combine(
                ContentLayout.WorldDirectory(
                    RepositoryLayout.ContentRoot(RepositoryLayout.FindRoot()),
                    worldId),
                WorldManifestFormat.FileName);
            var manifest = JsonUtility.FromJson<WorldManifestDocument>(File.ReadAllText(path));
            WorldManifestValidator.Validate(manifest);
            if (!string.Equals(manifest.worldId, worldId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(path + " must declare World '" + worldId + "'.");
            }

            return manifest;
        }

        private static void ClearStaticFlags(GameObject owner, StaticEditorFlags flags)
        {
            GameObjectUtility.SetStaticEditorFlags(owner, GameObjectUtility.GetStaticEditorFlags(owner) & ~flags);
        }

        // Names the look and the click area of the opening of the transition end that can be
        // entered and whose volume holds the point on the ground, seen from above; the builder of
        // the opening calls it with a point inside it and a world space box around every piece the
        // player sees as the opening. An arrival-only end has no volume: see NameArrivalOpening.
        public void NameOpening(string transitionId, Vector2 groundPoint, TransitionOpeningKind kind, Bounds area)
        {
            for (var transition = 0; transition < Manifest.transitions.Length; transition++)
            {
                if (!string.Equals(Manifest.transitions[transition].id, transitionId, StringComparison.Ordinal))
                {
                    continue;
                }

                var ends = Manifest.transitions[transition].ends;
                for (var end = 0; end < ends.Length; end++)
                {
                    if (!WorldPlaces.CanBeEntered(ends[end]))
                    {
                        continue;
                    }

                    var volume = ends[end].volume;
                    if (groundPoint.x >= volume.minimumX
                        && groundPoint.x <= volume.maximumX
                        && groundPoint.y >= volume.minimumZ
                        && groundPoint.y <= volume.maximumZ)
                    {
                        var index = WorldPlacesAuthoring.OpeningIndex(transition, end);
                        openings[index] = kind;
                        openingAreas[index] = area;
                        return;
                    }
                }

                throw new InvalidOperationException(
                    "No end of the transition '" + transitionId + "' lies at " + groundPoint + ".");
            }

            throw new InvalidOperationException("World '" + Manifest.worldId + "' has no transition '" + transitionId + "'.");
        }

        // Names the look and the click area of the opening of an arrival-only end, which has no
        // volume to find it by: the opening a character comes out of and cannot go back through,
        // which the world menu only examines. An arrival-only end that no builder names has no
        // opening.
        public void NameArrivalOpening(string transitionId, int endIndex, TransitionOpeningKind kind, Bounds area)
        {
            if (kind == TransitionOpeningKind.None)
            {
                throw new ArgumentOutOfRangeException(nameof(kind), kind, "An opening has a kind.");
            }

            for (var transition = 0; transition < Manifest.transitions.Length; transition++)
            {
                if (!string.Equals(Manifest.transitions[transition].id, transitionId, StringComparison.Ordinal))
                {
                    continue;
                }

                var ends = Manifest.transitions[transition].ends;
                if (endIndex < 0 || endIndex >= ends.Length || WorldPlaces.CanBeEntered(ends[endIndex]))
                {
                    throw new InvalidOperationException(
                        "End " + endIndex + " of the transition '" + transitionId + "' is not arrival only.");
                }

                var index = WorldPlacesAuthoring.OpeningIndex(transition, endIndex);
                openings[index] = kind;
                openingAreas[index] = area;
                return;
            }

            throw new InvalidOperationException("World '" + Manifest.worldId + "' has no transition '" + transitionId + "'.");
        }

        public void Finish(string logTag)
        {
            if (Environment.GetComponentInChildren<WorldBuilderGroup>(true) != null)
            {
                WorldBuilder.Rebuild(Scene);
            }

            MarkStatic(Environment);
            SaveLayout(logTag);
        }

        internal static void MarkStatic(Transform root)
        {
            foreach (var child in root.GetComponentsInChildren<Transform>(true))
            {
                if (child.GetComponentInParent<WorldBuilderGroup>(true) == null)
                {
                    child.gameObject.isStatic = true;
                }
            }

            // Static batching would merge the water surfaces into one mesh that the client
            // cannot read, and the client reads each surface to put wakes on its waves. Water,
            // falling water, and the sea beyond the World are seen through, so they hide nothing
            // behind them and are no occluders either.
            foreach (var body in root.GetComponentsInChildren<WaterBody>(true))
            {
                ClearStaticFlags(body.gameObject, StaticEditorFlags.BatchingStatic | WaterValidation.BakedOccluder);
            }

            foreach (var waterfall in root.GetComponentsInChildren<WaterfallShape>(true))
            {
                ClearStaticFlags(waterfall.gameObject, WaterValidation.BakedOccluder);
            }

            // The ground painting and waterfall sheets have transparent edges. A room's
            // waterfall has no WaterfallShape, only the waterfall material.
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var material = renderer.sharedMaterial;
                if (material != null && material.shader != null &&
                    (material.shader.name == WaterAssets.WaterfallShaderName || material.shader.name == "Mmorpg/Painted Ground"))
                {
                    ClearStaticFlags(renderer.gameObject, WaterValidation.BakedOccluder);
                }
            }

            foreach (var sea in root.GetComponentsInChildren<SeaShape>(true))
            {
                var horizon = sea.transform.Find(WaterBuilder.HorizonName);
                if (horizon != null)
                {
                    ClearStaticFlags(horizon.gameObject, WaterValidation.BakedOccluder);
                }
            }
        }

        private void SaveLayout(string logTag)
        {
            var report =
                "[" + logTag + "] Rebuilt the environment with "
                + Environment.GetComponentsInChildren<BoxCollider>(true).Length
                + " collision boxes, "
                + Environment.GetComponentsInChildren<MeshCollider>(true).Length
                + " collision meshes, "
                + Environment.GetComponentsInChildren<TerrainCollider>(true).Length
                + " terrains, and "
                + Environment.GetComponentsInChildren<WaterBody>(true).Length
                + " water bodies. Actor content was not changed.";
            WritePlaces(UndergroundRoomAssets.Export(this));
            if (!EditorSceneManager.SaveScene(Scene))
            {
                throw new InvalidOperationException(Scene.path + " could not be saved after rebuilding.");
            }

            AssetDatabase.SaveAssets();
            Debug.Log(report);
        }

        // Writes the manifest's places and transitions with the named openings into the scene's
        // places object below the Gameplay root, which the client reads at runtime. A transition
        // end that can be entered and whose opening no builder named fails the rebuild; an
        // arrival-only end may have no opening.
        internal void WritePlaces(string[] roomAddresses)
        {
            var gameplay = FindGameObject(Scene, "Gameplay");
            if (gameplay == null)
            {
                throw new InvalidOperationException(Scene.path + " must contain a Gameplay root.");
            }

            var placesObject = gameplay.transform.Find(PlacesName);
            if (placesObject == null)
            {
                placesObject = new GameObject(PlacesName).transform;
                placesObject.SetParent(gameplay.transform, false);
            }

            var places = placesObject.GetComponent<WorldPlacesAuthoring>();
            if (places == null)
            {
                places = placesObject.gameObject.AddComponent<WorldPlacesAuthoring>();
            }

            FillPlaces(places, roomAddresses);
            if (!places.TryValidate(out var error))
            {
                throw new InvalidOperationException(Scene.path + ": " + error);
            }

            EditorUtility.SetDirty(places);
        }

        internal void FillPlaces(WorldPlacesAuthoring places, string[] roomAddresses)
        {
            places.Configure(
                Manifest.places,
                Manifest.transitions,
                (TransitionOpeningKind[])openings.Clone(),
                (Bounds[])openingAreas.Clone(),
                atmospheres,
                roomAddresses);
        }

        // The ground, a square box of the ground size around the origin, GroundThickness thick
        // with its top at 0, and a one meter thick boundary wall whose inner faces lie on the
        // rectangle of the surface place, the first place of kind surface; the World's bounds
        // also hold the underground area. Where deep sea is the edge of the World, the north wall
        // can start east of the west bound and the west wall end south of the north bound, both
        // out in the deep water. With a hole, such as over a stair that descends below the
        // ground, the ground is four pieces around it instead; see BuildGroundAroundHole.
        public void BuildGroundAndBoundaries(
            float groundSize,
            float wallHeight,
            float northWallStartX = float.NegativeInfinity,
            float westWallEndZ = float.PositiveInfinity,
            Rect? groundHole = null)
        {
            if (groundHole == null)
            {
                Box(Environment, GroundName, new Vector3(0f, -GroundThickness * 0.5f, 0f),
                    new Vector3(groundSize, GroundThickness, groundSize), Palette.Ground);
            }
            else
            {
                BuildGroundAroundHole(groundSize, groundHole.Value);
            }

            var boundaries = Group(Environment, "Boundaries");
            var bounds = SurfaceBounds(Manifest);
            var width = bounds.maximumX - bounds.minimumX + 2f;
            var depth = bounds.maximumZ - bounds.minimumZ + 2f;
            var centerX = (bounds.minimumX + bounds.maximumX) * 0.5f;
            var centerZ = (bounds.minimumZ + bounds.maximumZ) * 0.5f;
            var northStart = Mathf.Max(bounds.minimumX - 1f, northWallStartX);
            var northEnd = bounds.maximumX + 1f;
            var westStart = bounds.minimumZ - 1f;
            var westEnd = Mathf.Min(bounds.maximumZ + 1f, westWallEndZ);
            Box(boundaries, "NorthWall", new Vector3((northStart + northEnd) * 0.5f, wallHeight * 0.5f, bounds.maximumZ + 0.5f),
                new Vector3(northEnd - northStart, wallHeight, 1f), Palette.Boundary);
            Box(boundaries, "SouthWall", new Vector3(centerX, wallHeight * 0.5f, bounds.minimumZ - 0.5f),
                new Vector3(width, wallHeight, 1f), Palette.Boundary);
            Box(boundaries, "EastWall", new Vector3(bounds.maximumX + 0.5f, wallHeight * 0.5f, centerZ),
                new Vector3(1f, wallHeight, depth), Palette.Boundary);
            Box(boundaries, "WestWall", new Vector3(bounds.minimumX - 0.5f, wallHeight * 0.5f, (westStart + westEnd) * 0.5f),
                new Vector3(1f, wallHeight, westEnd - westStart), Palette.Boundary);
        }

        // The ground around a hole: a group named Ground with four boxes, west and east of the
        // hole over the whole depth and south and north of it between them, which together cover
        // exactly what the one box covers. Each piece draws its own copy of the cube whose top face
        // has the UVs that the one box's top face has at the same world position, so the meter
        // grid of the ground's material runs on unbroken across the seams. The copies are stored
        // in the scene, not as assets. Each piece keeps the BoxCollider of its size, which the
        // collision bake reads.
        private void BuildGroundAroundHole(float groundSize, Rect hole)
        {
            var half = groundSize * 0.5f;
            if (hole.xMin <= -half || hole.xMax >= half || hole.yMin <= -half || hole.yMax >= half
                || hole.width <= 0f || hole.height <= 0f)
            {
                throw new InvalidOperationException("The hole in the ground must lie inside it.");
            }

            var ground = Group(Environment, GroundName);
            GroundPiece(ground, GroundName + "West", Rect.MinMaxRect(-half, -half, hole.xMin, half), groundSize);
            GroundPiece(ground, GroundName + "East", Rect.MinMaxRect(hole.xMax, -half, half, half), groundSize);
            GroundPiece(ground, GroundName + "South", Rect.MinMaxRect(hole.xMin, -half, hole.xMax, hole.yMin), groundSize);
            GroundPiece(ground, GroundName + "North", Rect.MinMaxRect(hole.xMin, hole.yMax, hole.xMax, half), groundSize);
        }

        private void GroundPiece(Transform ground, string name, Rect piece, float groundSize)
        {
            var box = Box(ground, name, new Vector3(piece.center.x, -GroundThickness * 0.5f, piece.center.y),
                new Vector3(piece.width, GroundThickness, piece.height), Palette.Ground);
            var filter = box.GetComponent<MeshFilter>();
            var cube = filter.sharedMesh;
            var mesh = UnityEngine.Object.Instantiate(cube);
            mesh.name = name;
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            var uvs = mesh.uv;
            for (var index = 0; index < vertices.Length; index++)
            {
                if (normals[index].y > 0.5f)
                {
                    var worldX = piece.center.x + (vertices[index].x * piece.width);
                    var worldZ = piece.center.y + (vertices[index].z * piece.height);
                    uvs[index] = CubeTopUv(cube, new Vector2(worldX / groundSize, worldZ / groundSize));
                }
            }

            mesh.uv = uvs;
            filter.sharedMesh = mesh;
        }

        // The UV of a cube mesh's top face at a point of the face in the cube's local X and Z,
        // each from -0.5 to 0.5, interpolated between the face's four corners, so it holds
        // whichever way the cube's UVs run.
        public static Vector2 CubeTopUv(Mesh cube, Vector2 local)
        {
            var corners = new Vector2[4];
            var found = 0;
            var vertices = cube.vertices;
            var normals = cube.normals;
            var uvs = cube.uv;
            for (var index = 0; index < vertices.Length; index++)
            {
                if (normals[index].y > 0.5f)
                {
                    var corner = (vertices[index].x > 0f ? 1 : 0) + (vertices[index].z > 0f ? 2 : 0);
                    corners[corner] = uvs[index];
                    found |= 1 << corner;
                }
            }

            if (found != 0b1111)
            {
                throw new InvalidOperationException(cube.name + " has no top face with four corners.");
            }

            var s = local.x + 0.5f;
            var t = local.y + 0.5f;
            return Vector2.Lerp(Vector2.Lerp(corners[0], corners[1], s), Vector2.Lerp(corners[2], corners[3], s), t);
        }

        // The rectangle of the World's first surface place, which the boundary walls enclose.
        public static WorldBoundsDocument SurfaceBounds(WorldManifestDocument manifest)
        {
            foreach (var place in manifest.places)
            {
                if (string.Equals(place.kind, WorldPlaceKinds.Surface, StringComparison.Ordinal))
                {
                    return place.bounds;
                }
            }

            throw new InvalidOperationException("World '" + manifest.worldId + "' has no surface place.");
        }

        // A box in the palette's unlit black that casts and receives no shadow, such as the void
        // around an underground room.
        public GameObject VoidBox(Transform parent, string name, Vector3 center, Vector3 size, bool collidable = false)
        {
            return CastNoShadows(Box(parent, name, center, size, Palette.Void, collidable));
        }

        // A collidable box that draws nothing, such as the dark that closes a stair's top behind
        // an underground room, which the void around the room hides anyway. Its BoxCollider bakes
        // as a box's does, and its OneSidedWall names the face, one of the four horizontal axes,
        // from whose side alone a pointer ray stops on it.
        public static GameObject UndrawnOneSidedBox(Transform parent, string name, Vector3 center, Vector3 size, Vector3 face)
        {
            if (Array.FindIndex(OneSidedFaces, candidate => Vector3.Dot(candidate, face) > 0.999f) < 0)
            {
                throw new ArgumentException("A one-sided box has one of the four horizontal faces, not " + face + ".");
            }

            var box = new GameObject(name)
            {
                isStatic = true
            };
            box.transform.SetParent(parent, false);
            box.transform.localPosition = center;
            box.transform.localScale = size;
            box.AddComponent<BoxCollider>();
            box.AddComponent<OneSidedWall>().Configure(face);
            return box;
        }

        // Marks a small single thing, such as a tree, a sign, a crate, a boulder, a pillar, or a
        // cover block, so the orbit camera passes every collider of it instead of stopping in
        // front of it. Pass the thing's own root object. World barriers, such as the ground,
        // walls, buildings, big rock, stairs, platforms, and bridges, stay unmarked.
        public static GameObject CameraPasses(GameObject thing)
        {
            if (thing.GetComponent<CameraPassable>() == null)
            {
                thing.AddComponent<CameraPassable>();
            }

            return thing;
        }

        public static GameObject CastNoShadows(GameObject box)
        {
            var renderer = box.GetComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return box;
        }

        public Transform Group(Transform parent, string name, Vector3 position = default, float yaw = 0f)
        {
            var group = new GameObject(name)
            {
                isStatic = true
            };
            group.transform.SetParent(parent, false);
            group.transform.localPosition = position;
            group.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return group.transform;
        }

        // A box from a cube primitive. Collidable boxes bake into the authoritative collision.
        public GameObject Box(
            Transform parent,
            string name,
            Vector3 center,
            Vector3 size,
            Material material,
            bool collidable = true,
            float yaw = 0f)
        {
            return Box(parent, name, center, size, material, collidable, Quaternion.Euler(0f, yaw, 0f));
        }

        public GameObject Box(
            Transform parent,
            string name,
            Vector3 center,
            Vector3 size,
            Material material,
            bool collidable,
            Quaternion rotation)
        {
            return CreateBox(parent, name, center, size, material, collidable, rotation);
        }

        // One straight outer wall of a storey of a building that opens, as CutawayPartition
        // makes it. The storey must lie at the origin of the building, so the returned outer
        // face, through the middle of the wall's outer side with the caller's outward normal, is
        // in the building's local space.
        public static BuildingCutawayWall OuterCutawayWall(
            Transform storey,
            string name,
            Vector2 from,
            Vector2 to,
            float bottom,
            float top,
            float thickness,
            Material material,
            Vector3 outwardNormal,
            params CutawayDoorway[] doorways)
        {
            var center = BuildCutawayWall(storey, name, from, to, bottom, top, thickness, material, doorways, out var upper);
            return new BuildingCutawayWall(upper, center + (outwardNormal * (thickness * 0.5f)), outwardNormal);
        }

        // One straight partition between two rooms of a storey of a building that opens, along
        // local X or Z from one end of its center line to the other, from bottom to top, with
        // doorways open from the bottom up to their height. Below a group of the wall's name,
        // the base boxes up to WallBaseHeight stay, and a group named Upper holds the wall above
        // them and the lintels above the doorways, which the cut hides. Every box collides.
        public static BuildingCutawayWall CutawayPartition(
            Transform storey,
            string name,
            Vector2 from,
            Vector2 to,
            float bottom,
            float top,
            float thickness,
            Material material,
            params CutawayDoorway[] doorways)
        {
            BuildCutawayWall(storey, name, from, to, bottom, top, thickness, material, doorways, out var upper);
            return new BuildingCutawayWall(upper);
        }

        // Makes the group a building that opens above the character's storey, as Building
        // Authoring in docs/DEVELOPMENT_WORLDS.md describes. The outline and the storeys are in
        // the group's local space, the storeys from the ground up with the roof last; every
        // storey takes the outline's rectangle in XZ as its footprint.
        public static BuildingCutaway OpenBuilding(
            Transform building,
            Bounds outline,
            params CutawayStorey[] storeysFromTheGroundUp)
        {
            var min = outline.min;
            var max = outline.max;
            var storeys = new BuildingCutawayStorey[storeysFromTheGroundUp.Length];
            for (var index = 0; index < storeys.Length; index++)
            {
                var storey = storeysFromTheGroundUp[index];
                var footprint = new[]
                {
                    new Vector2(min.x, min.z), new Vector2(max.x, min.z), new Vector2(max.x, max.z),
                    new Vector2(min.x, min.z), new Vector2(max.x, max.z), new Vector2(min.x, max.z)
                };
                storeys[index] = new BuildingCutawayStorey(storey.Root, storey.FloorHeight, footprint, storey.Walls);
            }

            var cutaway = building.gameObject.AddComponent<BuildingCutaway>();
            cutaway.Configure(storeys);
            if (!cutaway.TryValidate(out var error))
            {
                throw new InvalidOperationException("Building " + building.name + " does not open: " + error);
            }

            return cutaway;
        }

        // Builds the wall's boxes and returns the middle of its center line at its bottom.
        private static Vector3 BuildCutawayWall(
            Transform storey,
            string name,
            Vector2 from,
            Vector2 to,
            float bottom,
            float top,
            float thickness,
            Material material,
            CutawayDoorway[] doorways,
            out Transform upperGroup)
        {
            var alongX = Mathf.Approximately(from.y, to.y);
            if (alongX == Mathf.Approximately(from.x, to.x))
            {
                throw new ArgumentException("Wall " + name + " must run along X or Z and have a length.");
            }

            if (top - bottom <= WallBaseHeight)
            {
                throw new ArgumentException("Wall " + name + " must be higher than its base.");
            }

            var start = alongX ? Mathf.Min(from.x, to.x) : Mathf.Min(from.y, to.y);
            var end = alongX ? Mathf.Max(from.x, to.x) : Mathf.Max(from.y, to.y);
            var line = alongX ? from.y : from.x;
            var sorted = (CutawayDoorway[])(doorways ?? Array.Empty<CutawayDoorway>()).Clone();
            Array.Sort(sorted, (left, right) => left.From.CompareTo(right.From));

            var wall = CreateGroup(storey, name);
            var upper = CreateGroup(wall, "Upper");
            var baseTop = bottom + WallBaseHeight;
            var segment = 0;
            var lintel = 0;
            var cursor = start;
            foreach (var doorway in sorted)
            {
                if (doorway.From < cursor || doorway.To > end || doorway.To <= doorway.From)
                {
                    throw new ArgumentException("A doorway of wall " + name + " must lie inside the wall and apart from the others.");
                }

                if (doorway.From > cursor)
                {
                    segment++;
                    WallSegment(wall, upper, segment, alongX, line, cursor, doorway.From, bottom, baseTop, top, thickness, material);
                }

                var doorTop = bottom + doorway.Height;
                if (doorTop < top)
                {
                    lintel++;
                    WallBox(upper, "Lintel" + lintel.ToString("00"), alongX, line, doorway.From, doorway.To, doorTop, top, thickness, material);
                }

                cursor = doorway.To;
            }

            if (end > cursor)
            {
                segment++;
                WallSegment(wall, upper, segment, alongX, line, cursor, end, bottom, baseTop, top, thickness, material);
            }

            upperGroup = upper;
            var middle = (start + end) * 0.5f;
            return alongX ? new Vector3(middle, bottom, line) : new Vector3(line, bottom, middle);
        }

        private static void WallSegment(
            Transform wall,
            Transform upper,
            int segment,
            bool alongX,
            float line,
            float start,
            float end,
            float bottom,
            float baseTop,
            float top,
            float thickness,
            Material material)
        {
            var suffix = segment.ToString("00");
            WallBox(wall, "Base" + suffix, alongX, line, start, end, bottom, baseTop, thickness, material);
            WallBox(upper, "Wall" + suffix, alongX, line, start, end, baseTop, top, thickness, material);
        }

        private static void WallBox(
            Transform parent,
            string name,
            bool alongX,
            float line,
            float start,
            float end,
            float bottom,
            float top,
            float thickness,
            Material material)
        {
            var middle = (start + end) * 0.5f;
            var height = top - bottom;
            var center = alongX
                ? new Vector3(middle, bottom + (height * 0.5f), line)
                : new Vector3(line, bottom + (height * 0.5f), middle);
            var size = alongX
                ? new Vector3(end - start, height, thickness)
                : new Vector3(thickness, height, end - start);
            CreateBox(parent, name, center, size, material, true, Quaternion.identity);
        }

        private static Transform CreateGroup(Transform parent, string name)
        {
            var group = new GameObject(name)
            {
                isStatic = true
            };
            group.transform.SetParent(parent, false);
            return group.transform;
        }

        private static GameObject CreateBox(
            Transform parent,
            string name,
            Vector3 center,
            Vector3 size,
            Material material,
            bool collidable,
            Quaternion rotation)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name;
            box.isStatic = true;
            box.transform.SetParent(parent, false);
            box.transform.localPosition = center;
            box.transform.localRotation = rotation;
            box.transform.localScale = size;
            box.GetComponent<MeshRenderer>().sharedMaterial = material;
            if (!collidable)
            {
                UnityEngine.Object.DestroyImmediate(box.GetComponent<BoxCollider>());
            }

            return box;
        }

        // A flat visual-only surface, such as a path or a plaza, lifted by layer so
        // overlapping decals never flicker.
        public GameObject Decal(
            Transform parent,
            string name,
            Vector2 center,
            Vector2 size,
            Material material,
            int layer = 0,
            float yaw = 0f)
        {
            var thickness = 0.02f;
            return Box(
                parent,
                name,
                new Vector3(center.x, (DecalHeight * (layer + 1)) - (thickness * 0.5f), center.y),
                new Vector3(size.x, thickness, size.y),
                material,
                false,
                yaw);
        }

        // A decal laid around a hole in the ground, such as the town's square around a stair that
        // descends below it: a group of its name with four decals, west and east of the hole
        // over the decal's whole depth and south and north of it between them.
        public Transform DecalAroundHole(
            Transform parent,
            string name,
            Vector2 center,
            Vector2 size,
            Material material,
            Rect hole,
            int layer = 0)
        {
            var area = new Rect(center - (size * 0.5f), size);
            if (hole.xMin <= area.xMin || hole.xMax >= area.xMax || hole.yMin <= area.yMin || hole.yMax >= area.yMax)
            {
                throw new InvalidOperationException("The hole of the decal " + name + " must lie inside it.");
            }

            var group = Group(parent, name);
            DecalPiece(group, name + "West", Rect.MinMaxRect(area.xMin, area.yMin, hole.xMin, area.yMax), material, layer);
            DecalPiece(group, name + "East", Rect.MinMaxRect(hole.xMax, area.yMin, area.xMax, area.yMax), material, layer);
            DecalPiece(group, name + "South", Rect.MinMaxRect(hole.xMin, area.yMin, hole.xMax, hole.yMin), material, layer);
            DecalPiece(group, name + "North", Rect.MinMaxRect(hole.xMin, hole.yMax, hole.xMax, area.yMax), material, layer);
            return group;
        }

        private void DecalPiece(Transform group, string name, Rect piece, Material material, int layer)
        {
            Decal(group, name, piece.center, piece.size, material, layer);
        }

        // A box whose top is a walkable slope rising along local +Z. Its top surface starts
        // just below the ground and ends exactly at the top edge of the face it leads onto.
        public GameObject Ramp(
            Transform parent,
            string name,
            float centerX,
            float width,
            float topFaceZ,
            float topHeight,
            float slopeDegrees,
            Material material)
        {
            var slope = slopeDegrees * Mathf.Deg2Rad;
            var rise = topHeight + RampBurialDepth;
            var surfaceCenter = new Vector3(
                centerX,
                topHeight - (rise * 0.5f),
                topFaceZ - (rise * 0.5f / Mathf.Tan(slope)));
            var surfaceNormal = new Vector3(0f, Mathf.Cos(slope), -Mathf.Sin(slope));
            return Box(
                parent,
                name,
                surfaceCenter - (surfaceNormal * (RampThickness * 0.5f)),
                new Vector3(width, RampThickness, rise / Mathf.Sin(slope)),
                material,
                true,
                Quaternion.Euler(-slopeDegrees, 0f, 0f));
        }

        // Solid steps rising along local +Z from startZ, each a full-height block.
        public void Stairs(
            Transform parent,
            string name,
            float centerX,
            float width,
            float startZ,
            int stepCount,
            float rise,
            float tread,
            Material material)
        {
            for (var index = 0; index < stepCount; index++)
            {
                var top = rise * (index + 1);
                Box(
                    parent,
                    name + (index + 1).ToString("00"),
                    new Vector3(centerX, top * 0.5f, startZ + (tread * (index + 0.5f))),
                    new Vector3(width, top, tread),
                    material);
            }
        }

        // A two-sided board between two posts, so no post hides the text. The posts collide;
        // the board hangs above the character height and is visual only. The camera passes it.
        public void Sign(Transform parent, string name, Vector3 position, float yaw, string text)
        {
            var sign = Group(parent, name, position, yaw);
            CameraPasses(sign.gameObject);
            Box(sign, "WestPost", new Vector3(-1.72f, 1.6f, 0f), new Vector3(0.2f, 3.2f, 0.2f), Palette.SignPost);
            Box(sign, "EastPost", new Vector3(1.72f, 1.6f, 0f), new Vector3(0.2f, 3.2f, 0.2f), Palette.SignPost);
            Box(sign, "Board", new Vector3(0f, 2.75f, 0f), new Vector3(3.2f, 0.9f, 0.12f), Palette.SignBoard, false);
            Label(sign, "FrontText", new Vector3(0f, 2.75f, -0.07f), Quaternion.identity,
                new Vector2(3.1f, 0.85f), text, 0.22f, Color.white);
            Label(sign, "BackText", new Vector3(0f, 2.75f, 0.07f), Quaternion.Euler(0f, 180f, 0f),
                new Vector2(3.1f, 0.85f), text, 0.22f, Color.white);
        }

        // Text painted flat on the ground, readable when facing local +Z.
        public void FloorLabel(Transform parent, string name, Vector2 position, float yaw, string text, float lineHeight = 0.5f)
        {
            Label(
                parent,
                name,
                new Vector3(position.x, DecalHeight * 4f, position.y),
                Quaternion.Euler(90f, yaw, 0f),
                new Vector2(lineHeight * 16f, lineHeight * 3f),
                text,
                lineHeight,
                new Color(0.95f, 0.95f, 0.9f));
        }

        // A world-space canvas with one TextMesh Pro text in the UI font, sharp at any distance.
        // World-space UI is depth tested, so labels hide behind walls, and it has no raycaster,
        // so it never takes pointer input.
        private static void Label(
            Transform parent,
            string name,
            Vector3 position,
            Quaternion rotation,
            Vector2 size,
            string text,
            float lineHeight,
            Color color)
        {
            var label = new GameObject(name, typeof(RectTransform))
            {
                isStatic = true
            };
            var rect = (RectTransform)label.transform;
            rect.SetParent(parent, false);
            rect.localPosition = position;
            rect.localRotation = rotation;
            rect.localScale = Vector3.one * LabelMetersPerUnit;
            rect.sizeDelta = size / LabelMetersPerUnit;
            var canvas = label.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;

            var textObject = new GameObject("Text", typeof(RectTransform))
            {
                isStatic = true
            };
            var textRect = (RectTransform)textObject.transform;
            textRect.SetParent(rect, false);
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.sizeDelta = Vector2.zero;
            var uiText = textObject.AddComponent<TextMeshProUGUI>();
            uiText.font = TMP_Settings.defaultFontAsset;
            uiText.fontSize = lineHeight / LabelMetersPerUnit / LabelLineSpacing;
            uiText.alignment = TextAlignmentOptions.Center;
            uiText.textWrappingMode = TextWrappingModes.NoWrap;
            uiText.overflowMode = TextOverflowModes.Overflow;
            uiText.richText = false;
            uiText.color = color;
            uiText.raycastTarget = false;
            uiText.text = text;
        }
        private static void ConfigureAuthoring(GameObject environment, string worldId)
        {
            var authoring = environment.GetComponent<WorldCollisionAuthoring>();
            if (authoring == null)
            {
                authoring = environment.AddComponent<WorldCollisionAuthoring>();
            }

            var serializedAuthoring = new SerializedObject(authoring);
            serializedAuthoring.FindProperty("worldId").stringValue = worldId;
            serializedAuthoring.FindProperty("chunkSize").floatValue = ChunkSize;
            serializedAuthoring.FindProperty("collisionRoot").objectReferenceValue = environment.transform;
            serializedAuthoring.FindProperty("layerMask").longValue = CollisionLayerMask;
            serializedAuthoring.ApplyModifiedPropertiesWithoutUndo();
        }

        private static GameObject FindGameObject(Scene scene, string objectName)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var transform in root.GetComponentsInChildren<Transform>(true))
                {
                    if (string.Equals(transform.name, objectName, StringComparison.Ordinal))
                    {
                        return transform.gameObject;
                    }
                }
            }

            return null;
        }
    }

    // A storey of a block building for OpenBuilding, which gives it the building's outline as
    // its footprint: its root, the height of its floor or of the roof's underside, and its walls.
    internal readonly struct CutawayStorey
    {
        public CutawayStorey(Transform root, float floorHeight, params BuildingCutawayWall[] walls)
        {
            Root = root;
            FloorHeight = floorHeight;
            Walls = walls ?? Array.Empty<BuildingCutawayWall>();
        }

        public Transform Root { get; }

        public float FloorHeight { get; }

        public BuildingCutawayWall[] Walls { get; }
    }

    // A doorway of a cut wall, from and to along the wall's axis in the building's local space,
    // open from the wall's bottom up to its height.
    internal readonly struct CutawayDoorway
    {
        public CutawayDoorway(float from, float to, float height)
        {
            From = from;
            To = to;
            Height = height;
        }

        public float From { get; }

        public float To { get; }

        public float Height { get; }
    }
}
