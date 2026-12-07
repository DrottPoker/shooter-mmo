using System;
using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Core;
using Mmorpg.Client.Gameplay;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // The fade shader's variant materials. The building cutaway fades a part through runtime copies
    // of its URP Lit materials on Mmorpg/BuildingCutawayFade, which keep the keywords of their
    // source, such as _EMISSION. A player build keeps only the variants a material in the build
    // uses, so ClientConfig references one material asset on the fade shader per keyword set of
    // the materials that can fade: the project materials of every exported building and every
    // exported underground kit, whose pieces the cutaway of a room fades, and the Development World
    // palette's, on URP Lit. The set without keywords is one of them: the
    // shader's own reference keeps no variant once a material in the build uses another one. Each
    // is a copy of the first material with its set, without its base map, named after the set
    // below Assets/Art/Materials/Cutaway. The art follow-up runs Update after it creates the
    // missing materials. See
    // docs/UNITY_CLIENT_ARCHITECTURE.md, Building Cutaway.
    public static class BuildingCutawayFadeVariants
    {
        public const string MenuPath = "MMORPG/Tools/Art Pipeline/Update Cutaway Fade Variants";
        public const string Folder = ArtModelImportRules.MaterialFolder + "/Cutaway";
        public const string ClientConfigPath = "Assets/Content/Config/ClientConfig.asset";
        public const string NamePrefix = "M_CutawayFade_";
        public const string NoKeywordsName = "NoKeywords";

        private const string VariantsField = "buildingCutawayFadeVariants";

        // URP Lit's base map and the legacy name its Inspector keeps equal to it.
        private static readonly string[] BaseMapProperties = { "_BaseMap", "_MainTex" };

        [MenuItem(MenuPath)]
        public static void UpdateMenu()
        {
            var changed = Update();
            Debug.Log(changed.Count == 0
                ? "The cutaway fade variants are up to date."
                : "Updated the cutaway fade variants: " + string.Join(", ", changed) + ".");
        }

        // The materials that can fade, buildings first, then underground kits, without repeats.
        public static IReadOnlyList<Material> FadingMaterials()
        {
            var materials = new List<Material>();
            foreach (var manifest in ArtAssetManifests.Buildings().Concat(ArtAssetManifests.UndergroundKits()))
            {
                materials.AddRange(manifest.export.materials.Select(record => ArtModelImportRules.FindProjectMaterial(record.name)));
            }

            if (AssetDatabase.IsValidFolder(DevelopmentWorldPalette.MaterialDirectory))
            {
                materials.AddRange(AssetDatabase.FindAssets("t:Material", new[] { DevelopmentWorldPalette.MaterialDirectory })
                    .Select(AssetDatabase.GUIDToAssetPath)
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .Select(AssetDatabase.LoadAssetAtPath<Material>));
            }

            return materials
                .Where(material => material != null && material.shader != null
                    && material.shader.name == BuildingCutawayController.FadingShaderName)
                .Distinct()
                .ToList();
        }

        // The enabled keywords of a material that the fade shader declares, sorted.
        public static string[] KeywordsOf(Material material, Shader fadeShader)
        {
            return material.enabledKeywords
                .Select(keyword => keyword.name)
                .Where(name => fadeShader.keywordSpace.FindKeyword(name).isValid)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
        }

        // Every keyword set, also the empty one, with the first material that has it, by the set's
        // keywords joined with spaces.
        public static SortedDictionary<string, Material> KeywordSets(Shader fadeShader)
        {
            var sets = new SortedDictionary<string, Material>(StringComparer.Ordinal);
            foreach (var material in FadingMaterials())
            {
                var keywords = KeywordsOf(material, fadeShader);
                var key = string.Join(" ", keywords);
                if (!sets.ContainsKey(key))
                {
                    sets.Add(key, material);
                }
            }

            return sets;
        }

        // The asset path of a set's material, such as M_CutawayFade_EMISSION.mat, and
        // M_CutawayFade_NoKeywords.mat for the empty set.
        public static string PathOf(string keywordSet)
        {
            var name = keywordSet.Length == 0
                ? NoKeywordsName
                : string.Join("_", keywordSet.Split(' ').Select(keyword => keyword.TrimStart('_')));
            return Folder + "/" + NamePrefix + name + ".mat";
        }

        public static Shader FadeShaderOf(ClientConfig config)
        {
            var shader = config != null ? config.BuildingCutawayFadeShader : null;
            if (shader == null)
            {
                throw new InvalidOperationException(ClientConfigPath + " has no building cutaway fade shader.");
            }

            return shader;
        }

        // Creates the material of every set that has none or one with other keywords, another
        // shader, or a base map, deletes the materials no set needs, and writes the array into
        // ClientConfig.
        // Returns the paths it wrote or deleted; a second run returns none.
        public static List<string> Update()
        {
            var config = AssetDatabase.LoadAssetAtPath<ClientConfig>(ClientConfigPath);
            var fadeShader = FadeShaderOf(config);
            var changed = new List<string>();
            var wanted = new List<string>();
            foreach (var set in KeywordSets(fadeShader))
            {
                var path = PathOf(set.Key);
                wanted.Add(path);
                var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (existing != null && existing.shader == fadeShader
                    && string.Join(" ", KeywordsOf(existing, fadeShader)) == set.Key
                    && BaseMapProperties.All(baseMap => !existing.HasProperty(baseMap) || existing.GetTexture(baseMap) == null))
                {
                    continue;
                }

                var variant = Variant(set.Value, fadeShader, set.Key, System.IO.Path.GetFileNameWithoutExtension(path));
                if (existing != null)
                {
                    EditorUtility.CopySerialized(variant, existing);
                    EditorUtility.SetDirty(existing);
                    UnityEngine.Object.DestroyImmediate(variant);
                }
                else
                {
                    EnsureFolder();
                    AssetDatabase.CreateAsset(variant, path);
                }

                changed.Add(path);
            }

            if (AssetDatabase.IsValidFolder(Folder))
            {
                foreach (var path in AssetDatabase.FindAssets("t:Material", new[] { Folder })
                             .Select(AssetDatabase.GUIDToAssetPath)
                             .Where(path => !wanted.Contains(path))
                             .ToArray())
                {
                    AssetDatabase.DeleteAsset(path);
                    changed.Add(path);
                }

                if (wanted.Count == 0)
                {
                    AssetDatabase.DeleteAsset(Folder);
                }
            }

            var materials = wanted.Select(AssetDatabase.LoadAssetAtPath<Material>).ToArray();
            if (!config.BuildingCutawayFadeVariants.SequenceEqual(materials))
            {
                using (var serialized = new SerializedObject(config))
                {
                    var array = serialized.FindProperty(VariantsField);
                    array.arraySize = materials.Length;
                    for (var index = 0; index < materials.Length; index++)
                    {
                        array.GetArrayElementAtIndex(index).objectReferenceValue = materials[index];
                    }

                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }

                EditorUtility.SetDirty(config);
                changed.Add(ClientConfigPath);
            }

            AssetDatabase.SaveAssets();
            return changed;
        }

        // A copy of the source on the fade shader, as the cutaway copies it at runtime, in the form
        // the shader's Inspector keeps. It drops the base map, which adds no keyword, so the
        // client content does not hold a building's texture for it.
        private static Material Variant(Material source, Shader fadeShader, string keywordSet, string name)
        {
            var variant = new Material(fadeShader) { name = name };
            variant.CopyPropertiesFromMaterial(source);
            foreach (var baseMap in BaseMapProperties)
            {
                if (variant.HasProperty(baseMap))
                {
                    variant.SetTexture(baseMap, null);
                }
            }

            DevelopmentWorldPalette.ValidateAsTheInspectorDoes(variant);
            if (string.Join(" ", KeywordsOf(variant, fadeShader)) != keywordSet)
            {
                var keywords = string.Join(" ", KeywordsOf(variant, fadeShader));
                UnityEngine.Object.DestroyImmediate(variant);
                throw new InvalidOperationException(
                    "A copy of " + source.name + " on the fade shader has the keywords '" + keywords + "', not '" + keywordSet + "'.");
            }

            return variant;
        }

        private static void EnsureFolder()
        {
            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder(ArtModelImportRules.MaterialFolder, System.IO.Path.GetFileName(Folder));
            }
        }
    }
}
