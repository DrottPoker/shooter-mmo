using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Mmorpg.Client.Core;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Items;
using Mmorpg.Client.WorldActors;
using Mmorpg.GameSimulation;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Editor;
using Mmorpg.WorldData.Items.Presentation;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace Mmorpg.Client.Tests.EditMode
{
    [SetUpFixture]
    public sealed class EditModeAddressablesScope
    {
        private const string RuntimePath = Addressables.kAddressablesRuntimeDataPath;
        private string previousPath;

        [OneTimeSetUp]
        public void UseProjectAssets()
        {
            // A previous player build can leave a packed catalog in Library.
            previousPath = SessionState.GetString(RuntimePath, "");
            var guid = AssetDatabase.AssetPathToGUID(AddressableAssetSettingsDefaultObject.DefaultAssetPath);
            Assert.That(guid, Is.Not.Empty);
            SessionState.SetString(RuntimePath, "GUID:" + guid);
        }

        [OneTimeTearDown]
        public void RestoreRuntimePath()
        {
            if (string.IsNullOrEmpty(previousPath))
            {
                SessionState.EraseString(RuntimePath);
            }
            else
            {
                SessionState.SetString(RuntimePath, previousPath);
            }
        }
    }

    // The client loads all content through Addressables. These tests pin the committed
    // settings to the layout in code and check that every address the runtime builds exists.
    public sealed class ClientAddressablesTests
    {
        private static readonly Regex ResourcesLoadCall = new Regex(
            @"\bResources\s*\.\s*(Load|LoadAll|LoadAsync|UnloadAsset)\b",
            RegexOptions.Compiled);

        // TextMesh Pro loads its settings, default font, and line breaking rules from this
        // folder itself and cannot be configured otherwise. It is the only Resources folder.
        private const string TextMeshProResources = "src/Client/Assets/TextMesh Pro/Resources";

        [Test]
        public void AddressablesSettingsMatchTheClientLayout()
        {
            Assert.That(ClientAddressablesLayout.Validate(), Is.Empty);
        }

        [Test]
        public void NoAssetIsAnImplicitDependencyOfTwoBundles()
        {
            var duplicates = ClientBundleDependencies.Duplicates(AddressableAssetSettingsDefaultObject.Settings);
            Assert.That(duplicates, Is.Empty, string.Join("\n", duplicates.Select(pair =>
                pair.Key + " in " + string.Join(", ", pair.Value))) + "\nRun " + ClientAddressablesLayout.ApplyMenuPath + ".");
        }

        [TestCase("Assets/Prefabs/Player/LocalPlayer.prefab", ClientAddressablesLayout.SharedWorldGroup)]
        [TestCase("Assets/Prefabs/Player/RemotePlayer.prefab", ClientAddressablesLayout.SharedWorldGroup)]
        [TestCase("Assets/Art/Textures/UndergroundKits/T_Cave_Floor.png", ClientAddressablesLayout.SharedDependenciesGroup)]
        [TestCase("Packages/com.unity.render-pipelines.universal/Shaders/Utils/FallbackError.shader",
            ClientAddressablesLayout.SharedDependenciesGroup)]
        public void SharedAssetsArePackedByTheirUse(string path, string group)
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            var entry = settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(path));
            Assert.That(entry, Is.Not.Null, path);
            Assert.That(entry.parentGroup.Name, Is.EqualTo(group), path);
            Assert.That(entry.address, Is.EqualTo(path));
        }

        [Test]
        public void EveryFixedClientAddressResolvesToItsContentAsset()
        {
            var addresses = GatherAddresses();
            foreach (var address in new[]
                     {
                         ClientAddresses.ClientConfig,
                         ClientAddresses.WorldSceneCatalog,
                         ClientAddresses.ItemPresentationCatalog,
                         ClientAddresses.WorldActorPresentationRegistry
                     })
            {
                Assert.That(addresses.TryGetValue(address, out var path), Is.True, address);
                Assert.That(path, Is.EqualTo(ClientAddresses.ContentRoot + address), address);
            }
        }

        [Test]
        public void EveryGeneratedCollisionFileHasTheAddressTheRuntimeBuilds()
        {
            var addresses = GatherAddresses();
            var collisionRoot = ContentLayout.GeneratedCollisionRoot(
                RepositoryLayout.GeneratedRoot(RepositoryLayout.FindRoot()));
            var worldIds = Directory.GetDirectories(collisionRoot).Select(Path.GetFileName).ToArray();
            Assert.That(worldIds, Is.Not.Empty);
            foreach (var worldId in worldIds)
            {
                var directory = ClientAddresses.WorldCollisionPrefix + worldId + "/";
                var manifestAddress = directory + ContentLayout.CollisionManifestFileName;
                Assert.That(addresses.ContainsKey(manifestAddress), Is.True, manifestAddress);
                var manifest = JsonUtility.FromJson<CollisionWorldManifest>(File.ReadAllText(
                    Path.Combine(collisionRoot, worldId, ContentLayout.CollisionManifestFileName)));
                foreach (var chunk in manifest.Chunks)
                {
                    var chunkAddress = directory + chunk.ResourceName + CollisionDataFormat.ChunkFileExtension;
                    Assert.That(addresses.ContainsKey(chunkAddress), Is.True, chunkAddress);
                }
            }
        }

        [Test]
        public void EveryPresentationIconIsAnAddressableSprite()
        {
            var addresses = GatherAddresses();
            var catalog = ItemPresentationCatalogJson.Deserialize(File.ReadAllText(
                ClientAddresses.ContentRoot + ClientAddresses.ItemPresentationCatalog));
            foreach (var entry in catalog.entries.Where(entry => !string.IsNullOrEmpty(entry.iconAddress)))
            {
                Assert.That(addresses.TryGetValue(entry.iconAddress, out var path), Is.True, entry.definitionId);
                Assert.That(AssetDatabase.LoadAssetAtPath<Sprite>(path), Is.Not.Null, entry.definitionId);
            }
        }

        // The placeholder that items without an icon show is addressable, and every icon file
        // imports as one UI Sprite with the settings of the import rules.
        [Test]
        public void EveryItemIconIsAUiSpriteAndThePlaceholderIsAddressable()
        {
            var addresses = GatherAddresses();
            Assert.That(
                addresses.TryGetValue(ItemPresentationCatalogLoader.PlaceholderIconAddress, out var placeholderPath),
                Is.True);
            Assert.That(AssetDatabase.LoadAssetAtPath<Sprite>(placeholderPath), Is.Not.Null);

            var iconPaths = AssetDatabase
                .FindAssets("t:Texture2D", new[] { IconImportRules.ItemPathPrefix.TrimEnd('/') })
                .Select(AssetDatabase.GUIDToAssetPath)
                .ToArray();
            Assert.That(iconPaths, Does.Contain(placeholderPath));
            foreach (var path in iconPaths)
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                Assert.That(importer.textureType, Is.EqualTo(TextureImporterType.Sprite), path);
                Assert.That(importer.spriteImportMode, Is.EqualTo(SpriteImportMode.Single), path);
                Assert.That(importer.maxTextureSize, Is.EqualTo(IconImportRules.MaximumIconSize), path);
                Assert.That(importer.mipmapEnabled, Is.True, path);
                Assert.That(importer.alphaIsTransparency, Is.True, path);
                Assert.That(importer.wrapMode, Is.EqualTo(TextureWrapMode.Clamp), path);
                if (path != placeholderPath)
                {
                    AssertTransparentItemArt(path);
                }
            }
        }

        private static void AssertTransparentItemArt(string path)
        {
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                Assert.That(source.LoadImage(File.ReadAllBytes(path)), Is.True, path);
                var size = IconImportRules.MaximumIconSize;
                Assert.That(source.width, Is.EqualTo(size), path);
                Assert.That(source.height, Is.EqualTo(size), path);
                var pixels = source.GetPixels32();
                Assert.That(pixels.Any(pixel => pixel.a == 255), Is.True, "Empty icon: " + path);
                for (var i = 0; i < size; i++)
                {
                    if (pixels[i].a != 0 || pixels[pixels.Length - 1 - i].a != 0
                        || pixels[i * size].a != 0 || pixels[(i + 1) * size - 1].a != 0)
                    {
                        Assert.Fail("Leave the item rim transparent: " + path);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(source);
            }
        }

        [Test]
        public void EveryRegistryPrefabIsAnAddressableEntry()
        {
            var addressablePaths = new HashSet<string>(GatherAddresses().Values, StringComparer.Ordinal);
            var registry = AssetDatabase.LoadAssetAtPath<WorldActorPresentationRegistry>(
                ClientAddresses.ContentRoot + ClientAddresses.WorldActorPresentationRegistry);
            var entries = new SerializedObject(registry).FindProperty("entries");
            Assert.That(entries.arraySize, Is.GreaterThan(0));
            for (var index = 0; index < entries.arraySize; index++)
            {
                var entry = entries.GetArrayElementAtIndex(index);
                var archetype = entry.FindPropertyRelative("presentationArchetypeId").stringValue;
                Assert.That(registry.TryResolve(archetype, out var reference), Is.True, archetype);
                Assert.That(
                    addressablePaths.Contains(AssetDatabase.GUIDToAssetPath(reference.AssetGUID)),
                    Is.True,
                    archetype);
            }
        }

        [Test]
        public void EditModeResolvesTheProjectCatalogEvenAfterAPlayerBuild()
        {
            var handle = Addressables.LoadResourceLocationsAsync(ClientAddresses.WorldSceneCatalog, typeof(TextAsset));
            try
            {
                var locations = handle.WaitForCompletion();
                Assert.That(locations, Has.Count.EqualTo(1));
                Assert.That(locations[0].InternalId,
                    Is.EqualTo(ClientAddresses.ContentRoot + ClientAddresses.WorldSceneCatalog));
            }
            finally
            {
                Addressables.Release(handle);
            }
        }

        [Test]
        public void RuntimeLoadsTheConfigurationThroughAddressables()
        {
            Assert.That(
                ClientAssets.TryReadText(ClientAddresses.WorldSceneCatalog, out var text, out var error),
                Is.True,
                error);
            Assert.That(text, Does.Contain("\"entries\""));
            Assert.That(ClientAssets.Exists("Missing/address.json", typeof(TextAsset)), Is.False);
            Assert.That(
                ClientAssets.TryReadText("Missing/address.json", out _, out var missingError),
                Is.False);
            Assert.That(missingError, Does.Contain("Missing/address.json"));
        }

        // Only TextMesh Pro's own folder may be a Resources folder, and no client code loads
        // from Resources.
        [Test]
        public void ClientCodeAndContentNeverUseUnityResources()
        {
            var repositoryRoot = RepositoryLayout.FindRoot();
            var roots = new[]
            {
                Path.Combine(repositoryRoot, "src", "Client", "Assets"),
                Path.Combine(repositoryRoot, "src", "Shared")
            };
            foreach (var root in roots)
            {
                var resourceFolders = Directory
                    .GetDirectories(root, "Resources", SearchOption.AllDirectories)
                    .Where(path => !IsBuildOutput(path) && !IsTextMeshProResources(repositoryRoot, path))
                    .ToArray();
                Assert.That(resourceFolders, Is.Empty, root);

                var callers = Directory
                    .GetFiles(root, "*.cs", SearchOption.AllDirectories)
                    .Where(path => !IsBuildOutput(path)
                        && !string.Equals(Path.GetFileName(path), nameof(ClientAddressablesTests) + ".cs", StringComparison.Ordinal)
                        && ResourcesLoadCall.IsMatch(File.ReadAllText(path)))
                    .ToArray();
                Assert.That(callers, Is.Empty, root);
            }
        }

        // Every Addressables address, including assets inside folder entries, mapped to its path.
        private static Dictionary<string, string> GatherAddresses()
        {
            var settings = AddressableAssetSettingsDefaultObject.Settings;
            Assert.That(settings, Is.Not.Null);
            var entries = new List<AddressableAssetEntry>();
            settings.GetAllAssets(entries, false);
            var addresses = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in entries)
            {
                Assert.That(addresses.ContainsKey(entry.address), Is.False, "Duplicate address " + entry.address);
                addresses.Add(entry.address, entry.AssetPath);
            }

            return addresses;
        }

        private static bool IsTextMeshProResources(string repositoryRoot, string path)
        {
            var relative = Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/');
            return string.Equals(relative, TextMeshProResources, StringComparison.Ordinal);
        }

        private static bool IsBuildOutput(string path)
        {
            var normalized = path.Replace('\\', '/');
            return normalized.Contains("/bin/") || normalized.Contains("/obj/");
        }
    }
}
