using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mmorpg.Client.Api;
using Mmorpg.Client.Combat;
using Mmorpg.Client.Core;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Items;
using Mmorpg.Client.Networking;
using Mmorpg.Client.Quests;
using Mmorpg.Client.Ui;
using Mmorpg.Client.WorldActors;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Text;
using UnityEngine;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.SceneManagement;

namespace Mmorpg.Client.App
{
    // Composition root: owns the persistent client services and passes them explicitly to
    // every component that needs them. No runtime assembly references this one. Awake creates
    // what does not depend on content; Start resolves the content set, then creates the
    // controllers and composes the active scene. A scene that loads before that is composed
    // when the content is ready.
    public sealed class ClientBootstrap : MonoBehaviour
    {
        // Below Application.persistentDataPath.
        private const string ContentCacheFolder = "content";

        // The client measurements, which the Debug menu reads and which record to files below
        // the persistent data path on request.
        private ClientMeasurements measurements;
#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
        private CrowdBenchmarkRunner crowdBenchmark;

        public CrowdBenchmarkRunner AttachCrowdBenchmark()
        {
            crowdBenchmark = GetOrAddComponent<CrowdBenchmarkRunner>();
            crowdBenchmark.Initialize(this, simulationClient);
            return crowdBenchmark;
        }
#endif

        private string previousSceneName;
        private ClientSession clientSession;
        private ClientNotices notices;
        private ClientSessionRecovery sessionRecovery;
        private WorldExit worldExit;
        private ClientGraphics graphics;
        private WorldReconnect reconnect;
        private ApiClient apiClient;
        private SocialClient socialClient;
        private TextCatalog texts = TextCatalog.Empty(TextTableFormat.SourceLocale);
        private Coroutine accountSessionMonitor;
        private AsyncOperationHandle<ClientConfig> configHandle;
        private ClientConfig config;
        private UnityWebContentTransport contentTransport;
        private ClientContentReport contentReport;
        private ContentCheckPanel contentCheckPanel;
        private ShardLoadingScreen shardLoading;
        private RealtimeSimulationClient simulationClient;
        private InventoryClientController inventoryController;
        private QuestClientController questController;
        private CorpseClientController corpseController;
        private WorldActorClientController worldActorController;
        private WorldInteractionClientController worldInteractionController;
        private CombatClientController combatController;
        private AbilityClientController abilityController;
        private ActionBarClientController actionBarController;
        private ClientAbilityCatalog abilityCatalog;
        // The controlled character's level and experience, which the quest, item, and UI parts read.
        private ProgressionClientState progression;
        // The controlled character's stat sheet, which the Equipment window shows.
        private CharacterStatsClientState characterStats;
        private Material runtimePrimitiveMaterial;
        private Material debugLineMaterial;
        private GameObject arrowModel;
        private Material waterRingMaterial;
        private Material waterSprayMaterial;
        private Shader buildingCutawayFadeShader;
        private readonly LocalPlayerSource localPlayer = new LocalPlayerSource();
        private readonly WorldInputFocus inputFocus = new WorldInputFocus();
        private readonly GameMessageLog gameMessages = new GameMessageLog();
        private readonly InventoryWindowRequests inventoryWindowRequests = new InventoryWindowRequests();
        private UiTheme uiTheme;
        private AsyncOperationHandle<UiTheme> uiThemeHandle;

        // The Debug menu's body tint, kept between sessions and off by default.
        private const string BodyTintPreference = "Mmorpg.Debug.TintPlayerBodies";

        // Where the Debug menu kept a look and body model before the server stored them; removed at start.
        private static readonly string[] RetiredPreferences =
        {
            "Mmorpg.Debug.PlayerBodyLook",
            "Mmorpg.Debug.PlayerBodyModel"
        };

        private PlayerBodyTintSetting bodyTint;

        // What the Debug menu draws in the world, off whenever the client starts.
        private readonly WorldDebugViewSettings debugView = new WorldDebugViewSettings();

        // The local player's look as the server stores it, kept in step by the look link.
        private readonly PlayerBodyLookSetting bodyLook = new PlayerBodyLookSetting();
        private PlayerLookLink lookLink;

        // The items the local player wears, from the inventory as it shows them.
        private readonly PlayerEquipment playerEquipment = new PlayerEquipment();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (FindAnyObjectByType<ClientBootstrap>() != null)
            {
                return;
            }

            var gameObject = new GameObject("ClientBootstrap");
            DontDestroyOnLoad(gameObject);
            gameObject.AddComponent<ClientBootstrap>();
        }

        // True once the content is resolved and the controllers exist.
        public bool IsContentReady { get; private set; }

        // The one focus that tells world input whether the interface has the pointer or the
        // keyboard.
        public WorldInputFocus InputFocus
        {
            get { return inputFocus; }
        }

        public ClientContentReport ContentReport
        {
            get { return contentReport; }
        }

        // The client session that every component is given, for PlayMode tests that sign in and
        // select as the entry screens do.
        public ClientSession Session
        {
            get { return clientSession; }
        }

        // The client measurements, for the live stack test that records what the client measured.
        public ClientMeasurements Measurements
        {
            get { return measurements; }
        }

        // The World exit of the running client, for the live stack test that leaves as a player.
        public WorldExit WorldExit
        {
            get { return worldExit; }
        }

        private void Awake()
        {
            config = ClientConfig.Load(out configHandle);
#if MMORPG_CROWD_BENCHMARK && !UNITY_EDITOR
            graphics = new ClientGraphics(useSavedOptions: false);
#else
            graphics = new ClientGraphics();
#endif
            clientSession = new ClientSession(LoadSettings(config), InstalledContentRevision);
            runtimePrimitiveMaterial = config.RuntimePrimitiveMaterial;
            debugLineMaterial = config.DebugLineMaterial;
            if (runtimePrimitiveMaterial == null)
            {
                ClientLog.Warning(
                    ClientLogCategory.Client,
                    "The client configuration has no runtime primitive material, so markers, arrows, and fallback models render with the error shader in a player build.");
            }

            if (debugLineMaterial == null)
            {
                ClientLog.Warning(
                    ClientLogCategory.Client,
                    "The client configuration has no debug line material, so the Debug menu draws no collision or path.");
            }

            arrowModel = config.ArrowModel;
            if (arrowModel == null)
            {
                ClientLog.Warning(
                    ClientLogCategory.Client,
                    "The client configuration has no arrow model, so arrows fly as plain bars.");
            }

            waterRingMaterial = config.WaterRingMaterial;
            waterSprayMaterial = config.WaterSprayMaterial;
            if (waterRingMaterial == null || waterSprayMaterial == null)
            {
                ClientLog.Warning(
                    ClientLogCategory.Client,
                    "The client configuration lacks a water wake material, so characters leave no rings or spray in water.");
            }

            buildingCutawayFadeShader = config.BuildingCutawayFadeShader;
            if (buildingCutawayFadeShader == null)
            {
                ClientLog.Warning(
                    ClientLogCategory.Client,
                    "The client configuration has no building cutaway fade shader, so the parts of a building appear and disappear without a fade.");
            }

            uiTheme = UiTheme.Load(out uiThemeHandle);
            shardLoading = GetOrAddComponent<ShardLoadingScreen>();
            inputFocus.AddCapture(() => shardLoading.IsVisible);
            inputFocus.AddKeyboardCapture(() => shardLoading.IsVisible);
            apiClient = new ApiClient(clientSession.Settings.RequestTimeoutSeconds);
            socialClient = GetOrAddComponent<SocialClient>();
            socialClient.Initialize(clientSession, apiClient);
            bodyTint = new PlayerBodyTintSetting(PlayerPrefs.GetInt(BodyTintPreference, 0) == 1);
            bodyTint.Changed += SaveBodyTint;
            DeleteRetiredPreferences();
            simulationClient = GetOrAddComponent<RealtimeSimulationClient>();
            simulationClient.Initialize(clientSession.Settings);
            notices = new ClientNotices(() => Time.realtimeSinceStartup);
            sessionRecovery = new ClientSessionRecovery(clientSession, simulationClient.Session, notices);
            socialClient.AccountSessionRefused += error => sessionRecovery.ReturnToLoginIfUnauthorized(error);
            worldExit = new WorldExit(clientSession, simulationClient.Session, sessionRecovery, notices);
            reconnect = new WorldReconnect(
                clientSession,
                simulationClient.Session,
                new WorldJoin(clientSession, apiClient, simulationClient.Session),
                worldExit,
                sessionRecovery,
                () => Time.realtimeSinceStartup,
                IsWorldSceneShown,
                routine => StartCoroutine(routine));
            measurements = new ClientMeasurements(
                simulationClient.Diagnostics,
                simulationClient.Movement,
                localPlayer,
                Path.Combine(Application.persistentDataPath, ClientMeasurements.FolderName));
            GetOrAddComponent<ClientMeasurementDriver>().Initialize(measurements);
#if MMORPG_CROWD_BENCHMARK && !UNITY_EDITOR
            AttachCrowdBenchmark();
#endif
            previousSceneName = SceneManager.GetActiveScene().name;
        }

        // The environment and stamp of this client, with the development override of the
        // DirectoryService address that a development player takes from its command line and the
        // Editor from its switch; a release build ignores both.
        private static ClientSettings LoadSettings(ClientConfig configuration)
        {
            var build = ClientBuildInfo.Load();
            var directoryServiceOverride = ClientAddressOverride.Resolve(
                build.Stamp.Kind,
                Environment.GetCommandLineArgs(),
                Application.isEditor
                    ? PlayerPrefs.GetString(ClientAddressOverride.EditorPreference, string.Empty)
                    : string.Empty,
                out var overrideDiagnostic);
            var settings = ClientSettings.From(configuration, build, directoryServiceOverride);
#if MMORPG_CROWD_BENCHMARK
            if (settings.DirectoryServiceBaseUrl == "http://localhost:5000"
                && Environment.GetEnvironmentVariable("MMORPG_BENCHMARK_ROLE") is string role
                && (role == "BenchA" || role == "BenchB" || role == CrowdBenchmarkRunner.IsolatedRole))
            {
                settings = settings.WithDirectoryServiceBaseUrl("http://127.0.0.1:5500");
            }
#endif
            ClientLog.Info(
                ClientLogCategory.Client,
                "Environment " + settings.Environment.Name + " at " + settings.Environment.DirectoryServiceBaseUrl
                + ", " + settings.Build.Describe() + "; requests go to " + settings.DirectoryServiceBaseUrl + ".");
            if (overrideDiagnostic.Length > 0)
            {
                ClientLog.Warning(ClientLogCategory.Client, overrideDiagnostic);
            }

            return settings;
        }

        // The reconnect ends its window and starts its attempts on the frame.
        private void Update()
        {
            reconnect?.Tick();
        }

        private static bool IsWorldSceneShown()
        {
            return WorldSceneCatalog.IsWorldScene(SceneManager.GetActiveScene().name);
        }

        private void Start()
        {
            StartCoroutine(ResolveContentRoutine());
        }

        // The status line shows while the check runs; no controller or panel that needs content
        // exists before it ends.
        private IEnumerator ResolveContentRoutine()
        {
            var requests = BundledContentRequests(config);
            ShowContentCheck(requests);

            // The groups serve the content, so the Shard list comes first. A server that does not
            // answer holds the start up no longer than the manifest may.
            ShardResponse[] shards = null;
            var configuredAddress = clientSession.Settings.DirectoryServiceBaseUrl;
            yield return apiClient.GetShards(
                configuredAddress,
                value => shards = value,
                error => ClientLog.Warning(ClientLogCategory.Client, "The Shard list could not be read: " + error.Message),
                ClientContentResolver.ManifestTimeoutSeconds);

            contentTransport = new UnityWebContentTransport();
            var resolver = CreateResolver(ShardGroupAddress.ForContent(shards, configuredAddress), requests);
            ClientContentReport report = null;
            yield return resolver.Resolve(value => report = value);
            LogContent(report);
            contentReport = report;

            if (contentCheckPanel != null)
            {
                Destroy(contentCheckPanel.gameObject);
                contentCheckPanel = null;
            }

            CreateControllers(report);
            IsContentReady = true;
            ComposeScene(SceneManager.GetActiveScene());
        }

        // A broken bundled set must trigger a refresh even if its headers claim to match.
        private string InstalledContentRevision()
        {
            return IsContentReady && inventoryController.State.Catalog != null
                && questController.State.Catalog != null && abilityCatalog != null && texts.Count > 0
                ? ContentRevision.WithAssets(contentReport.Revision, ClientAssets.ReleaseRevision)
                : "unavailable";
        }

        private ClientContentResolver CreateResolver(
            string address, IReadOnlyList<ClientContentRequest> requests, bool repair = false)
        {
            return new ClientContentResolver(
                address,
                contentTransport,
                new ClientContentCache(Path.Combine(Application.persistentDataPath, ContentCacheFolder)),
                requests,
                repair || Debug.isDebugBuild && PlayerPrefs.GetInt(ClientContentResolver.IgnoreBundledContentPreference, 0) == 1);
        }

        // The content of the group whose Shard the player enters.
        private IEnumerator RefreshContent(ShardResponse shard, Action<long, long> progress, Action<ApiError> complete)
        {
            var token = clientSession.SessionToken;
            var resolver = CreateResolver(
                ShardGroupAddress.Of(shard, clientSession.Settings.DirectoryServiceBaseUrl),
                BundledContentRequests(config),
                InstalledContentRevision() == "unavailable");
            ClientContentReport next = null;
            yield return resolver.Resolve(value => next = value, contentReport, progress);
            var code = next.UpdateRequired ? ClientContentReport.UpdateRequiredCode : ClientContentReport.UnavailableCode;
            var error = next.FallbackDiagnostic;
            ClientAssetRelease release = null;
            if (!next.FellBackToBundled)
            {
                yield return ClientAssetRelease.Prepare(next.AssetReleaseUrl, contentTransport,
                    value => release = value,
                    (reason, detail) => { code = reason; error = detail; },
                    progress);
                if (token != clientSession.SessionToken)
                {
                    error = "The account changed during refresh.";
                }

                if (string.IsNullOrEmpty(error) && TryApplyRelease(next, release, shard.worldId, out code, out error))
                {
                    complete(null);
                    yield break;
                }
            }

            ClientLog.Warning(ClientLogCategory.Client, "Content refresh failed: " + error);
            complete(new ApiError(ApiErrorKind.Http, 409, code, error, string.Empty));
        }

        private static void SelectRelease(ClientAssetRelease release)
        {
            ItemPresentationCatalogLoader.ResetCache();
            WorldSceneCatalog.ResetStaticState();
            ClientAssets.SelectRelease(release);
        }

        // Probe the new locator without yielding. Restore the last good one on any validation failure.
        internal bool TryApplyRelease(ClientContentReport next, ClientAssetRelease release, string worldId,
            out string code, out string error)
        {
            code = ClientContentReport.UnavailableCode;
            if (clientSession.ActiveSimulationSession != null || simulationClient.Session.IsJoined
                || SceneManager.GetActiveScene().name != SceneNames.CharacterSelect)
            {
                error = "Only character select can change the asset release.";
                return false;
            }

            var previous = ClientAssets.ActiveRelease;
            if (previous != release)
            {
                SelectRelease(release);
            }

            var success = false;
            try
            {
                if (!WorldSceneCatalog.TryResolveScene(worldId, out var scene, out error)
                    || !ClientSceneLoader.IsWorldSceneAvailable(scene))
                {
                    code = CharacterSelectPanel.WorldSceneUnavailableCode;
                    return false;
                }

                if (!UnityWorldCollisionLoader.TryReadRevision(worldId, out _, out error))
                {
                    code = "incompatible_world_data";
                    return false;
                }

                error = string.Empty;
                success = (previous == release && next.Revision == contentReport.Revision
                        && InstalledContentRevision() != "unavailable")
                    || TryInstallContent(next, out error);
                return success;
            }
            finally
            {
                if (!success && previous != release)
                {
                    SelectRelease(previous);
                }
            }
        }

        // Validate the entire candidate before touching any live reference. No yield or
        // World session may intervene between publishing the catalogs and the revision.
        internal bool TryInstallContent(ClientContentReport next, out string error)
        {
            if (clientSession.ActiveSimulationSession != null || simulationClient.Session.IsJoined
                || SceneManager.GetActiveScene().name != SceneNames.CharacterSelect)
            {
                error = "Content can change only at character select.";
                return false;
            }

            if (next.FellBackToBundled)
            {
                error = next.FallbackDiagnostic;
                return false;
            }

            if (!ClientTexts.TryLoad(next.TextsOf(ClientContentKinds.TextTable), out var nextTexts, out error))
            {
                return false;
            }

            nextTexts = DisplayTexts(nextTexts);
            if (!ClientItemCatalog.TryLoad(next.TextOf(ClientContentKinds.ItemCatalog, ClientContentKinds.CoreCatalogId),
                    nextTexts, out var items, out error)
                || !ClientQuestCatalog.TryParse(next.TextOf(ClientContentKinds.QuestCatalog, ClientContentKinds.CoreCatalogId),
                    nextTexts, out var quests, out error)
                || !ClientAbilityCatalog.TryLoad(next.TextOf(ClientContentKinds.AbilityCatalog, ClientContentKinds.CoreCatalogId),
                    nextTexts, out var abilities, out error))
            {
                return false;
            }

            texts.ReplaceWith(nextTexts);
            abilityCatalog = abilities;
            abilityController.ReplaceCatalog(abilities);
            inventoryController.ReplaceCatalog(items);
            questController.ReplaceCatalog(quests);
            contentReport = next;
            LogContent(next);
            return true;
        }

        private static IReadOnlyList<ClientContentRequest> BundledContentRequests(ClientConfig config)
        {
            var requests = new List<ClientContentRequest>
            {
                ClientItemCatalog.ContentRequest(config.ItemGameplayCatalog != null ? config.ItemGameplayCatalog.text : null),
                ClientQuestCatalog.ContentRequest(config.QuestCatalog != null ? config.QuestCatalog.text : null),
                ClientAbilityCatalog.ContentRequest(config.AbilityCatalog != null ? config.AbilityCatalog.text : null)
            };
            requests.AddRange(ClientTexts.ContentRequests(
                (config.TextTables ?? Array.Empty<TextAsset>()).Select(asset => asset != null ? asset.text : null).ToArray()));
            return requests;
        }

        // The status line comes from the bundled tables, which are there before the check.
        private void ShowContentCheck(IReadOnlyList<ClientContentRequest> requests)
        {
            var bundledTexts = LoadTexts(ClientContentReport.Bundled(requests, null, null, null));
            var panelObject = new GameObject(nameof(ContentCheckPanel));
            panelObject.SetActive(false);
            contentCheckPanel = panelObject.AddComponent<ContentCheckPanel>();
            contentCheckPanel.Initialize(bundledTexts.Get("ui/login/checking-content"));
            panelObject.SetActive(true);
        }

        private static void LogContent(ClientContentReport report)
        {
            foreach (var file in report.Files)
            {
                ClientLog.Info(
                    ClientLogCategory.Client,
                    "Content " + file.Kind + " " + (file.Locale.Length > 0 ? file.Locale + "/" : string.Empty) + file.Id
                    + " revision " + file.Revision + " from " + file.Source + ".");
            }

            foreach (var warning in report.Warnings)
            {
                ClientLog.Warning(ClientLogCategory.Client, warning);
            }

            if (report.FellBackToBundled)
            {
                ClientLog.Warning(
                    ClientLogCategory.Client,
                    "The client runs with its bundled content [" + report.FallbackCode + "]: " + report.FallbackDiagnostic);
            }

            ClientLog.Info(
                ClientLogCategory.Client,
                "The content check resolved " + report.Files.Count + " files"
                + (report.FellBackToBundled ? ", all bundled." : "."));
        }

        private void CreateControllers(ClientContentReport report)
        {
            texts = LoadTexts(report);
            var session = simulationClient.Session;
            progression = new ProgressionClientState(simulationClient.Progression, session, clientSession);
            characterStats = new CharacterStatsClientState(simulationClient.CharacterStats, session);
            lookLink = new PlayerLookLink(
                simulationClient.Looks,
                simulationClient.Movement,
                clientSession,
                bodyLook,
                gameMessages,
                texts);

            inventoryController = GetOrAddComponent<InventoryClientController>();
            inventoryController.Initialize(
                apiClient,
                simulationClient.Items,
                session,
                clientSession,
                sessionRecovery,
                report.TextOf(ClientContentKinds.ItemCatalog, ClientContentKinds.CoreCatalogId),
                texts,
                progression);
            inventoryController.State.Changed += UpdatePlayerEquipment;
            UpdatePlayerEquipment();

            questController = GetOrAddComponent<QuestClientController>();
            questController.Initialize(
                apiClient,
                simulationClient.Quests,
                session,
                clientSession,
                sessionRecovery,
                report.TextOf(ClientContentKinds.QuestCatalog, ClientContentKinds.CoreCatalogId),
                texts,
                inventoryController,
                progression);

            corpseController = GetOrAddComponent<CorpseClientController>();
            corpseController.Initialize(simulationClient.Corpses, session, inventoryController, texts);

            worldActorController = GetOrAddComponent<WorldActorClientController>();
            worldActorController.Initialize(simulationClient.WorldActors, session, texts);

            worldInteractionController = GetOrAddComponent<WorldInteractionClientController>();
            worldInteractionController.Initialize(
                simulationClient.WorldInteractions,
                session,
                worldActorController,
                corpseController,
                inventoryController,
                texts);
            worldInteractionController.Gathering.Changed += UpdateUsedEquipment;
            UpdateUsedEquipment();

            // Mirrors the worker's combat state across scenes.
            combatController = GetOrAddComponent<CombatClientController>();
            combatController.Initialize(
                simulationClient.Combat,
                session,
                simulationClient.Movement,
                simulationClient.Players,
                simulationClient.WorldActors);

            // Without a readable ability catalog the ability bar stays empty; the worker still
            // answers every use with its own catalog.
            if (!ClientAbilityCatalog.TryLoad(
                    report.TextOf(ClientContentKinds.AbilityCatalog, ClientContentKinds.CoreCatalogId),
                    texts,
                    out abilityCatalog,
                    out var abilityCatalogError))
            {
                ClientLog.Error(
                    ClientLogCategory.Client,
                    "The ability catalog is unavailable, so the ability bar is empty: " + abilityCatalogError);
            }

            // The controlled character's ability uses, cooldowns, and casts; the catalog tells
            // which accepted uses start a cast.
            abilityController = GetOrAddComponent<AbilityClientController>();
            abilityController.Initialize(
                simulationClient.Combat,
                session,
                simulationClient.Movement,
                abilityCatalog);

            // The controlled character's action bar of consumables.
            actionBarController = GetOrAddComponent<ActionBarClientController>();
            actionBarController.Initialize(simulationClient.Combat, session);
        }

        // Without readable text tables the client still runs, and every content text shows as
        // its key in brackets.
        private static TextCatalog LoadTexts(ClientContentReport report)
        {
            if (ClientTexts.TryLoad(report.TextsOf(ClientContentKinds.TextTable), out var texts, out var error))
            {
                // The pseudo-locale alters every text of the tables, so a text that still
                // reads as plain English on screen is a literal in the code.
                return DisplayTexts(texts);
            }

            ClientLog.Error(
                ClientLogCategory.Client,
                "The text tables are unavailable, so content text shows as keys: " + error);
            return TextCatalog.Empty(TextTableFormat.SourceLocale);
        }

        private static TextCatalog DisplayTexts(TextCatalog source)
        {
            return PlayerPrefs.GetInt(ClientTexts.PseudoLocalePreference, 0) == 1
                ? source.ToPseudoLocale()
                : source;
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            ComposeScene(SceneManager.GetActiveScene());
            accountSessionMonitor = StartCoroutine(MonitorAccountSessionRoutine());
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            if (accountSessionMonitor != null)
            {
                StopCoroutine(accountSessionMonitor);
                accountSessionMonitor = null;
            }
        }

        private void OnDestroy()
        {
            if (ClientAssets.ActiveRelease != null)
            {
                SelectRelease(null);
            }

            graphics?.Dispose();
            measurements?.Dispose();
            reconnect?.Dispose();
            reconnect = null;
            worldExit = null;

            if (bodyTint != null)
            {
                bodyTint.Changed -= SaveBodyTint;
            }

            lookLink?.Dispose();
            lookLink = null;
            progression?.Dispose();
            progression = null;
            characterStats?.Dispose();
            characterStats = null;
            contentTransport?.Dispose();
            contentTransport = null;

            if (inventoryController != null)
            {
                inventoryController.State.Changed -= UpdatePlayerEquipment;
            }

            if (worldInteractionController != null)
            {
                worldInteractionController.Gathering.Changed -= UpdateUsedEquipment;
            }

            apiClient?.Dispose();
            apiClient = null;
            config = null;
            ClientAssets.Release(configHandle);
            configHandle = default;
            ClientAssets.Release(uiThemeHandle);
            uiThemeHandle = default;
        }

        private void SaveBodyTint()
        {
            PlayerPrefs.SetInt(BodyTintPreference, bodyTint.Enabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        private static void DeleteRetiredPreferences()
        {
            foreach (var key in RetiredPreferences)
            {
                PlayerPrefs.DeleteKey(key);
            }
        }

        // The equipped items of the shown inventory, with its predicted moves, so the local body
        // changes its garments and attachments as soon as an item moves.
        private void UpdatePlayerEquipment()
        {
            var state = inventoryController.State;
            var snapshot = state.FullSnapshot;
            playerEquipment.Set(
                snapshot == null
                    ? null
                    : snapshot.Equipment
                        .Where(slot => slot.Item != null)
                        .OrderBy(slot => slot.SortOrder)
                        .Select(slot => new EquippedItem(slot.SlotId, slot.Item.DefinitionId))
                        .ToArray(),
                state.Catalog != null ? state.Catalog.Presentation : null);
        }

        // The local body holds the tool of the Tool slot while the character gathers.
        private void UpdateUsedEquipment()
        {
            playerEquipment.Use(worldInteractionController.Gathering.UsedEquipmentSlot);
        }

        private T GetOrAddComponent<T>() where T : Component
        {
            var component = GetComponent<T>();
            return component != null ? component : gameObject.AddComponent<T>();
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            // A World scene left outside the panel flow releases its World through the exit.
            var isWorld = WorldSceneCatalog.IsWorldScene(scene.name);
            if (WorldSceneCatalog.IsWorldScene(previousSceneName)
                && !isWorld
                && clientSession.ActiveSimulationSession != null)
            {
                StartCoroutine(worldExit.Release(clientSession.ActiveSimulationSession));
            }

            if (mode == LoadSceneMode.Single && !isWorld)
            {
                shardLoading.Close();
            }

            previousSceneName = scene.name;
            ComposeScene(scene);
        }

        private IEnumerator WaitForWorld(Scene scene, WorldSceneContext context)
        {
            shardLoading.SetStage(texts.Get("ui/characters/entering-world"));
            var deadline = Time.realtimeSinceStartupAsDouble + 30;
            while (shardLoading.IsVisible && SceneManager.GetActiveScene() == scene)
            {
                if (context == null || !context.isActiveAndEnabled || Time.realtimeSinceStartupAsDouble >= deadline)
                {
                    notices.Post(CharacterSelectPanel.WorldSceneLoadFailedCode);
                    ClientSceneLoader.LoadCharacterSelect();
                    yield break;
                }

                if (context.IsWorldShown)
                {
                    shardLoading.Close();
                    yield break;
                }

                yield return null;
            }
        }

        private IEnumerator MonitorAccountSessionRoutine()
        {
            var check = new AccountSessionCheck(clientSession.Settings.SessionValidationIntervalSeconds);
            var wait = new WaitForSecondsRealtime(1f);
            while (true)
            {
                yield return wait;

                var token = clientSession.SessionToken;
                if (!check.IsDue(
                    Time.realtimeSinceStartup,
                    !string.IsNullOrWhiteSpace(token),
                    simulationClient.Session.IsJoined || socialClient.Connected))
                {
                    continue;
                }

                ApiError error = null;
                yield return apiClient.ValidateSession(
                    clientSession.Settings.DirectoryServiceBaseUrl,
                    token,
                    () => { },
                    value => error = value);

                if (!string.Equals(
                    token,
                    clientSession.SessionToken,
                    StringComparison.Ordinal))
                {
                    continue;
                }

                sessionRecovery.ReturnToLoginIfUnauthorized(error);
            }
        }

        // Scene-authored components receive their services when the scene loads, before
        // Start. Runtime scene controllers are created inactive, initialized, then activated,
        // so Awake and OnEnable already see their dependencies.
        private void ComposeScene(Scene scene)
        {
            if (!IsContentReady
                || (scene.name != SceneNames.LoginMenu
                    && scene.name != SceneNames.CharacterSelect
                    && !WorldSceneCatalog.IsWorldScene(scene.name)))
            {
                return;
            }

            // Every window and panel of the scene stands on its one window manager, which also
            // runs Escape and the interface's keys.
            var windowManager = AddSceneComponentIfMissing<UiWindowManager>(
                manager => manager.Initialize(uiTheme, texts, localPlayer, inputFocus, shardLoading));
            if (scene.name == SceneNames.LoginMenu)
            {
                AddSceneComponentIfMissing<LoginMenuPanel>(
                    panel => panel.Initialize(windowManager, clientSession, texts, ContentNotice(), TakeExitNotice()));
                return;
            }

            var realtime = simulationClient;
            var socialWindow = AddSceneComponentIfMissing<SocialWindow>(
                panel => panel.Initialize(uiTheme, windowManager, texts, socialClient, realtime.Chat, worldExit,
                    inWorld: scene.name != SceneNames.CharacterSelect));
            if (scene.name == SceneNames.CharacterSelect)
            {
                AddSceneComponentIfMissing<CharacterSelectPanel>(
                    panel => panel.Initialize(
                        clientSession,
                        sessionRecovery,
                        worldExit,
                        realtime.Session,
                        texts,
                        notices,
                        TakeExitNotice(),
                        socialWindow,
                        uiTheme.Panels,
                        shardLoading,
                        RefreshContent));
                return;
            }

            // The frame's time for putting things into view, shared by the players' bodies, the
            // world actors' views, and the nameplates and quest markers of what came into view.
            var presentationBudget = new PresentationBudget();
            var contexts = new List<WorldSceneContext>();
            var buildings = new List<BuildingCutaway>();
            var rooms = new List<RoomCutaway>();
            var sceneWalls = new List<OneSidedWall>();
            var sceneBarriers = new List<MovementBarrier>();
            var hasVegetation = false;
            WorldPlacesAuthoring places = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                contexts.AddRange(root.GetComponentsInChildren<WorldSceneContext>(true));
                buildings.AddRange(root.GetComponentsInChildren<BuildingCutaway>(true));
                rooms.AddRange(root.GetComponentsInChildren<RoomCutaway>(true));
                sceneWalls.AddRange(root.GetComponentsInChildren<OneSidedWall>(true));
                sceneBarriers.AddRange(root.GetComponentsInChildren<MovementBarrier>(true));
                hasVegetation = hasVegetation || root.GetComponentInChildren<VegetationField>(true) != null;
                places = places != null ? places : root.GetComponentInChildren<WorldPlacesAuthoring>(true);
            }

            if (places != null && !places.TryValidate(out var placesError))
            {
                ClientLog.Warning(ClientLogCategory.Client, "The places of the scene " + scene.name + " are not valid: " + placesError);
            }

            // A change of place covers the World, turns the camera, and lights the new place.
            var placePresenter = AddSceneComponentIfMissing<PlaceTransitionPresenter>(
                presenter => presenter.Initialize(places, localPlayer, realtime.Movement, inputFocus));
            var placeEnvironment = AddSceneComponentIfMissing<WorldPlaceEnvironment>(
                environment => environment.Initialize(placePresenter, localPlayer, config.TimeOfDay, clientSession));
            AddSceneComponentIfMissing<WorldCover>(
                cover => cover.Initialize(placePresenter));

            // The buildings open above the local player's storey and the rooms it stands in; the
            // scene's readers share what the controller hides, also when the scene already had
            // the controller.
            var cutawayController = AddSceneComponentIfMissing<BuildingCutawayController>(
                controller => controller.Initialize(new WorldCutaway(), localPlayer, buildings, rooms, buildingCutawayFadeShader));
            var cutaway = cutawayController.State;

            // The walls of the underground rooms that are drawn toward the room only, and the
            // barriers above their low walls, which are not drawn at all: a click passes them
            // wherever they are not drawn.
            var undrawnBoxes = new UndrawnBoxes(sceneWalls, sceneBarriers);
            var waterSurfaces = WaterSurfaces.FromScene(scene);
            placePresenter.SetRoomStream(new UndergroundRoomStream(placePresenter.transform, room =>
            {
                cutawayController.SetStreamedRoom(room);
                undrawnBoxes.SetStreamedRoom(room);
                waterSurfaces.SetStreamedRoom(room);
            }, error =>
            {
                ClientLog.Warning(ClientLogCategory.Client, error);
                notices.Post(CharacterSelectPanel.WorldSceneLoadFailedCode);
                ClientSceneLoader.LoadCharacterSelect();
            }));
            WorldSceneContext sceneContext = null;
            foreach (var context in contexts)
            {
                context.Initialize(
                    clientSession,
                    realtime.Session,
                    realtime.Movement,
                    realtime.Players,
                    realtime.Looks,
                    realtime.Admin,
                    localPlayer,
                    inputFocus,
                    bodyTint,
                    bodyLook,
                    playerEquipment,
                    presentationBudget,
                    cutaway,
                    undrawnBoxes);
                sceneContext = sceneContext != null ? sceneContext : context;
                context.AddEntryReadiness(placePresenter);
            }

            if (shardLoading.IsVisible)
            {
                StartCoroutine(WaitForWorld(scene, sceneContext));
            }

            AddSceneComponentIfMissing<GameMenu>(
                menu => menu.Initialize(windowManager, uiTheme, texts, worldExit, graphics));
            AddSceneComponentIfMissing<TemporaryDebugMenu>(
                menu => menu.Initialize(
                    windowManager,
                    clientSession,
                    worldExit,
                    realtime.Session,
                    measurements,
                    realtime.Movement,
                    realtime.Players,
                    realtime.Diagnostics,
                    abilityController,
                    localPlayer,
                    places,
                    bodyTint,
                    debugView,
                    debugLineMaterial,
                    texts,
                    contentReport));
            AddSceneComponentIfMissing<MovementDestinationMarker>(
                marker => marker.Initialize(localPlayer, runtimePrimitiveMaterial));
            var worldMenu = AddSceneComponentIfMissing<WorldMenuController>(
                menu => menu.Initialize(worldActorController, localPlayer, gameMessages, texts));
            AddSceneComponentIfMissing<PlaceTransitionMenu>(
                menu => menu.Initialize(places, placePresenter, worldMenu, localPlayer, gameMessages, texts));

            // A release build has no Admin menu at all; the worker refuses its commands outside
            // the Development environment anyway.
            if (clientSession.Settings.Build.HasDevelopmentTools)
            {
                AddSceneComponentIfMissing<TemporaryAdminMenu>(
                    menu => menu.Initialize(
                        windowManager,
                        realtime.Admin,
                        realtime.Session,
                        realtime.Movement,
                        localPlayer,
                        bodyLook,
                        worldMenu,
                        combatController,
                        inventoryWindowRequests,
                        questController,
                        progression,
                        inventoryController.State,
                        placeEnvironment));
            }

            var inventoryWindows = AddSceneComponentIfMissing<InventoryWindows>(
                windows => windows.Initialize(
                    uiTheme,
                    windowManager,
                    inventoryController,
                    corpseController,
                    worldInteractionController,
                    combatController,
                    gameMessages,
                    inventoryWindowRequests,
                    texts,
                    bodyLook,
                    sceneContext != null ? sceneContext.Preview : null,
                    inputFocus,
                    progression,
                    characterStats,
                    new ClientConsumables(abilityCatalog, abilityController, realtime.Diagnostics, realtime.Movement)));
            AddSceneComponentIfMissing<QuestWindows>(
                windows => windows.Initialize(
                    uiTheme,
                    windowManager,
                    questController,
                    inventoryController,
                    worldInteractionController,
                    gameMessages,
                    texts,
                    inventoryWindows));
            var actorPresentation = AddSceneComponentIfMissing<WorldActorPresentationController>(
                presentation => presentation.Initialize(
                    worldActorController,
                    realtime.Movement,
                    runtimePrimitiveMaterial,
                    localPlayer,
                    presentationBudget));
            measurements.SetRemoteSources(sceneContext, actorPresentation);
            // The World shows once the prefabs of the actors in view are loaded, at most until the
            // cap of its first view.
            if (sceneContext != null)
            {
                sceneContext.AddEntryReadiness(actorPresentation);
            }
            var corpsePresentation = AddSceneComponentIfMissing<CorpsePresentationController>(
                presentation => presentation.Initialize(
                    corpseController,
                    runtimePrimitiveMaterial,
                    sceneContext,
                    actorPresentation));
            AddSceneComponentIfMissing<CutawayConcealment>(
                concealment => concealment.Initialize(cutaway, sceneContext, actorPresentation, corpsePresentation));
            if (hasVegetation)
            {
                AddSceneComponentIfMissing<VegetationPresentation>(
                    vegetation => vegetation.Initialize(sceneContext, actorPresentation));
            }

            AddSceneComponentIfMissing<WaterWakePresentation>(
                wakes => wakes.Initialize(
                    realtime.Movement,
                    sceneContext,
                    actorPresentation,
                    waterSurfaces,
                    waterRingMaterial,
                    waterSprayMaterial));
            // With nothing of the interface open, Escape stops an approach and closes the open
            // interaction or corpse, and releases the target and ends the attack.
            var interactionTargeting = AddSceneComponentIfMissing<WorldInteractionTargetingController>(
                targeting =>
                {
                    targeting.Initialize(
                        worldInteractionController,
                        worldActorController,
                        worldMenu,
                        localPlayer,
                        gameMessages,
                        texts);
                    windowManager.AddEscapeHandler(UiEscapeLevel.NothingOpen, () =>
                    {
                        if (targeting.ApproachTarget == null && !worldInteractionController.HasActiveLease)
                        {
                            return false;
                        }

                        targeting.Cancel();
                        return true;
                    });
                });
            AddSceneComponentIfMissing<TemporaryWorldInteractionPanel>(
                panel => panel.Initialize(windowManager, worldInteractionController, interactionTargeting, inventoryController));
            AddSceneComponentIfMissing<TemporaryWorldContextMenu>(
                menu => menu.Initialize(worldMenu, windowManager));
            AddSceneComponentIfMissing<TemporaryGameMessagePanel>(
                panel => panel.Initialize(gameMessages, uiTheme));
            AddSceneComponentIfMissing<ReconnectNotice>(
                notice => notice.Initialize(uiTheme, reconnect, texts));

            var combatantViews = new CombatantViewLocator(
                realtime.Movement,
                sceneContext,
                actorPresentation);
            var combatTargeting = AddSceneComponentIfMissing<CombatTargetingController>(
                targeting =>
                {
                    targeting.Initialize(
                        combatController,
                        realtime.Session,
                        realtime.Movement,
                        worldActorController,
                        inventoryController,
                        combatantViews,
                        worldMenu,
                        inputFocus,
                        texts,
                        realtime.Party);
                    windowManager.AddEscapeHandler(UiEscapeLevel.NothingOpen, () =>
                    {
                        if (targeting.TargetEntityId == 0 && !targeting.IsAttacking)
                        {
                            return false;
                        }

                        targeting.ClearTarget();
                        return true;
                    });
                });
            // The abilities are used on the selected target of this scene, and a cast holds the
            // approach of its attacks.
            abilityController.SetTargetSource(combatTargeting);
            combatTargeting.SetCastSource(abilityController);
            var targetRing = AddSceneComponentIfMissing<TargetRingPresentation>(
                ring => ring.Initialize(
                    combatTargeting,
                    combatantViews,
                    waterRingMaterial != null ? waterRingMaterial : runtimePrimitiveMaterial,
                    uiTheme.TargetHostileColor,
                    uiTheme.TargetFriendlyColor));
            AddSceneComponentIfMissing<CombatProjectilePresentation>(
                presentation => presentation.Initialize(
                    combatController,
                    realtime.Movement,
                    realtime.Diagnostics,
                    combatantViews,
                    runtimePrimitiveMaterial,
                    arrowModel));
            AddSceneComponentIfMissing<CombatDeathPresentation>(
                presentation => presentation.Initialize(combatController, combatantViews));
            AddSceneComponentIfMissing<WorldNameplates>(
                nameplates => nameplates.Initialize(
                    combatController,
                    combatantViews,
                    realtime.Movement,
                    realtime.Diagnostics,
                    presentationBudget,
                    progression,
                    uiTheme));
            AddSceneComponentIfMissing<WorldQuestMarkers>(
                markers => markers.Initialize(questController, inventoryController, actorPresentation, combatantViews, presentationBudget));
            AddSceneComponentIfMissing<ChatHud>(
                hud => hud.Initialize(uiTheme, realtime.Chat, realtime.Party, combatantViews, inputFocus, gameMessages,
                    texts, clientSession.SelectedShard?.displayName ?? clientSession.ActiveSimulationSession?.shardId, socialWindow));
            AddSceneComponentIfMissing<PartyHud>(
                hud => hud.Initialize(uiTheme, realtime.Party, combatTargeting, combatantViews, worldMenu, gameMessages, texts, inventoryController.State));
            var combatHud = AddSceneComponentIfMissing<CombatHud>(
                hud => hud.Initialize(
                    uiTheme,
                    combatController,
                    combatTargeting,
                    abilityController,
                    abilityCatalog,
                    inventoryController,
                    characterStats,
                    progression,
                    clientSession,
                    realtime.Movement,
                    realtime.Diagnostics,
                    combatantViews,
                    inputFocus,
                    inventoryWindows,
                    texts,
                    actionBarController));
#if UNITY_EDITOR || MMORPG_CROWD_BENCHMARK
            if (crowdBenchmark != null)
            {
                crowdBenchmark.SetWorld(sceneContext, actorPresentation, inventoryController, inventoryWindows,
                    combatController, combatHud, targetRing, abilityController, corpseController);
            }
#endif
            AddSceneComponentIfMissing<AbilitiesWindow>(
                window => window.Initialize(
                    uiTheme,
                    windowManager,
                    abilityCatalog,
                    combatHud,
                    inventoryWindows,
                    texts));
            AddSceneComponentIfMissing<ExperienceBar>(
                bar => bar.Initialize(uiTheme, progression, texts));
            AddSceneComponentIfMissing<LevelUpBanner>(
                banner => banner.Initialize(uiTheme, progression, texts));
            AddSceneComponentIfMissing<LevelUpEffects>(
                effects => effects.Initialize(progression, realtime.Progression, combatantViews, waterSprayMaterial));
        }

        // The entry screen says when the served content is newer than this client reads.
        private string ContentNotice()
        {
            return contentReport != null && contentReport.UpdateRequired
                ? ClientMessages.Text(texts, contentReport.FallbackCode)
                : string.Empty;
        }

        // Why the client left its World or its account session, shown once by the next entry
        // screen.
        private string TakeExitNotice()
        {
            var code = notices.Take();
            return code.Length > 0 ? ClientMessages.Text(texts, code) : string.Empty;
        }

        // Returns the scene's existing component, or a new one initialized before it activates.
        private static T AddSceneComponentIfMissing<T>(Action<T> initialize)
            where T : Component
        {
            var existing = FindAnyObjectByType<T>();
            if (existing != null)
            {
                return existing;
            }

            var gameObject = new GameObject(typeof(T).Name);
            gameObject.SetActive(false);
            var component = gameObject.AddComponent<T>();
            initialize?.Invoke(component);
            gameObject.SetActive(true);
            return component;
        }
    }
}
