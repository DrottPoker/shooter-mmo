using Mmorpg.Client.Worlds;
using UnityEngine;
using UnityEngine.Rendering;

namespace Mmorpg.Client.Gameplay
{
    // How an underground place is lit: a black background, black fog that ends sight, a faint cool
    // light from straight above that gives bodies their shadow, and a faint warm light around the
    // player's own character, as Buildings And Underground in docs/GAME_DESIGN.md decides. The
    // values are tuned by eye in the keep's cellar, so that a character away from every lamp still
    // reads against the floor; the fog's end follows the proposed 70 m sight.
    public static class UndergroundEnvironment
    {
        public static readonly Color Background = Color.black;

        public static readonly Color FogColor = Color.black;
        public const float FogStartDistance = 35f;
        public const float FogEndDistance = 70f;

        public static readonly Color Ambient = new Color(0.55f, 0.59f, 0.70f);
        public const float ReflectionIntensity = 0f;

        // The sun stays the one shadow-casting directional light and points straight down.
        public static readonly Quaternion SunRotation = Quaternion.Euler(90f, 0f, 0f);
        public static readonly Color SunColor = new Color(0.62f, 0.70f, 0.85f);
        public const float SunIntensity = 0.7f;

        // The point light that goes with the player's character, without shadows, above its head
        // so that it lights the body and the floor around it and not only the crown.
        public static readonly Color OwnLightColor = new Color(1.00f, 0.86f, 0.68f);
        public const float OwnLightRange = 10f;
        public const float OwnLightIntensity = 1.6f;
        public const float OwnLightHeight = 2.6f;

        // Sets RenderSettings and the scene's sun to the underground values. The sun keeps its
        // shadows and stays RenderSettings.sun; the camera's clear and the own light are the
        // caller's.
        public static void Apply(UndergroundAtmosphere atmosphere = UndergroundAtmosphere.Default)
        {
            var mineral = atmosphere == UndergroundAtmosphere.Mineral;
            var ambient = mineral ? new Color(0.32f, 0.48f, 0.62f) : Ambient;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = ambient;

            // The probe that Unity derives from a flat ambient color in the project's linear color
            // space, set here so that the frame that first draws the place already has it.
            var probe = new SphericalHarmonicsL2();
            probe.AddAmbientLight(ambient.linear);
            RenderSettings.ambientProbe = probe;
            RenderSettings.reflectionIntensity = ReflectionIntensity;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = FogColor;
            RenderSettings.fogStartDistance = mineral ? 12f : FogStartDistance;
            RenderSettings.fogEndDistance = mineral ? 42f : FogEndDistance;
            var sun = RenderSettings.sun;
            if (sun != null)
            {
                sun.transform.rotation = SunRotation;
                sun.color = mineral ? new Color(0.42f, 0.84f, 0.89f) : SunColor;
                sun.intensity = mineral ? 0.5f : SunIntensity;
            }
        }
    }
}
