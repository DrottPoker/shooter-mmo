# Unity Client Architecture

The Unity client in `src/Client` presents the World and predicts local
movement. It connects to DirectoryService and GameService over HTTP, SocialService over
WebSocket and SimulationWorker over UDP. The [services](PROJECT_ARCHITECTURE.md#repository-boundaries)
own authoritative state.

- **Code structure** - [assemblies](#assemblies), [runtime](#runtime-structure),
  [bootstrap](#persistent-client-bootstrap) and [extension rules](#extension-rules).
- **Connection** - [session state](#client-session-state), [reconnect](#restoring-a-lost-connection),
  [realtime networking](#realtime-networking-layer) and [diagnostics](#client-diagnostics).
- **Content** - [startup](#content-resolution-at-start), [World entry](#refresh-before-entering-a-world),
  [downloads](#downloadable-assets) and [Addressables](#content-loading-with-addressables).
- **UI** - [scene flow](#scene-and-ui-flow), [window manager](#ui-window-manager),
  [input](#input-actions-and-player-prefabs) and [UI kit](#ui-kit-and-theme).
- **Gameplay** - [movement](#local-player-lifecycle), [inventory](#inventory-client),
  [actors](#world-actor-and-interaction-client), [social](#social-client),
  [chat](#chat-client), [parties](#party-client), [combat](#combat-client),
  [progression](#progression-client) and [quests](#quest-client).
- **Rendering and tests** - [bodies](#player-bodies), [crowd performance](#crowd-performance)
  and [test architecture](#test-architecture).

See [Game Features](GAME_FEATURES.md) for what players see,
[Equipment Visuals Design](EQUIPMENT_VISUALS_DESIGN.md) for appearance rules
and [Art Pipeline](ART_PIPELINE.md) for imports.

## Project Boundary

The Editor version is pinned in `src/Client/ProjectSettings/ProjectVersion.txt`;
see [Requirements](LOCAL_DEVELOPMENT.md#requirements). Runtime code is split into
one assembly per area, described in [Assemblies](#assemblies), and all runtime
content loads through Addressables, described in
[Content Loading With Addressables](#content-loading-with-addressables).

The maturity level of every client system is listed in
[Engineering Standard](PROJECT_OVERVIEW.md#engineering-standard). The panels
named `Temporary` are stand-ins: a temporary panel only presents state that a
controller owns, so replacing the panel never changes the controller.

The World maps, the local and remote player prefabs, the camera, the input
actions asset, and the spawn points are authored Unity assets; runtime code never
generates them. Runtime presentation creates only replaceable visuals of its own,
such as the destination marker, arrows, corpse capsules, and fallback actor
models, through `RuntimePrimitives`; see [Configuration](#configuration).

How to open, run, and build the client is in
[Unity Client](LOCAL_DEVELOPMENT.md#unity-client).

## Folder Layout

`src/Client/Assets` holds:

| Folder | Holds |
| --- | --- |
| `Scripts` | Runtime code, one folder and assembly per area |
| `Editor` | The Editor-only assembly `Mmorpg.Client.Editor` |
| `Tests` | The EditMode and PlayMode test assemblies |
| `Content` | Runtime content loaded through Addressables, and `Player/PlayerBodyModels.asset` |
| `Prefabs` | `Player`: the player and body prefabs; `WorldActors`: actor presentation prefabs |
| `Scenes` | `LoginMenu`, `CharacterSelect`, and the World scenes |
| `Input` | The `PlayerControls` input actions asset |
| `Art` | What the art pipeline imports: models, Animator controllers, appearance catalogs, materials, shaders, textures, and generated terrain; see [Layout](ART_PIPELINE.md#layout) |
| `Settings` | The URP assets in `Settings/Rendering` |
| `AddressableAssetsData` | The committed Addressables settings |

Subfolders of an assembly folder only group files. Every type keeps the
namespace of its assembly, which `ClientAssemblyArchitectureTests` checks. Put a
new file in the folder of its area, and add a subfolder when an area grows a
group of files of its own.

### Scripts

Each folder below `Assets/Scripts` is the assembly of that name. `Gameplay`, the
largest, is split by area:

| Folder | Holds |
| --- | --- |
| `Gameplay` | `WorldSceneContext`, `GameMessageLog`, and `PresentationExecutionOrder` |
| `Gameplay/Player` | The local player: controller, input, route navigator, orbit camera, pointer focus, and destination marker |
| `Gameplay/Movement` | Prediction, local and grounded presentation, and the remote interpolation and render clock that players and Mobs share |
| `Gameplay/Bodies` | Character bodies and their looks, garments, attachments, and materials, the corpse bodies, the remote player view, and `CharacterBody` |
| `Gameplay/Animation` | Human and creature locomotion and their Animator drivers |
| `Gameplay/Cloth` | The cloth chains on the bodies with their solver and scheduler; the cloth math itself is the assembly `Mmorpg.Client.Cloth` |
| `Gameplay/Eyelids` | The eyelids of the bodies, their blink schedule, and its scheduler |
| `Gameplay/Diagnostics` | The Debug menu's collision and path overlay and its settings |
| `Gameplay/Cutaway` | The building cutaway: `BuildingCutawayController`, the frame's decisions of its buildings and rooms, `BuildingCutawayDecision` and `RoomCutawayDecision`, `WorldCutaway`, the boxes of the hidden parts, `UndrawnBoxes`, the ground ray past both, and `RendererConcealment`; see [Building Cutaway](#building-cutaway) and [Places And Transitions](#places-and-transitions) |
| `Gameplay/Places` | The change of place: `PlaceTransitionPresenter` with its rules in `PlaceTransitionCover`, `WorldPlaceEnvironment`, `SceneLighting`, and `UndergroundEnvironment`; see [Places And Transitions](#places-and-transitions) |
| `Worlds/Cutaway` | `BuildingCutaway`, the authored values of a building that opens, `RoomCutaway`, those of an underground room whose pieces are cut, `UndergroundKitPiece`, the imported values of one cut piece of an underground kit, and `BuildingCutawayRules` |
| `Networking/Channels` | A channel per feature of the realtime client, each an interface with its implementation; see [Realtime Networking Layer](#realtime-networking-layer) |
| `Ui/Kit` | The themed widgets of the permanent UI, the layer table, and the window manager; see [UI Kit And Theme](#ui-kit-and-theme) and [UI Window Manager](#ui-window-manager) |
| `Ui/Inventory` | The inventory windows and the logic of what their actions send; see [Inventory UI](#inventory-ui) |
| `Ui/Progression` | The experience bar, the level-up banner and world effect, and their rules; see [Progression Client](#progression-client) |
| `Ui/Hud` | The combat HUD: the player and target frames, the ability bar and the action bar with their slots and tooltips, the message line, the cast bar, the health bars and damage numbers over the world, and the death overlay; see [Combat HUD](#combat-hud) |

### Editor

| Folder | Holds |
| --- | --- |
| `Editor` | `ClientAddressablesLayout`, `IconImportRules`, and `WorldCollisionBaker` |
| `Editor/Art` | The import side of the art pipeline: model import rules, appearance catalogs, project materials, topology maps, manifests, and `CreaturePresentationBuilder`, and `GameViewCapture`, the [capture of the game views](ART_PIPELINE.md#capturing-the-views-from-the-game) in Play Mode |
| `Editor/Cloth` | Cloth measurement, the stress motions, and the cloth fixtures for the art pipeline's checks |
| `Editor/Wardrobe` | The Wardrobe window and its preview |
| `Editor/Build` | The player build: `ClientPlayerBuild`, the build method of `tools/Build-Client.ps1`, `ClientBuildKindSettings`, the player settings of each build kind, and `ClientBuildFile`, which bakes the environment and the build stamp into every player build |
| `Editor/DevelopmentTools` | The Inventory Item Grants window and its process runner, the DirectoryService Address Override window, and the Ignore Bundled Content and Pseudo Locale switches |
| `Editor/DevelopmentWorlds` | The development World builders and, in `Rooms`, the underground room maps, their layout, the water that a map gives a room, `UndergroundRoomWater`, and `UndergroundRoomBuilder`, which builds the rooms, their water with the World Builder's waterfall code, and their entrances; see [Development Worlds](DEVELOPMENT_WORLDS.md) |
| `Editor/WorldBuilder` | The [World Builder](DEVELOPMENT_WORLDS.md#world-builder). `WorldBuilderPlacement` connects the palette and Scene view to `WorldBuilderCreate` and `WorldBuilderSpawns`. `WorldBuilder` rebuilds and validates scenes on edits, discard and bake. `TerrainCarver` applies terrain strokes before water beds and keeps the original samples in a hidden part of the terrain asset |
| `Editor/Water` | `WaterAssets`, which writes the water's textures and materials, and the water of the World Builder: the builders of the lake, river, sea, and waterfall meshes, the beds the water carves, the editors of their shapes, and the water validation. The underground room builder uses the waterfall's column, spray, and churn from here for a room's waterfall |
| `Editor/Ui` | `UiSpriteImportRules` and `UiThemeBuilder`, the import and build side of [UI Art](ART_PIPELINE.md#ui-art) |
| `Editor/Rendering` | `OccludedSilhouetteRendererSetup`, which puts the [occluded character silhouette](#occluded-character-silhouette)'s renderer feature on the URP renderers |

The item catalog, Actor Studio, Spawn Authoring, and Quest Studio windows live
in the shared WorldData package at `src/Shared/WorldData/Editor`.

### Tests

| Folder | Holds |
| --- | --- |
| `Tests/EditMode` | The EditMode assembly, with a folder per area: `Art`, `Bodies`, `Cloth`, `Combat`, `Core`, `Cutaway`, `Items`, `Movement`, `Networking`, `Places`, `Progression`, `Protocol`, `Quests`, `WorldActors`, and `Worlds` |
| `Tests/EditMode/Fixtures` | Test-owned fixtures: a collision world, an item catalog, actor content, the quest catalog, and a copy of the quest content |
| `Tests/Shared` | The assembly `Mmorpg.SharedTests`: test sources that the .NET test projects compile too and that the EditMode and PlayMode tests run, the PlayMode tests also in a built player |
| `Tests/PlayMode` | The PlayMode assembly; `Player` holds the goldens that run in a built player |

[Test Architecture](#test-architecture) says where a new test goes.

### Editor Commands

Every Editor command of the project sits below `MMORPG > Tools`, and a new one
goes there too:

| Command | Does | Described in |
| --- | --- | --- |
| `Addressables > Apply Client Layout` | Reapplies and validates the Addressables layout | [Content Loading With Addressables](#content-loading-with-addressables) |
| `World Collision > Bake Open Scene`, `Bake World Scenes` | Bakes World collision | [Rebuild And Bake Workflow](DEVELOPMENT_WORLDS.md#rebuild-and-bake-workflow) |
| `Development Worlds > Rebuild Development World 1 Environment`, `Rebuild Development World 2 Environment` | Rebuilds a development World scene | [Rebuild And Bake Workflow](DEVELOPMENT_WORLDS.md#rebuild-and-bake-workflow) |
| `Inventory Item Grants` | Development items, currency, and corpses for offline characters | [Development Item Tools](#development-item-tools) |
| `DirectoryService Address Override` | Points Play Mode at another DirectoryService than the local environment's | [Another DirectoryService For Development](LOCAL_DEVELOPMENT.md#another-directoryservice-for-development) |
| `Item Catalog` | Edits item definitions and vendor profiles | [Unity Editor Workflow](../content/items/README.md#unity-editor-workflow) |
| `Content > Actor Studio`, `Content > Spawn Authoring` | Edits actors and their spawns | [Unity Content Tools](../content/README.md#unity-content-tools) |
| `Content > Quest Studio` | Edits quests and quest chains | [Quest Studio](../content/README.md#quest-studio) |
| `Art Pipeline > Wardrobe`, `Update Appearance Catalogs`, `Create Missing Materials`, `Build Creature Presentations`, `Measure Cloth`, `Write Cloth Fixtures` | Art pipeline tools | [Art Pipeline](ART_PIPELINE.md) |
| `UI > Build UI Fonts`, `UI > Build UI Theme` | Makes the UI font assets and fills the UI theme from its sprites | [UI Art](ART_PIPELINE.md#ui-art) |
| `Water > Create Water Textures And Materials` | Writes the water's textures and materials | [Water](ART_PIPELINE.md#water) |
| `Rendering > Add Occluded Silhouette To Renderers` | Puts the silhouette's renderer feature with its shader on every URP renderer | [Occluded Character Silhouette](#occluded-character-silhouette) |
| `World Builder` | Sculpts terrain, paints vegetation, places water, props and spawns, finds objects, checks problems and bakes collision | [World Builder](DEVELOPMENT_WORLDS.md#world-builder) |

## Assemblies

Runtime code under `Assets/Scripts` is split into one assembly per area. Each
folder holds one asmdef, and every reference between client assemblies points to
a lower layer, so the compiler rejects a cycle or an upward dependency. The
layers from the bottom up:

| Assembly | Owns | Client references |
|---|---|---|
| `Mmorpg.Client.Cloth` | `ClothPose`, the cloth's target pose on plain data, `ClothSprings`, the springs that swing the cloth on it, `ClothWorld` and its Burst jobs, `ClothMath`, and the cloth's data types | none |
| `Mmorpg.Client.Api` | `ApiClient`, HTTP contracts, `ApiError` | none |
| `Mmorpg.Client.Core` | `ClientSession` with `IClientSession` and `ClientSettings`, `ClientEnvironment`, `ClientBuildInfo` with `ClientBuildStamp`, `ClientAddressOverride`, `ClientConfig`, `ClientLog`, `SceneNames`, `ClientAddresses`, `ClientAssets`, `RuntimePrimitives`, `ClientTexts`, which reads the text tables, `ClientText`, a text that rule code names by key, and `ClientContentResolver` with its manifest, cache, and transport, which resolves content at start and on a stale join | Api |
| `Mmorpg.Client.Worlds` | World scene catalog, `ClientSceneLoader`, collision loading and authoring, the water: `WaterBody`, `WaterSurfaces`, `WaterWaves`, `WaterShaderGlobals`, and `WaterRendererFeature`, `OccludedSilhouette` and `OccludedSilhouetteRendererFeature`, the [occluded character silhouette](#occluded-character-silhouette), the hand-built groups marked by `WorldBuilderGroup` and shapes `WorldBuilderShape`, `TerrainStroke`, `LakeShape`, `RiverShape`, `SeaShape`, `WaterfallShape`, and `WorldBuilderTerrain`, `BuildingCutaway`, the values of a building that opens, and `RoomCutaway`, those of an underground room whose pieces are cut, `UndergroundKitPiece`, those of one cut piece of an underground kit, with `BuildingCutawayRules`, and `CameraRendering`, which makes a camera render as another does, with the pipeline's settings | Core |
| `Mmorpg.Client.Networking` | `RealtimeSimulationClient` with its transport `IRealtimeTransport` and `LiteNetLibRealtimeTransport`, and its parts: `RealtimeSession` with `IRealtimeSession`, `RealtimeMessageTable`, `RealtimePresenceRegistry`, a channel per feature such as `IRealtimeCorpseChannel`, `RealtimeDiagnostics` with `IRealtimeDiagnostics`, `RealtimeSender`, and `RealtimeConnection`; `NetworkMovementSession`, `ClientSessionRecovery`, `WorldExit`, and `ProgressionClientState`, which the items, quests, and UI read the character's level from | Api, Core, Worlds |
| `Mmorpg.Client.Items` | Inventory, corpse, and vendor client state, prediction, and rules, the item catalog, presentation catalog loading | Api, Core, Networking |
| `Mmorpg.Client.Quests` | The quest catalog, the joined character's quest log and its loading, quest progress, the quest dialog's entries, and quest notices, described in [Quest Client](#quest-client) | Api, Core, Networking, Items |
| `Mmorpg.Client.Gameplay` | Local and remote players with `LocalPlayerSource`, orbit camera, input, click-to-move navigation, pointer focus, game messages, prediction, remote player and Mob interpolation, player bodies and the garments their equipment shows, creature animation, the building cutaway of buildings and underground rooms, `WorldSceneContext` | Cloth, Api, Core, Worlds, Networking |
| `Mmorpg.Client.WorldActors` | Actor and interaction state, the shared pointer picker, the world menu and its providers, interaction targeting, actor and corpse presentation, the concealment of the characters on a hidden storey, the water wakes | Api, Core, Worlds, Networking, Items, Gameplay |
| `Mmorpg.Client.Combat` | `CombatClientController` and `CombatClientState`, the combat state mirror, `AbilityClientController`, `ClientAbilityCatalog`, the bars' models `AbilityBar` and `ActionBar` on `SlotBar`, `AbilitySlotRules`, `ActionSlotRules`, and `QueuedAbilityUse`, `ActionBarClientController`, the selected target, `Tab`, combat targeting and approach, the combatant view locator, the target ring, death and projectile presentation | Core, Networking, Items, Gameplay, WorldActors |
| `Mmorpg.Client.Ui` | Every panel including the combat HUD, the UI kit and theme, the inventory and quest windows, drag and drop, `ClientOperationState` | Api, Core, Worlds, Networking, Items, Quests, Gameplay, WorldActors, Combat |
| `Mmorpg.Client.App` | `ClientBootstrap`, the composition root | The same as Ui, and Ui |

The client assemblies also reference the shared runtime packages they use:
`Mmorpg.GameProtocol`, `Mmorpg.GameSimulation`, `Mmorpg.WorldData`, and
`Mmorpg.WorldData.Client`, the item presentation catalog. Core and App
reference `Mmorpg.WorldData` for the text catalog, which Core loads and App
passes on, as [Content Text](#content-text) describes. Gameplay references
`Mmorpg.WorldData.Client` so a body reads the garments of the items it wears
without the inventory's assembly. Cloth references the packages `Unity.Burst`,
`Unity.Collections`, and `Unity.Mathematics`; Gameplay references Cloth,
`Unity.Mathematics`, and `Unity.Collections`. Worlds references
`Unity.RenderPipelines.Core.Runtime` and `Unity.RenderPipelines.Universal.Runtime`
for the renderer features of the water and the silhouette and for `CameraRendering`, so Gameplay copies a
camera's pipeline settings without a reference of its own. Ui references
`Unity.TextMeshPro`, because every new text is TextMesh Pro, as
[Text And Fonts](#text-and-fonts) describes.

Ui is the top feature area; only the App composition root, which creates the
panels, sits above it. Ui and App reference Combat, because the combat HUD and
the inventory's live arrow count read its state. Each namespace equals its
assembly name. Areas that read `ClientSession` reference Api as well, because
the session caches Api contracts.

The Editor-only `Mmorpg.Client.Editor` assembly references Core, Worlds,
Gameplay, Cloth, Combat, Items and WorldActors for the Editor-only
[Play Mode checkpoints](MANUAL_TESTING.md#play-mode-checkpoints), and Ui,
whose theme the UI builder fills, the shared WorldData editor, the WorldData actor editor,
whose compiled World actors the collision bake adds resource nodes from, the
Addressables editor assemblies, and the shared protocol and simulation
packages, whose versions the build stamp holds. It also holds the import side of the art
pipeline, such as `ArtModelImportRules`, the import rules for every model the art
pipeline exports to `Assets/Art/Models`, `BuildingModelImport`, the import step
that gives a building's model its colliders and its configured `BuildingCutaway`
(see [Buildings](ART_PIPELINE.md#buildings)), `UndergroundRoomModelImport`, the
import step that gives an underground room's model its colliders and its
lights (see
[Underground Rooms](ART_PIPELINE.md#underground-rooms)),
`UndergroundKitModelImport`, the import step that gives an underground kit's
model its colliders and an `UndergroundKitPiece` on every cut piece (see
[Underground Kits](ART_PIPELINE.md#underground-kits)), all with the collider
and light code of `StaticModelParts`, and `ArtAppearanceCatalogs`, which
writes the appearance catalogs of the exported bodies; see
[Unity Import Rules](ART_PIPELINE.md#unity-import-rules). For the
[capture of the game views](ART_PIPELINE.md#capturing-the-views-from-the-game),
which signs in and enters a World through the running client as the PlayMode
tests of the live stack do, it also references Api, Networking, App, whose
`ClientBootstrap` holds the running client's session, and
`Unity.ResourceManager`, whose handle the World scene's load returns. It
references `Unity.RenderPipelines.Core.Runtime` and
`Unity.RenderPipelines.Universal.Runtime` so `OccludedSilhouetteRendererSetup`
can put its feature on the URP renderers. Gameplay
shows its internals to the Editor assembly, besides the EditMode and PlayMode
tests, so the capture dresses its bodies with `WorldSceneContext`'s shared
`BodyMeshes` and `BodyMaterials` and keeps their lids out of `EyelidScheduler`.

`ClientAssemblyArchitectureTests` pins the exact declared references of every
client assembly, including shared and package assemblies, the layer order, and
the namespace rule. It reads the asmdef files because Unity adds
`UnityEngine.UI` to every compiled assembly. A new dependency is a deliberate
change: add the asmdef reference, keep it pointing down, and update the test.

Every project assembly, the client, Editor, and test assemblies as well as the
shared packages, has a `csc.rsp` with `-warnaserror+` next to its asmdef. Unity
applies a response file only to the assembly whose asmdef sits beside it, so a
compiler warning in project code fails compilation in the Editor, in
`tools/Run-UnityEditorTests.ps1`, and in the CI Unity gate, as
`TreatWarningsAsErrors` in `Directory.Build.props` fails the .NET build, while
package code keeps its warnings. A new asmdef needs the same file, and every
script must live in an asmdef, because the predefined `Assembly-CSharp`
assemblies have no response file; `ClientAssemblyArchitectureTests` fails
otherwise.

## Packages And Rendering

`Packages/manifest.json` pins every package to an exact version, and the package
lock records what resolved. The manifest lists only packages the client uses; a
package is added when a feature needs it. The shared code comes in as local file
packages from `src/Shared`: `com.mmorpg.game-protocol`,
`com.mmorpg.game-simulation`, and `com.mmorpg.world-data`.

- The GameProtocol package's `Generated` folder is written by
  `tools/ProtocolGenerator` from the protocol schema, including stable `.meta`
  files, so a protocol change never needs a Unity Editor step; see
  [Schema And Generator](REALTIME_PROTOCOL.md#schema-and-generator).
- GameSimulation, the deterministic movement code that the worker runs too, has
  no Unity dependency.
- The client pins the upstream LiteNetLib Unity package by commit.
  [LiteNetLib Package Resolution](LOCAL_DEVELOPMENT.md#litenetlib-package-resolution)
  describes the dependency check. Changing the source of the same version
  requires no client rollout or server update.
- `com.unity.pipeline` is the Editor automation package that the Unity CLI and
  coding agents use to drive a running Editor. No client code references it. Its
  runtime and security rules are in
  [Unity Editor Automation](LOCAL_DEVELOPMENT.md#unity-editor-automation-with-unity-cli).
- The project has no project-wide Input System actions asset; gameplay input
  uses the `PlayerControls` asset referenced by the local player, see
  [Input Actions And Player Prefabs](#input-actions-and-player-prefabs).

The client renders with the Universal Render Pipeline. `PC_RPAsset` and
`Mobile_RPAsset` in `Assets/Settings/Rendering` each own one Universal Renderer
that uses the package default post-processing data. Graphics settings and the
`PC` quality level use `PC_RPAsset` (4x MSAA, HDR, 80 m shadow distance), and the
`Mobile` quality level uses `Mobile_RPAsset` (no MSAA, no HDR, 40 m shadow
distance); the shadow maps are described below. Both assets provide the camera's depth and opaque textures, without
downsampling on PC, because the water shaders read the ground and the color
behind their surfaces. Both renderers carry `WaterRendererFeature`. It selects
the nearest water depth, shades that surface before the other transparent
objects and copies the camera color to `_WaterSceneColorTexture` for the
waterfalls. See [Water](ART_PIPELINE.md#water). Both
renderers also carry `OccludedSilhouetteRendererFeature`, which draws the
[occluded character silhouette](#occluded-character-silhouette). Every project
material uses a URP shader or one of the project's URP shaders for lit materials,
water and sky. The runtime fallback presentation sets both
`_BaseColor` and `_Color`, so it stays correct in any pipeline. There is no
baked lighting. The [surface lighting](#surface-lighting) supplies a runtime
Volume on HDR.

The skin, garment and building cutaway shaders extend URP 17.7 Lit. When
upgrading URP, compare their material inputs with the package's
`Shaders/LitInput.hlsl`. Preserve the paint, dye and fade fields in
`UnityPerMaterial` across passes. Build the Windows player as well as running
Play Mode, since the build compiles variants that the Editor may never draw.

`ClientBootstrap` owns one `ClientGraphics` across scenes. It reads the local
`Mmorpg.Graphics.v1` PlayerPrefs entry at startup. `GraphicsOptions` validates
the rendering values and the Windows player checks the saved display against
the current monitor's modes. A missing mode leaves the current display alone.
With no saved settings, the project defaults stand. On first application the
client clones the active URP asset for the current quality level. It changes
render scale, MSAA, shadow distance and main light shadow map resolution on
the copy. Texture mip limits and VSync use `QualitySettings`, and the FPS cap
uses `Application.targetFrameRate`. Disposal restores the pipeline and releases
the copy. In the Editor it also restores the original global values.

The sun's shadow map is split into cascades by the distance from the camera,
because one map over the whole shadow distance has texels of ten centimeters
and more, which show as blocks in the shadow of a body. The orbit camera stays
within 15 m of the character, so the first cascade holds the character and what
stands around it at every zoom:

| Quality level | Shadow map | Cascades | Ends of the cascades | Soft shadows |
| --- | --- | --- | --- | --- |
| `PC` | 4096, 2048 per cascade | 3 | 20 m, 44 m, 80 m | High |
| `Mobile` | 2048, 1024 per cascade | 2 | 16 m, 40 m | Low |

A shadow texel of the first cascade is about two centimeters wide at 16:9, and
wider on a wider screen. The sun of a World scene takes its soft shadow quality
from the pipeline asset, so the quality level decides it; a quality set on the
light itself would override it. In the town of Development World 2 a frame
draws about twice the shadow casters with three cascades as with one, 459
against 219 from the spawn, since a house or a wall that reaches into two
cascades is drawn into both. With a crowd it is the bodies: in the stress arena
with 400 bots, measured on 2026-12-06 in the Editor's Play Mode at 1166 by 526
pixels with the default camera at the spawn, a frame drew about 10,000 shadow
casters, so a body is drawn into two to three cascades, and the sun's shadow
cost 2.8 ms of a 13.0 ms frame. A body therefore casts the sun's shadow only
while it can reach a view, as
[Body Shadows Within Reach Of A View](#body-shadows-within-reach-of-a-view)
describes.

The URP global settings reference `Assets/DefaultVolumeProfile.asset` as the
default volume profile, with the neutral values URP creates, so a fresh Library
creates no new profile. A player build rewrites the shader prefiltering data in
`PC_RPAsset` and the runtime settings list of the global settings for its own
use; `tools/Build-Client.ps1` and `tools/Run-UnityTests.ps1` put both back
afterwards, as [Build The Client](LOCAL_DEVELOPMENT.md#build-the-client)
describes.

## Runtime Structure

```text
ClientBootstrap (Mmorpg.Client.App, the composition root, survives scene changes)
  +-- ClientConfig, its Addressables handle held while the bootstrap lives
  +-- ClientNotices, what the next entry screen tells the player
  +-- ClientSession with the ClientSettings of the environment, the build stamp, and the configuration
  |   +-- ClientSessionRecovery (forced sign-out) and WorldExit (every way out of a World)
  |   +-- WorldReconnect (a lost connection) with a WorldJoin on the bootstrap's ApiClient
  +-- LocalPlayerSource, which WorldSceneContext fills
  +-- ApiClient
  +-- RealtimeSimulationClient (owns the transport and the frame)
  |   +-- RealtimeConnection over LiteNetLibRealtimeTransport
  |   +-- RealtimeSession (IRealtimeSession)
  |   |   +-- NetworkMovementSession while a session is joined
  |   +-- RealtimeMessageTable, one entry per server message type
  |   +-- RealtimePresenceRegistry (spawned players, looks, world actors)
  |   +-- channels: movement, players, looks, items, corpses, world actors,
  |   |   world interactions, combat, quests, progression, character stats, admin
  |   +-- RealtimeDiagnostics (IRealtimeDiagnostics) and RealtimeSender
  +-- ClientContentReport, the current set resolved by ClientContentResolver
  +-- created once the content is resolved:
  +-- ProgressionClientState (the controlled character's level and experience)
  +-- CharacterStatsClientState (the controlled character's stat sheet and Gear Power)
  +-- InventoryClientController
  |   +-- ClientItemCatalog
  |   +-- InventoryClientState (confirmed and shown state, pending operations)
  |   +-- InventoryOperationPredictor
  |   +-- InventoryItemStateChangePatch
  |   +-- InventoryServerRevisionFollower
  +-- CorpseClientController
  |   +-- CorpseClientState
  +-- WorldActorClientController
  +-- WorldInteractionClientController
  |   +-- GatheringClientState
  +-- CombatClientController
  |   +-- CombatClientState
  +-- AbilityClientController
  +-- WorldInputFocus and GameMessageLog
  +-- ShardLoadingScreen (covers the join and the first World view)
  +-- PlayerBodyLookSetting with PlayerLookLink, and PlayerEquipment
  +-- PlayerBodyTintSetting and WorldDebugViewSettings
  +-- account-session validation, and the release of a World scene left outside the panels

The active scene while the content check runs
  +-- ContentCheckPanel (one status line on TemporaryEntryScreen, no form)

LoginMenu and CharacterSelect
  +-- LoginMenuPanel or CharacterSelectPanel (code-built uGUI on TemporaryEntryScreen)
      +-- ClientOperationState
      +-- API coroutine flow
      +-- the bootstrap's ClientSession and the exit notice, and for CharacterSelect its
          ClientSessionRecovery, WorldExit, ClientNotices, and a WorldJoin of its own

World scene
  +-- WorldSceneContext (scene-authored composition root of the scene)
  |   +-- LocalPlayer prefab, RemotePlayer prefab, and PlayerSpawn references
  |   +-- runtime LocalPlayer instance after an accepted join, set in LocalPlayerSource
  |   +-- runtime remote player views, each a root of the World scene
  |   +-- PlayerBodyContent, PlayerBodyMeshes, PlayerBodyMaterials, PlayerCorpseBodies
  +-- Places with WorldPlacesAuthoring (scene-authored by the world builder)
  +-- runtime components that ClientBootstrap adds:
      +-- PlaceTransitionPresenter with the scene's WorldPlacesAuthoring
      +-- WorldPlaceEnvironment (the light of an underground place)
      +-- WorldCover (runtime uGUI of the UI kit, black while the place changes)
      +-- BuildingCutawayController with the scene's WorldCutaway, which its readers share
      +-- WorldMenuController
      +-- WorldActorPresentationController and CorpsePresentationController
      +-- CutawayConcealment
      +-- WaterWakePresentation
      +-- VegetationPresentation (in Worlds with painted vegetation)
      +-- WorldInteractionTargetingController
      +-- CombatTargetingController, CombatProjectilePresentation,
      |   CombatDeathPresentation, TargetRingPresentation
      +-- MovementDestinationMarker
      +-- WorldNameplates (runtime uGUI)
      +-- ExperienceBar and LevelUpBanner (runtime uGUI of the UI kit)
      +-- LevelUpEffects (the golden motes of a level-up)
      +-- InventoryWindows (runtime uGUI of the UI kit, themed by UiTheme)
      +-- GameMenu (the game menu and its Settings page)
      +-- ReconnectNotice (runtime uGUI of the UI kit) over a World whose connection is
      |   restored
      +-- temporary uGUI: TemporaryWorldInteractionPanel, TemporaryWorldContextMenu,
          TemporaryGameMessagePanel, TemporaryDebugMenu, TemporaryAdminMenu
      +-- CombatHud (runtime uGUI of the UI kit)

LocalPlayer prefab
  +-- CharacterController
  +-- CharacterBody
  +-- PlayerInput and LocalPlayerInput
  +-- LocalPlayerController
  +-- PlayerVisual with PlayerBodySlot (PlayerBodyModels, also in the RemotePlayer prefab)
      +-- runtime Body (HumanMaleBody or HumanFemaleBody prefab instance)
          +-- Animator with HumanLocomotion, CharacterLocomotionAnimator
          +-- PlayerBodyAppearance (combined parts, look, tint)
          +-- ClothChainSolver
  +-- CameraTarget
  +-- LocalPlayerCamera
      +-- Camera and AudioListener
      +-- OrbitCameraController

Realtime movement
  +-- NetworkMovementSession
  +-- UnityWorldCollisionLoader and UnityWorldCollisionStream
  +-- baked WorldData chunks
  +-- LocalPlayerNavigator
  |   +-- shared MovementPathPlanner on a background thread
  +-- ClientMovementPrediction
  +-- shared PlayerMovementSimulation
  +-- RemoteMovementPresenter
      +-- RemoteMovementInterpolation and RemoteRenderClock
      +-- grounded presentation
      +-- RemotePlayerView (routed by WorldSceneContext)
      +-- RemoteActorMovement in MobView (routed by WorldActorPresentationController)

World pointer input
  +-- WorldInputFocus, owned by ClientBootstrap
  +-- WorldMenuController, providers sorted by WorldMenuOrder
  |   +-- WorldPointerPicker, every target under the pointer, nearest first
  |   +-- CombatTargetingController (Combat, first: Attack or Select)
  |   +-- WorldInteractionTargetingController (WorldInteraction: capabilities, Loot)
  |   +-- PlaceTransitionMenu (WorldInteraction: the way through an opening, Examine)
  |   +-- itself (WalkAndExamine: Walk here, Examine)
  |   +-- TemporaryAdminMenu while it is open (Teleport here)
  +-- TemporaryWorldContextMenu (replaceable runtime uGUI)
  +-- GameMessageLog, owned by ClientBootstrap
  |   +-- TemporaryGameMessagePanel (replaceable runtime uGUI)
  +-- MovementDestinationMarker

Combat (World scene, created at runtime by ClientBootstrap)
  +-- CombatantViewLocator (local player, remote players, world actor views)
  +-- CombatTargetingController (owns the selected target; the abilities read it)
  |   +-- CombatTargetModel (the selected target and how it follows the attack target)
  |   +-- CombatClickRules, CombatTargetSelection, CombatApproachPlanner
  |   +-- TabTargetRules and TabTargetCycle (the candidates of Tab and their order)
  |   +-- CombatLoadoutRules (weapon range from the item catalog)
  +-- TargetRingPresentation (replaceable ring under the selected target)
  +-- CombatProjectilePresentation (replaceable arrows and bolts)
  +-- CombatDeathPresentation
  +-- WorldNameplates (runtime uGUI nameplates over Mobs)
  |   +-- NameplatePresentation (pure rules, colors, and texts)
  |   +-- NameplateHealthSlide (the shown health and its slide)
  +-- CombatHud (runtime uGUI of the UI kit, in Ui/Hud)
      +-- UnitFrameView (the player frame and the target frame)
      +-- HudSlotBarView with ten HudSlotView, twice (the ability bar; AbilityBar,
      |   AbilitySlotRules, and QueuedAbilityUse in Combat are its model)
      +-- ActionBarHud (the action bar on the second row; ActionBar, ActionSlotRules, and
      |   ActionBarClientController in Combat are its model)
      +-- SlotBarDragDrop for each bar, on one AbilityDragCoordinator
      +-- AbilityTooltip (the text, shown in the inventory's tooltip view), HudMessageLine
      +-- WorldHealthBars, FloatingDamageNumbers, DeathOverlay
      +-- CombatHudPresentation and AbilityBarPresentation (pure labels and values)
```

## Persistent Client Bootstrap

`ClientBootstrap` creates itself after the first scene loads, through
`RuntimeInitializeOnLoadMethod` with `AfterSceneLoad`, on an object that
survives every scene change. It owns the `ClientSession`, one
`RealtimeSimulationClient`, the `ProgressionClientState`, the
`CharacterStatsClientState`, one
`InventoryClientController`, and the quest,
corpse, world actor, world interaction, and combat controllers, observes scene
transitions, and has `WorldExit` release the World when an active World scene is
left outside the normal panel flow. A configuration without its runtime
primitive material, debug line material, or arrow model logs a warning, because
markers and fallback models then draw with the error shader in a player build,
the Debug menu draws no lines, and arrows fly as plain bars.

The bootstrap starts in two steps, because the controllers need the content
that the client resolves from GameService:

1. `Awake` creates what does not depend on content: the configuration, the
   `ClientSession` with the `ClientSettings` of the environment, the build
   stamp, and the configuration, as
   [Environment And Build Stamp](#environment-and-build-stamp) describes, the materials
   and the arrow model, the UI theme, `ApiClient`, the body tint setting,
   `RealtimeSimulationClient`, which `Initialize` composes with those settings,
   `ClientNotices`, `ClientSessionRecovery`, `WorldExit`, and `WorldReconnect`,
   which runs its attempts as the bootstrap's coroutines and which the
   bootstrap's `Update` ticks. The account-session check starts in `OnEnable`.
2. `Start` runs one coroutine. It shows `ContentCheckPanel` in the active
   scene, the entry screen with the title and the status line
   `ui/login/checking-content` from the bundled `ui` table, and resolves the
   content set as [Content Resolution At Start](#content-resolution-at-start)
   describes. Then it builds the text catalog from the resolved tables, creates
   and initializes the progression state, every controller, and the look link,
   removes the panel, sets
   `IsContentReady`, and composes the active scene.

No controller and no panel that needs content exists before the check ends. A
scene that loads during the check is composed when the content is ready, and
the services stay passed explicitly; nothing finds content through a static or
a `Find` call. PlayMode tests wait for `IsContentReady` with
`PlayModeClient.WaitForContent` before they load a scene. They reach the running
client's session through `ClientBootstrap.Session`, to sign in and select as the
entry screens do, and `PlayModeClient.UseGameService` points it at another
DirectoryService, such as an unreachable one, through an internal method of
`ClientSession` that only the test assemblies see.

`ClientBootstrap` is the only composition root, and no runtime assembly
references it. It creates the persistent services and passes them explicitly to
every component that needs them; there is no static service access. Scene
controllers that it creates at runtime are added to an inactive GameObject, given
their dependencies through `Initialize`, and then activated, so `Awake` and
`OnEnable` already see them. Tests construct the same components with their own
dependencies.

The local player exists only after `WorldSceneContext` spawned it in `Start`,
after the bootstrap initialized everything else, so nobody can be handed the
player at `Initialize`. The bootstrap hands every component that needs it the
one `LocalPlayerSource` instead, which tells who the local player is right now,
as [Local Player Lifecycle](#local-player-lifecycle) describes. No runtime code
searches the scene for a service or the player, or asks for `Camera.main`, except
in three places that `ClientServiceAccessTests` lists with their reasons: the
bootstrap's guard against a second bootstrap, its `AddSceneComponentIfMissing`,
which keeps a component that a scene already has, and `UiCanvas` of the UI kit,
which adds the EventSystem that uGUI needs when the scene has none. The cloth
scheduler, which serves every body, gets the camera that renders the World from
`WorldSceneContext` with the local player.

When a scene loads, the bootstrap composes it. Every composed scene first gets
its one `UiWindowManager`, which the bootstrap hands to the scene's windows and
panels, as [UI Window Manager](#ui-window-manager) describes. LoginMenu gets
`LoginMenuPanel` and CharacterSelect gets `CharacterSelectPanel`, each with the
text of the code that `ClientNotices` holds, which it takes so the notice shows
once, as [Entry Screen Notices](#entry-screen-notices) describes. In a World
scene, the scene-authored `WorldSceneContext` receives the client session, the
realtime session and its movement, player, look, and admin channels, the local
player source, the pointer focus, and the body settings before `Start` runs, and
the bootstrap adds the runtime components listed in
[Runtime Structure](#runtime-structure). A component the scene already has is
kept.

When a World scene is replaced by another scene while the client session still
has a World, the bootstrap starts `WorldExit.Release` for that World, which
[Client Session State](#client-session-state) describes. The release is bound to
the exact simulation session, so it never clears a newer World, and if the
graceful leave fails after the scene already changed, it closes UDP so
SimulationWorker can run its disconnect cleanup.

## Content Resolution At Start

The client resolves rules data and texts at start. The content set is the
item catalog `core`, the quest catalog `core`, the ability catalog `core`, and
the text tables of the source locale `en` that `ClientConfig` bundles, by their
table id. A separate [asset release](#downloadable-assets) can supply the
item presentation catalog, icons, models, audio, World scenes and collision. Which agreements between a client build and the servers this leaves is
in [Client And Server Agreement](PROJECT_ARCHITECTURE.md#client-and-server-agreement).

A Shard Group serves the content, so the client reads the Shard list first and
asks the group of the first Shard that is online, or of the first one when none
is. Enter World asks the group of the chosen Shard. At start the client waits
at most 3 seconds for the list, as for the manifest after it. Without a list it asks
the address of its own configuration, and it starts with its bundled content when
that has none.
[The Address Of A Shard's Group](#the-address-of-a-shards-group) says where that
is.

`ClientContentResolver` in `Mmorpg.Client.Core` does the work in plain C#. It
takes the group's address, an `IClientContentTransport`, a
`ClientContentCache` folder, and one `ClientContentRequest` per file: kind, id,
locale, the format version this build reads, the bundled text, and the
loader's validator. `ClientItemCatalog.ContentRequest`,
`ClientQuestCatalog.ContentRequest`, `ClientAbilityCatalog.ContentRequest`, and
`ClientTexts.ContentRequests` build the requests, and the bootstrap wires the real `UnityWebContentTransport` and
the cache below `Application.persistentDataPath/content`. EditMode tests drive
it with a fake transport and a temporary folder.

1. It fetches `GET /api/content` with a 3 s limit and a 1 MiB cap; a refused
   connection fails at once. The whole check ends within 20 s: a download gets
   at most 10 s and never more than what is left of the 20 s.
2. Every file of the set must be listed in the manifest, in the format version
   this build reads, and the manifest itself in format 1. When the manifest
   supplies a set revision, the matching entries must reproduce it. A build
   that cannot resolve the full set requires an update.
3. For each file, in order: the bundled file when its revision is the
   manifest's; otherwise the cached file of that revision; otherwise a download
   from the manifest `url`, which is relative to the group's address when
   it starts with one `/` and otherwise must be an absolute http or https URL.
   A `sizeBytes` or a body above 16 MiB is refused, and the transport stops
   reading at the cap.
4. A cached or downloaded file is used only when its length is the manifest's
   `sizeBytes`, it is UTF-8, the loader's own check accepts it, which computes
   the revision from the content again, and it states the manifest's revision,
   the expected id and locale, and the format version this build reads. A
   cached file that fails is deleted and downloaded once.
5. A downloaded file is cached only after it validated, through a temporary
   file that is then moved to
   `<kind>/<id>/<revision>.json` or `text-table/<locale>/<id>/<revision>.json`.
   After a successful resolution the other revisions and leftover temporary
   files of each file are deleted, so the cache keeps one revision per file. A
   cache that cannot be read or written is never fatal; its problem is logged
   as a warning.

It is all or nothing. When the manifest cannot be fetched or read, does not list
a file of the set, or a download or a check fails, the client runs with its
complete bundled set and logs the reason as a warning with the code
`content_unavailable`. A format newer than the build reads gives
`client_update_required` and the login screen shows the message.

### Refresh Before Entering A World

The report computes its revision from the files actually selected, even when
they came from the build. Enter World rechecks the manifest before looking
up the scene. A manifest without the combined revision can supply startup
text but cannot authorize entry. When unchanged this costs one small request.
If a bundled catalog failed to load, the refresh skips bundled copies and
revalidates cached or downloaded files. Every `WorldJoin`
includes the active asset revision in the combined hash when a release is
installed. On a reconnect the loaded World keeps its current set.
GameService compares the revision and the
worker's catalogs as [Versions Of A Join](SERVICE_FEATURES.md#versions-of-a-join)
describes.

On `content_refresh_required`, CharacterSelect shows the content check status
and runs the resolver again. `ClientBootstrap` requires the same account, the
CharacterSelect scene and no active simulation. It rejects a fallback and
builds the whole candidate, including the combined text index and the item
presentation lookup, before changing any controller. In one synchronous step
it replaces the text lookup used by persistent services, updates abilities,
discards inventory predictions and pending reads, resets the quest log and
publishes the new report. The next join reads fresh character state.

The panel retries the ticket once. A failed refresh keeps the previous set
and shows the reason. A second change during the attempt asks the player to
try again. A reconnect still owns a World and never changes its content.
A stale reconnect returns to CharacterSelect with a notice. Enter World then
runs the same update path. No catalog changes during combat or trade.

Trust: the manifest comes from the address that the configured DirectoryService names, like
every API answer of a group, and a file is trusted because its content hashes to the revision the
manifest names. The catalogs feed prediction and UI only; the servers stay the
authority for every rule.

Two development aids show it working:

- The F2 Debug menu's Network tab lists each resolved file with the first 8
  characters of its revision and where it came from, `bundled`, `cache`, or
  `downloaded`, and the fallback code and reason. The log has one line per file.
- `MMORPG > Tools > Ignore Bundled Content` sets the `PlayerPrefs` key
  `ClientContentResolver.IgnoreBundledContentPreference`, read at the next
  start of Play Mode in the Editor and development builds. No bundled file then
  counts as current, so every file comes from the cache or a download; the
  bundled set stays the fallback. In the Editor the bundled files always equal
  the served ones, so without it the download path never runs.

## Configuration

`ClientConfig` is a ScriptableObject at
`Assets/Content/Config/ClientConfig.asset`, defined in `Assets/Scripts/Core`. The
bootstrap loads it through Addressables in `Awake`, synchronously, and keeps its
handle until the bootstrap is destroyed, which also keeps the referenced bundled
content loaded. A missing configuration logs a warning and uses local fallback
endpoints.

| Field | Checked-in value | Used for |
| --- | --- | --- |
| Request timeout | 10 s | Every HTTP request |
| Realtime timeout | 10 s | Realtime join and leave deadlines and the UDP disconnect timeout |
| Session validation interval | 30 s, clamped to 2 to 60 s | The account-session check while no connection is alive, as [Unauthorized Recovery](#unauthorized-recovery) describes |
| Reconnect window | 60 s, clamped to 1 to 120 s | Time from the last World packet to CharacterSelect, including the 10 s realtime timeout. See [Restoring A Lost Connection](#restoring-a-lost-connection). |
| Item gameplay catalog | `core.item-catalog.json` of the local WorldData package | The bundled item catalog of the [content set](#content-resolution-at-start) |
| Quest catalog | `core.quest-catalog.json` of the local WorldData package | The bundled quest catalog of the content set |
| Ability catalog | `core.ability-catalog.json` of the local WorldData package | The bundled ability catalog of the content set, which the ability bar reads |
| Text tables | Every table of `Text/en/` of the local WorldData package | The bundled text tables of the content set |
| Runtime primitive material | `Assets/Art/Materials/M_RuntimePrimitive.mat`, URP Lit | Primitives that runtime presentation creates |
| Debug line material | `Assets/Art/Materials/M_DebugLines.mat`, URP Unlit | The Debug menu's collision and path lines |
| Arrow model | `Assets/Art/Models/Projectiles/BronzeArrow.fbx` | Arrows in flight and on an archer's string |
| Water ring material | `Assets/Art/Water/M_Water_Ring.mat`, URP Particles Unlit | The rings of the [water wakes](#water-wakes) |
| Water spray material | `Assets/Art/Water/M_Water_Spray.mat`, URP Particles Unlit | The spray of the water wakes |
| Building cutaway fade shader and variants | `Assets/Art/Shaders/BuildingCutawayFade.shader` and the materials below `Assets/Art/Materials/Cutaway`, written by `BuildingCutawayFadeVariants` | The [building cutaway](#building-cutaway)'s fading parts, with their shader variants in a player build |

The runtime primitive material references put the material and its shader into
the Client Content bundle. The bootstrap passes the material to the components
that create primitives, which create them through `RuntimePrimitives.Create`. A
player build has no default material for URP, so a bare
`GameObject.CreatePrimitive` falls back to the built-in Standard shader, which
URP draws with its pink error shader; only the Editor hides that.
`RuntimePresentationTests` fails on a missing material and on any other
`GameObject.CreatePrimitive` call in the runtime scripts.

SimulationWorker host, runtime, and UDP port come from GameService's short-lived
shard placement response. They are not part of the public shard list and are not
duplicated in client configuration. The address of DirectoryService is not part of the
configuration either: the environment owns it.

### The Address Of A Shard's Group

The client is configured with one address, that of DirectoryService, where it logs in,
reads the characters and the Shard list, and asks for a ticket. Items, bank, Recovery,
quests and content belong to a Shard Group, and the server names the group's
address for each Shard, as
[The Shard List](GAME_SERVICE_MODULES.md#the-shard-list) describes. The client
never builds it. `ShardGroupAddress` reads it: an absolute http or https URL, or a
path below the configured address. A Shard that names no address, or one that
cannot be used, is reached at the configured address.
`ClientSession.GroupAddress` is the one of the selected Shard, which the inventory
and the quest controllers use.

### Environment And Build Stamp

An environment is a checked-in file of `src/Client/Environments`, such as
`local.json`, with its `name` and its `directoryServiceBaseUrl`, the address of
DirectoryService and the one place that names where a client connects; how to add one is in
[Environments](LOCAL_DEVELOPMENT.md#environments). `ClientEnvironment` reads
and checks it: the name is lowercase letters, digits, and hyphens and equals
the file name, and the address is an absolute http or https URL without user
information, query, or fragment, kept without its trailing slash.

`ClientBuildInfo.Load` gives the bootstrap the environment of the running
client and its `ClientBuildStamp`: the kind, `Editor`, `Development`, or
`Release`, the commit, whether the working tree had changes, the UTC time of the
build, and which servers the build fits: the realtime protocol version and the
simulation revision of the code it was built from. A worker must support the
protocol and match the simulation as [Versioning](REALTIME_PROTOCOL.md#versioning)
describes. The Editor
has none, because it runs the code of its own project.

- The Editor reads `Environments/local.json` of its project itself, so it
  always runs `local` without a build step, and its stamp is the Editor's.
- A player reads only `Config/client-build.json` of the Client Content bundle:
  the environment and the stamp that its build baked in. `ClientBuildFile`, a
  build processor of the Editor, writes that file into
  `Assets/Content/Config` before the Addressables content build of every player
  build and deletes it afterwards, so it never exists in the project
  otherwise, and Git ignores it. A build that fails or is cancelled leaves the
  file behind, so `ClientBuildFile` also deletes it as soon as the Editor has
  no build running, and when the Editor loads its scripts. `ClientPlayerBuild` names the environment and
  the stamp that `tools/Build-Client.ps1` asks for, and adds the two versions
  of the code that it builds; any other build, from
  `File > Build Profiles` or a test player, bakes `local` with the commit of the
  checkout, and its kind follows the build's Development flag. Nothing a player
  does on its machine changes it short of changing the game files.
- A client without a valid environment logs an error and runs with the
  environment `missing`, whose address never resolves, so every request fails
  with an error that names it.

`ClientAddressOverride` decides the development override of that
address once at start: a development player takes `-directoryServiceBaseUrl <url>`
from its command line, the Editor takes the PlayerPrefs key that `MMORPG >
Tools > DirectoryService Address Override` sets, and a release build ignores both
and logs that it did. An override that is no absolute http or https URL is
ignored with a warning.

`ClientSettings` carries all of it, read once: `Environment`, `Build`,
`DirectoryServiceOverride`, and `DirectoryServiceBaseUrl`, the override or else the
environment's address, which every request to DirectoryService uses. The bootstrap logs the
environment, the stamp, and the address at start. The login screen's footer
shows the environment and the stamp, the protocol version and simulation
revision of a development or release build included, from the `ui` texts
`ui/login/build-*`, and
a warning line with `ui/login/address-override` while an override is active,
and logs the same lines as `Login screen shown`; the F2 Debug menu's Network
tab shows them under Build. `ClientEnvironmentTests`, `ClientBuildInfoTests`,
`ClientAddressOverrideTests`, and `ClientBuildKindSettingsTests` cover the
files, the Editor's environment, the baked file, the override rule per kind,
and the build kinds.

### What A Release Build Leaves Out

`ClientBuildStamp.HasDevelopmentTools` is false only in a release build. A
release build:

- creates no F3 Admin menu at all, so it also offers no `Teleport here`;
- ignores the override of the address;
- fills in no development login, and offers neither the switch that records
  the client measurements nor `Ignore Bundled Content`, through
  `Debug.isDebugBuild`, which is false in exactly the release builds.

The game menu and the F2 Debug menu are available in every build.

### Content Text

The client shows the names and texts of items, quests, and world actors from
one `TextCatalog`, never from the gameplay catalogs or the realtime protocol. `ClientTexts.TryLoad` reads
the text tables that the [content check](#content-resolution-at-start)
resolved, checks each against its revision, and joins them; [Text Tables](../content/README.md#text-tables) describes the
tables and their keys. The bootstrap loads the catalog once and passes it to
the inventory, quest, world actor, corpse, and world interaction controllers,
and to the look link, the combat HUD, the login and character panels, and the
F2 Debug menu, which show messages.

- `ClientItemCatalog` answers every name from it: `GetDisplayName`,
  `GetEquipmentSlotName`, `GetCategoryName`, `GetTagName`, `GetStatName`,
  `GetVendorName`, and `CurrencyName`. An id that the gameplay catalog does not
  know is shown as it is.
- `ClientQuestCatalog` owns its copy of the compiled quest catalog, which
  carries no text. Once the copy validates, it fills every title, offer,
  progress, and completion text, objective text, and line in it from the text
  catalog, so the quest windows and notices read a quest definition whole.
- `WorldActorClientEntry` names an actor when it spawns: its `DisplayName`
  and `ExamineText` by the actor definition id of the spawn, and
  `MenuOptionLabel` and `CapabilityName` by that id and a capability id.
  `WorldInteractionClientState` keeps the actor of the open interaction as
  `ActiveTarget`, so the panels ask it for `ActiveDisplayName` and
  `CapabilityName`. An id from the network that cannot be part of a key is
  shown as it is.
- `CorpseSourceText.Name` names who left a corpse: the character name that a
  character's corpse carries, or the Mob's name by the actor definition that a
  Mob's corpse carries. `CorpseClientState` names the corpses near the player
  and the open corpse view with it, and `ClientQuestCatalog.ActorName` names
  the Mob of a quest drop message.
- `ClientMessages.Text` gives the text for a code: one that a server sent
  with an error, a closure, or the notice of a committed action, or one that
  the client gave a failure it found itself, as
  [Messages](../content/README.md#messages) describes. It fills the
  placeholders of the text with the named values of the message, writes the
  English diagnostic to the log, and shows the unlisted text with the code for
  a code that has no text. The inventory, corpse, quest, world interaction,
  and gathering states store that text, never a diagnostic, and a request
  that a service refused shows the text of the code in its problem details.
- A failure that the client finds itself follows the same rule: it has a
  stable code and an English diagnostic, the player reads the text of the
  code, and the diagnostic goes to the log and never to the screen. A request
  that got no usable answer has the code `request_timeout`, `network_error`,
  or `invalid_response`, or `invalid_inventory_response` and
  `quest_log_invalid` for a snapshot or quest log that cannot be read; a
  realtime failure carries its code in `RealtimeClientError`; a World that the
  World scene catalog cannot resolve is `world_scene_unavailable`, and a World
  scene that fails to load is `world_scene_load_failed`; a catalog that cannot
  load is `item_catalog_invalid` or `quest_catalog_invalid`, an outdated one
  `item_catalog_update_required` or `quest_catalog_update_required`, whose
  texts ask the player to enter the World again, and served content in a newer
  format than the build reads is `client_update_required`.
  `ClientMessages.Text(texts, ApiError)` and
  `AccountEntryPresentation.ErrorText` resolve every kind of failure by its
  code, except that the login and character screens name the configured
  address for a request that never reached it. The creators of
  `InventoryClientError`, `CorpseClientError`, and `QuestClientState.SetFailed`
  pass the text of the code; an error without a text shows the text of its
  code, and `InventoryClientError.ToDisplayMessage` adds the correlation id of
  a failed request with the client text `ui/inventory/error-correlation`.
  `ApiError.ToDiagnostic` and `RealtimeClientError.ToDiagnostic` build log
  lines only. `ClientFailureTextTests` and `AccountEntryTests` pin the rule.
- A text that the catalog lacks shows its key in brackets, such as
  `[item/weapon.iron_sword/name]`, so a missing text is seen on screen. When
  the tables cannot be read at all, the client logs an error and runs with an
  empty catalog.

`ClientTextsTests` fails when the configuration does not list every table of
`TextTableIds.All`, so a new table cannot be forgotten.

The client's own labels and sentences come from the `ui` table, as
[Client Texts](../content/README.md#client-texts) describes. A window gets the
text catalog from the bootstrap and asks it for a text by key, with
`TextCatalog.Get`, or with `TextCatalog.Format` and named `MessageArgument`
values for a text with placeholders. Rule code that explains itself to the
player, such as `QuestRewardFit`, reads the texts of the catalog it already
takes: `ClientItemCatalog.Texts` and `ClientQuestCatalog.Texts`.

The item rules return why a move, a loot, or a trade is refused as a
`ClientText`, never as a sentence: `ClientText.Of` with a key such as
`ui/items/inventory-full` and named `ClientTextArgument` values, a plain text,
a number, a text key such as an equipment slot or currency name, or a nested
`ClientText` for a reason inside a sentence. `ClientText.Literal` wraps a
sentence that is finished already, such as the error of a controller.
`InventoryTargetAdvisor`, `CorpseTargetAdvisor`, the predictions,
`VendorClientRules`, `InventoryQuickMoves`, and `InventoryDropPlanner` pass the
reason on, and a test compares keys; `VendorClientRules.FormatAmount` returns
an amount of the currency as a `ClientText` too. Only the code that shows it
calls `Resolve`: the inventory windows for a drop, right-click, or trade they
refuse, and the inventory and corpse controllers and `InventoryClientState`,
which turn the reason into the error text of an operation they do not send or a
prediction they undo. The controllers write their own errors from the table
too, with the text catalog they hold, so an error leaves them as the text the
player reads.

The inventory windows take the text catalog from the bootstrap in
`InventoryWindows.Initialize` and hand it to the Equipment, Inventory, and
storage windows, `InventorySlotPresentation`, and `UiDialog`. A window joins
texts only with a text that names both parts, such as
`{place} slot {number}` or `{first} or {second}` for a list of slots; rich text
tags, line breaks between tooltip lines, and numbers stay in the code. An item
operation that was sent says nothing, so `InventoryInteractionResult` carries a
text only for an operation that was not sent.

The quest windows, the quest tracker, the quest messages, the item rule
reasons, the inventory, equipment, storage, Bank, Recovery Storage, corpse, and
vendor windows, the errors of the item, corpse, and world interaction
controllers, the login and character selection panels with
`AccountEntryPresentation` and their notices, the reconnect notice over the
World, the status texts of the combat HUD from
`CombatHudPresentation`, the experience bar and the level-up banner from
`ExperienceBarPresentation`, and the world menu with its Walk here, Examine,
Attack, and Loot options, corpse names, and game messages are converted.
`WorldMenuController`, `WorldInteractionTargetingController`, and
`CombatTargetingController` take the text catalog from the bootstrap in
`Initialize`, and `ItemSlotView` and `ItemSlotGrid` take it from the inventory
windows. The literals inside the `Temporary` panels and the F2 Debug and F3
Admin menus stay English by decision. A technical failure that the client finds
itself shows the text of its code, as [Content Text](#content-text) describes.
`ClientTexts.PseudoLocalePreference` makes the bootstrap load the
pseudo-locale, which `PseudoText` builds from the resolved tables.

## Client Session State

`ClientSession`, in `Mmorpg.Client.Core`, is the client's in-memory view of its
account session: a cache, not an authority. `ClientBootstrap` creates one in
`Awake` and passes it through `Initialize` to every component that needs it.
The bootstrap also provides `ContentRevision` from the last installed set.
It survives a sign-out. The session itself has four groups of facts.

| Facts | Members | Transitions and their owners |
| --- | --- | --- |
| Client settings | `Settings`, a `ClientSettings` with the environment, the build stamp, the address of DirectoryService and its override, the request and realtime timeouts, the interval of the account-session check, and the reconnect window | None: the bootstrap reads them once at start, as [Environment And Build Stamp](#environment-and-build-stamp) describes |
| Account sign-in | `Auth`, `SessionToken`, `IsAuthenticated` | `SignIn`, by `LoginMenuPanel` after a login or registration. `SignOut`, by `CharacterSelectPanel` on Log Out and when it finds no account session, and by `ClientSessionRecovery` |
| Selection | `SelectedCharacter`, `SelectedShard` | `Select`, by `CharacterSelectPanel` whenever its state changes, and with the shard of the join ticket |
| World | `ActiveSimulationSession`, the simulation session of the World the client is in | `EnterWorld`, by `CharacterSelectPanel` after the worker accepted the join, and by `WorldReconnect` after a join restored a lost connection. `LeaveWorld`, by `WorldExit` |

Each transition raises its one event when it changed something: `SignedIn`,
`SignedOut`, `SelectionChanged`, `WorldEntered`, and `WorldLeft`. `SignIn`
also empties the selection and the World, and `SignOut` empties everything, so
a reader of the selection or the World listens to those two as well. Readers
take `IClientSession`, which has the facts and the events but no transition. The
inventory and quest controllers listen to the sign-in, sign-out, and selection
events: a new account or character empties their state, and a session that is
already joined then reads the inventory and the quest log at once, as a join
does. `EnterWorld` replaces the session of a World the client is in, so a join
after a lost connection can keep the World.

The World and the realtime connection are two facts with one owner each.
`IRealtimeSession.JoinedSession` is the session that the worker accepted, while
the connection is joined or leaving, and it is gone at every end of the
connection; what sends on the connection, such as a world interaction, reads
it. `ActiveSimulationSession` is the World the client is in; it outlives the
connection until a way out of the World leaves it, and that way out names it by
its simulation session.

`WorldExit`, in `Mmorpg.Client.Networking`, owns every way out of a World but a
forced sign-out. Each leaves the client session's World by the exact simulation
session id, so an exit that completes late never clears a newer World:

| Way out | Started by | What happens |
| --- | --- | --- |
| Logout or Leave Shard | The game menu or Debug menu | `Leave` requests an exact-session UDP leave and ignores a second request while waiting. A refused leave that keeps the connection joined stays in the World. Otherwise CharacterSelect loads with the account still signed in. An accepted leave keeps its `BodySeconds` in `ClientNotices` for the countdown. During reconnect the client aborts the join and leaves immediately without sending the old session id on a different connection |
| A World scene left outside the panel flow | `ClientBootstrap`, when another scene replaces a World scene while the World is set | `Release`: a graceful leave while the connection is joined to that session, UDP closed when it fails, so the worker runs its disconnect cleanup, and then the World of that session is left. A connection joined to another session stays. An accepted leave keeps its `BodySeconds` as `Leave` does |
| A joined World whose scene fails to load | `CharacterSelectPanel` | `Release`, as above, and CharacterSelect stays |
| A World scene that starts without a joined connection | The Debug menu's session check | `LeaveUnjoinedWorld`: the World is left and CharacterSelect loads |
| A connection that ended in a way that does not reconnect | `WorldReconnect`, which listens to `IRealtimeSession.UnexpectedlyDisconnected`, decides by `ReconnectRules`, and hands such an end to `LeaveEndedWorld` | The World is left and the code is posted as the notice; a World scene goes to CharacterSelect, or to LoginMenu without an account session. `account_session_replaced` goes to `ClientSessionRecovery` instead |
| A lost connection that could not be restored | `WorldReconnect`, when its window ends or an attempt is refused for good | `LeaveLostWorld`: the World of the lost session is left, the notice is `reconnect_failed`, and a World scene goes to CharacterSelect |

A forced sign-out, after a 401 from GameService or `account_session_replaced`
from the worker, goes through `ClientSessionRecovery`, as
[Unauthorized Recovery](#unauthorized-recovery) describes. The persistent
bootstrap validates an authenticated account session at the configured
interval, also outside the active World scene.

### Restoring A Lost Connection

`WorldReconnect`, in `Mmorpg.Client.Networking`, is the one owner of a lost
connection. `ClientBootstrap` creates it in `Awake`, ticks it in `Update`, and
runs its attempts as the bootstrap's coroutines; tests pass their own clock and
runner. It listens to `IRealtimeSession.UnexpectedlyDisconnected` and decides
by `ReconnectRules`, the one place that names which endings reconnect:

| Ending | Codes | Reconnects | Where the player lands, with which text |
| --- | --- | --- | --- |
| The line dropped, which the server did not ask for | `connection_lost` (the transport timed out or closed), `udp_socket_error`, and `realtime_timeout`, of the network and timeout kinds that only the transport and the clock produce | Yes | The World stays; on giving up, CharacterSelect with `reconnect_failed` |
| A login of the account on another client | `account_session_replaced` | No | LoginMenu with its text |
| GameService exceeded its outage tolerance | `game_service_outage` | No | The client clears its account and returns to LoginMenu. Short outages keep the player in the World. |
| Anything else that the worker decided | Every other `ServerDisconnect` code, such as `session_reconnected`, `session_revoked`, `session_expired`, `udp_rate_limited`, `invalid_packet`, `internal_error`, `death_not_saved`, and the stop of the worker, `server_shutdown`. A server that sends a code of a dropped line decided too | No | CharacterSelect, or LoginMenu without an account session, with the text of the code |
| A protocol or state failure that the client found | Every protocol code, such as `invalid_join_response`, `unexpected_message`, `placement_mismatch`, and `collision_stream_failed` from `DisconnectForClientFailure` | No | The same, mostly with the text for a code without one of its own |

A leave and an abort raise no `UnexpectedlyDisconnected`, so they never
reconnect. `ReconnectRulesTests` names every code that the client makes with a
kind of its own and fails for a new one without a row, fails for a network or
timeout code that is neither a dropped line nor a failed connect, and checks
every protocol code of the client and every disconnect code of the worker
that it reads from the sources.

An ending that does not reconnect, and a dropped line while no World scene is
shown or without an account session, goes to `WorldExit.LeaveEndedWorld`. A
dropped line in a shown World keeps the time of the last packet that
`RealtimeSession` received. `WorldReconnect` fixes both deadlines from that
time. An early socket error waits silently in `WaitingForTimeout` until the
realtime timeout. A late disconnect spends time from the same window. No
retry resets the clock.

```text
Idle -> WaitingForTimeout or Pausing -> RequestingTicket -> Joining -> Idle
                             ^                  |              |
                             +--- retryable failure -----------+
```

- **Pausing.** The first attempt starts at the realtime timeout, or on the
  next tick if it already passed. Later attempts wait 1 s (`PauseSeconds`)
  after the last failure.
- **RequestingTicket.** One attempt at a time asks DirectoryService for a join
  ticket for the lost session's character and shard, through `WorldJoin` on the
  bootstrap's `ApiClient`.
- **Joining.** The ticket must name the same World, worker and runtime.
  A restart returns the player to CharacterSelect for an explicit choice.
- **Success.** The join enters the World of the new session with `EnterWorld`,
  so the World scene goes on, as
  [Local Player Lifecycle](#local-player-lifecycle) describes. The client does
  not tell a resumed body from a new entity beyond `isReconnect`.
- **Failure.** `ReconnectRules.ClassifyAttempt` decides. A dropped line, a
  connection that did not open or closed before its join completed, a worker
  that could not reach GameService (`auth_service_timeout`,
  `auth_service_unavailable`), a request that got no usable answer or a 5xx
  pauses and tries again. The same applies to `shard_unavailable` and
  `simulation_session_worker_unavailable` because a missed heartbeat can
  be temporary. A 401 signs out through `ClientSessionRecovery`. Any
  other refusal ends the attempt immediately.
- **Giving up.** At the end of the window, also during a join, which is
  aborted, and after a definite refusal, the window ends and
  `WorldExit.LeaveLostWorld` leaves the lost World, with the notice
  `reconnect_failed`, or with the code of a version refusal, which has a text of
  its own, as [Version Messages](GAME_FEATURES.md#version-messages) describes. A join
  that the worker accepted before the deadline completes.

An attempt that is over never acts again: every attempt has a number, and the
window's end, a success, and leaving the World raise the current number, so a
late ticket of an earlier attempt starts no join and completes nothing.
Leaving the World or the account in any other way, through `WorldExit`, the
recovery, or a sign-in, stops the window and aborts a join in progress. A loss
right after a success starts a window of its own.

While the window runs, the World scene stays loaded. `WorldSceneContext`
stops the local player's movement at `SessionEnded`, so input neither moves it
nor sends, and the camera still turns. Every channel refuses to send outside a
joined session, and the inventory, corpse, quest, world interaction, and combat
controllers reset their session state at `SessionEnded` as at any end; they
read again when their `Update` sees the session joined. The look link keeps the
local look until the client leaves its World or its account, so the body keeps
its look. `ReconnectNotice` appears at 10 s with up to 50 s remaining.
At 60 s from the last packet the client returns to CharacterSelect. The
worker's timer for keeping a body is independent of this window.

### GameService Action Errors

While GameService does not answer its worker, the worker refuses items, trade,
and quests with `game_service_unavailable` and says so with
`GameServiceAvailabilityChanged`, as
[GameService Outage](SERVICE_FEATURES.md#gameservice-outage) describes.
`RealtimeSession` keeps what it said as `IRealtimeSession.IsGameServiceAvailable`
and raises `GameServiceAvailabilityChanged` once per change. Every join starts
with GameService available, and every end of a session sets it back without the
event, so nothing stays paused across a lost connection; a reconnect that the
worker tells at once is paused again.

The availability change alone opens no panel and posts no message. Only a
refused action displays the error in its own window. An inventory rollback
still marks the returned items. When Inventory, Equipment or Bank already
shows the error, `InventoryWindows` skips the duplicate game message.
Otherwise it shows the refusal without the usual rollback prefix.

A refusal with `game_service_unavailable` stops being true when GameService
answers again, so every place that shows one forgets it on the change to
available: the inventory status line of every inventory window, vendor
included (`InventoryClientState.ForgetRefusal`, which keeps an error that makes
the inventory unusable), the corpse window (`CorpseClientState.ForgetRefusal`),
the interaction panel and the vendor's trade line
(`WorldInteractionClientState.ForgetRefusal`), the reason a gathering stopped
(`GatheringClientState.ForgetStopReason`, which keeps what it gathered), and the
quest log's refused abandon (`QuestClientController`). Each controller listens
to the session for it. Every other text stays, and each line still clears as it
did before: the corpse window and the interaction panel at the next operation
the player starts, the quest log at the next intent, and the inventory only at a
reload or a newer refusal, since a committed operation leaves its line as it is.

### Entry Screen Notices

`ClientNotices`, in `Mmorpg.Client.Core`, holds what the next entry screen
tells the player, so it outlives the scene change. `WorldExit` posts the code
of a World it leaves for an ending, or `reconnect_failed`, and
`ClientSessionRecovery` posts the code of the 401 or of
`account_session_replaced`. The bootstrap takes the code when it composes
LoginMenu or CharacterSelect and passes the panel its text from the messages
table, the same way it passes the login card the notice that the client is
out of date, so a notice shows once. On CharacterSelect the notice goes when
the player starts a join, so it never stands beside the answer of that attempt.

An accepted leave keeps the character and its `BodySeconds` there too.
`ClientNotices.TryGetBody` gives the whole seconds left, rounded up, against
the client's realtime clock, and forgets the body when they are up. The count
is a lower bound, since hits extend a body on the worker without telling the
client, so the text goes at zero and nothing more is assumed; it never blocks
`Enter World`. A lost connection gets no number and no countdown.

## API Layer

`ApiClient` wraps UnityWebRequest in coroutines. It is responsible for:

- Request serialization and response deserialization.
- Bearer authentication headers.
- Configured request timeouts.
- Validation of expected response payloads.
- Structured mapping of HTTP, timeout, network, and invalid-response failures.
- Owned-character complete item-state, focused Bank, and focused Recovery
  Storage reads used by the persistent inventory controller.
- Tracking every request in flight. Unity stops a coroutine without disposing its
  iterator, so each owner disposes its client in `OnDestroy`, which aborts and
  releases any request that has not completed.

`ApiError` carries the failure kind, HTTP status, stable code, message,
correlation id, and the answer's `Retry-After` in seconds, 0 without one. The
code is the server's, or the client's own for a request that got no usable
answer; the message is the diagnostic for the log, and panels display the text
of the code. A login or registration may wait up to 10 seconds in DirectoryService's
password hashing queue, so its timeout is the request timeout plus
`ApiClient.AuthenticationQueueSeconds`, 10 seconds. Array
responses are validated through `JsonArrayUtility` before they reach UI state.

## Client Diagnostics

`ClientLog` is the single Unity Console formatting boundary for runtime flow
diagnostics. It assigns one stable category prefix to each entry:

- `[AUTH]` for account authentication, session logout, and join-ticket issuance.
- `[CLIENT]` for local API flow, transport state, and recovery actions.
- `[SIMULATION]` for accepted simulation joins, accepted leaves, and server
  rejections.

Information entries confirm expected state transitions. Failed operations use
Unity error entries, while recovery details that follow an already reported
failure use warnings. Line breaks are normalized before output so remote error
messages cannot create misleading log entries.

Passwords, bearer tokens, join-ticket values, service secrets, and secret
simulation-session tokens must never be passed to `ClientLog`. Stable account,
character, shard, World, worker, runtime, and public simulation-session
identifiers may be logged for local diagnosis.

### Client Measurements

`ClientMeasurements`, in `Gameplay/Diagnostics`, is the one recorder of what the
client measures about itself. The composition root creates it in `Awake` with
the hub's `IRealtimeDiagnostics` and movement channel and the
`LocalPlayerSource`, adds `ClientMeasurementDriver`, which hands it every frame
in `LateUpdate` at `PresentationExecutionOrder.Measurements`, after every
presentation moved, and gives it the remote presentations of each World scene
it composes, `WorldSceneContext` for the other players and
`WorldActorPresentationController` for the Mobs, through `IRemoteMotionSource`.
Nothing searches the scene for it.

It always keeps the numbers that the Debug menu shows, and the menu reads them
through `DebugMenuReadout` and computes none of its own: the frame times of
`ClientTelemetryWindow`, the round trip, the age, rate, and estimated loss of
the owner snapshots, the packet and byte rates, and the local player's
corrections, their count, the hard snaps of 3 m and more, and the latest
distance.

On request it records what a network test needs, and nothing of it is measured
or costs time without a recording:

| Value | How |
| --- | --- |
| Frame times and the round trip | Every frame as distributions, the round trip only while the local player is in the World, and the frames longer than the budget of 60 frames a second, 16.7 ms (`slowFrames`), and of 30, 33.3 ms (`hitchFrames`) |
| Time in the World | The seconds the local player was in the World, which the rates per minute count, so time at the entry screens dilutes none |
| Owner snapshots | The frames received and missing, the largest age, and the silences: a newest snapshot older than 1 s that a new one ends, with their longest |
| Corrections | Every correction of the prediction, which `LocalPlayerController.PositionCorrected` reports, as a distribution of meters, and the hard snaps per minute |
| Rubber banding | `RenderedMotionTracker` reads where the local player is drawn, its transform after the presentation, and counts the part of a frame's horizontal movement that the walk speed does not explain; a frame without a bound player or with another player starts over, so a join or a reconnect counts no jump. The largest jump, the frames with a jump of 0.25 m or more, and the total |
| After a silence | The largest correction and jump in the 2 s after a silence ended, such as an outage of the line |
| Remote entities | Every frame each source reports, for the other players and the Mobs that snapshots move, whether `RemoteMovementPresenter.IsStarved`: the render time passed the newest state while the entity still moved between its two newest states, and the extrapolation of 0.5 s ran out, so it stands where the next snapshot should have moved it on. A standing entity is not starved. The entity-seconds seen and starved, the starvations, and the longest |
| Reliable intents | The intents sent and the seconds to their results, over all and per kind of `RealtimeIntentKinds`. A recording turns `IRealtimeDiagnostics.IntentTimingEnabled` on, the channels report each intent's operation id through `RealtimeSender` when it leaves and when its result arrives, and the timing is off again when the recording ends |

`StartRecording(label)` opens
`<persistentDataPath>/measurements/<yyyyMMdd-HHmmss>-<label>.jsonl`, and
`StopRecording()` writes the last interval and the summary and returns the
summary. The file holds one `ClientMeasurementRecord` as JSON per interval of
five seconds, `kind` `interval`, and the summary of the whole recording, `kind`
`summary`, as its last line. Tests call the methods; in the Editor and
development builds the Debug menu's Network tab has the switch `Record
measurements to a file`, which shows the file and what the running recording
measured so far. `ClientMeasurementsTests` covers the statistics, the jump
detector on constructed tracks, a recording that writes only on request, and the
Debug menu's numbers. The network part of the live stack test shows on the real
client that the detector reads what is drawn: a development teleport of 8.5 m,
which the presentation shows as a hard snap, must come out as a jump of the
same size in one frame.

## Realtime Networking Layer

`RealtimeSimulationClient` is the client's one network entry point: a
persistent MonoBehaviour owned by the bootstrap that owns the transport and the
frame. It composes the parts below, all in `Mmorpg.Client.Networking`, polls the
transport once per `Update`, and exposes the parts. A feature never takes the
hub: `ClientBootstrap` hands each feature controller the narrow interfaces it
needs through `Initialize`, usually its channel and `IRealtimeSession`.

The hub reaches the network only through `IRealtimeTransport`: start and stop,
connect, send bytes on a channel with a delivery method, poll, wake the send
thread, the round trip time, and the four events it handles: connected,
disconnected with the reason and the data the server put into the disconnect,
received bytes with their channel and delivery, and socket error.
`LiteNetLibRealtimeTransport` implements it with one
LiteNetLib `NetManager` on the protocol's channels with synchronized events, so
every event fires inside the poll that the hub's `Update` runs on Unity's main
thread, and it returns each packet's reader to LiteNetLib's pool once the hub
handled the packet. Its `NetManager` runs `RealtimeSealingPacketLayer`, which
seals and opens every datagram with `RealtimeClientTransportSecurity` and the
keys of the current join, with the managed ChaCha20-Poly1305, as
[Transport Security](REALTIME_PROTOCOL.md#transport-security) describes;
`Connect` takes the keys, and `Stop` zeroes them. The session derives them from
the placement's transport key, sends the join request with the ticket's proof,
and zeroes its own copies at once. The transport only moves bytes. `ClientBootstrap` composes
the hub's parts with `Initialize` and the client settings, on the LiteNetLib
transport and Unity's realtime clock; the session takes its join and leave
deadlines and the transport's disconnect timeout from the settings' realtime
timeout. EditMode tests and the live stack test pass their own transport and
clock to the internal `Initialize`. A part read before `Initialize` throws.

| Part | Owns | Features read it through |
| --- | --- | --- |
| `RealtimeSession` | The connection state machine: join, leave, abort, their deadlines, every way a session ends and the events that announce it, the validation of a join acceptance, the joined session, the Shard rules, whether its worker reaches GameService, and the movement session. It handles the six session messages: `JoinAccepted`, `JoinRejected`, `LeaveAccepted`, `LeaveRejected`, `GameServiceAvailabilityChanged`, and `ServerDisconnect` | `IRealtimeSession`: `State`, `IsJoined`, `JoinedSession`, `ShardRules`, `IsGameServiceAvailable`, `SessionJoined`, `SessionEnded`, `UnexpectedlyDisconnected`, `GameServiceAvailabilityChanged`, and the two ways a feature ends a session, `DisconnectForClientFailure` and `Abort`. `WorldJoin` takes `RealtimeSession` itself for `Join`, for CharacterSelect and the reconnect, and `WorldExit` for `Leave` |
| `RealtimeMessageTable` | One entry per server message type: its handler, the states it runs in, the states it is dropped in, and the failure code of every other state | The hub only |
| `RealtimePresenceRegistry` | The spawned players with the latest look of each and of the controlled player, the spawned world actors with their newest state revision, the checks between them, the copies handed to late readers, and the clearing at the end of a session with its despawn events | The player, look, world actor, and combat channels |
| A channel per feature in `Networking/Channels` | The handlers of the feature's message types: decode, checks, and its events, and the feature's send | Its interface, in the table below |
| `RealtimeDiagnostics` | The packet and byte counters, the owner snapshot sequence and its loss estimate, the newest server tick, the snapshot age, the round trip time, the endpoint, and, while a measurement asks for it, the timing of reliable intents to their results | `IRealtimeDiagnostics`, which the [client measurements](#client-measurements) and `CombatServerClock` read |
| `RealtimeSender` | A joined session with a connected server sends the cached encoder's packet on the owner or social channel named by the descriptor. Only operations with an id have result timings. Movement input has its own channel and wakes the transport. | The channels |
| `RealtimeConnection` | The transport and what is known of its one connection: whether it runs, whether the server connected, and the endpoint | The session, the sender, and the diagnostics |

| Channel interface | Server messages | Events and reads | Send |
| --- | --- | --- | --- |
| `IRealtimeMovementChannel` | `SimulationSnapshot`, `OwnerSimulationSnapshot`, `CarryStateChanged` | `SimulationSnapshotReceived`, `OwnerSimulationSnapshotReceived`, `CarryStateChanged`, `MovementSession` | `TrySendMovementInputs` |
| `IRealtimePlayerChannel` | `EntitySpawn`, `EntityDespawn` | `EntitySpawned`, `EntityDespawned`, `SpawnedEntities`, `SpawnedEntityCount` | none |
| `IRealtimeLookChannel` | `EntityAppearanceChanged`, `EntityToolChanged`, `AppearanceIntentResult` | `EntityAppearanceChanged`, `AppearanceIntentCompleted`, `TryGetAppearance` | `TrySendAppearanceIntent` |
| `IRealtimeItemChannel` | `ItemOperationResult`, `OwnerItemQuantityChanged`, `OwnerItemStateChanged` | `ItemOperationCompleted`, `OwnerItemQuantityChanged`, `OwnerItemStateChanged`, `CarryItemStateRevision` | `TrySendItemOperation` |
| `IRealtimeCorpseChannel` | `CorpsePresenceSnapshotChunk`, `CorpseInteractionResult`, `CorpseViewStateChunk`, `CorpseViewClosed` | `CorpsePresenceChunkReceived`, `CorpseInteractionCompleted`, `CorpseViewStateChunkReceived`, `CorpseViewClosed` | `TrySendCorpseInteraction` |
| `IRealtimeWorldActorChannel` | `WorldActorSpawn`, `WorldActorState`, `WorldActorDespawn` | `WorldActorSpawned`, `WorldActorStateReceived`, `WorldActorDespawned`, `SpawnedWorldActors` | none |
| `IRealtimeWorldInteractionChannel` | `WorldInteractionOpened`, `WorldInteractionResult`, `WorldInteractionClosed`, `GatheringState` | `WorldInteractionOpened`, `WorldInteractionCompleted`, `WorldInteractionClosed`, `GatheringStateReceived` | `TrySendWorldInteraction` |
| `IRealtimeCombatChannel` | `CombatIntentResult`, `CombatantState`, `CombatEventBatch`, `OwnerCombatState`, `AbilityIntentResult`, `OwnerAbilityState`, `OwnerAbilityBar`, `AbilityBarIntentResult`, `OwnerActionBar`, `ActionBarIntentResult` | `CombatIntentCompleted`, `CombatantStateReceived`, `CombatEventBatchReceived`, `OwnerCombatStateReceived`, `AbilityIntentCompleted`, `OwnerAbilityStateReceived`, `OwnerAbilityBarReceived`, `AbilityBarIntentCompleted`, `OwnerActionBarReceived`, `ActionBarIntentCompleted` | `TrySendCombatIntent`, `TrySendAbilityIntent`, `TrySendAbilityBarIntent`, `TrySendActionBarIntent` |
| `IRealtimePartyChannel` | `PartyState`, `PartyInvitation`, `PartyNotice`, `PartyLootRoll` | `PartyStateChanged`, `PartyInvitationChanged`, `PartyNoticeReceived`, `PartyLootRollReceived`, pending rolls, latest roster and invitation, member lookup by entity | `TrySendPartyIntent` |
| `IChatConnection` | `ChatMessage`, `ChatResult` | `ChatMessageReceived`, `ChatResultReceived`, `Cleared`, current history and mute deadline | `TrySend`, `TrySilence` |
| `IRealtimeQuestChannel` | `QuestIntentResult`, `QuestLogChanged`, `QuestDropInCorpse` | `QuestIntentCompleted`, `QuestLogChanged`, `QuestDropInCorpse` | `TrySendQuestIntent` |
| `IRealtimeAdminChannel` | `AdminIntentResult`, `AdminStateChanged` | `AdminIntentCompleted`, `AdminStateChanged`, `AdminState` | `TrySendAdminIntent`, also for the `SetLevel`, `GrantExperience`, and `GrantCurrency` kinds |
| `IRealtimeProgressionChannel` | `OwnerProgressionChanged`, `EntityLeveledUp` | `ProgressionChanged`, `EntityLeveledUp`, `Progression`: the controlled character's latest progression as the worker sent it, null until the first one of a joined session and cleared with the session. `ProgressionClientState` follows it, see [Progression Client](#progression-client) | none |
| `IRealtimeCharacterStatsChannel` | `OwnerCharacterStats` | `CharacterStatsChanged`, `CharacterStats`: the controlled character's latest stat sheet as the worker sent it, null until the first one of a joined session and cleared with the session. `CharacterStatsClientState` follows it, see [Equipment Window Stats](#equipment-window-stats) | none |

The session owns an explicit connection state:

```text
Disconnected -> Connecting -> Joining -> Joined -> Leaving -> Disconnected
```

Join and leave are coroutine operations with configured deadlines, structured
errors, and one completion path. A join consumes the complete `JoinShardResponse`,
checks ticket expiry, protocol version, simulation revision, shard identity,
World identity, and exact worker runtime placement, then connects to the provided
UDP endpoint. It sends the id of the short-lived join ticket with a proof of the
ticket's transport key, never a secret, in a versioned reliable ordered packet,
as [Transport Security](REALTIME_PROTOCOL.md#transport-security) describes. Join
acceptance must match the placed character, shard, World, simulation
revision, and collision revision before its non-secret metadata becomes the
joined session, which `CharacterSelectPanel`, or the reconnect, then enters as
the World of `ClientSession`.

`SessionJoined` is raised when the worker accepts a join, before any later
message of that session is handled; the combat controller clears its state
there, because combat revisions start again in every session. The accepted join
also carries the Shard rules, which the session exposes as `ShardRules` while it
is joined, such as whether player versus player attacks are allowed. Join
rejection stays in CharacterSelect and displays the structured server code.
Protocol decoding rejects wrong versions, invalid types, oversized values, and
trailing data.

### One Frame

One `Update` polls the transport. Every connection event and packet of the poll
is handled in the order it arrived, and every handler raises its events at once,
so the events of a poll keep the order of their packets across channels:

1. A connection event goes to the session. The data of a disconnect that holds
   a `LeaveAccepted`, `ServerDisconnect`, or `JoinRejected` first goes through
   the steps below as that message on its channel; the disconnect then
   reaches the session, which counts it as a lost connection only when the
   session has not ended, as
   [A Disconnect With Its Reason](#a-disconnect-with-its-reason) describes.
2. A packet is counted by the diagnostics and dropped when the session already
   ended in this poll, so the first failure reason is the one shown to the
   player.
3. The table reads the message type and checks the channel and delivery that the
   generated descriptor names, before anything else, so even a message that the
   state would drop fails on the wrong channel. A snapshot needs unreliable
   delivery on its descriptor's channel, every other message reliable ordered
   delivery on its descriptor's channel.
4. While a join waits for its answer, a reliable message of the world or owner
   channel waits in the table, because it can overtake `JoinAccepted` on the
   session channel; right after `JoinAccepted` and its `SessionJoined`, the
   table handles the held messages in the order they arrived, as
   [Channels](REALTIME_PROTOCOL.md#channels) describes. A join that collects
   more than `MaximumHeldBeforeJoin` (8,192) fails with
   `join_backlog_overflow`, and a new join forgets what an earlier one held.
5. The table's entry decides by the state: the handler runs, the message is
   dropped, or it fails the session with the entry's code. A client message, or a
   type without an entry, is `unexpected_message`.
6. The handler of the message's channel decodes it, runs its checks, changes the
   state it owns, and raises its events. A message that carries a carry state
   advances the movement session first, and raises `CarryStateChanged` before its
   own event.

After the poll the session fails a join or leave whose deadline passed, and then
finishes a session that ended since the last frame: it stops the transport and
raises `UnexpectedlyDisconnected` for an unexpected end, then `SessionEnded`.

### How A Session Ends

A session ends through a lost connection, a socket error, a deadline, a protocol
failure, a client failure that a feature reports with
`DisconnectForClientFailure`, a `ServerDisconnect`, an accepted leave, or an
`Abort`. Every ending clears the presence, despawning every player and then
every world actor with the ending's code, at a point that each ending pins: a
lost connection and `Abort` clear it after the state changed, so a despawn
listener sees `Disconnected` without a movement session; a protocol failure, a
client failure, and a server disconnect clear it before, in `Joined` with the
movement session; an accepted leave clears it in `Leaving` with the movement
session. The registries are empty when `SessionEnded` fires, and nothing is
replayed.

The session raises `SessionEnded` once whenever a joined session ends for any
reason, including a graceful leave, `Abort`, or a failure while leaving, with a
null error for a leave and an abort. The inventory, quest, corpse, world actor,
world interaction, and combat controllers reset their session-scoped state on
that event, so a pending operation, open view, or corpse presence sequence never
blocks the next join. An end while joined that is no leave and no abort raises
`UnexpectedlyDisconnected` first; `WorldReconnect` then restores a dropped line
or hands the end to `WorldExit`, as
[Restoring A Lost Connection](#restoring-a-lost-connection) describes. An ending
that a poll finds raises its events at the end of the same `Update`, after the
transport stopped; a `DisconnectForClientFailure` outside `Update` raises them
at the end of the next frame; `Abort` raises `SessionEnded` at once. Two rules
hold whatever is called after an ending:

- **No ending loses its events.** A session that was joined ends with exactly
  one `SessionEnded`, and an unexpected end raises exactly one
  `UnexpectedlyDisconnected` before it. An `Abort` while an ended session still
  owes its events raises them at once and adds no `SessionEnded` of its own.
- **A join right after a failure works.** A join first finishes the pending end
  of the previous session: it stops the transport and raises the owed events in
  order, and then starts. A listener that joins again from
  `UnexpectedlyDisconnected`, as a reconnect does, sees `SessionEnded` of the
  lost session before the new transport starts.

A leave rejection keeps the session joined, without what the `Leaving` state
dropped.

If another client logs into the same account, SimulationWorker can send
`account_session_replaced` over the reliable control path. The session ends
and stops its transport, and `WorldExit` hands the end to
`ClientSessionRecovery`, which signs the client session out, logs an `[AUTH]`
error, and loads LoginMenu, whose card says why. The periodic session check at
DirectoryService provides the same recovery when the displaced client is not
connected to a shard.

### A Disconnect With Its Reason

The worker puts the message that ends a connection into the disconnect's data
too, as [The Reason In The Disconnect](REALTIME_PROTOCOL.md#the-reason-in-the-disconnect)
describes, because on a lossy line its reliable copy can be lost or wait behind
a lost packet when the disconnect arrives. `LiteNetLibRealtimeTransport` copies
the data out of LiteNetLib's reader and returns the reader to the pool only when
it holds data: LiteNetLib returns an empty reader's event to its pool by itself,
and recycling it a second time would hand one event out twice. The hub then
handles a disconnect with data in the same poll, while the session is not
disconnected yet:

| Data | What the player sees |
| --- | --- |
| `LeaveAccepted` | A clean leave, as if the answer had arrived: CharacterSelect with the body's seconds |
| `ServerDisconnect` | The end that the code names, as for the reliable message; the stop notice of a stopping worker is one, such as `server_shutdown` |
| `JoinRejected` | The join fails with the server's code |
| None, or anything else | A lost connection, `connection_lost` |

The message goes through the message table on the channel its descriptor names
with reliable ordered delivery, so the state rules of its entry hold: a
`LeaveAccepted` that is not answering a leave fails the session with
`unexpected_leave_response`, as on the channel. A message that already arrived
on the channel ended the session first, so the disconnect after it changes
nothing and the message is never handled twice. The client logs every message
it takes from a disconnect's data.

### Adding A Message Type Or A Channel

A new server message type costs its generated protocol code, one handler in the
channel of its feature, and one table entry, which the channel registers in its
constructor with `RealtimeMessageTable.Register`: the handler, the states it runs
in, the states it is dropped in, and its `unexpected_` code and message. The hub
seals the table when it composes, and a server message type without an entry
fails that composition, so every hub test fails until the type has one;
`EveryMessageTypeHasACase` then asks for its dispatch case.

A new feature channel is an internal class with a public interface in
`Networking/Channels`, in the style of the existing ones. `RealtimeSimulationClient`
creates it in `Compose` with the session, the table, and the sender or the parts
it reads, and exposes its interface. Its constructor registers its message
types; its handlers decode, check, and raise its events; its sends go through
`RealtimeSender.TrySendIntent` with a cached encoder delegate, so a send
allocates only its packet. A channel that keeps state of one session implements
`IRealtimeSessionScoped` and registers with `RealtimeSession.Track`, which clears
it wherever the session drops the session. `ClientBootstrap` hands the interface
to the feature's controller through `Initialize`.

### Delivery

The realtime protocol uses four explicit LiteNetLib channels plus unchanneled
snapshot delivery, as [Channels](REALTIME_PROTOCOL.md#channels) describes:

- The reliable ordered channels separate the session (0), world (2), owner
  (3) and social (4) streams. Session carries joins, leave answers and
  disconnects. World carries presence, looks, corpses and combat. Owner
  carries character operations, results and state, followed by a leave
  request. Social carries party and chat messages independently of those operations.
- Channel 1 uses sequenced delivery for redundant movement input batches. A
  batch also carries the path of its newest input until an owner snapshot
  confirms that path, so a path can never arrive after the inputs that name it.
- Dedicated owner snapshots and chunked remote simulation snapshots use
  LiteNetLib's unchanneled `Unreliable` delivery. LiteNetLib reports these
  packets with receive channel 0, even when a channel number was given to the
  send overload. Server tick, snapshot sequence, message type, and remote chunk
  metadata provide application-level ordering without confusing snapshots with
  reliable control messages. The client recognizes them by the unreliable
  delivery in their generated message descriptor, see
  [Message Descriptors](REALTIME_PROTOCOL.md#message-descriptors), while reliable
  control messages still validate their descriptor's channel explicitly.
- The owner snapshot is the only source for local input acknowledgement,
  prediction reconciliation, and collision-streaming anchors. It carries the
  worker's state after the acknowledged input, and the worker steps once per
  input like the prediction, so a replay of the later inputs lands where the
  prediction stands.
- `IRealtimeMovementChannel.TrySendMovementInputs` wakes LiteNetLib's update
  thread after each batch, so the input leaves at once instead of on the
  transport's next 15 ms update. Remote chunks update admitted remote entities
  and may arrive at a lower fair cadence under dense worker-wide byte pressure.
- Correctly delivered snapshots that overtake join acceptance or remain in flight
  during and immediately after leave are ignored outside the `Joined` state. They
  are not protocol failures because LiteNetLib delivery methods do not provide
  ordering relative to each other.
- While a leave is pending, reliable presence, world actor, interaction,
  corpse, gathering, combat, and item-operation messages that SimulationWorker
  sent before it took the leave can still arrive. Their table entries drop these
  in-flight messages in the `Leaving` state, so a graceful leave never turns
  into a protocol disconnect. A carry state still advances the movement session
  while leaving, without its event. The worker answers the leave at once with
  `LeaveAccepted`, and `Leave` hands its `BodySeconds` to the caller, which
  CharacterSelect counts down; an answer that arrives only as the data of the
  disconnect counts the same, as
  [A Disconnect With Its Reason](#a-disconnect-with-its-reason) describes.

### Presence And The Movement Session

Every accepted simulation session identifies the local player's server-assigned
nonzero network entity id. `RealtimePresenceRegistry` holds the reliable spawn
baseline and subsequent spawn or despawn changes. It survives the transition
from CharacterSelect to the selected World scene, so entities that spawned
before scene loading are still presented through `SpawnedEntities` and
`SpawnedWorldActors`. Conflicting reuse of an active entity id, a player and a
world actor on one id, a world actor state before its spawn, and a combatant
state without presence are protocol failures. Snapshots never create or remove
entities. They update only ids already admitted by the reliable lifecycle.

`NetworkMovementSession` is created only from a validated join response, by the
session, and the movement channel exposes it while the session is joined or
leaving. It owns the server-provided movement settings, initial state, and
admission-fenced carry tuple used by the client. The tuple contains the
monotonic item-state revision, unitless carried weight, and capacity. Reliable
carry-state updates advance the tuple only when their revision is newer. The
client does not maintain a second editable copy of movement speed, tick rate,
gravity, bounds, snapshot frequency, weight, or capacity for an active network
session. The join response must also match the client's compiled
movement-simulation revision and baked collision revision. Either mismatch
aborts activation with a structured client error.

Client and worker need a supported protocol pair and identical simulation
and collision revisions, as [Versioning](REALTIME_PROTOCOL.md#versioning) describes.
What to restart and rebuild after such a change is in
[Unity Client](LOCAL_DEVELOPMENT.md#unity-client). The client checks it twice
before it opens UDP. `WorldJoin` names the client's protocol version and
simulation revision in the join request, and the baked collision revision of the
World that the Shard's list entry names, which `UnityWorldCollisionLoader.TryReadRevision`
reads from the World's collision manifest without loading a chunk or the World
scene, so GameService refuses a mismatch before it issues a ticket. An
unreadable manifest stops the client before it requests a ticket. Then
`RealtimeSession.Join` checks the placement that GameService answered, as the
second line of defence, before the transport starts, before any ticket is spent
and before a body appears for other players; the check of the acceptance in
`NetworkMovementSession.TryCreate` stays as the last. Each mismatch fails the
join with one of the [version codes](SERVICE_FEATURES.md#versions-of-a-join).

A reconnect meets the same refusals from GameService and from its own check, and
both give up at once, because waiting does not change them. The notice that
CharacterSelect shows is then the text of the refusal instead of `reconnect_failed`,
so the player learns which side to update. `ReconnectRules.VersionRefusalCodes`
lists the codes, and `ReconnectRulesTests` keeps the list equal to the codes
that GameService refuses a join with.

## Downloadable Assets

`ClientAssetRelease` stages a complete [asset release](DEPLOYMENT.md#asset-releases)
only at CharacterSelect. A pinned index up to 4 MiB lists a binary catalog up
to 64 MiB and as many as 16,384 bundles up to 2 GiB each and 32 GiB in total.
The client checks the index hash, format, Unity version and platform. It checks
cached file lengths and SHA-256 digests on a background thread. It downloads
missing or corrupt files to unique temporary paths and verifies them before
moving them into `Application.persistentDataPath/AssetReleases`. The cache
stores immutable files by digest and retains older versions for rollback.

At subsystem registration, `ClientAssets` clears the active release and its
bundle path transform so the next play session starts with the installed files.
`ClientAssets` uses explicit locations from the release for presentation,
scenes and collision. The Addressables internal id transform maps
`mmorpg-bundles/<name>` to verified local files, including Windows paths.
The startup catalog owns `Config/`. A missing remote address cannot silently
select an old bundled resource. Audio clips load by `ClientAddresses.AudioPrefix`
and relative path through `ClientAssets.TryLoadAsync<AudioClip>`. The caller
owns the handle until playback ends.

The bootstrap probes the candidate scene catalog, selected scene and collision
manifest before committing gameplay catalogs. A failure restores the earlier
locator and discards the candidate. A release switch clears cached item
presentation and World lookups. The normal chunk reader verifies each collision
chunk as it streams. A release can introduce a World unknown at player build
time as long as it uses supported code and formats. All bundles in the release
are staged before entry, including other Worlds. Clearing the release setting
selects the installed assets on the next explicit entry.

## Content Loading With Addressables

The client uses Addressables for all runtime content; no client code calls
`Resources.Load`. The only `Resources` folder is TextMesh Pro's own,
`Assets/TextMesh Pro/Resources`, because TextMesh Pro loads its settings from
there itself; see [Text And Fonts](#text-and-fonts). Every content folder that runtime code loads
by address is one Addressables folder entry whose address is its path below
`Assets/Content`, so an asset's address is its path below that root including the
file extension, and a new file in such a folder needs no settings change.
The player prefabs reference the body models in `Assets/Content/Player` directly.
`ClientAddresses` lists every fixed runtime address.

| Group | Entries | Address | Packing |
|---|---|---|---|
| Client Content | `Assets/Content/Config`, `Worlds`, `Items/Presentation`, `WorldActors` | `Config/ClientConfig.asset`, `Worlds/world-scene-catalog.json`, `Items/Presentation/item-presentation-catalog.json`, `WorldActors/WorldActorPresentationRegistry.asset` | Together |
| Audio | `Assets/Content/Audio` | `Audio/<file>` | Separately by folder |
| Item Icons | `Assets/Content/Items/Icons` | `Items/Icons/<file>` | Together |
| World Actor Prefabs | `Assets/Prefabs/WorldActors` | `WorldActorPrefabs/<file>`, loaded by GUID through the registry | Together |
| World Collision | `Packages/com.mmorpg.world-data/Generated/WorldCollision` | `WorldCollision/<WorldId>/manifest.json` and `<chunk>.bytes` | Together |
| World Scenes | One entry per catalog World scene | The scene name | Separately, one bundle per scene |
| Underground Rooms | One generated prefab per underground place | `UndergroundRooms/<Scene>/<Group>` | Separately, one bundle per room |
| Underground Kits | Kit models, materials and shared relief meshes | `UndergroundKits/Models`, `UndergroundKits/Materials`, `UndergroundKits/Relief` | Separately by folder |
| Body Content | One entry for the player model catalog, one per garment content asset per body, per attachment content asset, and per image of an option or a paint layer | `Player/PlayerBodyModels.asset`, `Bodies/Garments/<Model>/<Garment>.asset`, `Bodies/Attachments/<Attachment>.asset`, `Bodies/Options/<file>`, `Bodies/Paints/<file>` | Separately, one bundle per entry |
| Shared World Content | Dependencies shared by every World scene and no other bundle, including the local and remote player prefabs | The asset path | Together |
| Shared Dependencies | Other dependencies shared across bundles, including garment materials, water textures and shader fallbacks | The asset path | Separately, one bundle per entry |

A player build also builds `Config/client-build.json` into Client Content, the
environment and build stamp that only exist while the build runs, as
[Environment And Build Stamp](#environment-and-build-stamp) describes.

`ClientAssets` in Core loads small content synchronously: configuration,
catalogs, icons, and collision chunks. It locates an address first, so a missing
address becomes a structured error instead of an Addressables exception, and the
caller releases every handle it owns. Scenes, rooms and actor prefabs load
asynchronously where they are used, and so does the content of the bodies' looks,
through `ClientAssets.TryStartLoad`, as [Body Content](#body-content) describes.
The [appearance catalog command](ART_PIPELINE.md#unity-import-rules) writes the
individual entries of `Body Content`. It, `Apply Client Layout` and applying a
cave in the World Builder all refresh the two shared groups after updating their
other entries.

`ClientBundleDependencies` starts with Unity's bundle packing definitions,
excluding the two generated shared groups. It walks direct dependencies up to
the next addressable entry and counts each owning bundle once. It uses player
references for shaders to include fallback shaders. When two bundles would
include the same material and its texture, it moves the material first and
checks the texture again. A texture used only by that material stays with it.
This keeps common World assets together while rooms and equipment can still
load and unload independently. The generated entries use asset paths for
addresses and need no new runtime loads.

All groups build locally into the player. A normal player build builds the
Addressables content first. The build content state is written to
`Library/com.unity.addressables/ContentState`. The startup catalog always
stays local. The remote build uses a different catalog file and bundle path. In the Editor, the default play mode script is "Use Asset
Database", so Play Mode and the tests need no content build, and pulling a change
to the committed settings in `Assets/AddressableAssetsData` needs no Editor step.

`ClientAddressablesLayout` in the Editor assembly defines the groups, folder
entries, World scene entries, and the Build Profiles scene list in code.
`MMORPG > Tools > Addressables > Apply Client Layout` reapplies it, and
`ClientAddressablesTests` checks the committed layout, the shared groups,
implicit dependencies in multiple bundles and runtime addresses without entries.
It also rejects any `Resources` folder other than TextMesh Pro's and any
`Resources` call in the client and shared packages.

### Working Rules For New Content

- Put new client content into a content folder below `Assets/Content`, or a World
  actor prefab below `Assets/Prefabs/WorldActors`. Those folders are folder
  entries, so a new file is addressable at once. A new folder that runtime code
  loads by address needs its entry in `ClientAddressablesLayout` and a fixed
  address in `ClientAddresses`.
- Map a new World scene in `Assets/Content/Worlds/world-scene-catalog.json` and
  register it with `MMORPG > Tools > Addressables > Apply Client Layout`.
  Expected result: the Console reports `[ADDRESSABLES] The client layout is
  applied and valid.`, the scene is an entry in the `World Scenes` group with its
  scene name as address, and Build Profiles still list only LoginMenu and
  CharacterSelect.
- After changing which assets scenes, rooms or prefabs share, run
  `MMORPG > Tools > Addressables > Apply Client Layout` and commit the updated
  groups. A second run should leave the groups unchanged.
- To build the content alone, open `Window > Asset Management > Addressables >
  Groups` and select `Build > New Build > Default Build Script`. The first build
  in a new Library asks whether to turn on `Debug Build Layout`. Enable it for
  the Addressables Report, or use `Edit > Preferences > Addressables` later.
  Expected result: the build finishes without errors, and its output and
  content state stay in the ignored `Library` folder.
- To exercise built bundles in the Editor, select `Play Mode Script > Use
  Existing Build` in the Groups window after a content build, and switch back to
  `Use Asset Database` afterwards. Expected result: Play Mode loads the World
  scenes from the built bundles. The choice is stored per user in `Library`.

The manual check of the project and its content loading is in
[Client Project And Content Loading](MANUAL_TESTING.md#client-project-and-content-loading).

## Scene And UI Flow

The build flow is:

```text
LoginMenu -> CharacterSelect -> WorldSceneCatalog[accepted WorldId]
     ^              ^                         |
     +--------------+-------------------------+
```

`Assets/Content/Worlds/world-scene-catalog.json` is the client-owned mapping from
authoritative `WorldId` to an authored Unity scene name. GameService and
SimulationWorker never send a scene path. CharacterSelect resolves the selected
shard's World before requesting a join ticket and rejects an unknown mapping or a
scene that is not an Addressables World scene. It resolves the authoritative
placement World again before opening UDP, so a shard list cached across an
offline rebind cannot load the previous scene. The checked-in catalog maps both
development Worlds to their scenes; see
[Checked-In World Registry](DEVELOPMENT_WORLDS.md#checked-in-world-registry).
World scenes are Addressables entries addressed by scene name, and Build Profiles
contain only LoginMenu and CharacterSelect.

Every scene change goes through `ClientSceneLoader`. LoginMenu and
CharacterSelect load as built-in scenes. The bootstrap owns `ShardLoadingScreen`
so the same canvas covers the [content refresh](#refresh-before-entering-a-world),
ticket request, UDP join, asynchronous scene load and first view. Its layer
blocks input above the HUD and below the reconnect notice. The resolver
reports verified data files and the asset installer reports transferred bytes
for its own download. An unsuccessful attempt closes the screen on the
selection panel. A successful one closes it when `WorldSceneContext.IsWorldShown`
becomes true. A missing or disabled context or a first view that takes over
30 seconds returns to CharacterSelect. `WorldExit` releases a joined session
on load failure. The screen and input handling require a client build.
Addressables releases the World scene's handle and bundles when the scene
unloads, so a return to a built-in scene needs no explicit release.

### Account Entry Screens

LoginMenu and CharacterSelect are built in code on `TemporaryEntryScreen`, a
full-screen canvas in the `EntryScreen` layer. Its scaler expands from a
1440 by 1080 reference so the registration form, both selection columns,
notices and footer fit on narrow and wide displays. The landscape fills the
canvas with `EnvelopeParent` and takes no clicks. Without a loaded theme the
content check keeps its plain backdrop. `AddEntryPanel` uses the theme's
Skiffer frame, crest, heading and divider for both account screens.

`TemporaryEntryScreen` handles form navigation. `Tab` and `Shift+Tab` move between
the visible text fields in the order they were added, and `Enter` runs the
screen's main action. It clears the EventSystem selection whenever a button
holds it, so the UI module's `Submit` can never click a button a second time.
Each screen disables its controls through a `CanvasGroup` while its
`ClientOperationState` runs an operation. The texts, such as `Human_Male` read
as `Human Male`, an error with its code, and why Enter World cannot run, come
from `AccountEntryPresentation`, which EditMode tests cover without a scene.

`AccountEntryPreferences` keeps, in `PlayerPrefs`, the login name of the last
successful login and the character and shard of the last accepted join, never a
password or a token. A remembered character id of another account matches none
of the listed characters, so one entry serves every account.

### LoginMenu

`LoginMenuPanel` shows a card with a `Log In` and a `Create Account` page, runs
registration or login, and loads CharacterSelect after successful
authentication. `Log In` sends the login field as the `login` of
`POST /api/accounts/login`, which DirectoryService matches against the email and the
username. Only the Editor and development builds, `Debug.isDebugBuild`, fill in
the local development account. A failed request puts the caret back in the
password field once the form is enabled again. When the served content is in a
newer format than the build reads, the card shows the text of
`client_update_required` below its heading, and the form stays usable. Below
it the card shows the exit notice, why the client returned here, such as the
text of `account_session_replaced`, as
[Entry Screen Notices](#entry-screen-notices) describes. The footer shows the
connection to DirectoryService, the environment and the build, and a warning while the
address is overridden, as
[Environment And Build Stamp](#environment-and-build-stamp) describes.

A login or registration that DirectoryService refuses with `503 auth_busy`, because
its [password hashing lane](SERVICE_FEATURES.md#password-hashing-lane) is
full, is waited out and sent again by itself. `AuthBusyRetry` of the API
assembly holds the rule: the wait is the answer's `Retry-After`, at least 1
and at most 30 seconds, and 5 seconds when the header is missing or not a
number of seconds, and a request is sent again at most 5 times. The caller
passes the time, so EditMode tests cover the rule without waiting. While it
waits, the form is usable and the status line shows `ui/login/busy-retry`, the
seconds left counting down and the retry of the five; `Esc`, a change to any
field, or the other tab stops it and shows `ui/login/busy-stopped`, and
`Enter` sends at once and counts from the start. When the retries are used up,
the card shows the text of `auth_busy`. The live stack tests register their
accounts by the same rule, through `LiveStackWalker.Register`.

### CharacterSelect

`CharacterSelectPanel` loads the characters, the shards, and what creation
offers sequentially into `CharacterSelectState`, and draws the state again on its
`Changed` event; the widgets are in `CharacterSelectPanel.Layout.cs`. The state
keeps the chosen character and shard by id across a refresh, lets only an online
shard be chosen, and keeps creation open while the account has no character. A
list is built again only when its version changes, so a selection changes the row tint
and edge marker in place. A double click, read by `TemporaryDoubleClick` from
the pointer's click count, lands on the row it started on. The columns share
the height of the taller list. Each list requests space for two to five rows
and scrolls beyond its viewport. When the account has no characters, creation
uses the entire narrower panel. The panel selects the chosen character
and shard in `ClientSession`, whose `SelectionChanged` the inventory and quest
controllers listen to. Creation uses
the appearance offers of [Character Looks](#character-looks). Join ticket
creation and the UDP handshake run inside one coroutine so the operation cannot
be partially overlapped by another click. The ticket and the join are
`WorldJoin`, which the reconnect shares: the panel checks the ticket's World
against the scene catalog before the join, selects the ticket's shard, and
enters the World and loads its scene after it.

Between the top bar and the selection frame the panel shows the exit notice, why the
client left its last World, in the warning color. While the body of a
character that left stands, the enter page counts its seconds down from
`ClientNotices`: on that character's page that Enter World takes its body over,
and on another character's page that the account can enter another character
once the body is gone. The text goes at zero, and it never disables
`Enter World`; the join of another character is refused with
`account_character_already_active`, whose text the status line shows.

### World Scenes

A World scene holds the authored composition that
[World Scene Composition](DEVELOPMENT_WORLDS.md#world-scene-composition)
describes; everything else comes from `ClientBootstrap` at runtime. The frame in
which the scene activates is the end of its load: the composition root
initializes the scene's components, and `WorldSceneContext.Start` spawns the
local player and presents the players already in view under a cover, which goes
once the content of the local look is loaded, the player bodies are prepared,
and the first view is ready, as [Body Content](#body-content) and
[Crowd Performance](#crowd-performance) describe. Every panel
of a World scene is runtime uGUI, so `WorldInputFocus` can tell from the
EventSystem whether the pointer is over interface. No scene authors an
EventSystem: `UiCanvas.EnsureEventSystem` makes one for the first canvas that
takes the pointer, with the Input System UI module, and keeps it across scene
loads. Every canvas sorts by its layer, and the windows, menus, and panels by
the window manager's stack, as [UI Window Manager](#ui-window-manager) describes.

The Debug and Admin menus are built in code on `TemporaryMenuWindow`: a window
with a header that names its key and has a close button, a row of tabs, one
scrolling page per tab, and a footer with a status line. Pages are built once and
keep the `Text`, `Toggle`, and `Button` components that change, so a refresh sets
text and lays nothing out, and a closed menu draws nothing. Both start closed.
Each menu's canvas stands on the window manager's stack in the `Menus` layer, so
the newer menu draws over the older, and Escape closes the newest.
The Admin menu's Quests tab, `TemporaryAdminQuestTab`, is the exception: it
builds its rows again on a quest state change while the open menu shows the
tab, and once it shows after a change while it was hidden. It sends its tools
through `QuestClientController.TryRunAdminTool`, which shares the one pending
quest intent with abandoning, and reports their refusals itself.
What they show is in [Debug Menu (F2)](GAME_FEATURES.md#debug-menu-f2) and
[Admin Menu (F3)](GAME_FEATURES.md#admin-menu-f3).

`TemporaryDebugMenu`, toggled by `ToggleDebugMenu` through the window manager,
refreshes four times a second from client state only. Its `Place` value is
`DebugMenuReadout.Place`, the place of the scene's `WorldPlacesAuthoring`, which
`ClientBootstrap` hands it, that holds the local player's position, found with
`FindPlace` as the place presenter finds it. Its Leave Shard action
runs `WorldExit.Leave`, which waits for an exact-session UDP leave
acknowledgement before loading CharacterSelect, and it runs the World scene's
session check, which sends a player build without a World back to
CharacterSelect and leaves a World whose connection is no longer joined through
`WorldExit`. `IRealtimeDiagnostics` counts application-level realtime packets
and bytes, owner snapshot sequences, remote snapshot chunks, and estimated
missing owner sequences, and `WorldDebugTelemetryTracker` derives rolling frame
percentiles and half-second network rates from those counters. The menu labels
payload rates as application payload rather than total socket bandwidth. Its
`Show in the world` settings live in `WorldDebugViewSettings`, which
`ClientBootstrap` owns, so they last across World scenes and are off whenever
the client starts.
The Abilities tab's ability bar section is `TemporaryDebugAbilityBarSection`,
a check beside the [Abilities window](#combat-hud), which changes the bar
through `AbilityClientController.TrySetBarSlot` and shows a refusal with the
text of `HudMessageLine.TextFor`. A change while the last one waits for its answer gets the text of
`ability_bar_busy` in the status line without a message to the worker.

`CollisionDebugOverlay` draws, while the Debug menu is open and its toggles are
on, the baked collision around the local player and the rest of its route.
`CollisionDebugLines` queries the movement session's `ChunkedStaticCollisionWorld`
in a square 48 m wide and turns every shape into line segments by kind: triangle
edges, lifted 3 cm along their normal, are walkable ground or too steep by the
character's maximum slope, or a deep water edge by its layer, water surface
edges are water, and the twelve edges of a box are an obstacle, a movement-only
box such as a resource node or an underground room's movement barrier, or a
sight-only box by its layers. The
overlay builds the lines again when the player moved 2 m or the loaded chunks
changed, and draws one line mesh per kind every frame with `Graphics.RenderMesh`
and the configured debug line material, whose `_BaseColor` it sets per kind.
About 4,500 terrain triangles of the Development World 2 highlands draw in the
Editor at well over 100 FPS.

`TemporaryAdminMenu`, toggled by `ToggleAdminMenu` through the window manager,
holds the development admin tools in eight tabs, Look, Movement, Combat,
Storage, Quests, Level, Gold, and Time. A tab of `TemporaryMenuWindow` is as wide as
its label at 14 points, and the tabs share the rest of the row, so a label
shrinks, down to 10 points, only when the row is full.
They are available while `IRealtimeAdminChannel.AdminState` is set, which a
worker that allows the tools sends after every join; otherwise the tabs are
greyed out and the footer says why. Look steps the stored body model and look
through `PlayerBodyLookSetting`; Movement sends `SetMovementSpeed` and
`Teleport`; Combat sends `RestoreHealth` and `SetInvulnerable`; Storage opens
the Bank or Recovery Storage through `InventoryWindowRequests`; Quests is
`TemporaryAdminQuestTab`, above. Level, `TemporaryAdminProgressionTab`,
reads out the level and experience of the `ProgressionClientState`, checks a
level against `RealtimeProtocolLimits.MaximumAdminCharacterLevel` and an amount
of experience against the protocol's 1 to 1,000,000,000 before it sends
`SetLevel` or `GrantExperience` through the menu's sender, and shows the answer
to its own last intent, the error message of a refused one; the changed
progression arrives before the answer and moves the readout. Gold,
`TemporaryAdminCurrencyTab`, reads out the balance of the
`InventoryClientState`'s full snapshot, checks an amount against the protocol's
1 to 1,000,000,000 before it sends `GrantCurrency`, and shows the answer the same
way; the new balance arrives before the answer as an `OwnerItemStateChanged`,
which the inventory patches. Both tabs keep their pending intents and result
line in a `TemporaryAdminIntentResultLine`, which says that no answer came when
the tools go off or the session ends first. `TemporaryAdminTimeTab` uses the
[surface lighting preview](#surface-lighting) without sending an intent.
While the menu is open, it adds the right-click option `Teleport
here` after `Walk here`, and after `Pick a spot` that option comes first, so a
left click on the ground teleports and Escape cancels the pick before it closes
anything else. The footer shows the worker's answer to each request. What the
worker does with them is in [Development Admin
Tools](SERVICE_FEATURES.md#development-admin-tools).

The gameplay protocol does not carry SimulationWorker process diagnostics. Worker
CPU, memory, population, capacity, and internal timing stay in the worker metrics
and logs instead of being disclosed to every connected game client.

### UI Window Manager

`UiWindowManager` in `Scripts/Ui/Kit` is the one window manager of a scene. The
composition root creates it first in LoginMenu, CharacterSelect, and every World
scene and hands it to every window and panel through `Initialize`; it goes with
its scene, and nothing finds it or holds it in a static. It keeps the order of
the interface, the stack of open windows, Escape, the keys of the interface, and
the one dialog. A frame allocates nothing in it.

**Layers.** `UiLayers` names every layer and its sorting order in one table, and
`UiCanvas.Create` makes every canvas of the game: a screen-space overlay at the
order of its layer, with the one scaler setting of the permanent windows, 1920 by
1080 matched halfway between width and height. No other code makes a canvas or
sets a canvas order. From the bottom up:

| Layer | Order | Canvas |
| --- | ---: | --- |
| `EntryScreen` | 100 | `TemporaryEntryScreen`: the content check, LoginMenu, and CharacterSelect |
| `WorldNameplates` | 200 | `WorldNameplates` |
| `WorldQuestMarkers` | 300 | `WorldQuestMarkers` |
| `Speech` | 325 | Say bubbles for visible speakers |
| `WorldCover` | 350 | `WorldCover`: the black over the World while the local player changes place |
| `Hud` | 400 | `CombatHud`: the frames, the ability bar and the action bar, whose slots are the only part that takes the pointer, the message line, and the world pieces, on one canvas |
| `Party` | 410 | `PartyHud` |
| `Chat` | 420 | `ChatHud` |
| `Social` | 425 | `SocialWindow` launcher, with the window itself on the Windows stack |
| `ExperienceBar` | 430 | `ExperienceBar` |
| `LevelUpBanner` | 460 | `LevelUpBanner` |
| `QuestTracker` | 500 | The quest canvas, which draws the quest tracker |
| `GameMessages` | 600 | `TemporaryGameMessagePanel` |
| `Notices` | 700 | Reserved |
| `Panels` | 800, stacked | `TemporaryWorldInteractionPanel` |
| `Windows` | 900, stacked | Equipment, Inventory, the storage window, the quest dialog, the quest log, and the Abilities window |
| `Menus` | 1000, stacked | The game, Debug and Admin menus |
| `Tooltips` | 1100 | The inventory canvas, which draws the item tooltip, the ability tooltip, the dragged item, and the dragged ability |
| `ContextMenu` | 1200 | `TemporaryWorldContextMenu`: the world menu and its hover hint |
| `Dialogs` | 1300 | The window manager's dialog host |
| `DeathOverlay` | 1400 | The death overlay, a nested canvas of the combat HUD |
| `ShardLoading` | 1450 | The loading screen during Shard entry |
| `ReconnectNotice` | 1500 | `ReconnectNotice` |

No two layers tie. The nameplates, the quest markers, the place cover, the HUD,
the tracker, the game messages, and the reconnect notice have no raycaster, so they take
no click.

**The stack.** A window, menu, or panel of a stacked layer registers with
`Register` and gets a `UiStackEntry` with a canvas of its own: a `UiWindow` adds
a nested canvas through `Attach`, and the temporary menus and the interaction
panel register their own canvas. Its owner tells the entry when it shows or
hides it, and the manager keeps the open entries in the order they were opened
or focused. In a layer the oldest open entry sorts one above the layer's order
and each newer one above it, within `UiLayers.StackBand` (50), so the newest is
on top of its layer and no layer reaches the next. A left or right press on an
open entry focuses it, to the top of the stack and of its layer; the manager
finds it with one raycast of the EventSystem on the frame of the press. Opening
the storage window on new content and opening the quest dialog for an NPC focus
them too.

**Escape.** Only the manager reads Escape. It handles each press in this
order, independently of the update order of the components.

1. The dialog, which cancels its question.
2. The text field the player types in, when a window, menu, or panel holds it:
   the field loses its focus and keeps its text.
3. The world menu.
4. What rides on the pointer: a held or carried item, which goes back, a
   dragged ability, which changes nothing, or the Admin menu's `Pick a spot`.
5. The newest open window, menu, or panel, the way its close button closes it.
   The interaction panel stops the approach and closes the interaction, or
   dismisses the message it shows alone.
6. With nothing open, what the scene does with Escape: in a World combat
   releases the target and ends the attack through
   `CombatTargetingController.ClearTarget`, and world
   interaction stops the approach and closes the open interaction or corpse
   through `WorldInteractionTargetingController.Cancel`; on LoginMenu the wait to
   send a busy login again stops.
7. If none of those actions took the press, the World scene's `Fallback`
   handler opens `GameMenu`. Its pages share a modal stack entry. The
   shade takes pointer events, the manager suppresses window hotkeys and
   `WorldInputFocus` holds keyboard input for the interface. Escape goes
   back one page or closes the menu. The simulation keeps running.

`GraphicsPage` keeps a `GraphicsEdit` draft for one visit to Settings. It
calls `IGraphicsOutput` to preview a display change separately from rendering.
The confirmation uses unscaled time and saves the actual display size reported
by Unity. Escape or unloading the World during the preview restores the old
display. See [Graphics](GAME_FEATURES.md#graphics) for the controls.

The world menu, the pointer, and the scenes add their part with
`AddEscapeHandler` and a `UiEscapeLevel`; the composition root adds those of
combat and world interaction, which cannot see the UI assembly.

**Keys.** The manager reads the keys of the interface from the local player's
input actions, `Cancel`, `ToggleInventory`, `ToggleCharacterInventory`,
`ToggleEquipmentInventory`, `ToggleQuestLog`, `ToggleAbilities`, `ToggleSocial`,
`ToggleDebugMenu`, and `ToggleAdminMenu`, and runs the action that a window
bound to its `UiCommand` with `SetCommand`: `B` and `I` toggle the Inventory
window, `C` the Equipment window, `L` the quest log, `K` the Abilities window,
`F2` the Debug menu, and `F3` the Admin menu. Without
a local player, as on the entry screens, it reads only Escape, from the
keyboard. `Press` runs a command as its key does and `FocusAt` focuses what lies
under a screen point, for tools and tests.

**The typing guard.** `IsTyping` is true while a TextMesh Pro field has focus, or
had it when the last frame ended, so a key that the field already took this frame
counts as typed whichever update ran first. While it is true no hotkey runs, and
Escape follows the order above: it cancels the dialog from the dialog's own
field, leaves a field of a window, and reaches its screen from an entry screen's
form, as the busy login documents. The kit's fields keep their text on Escape.
The arrow keys turn the camera and `Tab` picks a target; they are keys of the
World, not of the interface, so the manager holds the keyboard of
`WorldInputFocus` while `IsTyping` is true and the camera and
`CombatTargetingController` ignore them: in a field the arrow keys move the
caret.

**The dialog host.** `Dialog` is the scene's one `UiDialog`, on a canvas of the
`Dialogs` layer, built when it is first asked for. The inventory windows ask in
it how many items to carry and whether to destroy an item, and the quest log
whether to abandon a quest. A question names its owner, and `CloseFor` closes
only the owner's question, so an inventory window that closes leaves the quest
log's question open. A new question replaces an open one. The dialog clears the
previous selection and catches pointer hits across the canvas. It holds the
keyboard while open and through the frame of confirmation, so Enter cannot
also start a chat draft regardless of update order.

**Shared controls.** All screens use the [UI Kit And Theme](#ui-kit-and-theme).
The entry screens, game messages, interaction panel, world menu and diagnostic
menus keep their flat controls. Those views remain replaceable independently
of the shared controls, canvas layers and input rules.

`UiWindowManagerTests` pin the layer table, the source rule that only the kit
makes a canvas or sets its order, the stack, the Escape order, the typing guard,
and the dialog host. `UiWindowManagerPlayModeTests` open the real windows of a
World without a GameService and pin the Escape order over the inventory, the
quest log, a vendor, and a dialog, a focusing click, every key while the search
field has focus, and that every canvas of the World takes its order from the
table. `ImmediateModeGuiTests` fail on a runtime script of the client that
defines `OnGUI` or uses `GUILayout`, `GUI.`, or `UnityEngine.UI.Text`; the test
lists the scripts that may, and none may today.

## Operation Serialization

Each panel uses `ClientOperationState` instead of a boolean busy flag. Only one
named operation can own a panel at a time. Relevant controls are disabled until
the operation completes, preventing duplicate clicks and overlapping refresh,
join, leave, or authentication requests.

## Unauthorized Recovery

`ClientSessionRecovery` owns the forced sign-out. The bootstrap creates one and
passes it to every component that sends the session token: the inventory and quest
controllers, `CharacterSelectPanel`, the social client's ticket request, and its
own account-session check. The worker ends the World connection and
SocialService the social one when the account session ends, so the check,
`AccountSessionCheck`, asks DirectoryService only after neither has been alive for a
whole session validation interval, and once per interval after that. On HTTP
401 it:

1. Aborts the realtime connection.
2. Signs the client session out, which clears the account, the selection, and
   the World.
3. Posts the code of the 401 to `ClientNotices`, so LoginMenu shows its text,
   and loads LoginMenu, and the failed panel flow stops instead of continuing
   with stale data.

The stable `account_session_replaced` code identifies a login from another
client, from either service as a 401 or from the worker as the reason it closed
the connection, which `WorldExit` hands over. Recovery writes a specific
temporary Unity Console message rather than presenting it as an ordinary expired
session.

The `Log Out` action on CharacterSelect first asks DirectoryService to revoke the
active account session, then clears local state. The game menu's `Logout` only
leaves the World through `WorldExit`.

## Local Player Lifecycle

`WorldSceneContext` is a scene composition root. It validates serialized scene
and prefab references plus the active session's exact World-to-scene mapping,
then creates one LocalPlayer prefab instance only when a catalog World scene
opens with an accepted realtime join and movement session. It connects that
runtime player to server-authoritative movement, consumes the cached reliable
entity baseline, routes entity snapshots, and connects the player-owned camera
to input and CameraTarget. Opening a World scene without an active joined session
creates no local player and reports no missing reference. The context never
selects a global camera and never generates a player asset, map object, material,
light, or collider.

The first entry is `TryEnterWorld`, which `Start` runs once. The World scene then
outlives a lost connection: at `SessionEnded` the context turns the local
player's server-authoritative movement off, so the player stands where it was,
its navigator and prediction are gone, a click does not move it, and nothing is
sent, while its camera still turns. The presence of the ended session already
despawned the other players and the world actors. When a later join of the same
World raises `SessionJoined`, as the reconnect's join does, the context binds
the same `LocalPlayerController` to the new movement session with
`EnableServerAuthoritativeMovement`, which starts the prediction at the state
the worker sent, the resumed body or a new entity at the saved place, and moves
the player there; its cloth is told the body jumped. The player object, its
camera, and the scene stay, so `LocalPlayerSource` raises nothing, and the
other players and actors spawn again as the worker sends them.
`WorldReconnectPlayModeTests` pins this on Development World 1.

Once the spawned player has its input and camera, the context sets it in the
bootstrap's `LocalPlayerSource`, and clears it again when it destroys the player
or the scene goes, also when the scene destroyed the player first. The source
answers who the local player is right now: `Controller`, its `Input` for the
components that only read keys, `HasPlayer`, and `Changed`, raised when a player
appears and when it goes. It reads a destroyed player as none, and a clear of an
older player never clears a newer one. The Debug and Admin menus, the collision
overlay, the destination marker, the inventory and quest windows, the world
menu, and world interaction targeting read the player there; nothing searches
the scene for it. The context orders the bodies that wait to be put on by their
distance from the local player's own camera.

Runtime instances of the authored RemotePlayer prefab are created only from
reliable player-entity spawn messages, each a root of the World scene, so Unity's
transform jobs, such as the cloth's, take the players' bones on their worker
threads side by side; under one parent they would take them one after another.
The context destroys them when a player leaves interest and when the context
goes, and the runtime local player, apart from them, is destroyed with the active
World scene.

`LocalPlayerInput` reads the `PlayerInput` instance owned by the LocalPlayer
prefab, whose input actions asset is described in
[Input Actions And Player Prefabs](#input-actions-and-player-prefabs), at
execution order -100, before anything reads its input. This keeps device
bindings out of gameplay and UI code and allows future rebinding and
control-scheme work without changing those systems. The cursor is never locked.

`ClientBootstrap` owns one `WorldInputFocus` and passes it to the World scene,
the local player, the camera, and the inventory windows. It reports whether the
pointer is over interface through the EventSystem, since every World scene panel
is uGUI, or held by a capture that a panel adds, such as the inventory windows
while a stack part rides on the pointer. A click or scroll over a panel, or a
click that puts down or puts back a carried part, therefore never reaches the
world. It also reports whether the interface holds the keyboard, which the
window manager does while the player types in a text field, so world input that
reads keys, the camera's arrow keys, rests meanwhile.

`CharacterBody` is the reusable collision foundation for local players, remote
players, and NPCs. The character root is its logical ground point. CharacterBody
keeps skin width proportional to radius and offsets the CharacterController
center so the lower edge of its contact envelope is local Y zero. Presentation
objects are not moved to compensate for physics margins. Teleportation places the
root directly at the requested ground position. A future network or AI movement
driver can therefore reuse the same body without depending on local input.

Authenticated movement keeps a separate collision pose and rendered pose on
walkable slopes. The shared motor stores the slope-aware capsule support height
needed to avoid penetration and downhill drift. `GroundedMovementPresentation`
queries the same baked collision world and removes the geometric slope support
offset from local and remote render poses without replacing their interpolated
height. Its `GroundedVerticalPresentation` applies a bounded 100 ms blend to small
height changes on flat walkable support, covering steps and short grounded drops.
Ramps, airborne movement, teleports, and large corrections bypass this extra
blend. Presentation never feeds back into prediction, reconciliation, input
packets, or SimulationWorker state.

`LocalPlayerController` moves the player only in an authenticated World-scene
session; the prefab has no offline movement mode. It reads no clicks itself: the
[World Menu](#world-menu) does, and its Walk here casts the pointer ray through
`TryFindGroundPoint` against the same baked collision world that prediction uses,
so world actors and their trigger bounds never stop it, and the hit point becomes
the destination.

`LocalPlayerNavigator` plans the route with the shared `MovementPathPlanner` on a
background thread. The collision world is lock-protected, and only one plan runs
at a time, so a long search never stalls a frame while chunk streaming continues
on the main thread. Every walk, approach, or stop is a new intent with an id; only
the newest intent's plan is applied, and the previous path continues until it is
ready. The navigator gives every applied plan a new path id. A plan that stopped
at the 32 waypoint limit continues under the same intent once its last waypoint
is reached. An approach trims the route where it first comes within range of the
target. Only a start already within range counts as arrival and stops the player;
an approach without a route reports no route, and the previous path continues.
Normal movement faces its travel direction, and an airborne player keeps its
takeoff momentum and facing until it lands. `RefreshCharacterDimensions` remains
the runtime entry point when a future character system changes collider
dimensions.

Authenticated prediction also consumes the exact carry tuple owned by
`NetworkMovementSession`, so the shared simulation applies the encumbrance curve
of [Carry Weight And Encumbrance](INVENTORY_AND_DEATH_LOOT_DESIGN.md#carry-weight-and-encumbrance),
including an involuntary death overflow above the hard cap. A reliable newer
revision is applied before subsequent prediction and reconciliation replay. The
Debug menu's Movement tab shows weight, capacity, item-state revision, and
movement percentage for observation without becoming inventory state or
authority.

A development admin walk speed reaches the client as `AdminStateChanged`.
`NetworkMovementSession.ApplyWalkSpeedPercent` derives `PredictionSettings`, the
joined settings with `MovementSimulationSettings.WithWalkSpeedPercent`, the same
shared method the worker steps with, and `LocalPlayerController` hands them to
`ClientMovementPrediction.ApplySettings` for the next step and every replay. The
change is not tick-stamped, as a carry revision is not: the worker walks faster
from its next tick, and reconciliation absorbs the few inputs between.

### Movement Prediction And Collision

For network movement, input is sampled at the server-provided tick rate and each
command receives an input sequence, a client tick, and the id of the path the
player follows, or 0 while it stands. The local state is predicted immediately
and up to four newest unacknowledged commands are sent in each batch, together
with the path of the newest command until an owner snapshot reports that path id.
On an authoritative owner snapshot, `ClientMovementPrediction` removes
acknowledged commands, starts from the server state including its path progress,
and replays the remaining commands. Client and worker follow the same waypoints,
so a replay reaches the same result. The client keeps the newest 256
unacknowledged commands, 8.5 seconds at 30 Hz, so it predicts on through an
outage of the line and replays everything after it; the worker walks the same
path on through such an outage, as
[Server-Authoritative Movement](SERVICE_FEATURES.md#server-authoritative-movement)
describes, so the commands after it confirm the prediction unless the player
chose another path meanwhile. Prediction and reconciliation replay share
one reusable collision-query workspace, avoiding per-step broadphase collection
allocation without changing the deterministic movement result.

`LocalMovementPresentation` interpolates consecutive predicted states at the
render frame rate, while `LocalPlayerController` smooths reconciliation
corrections smaller than three meters and applies larger corrections immediately.
The presentation interpolation never feeds positions back into input packets or
the shared simulation. The shared simulation is installed as
`com.mmorpg.game-simulation` and contains no Unity dependencies.

`UnityWorldCollisionLoader` loads the selected World's manifest through
Addressables at `WorldCollision/<WorldId>/manifest.json`, an address that mirrors
the `Generated/WorldCollision` folder of the local `com.mmorpg.world-data`
package. `UnityWorldCollisionStream` then loads synchronously and
checksum-validates chunks at `WorldCollision/<WorldId>/<chunk>.bytes` around the
initial player and the authoritative local owner snapshot. Remote snapshot
scheduling cannot move the prediction collision window, and neither remote
players nor Mobs load chunks: beyond the local player's chunks they show their
replicated height. The stream retains a larger chunk ring before unloading, which
prevents boundary churn. The join response carries SimulationWorker's collision
revision, and `NetworkMovementSession` does not start when the local revision
differs. A missing, corrupt, or coordinate-mismatched streamed chunk closes the
active session through the normal structured client failure path.

`ClientMovementPrediction`, reconciliation, grounded presentation, and remote
presentation all query the same mutable `ChunkedStaticCollisionWorld`. Loading
changes which authored chunks are resident but never changes SimulationWorker
authority or feeds presentation positions back into prediction.

The network simulation collides with every baked box and one-sided triangle of
the selected World, including rotated ramps, steps, cover, boundaries, terrain,
tunnel meshes, and the deep water edges. Each tick that a grounded character
follows a route, `WaterRules` measures the water above its feet from the baked
water surfaces and slows the walk from the wading depth on. The capsule
dimensions, slope limit, step height, ground snap distance, and substep budget
come from the validated server join settings; the water depths and the wading
speed are shared simulation rules. Movement never uses Unity CharacterController
or PhysX to decide network position.

The route planner treats the deep water edges like any wall. Because a one-sided
wall is thin, the planner also refuses a grid step, or a sample of a straight
segment that skipped the clearance test, when a ray between the two points at
the height of the clearance capsule meets a wall from its front. A route costs
the time it takes: a step costs its length at the mean pace of its ends, and
`WaterRules.Pace` makes a meter of wading water cost as much as 1/0.6 m of dry
land. A straight walk is planned at once only when it never wades; one that
wades competes with the searched route, and string pulling takes a shortcut
through wading water only when it is at most a quarter meter of dry land
slower than the route it replaces, the error of its samples at a water's edge.
Over dry land every step costs its length, so a route there is the shortest.

`WorldCollisionAuthoring` defines the World id, chunk size, collision root, and
layer mask on an authored scene object, and `WorldCollisionBaker` bakes the
enabled, non-trigger BoxColliders, non-convex MeshColliders, and
TerrainColliders below that root, the boxes of its enabled `MovementBarrier`
components on the character movement layer alone, like a resource node's box,
and the surface meshes of its `WaterBody`
components, the World Builder's and the underground rooms' alike, into neutral authoring JSON plus versioned binary chunks in
WorldData. Mesh vertices and water surfaces are baked in world space and terrain
heights as a heightfield, all as exact base64 floats. The shared compiler derives
the deep water edges from the water surfaces and the ground below them and
canonicalizes signed floating-point zero before encoding, so Unity and .NET
produce identical chunk hashes for equivalent transforms. `WaterBody` itself does
nothing at runtime; its mesh renders the water. `MovementBarrier` does nothing
at runtime either and draws nothing; it has no collider on purpose, so only the
baked collision's walkers meet it. Runtime code never scans the
Unity scene or treats PhysX as network authority. The bake workflow and the
authoring rules are in
[Rebuild And Bake Workflow](DEVELOPMENT_WORLDS.md#rebuild-and-bake-workflow),
[Terrain And Mesh Collision Authoring](DEVELOPMENT_WORLDS.md#terrain-and-mesh-collision-authoring),
and [Water Authoring](DEVELOPMENT_WORLDS.md#water-authoring).

### Remote Players

`RemotePlayerView` is presentation-only. It has no input, camera, audio listener,
rigidbody, or solid collider; the prefab has no collider at all. At runtime it
adds one trigger capsule of the movement capsule's size, so the pointer can pick
the player for combat, and it reports that height for health bars. A trigger
never blocks movement, the camera, or the pointer. It stores the network entity
id, persistent character id, display name, and presentation archetype supplied by
the spawn message. `WorldSceneContext` presents the archetypes `player.default`
and `player.development_bot`. The prefab shows the human body described in
[Player Bodies](#player-bodies); with the body tint setting on, the view tints it
for a person or a development bot.

Its `RemoteMovementPresenter`, which moving Mobs share, buffers server states in
`RemoteMovementInterpolation`, advances an adaptive monotonic frame-rate
`RemoteRenderClock` behind the server, and applies the grounded presentation
described above. Presentation samples the buffer once per frame and uses the
same state for planar extrapolation, height, grounding and facing.
A snapshot record carries a quantized position, facing, and
ground flag, and no velocity: `RemoteMovementPresenter.ToMovementState` turns it
into a state within half a step of the worker's, and the presenter derives the
velocity it needs from the positions and ticks of its two newest states.
`RemoteMovementPresenter.InterpolationDelayTicks` sets the starting render delay
to two snapshot intervals and at least 100 ms: four ticks, about 133 ms, at 30
ticks and 15 snapshots per second. One interval covers the wait for the next
snapshot and the second a snapshot that arrives up to one interval late.

The worker sends an entity's record only when it is due, as
[Entity Registry And Replication](SERVICE_FEATURES.md#entity-registry-and-replication)
describes, so the states of one entity arrive at uneven intervals: every
snapshot near the player, every third farther away, and once a second while it
stands, but the first two after a stand always in the next two snapshots. The
presenter follows that per entity:

- **Delay**: the interval between two moving states, smoothed so that one late
  state moves the estimate a quarter of the way, sets the delay the entity asks
  for, two such intervals, at least the starting delay and at most 0.5 s. The
  delay moves toward it at 0.125 ticks per tick, so the render clock runs at
  most an eighth slower or faster while an entity changes its tier, and the
  entity neither jumps nor freezes.
- **Standing**: a state at the same place as the one before, within 1 mm, means
  the entity stands there now. A walking state after a stand starts from the
  standing place one interval before it, so the entity neither glides there
  from the last refresh a second before nor starts late, and the second between
  two refreshes of a standing entity is no starvation. The worker sends that
  walking state in the snapshot after the walk started, also far away, so the
  walk started at most one interval before it and its start is never shown
  faster than the entity walks. It also sends the state of the snapshot after
  that one, before the far cadence takes over, so a walk that started between
  two snapshots, and so starts slower than the entity walks, gets its walking
  speed before the render time passes the first walking state: the pose never
  continues at the slow start and never has to catch up.
- **First states**: the first state of an entity, such as the spawn of one that
  came into view, says nothing about standing. When the second state moved and
  follows it by at most the 15 ticks of the longest delay, the entity walked
  the whole gap: that gap is the first interval and sets the delay the entity
  asks for at once. The render time, which ran on past the first state while
  the pose stood there, goes back to it, and the delay grows by what it ran
  on, so a far walker that came into view 6 ticks and 1 m before its second
  state walks off at its own speed instead of covering the meter in two ticks.
  The worker sends a spawn one tick before the entity's first record, so a
  second state less than one snapshot interval after the first takes the first
  state's place: it says where the entity is now, and the gap to the record
  after it is the first interval.
  A longer gap counts as a stand, as above. A first state the caller knows the
  entity stands at, `RemoteMovementPresenter.PushStanding`, keeps the start
  from a stand; a Mob's rest pose is one, and the pose of a Mob whose spawn
  says that it walks is a first state like a player's, as
  [Mob Movement](#mob-movement) describes.
- **Extrapolation**: the render time runs on past the newest state. While the
  newest state of a walking entity is older than the render time, the pose
  continues along the velocity of the two newest states for 0.25 s and then
  eases to a stop over the next 0.25 s, so it overshoots by at most 0.375 s of
  walking.
- **Blending back**: a newer state keeps the shown pose where it was, also an
  extrapolated one, and blends the difference out at 3 m/s. A difference above
  3 m snaps at once, as a teleport does.

The clock measures that delay against an estimate of the server tick that
advances with real time between snapshots. The estimate rises with any snapshot
that arrives earlier than it expects and moves 5 percent of the way toward a
later one, or all the way when it arrives later than the whole render delay,
because the latency changed. Measured against the newest received tick instead,
the delay would shrink between snapshots and grow at each one, and remote
characters would speed up and slow down by about 30 percent at the snapshot rate.
The clock uses bounded catch-up and slow-down corrections during normal delivery.
After a larger network stall it restores the intended buffer delay instead of
retaining permanent extra latency.

A player that stands rests. Once its newest state stands and its pose reached
it, with nothing extrapolated or blended and the delay at the one the entity
asks for, `RemoteMovementPresenter.Advance` presents nothing and asks the
collision world nothing until the next state, so a standing crowd costs little
more than the call of each view's `Update`. The render clock still stands where
advancing it every frame would have it: until the render time follows the
server estimate exactly, half a second or more after the pose reached the
state, a resting frame advances only the clock, and after that it only adds up
its time, which the clock catches up on in one step at the next state. So the
delay and every rule above show exactly the same, and the starvation
measurement counts the same; `RemoteRecordPresentationTests` compares a
resting entity with one advanced every frame. The ground under a resting player
changes when a collision chunk loads or unloads as the local player moves:
`UnityWorldCollisionStream.Revision` counts those changes, and a new revision
ends the rest, so the player lands on the ground there. A settled Mob does the
same, as [Mob Movement](#mob-movement) describes.

A reliable despawn removes the matching view immediately. Missing unreliable
snapshots never decide entity lifetime. `WorldSceneContext` routes the snapshot
entities of remote players; Mob entities go to the world actor presentation, as
described in [Mob Movement](#mob-movement), and every other id is ignored.

### Orbit Camera

`OrbitCameraController` lives with the Camera on the LocalPlayerCamera child
owned by the LocalPlayer prefab and orbits the single CameraTarget pivot. Dragging
with the middle mouse button turns and tilts it, the arrow keys turn and tilt it,
and the scroll wheel changes the zoom distance by a fraction per notch, toward
which the applied distance eases. Its serialized values are in
[Input Actions And Player Prefabs](#input-actions-and-player-prefabs). From the
pivot at 1.45 m, the 0.6 m minimum distance keeps the camera about 30 cm from
the body at every tilt, which an EditMode test checks against the baked meshes of
every body model, so it never clips into the head. The controller sets the
Camera's field of view at runtime.

A non-allocating spherecast from the pivot pulls the camera in front of
obstructions at once and eases it back out, and it filters the local player
hierarchy. It also skips a collider with a `CameraPassable` (Worlds assembly)
on itself or on a parent, the mark of a small single thing the camera passes,
such as a tree, a sign, a crate, a boulder, a pillar, a cover block, or a
corpse; the mark is looked up only for a hit that would pull the camera in, and
`GetComponentInParent` allocates nothing in a player. The cast's hit buffer
starts at 16 hits and doubles when a cast fills it, then the cast runs again,
so many marked things in a row, such as a pile of corpses, never hide a wall
behind them from the cast. A collider without the
mark is a world barrier, so a new wall or floor is never passed by mistake.
The development World builders put the mark on the root of each such thing,
see [Development Worlds](DEVELOPMENT_WORLDS.md), and
`CorpsePresentationController` on each corpse's presentation, whose collider
still takes the pointer's clicks. Movement and the baked collision do not read
the mark. While `CollisionEnabled` is off the camera skips the spherecast and
stands at its wanted distance, as in an underground place, whose walls it
passes. `RotateYaw` turns it around the player by degrees, as after a
transition; see [Places And Transitions](#places-and-transitions). Scrolling over
interface does not zoom. The cursor is never locked or hidden.

A frame of the camera has two steps. `DecidePose` reads the input, eases the
zoom, and sets the pose: `FocusPosition`, the pivot where the spherecast
starts, and `DesiredPosition`, where the camera wants to be before an
obstruction pulls it in, the pivot plus the eased zoom distance along the view
direction. Before the first pose both are the camera's own position.
`DecidePose` runs once per `Time.frameCount`, so a second call in the same
frame does nothing. Then the spherecast resolves the collision and places the
camera. `LateUpdate` runs both steps, and the
[building cutaway](#building-cutaway) calls `DecidePose` earlier in the frame,
so it opens what stands in the camera's way before the spherecast.

### Building Cutaway

The building cutaway opens every building that the local player's character
stands in or comes close to, or that stands in the camera's way, as
[Buildings And Underground](GAME_DESIGN.md#buildings-and-underground) decides:
the storeys above the highest storey that shows and the roof fade away, and so
do the walls of the storeys that show that face the camera or stand between
the camera and the character. Opening a building is presentation only; the
baked collision keeps every part. The same controller also cuts the pieces of
an underground room that the character stands in, as **The rooms** below
describes.

A building that opens has a `BuildingCutaway` on its root, in
`Mmorpg.Client.Worlds`. It holds values only, in the building's local space: the
storeys from the ground up with the roof last. A storey has a root, the height
of its floor, or of the roof's underside, its footprint, and its walls. The
footprint is the storey's ground plan as triangles in the local XZ plane, three
points each in any winding, out to the outer faces of its walls, stair wells
included and overhangs left out, so a building of any shape, with wings, a
tower, or a courtyard, has its own outline per storey. A wall has a cut root,
which holds the part of the wall that the cut hides, and is either an outer wall
or a partition between two rooms. An outer wall also has a point on its outer
face and the unit normal out of the building; a partition has neither. A curved
wall is a row of straight outer walls, one per piece. A storey also has its
collider triangles: the triangles of its own mesh colliders, enabled, not
triggers, and below no wall's cut root, three points each in the building's
local space. A collider's mesh is not readable at runtime, so the import stores
what the test of whether the storey covers the character (step 2 below) needs;
a storey without mesh colliders has none. `TryValidate` checks the
values: every storey has a root below the building, lies above the one below
it, has a footprint of whole triangles, and has collider triangles of three
points each; every wall has a cut root below its storey with an enabled
non-trigger collider below it; and every outer wall has a unit normal.
A Development World builder configures the component of a greybox building
from its helpers, with no collider triangles because its colliders are boxes,
and the import of a [building from Blender](ART_PIPELINE.md#buildings)
configures it on the model's root from the model's storeys, footprints, walls,
and mesh colliders, so a scene places that model whole as a prefab instance.
`BuildingModelImportTests` and `AuthoredGameplayAssetTests` check that every
storey's collider triangles match its mesh colliders, in the model and in every
World scene, so stale triangles fail.
`BuildingCutawayRules` holds the rules on plain values: who is inside
(`IsInside`) or near (`IsNear`), whether a footprint covers a point
(`FootprintContains`, which counts a point on an edge as covered) and how far a
point is from it (`FootprintDistance`), which storey a height is on
(`StoreyAt`), with a margin that keeps the storey one step longer on the way
down, which storeys show for a position (`LevelAt`), whether an outer wall faces
the camera, and who is concealed. `LevelAt` returns a `BuildingCutawayLevel`, a
value in `Mmorpg.Client.Worlds`: `Standing`, the storey the character stands
on, `Shown`, the highest storey that shows, which is `Standing` or the one
above it, and `CameDown`, whether the character came down from the storey
above and is still in the range below its floor where that storey would show
early. `BuildingCutawayLevel.None` stands for no level before.

The rules' constants, all in metres or seconds:

| Constant | Value | Meaning |
| --- | --- | --- |
| `StoreyEnterMargin` | 0.05 | Feet this far below a floor already stand on its storey. |
| `StoreyLeaveMargin` | 0.35 | A storey is kept down to one step below its floor; feet lower than this below the lowest floor are not at the building. |
| `StoreySeeOverHeight` | 1.5 | On the way up, feet this far below the floor above see over it, and its storey shows. |
| `StoreySeeOverLeaveMargin` | 0.25 | A storey that shows early keeps showing this much further down. |
| `StoreyCoverMargin` | 0.3 | A storey whose own colliders come this close to the camera's line would cover the character and does not show early; it is `CameraPathMargin`. |
| `StoreyCoverLeaveMargin` | 0.15 | A storey that shows early keeps showing until its own colliders come this close to that line. |
| `ApproachDistance` | 3 | A building opens when the character comes this close to it, seen from above. |
| `ApproachLeaveDistance` | 4 | An open building stays open out to this distance. |
| `ConcealMargin` | 0.2 | Another character is concealed from this far below the lowest hidden floor. |
| `CameraSideMargin` | 0.1 | The camera must be this far beyond an outer face to cut a standing outer wall. |
| `CameraPathMargin` | 0.3 | A part this close to the camera's line stands in its way or between camera and character. |
| `RoomCutHoldSeconds` | 1 | A piece of an underground room stays cut this long after the last reason to cut it. |
| `FadeSeconds` | 0.2 | How long a part takes to fade away or back. |

Ownership:

- `ClientBootstrap` adds a `BuildingCutawayController` to every World scene with
  the scene's `BuildingCutaway` and `RoomCutaway` components, collected in the
  same walk of the scene, the `LocalPlayerSource`, a new `WorldCutaway`, and the
  fade shader from `ClientConfig`. A building or a room that does not validate
  is left out with a warning.
- The controller alone writes the `WorldCutaway`, the scene's one record of what
  is hidden: every open building with its storey (`OpenBuildingCount`,
  `OpenBuilding`, `OpenStorey`), `HidesAnything`, the boxes of the hidden
  parts, of the buildings and the rooms, and a `Revision` that changes with the
  hidden set. Its readers get it through `Initialize`: `WorldSceneContext`
  hands it to the local player, and `CutawayConcealment` reads it.
- `BuildingCutawayDecision`, a plain class, decides the frame for every
  building on its own and keeps each building's level and cut walls of the
  frame before. It collects the boxes of each building's enabled non-trigger
  colliders below its storey roots once, when it is made, together with one
  box around them along the World's axes, and for each wall the boxes below
  its cut root. For each storey it also keeps what of the storey could cover
  the character: the boxes of its own colliders, without its walls' cut parts
  and without its mesh colliders, and a `CutawayTriangles` made from its
  collider triangles and the building's transform. A storey without collider
  triangles counts each own mesh collider by the box of its mesh's bounds
  instead, which is conservative: the box fills a stair opening, so the storey
  above such a stair never shows early.
- `CutawayTriangles`, a plain class in `Gameplay`, holds a storey's collider
  triangles in world space with one box around them along the World's axes.
  `Touches` tells whether a segment passes within a margin of a triangle by
  the exact distance between the segment and the triangle, zero where it
  crosses the face; a degenerate triangle counts as its longest edge. The box
  rejects a line far from them with one test, and a call allocates nothing.
- `RoomCutawayDecision`, a plain class beside it, decides the frame for every
  room on its own, as **The rooms** below describes, and keeps each room's
  open state and the pieces cut by themselves the frame before.

A part is a storey root, a wall's cut root, or the cut root of a room's piece. A
renderer or an enabled collider belongs to the innermost part root above it,
and a part below another part, such as a wall of a hidden storey, is hidden and
passable with it. Each frame, in `LateUpdate` at `Cutaway`:

1. The controller reads the character's rendered position from
   `LocalPlayerSource`, calls the camera's `DecidePose`, and reads its
   `FocusPosition` and `DesiredPosition`, so it decides on this frame's pose
   before the camera resolves its collision. Without a camera it passes the
   character's position for both.
2. Each building decides for itself whether it is open, so several can be open
   at once. First it takes the character's level, `LevelAt` on the
   character's position in the building's space with the level of the frame
   before, `None` while the building was closed. A building is open while one
   of two things holds:
   - The character is at it (`IsNear`): its feet are not lower than
     `StoreyLeaveMargin`, 0.35 m, below the lowest floor, and, seen from
     above, it is within `ApproachDistance`, 3 m, of the footprint of a storey
     above the one it stands on (`FootprintDistance`, zero where the footprint
     covers it), or within `ApproachLeaveDistance`, 4 m, while the building was
     open the frame before. Inside (`IsInside`) is the same test at distance
     zero: something of the building is over the character's head. A character
     in a doorway stands on the edge of the footprint and is inside. On a roof
     terrace, on the roof of a lower wing, in a courtyard, in the corner beside
     a tower, or below an overhang it is outside, and near when a storey above
     its own is close. A character on the top roof or level with it is never
     at the building.
   - It stands in the camera's way: the segment from `FocusPosition` to
     `DesiredPosition` passes within `CameraPathMargin`, 0.3 m, of the box of
     one of its colliders (`CutawayBox.Touches`). The box around all of them is
     tried first, so a building far from the line costs one test. The
     position is the one the camera wants, before geometry pulls it in, so a
     closed building never holds the camera on the character's side of
     itself. The margin is larger than the camera's collision radius, 0.25 m,
     so the building opens before the camera's sphere touches it.
     `AuthoredGameplayAssetTests` checks both.

   The level has two storeys. `Standing` is the one the character stands on,
   from `StoreyAt` on its height, also when the character is outside. `Shown`
   is the highest one that shows: the storey above `Standing` while all of
   these hold, and `Standing` otherwise:
   - that storey is not the roof, the last storey;
   - its footprint covers the character;
   - the feet are within `StoreySeeOverHeight`, 1.5 m, below its floor, or
     within `StoreySeeOverHeight` plus `StoreySeeOverLeaveMargin`, 1.75 m, when
     it already showed early the frame before, so a character at that height
     does not flip it;
   - the character did not come down from it (`CameDown`). A character that
     stood on the storey above and stepped below its floor comes down, and
     keeps `CameDown` while it stays within the 1.75 m below that floor and on
     the same storey, so on the way down the storey above hides one step below
     its floor and stays hidden; it shows early again only after the character
     has gone below that range or stood on it again.

   The decision then adds the camera's part (`Covers`): a storey that would
   show early stays hidden, and `Shown` is `Standing`, while it would come
   between the camera and the character. That is while the segment from
   `FocusPosition` to `DesiredPosition` passes within `StoreyCoverMargin`,
   0.3 m, of one of the storey's own boxes or collider triangles, or within
   `StoreyCoverLeaveMargin`, 0.15 m, when the storey showed early the frame
   before, so a camera that turns at the margin does not flip it. The cut parts
   of the storey's walls do not count, because the walls on that line are cut.
   So the storey above shows early only from a side where the line rises clear
   of its floor or through an opening in it, such as the well of the stair the
   character climbs, and it hides again in the frame in which the camera turns
   to a side where it would cover the character. Which storey the character
   stands on never depends on the camera.

   The storeys above `Shown` are hidden, and each wall of every storey from
   `Standing` up to `Shown` is cut for one of two reasons:
   - It is an outer wall that faces the camera
     (`IsOuterWallFacingCamera`): the camera is beyond the plane of its outer
     face, wherever the character is, so the building opens toward the camera
     like a doll's house. That holds for a character outside too: one that
     walks along an outer wall with the camera beyond the wall's face sees it
     cut. A camera must be `CameraSideMargin`, 0.1 m, beyond
     the face to cut a standing wall, and a cut wall stays cut up to the face,
     so a wall does not flicker. An outer wall that faces away from the camera
     stands, also when the character crosses the line of its face elsewhere in
     the building.
   - Seen from above, it lies on the line between the character and the
     camera: the segment from `FocusPosition` to `DesiredPosition`, with the
     heights left out, passes within `CameraPathMargin` of the box of a
     collider below the wall's cut root (`CutawayBox.TouchesInPlan`). This
     holds for an outer wall as for a partition. A doorway's lintel lies over
     the doorway in plan, so a character in a doorway cuts that wall from
     every camera direction. `CameraPathMargin` is smaller than a character's
     radius, 0.35 m, so a camera that looks along a wall the character stands
     beside, with the camera on the character's own side, does not cut that
     wall for this reason. It no longer keeps the building closed: the
     character beside the wall is near it, and an outer wall whose face the
     camera is beyond is cut for the first reason.
3. The decision also marks each part passable (`IsPassable`): a hidden part,
   and a storey above the one the character stands on, which is the storey
   that shows early while the character climbs toward it. The colliders of a
   part that became passable switch off at once, and those of a part that no
   longer is switch on, so the camera's spherecast and the pointer pass those
   parts in the same frame. A storey that shows early is over the head of a
   character that does not stand on it yet, so its floor, railings, and props
   would otherwise lie between the camera and the character and pull the
   camera in to the character, in any building. Its colliders come back on
   once the character stands on it. A change of the passable set alone, such
   as arriving on that storey, is a change of the frame's decision too. Only
   the hidden parts fade and give their boxes to the `WorldCutaway`, so a
   storey that shows early is drawn and lit as usual.
4. Each part's look moves toward its target over `FadeSeconds`, 0.2 s. The
   lights below a part, by the same rule as its renderers, that were on go off
   when the part's look becomes Hidden and come back when it leaves Hidden, so a
   torch on a cut wall or a lamp on a hidden storey stops lighting the room.
   Showing everything again restores them.

**The rooms.** An underground room whose walls are cut has a `RoomCutaway` on
its root, in `Mmorpg.Client.Worlds`. It holds values only, in the room's local
space: its footprint and its pieces. The footprint is the room's area seen from
above, as triangles in the local XZ plane, three points each in any winding,
out to the back faces of its outer walls. A piece is a length of wall, a
partition, a corner post, or a pillar. It has a cut root, which holds what the
cut hides above the base that stays, and the colliders below the cut root are
the space the piece takes in plan. A length of the room's outer wall is
exterior and also has a point on its back face, the face toward the rock, and
the unit normal of that face out of the room; a partition, a post, and a pillar
have neither. A piece also names the pieces of the same room, by index, whose
cut also cuts it (`Joins`), so a corner post that joins the two walls meeting
at it is cut with either, and a cut run of wall ends on a cut post.
`TryValidate` checks the values: the footprint is whole triangles, at least
one; every piece has a cut root below the room, not the room's root itself,
with an enabled non-trigger collider below it; every exterior piece has a unit
normal; and every join names another piece of the room. A room without pieces
is valid.

The pieces come from an underground kit, a model of many pieces that the art
pipeline imports, as [Underground Kits](ART_PIPELINE.md#underground-kits)
describes. The import gives every cut piece of a kit an `UndergroundKitPiece`
on the piece's own object, in `Mmorpg.Client.Worlds`, which holds values only,
in the piece's local space: its cut root, and for a piece of the outer wall a
point on its back face and the unit normal of that face out of the room.
`TryValidate` checks that the cut root is a direct child of the piece with an
enabled non-trigger collider below it, and that an exterior piece's normal is a
unit vector that lies flat. The World builder's `UndergroundRoomBuilder` reads
these values when it builds a room of a kit from its map: it gives the room's
root a `RoomCutaway` with the layout's footprint and one piece per cut piece of
the kit, an outer wall's point and normal turned into the room's space and
another piece's joins from the layout, and removes the `UndergroundKitPiece`
from the scene. A lining that continues a wall or a post down into a chasm is
no cut piece of its own: the builder moves it below the cut root of its lined
wall, the wall it continues or, for a post's lining, a lined wall that the
post joins, whose lining it ends. So it is cut with that wall, and its
colliders count toward that wall's space in plan, as
[Underground Room Authoring](DEVELOPMENT_WORLDS.md#underground-room-authoring)
describes.

`RoomCutawayDecision` numbers its parts, the pieces' cut roots, room by room in
the order of each room's pieces, and collects the boxes of the enabled
non-trigger colliders below each cut root once, when it is made. In the same
frame as the buildings, each room decides for itself:

1. The room is open while its footprint covers the character's position in the
   room's local space (`FootprintContains`), at any height. There is no
   approach distance and no margin to leave it by: a character enters and
   leaves an underground room through a place transition.
2. In a room that is not open no piece is cut, and every piece forgets that it
   was cut.
3. In an open room a piece has a reason to be cut by itself, one of the two
   that cut a building's wall: it is exterior and the camera is beyond the
   plane of its back face (`IsOuterWallFacingCamera`), by `CameraSideMargin`,
   0.1 m, to cut a standing piece and up to the face to keep a cut one; or,
   seen from above, the segment from `FocusPosition` to `DesiredPosition`
   passes within `CameraPathMargin`, 0.3 m, of the box of a collider below its
   cut root (`CutawayBox.TouchesInPlan`).
4. A piece is cut in the frame that gives it a reason, and stays cut until
   `RoomCutHoldSeconds`, 1 s, have passed without one. So a pillar that the
   camera's line sweeps past as the character walks goes once and comes back
   once instead of blinking.
5. A piece is hidden while it is cut by itself or a piece it joins is. Joins do
   not chain: a piece hidden only through a join hides none of the pieces that
   join it. The cut of the frame before, which keeps an outer wall cut up to
   its face, is the piece's own cut, never one through a join.

A hidden piece is also passable; a room has no other passable part. `Decide`
returns true when an open room or the hidden set changed, `Clear` closes every
room and forgets every cut, and neither allocates.

The controller holds both decisions. Its parts are the buildings' parts in
their decision's order and then the rooms' parts in theirs, so the room part
`n` is the controller's part `Decision.PartCount + n`, and no room part lies
below another part. `Rooms` gives the rooms' decision beside `Decision`. Each
frame the controller asks both decisions and applies the result when either
changed, and showing everything clears both. A room's piece goes through the
same part code as a building's wall: while it is hidden its colliders are off,
it fades to its shadow over `FadeSeconds`, the lights below it are off, and its
boxes are among the hidden boxes of the `WorldCutaway`, whose `HidesAnything`
counts it, so the camera, the pointer, and the ground click pass it as they
pass a cut wall. A room conceals no one: `Conceals` and the open buildings are
about the buildings' storeys alone.

Both of the keep's cellars in Development World 2 are built of the masonry
kit and the [mine](DEVELOPMENT_WORLDS.md#the-mine) of the cave kit, each with a
`RoomCutaway`, so the wall nearest the camera and every piece in the camera's
way are cut down to their base in the game.

The parts reach the queries of the World in three ways:

- **Unity physics.** The camera's spherecast and `WorldPointerPicker` see no
  collider of a passable part: of a hidden part, and of a storey that shows
  early above the one the character stands on, with its walls. The ground
  click does not use these colliders, so a click on the floor of a storey
  that shows early still lands there.
- **The ground click.** `LocalPlayerController.TryFindGroundPoint` casts through
  `CutawayGroundRay` into the baked collision, which still holds the hidden
  parts. When a hit lies within 0.05 m of a hidden part's box, the ray goes on
  0.01 m behind the box's exit, at most 8 times. Each non-trigger collider of a
  part gives an oriented box: a `BoxCollider` exactly and a `MeshCollider` by
  the bounds of its mesh. The same ray passes the one-sided panels of an
  underground room from every side but their face, as
  [Places And Transitions](#places-and-transitions) describes.
  `CollisionRaycast` and the worker are unchanged.
- **The characters.** `WorldCutaway.Conceals` tells whether a position stands
  on a hidden storey of any open building: from `ConcealMargin`, 0.2 m, below
  the lowest hidden floor, within the footprint of a hidden storey.

`CutawayConcealment`, in `WorldActors`, runs at `Concealment` and conceals the
other players, the world actors, and the corpses on a hidden storey. It walks
their views every frame while something is hidden or concealed, so a view that
is made or rebuilt on a hidden storey never shows, and does nothing otherwise;
the walk allocates nothing. A concealed view stays active, so it keeps moving
and animating, but every renderer below it has `forceRenderingOff`.
`RendererConcealment` in `Gameplay` holds this part for every view: it collects
the view's renderers again when the view's `hierarchyCount` changed and every
0.1 s, `RecollectSeconds`, which also finds a renderer swapped for another
without a change of the count, so a body or garment that arrives later stays
hidden too. Between collects a concealed view costs a comparison per frame. Its
pointer collider is off, `CombatantViewLocator.TryGetView` and `TryGetMob` give
no view of it, and `WorldQuestMarkers` skips it, so it has no nameplate, health
bar, quest marker, or menu option, and `CombatProjectilePresentation` shows no
arrow on its string and no projectile from or to it. Its attacks still animate:
`CombatantViewLocator.TryGetBodyRoot` gives the body also while it is
concealed, and the attack clips, the loose, and a creature's bite go through
it, so a character that shows again in the middle of an attack is in it. The
local player is never concealed.

A part has three looks:

| Look | Materials | Shadows |
| --- | --- | --- |
| Visible | The originals | The original shadow modes |
| Fading | Runtime copies on the fade shader, with `_CutawayFade` going between 1 and 0 | The original shadow modes |
| Hidden | The runtime copies with `_CutawayFade` at 0; the originals for a part that cannot fade | `ShadowsOnly`, so the light inside the building stays; a renderer that cast no shadow is not drawn at all |

The fade shader, `Assets/Art/Shaders/BuildingCutawayFade.shader`
(`Mmorpg/BuildingCutawayFade`), is a copy of URP Lit with one more property,
`_CutawayFade`, in the `UnityPerMaterial` buffer, so it keeps the SRP Batcher.
At 1 it draws exactly as Lit. Below 1 a 4x4 ordered dither on the screen clips
that share of the pixels in the forward, GBuffer, depth, and depth normals
passes; the shadow caster has no dither, so the shadow stays while a part fades.

The shadow caster has a vertex function of its own instead. URP moves a caster
away from the light by its depth bias and insets it along its normal, against
shadow acne on its own faces, which lets the light leak in a stipple onto a face
that lies flush against the caster, such as the top of a wall under a hidden
floor slab or the top of a cut wall's base. A hidden part has no visible faces
to protect, so with `hidden = 1 - _CutawayFade` the caster's position is
`lerp(ApplyShadowBias(positionWS, normalWS, L), positionWS - L * _ShadowBias.x, hidden)`,
where `L` is the direction toward the light. `_ShadowBias.x`, the depth bias, is
negative, so at `hidden` 1 the caster moves toward the light by the length that
URP moves it away, with no normal inset, and at `hidden` 0 the position is
exactly URP's. The light direction of a punctual light and the clamp of the clip
position are URP's. The fade moves the shadow smoothly between the two.

The controller makes the copies with `new Material(shader)` and
`CopyPropertiesFromMaterial`, one per source material and part, the first time
the part fades or hides, and destroys them in `OnDestroy`. Only URP Lit
materials fade; a part on another shader keeps its material and switches when
its fade ends, and without the shader every part switches at once. A URP
upgrade needs the copy compared with the package's Lit again, and
`RuntimePresentationTests` checks that it has every property of Lit.
A copy keeps the keywords of its source, such as `_EMISSION` with the emission
color of a glowing candle, so it fades as it was drawn. It also keeps its base
map with its tiling and offset, such as a building's
[tiling texture](ART_PIPELINE.md#buildings), which the fade shader samples like
URP Lit; a base map adds no keyword, so it needs no fade variant of its own.

A player build keeps only the shader variants that a material in the build
uses, and the runtime copies exist only in the game. So `ClientConfig`
references the shader and, in `buildingCutawayFadeVariants`, one material asset
on it per keyword set of the materials that can fade, below
`Assets/Art/Materials/Cutaway`, named after its keywords, such as
`M_CutawayFade_EMISSION`, and `M_CutawayFade_NoKeywords` for the set without
keywords. That set needs its material too: the reference to the shader keeps no
variant by itself once a material in the build uses another one, and most
parts fade without a keyword. A variant material is a copy of the first
material with its set, without its base map, so the client content holds no
building texture for it.
`ClientConfig` lives in the Addressables group Client Content, so its bundle
holds the shader and these materials, and the bundle's build keeps a variant for
each of them. `BuildingCutawayFadeVariants` in the Editor assembly collects the
keyword sets from the project materials of every building's export record, then
of every [underground kit](ART_PIPELINE.md#underground-kits)'s, whose pieces a
room's cutaway fades, and from the [Development World palette](DEVELOPMENT_WORLDS.md#building-authoring)
materials on URP Lit, creates a missing material, removes one no set needs, and
writes the array into `ClientConfig`; the
[art follow-up](ART_PIPELINE.md#unity-import-rules) runs it after it creates
the missing materials, and `MMORPG > Tools > Art Pipeline > Update Cutaway Fade
Variants` runs it alone. `BuildingCutawayFadeVariantTests` fails when a set has
no material, a material has other keywords, another shader, or a base map, a
material is left that no set needs, or a Lit material of an exported building
or kit is not among the materials that can fade.

When a building closes, because the character is farther than
`ApproachLeaveDistance` from it and the camera's line is clear of it, every
part fades back and the building forgets the character's level. When the
controller is disabled or destroyed, or there is no local player, every part is
shown again at once.

The cutaway is Provisional, with these limits:

- Every outer wall of the storeys that show that faces the camera is cut, also
  one that the camera's line does not cross, such as the far end of a long
  wing, so an open building always shows as a doll's house from the camera's
  side, also to a character that only walks past it.
- `CutawayBox.Touches` and `TouchesInPlan` grow a box by the margin along each
  of its axes, so beside its edges and corners they reach a little farther than
  0.3 m, and a line that passes close by a corner opens the building or cuts
  the wall. `TouchesInPlan` expects an upright box; a tilted one counts by its
  footprint along its own axes.
- A footprint leaves overhangs out, so a character below a balcony or the eaves
  is outside, and the building opens for it only because it is near.
- The lights of a hidden part go off, but its particle systems, decals, and
  audio sources go on.
- The cover test keeps the line from the character's neck clear of the storey
  that shows early, not the whole body, so its floor's edge or a cut wall's
  base can still cover the lower body. In Development World 2, on the pilot
  keep's hall stair at a pitch of 40 degrees and 12 m, the upper floor shows at
  feet 2.1 m with the camera at yaw 90, 180, or 270, from the two ends of the
  stair and the side across the hall from the gate, where the line rises
  through the stair well, and at 3.1 m at yaw 0, from the gate side, where the
  floor lies on the line until then. Standing on the seventh step, at 2.29 m,
  the character shows whole at yaw 90 and 270; at yaw 180 the upper floor's
  edge with its cut wall's base covers it from the hips to the knees; at yaw 0
  the upper floor stays hidden and the character shows whole. On the tower
  stair the top room shows at 5.7 m at yaw 0, 90, and 180 and at 6.7 m at
  yaw 270.
- Until the character stands on it, `WorldPointerPicker` picks through a
  storey that shows early, so a target right below its floor can take the
  pointer from that floor. The ground click still lands on the floor.
- The storey the character is level with stays, so at a low pitch its stairs
  and other things in the camera's line still pull the camera in. Only a
  wall's cut part is cut for standing in the camera's way, never a whole
  storey.
- A mesh collider counts by the bounds of its mesh, so the ground click also
  passes the empty corner of an L-shaped hidden part. A visible part that lies
  flush against the far face of a hidden part's box, such as the base of a cut
  wall, is passed too, because the ray goes on just behind the box.
- Nameplates behind walls or floors that are not hidden still show.
- Only cutaway buildings open. A building without a `BuildingCutaway` and the
  terrain still pull the camera in; sign posts and other small single things
  marked `CameraPassable` stay whole, and the camera passes them, see
  [Orbit Camera](#orbit-camera).
- A room opens only for the character in its footprint, so a room next to it
  that stands in the camera's way stays whole.
- A hidden part that cannot fade, on another shader than URP Lit or without the
  fade shader, keeps URP's shadow bias, so the faces it lies flush against show
  shadow acne.
- Along the outline of a hidden part, as the light sees it, the faces it lies
  flush against still show the shadow map's resolution: a sawtooth of light
  along the sunlit outer edge of a wall's top under a hidden storey and of a
  cut wall's base, and a small stipple in the corner where a cut wall met a
  standing wall. It is about one shadow texel wide, like every shadow edge.
- A part fades in a player build through the variant material of its keyword
  set, but the variants have not yet been checked in a player build. The art pipeline makes
  no material with a normal map, a mask map, or an alpha clip; a part with one
  would need its keyword set among the variants, which
  `BuildingCutawayFadeVariants` adds once such a material is a building's, an
  underground kit's, or the palette's.

### Occluded Character Silhouette

Only the walls and roofs of buildings and underground rooms open, as
[Buildings And Underground](GAME_DESIGN.md#buildings-and-underground) decides.
Everything else stays solid and may hide the local player's character, and
there the client draws a dark silhouette of the character on it, as
[Orbit Camera](GAME_FEATURES.md#orbit-camera) describes. Outdoors the camera
passes the small single things marked `CameraPassable`, such as a tree trunk,
a sign post, or a corpse, so these stand in front of the character with the
silhouette on them instead of pulling the camera in; see
[Orbit Camera](#orbit-camera).

- **Marking.** A renderer is marked by a rendering layer bit,
  `OccludedSilhouette.RenderingLayer`, bit 30, which is added to its
  `renderingLayerMask` and never replaces it; no GameObject layer is used.
  `OccludedSilhouette.Mark(root)` in `Mmorpg.Client.Worlds` sets it on every
  `MeshRenderer` and `SkinnedMeshRenderer` below a root, enabled or not, and
  on no other renderer, such as a particle effect or a line. Neither pipeline
  asset uses light layers or decal layers, so no other system reads the bit.
- **Where the local body is marked.** The body, its garments, hair, and held
  items are one `CombinedBody` renderer, which
  `PlayerBodyAppearance.CombineParts` creates once per body and which a change
  of the look or the equipment keeps, giving it another mesh and materials
  only; see [Combined Bodies](#combined-bodies). A new renderer appears only
  when `PlayerBodySlot.Show` puts in another body, at the spawn and when the
  body model changes. `WorldSceneContext.CombineLocalBody` is the one point
  every such path of the local player passes: it combines the body, marks the
  local player's `PlayerBodySlot`, and tints the body. Remote players, Mobs, and
  actors are not marked; marking one more object is one call to `Mark`.
- **Drawing.** `OccludedSilhouetteRendererFeature` on both renderers enqueues
  one render graph pass at `RenderPassEvent.AfterRenderingSkybox`, so after the
  opaque objects and the sky and before the water and the other transparent
  objects. It draws the marked renderers, filtered by the bit over every render
  queue, twice against the camera's color and depth-stencil, with
  `DrawingSettings.overrideShader` set to `Hidden/Mmorpg/OccludedSilhouette`
  (`Assets/Art/Shaders/OccludedSilhouette.shader`) and its pass index. An
  override shader, unlike an override material, keeps each material's own
  properties and keywords. The pass draws for Game and Scene View cameras
  only; a preview stage, such as the character select's, draws a body of its
  own that is never marked, so it needs no exception of its own.
- **The shader's passes.** Pass 0, `Mark`, draws where the character is
  visible: `ColorMask 0`, `ZWrite Off`, `ZTest LEqual`, `Offset -1, -1`, so its
  depth never loses against the character's own shader, and it sets stencil
  bit 64. Pass 1, `Silhouette`, draws where the character is hidden:
  `ZTest Greater`, `ZWrite Off`, `Blend SrcAlpha OneMinusSrcAlpha`, and only
  where bit 64 is not set, setting it as it draws. The mark keeps the
  silhouette off the character itself, such as an arm behind its torso, and
  the replace draws each pixel once, so overlapping parts darken once. Both
  passes draw both faces, as garments do.
- **Alpha clip.** Every garment cuts at its alpha, such as the net shirt's
  holes. `Mmorpg/Garment`, `Mmorpg/Character Skin`, and URP Lit name the base
  map, its scale and offset, the color, and the cutoff alike, `_BaseMap`,
  `_BaseMap_ST`, `_BaseColor`, and `_Cutoff`, and the silhouette shader declares
  them in its `UnityPerMaterial` buffer. With `_ALPHATEST_ON` both passes cut
  where the material's own depth pass cuts, with URP's `Alpha` of the base
  map's alpha times the color's; a material without a base map reads the white
  default and cuts nowhere. The keyword is a `multi_compile_local_fragment`,
  because no material uses the shader, and a build would strip a shader
  feature's variant.
- **Stencil bits.** Bit 1 is URP's motion vectors, bit 128 the water's, and bit
  64 the silhouette's, `OccludedSilhouette.StencilBit`.
- **Color.** The feature's serialized color, `(0.03, 0.04, 0.06, 0.6)` by
  default, reaches the shader as the global `_OccludedSilhouetteColor`, which
  the pass sets before it draws, because a material property would come from
  the character's own materials.
- **Setup.** `MMORPG > Tools > Rendering > Add Occluded Silhouette To
  Renderers`, `OccludedSilhouetteRendererSetup.Apply`, puts one active feature
  with the shader on every renderer of the pipeline assets that the graphics
  settings and the quality levels use, as URP's renderer Inspector adds one,
  and gives a feature without a shader the shader; running it again changes
  nothing. The feature holds the shader in a serialized field, so a player
  build includes it. `AuthoredGameplayAssetTests` checks that both renderers
  carry exactly one active feature with the shader.
- **Tests.** `OccludedSilhouetteMarkTests` checks the marking,
  `OccludedSilhouetteRenderTests` renders a stage with a wall, marked and
  unmarked spheres, and an alpha-clipped garment quad, in the `Graphics`
  category, and `OccludedSilhouettePlayModeTests` checks that only the local
  player's combined body is marked, also after its body model changes.

Limits:

- Only the local player's character is marked.
- The color is a first value, not yet tuned in play.
- Transparent objects, such as the water, draw after the silhouette, so they
  never show one.
- A soft see-through garment, which a planned veil would be, would need its
  own rule: the silhouette cuts only at an alpha clip.

### Surface Lighting

The [day and night cycle](GAME_FEATURES.md#day-and-night) belongs to presentation.
`WorldJoin` pairs the [ticket's server time](SERVICE_FEATURES.md#shard-discovery-and-placement)
with the client's monotonic realtime at receipt. Only a successful join carries
the pair into the active session, including on reconnect. `WorldTime` wraps
elapsed seconds from the Unix epoch before converting to float and maps them
to the four phases. No packet per frame or persistent clock is needed. The
clock can lag by the delivery time of the ticket. An older response without a
sample falls back to local UTC. Neither clock decides any game rule.

`WorldPlaceEnvironment` owns one local preview. The F3 Time tab and the
World Time editor window can each take control. Losing admin access clears
only an admin preview, and closing the editor window clears only its own.
The preview advances with unscaled frame time. Resuming samples the live
clock again. `WorldTime` uses the same phase boundaries for both directions
of the conversion between cycle seconds and the slider's clock minutes.

`ClientConfig` references `Assets/Content/Config/TimeOfDay.asset` and through it
the sky shader. To tune the look, keep its palette keys in increasing order
from hour 0 to below 24. Colors interpolate in sRGB, wrapping across midnight.
`WorldPlaceEnvironment` owns the scene's `WorldSky`, which sets the gradient
ambient light, linear distance fog and reflections. A runtime global Volume
adds bloom on HDR. Both quality levels get the halo in the shader. The single
shadow caster fades to zero before it changes direction between the solar and
lunar arcs. Ambient light remains throughout the handover.

`WorldSky.shader` draws the discs and stars behind the banks of
`WorldClouds.hlsl`. `WorldTime.CloudTurns` uses the live clock even when the
lighting is paused, scrubbed or accelerated. One turn takes twelve real hours,
or half a degree per minute. `WorldSky` puts that rotation in `_WorldSun.w`.
The shader turns the azimuth once, keeping the elevation fixed. All shapes
and their fine detail sample those same coordinates so they move together.
`Cloud Coverage` in the profile controls how much of each bank shows.
The sky and water share the same silhouettes, noise and linear cloud colors.
`WorldAtmosphere.hlsl` supplies
the sky gradient and glow. The water samples the broad cloud shapes and
weights directional ripple shading by the incident light so the direction
change at twilight stays invisible. The material, texture and effects belong
to the World and are released with it. See [the preview and manual checks](MANUAL_TESTING.md#day-and-night).

### Places And Transitions

A World is split into places joined by transitions, as
[Buildings And Underground](GAME_DESIGN.md#buildings-and-underground) decides:
the worker moves a character that stands in the volume of a transition end to
the arrival of the other end and sends its owner `OwnerPlaceTransition`, as
[Realtime Protocol](REALTIME_PROTOCOL.md) describes. The client shows the change
under a black cover, turns the camera, and lights an underground place dark.

**The scene's places.** `WorldPlacesAuthoring` (`Scripts/Worlds`) on
`Gameplay/Places` holds the places and transitions of the World's `world.json`,
with each end's `arrivalOnly`, read through `CanBeEntered`, and one
`TransitionOpeningKind` per end, at index `transition * 2 + end`:
`StairsUp`, `StairsDown`, `PassageEntrance`, `PassageExit`, `LadderUp`,
`LadderDown`, or `PitDown`, which names the option and the Examine text of the
opening, `ClosedHatch` or `BoardedMouth` for the closed look of an entrance at
an arrival-only end, which names only its Examine text, or `None` for an end
without an opening. The scenes store the kinds as numbers,
so a kind keeps its number and the number of a removed kind stays unused. Beside the kind it holds each end's click area at
the same index, read through `OpeningArea`: a world space `Bounds` around
everything the player sees as the opening. The click area is presentation only;
it is not in `world.json`, and the worker does not know it. `TryValidate`
requires one opening kind and one click area per end. An end that can be
entered needs an opening kind and an area with a positive size on all three
axes that holds the horizontal middle of the end's volume. An arrival-only end
has no volume: it may have no opening, kind `None` with an empty area, and an
opening it has needs an area of positive size, anywhere. The world builder writes the component on every rebuild, as
[Development Worlds](DEVELOPMENT_WORLDS.md#world-scene-composition) describes:
the builder of each opening names its kind and its click area with
`NameOpening`, which finds the end by the volume that holds the opening's
ground point, or with `NameArrivalOpening`, by transition and end, for an
arrival-only end. An EditMode test checks the places and transitions field by
field against the manifest, each click area against the colliders of its
opening's pieces, and that no two click areas overlap. It has no
collider and asks the shared `WorldPlaces` lookups of the worker: `FindPlace`
and `TryFindTransitionEnd`, which never finds an arrival-only end.
`WorldPlacesAuthoring` caches spatial indices for both queries and for
opening clicks. The click index includes closed openings and keeps the
first matching area in source order when tolerances overlap. Configuration
and editor validation invalidate the caches. A scene without it counts as one surface: nothing
covers, and the light stays the scene's.

**Room lifetime.** `WorldPlacesAuthoring` stores a string address per
underground place. Surface entries are empty. The surface scene has no
reference to a room prefab. `UndergroundRoomStream` follows the local
character's presented place, including the first position after joining,
respawns, teleports and corrections. It holds the current room and at most
one more, the room behind the nearest opening that leads out of the current
place. `WorldPlacesAuthoring.RoomBehindOpening` finds that opening within 30 m
of the character and keeps its room until it is 40 m away or another opening
is 10 m nearer. A room loads and instantiates asynchronously under an inactive
parent and has its cutaway checked. The room ahead waits there, after the
current one is ready, and going through the opening only activates it and binds
its cut roots, one-sided walls, movement barriers and water surfaces to the
existing World readers. The room left behind is disabled and unbound, and then
waits as the room behind the nearest opening until the character walks away.
A room that is given up releases its load, and an unfinished operation ends in
the background and is discarded without binding. A room ahead that cannot be
prepared logs a warning once. Walking into it tries again, under rule 6 below.
The surface stays loaded. The separate collision chunk cache and the
worker's simulation are independent of this presentation lifetime.

**The presenter.** `PlaceTransitionPresenter` (`Gameplay/Places`) runs in
`LateUpdate` at `Place`, after the characters moved and before the cutaway and
the camera. Its movement handlers only note the message and the newest owner
snapshot's tick, because their order against the local player's own snapshot
handler is not fixed. Each frame it feeds the plain class `PlaceTransitionCover`
the place of the character's presented position and whether the predicted
position stands in the volume of an end that can be entered, so a position at
an arrival-only end, or at the origin where its document's all-zero volume
lies, never raises the cover, and raises `PlaceChanged` when the place
changed, also for the first place of a new local player. The cover's alpha goes
from 0, clear, to 1, black:

1. The predicted position enters an end's volume: it rises over 0.25 s.
2. `OwnerPlaceTransition` arrives: 1 at once.
3. The place of the presented position changes, for any reason, such as an
   admin teleport: 1 at once. The first place after a new local player is taken
   without a cover, since the World entry covers it.
4. It fades out over 0.35 s once one of these holds: a pending message's tick
   reached an owner snapshot and a frame passed since, so the hard snap is on
   the transform under the black; the place changed without a message and 0.3 s
   passed; or 3 s passed since the cover began, whatever else. After that
   give-up rule 1 waits until the predicted position left every volume.
5. A new trigger while it fades takes it back up by its own rule.
6. A pending room holds black even after the network timeout and participates
   in World entry readiness. A failed room or a 30 second loading timeout
   returns to character selection with the World loading failure notice.

A rule that fires draws black in the same frame, and a release fades from the
frame after, so the frame in which the character first shows in the other place
is black. While the alpha is above 0 a pointer capture on `WorldInputFocus`
keeps the pointer from the World. A new movement session forgets a pending
message, whose ticks no longer count.

When the message arrives the presenter turns the camera with `RotateYaw` by
`TurnDegrees`: the arrival yaw minus the entered end's arrival yaw plus 180
degrees, so the camera keeps its angle to the direction of travel. A character
that walks into an end walks against that end's arrival yaw, and comes out of
the other facing its arrival yaw. The entered end's arrival yaw counts also
at a one-way transition, where nobody arrives at that end. On a change of place it sets the camera's
`CollisionEnabled` off in an underground place, whose walls the camera passes,
and on again on the surface.

**The open walls.** The walls of a room of a kit are cut by its
`RoomCutaway`, as **The rooms** under [Building Cutaway](#building-cutaway)
describes. The panels at the top of a stair up are not drawn at all, only
their colliders stand, as
[Underground Room Authoring](DEVELOPMENT_WORLDS.md#underground-room-authoring)
describes, so nothing hides the stair from the camera and nothing at runtime
lowers or fades them. Each carries a `OneSidedWall` (`Scripts/Worlds`) that
names its face toward the stair in local space, set by the World builder. The
baked
collision holds their whole boxes, so a pointer ray would end on a wall that
the player does not see. The rock above a room's walls that end below its
highest walls' top is closed for walking by a `MovementBarrier`
(`Scripts/Worlds`) above each such wall, a box in its object's space without
any collider, set by the room builder; the bake holds it as a box for
character movement alone, so the orbit camera's cast and the pointer picker,
which ask Unity physics, never meet it, and neither does combat's line of
sight. `UndrawnBoxes` (`Gameplay/Cutaway`) holds the box of every such wall's
`BoxCollider` with its face in world space and the box of every barrier, and
`CutawayGroundRay` asks it after the building cutaway: when a hit lies within
0.05 m of a wall's box but not on its face met from the front, the ray goes on
0.01 m behind the box's exit, and when it lies within 0.05 m of a barrier's box
from any side, the ray goes on from where it leaves that box shrunk by 5 mm on
every side, within the same 8 passes. That point lies inside the barrier, so the
next cast ignores the barrier and meets what lies at its far face, such as the
top of the wall below it, which a cast starting inside the wall would ignore. So
a click over a near panel reaches the floor behind it, a click on a far panel's
face ends there, a click through a barrier reaches the floor beyond it, and a
click on a low wall's top lands there. A ray that crosses a barrier only within
those 5 mm of its surface ends on the barrier. Each box's resume point is fixed
along the ray and lies beyond the hit, so a ray passes each box at most once
and the 8 passes and the ray's length bound the loop. A piece without a
`OneSidedWall` that is not cut stops the ray as before. The boxes never change
while the scene is loaded, and a pass allocates nothing.

**The light.** `WorldPlaceEnvironment` captures the original skybox and lighting
in `SceneLighting`. On `PlaceChanged` it suspends [surface lighting](#surface-lighting)
and applies `UndergroundEnvironment`. Returning to the surface applies the
current time immediately, or restores the captured values when no profile exists.

| Value | Default underground preset |
| --- | --- |
| Player camera | Clears to a solid black |
| Fog | Linear, black, from 35 m to 70 m |
| Ambient light | Flat, `(0.55, 0.59, 0.70)`, with the ambient probe of that color in linear space |
| Reflection intensity | 0 |
| Sun | Points straight down, color `(0.62, 0.70, 0.85)`, intensity 0.7 |
| Own light | A point light of its own 2.6 m above the character's feet, color `(1, 0.86, 0.68)`, range 10 m, intensity 1.6, without shadows |

The room map can select `Mineral`, stored on the scene place. It sets fog
from 12 to 42 m, ambient light to `(0.32, 0.48, 0.62)` and sunlight to
`(0.42, 0.84, 0.89)` at intensity 0.5. Other values stay the same.

The defaults were tuned by eye in the keep's cellar: with a weaker ambient light a
character away from every lamp is a black figure, because the light from
straight above reaches only its head and shoulders.

The sun stays `RenderSettings.sun`, enabled and casting shadows, so the bodies
keep their shadows; the World keeps exactly one shadow-casting directional
light. A new local player's camera gets the clear of the current place, and a
camera that the place leaves gets its own clear back. Destroyed while its scene
is active, the component restores the original scene. A player build keeps only the
linear fog variants: `GraphicsSettings` strips fog by a custom setting with only
`Linear` kept, which an EditMode test pins.

**The cover.** `WorldCover` (`Scripts/Ui`) is one stretched black `Image` without
raycast target on a canvas of the `WorldCover` layer, 350, over the World, the
nameplates, and the quest markers and under the HUD. It draws the presenter's
alpha at `ScreenAnchoredInterface`, and its canvas is inactive at alpha 0.

**The opening's menu.** `PlaceTransitionMenu` (`WorldActors`) is a world menu
provider at `WorldMenuOrder.WorldInteraction`. The pointer picker knows only
server actors and players, so it finds the opening through the ground point
under the pointer: inside an end's click area, its faces included with a
tolerance of 0.05 m. The ground point comes from the ground click's ray
against the baked collision, so a ray into a stair down ends on a step, a curb,
or a black side, and a ray at a stair up on a step or on the front face of one
of the black panels it ends in, all inside the area; a ray that meets a panel
from behind passes it, as [the open walls](#places-and-transitions) do. An end
without an opening is never found. It adds the way through, `stairs-up`,
`stairs-down`, `passage-entrance`, `passage-exit`, `ladder-up`, `ladder-down`, or
`pit-down` below `ui/transitions/`, with
`WorldMenuOption.ForGround(..., first: true)`, so a left click on the opening
takes it, and an Examine option with the opening's `-examine` text. The opening
of an arrival-only end leads nowhere and adds only the Examine option, so the
way-through texts of the closed looks, `closed-hatch` and `boarded-mouth`, are
never shown; they stay because the menu offers nothing for a kind without a
way-through text, and every kind has its pair of texts. Going
through walks with `MoveTo` to the ground under the middle of the volume, which
may lie up to 0.5 m below the volume's bottom; the worker moves the character
once it stands in the volume, and the menu sends nothing. While the cover shows
it offers and runs nothing, and combat blocks the menu of a dead character.

Ownership: `ClientBootstrap` collects every `OneSidedWall` and every
`MovementBarrier` below the scene's roots, inactive ones included, into one
`UndrawnBoxes` per World scene and
passes it with the cutaway to each `WorldSceneContext`, which hands both to the
local player's `TryFindGroundPoint`. It finds the scene's `WorldPlacesAuthoring`, warns
when it does not validate, and adds `PlaceTransitionPresenter`,
`WorldPlaceEnvironment`, and `WorldCover` to every World scene before the
cutaway, and `PlaceTransitionMenu` after the `WorldMenuController`.

Known limits:

- The Examine option of an opening reads only `Examine`, since an opening has no
  name text.
- `ClientMeasurements` treats a change of place like any other jump: the snap
  counts as a hard snap and a correction, and the presented jump as an
  unexplained jump. An admin teleport counts the same.

### Presentation Order

`PresentationExecutionOrder` fixes the late presentation order of a frame.
Characters move in `Update`. Then, in this order:

| Order | Constant | What runs |
| ---: | --- | --- |
| 50 | `Locomotion` | `CharacterLocomotionAnimator` reads how far its body moved, after every character moved and before the Animator evaluates |
| 60 | `Projectiles` | `CombatProjectilePresentation` places arrows and bolts in `LateUpdate`, after the bodies posed their hands and drew their strings |
| 80 | `Place` | `PlaceTransitionPresenter` decides the place cover, turns the camera after a transition, and switches its collision; `WorldPlaceEnvironment` puts on the light of the place and moves the player's own light, so the frame that first draws a new place has its cover, light, and camera |
| 90 | `Cutaway` | `BuildingCutawayController` asks the camera for this frame's pose, decides which buildings and rooms are open and what they hide, and switches the colliders of their parts, so the camera's spherecast later in the frame passes them |
| 95 | `Concealment` | `CutawayConcealment` conceals the characters on a hidden storey, before anything is placed over their heads |
| 97 | `GroundMarkers` | `TargetRingPresentation` places the ring under the selected target, after the concealment decided which characters show |
| 100 | `Camera` | `OrbitCameraController` follows the player: it decides its pose unless the cutaway already did this frame, then resolves its collision |
| 105 | `BodyShadows` | `BodyShadowScheduler` lets each body cast the sun's shadow or not for this frame's views, as [Body Shadows Within Reach Of A View](#body-shadows-within-reach-of-a-view) describes |
| 110 | `Cloth` | `ClothChainScheduler` lays the cloth of the bodies the player camera or the character preview now sees |
| 120 | `Eyelids` | `EyelidScheduler` turns the eyelids of the bodies that blink or close their eyes in death |
| 200 | `ScreenAnchoredInterface` | `WorldNameplates` places the Mob nameplates, `CombatHud` places health bars and damage numbers and reads the slots' states, and `WorldCover` draws the place cover's alpha of this frame |

Without a fixed order Unity could place screen-anchored interface with the
previous frame's camera, and a bar would trail the head it belongs to and jitter
with the frame time.

`MovementDestinationMarker` is replaceable presentation that the bootstrap adds
to every World scene. It shows a flat, collider-free disc at the destination of
the path the predicted player still follows.

### Input Actions And Player Prefabs

The input actions asset and both player prefabs are committed and maintained in
place; they are never created again from scratch. Change them in the Editor,
keep this reference in step, and keep `AuthoredGameplayAssetTests` and
`PlayerBodyAssetTests`, which pin them, passing.

`Assets/Input/PlayerControls.inputactions` has one action map, `Player`, and no
control schemes:

| Action | Type | Binding |
| --- | --- | --- |
| `Select` | Button | `<Mouse>/leftButton` |
| `ContextMenu` | Button | `<Mouse>/rightButton` |
| `PointerPosition` | Value, Vector2 | `<Pointer>/position` |
| `CameraOrbit` | Button | `<Mouse>/middleButton` |
| `CameraOrbitDelta` | Value, Vector2 | `<Mouse>/delta` |
| `CameraRotate` | Value, Vector2 | A 2D Vector composite of the four arrow keys |
| `CameraZoom` | Value, Axis | `<Mouse>/scroll/y` |
| `Cancel` | Button | `<Keyboard>/escape` |
| `ToggleDebugMenu` | Button | `<Keyboard>/f2` |
| `ToggleAdminMenu` | Button | `<Keyboard>/f3` |
| `ToggleInventory` | Button | `<Keyboard>/i` |
| `ToggleCharacterInventory` | Button | `<Keyboard>/b` |
| `ToggleEquipmentInventory` | Button | `<Keyboard>/c` |
| `ToggleQuestLog` | Button | `<Keyboard>/l` |
| `ToggleAbilities` | Button | `<Keyboard>/k` |
| `ToggleSocial` | Button | `<Keyboard>/o` |
| `TargetNext` | Button | `<Keyboard>/tab` |
| `AbilitySlot1` to `AbilitySlot10` | Button | `<Keyboard>/1` to `<Keyboard>/9`, then `<Keyboard>/0` |
| `ActionSlot1` to `ActionSlot10` | Button | A `OneModifier` composite with `modifiersOrder=1`: the modifier `<Keyboard>/shift` and the binding `<Keyboard>/1` to `<Keyboard>/9`, then `<Keyboard>/0` |

`LocalPlayerInput.AbilitySlotPressedThisFrame` and `ActionSlotPressedThisFrame`
read the ten slot actions of each bar by a zero-based slot index; `CombatHud`
reads them, and they rest while the interface holds the keyboard. The ordered
modifier fires an action slot only when `Shift` is held before the digit. A
digit pressed with `Shift` held is not an ability press:
`LocalPlayerInput.CountsAsAbilityPress` drops it, so `Shift+1` uses the action
bar alone.

`Assets/Prefabs/Player/LocalPlayer.prefab`:

- The root `LocalPlayer`, at the origin with scale 1, is the logical ground
  point. It has `CharacterController` with radius `0.35`, height `2`, slope
  limit `45`, step offset `0.35`, skin width `0.035`, and minimum move distance
  `0`; `CharacterBody` with a controller skin width ratio of `0.1`, which keeps
  the controller center at `(0, 1.035, 0)` so the contact envelope's lower edge
  lies at local Y zero; `PlayerInput` with the actions `PlayerControls`, the
  default map `Player`, the behavior `Invoke C Sharp Events`, and the camera of
  `LocalPlayerCamera`; `LocalPlayerInput`; and `LocalPlayerController`, whose
  Camera Target is `CameraTarget` and whose Player Camera is the orbit controller
  of `LocalPlayerCamera`. `CharacterController` is the only collider on the
  player.
- `CameraTarget`, at local `(0, 1.45, 0)`, is the orbit pivot.
- `PlayerVisual`, at local Y zero, has `PlayerBodySlot` with
  `Assets/Content/Player/PlayerBodyModels.asset`; the body goes in at runtime.
  Every character model keeps its foot plane at local Y zero below
  `PlayerVisual`.
- `LocalPlayerCamera`, tagged `MainCamera`, has the prefab's only `Camera`, with
  near clip plane `0.05` and far clip plane `500`, its only `AudioListener`, the
  URP camera data, and `OrbitCameraController`:

| Orbit field | Value |
| --- | --- |
| Target | `CameraTarget` |
| Minimum, maximum, and initial distance | `0.6`, `15`, and `12` m |
| Minimum, maximum, and initial pitch | `10`, `80`, and `40` degrees |
| Drag degrees per pixel | `0.25` |
| Key yaw and key pitch degrees per second | `120` and `60` |
| Zoom step fraction | `0.15` |
| Zoom sharpness and obstruction release sharpness | `12` and `6` |
| Field of view | `55` |
| Collision radius, padding, and layers | `0.25`, `0.1`, and every layer |

`Assets/Prefabs/Player/RemotePlayer.prefab` has `RemotePlayerView` on its root
and `PlayerVisual`, at local Y zero, with `PlayerBodySlot` and the same body
models asset. It has no collider, rigidbody, `CharacterController`,
`PlayerInput`, camera, or audio listener; `RemotePlayerView` adds its pointer
trigger at runtime. Neither prefab holds a body of its own.

## Inventory Client

The persistent `InventoryClientController` owns the client's view of the
character's items, Bank, and Recovery Storage, predicts item operations, and
sends them through `IRealtimeItemChannel`. The item rules it mirrors are in
[Inventory And Death Loot Design](INVENTORY_AND_DEATH_LOOT_DESIGN.md), and what
the player sees is in
[Player Inventory Foundation](GAME_FEATURES.md#player-inventory-foundation).

### Item Operations And Catalog

`IRealtimeItemChannel.TrySendItemOperation` accepts only a typed protocol
intent while joined and sends it on the reliable ordered control path. Committed
or rejected results are decoded only in the joined state. A committed newer carry
revision advances `NetworkMovementSession` before `ItemOperationCompleted` is
raised. The transport does not own item collections. The persistent
`InventoryClientController` consumes the result and correlates its operation id
and kind. A duplicate completion for the last finalized operation is ignored
safely.

`ClientItemCatalog` compiles and revision-checks the gameplay catalog JSON that
the [content check](#content-resolution-at-start) resolved through the shared `ItemCatalogJsonDocument` shape that the Item Catalog editor
also uses, loads the presentation catalog once per release through Addressables and caches
it, and indexes definitions and equipment slots by stable id. `Stats` exposes
the stat catalog in display order, and each definition carries its own `Stats`
in that order and its `GearPowerTenths`, which the shared compiler computes
again from the catalog's content when the client loads it; nothing shows it
yet. The presentation
catalog is valid with any gameplay catalog: the client checks only its format
version and that its stored revision matches its entries. An item without a
presentation entry shows the placeholder icon and no garment, attachment, or
tool, and an entry for an unknown id is ignored, so a rules change never
blocks item UI. Exact coverage is a repository rule that
[Items content](../content/items/README.md#unity-editor-workflow) describes.
Every HTTP snapshot must also match the gameplay revision the client runs. A
mismatch clears renderable item state and produces `item_catalog_update_required`
and asks the player to enter the World again. Icons and optional prefab presentation keys
resolve locally, and every name comes from the text catalog, as
[Content Text](#content-text) describes. An icon is a Sprite whose
Addressables address is stored in the catalog's `iconAddress` field, below
`Items/Icons/`; the client loads each icon once and keeps it for the process
lifetime. An item without an icon of its own, or whose icon is missing, shows
the shared placeholder `ItemPresentationCatalogLoader.PlaceholderIconAddress`,
`Items/Icons/placeholder.png`, so every item has an icon to draw.
`IconImportRules` in the Editor assembly imports every image below
`Assets/Content/Items/Icons` as one UI Sprite: mipmapped and trilinear, clamped,
at most 256 texels a side, and compressed in high quality. HTTP responses carry only stable definition ids and instance state.

Durable item-instance revisions are non-negative, and a newly granted or split
item begins at revision `0`. Unity `JsonUtility` can materialize an exact
all-default object for a JSON `null` in an optional item or equipped-Bag field.
The snapshot mapper normalizes only that exact optional placeholder back to no
item. Required Recovery delivery items and every partially populated malformed
item still fail validation.

The complete snapshot from `GET /api/characters/{characterId}/item-state` also
carries the character's `currency` balance. The mapper rejects a balance below 0
or above `VendorPricing.MaximumCurrencyBalance`. Every balance change while the
character is online is an item transaction, so the balance belongs to the
item-state revision and takes part in the same-revision coherence check. The
client never changes the confirmed balance locally.

### Snapshots And Revisions

`InventoryClientState` owns immutable complete and focused snapshots plus the
latest observed character, Bank, and Recovery revisions. A focused response may
advance its slice, but any newer focused revision marks the complete snapshot
incoherent and disables mutation until a full refresh reaches the newest known
revision. Same-revision content disagreement is an error. Older responses are
ignored. Initial join and reconnect trigger a complete refresh automatically. A
complete snapshot at the revision the client already holds, with equal content,
also proves the state and enables mutation again, so a leave and rejoin or a
reconnect that changed no item never leaves the inventory locked.

### Changes Without A Client Intent

Spent arrows commit in worker batches that no client intent caused. The worker
reports each committed batch with `OwnerItemQuantityChanged`: the item-state
revision it applies to, the new carry state, the equipped stack, its new
quantity, and its new revision, where quantity `0` means the stack was used up.
The item channel first advances `NetworkMovementSession` with the carry
state, raising `CarryStateChanged` when it changed, and then raises
`OwnerItemQuantityChanged`. `InventoryClientController` patches the stack in the
`ammunition` equipment slot in place, or empties the slot at quantity `0`, and
takes the new carry values and revision, but only when the complete snapshot is
coherent at exactly the revision the change applies to and the change is the
single transaction after it, because every item transaction advances the
item-state revision by one. The patch keeps the inventory status, so a pending
operation stays busy. In every other case, such as a missed earlier change, an
incoherent snapshot, or a stack the client does not know as equipped ammunition,
it calls `EnsureFullState` with the new revision, which refreshes unless a
coherent snapshot already reached it.

Other committed changes that no client intent caused, such as a death that moves
the carried items into the corpse and Recovery Storage, reach the client only as
a newer carry state in `NetworkMovementSession`, which
`IRealtimeItemChannel.CarryItemStateRevision` exposes. Every frame,
`InventoryClientController` compares it with the newest known revision, and
`InventoryServerRevisionFollower` asks for a complete refresh to that revision
once no own operation is pending and no refresh runs. A refresh that fails or
stays behind is retried for the same revision 1 second after it ended, and every
further failure doubles the delay up to 30 seconds, so a failing GameService is
never asked every frame; a newer revision or a new session starts over at once.
The check runs a frame after the carry state arrives, so an arrow batch that was
already patched in place needs no refresh. When the account or the selected
character changes, the controller abandons a refresh that still waits for its
response, and the refresh queued after it: the routine ends at its next response
without touching the new character's state, so a slow or failing response of the
previous character never shows as an error of the next one.

Every committed transaction of the owner that the worker can describe whole
reaches the client as `OwnerItemStateChanged`: the client operation that caused
it, if any, the revision it applies to, the new carry state and balance, the new
revision of every touched container, and the final state of every changed item,
where a removed item carries only its id. The worker sends it before the carry
state and the operation result, for item operations, corpse loot and deposits,
NPC services such as vendor trades, and gathering yields; see
[Owner Item State Changes](REALTIME_PROTOCOL.md#owner-item-state-changes).
`InventoryItemStateChangePatch` applies it to the coherent confirmed snapshot it
follows: every changed item leaves its slot, then takes its new place, an item
that moved into a container the snapshot does not show, such as a corpse, leaves
the view, and every changed container must have its new revision. A Bag that
enters the Bag slot brings its contents container, laid out as its catalog Bag
with the items the change lists inside it; a Bag that leaves it takes its
contents out of view. A claim's deliveries leave Recovery Storage, and every one
of their items must take a place the change names. The patched snapshot equals
what `GET /api/characters/{characterId}/item-state` returns for the new revision,
so no reload follows. A change the patch cannot describe, such as an item
arriving in Recovery Storage, or one that does not follow the known revision,
calls `EnsureFullState` with the new revision instead. Opening the Bank or
Recovery tab reloads only an incoherent state; the Refresh button still reloads
on request.

### Predicted Operations

`InventoryClientState` keeps the confirmed snapshot and shows it with every
pending item operation applied in order. `FullSnapshot`, `Bank`,
`RecoveryStorage`, and `TryFindItem` return the shown state that the panel and
the target rules use; `ConfirmedSnapshot` and `TryFindConfirmedItem` return the
state the server confirmed. A drop creates an `InventoryPredictedOperation` that
names items and destinations only. `InventoryOperationPredictor` checks it with
the same `InventoryTargetAdvisor` rules as the drop targets and applies it the
way GameService commits it: a relocation, unequip, split, merge, container swap,
equip with its swap into the source slot, destroy, or Recovery claim, with the
carried weight adjusted for items that enter or leave carried storage.

A Bag equip shows the Bag's empty contents, laid out as its catalog Bag under a
temporary container id that nothing may move into until the server names its own
(a move or corpse loot into it is refused with a short wait message), and adds
the Bag's capacity bonus; unequipping an empty Bag removes both. A claim places
the delivery, in item order, in the first free slots of Permanent Inventory or
the Bank that accept each item, as GameService does. A split, a purchase, or a
partial corpse loot shows its new stack under a temporary id that nothing may act
on until the server confirms it. Up to `MaximumPendingOperations` (8) operations
may wait. Every predicted step, corpse and vendor steps included, must end within
the 140 percent hard cap that GameService checks on each voluntary transaction,
so a swap to a smaller Bag cannot show an overload.

Corpse and vendor operations join the same queue through
`IInventoryOperationQueue`, which `InventoryClientController` implements, as
operations that carry their own prediction and their own send.
`CorpseClientController` shows loot, loot into equipment, deposits, moves inside
the corpse, and Bag swaps at once: `CorpseInventoryPrediction` applies the
inventory side, merging into a compatible stack or swapping a whole item, and
`CorpseViewEdit`s show the corpse side on `CorpseClientState.ShownView`, the
confirmed view with the edits applied. The corpse side stays shown after a
successful result until a newer corpse view arrives, which the worker sends right
after the result, or for at most 2 seconds before a refresh. A corpse operation
waits in the queue while the corpse has a refresh in flight and fails once its
corpse is closed. `VendorPrediction` shows a purchase the way GameService
acquires it, topping up unprotected stacks of the definition in Permanent
Inventory and then the equipped Bag before taking the first free slot among
specialized Bag slots, Permanent Inventory, and general Bag slots, and a sale as
a smaller or removed stack; both change the shown balance at once.
`WorldInteractionClientController` sends a queued trade once the interaction is
idle.

Loot all is predicted too: `CorpseLootAllPrediction` feeds the shown inventory
and corpse to the shared `CorpseLootAllPlanner` in WorldData, which GameService
runs on the locked state, applies its steps to the inventory, and empties the
corpse slots the plan takes. The client cannot tell a live Mob corpse from a
durable one, so it plans whole items only for every Mob corpse presentation key,
as a live Mob corpse requires, until the server answers. It judges a level
requirement by `IInventoryView.CharacterLevel`, the level of the
[Progression Client](#progression-client) that `InventoryClientState` reads,
and shows equipment that requires more going into the inventory; the
right-click loot of a corpse item into an equipment slot follows the same
level. Every item
that arrives shows under an id the operation made until the committed change
names the server's ids.

Right-click moves are ordinary queued operations. `InventoryQuickMoves` in
`Mmorpg.Client.Items` picks the operation a right-click stands for, such as an
equip with the unequips of the items that block its slot, a merge, a relocate to
the Bank or back, a Recovery claim, or a corpse loot into equipment or carried
storage. It checks each candidate with the prediction its operation would make,
so it never offers a move the client knows the server refuses. The panel adds the
windows it shows: an open Bank tab takes the player's items, and an open vendor
tab puts a carried item into the `Sell` slot. Without either, a right-click on a
carried item that `ClientAbilityCatalog.TryGetConsumable` names uses it.

A use is a queued operation too, so its result keeps the order of the queue
and its revision builds on the operations before it.
`InventoryClientController.TryUse` queues `InventoryPredictedOperation.Use`,
which names only the item definition. Its prediction needs a carried stack of
the definition and changes nothing, because the worker picks the stack it
spends and the committed change shows the spend. A refused use undoes nothing:
`InventoryClientState.DropRefusedPendingHead` removes only the use, so the
operations queued behind it stay shown and are sent next in their order, and
the state keeps no error, so no window shows the refusal. A refusal that asks
for a refresh reloads the inventory as any other does. `UseCompleted` hands
every result of a use to the combat HUD, which shows a refusal on
`HudMessageLine` and is the one place that logs it. A rollback that holds only
uses skips the windows' undo message, because a use moved nothing. The client predicts neither the cooldown nor the effect.

`InventoryClientController` sends the first pending operation once the confirmed
state is current, with the revisions the confirmed state expects, and sends the
next only after the previous one committed. A later operation thus always builds
on the committed result of the one before it. The committed change of the sent
operation names its operation id, so the client stops applying that prediction at
once and never applies a swap twice. When the result arrives first and no change
patched the state, the operation stays shown until a reload reaches its revision.

A rejection undoes every pending operation, because the others were shown on top
of the rejected one, sets the server's error, and raises `PredictionRolledBack`
with the items involved; a rejection that `RequiresInventoryRefresh` then reloads
its scope. A newer confirmed state that no longer fits a pending operation, such
as a gathered stack that lands in the target slot, undoes that operation and
every one after it with `item_move_superseded`; an operation already sent stays
pending without a prediction, because the server still answers it. Every
operation that leaves the queue without committing raises `PredictionsDiscarded`,
so the corpse and world interaction controllers drop what they showed.
`CanMutate` reports whether an operation that needs the confirmed state may
start, and `CanPredict` whether another item operation may be shown. A reload
after a committed operation runs behind the shown state, so the panel says
Loading only for a first load. A disconnect with a pending operation marks the
local result uncertain, discards every prediction, and relies on the reconnect
refresh to resolve the committed outcome.

### Inventory UI

`InventoryWindows` in `Scripts/Ui/Inventory` creates the inventory windows as
runtime uGUI below a World-scene controller and reads the persistent state
without embedding API, protocol, revision, or item-rule ownership; it shows
predicted item operations and never owns item custody. It owns the canvas, the
actions of the window keys, the tooltip, the drag coordinator, and the storage
context, asks its questions in the window manager's dialog, and builds three
windows on the [UI Kit](#ui-kit-and-theme):
`EquipmentWindow`, `CharacterInventoryWindow`, and `StorageWindow` with its
vendor partial. Each window opens and closes on its own and sits at a fixed
anchor from the theme's measures; the layout is
[Inventory UI Layout](INVENTORY_AND_DEATH_LOOT_DESIGN.md#inventory-ui-layout).
Each window starts at `UiTheme.WindowTop` below the top of the screen and grows
down at most to the bottom that [`HudWindowRoom`](#combat-hud) gives its place,
so it never covers the HUD's bars, message line, cast bar, or a
gained-experience label; its body scrolls beyond that. The room follows the
canvas size of the moment: `UiWindow.SetMaximumHeight` gets
`HudWindowRoom.MaximumHeight` when the windows redraw and whenever the canvas
size changes, and an open window fits its body to the new room. At 1920 by 1080
Equipment gets 628 canvas units above chat, Inventory gets 794 above the
experience row and storage gets 520 above the central bars. Scroll the body
to reach the last stats or the rest of a full Bank.
`InventoryWindowFitTests` in `Tests/EditMode/Items` opens a full Bank with the
Inventory and Equipment at the canvas sizes of 1920x1080, 1920x1200,
2560x1080, and 1024x768 and checks that every window stands inside the canvas
below that top and above the experience bar's row, that a window over the
column ends above it, that Equipment clears chat,
and that the Bank reaches the bottom it keeps, `HudWindowRoom.SideBottom` only
at 2560x1080, and scrolls.
Each window stands on the window manager's stack with a canvas of its own in
the `Windows` layer, and the inventory canvas itself draws only the tooltip and
the dragged item, in the `Tooltips` layer above them. The canvas root only groups
the windows and draws no graphic, so `WorldInputFocus` sees the pointer over
interface only above a shown window, and world input works beside and between
them. `B`, `I`, and `C` reach the windows through the window manager, so a key
typed into any text field, such as the search field, is text.

`StorageWindow` shows one context of `InventoryContextKind`. What opened it,
`InventoryStorageSource`, decides its tabs and what closes it: the capabilities
of the open NPC interaction, which close the window when the interaction ends;
an opened corpse, whose closing closes the window and puts its reason in the
game messages; or the Development Admin menu, which opens the Bank and Recovery
Storage through `InventoryWindowRequests`. The window's title names the NPC whose
open interaction offers the shown storage or trade. Bank and Recovery are read
through global owning-account reads, and every mutation still travels through
the joined SimulationWorker and is committed through GameService authority.

What a player's action sends lives outside the windows: `InventoryDropPlanner`
decides as a pure function what a drop onto a container, equipment, or corpse
slot sends, an `InventoryDropPlan`, or why it sends nothing, and
`InventoryInteractions` sends a plan, a right-click move from
`InventoryQuickMoves`, Loot all, a destruction, or a vendor trade through the
controllers and returns an `InventoryInteractionResult` with the message for the
player. A drop may move part of the dragged stack, which its payload carries: a
split of a carried or equipped stack, or a partial corpse loot, deposit, or
move. `InventoryQuickMoves.ForItemPart` and `ForCorpseItemPart` give the
Shift+right-click moves: half of the stack, `InventoryQuickMoves.HalfOf`, goes
where the right-click move would send the stack: a partial merge into a stack of
its kind first, else a split into the first free slot, a partial equip of
arrows into the empty ammunition slot, or a partial corpse loot into the
equipped arrows, the empty ammunition slot, or carried storage. A dragged part
follows the same rules: it tops up a compatible stack, enters an empty slot, or
equips into an empty slot, and never swaps. A Mob corpse, which
`WorldActorCorpseRules.IsMobCorpsePresentationKey` names, gives whole items
only, so the windows offer no part of its stacks. A message of an
action that sent nothing, and the reason of an undone move, go to the
`GameMessageLog` that `TemporaryGameMessagePanel` shows.

`EquipmentPaperDollLayout` owns where the equipment slots go: a column on each
side of the character and rows below, and any slot it does not know, such as
one added to the catalog later, in further rows below. It hides the `back` slot,
since no item equips to it until cloaks come from achievements, and the window's
count of equipped slots leaves it out. `EquipmentWindow` places the columns
symmetrically, as far from both window edges, around the theme's
`EquipmentCenterWidth`, where it shows the
[Character Preview](#character-preview) on the theme's pedestal, and centres
each row below with the same gap as the columns; a slot draws no name, and its
tooltip names it. While a drag or a carried part is in progress, every
equipment slot whose drop validator accepts the payload glows with the theme's
`SlotGlow` sprite, breathing through `UiPulse`. Every slot is a square of the
theme's slot size; the Inventory and storage windows show their grids in five
columns, and Permanent Inventory draws no heading.
The root owns the rim and pointer hits. A grid uses `SlotBackground` and
`GridSpacing`. Equipment and separate ability tiles use `TileFrame` and
`SlotSpacing`. These settings keep the grid dense without changing hit sizes. Inside it, an occupied
`ItemSlotView` draws a common gradient wash, masked slate, then the transparent
icon from `ClientItemCatalog.LoadIcon`. `SlotSlateImportRules` bakes the radial
fade into one shared sprite at import. Search dims the surface and icon together.
Hover uses a steady `SlotGlow`, independently of the drop pulse, validity
highlight and temporary rollback mark. Only an item whose icon and fallback
cannot load shows its name as text. `InventorySlotPresentation` builds slot labels,
badges, and tooltip text as pure functions, and `InventorySearch` decides which
items the search dims. The windows bind slot specifications to `ItemSlotView`
and draw the tooltip through `InventoryTooltipView`; it never shows during a
drag of an item or of an ability, as [Combat HUD](#combat-hud) describes.

`InventoryDragCoordinator`, `InventoryDragSource`, typed `InventoryDragPayload`,
and `InventoryDropTarget` form the uGUI interaction layer of items; the dragged
item is a `UiDragGhost` of the kit, which the dragged ability of the
[Combat HUD](#combat-hud) shares. Relocation,
equip, unequip, split, merge, atomic ordinary container-slot swap, and complete
Recovery claims start only from a drop. A drop onto an occupied slot merges
compatible stacks first and otherwise swaps only when both items pass the
opposite slot rules. On an occupied equipment slot, a stack of the equipped
definition tops up the equipped stack, and any other container item equips with
a swap that `InventoryTargetAdvisor.CanEquip` checks: the equipped item must fit
the slot the new item leaves, a non-empty equipped Bag stays, the new item's
blocked slots must be empty, and the carry cap must hold. Valid and invalid
targets light the slot's highlight green or red, which goes out when the pointer
leaves, the slot takes the item, or the drag or carry ends any other way, on
the coordinator's `DragEnded`, then revalidate the current
state before sending an operation. A payload carries an optional quantity, the
part of the stack it moves. A drag started with `Shift` carries half the stack,
rounded down, and targets judge and send that part. `Ctrl`+click on a slot asks
for a quantity in the dialog, then `InventoryDragCoordinator.BeginCarry` puts
that part on the pointer without a held button: `InventorySlotClicks` puts it
on a clicked slot through `InventoryDropTarget.DropCarried`, a refusing slot
says why and keeps it carried, and a right-click, a click beside the windows,
or `Escape` puts it back. While a part is carried, and in the frame its carry
ended, the coordinator's `CapturesPointer` holds `WorldInputFocus`, so the
click never walks or targets. The coordinator raises `DragStarted` and
`DragEnded` for both kinds. A held drag that ends over no slot and no interface
raises `DroppedOutside`, which offers a whole carried or equipped stack for
destruction behind a confirmation. A state change during a held drag redraws
the windows only when the drag ends, so a confirmation never cancels the drag,
and drops always judge the current slot instead of the one drawn; during a carry
the windows redraw under the part, which is put back when its stack is gone. An
undone move marks its items for `RollbackMarkSeconds` (1.5 s). A Recovery item
represents its complete delivery during a drag because the durable claim remains
atomic.

A UI-only target advisor reuses pure WorldData equipment, stack, Bag, slot-tag,
weight, and hard-cap rules to disable obvious invalid
targets and to predict item operations. Server authority always revalidates any
submitted action, and a prediction only shows what the confirmed state will
become: the committed change or a reload always replaces it.

World loot keeps a reserved context, `WorldLootPrepared`, without inventing
snapshots or operations. The corpse context is described in
[Corpse Client State And Presentation](#corpse-client-state-and-presentation).

### Equipment Window Stats

The Equipment window shows the character's stats and Gear Power below the
paper doll, as the worker's `OwnerCharacterStats` carries them, and never
computes a stat or a Gear Power itself, as
[Combat](REALTIME_PROTOCOL.md#combat) describes.
`CharacterStatsClientState` in `Mmorpg.Client.Networking` holds the latest
sheet for the World session. The bootstrap creates it with the character stats
channel and the realtime session, beside the `ProgressionClientState`, and
passes it to the inventory windows. Every `CharacterStatsChanged` replaces the
sheet and raises `Changed` once with it; a join and a session end forget it and
raise `Changed` with null.

`CharacterStatsPresentation` in `Scripts/Ui` holds the texts as pure
functions: `GearPowerText` words the Gear Power with `GearPower.FormatWhole`,
the whole number that a player sees everywhere, such as `Gear Power 44`, or
`Gear Power 38` for 37.5, where `GearPower.Format` keeps the decimal for the
content tools;
`Lines` lists the stats of the sheet in the order of the stat catalog of
`ClientItemCatalog`, with the name from `GetStatName`, the value, and a
chance with a percent sign, such as `10 %`, and leaves out a stat that the
catalog does not know; Armor and Magic Defense add the share they take off a hit
of `ExampleHit` (10), such as `15 % off a hit of 10`, from the shared
`GearStatFormulas.DefenseSharePercent` with the catalog's
`StatRules.ArmorHitFactor`, the same whole-number formula the server's damage
uses. `ExampleHit` is tuned as hits grow, so the share stays telling.

`EquipmentWindow` lays the block out below the paper doll and its bottom row,
the width of the paper doll: a separator line of the theme, the Gear Power line
in `TitleColor` at `BodySize`, 22 px high with 6 px above and below, and then
the stats in two columns 16 px apart, down the left column first, each name at
the left and its value at the right of its column in `TextColor` at
`LabelSize` on a 20 px line, and an example on a 16 px line below its value in
`MutedTextColor` at `SmallSize`. Today's twelve stats fill six rows a column,
and the block is about 190 px high, so the window's body needs about 605 px,
more than the room that `InventoryWindows` leaves it above chat at
1920x1080, where the block scrolls, as [Inventory UI](#inventory-ui) describes. Before the
first sheet the block shows only its separator. A new sheet changes the block in
place, so it never redraws the paper doll or cancels a drag.
`CharacterStatsPresentationTests` in `Tests/EditMode/Items` pins the texts and
`CharacterStatsClientStateTests` in `Tests/EditMode/Networking` the state.
### UI Kit And Theme

`Scripts/Ui/Kit` holds the widgets for windows and flat panels.
The player interface takes its sprites, fonts, colors and measures from one
`UiTheme`, so another design replaces the theme's sprites and values without a
code change; what goes where stays in the windows' code.

- `UiTheme` is a ScriptableObject at `Assets/Content/Config/UiTheme.asset`,
  loaded through Addressables as `Config/UiTheme.asset`. `ClientBootstrap` loads
  it with `UiTheme.Load` and passes it on; without it the windows draw with
  defaults. It holds the title and body fonts, text sizes, text and element
  colors, [slot surface settings](ART_PIPELINE.md#tune-the-inventory-surface), measures such as the slot size and the windows'
  distance from the screen edges, and the sprites: frames, slot states, controls,
  icons, and a silhouette per equipment slot id and per accepted Bag tag.
- `UiTheme.Panels` holds the panel palette, type sizes, padding and spacing.
  On enable the theme links this style to its sprites and fonts. Unless the
  panel overrides its font, it uses the theme body face. Startup before the
  theme loads and standalone diagnostic controls use `UiPanelStyle.Default`
  with TMP defaults. Buttons share the panel fill colors and take interaction
  tints from the theme's Control States group.
- `UiFactory` shares text creation, button binding, layout and masked single-line
  field construction across both styles. Its panel helpers include sections
  and steppers shared by character creation and the diagnostic menus.
  It builds themed texts, headings, buttons, icon buttons, fields, rows,
  and section headings. Section headings use capitals. Window titles keep the
  source casing. `WindowSurface` adds a sliced frame and a non-interactive
  shadow outside layout. `HudButton` gives floating labels a full hit area.
- `UiWindow` is a framed window with a header, a body that grows with its content
  up to a maximum and scrolls beyond it, and a footer that shows only with
  content. The Skiffer header balances a plain title between two flexible
  lines, with `DividerMark` centered on the separator. `ShowWindowIcons`
  controls optional leading icons. The title takes the room that the icon, detail and close
  button leave: a long title shrinks to `UiWindow.TitleFitFloor` (0.7) of its
  size and ends with an ellipsis beyond that, so it never draws over the detail
  or the close button. `Attach` puts it on the window manager's stack.
  `SetMaximumBodyHeight` caps the body, and `SetMaximumHeight` caps the whole
  window, such as the room a screen leaves it, and gives the body what the
  header, the line, and a shown footer leave, counted again at every `FitBody`,
  so a footer that shows or hides later keeps the window within its maximum.
- `UiDragGhost` is the picture of what a drag carries: a child of an overlay
  canvas's root in that root's canvas units, without raycasts, so the slot below
  still takes the drop, trailing the pointer by an offset. The dragged item of
  the inventory and the dragged ability of the bar use it.
- `ItemSlotView` is one slot, built once and bound again from an `ItemSlotSpec`
  whenever what it shows changes, and `ItemSlotGrid` keeps a grid of them and
  adds or hides slots only when the count changes.
- `UiDialog` asks for a quantity or a confirmation for an owner; `Enter`
  confirms and `Escape` cancels through the window manager, which hosts the
  scene's one dialog.
- `UiLayers` and `UiCanvas` are the layer table and the canvas builder of the
  [UI Window Manager](#ui-window-manager), and `UiFactory.AddOutline` draws the
  thin outline of the nameplates' bars.
- `UiPulse` breathes a graphic's alpha between a floor and its color's alpha,
  for the drop target glow with the theme's `DropTargetGlowColor`,
  `DropTargetPulseSeconds`, and `DropTargetGlowFloor`.

To add a player window, take the existing theme, canvas and window manager
from the owner. Build the window once, then bind the owner's commands and
refresh its content. A minimal right-hand window uses the following pattern.

```csharp
var window = UiWindow.Create(theme, parent, "NotesWindow", title, width);
window.Attach(manager, UiLayer.Windows);
window.CloseRequested += Close;
window.Place(Vector2.one, new Vector2(-theme.ScreenMargin, -theme.WindowTop));
UiFactory.Button(theme, window.Body, inspectLabel, Inspect);
UiFactory.Button(theme, window.Footer, closeLabel, Close);
window.SetOpen(true);
HudWindowRoom.Fit(window, canvasSize, theme);
```

Use localized labels and owner callbacks. Close through `window.SetOpen(false)`.
Run `HudWindowRoom.Fit` again on canvas resize or content change while open.
Leave the footer empty to collapse it. Reserve a place beside other windows
that can open at the same time. A menu already hosted by a stack entry uses
its existing canvas and omits the second registration.

The theme's sources are in `Assets/Art/Ui/Sprites`, as
[UI Art](ART_PIPELINE.md#ui-art) describes, and `UiThemeBuilder` in the Editor
assembly fills the theme from them.

### Vendor Context

The storage window has a Trade tab, `InventoryContextKind.Vendor`. Choosing a
vendor capability opens it through the worker, and the confirmed result raises
`InventoryCapabilityOpened`, which opens the storage window on that tab. The
capability's `profileId` names a vendor profile of the item catalog, and
an unknown profile asks for a client update instead of guessing prices. Without
an open vendor interaction the tab only says to talk to a vendor, because trading
needs the interaction to stay open. Every purchase and sale sends the total it
showed as the expected price, together with the known item-state revision and,
for a sale, the item revision.

`VendorClientRules` in `Mmorpg.Client.Items` prices offers and sales with the
shared `VendorPricing` rule and checks them before sending: an offered item, a
purchase of 1 up to one stack, a sale of 1 up to the stack, the price range, the
balance and its upper limit, the 140 percent hard cap, a carried location, a
category the vendor buys, protection and insurance policies, and quest items.
These checks are advisory. GameService recomputes every price, rejects a
different one with `vendor_price_changed`, and owns every final rule. The
worker's result or rejection appears in the Trade tab. The committed change of a
trade, which arrives before the result, already patched the inventory and the
balance, so `EnsureFullState` with the returned item-state revision reloads only
when no change patched it.

### Corpse Client State And Presentation

`CorpseClientController` is a persistent bootstrap-owned adapter over the corpse
messages of the realtime client, which it reaches through
`IRealtimeCorpseChannel` and `IRealtimeSession` in `Mmorpg.Client.Networking` so
EditMode tests can drive it with a fake. It owns immutable nearby-presence and active-view state,
assembles complete multi-packet snapshots, applies only monotonic targeted deltas,
correlates one pending corpse operation, and requests a refresh when a stale base
or concurrency result requires it. It never writes inventory or corpse custody
locally. A disconnect clears uncertain transient state, and a new joined session
rebuilds presence and views from server authority.

Every corpse message travels on the reliable ordered path; the sections are in
[Corpse Sections](REALTIME_PROTOCOL.md#corpse-sections). Complete snapshots must
contain exactly the canonical general inventory, equipment, and Bag sections.
Chunk metadata, container revisions, slot capacities, ids, tags, equipment-slot
identities, and item revisions must remain coherent before state becomes visible.
A committed custody-changing result forces the inventory controller to refresh
until it reaches the returned item-state revision, even when the previous full
snapshot was internally coherent. Pure corpse rearrangement does not request a
character refresh because its response contains no character revision or carry
change.

`CorpseClientState.BeginOperation` records the id, kind, and corpse of the one
pending operation, and `CorpseClientState.TryComplete` settles it with the
worker's result. A result whose operation id, kind, or corpse does not match the
pending operation, or that arrives with nothing pending, is a protocol conflict:
`TryComplete` returns false and the controller disconnects with
`corpse_operation_result_mismatch`. The state also remembers the corpse whose
view it holds or has asked to open. View-state chunks and closures of any other
corpse return `CorpseStateApplyResult.Ignored` or are dropped, so a refresh or
open snapshot that the worker sends after the result of an operation whose view
it already closed never reopens that view. A rejected open forgets its corpse.
View state that arrives while an operation is pending keeps the state busy.

`CorpseClientStatus` only says whether the state can start an operation:
`Unavailable` before the first presence snapshot or operation and after a session
reset, `Busy` while an operation is pending, and `Ready` otherwise. A rejection is
an outcome, not a broken state, matching `InventoryClientState.SetServerRejection`.
When the worker rejects an operation on an open view without
`RequiresCorpseRefresh`, for example `carry_weight_limit_exceeded`,
`item_stack_incompatible`, or `corpse_out_of_range`, no view state follows, so
`TryComplete` returns the state to `Ready` and reports the rejection only in
`Error`. `CanMutate` stays true and the panel keeps every corpse slot draggable
while it shows the error in red. The error stays until the player's next
operation, a closure, or a session reset; view state caused by other viewers does
not clear it.

The controller also refreshes the open view on its own. A rejection with
`RequiresCorpseRefresh`, which the worker sets for `item_already_looted`,
`item_quantity_changed`, `bag_state_changed`, `item_state_conflict`,
`item_slot_occupied`, and uncertain GameService outcomes, starts a refresh at
once. A targeted delta that goes stale starts one at once when nothing is
pending, and otherwise after the pending operation's result, success or
rejection. Such an automatic refresh begins through
`CorpseClientState.BeginAutomaticRefresh` instead of `BeginOperation`, and
`IsAutomaticRefreshPending` stays true until its result. It keeps the state busy
but tells the player nothing new, so `Error` and `Notice` stay while it runs,
when it succeeds, and when its snapshot arrives after the result: the rejection
that asked for the refresh stays in red next to the refreshed view. A refresh the
player asks for, through the Refresh button or the context refresh, goes through
`TryRefresh` and `BeginOperation` and clears the error like any player operation.
A rejected automatic refresh reports its own error, and the controller starts no
further refresh for it, so an unavailable GameService cannot cause a refresh
loop; the player can refresh by hand, and the next stale delta refreshes again.

A view-closure message ends the active view through
`CorpseClientState.ApplyClosure`, which asks `CorpseViewClosureRule` in
`Mmorpg.Client.Items` how to present the stable closure code. The viewer's own
close (`corpse_view_closed`), the last item taken from a live Mob corpse
(`corpse_emptied`), expiry (`corpse_expired`), and death
(`combat_character_dead`) are intended ends: they set `CorpseClientState.Notice`
to the worker's message, or a fallback when it is blank, and leave `Error` null;
the own close sets no notice. Every other code, including `corpse_invalidated`,
`corpse_not_found`, and any code the client does not know, becomes a
`CorpseClientError`, so a real invalidation is never hidden. `Notice` and `Error`
are never set together, and a new operation, an error, or a session reset clears
the notice. The panel shows the error in red and otherwise the notice in neutral
text. The client's own confirmed close ends the view without a message, and the
`corpse_view_closed` closure that follows it is ignored because no view is held
any more.

A closure can arrive while an operation on that view is still in flight: another
player takes the last item of a live Mob corpse (`corpse_emptied` to every
viewer), the corpse expires, the viewer dies, or the worker notices an emptied
corpse before it finalizes the looter's own loot. The worker still sends exactly
one result for that operation, so the closure ends the view but keeps the pending
operation id, and the state stays busy. `CanBegin` in the corpse controller and
`WorldInteractionClientController` therefore keep blocking new corpse and world
work until the result arrives. The late result, success or rejection, only
settles the correlation: the closure's notice or error stays, so an expected
`corpse_not_found` or `combat_character_dead` rejection after an emptied,
expired, or death closure never replaces the neutral notice with a red error.
The controller still calls `InventoryClientController.EnsureFullState` when the
late result reports `RequiresInventoryRefresh`, and it never refreshes a closed
view; a stale delta noticed before the closure no longer asks for a refresh.

`CorpsePresentationController` creates one presentation for every nearby
presence entry and updates it from server position, facing, and presentation key:

- A [player corpse](REALTIME_PROTOCOL.md#corpse-presence-facing) shows the
  dead character in the last pose of the selected fall with closed eyes, as
  [Eyelids](#eyelids) describes, turned by the
  presence's `YawDegrees`, so it lies where and as the body fell, in the body
  model, look, and headwear of the presence's `Appearance`, wearing the garments
  of the items still in the corpse. `PlayerCorpseBodies` in `WorldSceneContext`
  bakes a static mesh per body model, fall direction and dressed look from
  the remote player prefab playing the last frame. It lays loose garments
  once in an isolated cloth world before baking. Matching corpses share it, so a field of
  corpses costs no animation or skinning; the corpse has a box collider around it
  for the pointer. The hidden copy of the body takes the look from the shared
  `PlayerBodyMaterials` before it is baked, since the underwear is paint over the
  skin. A body is baked once the content of its look is loaded, and the corpse
  shows nothing until then; the baked body holds that content while it exists, as
  [Body Content](#body-content) describes. A corpse whose look changes, such as
  when someone loots its robe, swaps to the body of its new look once that is
  loaded, and a baked body that no corpse in view shows any more is destroyed. While a body that shows its character dead lies within
  1.5 m, the corpse stays hidden, so the dying body and its remains never show
  twice; it appears when the character respawns at the World spawn. While a
  player corpse is in view, the presentation collects the dead bodies of the
  players once a frame, `WorldSceneContext.CollectDeadBodies`, and checks each
  corpse against them, so the cost never multiplies corpses by players.
- A Mob corpse whose presentation key names a Mob archetype, such as
  `corpse.mob.feral_wolf`, shows an instance of that archetype's prefab, loaded
  through the actor presentations, lying in the last pose of its `Death` clip at
  the presence's position, turned by its `YawDegrees`, with a box collider around
  the lying model that each prefab bakes once. The worker sends the corpse before
  the dying Mob leaves, so while a Mob of that archetype still falls dead within
  1.5 m the model stays hidden; once the Mob's view is gone, the corpse plays on
  the rest of its fall, as [Creature Animation](#creature-animation) describes,
  so the fall never jumps or shows twice. A corpse whose presentation registry or
  prefab is still loading is a capsule until both have loaded.
- Every other corpse, such as one with presentation key `corpse.mob`, is a
  generic capsule with a shared renderer property block on the runtime primitive
  material, which never creates per-frame materials.

Loot in a corpse's world menu, also its left-click option, walks the player into
range and opens it through the shared [World Menu](#world-menu). No authored
scene or prefab object is required for the corpse presentation.

An open snapshot opens the storage window on the corpse, beside the Inventory
window, and closing the window closes the corpse. It renders all three sections
and reuses `InventoryDragPayload` for corpse sources:

- Dropping a full stack, or a part from a `Shift` drag or a `Ctrl`+click carry,
  into Permanent inventory or the equipped Bag submits a typed corpse intent,
  and dropping a
  carried item into a compatible corpse slot submits a deposit.
- Dropping a corpse item onto another corpse slot submits an authoritative
  internal move, split, merge, or complete swap.
- Dropping a corpse Bag onto the occupied player Bag slot submits one atomic
  aggregate swap, and onto an empty Bag slot a `LootToEquipment` that takes the
  Bag with its contents. An empty corpse Bag drops into an empty carried slot
  like any item.
- Dropping any other whole corpse item onto a player equipment slot submits
  `LootToEquipment` with the item now in that slot as its target:
  `CorpseTargetAdvisor.CanLootIntoEquipment` shows green for an empty compatible
  slot, a top-up of an equipped stack of the same definition, or a swap whose
  equipped item fits the corpse slot the loot leaves, and red for a partial stack
  or a blocked slot.
- The `Loot All` button below the sections submits `LootAll`, and a right-click
  on a slot runs its `InventoryQuickMoves` move; only the left button drags.

Equipment destinations show the catalog display name, and local feedback rejects
obvious type mismatches. `CorpseTargetAdvisor` in `Mmorpg.Client.Items` holds the
corpse target rules next to `InventoryTargetAdvisor`. Green and red target
feedback remains advisory, while GameService owns all final slot, equipment,
policy, revision, weight, capacity, and hard-cap validation.

### Development Item Tools

`MMORPG > Tools > Inventory Item Grants`, `InventoryItemGrantWindow` in
`Editor/DevelopmentTools`, is an Editor-only local development window. It
discovers initialized characters, their balances, and active definitions through
a short-lived GameService command, then invokes individual grants, deterministic
test packages from `content/development/item-packages.json`, currency grants,
and corpse creation through the authoritative GameService services. The Editor
owns only process orchestration and presentation. It does not connect to
PostgreSQL, reproduce catalog rules, mutate runtime client state, or add a
gameplay endpoint. The commands and their guards are in
[Development Item Commands](SERVICE_FEATURES.md#development-item-commands), and
how to use the window for testing is in
[Inventory Item Grants Window](MANUAL_TESTING.md#inventory-item-grants-window).

`DevelopmentItemToolCliProcess` runs every command in two steps. It first builds
GameService incrementally in Release through MSBuild, with `-t:Build`, since
`-getProperty` alone only evaluates the project, and MSBuild stays the only
authority on whether the output is current. It then runs exactly the assembly
path that build reports in one `dotnet` process. A failed or timed out build runs
nothing, so the window never uses an older build against a newer database.
`DevelopmentToolProcess` owns each external process: it captures output, and a
timeout, a closed window, or a script reload ends the process together with every
descendant. Windows uses `taskkill /T`; macOS and Linux stop every descendant that
`ps` reports and then kill them, so no process in the tree can start another
child meanwhile. When GameService stops without a response, the window shows the
unhandled exception message first and logs the complete output to the Unity
Console.

The commands work only in the Development environment against a loopback,
non-production-like PostgreSQL database, and every target character must be
offline. This guard is required because the Editor command mutates durable state
directly and has no active SimulationWorker result path that can advance the
joined session's carry tuple and item revision; safe online grants would need a
future service-authenticated development intent routed through the owning
SimulationWorker. Individual grants can extend an existing character, while
packages require an empty character so their exact test state is reproducible.
Backend validation remains authoritative for stack limits, destination
eligibility, weight, the hard cap, revisions, policies, and container slots. The
response is machine-readable and refreshes the Editor view after a successful
mutation.

The window can create a durable corpse for an offline source character at a
selected Shard position: an empty source first receives the corpse seed package,
then the normal system-death adapter performs the death partition. The Editor
does not manufacture corpse rows, custody, revisions, or snapshots, and
SimulationWorker restores the committed corpse through its normal runtime
registration path. Its Give Currency section shows the selected character's
balance, an `Amount` field, and a `Give Currency` button, enabled only for an
offline character, a positive amount, and while no other command runs; it
credits the character through the GameService wallet with a `development` ledger
row instead of direct SQL.

## Player Bodies

The LocalPlayer and RemotePlayer prefabs show one of the human base bodies, the
body models that `Assets/Content/Player/PlayerBodyModels.asset` lists:
`Human_Male`, the default, with `Assets/Prefabs/Player/HumanMaleBody.prefab`, and
`Human_Female` with `HumanFemaleBody.prefab`, each a Prefab Variant of its
exported model with its own look catalog; see [Prefabs](ART_PIPELINE.md#prefabs).
The player prefabs hold no body of their own: `PlayerBodySlot` on `PlayerVisual`
references the models and puts in an instance of the chosen model's body as
`PlayerVisual/Body` when `WorldSceneContext` spawns the player, before the body
is combined and given its look and tint, so a player instantiates only the body
it shows. Showing another model replaces the body: the old one leaves the player
at once, is hidden, and is destroyed, and `LocalPlayerController.Body` and
`RemotePlayerView.Body` look the body up again once the one they found left the
player. `WorldSceneContext` refuses to start when either player prefab has no
slot with a default model.

Every player shows the body model the server stores with its character, chosen
at character creation; see [Character Looks](#character-looks). A model the client
does not know shows the default. The body has no collider; the movement capsule,
the remote pointer trigger, and the health bar height do not depend on it.

### Locomotion

The body's Animator uses its Humanoid avatar,
`Assets/Art/Animation/HumanLocomotion.controller`, no root motion, and
`Cull Update Transforms`, so a body off screen skips its pose. No prefab stores
the culling mode: the Animator that the model importer gives each body model
has it, and the body variants keep it; `PlayerBodyAssetTests` reads it on every
body a player shows. Every clip it plays
comes from `Assets/Art/Models/Animations/Human_Actions.fbx`, the
[animation library](ART_PIPELINE.md#animation-libraries) of the human bodies, as
Humanoid motion that fits every body; the body's own model has no clips. The base
layer moves between `Idle` and `Locomotion`, a 1D blend tree on `Speed` with
`Walk` at 1.4 m/s and `Jog` at 5.0 m/s, the speeds the clips were authored for,
played at the rate `LocomotionRate`. The bool `Moving` switches between them with
short fixed crossfades. The two speeds must match the gait model in
`tools/art/blender/human_base/animate.py`, which `PlayerBodyAssetTests` checks.

`CharacterLocomotionAnimator` drives these parameters from how far its body moved
over the ground in the frame, so the local player, remote players, and anything
else that moves a body animate the same way without knowing about each other. It
runs after every character moved and before the Animator evaluates
(`PresentationExecutionOrder.Locomotion`), smooths the speed over 0.08 s, and
ignores a jump faster than 20 m/s, such as a teleport or a correction.
`HumanLocomotion` turns the speed into the parameters: below the walk speed, as
when a character is encumbered, the walk plays slower, down to 0.3 of its rate;
between walk and jog the rate makes the blended stride match the speed, from the
lengths of both cycles; and above the jog speed the jog plays faster.

The controller stays with its body for that body's lifetime. The driver
reads it with the clip lengths and layer indices in `Awake`. Below the
movement threshold, blend and playback rate are constant. The driver
writes them once on entering Idle or enabling the body and again on every
moving frame. Attacks, grips and tool use still update while standing.
A live body uses the controller's default life flags after a rebind. A
dead body reapplies both flags and its death pose. The client looks up
a remote body for death presentation only when it has combat state.

While `Dead` is true, mutually exclusive Any State transitions crossfade in
0.15 s to `DeathForward` if `FallsForward` is set or `Death` otherwise.
Each holds its last frame. `CombatDeathPresentation` in `Mmorpg.Client.Combat`,
which the bootstrap creates in every World scene, tells every player body in
view its life state and fall direction each frame. It reads the local player
from `OwnerCombatState` and every other
player from its `CombatantState`. A player without combat state, such as a
development bot, is never shown dead. `CharacterLocomotionAnimator.ShowLifeState`
turns the life state into the Animator: a body whose character dies in view
falls, a body that first shows its character already dead, such as a player who
died before coming into view or a client that joins while dead, lies in the end
pose at once, and a body whose character lives again stands in `Idle` at once,
because the respawn teleports it to the World spawn. While dead, an Animator that
starts over, after `Rebind` or when it is enabled again, goes back to the end
pose. The eyes close and open with the life state, as [Eyelids](#eyelids)
describes.

### Combined Bodies

A body is made of skinned parts, one per equipment zone plus the eyes, teeth, and
tongue. Drawn as parts, a crowd pays for every part of every body: 200 bodies
cost about 20 ms of main thread time per frame in the Editor. When
`WorldSceneContext` puts the body on a spawned player, a few players a frame as
[Crowd Performance](#crowd-performance) describes,
`PlayerBodyAppearance.CombineParts` draws the visible parts as one skinned
renderer, `CombinedBody`, with one submesh per material, and hides the parts.
`PlayerBodyMeshes`, owned by `WorldSceneContext`, builds the combined mesh once
per model and set of visible parts and shares it between every body that has
them; each body binds it to its own bones. 200 combined bodies cost about 6 ms,
with skinning down from 4.3 to 0.3 ms and culling from 3.4 to 0.35 ms.

A build has three steps. `Gather` reads on the main thread what the build needs
of its renderers, models, transforms, the catalog, and the loaded content of its
garments and attachments: the bones and their bind
poses, the material slots, and the matrices, with the data of every source
mesh, a body part's, a garment's, or an attachment's, which a set reads once and
then shares. `Compute` joins the vertices, weights, and triangles, touches no
Unity object, and runs on any thread, in buffers that the next build uses
again. `Apply` makes the mesh on the main thread. `PlayerBodyMeshes.For` and
`Acquire` build at once, as the Wardrobe, the tests, and a body that shows its
first look while the World loads do. In play a body that needs a combination
that no body has shown asks for it with `Want`, and `Update`, which the context
calls every frame, runs `Compute` of up to three builds at a time on worker
threads and makes their meshes when they are done; the body waits meanwhile, as
[Crowd Performance](#crowd-performance) describes, and is shown only complete.
Both ways make the same mesh to the bit, and the old single-step build made it
too; `PlayerBodyMeshesTests` compares a worker thread's build with the main
thread's for a body with hair under a hood, a jerkin, a sword, and a bow.

Every body, the [Character Preview](#character-preview)'s copy, and the hidden
body a corpse is baked from count as users of the mesh they show, which a body
lets go of when it shows another or is destroyed (`ReleaseShared`). A mesh
without users stays `PlayerBodyMeshes.GraceSeconds`, 4 s, so a player who
changes back and forth, or a crowd that leaves and comes back within seconds,
builds nothing again, and at most `UnusedCap`, 24, such meshes stay, the oldest
going first, so a crowd that leaves frees its meshes at once; a mesh that a
waiting body still asks for stays. A build that nobody asks for any more within
`WantedFrames`, 30 frames, is not started, and a body that waited for it asks
again. The grace time covers the measured cases: a crowd that leaves goes in one
or two frames, and the crowd measurement reads the memory 5 s after the last
body left. The context's meshes keep no copy of their data once uploaded
(`Mesh.UploadMeshData(true)`), since nothing reads them back: a combined mesh of
8901 vertices and 9 submeshes, the man in a shirt, trousers, boots, and hair,
keeps 852 KB of vertex and index data on the CPU while it is readable, the same
again on the GPU, and only the GPU's once it is not. The Editor keeps the
CPU copy of every mesh, so only a player shows the saving. A corpse bake reads
its combined mesh back with `SkinnedMeshRenderer.BakeMesh`, so the context gives
`PlayerCorpseBodies` a readable set of its own, whose meshes go by the same
rules. The source meshes' data and the buffers of the builds go a grace time
after the last build; the context destroys what is left with the scene. The
crowd measurement reads the meshes of both sets and the material copies as
`BodyMeshCount` and `BodyMaterialCount`.

When the outfit changes, `CombinedBody` takes the new mesh while it is turned
off: Unity 6000.6 stopped drawing an enabled skinned renderer whose mesh changes to
one of another size, with the error `does not match the expected mesh data size
and vertex stride`. A test renders every body after each change of its outfit; it
needs a graphics device, so it is in the `Graphics` category, see
[Test Architecture](#test-architecture).

The Debug menu's body tint setting is `PlayerBodyTintSetting`, which
`ClientBootstrap` owns, keeps in `PlayerPrefs` between sessions, and passes to the
menu and to `WorldSceneContext`. The context tints the local and every remote
body when the setting changes and every body that spawns. A tint multiplies the
skin materials of the body, which `PlayerBodyAppearance` lists, by a faint
version of the color, 35 percent of the way from white, and leaves the eyes,
teeth, and tongue alone. The colors are in `PlayerBodyColors`.

### Body Content

The appearance catalogs hold what the rules need as data, the names, slots,
layers, hides, covered and underlay faces, pull-ins, the hidden triangles of the
garments under each garment, cloth kinds, sockets, clip
names, grips, and paint crops, and name the content of a look by Addressables
address: a garment's `BodyPieceContent` per body with the template's model for
that body and the texture's material, an attachment's `BodyPieceContent` with its
model, the clips of a skinned one, and where each clip leaves the bones it turns
at its end, and the images of the options and paint
layers. The material's own image of a slot, the body models, their skin
materials, and their own images stay referenced by the player prefabs, since every
body draws with them. One garment is one load and one release: Addressables loads
the bundles of the assets a content asset references with it. How the entries and
bundles are made is in [Content Loading With Addressables](#content-loading-with-addressables).

`PlayerBodyContent`, which `WorldSceneContext` creates for its World visit beside
`PlayerBodyMeshes` and `PlayerBodyMaterials`, which take their content from it,
loads that content and keeps it while a look shows it:

- **Needs.** `PlayerBodyContent.NeedsOf` lists the content of a look of a
  catalog: the garments it draws, the attachments it holds, the paint layers it
  shows, its underwear included, and the options it names. Whoever waits for a
  look asks for its needs every frame (`Want`), which starts the loads it lacks
  and is true once every entry is ready; asking for an entry that loads starts no
  second load.
- **Users.** Every body that shows a look, the local and every remote body, the
  [Character Preview](#character-preview)'s copy, every lying corpse, and the
  warm-up's bodies count as users of every entry of their look (`AddUser`) until
  they show another or go (`Release`). An entry without users that nobody asked
  for within `WantedFrames`, 30 frames, goes after `GraceSeconds`, 4 s, the
  grace time of the meshes, so a player who changes back and forth or a crowd
  that comes back within seconds loads nothing again.
- **Ready.** `Update`, which the context calls every frame within the frame's
  [presentation budget](#crowd-performance), takes the loads that finished and
  prepares at least one loaded entry a frame: it measures a garment's loose cloth
  (`ClothChainSolver.PrepareReaches`), which every body that wears it shares while
  the content is loaded, and asks the warm-up whether the content's materials drew
  once; an entry is ready when both are done. Nothing waits for a load:
  `WaitForCompletion` is never called for body content.
- **Release order.** An entry that goes raises `Releasing` before its load is
  released: `PlayerBodyMeshes` drops every combined mesh that draws the content,
  and the source mesh data read of it, and `PlayerBodyMaterials` every copy of the
  content's material or image, so no mesh or material outlives the bundle it
  points into; one that a body still shows goes with that body. A combined mesh is
  keyed by the names and addresses of its garments and attachments, not by their
  objects, so a look builds under the same key after its content loads again. A
  load released while it runs is released once it is done and is never taken.
- **Failures.** An address without an entry, or a load that fails, logs one
  `[BODY CONTENT] <address> cannot be loaded` error per address and World visit,
  and the entry counts as ready without content: the body shows without that
  piece instead of never showing. `BodyContentValidationTests` makes a broken
  address a build defect.

A body is shown only once the content of its whole look is loaded, never in its
underwear and never half dressed:

- **Players coming into view** wait in `WaitingBodies` until the content of
  their look is loaded and then until its combination is built, the nearest
  first within the presentation budget, as
  [Crowd Performance](#crowd-performance) describes; until then the player has
  no body.
- **A look that changes**, by equipment, a tool in the hands, the hood, or the
  Admin menu, keeps the old look on the body until the new look's content is
  loaded and its combination built, for remote bodies, the local body, and the
  preview alike.
- **Entering a World** waits for the content of the local player's look, of the
  preview's, and of every model's default look, and then for the first view.
  `TryEnterWorld` spawns the local player at once and puts a camera after the
  player camera that draws black over the World (`WorldEntryCover`); the
  screen-space interface draws over it. Once the content is loaded, the warm-up
  prepares the bodies and draws them in that frame, still under the cover, and the
  local body and the preview show their looks, also when the character lies dead
  already. Then the cover stays, as [Crowd Performance](#crowd-performance)
  describes under The first view, until the content of the players in view is
  loaded and warm and the prefabs of the world actors in view are loaded, at most
  until `WorldSceneContext.FirstViewCapSeconds`, 1 s after the start of the entry,
  and goes. The log shows `[CLIENT] Entered the World ... ms after the scene
  started: the content of the local look was loaded after ... ms, and the first
  view with the ... players in view was ready.`, or that the first view showed at
  its cap with how many players still waited for their content and whether the
  world actors were ready. `IsWorldShown` says when. A look the server sends later
  is a look that changes.
- **A player corpse** waits for the content of its look before its lying body is
  baked and shows nothing until then, and a corpse whose look changed shows the
  old lying body until then; a lying body holds its content while it exists.
- The character creation chooser shows no body, and the Admin menu's Look tab
  asks the worker for a look, which the local body and the preview then show as
  any look that changes.

In the Editor's `Use Asset Database` play mode script every load takes the
simulated load delay of the Addressables settings, 0.1 s, so Play Mode shows the
waiting, which `WorldBodyContentPlayModeTests` holds. The Wardrobe and the
EditMode tests read content from the asset database at once through
`EditorBodyContent`, which only the Editor has.

### Looks

A body also shows a look: the options of its model's
[appearance layers](ART_PIPELINE.md#appearance-layers), such as another face or
eye color, its paint layers, and its garments. The body's `PlayerBodyAppearance`
references the model's `BodyAppearanceCatalog`, such as
`Assets/Art/Appearance/Human_Male_Appearance.asset`, which the art pipeline
writes: one slot per material with variants, such as `Eye` and `Face`, with its
options, the material's own image first, and the body's paint layers and
garments, whose content it names by address, as [Body Content](#body-content)
describes. A `BodyLook` is a value that names one option per slot, with a stable
key such as `Eye=Brown;Face=Clean`; a slot it does not name shows the material's
own image.

Showing a new model puts in the other body, combines it, gives it the tint and
the look, and offers its catalog. One look serves both models: an option, paint
layer, or garment that the shown body's catalog lacks, such as a face of the
other body or the bra on the man, is not shown and comes back with the body that
has it, while what both bodies have carries over.

A look also names the paint layers its body wears, such as `Tattoo`, which the
catalog lists for its body with their category, slot, material, image, its crop
of the body's paint UVs, layer, smoothness, and metallic. The body materials that
paint layers paint draw with the skin shader `Mmorpg/Character Skin`, URP Lit
with up to four paint layers; see [Paint Layers](ART_PIPELINE.md#paint-layers). A
look's paint layers on such a material go into its copy, from the lowest layer
up, and a material with another shader ignores them.
`BodyAppearanceCatalog.ShownPaints` applies the rules of
[The Look On The Skin](EQUIPMENT_VISUALS_DESIGN.md#the-look-on-the-skin) through
`AppearanceRules`: of each category and slot it takes the first the look names,
the first underwear of each slot when the look names none, and leaves out the
underwear of a slot whose drawn garment has `HidesUnderwear`.

The look and the tint draw with copies of the body's materials, another image in
`_BaseMap`, paint layers, a tinted `_BaseColor`, or any of them together, that
`PlayerBodyMaterials` in `WorldSceneContext` creates once per material, image,
paint layers, and tint and shares between every body that looks the same, so a
crowd stays in the SRP Batcher; a property block per body would keep every body
out of it. Every body and every lying corpse that shows a copy counts as its
user; a copy without users stays `PlayerBodyMeshes.GraceSeconds`, and at most
`PlayerBodyMaterials.UnusedCap`, 64, such copies stay, as the meshes do. Every
look draws its underwear, so even the default look draws the
body material with its paint, and a body draws as it should only once it has been
given its look; a body without a look shows the skin without the underwear. The
look is applied to the combined renderer, so bodies with other faces still share
one combined mesh, which keeps the parts' paint UVs, their second UV map, for the
skin shader.

### Putting A Character Together

A look also names the garments its body wears, such as `Garment=LeatherJerkin`
in its key. A garment is a [garment texture](ART_PIPELINE.md#garment-textures) on
its [template](ART_PIPELINE.md#garments), named after the texture. The catalog
lists every garment that fits the body with its template's name, the address of
its content, the template's model for that body and the texture's material, the
visual slot, layer, and the slots it
hides, the body faces it covers, the body face under each of its triangles, its
pull-in, and, per template of a lower layer that can be worn under it, the
triangles of that template's model for the body that it hides, from the
texture's own masks when it has transparent parts and from the template's
otherwise, and every body part with the face of the body's editable mesh that
each of its triangles comes from and the vertex each of its vertices is. Unity
imports a model's triangles in an order of its own, so these faces are found
again by position when the catalog is written in the Editor: every body exports
its editable mesh next to its model, and every template its own vertices and
faces; see [Unity Import Rules](ART_PIPELINE.md#unity-import-rules).

When the look's garments change, such as when equipment changes, and never per
frame, `PlayerBodyAppearance` puts the body together again in `PlayerBodyMeshes`,
following the layers of
[Equipment Visuals Design](EQUIPMENT_VISUALS_DESIGN.md#layers-of-a-character):

1. The garments of a slot that a worn garment of a higher layer hides are left
   out, such as trousers under a long robe, while leg armor over the robe
   stays, and so is the hair under headwear whose `Hair` is `hide`; the others are
   drawn from the lowest layer up.
2. A body triangle is left out when a drawn garment covers its face, and a
   garment triangle when a garment of a higher layer covers the body face under
   it or a drawn garment of a higher layer hides it, such as the trousers' waist
   under a shirt beyond the
   [hide margin](ART_PIPELINE.md#what-a-template-covers) inside its hem; taken
   off, the garment hides nothing again. The catalog holds each garment's hidden
   triangles in ascending order, so the build walks them alongside the model's
   triangles, one place per hiding garment in buffers it keeps, and allocates
   nothing for them, as a crowd's bodies arrive together. Loose parts, such as a
   robe's skirt, cover and hide nothing
   where they swing, and the cloak covers and hides nothing at all, so what lies
   under them stays drawn when they swing.
3. A pulled-in body vertex moves inward along its normal by its distance, the
   largest any drawn garment asks for.
4. The drawn garments' meshes join the body's in one mesh, with their bones bound
   by name to the body's skeleton, whose bind poses they share, each drawing with
   its texture's material instead of its template's, and the vertices no triangle
   uses are left out. Hair under headwear whose `Hair` is `compress`, such as the
   hood up or the helmet, takes its blend shape `UnderHeadwear` in full, its
   vertices, normals, and tangents, so it lies flat under the headwear at no cost
   per frame; under the hood down it stays as it is.

The combined mesh is shared by every body with the same parts, garments, garment
materials, and blend shapes taken, so every character with the same look shares
one mesh, as development bots do. A body wears one garment per visual slot, such
as one chest piece: of two of a slot that its look names, the first in the catalog
is worn, and trying one on in the Wardrobe takes off the other.

Garment materials draw with the garment shader `Mmorpg/Garment`, URP Lit with
three dye channels, cut at alpha 0.5 and drawn from both sides; see
[Unity Import Rules](ART_PIPELINE.md#unity-import-rules). In the Editor,
`MMORPG > Tools > Art Pipeline > Wardrobe` shows a body in chosen garments playing
its clips.

### Garments From Equipment

Items show their garments, as
[Equipment Visuals Design](EQUIPMENT_VISUALS_DESIGN.md#items) describes. The item
presentation catalog names the garments of every item and their dye colors, and
`EquipmentGarments.Dress` dresses a look in the garments of the items it wears:
it keeps the look's hair, the one garment of the `hair` slot that the look itself
names, takes off every other garment the look names, and puts on the garments of
the equipped items in their dye colors, one per visual slot, the garment of the
item in the equipment slot of the visual slot's name first, and the lowered
garments of a lowered item.

The local player wears its equipment as its inventory shows it, with its
predicted moves, so its body changes as soon as an item moves: `ClientBootstrap`
keeps a `PlayerEquipment` of the equipped items and the presentation catalog up
to date from the inventory state and passes it to `WorldSceneContext`, which
dresses the local player's look in it whenever either changes. Other players,
bots, and corpses wear the garments of the items the server sends for them; see
[Character Looks](#character-looks).

A look names the dye colors of a dyed garment in its key, such as
`Garment=WoolCloak@2B4364`, and the garment then draws with a copy of its
texture's material in those colors, from `PlayerBodyMaterials`, shared by every
body in the same colors. A garment in its natural colors, or without dye
channels, draws with the material itself, so only the colors and not the mesh
decide the copy.

### Character Preview

At CharacterSelect, `CharacterSelectionPreview` owns one stage, an asynchronous
load of `PlayerBodyModels`, and scene-local body content, mesh and material
caches. Its square 1024 x 1024 image leaves room for weapons when the character
turns. `AspectRatioFitter` fits the image beside either width of the Skiffer
panel. Dragging uses the same `CharacterPreviewDrag` as Equipment.

The selection comes from the signed-in account's character list. Creation
instead previews the choices in `CharacterCreationLook.ToRequest()` without
equipment. Both use `CharacterLooks` and `EquipmentGarments` to dress the
World model. Each change replaces the pending look. Only the latest can reach
the stage when its pieces and combined mesh are ready. A missing model, failed
load or older server without preview data leaves the figure hidden and the
form and shard entry usable.

Deploy GameService first. Its additive character data works with older
clients. The first release needs a new client for the preview code, response
fields and player model address. Later changes to saved choices or equipment
using visuals the client knows need only server data changes.

The Equipment window shows the local character in 3D. `CharacterPreview`, which
`WorldSceneContext` creates in `Initialize` below itself, is a stage at
`(0, -10000, 0)` with a pivot, a camera of its own, and three short-range point
lights. The camera looks level at the pivot from 4.4 m with a 28 degree field of
view and draws into a 320 x 640 ARGB32 render texture with 4x MSAA, cleared to
transparent. The player cameras end at 500 m and the stage camera at 12 m, so
neither sees the other; `CharacterPreviewTests` holds both limits. Without a
graphics device, as in the headless test run, the stage makes no texture, its
camera never draws, and the window shows no figure.

- `WorldSceneContext` shows a copy of the body model the local player shows on
  the pivot (`CharacterPreview.Show`), combined with the shared
  `PlayerBodyMeshes` and drawn with the shared `PlayerBodyMaterials`, each time
  it dresses the local body: at the spawn, when the equipment changes, and when
  the look or the model changes. The copy wears the same
  `EquipmentGarments.Dress` look but holds no gathering tool, and it waits while
  the local body lies dead, as the local body does, and while the content of its
  look loads and its combination is built, as every body does. Another model
  puts in another copy.
- `ClientBootstrap` passes the preview to `InventoryWindows`, whose Equipment
  window shows the texture in a `RawImage` over the pedestal, as tall as the slot
  columns, with an `AspectRatioFitter`. The camera is enabled only while the
  Equipment window is open (`CharacterPreview.Visible`). The copy's Animator
  culls completely, so it plays its idle only while the camera draws it, and the
  camera is a view of `ClothChainScheduler`, so the copy's cloth swings then.
  Otherwise the preview costs nothing.
- `CharacterPreviewDrag` on the picture turns the pivot by 1.2 degrees per
  pixel of a left drag (`CharacterPreview.Yaw`); the copy faces the camera at 0.

### Cloth Chains

The body's skeleton has the cloth chains of
[Cloth Chains](EQUIPMENT_VISUALS_DESIGN.md#cloth-chains), which `ClothChains`
lists: eight skirt chains on the hips, five cloak chains on the upper chest, and a
hood chain on the head. How the cloth hangs in its target pose, how the springs
swing it, how the body and the garments are measured, and what it costs are in
[Runtime Solver](EQUIPMENT_VISUALS_DESIGN.md#runtime-solver). The client builds it
from these parts:

- `ClothChainSolver`, on the body prefab, activates the chains of the kinds a
  worn garment hangs on, with a `ClothProfile` for its margin, slack, and
  springs: a robe the skirt chains and a cloak the cloak chains. A hood with a
  loose point would hang on the hood chain; the current hoods have none, so it
  stays unused. With no garment on a chain the solver does nothing. It measures
  the body from its own mesh in the bind pose, and each worn garment's model that
  `PlayerBodyAppearance` hands it, once, shares the measures per model, and
  describes them to a `ClothWorld`. A World measures every body model before it
  shows (`PrepareMeasures`), as [Crowd Performance](#crowd-performance)
  describes, and a garment with loose parts when its content loads
  (`PrepareReaches`), keeping the measure while the content stays, as
  [Body Content](#body-content) describes.
- `ClothChainScheduler` owns the one `ClothWorld` of every body in play and puts
  itself in play with the first solver. Once a frame after the camera moved
  (`PresentationExecutionOrder.Cloth`), it lays every body the camera sees within
  `ClothChainSolver.FarDistance` in its target pose and gives springs to the
  bodies largest on the screen, as many as `ClothChainScheduler.Budget` holds,
  keeping them against a slightly larger body so no body flickers between the
  levels. It looks through the player camera, which `WorldSceneContext` gives
  it with `UseMainView` when it spawns the local player and takes back with
  `ForgetMainView`, and through every enabled camera given to `AddView`, such
  as the [Character Preview](#character-preview)'s, and measures each body from
  the camera it looks largest in (`Measure`). Three Burst jobs do the work: one
  reads the bodies' bones, one lays each body with `ClothPose` and swings its
  springs with `ClothSprings`, and one turns the chain bones. Out of play, as in
  the Wardrobe and the tests, each body lays its own chains in a world of its
  own.
- `Mmorpg.Client.Cloth` holds the cloth math on plain data, without memory from
  frame to frame in the target pose, so the art pipeline's `cloth_core.py` lays
  the same cases; see [Cloth Parity](ART_PIPELINE.md#cloth-parity).
- A jump carries the cloth along: the solver finds one on its own, and the game
  says so with `ClothChainSolver.NotifyDiscontinuity`, the local player on a hard
  correction or a teleport, and `RemotePlayerView` and `MobView` whenever
  `RemoteMovementPresenter` presents a new start or restarts its clock.

### Eyelids

The bodies blink, and the dead lie with closed eyes. The `Humanoid` skeleton has
four eyelid bones outside the avatar that no clip keys, with the turns that
close the lids, as [Skeletons](ART_PIPELINE.md#skeletons) describes, and the
client turns them by code:

- **The lids of a body.** `EyelidRig` holds the lid bones and the closed turns
  of the skeleton's `eyelids` section, which `BodyEyelidsTests` compares with
  `art/Skeletons/Humanoid.json`. A turn about a lid bone's X axis in Blender is a
  turn about its local -X in Unity, where the export mirrors the axes.
  `PlayerBodyAppearance.CombineParts` finds the four lid bones by name after
  `Rebind` as a `BodyEyelids`, with the rotations they rest in, and
  `BodyEyelids.Show` turns all four by a share of their closed turns, from 0,
  open, to 1, closed. A body without lid bones has none. The Animator leaves the
  lids alone, also after `Rebind` and when it is enabled again, since no clip of
  the bodies' controller or of the animation library keys them, which
  `BodyEyelidsTests` holds, so a share holds until the next one. `BodyEyelidsTests` bakes both body models: open, the
  margins of the lids lie about 11 mm apart across the middle of each eye, and
  closed, at most 1.3 mm, where the test allows 1.5 mm.
- **One scheduler.** `EyelidScheduler` blinks the eyes of every enabled body in
  play from one place, as `ClothChainScheduler` lays the cloth: a body's
  `PlayerBodyAppearance` registers its lids when it is combined or enabled and
  takes them out when it is disabled or destroyed, and the scheduler puts itself
  in play with the first. Once a frame, after the camera moved
  (`PresentationExecutionOrder.Eyelids`), it steps an `EyelidSchedule`, which
  keeps the bodies in a binary heap by the time of their next blink, so a frame
  touches only the bodies whose blink is due or under way, and no body between
  its blinks. When a body's time comes, it blinks only while it lives, its
  combined renderer was drawn in the last frame, and a camera the cloth is laid
  for, the main view or an added view such as the
  [Character Preview](#character-preview)'s, is within
  `EyelidScheduler.MaxDistance`, 25 m, of its eyes; otherwise it only gets its
  next time. The scheduler makes no view test of its own: it asks
  `Renderer.isVisible`, which is true when any camera draws the renderer, a
  shadow pass or the Scene view included, so a body near the camera but behind
  it may blink unseen, which costs only that blink's work. Out of play, as in the
  Wardrobe and the EditMode tests, the lids stay open.
- **Timing.** A blink closes the lids in 0.08 s, keeps them closed for 0.03 s,
  and opens them in 0.14 s, each eased, a quarter second in all, and 15 percent
  of the blinks are double: a second blink follows 0.12 s after the first ends.
  The next blink comes 2 to 6 s after the last one ended, evenly spread, so about
  every 4 s, and a body that comes into play blinks first within 6 s, so a crowd
  does not blink together. The random numbers come from the scheduler's own
  `System.Random` and are of the presentation only. `EyelidSchedule` takes the
  clock and the random numbers from its caller, so `EyelidScheduleTests` plans
  with exact ones.
- **The dead.** `CharacterLocomotionAnimator.ShowLifeState` tells the scheduler
  a life change when it acts on one, so the living pay nothing for it per frame.
  A body that falls closes its eyes from where its lids are at the blink's
  closing speed and keeps them closed without work; a body that first shows its
  character dead, or that is combined or enabled while it lies dead, has them
  closed at once; and a body that stands up opens them at once and blinks as
  before. `PlayerCorpseBodies` closes the lids of the hidden body after it takes
  the end pose of its fall and before it is baked, so every player corpse lies
  with closed eyes.
- **Cost.** The scheduler allocates nothing per frame, since its lists keep
  room for every body it holds. `EyelidScheduleTests` steps 400 bodies with lid
  bones of their own at 60 frames a second and holds that no frame allocates,
  both when every body may blink, the worst case of a whole crowd near the
  camera, and when none may, as out of view or far; that with every body
  allowed, fewer than 80 blink at once and fewer than 90 are touched in a frame;
  and that with none allowed, a frame touches fewer than two bodies on average.
  Measured once in the Editor on these steps, every body allowed cost about
  16 microseconds a frame, with about 29 bodies blinking at a time and at most
  48, and none allowed about 1 microsecond, 1.7 bodies touched a frame. The
  profiler marker `EyelidScheduler.Step` shows the cost in play.

### Attachments, Tools, And Weapons

- **Attachments.** `EquipmentGarments.Dress` puts an item's
  [attachment](ART_PIPELINE.md#attachments), such as the Iron Sword, into the look
  when the item is in the slot of the attachment's socket, and through
  `EquipmentGarments.HeldIn` a main-hand weapon in `off_hand` as the catalog's
  entry of it for the off hand, `<Name>OffHand` (`BodyAppearanceCatalog.OffHandSuffix`),
  such as `IronSwordOffHand` for a second sword; without such an entry it shows
  none there. `BodyAppearanceCatalog.OffHandEntryOf` and `MainHandEntryOf` find
  one entry from the other. `PlayerBodyAppearance`
  takes the catalog's attachments that the look names, one per socket,
  `PlayerBodyMeshes` combines them rigidly on their socket bones into the body's
  one mesh, and the body turns on the animator layer `MainHandGrip` or
  `OffHandGrip` of each hand that holds one, which plays the clip `Grip` on that
  hand's fingers. An Animator that is enabled again takes the layer weights in the
  next `LateUpdate`. A corpse is baked with the attachments of the items still in
  its equipment.
- **Tools in use.** A tool, such as the Mining Pickaxe, is an attachment with a
  use clip, held only while its character uses it: `EquipmentGarments.Dress` holds
  the tool attachment of the item it is told is in use in place of the attachment
  on its socket, and, for a tool held with both hands, of the other hand's too, so
  a sword and a shield are put away. `PlayerBodyAppearance` tells
  `CharacterLocomotionAnimator` the tool's clip, which crossfades in 0.2 s into the
  base layer state of that name, `Mine` or `Chop`, while the body stands and
  lives, and back to `Idle`, or to `Locomotion` when the body moves, when it lets
  go of the tool or starts to move; its `UseWeight` is the share of the pose that
  comes from the tool's clip. A tool held with both hands closes the other hand
  too, and `PlayerBodyAppearance.LateUpdate` pins that hand on the tool after the
  Animator posed the body, by `UseWeight`: `OffHandToolGrip` puts the hand's
  socket on the tool's `OffHandGrip`, turned half around the main socket's
  forward axis, with analytic two-bone IK that keeps the elbow in the plane the
  clip bends it in, and turns the collar bone forward by up to 15 degrees where
  the haft lies beyond the arm's reach. The clips are keyed on the male body, so
  retargeting moves the female's other hand by up to about 8 cm, which the pin
  takes back. The Wardrobe plays `Mine` and `Chop` with the pin.
- **Weapons with clips.** The weapon of a body is the main hand's attachment that
  is no tool, such as the Oak Staff, or else one in the off hand with an attack
  clip, such as the Training Shortbow; it may name a hold clip, an attack clip
  with the seconds into it when it releases, and a launch point; see
  [Weapon Poses And Attack Clips](EQUIPMENT_VISUALS_DESIGN.md#weapon-poses-and-attack-clips).
  `PlayerBodyAppearance` tells `CharacterLocomotionAnimator` the hold clip of each
  hand, which plays in the state of its name on the layer `MainHandHold` or
  `OffHandHold`, masked to that arm, at full weight while the body lives and uses
  no tool; bodies without such a weapon never touch the layers. Its
  `OffHandWeapon` is a second weapon on `Socket_OffHand` beside it, one with an
  attack clip or the off-hand entry of a main-hand weapon, such as
  `IronSwordOffHand`; a shield is none, and neither is a bow, which is the weapon
  itself.
- **Attack clips.** `PlayerBodyAppearance.PlayAttack` plays the weapon's attack
  clip, or `OneHandStrike` for a melee weapon in one main hand without a clip of
  its own, once on the layer `Action`, masked to the root, the spine, head, legs,
  and arms without the fingers, so the clip's steps and the turn of its hips play
  too. It starts the clip as if `HumanLocomotion.AttackClipTime` seconds of it had
  passed, so the clip comes to its release when the attack releases: a negative
  time waits that long, and a late start never passes the release. The clip fades
  in over 0.06 s from where it starts to show and out over 0.15 s; `StopAttack`
  ends it with the fade or drops one that waits, and a body that dies ends it at
  once, or starts to move during it ends it with the fade. `ActionWeight` is its
  share of the pose, and `IsPlayingAttack` says whether it plays and how far in.
  With the attack's target, `Face` turns the body below its character toward the
  target while it stands and the clip plays and for `FacingHoldSeconds` (1.5 s)
  after, at `FacingDegreesPerSecond` (720 degrees per second), and back once it
  moves. `TryGetLaunchPoint` gives where the weapon's projectile leaves it now,
  the launch point on its socket bone.
- **Two-handed swings.** While the attack clip of a weapon whose attack takes
  both hands plays, such as `GreataxeSwing`, `PinOffHand` holds the other hand on
  its `offHandGrip` wherever the clip brings that hand within
  `OffHandToolGrip.NearMeters` (6 cm), fading out by `FarMeters` (18 cm), and
  closes that hand by the same weight. The correction uses the off hand's
  animated rotation as the target for `OffHandToolGrip.Place`. Only the grip
  position follows the main hand. Tools still use their fixed relative hand
  rotation.
- **The off hand's attack.** `PlayAttack` with `offHand` plays the clip of
  `OffHandWeapon`, or `OneHandStrike` for a melee one without a clip, with its
  release, mirrored, and returns false without such a weapon, so an attack of the
  off hand for a stale look plays nothing.
  `CharacterLocomotionAnimator.PlayAttack` takes `mirrored` and sets the bool
  `HumanLocomotion.MirrorActionParameter`, `MirrorAction`, as the clip starts to
  show, since a clip may wait to start while the one before still plays; an
  attack of the main hand sets it false. The controller mirrors only the states
  `SwordSlash` and `OneHandStrike` on `Action` by it, which the Humanoid rig
  turns into the same blow with the left hand; `ActionMirrored` says whether the
  clip plays mirrored.
- **Skinned attachments and the bow.** A skinned attachment, such as the bow,
  keeps its own bones, which the body copies below the socket from the model,
  binds the combined mesh to, and destroys when it lets go of it. For the bow,
  `BowRig` drives them in `LateUpdate` while `BowShot` plays before its release:
  the drawing arm reaches for the resting string and draws it along the arrow's
  line with the arm solver of `OffHandToolGrip.Place`, the nock follows the main
  hand's socket, the limbs bend toward the end pose of the bow's clip `Draw`,
  which the bow's content holds because a player samples no clip outside an
  Animator, by how
  far the string comes back toward its `drawLength`, each half of the string aims
  at the nock and stretches, and the main hand closes on the string; `Loose` lets
  the string spring back to brace. `TryGetNockedArrow` gives where an arrow lies
  on the string. The Wardrobe holds a weapon in its pose the same way and plays
  its attack clip with the motion `Cast`.

### Character Looks

The body model, the look, and the headwear of every character come from the
server, as [The Look On The Server](EQUIPMENT_VISUALS_DESIGN.md#the-look-on-the-server)
describes. `CharacterLooks` turns the choices the server sends into the
`BodyLook` a body shows, and back: `face` and `eyes` are options of the `Face` and
`Eye` slots, `underwear`, `scar`, and `tattoo` paint layers, and `hair` a garment
of the hair slot. The realtime client keeps the latest
`CharacterAppearance` of every spawned player and of the controlled one, from
`EntitySpawn` and `EntityAppearanceChanged`, with the tool of the newest
`EntityToolChanged`, and `IRealtimeLookChannel` reads it and sends `AppearanceIntent`; see
[Character Appearance](REALTIME_PROTOCOL.md#character-appearance).

- **The local player.** `ClientBootstrap` owns the `PlayerBodyLookSetting`, the
  body model, look, and headwear the server stores for the joined character, and
  `PlayerLookLink` keeps it in step: it stores the look the worker sends for the
  controlled player, forgets it when the session ends, sends the changes the
  Admin menu and the inventory ask for, and shows a refused change in the game
  messages. `WorldSceneContext` shows the model and dresses the look in the
  inventory's equipment, with its predicted moves, and the stored headwear, and
  holding the tool of the equipment slot `PlayerEquipment.UsedSlot` names, which
  `ClientBootstrap` sets from `GatheringClientState.UsedEquipmentSlot`: the Tool
  slot while the character gathers.
- **Other players.** `RemotePlayerView.ApplyAppearance` shows the sent body model
  and dresses the look in the garments and attachments of the sent visible
  equipment with the sent headwear, holding the sent `ToolInUse`, from the item
  presentation of `PlayerEquipment`. A new presentation,
  `PlayerEquipment.PresentationChanged`, such as the catalog that loaded after
  players came into view, dresses every player again; an item the local player
  equips or a tool it uses dresses only its own body.
- **A dying body keeps its clothes.** While a body shows its character dead,
  `WorldSceneContext` keeps every new look for it and shows the last one once the
  body lives again, since its items lie in its corpse already.
- **The Admin menu (F3)**, in its Look tab, shows the stored body model and look
  with a row per body model, slot, paint category and slot, and hair, with `none`
  for hair, a scar, or a tattoo, and asks the worker for the stepped look; only a
  GameService in the Development environment stores it, and the new look shows
  when the worker sends it back.
- **The inventory** shows `Lower <item>` or `Raise <item>` in its footer while the
  character wears an item whose presentation has lowered garments, such as the
  Wool Hood, and asks for the other headwear state.
- **Character Select** loads what creation offers from
  `GET /api/character-appearance` into `CharacterCreationLook`: one button per
  body model and one row per kind and slot of the chosen body that steps through
  its options, starting at the first option of a required kind and at `none` for
  a kind a character may go without; another body model starts from its own
  defaults. `Create Character` sends the chosen body model and look, and the list
  names each character's body model.

`CharacterLookTests` holds `content/characters/appearance.json` to both bodies'
catalogs and to `AppearanceRules`.

### Crowd Performance

A crowd of dressed players costs the client in six places, and each is kept
bounded:

- **Cloth.** Burst jobs on the worker threads lay every body in view in its target
  pose and swing the cloth of the largest on the screen with springs, as
  [Cloth Chains](#cloth-chains) describes; a body behind the camera or beyond 60 m
  costs nothing. The measured cost of the cloth is in
  [Runtime Solver](EQUIPMENT_VISUALS_DESIGN.md#runtime-solver).
- **The first body of a session costs what any other does.** The first body of
  a model, the first garment with loose cloth, and the first draw of every body
  material cost frames of their own once a session: the first instance of the
  model and its Animator, the combined mesh and the material copies of its default
  look, the cloth measures of the body and of every garment with loose parts and
  the cloth world, and the GPU pipeline states that the graphics driver makes the
  first time a material draws, skinned on the GPU, in a pass, and into targets of
  a format. `PlayerBodyWarmUp` does the work of the bodies before the World is
  shown: once the content of the entry is loaded, as [Body Content](#body-content)
  describes, it puts every body model of the player prefabs on a stage far below
  the World, at `(0, -11000, 0)`, combines it with its default look, measures its
  cloth and makes the cloth world, and draws it and the materials of the content
  loaded so far, such as the local player's garments; a camera that renders as the
  player camera does (`CameraRendering.CopyFrom`) draws them once in a corner of
  the screen before the player camera draws over it, and the stage rests hidden
  from the next frame on. It reads no garment or attachment of the catalogs. Their
  content brings its materials when it loads: a loaded garment's cloth is measured
  within the presentation budget, and the first garment or attachment of a shader
  variant that no body drew yet makes the stage draw that material once on a
  body's combined mesh before the content counts as ready, two frames later, so
  the first body that wears it draws no new variant. The context keeps the meshes
  of the default looks and the stage's bodies, which hold the content of the
  default looks, with the World, since every body that comes into view starts
  from one. `[CLIENT] Prepared 2 body models and 0 material variants for the World
  in ... ms.` reports the work, without the draw; the variants count the content
  loaded before the warm-up began. The stage draws in the frame in which the
  content of the entry loaded, under the entry cover, so the first picture of the
  World does not wait for it.
- **The first view belongs to the entry.** What the first picture of the World
  needs is made under the entry cover, and what comes later comes within the
  presentation budget. After the warm-up's draw, the cover stays while a player
  in view waits for the content of its look, which loads, has its cloth measured,
  and has its new material variants drawn once by the stage, while the stage still
  draws, and while a part that `AddEntryReadiness` gave the context is not ready:
  `ClientBootstrap` gives it the world actors' presentation, which is ready once
  its registry resolved and no prefab of an actor that waits for its view still
  loads. Under the cover every waiting player asks for the content of its look
  in the first frame it can, not a few a frame within the budget, since no
  picture waits for that frame, and the bodies and actor views go on within the
  presentation budget as at any time. In the Editor with 400 bots this made the
  first view ready about 150 ms after the local look loaded, where asking within
  the budget left about 390 players waiting at the cap. The cloth world grows
  under the cover for every player in view whose look may wear loose cloth, those
  that did not ask for their content yet included, and the World shows in a
  later frame than one in which it grew: growing writes every body in the world
  again and makes its transform arrays anew: in the Editor, growing to 64, 128,
  256, and 512 bodies took 15, 30, 55, and 105 ms (`ClothWorld.Grow`). At
  `WorldSceneContext.FirstViewCapSeconds`, 1 s after the start of the entry, the
  World shows anyway, and what was not ready comes into view as anything that
  comes later does. A World without other players or actors in view shows in the
  frame after the content of the local look loaded. The cloth world still grows
  when a crowd that comes later outgrows it. The players and actors in view are
  those whose spawns arrived: the worker sends a crowd's spawns a budget at a
  time, the nearest first, as
  [Interest Management](SERVICE_FEATURES.md#interest-management) describes, so
  the cover waits for the first batch only, and the rest of a crowd comes into
  view over the next refreshes, like anything that comes later.
- **Bodies come into view a few per frame.** Putting a body on a spawned player
  takes about 1.75 ms, since the cloth measures are shared per model, and several
  players often come into interest in one frame, so `WorldSceneContext` puts
  bodies on while the frame's `PresentationBudget` (3 ms) lasts, the nearest to
  the camera first and at least one. The budget also covers making the meshes of
  the builds that finished, starting builds, and finding which combination each
  waiting look needs. `WaitingBodies` measures every waiting player once a frame
  and takes them from a heap, so hundreds that wait are not scanned again for
  every body. A player whose body waits already moves, is picked by its trigger,
  and gets the newest look the server sent when its body goes on.
- **No frame builds a combined mesh.** A body whose combination of garments no
  body has shown waits for it: its build runs on a worker thread, as
  [Combined Bodies](#combined-bodies) describes, and the body goes on in a later
  frame once the mesh is made, nearest first; the build took about 10 ms in a
  frame before. A player whose new look needs a new combination keeps showing
  the old one until then, and so do the local player and the preview, so no body
  ever shows half its look. A new item catalog dresses every player again the
  same way, a few a frame.
- **Memory comes back when a crowd leaves.** The meshes and material copies that
  no body shows go after their grace time, as [Combined Bodies](#combined-bodies)
  describes, and so does the content of the looks that no body shows, with its
  bundles, as [Body Content](#body-content) describes.
- **One budget for what comes into view.** `PresentationBudget`, which
  `ClientBootstrap` makes for every World scene it composes, is the time a frame
  gives to putting things into view, 3 ms, and the players' bodies, the world
  actors' views, as
  [World Actor And Interaction Client](#world-actor-and-interaction-client)
  describes, and the nameplates and quest markers of what came into view share
  it. The bodies and the actors pace themselves: each puts at least one thing
  into view a frame and stops once the frame's budget is spent, so a join among a
  crowd and a hundred Mobs spends the one budget a frame, not one for each, and
  both come into view, the one that runs later in a frame at least one a frame.
  The nameplates and quest markers follow the actors that came into view and
  never wait, since a Mob in view must not show without its nameplate; the
  budget is charged with making them, and what a frame spends beyond its budget,
  at most one budget, the next frame has less of, so fewer views are made after
  a frame whose nameplates overran it. The nameplates move with the Mobs and the
  camera, so Unity batches their canvas again every frame they change, and that
  batching grows with the nameplates shown, not with those that came; it is no
  longer paid for a hundred new nameplates in one frame, and bounding it further
  would take a canvas of its own for each group of nameplates or nameplates
  drawn without uGUI.
- **Work per entity in view grows only with what changed.** A standing remote
  player or a settled Mob does no work per frame, as
  [Remote Players](#remote-players) and [Mob Movement](#mob-movement) describe.
  A world actor state applies only its own actor, and the actors and the
  combatants are kept in order as they change instead of sorted on every read.
  The local player's equipment dresses only its own body. The combat
  presentation walks the views without allocating and knows each Mob's creature,
  the water wakes visit only the bodies within 60 m of the camera and ask
  nothing for a body that stands, the player corpses collect the dead bodies
  once a frame, and the eyelids touch only the bodies whose blink is due or
  under way, as [Eyelids](#eyelids) describes.
- **Combined bodies and shared materials.** Every body draws as one combined
  renderer with shared meshes and materials, as
  [Combined Bodies](#combined-bodies) and [Looks](#looks) describe.
- **Remote players never load collision chunks**, like Mobs: a far spawn would
  load up to 25 chunks, about 1.7 ms, which the next owner snapshot unloads again.
- **The Debug menu** lays out nothing on a refresh and draws nothing while
  closed.

Hot paths allocate nothing: avoid `Mathf.Max` with three arguments, which
allocates an array, `List.Sort`, which in the Editor's runtime allocates a
comparison on every call also when it is given an `IComparer`, and a foreach
over an interface such as `IEnumerable<T>`, which boxes the enumerator. Code
that sorts every frame uses `StableListSort` in `Mmorpg.Client.Core`, which
keeps equal items in their order and merges through a buffer the caller keeps,
as the nameplates do. The collision refresh on every owner snapshot,
`UnityWorldCollisionStream.TryRefresh`, and the check before every predicted
tick, `TryEnsureLoaded`, keep their sets and anchors and allocate nothing
unless a chunk loads. The EditMode tests count allocations with
`ManagedAllocations`, from the profiler's `GC.Alloc` samples, because
`GC.GetAllocatedBytesForCurrentThread` reads 0 in the Editor.

The last measurement of a large crowd ran 400 ActiveSimulationBots on
`local-shard-1` (Development World 2), about 170 dressed players in interest, in
the Editor with the Debug panel open: about 83 FPS with the default camera and
79 FPS with the camera low over the crowd, frames of 12.1 ms on average, 16.5 ms
at p95, and 37 ms at most, and 54 to 70 KB of managed garbage per frame. Of that
frame, the Editor's own loop took about 3 ms, which a player build does not pay;
rendering about 4 ms of main thread, every body drawing about ten submeshes in
the camera and again in the shadow map, the shadows of the remote bodies about
1 ms of it; remote movement, animation, and skinning about 2.5 ms; the cloth 2 to
3 ms; and the Debug panel 1.4 ms. The GPU took under 1 ms. That measurement
predates the Burst cloth jobs and the current Debug menu, which both cost less.

The next lever is the garment texture arrays that
[Equipment Visuals Design](EQUIPMENT_VISUALS_DESIGN.md#putting-a-character-together-in-unity)
plans for fewer draw calls. A shadow rule for far bodies, a lower animation
rate for them, and the levels of detail that
[Budgets](EQUIPMENT_VISUALS_DESIGN.md#budgets) plans were measured and are not
built, as [Far Bodies, Tried And Measured](#far-bodies-tried-and-measured)
records.

`tools/Measure-ClientCrowd.ps1` measures the client in the stress arena, where
every player is in interest, in an IL2CPP test player that compiles like a
release build, as
[Measure The Client With A Crowd](LOCAL_DEVELOPMENT.md#measure-the-client-with-a-crowd)
describes. It makes four kinds of measurement, each with a table of its own in
`crowd-summary.md`:

- **Standing.** 250, 500, and 1,000 dressed bots by default, 60 seconds once the whole crowd
  is shown: the time until it was shown, the frame times, the owner snapshots
  per second, the starvation of the remote players, and the memory, allocated,
  reserved, and managed as Unity's profiler counts them, and the test player's
  private memory, the largest of the load samples. The baseline below is this
  table.
- **Arrival.** The frames from standing in the arena until the whole crowd is
  shown, in a recording of their own: how long it took, the longest frame, the
  frames over 33.3 and 16.7 ms, and the frame p50, p95, and p99. Entering the
  World is its load, not its arrival: the frame in which the World scene became
  active, and the frames after it in which the cover hides the World while the
  content of the entry loads. The recording starts with the first frame that
  began after the World showed, and the `World entry / activation frame` column
  of the arrival and Mob tables gives the time from the start of the activation
  frame until the World showed and that frame's own length. The activation
  frame holds the scene's activation, the `Start` of its components with the
  panels that the composition root builds, the local player's spawn with its
  body, and the views of the players already in view, without their bodies; the
  local player's look and the body warm-up come in the frame in which the
  content of the entry is loaded, the last of the entry. The test prints every
  frame of an arrival that took longer than 33.3 ms with the time at which it
  ended, so a hitch can be told from the entry and from the crowd, and below it
  what the profiler markers of the suspects took in that frame (`in it: ...`),
  from profiler recorders, which the test player, a development build, has: the
  parts of the player loop, loading, instantiation, garbage collection, logging,
  shader programs and pipeline states made on first use, texture uploads, waiting
  for the graphics thread, and the client's markers of bodies, content, the
  warm-up, the cloth world, and world actor views. A frame's time is read in the
  frame after it, so the recording starts two frames after the World showed, and
  its first frame is the first that began after the World showed; before
  2026-11-17 it was the frame in which the World showed.
  After the standing recording the bots stop, and once their bodies are gone
  and the client settled for 5 seconds the memory is read again, with the
  entries of the shared body caches, `PlayerBodyMeshes` and
  `PlayerBodyMaterials`, and the loaded garment and attachment entries of
  `PlayerBodyContent`, which `WorldSceneContext` counts for it (`BodyMeshCount`,
  `BodyMaterialCount`, the corpse bakes' readable meshes included,
  `BodyGarmentCount`, and `BodyAttachmentCount`) and nothing reads per frame; the
  memory table shows them as `Body meshes / materials` and `Body garments /
  attachments`. Then the same number of bots joins
  again, 20 a second, and their arrival, from the first bot the client knows,
  and the memory a third time are recorded. The three memory rows of a size
  show whether memory comes back when a crowd leaves and whether a second crowd
  costs more than the first. Each row uses the last available private
  memory sample at or before that moment, at most five seconds earlier.
- **Churn.** 200 bot slots of ActiveSimulationBots that come and go while the
  client stands, 60 seconds: the spawns and despawns of bots per second as the
  client saw them, the fewest and the most bots it knew, the frame p50, p95,
  and p99, the longest frame, the frames over 33.3 ms, and the starvation. The
  population's minimum is 120 of the 200, its target is drawn every 10 seconds
  between 120 and 200, and a bot stays 30 to 60 seconds and, after its clean
  logout, offline at least while its body stays, 22 seconds. ActiveSimulationBots
  logs a bot out only while more than the minimum are joined, so a minimum
  below the slots is what lets bots go at all, and the slots above the target
  replace the bots that wait out their bodies. A simulation of the
  coordinator's rules gives about 3 spawns and 3 despawns a second with 160 to
  200 players in view, the bodies of bots that left included. That is the aim:
  2 to 4 players a second, about 180 in a minute's recording, enough to see
  what a spawn and a despawn cost, from a crowd near the 200 of the standing
  table. The client measurements count no managed allocation per frame, so the
  churn reports none.
- **Mobs.** 100 and 200 walking Wary Frostwolves and no bots: a World variant from
  `tools/load/client-crowd-mobs.json` with a quarter of the Mobs in each corner
  of the arena, each quarter on a patrol around its corner, written with
  `StackStressGenerator world-variant`. Mobs have no collision, so the variant
  keeps the collision revision that the client checks at the join, and a Wary
  Frostwolf never attacks, so the player stands undisturbed. The arrival of the
  Mobs, from the first frame after the World showed as above, and
  60 seconds with all of them shown: the frame times, the frames over 33.3 ms,
  the starvation, and the memory.

The bots, the worker, and GameService run on the same machine as the client,
so a large crowd measures that machine as a whole: when the worker falls behind
its ticks or drops snapshots, which its log in the run's folder says, the
client sees fewer owner snapshots and starves its remote players for reasons
outside the client.

The standalone release benchmark uses the same local account setup and
`ClientMeasurements` frame recorder as the live tests. Only the local
benchmark defines `MMORPG_CROWD_BENCHMARK`. In that build, `ClientBootstrap`
passes the simulation client and the composed World context to the runner.
The runner enters the stress arena,
waits for the authoritative player and every dressed bot, and checks the
population once per second and at the end. The recording ends in failure
if the client disconnects, a check fails or the population shrinks.
The [release command](LOCAL_DEVELOPMENT.md#measure-the-client-with-a-crowd)
builds the executable once and restarts it for each population.

The [client benchmark tasks](BENCHMARK.md#client-tasks) start the same player
with the role `Crowd` in `MMORPG_BENCHMARK_ROLE`. The role moves the player
from the development DirectoryService to the loopback gateway of the disposable
stack. The runner also waits for the number of Mobs in `MMORPG_CROWD_MOBS`
and keeps the fewest that were shown.

#### Integrated Route

The [live stack runner](BENCHMARK.md#live-stack) sets a role only in a local
benchmark player. The player uses the isolated loopback gateway and the
worker's generated collision manifest and chunks. The packet probe
belongs to that player's realtime session. Resource nodes change
collision. The normal join revision, chunk checksum and coordinate checks
still apply. Only this test build reads the variant. The HUD records the
first projected damage number from the tracked fighter. The runner samples
after the frame renders and compares the authoritative inventory across
leave and rejoin. New probes or actions require rebuilding the benchmark
player. Scenario selection, server budgets and analysis stay in the tools.

#### Client Benchmark Replay

In the [route](LOCAL_DEVELOPMENT.md#measure-the-client-with-a-crowd),
`ClientBootstrap` passes the live World, actor presentation, inventory,
combat controller, target ring and HUD to the same driver in Editor tests
and in the local benchmark build. Both use a real character, inventory
transaction and combat target. The runner navigates through the south
gate, turns the orbit camera, leaves for Character Select, enters the World
again through a new join and approaches a passive wolf. A disconnect or missing crowd fails the
sequence. Normal player builds exclude the driver, capture and replay.
Changes to this instrumentation require rebuilding the local benchmark.
Server workloads, analysis and compatible World variants can change
independently of player distributions.

For the stationary combat window, the v1 binary file starts with the
trace and protocol versions, duration and packet count. Each record holds
a relative time, length and presentation payload. Initial player and
World actor presence, the owner's look and combat states have time -1.
The seed uses the newest movement sample and current look of each remote
player, the latest reliable state of each World actor and the newest
movement sample for a walking Mob. Capture starts after building the seed.
The timed stream
includes remote snapshots, actor lifecycle and appearance messages,
combat states including the owner's target, and combat events.
It excludes authentication, transport keys, input, chat and inventory.
Keep traces private because presence includes names and identifiers.
Capture copies each of these packets, so the `combat-live` window includes
that cost. Compare client changes with the replay windows.

After capture the driver stops the socket, clears presence and combat
state, replays the initial records and waits for the same player bodies
and Mob models. It dispatches the remaining records at their relative
times through the normal message table and scene presenters. Each pass
reads the file again, requires the target ring and combat effects, and
checks the final identities and the number of damage labels against live.
The observer stays in the same scene. This measures presentation without
live delivery, excludes login and server simulation, and does not promise
identical frame times or pixel output. Replay is local to the recorded
observation. It cannot issue new actions.

The inventory window covers the equipment transaction and 30 frames
after confirmation. The `route` window holds the frames of the live steps
from the inventory to the live encounter. It leaves out standing, the second
entry into the World, the last meters to the wolf, whose length varies, and
the replays. Its percentiles cannot be derived from the steps. Its duration spans the whole route, so use its frame count and mean
for the time played. Frame windows report nearest-rank p95 and p99,
counts over 50 ms, GC
collections, managed and allocated memory and graphics driver allocation.
The 1% and 0.1% lows use 1,000 divided by the mean milliseconds of the
slowest fraction, rounding the frame count up. Short windows may have
only one tail frame. Unity frame timing is enabled for the separate
benchmark build and the setting restored afterwards. CPU and GPU
distributions use new frame timing samples only. A zero count means
unavailable. The Windows monitor records player working set, private
memory and dedicated GPU memory when available in `load.csv`.
Editor checks render selected camera views. Only the standalone player
measures normal screen rendering. Keep scene load, arrival and return
times separate from steady play.

#### Unity 6.7 Crowd Comparison

On 2026-12-19 we rebuilt the last pre-upgrade client (`c7c07b97`,
6000.6.12f1) and the upgraded client (`931a1652`, 6000.7.1f1). The old
importer added trailing spaces to two Crab metadata files before the
successful run. Both used the same server and benchmark, a Core Ultra 7
270K Plus, RTX 5070, Windows IL2CPP Master, PC quality, 1920 by 1080,
VSync off and no frame cap. Each row is one 60-second recording with
every dressed bot visible. Both received 15 owner snapshots per second
with no gaps.

Other work continued on the machine. The 6.6 runs at 250 and 500 used
the usual load limits. For the other runs we passed
`-DisturbedProcessors 32 -DisturbedGpuPercent 100`. The last column shows
the measured averages for other processes. These are observations of
the whole local setup. A single run cannot isolate the engine's effect.

| Unity | Bots | Mean FPS | Frame p50 / p95 / p99 / max in ms | Frames over 16.67 / 33.33 ms | Remote starvation events | Other CPU cores / GPU |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 6.6 | 250 | 258.4 | 3.68 / 5.49 / 7.36 / 18.02 | 1 / 0 | 0 | 0.85 / 1.8% |
| 6.7 | 250 | 265.0 | 3.67 / 4.89 / 5.61 / 10.79 | 0 / 0 | 0 | 0.83 / 0.7% |
| 6.6 | 500 | 131.7 | 7.42 / 9.64 / 11.29 / 26.32 | 1 / 0 | 0 | 2.29 / 1.8% |
| 6.7 | 500 | 134.0 | 7.29 / 9.29 / 10.68 / 19.00 | 1 / 0 | 0 | 1.21 / 0.9% |
| 6.6 | 1,000 | 53.8 | 17.24 / 28.48 / 36.78 / 118.16 | 1,876 / 61 | 9 | 2.41 / 0.6% |
| 6.7 | 1,000 | 64.6 | 15.29 / 17.79 / 19.51 / 25.37 | 594 / 0 | 0 | 0.94 / 0.9% |

Each pair below shows 6.6 / 6.7 in MiB. Private memory is the highest
sample for the player process during recording. Unity reports allocation,
reservation and managed use when the full crowd first appears, just
before recording starts. The counters overlap.

| Bots | Peak private | Unity allocated | Unity reserved | Managed used |
| ---: | ---: | ---: | ---: | ---: |
| 250 | 2,463 / 2,524 | 1,014 / 1,023 | 1,059 / 1,318 | 41 / 42 |
| 500 | 3,115 / 3,130 | 1,376 / 1,390 | 1,577 / 1,579 | 51 / 52 |
| 1,000 | 4,010 / 4,294 | 1,890 / 1,912 | 2,099 / 2,111 | 71 / 70 |

Mean FPS rose by 2.6%, 1.8% and 20.0% respectively. At 1,000 bots the
6.7 run showed everyone after 8.94 s versus 12.83 s on 6.6. Frames over
the 60 FPS budget fell from 58.0% to 15.3%, so even 6.7 still exceeded
that budget at p95. The earlier 66.8 FPS result below illustrates how
much the baseline can move. Peak private memory rose by 284 MiB (7.1%)
at 1,000, while Unity allocation rose by 22 MiB and managed use stayed
near 70 MiB. The repeated departures below test for retention.

#### Phase 2 at 60 FPS

On 2026-12-19 we repeated the same standalone measurements with the
animation and presentation changes above. Each row compares the published
6.7 baseline with one new 60-second run. The two memory cycles follow
the timed recording. These changes require a new client because they run
in the presentation scripts. Server simulation, graphics settings and the
player update rate are unchanged.

| Bots | Mean FPS | Frame p95 (ms) | Frame p99 (ms) | Over 16.67 ms | Peak private (MiB) | Other CPU cores / GPU in phase 2 |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 250 | 265.0 to 249.7 | 4.89 to 5.47 | 5.61 to 6.51 | 0 to 0 | 2,524 to 2,506 | 1.14 / 1.2% |
| 500 | 134.0 to 145.8 | 9.29 to 8.41 | 10.68 to 9.39 | 1 to 0 | 3,130 to 3,075 | 0.80 / 0.9% |
| 1,000 | 64.6 to 71.0 | 17.79 to 16.22 | 19.51 to 17.63 | 594 to 135 | 4,294 to 4,299 | 0.83 / 0.6% |

All three runs kept the full population with no remote starvation or
frames over 33.33 ms. At 1,000, 135 of 4,261 frames (3.2%) missed the
60 FPS budget, down from 594 of 3,877 (15.3%). Median frame time was
13.92 ms and the longest frame was 31.13 ms. The crowd appeared in
8.36 s. The p95 met the budget, the p99 still missed it, and the 250
run was slower than the original. Load and outfits vary across runs.

A separate phase 1 build from `d6977ed4` reached 66.0 FPS and 17.69 ms
p95 at 1,000. After its timed run and return, an eight-second sample of
the Player loop put script Update at 4.58 ms per frame. With the
locomotion drivers disabled for diagnosis it fell to 2.71 ms. This
estimates how much time the original drivers used. Disabling skinned
motion vectors alone gave 57.0 FPS and 29.93 ms p95 without a clear
memory benefit. With the CPU changes as well, it gave 71.5 FPS and
15.89 ms p95, two frames over 33.33 ms and three starvation events.
Phase 2 keeps the original graphics settings.

##### What stays after 1,000 players leave

The phase 2 client stayed in the same World for both cycles. Memory
values are MiB. Dedicated GPU memory comes from the Windows GPU Process
Memory counter sampled separately about every two seconds for this run.
These counters overlap and must not be added.

| Moment | Private | Unity allocated / reserved / managed | Dedicated GPU | Meshes / materials | Garments / attachments |
| --- | ---: | ---: | ---: | ---: | ---: |
| End of recording | 4,180 | 1,945 / 2,111 / 70 | 1,576 | 542 / 18 | 22 / 5 |
| Gone 1 | 2,118 | 967 / 2,623 / 70 | 489 | 2 / 2 | 0 / 0 |
| Back 1 | 4,461 | 1,935 / 2,625 / 66 | 1,576 | 504 / 18 | 22 / 5 |
| Gone 2 | 2,125 | 983 / 2,625 / 66 | 489 | 2 / 2 | 0 / 0 |
| Back 2 | 4,128 | 1,989 / 2,625 / 66 | 1,576 | 505 / 18 | 22 / 5 |

The first departure freed 978 MiB of Unity allocations and about
1,087 MiB of dedicated GPU memory. Unity retained an extra 512 MiB of
reservation even as allocations fell. Private memory differed by 7 MiB
between empty samples. The second return used less private memory than
the first. Two cycles show no accumulating crowd cache and cannot rule
out a slower leak.

To investigate the original 284 MiB difference, we repeated the 6.6 and
phase 1 runs at 1,000. Peak private memory was 4,063 and 4,391 MiB.
At the end of recording it was 4,011 and 4,226 MiB. Unity allocations
were 1,881 and 1,951 MiB with 515 and 531 combined meshes, dedicated GPU
memory 1,512 and 1,575 MiB, and managed use 68 and 75 MiB. Graphics
buffers and varying mesh combinations contribute to the footprint.
The counters do not attribute the full difference to a specific allocator.
In the first probes graphics memory fell about five seconds after the
crowd disappeared. The standalone check now waits ten seconds before
sampling an empty arena to avoid measuring during that release.

#### Unity 6.7 Diagnostics

The [World profile](MANUAL_TESTING.md#play-mode-checkpoints) samples a
separate, idle Editor session in Development World 2. On 2026-12-19 the
main thread's `WaitForJobGroupID` marker averaged 0.236 ms per frame across 119
analyzed frames from a 120-frame recording. This includes jobs
run inside the marker, so the value cannot be read as idle time. The
`LocalPlayerCamera` graph contained 21 passes, 0 culled, 15 unmerged and
33 resources. It included Occluded Silhouette, Nearest Water, Reflected
Waterfalls, Water Surfaces and Copy Water Scene Color. A pass in the
graph does not establish a GPU bottleneck.

A default Project Auditor scan with `com.unity.project-auditor-rules`
3.2.0 in a disposable 6.7 checkout reported 21 Major findings, all in
`Assets/TextMesh Pro/Shaders` (18 built-in pipeline includes, two surface
shaders and one fixed-function shader). Under `Assets/Scripts`, three
upgrade findings concern identity. `PlayerBodyMeshes.PartsKeyOf` uses
two entity ID conversions in a local mesh cache key.
`BodyShadowScheduler.SameRenderer` pairs reference equality with
`RuntimeHelpers.GetHashCode` so destroyed renderers remain findable.
Neither system persists these values. The 91 CoreCLR migration findings
in that folder concerned lifecycle APIs. These are static findings.
The release player uses IL2CPP. The rules package stays out of the game.

The [build comparison](LOCAL_DEVELOPMENT.md#build-the-client) used a fresh
project library for each row. Unity also reused cached shader results.

| Build | Compiled variants | Local hits | Compiler CPU seconds | Player build | Total |
| --- | ---: | ---: | ---: | ---: | ---: |
| 6.6.12f1 | 3,067 | 1,889 | 1,274 | 11m 04s | 13m 35s |
| 6.7.1f1 | 5,105 | 317 | 1,756 | 13m 47s | 15m 57s |
| 6.7.1f1 Fast Build | 3,844 | 232 | 559 | 14m 16s | 16m 40s |

Fast Build compiled 24.7% fewer variants and used 68.2% less compiler
CPU time than standard 6.7. The two builds overlapped and other work
ran on the machine. Their elapsed times do not establish a speedup or
a slowdown. Fast Build remains off. The crowd results use the regular
shaders and do not test dynamic branching on the GPU.

#### Earlier Crowd Measurements

On 2026-12-18 the standalone Windows release (`af0c8b98`, local build,
IL2CPP OptimizeSpeed, C++ Master, development off) ran once per tier on
a Core Ultra 7 270K Plus and RTX 5070 at 1920 by 1080, PC quality, VSync
off, uncapped. The build checkout had two Unity-rewritten importer metadata
files. Each 60-second run kept the requested population, 15 owner snapshots
per second, zero missing owner snapshots and zero remote starvation events.
These are frame measurements. The separate
[playing scale](STACK_STRESS_TESTING.md#playing-scale) checks gameplay quality.

| Dressed bots | Mean FPS | Frame p50 / p95 / p99 / max in ms | Frames over 33.3 ms | Player private MB |
| ---: | ---: | ---: | ---: | ---: |
| 250 | 263.6 | 3.60 / 5.14 / 7.03 / 13.55 | 0 | 2,519 |
| 500 | 119.0 | 8.03 / 11.57 / 14.54 / 59.89 | 2 | 3,289 |
| 1,000 | 66.8 | 14.72 / 17.37 / 19.33 / 27.31 | 0 | 4,166 |

At 1,000 the median meets a 16.67 ms frame budget for 60 FPS and p95
exceeds it. The two hitches at 500 warrant checking on repeated runs. The
standalone player starts its arrival timer when the World scene finishes
loading. The test player below measures arrival from the first uncovered
frame and includes the Editor connection, so compare like builds.

The 2026-12-18 comparison in Unity's test player used 1920 by 1080, PC
quality, no VSync or frame cap, a Core Ultra 7 270K Plus and RTX 5070.
The player used Release code and Master IL2CPP with the development flag
required by Unity's test runner. At 1,000 bots the earlier code included
the arena capacity and water startup fixes needed to run it. Each row is
one accepted 60-second run with 15 owner snapshots per second and no loss.

| Test player | All shown after | Frame p50 / p95 / p99 / max in ms | Frames over 33.3 ms | Remote players starved |
| --- | ---: | ---: | ---: | ---: |
| 1,000 before | 10.92 s | 14.29 / 17.01 / 18.97 / 22.82 | 0 | 1.36% |
| 250 after | 1.46 s | 4.00 / 5.27 / 6.38 / 52.47 | 1 | 0.00% |
| 500 after | 3.28 s | 7.19 / 8.76 / 10.31 / 20.42 | 0 | 0.00% |
| 1,000 after | 9.87 s | 15.18 / 18.43 / 20.80 / 56.92 | 3 | 0.00% |

At 1,000 the new scheduling removed the 8,096 observed starvation events.
The whole-frame p95 increased in this pair. Total machine use also rose
from 55 to 62 percent. The pair does not isolate a cause for the increase.
An independent Editor visual check kept all 1,000 bodies for a minute.

The earlier 2026-12-18 Editor check with the new active bot movement kept the full
population visible for all 60 seconds at each size, with 15 owner snapshots
per second and zero owner snapshot loss. Each size ran once in a 977 by 548
Game view on a Core Ultra 7 270K Plus and RTX 5070, PC quality, VSync off.
The 600 run included Game view captures. Editor timings and the release
player baseline below have different resolutions and runtime overhead.

| Bots shown throughout | All shown after | Frame p50 / p95 / p99 / max in ms | Frames over 33.3 ms | Remote players starved |
| ---: | ---: | ---: | ---: | ---: |
| 200 | 3.08 s | 6.34 / 7.30 / 8.16 / 16.72 | 0 | 0.00% |
| 400 | 6.38 s | 11.21 / 12.97 / 15.00 / 21.75 | 0 | 4.35% |
| 600 | 12.73 s | 16.65 / 20.53 / 24.45 / 35.35 | 2 | 2.44% |

The baseline, measured on 2026-11-21 with the rebuilt human bodies on an AMD
Ryzen 7 5800 with an NVIDIA GeForce RTX 3070 (Direct3D 12), at 1920 by 1080
with the quality level `PC`, no VSync, and no frame rate limit, with the body
content loaded on demand as [Body Content](#body-content) describes and the
first view prepared under the entry's cover. Before every run the script waited
until other programs left the machine alone, and it accepted no run that they
disturbed; other programs were open within the script's limits, more than on
2026-11-17, and with the bots, the worker, and GameService on the same machine
it was 43 to 90 percent busy.

Standing, 60 seconds per size:

| Bots in view | Whole crowd shown after | Frame p50 | p95 | p99 | Longest | Owner snapshots per s | Remote players starved | Allocated / reserved / managed memory | Player private memory |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- | --- | ---: |
| 100 | 1.2 s | 4.5 ms | 7.2 ms | 9.7 ms | 18.2 ms | 15.0 | never | 297 / 1065 / 35 MB | 1915 MB |
| 200 | 2.8 s | 9.0 ms | 12.3 ms | 14.1 ms | 276.2 ms | 15.0 | 2.65 % of the time, 0.69 s at the longest | 409 / 1066 / 39 MB | 2221 MB |
| 400 | 10.1 s | 16.8 ms | 20.4 ms | 23.4 ms | 34.0 ms | 15.0 | 1.44 % of the time, 0.49 s at the longest | 615 / 1580 / 46 MB | 2783 MB |

Arrival, from the first frame after the World showed until the whole crowd is
shown, the first time and when the same number of bots comes back:

| Bots | Arrival | World entry / activation frame | Shown after | Longest frame | Frames over 33.3 ms | Frames over 16.7 ms | Frame p50 / p95 / p99 |
| ---: | --- | ---: | ---: | ---: | ---: | ---: | --- |
| 100 | first | 534.6 / 245.7 ms | 1.2 s | 13.7 ms | 0 | 0 | 8.0 / 11.5 / 13.5 ms |
| 100 | return | - | 4.8 s | 16.9 ms | 0 | 1 | 3.9 / 8.0 / 10.0 ms |
| 200 | first | 562.5 / 291.7 ms | 2.8 s | 18.5 ms | 0 | 4 | 9.8 / 14.1 / 16.7 ms |
| 200 | return | - | 9.9 s | 20.3 ms | 0 | 16 | 6.8 / 13.0 / 17.0 ms |
| 400 | first | 818.8 / 416.8 ms | 10.1 s | 36.4 ms | 3 | 269 | 16.0 / 24.8 / 30.3 ms |
| 400 | return | - | 20.0 s | 44.5 ms | 3 | 296 | 9.9 / 22.6 / 28.5 ms |

Memory with the crowd, once it left, and with it back:

| Bots | Moment | Allocated / reserved / managed memory | Player private memory | Body meshes / materials | Body garments / attachments |
| ---: | --- | --- | ---: | --- | --- |
| 100 | with the crowd | 297 / 1065 / 35 MB | 1906 MB | 90 / 18 | 22 / 5 |
| 100 | crowd gone | 162 / 1065 / 37 MB | 1785 MB | 2 / 2 | 0 / 0 |
| 100 | crowd back | 302 / 1065 / 32 MB | 1903 MB | 94 / 18 | 22 / 5 |
| 200 | with the crowd | 409 / 1066 / 39 MB | 2217 MB | 158 / 18 | 22 / 5 |
| 200 | crowd gone | 168 / 1066 / 39 MB | 1928 MB | 2 / 2 | 0 / 0 |
| 200 | crowd back | 412 / 1066 / 32 MB | 2218 MB | 160 / 18 | 22 / 5 |
| 400 | with the crowd | 615 / 1580 / 46 MB | 2764 MB | 282 / 18 | 22 / 5 |
| 400 | crowd gone | 181 / 1580 / 47 MB | 1968 MB | 2 / 2 | 0 / 0 |
| 400 | crowd back | 617 / 1580 / 46 MB | 2407 MB | 276 / 18 | 22 / 5 |

Churn, 200 bot slots that come and go, 60 seconds:

| Bots known | Spawns per s | Despawns per s | Frame p50 / p95 / p99 | Longest frame | Frames over 33.3 ms | Remote players starved |
| --- | ---: | ---: | --- | ---: | ---: | --- |
| 184 to 198 | 3.0 | 3.0 | 8.5 / 11.9 / 14.3 ms | 29.7 ms | 0 | never |

Walking Mobs and no bots, 60 seconds per size:

| Mobs | World entry / activation frame | Shown after | Arrival, longest frame | Frame p50 / p95 / p99 | Longest | Frames over 33.3 ms | Allocated / reserved / managed memory | Player private memory |
| ---: | ---: | ---: | ---: | --- | ---: | ---: | --- | ---: |
| 100 | 377.4 / 213.7 ms | 0.1 s | 12.5 ms | 3.2 / 5.0 / 6.1 ms | 17.7 ms | 0 | 167 / 550 / 20 MB | 1307 MB |
| 200 | 414.8 / 251.6 ms | 0.2 s | 14.0 ms | 5.2 / 7.4 / 9.5 ms | 26.9 ms | 0 | 181 / 553 / 17 MB | 1426 MB |

What the baseline says:

- **The built client holds 60 frames per second at the 95th percentile with
  200 dressed bodies in view, and not with 400**: with 200 the frame takes
  9.0 ms at the median and 12.3 ms at the 95th percentile, and with 400 it
  takes 16.8 and 20.4 ms, over the 16.7 ms of 60 frames per second. The
  standing frame grows by about 4 ms per 100 bodies. The standing minute of
  the 200 run had 2 frames over 33.3 ms, one of them 276.2 ms; it was seen in
  this one run only, and what it held is not known.
- **Entering the World takes 377 to 819 ms** from the start of the activation
  frame until the World shows, of which the activation frame is 214 to 417 ms:
  377 and 415 ms into a World with Mobs and no other players, and 535 to
  819 ms into a crowd of 100 to 400, whose first view was ready before its cap
  of one second every time. The cover hides the World for that time, so the
  player sees a short black screen and then the World with the own body
  dressed.
- **No frame of an arrival is longer than 33.3 ms at 100 and 200, and at 400
  this does not hold**: the longest frame of a first arrival is 13.7, 18.5, and
  36.4 ms at 100, 200, and 400, and the longest frame when the same bots come
  back is 16.9, 20.3, and 44.5 ms. At 400 each arrival has 3 frames over
  33.3 ms, and 269 and 296 frames over 16.7 ms. In the `in it` lines of those
  six frames `ClothChainScheduler.Step` took 9 to 14 ms in five and 2.5 ms in
  the last, `Animators.Update` 4 to 9 ms, and `WorldSceneContext.PresentBody`
  3 to 7 ms.
  [The Long Frames After The Entry](#the-long-frames-after-the-entry) says what
  the long frames of an earlier measurement held.
- **Memory comes back.** Once the crowd left, the shared body caches hold 2
  meshes and 2 material copies, where they kept every mesh before, and no
  garment or attachment stays loaded, where every one of the catalog was
  loaded for the whole World visit. The client allocated 615 MB with 400 bots,
  181 MB once they left, and 617 MB with them back. The process's private
  memory falls only partly, from 2,764 to 1,968 MB, and Unity's reserved
  memory does not fall.
- **Players that come and go one at a time cost no hitch**: at 3.0 spawns and
  despawns a second with 184 to 198 in view, the frame is 8.5 ms at the median,
  that of 200 standing bots, and the longest frame was 29.7 ms, with none over
  33.3 ms.
- **A walking Mob costs about 2 ms per 100 at the median**, 3.2 ms with 100
  and 5.2 ms with 200, and the Mob runs have no frame over 33.3 ms, neither
  while the Mobs come into view nor in the minute after: their views, with
  their nameplates, come into view within the presentation budget.
- **Remote players starve a little at 200 in view and at 400**: 2.65 percent
  of the time at 200 and 1.44 percent at 400, and never at 100. The owner
  snapshots kept their 15 per second. A crowd in one place meets each
  recipient's byte budget, as
  [Remote Update Rate](STACK_STRESS_TESTING.md#remote-update-rate) describes,
  so some records are deferred already at 200, and a remote player walks on
  past its newest state before it counts as starved, as
  [Remote Players](#remote-players) describes.
- **Private memory grows by about 3 MB per body in view**, from 1,915 MB with
  100 to 2,783 MB with 400.

`development` (e329ef53), the client before the rebuilt bodies, measured the
same afternoon right after this baseline, keeps two effects apart.
`development` itself measured slower than on 2026-11-17: its standing median
was 4.4, 8.5, and 14.0 ms at 100, 200, and 400, where the tables of 2026-11-17
had 3.5, 6.4, and 11.8 ms, its 95th percentile at 400 18.1 ms, where it was
14.6 ms, and its median with 100 and 200 walking Mobs and no bots 2.9 and
5.0 ms, where it was 2.2 and 4.2 ms. That is the state of the machine that day
or what was merged since, and it is not explained. On top of it the rebuilt
bodies cost about 0.1, 0.5, and 2.8 ms of the standing median at 100, 200, and
400, the frames over 33.3 ms of the arrivals at 400, where `development` had
none and its longest arrival frames were 32.6 and 32.9 ms, and 30 to 120 ms of
the activation frame. The likely cause is what the rebuilt bodies changed per
body: the skin has 14,404 triangles where it had 8,692, and 7,204 vertices
where it had 4,348, a dressed combined body has about 15 to 26 percent more
triangles, and it has four more bones, the eyelids, which no clip keys; the
cloth code, the cloth chains, and the bones the clips key did not change. No
profiler split of the standing frame exists yet, so the cause is not proven.
Open: bring 400 bodies in view back to 60 frames per second at the 95th
percentile and to arrivals without frames over 33.3 ms on the rebuilt bodies,
and find why `development` measures slower than on 2026-11-17.

#### Body Shadows Within Reach Of A View

Unity animates and skins a body whose renderer casts a shadow whenever that
renderer lands in the sun's shadow culling, whether or not any view shows the
shadow, and draws it into every cascade it reaches. `BodyShadowScheduler` lets a
body cast the sun's shadow only while that shadow can reach the picture of a
view, so a body that no camera sees and whose shadow no camera sees is drawn
into no cascade, and its Animator and skinning rest as those of a body out of
view do.

- **The rule.** Once a frame, after the camera moved
  ([Presentation Order](#presentation-order)), a body casts while the frustum
  of one view meets the box that encloses its box and the same box moved along
  the sun's direction by the shadow's reach (`ShadowReachesView`). The reach is
  `ShadowDrop` (8 m) divided by how steeply the sun falls, at most
  `LongestReach` (40 m), and 40 m when the light does not point down. 8 m
  covers a body of 2 m standing up to 6 m above the ground its shadow falls on,
  such as on a balcony; 40 m bounds the box for a low sun.
- **The boxes.** A player's body is measured by the 4 m cube of
  `ClothChainScheduler.ViewBounds`, which also holds a swinging cloak and a body
  lying dead. A Mob is measured by the box around its renderers when its view
  is made, relative to its root and padded by `CreaturePadding` (1 m) on every
  side for its clips, so a large creature is covered.
- **Who registers.** `PlayerBodyAppearance` registers its combined renderer
  while the body is enabled in play: the local player, the remote players, the
  character preview's body, and any other body that combines.
  `WorldActorPresentationController` registers the renderers of a Mob's view
  when it makes the view and removes them when it destroys it. Corpses do not
  register: they have no Animator and no skinning. A body with
  `ShadowWhenUnseen` set before it combines does not register either: the
  bodies of the warm-up stage, whose camera draws their shadow passes where no
  view of play looks. A renderer registers with
  its own `shadowCastingMode`, gets it back when it leaves, when its body is
  disabled, or when the scheduler is disabled, and is never touched when it
  registered without a shadow.
- **The views** are those the cloth is laid for, the main view and the enabled
  views besides it, such as the character preview's camera, and in the Editor
  every Scene view that drew within the last second, so a developer who looks
  around in the Scene view during Play Mode sees every shadow. The sun is the
  active scene's Sun Source (`RenderSettings.sun`), which every World scene
  sets to its directional light. Without a view, or without a Sun Source that
  is an enabled directional light that casts shadows, every body casts as it
  registered. The rule follows the sun only, so a local light that cast
  shadows would need a reach of its own; none does today.
- **The switch.** `BodyShadowScheduler.Active` (true) set to false gives every
  body its own mode back from the next frame, as for a measurement. Nothing in
  the game sets it; the profiler marker `BodyShadowScheduler.Step` shows the
  scheduler's cost, and `BodyShadowScheduler.Count` and `Unseen` count the
  registered renderers and those that cast nothing now.

What it gave in the Editor's Play Mode on 2026-12-06, in the stress arena with
400 bots and 4 wolves, the Game view at 1166 by 526 pixels, quality `PC`, and
the default camera at the spawn, 300 frames per state in the order off, on,
off again, on again, in one session (Editor numbers, not those of a player
build):

| State | Frame | Main thread | Render thread | GPU | Draw calls | Shadow casters | Visible skinned | `Animators.Update` | `DirectorUpdateAnimationEnd` | `MeshSkinning.Update` | `BodyShadowScheduler.Step` | Renderers without a shadow |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| off | 13.40 ms | 10.22 ms | 3.10 ms | 1.51 ms | 12,364 | 10,000 | 405 | 1.63 ms | 1.19 ms | 0.80 ms | - | 0 of 406 |
| on | 11.82 ms | 9.43 ms | 2.43 ms | 1.10 ms | 8,620 | 6,271 | 255 | 1.28 ms | 0.83 ms | 0.50 ms | 0.26 ms | 151 of 406 |
| off again | 13.45 ms | 10.35 ms | 3.11 ms | 1.57 ms | 12,128 | 10,130 | 404 | 1.65 ms | 1.21 ms | 0.80 ms | - | 0 of 406 |
| on again | 12.16 ms | 9.66 ms | 2.54 ms | 1.18 ms | 8,442 | 6,760 | 271 | 1.30 ms | 0.85 ms | 0.53 ms | 0.26 ms | 135 of 406 |

The times are averages; the draw calls come from a second pass of the same
four states in the same session, since the first pass read a counter that
stays at 0. On, the frame is about 1.4 ms shorter, the main thread about
0.7 ms, the render thread about 0.6 ms, and the GPU about 0.4 ms; a frame draws
about 35 percent fewer shadow casters and skins about a third fewer bodies. The
scheduler's own step costs 0.26 ms on average and 0.32 to 0.34 ms at the 95th
percentile for 406 renderers. Turned by 180 degrees, 171 renderers cast
nothing, and at the camera's largest distance and lowest pitch 130. In the
pictures of these states the shadows of bodies outside the picture fall into it
at every edge.

In the IL2CPP player at 1920 by 1080, measured with
`tools/Measure-ClientCrowd.ps1 -Only Standing -Bots 200,400` on 2026-12-06 on
an Intel Core Ultra 7 270K Plus with an NVIDIA GeForce RTX 5070, once at the
commit before the rule and once with it, each run undisturbed by other
programs:

| Bots | Frame p50 / p95 / p99 before | Frame p50 / p95 / p99 with the rule |
| ---: | --- | --- |
| 200 | 4.2 / 5.5 / 7.1 ms | 3.5 / 4.8 / 6.1 ms |
| 400 | 7.6 / 9.4 / 10.9 ms | 6.3 / 8.1 / 9.3 ms |

That machine is not the one of the crowd baseline above, so these numbers
compare only with each other.

#### Far Bodies, Tried And Measured

What another player's body far from the camera costs was measured on
2026-11-17, and one shadow draw per body on 2026-12-06; none of the rules below
is built. Every number is of the stress arena with 400 standing bots and the
default camera at the spawn, where 70 to 85 of the 400 bodies stand beyond 40 m
from the camera and none beyond 60 m, so a rule for far bodies touches a fifth
of the crowd at most there. The measurements of 2026-11-17 are of the machine
of the baseline above.

- **The frame's split.** In the Editor's Play Mode at 948 by 603 pixels,
  averaged over 400 frames of three runs, the main thread took 15.3 to 15.6 ms
  of a 20 ms frame. Of it, the Animators took 4.0 to 4.1 ms (the batched update,
  `PreLateUpdate.DirectorUpdateAnimationBegin` and `End`; their retargeting,
  writing of the bones, and clip sampling run on the worker threads), the
  scripts' `Update` 3.4 to 3.5 ms, the scripts' `LateUpdate` 3.5 to 3.6 ms, of
  which the cloth 2.2 to 2.4 ms, the skinning 1.0 ms on the main thread and
  1.3 ms more on the graphics side, the render pipeline 1.5 ms on the main
  thread, physics 0.4 ms, and the nameplates' canvases 0.1 ms. The render thread
  took 3.6 ms and the GPU 4.2 to 4.6 ms. A frame drew 8.0 to 8.1 million
  triangles, about half of them into the shadow map, and 4,770 shadow casters,
  about 12 submeshes per body, with 34 SetPass calls.
- **No shadow beyond 44 m.** A rule that took the shadow off another player's
  body beyond 44 m from the camera and gave it back within 40 m, decided four
  times a second per body, took 11 to 14 percent of the shadow casters and 8
  percent of the triangles in the Editor, and the GPU time from 4.2 to 4.6 ms to
  3.8 to 4.1 ms, with the frame times unchanged within the noise of the runs. In
  the built player at 1920 by 1080 it changed nothing that can be measured: the
  frame p50 / p95 / p99 was 11.9 / 14.6 / 18.4 ms with the rule off, and 11.8 /
  15.4 / 18.5 ms and 11.8 / 14.6 / 18.5 ms in two runs with it on. It cost the
  look of the far bodies, so it was removed.
- **A lower animation rate.** Unity 6000.7 has no way to skip a visible
  Animator for a frame that costs less than updating it, as the Editor with 400
  standing bodies showed:

  | Way to skip a frame | What it cost or saved |
  | --- | --- |
  | One batched update, for comparison | About 10 microseconds of the main thread per body |
  | Stopping the Animator's playable graph and playing it again, every body every second frame | 2.7 ms longer on the main thread: playing it again cost about 25 microseconds in `Update.DirectorUpdate` and 5 more in the call |
  | The same, every body every fourth frame | 0.35 ms shorter |
  | Disabling the Animator and enabling it again | About 15 microseconds for each enable |
  | A manual `Animator.Update` of a disabled Animator | 80 to 150 microseconds each |

  Unity's `Cull Update Transforms` already skips the retargeting, IK, and bone
  writes of an Animator whose renderers are not visible, its shadow included,
  and still advances its state machine, so a body out of view costs little. A
  cheaper rate for bodies in view would need that culling driven per frame,
  such as by a renderer of the body's own that the Animator culls by, which
  means taking the combined renderer out of the Animator's hierarchy.
- **Levels of detail.** The GPU took about 4 ms of a 20 ms frame in the Editor,
  and the far bodies are a fifth of the crowd at most, so their triangles are
  not what the frame pays for: mesh levels of detail have no case on this
  machine.
- **One shadow draw per body.** A body draws its shadow once per submesh, eleven
  to sixteen draws per cascade it reaches in the bodies looked at. A prototype in the Editor's Play
  Mode on 2026-12-06, on an Intel Core Ultra 7 270K Plus with an NVIDIA GeForce
  RTX 5070 at 1166 by 526 pixels, gave every combined mesh one more submesh over
  its whole index buffer, drawn with one shared material that keeps only the
  shadow pass, and turned the shadow pass off on every other material. In two
  runs of 300 frames per state against the mean of two baselines, it took the
  shadow casters from about 10,000 to about 960 and the draw calls from about
  12,500 to about 3,300; the shadow draws on the render job threads from 6.1 to
  6.4 ms to 1.3 to 1.4 ms, the render thread by 1.5 ms, the GPU by 0.65 to
  0.70 ms, the main thread by 0.44 to 0.77 ms, and the frame by 0.65 to
  1.12 ms. It does not move the Animators or the skinning, since the body still
  casts. It is not built, for three reasons: a submesh that overlaps the others
  logs Unity's warning that sharing part of an index buffer will be deprecated,
  once per existing submesh, so it needs its own copy of the indices; the hair
  and every garment draw their shadow with alpha clipping and two-sided
  (`Mmorpg/Garment`), so one shadow material gives them a solid shadow where
  their texture is cut out and none from a face turned away from the sun; and
  the garment texture arrays that
  [Equipment Visuals Design](EQUIPMENT_VISUALS_DESIGN.md#putting-a-character-together-in-unity)
  plans, the next lever named above, cut the same draws in the camera and the
  shadow pass alike.

#### The Long Frames After The Entry

What the long frames of a first arrival held on the morning of 2026-11-17,
and what changed. The baseline of that afternoon was measured after the
changes: its player logs held no line of the sampling error and no long frame
of an arrival. What the long frames of the arrivals at 400 in the baseline
above held is under What the baseline says.

- **The 105 to 140 ms frame** was most likely the first error with a stack trace
  that the player logged: `BowRig` sampled the bow's clip `Draw` on the bow's
  bones to find how far its limbs bend, which a player cannot do outside an
  Animator, so every body that came into view with a bow logged `Non-Legacy
  animations cannot be sampled outside the Editor without an Animator` (47 times
  at 100 bots, 170 at 400) and showed its bow unbent at full draw. In each run of
  the baseline the first of these errors is logged in the long frame, right
  before the line that reports it; the return of the crowd logs the same errors
  without a long frame, and the Editor, which samples the clip, never had the
  frame. The bow's content now holds the end pose of `Draw`, so no clip is
  sampled and nothing is logged; see
  [Attachments, Tools, And Weapons](#attachments-tools-and-weapons).
- **The other frame over 33.3 ms in the same moment**, also the 45 ms frame of
  the Mob runs, was the frame in which the World showed: the warm-up's work and
  its first draw of the body models, which the recording counted as the
  arrival's first frame. The warm-up now draws under the cover a frame before the
  World shows, and the recording starts with the first frame that began after
  the World showed.
- **The 46 ms frame at 4.3 s at 400** was most likely the cloth world growing
  from 256 to 512 bodies when a body with loose cloth came into view: in the
  Editor's profile of 400 bots that growth took 105 ms, and the growths before it
  15, 30, and 55 ms. The cloth world now grows under the cover for the players in
  view, as The first view above describes. The player's logs of that morning
  cannot show it; the arrival at 400 of that afternoon had no frame over
  21 ms.
- **Unity's unload of unused assets** after the scene load is not one of them: it
  took 4 to 5 ms in the activation frame, before the warm-up.

The test runner marks its player as a development build
(`Debug.isDebugBuild`), although it compiles with the release settings and the
`Release` code variant; a shipped release build is not measured. The baseline
of the Editor's Play Mode is not recorded either; it needs an open Editor, as
[Measure The Client With A Crowd](LOCAL_DEVELOPMENT.md#measure-the-client-with-a-crowd)
describes.

To look by hand, start the bots on `local-shard-1` as in
[Visual Unity Test](ACTIVE_SIMULATION_BOTS.md#visual-unity-test), join, and read
FPS and frame times on the Debug menu's Performance tab (F2), or record the Unity
Profiler with Deep Profile off. `ClothChainScheduler.LateUpdate` and
`WorldSceneContext.Update` show the costs above, and the profiler marker
`ClothChainScheduler.Step` shows the cloth; set `ClothChainScheduler.Budget` to
compare budgets.

#### The Pointer Ray Over Terrain

`WorldMenuController` builds the menu under the pointer every frame, and its
providers ask for the ground point under the pointer through
`LocalPlayerController.TryFindGroundPoint`, a collision raycast. Baked terrain
is two triangles per height cell, about 131 000 in the
[mine](DEVELOPMENT_WORLDS.md#the-mine) of Development World 2 while it was a
terrain of 16 tiles; it is built of the cave kit since. When a raycast
asked the collision world once for every shape in the box around the whole ray,
a slanting pointer ray over the mine sorted and tested most of them, and
`WorldMenuController.Update` took 6.3 ms of a frame. `CollisionRaycast` now
searches the ray in stretches from the near end, as
[Project Architecture](PROJECT_ARCHITECTURE.md) describes for the shared
simulation, and finds the same entry.

Measured on 2026-12-07 in the Editor's Play Mode on an Intel Core Ultra 7 270K
Plus with an NVIDIA GeForce RTX 5070, with no game running, the character
standing for 30 seconds per place with `ClientMeasurements` recording and no
other player in the World. The Editor's numbers do not compare with the Player
baselines above; they compare the places with each other:

| Place | Frame avg / p95 / p99 before | Frame avg / p95 / p99 with the stretches |
| --- | --- | --- |
| Mine, on the ledge over the lit hall | 8.1 / 9.3 / 10.2 ms | 2.0 / 2.3 / 2.7 ms |
| Mine, at the bridge in the dark part | 8.9 / 10.2 / 11.2 ms | 1.9 / 2.2 / 2.6 ms |
| Surface, at the spawn in the town | 2.0 / 2.4 / 2.8 ms | 1.9 / 2.2 / 2.6 ms |
| Surface, in the quarry | 1.8 / 2.2 / 2.5 ms | 1.8 / 2.1 / 2.5 ms |
| Upper cellar, 9 seconds | 1.8 / 2.1 / 2.6 ms | not measured again |

The mine's rows measure that terrain. With the stretches the mine's 16 terrain
tiles and five torches cost a frame about what the surface costs. Before them,
9 seconds with the mine's terrain not
drawn gave 8.7 ms a frame against 8.9 ms with it drawn, which showed that the
drawing was not the cost.

The mine of the cave kit, whose pieces were separate objects in one
`RoomCutaway` then, costs a frame the same. Measured on 2026-12-08 in the same
way, for 12 seconds per place: 2.1 / 2.6 / 3.0 ms on the ledge over the lit hall
and 2.1 / 2.5 / 2.9 ms at the bridge in the dark part.

What the cut never hides is drawn by
[merged meshes](DEVELOPMENT_WORLDS.md#underground-room-authoring) since
2026-12-30. That took the mine from 1614 renderers to 568 and Meadow Rift from
1739 to 541. Measured in Play Mode over 600 frames per view, before and after in
the same Editor:

| View | Draw calls | Shadow casters | Frame, median | Frame, fastest tenth |
| --- | --- | --- | --- | --- |
| Mine, inside the mouth | 2131 / 1133 | 1655 / 898 | 4.14 / 3.75 ms | 3.41 / 3.15 ms |
| Mine, below the shaft | 1807 / 954 | 1357 / 739 | 3.51 / 3.44 ms | 2.93 / 2.77 ms |
| Meadow Rift, inside the mouth | 4342 / 2127 | 3467 / 1800 | 3.95 / 3.58 ms | 3.25 / 2.96 ms |
| Meadow Rift, at the water | 4040 / 1954 | 3384 / 1706 | 4.29 / 2.97 ms | 3.49 / 2.41 ms |

Other programs took about half of the processor in both runs, so the times
compare the two builds and are no baseline. The one frame that gives up a
prepared mine went from between 16 and 20 ms to between 8 and 10 ms, since fewer
objects are destroyed. None of this is measured in a built client.

## World Actor And Interaction Client

The client keeps permanent state below replaceable presentation:

- `WorldActorClientController` owns immutable, monotonic actor presence and
  replicated state across scene transitions and reconnect cleanup.
- `WorldInteractionClientController` owns correlated operations, the active
  authoritative interaction session, capability summaries, server closure, and
  uncertain-state cleanup. The actor travels on the world channel and the
  interaction on the owner channel, so an opening can arrive after the actor's
  newer state or its despawn: an opening older than the actor's interaction
  revision opens, and one for an actor the client no longer sees opens nothing
  and ends the pending opening quietly, with an info line in the log. The
  worker closes both on the owner channel, as
  [Channels](REALTIME_PROTOCOL.md#channels) describes.
- `WorldMenuController` owns the right-click world menu and the left-click
  default option, described in [World Menu](#world-menu).
- `WorldInteractionTargetingController` offers the menu options of registered
  NPC, resource node, corpse, and future world-object views, approaches a chosen
  target, and opens it.
- `GatheringClientState`, owned by `WorldInteractionClientController`, mirrors the
  worker's gathering state for the one node the player gathers from, as described
  in [Gathering](#gathering).
- `WorldActorView` provides presentation identity and target registration.
  `NpcView`, `MobView`, and `ResourceNodeView` add kind-specific presentation
  hooks without actor authority. A `MobView` follows its snapshots while it moves,
  as described in [Mob Movement](#mob-movement). An inactive actor, such as a dead
  Mob, is hidden until it returns. A depleted resource node instead stays visible:
  an authored prefab switches from its `Available` child to its `Depleted` child,
  and the fallback primitive shrinks to 35 percent of its height. Its target and
  interaction collider stay disabled until the node respawns, so it cannot be
  clicked.
- `TemporaryWorldInteractionPanel` is a replaceable uGUI action list over the
  permanent controller and capability contracts. It grows with its content,
  draws the approach and the gathering progress, and shares its colors and
  buttons with the other flat panels through `UiTheme.Panels` and `UiFactory`. While it
  shows, it stands on the window manager's stack in the `Panels` layer.

The presentation registry
`Assets/Content/WorldActors/WorldActorPresentationRegistry.asset` maps
`presentationArchetypeId` to collider-free prefabs in
`Assets/Prefabs/WorldActors`, each an Addressables `AssetReferenceGameObject`.
The NPC prefabs are placeholders built from primitives; the Mob and resource node
prefabs come from the art pipeline, see [Prefabs](ART_PIPELINE.md#prefabs). A Mob
prefab keeps the actor's scale on its root, so its interaction bounds stay in
meters, and its `Model` child carries the creature's Animator, driven by a
`CreatureAnimator` on the root as [Creature Animation](#creature-animation)
describes. A resource node prefab has the roots `Available` and `Depleted`. The
registry loads when a World scene opens, a prefab loads the first time an actor of
its archetype appears, and the actor is presented once its prefab is ready. All
handles are released when the World scene closes.

An actor without a view waits for one, also while its prefab loads, and
`WorldActorPresentationController` makes the views of the waiting actors in its
`Update` the way [Crowd Performance](#crowd-performance) puts players' bodies on:
the nearest to the local player's camera first, while the frame's
`PresentationBudget` lasts and at least one a frame, so a hundred Mobs whose
prefab finished loading in one frame come into view over the frames that
follow instead of in that frame with all their nameplates. `WaitingActors`
measures every waiting actor once a frame and takes them from a heap. A pass
visits every waiting actor, also once the budget is spent, so the prefab of each
is asked for in the frame the actor came; the presentation is ready for the
entry into a World, as [Crowd Performance](#crowd-performance) describes under
The first view, only once such a pass ran and no prefab load runs. An actor
that waits has no view, so every consumer asks for one and is told there is none
yet, as it already was while a prefab loaded: `TryGetView` and the views of
`Views` and `CombatantViewLocator` leave it out, the pointer cannot pick it, the
nameplates, health bars, and quest markers do not show it, a combat event that
names it finds no view, and `IsWaiting` says that it waits. Its snapshots reach
no view and are noted for the Late view rule of [Mob Movement](#mob-movement);
an actor that leaves while it waits is forgotten. An authored prefab keeps its
own look. Only an unmapped archetype or a prefab that fails to load falls back to
a tinted primitive, with one warning per archetype, and a missing registry logs
one warning instead. An EditMode test fails when an authored archetype has no
prefab.

The world actor and world interaction channels of the realtime client decode
the actor, interaction, and gathering messages through the shared GameProtocol
source and keeps the explicit mismatch
path for older or partially updated clients. Typed insurance apply or remove,
quest actions, vendor purchase and sale, and start gathering payloads ride on
the capability action instead of a second NPC or item interaction transport;
see [Capability Actions](REALTIME_PROTOCOL.md#capability-actions). The client
raises every `QuestLogChanged` and `QuestIntentResult` as an event and sends a
`QuestIntent` with `TrySendQuestIntent`; no quest window uses them yet, so the
panel's `Quests` section only says that the quest dialog is not available yet.
`TryPurchase` and `TrySell` send the expected price and the character revision,
together with the offer definition and quantity or with the item, its revision,
and the quantity. `TryStartGathering` sends no revision or trade terms. A
confirmed Character Bank, Recovery Storage, or Vendor capability raises
`InventoryCapabilityOpened`, which opens the complete inventory view with that
storage or the vendor.

Mob loot needs no parallel controller. The corpse presence and nullable
source-character contracts represent both live Mob and durable player or boss
corpses. The same client view, pointer target, operation journal, canonical
three-section snapshot, committed delta, inventory refresh, and reconnect cleanup
paths remain authoritative. Corpse presentation registers with the shared target
controller, and its open view consumes the shared one-active-interaction lease
while retaining `CorpseClientController`, the corpse protocol, and durable
transaction authority. Shared targeting changes selection and session
coordination, not corpse custody.

The panel displays only the authoritative capability summary received after an
interaction opens. Insurance actions enumerate eligible items from the persistent
authoritative inventory snapshot and submit exact character and item revisions.
The panel never applies an optimistic policy, grant, removal, currency charge,
or item deletion. A committed result triggers a full
inventory refresh at the returned item-state revision.

Inventory policy summaries carry a safe presentation source, not a raw grant or
insurance lineage id. The inventory panel shows that source in its item tooltip,
and Recovery headings translate the durable source kind into consumed insurance
or protected-on-death delivery labels.

Actor prefabs are presentation-only. There is no authoritative
`VendorMonoBehaviour`, `QuestGiverMonoBehaviour`, crafting component, insurance
component, or Mob AI component in Unity. Changing a prefab cannot change actor
kind, capability, faction, spawn, damage policy, or interaction rules.

The persistent bootstrap creates the actor, presentation, targeting, interaction,
and temporary panel controllers at runtime. A new archetype works through the
fallback presentation without scene edits until it is added to the presentation
registry asset. A content creator uses the Editor windows only when changing
definitions, spawn source, or the presentation registry asset. Editor scene
components are authoring adapters: they import and export stable neutral
definitions, but only compiled WorldData creates runtime actors, and actor and
spawn content must remain buildable and verifiable without opening Unity; see
[Unity Content Tools](../content/README.md#unity-content-tools).

### World Menu

Every world click goes through `WorldMenuController`, a runtime scene component
that `ClientBootstrap` creates and passes to its providers. Each frame in which
the pointer is over the world it builds the menu for the pointer ray:

- `WorldPointerPicker.PickAll` lists every registered target and remote player
  under the cursor within `WorldInteractionRules.ClientPointerRange` (100 m) of
  the camera that no solid collider hides, nearest first and each once: a direct
  ray through the cursor first, then a spherecast of
  `WorldInteractionRules.ClientSpherecastRadius` (0.15 m) when the ray found
  nothing active.
- Each `IWorldMenuProvider` adds `WorldMenuOption` values in `WorldMenuOrder`,
  whichever registered first: `CombatTargetingController` (Combat, first),
  `PartyHud` (Party, after the player's Attack or Select),
  `WorldInteractionTargetingController` and `PlaceTransitionMenu`
  (WorldInteraction; see [Places And Transitions](#places-and-transitions)), and
  the controller itself (WalkAndExamine). A provider may block the whole menu, as combat does
  while the character is dead.
- `WorldMenuBuilder.Finish` sorts the options stably: the target options by
  target, nearest first, then Walk here, then Examine for each target, so
  provider order decides between options of the same target.

A left click runs the top option at once, and a right click copies the options
into the open menu at the pointer. While the menu is open the controller takes no
world action: a press in the world, `CloseMenu`, or the pointer leaving the menu
closes it, and a press over interface may choose a row. Escape reaches the menu
through the window manager, after an open dialog and before any window, and an
Escape that closed it does nothing else, as
[UI Window Manager](#ui-window-manager) describes. The controller runs before the
features and the local player, at execution order -50, so a click acts in its
frame. `RunDefault` and `OpenMenu` run a left or right click for a
given ray, for tools and harnesses. Options are plain values with their provider,
an action code, the pointer candidate, an entity id, an argument such as a
capability id, and the ray, so building the menu every frame allocates nothing. A
provider runs its own option, checks that the target still exists, because an
open menu can outlive its target, and reports whether it acted. Only after an
option acted does the controller raise `OptionExecuted`; combat ends its attack
on every such option except its own and the passive ones, Examine and Invite to
party, so a stale option that did nothing ends nothing either.

- Walk here casts the stored ray at the ground through
  `LocalPlayerController.TryFindGroundPoint` and walks there. When a left click
  ran it, `WalkSteering` keeps steering the walk while `SelectHeld` stays true:
  each frame the controller casts the pointer ray at the ground, and once the
  steered intent's plan applied, `WalkSteering.RouteInterval` (0.1 s) has
  passed, and the point lies `WalkSteering.MinimumShift` (0.25 m) or more from
  the steered destination, it walks there as a new intent, without raising
  `OptionExecuted`. The navigator discards a finished plan that a newer intent
  replaced, so waiting for the applied intent keeps a plan slower than the
  interval from being replaced again and again before it applies. A route at most
  every three inputs keeps the newest path in the input batches until the worker
  confirms it, which the worker follows as quick clicks. Releasing the button,
  opening the menu, a blocked menu, or a navigation intent from another feature,
  such as an attack approach or the stop on death, ends the steering; a pointer
  over interface or without ground keeps the current route.
- Examine posts the actor's `ExamineText` from its spawn, or "The remains of
  <name>." for a corpse, to the `GameMessageLog` that `ClientBootstrap` owns,
  while the target is still active.
- `WorldInteractionTargetingController` adds one option per
  `WorldActorClientEntry.MenuOptions` entry of an NPC or resource node, in the
  authored order the spawn carries, and Loot for a corpse. A Mob is no
  interaction target: `OffersInteraction` accepts corpses, NPCs, and resource
  nodes by the authoritative actor kind. Choosing an option approaches the
  target: the player walks to `ApproachRange` (2.5 m), and the controller sends
  the open intent with the chosen capability id once the authoritative owner
  position is within `OpenRange` (2.75 m), inside the worker's 3.0 m start
  range. The walk aims closer than the open check because a route ends within its
  range plus the waypoint arrival tolerance. When the interaction opens,
  `WorldInteractionClientController.ActivateCapability` starts that capability as
  its panel button would: gathering starts after the advisory tool check,
  dialogue, insurance, and quests only open, and every other kind executes.
  A rejected open drops the follow-up. When the target's interaction is already
  open, the capability starts without a walk. A newer option or stop cancels the
  approach. A target without a route gives up at once, and an approach that ends
  out of range gives up after 1.5 seconds, both with a game message. Choosing
  another target first closes the active interaction. Escape closes it through
  the interaction panel, and with nothing of the interface open through
  `Cancel`.
- `CombatTargetingController` adds Attack for a target that
  `CombatClickRules.CanAttack` accepts, described in
  [Combat Targeting And Approach](#combat-targeting-and-approach).

`TemporaryWorldContextMenu` is the replaceable uGUI over the controller: the hover
hint next to the pointer and the open menu that
[World Menu](GAME_FEATURES.md#world-menu) shows the player. Each option carries a
`WorldMenuTargetStyle`, which `TemporaryWorldContextMenu.NameColor` turns into the
color of the target's name, and the open menu closes when the pointer moves 24
reference pixels outside it. `TemporaryGameMessagePanel` shows the newest
messages of the `GameMessageLog` without taking raycasts and fades each out after
`VisibleSeconds`.

The menu only chooses an intent. SimulationWorker independently owns the start
and maintain ranges, closest-point bounds distance, line of sight, target
revision, capability availability, and session validation; see
[Interaction Targeting And Input](NPC_AND_MOB_SYSTEM_DESIGN.md#interaction-targeting-and-input).

### Mob Movement

A Mob that can walk travels in the unreliable `SimulationSnapshot` like a remote
player and by the same rules: a record with its world actor entity id, its
quantized position and facing, and its ground flag, when it changed, a few
snapshots after it stopped, and once a second as a refresh. The worker sends one
reliable `WorldActorState` with the rest pose when it stops. A record at the
pose where the Mob rests, such as a refresh, changes nothing, so a Mob that
stands keeps its reliable pose and costs nothing per frame.

`WorldActorPresentationController` subscribes to the snapshots of its realtime
client and hands every entity that names a presented `MobView` to that view
through `RouteSnapshot`. Players, NPCs, resource nodes, and ids without a
presentation, such as a Mob whose prefab still loads or whose view waits for its
frame, are ignored, except that a lost snapshot of such a Mob is noted for the
Late view rule below. Each
`MobView` owns a `RemoteActorMovement` in `Mmorpg.Client.Gameplay`, configured
from the joined `NetworkMovementSession`. It keeps the Mob rules on top of the
shared `RemoteMovementPresenter`, so a Mob uses exactly the remote player
interpolation, render clock, and render delay:

- **Start.** The first snapshot after a rest anchors the reliable pose one render
  delay before it, as a state the Mob stands at, and restarts the render clock at
  the anchor, so the Mob stands where it was and then walks into the snapshot
  instead of jumping ahead.
- **Walking spawn.** A Mob that walks when it comes into view has no rest pose
  yet. Its `WorldActorSpawn` says so with `IsMoving` and names the server tick
  of its pose, `PoseTick`, as
  [World Actor Spawn Pose](REALTIME_PROTOCOL.md#world-actor-spawn-pose)
  describes. `RemoteActorMovement.StartMovingFrom` then starts the movement
  with that pose as a first state at that tick that says nothing about
  standing, `RemoteMovementPresenter.Push` instead of `PushStanding`, so its
  first snapshot follows the remote player rule for first states in
  [Remote Players](#remote-players): a far Mob whose first record comes 13 ticks
  after its spawn walked the whole gap and walks on at its own speed instead of
  covering it in the render delay. `WorldActorClientEntry` keeps both until a
  newer state, which is a rest pose, so a view that appears only after its
  prefab loaded starts from the same spawn, or rests at the newer pose.
- **Late view.** The view of a Mob appears only once its prefab loaded and a
  frame's presentation budget made it, and the snapshots before reach no view,
  so after a slow load the Mob may be far from the pose its view starts at, and
  the rules above would slide it there many times faster than it walks: 13
  times after 0.42 s at 4.5 m/s, more after a longer load of a slower Mob. The
  view shows it at its first snapshot instead, a first state that says nothing
  about standing, as the Jump rule does for a snapshot more than 3 m away: the
  view has only just appeared, so the step is hard to see, and the Mob walks on
  from there at its own speed. This applies
  when the view started from a spawn that walked and its first snapshot comes
  more than the 15 ticks of the longest render delay after `PoseTick`, the gap
  that the first-states rule counts as a stand, and when the view started from
  a rest pose while a lost snapshot showed the Mob away from that pose.
  `WorldActorPresentationController` notes such a lost snapshot by the state
  revision of the rest pose, so a newer rest pose that arrives before the view
  starts the Mob from that pose as usual, and a lost refresh at the rest pose is
  no move. `RemoteActorMovement.StartAtNextSnapshot` carries the second case,
  and `StartMovingFrom` the first.
- **Settle.** A `WorldActorState` becomes the final state of the snapshots, one
  snapshot interval after the newest snapshot, followed by a repeat of it, so
  the Mob walks onto its rest pose and stands there without a jump, also when
  the snapshots played out and the Mob walked on past its last snapshot for a
  while: it then blends back. A later snapshot that is not newer than that
  state, or that repeats the rest pose, is ignored.
- **Jump.** A `WorldActorState` without any snapshot and one more than
  `RemoteActorMovement.TeleportDistance` (3 m) from the newest state, such as an
  evading Mob that the worker placed home, place the Mob at once. A snapshot that
  far away restarts the interpolation at the snapshot, a first state that says
  nothing about standing, so a Mob that walked more than 3 m from its reliable
  pose before its first snapshot, such as one whose view appeared only after
  its prefab loaded, walks on as a remote player does.
- **Restart.** A Mob that settled at its rest pose does no work per frame, and
  its next snapshot starts again from the rest pose. A collision chunk that
  loads or unloads, a new `UnityWorldCollisionStream.Revision`, makes a settled
  Mob present its pose once more, so it lands on the ground there.
- **Cleanup.** A hidden Mob, such as a dead one, clears its interpolation and
  ignores snapshots, and it returns at its reliable pose. A despawn destroys the
  view, and a respawn creates a new view without interpolation.

A change of one actor, which `WorldActorClientState.ActorChanged` names, applies
only that actor's view: a spawn creates it, a newer state applies to it, and a
despawn destroys it. The presentation controller applies every actor again, in
the order of the entity ids that `WorldActorClientState.Actors` keeps without
sorting, when it starts, after the registry or a prefab loaded, and when every
actor left at once (`Cleared`), as at the end of a session; so a `MobView` moves
on a reliable state only when its state revision is newer. The order makes the
views that one rebuild creates appear in a fixed order, which is the order the
per-frame presentation walks them in; nothing on screen depends on it. The
grounded presentation of a Mob uses the session's character capsule, because the
protocol does not carry a Mob's locomotion capsule; on walkable slopes its slope
support offset therefore differs from the worker's by a few centimetres, within
4 cm for the Frostwolf Alpha on a 30 degree slope. Mob presentation never loads
collision chunks; outside the resident chunks it shows the replicated height
unchanged.

Combat presentation reads the presented `MobView` transform through
`CombatantViewLocator` every frame, so health bars, damage numbers, the target
frame, arrows, and the approach follow a moving Mob.

### Creature Animation

A Mob whose prefab has a `CreatureAnimator` in `Mmorpg.Client.Gameplay` plays
clips of its own. The component measures the smoothed ground speed of its
root from frame to frame, ignoring a
move faster than 20 m/s as a placement, and drives the Animator of the prefab's
`Model` child. `CreaturePresentationBuilder` builds a controller per model
with the names in `CreatureLocomotion`.

The Reef Crab's model follows the walkable surface normal under its root.
The living Mob and its corpse tilt only the visual child. Their network pose
and interaction bounds stay unchanged. A change of pose or streamed collision
revision refreshes the normal. Without a surface the model stays upright.

- **Idle** below 0.1 m/s.
- **Locomotion** blends `Walk` and `Run` on `Speed` at the patrol and chase
  speeds of the model's locomotion profile.
  `CreatureLocomotion.Evaluate` sets the blend parameter and the playback rate
  `LocomotionRate` so the blended stride covers the ground the Mob moves, and the
  feet stay planted. A larger model, such as the Frostwolf Alpha at 1.3 times the
  size, takes longer strides and plays its clips slower at the same speed. The
  walk never plays slower than 0.3 times, so a Mob that slows to a stop does not
  move in slow motion. With a single gait, Locomotion plays `Hop` or `Run`
  directly at the measured speed divided by the full speed at the model's
  scale, with the same minimum rate. The crab turns sideways in the run clip
  while its actor root follows the server heading.
- **Attack** on the `Attack` trigger, which `CombatProjectilePresentation` sets
  when the Mob's `AttackReleased` event arrives. It plays over whatever the Mob
  does and returns to it at its end. When the model also has an
  `AttackAlternate` clip, the state uses a 1D blend tree. Each release selects
  one endpoint of `AttackVariant`, starting at 0 and alternating with 1 on
  that client. The sequence starts over when the creature reappears or
  revives. The choice only affects playback. A controller without an `Attack`
  clip has no attack state or trigger. A dead creature does not attack.
- **Death** while `Dead` is set. `CombatDeathPresentation` tells every presented
  Mob with a `CreatureAnimator` its combatant life state each frame, so it falls
  when it dies and holds the last pose; Death returns to Idle if `Dead` clears.
  The `MobView` finds its creature once, `MobView.Creature`, so neither this
  nor a corpse waiting for a fall looks for a component every frame.

A Mob with no loot can die and despawn before the next frame.
`CombatDeathPresentation` starts the fall on the ordered `Died` event as
well as checking life state each frame. At despawn the actor and its interaction
bounds leave immediately. `WorldActorPresentationController` keeps only the
animated model for up to 3 s, so a creature without a corpse finishes falling.
A matching corpse within 1.5 m takes over the fall and replaces the model,
as described under
[Corpse Client State And Presentation](#corpse-client-state-and-presentation).
The Animator culls its transforms off screen, and `CreatureAnimator.LieDead`
writes the corpse's pose at once anyway.

### Vegetation

[Painting vegetation](DEVELOPMENT_WORLDS.md#painting-vegetation) stores
seeded clumps in scene components. The field and patch objects are static
under Environment. Only the generated vertices move. `VegetationField` indexes 8 m patches,
builds a shared mesh per visible patch on demand and releases unused meshes
after five seconds. Scene and game cameras use the same geometry. The shader
fades the plants between 25 and 40 m from the camera.

Short fill occupies separate slots after the original roots. Each extra
clump has its own surface projection and uses two triangles per blade.
The mesh passes a seed-derived wind key per clump to the shader. Zero
disables the breeze. Each other key sets an independent phase and speed.
The breeze fades between 8 and 22 m to limit distant motion.

`VegetationPresentation` supplies the nearest eight eligible actors within
25 m of the local player to the shader. It tracks the player, visible remote
players and active, visible mobs after concealment. A short trail bends
the tips and recovers as the actor moves away. Teleports reset the trail.
Roots stay fixed. Vegetation has no physics, network state or effect on
server movement, targeting or visibility.

The wind key and short blades require a client with the matching mesh builder
and shader. Existing roots keep their wind setting without repainting.
Subsequent paintings using supported species
ship with the World scene through an [asset release](DEPLOYMENT.md#asset-releases).

### Water Wakes

`WaterWakePresentation` in `Assets/Scripts/WorldActors` shows where the local
player, the other players, and the active Mobs stand in water. Each frame
`WaterWakeTracker` visits every body within `WaterWakePresentation.WakeRange`
(60 m) of the player camera and asks `WaterRules.TryGetDepth` of the session's
collision world, the same baked water as the movement rules, how deep the water
is at the body's feet; from 5 cm deep a body leaves wakes:

- A ring spreads on the surface from its feet every 1.6 s while it stands, of
  1.2 m, and every 0.22 s while it moves faster than 0.4 m/s, of 1.4 to 2.2 m
  with its speed. A body that starts to move gets its next ring soon.
- Droplets of spray fly up and forward around its legs, 9 per meter it wades
  in water at least 0.4 m deep and fewer in shallower water, and fall back under
  gravity.
- A body that moves 2 m or more in one frame was placed anew and starts still.

A body that stands exactly where it stood keeps the depth it was given while the
collision world and its `UnityWorldCollisionStream.Revision` stay the same, so
a crowd that stands asks nothing. A farther wake cannot be seen: at 60 m the
camera's 55 degree view puts about 17 pixels of a 1080 pixel screen on a meter,
so the largest still ring, 1.9 m across as it fades, is about 33 pixels wide
and, lying flat on the water, a few pixels high, and a droplet one to three
pixels. A body beyond the range is not visited, so the tracker forgets it, and
it starts still when it comes near again.

One particle system draws every ring and another every droplet, with the ring
and spray materials of the configuration, so a crowd in the water costs two
draws; without the materials the component shows nothing. Neither system moves
its particles by itself, so a ring grows where it formed and only the spray gets
a velocity.

Up to eight recent rings also perturb the surface normal and foam. Each
impulse carries its position, age, heading and speed. New nearby splashes
take priority as distant ones age. The shader bends the disturbance behind
the moving body and fades it over the ring lifetime. Disabling the presenter
clears the active count.

On a sea the wakes follow the waves. The depth query also names the water body
at the feet, and `WaterSurfaces`, which the bootstrap builds from the World
scene's `WaterBody` components when the scene loads, knows how far the waves
lift each body's drawn surface: it finds the triangle of the body's mesh below
a point and lifts its corners by `WaterWaves` times the green of their colors,
as the water shader does. A wake starts at that height, and every ring on moving
water is kept by its particle seed and moved to the lifted surface each frame
until it fades. Still water costs nothing extra. The wakes are presentation
only. `WaterWakeTrackerTests` checks the tracker on a test pond, also that a
standing body asks for its depth once, `WaterWakePresentationTests` the
particle systems and the range, and `WaterSurfacesTests` the lifted surface and
the water's clock.

### Gathering

A resource node's gathering option, such as Mine, also its left-click option,
walks the player into range and opens it like any other target, and
`WorldInteractionClientController` then starts gathering through the chosen
gathering capability. It first checks that an item with a tool kind is equipped
in the Tool slot; otherwise the panel says to equip a gathering tool. The same
option while that node already gathers does nothing. The check is advisory and
passes while the inventory is still loading, because GameService checks the
required tool kind on every yield.

`GatheringClientState` applies the worker's `GatheringState` messages. `Started`
must belong to the open interaction and starts a cycle timer. `Yielded` adds the
gathered quantity and restarts the timer, and every yield calls `EnsureFullState`
with its committed item-state revision, which reloads only when the committed
change did not already patch the inventory. `Stopped` keeps the gathered count
and the worker's stop message. `Yielded` and `Stopped` may still arrive after the
interaction closed, and a `Yielded` even after `Stopped`, because a cycle in
flight still completes; it adds to the gathered count. A message for another
gathering session is ignored, but a yield still refreshes the inventory. A
session end clears the state.

While gathering, the interaction panel draws the cycle progress from the timer,
and the local body holds and swings the tool of its Tool slot, as
[Attachments, Tools, And Weapons](#attachments-tools-and-weapons) describes; other
clients learn it from the player's appearance. The worker owns every cycle and
every stop.

## Social Client

`ClientBootstrap` owns `SocialClient` across scenes. Sign-in starts
a separate ticket and WebSocket loop. A ticket that DirectoryService refuses
because the account session ended signs the client out, as
[Unauthorized Recovery](#unauthorized-recovery) describes. Sign-out cancels
the loop and drops all rows. Character selection and World transitions ask for an early
session check. The client never sends a proposed location. A snapshot
replaces the graph on reconnect, so an offline friend's old location
cannot survive the transition.

The Shard list groups visible friends by `shardId`. `SocialWindow` matches
an acceptance to the requested offer, character and World session before
calling `WorldExit`. `SocialClient` carries a one-use `ShardVisit` through
the scene change. At Character Select the visit needs no leave.
`CharacterSelectPanel` refreshes the list. The normal selection can fall
back to the first online Shard, so `CanJoinInvitation` requires an exact
match before starting `WorldJoin`. Manual changes, cancellation or opening
Social during the body countdown stop that automatic attempt. Signing out
or entering a World clears the visit.

The account's `PrivateMailbox` keeps a pending private send across scene
changes and resends its original intent on a new snapshot. Sign-out
drops the mailbox. Invalidation flags coalesce while a page is in
flight. Replies must match the open conversation and cursor. The client
acknowledges delivery for the letters received in the inbox response.
Only a focused, foreground window acknowledges read ids after layout,
as their rows enter the viewport. The composer stays in the fixed
footer when the body scrolls. Private text never enters the Shard log.

`SocialWindow` attaches to the scene's window manager. `ToggleSocial`
runs behind its typing and modal guards, including the keyboard fallback
on Character Select. The selection screen suspends its Enter and Tab
handling while the window is open. The window renders one page at a time
and keeps the search field across updates. The launcher stays centered on
Character Select and becomes a text button at the top right in the World. A page keeps its rows through presence updates while the order,
recipients, actions and pager are unchanged. Invitations, mail and confirmation
use separate views that invalidate the contact bindings. See the
[controls](GAME_FEATURES.md#social-window) and [wire contract](SERVICE_FEATURES.md#social-api).

## Chat Client

`ChatConnection` keeps up to 100 deliveries for the current connection.
`ChatHud` darkens its backdrop while the draft is focused. It filters the list
below the game notices and hands visible Say
lines to a pool of eight `SpeechBubbles`. The bubbles use the same visible
body lookup as targeting. All three text surfaces disable rich text and
control sequence parsing. The single-line field uses the window manager's
keyboard capture. Only an accepted result matching the submitted draft
clears it. See [the chat window](SOCIAL_SYSTEM_DESIGN.md#the-chat-window).

## Party Client

The channel holds pending loot choices in deadline order for the session.
The HUD shows the first stack below the party frames. It uses a local
countdown for display and waits for the server to close the choice.
Leaving a party does not clear a choice. Nameplates use the combat
state's viewer flag, so roster updates cannot move a tag.

`PartyHud` presents the latest session roster below the player frame. The
channel retains the last revision even for an empty roster and clears it
with the session. A non-modal invitation uses the current offer id.
The menu's passive invitation preserves movement and targeting. Only
members of the roster get frames, and only a visible living player can be
selected from one. The combat controller checks the same membership for
clicks, Tab, target colors and friendly abilities. Server messages remain
authoritative for both targeting and membership.

## Combat Client

Combat is server-authoritative and never predicted. `IRealtimeCombatChannel`
decodes the four server messages of the Combat family in the joined state and
raises a typed event for each: `CombatIntentCompleted`, `CombatantStateReceived`,
`CombatEventBatchReceived`, and `OwnerCombatStateReceived`; the Items-family
quantity change arrives as `OwnerItemQuantityChanged` of `IRealtimeItemChannel`. A decode failure fails
the protocol like every other control message, and so does a `CombatantState` for
an entity without reliable presence, because the worker sends it right after
every spawn of a combatant. `TrySendCombatIntent` sends a typed `CombatIntent`,
built with `RealtimeCombatIntent.CreateAttackTarget` or `CreateClearTarget`, on
the reliable ordered owner channel. The messages are in
[Combat](REALTIME_PROTOCOL.md#combat), and what the worker decides is in
[Target-Based Combat](SERVICE_FEATURES.md#target-based-combat).

`CombatClientController` is a persistent bootstrap-owned adapter that the
bootstrap initializes with the session and the combat, movement, player, and
world actor channels. Its `CombatClientState` keeps:

- One combatant state per visible player or Mob entity. A newer state revision
  replaces it, an older one is ignored, and an equal revision with different
  values is a conflict that disconnects with `combat_state_conflict`, except
  the health and the next step of a regeneration, which a state of the same
  revision sent later carries further on. The state of an entity or world actor
  is removed when it despawns, and a combatant that spawns again starts from
  the state that follows its spawn. `Combatants` lists them in the order of
  their entity ids from one list that the state keeps as they change, so the
  combat HUD and the nameplates, which read it on every combatant state, never
  sort or allocate.
- The owner's combat state from `OwnerCombatState` with the same revision rules,
  where only the server tick of a repeated revision may differ.
- The combat intents that wait for a result, keyed by operation id, at most
  `MaximumPendingIntents` (8). `TryAttackTarget` and `TryClearTarget` check only
  what must fail, such as no joined session, the character itself, or a dead
  character, and the worker validates every rule. A result completes its own
  intent in any order; a result without a pending intent of its kind disconnects
  with `combat_intent_result_mismatch`. The latest result stays readable as
  `LastIntentResult`.

Combat event batches are forwarded through `EventsReceived` in simulation order
for presentation; health always comes from the combatant and owner states. The
state clears on `SessionJoined` and `SessionEnded`, so reconnect cleanup never
compares revisions across sessions.

`AbilityClientController` is a persistent bootstrap-owned adapter for the
controlled character's abilities, initialized with the session and the combat
and movement channels. `TryUseAbility` sends an `AbilityIntent` for an ability
id on `TargetEntityId`, the selected target of the `ICombatTargetSource` that
the bootstrap hands it with `SetTargetSource` in every World scene, the scene's
`CombatTargetingController`, or on a target it is given, on the reliable
ordered owner channel. Outside a World scene, and once that scene's controller
is destroyed, there is no target; it checks only for a joined session and an id, since the worker checks
every rule and answers every use. It keeps the newest `OwnerAbilityState` as
`State` and the newest `AbilityIntentResult` as `LastResult`, raises
`AbilityCompleted` with every result, and clears both on `SessionJoined` and
`SessionEnded`. It also keeps the character's ability bar: `Bar` is the
`OwnerAbilityBar` that the worker sent last, empty with `HasBar` false until the
first of the session, and `BarChanged` tells when a bar came or a new session
emptied it. `TrySetBarSlot` sends an `AbilityBarIntent` of the whole bar the
worker sent last with one slot replaced, and `TrySetBar` sends a whole bar,
such as one where two slots traded places, so one change of the player is one
intent; the bar changes only when the worker
sends the stored one, before its answer, which `BarChangeCompleted` and
`LastBarResult` carry. One change runs at a time: while the answer to the last
one is missing, `IsBarChangePending` is true and both refuse the next
and sends nothing, because the next would start from a bar that the first may
still replace. The answer with the change's operation id, a refusal too, ends
the wait. It clears the bar, the answer, and the wait with the cooldowns. `RemainingCooldowns` turns a state into the seconds each running
cooldown has left by `CombatServerClock`, for the Debug menu's Abilities tab, and
`CooldownSecondsLeft` and `GlobalCooldownSecondsLeft` read one cooldown without
allocating, for the [ability bar](#combat-hud), which uses it for every press.
`GlobalCooldownLength` is the length of the one that runs, from the state that
brought its end, so the sweep starts full for the short one of an attack too.
`HasUnansweredHostileUse` is true while the worker owes the answer to the newest
hostile use, which may wait there for the global cooldown.
`RemainingConsumableCooldowns` and `ConsumableCooldownSecondsLeft` do the same
for the cooldown groups of consumables.

`ActionBarClientController` beside it keeps the character's action bar the same
way, from `OwnerActionBar` and `ActionBarIntentResult`: `Bar`, `HasBar`,
`BarChanged`, `TrySetBarSlot`, `TrySetBar`, `IsBarChangePending`,
`BarChangeCompleted`, and `LastBarResult`, one change at a time, cleared on
`SessionJoined` and `SessionEnded`. `AbilityBar` and `ActionBar` share
`SlotBar`, the ten slots with `With`, `Swapped`, `HasSameSlots`, and
`ToWireSlots`, and `StoredSlotBar`, the stored bar with its one pending change,
which both controllers keep; the two stay apart because each bar has its own
messages, codes, and rules for what a slot may hold. `ClientConsumables` joins them with the
consumables of `ClientAbilityCatalog` for the inventory windows: a potion's
tooltip adds its use lines from `InventorySlotPresentation.ConsumableLines`,
what it restores, its cooldown, and the time left while its group runs, and the
windows redraw once a second while a group runs, so the time left counts down.

It also follows the character's cast from the `CombatEventBatch` events of the
controlled entity and never predicts one: an `AbilityStarted` of the character
sets `IsCasting` and `Cast`, an `AbilityCast` of the ability, its target, the
batch's tick as the start, and the event's release tick. An `AbilityReleased`
or `AbilityCancelled` of the character for that ability ends it, and a cancel
also raises `CastCancelled`. A death of the caster ends the cast silently: the
worker sends the owner state that says dead before the batch that holds its
`AbilityCancelled`, so the cast is already over when the cancel arrives, and
the death overlay is what the player sees. The character's `Died` event,
`SessionJoined`, and `SessionEnded` end a cast silently as well.
`AbilityCast.SecondsLeft` and `Progress` read it by `CombatServerClock`, across
the wrap of the tick; while the clock is unknown the cast shows as just started.
`CastText` writes it for the Debug menu's Abilities tab. The controller is the
`IAbilityCastSource` that the bootstrap hands `CombatTargetingController` with
`SetCastSource`.

The worker answers a use before the owner state and the events that start its
cast, so a step in between would cancel a cast that is about to start. An
accepted `AbilityIntentResult` of an ability with a cast time, as the catalog
that the bootstrap hands `Initialize` tells, makes the cast pending:
`IsCastPending` holds until the character's `AbilityStarted`,
`AbilityReleased`, or `AbilityCancelled` of that ability, the character's death
or a dead owner state, `SessionJoined`, `SessionEnded`, or for at most
`PendingCastGuardSeconds` (1 s) of real time. An instant ability and a refused
use make nothing pending, and an event of another caster or another ability
leaves it. `HoldsWalk`, `IsCasting` or `IsCastPending`, is what
`IAbilityCastSource` gives the targeting controller; `IsCasting` stays what the
worker reported. A test hands `Initialize` a clock of its own for the guard.

`ClientAbilityCatalog` holds the compiled ability catalog that the bootstrap
resolved with the content set: the definitions in ordinal id order, the global
cooldown, and the names and descriptions from the ability text table. It
accepts only a file whose format this build reads and whose revision
`AbilityCatalogCompiler.ValidateRuntime` computes again. A catalog that cannot
load logs an error, and the bar stays empty; the client still runs.

The worker sends another combatant's state only when something other than its
health regeneration changes, so everything that shows another combatant's
health reads `CombatClientState.HealthAt(state, clock)`: the shared
`RealtimeCombatHealth.At` rule on the state at the `CombatServerClock` estimate
of the server tick, as [Combat](REALTIME_PROTOCOL.md#combat) describes, or the
state's own health while the clock is unknown. The estimate steps back a little
when a late owner snapshot arrives, so the health shown for one state never
falls back; a newer state, such as a hit, shows at once. The local player's own
health always comes from `OwnerCombatState`, which the worker still sends at
every regeneration step.

`Died` fires when an owner state says dead and the previous one did not, or
belonged to an earlier life, so it fires once per death, also when the client
joins while dead. `Respawned` fires when an owner state's life sequence advances
and the life state is alive again, also when the dead state itself was never
received. The worker then has moved the character to the World spawn with full
health. The owner's movement prediction needs no extra reset for that: the
teleport arrives as the next owner snapshot, the worker ignores movement inputs
while the character is dead and halts its path, and a reconciliation of 3 metres
or more is a hard correction that snaps the presentation to the reconciled state
instead of blending. A respawn within 3 metres of the death position blends like
any small correction.

### Combat Targeting And Approach

`CombatTargetingController` is the permanent world menu provider of combat,
created by the bootstrap in every World scene and registered with the
[World Menu](#world-menu) at `WorldMenuOrder.Combat`, before world interaction.
It owns the character's one selected target, which lives in the client only:
`TargetEntityId` is the selected target, which the target frame, the target
ring, and the abilities read, and `AttackTargetEntityId` is the target the
character attacks, which the worker owns, with `IsAttacking` while it is set.
The approach follows the attack target. Its decisions live in pure classes:

- `CombatTargetModel` holds the selected target and makes it follow the attack
  target. Attack selects its target, and Select and `Tab` while not attacking
  select without an attack. An attack request that cannot be sent, such as with
  every intent slot taken, leaves the selection on the running attack's target,
  or on the new entity when no attack runs; a request to end the attack that
  cannot be sent, from Select, Escape, or another option, leaves the attack
  running and its target selected. An attack target that becomes another
  entity, such as after an ability on a selected hostile started the attacks,
  becomes the selected target. An attack target that drops to none leaves the
  selection as it is, whether the client ended the attack or the worker did.
  `ClearTarget` reaches the worker also without an attack target while
  `HasUnansweredHostileUse` is true, so the waiting use begins no attack. The
  selection is released by `ClearTarget`, when its combatant state goes or says
  dead, when the owner state says dead, and on `SessionJoined` and
  `SessionEnded`. The controller updates the model whenever the attack target
  may have changed and once per frame, before it raises `Changed`.
- `CombatClickRules.Describe` turns each `WorldPointerPicker` candidate into a
  Mob, a player, another target, or nothing, by the authoritative actor kind.
  While the owner state says dead, combat blocks the whole menu, so a click
  neither walks, attacks, nor interacts. Otherwise `CanAttack` decides which
  targets offer `Attack`: a living Mob, and a living player only when the joined
  Shard's `ShardRules.PlayerVersusPlayer` allows it. A combatant that is not dead
  and cannot be attacked, such as another player without player versus player
  or a Mob walking home, offers `Select` (`ui/world/select`) instead, which
  selects it and sends `ClearTarget` when the character attacks another. A
  player without combat state, such as a development bot, an NPC, and an object
  offer neither. `AttackableTarget` and `SelectableTarget` make these decisions
  for one candidate, and choosing a stored option asks again, so a target that
  died or left, or a character that died, while the menu stayed open is neither
  attacked nor selected. Every other option except Examine and Invite to
  party, such as Walk here, Talk-to, or Mine, sends the `ClearTarget` intent
  when there is an attack target, ends a walk toward a friend, and keeps the
  selection; Escape while nothing of the interface is open sends the same
  intent and releases the selection. `PursuedTargetEntityId` is the selected
  target while the character attacks it or walks toward it as a friend, so it
  tells a target that the character goes for from one that is only selected.
  `IsHostile` colors the target ring and frame as hostile for a Mob or a
  player outside the party while the Shard allows player versus player.
  `CanAttack` is the Attack rule for one entity now: a hostile kind whose combat
  state the client holds and that lives, while the character lives. A Mob that
  walks home is hostile but cannot be attacked, so it is no target for a hostile
  ability, and `AttackSelectedTarget`, which the ability bar uses to walk into a
  hostile ability's range, does not attack it.
- `Tab`, the `TargetNext` action, is read by the controller while the
  character lives and `WorldInputFocus` does not hold the keyboard.
  `TabTargetRules.IsCandidate` keeps the combatants in view that the Attack
  rule allows, within `MaximumDistance` (40 m) of the character, whose center
  projects inside the camera's viewport with positive depth, and that are in
  line of sight from the character's eye, `AuthoritativeEyeHeight` above its
  root, to their center. `TabTargetRules.HasLineOfSight` is the worker's rule
  on the client's copy of the static World collision: a ray through the
  `CombatQueries` layer of the movement session's `CollisionWorld`.
  `TabTargetCycle` orders the candidates by distance, ties by entity id, and
  remembers the ones it picked: a press picks the nearest that is not visited
  and not the current target, and starts again from the nearest that is not
  the current target when none is left. A target that changed by anything
  other than `Tab` starts a new cycle in which that target counts as visited.
  While the character attacks, `Tab` attacks the new target, so the approach
  walks into range; otherwise it only selects it. The candidates and the cycle
  reuse their list and set, so a press allocates nothing once they have grown.
- `CombatTargetSelection` names the attack target the client acts on. The
  worker owns the attack target, so it is the owner state's target, except while a request is on its
  way, when it is the requested target. A confirmed request keeps its target until
  a newer owner state arrives, because the result can arrive before the owner
  state that shows it. A rejected request falls back to the owner's target and
  keeps the worker's error for the HUD. A request that its session dropped is
  forgotten.
- `CombatApproachPlanner` walks the character into range through
  `LocalPlayerController.Approach`. The range is the weapon range minus
  `RangeMargin` (0.75 m), at least `MinimumRange` (0.5 m), because the worker
  measures to the target's bounds in three dimensions while the route stops on
  the planar distance. `CombatLoadoutRules.TryGetWeaponRange` reads the weapon
  range from the item catalog for the item in the `main_hand` slot of the
  committed inventory, as the worker resolves the loadout; without a weapon the
  character does not walk, and the worker reports `WeaponMissing`. The first
  approach also stops a walk that is already in range; a character that stands
  still while the worker already reports `Attacking` makes none, since a step
  would cancel the cast or the windup. While walking, a target
  that moved more than `ReplanDistance` (1.5 m) from the planned goal gets a new
  route. While standing, the character walks again when the target stands beyond
  the weapon range or the worker reports `OutOfRange`, a margin closer than its
  measured distance, and it walks `LineOfSightStep` (2 m) closer each time the
  worker reports `LineOfSightBlocked`; a search for a spot with line of sight is
  planned. It never walks while the worker reports `Attacking`, and it starts at
  most one approach per `RetrySeconds` (1 s) by itself. Losing the target stops
  only the planner's own approach, never a walk that a newer option started.
  While the cast source holds a walk, because the character casts or a cast that
  the worker accepted has not started yet, a step would cancel the cast, so the
  planner starts no approach, also to an attack target that an owner state named
  in between, and stops its own walk, and a walk that the player ordered goes
  on; after the cast it carries on as before. The walk toward a friend holds the
  same way.

On `Died` the controller drops its requests, releases the selected target,
and stops the navigator, and on
`Respawned` it stops it again, so a path planned before the death never runs from
the spawn. The worker clears the target on death.

`CombatantViewLocator` finds the presentation of a combatant by network entity
id: the local player from `WorldSceneContext.LocalPlayer`, another player from
`WorldSceneContext.TryGetRemotePlayer`, and a world actor from
`WorldActorPresentationController.TryGetView`, with the height for health bars
and the radius of the bounds along the ground for the target ring: the
character capsule's radius for a player, and the farthest reach of the
interaction bounds from the root for a world actor.
`IsMob` and `TryGetMob` tell a Mob from a player and give its `MobView`, which
holds the level and aggression of its spawn. Approach, arrows, health bars,
nameplates, and damage numbers use it and read the presented position every
frame, so they follow a moving Mob; the worker never sees these positions.

`CombatServerClock` is the client's best estimate of the worker's current tick
for presentation: the tick of the newest owner snapshot,
`IRealtimeDiagnostics.LatestServerTick`, plus the time since it arrived,
`LatestSnapshotAgeSeconds`, plus half of `RoundTripTimeMilliseconds`, at the
movement session's tick rate. `SecondsUntil` gives the time to a tick, and
`EstimatedTick` the tick now in whole ticks, which wraps like the worker's and
is 0 while the clock is unknown. The worker keeps sending owner snapshots while
the character is dead, so the clock keeps running for the respawn countdown.
`RoundTripTimeMilliseconds` reads LiteNetLib's round trip time; LiteNetLib's
`Ping` is only half of it.

### Combat HUD

`CombatHud` in `Ui/Hud` is the permanent combat interface of a joined World, at
the Provisional level: built from the UI kit at runtime, so no scene, prefab, or
asset changes are needed, and laid out on the 1920 by 1080 reference canvas
with anchors and `UiTheme` measures, never screen pixels. What the player sees
is in [Combat](GAME_FEATURES.md#combat). It reads the combat, ability,
inventory, stat, and progression states and decides nothing that the worker
decides: a press always sends the intent, and the worker's answer shows.

It draws on one canvas in the `Hud` layer, which shares the layer's one sorting
order with no other canvas. Only the ability slots take the pointer, so nothing
else of the HUD blocks a world click. The canvas draws:

- The player frame in the top left corner, `UnitFrameView.CreatePlayer`: the
  selected character's name, its level from `ProgressionClientState`, health and
  mana bars with their numbers from `OwnerCombatState`, the attack status from
  `CombatHudPresentation.AttackStatusLabel` with `In combat`, or `Dead` with the
  respawn countdown, and the live arrow count. An idle attack has no label, so
  the frame shows no status then. It took over everything the old owner frame
  showed, without the old `Health` label in front of the numbers.
- The target frame at the top center, `UnitFrameView.CreateTarget`, for the
  selected target of `CombatTargetingController`, whether the character attacks
  it or not: its name from the view, a Mob's level, its health from `HealthAt`,
  compared every frame so a regenerating target's health rises without a new
  state, its life detail, and a border in `TargetHostileColor` or
  `TargetFriendlyColor`, made opaque by `CombatHudPresentation.Opaque`. It
  hides without a target.

Both frames use outlined text directly over the world. The player has a
numeric `LevelBadge` beside the meters. The target's `HudEdge` runs inside
the health meter. A status, detail, or
arrow line with no text gives its row up, and the frame shrinks to the rows
that remain. The health and mana numbers, the message line, and the slots' keys
and seconds use `HudText.Strong`, a TextMesh Pro outline with a dark underlay,
so they read on any tile or bar.
- `HudMessageLine`, centered above the ability bar: the newest refusal of an
  ability, an attack, or the use of an item for 2.5 seconds, then a fade of 0.5 seconds, at
  `HudMessageLine.TextSize`.
- `CastBarView`, centered above the message line at `CombatHud.CastBarBottom`,
  `CastBarView.Width` by `CastBarView.Height` canvas units: a `HudMeter` that
  fills in `CastBarView.FillColor` by `AbilityCast.Progress`, the ability's name
  on its left and the seconds left on its right at `CastBarView.TextSize`, in
  the texts of a cooldown, which it writes only when they change. It shows only
  while `AbilityClientController.IsCasting`. On `CastCancelled` it fills in
  `CastBarView.CancelledColor` and fades over `CastBarView.CancelFlashSeconds`,
  and the message line says `ui/abilities/cast-cancelled`. Its root keeps its
  place while the bar hides.
  `HudMessageLine.TextFor` names the weapon style that a `ability_weapon_required`
  ability needs, shows the messages text of a listed code through
  `ClientMessages.Text`, and shows `ui/combat/failed` for any other code, with
  the diagnostic in the log, so no code reaches the screen. It replaces the old
  line below the owner frame, which showed for four seconds.
- `WorldHealthBars` over every damaged living player in view within 60 metres:
  the local player from its owner state, other players from their combatant
  states with the health of `HealthAt` every frame, so the bar of a
  regenerating player rises and goes once the player is whole, without a new
  state. Mobs show their health on their nameplates instead.
- `FloatingDamageNumbers`, one at the target of every `Hit` event and of every
  `Healed` event that restored health, rising and fading over 1.1 seconds; on a
  Mob above the nameplate, at
  `WorldNameplates.AnchorLift` over the head plus `WorldNameplates.Height` at the
  nameplate's scale. A number keeps that place when its Mob is gone, as after a
  killing blow. `CombatHudPresentation.RisingNumber` picks the look, or
  none for every other event. `DamageNumber` turns a hit's outcome into
  the text, color, and scale: a dodge shows `ui/combat/hit-dodged` in
  `DodgedColor`, a critical hit adds `!` and draws at `CriticalDamageScale`,
  and a block wraps the number in `ui/combat/hit-blocked`. `HealNumber` writes a
  heal as `ui/combat/healed`, such as `+25`, in `HealColor`, a green, at the
  normal scale, and shows nothing for a heal on full health. Health itself
  still comes from the combatant and owner states, never from an event.
- `DeathOverlay` while the owner state says dead, with a countdown from
  `RespawnTick` and `CombatServerClock` that rounds up to whole seconds and
  changes its text only when its second changes. It is a nested canvas in the
  `DeathOverlay` layer, above every window and the dialog, so an open inventory
  or corpse view never hides it.

The health bars, the damage numbers, and the death overlay moved unchanged from
the temporary HUD that this replaced.

The same canvas holds two rows of `HudSlotBarView`, each ten
`HudSlotView`s on a transparent layout root at the bottom center: the ability bar at
`CombatHud.BarBottom` above the bottom edge, just over the experience bar, and
the action bar at `CombatHud.ActionBarBottom`, `CombatHud.BarGap` above it.
Both rows draw the same slot and shrink alike. This paragraph describes the
ability bar's slots; [the action bar](#the-action-bar-on-the-hud) shows items in
the same slot. The bar keeps
`UiTheme.SlotSize` while it fits between the screen margins and shrinks every
slot and gap by the same share on a narrower canvas. A slot's frame is its only
raycast target, so a click on a slot never reaches the World. The bar and the
Abilities window resolve the full ability id through `UiTheme.AbilityIcon`
and pass the same Sprite to the drag preview. The theme holds direct
references built from [Ability Icons](ART_PIPELINE.md#ability-icons).
If a served ability has no local art, the tile falls back to initials in
the combat style's color. A slot draws the key at `HudSlotView.KeySize`
in its top left corner, a radial sweep with the seconds left of the
ability's own cooldown at up to `HudSlotView.SecondsSize` and one decimal below 3
seconds, a sweep without a number for the global cooldown, a blue border
without mana, a red border without a fitting target or out of range, a
much darker tile when unavailable, only the frame when empty, a short flash
after a use, which lies under the seconds, and, over every state, a gold
`HudEdge` in `AbilityBarPresentation.CastingEdgeColor` on the slot of the
running cast, which `HudSlotView.SetCastMarked` sets. `CombatHud.UpdateCast`
marks it and moves the cast bar every frame of a joined World from
`AbilityClientController.IsCasting` and `Cast`, apart from the rest of the
frame, so the EditMode tests drive it without a World. Only Ready and the global cooldown
keep the tile fully bright; every state with a border also dims it. The border
is a `HudEdge` of `HudSlotView.EdgeWidth` canvas units with a dark inner
line, so it shows on a tile of its own color. Back to front, a slot holds the
icon or fallback initials, the sweep, the flash, the border, the cast mark, the
drop highlights, the seconds, and the key. `AbilityBarPresentation` holds these rules and the tenths' texts, made
once; a slot keeps its whole-second text while
that second lasts and writes its look only where the state changed, so the bar
allocates at most one short text a second while a cooldown runs. Each row owns
the one white sprite that its sweeps fill and destroys it with itself.

The model is in `Mmorpg.Client.Combat`:

- `AbilityBar` holds the ability id of each of the ten slots. `FromSlots` reads
  the slots of an `OwnerAbilityBar`, where an empty string is an empty slot,
  `With` copies it with one slot replaced, `Swapped` with two slots trading
  places, `HasSameSlots` compares two bars, and `ToWireSlots` writes it back for
  an `AbilityBarIntent`. The client never fills a bar itself: the worker owns
  the character's bar and its default. `CombatHud` fills its slots from
  `AbilityClientController.Bar` when it builds and again on every `BarChanged`,
  so the slots are empty until the first bar; an ability that the client's
  catalog lacks leaves its slot empty, and a queued use of a slot whose ability
  changed is dropped.
- `AbilitySlotRules.Evaluate` decides what a slot shows from one
  `AbilitySlotContext` per frame, the first state that holds: Empty,
  Unavailable (dead, a weapon requirement that the main hand from
  `CombatLoadoutRules.TryGetMainHandWeapon` does not meet, or an ability that
  `AbilityClientController.IsKnownNotAvailable` names), OnCooldown, NoMana,
  NoTarget or WrongTarget for a hostile ability, OutOfRange, GlobalCooldown,
  and Ready. The global cooldown comes last, as at the worker, so a press out of
  range walks in although an attack just started one. It measures the range only
  to a target that the target rule takes: a hostile one for a hostile ability,
  which `CombatHud` fills in from `CombatTargetingController.CanAttack`, so a
  Mob that walks home is the wrong target, and a friend, `TargetIsFriend` of the
  context, for a friendly ability, which otherwise lands on the character and is
  never out of range or without a target. `AbilityRecipientRules` holds that
  choice: `LandsOnFriend` and `IntentTarget`, the target id for a hostile
  ability or a friend and 0 for a heal on the character itself. It measures with
  `AbilityTargetDistance` from the character's authoritative position to an
  upright cylinder of the view's radius and height. The worker measures to a
  player's capsule and a Mob's interaction box, so at the edge the two can
  differ; the worker decides. `AbilityTargetDistance.GroundReach` turns a range
  into the distance along the ground at which the same cylinder is in range, or
  none when the height between them alone exceeds it.
- `QueuedAbilityUse` holds at most one ability that waits for the character to
  walk into range, and tells a drop, after a target change or a death, from a
  timeout.
- `AbilityClientController` remembers every ability that the worker answered
  with `ability_not_available` until the session joins or ends, or until the
  worker answers a use of it as succeeded, so its slot
  draws Unavailable instead of inviting the same press again. It never decides
  that itself: the first press always asks the worker.

`CombatHud.PressSlot`, from the keys 1 to 9 and 0 or a click on the ability bar, evaluates
the slot again for the target of that moment, as the bar does each frame, so a
target that changed earlier in the frame is the one the press decides on, and
hands the press to
`AbilityUseFlow` in `Ui/Hud`, which sends
`AbilityClientController.TryUseAbility` on the target that
`AbilityRecipientRules.IntentTarget` names and never
predicts a refusal such as `ability_not_available`. A slot that shows
OutOfRange with a hostile target attacks it instead through
`CombatTargetingController.AttackSelectedTarget`, whose approach walks the
character in, and queues the ability only when that attack runs or was sent;
when it could not be sent, nothing waits and `ui/abilities/not-sent` shows. The
queue sends the ability once the slot is in range and the character stood still
for `QueuedAbilityUse.SettleSeconds`, where a walk counts while it follows a
path and while its route is still being planned,
`CombatTargetingController.IsWalking`, so a use never comes due before its walk
starts; it drops the use silently when
`CombatTargetingController.PursuedTargetEntityId` is no longer its target, after
a change of the target, a walk click, or another order of the player, when
another slot is pressed, or when the character dies, and after 5 seconds drops
it with the `ability_out_of_range` text. A press of the slot that already waits
on the same target keeps the use and its time as they are. The approach stops at the
weapon's range, so an ability with a shorter fixed range would stop short and
drop, as [Deferred Work](ABILITY_SYSTEM_DESIGN.md#deferred-work) notes. A
friendly ability that shows OutOfRange with a friend as the target walks
instead through `CombatTargetingController.WalkTowardFriend`, an approach to
the friend's view that stops inside the ability's fixed range, without an
attack and without a change of the target, and queues the use the same way;
`CombatTargetingController.IsFriend` names a friend, a living player that the
character may not attack. `FriendWalkPlanner` in `Mmorpg.Client.Combat` owns
that walk beside `CombatApproachPlanner` and apart from it, by the navigation
intent id of its request. It measures as the slot does, with
`AbilityTargetDistance.GroundReach` to the friend view's radius and height, so
a friend above or below the character is walked closer along the ground until
the slot's measure comes within the range, less `CombatApproachPlanner.RangeMargin`;
when the height alone exceeds the range, `FriendWalkPlanner.WalkRange` gives
none, no walk starts, and `ui/abilities/not-sent` shows. While the character's
newest request is its own, it
plans the walk again when the friend moved more than
`CombatApproachPlanner.ReplanDistance` from the goal, or walked out of range
after the character arrived, at most once per
`CombatApproachPlanner.RetrySeconds`, and a cast, or a cast that the worker
accepted and has not started, stops it and keeps a new walk from starting. Any other request,
such as a move the player orders, takes the walk over, and the planner never
stops it. When the waiting use drops for any reason but its send, because the
friend died, left the view, or may be attacked, the target changed or was
released, another slot was pressed, the time ran out, or the use could not be
sent, `AbilityUseFlow` ends the walk through
`CombatTargetingController.EndFriendWalk`, which halts it only while it is
still its own request and runs; a sent use ends it without a halt. The attack
approach stops only its own walk, so it never halts the walk to a friend. A
heal on the character itself never walks. While
`AbilityClientController.IsCasting`, which the HUD hands the flow, every worker
answer would be `ability_casting`, so a press, and a queued use that comes due,
sends nothing and shows that code's text, and a press drops a waiting use. The
keys rest while `WorldInputFocus` says that the interface holds the keyboard and
while the character is dead. A click on an ability slot while
`InventoryWindows.DragCoordinator` carries a part of a stack does nothing, so
the part stays on the pointer. Every answer reaches the message line except
`ability_replaced`, which only the player's own next order brings, and a used
ability flashes its slots.

`CombatHudPressTests` drives these presses through `JoinedCombatWorld`, a
joined World of the EditMode tests with a real navigator, world menu, targeting
controller, inventory windows, and HUD, and a clock of its own that
`CombatHud.SetRealtimeClock` hands the HUD. `CombatHudSlotKeyTests` presses the
keys of both bars through the checked-in actions on the Input System's own test
fixture.

`AbilityTooltip` shows on hover with a mouse, never on touch, in the
inventory's own `InventoryTooltipView`, which `InventoryWindows.Tooltip` hands
the HUD, so it draws in the `Tooltips` layer over every window.
`InventoryTooltipView.ShowAbove` places it centered on the hovered slot with its
bottom `CombatHud.TooltipGap` above `CombatHud.TooltipFloor`, the cast bar's
place, clamped inside the screen,
and `PlaceAbove` keeps it there every frame, so it never covers a slot or a key.
It shows the name, the mana
cost, the range, for a friendly ability the line `ui/abilities/target-friendly-or-self`
from `TargetText`, the cast time or `Instant`, the cooldown, the description, and
each effect's amount from `AbilityAmounts.Range`, the worker's own formula, over
the main hand's damage range and the stat from `CharacterStatsClientState`.
A heal or damage of one number adds its parts, as `ui/abilities/heal-parts` and
`ui/abilities/damage-parts` write them, such as `Deals 62 damage (30 + 80% of
Magic Power)`; a damage range stays a range.
Without the weapon or the stat, and for a Ranged ability, whose roll adds the
arrow's, it names the formula in words; a main hand that
`AbilitySlotRules.MeetsWeaponRequirement` rejects, such as a bow for Heavy
Strike, counts as no weapon. It is built again only when the weapon or the stat
sheet changes.

The HUD's bottom pieces stand on one stack of constants: the experience bar keeps
`ExperienceBar.ReservedBottom`, the ability bar stands at `CombatHud.BarBottom`,
the action bar at `CombatHud.ActionBarBottom`, `HudSlotBarView.Height` plus
`CombatHud.BarGap` higher, the message line at `CombatHud.MessageBottom` above
the action bar, the cast bar at
`CombatHud.CastBarBottom`, and `CombatHud.ReservedBottom` is the height they
keep together, also while the cast bar hides. The centered interaction
panel stands at `CombatHud.ReservedBottom`. `HudLayout` owns the shared column
widths, gaps and Social placement. Chat sits at the lower left
with game notices immediately above. Both keep the central HUD column
clear and share a width of 240 to 620 canvas units. The experience
bar's gained-experience label starts at `CombatHud.ReservedBottom`, right of
the interaction panel, so it never draws over the bar, and rises at most
`ExperienceBar.GainReach` above it.

`HudWindowRoom` in `Ui/Hud` is the room that this stack leaves a window of the
`Windows` layer, and the inventory windows, the Abilities window, and the quest
windows all take their room from it. A window that stands over the HUD's centre
column, or closer to it than `UiTheme.WindowGap`, keeps `HudWindowRoom.Bottom`
above the bottom of the screen: `CombatHud.ReservedBottom` plus
`ExperienceBar.GainReach` plus `HudWindowRoom.BottomGap`, so it never covers the
bars, their message line, the cast bar, or a gained-experience label. A window
over chat also keeps `HudWindowRoom.ChatBottom`, the top of the chat controls
plus the gap. The higher limit wins. Other windows beside the column keep
`HudWindowRoom.SideBottom`,
`ExperienceBar.ReservedBottom` plus the gap, above the experience bar's row,
whose plate grows sideways with its texts. The column is
`CombatHud.ColumnHalfWidth` to each side of the screen's centre: the widest of
the bars at `HudSlotBarView.FullWidth`, the message line, the cast bar, and
`ExperienceBar.GainRightReach`. `HudWindowRoom.BottomOf` gives the bottom of a
window at its place on a canvas of a width, and `HudWindowRoom.MaximumHeight`
the height from `UiTheme.WindowTop` below the top of a canvas of a size down to
that bottom. `HudWindowRoom.Fit` shares the height limit and optional body
refit across the inventory and quest windows.

`AbilitiesWindow` in `Ui/Hud`, which `ClientBootstrap` adds after the HUD and
the `ToggleAbilities` action on `K` toggles through the window manager, is a
`UiWindow` of `AbilitiesWindow.Width` on a canvas of its own in the `Windows`
layer. It stands right of the center column that the interaction panel and the
bar's message line keep: its left edge `AbilitiesWindow.Left` right of the
canvas center, half the interaction panel and the game messages' column gap,
and its bottom at `HudWindowRoom.Bottom`, the bottom of a window over the
column, above the highest point a gained-experience label reaches, as
`HudWindowRoom` above describes. So the character, its fights, the bar, its
message line, the interaction panel, and the game messages stay in view and a
drag to the bar is short. It grows up to the room below `UiTheme.WindowTop`,
scrolling beyond it, and fits again when the canvas size
changes; at 1024x768 the canvas is about 1663 units wide, which leaves room for
its 460 units beside the column. Its rows, `AbilityWindowRow`, are built once when it first opens, one
per definition of `ClientAbilityCatalog` in ordinal id order: a tile in the look
of a slot, `AbilityTile`, which the slot and the dragged ability share, the
name at `AbilitiesWindow.NameSize`, and a line at `AbilitiesWindow.DetailSize`
with the cost, cast, and cooldown texts of `AbilityTooltip`. A hover with a
mouse shows the ability's tooltip through `InventoryTooltipView.ShowBeside`:
`AbilitiesWindow.TooltipGap` from the window's edge on the side with more room,
left of the window in its default place, its top level with the row's top,
lifted so its bottom stays the gap above `CombatHud.TooltipFloor`, the cast
bar's place, and clamped inside the screen, so it never covers the window, the
bar, the line, or the cast bar. The window
places it again with `PlaceBeside` every frame, so it follows a canvas resize.
Escape at the pointer level cancels a dragged ability before it closes the
window.

Drag and drop of the bars' slots lives in `Ui/Hud/AbilityDragDrop.cs` and
`SlotBarDragDrop`, apart from the item drag, whose payload and rules are
about items. `AbilityDragCoordinator`, on the HUD and handed to the window as
`CombatHud.AbilityDrag`, runs one drag of an `AbilityDragPayload` for both bars:
an ability or item definition id, the slot it left or none for a row, and the
`SlotBarKind` of the bar it belongs to, draws its `UiDragGhost` on
`InventoryWindows.OverlayRoot` in the `Tooltips` layer as the last child, over
the tooltip, cancels on a right click and on Escape, and holds the pointer
through `WorldInputFocus` while it runs, in the frame it ends, and after a
right click that cancelled it until that button is released, so its click
neither opens the world menu nor reaches a slot. `CombatHud` hands the drag to
`InventoryWindows.WatchOtherDrag`, which its `InventoryDragCoordinator` reads:
the shared `InventoryTooltipView` hides and shows nothing while either drag
runs, and `InventorySlotClicks` ignores every click while the ability drag
holds the pointer, so a cancelling right click never equips, moves, or sells
an item. The HUD's slot tooltip hides when a drag starts and shows nothing
during it. `AbilityDragSource` on a row's tile and on every
slot clears the event's `pointerDrag` in `OnInitializePotentialDrag` when it
cannot drag now, so such a press stays a plain click; an ability bar slot can
drag only while `CombatHud.CanRearrangeBar` is true, which the window sets while
it is open, and closing it cancels a slot's drag. A slot's click ignores a release
that ends a drag. `AbilityDropTarget` on every slot takes the drop; the event
system sends a release over the slot that began the drag as a click and no
drop, so the source then hands the drag to the slot under the pointer, and a
slot's drag that ends on no slot drops outside. `AbilityBarDrop.TryPlan` turns
a drop into the bar to store, and refuses without a word a payload of the other
`SlotBarKind`, so neither bar takes the other's slots or rows, from the bar the worker sent last: a row's
ability into the slot, replacing it, a slot onto another as a swap, a slot
outside as an empty slot, and nothing for a drop that changes nothing or for a
slot whose ability is no longer the dragged one. When the worker's bar changes
the slot a drag picked up, `SlotBarDragDrop.CancelStaleDrag` ends the drag.
`SlotBarDragDrop<TBar>`, one for each bar with the bar's controller calls,
error codes, and the look of a dragged slot, sends that bar with `TrySetBar`,
lights the slots of its own bar that take the drop with
`HudSlotView.SetDropHighlight`, the hovered one more strongly, and puts the busy text, or the unavailable text when no bar can be
sent, on the message line; `CombatHud` shows a refused `BarChangeCompleted`
there too. Nothing changes the slots before the worker's bar.

The EditMode test `CombatHudTests.TheHudPiecesFitWithoutOverlapAt` lays out at
1280x720, 1920x1080, 2560x1080, 3840x2160, and 1024x768 the player frame, the
target frame with its detail line, the ability bar, the action bar, which it
also checks stands `CombatHud.BarGap` above the ability bar with the same width,
columns, and centre, the message line, the cast
bar, the experience bar's plate, a gained-experience label where it starts, the
interaction panel, and the game messages panel, each canvas on the size that
its own `CanvasScaler` gives the screen, and checks that none leaves the canvas
or overlaps another. It also checks that the tooltip of the first, the second,
and the last slot of both bars stands the gap above the cast bar inside the
canvas, that the keys, the carried counts, the message line, and the cast
bar draw at 12 screen pixels or more, and that on an action slot the drawn
characters of two-digit seconds touch neither a three-digit count nor the key
`S0` and stay on the slot.
`AbilitiesWindowTests.TheWindowFitsBesideTheCentreColumnAt` checks at the same
sizes that the open window stands right of the column inside the canvas, below
`UiTheme.WindowTop`, and clear of the frames, the bar, the message line, the
cast bar, the interaction panel, the game messages, and the full rise of a
gained-experience label, that its rows show whole at 12 screen pixels or more,
and that the tooltip of the first and the last row stands inside the canvas,
the gap left of the window, and clear of the window, the bar, the message line,
and the cast bar.

#### The Action Bar On The HUD

`ActionBarHud` in `Ui/Hud` runs the action bar's row for `CombatHud`, from
`ActionBarClientController`, the `InventoryClientController`, and a
`ClientConsumables` of its own. A slot shows the item that the worker's stored
bar names there, through `HudSlotView.SetItem`: the item's icon from the item
catalog, or its initials without one, its key `S1` to `S0` from
`ActionBar.KeyLabel`, S for `Shift`, because the HUD's fonts have no glyph for
`Shift`, and with `HudSlotView.SetCount` how many the character carries, also
0, at `HudSlotView.CountSize` in the bottom right corner. A slot with a count
keeps the band below `HudSlotView.CountTop` of its height for the count and
draws the cooldown's seconds right-aligned above it, right of
`SecondsLeftOverCount` of its width, so the seconds touch neither the count
nor the key at any slot size; a slot without a count, the ability bar's, keeps
its seconds centred over the slot.
`InventoryClientState.CarriedCount` counts the stacks of the definition in the
inventory and the equipped Bag, the carried containers, as the windows show
them with their predictions, without allocating; the counts refresh on the
inventory's `Changed` and on `BarChanged`. `ActionSlotRules.Evaluate` decides
a slot's state: Empty, Unavailable while dead or when the character carries
none, which turns the slot grey and dark and keeps its item, OnCooldown while
the item's cooldown group runs, from
`AbilityClientController.ConsumableCooldownSecondsLeft`, so every slot of a
group sweeps together, and Ready. The bar allocates at most one short text a
second while a cooldown runs, as the ability bar does.

`CombatHud` reads `LocalPlayerInput.ActionSlotPressedThisFrame` and hands the
press to `ActionBarHud.Press`, as a left click on a slot does. A slot whose item
the character carries none of shows the `item_not_carried` text on the message
line and sends nothing. Every other press calls
`InventoryClientController.TryUseDefinition`, the same queued Use operation as
`TryUse` without a stack, so the worker's answer, a running cooldown too, comes
back through `CompleteRefusedUse` and `UseCompleted` to the message line like
a use from the inventory. A click while the inventory carries part of a stack
on the pointer drops it on the slot instead, as a drag would.

Every slot has an `InventoryDropTarget` on the inventory's drag, configured once
`InventoryWindows.DragCoordinator` exists.
`InventoryWindows.TryGetDraggedDefinition` names the definition of a dragged
item from any window, the Bank and a corpse too. `ActionBarHud.AcceptsDefinition`
takes a consumable of `ClientConsumables` and refuses anything else with
`ui/action-bar/not-consumable`, which the windows show in the game messages;
`PlaceDefinition` asks for the bar the worker sent last with the slot replaced,
and the item stays where it was. The slots move, swap, and empty through their
own `SlotBarDragDrop<ActionBar>` while `InventoryWindows.IsAnyOpen`. A refused
bar change shows its code's text on the message line. A hover with a mouse
shows the item's tooltip above the bars, as the ability bar's tooltip stands:
`InventorySlotPresentation.BuildDefinitionTooltip` with the carried count and
the use lines, built again only when the count or the whole seconds of the
cooldown change. `ActionBarHud.TooltipSeconds` takes those seconds from the
item's cooldown group whatever the slot shows, so the time left also shows
while the slot draws Unavailable, such as while the character is dead. The tooltip view is the windows' shared one, and
`InventoryWindows.Refresh` with every window closed hides only a tooltip that a
slot of the windows shows through its `InventoryTooltipTrigger`, so a slot of
either bar keeps its tooltip through an inventory change, such as a use.
`ActionBarHudTests` cover the slots, the counts, the keys, the cooldown sweep
and its allocations, a press, the placing of a definition, and the moves.
`ActionBarInventoryBridgeTests` run the bars with real `InventoryWindows`: the
tooltip of an action slot and of an ability slot through an inventory change, a
consumable dragged from the Permanent Inventory onto a slot, a refused item, a
Bank item's definition, a click with a carried part, the highlight after a
cancelled drag or carry, and that a slot drags only while a window is open and
a running drag ends when the last one closes. The PlayMode test `ActionSlotKeyPlayModeTests` presses
the keys through the Input System's `InputTestFixture` on the checked-in
actions: `Shift` held and then a digit is the action slot only, a plain digit
the ability slot only, and a digit held before `Shift` no action slot.

### Combat Presentation

The projectiles are temporary presentation. Every object is created at runtime,
so no scene, prefab, or asset changes are needed. What the player sees is in
[Combat](GAME_FEATURES.md#combat).

`TargetRingPresentation` in `Mmorpg.Client.Combat` is replaceable presentation
that the bootstrap adds to every World scene. It draws a flat, collider-free
ring mesh that it builds in code under the selected target's view in
`LateUpdate` at `PresentationExecutionOrder.GroundMarkers`, `GroundOffset`
(4 cm) above the ground point, with an outer radius `Margin` (0.15 m) beyond
the bounds' radius from `CombatantViewLocator` and at least `MinimumRadius`
(0.5 m), `BandWidth` (0.12 m) wide. It casts and receives no shadow. Its
material is a copy of the client configuration's transparent unlit water ring
material, or of the runtime primitive material without one, with a white base
map, no culling, and `UiTheme.TargetHostileColor` or `TargetFriendlyColor` by
`CombatTargetingController.IsHostile`. It hides without a target and while the
target's view is hidden, and rebuilds the mesh only when the radius changes.

`CombatDeathPresentation` plays the selected fall on every player who dies in
view, as described in [Locomotion](#locomotion). Creatures with their own
clips play their own `Death`.

`CombatProjectilePresentation` in `Mmorpg.Client.Combat` presents every attack
event. For `AttackStarted` the attacker's body plays its weapon's attack clip,
timed by `CombatProjectileRules.SecondsUntilRelease`, the seconds from the
event's batch tick to its release tick, so the clip comes to its release as the
batch of the release arrives; `CombatProjectileRules.PlayAttack` hands the body
the event's `AttackHand`, so an attack of a dual wielder's `OffHand` plays the
off hand's weapon's clip mirrored. An archer's `Ranged` attack gets a shot:
while the drawing hand holds the string, an arrow lies on it, and once the bow
looses it waits there for its release, briefly. `AttackCancelled` ends the clip
and takes the arrow away. For `AbilityReleased`, as a placeholder until
abilities have presentations of their own, `CombatProjectileRules.PlayAbility`
plays the caster's attack clip of the event's style with the main hand,
unmirrored, striking at once, whatever ability the event names, and a `Magic` or
`Ranged` ability whose impact tick lies after its batch tick, the release, flies
the projectile of an attack of that style as below, always from the weapon's
launch point, since an arrow on the string belongs to the attack's shot, until
its impact tick; a `Melee` ability flies nothing. `AbilityStarted` and
`AbilityCancelled` play nothing here; the caster's own cast bar follows them, and
the cast ends as the `AbilityReleased` arrives, not at its impact tick. For
`AttackReleased` the body looses, a
creature with clips of its own bites, and for an event whose impact tick lies
after its batch tick, so not for a Mob bite, a projectile flies from the
attacker to the target: for a `Ranged` attack the arrow, from the string where
it lies or else from the weapon's launch point, the model `ClientConfig` names
for every weapon that shoots arrows, and for a `Magic` attack a bolt of three
emissive spheres that leaves from the weapon's launch point, such as the staff's
crystal, when the thrust of `Cast` carries it forward. It follows the target and
lands at the impact tick by `CombatServerClock`; a projectile that already
landed is not drawn. A target that jumps more than 10 m in one frame, such as
the own character through a transition, takes the projectile along on the side it
came from, and toward a target that left the view it flies on to where that was
last seen. The component runs its `LateUpdate` after the bodies posed and drew
their strings, `PresentationExecutionOrder.Projectiles`.

`FloatingDamageNumbers` shows the hit of a projectile whose target left the view
during the flight where the target was last seen, within 64 m of the player. So
a shooter sees the hit on a character that went through an opening, and none
from a place that it left itself.

The equipped ammunition slot of the Equipment window shows the live arrow
count from `OwnerCombatState` when its `AmmunitionItemInstanceId` names the
equipped stack, and the committed quantity otherwise, through
`CombatLoadoutRules.DisplayedAmmunitionQuantity`. A live count that differs from
the committed quantity always shows, even 0 or 1, and the tooltip says how many
are left. The drawn slot updates in place when that count changes, so a shot
never redraws the panel or cancels a drag.

### Figures Beyond The Detail Radius

The worker sends a figure beyond 70 m, as
[Detail Radius](SERVICE_FEATURES.md#detail-radius) describes, only the newest
combatant state, look, and world actor state once a second and no attack or
hit, but a death, a life state, and a world actor's active flag at once. The
client needs nothing of its own for that, because none of its presentation
waits for an event that may not come:

- An `AttackStarted` plays the attack clip once to its end, and the bow looses
  at the clip's release time, whether or not its `AttackReleased` or
  `AttackCancelled` arrives; the arrow on the string goes at the latest 5
  seconds after the start. An `AttackReleased` without its start looses and
  flies as usual, and a body that plays no clip only looses.
- A projectile flies until its impact tick and goes; no `Hit` removes it, and
  a `Hit` without its release draws no projectile. A damage number comes only
  from a `Hit`, so a figure beyond 70 m shows none.
- Health comes from the newest combatant state with `HealthAt`, so a lower
  health without its hits simply shows, and a figure that comes within 70 m
  shows its current health at once, since the worker sends what it missed at
  that moment. The health bars and nameplates reach only 60 and 40 m from the
  camera, so they show figures within the detail radius but for a camera far
  behind the character, where a bar may lag up to a second; the target frame
  shows the client's own target, which is always in detail.
- The death pose follows the combatant state's life state, which goes at once
  at any distance, and so do a respawn and a Mob that gives up the fight.
- The tool in hand and the gathering swing follow the newest look, so they end
  at most a second late beyond 70 m.
- A Mob's rest pose settles the snapshots as
  [World Actor And Interaction Client](#world-actor-and-interaction-client)
  describes. The worker holds a rest pose back from a viewer beyond 70 m while
  the Mob walks again, so a late rest pose never pulls a walking Mob back.

### Text And Fonts

Every text of the client is TextMesh Pro: the panels, the HUD, the menus, the
entry screens, the world labels, and the signs of the development Worlds. The
legacy uGUI `Text` renders a bitmap font that blurs when its canvas scales, so
the client has none.

- TextMesh Pro's Essential Resources are in `Assets/TextMesh Pro`: the shaders,
  the LiberationSans font file, and `Resources` with `TMP Settings`, its default
  font, sprite and style sheets, and line breaking rules. TextMesh Pro loads
  `TMP Settings` from that folder itself, so it is the client's only `Resources`
  folder.
- The default font in `TMP Settings` is the project's UI font,
  `Assets/Art/Fonts/LiberationSans UI SDF.asset`: LiberationSans sampled at 48
  points with a padding of 10 in a 1024 by 1024 SDFAA atlas, static, with the
  printable ASCII and Latin-1 characters, so `å`, `ä`, and `ö` are in it, the
  dashes, quotes, bullet, ellipsis, and per mille sign, and TextMesh Pro's
  dynamic `LiberationSans SDF - Fallback` for every other character. A
  character that reaches the dynamic fallback in Play Mode, such as the ellipsis
  that the Unity CLI's Play Mode overlay draws, changes the fallback asset on
  disk, so the UI font holds every character the client and the Editor draw. Its distance field is about twice as wide for its size as that of
  TextMesh Pro's own `LiberationSans SDF`, so a 12 to 14 pixel label still gets
  an outline of about a pixel. A static atlas never changes while the game runs,
  so Play Mode leaves the asset as it is. To make it again, use `Window >
  TextMeshPro > Font Asset Creator` with Source Font File `LiberationSans`,
  Sampling Point Size 48, Padding 10, Packing Method Optimum, Atlas Resolution
  1024 by 1024, Character Set Unicode Range (Hex) `20-7E,A0-FF`, and Render Mode
  SDFAA, then set the asset's Atlas Population Mode to Static and its fallback to
  `LiberationSans SDF - Fallback`, and run `MMORPG > Tools > UI > Build UI Fonts`,
  which adds the punctuation.
- The permanent windows draw with the theme's fonts: Cinzel for titles and
  headings, and Alegreya Sans with its bold face for everything else. Both are
  SIL Open Font License fonts in `Assets/Art/Fonts/Cinzel` and
  `Assets/Art/Fonts/AlegreyaSans`, each with its `OFL.txt`.
  `MMORPG > Tools > UI > Build UI Fonts` (`UiThemeBuilder.BuildFonts`) makes their
  static assets again from the font files with the same settings and characters
  as the UI font, which is their fallback. It widens a space to at least a quarter
  em, since Alegreya Sans draws a sixth of an em, which closes up words at UI
  sizes, and links the bold face in the regular asset's font weight table, so
  `<b>` draws the real bold. `UiThemeTests` pins that every UI font is static and
  holds these characters.
- `WorldLabels` creates every text drawn over the world, such as nameplates and
  damage numbers: TextMesh Pro's default font, no wrapping, no raycast, no rich
  text, and one shared material, the font's own with a black outline of 0.3 and
  a face dilation of 0.15. Outline and dilation together stay within the font's
  distance field, or every letter shows a dark box. The outline is a shader
  feature of the mobile SDF shader; TextMesh Pro's own outline preset in its
  `Resources` folder keeps that variant in every build.
  `WorldLabels.FontSizeForCapHeight` gives the font size whose capitals and
  digits have a given height.
- `UiFactory` builds flat panel labels as wrapping `TextMeshProUGUI` elements
  and every field as a `TMP_InputField` whose text and placeholder sit in a
  masked `Text Area` inset from its edges, which also bounds the caret and the
  selection. A text over the world, such as the combat message, the death
  overlay, and the world menu's hover text, uses the outlined material of
  `WorldLabels` instead of a uGUI `Shadow`, which TextMesh Pro ignores.
- TextMesh Pro measures a text only while it is active: under an inactive
  parent, `preferredWidth` and `GetPreferredValues` return the width of a
  fraction of the text. Activate a text before anything reads its size, as the
  world menu does with its rows and the inventory tooltip with its label.
- `WorldLabelTests` pins the default font, its settings and characters, the
  outlined material, the build variant, and the digit height of a label.
  `LegacyUiTextTests` fails on a client type that holds a uGUI `Text`,
  `InputField`, or `Font`, on client code that creates or finds a uGUI `Text`
  or `InputField` or loads the legacy runtime font, and on a scene or prefab
  that contains either component.

### Mob Nameplates

`WorldNameplates` in `Mmorpg.Client.Ui` draws a nameplate over every living Mob
within `NameplatePresentation.MobRangeMetres` (40) of the local character: the
display name over a 13 pixel health bar, the health as `current/maximum` in the
bar, and the level to the right of it, its digits as tall as the bar. Its texts
are `WorldLabels`, centered on the bar by their geometry. It is not temporary:
its rules are the foundation for every world label, and only its look waits for
the final interface art.

- Data: it keeps the entity ids of the combatants in view, read from
  `CombatClientState.Combatants` on `Changed` instead of every frame, and each
  frame reads the combatant state by id and shows the health of `HealthAt` at
  the server clock, so a health that a state says rises by itself slides up
  without a new state. `CombatantViewLocator.TryGetMob` gives
  the Mob's view, whose `Level` and `Aggression` come from the
  `WorldActorSpawn` through `WorldActorClientEntry`. A Mob without a combatant
  state, a hidden Mob, and a dead one show nothing.
- Color: `NameplatePresentation.MobHealthColor` is red for `Aggressive` and
  yellow for `Defensive`. A `Passive` Mob shows green. Unknown values show red. The level shows in
  the theme's `MutedTextColor` when `NameplatePresentation.GivesNoExperience`
  says the Mob is at or below the progression's
  `HighestMobLevelWithoutExperience`, read every frame from the
  `ProgressionClientState`, so it follows a progression at once; before the
  first progression no level is muted.
- Slide: every nameplate owns a `NameplateHealthSlide` that slides the shown
  health to each new value over `NameplatePresentation.HealthSlideSeconds`
  (0.3), easing out, and on from where the bar is when a value arrives mid-slide.
  The first value and a new maximum show at once. Texts change only when the
  shown whole number does, so a frame allocates no strings.
- Pooling: nameplates belong to an entity while it shows and go back to a pool
  when it dies, despawns, or leaves the range, so a Mob that returns shows its
  health at once.
- Placement: the bottom of the nameplate sits `AnchorLift` (0.35 m) above the
  top of the Mob's interaction bounds, projected after the camera moved. The
  nearest nameplate is the last sibling, so it draws over farther ones; of
  equal distances the one shown first, of the lower entity id, comes first.
  `StableListSort` orders them, so a frame allocates nothing, which
  `NameplateTests` checks.
- Size: `NameplatePresentation.MobNameplateScale` scales a nameplate around its
  bottom edge with the distance from the local character, from `FarScale` (0.55)
  at the edge of the range to full size within `FullSizeDistanceMetres` (10).
- Canvas: its own screen-space canvas in the `WorldNameplates` layer, below the
  combat HUD, so damage numbers and frames draw over it. Nothing on it takes a
  raycast.

## Progression Client

The client shows the character's level and experience and never computes one:
every value is what `RealtimeOwnerProgressionChanged` carried, as
[Progression](REALTIME_PROTOCOL.md#progression-messages) describes.
`ProgressionClientState` in `Mmorpg.Client.Networking` holds it for the World
session. The bootstrap creates it with the progression channel, the realtime
session, and the client session, before the controllers, and passes it to the
inventory and quest controllers, the inventory windows, the nameplates, the
Admin menu, and the three progression components below.

- Before the first progression of a session it holds only the level of the
  selected character from `CharacterResponse.level`. Every `ProgressionChanged`
  replaces it and raises `Changed` once with the message. A join and a session
  end forget the progression and raise `Changed` with null, and the level it
  reached stays as the fallback, so a restored connection never shows the
  character list's older level. Another account or character starts over from
  its own `CharacterResponse.level`, and a newer character list of the same
  character sets it. `Level` is the progression's level, or the fallback.
- `InventoryClientState.CharacterLevel` and `QuestClientState.CharacterLevel`
  read it, as [Predicted Operations](#predicted-operations) and
  [Quest Client](#quest-client) describe. The Equipment window shows it over
  the paper doll and changes the line in place on every change, so a level-up
  never redraws the window or cancels a drag.

What the player sees is in
[Level And Experience](GAME_FEATURES.md#level-and-experience). Three runtime
components of `Mmorpg.Client.Ui`, in `Scripts/Ui/Progression`, show it, and
`ExperienceBarPresentation` holds their rules as pure functions: the fraction,
the texts with the invariant thousands separators of the gold amounts, and when
a change shows a gain or a level-up, never for the `Snapshot` after a join and
never for a level that an admin tool lowered.

- `ExperienceBar` is the canvas of the `ExperienceBar` layer, built on the
  [UI Kit](#ui-kit-and-theme): the bar at the bottom centre, `ScreenMargin`
  above the edge, the theme's `ExperienceBarWidth` by `ExperienceBarHeight`
  from its `MeterTrack` and `MeterFill` in `ExperienceColor`, the level left of
  it in the title font at `ExperienceLevelSize`, and the numbers right of it in
  `TextColor` at `LabelSize`. Both use `HudText.Floating`. The invisible layout
  plate reserves 10 px beside the texts and 6 px above and below the row. The
  texts take their preferred widths and the plate hugs them, measured again
  whenever a text changes, while the bar stays at the screen's centre; the
  plate's top stays below `ExperienceBar.ReservedBottom`.
  `ExperienceBarFill` moves the fill to each new value over 0.4 s, easing out,
  and on a level-up first runs to full and then from empty. A gain shows a
  pooled label at `LabelSize` plus 3 over the bar's right end that rises 28 px
  and fades over 1.4 s; at most four show, and a fifth replaces the oldest. The bar shows while the
  state has a progression, and nothing on it takes a raycast.
  The ability bar of the [combat HUD](#combat-hud) stands just above the
  row, and `TemporaryWorldInteractionPanel` at the bottom centre and
  `TemporaryGameMessagePanel` at the bottom left stand above the ability bar,
  the action bar, the message line, and the cast bar, at `CombatHud.ReservedBottom`, so none covers the
  plate, also on a 4:3 screen where the plate reaches the message panel's
  width; `ClientBootstrapPlayModeTests` pins both.
- `LevelUpBanner` is the canvas of the `LevelUpBanner` layer: `Level up` in the
  theme's `TextColor` over the new level in the title font at 46 points, in
  the upper third of the screen, faded in over 0.2 s, held for 2.2 s, and faded
  out over 0.6 s through a `CanvasGroup`; a newer level-up starts it over. It
  hides when `ExperienceBarPresentation.BannerFinished` says its whole time
  passed, never for an opacity of 0, which it starts at.
- The gain labels and both banner texts have a dark outline from `HudText`:
  `outlineWidth` 0.2 and black at 0.85 alpha on each text's own material
  instance, with the outline keyword of the mobile SDF shader on, since the
  outlined material of the world labels belongs to the default font.
- `LevelUpEffects` plays the world effect: 90 bright golden motes, 0.09 to
  0.18 m, that leave a ring of 0.55 m around the feet in a burst over the
  first 0.5 s, `MotesEmittedBy`, and each rise to about 2.4 m over 1.8 s,
  fading out in the last third, from a code-built particle
  system in the style of the [Water Wakes](#water-wakes) and with the water
  spray's particle material of the configuration. It plays on the controlled
  character for a level-up of the state, and on the character an
  `EntityLeveledUp` names when `CombatantViewLocator` shows it; an entity it
  does not show is ignored. Each character that plays it takes a pooled system
  that follows the character in local space and goes back when its motes are
  gone or the character is.

`ProgressionClientStateTests`, `ExperienceBarTests`, and
`TemporaryAdminProgressionTabTests` in `Tests/EditMode/Progression` pin the
state, also on a sign-out and a join, the rules, the bar and banner over a
state, when the effect plays, through `LevelUpEffects.UseCharacters` in place
of the combatant views, and the Admin tab, also a session that ends before its
answer. `QuestClientTests` pins that the quest controller follows the level, and
`InventoryWindowsPlayModeTests` that the Equipment window's level line follows
a progression change in place.

## Quest Client

The client shows quests and never decides one: the servers check every action,
as [Quest System Design](QUEST_SYSTEM_DESIGN.md#authority) describes.
`Mmorpg.Client.Quests` holds the state and the rules it reads, and the quest
windows in `Mmorpg.Client.Ui` present it.

- `ClientQuestCatalog` reads the resolved `core.quest-catalog.json` through the
  camelCase `QuestCatalogJsonDocument` of the WorldData package, which Unity's
  `JsonUtility` needs, and accepts it only when `QuestCatalogCompiler.ValidateRuntime`
  computes the same fingerprints and revision. It then replaces the texts of
  its copy with the text catalog's, as [Content Text](#content-text) describes.
  `QuestsGivenBy` lists the quests of one giver by title, so the dialog and the
  marker of an NPC never walk the whole catalog.
- `QuestClientController` reads `GET /api/characters/{characterId}/quests` when
  the character joins, up to three times, and refuses a log of another quest
  catalog revision with `quest_catalog_update_required`, whose text asks the
  player to enter the World again. It applies every
  `QuestLogChanged` whose previous revision is the log's; a change the log
  already holds is stale, and one after a gap, or one with `ReloadRequired`,
  reads the log again. A change with `ReloadRequired` also reads the whole
  inventory again through `IInventoryOperationQueue.RefreshFullState`, because
  the change it stands for, such as a turn-in behind lost answers, may have
  moved items. Changes that arrive during a read wait and follow it in
  revision order. When all three tries of a read fail, `QuestLogRetry` reads it
  again after 2 s, doubling up to 30 s; a quest change or an opened quest dialog
  reads it at once. The pending quest intent and the refusal of the last one end
  with the session and with a change of character.
- `QuestClientState` keeps the active quests with their current step and the
  stored progress of the step's counted objectives, the completion counts, and
  the character's level, which `QuestClientController` sets from the
  [Progression Client](#progression-client) with `SetCharacterLevel`, so a
  level-up changes the offers and markers at once and keeps the log. It raises
  `QuestsChanged` with
  each quest a change touched, before and after. A catalog that is
  invalid leaves it `Failed` with the reason for every character, and the quest
  windows show that reason instead of reading quests.
- `QuestProgress` counts a collect objective by the carried items, as
  `QuestCarriedItems` counts them from the confirmed inventory: the permanent
  inventory and the equipped Bag, an ordinary item without an active policy and
  a quest item with a `quest_grant` policy. The client does not see which quest
  a lineage names, but a quest item belongs to one quest, so each of its quest
  grants carries that quest's lineage.
- `QuestDialogEntries` lists what an NPC can do for the player now: ready quests
  it completes, talk-to and deliver objectives that name it, the quests it gives
  that `QuestRules.Evaluate` allows, start items of its quests that the player
  owns nowhere the inventory shows, carried, equipped, in the Bank, or in
  Recovery Storage, and active quests it completes later.
  `QuestDialogEntries.CanHandOver` holds a delivery back until the player
  carries the whole count, which the dialog's `Hand over` hands over at once.
- `QuestRewardFit` checks a turn-in's rewards by the rules GameService places
  them with: the turn-in takes the collect objectives' items and removes the
  quest's other quest items first, then each reward tops up carried stacks
  without a policy and takes a free slot that accepts it, matching specialized
  Bag slots, the permanent inventory, then general Bag slots; the carried weight
  must end within the hard cap and the balance within its maximum. Which stacks
  a collect objective empties is GameService's choice, so every slot that one
  could empty counts as free for any reward, and the check refuses only what
  GameService would refuse too.
- `QuestMarkers` derives the marker over an NPC from its dialog entries, the
  most urgent first: a yellow `?` for a ready quest, a talk-to objective, or a
  delivery the player can hand over, a yellow `!` for an offer or lost start
  items, and a grey `?` for a quest in progress or a delivery without enough
  carried. When none of these waits, a quest that the NPC gives and that
  `QuestRules.Evaluate` holds back only for the level shows a grey `!`.
- `QuestNotices` writes the game messages of a committed change: an accepted
  quest, counted progress such as `Frostwolves slain 3/5`, a step that moved on
  after the full counts of the objectives the change finished, and a completed or
  abandoned quest. `QuestClientController.QuestDropped`
  passes on every `QuestDropInCorpse`, and `QuestNotices.ForDrop` writes it as
  `Frostwolf dropped 2 x Wolf Fang for Pelts and Fangs.` `QuestProgressWatcher` follows every
  quest change and every inventory change and writes the progress that carried
  items make, such as `Wolf Pelts 2/3`, and a quest that became ready to turn in,
  whatever made it ready, once. A load of the quest log starts it over without
  messages, and so do the carried items of an inventory that loads after the
  log, since the player carried them before. `QuestNoticeFeed` connects both to
  the quest state and the inventory and starts from them as they are when it is
  created, which the quest windows do after a login loaded the log, so the first
  change after that tells as much as any later one.

`QuestLogModel` lists the active quests by title with the current step's
objectives and whether each is ready, and the completed quests with their
counts, for the quest log and the tracker. `QuestClientController.TryAbandon`
sends a `QuestIntent` to abandon an active quest, one at a time; the quest
change and the removed items arrive before its result, whose refusal the log
shows, and a committed result with an item revision brings the inventory up to
it.

Choosing the `quests` capability raises
`WorldInteractionClientController.QuestCapabilityOpened`, and `QuestWindows`
opens the quest dialog for the NPC of the open interaction and clears the
message of an earlier interaction action. The dialog stands at the screen's
left edge, or beside the Equipment window while that is open, because the
Equipment window stands there too. The dialog and the log start at
`UiTheme.WindowTop` below the top of the screen and grow down at most to the
bottom that [`HudWindowRoom`](#combat-hud) gives each its place, like the
inventory windows, and their bodies scroll beyond it. `QuestWindows` hands
`HudWindowRoom.MaximumHeight` to both after every placement, since a window's
bottom depends on where it stands, and again when the size of its canvas root
changed since the last fit, which it checks when a quest window opens and every
frame while one is open; an open window then fits its body to the new room. At
1920 by 1080 the dialog at the screen's edge stands beside the HUD's centre
column and grows down to `HudWindowRoom.ChatBottom`, while the log beside it,
and the dialog beside an open Equipment window, stand over the column and end
at `HudWindowRoom.Bottom`. `QuestWindowFitTests` in `Tests/EditMode/Quests`
opens a quest log and a quest dialog whose text is longer than any screen at the
canvas sizes of 1920x1080, 1920x1200, 2560x1080, and 1024x768 and checks that
each window stands inside the canvas below that top, ends at the bottom of its
place, above the bars where it stands over the column, and scrolls the rest,
and that the dialog and the log keep the bottom of their new places when an
Equipment window opens and closes. The dialog and the log stand on the window
manager's stack in the `Windows` layer with the inventory windows, so the newest
of them draws on top, and the quest canvas itself draws only the tracker.
The dialog lists the entries; an entry shows its text, the line of
`QuestDialogEntries.RecommendedGearPowerText` below it, which is empty for a
quest without a recommended Gear Power and then adds nothing, the
current step's objectives, an offer through `QuestProgress.OfferedObjectives`
with the carried items of its collect objectives, and the rewards, with `Accept`, `Complete` after a
reward choice, `Continue`, `Hand over` once enough is carried, or `Ask again`.
`Complete` also waits while `QuestRewardFit` says the rewards cannot fit, and
the dialog says why in red. Each action goes through `TryExecuteQuestAction`
with the quest, objective, and reward choice, and the dialog follows the quest
log the change patches. A rejection shows its message in the dialog, and the
dialog closes with its interaction. The temporary interaction panel's `Quests`
button opens it again.

`QuestWindows` also owns the quest log, `QuestLogWindow` beside the dialog,
which the `ToggleQuestLog` action on `L` opens and closes through the window
manager unless a text field has focus and which shows only the refusals of
abandoning. `QuestTracker` reuses unframed rows below Social, with wrapping
plain text and a right-aligned `QuestObjectiveLine.Counter`. It takes no
raycasts and keeps its lines while the same character's log is read again. `Abandon` asks in the window manager's dialog, which an Escape closes
alone; the next Escape closes the newest window, which may be the log. Escape
closes the quest dialog and leaves its interaction open.

The tracker records the carried counts read by all active objectives, including
quests beyond the visible lines. Inventory notifications only rebuild the log
and tracker when a recorded count changes. Quest state changes always renew
the counts. An open NPC dialog still checks the entire inventory for offers
and reward capacity.

`WorldQuestMarkers` draws the markers over the NPCs within 40 m as TextMesh Pro
world labels on a canvas of its own in the `WorldQuestMarkers` layer, just above
the nameplates', and nothing on it takes a raycast. It runs at
`ScreenAnchoredInterface`, after the camera moved, places each marker 0.3 m
above the NPC's interaction bounds, and shrinks it with distance like a
nameplate. It reads the actor definition id from each `NpcView`, derives that
NPC's marker once, and keeps it until the quest state or the inventory changes,
so a frame derives nothing and rebuilds no text mesh.

## Test Architecture

The client has one EditMode test assembly, `Mmorpg.Client.EditModeTests` in
`Assets/Tests/EditMode`, and one PlayMode test assembly,
`Mmorpg.Client.PlayModeTests` in `Assets/Tests/PlayMode`. Their folders and the
namespace rule are in [Folder Layout](#folder-layout).

- **Where a test goes.** A new EditMode test goes into the folder of the area it
  tests, beside the tests of that area. Decisions live in pure classes, such as
  the combat rules, the world menu builder, the target advisors, the inventory
  prediction, the locomotion rules, and the blink schedule, so EditMode tests
  cover them without a scene. EditMode tests also check authored assets, such as
  the player prefabs, the input actions, the World scenes, the body prefabs and
  catalogs, and the Addressables settings. PlayMode tests cover what needs the
  running bootstrap or a real body: the bootstrap and its controllers, a World
  scene loaded through Addressables without a joined session, the inventory
  panel drawn from a committed snapshot, the LoginMenu and CharacterSelect
  screens against an unreachable DirectoryService, real bodies dying and closing
  their eyes, using tools, and attacking, the world actor presentation applying
  the change of one actor to its view alone, and a World scene that keeps its
  player across a lost connection and the join that restores it, on the hub of a
  `ScriptedRealtimeTransport`.
- **Fixtures.** Tests never depend on the layout of a development World:
  `FixtureCollisionWorld`, `FixtureItemCatalog`, and `FixtureWorldActorContent` in
  `Tests/EditMode/Fixtures` provide test-owned collision, items, and actors; see
  [World Layout Fixtures](../tests/README.md#world-layout-fixtures). Tests that
  check the development Worlds themselves name them.
- **Shared sources.** The files in `Tests/Shared`, the test assembly
  `Mmorpg.SharedTests`, compile into the Unity tests and the .NET tests, so
  every runtime runs the same cases.
  `Mmorpg.Shared.Tests` compiles all of them and `Mmorpg.Tools.Tests` the
  protocol goldens; the protocol goldens are described in
  [Realtime Protocol Goldens](../tests/README.md#realtime-protocol-goldens).
- **Realtime hub.** The tests in `Tests/EditMode/Networking` pin what
  `RealtimeSimulationClient` and its parts do through `FakeRealtimeTransport`,
  which records every call and raises queued connect, disconnect, socket error,
  and packet events only inside the poll, as LiteNetLib does, and a clock the
  test sets. `RealtimeHubHarness` scripts a session: `Frame()` runs one `Update`,
  and one timeline holds every event of the session and the channels and every
  transport call with a `frame` marker, so a test pins the order of events and
  the frame they fire on. The harness is the one place that subscribes to the
  parts; a test reads a part through `harness.Hub`, such as
  `harness.Hub.Session.State`. The packets come from the generated encoders, with
  the samples in `RealtimeHubMessages`. The connection tests pin the join, leave,
  timeouts, every way a session ends, a disconnect that carries its reason, and
  the two rules of [How A Session Ends](#how-a-session-ends);
  `LiteNetLibRealtimeTransportTests` drives the real transport against a
  LiteNetLib server with the worker's sealing layer over loopback for the data a
  disconnect carries and the switch from clear to sealed datagrams; the
  dispatch tests pin, for every
  message type, the event it raises with its decoded content while joined, the
  failure code before the join and of a malformed payload, what the `Leaving`
  state does with it, and the channel and delivery it needs; the ordering tests
  pin the rules between handlers; the send tests pin every `TrySend*` and the
  diagnostics counters. A server message type without an entry in the message
  table fails the composition of every hub test, and one without a dispatch case
  fails `EveryMessageTypeHasACase` until `RealtimeHubDispatchTests` gets a case
  for it: a sample in `RealtimeHubMessages`, the event it raises, its codes, and
  its `Leaving` reaction. A new client message needs an entry in the client cases
  there. Tests of other areas read the table through
  `RealtimeMessageTable.IsDropped` of a harness's hub. `WorldExitTests` and
  `WorldReconnectTests` run the ways out of a World and the reconnect on a
  harness's hub, with `FakeJoinTickets` as DirectoryService's ticket call and
  `TestRoutine` running the coroutines by hand, and `ReconnectRulesTests` pins
  the table of endings and attempt failures of
  [Restoring A Lost Connection](#restoring-a-lost-connection).
- **Live stack.** `LiveStackPlayModeTests` plays one character through the real
  `ApiClient`, `RealtimeSimulationClient`, and LiteNetLib transport against a
  running local stack. It composes the hub with `LiveStackTransport`, which wraps
  `LiteNetLibRealtimeTransport` to read `BodySeconds` and to drop the line without
  a disconnect message, quietly or so that the hub finds the loss at once, so the
  Networking assembly shows its internals to the PlayMode tests too, and with the
  settings of the running client's session. One step composes the client's
  `WorldReconnect` on that hub and lets it restore a dropped line by itself.
  The test is explicit and has the `LiveStack` category, so
  only `tools/Test-LiveStack.ps1` runs it, as
  [Live Stack Test](../tests/README.md#live-stack-test) describes, in the
  headless Editor or in an IL2CPP test player.
  `LiveStackCrowdPlayModeTests`, explicit in the category `ClientCrowd`,
  measures the running client with a crowd in the stress arena for
  [Crowd Performance](#crowd-performance).
- **Movement determinism.** `MovementDeterminismScenario` runs one movement
  scenario in both runtimes and pins `ExpectedSimulationRevision` and
  `ExpectedFingerprint`. An intended change to shared movement or collision
  behavior fails these tests in both the backend suite and Unity EditMode: bump
  `GameSimulationCompatibility.Revision`, then set both values to the new ones,
  because clients and workers with different revisions must not interoperate. The
  planner's `ExpectedPlannerFingerprint` changes without a revision bump, since
  paths travel as data, but both runtimes must still match it. If only Unity
  fails, a new float expression in `GameSimulation` is missing an explicit
  `(float)` cast around an intermediate result;
  `MovementDeterminismScenario.ComputeTrace()` returns the per-tick states for
  comparing the runtimes.
- **Player goldens.** `PlayerRuntimeGoldenTests`, in the `Player` category of
  the PlayMode assembly, runs the pinned simulation revision, movement and
  planner fingerprints, and protocol goldens of `Mmorpg.SharedTests` in the
  runtime that executes the PlayMode tests: Mono in the Editor, and IL2CPP in
  the test player that
  [Run The Unity Tests](LOCAL_DEVELOPMENT.md#run-the-unity-tests) builds with
  the C++ settings of a release build, so the IL2CPP client is checked to
  predict and encode as the worker does. Each
  test writes the value it computed as a `[PLAYER]` line into the result file.
- **Graphics.** A test that draws with a camera needs a graphics device and is
  marked `[Category("Graphics")]`. The headless run leaves that category out; see
  [Traits](../tests/README.md#traits).
- **Batch mode.** CI runs the suites headless, where Unity never evokes
  `WaitForEndOfFrame`, so a test yields `null` instead; `tools/Test-Changes.ps1`
  fails a test that yields `WaitForEndOfFrame`. Test UI Toolkit controls on a
  detached visual tree. The same check rejects tests that open a window with
  `ShowUtility`, which needs a graphics device. Headless Unity also has no
  graphics device, where making a render texture logs an error that fails the
  test, so client code checks `SystemInfo.graphicsDeviceType` first, as
  `CharacterPreview` does, and `tools/Test-Changes.ps1` fails code that does not.
- **Architecture guards.** `ClientAssemblyArchitectureTests` pins the assembly
  graph described in [Assemblies](#assemblies). `ClientAddressablesTests`
  compares the committed Addressables settings with `ClientAddressablesLayout`,
  resolves every fixed address, every generated collision manifest and chunk,
  every presentation icon, and every registry prefab, loads content through
  `ClientAssets`, and fails on any `Resources` folder other than TextMesh Pro's
  and on any `Resources` call in the client and shared packages. `RuntimePresentationTests` keeps runtime primitives on the
  configured material. `ClientServiceAccessTests` reads the sources below
  `Assets/Scripts` and fails on a scene search, `FindAnyObjectByType`,
  `FindFirstObjectByType`, `FindObjectsByType`, `FindObjectOfType`,
  `GameObject.Find`, a find by tag, or `Camera.main`, outside its three allowed
  places, each with its reason, and on an allowed place that is gone. It reads
  the client's runtime assemblies and fails on a type that keeps state in
  statics, an assignable static field or a static collection, outside its list
  of such types, each of which resets at subsystem registration, see
  [Extension Rules](#extension-rules).
- **Built bundles.** The PlayMode tests run against the Asset Database by default
  and also pass with the "Use Existing Build" play mode script against built
  bundles.

How to run the suites, in the Editor or headless, is in
[Run The Unity Tests](LOCAL_DEVELOPMENT.md#run-the-unity-tests).

## Extension Rules

- Put client code in the assembly and folder of its area. A new reference between
  client assemblies must point to a lower layer and be added to
  `ClientAssemblyArchitectureTests`.
- Pass services from `ClientBootstrap` through `Initialize`; never add static
  service access or reference `Mmorpg.Client.App` from runtime code. Never
  search the scene for a service or the local player, or ask for `Camera.main`:
  take the service through `Initialize` and read the player from
  `LocalPlayerSource`. `ClientServiceAccessTests` fails on a new search.
- Load runtime content only through Addressables, following
  [Working Rules For New Content](#working-rules-for-new-content): refer to fixed
  addresses through `ClientAddresses`, release every handle you own, and never
  add a `Resources` folder.
- Draw every text with TextMesh Pro, never with the legacy uGUI `Text` or
  `InputField`, and never with IMGUI. Build windows and flat panels through
  `UiFactory` and every
  text over the world through `WorldLabels`, as [Text And Fonts](#text-and-fonts)
  describes.
- Make every canvas with `UiCanvas` in a layer of `UiLayers`, put a window, menu,
  or panel that the player closes on the window manager's stack, and run its keys
  and its part of Escape through the `UiWindowManager` it is handed; never read
  Escape or a key of the interface in a window, as
  [UI Window Manager](#ui-window-manager) describes.
- Change scenes only through `ClientSceneLoader`. A new World scene needs its
  catalog entry and `MMORPG > Tools > Addressables > Apply Client Layout`.
- Create runtime primitives only through `RuntimePrimitives` with the configured
  material.
- Keep HTTP serialization and failure mapping inside the API layer.
- Keep realtime transport state and packet handling inside the parts of
  `RealtimeSimulationClient`, not scene panels: the connection state in
  `RealtimeSession`, the routing in `RealtimeMessageTable`, presence in
  `RealtimePresenceRegistry`, and a feature's messages and send in its channel,
  as [Adding A Message Type Or A Channel](#adding-a-message-type-or-a-channel)
  describes. A feature takes the interfaces of the parts it needs through
  `Initialize`, never the hub.
- Keep deterministic movement rules in `GameSimulation`, not in transport or
  presentation components.
- Wrap every float intermediate in `GameSimulation` in an explicit `(float)` cast.
  Mono keeps float intermediates in double precision, so an expression such as
  `(a * b) + c` without casts predicts differently in Unity than on the worker.
  The movement determinism tests catch a missing cast.
- Keep authored collision in `WorldData`; never duplicate scene geometry as
  hand-maintained server constants.
- Keep [cave editing](DEVELOPMENT_WORLDS.md#underground) in the editor.
  The room map owns the data. A temporary `CaveDraft` records Undo and
  `CavePreview` draws a mesh for the selected room using its derived grid.
  A drag collects each cell once, batches its overlay and applies edits
  to map layers by row on release. The water brush finds connected parts
  only for the touched ponds. Validation still checks the entire room.
  Brush input never exports assets or bakes collision. `CaveRoomBuild`
  validates the World plan on apply and reuses the room builder and per-room
  Addressables export. `RoomFilesBackup` puts the room's generated files back
  when a step fails. The prefab's import settings hold a stamp of the map's
  interior, `UndergroundRoomAssets.InteriorStamp`, which tells whether the room
  must be built again. Keep the full collision bake separate from painting.
- Make a part of a World that a few values describe, such as a lake, a
  [World Builder](DEVELOPMENT_WORLDS.md#world-builder) shape: a
  `WorldBuilderShape` in `Mmorpg.Client.Worlds` that holds only its values and
  does nothing in the game, a builder in `Mmorpg.Client.Editor` that
  `WorldBuilder.Rebuild` runs for the whole scene and that writes only what
  changes, its checks in `WorldBuilder.Validate`, and an editor with its
  handles, such as `OutlineShapeEditor` for a closed outline. Change a shape's
  values through `SerializedObject`, so every change can be undone and the World
  Builder follows it. A builder that shapes something it does not own, such as a
  terrain, remembers what it changed with that thing and takes it back before
  it shapes it again, as `TerrainCarver` does.
- Make a building open with a `BuildingCutaway` on its root whose values pass
  `TryValidate`: a root per storey from the ground up with the roof last, each
  with its footprint out to the outer faces, each storey's renderers, colliders,
  and lights below its root, and for each wall that is cut a cut root below the
  storey that holds the part above the base that stays, marked as an outer wall
  with its outer face and outward normal or as a partition. Draw its parts with
  URP Lit materials, so they fade, and give each part's colliders a
  `BoxCollider` or a non-convex `MeshCollider` whose mesh bounds fit the part,
  so the ground click passes it. A building modeled in Blender gets all of this
  from its import, by the convention of [Buildings](ART_PIPELINE.md#buildings),
  so place its imported model whole. Never hide a part of a building in
  another way: the camera, the pointer, the ground click, and
  `CutawayConcealment` follow only what `BuildingCutawayController` hides, as
  [Building Cutaway](#building-cutaway) describes.
- Keep prediction and reconciliation separate from remote interpolation.
- Present every remote entity that moves through snapshots with
  `RemoteMovementPresenter`, so players and Mobs share one render clock, delay,
  and grounded presentation.
- Plan routes only through `LocalPlayerNavigator` and the shared planner, and
  offer world actions as `IWorldMenuProvider` options of `WorldMenuController`
  instead of reading the mouse in feature code.
- Register a world menu provider with a `WorldMenuOrder` value and never rely on
  registration order. Read pointer targets from the menu builder, which picks them
  once through `WorldPointerPicker` for every feature.
- Keep persistent cross-scene account state in the bootstrap's `ClientSession`,
  change it only through its transitions with the owners that
  [Client Session State](#client-session-state) names, and listen to its events
  instead of polling it. Keep item and corpse state in their bootstrap-owned
  controllers, not scene panels.
- Keep planned actor and world-interaction state in bootstrap-owned controllers,
  not actor prefabs or the temporary interaction panel.
- Keep combat state in `CombatClientController`. Presentation reads its state and
  never decides range, damage, or death.
- Keep combat decisions, such as the Attack rule, target selection, and the
  approach, in the pure classes of `Mmorpg.Client.Combat`, and keep its
  MonoBehaviours thin. Find combatant presentations through
  `CombatantViewLocator` instead of searching the scene.
- Keep one operation owner per panel until a more explicit navigation state
  machine replaces it.
- Keep state in objects that the bootstrap passes, not in statics. A type that
  must hold static state, such as a cache of loaded assets, gets a
  `[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]`
  reset, so the client stays correct when Enter Play Mode Options disable domain
  reload, and an entry in the list of `ClientServiceAccessTests`.
- Route every way out of a World through `WorldExit`, which leaves by an
  exact-session UDP leave or the disconnect fallback and clears the client
  session's World only for that exact simulation session.
- Decide whether an ending reconnects only in `ReconnectRules`: only a dropped
  line does. A new network or timeout code of the client needs its place there,
  and a new code that the client makes with a kind of its own a row in
  `ReconnectRulesTests`, which fails until it has one.
- Temporary implementation shortcuts are permitted only inside the replaceable UI
  presentation layer. UI-independent state and behavior must not be embedded in
  temporary panels.
- Add player-facing behavior to [Game Features](GAME_FEATURES.md) when it becomes
  implemented, and update this document when client ownership, folders, scene
  flow, networking, input, or persistent runtime structure changes.
