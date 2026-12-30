using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;

namespace Mmorpg.Client.Editor
{
    // The generated files of a room as they were before it was built again. Building writes the
    // meshes one by one before the last rule is checked, so without this a room that fails would
    // leave its old prefab drawing the new meshes.
    internal sealed class RoomFilesBackup
    {
        private const string Meta = ".meta";
        private readonly (string Folder, string Pattern)[] sources;
        private readonly string[] missingFolders;
        private readonly Dictionary<string, byte[]> files;

        internal RoomFilesBackup(params (string Folder, string Pattern)[] sources)
        {
            this.sources = sources;
            missingFolders = sources.Select(source => source.Folder).Distinct().Where(folder => !Directory.Exists(folder)).ToArray();
            files = Current().ToDictionary(path => path, File.ReadAllBytes, StringComparer.OrdinalIgnoreCase);
        }

        public static RoomFilesBackup Take(string sceneName, string placeId)
        {
            var prefab = UndergroundRoomAssets.PrefabPath(sceneName, placeId);
            return new RoomFilesBackup(
                ("Assets/Art/Terrain/" + sceneName, "M_" + sceneName + "_" + UndergroundRoomBuilder.GroupName(placeId) + "*"),
                (CaveRelief.Directory, "*"),
                (Path.GetDirectoryName(prefab).Replace('\\', '/'), Path.GetFileName(prefab) + "*"));
        }

        public void Restore()
        {
            foreach (var path in Current().Where(path => !IsMeta(path) && !files.ContainsKey(path)).ToArray())
            {
                AssetDatabase.DeleteAsset(path);
            }

            // An asset that only changed in memory goes to disk first. Its file then differs, so the
            // import below reads the old one instead of keeping the changed object.
            foreach (var path in files.Keys.Where(path => !IsMeta(path) && File.Exists(path)))
            {
                AssetDatabase.SaveAssetIfDirty(AssetDatabase.GUIDFromAssetPath(path));
            }

            var changed = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in files)
            {
                if (!File.Exists(file.Key) || !File.ReadAllBytes(file.Key).AsSpan().SequenceEqual(file.Value))
                {
                    File.WriteAllBytes(file.Key, file.Value);
                    changed.Add(IsMeta(file.Key) ? file.Key.Substring(0, file.Key.Length - Meta.Length) : file.Key);
                }
            }

            foreach (var path in changed)
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }

            foreach (var folder in missingFolders.Where(folder => AssetDatabase.IsValidFolder(folder)
                && !Directory.EnumerateFileSystemEntries(folder).Any()))
            {
                AssetDatabase.DeleteAsset(folder);
            }
        }

        private static bool IsMeta(string path)
        {
            return path.EndsWith(Meta, StringComparison.OrdinalIgnoreCase);
        }

        private IEnumerable<string> Current()
        {
            return sources.Where(source => Directory.Exists(source.Folder))
                .SelectMany(source => Directory.GetFiles(source.Folder, source.Pattern))
                .Select(path => path.Replace('\\', '/')).Distinct(StringComparer.OrdinalIgnoreCase);
        }
    }
}
