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
    public sealed partial class CrowdBenchmarkRunner : MonoBehaviour
    {
        // The scored benchmark runs the crowd against its own disposable stack.
        public const string IsolatedRole = "Crowd";

        private ClientBootstrap client;
        private RealtimeSimulationClient hub;
        private WorldSceneContext world;
        private bool failed;
        // Where the isolated run learns that the client failed in the game and not before it.
        private string failure;

        public void Initialize(ClientBootstrap bootstrap, RealtimeSimulationClient simulation)
        {
            client = bootstrap;
            hub = simulation;
        }

        private void OnDestroy()
        {
            Application.logMessageReceived -= OnMessage;
        }

#if !UNITY_EDITOR
        private IEnumerator Start() => Run();
#endif

        public IEnumerator Run()
        {
            Application.logMessageReceived += OnMessage;
            var folder = Environment.GetEnvironmentVariable("MMORPG_CROWD_RESULTS");
            var role = Environment.GetEnvironmentVariable("MMORPG_BENCHMARK_ROLE");
            if (role == "BenchA" || role == "BenchB")
            {
                yield return Integrated(folder, role);
                yield break;
            }
            var label = Environment.GetEnvironmentVariable("MMORPG_CROWD_LABEL");
            var mode = Environment.GetEnvironmentVariable("MMORPG_CROWD_ROUTE");
            var route = mode == "1" || mode == "check";
            if ((!Application.isEditor && Debug.isDebugBuild) || !Directory.Exists(folder) || string.IsNullOrEmpty(label)
                || label != Path.GetFileName(label)
                || !int.TryParse(Environment.GetEnvironmentVariable("MMORPG_CROWD_BOTS"), out var count)
                || count < 1 || count > 2000
                || !int.TryParse(Environment.GetEnvironmentVariable("MMORPG_CROWD_SECONDS"), out var seconds)
                || seconds < 1)
            {
                throw new InvalidOperationException("Invalid crowd benchmark settings.");
            }

            _ = int.TryParse(Environment.GetEnvironmentVariable("MMORPG_CROWD_MOBS"), out var mobs);
            if (!Application.isEditor)
            {
                Screen.SetResolution(1920, 1080, FullScreenMode.Windowed);
            }
            var path = Path.Combine(folder, "crowd-" + label);
            string worldScene;
            float worldLoadSeconds;
            var stamp = Mmorpg.Client.Core.ClientBuildInfo.Load().Stamp;
            yield return null;
            var deadline = Time.realtimeSinceStartup + 60f;
            while (!client.IsContentReady)
            {
                Require(Time.realtimeSinceStartup < deadline, "Client content timed out.");
                yield return null;
            }

            var session = client.Session;
            var url = session.Settings.DirectoryServiceBaseUrl;
            Require(url == (role == IsolatedRole ? "http://127.0.0.1:5500" : "http://localhost:5000"),
                "Only the local test stack is supported.");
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
                var shard = Array.Find(shards, candidate => candidate.id == (route ? "local-shard-1" : "local-shard-2"));
                Require(shard != null && shard.isOnline, "Benchmark shard unavailable.");
                if (route)
                {
                    Require(shard.worldId == "development-world-2", "Route requires Development World 2.");
                    File.WriteAllText(path + "-sword.request", Guid.Parse(character.id).ToString("D"));
                    yield return Until(() => File.Exists(path + "-sword.done"), "Offline equipment grant", 60);
                }
                Require(WorldSceneCatalog.TryResolveScene(shard.worldId, out var scene, out var error), error);
                session.SignIn(account);
                session.Select(character, shard);
                WorldJoinResult join = null;
                yield return new WorldJoin(session, api, hub.Session).Run(
                    character.id, character.name, shard.id, shard.worldId, ticket => true, value => join = value);
                Require(join.Status == WorldJoinStatus.Joined, "Failed to join the stress arena.");
                failure = role == IsolatedRole ? Path.Combine(folder, "crowd.failed") : null;
                session.EnterWorld(join.Session);
                var start = Time.realtimeSinceStartup;
                var load = ClientSceneLoader.LoadWorldScene(scene);
                yield return load;
                Require(load.Status == AsyncOperationStatus.Succeeded, "World scene failed to load.");
                worldLoadSeconds = Time.realtimeSinceStartup - start;
                worldScene = scene;
            }

            var loaded = Time.realtimeSinceStartup;
            var arrival = new CrowdFrames();
            do
            {
                if (failed || !hub.Session.IsJoined || Time.realtimeSinceStartup - loaded >= 120)
                {
                    throw new InvalidOperationException("Incomplete crowd, " + (world == null ? 0 : Shown(world)) + " of " + count +
                        " bots and " + ShownMobs() + " of " + mobs + " Mobs shown.");
                }
                yield return null;
                arrival.Sample();
            }
            while (!Ready(count) || ShownMobs() < mobs);
            windows.Add(arrival.End("arrival"));
            // Capture memory and graphics settings with the full crowd present.
            var result = new CrowdResult
            {
                expectedBots = count,
                fewestShownBots = count,
                fewestShownMobs = ShownMobs(),
                diagnosticOnly = mode == "check",
                commit = stamp.Commit,
                treeDirty = stamp.Dirty,
                scene = worldScene,
                worldLoadSeconds = worldLoadSeconds,
                crowdShownSeconds = Time.realtimeSinceStartup - loaded,
                platform = Application.isEditor ? "Editor Play Mode" : "standalone release"
            };
            Require(hub.Session.IsJoined, "Crowd disconnected.");
            var standing = new CrowdFrames();
            var measurements = client.Measurements;
            measurements.StartRecording("crowd-" + label, 5f);
            result.recordingStartUtc = Utc();
            var end = Time.realtimeSinceStartup + seconds;
            var nextCount = Time.realtimeSinceStartup + 1f;
            do
            {
                yield return null;
                standing.Sample();
                if (Time.realtimeSinceStartup >= nextCount)
                {
                    result.fewestShownBots = Mathf.Min(result.fewestShownBots, Shown(world));
                    result.fewestShownMobs = Mathf.Min(result.fewestShownMobs, ShownMobs());
                    nextCount += 1f;
                }
            }
            while (Time.realtimeSinceStartup < end);

            result.summary = measurements.StopRecording();
            result.recordingEndUtc = Utc();
            result.fewestShownBots = Mathf.Min(result.fewestShownBots, Shown(world));
            Require(!failed && hub.Session.IsJoined && result.fewestShownBots == count, "The crowd shrank or disconnected.");
            result.ownerSnapshotsPerSecond = result.summary.ownerSnapshotFrames / result.summary.durationSeconds;
            windows.Add(standing.End("standing"));
            if (route)
            {
                yield return Town(path, result);
            }
            if (int.TryParse(Environment.GetEnvironmentVariable("MMORPG_CROWD_MEMORY_CYCLES"), out var cycles) && cycles > 0)
            {
                Require(cycles <= 5, "Too many crowd cycles.");
                result.memory = new MemorySample[1 + 2 * cycles];
                result.memory[0] = SampleMemory("with the crowd", count);
                for (var cycle = 1; cycle <= cycles; cycle++)
                {
                    var prefix = path + "-" + cycle;
                    yield return ChangeCrowd(prefix + "-depart", 0);
                    result.memory[2 * cycle - 1] = SampleMemory("crowd gone " + cycle, 0);
                    yield return ChangeCrowd(prefix + "-return", count);
                    result.memory[2 * cycle] = SampleMemory("crowd back " + cycle, count);
                }
            }

            if (route)
            {
                yield return Combat(path, result);
            }
            result.phases = windows.ToArray();
            Require(!failed && hub.Session.IsJoined, "Crowd run failed.");
            File.WriteAllText(path + ".json", JsonUtility.ToJson(result, true));
            hub.Session.Abort();
            session.LeaveWorld(session.ActiveSimulationSession.simulationSessionId);
            failure = null;
            File.WriteAllText(Path.Combine(folder, "crowd.passed"), "Passed");
            if (!Application.isEditor)
            {
                Application.Quit(failed ? 1 : 0);
            }
        }

        private IEnumerator ChangeCrowd(string request, int expected)
        {
            var timing = new CrowdFrames();
            File.WriteAllText(request + ".request", Utc());
            var deadline = Time.realtimeSinceStartup + 180f;
            var nextCheck = 0f;
            while (true)
            {
                Require(hub.Session.IsJoined && Time.realtimeSinceStartup < deadline, "Crowd change timed out.");
                if (Time.realtimeSinceStartup >= nextCheck)
                {
                    if (File.Exists(request + ".done") && CountBots(world, false) == expected && Shown(world) == expected)
                    {
                        break;
                    }
                    nextCheck = Time.realtimeSinceStartup + 0.1f;
                }
                yield return null;
                timing.Sample();
            }
            windows.Add(timing.End((expected == 0 ? "departure-" : "return-") + windows.Count));

            // Allow time for the mesh grace period and delayed graphics buffer release.
            yield return new WaitForSecondsRealtime(expected == 0 ? 10f : 5f);
        }

        private MemorySample SampleMemory(string moment, int expected)
        {
            var known = CountBots(world, false);
            Require(!failed && hub.Session.IsJoined && known == expected && Shown(world) == expected,
                "Unexpected crowd during memory sampling.");
            var counts = world.GetBenchmarkBodyCounts();
            return new MemorySample
            {
                utc = Utc(),
                moment = moment,
                knownBots = known,
                bodyMeshes = counts.meshes,
                bodyMaterials = counts.materials,
                bodyGarments = counts.garments,
                bodyAttachments = counts.attachments
            };
        }

        private static int Shown(WorldSceneContext world) => CountBots(world, true);

        private static int CountBots(WorldSceneContext world, bool requireBody)
        {
            var count = 0;
            foreach (var view in world.RemotePlayers)
            {
                if (view != null && view.IsDevelopmentBot && (!requireBody || view.Body != null))
                {
                    count++;
                }
            }

            return count;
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
                // The first cause wins. A refused request sets the flag before its check throws.
                if (failure != null && !File.Exists(failure))
                {
                    File.WriteAllText(failure, message);
                }
                failed = true;
                if (!Application.isEditor)
                {
                    Application.Quit(1);
                }
            }
        }

        [Serializable]
        private sealed class MemorySample
        {
            public string utc;
            public string moment;
            public int knownBots;
            public int bodyMeshes;
            public int bodyMaterials;
            public int bodyGarments;
            public int bodyAttachments;
            public float allocatedMegabytes = Profiler.GetTotalAllocatedMemoryLong() / (1024f * 1024f);
            public float reservedMegabytes = Profiler.GetTotalReservedMemoryLong() / (1024f * 1024f);
            public float managedHeapMegabytes = Profiler.GetMonoUsedSizeLong() / (1024f * 1024f);
        }

        // Every standalone measurement records these. An unmeasured field never appears with a default.
        [Serializable]
        private class Result
        {
#if ENABLE_IL2CPP
            public string runtime = "IL2CPP";
#else
            public string runtime = "Mono";
#endif
            public string platform = "standalone release";
            public string scene;
            public string commit;
            public bool treeDirty;
            public CrowdFrames.Window[] phases;
            public bool developmentBuild = Debug.isDebugBuild;
            public int screenWidth = Screen.width;
            public int screenHeight = Screen.height;
            public string graphicsDevice = SystemInfo.graphicsDeviceName;
            public string graphicsApi = SystemInfo.graphicsDeviceType.ToString();
            public int processorCount = SystemInfo.processorCount;
            public int systemMemoryMegabytes = SystemInfo.systemMemorySize;
            public string processor = SystemInfo.processorType;
            public string qualityLevel = QualitySettings.names[QualitySettings.GetQualityLevel()];
            public int vSyncCount = QualitySettings.vSyncCount;
            public int targetFrameRate = Application.targetFrameRate;
            public float renderScale;
            public int msaaSamples;
            public float shadowDistance;
            public int shadowResolution;
            public int textureLimit = QualitySettings.globalTextureMipmapLimit;
            public string recordingStartUtc;
            public string recordingEndUtc;
            public ClientMeasurementRecord summary;

            public Result()
            {
                (renderScale, msaaSamples, shadowDistance, shadowResolution) = ClientGraphics.Rendering();
            }
        }

        [Serializable]
        private sealed class CrowdResult : Result
        {
            public bool diagnosticOnly;
            public float worldLoadSeconds;
            public float worldReloadSeconds;
            public int replayVersion;
            public int packets;
            public int[] effects;
            public int[] shownMobs;
            public int[] shownPlayers;
            public int expectedBots;
            public int fewestShownBots;
            public int fewestShownMobs;
            public float crowdShownSeconds;
            public float ownerSnapshotsPerSecond;
            public float allocatedMegabytes = Profiler.GetTotalAllocatedMemoryLong() / (1024f * 1024f);
            public float reservedMegabytes = Profiler.GetTotalReservedMemoryLong() / (1024f * 1024f);
            public float managedHeapMegabytes = Profiler.GetMonoUsedSizeLong() / (1024f * 1024f);
            public bool standing = true;
            public MemorySample[] memory;
        }
    }
}
#endif
