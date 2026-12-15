using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Mmorpg.Client.Worlds
{
    public enum GraphicsPreset { Low, Medium, High, Custom }

    public enum ShadowDetail { Off, Low, Medium, High }

    // One local preference. A draft is a value copy, so leaving Settings discards it.
    [Serializable]
    public struct GraphicsOptions
    {
        public static readonly IReadOnlyList<int> FrameLimits = Array.AsReadOnly(new[] { 0, 30, 60, 90, 120, 144, 165, 240 });
        public static readonly IReadOnlyList<int> RenderScales = Array.AsReadOnly(new[] { 50, 67, 75, 85, 100, 125, 150 });
        public static readonly IReadOnlyList<int> SampleCounts = Array.AsReadOnly(new[] { 1, 2, 4, 8 });

        public FullScreenMode Mode;
        public Vector2Int Size;
        public bool VSync;
        public int FrameLimit;
        public int RenderScale;
        public int TextureLimit;
        public int Samples;
        public ShadowDetail Shadows;

        public GraphicsPreset Preset
        {
            get
            {
                foreach (var preset in Presets)
                {
                    var match = this;
                    match.SetPreset(preset);
                    if (Equals(match))
                    {
                        return preset;
                    }
                }

                return GraphicsPreset.Custom;
            }
        }

        public static readonly IReadOnlyList<GraphicsPreset> Presets =
            Array.AsReadOnly(new[] { GraphicsPreset.Low, GraphicsPreset.Medium, GraphicsPreset.High });

        public static GraphicsOptions Defaults(FullScreenMode mode, Vector2Int size)
        {
            var options = new GraphicsOptions { Mode = mode, Size = size };
            options.SetPreset(GraphicsPreset.High);
            return options;
        }

        // A quality preset leaves the display and frame pacing alone.
        public void SetPreset(GraphicsPreset preset)
        {
            (RenderScale, TextureLimit, Samples, Shadows) = preset switch
            {
                GraphicsPreset.Low => (75, 2, 1, ShadowDetail.Low),
                GraphicsPreset.Medium => (100, 1, 2, ShadowDetail.Medium),
                GraphicsPreset.High => (100, 0, 4, ShadowDetail.High),
                _ => throw new ArgumentOutOfRangeException(nameof(preset))
            };
        }

        public bool SameDisplay(GraphicsOptions other)
        {
            return Mode == other.Mode && Size == other.Size;
        }

        public static bool TryRead(string json, out GraphicsOptions options)
        {
            options = default;
            if (string.IsNullOrEmpty(json))
            {
                return false;
            }

            try
            {
                options = JsonUtility.FromJson<GraphicsOptions>(json);
            }
            catch (ArgumentException)
            {
                return false;
            }

            return FrameLimits.Contains(options.FrameLimit)
                && RenderScales.Contains(options.RenderScale)
                && SampleCounts.Contains(options.Samples)
                && options.TextureLimit is >= 0 and <= 2
                && Enum.IsDefined(typeof(ShadowDetail), options.Shadows);
        }
    }
}
