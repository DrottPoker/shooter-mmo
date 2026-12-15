using Mmorpg.Client.Core;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Mmorpg.Client.Worlds
{
    // One instance per World, with no writes to the shared material, pipeline assets or camera.
    public sealed class WorldSky
    {
        private static readonly int Sun = Shader.PropertyToID("_WorldSun");
        private static readonly int Moon = Shader.PropertyToID("_WorldMoon");
        private static readonly int Zenith = Shader.PropertyToID("_WorldZenith");
        private static readonly int Horizon = Shader.PropertyToID("_WorldHorizon");
        private static readonly int Glow = Shader.PropertyToID("_WorldGlow");
        private static readonly int CloudLight = Shader.PropertyToID("_WorldCloudLight");
        private static readonly int CloudShade = Shader.PropertyToID("_WorldCloudShade");
        private static readonly int Coverage = Shader.PropertyToID("_WorldCloudCoverage");
        private static readonly int CloudNoise = Shader.PropertyToID("_WorldCloudNoise");
        private static readonly int WaterWeather = Shader.PropertyToID("_WorldWaterWeather");
        private static readonly int SkyActive = Shader.PropertyToID("_WorldSkyActive");
        private readonly TimeOfDayProfile profile;
        private readonly Material sky;
        private readonly Volume volume;
        private readonly VolumeProfile effects;
        private readonly Bloom bloom;
        private readonly Texture2D noise;
        private bool visible;

        public WorldSky(TimeOfDayProfile profile, GameObject owner)
        {
            this.profile = profile;
            sky = new Material(profile.skyShader) { name = "World sky", hideFlags = HideFlags.DontSave };
            noise = CreateNoise();
            effects = ScriptableObject.CreateInstance<VolumeProfile>();
            bloom = effects.Add<Bloom>();
            bloom.threshold.Override(1.05f);
            bloom.scatter.Override(0.65f);
            volume = owner.AddComponent<Volume>();
            volume.enabled = false;
            volume.isGlobal = true;
            volume.sharedProfile = effects;
        }

        public void Apply(float hour, Vector3 sun, Vector3 moon, float cloudTurns)
        {
            if (!visible || RenderSettings.skybox != sky)
            {
                visible = true;
                RenderSettings.ambientMode = AmbientMode.Trilight;
                RenderSettings.ambientIntensity = 1f;
                RenderSettings.skybox = sky;
                Shader.SetGlobalTexture(CloudNoise, noise);
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogStartDistance = 36f;
            }

            var colors = profile.Evaluate(hour);
            var main = RenderSettings.sun;
            if (main != null)
            {
                // Both discs cross the horizon in twilight. Fade out the old shadow before
                // reversing the one light, and keep the grazing angle safe for shadow cascades.
                var source = sun.y >= 0f ? sun : moon;
                float weight = Mathf.SmoothStep(0f, 1f, Mathf.Abs(sun.y) / 0.075f);
                source.y = Mathf.Max(source.y, 0.055f);
                main.transform.rotation = Quaternion.LookRotation(-source);
                main.color = colors.direct;
                main.intensity = colors.intensity * weight;
            }

            RenderSettings.ambientSkyColor = Color.Lerp(colors.ambient, colors.horizon, 0.19f);
            RenderSettings.ambientEquatorColor = colors.ambient;
            RenderSettings.ambientGroundColor = Color.Lerp(colors.ambient, Color.black, 0.28f);
            RenderSettings.reflectionIntensity = colors.reflection;
            RenderSettings.fogColor = Color.Lerp(colors.horizon, colors.ambient, 0.18f);
            RenderSettings.fogEndDistance = colors.fogEnd;

            Shader.SetGlobalFloat(SkyActive, 1f);
            Shader.SetGlobalVector(Sun, new Vector4(sun.x, sun.y, sun.z, cloudTurns));
            Shader.SetGlobalVector(Moon, moon);
            Shader.SetGlobalVector(Zenith, colors.zenith.linear);
            Shader.SetGlobalVector(Horizon, colors.horizon.linear);
            Shader.SetGlobalVector(Glow, colors.glow.linear);
            Shader.SetGlobalVector(CloudLight, colors.cloudLight.linear);
            Shader.SetGlobalVector(CloudShade, colors.cloudShade.linear);
            Shader.SetGlobalFloat(Coverage, profile.cloudCoverage);
            Shader.SetGlobalVector(WaterWeather, new Vector4(profile.waterWind, profile.waterRain, 0f, 0f));
            bloom.intensity.Override(profile.bloom);
            volume.enabled = profile.bloom > 0f && UniversalRenderPipeline.asset != null && UniversalRenderPipeline.asset.supportsHDR;
        }

        public void Hide()
        {
            if (visible)
            {
                visible = false;
                Shader.SetGlobalFloat(SkyActive, 0f);
                Shader.SetGlobalTexture(CloudNoise, null);
            }

            if (volume != null)
            {
                volume.enabled = false;
            }
        }

        public void Release()
        {
            Hide();
            Object.Destroy(volume);
            Object.Destroy(bloom);
            Object.Destroy(effects);
            Object.Destroy(sky);
            Object.Destroy(noise);
        }

        // Two independent, tileable value-noise fields. Bilinear filtering supplies the
        // interpolation for each octave, and mipmaps soften the clouds at the horizon.
        private static Texture2D CreateNoise()
        {
            const int size = 256;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true, true)
            {
                name = "World sky noise",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear
            };
            var values = texture.GetPixelData<uint>(0);
            uint state = 0x285ac173;
            for (int i = 0; i < values.Length; i++)
            {
                state ^= state << 13;
                state ^= state >> 17;
                state ^= state << 5;
                values[i] = state;
            }

            texture.Apply(true, true);
            return texture;
        }
    }
}
