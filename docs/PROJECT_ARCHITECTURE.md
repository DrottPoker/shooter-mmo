# Project Architecture

- [Vocabulary](#canonical-terminology), [topology](#topology-model),
  [connections](#system-context) and [ownership](#repository-boundaries).
- [Worker threading](#realtime-server-structure-and-threading-contract),
  [adding a feature](#registering-a-realtime-feature) and [performance](#realtime-performance-contract).
- [Server-first updates](#server-first-updates), [client compatibility](#client-and-server-agreement),
  [storage](#durable-data-model) and [trust boundaries](#trust-boundaries).
- [Runtime flows](#core-runtime-flows), [joins](#join-and-reconnect),
  [disconnects](#leave-disconnect-expiry-and-failover) and [operations](#health-and-operations).

Implemented behavior with its routes, error codes, limits, and defaults is in
[Service Features](SERVICE_FEATURES.md). GameService module internals are in
[GameService Modules](GAME_SERVICE_MODULES.md), the wire contract is in
[Realtime Protocol](REALTIME_PROTOCOL.md), telemetry is in
[Monitoring](MONITORING.md), and Unity internals are in
[Unity Client Architecture](UNITY_CLIENT_ARCHITECTURE.md). The game rules are in
[Game Design](GAME_DESIGN.md), the item rules in
[Inventory And Death Loot Design](INVENTORY_AND_DEATH_LOOT_DESIGN.md), and the
world actor model in [NPC And Mob System Design](NPC_AND_MOB_SYSTEM_DESIGN.md).
Development map identities and scene coordinates are in
[Development Worlds](DEVELOPMENT_WORLDS.md).

## Canonical Terminology

The following terms are architectural contracts. Do not use `WorldServer`,
`realm`, or `world instance` as aliases for them.

| Term | Definition |
| --- | --- |
| Global Services | Durable services shared by every region and shard: DirectoryService and SocialService |
| Shard Group | One GameService with its database, and the Fleets and Shards that belong to it |
| World | Shared game content and world data, not a server or process |
| Fleet | A regional or operational compute group, such as EU or US |
| Node | One machine or container host inside a fleet |
| SimulationWorker | One headless process that runs authoritative simulation |
| Worker runtime | One process generation identified by a unique runtime id |
| SimulationAssignment | The authoritative worker-to-shard mapping |
| Shard | A player-selectable copy of the shared world simulation |
| World actor | A server-owned runtime entity created from shared World content |
| NPC | A social or service-oriented world actor assembled from composable capabilities |
| Mob | A combat-oriented world actor with AI, aggro, loot, corpse, and respawn behavior |

The complete world actor vocabulary, including resource nodes, capabilities,
and the actor identity scopes, is in
[NPC And Mob System Design](NPC_AND_MOB_SYSTEM_DESIGN.md#canonical-terminology).

There are no Zones and no Layers: one worker simulates a whole Shard, and the
project does not plan to split a Shard over several processes or to copy
crowded areas, as [Scale Target](#scale-target) describes. The two words name
nothing else either; areas with their own gameplay rules are rule areas, as
[Game Design](GAME_DESIGN.md#gameplay-rule-areas) describes.

Accounts and the names of characters are global. A character with its
progression, items and quests lives in one Shard Group, its home, and can play
on every Shard of that group, subject to the one-active-session rules. To play on
a Shard of another group it [moves](GAME_SERVICE_MODULES.md#moves) there. A Fleet
controls compute placement. The live game has one Shard Group, `group-1`. Each GameService
learns [which group it is](GAME_SERVICE_MODULES.md#the-group-of-a-database) from its settings.

## Naming

`Mmorpg` is the internal codename until the game has a product name. It is the
root of every namespace (`Mmorpg.GameService`, `Mmorpg.DirectoryService`, `Mmorpg.SimulationWorker`,
`Mmorpg.SocialService`, `Mmorpg.Server.Common`, `Mmorpg.GameProtocol`, `Mmorpg.GameSimulation`,
`Mmorpg.WorldData`, `Mmorpg.Client`, `Mmorpg.Tools`), of the project and Unity
assembly names, and of the Unity packages (`com.mmorpg.*`). Type names, file
names, and Addressables addresses never contain the codename, so a later rename
only touches namespaces, project and package names, and the test environment
variables (`MMORPG_TEST_POSTGRES`, `MMORPG_TEST_REDIS`).

`DirectoryService` is the backend process for accounts, logins, the names and homes of
characters, and the Shard list. `GameService` is the backend process of a Shard Group,
for its characters, items, corpses, and Shard placement. The modules of both have the
prefix `Mmorpg.GameService`.

Database identifiers use snake_case, such as `character_item_states`, and JSON
over HTTP and in content files uses camelCase, such as `sessionToken` and
`maximumStackSize`.

Persisted and local infrastructure identifiers keep their original names until
a deliberate migration: the `shooter_mmo` database names and users, the Docker
container and volume names, the `shooter-mmo` Redis key prefix, and the
repository name. Renaming them would orphan existing local data and caches. The
SimulationWorker codes for failed GameService calls also keep an older prefix,
such as `auth_service_timeout`.

## Topology Model

```text
Global Services
  DirectoryService
    PostgreSQL (the directory's database)
    Redis
  SocialService
    PostgreSQL (the social database)

Shard Group: group-1
  GameService
    PostgreSQL (the group's database)

World: development-world-1
  stress arena: 64 m, everything inside one interest radius

World: development-world-2
  test World: 384 m, one zone for every developed feature

Fleet: local-fleet
  Node: local-node-1
    SimulationWorker: local-simulation-worker-1
      Worker runtime: generated opaque id per process start
      SimulationAssignment: worker -> local-shard-1
    SimulationWorker: local-simulation-worker-2 (StressArena launch profile)
      SimulationAssignment: worker -> local-shard-2

Shard: local-shard-1
  Shard Group: group-1
  World: development-world-2
  Fleet: local-fleet

Shard: local-shard-2 (Local Stress Arena)
  Shard Group: group-1
  World: development-world-1
  Fleet: local-fleet
```

Both development Worlds are registered independently of shard placement from
their canonical manifests. The default local worker requests
`development-world-2` for `local-shard-1`, and the `StressArena` launch profile
requests `development-world-1` for `local-shard-2`; adding another World does
not start it or hot-swap a running shard.

A shard belongs to one fleet and references exactly one World definition at a
time. The binding is accepted runtime state, not permanent character or shard
ownership. A replacement worker proposes its configured `WorldId` on its first
heartbeat. GameService locks the shard row and may persist the new binding only
when there is no healthy assignment, pending unexpired join ticket, active
unexpired simulation session, or open durable corpse. The same transaction
creates the new assignment, so concurrent registration cannot bypass the check.
A running shard cannot hot-swap Worlds. A worker that stopped heartbeating is
treated as gone once the heartbeat timeout passes. Its pending tickets and
simulation sessions are released before the blockers are counted, so a crashed
worker cannot block a rebind until its leases expire. Open durable corpses
always block.

A node also belongs to one fleet. GameService permits an assignment only when
the worker's node and target shard belong to the same fleet. After a successful
offline World rebind, the replacement worker must start with the same `WorldId`
and matching World content.

The current safe scale unit is one active SimulationWorker per shard and one
active shard per SimulationWorker. PostgreSQL partial unique indexes enforce
both sides. How many players one shard should hold is in
[Scale Target](#scale-target).

## System Context

```text
Unity client --HTTPS--> DirectoryService --> PostgreSQL (directory), Redis
     |                       ^
     |                       +--authenticated HTTP, both ways--> GameService
     |
     +--HTTPS---------> GameService of the Shard's group --> PostgreSQL (group)
     |
     +--WSS-----------> SocialService --> PostgreSQL (social)
     |                       +--authenticated HTTP--> DirectoryService
     |
     +--sealed UDP----> SimulationWorker --authenticated HTTP--> GameService
```

The [local stack](LOCAL_DEVELOPMENT.md#local-infrastructure) uses HTTP and
WebSocket on loopback. In [deployment](DEPLOYMENT.md#tls), the proxy
terminates TLS for HTTPS and WSS. After placement the client connects to the
assigned worker directly over LiteNetLib UDP. GameService and the worker
load their own copies of the shared catalogs and check their revisions at
[World entry](#client-and-server-agreement).

The client logs in at DirectoryService. The Shard list and the answer of a join name
where the group of a Shard answers, and the client asks there for content, items, bank,
Recovery and quests, with the token of the same login.

## Repository Boundaries

### DirectoryService

DirectoryService is an ASP.NET Core process with a PostgreSQL database and a Redis of
its own. It owns:

- Accounts, password hashes, revocable account sessions, chat mutes, social tickets
  and the [private API for SocialService](SERVICE_FEATURES.md#social-api).
- Which characters exist: the account, the unique name and the home of each. The group
  has everything else of a character.
- Which character of an account plays, and on which Shard, as its
  [play](GAME_SERVICE_MODULES.md#plays), and the [moves](GAME_SERVICE_MODULES.md#moves)
  of characters between groups.
- [The Shard list](GAME_SERVICE_MODULES.md#the-shard-list), from what every group reports.
- Bounded Redis cache-aside account-session validation and distributed
  authentication rate limits. PostgreSQL remains the durable session authority.

It decides nothing about a World. A group decides whether a character may enter one of
its Shards. [The Directory Seam](GAME_SERVICE_MODULES.md#the-directory-seam) describes the
split and the calls between the two, and
[The Directory Service](GAME_SERVICE_MODULES.md#the-directory-service) the process.

### GameService

GameService is the service of one Shard Group. It hosts the ASP.NET Core game API and
owns the following data and operations.

- The characters whose home the group is, with their looks, levels, currency with its
  ledger, and every character's saved place and vitals.
- World, Fleet, Node, Shard, SimulationWorker, and SimulationAssignment records.
- Worker heartbeats, online status, capacity, runtime fencing, and failover.
- Capacity-aware shard placement and short-lived join tickets.
- Simulation sessions, with one lease for all sessions of a worker runtime.
- Transactional item catalog mirroring, the constrained durable item schema,
  and complete empty character item-state bootstrap.
- Quest catalog mirroring, every character's quest log, and the quest commands,
  which change items through the item transaction kernel.
- NPC vendor trades and gathering yields, which change items and currency
  through the item transaction kernel.
- Serving the compiled item catalog, quest catalog, ability catalog, and text
  tables by revision, exactly the files the other modules and the
  SimulationWorker of the same build run with.
- Every durable item mutation, durable corpses, the death partition, Recovery
  Storage, and item maintenance.
- PostgreSQL schema migrations plus idempotent topology and item bootstrap.

DirectoryService and GameService are hosts on the same platform, which gives both HTTP
authentication, policies, rate limiting, Problem Details, correlation ids, sensitive
response caching rules, health routes, and OpenTelemetry export of metrics, request
traces, and logs. A host and its modules deploy together.
[GameService Modules](GAME_SERVICE_MODULES.md#modules)
defines the dependency order, public contracts, table ownership, lock order
and guard tests.

Each of the two owns one bounded Npgsql pool per process, sized by
`Database:MaximumPoolSize`. It runs as one process or as
[several](SERVICE_FEATURES.md#several-processes-of-a-service) that share the
database, whose combined pools must fit PostgreSQL's connection limit. A module
therefore keeps nothing in memory that another process must know. Each connection keeps its frequent statements
prepared, up to `Database:MaximumPreparedStatements`, and PostgreSQL holds their
plans in the memory of that connection, as
[Prepared Statements](GAME_SERVICE_MODULES.md#prepared-statements) describes.

### SocialService

SocialService is a separate ASP.NET Core process. It owns friendships,
blocks, presence, preferences and private messages in a dedicated database.
It consumes tickets, checks sessions and publishes filters through the [Social
API](SERVICE_FEATURES.md#social-api). [Several
instances](SOCIAL_SYSTEM_DESIGN.md#several-instances) can share the database and
divide the connected accounts between them.
GameService decides admission to a Shard and passes filters to the worker.

SocialService and SimulationWorker never call each other. Parties and Shard
chat stay on the worker during social maintenance. See
[Social System Design](SOCIAL_SYSTEM_DESIGN.md#who-owns-what) for the split
and [failure modes](SOCIAL_SYSTEM_DESIGN.md#when-a-part-is-down).

### SimulationWorker

`SimulationWorker` is a .NET Generic Host console application. It does not host
ASP.NET. LiteNetLib owns its UDP endpoint. It owns:

- UDP admission, protocol validation, and join and leave handshakes.
- Exact worker runtime identity and its GameService registration lease.
- Active simulation sessions and connection-to-entity bindings.
- Lingering bodies: the entity of a character whose connection ended while its
  session goes on stays in the world for its body time.
- Server-assigned network entity ids and reliable spawn and despawn.
- Fixed-rate authoritative movement and collision queries.
- Input sequence processing, fixed-rate owner snapshots, and budget-scheduled
  remote snapshots.
- Spatial interest management with enter and exit hysteresis.
- Snapshot encoding reuse for peers with equal visibility and MTU-safe chunks.
- Per-peer UDP quotas, fair aggregate snapshot scheduling with reserved burst
  headroom, and low-cardinality realtime metrics.
- Server-side population gauges that distinguish real players, synthetic bots,
  and unauthenticated peers without extending the gameplay protocol.
- One lease for all its sessions, which the registry heartbeat renews, and a
  comparison of its session list with GameService once a minute.
- Live world actors: identity, spawn lifecycle, interaction authority,
  capability dispatch, Mob brains, resource node charges, and gathering timing.
- Server-authoritative combat: health, mana, targets, attack timing,
  projectiles, deaths, respawns, Mob loot rolls, and the ammunition ledger.
- Restoring each joining player's saved place and vitals and saving them in
  checkpoints and with every session release.
- Live corpse discovery, proximity, and viewer state, and worker-owned Mob
  corpses.
- Broadcasting each player's look and visible equipment.
- The development admin tools, only in the Development environment.
- Position-driven world collision chunk streaming.
- Fail-fast configuration, content, and collision validation.

Configuration lives under `src/Server/SimulationWorker/Config`. A process
receives its worker, Fleet, Node, Shard, and desired World identity through
validated configuration. `content/worlds/<WorldId>/world.json` owns map-local
identity, client scene, movement bounds, authoritative spawn, and item service
coordinates. The build copies it with the World's compiled collision and actor
runtime content into one output World directory, and selecting
`SimulationWorker:WorldId` loads that directory. Shared movement physics,
networking, quotas, interest, collision streaming, and corpse radii remain
process policy rather than map content.

#### Realtime Server Structure And Threading Contract

`RealtimeSimulationService` is a thin hosted service. Its constructor takes
the injected dependency records, `RealtimeHostDependencies` and one record per
feature that needs host services of its own, and passes them to
`RealtimeServerComposition`, the only place that creates realtime components;
`ExecuteAsync` runs `RealtimeServer.RunAsync`. The records hold host services
only. The components are not registered in dependency injection, so other hosted
services cannot reach loop-confined state. All of them live below
`src/Server/SimulationWorker/Realtime` in the `Mmorpg.SimulationWorker.Realtime`
namespace, in folders that mirror the protocol families:

| Folder | Responsibility |
| --- | --- |
| `Transport` | `LiteNetLibRealtimeTransport` owns the `NetManager` and resolves peers by id, `RealtimeConnectionAdmission` decides connection requests, `RealtimePeerSender` sends packets and protocol rejections, `RealtimeDeliveryMethods` maps the delivery of a generated message descriptor to LiteNetLib. |
| `Peers` | `RealtimePeerContext` per connection, `RealtimePeerRegistry` for the peer table, `RealtimePeerLifecycle` for connect and disconnect, `RealtimePeerSupervisor` for delayed disconnects, timeouts, invalidation, the end of an account session, and the orphan sweep. |
| `Dispatch` | `RealtimeMessageDispatcher` applies the per-packet checks and calls one route per message type from the unauthenticated or authenticated table it builds from `RealtimeMessageRoutes`, the route table that features add to, which takes each route's channel and delivery from the generated message descriptor. |
| `Operations` | `RealtimeCompletionQueue`, `RealtimeCompletionProcessor`, `RealtimeOperationTracker`, `AuthorityOperationScheduler`, and the completion records. |
| `Session`, `Movement`, `Places`, `Replication`, `Items`, `Corpses`, `WorldActors`, `Combat`, `Mobs`, `Parties`, `Chat`, `Admin`, `Persistence` | One loop-side handler per feature plus, where GameService calls are involved, a `*AuthorityOperations` class for the off-loop part. `SimulationTickLoop` runs the fixed ticks with the phases that features register in the order of `SimulationTickOrder`, `EntityPresenceReplicator` owns the interest manager, `SnapshotReplicator` owns snapshot budgets and fairness, `CombatSystem` and `MobSystem` run the combat and Mob phases, and `PlayerCombatAuthority` commits arrow batches and deaths. |

One dedicated thread, named `SimulationWorker realtime loop`, owns the realtime
state. Each iteration polls the transport, drains completed operations within a
budget, runs due simulation ticks, supervises a quarter of the peers, sweeps
orphaned sessions, and hands the queued packets to the transport at once. The
thread then blocks in a high-resolution timer wait until the next tick or the
next transport poll, whichever comes first. Every change to these types must keep the following
contract:

- Loop confinement. Every component except `RealtimeCompletionQueue` and
  `RealtimeOperationTracker` is confined to the loop thread and uses no lock.
  Off-loop code may only call synchronized services, post completions, and log,
  and it may read only the immutable `PeerId` of a peer context.
- The collision chunk loader of `WorldCollisionStreamingStore` is the one thing
  beside the loop that prepares simulation data. On one background task it
  reads, hashes, and decodes the chunks the loop asked for and puts each
  finished, immutable chunk, or why it failed, into a queue that only the loop
  drains in the collision streaming phase; it touches no loop state, and the
  loop never reads a chunk file once it runs. Before the loop starts, the chunks
  around the World spawn load synchronously.
- The thread boundary is a type boundary. A feature's off-loop part is a
  `*AuthorityOperations` class whose constructor receives only synchronized
  services, the completion queue, and a logger.
- `GameServiceAvailability` is the one host service whose state the loop reads
  on its hot path: whether GameService answers, a version that every change
  raises, and the available time that retry horizons count. The loop reads
  them through one volatile reference without a lock or an allocation; the
  registry heartbeat changes them under a lock. A feature that sends a durable
  client action to GameService refuses it while GameService is unavailable,
  through `AuthorityOperationScheduler.RefusesDurableIntent` or its
  `DurableIntentKind`, and system work that must complete waits, due at once,
  as [GameService Outage](SERVICE_FEATURES.md#gameservice-outage) describes.
- LiteNetLib callbacks run inside `PollEvents` because `UnsyncedEvents` stays
  false. A freed peer id can only be reused after its disconnect event, which is
  what makes resolving peers by id safe. Never enable `UnsyncedEvents`.
- Async work starts inline on the loop and is tracked; it is never wrapped in
  `Task.Run` or `Task.Yield`. The synchronous prefix matters: a detached release
  removes the local session before its first await, world interaction open,
  close, and rejections complete synchronously, and an uncontended corpse
  mutation acquires its gate synchronously.
- All completions use one FIFO queue across peers and features, and each
  completion names the handler that finalizes it. A pass processes at least one
  completion and stops when the budget of one eighth of a tick is used.
- A player's operation commits at GameService whether or not the peer that
  sent it is still connected, so every finalizer resolves its target through
  `OperationCompletionTargets`: the operation counts while the worker's session
  store holds the same session, current, and the character's entity exists,
  with the peer that sent it, with a peer that a reconnect bound since, or with
  none while the character is a lingering body. What the operation committed
  then reaches the character: its item, carry, and corpse state and its look.
  Its result goes only to the peer that sent it, while it still plays the same
  session generation; the item and quest log changes and the carry state go to
  the peer that plays the character now. A session that ended takes nothing. A
  failure that ends the session ends it only for the generation that ran the
  operation: a connected peer is disconnected, and a body's session is
  invalidated, so the body goes at the next tick without a release. A stale
  corpse completion releases a view reservation only for a context that still
  owns its id.
- Every durable operation of one character runs in that peer's authority lane,
  one at a time: item, corpse, world interaction, and gathering operations,
  arrow batches, and the death. Client operations queue at most eight behind
  the running one. An arrow batch and a death are system operations that the
  limit never drops: at most one batch waits, and a death rejects every waiting
  client operation.
- Peers are iterated in registry insertion order. Snapshot fairness and
  broadcast order depend on it, so the table stays a plain dictionary. A
  combatant's state, a look, a world actor's state, and a combat event go to
  the viewers of their entity instead, which the interest manager lists per
  entity, as [Interest Management](SERVICE_FEATURES.md#interest-management)
  describes.
- A tick runs the registered tick phases in the order that
  `Realtime/Movement/SimulationTickOrder.cs` declares, with the reason for each
  position; that file is the only place that decides the order. A tick runs:
  collision streaming around the players, the World spawn, the destinations
  of nearby openings, moving Mobs, and
  the places that a join or a teleport waits for, which takes the chunks that
  the loader finished in, unloads what left the unload radius, plans again
  only when an anchor changed its chunk, and hands the waiting joins and
  teleports whose places are loaded back to the completion queue;
  carry state and movement per player in entity id order, where a player
  whose own chunk or a neighbour still loads does not step; the place
  transitions, which move every living player in a transition volume to the
  other end's arrival, as [Places And Transitions](#places-and-transitions)
  describes; the grid of player positions; due world actor timers and world
  actor activity; Mob brains and movement; the combat phase; the lingering bodies whose time is up, whose
  death committed, or whose session ended; interaction revalidation every fifth
  of a second while world interactions run; the gathering pass; the changed
  looks; the interest refresh with its spawns and despawns; the far states,
  the newest states that viewers out of detail missed; the snapshots;
  corpse presence, a part of the players each time and every player twice per
  second; the notice to every joined peer when
  GameService stops or starts answering, queued chat delivery and the character checkpoint at its
  interval. The loop fills the players of the tick once, in entity id order,
  and hands every phase the server tick, those players, and the player grid.
  At most five ticks catch up before the clock resynchronizes.
- A phase that runs less often than every tick takes its ticks from
  `Realtime/Movement/SimulationTickCadence.cs`, never from a modulo of its own,
  so a snapshot tick carries the snapshots and no other periodic pass. The
  snapshots run on the snapshot ticks, every `TickRateHz / SnapshotRateHz`
  ticks, the even ticks by default. The changed looks, the interest refresh,
  and the far states run on the tick before each snapshot tick, so the
  snapshot right after them carries every entity that came into view; a spawn so leaves one tick before
  the first record of its entity, and carries that tick and the pose of that
  tick. Every other pass with a fixed period takes a lane at composition: a
  place in its period that keeps it off the ticks of the lanes taken before it
  and, where another tick is free, off the interest tick, a run that would land
  on a snapshot tick moving to the tick after it. By default the interaction
  revalidation runs on the ticks 1, 7, 13, 19, and 25 of every 30 and the party
  updates on 3 and 17. A pass whose work grows with the players around one
  place spreads it instead: corpse presence runs on every tick without a
  snapshot, where each serves the next seventh of the players, so a battle
  never gets all its presences in one tick. The character checkpoint, whose due
  tick moves with its own runs, waits for the first tick that no snapshot and
  no lane takes, at most a second. With one snapshot per tick every tick is a snapshot tick and
  the passes keep their own ticks. A test runs the composed phases and fails
  when a periodic phase works on a snapshot tick. Only the tick on which a
  periodic pass and its messages run moves, by one tick; the simulation's
  states at each tick stay the same. The world actor activity and the
  population gauges inside the world actor phase keep their ticks: the
  activity tier is part of the simulation, and the gauges cost little.
- Shutdown stops the transport, waits for in-flight operations, and then runs
  the registered shutdown steps in the order that
  `Realtime/RealtimeShutdownOrder.cs` declares: the combat authority
  commits the arrow shots it can still name exactly and the Mob kill credits that
  wait, the place and vitals of every remaining player go into one last
  checkpoint and stay for the session releases, and then combat, progression, parties, chat, peers,
  interest, bindings, entities, lingering bodies, item and carry state, corpse
  viewers, interaction leases, world actors, cached corpse views, and the
  orphan sweep state are cleared and the population gauges zeroed. `Realtime
  transport stopped.` is logged last. Other completions produced during
  shutdown are not finalized. The host runs this shutdown before it stops any
  other hosted service, as
  [Hosted Services And Stop Order](#hosted-services-and-stop-order) describes.
- A failing packet or completion disconnects only its own peer with
  `internal_error`. `RealtimeLoopGuard` runs every tick phase and every other
  step of a loop iteration, network poll, completed operations, peer
  supervision, orphan sweep, and send flush, inside a guard that costs
  nothing when nothing throws: a step that throws logs one error line with its
  name and the server tick, is counted, and is skipped for that run, while the
  later phases of the tick and the later steps run, the tick counts, and the
  clock is not touched. Each step counts its failed runs in a row, and a run
  that succeeds resets the count; at `SimulationWorker:TickPhaseFailureLimit`
  failures in a row the guard logs one critical line and ends the loop the way
  an unhandled exception does, so the shutdown below runs and the host stops.
  A phase that the later phases rely on registers with `AddPrerequisite`: the
  collision streaming does, because movement steps against the loaded chunks
  and a chunk that is not loaded is no collision at all. When it fails, the
  rest of that tick is skipped, so no player moves through missing geometry
  and no such position is saved.
  A phase that works only on some ticks, such as the snapshots on every second
  tick or the character checkpoint at its interval, registers with
  `AddPeriodic` and says for each tick whether it did its work: a tick on which
  it was not due is no run, so it neither fails nor resets the count, and a
  broadcast that fails every time it is due reaches the limit. The checkpoint
  leaves out a player whose session the worker no longer holds, so the state of
  a player that the isolation below took out in the same tick is not saved.
  A send never throws: `RealtimePeerSender` catches a packet that cannot be
  sent, counts and logs the peer's first failed send, and schedules that peer's
  disconnect, with `internal_error` when that still reaches it, so a spawn in
  the middle of an interest refresh, a despawn in the middle of a teardown, or
  a carry notice in the movement phase costs only its own peer and never the
  player's state. Taking an entity out of the world finishes also when a part
  of it throws: every removal hook runs before the first exception leaves the
  step.
  Where a phase walks players or recipients one by one, `RealtimeFailureIsolation`
  takes out only the one that failed, at the worker's call site and never
  inside `src/Shared`: a player whose movement step or look fails gets its
  session invalidated with `internal_error`, so the supervisor disconnects its
  peer and removes its entity after the tick and a body goes in the body
  phase, and once the entity is gone the session is released in the background
  without a final state; a recipient whose snapshot or look packets fail is
  disconnected with `internal_error` like a failed packet. The LiteNetLib
  connect, disconnect, and connection request callbacks are guarded the same
  way: a failed connect disconnects its peer and a failed request is refused.
  These isolated failures do not count toward the limit. The Mob phase has no
  per-Mob guard, because no path takes a single Mob out of play without combat
  and the world actors, so its failures count for the whole phase.
- Components log through the service's `ILogger<RealtimeSimulationService>`, so
  the log category and templates stay stable. Completion record names appear in
  the failure log and must not change.
- Corpse range checks keep their exact float arithmetic, and the realtime code
  never changes `src/Shared`.

`IRealtimePeerConnection` and `IRealtimePeerDirectory` are the transport seam,
and `IRealtimePeerLifecycle` is what the transport calls for a connect or
disconnect. Tests drive single components in memory with recording peers, and
`RealtimeServerHarness` drives the whole service over real UDP with a scripted
GameService. Because the loop only logs a failure and goes on, the harness
fails a test at dispose when the loop guard counted a failure that the test did
not declare with `ExpectLoopFailures`.

#### Registering A Realtime Feature

A realtime feature does not edit the tick loop, the dispatcher, session
handling, or the shutdown. It is one composition unit in the folder of the
feature, `Realtime/<Feature>/<Feature>Feature.cs`, that creates the feature's
components and registers what they need in `RealtimeFeatureRegistries`.
`RealtimeServerComposition.Create` builds the infrastructure, creates the units
in dependency order, closes the cycles, and builds the server; afterwards only
the loop thread reads the registries.

A unit takes three kinds of input, all as constructor or method arguments, so
the compiler checks the construction order:

- `RealtimeCoreServices`, one value with what almost every feature takes: the
  configuration, the logger, the registries, the host services that more than
  one feature uses, the loop infrastructure (clock, completion queue, operation
  tracker, metrics, admission guard, peers, sender, presence, and the authority
  scheduler), and the session plumbing that every authority operation uses: the
  carry state synchronizer, the session operations, and the teardown.
- Its own dependency record, when the feature needs host services of its own,
  such as `ItemDependencies` or `CombatDependencies`. The record sits in the
  unit's file with its `Register` method, which `Program.cs` calls once, and,
  where tests run without the feature, a `CreateDefault` that gives the
  feature's behavior without host services. A host service that more than one
  feature takes belongs in `RealtimeHostDependencies` instead.
- The other units it needs, which expose only what their dependents use.

The units, in the order the composition creates them, are appearance, quest
progress, progression, player combat, items, corpses, world actors, session,
combat, quests, admin, parties, chat, persistence, movement, places and snapshots.
Combat reads a shared `PartyRoster`. `PartyFeature` owns its mutations and
registers after progression so that a reconnect can publish the current
level. It samples vitals after combat on its own cadence lane. The roster,
seat deadlines and pending invitations are local to the loop thread.
`ChatFeature` reads that roster, shares session silences with invitations
and drains its [broadcast queue](SERVICE_FEATURES.md#shard-chat) after
replication. Its limits and evidence stay on the loop thread.
Player combat and quest progress
are units of their own because the other operation features need the combat
gate, and the combat gate needs quest progress, before the combat simulation and
the quest intents can exist. A cycle that constructor arguments cannot close stays closed
by a settable property in one marked block of the composition, each with its
reason: presence and the appearance replicator, the combat authority and the
session handler, and the world actor driver and the Mobs of combat. Combat
closes the cycles between its own components in the `CombatSystem`
constructor. A unit registers:

- A message route. The handler class adds its route to `RealtimeMessageRoutes`
  in a static `AddRoute`: the message type, the rejection code and text for a
  wrong channel or delivery, the handler, and optionally a rule that rejects the
  message in some peer states. The code and text are client protocol and stay
  next to the handler. Every client-to-server message type needs exactly one
  route, and the dispatcher fails the composition when two routes name one
  type.
- A tick phase. The feature adds a position with its reason to
  `SimulationTickOrder` and registers its phase there through
  `SimulationTickPhases.Add`, usually from an `AddTickPhase` method. The phase
  receives the `SimulationTick` and must not allocate per tick. Two phases with
  one position fail the composition with a message that names both.
- A lifecycle hook. `RealtimeLifecycleHooks` has player-placement,
  player-joined, connection-ended, player-removed, spawn-sent, and
  player-changed-place hooks. The hooks of a player's way in, placement, joined,
  and spawn-sent, and the player-changed-place hooks run in the order the units
  add them. The hooks of its way out, connection-ended and
  removed, run in reverse: teardown mirrors setup, so the last feature to join a
  player is the first to see it go, while the features it builds on still hold
  the player. A placement is asked where the new entity of a joining session
  starts, and a reconnect that keeps its entity asks none; the first placement
  that returns a place wins, and without one the player starts at the World
  spawn. The join places the entity on that place's ground once its collision
  chunks are loaded, and asks again when it had to wait. A connection-ended hook runs when a player's
  connection ended while its session goes on, right after its entity became a
  lingering body; the entity stays, and a removed hook follows only when the
  body goes. A join reaches the GameService availability notice, then combat,
  then the admin tools, and then persistence, a connection that ends reaches
  combat, and a removal reaches persistence, then combat, and last the core's
  release of a player that the loop took out. A player-changed-place hook runs
  when `PlayerRelocation` moved a living player into another place, as
  [Places And Transitions](#places-and-transitions) describes; combat adds the
  only one.
- Per-character state. A store that keeps state per character and simulation
  session implements `ICharacterSessionStore` and joins
  `CharacterSessionStores.Create`, which `Program.cs` registers once. Session
  teardown on the loop and `SimulationSessionReleaseService` remove the state of
  an ended session from every store. `CharacterSessionRemovals` adds the
  occasions on which only some stores lose state: an entity that a newer
  session replaced takes the item state and the look, a release that GameService
  confirmed takes the item state, and the realtime shutdown clears the item
  state.
- A shutdown step. The feature adds a position with its reason to
  `RealtimeShutdownOrder` and registers its flush or clear step there through
  `RealtimeShutdownSteps`. The steps run in that order once the transport
  stopped and in-flight operations finished, and two steps with one position
  fail the composition. The composition registers the steps of the shared state
  that no feature owns.

A new feature therefore adds its unit file and its components in its folder,
and edits one line in `RealtimeServerComposition.Create`. When it has a
dependency record, it also adds one parameter to `RealtimeSimulationService`
and passes it on, one member to `RealtimeServerDependencies`, one `Register`
line to `Program.cs`, and one record argument wherever tests construct the
service: `RealtimeServerHarness` and the four direct constructions in
`RealtimeSimulationServiceTests` and `RealtimeEntityLifecycleTests`. A tick
phase or a shutdown step adds one constant to `SimulationTickOrder` or
`RealtimeShutdownOrder`. Items, for example, is `Realtime/Items/ItemFeature.cs`
with `ItemDependencies`, its `Register`, and the unit, beside
`ItemOperationHandler` and `ItemAuthorityOperations`; the shared files hold one
`ItemFeature.Add` line, the `items` parameter and argument of
`RealtimeSimulationService`, the `Items` member of
`RealtimeServerDependencies`, one `Register` line, and one record argument in
each of the five test constructions.

Persistence, `Realtime/Persistence/PersistenceFeature.cs` with
`PersistenceDependencies`, is the first feature written against this structure.
It registers a placement, the joined and removed hooks, the character
checkpoint phase, and the character state flush shutdown step. It takes
combat's unit and reads the vitals from combat's combatants when it needs them,
also in its removed hook, which runs before combat's. It also takes the release
service's `CharacterFinalStateStore`, which carries a captured final state to
whichever path releases the session. A lingering body is an entity like any
other to it: the checkpoint saves it, and its removed hook captures its final
state when the body goes.

Lingering bodies are session plumbing in `RealtimeCoreServices`, because the
teardown, the peer lifecycle, the supervisor, and combat need them before the
session unit exists. `Realtime/Session/LingeringBodies.cs` holds the bodies by
character and by entity with each body's end tick, and
`RealtimeSessionTeardown.LeaveBody` turns the entity of a connection that ended
into a body: it unbinds the peer, halts the movement, starts the body with the
peer whose lane still holds the operation that runs for it, and raises the
connection-ended hooks. The completion target that every operation finalizer
resolves, `Realtime/Operations/OperationCompletionTargets.cs`, is core too, so
an answer that arrives after the connection ended reaches the body or the peer
that came back. `RealtimeSessionTeardown.EndForAuthorityFailure` ends the
session of an answer that says it cannot go on, except for an answer that says
the account session ended, which only ends the connection of the peer that
plays the session and records the end in the session store, so a body stays
as it is. The supervisor ends the connection of a peer whose session the store
marks that way, which the registry heartbeat does when its answer names the
end. The session unit, `SessionFeature`, registers the leave route, the
`LingeringBodyTimer` tick phase, and the step that clears the bodies at
shutdown. Combat registers the connection-ended hook, which drops
the body's target and attack in its windup and lets the combat authority commit
the body's work without a peer; it puts a body's end after every hit and asks
for its end once its death committed.

`RealtimeFeatureRegistrationTests` pins the composed tick phases, routes, hooks,
the order the hooks run in, and shutdown steps, `SimulationTickLoopTests` pins
that a tick allocates nothing beyond its phases, that the character checkpoint
phase allocates nothing on a tick when it is not due, that 500 lingering
bodies add nothing to a tick that ends none of them, that collision streaming
and movement neither plan nor allocate while no anchor changes its chunk, that
the world actor phase allocates nothing on ticks that change no tier, and that
a corpse presence broadcast that changes nothing sends and allocates nothing,
all with the guard around every phase,
`RealtimeCollisionStreamingTests` pins that a mover, a join, and an admin
teleport wait for chunks that still load and that the loop reads none of them,
and `RealtimeLoopFailureTests` pins what one failing
player, recipient, or transport callback takes out,
`RealtimeInFlightOperationTests` pins that an operation answered after the
connection ended reaches the body or the peer that came back, and nothing of a
session that ended, and `CharacterSessionStoresTests` pins the occasions of each
store.

#### Hosted Services And Stop Order

`SimulationWorkerHostedServices` registers the hosted services in their start
order: `RealtimeSimulationService`, `SimulationSessionComparisonService`,
`SimulationWorkerHeartbeatService`, `GameServiceOutageMonitor`,
`DurableCorpseRestorationService`, `RealtimeMetricsReporterService`, and
`SimulationWorkerHealthFileService`, which writes the file that a container
health check reads. The realtime service binds the UDP port before anything
else runs, so a port it cannot bind fails the start before the worker
registers. The worker heartbeat registers once the transport listens, and
corpse restoration waits for the
registration lease that the heartbeat renews. The outage monitor stops the
worker when no registry heartbeat succeeded for the outage tolerance, as
[Runtime Identity And Assignment Safety](#runtime-identity-and-assignment-safety)
describes.

The generic host stops hosted services in reverse order, after it called
`StoppingAsync` on every `IHostedLifecycleService`. `RealtimeSimulationService`
runs its whole shutdown in `StoppingAsync`, so a graceful stop runs in this
order:

1. The realtime shutdown: every connected peer gets a `ServerDisconnect` with
   the reason of the stop, `server_shutdown` for a normal stop and for lost
   authority and `game_service_outage` when the outage tolerance ran out. Once
   LiteNetLib sent it, the worker disconnects every peer with the same message
   as the disconnect's data, as
   [The Reason In The Disconnect](REALTIME_PROTOCOL.md#the-reason-in-the-disconnect)
   describes, and waits until every client confirmed its disconnect, half a
   second at most, while LiteNetLib sends the disconnect again every 300 ms.
   Then the transport stops, the
   work that waits for GameService gives up, in-flight operations finish, the
   combat flush commits arrow shots and Mob kill credits with the session
   credentials and gives a death that has not committed one more attempt, with
   the operation id that every retry uses, and the character state flush saves
   the place and vitals of every remaining player, a lingering body like a
   connected one, in one last checkpoint, while every session and the
   registration still hold. A death that committed, in that attempt or before,
   is saved as the respawn leaves the character; one that did not leaves the
   last state that the character had alive, as
   [Character Place And Vitals](SERVICE_FEATURES.md#character-place-and-vitals)
   describes.
2. The metrics reporter, corpse restoration, and the outage monitor stop.
3. The worker heartbeat clears the registration lease and marks the runtime
   offline through `/offline`.
4. The session comparison service releases every local session.

The steps that call GameService each may spend a call timeout, so the host's
shutdown timeout is a setting of the worker, `SimulationWorker:ShutdownTimeoutSeconds`,
40 seconds by default and validated to be at least 6 call timeouts plus 3 seconds:
the in-flight operations, the arrow batch and the Mob kill credits of the combat
flush, the last checkpoint, going offline, and the session releases. The host's
own default of 30 seconds would not cover them, and a container's stop grace
period must stay longer than the setting, as [Deployment](DEPLOYMENT.md#settings-that-must-be-set)
says.

The combat work and the last state of a session are therefore committed before
the session is released or the runtime goes offline. Going offline releases
every session of the runtime, so a release that follows saves no final state;
it carries one only when the last checkpoint failed, for the case that going
offline failed too. While GameService does not answer, the combat flush, the
last checkpoint, and the releases send nothing, since each would only spend
its timeout, and going offline gets one attempt.
`SimulationWorkerStopOrderTests` runs the hosted services in a generic host
against the scripted GameService and pins this order.

### Server Common And Telemetry

`src/Server/Common` (`Mmorpg.Server.Common`) contains backend helpers that have
more than one backend consumer:

- Optional root `.env` loading.
- Connection-string parsing for PostgreSQL, Redis, and service endpoints.
- The common health response models.
- Identifier validation and deterministic scoped GUIDs for derived ids.
- The precise loop timer that the realtime loop waits with.
- File loaders for World manifests, the compiled item catalog, and the
  character appearance content.

It must not become a dumping ground for feature logic. `src/Server/Telemetry`
(`Mmorpg.Server.Telemetry`) builds the OpenTelemetry pipeline for
DirectoryService, GameService and SimulationWorker,
as [Monitoring](MONITORING.md) describes.

### GameProtocol

`src/Shared/GameProtocol/Runtime` is a local Unity package and the single source
for the binary realtime contract. `src/Shared/DotNet/GameProtocol` compiles the
same files for backend processes and tests.

The protocol is described once in
`src/Shared/GameProtocol/Schema~/realtime-protocol.json`. `tools/ProtocolGenerator`
turns the schema into `Runtime/Generated`: the version, channels, limits,
`RealtimeMessageType`, the message descriptors, the protocol enums, and the
models, codecs, and validation of every message family. The static
`RealtimeProtocol` facade is one partial class: `RealtimeProtocol.cs` holds the
framing and the span-based packet reader and writer that every generated codec
uses, and a family keeps a folder only for its hand-written cross-field rules.
[Realtime Protocol](REALTIME_PROTOCOL.md) describes the wire format, the schema,
the families, the descriptors, and the versioning rules.

### Realtime Performance Contract

Every new replicated or authoritative gameplay feature must define its load
shape before it can be treated as complete:

- State the worst-case producer count, recipient count, update cadence, encoded
  bytes, and database operations per player action, at the population of the
  [Scale Target](#scale-target).
- Keep owner feedback, input acknowledgement, session leases, and reliable
  authority results independent from degradable remote presentation traffic.
- Batch or reuse identical encoded state across recipients. Do not encode the
  same immutable update once per viewer.
- Put a bounded scheduler, queue, or aggregate coordinator in front of shared
  resources. One hot aggregate must not consume one database connection per
  waiting client.
- Keep every unreliable packet within LiteNetLib's `1023` byte single-packet
  limit. Do not depend on hidden transport fragmentation.
- Define the overload behavior explicitly. Dense remote state may reduce its
  update cadence by distance, but owner reconciliation must remain fixed-rate
  and measurable.
- Add low-cardinality timing, backlog, allocation, byte, fan-out, and deferred
  work telemetry for any new high-frequency path, register its meter for export,
  and keep its recording allocation-free.
- Extend `StackStressGenerator` with a stable workload before raising a
  supported player tier. Compare the same mode, seed, bot count, ramp, and
  duration before and after an optimization. Measure a change of interest,
  snapshot encoding, or the byte budgets first with the
  [replication benchmark](STACK_STRESS_TESTING.md#replication-benchmark),
  whose byte and record numbers are deterministic.

Per-entity tasks, timers, database sessions, and HTTP polling remain prohibited
for moving populations. A feature that introduces all-to-all work must either
prove the bounded tier or add spatial, frequency, or byte-budget degradation.

Movement replication is built to this contract, on the single realtime loop:

- The interest index keeps every entity in a cell of a spatial hash and moves
  it only when it changes cells; each connection refreshes its visible set and
  its near tier once every three snapshots, the connections in turn, and the
  work of a refresh grows with the entities around the observer, not with the
  World, as [Interest Management](SERVICE_FEATURES.md#interest-management)
  describes. A connection also gets only a budget of entities into its view per
  refresh, the nearest first, and only while its reliable queue has room for
  them and for the despawns of what leaves, so a crowd that enters a view is a
  few bursts of reliable spawns that follow what the client acknowledges, and
  never one that fills the connection's reliable queue.
- Each entity's remote record is quantized once per snapshot, and a recipient
  gets a record only when it is due: new in view, changed, stopping, or due
  for its refresh, near entities at the snapshot rate and far ones at a third
  of it, within a byte budget per player that takes the nearest first, as
  [Entity Registry And Replication](SERVICE_FEATURES.md#entity-registry-and-replication)
  describes. The owner snapshot goes out at the full rate before any remote
  record.
- Every packet of a broadcast, owner and remote, is written into a reusable
  buffer that the transport copies, so the snapshot path allocates nothing per
  recipient. The scheduler keeps each recipient's state parallel to its
  visible list and remembers where each entity's record is, so it looks an
  entity up only when its view or its record moved.
- The [replication benchmark](STACK_STRESS_TESTING.md#replication-benchmark)
  measures the bytes, records, update rates by distance, and the time of the
  interest and broadcast phases in three layouts, and its small layout pins
  every deterministic number in a test that runs with every test run.

### GameSimulation

`src/Shared/GameSimulation/Runtime` is the shared fixed-step simulation source.
Unity uses it directly as a local package and `src/Shared/DotNet/GameSimulation`
compiles it for SimulationWorker.

It owns click-to-move path following, the path limits, the route planner,
carry-state encumbrance, gravity, facing, capsule collision against oriented
boxes and one-sided triangles, steps, slopes, bounds, collision raycasts, and
collision-data codecs. A collision raycast searches its ray in stretches, the
first 16 m long and each next twice as long, and ends in the stretch with the
nearest entry, so its cost follows the shapes near the ray and not the ray's
length. `MovementPathPlanner` runs A* on a fine internal grid
sampled from the collision world, with several walkable levels per cell, and
string pulls the route into at most 32 waypoints. The Unity client plans player
routes with it, and SimulationWorker plans Mob routes with the same code. Its
carry wrapper delegates capacity, hard-cap, and multiplier arithmetic to the
pure WorldData item rules. A carry tuple above the hard cap is valid, because
death can leave an involuntary overflow. Only voluntary transitions are
limited, through the shared `EncumbranceRules.IsAllowedVoluntaryTransition` rule
that GameService and the Unity target advisor both use. It has no Unity,
transport, database, or presentation dependency.

Movement is bit-identical in .NET and Unity:

- Shared simulation math wraps every float intermediate in an explicit `(float)`
  cast. Unity's Mono runtime keeps float intermediates in double precision and
  rounds only stored values, while .NET rounds every operation, so without the
  casts Unity prediction drifts from the worker. Sine, cosine, and arctangent
  come from the platform C runtime in double precision and are rounded to
  float, so a libm difference between platforms only matters in the rare case
  where it crosses a float rounding boundary. The world actor compiler rounds
  every float step of its spawn group and area placement the same way, so the
  Unity Editor places exactly what the .NET tools place.
- `GameSimulationCompatibility.Revision` names the movement simulation revision.
  Workers report it in their heartbeat, the client refuses a placement or join
  acceptance with another revision, and every change to movement results needs
  a new revision. A golden test runs one shared
  movement scenario in .NET and in Unity EditMode and pins the revision together
  with a fingerprint of the result, and a second fingerprint pins the route
  planner, so a movement change without a revision bump, or a runtime that
  diverges, fails.

Combat is not part of GameSimulation. Nothing about combat is predicted, so it
runs only in SimulationWorker, as
[Server-Authoritative Combat](#server-authoritative-combat) describes.

### WorldData

Authored content and compiled data are separate. `content/` at the repository
root is the only authored source: the item, actor, and quest catalogs with one
file per definition, the combat rules, the character appearance content, and one
directory per World with its `world.json`, actor spawns, and collision source.
The `src/Shared/WorldData` Unity package holds the shared domain rules and
compilers, the Unity content tools, and the deterministic data compiled from
`content/` below `Generated/`. `Mmorpg.WorldData.Content.ContentLayout` defines
every content and generated location and the definition file naming rules for
Unity, the .NET tools, and tests. A shard references one World and its worker
loads that World's manifest and compiled data. [Game Content](../content/README.md)
describes the layout and the pipeline.

`tools/WorldCollisionCompiler`, `tools/ItemCatalogCompiler`,
`tools/WorldActorCompiler`, and `tools/QuestCatalogCompiler` share the
`tools/ContentPipeline` library for their command line, strict JSON parsing, and
generated-file verification. Each compiles every World at once and fails
verification for stale or orphaned generated data. The quest compiler reads the
compiled items, the compiled actor catalog, and the compiled spawns of every
World, so it runs after both. `tools/WorldCollisionCompiler` builds and verifies the same data
consumed by SimulationWorker and Unity. Static collision is deterministic and
shared. Dynamic collision uses a mutable spatial hash behind the same
collision-query interface, leaving room for doors, lifts, and other server-owned
objects.

`content/items` owns the strict neutral item catalog source, and
`src/Shared/WorldData/Generated/Items` contains its deterministic compiled form.
The catalog has stable identities, one complete revision, per-definition and
per-tier structural fingerprints, and no Shard identity. Framework-neutral
catalog and pure rule source is compiled for Unity by the `Mmorpg.WorldData`
assembly and for .NET tooling and tests through `src/Shared/DotNet/WorldData`.
Neither compilation target becomes an authority. GameService validates and
mirrors the compiled catalog at startup, and every durable mutation reapplies
the authoritative rules in GameService.

Neutral actor definitions live below `content/actors` and compile once into the
shared actor catalog at `src/Shared/WorldData/Generated/Actors/core.actor-catalog.json`.
Each World owns its spawn authoring at
`content/worlds/<WorldId>/actor-spawns.json` and its compiled spawns at
`src/Shared/WorldData/Generated/Worlds/<WorldId>/world-actor-spawns.json`, which
compile against the catalog, so a changed actor rewrites the catalog and no
World file.
`tools/WorldActorCompiler`, SimulationWorker startup, Unity Editor authoring,
and tests use the same framework-neutral compiler and runtime validator. Unity
scene authoring imports and exports that content but does not replace it as the
source consumed by SimulationWorker.

Quest definitions live below `content/quests` and compile into
`src/Shared/WorldData/Generated/Quests/core.quest-catalog.json`.
`tools/QuestCatalogCompiler` and the tests use the framework-neutral quest
compiler and runtime validator in WorldData, next to the shared quest rules for
availability and step progression. GameService and SimulationWorker load the
compiled catalog, and [Quest System Design](QUEST_SYSTEM_DESIGN.md#authority)
describes how they share the authority over quests.

Player-facing text is collected into text tables below
`src/Shared/WorldData/Generated/Text/<locale>/`, one per content domain. The
item, actor, and quest compilers each write the table of their domain together
with their compiled data, with keys that `Mmorpg.WorldData.Text.TextKeys`
derives from content ids, as [Text Tables](../content/README.md#text-tables)
describes. A table has its own revision, apart from the revisions of the
gameplay catalogs. The Unity client shows item, quest, and actor text from the
tables, as [Content Text](UNITY_CLIENT_ARCHITECTURE.md#content-text) describes;
the servers do not read them, and the world actor and corpse messages carry ids
only: a Mob's corpse names its actor definition, and only a character's corpse
carries a name, the one its player chose. The compiled item catalog carries no
text, and GameService stores none of it: a rename changes neither the catalog
revision nor a database row. The compiled actor catalog, the compiled World
spawns, and the compiled quest catalog carry no text either, so no server holds a text of the content
in its own data. GameService serves the text table files as they are, next to
the catalogs, as [Content Files](SERVICE_FEATURES.md#content-files) describes,
and still reads and uses no text from them; the Unity client still uses the
tables baked into its build until it resolves them from GameService at start.
The client fills the texts of a quest into its own copy of the quest catalog.

The servers send no sentence for the player either. An error, a closure, and
the notice of a committed action carry a stable code and, where the text needs
them, named values, and the client shows its own text for the code from the
messages table, which `tools/TextTableCompiler` compiles from the hand-written
`content/text/messages.json`, as [Messages](../content/README.md#messages)
describes. The English sentence that a server sends next to a code is for logs.
The messages table also holds the texts of the codes that the client gives the
failures it finds itself, such as a request that timed out, a shard that
cannot be reached, or an outdated catalog; their English diagnostics are for
logs too.

The pure item rules cover stack compatibility, Bag slot tag acceptance,
equipment compatibility, empty and non-empty Bag locations, Bag containment-cycle rejection, item policy capabilities, unitless
integer weight arithmetic, the 140 percent hard cap, the linear fixed-point
encumbrance multiplier, vendor pricing (`VendorPricing`), and the Loot all plan
(`CorpseLootAllPlanner`). GameService and the Unity client run the same rule
code, so the client shows what the server will decide. GameSimulation wraps the
carry tuple in an immutable shared movement state and applies the same
multiplier in SimulationWorker and Unity prediction. These rules have no HTTP,
PostgreSQL, UnityEngine, or SimulationWorker runtime dependency.

`src/Shared/WorldData/Editor/Items` contains the Editor-only
`Mmorpg.WorldData.Editor` assembly and the canonical
`MMORPG > Tools > Item Catalog` window. It edits the neutral authoring JSON and
invokes the same strict .NET compiler used by CI. Runtime WorldData assemblies
do not reference `UnityEditor`.

`src/Shared/WorldData/Editor/ContentTools` is the UI Toolkit foundation that the
content tools share: Item Catalog, Actor Studio, Spawn Authoring, and Quest
Studio. It provides a list with search, filters, and multi-selection; fields
that edit every selected entry at once and show a mixed state when the entries
differ; live validation with the shared compilers inside Unity, with each
finding mapped to its entry and field; the preview of the canonical files a
save writes; and undo through Unity's own Undo. Every edit
records an exact JSON snapshot of the edited content, so Ctrl+Z, the Edit menu,
and Undo History work as elsewhere in Unity, and null never turns into an empty
object on undo. A vector field edits only the axis that changed, and a
continuous edit such as a Scene view handle drag becomes one undo step. A tool
window keeps its undo state across script reloads and asks to save unsaved
changes when it closes. The undo state also keeps the content that the edits
were made on, so after a script reload `ContentEditSession` applies them again
only to the same content, merges them with content that changed on disk through
the tool's `ContentMerge`, or lets them give way. `ContentDiskState` remembers
the content files a tool loaded or saved, and a save stops when they changed on
disk since, so it never deletes or writes over a file it did not load. The
compilers, the content files, and
`ContentFileTransaction` are shared with the command-line tools, so a tool never
produces other compiled content than CI.

Each tool has its own Editor-only assembly beside the foundation:
`Mmorpg.WorldData.Actors.Editor` in `src/Shared/WorldData/Editor/Actors` holds
Actor Studio and Spawn Authoring, and `Mmorpg.WorldData.Quests.Editor` in
`src/Shared/WorldData/Editor/Quests` holds Quest Studio, which validates quests
with the shared `QuestCatalogCompiler` against the compiled items and actors.

`Assets/Editor` contains project-local orchestration tools below the shared
`MMORPG > Tools` menu root. `Inventory Item Grants` runs guarded,
machine-readable GameService Development commands and renders their response;
it never references PostgreSQL or item persistence directly, and GameService
applies every requested grant through the item transaction kernel. Its
implementation is in
[Unity Client Architecture](UNITY_CLIENT_ARCHITECTURE.md#development-item-tools).

Unity owns a separate client presentation catalog keyed by stable definition id
and loaded through Addressables. It references icons, garments, and prefab
presentation keys, holds no name, and cannot duplicate or
override authoritative gameplay fields, and server item state carries
definition ids instead of presentation assets, as
[Client Presentation](INVENTORY_AND_DEATH_LOOT_DESIGN.md#client-presentation-and-catalog-caching)
describes.

### Unity Client

`src/Client` owns presentation, input, prediction, reconciliation,
interpolation, scene transitions, HTTP serialization, the social WebSocket
and the persistent UDP client. It never owns authoritative gameplay state: it predicts movement and
item operations for display and reconciles with the authoritative results. Its
code is split into area assemblies whose dependency direction the compiler
enforces, as [Assemblies](UNITY_CLIENT_ARCHITECTURE.md#assemblies) lists, and
[Addressables](UNITY_CLIENT_ARCHITECTURE.md#content-loading-with-addressables)
loads runtime assets, including World scenes and collision, from the player
or an [asset release](UNITY_CLIENT_ARCHITECTURE.md#downloadable-assets).

The Debug menu (F2) is an observation surface for the local client. It derives
frame, prediction, reconciliation, snapshot, and payload metrics and the
player's coordinates from local state, and draws the baked collision around the
player on request. Worker process and server-wide population data stay in
SimulationWorker logs and metrics. The Admin menu (F3) holds development tools
that the servers carry out only in the Development environment: the look, the
walk speed, a teleport, full health, and invulnerability.

### Server-First Updates

Design every system so a routine balance fix, event or content release can
reach players without installing a client or closing the game. Aim for 90 to
95 percent of ordinary balance and content patches to meet that goal. This
is a design target. Count releases that require an install or a restart
separately when measuring it.

For each new system, state what the server owns, what a client must understand
and how changes ship. Use the least disruptive option that preserves authority
and compatibility.

1. Keep decisions and validation on the server. Keep server-only rules such as
   loot rolls and progression there. Send the results the player needs.
2. Express variations of known behavior as validated, versioned data. For
   example, a new combination of supported ability effects or a cooldown
   change belongs in a catalog. Give shared data stable ids, a format and a
   revision. Check every participant that uses it. Resolve and validate the
   whole set before switching between sessions. A failed refresh must leave
   the previous set usable and must prevent an incompatible join.
3. Keep presentation separate from rules. Use stable asset references so
   compatible assets can ship independently. Publish scenes, their matching
   collision and binary assets as one [asset release](DEPLOYMENT.md#asset-releases).
4. Require a client build for new client behavior, unreadable formats or
   incompatible changes to the protocol, prediction or World data. Describe
   the rollout and rollback path. Preserve exact checks where peers must agree.
   Never download executable game logic as a content patch.

A content revision is a compatibility check. It grants no authority to a
client. A client claiming the expected revision must still pass every server
check on every action. Test a stale client, a partial deployment, a failed
download and a rollback as well as an unchanged join.

### Client And Server Agreement

| Agreement | What ships together | Check |
| --- | --- | --- |
| Code | Realtime protocol and simulation code in the build | A supported [wire version](REALTIME_PROTOCOL.md#versioning) and an exact simulation match |
| World | World scenes and collision together in the player or an asset release | Exact collision match for the World |
| Rules | Item, quest and ability catalogs | GameService compares the served catalogs with the worker and the mirrored item and quest revisions before issuing a ticket |
| Client content | The three catalogs, the source locale's text tables and any pinned asset release | The client names the revision of the complete set on every join and reconnect. Only a matching set can enter a World. A worker consumes no text tables. |
| Presentation | Item presentation, icons, models and audio from the active release | Keep startup configuration, account screens and the build stamp local |

How the client fetches, checks, and caches the rules data and the text tables is
in [Content Resolution At Start](UNITY_CLIENT_ARCHITECTURE.md#content-resolution-at-start),
and how GameService serves them in
[Content Files](SERVICE_FEATURES.md#content-files).

### Tests And Tools

Backend tests live in `tests`, one test project per server module plus shared,
tools, and integration projects; unit, socket-level, and isolated PostgreSQL
tests live with the module they test. Unity tests live inside the Unity
project. [Backend Tests](../tests/README.md) describes the layout, where a new
test goes, and the database rules.

`tools` holds repository-wide verification, the content compilers, the protocol
generator, the art pipeline scripts below `tools/art`, the CI runner scripts
below `tools/ci`, and the external stress and bot tools; [Tools](../tools/README.md)
lists them. The stress and bot tools exercise the real processes and never gain
authority of their own: `StackStressGenerator` and `ActiveSimulationBots` reach
GameService only through Development-only, loopback-only, secret-protected
routes, as [Development Surfaces](#development-surfaces) describes. Their own
documents are [Stack Stress Testing](STACK_STRESS_TESTING.md) and
[Active Simulation Bots](ACTIVE_SIMULATION_BOTS.md).

### Durable Item Boundary

GameService owns the durable item schema, mirrored definitions, character item
states, top-level container identities, corpse custody, and every durable item transaction. PostgreSQL is the custody
authority. All durable commands enter one item transaction kernel,
`ItemTransactionService`, whose internals, operation kinds, and lock order are
in [GameService Modules](GAME_SERVICE_MODULES.md#items-transaction-kernel). The
item rules it enforces are in
[Inventory And Death Loot Design](INVENTORY_AND_DEATH_LOOT_DESIGN.md), and the
implemented routes, codes, and limits in
[Service Features](SERVICE_FEATURES.md#items-and-corpses).

The responsibilities split as follows:

- GameService validates and commits every custody, quantity, policy, delivery,
  and currency change. A currency change runs through the Characters wallet in
  the same transaction as the items it pays for.
- SimulationWorker owns the live authority for its Shard: proximity from the
  authoritative player position, service access derived from open
  interactions, authoritative encumbrance from committed carry tuples, the
  equipment GameService last committed for each session, live corpse discovery
  and viewer state, and worker-owned Mob corpses. It never writes inventory
  tables and holds no item collection.
- Unity sends intents and may predict an operation for display, but it never
  owns custody; a rejection rolls its prediction back.
- Redis never takes part in item custody.

Player-driven mutations arrive through two paths, which coordinate through the
same character row lock, while expiry, maintenance, and the Development
commands run as a system actor through the same kernel:

- Offline account routes submit an account actor derived from authentication
  and require the character to be offline. The transaction locks the character
  and its item state before checking active simulation-session ownership.
  Simulation admission uses the same character row lock, so a mutation and a
  session acquisition cannot both pass. Bank and Recovery Storage are never
  reachable offline.
- The live path starts with a reliable intent on the assigned worker. The
  worker serializes it in the character's authority lane and requests the
  durable mutation over the service-authenticated GameService boundary with an
  idempotent operation id. GameService revalidates the exact account,
  character, simulation session and token, active account session, worker,
  runtime, Shard, and assignment inside the same transaction as the mutation.
  The worker applies carry state and equipment only from a committed result.

The worker asserts only service access that an open interaction already
validated, and evaluates it when the operation starts. Bank and Recovery
Storage need an open interaction with a world actor whose `bank` or
`recovery_storage` capability is available. Insurance, quest item-lifecycle, and vendor actions need their own
capability, and a vendor trade carries the vendor profile of the validated
capability, never a client value. A gathering yield needs an open interaction
with a resource node. GameService uses server-owned insurance prices, quest
grant configuration, catalog item values, and vendor prices.

For local testing, SimulationWorker reads a Development-only option that makes
Bank and Recovery access globally true; startup rejects it in every other
environment. It never includes insurance and moves no authority: the worker
still supplies its evaluated access, and GameService still validates the exact
live identity and commits the durable transaction. Production therefore keeps
the interaction requirement without a separate code path or protocol contract.

Corpses follow the same boundary:

- Player corpses and content-selected boss corpses use durable PostgreSQL
  custody with a database-timed absolute expiry. GameService partitions one
  death event transactionally and expires remaining loot through one durable
  cleanup operation.
- A worker restores only open, unexpired corpses for its exact runtime and Shard
  assignment, and keeps reconciling that assignment at a bounded interval, so a
  new durable corpse becomes discoverable without a restart. Reconciliation is
  idempotent and never imports another runtime's corpse. The runtime store
  holds only GameService-provided identity, transform, presentation, section
  summaries, revision, and absolute expiry.
- Normal Mob corpses are worker-owned and disappear on restart. A live loot
  claim enters the exact-session item boundary with a deterministic grant id,
  while durable Mob corpses share the player corpse record, restoration,
  interaction, and expiry code.
- A worker-local per-corpse mutation coordinator sends at most one mutation for
  the same corpse to GameService at a time, while different corpses stay
  parallel. One hotspot therefore never occupies the database pool with clients
  waiting on the same row lock, and GameService stays the idempotent final
  transaction authority. Targeted item and container revisions let unrelated
  corpse operations commit even when the corpse revision advanced.
- Open and refresh send a complete snapshot only to the requesting viewer. A
  committed revision broadcasts one targeted delta or replacement to every
  viewer, encoded once and reused across viewers.

No database transaction stays open across a client network round trip, and no
HTTP item grant route exists: Development item packages and grants run as
process-local GameService commands through the same kernel. GameService also
bounds HTTP bodies, canonical commands, statements, and lock waits, and runs
system-authority maintenance for expiry and retention, as
[Persistence And Maintenance](SERVICE_FEATURES.md#persistence-and-maintenance)
describes.

### World Actor And Interaction Boundary

The world actor boundary adds no new service or topology layer:

- WorldData owns deterministic actor definitions, capability descriptors with
  their profile ids, factions, presentation references, spawn definitions, spawn
  groups, spawn areas, respawn profiles, resource profiles, patrol paths, and
  the Mob combat, brain, locomotion, and loot profiles.
- SimulationWorker owns live actor identity, spawn lifecycle, active state,
  authoritative interaction, range and line-of-sight validation, capability
  dispatch, Mob brains and movement, combat and death events, loot rolls, live
  resource node charges, gathering timing, and the central actor timer queue
  for its assigned Shard.
- GameProtocol carries actor presence, interaction messages, capability
  actions, gathering state, and combat, compiled from the same source for .NET
  and Unity.
- Unity owns advisory pointer targeting, immutable replicated actor and
  interaction state, prefab presentation, the uGUI panels, and Editor authoring
  tools. Authoritative vendor, quest, crafting, gathering, insurance, or combat
  behavior never lives in a MonoBehaviour.
- GameService remains the durable authority when a capability mutates items,
  currency, quests, policies, or progression.

Normal actors do not receive individual PostgreSQL rows. SimulationWorker
reconstructs their baseline from compiled WorldData when an assignment starts.
Stable actor-definition and spawn-definition ids remain distinct from fresh
worker-runtime actor and network entity ids. Selected unique actors may later
opt into durable state without changing the normal population model.

NPCs and resource nodes are event-driven. Mobs use bounded central dormant and
active scheduling buckets keyed by activity profile, tier, and tick interval. No
actor owns a task, timer, thread, database session, or HTTP poller: delayed
actor work, such as a resource node or Mob respawn, is a due-tick entry in the
central `WorldActorTimerQueue`, and resource node charges are live Shard state
that a restart restores to full. Actor visibility reuses the shared
network-entity id allocator and the existing spatial interest management, with
bounded assignment-local despawn tombstones for actor-specific interest exits.

The typed capability registry maps every supported capability kind to one
authoritative handler, and a deferred handler is the safe default for a kind
without business authority. Capability operations reuse the established
interaction session instead of adding target authority of their own. The
generic interaction flow is:

```text
Unity pointer click, approach into range, and open intent
  -> assigned SimulationWorker
  -> exact session, target, Shard, revision, range, line-of-sight, state,
     capability, and rate validation
  -> one authoritative player-to-target interaction session
  -> focused capability summary and correlated results
  -> revalidation on every later capability operation
```

The interaction distances, the validation and closure rules, and the
one-active-interaction rule are in
[NPC And Mob System Design](NPC_AND_MOB_SYSTEM_DESIGN.md#authoritative-interaction-validation).
The server measures from the authoritative player root to the closest point on
server-owned target bounds, and client hit data never proves authority. A corpse
view uses the same shared interaction lease while the corpse view and
transaction protocol stay authoritative for corpse contents.

## Durable Data Model

The directory's database and the database of a Shard Group each have a
`schema_migrations` with their applied migrations. SocialService's own database is in
[Social System Design](SOCIAL_SYSTEM_DESIGN.md).

The directory's database:

| Table | Responsibility |
| --- | --- |
| `accounts` | Global account identity, password hash, and chat mute |
| `account_sessions` | Account login sessions with their token hash, login time, the end that activity moves, and revocation reason |
| `account_characters` | The directory's entry of every character: its account, its name, which is unique in the whole game, and the Shard Group that is its home |
| `account_notes` | What a Shard Group must still hear about an account: a login that ended, or a changed mute or block filter |
| `account_character_previews` | The last preview of every character that its home reported: level, look, equipment and gold, for character select while the home does not answer |
| `character_moves` | The [moves](GAME_SERVICE_MODULES.md#moves) of characters to a home, each with the home number that it gives, and whether it arrived or was refused |
| `closed_databases`, `character_holds` | For [the opening check](GAME_SERVICE_MODULES.md#the-opening-check): the databases that went back in time and are not checked yet, and the characters that wait for support after it |
| `account_plays`, `shard_group_contacts` | The [plays](GAME_SERVICE_MODULES.md#plays) of the accounts, each the visit of one character to one Shard, and when each Shard Group was last heard of |
| `shard_group_reports` | The last report of every Shard Group about its Shards, for [the Shard list](GAME_SERVICE_MODULES.md#the-shard-list) |
| `social_tickets`, `social_block_filters`, `social_account_changes` | The one-time tickets for SocialService, each account's block filter with its revision, and the accounts whose social state changed since SocialService last asked |
| `directory_imports` | The game that [the import](GAME_SERVICE_MODULES.md#the-import-of-a-game) took in |

The database of a Shard Group:

| Table | Responsibility |
| --- | --- |
| `characters` | A character in its Shard Group, with copies of its account, name and home number, its level, and its currency balance |
| `character_departures` | The package of each character that left the group, and the moves that the group refused or that were cancelled before the character left |
| `character_arrivals` | What each character brought along when it moved to the group, and the moves that the group refused |
| `character_currency_ledger` | Append-only record of every currency change with source kind, source id, item operation, signed delta, and balance after |
| `character_appearances` | One row per character with its body model, its look choices, and whether its headwear is lowered |
| `character_ability_bars` | One row per character that changed its ability bar, with its ten slots in order, each an ability id or empty; a character without a row has the default bar |
| `character_action_bars` | One row per character that changed its action bar, with its ten slots in order, each an item definition id or empty; a character without a row has an empty bar |
| `character_simulation_states` | One row per character with its last saved World, that World's collision revision, position, yaw, health, and mana, and the simulation session and sequence that wrote it |
| `character_data_steps`, `item_data_steps` | The content revision that each data step over every character, the look check and the carry recompute, last completed for, as [Data Steps](GAME_SERVICE_MODULES.md#data-steps) describes |
| `world_definitions` | Shared World content identities, mirrored from the World manifests |
| `fleets` | Regional or operational compute groups |
| `simulation_nodes` | Machines or hosts assigned to fleets |
| `shards` | Player-selectable simulations with their Fleet, rule set, and current World binding |
| `simulation_workers` | Logical workers and current runtime metadata, including supported protocols, simulation, collision and the three catalog revisions |
| `simulation_assignments` | Historical and active worker-to-shard mappings |
| `simulation_accounts` | What the Shard Group keeps of an account that joined: its creation time, chat mute, and block filter |
| `simulation_ended_logins` | The logins that the directory told the Shard Group are over |
| `simulation_join_tickets` | Short-lived admission credentials tied to one runtime and wire version |
| `character_simulation_sessions` | The group's active simulation leases |
| `simulation_plays` | How the plays that the directory gave the Shard Group stand, and which of them the directory must still hear about |
| `item_catalog_revisions` | Applied deterministic catalog revisions and the current one |
| `item_system_settings` | Base carry capacity and the inventory and bank slot counts from the catalog's character settings, and the starting balance from its economy settings |
| `item_categories`, `item_tags`, `item_tool_kinds`, `equipment_slots` | Catalog vocabulary, kept separate by domain meaning, with display order, slot maximum quantity, and active state |
| `item_definitions` | Stable id, display metadata, category, unit weight, stack maximum, destruction capability, required character level, value in whole currency units, structural fingerprint, and active state |
| `item_definition_tags`, `item_definition_default_policies`, `item_definition_tool_kinds` | A definition's tags, default policies, and tool kinds |
| `item_definition_equipment_slots`, `item_definition_blocked_equipment_slots` | Compatible equipment slots and the slots an equipped definition blocks |
| `bag_definitions`, `bag_definition_slots`, `bag_definition_slot_tags` | Bag carry bonus and its stable general and specialized slots |
| `vendor_profiles`, `vendor_offers`, `vendor_sale_categories` | Vendor profiles with purchase and sale price basis points and active state, their ordered offers, and the categories each vendor buys |
| `character_item_states` | Character aggregate revision, carried weight, carry capacity, and the owned top-level container ids |
| `item_containers`, `item_container_slots`, `item_container_slot_tags` | Typed containers with owner binding, revision, and lifecycle, and their stable general or specialized slots |
| `item_instances` | Durable identity, definition, quantity, revision, and exactly one location: a container slot or an equipment slot |
| `item_instance_policies` | Protected-on-death and one-death insurance lifecycle records |
| `recovery_deliveries`, `recovery_delivery_items` | Per-character system deliveries with source, availability, expiry, and claim state, and their items |
| `item_operations` | Global idempotency id, canonical request hash, status, and, for [its first day](GAME_SERVICE_MODULES.md#retention), the replayable result |
| `item_operation_changes`, `item_destructions` | The append-only change audit and the [end records](GAME_SERVICE_MODULES.md#item-ends) of items |
| `set_aside_items` | The older copies of items that [the opening check](GAME_SERVICE_MODULES.md#the-opening-check) took out of the game |
| `corpses` | Durable player and persistent Mob corpses: the source, as the name of the dead character or the actor definition of the dead Mob, Shard transform, presentation key, revision, absolute expiry, close lifecycle, the owner of a Mob's corpse, and the loot group that the corpses of one Mob death share |
| `corpse_sections` | Bindings of the general inventory, equipment, and Bag sections to real item containers |
| `corpse_snapshots` | Non-interactive insured equipment and protected or insured Bag presentation metadata |
| `death_events` | One row per authoritative death event with its original operation, canonical request hash, corpse, result correlation, and the optional killer kind and id |
| `live_mob_loot_grants` | Every committed live Mob loot grant by its grant id, with the operation, character, and source corpse, so a grant commits once |
| `quest_catalogs` | The mirrored revision of the quest catalog that GameService runs |
| `quest_definitions` | Every quest id that a quest catalog held or retired, with the structural fingerprint of each quest this database mirrored and the retirement time of each retired one |
| `character_quest_logs` | One quest log per character that ever had a quest, with the revision that every quest change raises |
| `character_active_quests` | A character's active quests with their current step and acceptance time |
| `character_quest_progress` | The progress of every counted objective of an active quest's current step |
| `character_completed_quests` | A character's completed quests with the completion count and the last completion time |

Every table belongs to exactly one GameService module, as
[Table Ownership](GAME_SERVICE_MODULES.md#table-ownership) lists. Only the owner
writes or locks its rows; [Access Rules](GAME_SERVICE_MODULES.md#access-rules)
describes how other modules reach them. No statement and no
foreign key crosses between the two databases, as
[The Directory Seam](GAME_SERVICE_MODULES.md#the-directory-seam) describes.

Active account login sessions and open plays are unique by account in the directory's
database. Active simulation sessions
are unique by both character and account in the group's. This prevents one account token
from running multiple characters simultaneously, even if the token is copied to a
second client.

Every service-created character has exactly one active permanent inventory,
bank, and Recovery Storage container, and the character
item-state row references those exact owned container types. CHECK constraints
make an item instance point to one existing container slot or one character
equipment slot, never both, and deferrable partial unique indexes allow only
one item in either assignment while still permitting an atomic swap. A retired
catalog row stays with `is_active = false`, so audit records and old corpses
keep their references.

No delete path exists for accounts or characters today, but the foreign keys
define what a future delete flow removes. Deleting a character cascades its item
state, owned containers, contained and equipped items, policies, and recovery
deliveries. Item operations and change audit remain. The reference to a deleted
actor character becomes null, and an operation keeps the id of its account and a
change audit row the id of its item, which have no foreign key, as [Foreign Keys](GAME_SERVICE_MODULES.md#foreign-keys)
describes. Such a flow must go through the owning modules' contracts.

Corpse snapshots do not contain an item-instance foreign key. Real loot exists
only in section-container custody, while protected and insured real instances
use Recovery Storage. Deleting the source character may clear its corpse
reference without deleting the corpse name, transform, lifetime, sections, or
audit.

## Runtime Identity And Assignment Safety

`SimulationWorkerId` is a stable logical process slot. Every process start also
creates a random `RuntimeId`. Tickets and simulation sessions bind to both.

Heartbeat processing is transactional:

1. GameService locks the target shard row.
2. It validates World, Fleet, Node, and Shard topology.
3. A healthy existing assignment fences a different worker.
4. A timed-out or explicitly offline owner is released atomically.
5. Pending tickets and active sessions for every superseded runtime are
   invalidated, including when the logical worker moves to another shard.
6. A newer runtime may replace an older live runtime for the same worker id.
   Any runtime may replace one that is offline or past the heartbeat timeout,
   because start times reported by different hosts are not comparable. A start
   time more than ten minutes in the future is rejected. A replacement runtime
   that has never owned the worker id treats `worker_runtime_changed` as "not
   yet", keeps retrying while its transport rejects every connection, and takes
   over once the previous lease expires. It stops only if another runtime stays
   live beyond `SimulationWorker:RegistryAcquireTimeoutSeconds`. A runtime that
   has owned the worker id and then receives `worker_runtime_changed` has lost
   authority and stops at once.
7. The exact active SimulationAssignment is created or retained.

SimulationWorker renews a local registration lease from successful heartbeat
responses. The local lease runs from the moment the heartbeat request was sent,
minus a safety margin of at most one second, so it always ends before the
database lease. The [session lease](SERVICE_FEATURES.md#the-session-lease-of-a-worker),
which holds all simulation sessions of the runtime, works the same way: the same
answer returns its duration, and the worker keeps it as the
monotonic timestamp of the request's send time plus that duration, so neither
clock differences between hosts nor a step of the host's own wall clock extends
or cuts short a lease. The local registration lease means that
GameService considers this runtime fresh: UDP connection requests and joins are
refused without it, so nobody joins a worker that GameService may already have
replaced, and durable corpse restoration waits for it.

The deadline of the local registration lease is a monotonic timestamp of the
host plus the duration that GameService granted, never a wall clock time, so a
step of the host clock, a VM that resumes or a manual correction, neither drops
the lease at once nor extends it past what GameService honours.

A worker whose realtime loop has been silent for longer than the limit of its
health file, 5 seconds, sends no registry renewal, though its heartbeat service
is alive. The lease ends, GameService takes the Shard offline by the rules above,
and durable actions pause until the worker registers again, which it does with
its next heartbeat once the loop ticks. GameService renews the same runtime
however long it was gone, so a hang of any length that no other runtime followed
loses no assignment. The sessions that the worker holds stay as they are while
their lease lasts. When it ran out meanwhile, the heartbeat releases them all and
starts a new lease, and the worker ends them. The worker never stops itself for a
hung loop, and the outage monitor does not count a silence that it chose.

The end of the local lease does not stop the worker. The worker plays on
through a GameService outage of up to
`SimulationWorker:GameServiceOutageToleranceSeconds`, 120 by default, counted
from its last successful registry heartbeat, and stops in order once that is
older, as [GameService Outage](SERVICE_FEATURES.md#gameservice-outage)
describes. A heartbeat that says the runtime lost authority, such as
`worker_runtime_changed`, still stops it at once.

GameService keeps its takeover rule: another runtime may take over a worker id
whose heartbeat is older than `Simulation:WorkerHeartbeatTimeoutSeconds`, 30 by
default, and the takeover releases the old runtime's sessions and tickets. A
runtime that comes back after an outage and was not replaced renews its
registration with its next heartbeat, since the renewal accepts the same
runtime however old its last heartbeat is; one that was replaced gets
`worker_runtime_changed` and stops. So when the worker is cut off from
GameService while GameService is alive and a replacement registers, the old
runtime keeps simulating until the outage tolerance, 120 seconds by default,
after its last answered heartbeat, while GameService allowed the takeover 30
seconds after it, so the two can run beside each other for up to 90 seconds.
That is accepted, because it cannot change durable state: every
durable operation is fenced by the runtime id in GameService, so the old
runtime's operations are refused; a join needs a ticket for the registered
runtime, so nobody new joins the old one; and the old runtime's players lose
only what was not saved, their position and vitals since the last checkpoint.
The session lease, 150 seconds by default, outlasts the tolerance, so a
worker that comes back within it still holds every session.

Known limit: two live runtimes of one worker id are ordered by the start time
that each reports, which comes from host clocks that nothing synchronizes, and the
registry rejects a start time more than ten minutes in the future. A runtime that
a replacement took over, and that still runs because it was cut off, registers
again when it reaches GameService; if its host clock is ahead of the
replacement's, its reported start time is the later one, and the registration
that should have ended with `worker_runtime_changed` evicts the live replacement
instead, which then gets `worker_runtime_changed` itself and stops. The skew that
causes it is bounded by the ten minutes, and the old runtime has stopped itself
after its outage tolerance in any case, so it needs a partition that heals within
that time and a host clock that is minutes wrong. What would close it is an
ordering that does not come from host clocks: the registry numbers every
registration of a worker id with a generation that only it increases, a runtime
renews and registers only with the generation that it was given, and a runtime
that holds an older generation is refused whatever its clock says.

## Trust Boundaries

### Player Authentication

Registration and login at DirectoryService issue opaque account tokens. PostgreSQL stores
only a SHA-256 hash. Protected routes require an account session, in both services. The
client sends its token to the GameService of a group too, which asks the directory about
the hash and never passes the token on, as
[The Login Of A Request To A Group](GAME_SERVICE_MODULES.md#the-login-of-a-request-to-a-group)
describes. A token lasts 14 days without activity and 90 days after its
login at most, but never ends by the clock while its player is in the World;
requests and play extend it, as
[Account Session Lifetime](SERVICE_FEATURES.md#account-session-lifetime)
describes. The server's `401` is the only truth about a token's end.

A later login replaces the prior account session in one transaction, and a
[note](GAME_SERVICE_MODULES.md#notes-to-a-group) has the Shard Group consume its
tickets and mark its active simulation sessions instead of releasing
them, so the character's body stays in the world its full time. Logout and
manual revocation perform the same dependent cleanup with distinct reason
codes. A marked session runs only the body's own work: its death, its spent
arrows, its Mob kill credits, the reads they need, checkpoints, and the
release. GameService refuses everything a client asks for on it with `401` and
`account_session_replaced` or `account_session_ended`, and the answer to the
worker's next registry heartbeat names
the same code. The worker then ends the connection that still plays the
session, which therefore holds the old account session no longer than one
registry heartbeat, or one refused operation. Only a reconnect ticket of a new,
valid account session clears the mark, as
[Account Session End](SERVICE_FEATURES.md#account-session-end) describes.

### Service Authentication

No `/internal/*` route is for players, and the proxy of a deployment
[answers none of them](DEPLOYMENT.md#ports-and-what-faces-the-internet).

DirectoryService and the GameService of a Shard Group call each other with the group's id
and secret, which both have in their settings. Every group has a secret of its own. The
directory takes the group from the credentials and never from the body of a call, so a
group acts only for the characters whose home it is and for the plays that were given to
it. [The Calls Between Two Services](GAME_SERVICE_MODULES.md#the-calls-between-two-services)
describes the routes.

SocialService authenticates on [private routes](SERVICE_FEATURES.md#social-api) of
DirectoryService with a shared service key. Its credentials grant no worker and no group
authority.

SimulationWorker sends `X-Simulation-Worker-ID` and
`X-Simulation-Worker-Secret`. GameService validates the configured secret with a
fixed-time comparison and adds the worker identity claim. Outside Development
every worker has a secret of its own; the shared secret of the local stack is
refused there. Endpoint policies and
request payload checks prevent a worker from acting for another worker id or
runtime.

### Realtime Admission

The LiteNetLib connection key filters unrelated traffic but is not player
authentication. The join ticket is the player credential. It is bound to an
account session, character, shard, worker, and runtime, then consumed exactly
once through the authenticated service channel. Its transport key travels only
over HTTPS and the service channel, which must therefore be private: the
client proves the key in its join request, and every UDP datagram after the
join is sealed with keys derived from it, as
[Transport Security](REALTIME_PROTOCOL.md#transport-security) describes. The
path between client and worker is untrusted; GameService, the worker, and the
service channel between them are trusted.

GameService checks [client and server compatibility](#client-and-server-agreement)
before issuing a ticket. The client verifies the placement before opening
UDP. Join acceptance must match the placed character, Shard, World,
simulation and collision revisions. See [Versioning](REALTIME_PROTOCOL.md#versioning)
for the checks at each boundary.

### Development Surfaces

Development tools reach authority only through guarded paths, and none of them
adds a production code path:

- The `--dev-items-*` commands are process-local GameService commands, not HTTP
  routes. They run only in the Development environment against a loopback
  PostgreSQL host with a non-production database name, and they apply every
  change through the item transaction kernel.
- The development bot ticket route and the stack stress fixture routes exist
  only when explicitly enabled in the Development environment, accept only
  loopback callers, and require their own secret. A caller is loopback by
  [the client's address](SERVICE_FEATURES.md#the-clients-address), so a remote
  client behind a proxy on the same host is not. Bot identities, tickets, and
  sessions stay in memory.
- The SimulationWorker admin tools and the global Bank and Recovery access are
  options that fail startup outside the Development environment.

## Core Runtime Flows

### Topology Bootstrap

1. GameService validates `Simulation:Topology` and loads every canonical World
   manifest at startup.
2. Database migrations create or upgrade the durable topology schema.
3. The seeder idempotently mirrors World definitions from manifests and ensures
   configured Fleets, Nodes, and Shards without selecting a World for them.
4. A newly created shard may remain unbound and is excluded from discovery and
   join admission until a worker completes its first accepted heartbeat.
5. Seeded shards remain offline because topology alone does not create a healthy
   worker assignment.

### Worker Registration

1. SimulationWorker validates its configuration and loads the output
   `WorldData/Worlds/<WorldId>/world.json`, the actor catalog and the World's
   actor spawns, the item catalog,
   the combat rules, the character appearance content, and the collision
   runtime.
2. It binds UDP and reports transport readiness.
3. It sends worker, runtime, topology, desired World, endpoint, capacity,
   protocol and compatibility, simulation, collision and catalog metadata, and
   the service contract version, to GameService. GameService refuses another
   version, or none, with `service_contract_mismatch`, and the worker, which plays
   nobody meanwhile, logs which side is older and tries again.
4. GameService validates the World database entry and fleet boundaries, safely
   binds or rebinds the shard, creates the assignment, and returns a
   database-timed online lease with the Shard's rule set and the lease of every
   simulation session.
5. The worker checks that both leases can work with its own timing, and stops
   before it plays anyone when they cannot, as
   [GameService Outage](SERVICE_FEATURES.md#gameservice-outage) describes.
6. The worker renews its local registration lease and continues heartbeats,
   every `SimulationWorker:RegistryHeartbeatSeconds` and every
   `RegistryHeartbeatRetryMilliseconds` after one that GameService did not
   answer, unless its realtime loop is silent.

### Shard Discovery And Placement

1. Unity calls `GET /api/shards`, which also names where each Shard's group answers.
2. DirectoryService answers from the last report of each group. The group's GameService
   reports every few seconds: it reconciles worker-reported connections
   with authoritative unexpired simulation sessions while aggregating fresh
   assigned-worker capacity.
3. Worker host and UDP port are not exposed in this public list.
4. Unity checks its content against the manifest of the Shard's group, and then requests
   `POST /api/shards/{shardId}/join` from DirectoryService for an owned character.
5. The directory locks the account, applies the rule of one active character and
   opens a [play](GAME_SERVICE_MODULES.md#plays). The Shard's group then locks
   the character, reserves authoritative session and pending-ticket capacity
   under a worker row lock, checks the
   [client and server agreements](#client-and-server-agreement)
   and issues a ticket bound to the selected protocol.
6. DirectoryService passes on the answer of the group. It contains the selected shard, an
   exact worker runtime endpoint, compatibility metadata and the group's address, where
   the client asks for the character's items and quests from then on.

The rules of each step are in
[Shard Discovery And Placement](SERVICE_FEATURES.md#shard-discovery-and-placement).

### Join And Reconnect

1. Unity connects to the placement endpoint and sends the ticket reliably.
2. SimulationWorker consumes it through GameService with its worker and runtime
   identity. A ticket is pending only while its account session is valid.
3. Ticket consumption and session claim occur in one PostgreSQL transaction,
   which also returns the fenced carry tuple, the equipment, the character's
   look, and its saved place and vitals.
4. SimulationWorker creates or reconnects the entity and binds it to the peer.
   A new entity starts at the saved place when the save names the Shard's World
   and the collision revision the worker runs, and otherwise at the World
   spawn; it keeps the saved health and mana in any World. When the collision
   chunks around that place are not loaded, the join waits in the
   `CollisionChunkGate` until the streaming loader brought them in, and the
   loop then finalizes it from the start, with every check again.
5. A new entity is added incrementally to the spatial interest index. Existing
   visibility sets are updated only for nearby observers instead of globally
   refreshing every peer.
6. Join acceptance returns topology, compatibility, movement, entity, Shard
   rule, and non-secret session metadata.
7. A reliable spawn baseline establishes the joining peer's presentation state,
   while only affected existing peers receive the new entity spawn.

A reconnect is valid only for the exact active shard, worker, and runtime. It
preserves session and entity state, rotates the secret simulation-session token,
and disconnects the older peer generation. While the reconnect is still being
finalized, the older peer only detaches its connection, and the entity stands
as a lingering body until the join binds it. It never removes the shared entity
or carry state that the reconnecting client takes over. The reused entity
resets its movement input sequence, because the new client generation starts
its input sequence from the beginning. An authority operation that still runs
on the older peer's lane keeps the new peer's lane closed until it ends, so the
session's operations keep their order across the reconnect. What that operation
commits reaches the character, and the new peer gets the item and quest log
changes and the carry state, but not the operation's result: the client ends
every operation it waited for when its session ends, and a result for an
operation it does not know makes it report a mismatch and read its whole
inventory again.

Every reconnect asks DirectoryService for a new ticket, with the same request as the first
join. While DirectoryService does not answer, a player whose connection breaks cannot come
back, and one whose connection holds plays on.

A lingering body keeps its session active, so the reconnect path is how a player
comes back to it:

1. The directory finds the open play of the character and asks its group for a ticket
   there. GameService finds the active session of the character and places the ticket
   on the exact worker runtime that holds it, without a capacity check; a ticket
   for another character of the account is refused with
   `account_character_already_active`. This holds also after a logout or a new
   login, whose account session the ticket then belongs to.
2. Consuming the ticket rotates the session token, binds the session to the
   ticket's account session and clears the mark of an ended one, and the
   worker's session store registers the new generation of the same session as
   a reconnect. Until the join completes, the body's timer treats its older
   generation as taken over and keeps the body.
3. The join reuses the body's entity, binds the new peer to it, and ends the
   body, so its timer stops. The client gets the body's place in its join
   acceptance and its vitals in the owner state that follows, and the combat
   authority moves the body's waiting work to the new peer's lane.
4. When the new client is gone before the join binds it, the session is
   released only when the worker holds nothing of it. A body stays under the
   session's new generation, and so does an entity that is still connected
   under the older one: the consumption rotated the token at GameService, so
   the connected player's token is a replaced generation, and the peer
   supervisor ends its connection as a takeover while the entity stands as a
   body for its full time, from which the player can come back. Combat work
   that has not committed keeps the session the same way and goes on with the
   new generation's token. Only a session without an entity and without such
   work is released.
5. Generations of one session have an order. GameService numbers every token
   it issues for a session, and the consume answer carries the number. Two
   joins of the same session may consume their tickets in one order and
   register on the worker in the other, because the work after the
   consumption differs; the worker's session store refuses the registration of
   an older generation than the one it holds and leaves the held one
   untouched. The join that lost is told `simulation_session_changed`, which
   the client's reconnect rules give up on, since the session belongs to the
   join that consumed last and a retry would only take it over again. The end
   of an entity of an older generation removes the per-character state of the
   session only while no newer generation holds the session, as one step
   against the registration, so a reconnect that registered in the same
   instant finds its state.

### Leave, Disconnect, Expiry, And Failover

1. Unity requests leave with the exact simulation-session id. The worker
   answers at once with `LeaveAccepted`, which says how many seconds the body
   stays, and disconnects the peer once the client acknowledged the answer,
   with the answer as the disconnect's data, as
   [Realtime UDP Transport](SERVICE_FEATURES.md#realtime-udp-transport)
   describes.
2. A leave, a lost or timed-out connection, and a connection that the worker
   ends because the client broke the protocol, exceeded a quota, overflowed
   its reliable queue, or failed a packet or completion all end the connection
   the same way while the session goes on: the peer lets go of the session,
   its corpse view, its interaction, and its waiting operations, and the entity
   stays in the world as a lingering body, as
   [The Body That Stays](GAME_DESIGN.md#the-body-that-stays) describes. Other
   players keep seeing it in their snapshots, and its session stays in the
   session store, so the heartbeat keeps its lease. An operation that was
   already running at GameService still commits, and its answer reaches the
   body: its item and carry state, its look, and the corpse it looted, so the
   body's spent arrows and death build on the revision it committed.
3. The body's time is counted in ticks from the end of the connection, and
   every hit moves its end to the full time after the hit. While an operation
   still runs in the lane of the peer whose connection ended, the body waits
   for its answer, so what it committed always finds the entity. When the time
   is up, or once its death committed, the worker removes the entity, sends
   reliable despawn, captures its final place and vitals, drops the local
   session, so its heartbeat stops renewing the lease, and calls release with
   two bounded retries, each with that state; GameService saves it in the
   transaction of the release. A body that dies never respawns, so once its
   death committed its saved state is the World spawn with full health and
   mana; a death that has not committed leaves no state to save.
4. A session that ended takes its entity at once and is not released: a
   session whose heartbeat GameService refused, whose lease expired, or that an
   authority failure invalidated. This holds for a connected player and for a
   body. The end of the account session ends no session: a heartbeat that names
   it, or a refusal of a client's operation with its code, makes the worker
   send the connected peer the disconnect it sent before for that case,
   `account_session_replaced` after a new login and `session_revoked`
   otherwise, and leave a body under the rules of step 2; for a body nothing
   changes.
5. While GameService does not answer its registry heartbeat, a release waits
   for it and goes as soon as it answers again. If release is unavailable, the
   database lease expires on its own because nothing renews it. A join that is
   rejected during finalization releases its
   session the same way. As a safety net, the worker releases any local session
   that neither a peer nor a lingering body has owned for twice the join
   handshake timeout.
6. A connection that ends never cancels durable combat work, and neither does
   a body that goes. The body commits its spent arrows at once, its death first
   when it died, and the Mob kill credits of its kills, for experience and
   quests, also those it gathers while it stands, one operation per tick
   without a peer. When the body goes
   while work is left, the session is released only after the work committed.
   A reconnect moves the work that holds or waits in the old peer's lane to the
   new peer's lane, so the new client's operations still wait for it.
7. An unexpected failure while processing one packet or one completed
   operation disconnects only that peer, which leaves its body. The simulation
   loop and every other player keep running. GameService error codes and
   messages are normalized to short printable text before they enter realtime
   protocol fields.
8. Worker shutdown or authoritative failover releases its assignment, pending
   tickets, and bound sessions. A graceful stop first commits the combat work
   and saves every remaining player's state, a lingering body like a connected
   player, and the bodies leave the world with the stop, as
   [Hosted Services And Stop Order](#hosted-services-and-stop-order)
   describes.
9. Between leaves, the worker saves the players whose place or vitals changed,
   lingering bodies too, in one checkpoint call every
   `SimulationWorker:CharacterCheckpointSeconds`, so a worker crash loses at
   most that interval of movement, damage, and mana.
   GameService accepts a state only from the character's active session on that
   worker runtime and only when it is newer than the stored state of the same
   session, as
   [Character Place And Vitals](SERVICE_FEATURES.md#character-place-and-vitals)
   describes. A character whose death has not committed is left out, so the
   state that GameService holds stays the last one the character had alive: an
   orderly stop gives the death one more attempt, and a stop after an outage or
   a crash before the commit returns the character alive where it last was
   alive, with its items.

### Authoritative Movement

1. SimulationWorker sends validated movement settings, shared-data revisions,
   and the admission-fenced carry tuple on join.
2. A click plans a route around obstacles with the shared planner in Unity. Each
   input names the route by path id, and the batch carries the route's
   waypoints until the worker confirms it. Unity predicts locally and sends
   redundant batches of recent unacknowledged inputs.
3. SimulationWorker processes only newer sequences at its fixed tick rate. It
   validates a new route against the World bounds and the path length limit and
   follows the same waypoints. A route that breaks the limits is adopted as
   already ended. Clients send input and routes, never accepted positions.
4. Static and dynamic collision plus carry-state speed rules run through the
   shared simulation. Both server and Unity use the exact committed item-state
   revision, weight, capacity, and fixed-point multiplier.
5. Committed item results advance carry state monotonically, and the session
   comparison repairs one that was lost. SimulationWorker sends
   a reliable carry-state update before the newer state affects local movement.
6. Interest management determines which entities each connection can observe.
7. SimulationWorker sends visible authoritative states at its snapshot rate.
8. The local client acknowledges, rewinds, and replays prediction. Remote clients
   interpolate behind the latest server tick.

The rates, limits, and input rules are in
[Server-Authoritative Movement](SERVICE_FEATURES.md#server-authoritative-movement).

### Places And Transitions

A World is one flat map, and the World manifest divides it into places: the
surface places south of `undergroundStartZ` and the underground places, caves,
cellars, and deeper levels, north of it, far enough apart that no place sees
another, as [Game Design](GAME_DESIGN.md) decides under Buildings And
Underground. A transition is the only way between two places; the manifest
format is in [Game Content](../content/README.md#world-manifest).

1. `SimulationWorkerConfig.Places` carries the places and transitions of the
   validated manifest in an immutable `WorldPlaceLayout`. The client and
   worker use `WorldBoxIndex`, a flat bounding volume hierarchy over place
   rectangles and another over enterable volumes. Each split divides the
   longest horizontal axis at the median. A missed node skips its whole
   subtree. Leaves retain manifest indices, bounds include their edges, and
   an arrival-only end has no leaf. Point queries allocate nothing. A config
   without a manifest has no places, which puts every position in one place.
   A World with an underground place needs an `InterestManagement:ExitRadius`
   below the 200 m between two underground places, as
   [Interest Management](SERVICE_FEATURES.md#interest-management)
   describes.
2. Before the loop, `PlaceArrivalCheck` groups all arrivals by collision
   chunk, including both ends of a one-way link. It visits neighbouring
   groups together. Each synchronous load keeps the overlap and drops chunks
   outside the next load window before reading new ones. The worker checks
   each arrival with the same movement state a transition builds there, then
   loads the spawn window last. An arrival without walkable ground
   stops the worker with an error that names the transition and the end. The
   streaming phase then retains only the usual anchors and prefetches
   destinations of nearby enterable ends, as
   [Service Features](SERVICE_FEATURES.md#collision-data-and-streaming) describes.
   If a player reaches a volume before its destination loads, the transition
   phase marks the player as waiting and retries on each tick. Movement holds
   the player at the opening while ground is pending.
3. The place transitions phase, at `SimulationTickOrder.PlaceTransitions` after
   movement and before the player grid, finds every living player whose
   position lies in the volume of a transition end that can be entered. A
   lingering body and a dead player stay.
4. The player stands on the ground at the arrival of the other end, facing its
   yaw, as an admin teleport places it: `PlayerMovementSimulation` builds the
   state. Should an arrival still lack walkable ground, the phase moves nobody,
   counts a failed transition, and logs one warning per transition end.
5. `PlayerRelocation` moves the player. A transition, a respawn, and an admin
   teleport all go through it, and a move through a transition, or a respawn or
   an admin teleport into another place, leaves the old place in steps 6 and 7.
   A respawn or an admin teleport inside one place sends every viewer a despawn
   and a spawn instead.
6. The player-changed-place hooks run. Combat clears the player's target, as a
   cleared target does, and every combatant that attacks it, player or Mob,
   loses its target, as when the player died, and gets the usual combat state
   for it. The Mobs also forget the damage the player dealt, so a Mob that
   fought it takes another attacker or turns home at its next think. Projectiles
   in flight, from the player and toward it, fly on and still hit, also a Mob
   that walks home by then, and an open world interaction closes at the next
   revalidation because the player is out of range.
7. Every viewer but the owner gets one `EntityDespawn` with the reason of the
   move, `transition`, `respawned`, or `teleported`, and no spawn. In the same
   step the interest manager forgets those viewers and moves the player's entry
   to its new position, so the next interest refresh brings the player to the
   viewers at its new place and to nobody at the old one.
8. After a transition, the owner gets `OwnerPlaceTransition` with the
   transition, the arrival end, and the server tick of the move, and its owner
   snapshots carry the new position from that tick on.

A Mob fights only in the place of its spawn, as
[World Places](NPC_AND_MOB_SYSTEM_DESIGN.md#world-places) describes.

A saved position that lies in no place is not restored, as
[Character Place And Vitals](SERVICE_FEATURES.md#character-place-and-vitals)
describes. Actors never take a transition, so every placed actor stands and
patrols in one place; `WorldActorPlaces` checks that against the manifest in
`tools/WorldActorCompiler` and when the worker loads the spawns, as
[NPC And Mob System Design](NPC_AND_MOB_SYSTEM_DESIGN.md#world-places) describes.

### Authoritative In-World Item Mutation

1. Unity sends an item interaction intent to its assigned SimulationWorker.
2. SimulationWorker validates the exact live session, proximity, interaction,
   and service-access rules and queues the intent in the character's authority
   lane.
3. The worker calls GameService over its service-authenticated channel with an
   idempotent operation id and exact worker-runtime fencing.
4. GameService locks and validates durable PostgreSQL item state, commits the
   complete transaction, and returns the new revisions together with the
   character's current carry state and equipment.
5. SimulationWorker updates authoritative encumbrance and equipment only from
   the committed result, sends a reliable carry update before it affects
   movement, and forwards the result and the committed item changes to Unity.
6. Unity confirms or rolls back its prediction and patches its inventory from
   the committed change, or refreshes the authoritative snapshot when it cannot
   patch.

### Server-Authoritative Combat

Combat runs only in SimulationWorker and is never predicted, so it stays out of
GameSimulation and needs no cross-runtime float rules. The worker reuses the
shared motor and route planner for Mob movement without changing them.

1. A loop-confined combatant registry holds one combat state per player entity
   and per Mob, keyed by network entity id: its stat set, which a player's
   equipped items and the stat catalog give and the maximum health and mana
   follow, health, mana, life state, target, attack timing, the equipment
   lockout, and the in-combat time that regeneration reads.
2. The combat phase of every tick first advances the durable combat work, then
   resolves due projectile impacts, then starts, releases, or cancels attacks
   for every combatant in entity id order, then resolves deaths, and then
   updates the combat flags, regeneration, and respawns. One injectable random
   source per worker runtime rolls damage, loot, and quest drops, so every
   outcome is reproducible in tests.
3. Every changed combatant and every combat event reaches its viewers once at
   the end of the tick.
4. Durable effects leave the loop as tracked operations that retry with the
   same identity, so a retry never duplicates an effect. Spent arrows commit in
   batches, and a player death commits through the death partition with its
   killer and the shots that were not committed yet, both in the character's
   authority lane; a durable Mob corpse commits through the durable Mob corpse
   route. An arrow batch gives up after a bounded number of attempts and leaves
   its arrows with the player, while a death and a durable Mob corpse retry
   until they commit or GameService refuses them for good, and a live Mob
   corpse with quest drops retries its read of what the owner still needs
   until GameService answers.
5. A dead player respawns only after its death committed and the committed
   carry state was applied. A lingering body never respawns: its committed
   death ends it.

The implemented combat rules, timings, and failure handling are in
[Target-Based Combat](SERVICE_FEATURES.md#target-based-combat) and
[Mob Brains](SERVICE_FEATURES.md#mob-brains), and the game rules in
[Game Design](GAME_DESIGN.md#combat-model).

### Authoritative Player Death, Restoration, And Loot

1. Authoritative combat produces one unique death event, with its Mob or
   character killer, only after the owning SimulationWorker has resolved the
   death.
2. SimulationWorker submits the exact account, character, simulation session,
   token, worker id, runtime id, Shard, expected item-state revision, transform,
   and corpse presentation key over its authenticated GameService client.
3. GameService revalidates the complete live authority, claims both the item
   operation and death-event identities, then locks the character, Bag
   aggregates, containers, items, and policies in the durable transaction.
4. The transaction partitions the items as
   [Player Death Partition](INVENTORY_AND_DEATH_LOOT_DESIGN.md#player-death-partition)
   defines and commits every affected revision, carry state, policy
   consumption, snapshot, and audit together. Death never fails on carry
   weight.
5. Each corpse stores database creation time plus its absolute deadline.
   GameService cleanup locks the corpse first, destroys each remaining item once
   with audit, and closes even an already-empty corpse only at that deadline.
6. After worker registration, SimulationWorker requests one read-only snapshot
   for its exact fresh runtime and active Shard assignment. It keeps the
   presentation state against database time advanced by a monotonic local
   clock.
7. Corpse presence snapshots expose nearby runtime identity and presentation
   only. A player may open one corpse within interaction range. Multiple players
   may inspect the same corpse, and the worker validates proximity and cached
   lifetime before every refresh or mutation.
8. GameService opens a short read-only transaction for a complete three-section
   snapshot. Loot, deposit, corpse-internal movement, and Bag swaps enter the
   normal item transaction kernel with targeted item, destination, and Bag
   aggregate revisions.
9. The per-corpse worker coordinator serializes calls into the same durable
   aggregate without serializing different corpses. The mutation transaction
   closes before GameService loads the committed view. SimulationWorker applies
   returned carry only for custody-changing transfers, keeps the newest corpse
   revision when HTTP completions arrive out of order, encodes one targeted
   delta, and reuses it for every other viewer. Pure corpse rearrangement
   advances corpse, container, and item revisions without changing character
   carry or item-state revision.
10. Expiry, invalidation, and not-found results close every affected view with a
    stable code. Runtime or session fencing failures disconnect the affected
    peer. A worker restart restores the corpse at its persisted transform with
    the unchanged deadline.

## Configuration Ownership

- `src/Server/GameService/Config` owns GameService defaults and topology
  bootstrap, and `src/Server/DirectoryService/Config` those of DirectoryService with the
  addresses of the Shard Groups. Each module validates the keys it owns; the host loads
  them all before any service starts, as described in
  [GameService Modules](GAME_SERVICE_MODULES.md#configuration).
- SocialService reads its database and DirectoryService connection settings at
  startup. See [Social API](SERVICE_FEATURES.md#social-api).
- `src/Server/SimulationWorker/Config` owns worker identity, endpoint,
  networking, simulation, collision streaming, quotas, interest, and corpse
  settings.
- [Game Content](../content/README.md#layout) owns authored definitions and
  text. GameService and SimulationWorker validate the files they load.
- [Client environments](UNITY_CLIENT_ARCHITECTURE.md#environment-and-build-stamp)
  select the DirectoryService address. The client configuration asset supplies
  timeouts and the reconnect window.
- The ignored root `.env` owns local secrets and machine overrides, and
  `.env.example` is the committed environment contract, as
  [Local Development](LOCAL_DEVELOPMENT.md#local-environment-file) describes.
- Root Compose, solution, SDK, and build files are repository-wide concerns.

DirectoryService, GameService and SimulationWorker load owned JSON, the
environment-specific JSON, the optional root `.env`, real environment variables,
and command-line values in increasing precedence. Invalid application
configuration fails before work is accepted. Running processes keep configured
values until restart. The only late addition is a missing [social service
key](SERVICE_FEATURES.md#social-api) in Development. The options and their
defaults are in [Configuration
Defaults](SERVICE_FEATURES.md#configuration-defaults).

## Health And Operations

DirectoryService and GameService expose `/health/live` and `/health/ready`, and `/`
redirects to readiness. The health routes carry no rate limit, so a prober is never answered
429 and taken for a service that is down, and readiness shares one dependency
check among the callers that ask within a second. Liveness confirms the process.
Readiness runs a real PostgreSQL `select 1` query, in DirectoryService also a Redis
`PING`, after `AUTH` when Redis has a password, within `HealthChecks:TimeoutMilliseconds`,
and returns HTTP 503 when an obligatory dependency fails, and from the stop signal on, so a
proxy drains the process before it stops, as
[Orderly Shutdown](SERVICE_FEATURES.md#orderly-shutdown) describes. Neither service checks
the other, because each can work without it for a while:

- While DirectoryService does not answer, nobody can register, log in, see the characters
  or join. Players in a World play on, and can still read their items, bank and quests,
  because the group knows who plays there. SocialService closes its connections after a
  while.
- While the GameService of a group does not answer, the login and character select work,
  with the last known preview of each character. Its Shards count as offline after a few
  seconds and cannot be joined. The worker plays on, as
  [GameService Outage](SERVICE_FEATURES.md#gameservice-outage) describes.

Redis
accelerates account-session validation and authentication rate limits, as
[Redis Account-Session Acceleration](SERVICE_FEATURES.md#redis-account-session-acceleration)
describes, but it never decides item custody, simulation authority, or durable
session truth. With `RedisAcceleration:Enabled=false` readiness neither probes nor
lists Redis.

SimulationWorker has no HTTP server. `--health-check-only` loads and validates
its configuration and content like a normal start, then checks GameService
readiness, within the GameService call timeout
`SimulationWorker:GameServiceTimeoutSeconds`, and UDP port availability, prints
each dependency, and exits with code 0 when all pass and 1 otherwise. It needs
the UDP port, so it checks a worker that does not run; a running worker's
container health check reads the file that the worker writes while it is ready,
as
[Container Health Checks](SERVICE_FEATURES.md#container-health-checks) describes.

SocialService is ready when its own database answers and it has heard from
DirectoryService recently. Only Development exposes a separate check of the
DirectoryService connection. See the
[health routes](SERVICE_FEATURES.md#social-api).

See [Deployment](DEPLOYMENT.md) for network exposure, TLS, updates and
backups. DirectoryService, GameService and SimulationWorker send metrics, traces and logs
through the shared OpenTelemetry pipeline. Export is off unless
`Telemetry:OtlpEndpoint` is set. The fixed tick never starts a span, and
hot-path metric recording does not allocate. The catalog, the stack,
dashboards, alerts, and operating guidance are in [Monitoring](MONITORING.md).

## Scale Target

The target is 1,000 active players on one Shard, spread over a World that is
large enough to hold them. One worker process simulates the whole Shard, and
that stays so: Zones and Layers are not planned. More players than one Shard
holds play on more Shards, and a character can play on every Shard of its group.
It is a target and not a supported
tier: a tier counts as supported only when it passes the
[Quality Boundary](STACK_STRESS_TESTING.md#quality-boundary), and
[Stack Stress Testing](STACK_STRESS_TESTING.md) records the tiers that did.

The [playing scale runs](STACK_STRESS_TESTING.md#playing-scale) exercise the
population goal. Check the five-minute workload, sustained play with churn,
real client responsiveness and state integrity before claiming it. Keep the
measured 500-player reference for comparison. Doubling the population doubles
session demand at a fixed cadence. Measure admission, heartbeats, persistence,
chat fan-out and replication under load before changing any service limits.

The target counts two things separately:

- Shard population is every player the Shard simulates. The target applies to
  it.
- Local density is the number of players inside one interest radius. Dense
  crowds lower the remote update cadence by design, as the
  [Realtime Performance Contract](#realtime-performance-contract) requires, so
  the population target does not promise that every player can stand in one
  place at the full cadence.

The worker simulates the Shard on its one loop thread. At 500 spread players
it holds the tick budget and the full remote update rate in a five-minute run,
and that thread is busy only a small part of the time. Over 30 minutes with
players coming and going it passed every rule on 2026-11-17, with one tick of
54,600 over its budget, where the tail of the tick had failed the rule the day
before, and again on 2026-11-18 with the sealed transport, with 4 of 54,300
over it and the worker at 90 percent of a core instead of 72. The tail and
the transport's messages are entry 1 of
[What Limits The Next Tier](STACK_STRESS_TESTING.md#what-limits-the-next-tier).
A tier is claimed only after
stress workloads with combat, Mobs, and players spread over the World measured
it: [Measured Tiers](STACK_STRESS_TESTING.md#measured-tiers) holds the results,
and [What Limits The Next Tier](STACK_STRESS_TESTING.md#what-limits-the-next-tier)
says what stands between the measured tiers and the target.

## Future Scaling Contract

A Shard grows up to the [Scale Target](#scale-target) inside one process, and
the game grows beyond it with more Shards and more Fleets. A shard is never
presented as partially distributed.

[Scaling Design](SCALING_DESIGN.md) describes how the services behind the Shards
grow with them.

Keep the [service boundaries](#repository-boundaries) as the game grows.

- SimulationWorker never permanently owns player inventory, the future auction
  house, or a durable social relation. A party is live state of its Shard and
  ends with the worker.
- The [durable item boundary](#durable-item-boundary) covers inventory and
  economy modules. Extending it to crafting, an auction house or trades, or
  extracting a separate service, must preserve authority and idempotency.
- (planned) Early online tests run on a single Linux VPS with Docker Compose,
  Caddy as the HTTPS and WSS reverse proxy, DirectoryService, GameService, SocialService, one or
  more SimulationWorker containers, PostgreSQL, and Redis. Only SSH on TCP 22,
  HTTP, HTTPS, and WSS on TCP 80 and 443, and the world UDP ports, such as 27015
  and 27016, are exposed; PostgreSQL and Redis are never public.

How settled each of these boundaries is today is listed in
[Engineering Standard](PROJECT_OVERVIEW.md#engineering-standard).
