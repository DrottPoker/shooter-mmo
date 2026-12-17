using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Worlds;
using UnityEditor;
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

        public static void CheckNewId(WorldManifestDocument manifest, string id)
        {
            CaveMapEdit.FileName(id);
            if (manifest.places.Any(p => string.Equals(UndergroundRoomBuilder.GroupName(p.id),
                UndergroundRoomBuilder.GroupName(id), StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("A place with that name already exists. Choose another room id.");
            }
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

        internal static bool InteriorChanged(string original, string text)
        {
            return original == null || Interior(original) != Interior(text);

            static string Interior(string json)
            {
                var document = JsonUtility.FromJson<UndergroundRoomDocument>(json);
                foreach (var opening in document.openings)
                {
                    opening.surface = null;
                }

                return JsonUtility.ToJson(document);
            }
        }

        public static void Apply(Scene scene, string worldId, string id, string original, string text)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || scene != SceneManager.GetActiveScene()
                || WorldBuilderSpawns.WorldId(scene) != worldId)
            {
                throw new InvalidOperationException("Open the original World in Edit Mode.");
            }

            if (scene.isDirty)
            {
                throw new InvalidOperationException("Save your scene edits before applying a room.");
            }

            var directory = UndergroundRoomBuilder.WorldDirectory(worldId);
            var result = Plan(directory, id, original, text, out var plan);
            var map = plan.Rooms.Single(r => r.PlaceId == id).Map;
            var manifest = JsonUtility.FromJson<WorldManifestDocument>(result.ManifestText);
            var roots = scene.GetRootGameObjects();
            var environment = roots.Single(o => o.name == "Environment").transform;
            if (original == null && environment.Find(UndergroundRoomBuilder.GroupName(id)) != null)
            {
                throw new InvalidOperationException("The generated room name is already in use under Environment.");
            }

            var places = roots.Single(o => o.name == "Gameplay").transform.Find(DevelopmentWorldBuilder.PlacesName)
                .GetComponent<WorldPlacesAuthoring>();
            var current = DevelopmentWorldBuilder.LoadManifest(worldId);
            if (places.PlaceCount != current.places.Length || places.TransitionCount != current.transitions.Length)
            {
                throw new InvalidOperationException("The scene and world.json differ. Rebuild the World first.");
            }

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
                if (previous != null && JsonUtility.ToJson(previous.surface) == JsonUtility.ToJson(opening.surface))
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
            var staging = new GameObject("Room build") { hideFlags = HideFlags.DontSaveInEditor };
            try
            {
                var builder = DevelopmentWorldBuilder.ForRoom(scene, staging, manifest, places, out var addresses);
                var rebuild = InteriorChanged(original, text);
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
                    addresses[index] = UndergroundRoomAssets.ExportRoom(builder, id, original == null);
                    AssetDatabase.SaveAssets();
                }

                WorldCollisionBaker.ReplaceFilesAtomically(writes, () =>
                {
                    if (result.ManifestChanged || entrances.Count > 0)
                    {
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
                });
            }
            finally
            {
                Object.DestroyImmediate(staging);
            }
        }
    }
}
