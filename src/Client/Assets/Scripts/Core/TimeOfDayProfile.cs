using System;
using UnityEngine;

namespace Mmorpg.Client.Core
{
    // One art-directed palette for the sky, distant haze, water and the playable foreground.
    [CreateAssetMenu(menuName = "MMORPG/Time of Day Profile")]
    public sealed class TimeOfDayProfile : ScriptableObject
    {
        public Shader skyShader;
        [Range(0f, 1f)] public float cloudCoverage = 0.32f;
        [Range(0f, 1f)] public float bloom = 0.17f;
        [Range(0f, 2f)] public float waterWind = 1f;
        [Range(0f, 1f)] public float waterRain;
        public Palette[] keys;

        [Serializable]
        public struct Palette
        {
            [Range(0, 24)] public float hour;
            public Color zenith;
            public Color horizon;
            public Color glow;
            public Color cloudLight;
            public Color cloudShade;
            public Color ambient;
            public Color direct;
            [Min(0)] public float intensity;
            [Min(80)] public float fogEnd;
            [Range(0, 1)] public float reflection;

            public static Palette Blend(Palette from, Palette to, float t)
            {
                return new Palette
                {
                    hour = Mathf.Lerp(from.hour, to.hour, t),
                    zenith = Color.Lerp(from.zenith, to.zenith, t),
                    horizon = Color.Lerp(from.horizon, to.horizon, t),
                    glow = Color.Lerp(from.glow, to.glow, t),
                    cloudLight = Color.Lerp(from.cloudLight, to.cloudLight, t),
                    cloudShade = Color.Lerp(from.cloudShade, to.cloudShade, t),
                    ambient = Color.Lerp(from.ambient, to.ambient, t),
                    direct = Color.Lerp(from.direct, to.direct, t),
                    intensity = Mathf.Lerp(from.intensity, to.intensity, t),
                    fogEnd = Mathf.Lerp(from.fogEnd, to.fogEnd, t),
                    reflection = Mathf.Lerp(from.reflection, to.reflection, t)
                };
            }
        }

        // Keys wrap across midnight. Interpolate the artist's sRGB values before converting to linear.
        public Palette Evaluate(float hour)
        {
            int next = 0;
            while (next < keys.Length && keys[next].hour <= hour)
            {
                next++;
            }

            var a = keys[next == 0 ? keys.Length - 1 : next - 1];
            var b = keys[next == keys.Length ? 0 : next];
            float start = next == 0 ? a.hour - 24f : a.hour;
            float end = next == keys.Length ? b.hour + 24f : b.hour;
            return Palette.Blend(a, b, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(start, end, hour)));
        }
    }
}
