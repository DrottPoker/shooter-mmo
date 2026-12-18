#if MMORPG_CROWD_BENCHMARK && !UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace Mmorpg.Client.Tests.PlayMode
{
    // The local benchmark has no Editor connection. Run the same coroutine, including its
    // assertions and cleanup, then signal success only after the final checks have returned.
    public sealed class CrowdBenchmarkRunner : MonoBehaviour
    {
        private bool failed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Launch()
        {
            var host = new GameObject(nameof(CrowdBenchmarkRunner));
            DontDestroyOnLoad(host);
            host.AddComponent<CrowdBenchmarkRunner>();
        }

        private IEnumerator Start()
        {
            var folder = Environment.GetEnvironmentVariable("MMORPG_CROWD_RESULTS");
            if (Debug.isDebugBuild || !Directory.Exists(folder))
            {
                Application.Quit(1);
                yield break;
            }

            Application.logMessageReceived += OnMessage;
            yield return new LiveStackCrowdPlayModeTests().TheClientShowsTheCrowdAndRecordsItsFrames();
            Application.logMessageReceived -= OnMessage;
            if (!failed)
            {
                File.WriteAllText(Path.Combine(folder, "crowd.passed"), "Passed");
            }

            Application.Quit(failed ? 1 : 0);
        }

        private void OnMessage(string message, string stackTrace, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Assert)
            {
                failed = true;
                Application.Quit(1);
            }
        }
    }
}
#endif
