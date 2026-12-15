using UnityEngine;
using UnityEngine.Rendering;

namespace Mmorpg.Client.Gameplay
{
    // The lighting of a scene that a place changes: the ambient light, the reflection intensity,
    // the fog, and the sun's rotation, color, and intensity. WorldPlaceEnvironment captures it as
    // the scene's original state before the day cycle or an underground place takes over.
    public struct SceneLighting
    {
        private Material skybox;
        private AmbientMode ambientMode;
        private Color ambientSky;
        private Color ambientEquator;
        private Color ambientGround;
        private float ambientIntensity;
        private SphericalHarmonicsL2 ambientProbe;
        private float reflectionIntensity;
        private bool fog;
        private FogMode fogMode;
        private Color fogColor;
        private float fogStart;
        private float fogEnd;
        private float fogDensity;
        private Light sun;
        private Quaternion sunRotation;
        private Color sunColor;
        private float sunIntensity;

        // The lighting of RenderSettings and its sun now.
        public static SceneLighting Capture()
        {
            var sun = RenderSettings.sun;
            return new SceneLighting
            {
                skybox = RenderSettings.skybox,
                ambientMode = RenderSettings.ambientMode,
                ambientSky = RenderSettings.ambientSkyColor,
                ambientEquator = RenderSettings.ambientEquatorColor,
                ambientGround = RenderSettings.ambientGroundColor,
                ambientIntensity = RenderSettings.ambientIntensity,
                ambientProbe = RenderSettings.ambientProbe,
                reflectionIntensity = RenderSettings.reflectionIntensity,
                fog = RenderSettings.fog,
                fogMode = RenderSettings.fogMode,
                fogColor = RenderSettings.fogColor,
                fogStart = RenderSettings.fogStartDistance,
                fogEnd = RenderSettings.fogEndDistance,
                fogDensity = RenderSettings.fogDensity,
                sun = sun,
                sunRotation = sun != null ? sun.transform.rotation : Quaternion.identity,
                sunColor = sun != null ? sun.color : Color.white,
                sunIntensity = sun != null ? sun.intensity : 1f
            };
        }

        // Writes the captured values back, to the sun that was captured.
        public void Restore()
        {
            RenderSettings.skybox = skybox;
            RenderSettings.ambientMode = ambientMode;
            RenderSettings.ambientSkyColor = ambientSky;
            RenderSettings.ambientEquatorColor = ambientEquator;
            RenderSettings.ambientGroundColor = ambientGround;
            RenderSettings.ambientIntensity = ambientIntensity;
            RenderSettings.ambientProbe = ambientProbe;
            RenderSettings.reflectionIntensity = reflectionIntensity;
            RenderSettings.fog = fog;
            RenderSettings.fogMode = fogMode;
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogStartDistance = fogStart;
            RenderSettings.fogEndDistance = fogEnd;
            RenderSettings.fogDensity = fogDensity;
            if (sun != null)
            {
                sun.transform.rotation = sunRotation;
                sun.color = sunColor;
                sun.intensity = sunIntensity;
            }
        }
    }
}
