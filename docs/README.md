# Documentation

[Quick Start](../README.md#quick-start) gets you into the game.
[Project Overview](PROJECT_OVERVIEW.md#status-by-area) shows what works today,
what comes later and where to read more about each system.

## Start Here

| I want to... | Start with | Then check |
| --- | --- | --- |
| Run the game locally | [Requirements](LOCAL_DEVELOPMENT.md#requirements) and [server commands](LOCAL_DEVELOPMENT.md#backend-services) | [Join with Unity](MANUAL_TESTING.md#join-with-the-unity-client) and [controls](GAME_FEATURES.md#controls) |
| Investigate a failed join or disconnect | [Troubleshooting](LOCAL_DEVELOPMENT.md#troubleshooting) and [error codes](SERVICE_FEATURES.md#error-codes) | [Join checks](SERVICE_FEATURES.md#versions-of-a-join) and [lost connection test](MANUAL_TESTING.md#a-lost-connection) |
| Change a gameplay rule | [Product design](#product-design) and [content layout](../content/README.md#layout) | [Compile and verify](../content/README.md#compile-and-verify) and [manual tests](MANUAL_TESTING.md) |
| Decide whether an update needs a new client | [Release impact](DEPLOYMENT.md#release-impact), [server-first updates](PROJECT_ARCHITECTURE.md#server-first-updates) and [compatibility](REALTIME_PROTOCOL.md#versioning) | [Asset releases](DEPLOYMENT.md#asset-releases) or [build a client](LOCAL_DEVELOPMENT.md#build-the-client) |
| Work on a map or asset | [World Builder](DEVELOPMENT_WORLDS.md#world-builder) or [art checklists](ART_PIPELINE.md#checklists) | [World checks](DEVELOPMENT_WORLDS.md#post-authoring-verification) or [art in the game](MANUAL_TESTING.md#art-in-the-game) |
| Verify and submit a change | [Checks for a change](LOCAL_DEVELOPMENT.md#checks-for-a-change) and [Unity tests](LOCAL_DEVELOPMENT.md#run-the-unity-tests) | [Pull request workflow](LOCAL_DEVELOPMENT.md#pull-request-workflow) |

## Where Things Belong

Each entry below names the document that owns the topic. Use the
[documentation rules](#documentation-rules) when editing. The
[project overview](PROJECT_OVERVIEW.md#engineering-standard) owns system
maturity and the cross-project status summary.

### Product Design

These documents explain the rules, their intent and open decisions.

| Document | Scope |
| --- | --- |
| [Game Design](GAME_DESIGN.md) | Vision, setting, progression, movement, buildings, combat, magic, PvP, professions, economy and [MVP](GAME_DESIGN.md#mvp) |
| [Ability System Design](ABILITY_SYSTEM_DESIGN.md) | Effects, amounts, cooldowns, casts, targeting, consumables, ability and action bars |
| [Inventory And Death Loot Design](INVENTORY_AND_DEATH_LOOT_DESIGN.md) | Items, equipment, storage, carry weight, currency, vendors, death and corpses |
| [NPC And Mob System Design](NPC_AND_MOB_SYSTEM_DESIGN.md) | Actors, capabilities, behavior, resource nodes, spawns and interaction |
| [Quest System Design](QUEST_SYSTEM_DESIGN.md) | Objectives, chains, quest log, turn-in, rewards and authority |
| [Social System Design](SOCIAL_SYSTEM_DESIGN.md) | Parties, shared kills, chat, friends, blocks, private messages, presence and invitations |
| [Equipment Visuals Design](EQUIPMENT_VISUALS_DESIGN.md) | Bodies, garments, hair, cloth and carried equipment |

### Architecture

| Document | Scope |
| --- | --- |
| [Project Architecture](PROJECT_ARCHITECTURE.md) | Terminology, topology, service boundaries, data ownership, trust, threading and runtime flows |
| [Scaling Design](SCALING_DESIGN.md) | Growing beyond one GameService: Shard Groups, regions, moving characters and rules for new systems |
| [GameService Modules](GAME_SERVICE_MODULES.md) | DirectoryService, the directory seam and the opening check, module contracts, tables, locks, migrations, retention, economy audit and guard tests |
| [Unity Client Architecture](UNITY_CLIENT_ARCHITECTURE.md) | Assemblies, client flows, networking, UI, content loading and extension rules |
| [Realtime Protocol](REALTIME_PROTOCOL.md) | Wire format, schema, generator, messages and versioning |

### Implemented Features

| Document | Scope |
| --- | --- |
| [Game Features](GAME_FEATURES.md) | What players see, how to play and which controls to use |
| [Service Features](SERVICE_FEATURES.md) | HTTP and social APIs, server behavior, error codes, limits, defaults and configuration |

### Guides

| Document | Scope |
| --- | --- |
| [Local Development](LOCAL_DEVELOPMENT.md) | Setup, local operations, builds, network simulation, checks, Unity automation and pull requests |
| [Manual Testing](MANUAL_TESTING.md) | Steps and expected results for manual checks |
| [Game Content](../content/README.md) | Content formats, compilers, Unity authoring tools and [text tables](../content/README.md#text-tables) |
| [Item Catalog Authoring](../content/items/README.md) | Item definitions, compatibility, revisions and fixtures |
| [Development Worlds](DEVELOPMENT_WORLDS.md) | Test maps, rebuilds, collision, rooms, water, props and spawns |
| [Art Pipeline](ART_PIPELINE.md) | Blender to Unity, [tiling World textures](ART_PIPELINE.md#tiling-world-textures), UI art, [item icons](ART_PIPELINE.md#item-icons) and [ability icons](ART_PIPELINE.md#ability-icons) |
| [Backend Tests](../tests/README.md) | Test projects, selection rules, test databases and CI |
| [Tools](../tools/README.md) | Script and tool index. Keep usage instructions in the guide for the area. |
| [Active Simulation Bots](ACTIVE_SIMULATION_BOTS.md) | Long-running local bot populations |
| [Stack Stress Testing](STACK_STRESS_TESTING.md) | Repeatable load scenarios, measurements and baselines |
| [MMO Benchmark](BENCHMARK.md) | Running suites, server studies, client routes, evidence, scoring, dashboard and comparisons |
| [MMO Benchmark Plan](BENCHMARK_PLAN.md) | Implementation checklist, scoring, capacity verification and future benchmark suites |
| [Control Panel](CONTROL_PANEL.md) | The local website that manages the players, controls the services, shows the monitoring and starts benchmarks |
| [Monitoring](MONITORING.md) | Metrics, logs, traces, dashboards, alerts and the local monitoring stack |
| [Server Capacity](CAPACITY.md) | What the servers need for a number of players: measuring each part, the calculation, its assumptions and the answer |
| [Deployment](DEPLOYMENT.md) | Server images, production-like stack, required settings, ports, TLS, updates, backups and sizing |

## Documentation Rules

- Document a change in the same pull request as the code. A new feature usually touches its
  design document (the rule), a features document (the behavior), Manual Testing (how to check
  it), and, when they change, the architecture, protocol, and guide documents.
- Write each fact once, in the document that owns it, and link to it from elsewhere. Do not
  repeat version numbers, revisions, or counts that change with every feature, such as the
  protocol version or the number of item definitions.
- Describe the current state. History lives in Git: no "Last updated" lines, dates of decisions,
  pull request numbers, delivery phases, or decision ids. State a decision as the rule it is.
- Document implemented behavior as implemented and mark planned or deferred work clearly.
- State the status of an area in two places only: its row in
  [Project Overview](PROJECT_OVERVIEW.md#status-by-area) and the document that owns the area. To
  mention another document's area, link to it without saying whether it is implemented, so a
  finished feature never leaves a stale "planned" behind. A change that implements or defers
  something updates both places.
- Use World, Fleet, Node, SimulationWorker, SimulationAssignment, and Shard exactly as
  [Project Architecture](PROJECT_ARCHITECTURE.md#canonical-terminology) defines them. There are
  no realms, Zones, or Layers, and World never names a process.
- Every change states how to test it by hand, with commands and the expected result, and whether
  it needs manual Unity Editor steps. Lasting manual checks belong in
  [Manual Testing](MANUAL_TESTING.md); exact Unity Editor steps belong in the guide of the area.
- Every system has a maturity level, Foundation, Provisional, or Temporary, defined and listed in
  [Engineering Standard](PROJECT_OVERVIEW.md#engineering-standard). Only that list states a
  system's level; a document may call something temporary only when the list does.
- Keep this map, the root `README.md`, and the links current when a document or heading is added,
  renamed, or removed. Code comments refer to some headings; update them when a heading changes.
- Write plain English in the present tense, never use the em dash, use Title Case headings, and
  wrap prose at about 80 columns.
