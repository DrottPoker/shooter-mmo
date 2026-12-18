using System;
using System.IO;
using System.Linq;
using System.Text;
using Mmorpg.Client.Core;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace Mmorpg.Client.Editor
{
    public static class ClientAssetReleaseBuild
    {
        [MenuItem("MMORPG/Tools/Addressables/Build Asset Release")]
        public static void Build()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64
                || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                throw new InvalidOperationException("Build releases outside Play Mode for StandaloneWindows64.");
            }

            var problems = ClientAddressablesLayout.Validate();
            if (problems.Count != 0)
            {
                throw new InvalidOperationException(string.Join("\n", problems));
            }

            var settings = AddressableAssetSettingsDefaultObject.Settings;
            var profile = settings.activeProfileId;
            var paths = settings.profileSettings;
            const string build = AddressableAssetSettings.kLocalBuildPath;
            const string load = AddressableAssetSettings.kLocalLoadPath;
            var previousBuild = paths.GetValueByName(profile, build);
            var previousLoad = paths.GetValueByName(profile, load);
            var uniqueIds = settings.UniqueBundleIds;
            var input = new AddressablesDataBuilderInput(settings)
            {
                RuntimeCatalogFilename = "release.bin",
                RuntimeSettingsFilename = "release-settings.json"
            };
            var output = Path.GetFullPath("../../artifacts/asset-release");
            Directory.CreateDirectory(output);
            try
            {
                // Isolate this catalog from the installed player and give changed bundles distinct ids.
                paths.SetValue(profile, build, "Library/ReleaseBundles");
                paths.SetValue(profile, load, AssetRelease.BundlePrefix.TrimEnd('/'));
                settings.UniqueBundleIds = true;
                var result = settings.ActivePlayerDataBuilder.BuildData<AddressablesPlayerBuildResult>(input);
                if (!string.IsNullOrEmpty(result.Error))
                {
                    throw new InvalidOperationException(result.Error);
                }

                var release = new AssetRelease
                {
                    formatVersion = AssetRelease.Format,
                    platform = AssetRelease.Platform,
                    unityVersion = Application.unityVersion,
                    catalog = Publish(output, Path.Combine(Addressables.BuildPath, input.RuntimeCatalogFilename)),
                    bundles = result.AssetBundleBuildResults.Select(bundle => Publish(output, bundle.FilePath))
                        .OrderBy(file => file.name, StringComparer.Ordinal).ToArray()
                };
                var bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(release));
                if (!release.IsValid() || bytes.LongLength > AssetRelease.MaxIndexBytes)
                {
                    throw new InvalidDataException("Invalid or oversized asset release.");
                }

                var index = AssetRelease.Digest(new MemoryStream(bytes)) + ".json";
                File.WriteAllBytes(Path.Combine(output, index), bytes);
                Debug.Log("[ADDRESSABLES] Built " + release.bundles.Length + " bundles. Publish " + output
                    + " and point Content:AssetReleaseUrl at " + index);
            }
            finally
            {
                paths.SetValue(profile, build, previousBuild);
                paths.SetValue(profile, load, previousLoad);
                settings.UniqueBundleIds = uniqueIds;
                AssetDatabase.SaveAssetIfDirty(settings);
            }
        }

        private static AssetReleaseFile Publish(string output, string source)
        {
            using var stream = File.OpenRead(source);
            var file = new AssetReleaseFile
            {
                name = Path.GetFileName(source),
                sha256 = AssetRelease.Digest(stream),
                size = stream.Length
            };
            File.Copy(source, Path.Combine(output, file.FileName), true);
            return file;
        }
    }
}
