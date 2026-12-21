using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Worlds
{
    public interface IGraphicsOutput
    {
        bool CanSetDisplay { get; }
        GraphicsOptions Read();
        IReadOnlyList<Vector2Int> Resolutions();
        void SetDisplay(GraphicsOptions options);
        void Save(GraphicsOptions options);
    }

    // One instance per client, across scene loads. Only a runtime copy of the pipeline changes.
    public sealed class ClientGraphics : IGraphicsOutput, IDisposable
    {
        private const string Preference = "Mmorpg.Graphics.v1";
        private readonly RenderPipelineAsset originalPipeline = QualitySettings.renderPipeline;
        private readonly int originalVSync = QualitySettings.vSyncCount;
        private readonly int originalFrameRate = Application.targetFrameRate;
        private readonly int originalTextureLimit = QualitySettings.globalTextureMipmapLimit;
        private UniversalRenderPipelineAsset pipeline;
        private GraphicsOptions applied;

        // A benchmark player ignores the saved options, so every machine measures the same settings.
        public ClientGraphics(bool useSavedOptions = true)
        {
            applied = GraphicsOptions.Defaults(Screen.fullScreenMode, new Vector2Int(Screen.width, Screen.height));
            if (!useSavedOptions)
            {
                ApplyRendering(applied);
                return;
            }

            if (!GraphicsOptions.TryRead(PlayerPrefs.GetString(Preference), out var saved))
            {
                return;
            }

            // A display may have been replaced since the last run.
            if (CanSetDisplay && !saved.SameDisplay(applied) && SupportsDisplay(saved, Resolutions()))
            {
                SetDisplay(saved);
            }

            ApplyRendering(saved);
        }

        public bool CanSetDisplay => !Application.isEditor && Application.platform == RuntimePlatform.WindowsPlayer;

        // What the active pipeline renders with, for a measurement's record.
        public static (float scale, int samples, float shadowDistance, int shadowResolution) Rendering()
        {
            return GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset active
                ? (active.renderScale, active.msaaSampleCount, active.shadowDistance, active.mainLightShadowmapResolution)
                : default;
        }

        public GraphicsOptions Read()
        {
            // Include a manual window resize or a full-screen switch since the last visit.
            var result = applied;
            result.Mode = Screen.fullScreenMode;
            result.Size = new Vector2Int(Screen.width, Screen.height);
            return result;
        }

        public IReadOnlyList<Vector2Int> Resolutions()
        {
            return Screen.resolutions
                .Select(resolution => new Vector2Int(resolution.width, resolution.height))
                .Where(size => size.x >= 800 && size.y >= 600)
                .Distinct()
                .OrderBy(size => size.x)
                .ThenBy(size => size.y)
                .ToArray();
        }

        public static bool SupportsDisplay(GraphicsOptions options, IReadOnlyList<Vector2Int> resolutions)
        {
            return (options.Mode is FullScreenMode.Windowed or FullScreenMode.FullScreenWindow or FullScreenMode.ExclusiveFullScreen)
                && resolutions.Contains(options.Size);
        }

        public void SetDisplay(GraphicsOptions options)
        {
            if (CanSetDisplay)
            {
                Screen.SetResolution(options.Size.x, options.Size.y, options.Mode);
            }
        }

        public void Save(GraphicsOptions options)
        {
            ApplyRendering(options);
            PlayerPrefs.SetString(Preference, JsonUtility.ToJson(options));
            PlayerPrefs.Save();
        }

        private void ApplyRendering(GraphicsOptions options)
        {
            if (pipeline == null && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset source)
            {
                pipeline = Object.Instantiate(source);
                pipeline.hideFlags = HideFlags.HideAndDontSave;
                QualitySettings.renderPipeline = pipeline;
            }

            if (pipeline != null)
            {
                pipeline.renderScale = options.RenderScale / 100f;
                pipeline.msaaSampleCount = options.Samples;
                (pipeline.shadowDistance, pipeline.mainLightShadowmapResolution) = options.Shadows switch
                {
                    ShadowDetail.Off => (0f, 1024),
                    ShadowDetail.Low => (30f, 1024),
                    ShadowDetail.Medium => (50f, 2048),
                    _ => (80f, 4096)
                };
            }

            if (QualitySettings.globalTextureMipmapLimit != options.TextureLimit)
            {
                QualitySettings.globalTextureMipmapLimit = options.TextureLimit;
            }

            QualitySettings.vSyncCount = options.VSync ? 1 : 0;
            Application.targetFrameRate = options.VSync || options.FrameLimit == 0 ? -1 : options.FrameLimit;
            applied = options;
        }

        public void Dispose()
        {
            if (pipeline != null)
            {
                QualitySettings.renderPipeline = originalPipeline;
                Object.Destroy(pipeline);
            }

            if (Application.isEditor)
            {
                QualitySettings.vSyncCount = originalVSync;
                Application.targetFrameRate = originalFrameRate;
                if (QualitySettings.globalTextureMipmapLimit != originalTextureLimit)
                {
                    QualitySettings.globalTextureMipmapLimit = originalTextureLimit;
                }
            }
        }
    }
}
