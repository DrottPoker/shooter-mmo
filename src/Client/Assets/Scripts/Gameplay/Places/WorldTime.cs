using System;
using UnityEngine;

namespace Mmorpg.Client.Gameplay
{
    // Seconds since the World's midnight. Reduce the server timestamp before converting to float.
    public static class WorldTime
    {
        public const int Period = 75 * 60;
        public const int MinutesPerDay = 24 * 60;
        private const int CloudPeriod = 12 * 60 * 60;

        // The disc is just above the horizon at these preview times.
        public const int Sunrise = 840;
        public const int Sunset = Period - Sunrise;

        // The clock and its slider use the same phase boundaries in opposite directions.
        private static readonly (float Seconds, float Hour)[] Phases =
        {
            (0f, 0f),
            (7.5f * 60f, 4.5f),
            (17.5f * 60f, 7.5f),
            (57.5f * 60f, 16.5f),
            (67.5f * 60f, 19.5f),
            (Period, 24f)
        };

        public static double CycleSeconds(long serverMilliseconds, double elapsed)
        {
            return WrappedSeconds(serverMilliseconds, elapsed, Period);
        }

        // Half a degree per real minute, independent of the lighting preview.
        public static float CloudTurns(long serverMilliseconds, double elapsed)
        {
            return (float)(WrappedSeconds(serverMilliseconds, elapsed, CloudPeriod) / CloudPeriod);
        }

        private static double WrappedSeconds(long serverMilliseconds, double elapsed, int period)
        {
            double seconds = (serverMilliseconds % (period * 1000L)) * 0.001 + elapsed;
            return seconds - Math.Floor(seconds / period) * period;
        }

        public static float Hour(float seconds)
        {
            for (int i = 1; i < Phases.Length; i++)
            {
                var end = Phases[i];
                if (seconds <= end.Seconds)
                {
                    var start = Phases[i - 1];
                    return Mathf.Lerp(start.Hour, end.Hour, Mathf.InverseLerp(start.Seconds, end.Seconds, seconds));
                }
            }

            return 24f;
        }

        public static int Minute(float seconds)
        {
            // Round off float error at exact minute boundaries after moving the slider.
            return Mathf.FloorToInt(Hour(seconds) * 60f + 0.0002f) % MinutesPerDay;
        }

        public static float SecondsAtMinute(int minute)
        {
            float hour = ((minute % MinutesPerDay + MinutesPerDay) % MinutesPerDay) / 60f;
            for (int i = 1; i < Phases.Length; i++)
            {
                var end = Phases[i];
                if (hour <= end.Hour)
                {
                    var start = Phases[i - 1];
                    return Mathf.Lerp(start.Seconds, end.Seconds, Mathf.InverseLerp(start.Hour, end.Hour, hour));
                }
            }

            return 0f;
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
