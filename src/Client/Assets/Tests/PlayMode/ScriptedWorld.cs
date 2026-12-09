using System;
using System.Collections;
using Mmorpg.Client.Api;
using Mmorpg.Client.Core;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Worlds;
using Mmorpg.GameProtocol;
using Mmorpg.GameSimulation;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using Object = UnityEngine.Object;

namespace Mmorpg.Client.Tests.PlayMode
{
    // A Development World with a context that a scripted worker joined, ready to enter, and the
    // players the worker sends into view: Development World 1 by default, or Development World 2
    // with the player at a position of the test's. The content loads through Addressables, which in
    // the Editor's asset database mode takes a simulated 0.1 s a load.
    internal sealed class ScriptedWorld : IDisposable
    {
        public const string DevelopmentWorld2Scene = "DevelopmentWorld2";

        private const string ShardId = "local-shard-1";
        private const string CharacterId = "00000000-0000-4000-8000-000000002003";
        private static readonly ClientSettings Settings = new ClientSettings("http://127.0.0.1:9", 10, 10, 5);

        private readonly string worldId;
        private readonly string sceneName;
        private readonly Rect bounds;
        private readonly RealtimePlayerState joinState;
        private GameObject hubObject;
        private RealtimeSimulationClient hub;

        public ScriptedWorld()
            : this(
                "development-world-1",
                SceneNames.DevelopmentWorld1,
                Rect.MinMaxRect(-14f, -14f, 14f, 14f),
                new RealtimePlayerState(0f, 0f, -1f, 0f, 0f, 0f, 0f, true))
        {
        }

        // The bounds are the World manifest's, in X and Z.
        public ScriptedWorld(string worldId, string sceneName, Rect bounds, RealtimePlayerState joinState)
        {
            this.worldId = worldId;
            this.sceneName = sceneName;
            this.bounds = bounds;
            this.joinState = joinState;
        }

        public WorldSceneContext Context { get; private set; }

        public ScriptedRealtimeTransport Transport { get; private set; }

        // Who the context's local player is.
        public LocalPlayerSource LocalPlayers { get; private set; }

        // The movement channel of the scripted worker's session.
        public IRealtimeMovementChannel Movement
        {
            get { return hub.Movement; }
        }

        // A look setting, if given, is the stored look of the local player's character, which the
        // test can change as the server would.
        public IEnumerator Load(PresentationBudget budget, PlayerBodyLookSetting lookSetting = null)
        {
            PlayModeClient.Session.SignOut();
            yield return PlayModeClient.WaitForContent();
            var sceneLoad = ClientSceneLoader.LoadWorldScene(sceneName);
            yield return sceneLoad;
            Assert.That(sceneLoad.Status, Is.EqualTo(AsyncOperationStatus.Succeeded));
            yield return null;
            Context = Object.FindAnyObjectByType<WorldSceneContext>(FindObjectsInactive.Include);
            Assert.That(Context, Is.Not.Null);

            Transport = new ScriptedRealtimeTransport();
            hubObject = new GameObject("Scripted world hub");
            hubObject.SetActive(false);
            hub = hubObject.AddComponent<RealtimeSimulationClient>();
            hub.Initialize(Transport, () => Time.realtimeSinceStartup, Settings);
            hubObject.SetActive(true);
            var session = new ClientSession(Settings);
            session.SignIn(new AuthResponse { accountId = "account-2", username = "content_hero", sessionToken = "token" });
            var collisionRevision = CollisionRevision();
            Transport.NextJoinAccepted = Accepted(collisionRevision);
            ActiveSimulationSessionResponse joined = null;
            yield return hub.Session.Join(Placement(collisionRevision), value => joined = value, error => Assert.Fail(error.ToDiagnostic()));
            session.EnterWorld(joined);
            LocalPlayers = new LocalPlayerSource();
            Context.Initialize(session, hub.Session, hub.Movement, hub.Players, hub.Looks, hub.Admin, LocalPlayers,
                new WorldInputFocus(), null, lookSetting, null, budget);
            Context.enabled = true;
        }

        // Enters the World and waits until it shows.
        public IEnumerator Enter()
        {
            Assert.That(Context.TryEnterWorld(), Is.True);
            yield return Until(() => Context.IsWorldShown, "the World was never shown");
        }

        // The worker sends a player into view, standing at the position.
        public void Spawn(ulong entityId, RealtimeCharacterAppearance appearance, Vector3 position = default)
        {
            if (position == default)
            {
                position = new Vector3(2f, 0f, 2f);
            }

            var spawn = new RealtimeEntitySpawn(
                entityId,
                RealtimeEntityKind.Player,
                "00000000-0000-4000-8000-0000000020" + (entityId % 100UL).ToString("00"),
                "Visitor " + entityId,
                RealtimePlayerArchetypeIds.Player,
                10,
                new RealtimePlayerState(position.x, position.y, position.z, 0f, 0f, 0f, 0f, true),
                appearance);
            Transport.Deliver(RealtimeProtocol.EncodeEntitySpawn(spawn), RealtimeProtocol.WorldChannel);
        }

        // Waits until the player has its body.
        public IEnumerator UntilBody(ulong entityId, Action<RemotePlayerView> shown)
        {
            RemotePlayerView view = null;
            yield return Until(() => Context.TryGetRemotePlayer(entityId, out view) && view.Body != null,
                "the body of player " + entityId + " never showed");
            shown(view);
        }

        public void Dispose()
        {
            if (hub != null && hub.Session.State != RealtimeConnectionState.Disconnected)
            {
                hub.Session.Abort();
            }

            if (hubObject != null)
            {
                Object.Destroy(hubObject);
            }
        }

        public static RealtimeCharacterAppearance Appearance(params RealtimeAppearanceChoice[] choices)
        {
            return new RealtimeCharacterAppearance("Human_Male", choices, null, false, null);
        }

        public static RealtimeAppearanceChoice Choice(string kind, string option)
        {
            return new RealtimeAppearanceChoice(kind, string.Empty, option);
        }

        public static IEnumerator Until(Func<bool> condition, string message)
        {
            var deadline = Time.realtimeSinceStartup + 10f;
            while (!condition())
            {
                Assert.That(Time.realtimeSinceStartup, Is.LessThan(deadline), message);
                yield return null;
            }
        }

        private string CollisionRevision()
        {
            Assert.That(UnityWorldCollisionLoader.TryCreateStream(worldId, out var stream, out var error), Is.True, error);
            return stream.CollisionWorld.Revision;
        }

        private JoinShardResponse Placement(string collisionRevision)
        {
            return new JoinShardResponse
            {
                shard = new ShardResponse { id = ShardId, worldId = worldId },
                endpoint = new SimulationEndpointResponse
                {
                    workerId = "worker-1",
                    runtimeId = "runtime-1",
                    host = "127.0.0.1",
                    udpPort = 27015,
                    protocolVersion = RealtimeProtocol.Version,
                    simulationRevision = GameSimulationCompatibility.Revision,
                    collisionRevision = collisionRevision
                },
                characterId = CharacterId,
                joinTicketId = Guid.NewGuid().ToString("D"),
                transportKey = Convert.ToBase64String(RealtimeTransportKeys.CreateTransportKey()),
                expiresAt = DateTime.UtcNow.AddMinutes(5).ToString("O")
            };
        }

        private RealtimeJoinAccepted Accepted(string collisionRevision)
        {
            return new RealtimeJoinAccepted(
                "00000000-0000-4000-8000-000000002101",
                "00000000-0000-4000-8000-000000002002",
                CharacterId,
                "Content Hero",
                ShardId,
                worldId,
                7,
                GameSimulationCompatibility.Revision,
                collisionRevision,
                "2026-11-17T10:00:00.0000000Z",
                "2026-11-17T22:00:00.0000000Z",
                false,
                new RealtimeCarryState(0, 0, 200),
                new RealtimeMovementSettings(
                    30, 15, 5f, 720f, -24f, 55f, -2f, 0f,
                    bounds.xMin, bounds.xMax, bounds.yMin, bounds.yMax,
                    0.35f, 2f, 0.35f, 45f, 0.4f, 0.1f, 6),
                joinState,
                new RealtimeShardRules(false));
        }
    }
}
