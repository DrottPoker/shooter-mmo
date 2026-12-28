# Tools

Scripts and programs that check, build, and operate the project. Run them from the repository
root. The tables give paths relative to `tools/`. Use Windows PowerShell 5.1
for the scripts and `dotnet run --project tools/<Tool>` for executable C#
projects. Libraries are listed beside the tools that consume them.

## Daily Workflow

| Tool | Use |
| --- | --- |
| `ControlPanel.ps1`, `ControlPanel/` | The [control panel](../docs/CONTROL_PANEL.md): the players with the tools of an administrator, the state and traffic of the local services, the monitoring dashboards, start and stop buttons, and the benchmark page |
| `Benchmark.ps1`, `Benchmark/`, `benchmarks/` | [Run a benchmark suite](../docs/BENCHMARK.md), import evidence, compare runs, build the offline dashboard and freeze a suite |
| `Start-Task.ps1` | [Task preflight](../docs/LOCAL_DEVELOPMENT.md#task-preflight) and scope selection |
| `Show-ReleaseImpact.ps1`, `ci/ReleaseImpact.ps1`, `ci/ReleaseVersions.ps1` | [Release impact](../docs/DEPLOYMENT.md#release-impact) against running instances and the published player, or between two commits at review and in CI |
| `Review-Changes.ps1`, `Show-Delivery.ps1`, `ci/Delivery.ps1` | [Review, checked push and local delivery measurements](../docs/LOCAL_DEVELOPMENT.md#review-and-push) |
| `ci/CheckWorkers.ps1` | Bounded independent checks with ordered output |
| `Test-Changes.ps1` | Runs the checks that the changes of the branch can affect; run it before every push. `-Plan` shows what it would run, `-All` runs the full gate. See [Checks For A Change](../docs/LOCAL_DEVELOPMENT.md#checks-for-a-change). Its rules also tell CI, through `-CiGate`, when a change touches only files that no job reads, as [Documentation Changes](../tests/README.md#documentation-changes) describes |
| `Run-UnityEditorTests.ps1` | Runs Unity EditMode and PlayMode tests in the open Editor. Use `-Mode EditMode -Filter <Fixture>` for one fixture. Add `-IncludeExplicit` to opt in to named explicit tests |
| `Run-UnityTests.ps1` | Runs both Unity suites headless when no Editor has the project open, without the `Graphics`, `LiveStack`, and `ClientCrowd` categories; CI uses it. `-Platform StandaloneWindows64` builds an IL2CPP test player that compiles like the build kind of `-PlayerBuild` and runs the `Player` category in it. See [Run The Unity Tests](../docs/LOCAL_DEVELOPMENT.md#run-the-unity-tests) |
| `Build-Client.ps1` | Builds the Windows IL2CPP player for one environment. `-Development` selects development mode. `-StartCheck` checks startup and `-Plan` previews the build. Only the local crowd measurement uses `-CrowdBenchmark` for its separate executable. See [Build The Client](../docs/LOCAL_DEVELOPMENT.md#build-the-client) |
| `UnityCommon.ps1` | Shared helpers of `Run-UnityTests.ps1`, `Build-Client.ps1`, `Measure-ClientCrowd.ps1`, and `Test-LiveStack.ps1`: the pinned Editor, the project lock, process arguments, where a player writes its log, and putting back the tracked files that a Unity run rewrites |
| `LocalStack.ps1` | Starts, checks or stops the development servers together, or DirectoryService, SocialService or one GameService alone. `-GameServices 2` runs two GameService processes, `-SocialServices 2` two SocialService instances and `-ShardGroups 2` two Shard Groups. See [Backend Services](../docs/LOCAL_DEVELOPMENT.md#backend-services) |
| `Initialize-ServiceDatabases.ps1`, `LocalDatabase.ps1` | Provision the local databases of DirectoryService and SocialService and the missing settings, and import a game from before DirectoryService, as [The Databases Of The Services](../docs/LOCAL_DEVELOPMENT.md#the-databases-of-the-services) describes |
| `Test-LiveStack.ps1` | Starts the local stack, runs the client's live stack test against it, and stops what it started; `-Network <profile>` runs its network part through the network impairment proxy, against the bounds of `load/network-client-bounds.json`, and `-Platform Player` runs it in an IL2CPP test player. See [Run The Live Stack Test](../docs/LOCAL_DEVELOPMENT.md#run-the-live-stack-test) |
| `Measure-ClientCrowd.ps1` | Starts the local stack with the stress arena and measures the client in an IL2CPP test player: for each crowd size, that many ActiveSimulationBots, their arrival, a minute of frames, snapshots, and memory, and their departure and return; bots that come and go; and walking Mobs of a World variant from `load/client-crowd-mobs.json`. `-Only` makes one kind, and `-Platform Editor` keeps the stack and the bots up for a run in an open Editor. See [Measure The Client With A Crowd](../docs/LOCAL_DEVELOPMENT.md#measure-the-client-with-a-crowd) |
| `Test-ClientLoad.ps1` | Runs one attempt of a [client benchmark task](../docs/BENCHMARK.md#client-tasks) against a disposable stack: the services, ActiveSimulationBots and one release player. `Benchmark.ps1` starts it and judges its evidence |
| `ClientCrowdCommon.ps1` | The helpers of `Measure-ClientCrowd.ps1`, `Test-ClientLoad.ps1` and `Test-Load.ps1` that need neither Unity nor a stack: the bot settings, the Mob variant of a size, the crowd test's requests, the load samples that prove a recording undisturbed, and the summary tables |
| `Test-Load.ps1` | Runs one load scenario of `load/scenarios` against a disposable stack, judges it against `load/quality-boundary.json`, or `load/shards-quality-boundary.json` in game-service mode and `load/groups-quality-boundary.json` with two Shard Groups, stops what it started, and keeps the PostgreSQL and Redis logs; `-Network <profile>` puts the network impairment proxy between the bots and the worker, and `-Plan` shows what it would start. See [Run A Scenario](../docs/STACK_STRESS_TESTING.md#run-a-scenario) |
| `Test-PlayingScale.ps1` | Runs the 250, 500 and 1,000 player tiers in order and compares quality, bot activity and worker costs. Use `-Plan` to preview them or `-ReportFrom` to compare saved runs. See [Playing Scale](../docs/STACK_STRESS_TESTING.md#playing-scale) |
| `Measure-Replication.ps1` | Builds the worker tests in Release, runs the replication benchmark's layouts without UDP, GameService, or a database, prints one table, writes `artifacts/replication/<timestamp>/result.json`, fails when a run of the same source state had other deterministic numbers, and prints the difference to `load/baselines/replication.json`; `-UpdateBaseline` records the run there. See [Replication Benchmark](../docs/STACK_STRESS_TESTING.md#replication-benchmark) |
| `Measure-Social.ps1` | Measures connections, presence, mail and session checks with [local WebSocket clients](../docs/STACK_STRESS_TESTING.md#socialservice-websocket-benchmark) and a PostgreSQL test database |
| `Measure-SocialInstances.ps1` | Measures what [one and several SocialService processes](../docs/STACK_STRESS_TESTING.md#one-and-several-socialservice-processes) carry, each with processors of its own, with up to 100,000 players and with `-Proxy` through the deployed proxy |
| `Measure-Directory.ps1` | Measures what [DirectoryService](../docs/STACK_STRESS_TESTING.md#directoryservice-under-load) carries of the logins, visits and joins of 100,000 players and multiples of them, with groups and clients that the test process plays |
| `LoadMeasurement.ps1` | Shared helpers of `Measure-Directory.ps1` and `Measure-SocialInstances.ps1`: the memory check, the test containers and the run of one measurement |
| `LoadStack.ps1` | Shared helpers of the scripts that start a disposable stack or the client crowd: captured commands, free ports, container logs and the sword of the route |
| `LoadMonitor.ps1` | Samples what other programs use of the processor and graphics card before and during a measurement, and the player's memory |
| `Measure-Capacity.ps1` | Measures [every part of the servers](../docs/CAPACITY.md#measure) alone in several sizes |
| `Get-Capacity.ps1` | Calculates [what a number of players needs](../docs/CAPACITY.md#calculate) from the saved measurements, and reads in, predicts and compares them |
| `ProcessorSets.ps1` | Splits the processors between the services and what loads them, for `Test-Load.ps1 -SplitProcessors` |
| `Wait-QuietHost.ps1` | Waits before each benchmark attempt until other programs leave [the computer quiet](../docs/BENCHMARK.md#a-quiet-computer). `Benchmark.ps1` starts it |
| `LoadLifecycle.ps1` | The rules that decide when `Test-Load.ps1` stops a run early, records a crash and cleans up |
| `LocalStackCommon.ps1` | Shared helpers for local servers, tests and measurements, including hidden processes, the `Ctrl+C` stop, readiness waits, port checks, progress lines and logged native commands |
| `Wait-PullRequest.ps1` | Waits until a pull request is ready to merge or needs work. See [Pull Request Workflow](../docs/LOCAL_DEVELOPMENT.md#pull-request-workflow) |
| `Complete-PullRequest.ps1` | Merges a ready pull request into `development` and cleans up its branches |
| `PullRequestCommon.ps1` | Shared helpers of the two pull request scripts |

## Quality Gate Checks

These run in CI and, when the changes call for them, in `Test-Changes.ps1`.

| Tool | Checks |
| --- | --- |
| `Verify-DependencyPolicy.ps1` | Exact package versions, one xUnit version, the Unity lock file, and aligned LiteNetLib versions |
| `Verify-Observability.ps1` | The monitoring stack configuration, alert rule tests, and dashboards. See [Monitoring](../docs/MONITORING.md) |
| `Verify-Deployment.ps1` | The deploy files without starting anything, for the stack with one and with two Shard Groups: the Compose files render, no secret has a default, no database port is published, every image tag is pinned, every service has a health check, a restart policy, and a read-only root file system, Git ignores the secrets file, the build context is small, and the secrets generator is random and silent. See [Deployment](../docs/DEPLOYMENT.md) |
| `Verify-TestResults.ps1` | That every test in the TRX results passed, so a skipped test fails the build |
| `ci/Test-QualityGate.ps1` | Exercises missing, failed and skipped results, Unity worker exit codes and merge evidence without external services |
| `ci/Test-ReleaseImpact.ps1` | Checks release decisions in a temporary Git repository as part of the quality gate helper tests |
| `ci/UnityCheck.ps1` | Runs the Editor or headless Unity tests alongside .NET and collects the result |
| `ci/VerifiedMerge.ps1` | Verifies the [CI evidence](../tests/README.md#continuous-integration) for a merge push |

## Content And Protocol Compilers

The content compilers turn the authored files in `content/` into the deterministic data in
`src/Shared/WorldData/Generated`, and `--verify` checks that the committed data is current.
`Compile-Content.ps1` runs all of them in the order they need. The item, actor, quest, and
ability compilers also write the [text table](../content/README.md#text-tables) of their domain. See
[Game Content](../content/README.md).

| Tool | Does |
| --- | --- |
| `Compile-Content.ps1` | Compiles all content and the test fixture catalogs in one command; `-Verify` only checks. See [Compile And Verify](../content/README.md#compile-and-verify) |
| `ItemCatalogCompiler/` | Compiles the item catalog. See [Item Catalog Authoring](../content/items/README.md) |
| `WorldActorCompiler/` | Compiles the actor definitions into the shared actor catalog and the actor spawns of every World against it |
| `QuestCatalogCompiler/` | Compiles the quest catalog against the compiled items, the compiled actor catalog, and the compiled spawns of every World |
| `AbilityCatalogCompiler/` | Compiles the ability catalog against the weapon families of the compiled items. See [Abilities](../content/README.md#abilities) |
| `TextTableCompiler/` | Compiles or verifies the [handwritten text tables](../content/README.md#text-tables) |
| `WorldCollisionCompiler/` | Compiles the collision chunks of every World, including the resource nodes that block movement, the water surfaces, and the deep water edges |
| `ContentPipeline/` | The library the compilers share, also used by the Unity content tools |
| `ProgressionTable/` | Prints the level table of `content/progression/progression-rules.json` for balancing: `dotnet run --project tools/ProgressionTable --configuration Release -- [--kills-per-hour 120] [--every 10]`. It compiles nothing. See [Progression Rules](../content/README.md#progression-rules) |
| `MobTable/` | Prints every Mob of the actor catalog with its level, final combat values, stats, multiplier, how its profile is written (`values` or the Power it is written from), and Mob Power for balancing, sorted by Power: `dotnet run --project tools/MobTable --configuration Release`. It compiles the actors in memory against the compiled item catalog and writes nothing. See [Mob Combat Profiles](../content/README.md#mob-combat-profiles) |
| `ProtocolGenerator/` | Generates the realtime protocol code from its schema. See [Realtime Protocol](../docs/REALTIME_PROTOCOL.md) |

## Deployment

The server images, the production-like stack that runs them, and its smoke test are described in
[Deployment](../docs/DEPLOYMENT.md), with the commands in
[Run The Production-Like Stack](../docs/LOCAL_DEVELOPMENT.md#run-the-production-like-stack). Every
command names its own Compose project, so none touches another project's containers.

| Tool | Does |
| --- | --- |
| `New-DeploySecrets.ps1` | Makes `deploy/stack.env`, which Git ignores, with random secrets when it does not exist; `-Force` replaces it while no PostgreSQL volume holds the old password; it prints no secret |
| `Start-DeployStack.ps1` | Builds stamped service images, provisions missing secrets, starts the stack, waits until every service is healthy, copies the proxy's root certificate to `artifacts/deploy-stack`, and prints where the stack listens. Supports `-BuildOnly`, `-NoBuild` and `-Telemetry`, `-ShardGroups 2` for a second Shard Group and `-SocialServices 2` for a second SocialService, which the stack keeps. |
| `Stop-DeployStack.ps1` | Stops the stack in order and removes its containers and network; `-RemoveVolumes` also removes its data |
| `Test-DeployStack.ps1` | Starts the stack, plays through it with `DeploySmokeTest`, stops and kills each process of DirectoryService, GameService and SocialService in turn meanwhile, audits the databases, stops the stack in order, checks the stop and the logs, and exits with 0 only when every check held. With two Shard Groups it also moves players between them, stops, restores and empties the second one; `-ShardGroups`, `-SocialServices`, `-KeepRunning`, `-RemoveVolumes`, `-NoBuild`, `-Telemetry`, and `-WalkSeconds` |
| `DeployStackCommon.ps1` | Shared helpers of these scripts: the Compose project and files, every Docker call, the secrets file, the health wait, and the export of the root certificate |
| `DeploySmokeTest/` | The player path of the smoke test, built on `SimulationBotClient`: `play` registers, logs in, joins, moves over UDP, leaves, and checks what a stranger meets; `hold` keeps one player in the world; `steady` asks both services without a pause while one of their processes is away; `social` lets four friends write to each other meanwhile and checks that every message arrives once; `watch-ready` watches the readiness of one service through the proxy while it stops. It trusts the proxy's own certificate authority explicitly and never turns verification off |

## Load And Bot Tools

| Tool | Does |
| --- | --- |
| `StackStressGenerator/` | Finite stress benchmark of a SimulationWorker, the full stack, or [one or two GameServices under several synthetic Shards](../docs/STACK_STRESS_TESTING.md#game-service-mode); `plan` prints a scenario's run plan, `world-variant` writes a scenario's load variant of its World into a run folder with the content compilers, and `judge` counts the service log lines of a finished run and judges it again. See [Stack Stress Testing](../docs/STACK_STRESS_TESTING.md) |
| `capacity/` | The saved measurements, assumptions and predictions of `Get-Capacity.ps1` |
| `load/` | The load scenarios, the network profiles, the quality boundaries, and the checked-in baselines that `Test-Load.ps1` and `Measure-Replication.ps1` use, and the `client-*.json` scenarios of `Measure-ClientCrowd.ps1` and `Test-ClientLoad.ps1` |
| `NetworkImpairmentProxy/` | UDP proxy between clients and a worker that delays, jitters, drops, duplicates, and cuts off packets by a network profile of `load/network-profiles`; `self-test` proves its delay accuracy. See [Run On A Bad Network](../docs/LOCAL_DEVELOPMENT.md#run-on-a-bad-network) |
| `ActiveSimulationBots/` | Long-running bot population that shares a local shard with Unity players. See [Active Simulation Bots](../docs/ACTIVE_SIMULATION_BOTS.md) |
| `SimulationBotClient/` | The headless UDP client library both bot tools use, with the world view of the playing bots and the route planner both tools share |

## Art Pipeline

`art/` holds the scripts that take a 3D model from Blender to Unity, and `art/blender/` the
Python code they run inside Blender, with its tests in `art/blender/tests`. When and how to use
each script is in [Art Pipeline](../docs/ART_PIPELINE.md).

| Tool | Does |
| --- | --- |
| `art/Build-Art.ps1` | [Builds changed assets](../docs/ART_PIPELINE.md#build-the-art) and prepares reviews |
| `art/Update-ArtContent.ps1` | [Refreshes content records](../docs/ART_PIPELINE.md#update-the-content-record) after manual Blender edits |
| `art/Test-ArtContent.ps1` | Checks approval fingerprints on temporary asset copies with Blender |
| `art/Update-UnityArt.ps1` | [Imports exports](../docs/ART_PIPELINE.md#unity-import-rules) and updates materials, catalogs and fixtures |
| `art/Compare-ArtReference.ps1` | [Compares a model](../docs/ART_PIPELINE.md#compare-a-model-with-its-reference-pictures) with its reference silhouettes |
| `art/Import-ArtClip.ps1` | [Retargets a clip](../docs/ART_PIPELINE.md#start-a-clip-from-another-skeleton) for editing |
| `art/Render-ArtClips.ps1` | [Renders animation previews](../docs/ART_PIPELINE.md#render-the-clips-as-videos) |
| `art/Render-ArtViews.ps1` | Renders and measures [standard game views](../docs/ART_PIPELINE.md#game-views) |
| `art/Capture-GameViews.ps1` | [Play Mode checkpoints](../docs/MANUAL_TESTING.md#play-mode-checkpoints) and art captures. [Captures views in Play Mode](../docs/ART_PIPELINE.md#capturing-the-views-from-the-game) against the local stack |
| `art/ArtViews.ps1` | Shared helpers for view selection, cache keys and baselines |
| `art/New-ArtAsset.ps1` | Creates a new asset: its folder, `asset.json`, and first `.blend` file |
| `art/Render-ArtPreview.ps1` | Renders the review sheet of an asset |
| `art/Approve-ArtAsset.ps1` | Records the approval of one review stage for the current `.blend` file |
| `art/Export-ArtAsset.ps1` | Exports approved assets to Unity and records the export |
| `art/Verify-ArtAssets.ps1` | Checks approvals and recorded exports without Blender as part of the quality gate |
| `art/Sync-HumanBase.ps1` | Updates the human base characters after an edit in Blender |
| `art/Sync-AnimationLibrary.ps1` | Builds or updates an animation library from its rig |
| `art/Sync-PaintAsset.ps1` | Builds or updates a paint layer on its bodies |
| `art/Sync-CageAsset.ps1` | Fits the garment cage to its bodies and checks it |
| `art/Sync-GarmentAsset.ps1` | Fits a garment template to the bodies of its cage and checks it |
| `art/Sync-TextureAsset.ps1` | Brings a garment texture up to date with its template and checks it |
| `art/Set-TextureDyes.ps1` | Makes a garment texture dyeable or sets its dyes again |
| `art/Test-PaintProjection.ps1` | Measures how a paint layer moves to a body of another topology |
| `art/ArtPipelineCommon.ps1` | Shared helpers of the art scripts, also the staging of data of content that is not exported yet |
| `art/ArtReviewPage.ps1` | Writes the review page of `art/Build-Art.ps1`: what waits for an approval, the commands, and the game views that changed before and after |

## Self-Hosted Runner

`ci/` holds the setup of the self-hosted Windows runner that runs the Unity tests in CI, described
in [Unity CI Runner](../docs/LOCAL_DEVELOPMENT.md#unity-ci-runner).

| Tool | Does |
| --- | --- |
| `ci/Assert-TrustedRunnerJob.ps1` | Job-started hook that refuses jobs from forks; the runner runs an installed copy |
| `ci/Register-UnityRunnerTask.ps1` | Registers the scheduled task that keeps the runner running |
| `ci/Test-UnityCommon.ps1` | Checks, in a temporary Git repository, that the helpers of `UnityCommon.ps1` put a working tree back after a Unity run without touching what the developer had changed or deleted, and find a player's log; CI and `Test-Changes.ps1` run it |
| `ci/Test-ClientCrowdCommon.ps1` | Checks the helpers of `ClientCrowdCommon.ps1` without Unity or a stack: the bot settings, the Mob variant, the requests, the load samples, and the summary tables, whose standing table must stay the baseline's; CI and `Test-Changes.ps1` run it |
| `ci/Test-LocalDatabase.ps1` | Checks `LocalDatabase.ps1` without Docker: the settings, the databases and the import that `LocalStack.ps1` makes before the services start |
| `ci/Test-LoadLifecycle.ps1` | Checks `LoadLifecycle.ps1` without Docker: when a load run stops, that it stops and cleans up after its benchmark engine is killed, and how it records an ended service; CI and `Test-Changes.ps1` run it |
| `ci/Test-ArtViews.ps1` | Checks the helpers of `art/ArtViews.ps1` without Blender: what changes a game view's committed key, the fingerprint of the renderer's code, the paint layers a body shows, the baseline's round trip and partial write, the stale views and the asset that waits for them, the exit codes of the check, the data lookup, the cache upkeep with the index of pictures by committed key, the staged data's index, the review page of `art/ArtReviewPage.ps1`, and the shared cache's root; CI and `Test-Changes.ps1` run it |
