using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Worlds;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Editor
{
    // One explicit entry per prefab. A single addressable folder would put every room in one bundle.
    internal static class UndergroundRoomAssets
    {
        private const string Root = "Assets/Prefabs/UndergroundRooms";

        public static string[] Export(DevelopmentWorldBuilder builder)
        {
            var places = builder.Manifest.places;
            var addresses = new string[places.Length];
            var directory = Root + "/" + builder.Scene.name;
            for (var index = 0; index < places.Length; index++)
            {
                if (places[index].kind != WorldPlaceKinds.Underground)
                {
                    continue;
                }

                addresses[index] = ExportRoom(builder, places[index].id);
            }

            if (AssetDatabase.IsValidFolder(directory))
            {
                var wanted = new HashSet<string>(addresses, StringComparer.Ordinal);
                foreach (var path in Prefabs(directory).ToArray())
                {
                    if (!wanted.Contains(Address(path)) && !AssetDatabase.DeleteAsset(path))
                    {
                        throw new InvalidOperationException("Could not remove obsolete room " + path);
                    }
                }

                SyncEntries(AddressableAssetSettingsDefaultObject.Settings);
            }

            return addresses;
        }

        internal static string ExportRoom(DevelopmentWorldBuilder builder, string placeId, bool register = false)
        {
            EnsureFolder(Root);
            var directory = Root + "/" + builder.Scene.name;
            EnsureFolder(directory);
            var name = UndergroundRoomBuilder.GroupName(placeId);
            var room = builder.Environment.Find(name);
            var path = directory + "/" + name + ".prefab";
            if (room == null || !room.TryGetComponent<RoomCutaway>(out _)
                || PrefabUtility.SaveAsPrefabAsset(room.gameObject, path) == null)
            {
                throw new InvalidOperationException("Could not export the underground room " + path);
            }

            Object.DestroyImmediate(room.gameObject);
            if (register)
            {
                var settings = AddressableAssetSettingsDefaultObject.Settings;
                var group = ClientAddressablesLayout.EnsureGroup(settings, ClientAddressablesLayout.UndergroundRoomsGroup);
                settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(path), group).SetAddress(Address(path));
            }

            return Address(path);
        }

        internal static void EnsureFolder(string path)
        {
            if (!AssetDatabase.IsValidFolder(path))
            {
                var split = path.LastIndexOf('/');
                AssetDatabase.CreateFolder(path.Substring(0, split), path.Substring(split + 1));
            }
        }

        private static string Address(string path)
        {
            return path.Substring("Assets/Prefabs/".Length, path.Length - "Assets/Prefabs/".Length - ".prefab".Length);
        }

        private static IEnumerable<string> Prefabs(string directory)
        {
            return AssetDatabase.IsValidFolder(directory)
                ? AssetDatabase.FindAssets("t:Prefab", new[] { directory }).Select(AssetDatabase.GUIDToAssetPath)
                    .Where(path => path.EndsWith(".prefab", StringComparison.Ordinal)).OrderBy(path => path, StringComparer.Ordinal)
                : Enumerable.Empty<string>();
        }

        public static void SyncEntries(AddressableAssetSettings settings)
        {
            var group = ClientAddressablesLayout.EnsureGroup(settings, ClientAddressablesLayout.UndergroundRoomsGroup);
            var expected = new HashSet<string>(StringComparer.Ordinal);
            foreach (var path in Prefabs(Root))
            {
                var guid = AssetDatabase.AssetPathToGUID(path);
                expected.Add(guid);
                settings.CreateOrMoveEntry(guid, group).SetAddress(Address(path));
            }

            foreach (var entry in group.entries.ToArray())
            {
                if (!expected.Contains(entry.guid))
                {
                    settings.RemoveAssetEntry(entry.guid);
                }
            }
        }

        public static void ValidateEntries(AddressableAssetSettings settings, List<string> errors)
        {
            var group = settings.FindGroup(ClientAddressablesLayout.UndergroundRoomsGroup);
            var paths = Prefabs(Root).ToArray();
            if (group == null || group.entries.Count != paths.Length)
            {
                errors.Add("Underground room bundle entries do not match the generated prefabs.");
                return;
            }

            foreach (var path in paths)
            {
                var entry = settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(path));
                if (entry == null || entry.parentGroup != group || entry.address != Address(path))
                {
                    errors.Add("Missing underground room entry for " + path);
                }
            }
        }

        // Recreate the original hierarchy for the collision bake and scene checks only.
        public static IDisposable Attach(Scene scene)
        {
            var scope = new RoomScope();
            try
            {
                var roots = scene.GetRootGameObjects();
                var places = roots.SelectMany(root => root.GetComponentsInChildren<WorldPlacesAuthoring>(true)).SingleOrDefault();
                for (var i = 0; places != null && i < places.PlaceCount; i++)
                {
                    var address = places.RoomAddress(i);
                    if (string.IsNullOrEmpty(address))
                    {
                        if (places.IsUnderground(i))
                        {
                            throw new InvalidDataException("Missing underground room address in " + scene.path + ". Rebuild the world.");
                        }

                        continue;
                    }

                    var path = "Assets/Prefabs/" + address + ".prefab";
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null || !prefab.TryGetComponent<RoomCutaway>(out _))
                    {
                        throw new InvalidDataException("Missing underground room at " + path);
                    }

                    var parent = roots.Single(root => root.name == "Environment").transform;
                    var instance = Object.Instantiate(prefab, parent, false);
                    scope.Rooms.Add(instance);
                    instance.name = prefab.name;
                }

                return scope;
            }
            catch
            {
                scope.Dispose();
                throw;
            }
        }

        private sealed class RoomScope : IDisposable
        {
            public readonly List<GameObject> Rooms = new List<GameObject>();

            public void Dispose()
            {
                foreach (var room in Rooms)
                {
                    Object.DestroyImmediate(room);
                }
            }
        }
    }
}
