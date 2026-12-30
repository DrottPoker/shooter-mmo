using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Worlds;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Editor
{
    // Stage a single room under a temporary root. Never run Begin, clear the surface or
    // export the other rooms when applying a brush edit.
    internal static class CaveRoomBuild
    {
        public static string MapPath(string worldId, string id)
        {
            return Path.Combine(UndergroundRoomBuilder.MapDirectory(worldId), CaveMapEdit.FileName(id));
        }

        public static Transform Environment(Scene scene)
        {
            return scene.GetRootGameObjects().Single(o => o.name == "Environment").transform;
        }

        // What the World's rooms and entrances are called below Environment. Ids that differ only
        // in their hyphens share a name.
        public static HashSet<string> SceneNames(WorldManifestDocument manifest)
        {
            return new HashSet<string>(manifest.places.Select(p => UndergroundRoomBuilder.GroupName(p.id))
                .Concat(manifest.transitions.Select(t => UndergroundRoomEntrance.GroupName(t.id))), StringComparer.OrdinalIgnoreCase);
        }

        public static bool IsTaken(WorldManifestDocument manifest, string id)
        {
            return SceneNames(manifest).Contains(UndergroundRoomBuilder.GroupName(id));
        }

        public static void CheckNewId(WorldManifestDocument manifest, string id)
        {
            CaveMapEdit.FileName(id);
            if (IsTaken(manifest, id))
            {
                throw new InvalidOperationException("A place with that name already exists. Choose another room id.");
            }
        }

        public static void CheckSceneName(Transform environment, string id)
        {
            var name = UndergroundRoomBuilder.GroupName(id);
            if (environment.Find(name) != null)
            {
                throw new InvalidOperationException("The scene already has " + name + " under Environment. Choose another room id.");
            }
        }

        // Whether the room's prefab was built from the interior of this map.
        public static bool IsBuilt(Scene scene, string id, string text)
        {
            return UndergroundRoomAssets.BuiltStamp(scene.name, id) == UndergroundRoomAssets.InteriorStamp(text);
        }

        internal static UndergroundRoomSyncResult Plan(string directory, string id, string original, string text,
            out UndergroundRoomWorldPlan plan)
        {
            var path = Path.Combine(UndergroundRoomMap.Directory(directory), CaveMapEdit.FileName(id));
            if ((File.Exists(path) ? File.ReadAllText(path) : null) != original)
            {
                throw new InvalidOperationException(id + " changed on disk. Reload the map before applying changes.");
            }

            var map = UndergroundRoomMap.Parse(path, text);
            if (map.Kit != "Cave")
            {
                throw new InvalidOperationException("Choose a Cave map.");
            }

            var maps = UndergroundRoomSync.LoadMaps(directory);
            var baseline = UndergroundRoomSync.Compute(directory, maps, out _);
            if (baseline.ManifestChanged)
            {
                throw new InvalidOperationException("Other room maps and world.json differ. Sync and rebuild the World first.");
            }

            if (original == null)
            {
                CheckNewId(JsonUtility.FromJson<WorldManifestDocument>(baseline.ManifestText), id);
            }

            var updated = maps.Where(m => m.PlaceId != id).Append(map).ToArray();
            var result = UndergroundRoomSync.Compute(directory, updated, out plan,
                original == null ? map.Origin.y + map.Size.y : (float?)null);
            if (result.Removals.Count != 0)
            {
                throw new InvalidOperationException("This edit would remove a place or transition. Reload the map.");
            }

            return result;
        }

        // The scene must hold what world.json says of every other room, because the scene's places
        // are written as a whole: a room that was synced and never built would look finished.
        internal static void CheckScene(WorldPlacesAuthoring places, WorldManifestDocument current, string id)
        {
            var same = places.PlaceCount == current.places.Length && places.TransitionCount == current.transitions.Length;
            for (var index = 0; same && index < current.places.Length; index++)
            {
                var place = current.places[index];
                same = places.Place(index).id == place.id && (place.id == id || Same(places.Place(index), place));
            }

            for (var index = 0; same && index < current.transitions.Length; index++)
            {
                var transition = current.transitions[index];
                same = places.Transition(index).id == transition.id
                    && (transition.ends.Any(end => end.placeId == id) || Same(places.Transition(index), transition));
            }

            if (!same)
            {
                throw new InvalidOperationException("The scene and world.json differ. Rebuild the World first.");
            }
        }

        private static bool Same(object first, object second)
        {
            return JsonUtility.ToJson(first) == JsonUtility.ToJson(second);
        }

        // Builds and saves what the text changes, and what changed in the map outside the tool
        // since the room was built. Returns whether there was anything to do. A failure leaves
        // every file and the scene as they were.
        public static bool Apply(Scene scene, string worldId, string id, string original, string text)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene != SceneManager.GetActiveScene()
                || WorldBuilderSpawns.WorldId(scene) != worldId)
            {
                throw new InvalidOperationException("Open the original World in Edit Mode.");
            }

            var directory = UndergroundRoomBuilder.WorldDirectory(worldId);
            var result = Plan(directory, id, original, text, out var plan);
            var map = plan.Rooms.Single(r => r.PlaceId == id).Map;
            var manifest = JsonUtility.FromJson<WorldManifestDocument>(result.ManifestText);
            var roots = scene.GetRootGameObjects();
            var environment = Environment(scene);
            if (original == null)
            {
                CheckSceneName(environment, id);
            }

            var places = roots.Single(o => o.name == "Gameplay").transform.Find(DevelopmentWorldBuilder.PlacesName)
                .GetComponent<WorldPlacesAuthoring>();
            var current = DevelopmentWorldBuilder.LoadManifest(worldId);
            CheckScene(places, current, id);

            var old = original == null ? null : UndergroundRoomMap.Parse(map.FilePath, original);
            var entrances = new Dictionary<string, UndergroundRoomPlannedEnd>();
            foreach (var opening in map.Openings)
            {
                var surface = plan.Transition(opening.transition).Ends.FirstOrDefault(e => e.Entrance != null);
                if (surface == null)
                {
                    continue;
                }

                var previous = old?.Openings.FirstOrDefault(o => o.transition == opening.transition);
                var index = places.TransitionIndex(opening.transition);
                if (previous != null && Same(previous.surface, opening.surface)
                    && index >= 0 && Same(places.Transition(index), current.transitions[index]))
                {
                    continue;
                }

                var name = UndergroundRoomEntrance.GroupName(opening.transition);
                var existing = environment.Find(name);
                if ((existing != null) != (previous != null) || (existing != null && existing.GetComponent<WorldBuilderGroup>() != null))
                {
                    throw new InvalidOperationException("Unexpected scene object for " + name + ". Check the surface or rebuild the World.");
                }

                entrances.Add(opening.transition, surface);
            }

            var rebuild = original == null || !IsBuilt(scene, id, text);
            var place = Array.FindIndex(current.places, p => p.id == id);
            if (text == original && !rebuild && entrances.Count == 0 && Same(places.Place(place), current.places[place]))
            {
                return false;
            }

            if (scene.isDirty)
            {
                throw new InvalidOperationException("Save your scene edits before applying a room.");
            }

            var writes = new List<KeyValuePair<string, byte[]>>();
            void Write(string path, string value) => writes.Add(new KeyValuePair<string, byte[]>(path, Encoding.UTF8.GetBytes(value)));
            if (text != original)
            {
                Write(map.FilePath, text);
            }

            if (result.RoomListChanged)
            {
                Write(result.RoomListPath, result.RoomListText);
            }

            if (result.ManifestChanged)
            {
                Write(result.ManifestPath, result.ManifestText);
            }

            Directory.CreateDirectory(UndergroundRoomMap.Directory(directory));
            var backup = rebuild ? RoomFilesBackup.Take(scene.name, id) : null;
            var staging = new GameObject("Room build") { hideFlags = HideFlags.DontSaveInEditor };
            var sceneChanged = false;
            var saved = false;
            try
            {
                var builder = DevelopmentWorldBuilder.ForRoom(scene, staging, manifest, places, out var addresses);
                if (rebuild)
                {
                    var meshes = "Assets/Art/Terrain/" + scene.name;
                    UndergroundRoomAssets.EnsureFolder(meshes);
                    UndergroundRoomBuilder.Build(builder, map, meshes, new CaveRelief());
                    builder.SetAtmosphere(id, map.Atmosphere);
                }

                foreach (var entry in entrances)
                {
                    UndergroundRoomBuilder.BuildEntrance(builder, entry.Key, entry.Value);
                }

                DevelopmentWorldBuilder.MarkStatic(staging.transform);
                if (rebuild)
                {
                    var index = Array.FindIndex(manifest.places, p => p.id == id);
                    addresses[index] = UndergroundRoomAssets.ExportRoom(builder, id, text);
                    AssetDatabase.SaveAssets();
                }

                var built = staging.AddComponent<WorldPlacesAuthoring>();
                builder.FillPlaces(built, addresses);

                WorldCollisionBaker.ReplaceFilesAtomically(writes, () =>
                {
                    if (entrances.Count > 0 || !Same(built, places))
                    {
                        sceneChanged = true;
                        builder.WritePlaces(addresses);
                        foreach (var transition in entrances.Keys)
                        {
                            var name = UndergroundRoomEntrance.GroupName(transition);
                            var group = staging.transform.Find(name);
                            var prior = environment.Find(name);
                            if (prior != null)
                            {
                                var sibling = prior.GetSiblingIndex();
                                Object.DestroyImmediate(prior.gameObject);
                                group.SetParent(environment, false);
                                group.SetSiblingIndex(sibling);
                            }
                            else
                            {
                                group.SetParent(environment, false);
                            }
                        }

                        if (!EditorSceneManager.SaveScene(scene))
                        {
                            throw new IOException("Unable to save " + scene.path);
                        }
                    }

                    saved = true;
                });
            }
            catch (Exception failure) when (!saved)
            {
                try
                {
                    backup?.Restore();
                    if (sceneChanged)
                    {
                        Reload(scene);
                    }
                }
                catch (Exception problem)
                {
                    throw new InvalidOperationException(failure.Message + System.Environment.NewLine
                        + "The files of the room could not be put back, so restore them with Git: " + problem.Message, failure);
                }

                throw;
            }
            finally
            {
                if (staging != null)
                {
                    Object.DestroyImmediate(staging);
                }
            }

            if (rebuild)
            {
                SyncBundles();
            }

            return true;
        }

        // The scene had no unsaved edits, so its file is what it was before.
        internal static void Reload(Scene scene)
        {
            var path = scene.path;
            if (SceneManager.sceneCount == 1)
            {
                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                return;
            }

            EditorSceneManager.CloseScene(scene, true);
            SceneManager.SetActiveScene(EditorSceneManager.OpenScene(path, OpenSceneMode.Additive));
        }

        // The room is saved by now, and the entries follow from the prefabs, so the menu command
        // can write them again.
        private static void SyncBundles()
        {
            try
            {
                var settings = AddressableAssetSettingsDefaultObject.Settings;
                UndergroundRoomAssets.SyncEntries(settings);
                ClientBundleDependencies.Apply(settings);
                AssetDatabase.SaveAssets();
            }
            catch (Exception exception)
            {
                Debug.LogError("The room is saved, but not its Addressables entries. Run "
                    + ClientAddressablesLayout.ApplyMenuPath + ". " + exception);
            }
        }
    }
}
