# Project Overview

[Game Design](GAME_DESIGN.md) describes the game we want to build.
[Status By Area](#status-by-area) tracks what works and what remains.
[Engineering Standard](#engineering-standard) describes how stable each
system's contracts are.

## What You Can Do Today

[Join a Shard](MANUAL_TESTING.md#join-with-the-unity-client) and try the
[controls](GAME_FEATURES.md#controls). In town, talk to a quest giver, buy
tools from the vendor or visit the Bank. Outside town, gather resources,
explore underground rooms or fight wolves with a party. Use the
[test World guide](DEVELOPMENT_WORLDS.md#development-world-2-test-world) to
find each location. For a playtest with many bots, use the
[stress arena](DEVELOPMENT_WORLDS.md#development-world-1-stress-arena).

## How It Fits Together

The Unity client connects to DirectoryService for its account, characters and the join, to
GameService for items and content, to
a SimulationWorker for play on a Shard and to SocialService for friends and
private messages. Parties and Shard chat stay with the worker.
[System Context](PROJECT_ARCHITECTURE.md#system-context) shows the connections
and [Repository Boundaries](PROJECT_ARCHITECTURE.md#repository-boundaries)
explains who owns each part.

## Status By Area

Follow an area link for details. The [documentation map](README.md) also
lists design decisions, technical references and guides by task.

| Area | Implemented | Next or deferred |
| --- | --- | --- |
| [Accounts and characters](GAME_FEATURES.md#account-entry-flow) | Registration, login, character creation, saved position and vitals, lingering bodies and reconnects | Account recovery, rule-specific body times and a decision on character deletion |
| [Topology and placement](PROJECT_ARCHITECTURE.md#topology-model) | Worker leases, failover, join tickets, protected UDP sessions and offline World changes | Production orchestration and [Shard Groups](SCALING_DESIGN.md) |
| [Updates](PROJECT_ARCHITECTURE.md#server-first-updates) | Catalog and text refresh at World entry, downloadable asset and World releases, explicit wire compatibility | Support beyond Windows x64 and the source locale |
| [Movement and exploration](GAME_FEATURES.md#player-movement) | Predicted routes, collision, wading, day and night, building cutaways, underground transitions and a silhouette when hidden | Dynamic collision and tunnels with fading terrain |
| [World building](DEVELOPMENT_WORLDS.md#world-builder) | Terrain, water, props, spawns, rooms and connections | Tools for further environments |
| [World actors](NPC_AND_MOB_SYSTEM_DESIGN.md) | NPC capabilities, Mobs, resource nodes and validated interactions | Durable unique actors, dialogue, crafting and trainers |
| [Items and inventory](INVENTORY_AND_DEATH_LOOT_DESIGN.md) | Equipment, Bags, Bank, Recovery Storage, policies, carry weight, predicted moves and potions | More consumables and final inventory UI |
| [Death and corpses](GAME_FEATURES.md#corpses-and-looting) | Death partition, player and Mob corpses, concurrent looting and Loot all | Final corpse presentation |
| [Economy](GAME_DESIGN.md#economy) | Gold ledger, fixed-price NPC trade and an economy audit | More vendors, player trading and auction house |
| [Gathering and professions](GAME_DESIGN.md#professions) | Mining and woodcutting on shared nodes | Fishing, profession levels and crafting |
| [Combat and Mobs](GAME_DESIGN.md#combat-model) | Weapon families, gear stats, dual wield, PvP, Mob behavior, shared kills and boss rewards | Threat, elemental modifiers, on-hit effects and Mob abilities |
| [Abilities and action bar](ABILITY_SYSTEM_DESIGN.md#status) | Targeting, damage and healing, casting, cooldowns and saved ability and action bars | More effect types, other characters' casts and ability progression |
| [Character progression](GAME_FEATURES.md#level-and-experience) | Levels, experience from kills and quests, equipment requirements and stat display | Talents |
| [Quests](QUEST_SYSTEM_DESIGN.md) | Chains, objectives, quest drops, rewards, log, tracker and Quest Studio | More objective kinds and repeatable schedules |
| [Social](SOCIAL_SYSTEM_DESIGN.md) | Parties, Shard chat, silencing, mutes, friends, presence, blocks, private messages and Shard invitations | Reporting, guilds and group search |
| [Character visuals](EQUIPMENT_VISUALS_DESIGN.md) | Human bodies, appearance choices, garments, hair, cloth, weapons and tools | More races and body types, final art |
| [Operations](DEPLOYMENT.md) | Release impact against running services and a local client publication folder, server images, production-like stack, smoke test, monitoring, stress tools, network simulation and bots | Alert delivery, hosting, image registry and automated deployment |
| [Benchmark](BENCHMARK.md) | Server studies, client routes, replay, integrated diagnostics, capacity checks and dashboard | [Reference runs, scored client tasks and calibration](BENCHMARK_PLAN.md) |

## Engineering Standard

Every system has one of three maturity levels. The level says how settled its design is, never
how carefully its code is written: tests, zero warnings, formatting, documentation in the same
pull request, server authority, and the trust boundaries apply at every level.

| Level | Means | Rule |
| --- | --- | --- |
| Foundation | The boundaries and contracts are settled, and other systems build on them | A contract change needs a design decision and a path for the stored data, content, and clients that depend on it |
| Provisional | It works and is tested, but the game has not yet shown what it needs from it | Its design, formats, and numbers may change without a compatibility path while there are no live players. Build what the next system on top needs, not more |
| Temporary | A stand-in that will be replaced | It carries `Temporary` in its name where it is code, is replaced instead of extended, and nothing depends on it beyond the seam it sits behind |

A new system starts as Provisional. It becomes a Foundation in a pull request that says why,
when three things are true: gameplay content uses it, someone who did not build it has reviewed
it and the findings are fixed, and, where it carries load, a stress workload measures it against
the [scale target](PROJECT_ARCHITECTURE.md#scale-target). A Foundation whose contract must be
redesigned goes back to Provisional in the pull request that starts the redesign.

### Maturity By System

| System | Level | Still open |
| --- | --- | --- |
| Accounts, account sessions, and authentication | Foundation | Password change and reset, email verification and logging out everywhere remain open. |
| Topology, placement, runtime fencing, and leases | Foundation | |
| Item custody: the transaction kernel, idempotency, the death partition, and corpse custody | Foundation | |
| The realtime threading contract and the authority lanes | Foundation | |
| The protocol schema, its generator, and the codec checks | Foundation | |
| Shared movement simulation, prediction, and reconciliation | Foundation | |
| The content compilers and their verification | Foundation | |
| [Benchmark core](BENCHMARK.md) | Provisional | Server, client and integrated measurements with a dashboard. Scoring and reference hardware still need calibration. |
| Module and assembly boundaries with their guard tests, and the quality gate | Foundation | |
| Snapshot encoding and replication scheduling: full-state records, the interest set with its entry budget, the far refresh, and the missed states | Foundation | Full-state snapshots without delta coding, in [records](REALTIME_PROTOCOL.md#remote-entity-record) of 8 bytes that need no other packet. No load scenario enters a crowd on a slow line, which a worker test covers; a hook that fails after a spawn was sent is not isolated |
| Protocol versioning | Provisional | Explicit one-way compatibility for [reviewed wire changes](REALTIME_PROTOCOL.md#versioning). Simulation and collision stay exact. |
| The sealed realtime transport: the join proof, the key schedule, and the sealed datagrams | Provisional | One cipher and no new keys within a session; the service channel between worker and GameService must be private by deployment |
| Content delivery to the client | Provisional | [Server-first updates](PROJECT_ARCHITECTURE.md#server-first-updates) cover game data, text and optional Windows x64 Addressables releases including Worlds and collision. The first release downloads a complete snapshot. One locale. |
| [Player-facing text](UNITY_CLIENT_ARCHITECTURE.md#content-text) | Provisional | Temporary panels and the F2 and F3 menus keep English literals. Technical diagnostics go to the log. |
| Parties | Provisional | Invitations require a visible player. Seats and shared kills live on one worker. |
| Shard chat | Provisional | One worker delivers all three channels. Session silences and account mutes work. Account filters also apply to queued delivery. |
| SocialService | Provisional | Account friends, privacy, private messaging, Shard invitations, session checks and versioned Shard filters. [Several instances](SOCIAL_SYSTEM_DESIGN.md#several-instances) can share the accounts. One is the default. Full-stack capacity remains to be measured. |
| [Player presence](GAME_DESIGN.md#logout-and-disconnect-rules) | Provisional | Only the latest position is saved. Any change to World collision invalidates it. Body times apply everywhere. Deletion during an active session is undecided. A character can be attacked before its client confirms entry. |
| The collision data format and its streaming | Provisional | |
| Database migrations: the runner, the frozen history, the expand and contract rule with its checks, and the `migrate` command | Foundation | The contracts that drop `ticket_hash` of `202611171400_join_ticket_transport_key` and `request_payload` of `202612271000_item_operation_results` are open and listed. A seeder's plan tolerates a missing table but not a missing column. The baseline puts the local Fleet, Node, and Shard rows into every database |
| Retention and scheduled maintenance | Provisional | Not measured at a table that holds 14 days of history: the soak judges two tables at four minutes of depth. Retention deletes and has no archive, and of the history tables only `item_operations` has a vacuum setting of its own |
| The economy audit: its checks, the scheduled run, the `audit` command, and its use in the load tool and the tests | Provisional | It reports discrepancies. Repair tools, admin screens and a history browser remain open. Conservation is checked only per retained operation and only for the operation kinds of Items |
| Worker and GameService resilience: lease durations, heartbeats, and backpressure | Provisional | Reviewed with the findings fixed, but only one fault is measured: a GameService outage of 60 seconds at 100 players. At 500 players the generator fell behind, so the run does not count, and a PostgreSQL restart, a Redis stall, a worker kill with players, a partition, and a slow GameService have no scenario. A replaced runtime can evict its live replacement under gross clock skew, as [Architecture](PROJECT_ARCHITECTURE.md) describes |
| [Several GameService processes](SERVICE_FEATURES.md#several-processes-of-a-service) on one database: the choice of a process per call, the repeat rules, and the check beside running processes | Provisional | Measured with two processes on one machine. A machine that goes away is covered by tests of its parts, not by a run. |
| [DirectoryService](GAME_SERVICE_MODULES.md#the-directory-service) | Provisional | The local and the production-like stack run with one or two Shard Groups, and characters move between them. No second group is open to players, and every database has one copy. |
| [World places and transitions](GAME_FEATURES.md#moving-between-places) | Provisional | Startup checks every arrival. Lighting still needs tuning, Examine lacks an opening name and client measurements count transitions as unexplained jumps. |
| World actors, interaction, and capabilities | Provisional | |
| [Day and night](GAME_FEATURES.md#day-and-night) | Provisional | One surface palette and cycle across Worlds. Weather and seasonal variation are outside this first version. |
| Combat, Mobs, and their numbers | Provisional | |
| Quests | Provisional | |
| [Ability catalog and execution](ABILITY_SYSTEM_DESIGN.md#status) | Provisional | Limited effect and target combinations. Heals cannot be critical. Consumable cooldowns expire on logout. |
| [Combat HUD](GAME_FEATURES.md#combat) | Provisional | No other players' casts, status effects or key rebinding. Approaching for a hostile ability stops at weapon range. |
| [Stored ability and action bars](ABILITY_SYSTEM_DESIGN.md#the-ability-bar-and-the-action-bar) | Provisional | Every character can use the whole catalog. The action bar accepts only consumables. |
| Character progression: levels, experience, and the progression rules | Provisional | Every number is a first draft for balancing |
| Economy, vendors, and gathering | Provisional | |
| Character visuals | Provisional | [Crowd performance](UNITY_CLIENT_ARCHITECTURE.md#crowd-performance) misses the frame target with 400 visible bodies. [Garment overlap](EQUIPMENT_VISUALS_DESIGN.md#how-garments-meet) still exposes trousers and skin at the hip in motion. |
| The building cutaway: the open buildings, their hidden storeys and cut walls, the fade, and the concealed characters | Provisional | The limits are listed in [Building Cutaway](UNITY_CLIENT_ARCHITECTURE.md#building-cutaway) |
| The occluded character silhouette: the marked renderers, the renderer feature, and its shader | Provisional | Only the local player's character is marked. The color is a first value not yet tuned in play, and the limits are listed in [Occluded Character Silhouette](UNITY_CLIENT_ARCHITECTURE.md#occluded-character-silhouette) |
| The art pipeline | Provisional | |
| Buildings from Blender: the building convention, its validation, and the import that gives a model its colliders, its point lights, and its cutaway, with tiling textures painted by a script | Provisional | One building, the pilot keep, with one painter and one tile per material; no decals, texture atlas, or levels of detail from Blender |
| The content tools and the World Builder | Provisional | |
| [Water in underground rooms](DEVELOPMENT_WORLDS.md#underground-room-authoring) | Provisional | Only the cave kit supports water. Elevation changes need separate level bodies joined by waterfalls. Flow, foam and churn need tuning in play. |
| [Client session and scene flow](UNITY_CLIENT_ARCHITECTURE.md#client-session-state) | Provisional | The client sets its reconnect window independently of the worker's body lifetime. |
| The UI kit, item illustrations and the windows built on it | Provisional | |
| The UI window manager: the layer table, the window stack, Escape, the keys of the interface, and the typing guard | Provisional | No dragged windows, saved positions, or docking |
| [Control panel](CONTROL_PANEL.md) | Provisional | Local only. Admin, Operations and Benchmark. Admin has one key for all operators and no teleport, quest tools or announcements. No live client telemetry, and no traffic between SocialService and the players. |
| Monitoring, the client measurements, stress tools, the network impairment proxy, and bots | Provisional | |
| [Server images, production-like stack and smoke test](DEPLOYMENT.md) | Provisional | Local topology and certificate authority. See [deployment gaps](DEPLOYMENT.md#not-there-yet). |
| The game menu | Provisional | [Graphics](GAME_FEATURES.md#graphics) is the first functional Settings category |
| The client's player build, its environments, and the build stamp | Provisional | Windows x64 with IL2CPP, one DirectoryService address per environment and a local publication folder. Signing, installer and automatic updates remain open. The F2 Debug menu is available in release builds. |
| The panels named `Temporary` | Temporary | Move onto the UI kit |
| The development Worlds | Temporary | Test maps, replaced by the first real World |
| Missing item art fallback | Temporary | A grey cube when an item has no available icon |

## Where To Read Next

The [documentation map](README.md) lists every document. Most readers continue with
[Project Architecture](PROJECT_ARCHITECTURE.md), [Game Design](GAME_DESIGN.md), and
[Local Development](LOCAL_DEVELOPMENT.md).
