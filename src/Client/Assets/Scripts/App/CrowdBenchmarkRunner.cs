#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
using System;
using System.Collections;
using System.Globalization;
using System.IO;
using Mmorpg.Client.Api;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Worlds;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace Mmorpg.Client.App
{
    // A standalone player has no test runner. Use the same account setup, real join and frame recorder.
    public sealed class CrowdBenchmarkRunner : MonoBehaviour
    {
        private bool failed;

#if MMORPG_CROWD_BENCHMARK && !UNITY_EDITOR
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Launch()
        {
            var host = new GameObject(nameof(CrowdBenchmarkRunner));
            DontDestroyOnLoad(host);
            host.AddComponent<CrowdBenchmarkRunner>();
        }
#endif

        private IEnumerator Start()
        {
            Application.logMessageReceived += OnMessage;
            var folder = Environment.GetEnvironmentVariable("MMORPG_CROWD_RESULTS");
            var label = Environment.GetEnvironmentVariable("MMORPG_CROWD_LABEL");
            if (Debug.isDebugBuild || !Directory.Exists(folder) || string.IsNullOrEmpty(label)
                || label != Path.GetFileName(label)
                || !int.TryParse(Environment.GetEnvironmentVariable("MMORPG_CROWD_BOTS"), out var count)
                || count < 1 || count > 1000
                || !int.TryParse(Environment.GetEnvironmentVariable("MMORPG_CROWD_SECONDS"), out var seconds)
                || seconds < 1)
            {
                Application.Quit(1);
                yield break;
            }

            Screen.SetResolution(1920, 1080, FullScreenMode.Windowed);
            yield return null;
            var client = FindAnyObjectByType<ClientBootstrap>();
            var deadline = Time.realtimeSinceStartup + 60f;
            while (!client.IsContentReady)
            {
                Require(Time.realtimeSinceStartup < deadline, "Client content timed out.");
                yield return null;
            }

            var hub = client.GetComponent<RealtimeSimulationClient>();
            var session = client.Session;
            var url = session.Settings.GameServiceBaseUrl;
            Require(url == "http://localhost:5000", "Only the local test stack is supported.");
            using (var api = new ApiClient(10))
            {
                AuthResponse account = null;
                CharacterResponse character = null;
                yield return LiveStackAccount.CreateAccountAndCharacter(api, url, "Crowd", (auth, created) =>
                {
                    account = auth;
                    character = created;
                });
                ShardResponse[] shards = null;
                yield return api.GetShards(url, value => shards = value, _ => shards = null);
                Require(shards != null, "Could not read the shard list.");
                var shard = Array.Find(shards, candidate => candidate.id == "local-shard-2");
                Require(shard != null && shard.isOnline, "Stress arena unavailable.");
                Require(WorldSceneCatalog.TryResolveScene(shard.worldId, out var scene, out var error), error);
                session.SignIn(account);
                session.Select(character, shard);
                WorldJoinResult join = null;
                yield return new WorldJoin(session, api, hub.Session).Run(
                    character.id, character.name, shard.id, shard.worldId, ticket => true, value => join = value);
                Require(join.Status == WorldJoinStatus.Joined, "Failed to join the stress arena.");
                session.EnterWorld(join.Session);
                var load = ClientSceneLoader.LoadWorldScene(scene);
                yield return load;
                Require(load.Status == AsyncOperationStatus.Succeeded, "World scene failed to load.");
            }

            var world = FindAnyObjectByType<WorldSceneContext>();
            var loaded = Time.realtimeSinceStartup;
            while (world.LocalPlayer == null || !world.LocalPlayer.IsServerAuthoritative || Shown(world) != count)
            {
                Require(hub.Session.IsJoined && Time.realtimeSinceStartup - loaded < 120f, "Incomplete crowd.");
                yield return null;
            }

            var result = new Result
            {
                expectedBots = count,
                fewestShownBots = count,
                crowdShownSeconds = Time.realtimeSinceStartup - loaded
            };
            var measurements = client.Measurements;
            measurements.StartRecording("crowd-" + label, 5f);
            result.recordingStartUtc = Utc();
            var end = Time.realtimeSinceStartup + seconds;
            var nextCount = Time.realtimeSinceStartup + 1f;
            do
            {
                yield return null;
                if (Time.realtimeSinceStartup >= nextCount)
                {
                    result.fewestShownBots = Mathf.Min(result.fewestShownBots, Shown(world));
                    nextCount += 1f;
                }
            }
            while (Time.realtimeSinceStartup < end);

            result.summary = measurements.StopRecording();
            result.recordingEndUtc = Utc();
            result.fewestShownBots = Mathf.Min(result.fewestShownBots, Shown(world));
            Require(!failed && hub.Session.IsJoined && result.fewestShownBots == count, "The crowd shrank or disconnected.");
            result.ownerSnapshotsPerSecond = result.summary.ownerSnapshotFrames / result.summary.durationSeconds;
            File.WriteAllText(Path.Combine(folder, "crowd-" + label + ".json"), JsonUtility.ToJson(result, true));
            hub.Session.Abort();
            session.LeaveWorld(session.ActiveSimulationSession.simulationSessionId);
            File.WriteAllText(Path.Combine(folder, "crowd.passed"), "Passed");
            Application.Quit(failed ? 1 : 0);
        }

        private static int Shown(WorldSceneContext world)
        {
            var shown = 0;
            foreach (var view in world.RemotePlayers)
            {
                if (view != null && view.IsDevelopmentBot && view.Body != null)
                {
                    shown++;
                }
            }

            return shown;
        }

        private static string Utc() => DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);

        private static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private void OnMessage(string message, string stackTrace, LogType type)
        {
            if (type == LogType.Exception || type == LogType.Assert)
            {
                failed = true;
                Application.Quit(1);
            }
        }

        [Serializable]
        private sealed class Result
        {
#if ENABLE_IL2CPP
            public string runtime = "IL2CPP";
#else
            public string runtime = "Mono";
#endif
            public string platform = "standalone release";
            public bool developmentBuild = Debug.isDebugBuild;
            public int expectedBots;
            public int fewestShownBots;
            public float crowdShownSeconds;
            public int screenWidth = Screen.width;
            public int screenHeight = Screen.height;
            public string graphicsDevice = SystemInfo.graphicsDeviceName;
            public string processor = SystemInfo.processorType;
            public string qualityLevel = QualitySettings.names[QualitySettings.GetQualityLevel()];
            public int vSyncCount = QualitySettings.vSyncCount;
            public int targetFrameRate = Application.targetFrameRate;
            public float ownerSnapshotsPerSecond;
            public float allocatedMegabytes = Profiler.GetTotalAllocatedMemoryLong() / (1024f * 1024f);
            public float reservedMegabytes = Profiler.GetTotalReservedMemoryLong() / (1024f * 1024f);
            public float managedHeapMegabytes = Profiler.GetMonoUsedSizeLong() / (1024f * 1024f);
            public bool standing = true;
            public string recordingStartUtc;
            public string recordingEndUtc;
            public ClientMeasurementRecord summary;
        }
    }
}
#endif
