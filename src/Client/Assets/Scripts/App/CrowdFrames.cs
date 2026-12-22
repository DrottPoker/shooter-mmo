#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
using System;
using System.Collections.Generic;
using Mmorpg.Client.Gameplay;
using UnityEngine;
using UnityEngine.Profiling;

namespace Mmorpg.Client.App
{
    // Record the same windows in Play Mode and the standalone benchmark.
    public sealed class CrowdFrames
    {
        private readonly MeasurementSamples frames = new MeasurementSamples();
        private readonly MeasurementSamples cpu = new MeasurementSamples();
        private readonly MeasurementSamples gpu = new MeasurementSamples();
        private readonly FrameTiming[] timing = new FrameTiming[1];
        private readonly List<float> milliseconds = new List<float>(4096);
        private readonly int collections = GC.CollectionCount(0);
        private readonly double start = Time.realtimeSinceStartupAsDouble;
        private readonly CrowdFrames whole;
        private ulong lastFrame;

        // The frames also count in the window of a whole route, whose percentiles its parts cannot give.
        public CrowdFrames(CrowdFrames whole = null)
        {
            this.whole = whole;
        }

        public void Sample()
        {
            whole?.Sample();
            var ms = Time.unscaledDeltaTime * 1000f;
            if (ms > 0)
            {
                milliseconds.Add(ms);
                frames.Add(ms);
            }
            if (!FrameTimingManager.IsFeatureEnabled())
            {
                return;
            }

            FrameTimingManager.CaptureFrameTimings();
            if (FrameTimingManager.GetLatestTimings(1, timing) == 0 || timing[0].frameStartTimestamp == lastFrame)
            {
                return;
            }

            lastFrame = timing[0].frameStartTimestamp;
            if (timing[0].cpuFrameTime > 0)
            {
                cpu.Add((float)timing[0].cpuFrameTime);
            }
            if (timing[0].gpuFrameTime > 0)
            {
                gpu.Add((float)timing[0].gpuFrameTime);
            }
        }

        public static float LowFps(IReadOnlyList<float> sorted, int perThousand)
        {
            if (sorted.Count == 0)
            {
                return 0;
            }
            var count = (sorted.Count * perThousand + 999) / 1000;
            double sum = 0;
            for (var index = sorted.Count - count; index < sorted.Count; index++)
            {
                sum += sorted[index];
            }
            return (float)(1000d * count / sum);
        }

        public Window End(string name)
        {
            var elapsed = Time.realtimeSinceStartupAsDouble - start;
            milliseconds.Sort();
            return new Window
            {
                phase = name,
                seconds = (float)elapsed,
                framesMs = frames.ToStatistics(),
                cpuMs = cpu.ToStatistics(),
                gpuMs = gpu.ToStatistics(),
                low1Fps = LowFps(milliseconds, 10),
                low01Fps = LowFps(milliseconds, 1),
                stallsOver50Ms = frames.CountAbove(50f),
                collections = GC.CollectionCount(0) - collections,
                heapBytes = Profiler.GetMonoUsedSizeLong(),
                allocatedBytes = Profiler.GetTotalAllocatedMemoryLong(),
                graphicsDriverBytes = Profiler.GetAllocatedMemoryForGraphicsDriver()
            };
        }

        [Serializable]
        public sealed class Window
        {
            public string phase;
            public float seconds;
            public ClientMeasurementStatistics framesMs;
            public ClientMeasurementStatistics cpuMs;
            public ClientMeasurementStatistics gpuMs;
            public float low1Fps;
            public float low01Fps;
            public int stallsOver50Ms;
            public int collections;
            public long heapBytes;
            public long allocatedBytes;
            public long graphicsDriverBytes;
        }
    }
}
#endif
