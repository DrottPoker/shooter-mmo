using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.AddressableAssets.Build.DataBuilders;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Build.Content;

namespace Mmorpg.Client.Editor
{
    // Every local group participates, including worlds, rooms and the generated body content.
    internal static class ClientBundleDependencies
    {
        private static readonly string[] Ignored = { ".cs", ".dll", ".asmdef", ".asmref", ".hlsl", ".cginc", ".glslinc" };

        public static int Apply(AddressableAssetSettings settings)
        {
            var changes = 0;
            foreach (var pair in SharedAssets(settings))
            {
                var group = ClientAddressablesLayout.EnsureGroup(settings, pair.Key);
                var expected = pair.Value.ToDictionary(AssetDatabase.AssetPathToGUID, path => path);
                changes += ClientAddressablesLayout.SetEntries(settings, group, expected);
            }

            return changes;
        }

        public static void Validate(AddressableAssetSettings settings, List<string> problems)
        {
            foreach (var pair in SharedAssets(settings))
            {
                var group = settings.FindGroup(pair.Key);
                if (group == null)
                {
                    continue;
                }

                var missing = pair.Value;
                foreach (var entry in group.entries)
                {
                    if (!missing.Remove(entry.AssetPath) || entry.address != entry.AssetPath)
                    {
                        problems.Add("Unexpected entry " + entry.address + " in " + group.Name
                            + ". Run " + ClientAddressablesLayout.ApplyMenuPath + ".");
                    }
                }

                foreach (var path in missing)
                {
                    problems.Add("Missing " + path + " in " + group.Name
                        + ". Run " + ClientAddressablesLayout.ApplyMenuPath + ".");
                }
            }
        }

        // Check the committed bundles independently of the generated set.
        public static Dictionary<string, List<string>> Duplicates(AddressableAssetSettings settings)
        {
            return Duplicates(Bundles(settings, true, out _), new Dictionary<string, string[]>(StringComparer.Ordinal));
        }

        // Recompute from scratch so entries disappear when their last shared use goes away.
        private static Dictionary<string, SortedSet<string>> SharedAssets(AddressableAssetSettings settings)
        {
            var bundles = Bundles(settings, false, out var worlds);
            var common = new SortedSet<string>(StringComparer.Ordinal);
            var separate = new SortedSet<string>(StringComparer.Ordinal);
            var dependencies = new Dictionary<string, string[]>(StringComparer.Ordinal);
            while (true)
            {
                var proposed = new List<AssetBundleBuild>(bundles);
                if (common.Count > 0)
                {
                    proposed.Add(new AssetBundleBuild
                    {
                        assetBundleName = ClientAddressablesLayout.SharedWorldGroup,
                        assetNames = common.ToArray()
                    });
                }

                var duplicates = Duplicates(proposed, dependencies);
                if (duplicates.Count == 0)
                {
                    return new Dictionary<string, SortedSet<string>>
                    {
                        [ClientAddressablesLayout.SharedWorldGroup] = common,
                        [ClientAddressablesLayout.SharedDependenciesGroup] = separate
                    };
                }

                // A duplicated material also duplicates its texture. Split the material first,
                // then check whether the texture still has two owners. Break cycles as a set.
                var held = new HashSet<string>(StringComparer.Ordinal);
                foreach (var path in duplicates.Keys)
                {
                    held.UnionWith(DirectDependencies(path, dependencies));
                }

                var roots = duplicates.Keys.Where(path => !held.Contains(path)).ToArray();
                foreach (var path in roots.Length > 0 ? roots : duplicates.Keys.ToArray())
                {
                    // Only co-pack assets used by every World and no other bundle.
                    if (worlds.SetEquals(duplicates[path]))
                    {
                        common.Add(path);
                    }
                    else
                    {
                        separate.Add(path);
                        bundles.Add(new AssetBundleBuild { assetBundleName = path, assetNames = new[] { path } });
                    }
                }
            }
        }

        // Use the same folder expansion and packing boundaries as the player build.
        private static List<AssetBundleBuild> Bundles(
            AddressableAssetSettings settings,
            bool includeShared,
            out HashSet<string> worlds)
        {
            worlds = new HashSet<string>(StringComparer.Ordinal);
            var bundles = new List<AssetBundleBuild>();
            foreach (var group in settings.groups)
            {
                if (group == null || (!includeShared && (group.Name == ClientAddressablesLayout.SharedDependenciesGroup
                    || group.Name == ClientAddressablesLayout.SharedWorldGroup)))
                {
                    continue;
                }

                var schema = group.GetSchema<BundledAssetGroupSchema>();
                if (schema != null && schema.IncludeInBuild)
                {
                    var start = bundles.Count;
                    BuildScriptPackedMode.PrepGroupBundlePacking(group, bundles, schema);
                    if (group.Name == ClientAddressablesLayout.WorldScenesGroup)
                    {
                        worlds.UnionWith(bundles.Skip(start).Select(bundle => bundle.assetBundleName));
                    }
                }
            }

            return bundles;
        }

        private static Dictionary<string, List<string>> Duplicates(
            List<AssetBundleBuild> bundles,
            Dictionary<string, string[]> dependencies)
        {
            var entries = new HashSet<string>(bundles.SelectMany(bundle => bundle.assetNames), StringComparer.Ordinal);
            var owners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var bundle in bundles)
            {
                var visited = new HashSet<string>(StringComparer.Ordinal);
                var open = new Stack<string>(bundle.assetNames);
                while (open.Count > 0)
                {
                    foreach (var dependency in DirectDependencies(open.Pop(), dependencies))
                    {
                        if (entries.Contains(dependency) || !visited.Add(dependency))
                        {
                            continue;
                        }

                        if (!owners.TryGetValue(dependency, out var holders))
                        {
                            holders = new List<string>();
                            owners.Add(dependency, holders);
                        }

                        holders.Add(bundle.assetBundleName);
                        open.Push(dependency);
                    }
                }
            }

            return owners.Where(pair => pair.Value.Count > 1)
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        }

        private static string[] DirectDependencies(string path, Dictionary<string, string[]> dependencies)
        {
            if (!dependencies.TryGetValue(path, out var found))
            {
                // Shader fallbacks are player references that GetDependencies misses.
                var references = path.EndsWith(".shader", StringComparison.OrdinalIgnoreCase)
                    ? ContentBuildInterface.GetPlayerDependenciesForObject(
                            AssetDatabase.LoadAssetAtPath<UnityEngine.Shader>(path),
                            EditorUserBuildSettings.activeBuildTarget, null, DependencyType.ValidReferences)
                        .Select(id => AssetDatabase.GUIDToAssetPath(id.guid))
                    : AssetDatabase.GetDependencies(path, false);
                found = references
                    .Where(dependency => dependency != path && IsAsset(dependency))
                    .ToArray();
                dependencies.Add(path, found);
            }

            return found;
        }

        private static bool IsAsset(string path)
        {
            return (path.StartsWith("Assets/", StringComparison.Ordinal) || path.StartsWith("Packages/", StringComparison.Ordinal))
                && !AssetDatabase.IsValidFolder(path)
                && !Ignored.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
        }
    }
}
