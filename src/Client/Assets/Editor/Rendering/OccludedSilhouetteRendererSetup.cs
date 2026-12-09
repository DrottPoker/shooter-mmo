using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Worlds;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Mmorpg.Client.Editor
{
    // Puts one active OccludedSilhouetteRendererFeature with its shader on every renderer of the
    // render pipeline assets that the quality levels use, as URP's renderer Inspector adds a
    // feature, and gives a feature without a shader the shader. Running it again changes nothing.
    // See docs/UNITY_CLIENT_ARCHITECTURE.md, Occluded Character Silhouette.
    public static class OccludedSilhouetteRendererSetup
    {
        public const string MenuPath = "MMORPG/Tools/Rendering/Add Occluded Silhouette To Renderers";
        public const string ShaderPath = "Assets/Art/Shaders/OccludedSilhouette.shader";

        [MenuItem(MenuPath)]
        public static void ApplyFromMenu()
        {
            var changed = Apply();
            Debug.Log(changed.Count == 0
                ? "Every renderer carries the occluded silhouette feature."
                : "Added or completed the occluded silhouette feature on " + string.Join(", ", changed) + ".");
        }

        // The names of the renderers it changed.
        public static IReadOnlyList<string> Apply()
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if (shader == null)
            {
                throw new System.InvalidOperationException("The occluded silhouette shader is missing at " + ShaderPath + ".");
            }

            var changed = new List<string>();
            foreach (var rendererData in Renderers())
            {
                var features = rendererData.rendererFeatures.OfType<OccludedSilhouetteRendererFeature>().ToArray();
                if (features.Length == 0)
                {
                    Add(rendererData, shader);
                    changed.Add(rendererData.name);
                    continue;
                }

                foreach (var feature in features.Where(feature => feature.Shader == null))
                {
                    feature.Shader = shader;
                    EditorUtility.SetDirty(feature);
                    rendererData.SetDirty();
                    changed.Add(rendererData.name);
                }
            }

            if (changed.Count > 0)
            {
                AssetDatabase.SaveAssets();
            }

            return changed;
        }

        // The renderers of the default pipeline asset and of every quality level's, once each.
        public static IReadOnlyList<ScriptableRendererData> Renderers()
        {
            var pipelines = new List<RenderPipelineAsset> { GraphicsSettings.defaultRenderPipeline };
            for (var level = 0; level < QualitySettings.names.Length; level++)
            {
                pipelines.Add(QualitySettings.GetRenderPipelineAssetAt(level));
            }

            var renderers = new List<ScriptableRendererData>();
            foreach (var pipeline in pipelines.OfType<UniversalRenderPipelineAsset>().Distinct())
            {
                var list = new SerializedObject(pipeline).FindProperty("m_RendererDataList");
                for (var index = 0; index < list.arraySize; index++)
                {
                    if (list.GetArrayElementAtIndex(index).objectReferenceValue is ScriptableRendererData data
                        && !renderers.Contains(data))
                    {
                        renderers.Add(data);
                    }
                }
            }

            return renderers;
        }

        private static void Add(ScriptableRendererData rendererData, Shader shader)
        {
            var feature = ScriptableObject.CreateInstance<OccludedSilhouetteRendererFeature>();
            feature.name = nameof(OccludedSilhouetteRendererFeature);
            feature.Shader = shader;
            feature.SetActive(true);
            AssetDatabase.AddObjectToAsset(feature, rendererData);
            AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);

            var serialized = new SerializedObject(rendererData);
            var features = serialized.FindProperty("m_RendererFeatures");
            var map = serialized.FindProperty("m_RendererFeatureMap");
            features.arraySize++;
            features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
            map.arraySize++;
            map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
            serialized.ApplyModifiedProperties();
            rendererData.SetDirty();
            EditorUtility.SetDirty(rendererData);
        }
    }
}
