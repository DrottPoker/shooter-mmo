using System;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // Seconds since the World's midnight. Reduce the server timestamp before converting to float.
    public static class WorldTime
    {
        public const int Period = 75 * 60;
        private const float Dawn = 7.5f * 60f;
        private const float Day = Dawn + 10 * 60;
        private const float Dusk = Day + 40 * 60;
        private const float Night = Dusk + 10 * 60;

        public static double CycleSeconds(long serverMilliseconds, double elapsed)
        {
            double seconds = (serverMilliseconds % (Period * 1000)) * 0.001 + elapsed;
            return seconds - Math.Floor(seconds / Period) * Period;
        }

        public static float Hour(float seconds)
        {
            if (seconds < Dawn)
            {
                return Mathf.Lerp(0f, 4.5f, seconds / Dawn);
            }

            if (seconds < Day)
            {
                return Mathf.Lerp(4.5f, 7.5f, (seconds - Dawn) / (Day - Dawn));
            }

            if (seconds < Dusk)
            {
                return Mathf.Lerp(7.5f, 16.5f, (seconds - Day) / (Dusk - Day));
            }

            if (seconds < Night)
            {
                return Mathf.Lerp(16.5f, 19.5f, (seconds - Dusk) / (Night - Dusk));
            }

            return Mathf.Lerp(19.5f, 24f, (seconds - Night) / (Period - Night));
        }

        // East to west, tilted away from the zenith to keep a direction to shadows at noon.
        public static Vector3 SunDirection(float hour)
        {
            float angle = (hour - 6f) * Mathf.PI / 12f;
            return new Vector3(Mathf.Cos(angle), Mathf.Sin(angle) * 0.8f, -Mathf.Sin(angle) * 0.6f);
        }

        // The lowest orbit shows 17.5 degrees above the horizon. Leave room for the halo.
        public static Vector3 MoonDirection(Vector3 sun)
        {
            const float altitude = 13f * Mathf.Deg2Rad;
            float elevation = -sun.y / 0.8f;
            return new Vector3(-sun.x, elevation * Mathf.Sin(altitude), elevation * Mathf.Cos(altitude));
        }
    }
}
