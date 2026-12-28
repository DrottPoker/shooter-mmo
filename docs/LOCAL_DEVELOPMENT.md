# Local Development

How to set up a development machine, run the backend services and the Unity
client, check a change, and carry it through a pull request. How to try each
feature by hand is in [Manual Testing](MANUAL_TESTING.md).

- [Start the stack](#backend-services), [check health](#health-checks),
  [stop services](#stop-the-services) or [troubleshoot](#troubleshooting).
- [Open Unity](#unity-client), [build a player](#build-the-client) or
  [simulate a bad network](#run-on-a-bad-network).
- [Check a change](#checks-for-a-change), [run Unity tests](#run-the-unity-tests)
  or [complete a pull request](#pull-request-workflow).
- [Run the production-like stack](#run-the-production-like-stack) or
  [manage the database](#operations).

## Requirements

- .NET SDK 10.0.301 or newer within .NET 10. `global.json` pins `10.0.301` with
  `rollForward` set to `latestFeature`, so the newest installed .NET 10 SDK of
  the 10.0.3xx feature band or a later one is used, never a 10.0.1xx or
  10.0.2xx SDK and never .NET 11.
- Docker Desktop with Linux containers.
- Unity Editor 6000.7.1f1 (6.7 LTS) in the default Unity Hub path, with
  the module Windows Build Support (IL2CPP), which
  [Build The Client](#build-the-client) needs. It is the version that
  `src/Client/ProjectSettings/ProjectVersion.txt` pins. Install both with
  `unity install 6000.7.1f1 -m windows-il2cpp`. Rebuild the player to ship
  engine or shader changes. The server and wire protocol are independent
  of the Editor version.
- Python 3 for the art pipeline tests in the quality gate. Install their
  dependencies with `python -m pip install -r tools/art/blender/tests/requirements.txt`
  so the numerical checks run too. They need no Blender. On Windows `tools/Test-Changes.ps1`
  runs them through the `py` launcher when it is installed, because a bare
  `python` may be the store stub; use `py -3` in place of `python` there too.
- The GitHub CLI, signed in, for the
  [pull request workflow](#pull-request-workflow).
- Optional: the Unity CLI for Editor automation and coding agents, described in
  [Unity Editor Automation With Unity CLI](#unity-editor-automation-with-unity-cli).
- Optional, for art work: Blender 5.2 and Git LFS, set up as
  [Art Pipeline](ART_PIPELINE.md#set-up-blender) describes.

## Local Environment File

The services and Docker Compose read local credentials and
connection strings from the ignored `.env` file in the repository root.
[LocalStack.ps1](#backend-services) creates a missing file from `.env.example`
with random credentials, and adds the lines that an older file lacks: the connections
of DirectoryService and SocialService, `Social__ServiceKey`, `Operator__ServiceKey`, and the secret between
DirectoryService and GameService. It never changes a line that is there. If setting the
file up by hand, create it once and replace every `replace-with-...` placeholder:

```powershell
Copy-Item .env.example .env
```

`.env.example` documents every key: the PostgreSQL database, user, and password
with the matching `ConnectionStrings__Postgres` of GameService, `ConnectionStrings__Redis`, the
`SIMULATION_WORKER_SERVICE_SECRET` that the workers share with GameService, the
development bot settings, `Telemetry__OtlpEndpoint` for the optional monitoring
stack, and the credentials and connection strings of the test containers. Keep
each password the same in both of its entries, and `Directory__Secret` the same as
`ServiceAuthentication__ShardGroups__group-1`: GameService shows the one, and
DirectoryService knows it by the other. Use `127.0.0.1`, not
`localhost`, as the host: Docker publishes the ports on IPv4 loopback only, and
on Windows every new connection to `localhost` first waits about two seconds for
`::1` to fail.

`.env` selects no topology. The worker, fleet, node, shard, and World of a
worker live together in `src/Server/SimulationWorker/Config/appsettings.json`,
and GameService owns the fleet, node, and shard topology in
`src/Server/GameService/Config/appsettings.json`. DirectoryService, GameService and the
worker keep their non-secret defaults in their `Config` folders. For SocialService see
[Social API](SERVICE_FEATURES.md#social-api).
[Configuration Defaults](SERVICE_FEATURES.md#configuration-defaults) describes
the options.

The local stack relies on settings that only the Development environment
accepts, which `dotnet run` selects: the shared
`SIMULATION_WORKER_SERVICE_SECRET`, a Redis without a password, any host name,
which `appsettings.Development.json` allows with `AllowedHosts` `*`, and an
immediate stop without a drain. Outside Development the services refuse to
start with them, as
[Hosts, Secrets, And Passwords Outside Development](SERVICE_FEATURES.md#hosts-secrets-and-passwords-outside-development)
describes.

How the services read `.env`:

- Each service looks for `.env` in its working directory and each parent up to
  the repository root, then in its output directory and each parent, and uses
  the first file it finds. A service started from its `bin` folder therefore
  still finds the root file.
- A line may start with `export `, a value may be quoted, and an unquoted value
  ends at a ` #` comment. A malformed line stops the service with its line
  number, never with its content.
- Process environment variables and command-line values override `.env`, and
  `.env` overrides the JSON files, as
  [Configuration Ownership](PROJECT_ARCHITECTURE.md#configuration-ownership)
  describes. Restart a service after changing an existing setting. The
  [social key](SERVICE_FEATURES.md#social-api) can be added later in Development.

Never commit `.env` and never print its values.

### Change The PostgreSQL Password

Once the PostgreSQL volume exists, the password lives inside it, so changing
`POSTGRES_PASSWORD` in `.env` alone does not change it. Either keep the current
password in both `.env` entries, or change the password of the role in `psql`
and then update both entries:

```powershell
docker exec -it shooter_mmo_postgres psql -U shooter_mmo -d shooter_mmo
```

Run `\password shooter_mmo` inside `psql`. Recreating the volume, as
[Reset The Local Development Database](#reset-the-local-development-database)
describes, also applies the new password, but it deletes all local data.

The logins `shooter_directory` and `shooter_social` have passwords of their own, in
`ConnectionStrings__Directory` and `ConnectionStrings__Social`. Nothing changes them once
the logins exist.

## Local Infrastructure

The [development script](#backend-services) starts PostgreSQL and Redis.
To start only these containers from the repository root:

```powershell
docker compose up -d --wait
```

Expected result: the containers `shooter_mmo_postgres` and `shooter_mmo_redis`
run and report healthy. PostgreSQL keeps its data in a Compose volume named
after the checkout folder; Redis keeps no data.

The local services use these addresses:

| Address | Service |
| --- | --- |
| `127.0.0.1:5432` | PostgreSQL |
| `127.0.0.1:6379` | Redis |
| `http://localhost:5000` | DirectoryService, where the client logs in |
| `http://localhost:5020` | GameService of the Shard Group `group-1` |
| `ws://localhost:5010/social` | SocialService |
| `ws://localhost:5011/social` | A second SocialService, [when it is asked for](#two-socialservice-instances) |
| `0.0.0.0:27015/udp` | The default SimulationWorker of `local-shard-1`; clients connect to `127.0.0.1:27015` |
| `0.0.0.0:27016/udp` | The stress arena SimulationWorker of `local-shard-2`; clients connect to `127.0.0.1:27016` |
| `http://localhost:5030` | GameService of the Shard Group `group-2`, [when it is asked for](#two-shard-groups) |
| `0.0.0.0:27017/udp` | The SimulationWorker of `group-2-shard-1`, when it is asked for |

`SIMULATION_WORKER_ADVERTISED_HOST` and `SIMULATION_WORKER_ADVERTISED_UDP_PORT`
change the endpoint that GameService sends to clients without changing the
port the worker binds. Two other Compose files run beside this stack on ports
of their own: the PostgreSQL and Redis test containers of
`docker-compose.test.yml`, which only the integration tests use, as
[Backend Tests](../tests/README.md#integration-tests-with-the-test-containers) describes, and the
optional monitoring stack, described in [Monitoring](MONITORING.md).

## Backend Services

With Docker Desktop running, use Windows PowerShell or PowerShell 7 from the
repository root. The first command starts the whole development stack.

```powershell
./tools/LocalStack.ps1
./tools/LocalStack.ps1 Status
```

The script waits for PostgreSQL and Redis, prepares
[the databases](#the-databases-of-the-services), and builds and starts the missing
servers in Development: DirectoryService, GameService, both workers and SocialService. Both
Shards must be online in the list of DirectoryService with their UDP ports bound.
SocialService must reach its own database and authenticate with DirectoryService. The script
prints process ids and writes separate builds and logs to
`artifacts/local-stack`. Repeating Start keeps running processes. It refuses to
take over a port held by another process, including a manual `dotnet run`.
Status includes the build version. Use `./tools/Show-ReleaseImpact.ps1`
for a [comparison by instance](DEPLOYMENT.md#release-impact) including
the published client.

For social maintenance, leave the game running. Between these commands, edit
SocialService. The second command rebuilds it and checks the connection.

```powershell
./tools/LocalStack.ps1 Stop Social
./tools/LocalStack.ps1 Start Social
```

`DirectoryService` and `GameService` are targets like `Social`, to try what the game does
without one of them, as
[A Service That Does Not Answer](MANUAL_TESTING.md#a-service-that-does-not-answer) shows.

One GameService is the default. To try what happens when one of
[several](SERVICE_FEATURES.md#several-processes-of-a-service) goes away, start a
second one on port 5021 with the same database, then stop and start either of
them. The workers and DirectoryService learn both addresses when they start, so
stop a running stack first.

```powershell
./tools/LocalStack.ps1 Start -GameServices 2
./tools/LocalStack.ps1 Stop GameService-2
./tools/LocalStack.ps1 Start GameService-2
```

DirectoryService names only the first process to the client. With that one stopped the
World goes on and logins and joins work, but what the client asks the group itself, such as
the bank at character select, waits for it. The second one belongs to
the stack until it is stopped, and Status and Stop include it. The
[development bots](ACTIVE_SIMULATION_BOTS.md) need a single GameService, so the
stack turns them off for two, whatever `.env` says. Each of the two still answers
for 5 seconds after a stop, as in a deployment, so its callers move to the other
one first.

### Two SocialService Instances

One SocialService is the default. Start a second one on port 5011 with the same
database, also while the stack runs, then stop and start either of them:

```powershell
./tools/LocalStack.ps1 Start -SocialServices 2
./tools/LocalStack.ps1 Stop SocialService-2
./tools/LocalStack.ps1 Start SocialService-2
```

The target `Social` means every instance, and `SocialService` only the first.
The client connects to port 5010 alone, because the local stack has no proxy that
divides the connections. The [production-like
stack](DEPLOYMENT.md#two-socialservice-instances) has one. The second instance
belongs to the stack until it is stopped, and Status and Stop include it.

### Two Shard Groups

One Shard Group is the default. To try what happens
[between two](GAME_SERVICE_MODULES.md#the-directory-seam), such as a join that brings the
character to the other group, stop a running stack and start it with both:

```powershell
./tools/LocalStack.ps1 Stop
./tools/LocalStack.ps1 Start -ShardGroups 2
./tools/LocalStack.ps1 Stop Group-2
./tools/LocalStack.ps1 Start Group-2
```

The second group is a GameService on port 5030 with the database `shooter_group_2`, and one
worker on UDP port 27017 for `group-2-shard-1`. Its other Shard, `group-2-shard-2`, is not in
the list until a worker runs it. The last two commands stop and start the group alone
while the first one plays on. The stack has both groups until all of it is stopped, whatever
`-ShardGroups` says meanwhile.

**Characters stay in the group where they played last.** A stack that is started with one
group again does not know `group-2`, and a character that lives there cannot be played until
the second group is back. Enter `Local Shard 1` once with each of your characters before you go
back to one group.

### Other Ways To Run The Services

See [Stop The Services](#stop-the-services) before switching to manual
processes or restarting after changes to a service.

For individual processes in separate terminals, use the commands below
with [local infrastructure](#local-infrastructure) running. Their launch
profiles select Development.

### The Databases Of The Services

One PostgreSQL container holds a database for each service:

| Database | Service | Line in `.env` |
| --- | --- | --- |
| `POSTGRES_DB`, `shooter_mmo` in `.env.example` | GameService | `ConnectionStrings__Postgres` |
| `shooter_directory` | DirectoryService | `ConnectionStrings__Directory` |
| `shooter_social` | SocialService | `ConnectionStrings__Social` |
| `shooter_group_2` | GameService of the second Shard Group, only after `-ShardGroups 2` | `ConnectionStrings__Group2`, beside `LOCAL_GROUP_2_SECRET` |

The container makes the first one. `LocalStack.ps1` makes the others with a login each,
adds the missing lines to `.env` and says which. A connection string of your own is left
alone: you make that database, and the script says that it skips it. For a manual launch,
the same step runs alone, once and after recreating the PostgreSQL volume:

```powershell
docker compose up -d --wait
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Initialize-ServiceDatabases.ps1
```

**A game whose accounts are still in the game's database** is moved by the next
`./tools/LocalStack.ps1`, once and by itself. Nothing of the stack may run then, so run
`./tools/LocalStack.ps1 Stop` first. The script:

1. writes a dump of the game's database to
   `artifacts/database-backups/<database>-before-directory-<time>.dump` and prints its path;
2. brings the game's database to the version that the import takes, and makes the tables in
   the directory's database;
3. runs [the import](GAME_SERVICE_MODULES.md#the-import-of-a-game), prints
   `The accounts are in the directory's database now.`, and starts the services as always.

Expected result: every account logs in with the same password and has the same characters. A
start that stops half way says so, and the next one goes on from there.

**The dump holds account data**, with e-mail addresses and password hashes. Git ignores the
folder. Keep the file to yourself, and delete it when the game has proven to work.

To go back to the game as it was, restore the dump into a database of its own, from the main
checkout, with the path that the script printed:

```powershell
$dump = "artifacts/database-backups/<database>-before-directory-<time>.dump"
docker compose cp $dump postgres:/tmp/before.dump
docker compose exec postgres sh -c 'createdb -U $POSTGRES_USER shooter_before'
docker compose exec postgres sh -c 'pg_restore -U $POSTGRES_USER -d shooter_before /tmp/before.dump'
docker compose exec postgres rm /tmp/before.dump
```

Then name `shooter_before` in `ConnectionStrings__Postgres` of the checkout that runs the
older commit. The databases of the present game stay as they are.

The other tools that start the services, such as `Test-LiveStack.ps1` and
`Measure-ClientCrowd.ps1`, neither add lines to `.env` nor move accounts. They stop and name
`LocalStack.ps1`.

### Run SocialService

With its [database](#the-databases-of-the-services) made and
[DirectoryService](#run-directoryservice) running, start SocialService in a
separate terminal. DirectoryService can stay up through first setup and restarts.

```powershell
dotnet run --project src/Server/SocialService
```

Expect `http://localhost:5010/health/ready` and
`http://localhost:5010/health/game` to return 200. With an HTTP
game address the client uses the same host on port 5010. With HTTPS it
uses WSS at the same host and port. See the
[manual check](MANUAL_TESTING.md#social-window) and [settings](SERVICE_FEATURES.md#social-api).
Gameplay remains available without the social process.

### Run GameService

```powershell
dotnet run --project src/Server/GameService
```

Expected result: GameService listens on `http://localhost:5020`, applies
pending database migrations, seeds the topology, the World definitions, and the
item catalog mirror, and reports ready, as the [health checks](#health-checks)
show. It migrates at start because the Development environment sets
`Database:RunMigrationsOnStartup`; elsewhere the `migrate` command does it, as
[Migrate The Database](#migrate-the-database) describes. It starts without
DirectoryService too, and then warns every few seconds that its Shards could not be
reported.

### Run DirectoryService

```powershell
dotnet run --project src/Server/DirectoryService
```

Expected result: [DirectoryService](GAME_SERVICE_MODULES.md#the-directory-service) listens
on `http://localhost:5000`, applies its pending migrations, and
`http://localhost:5000/health/ready` returns 200. An account can register and log in at once.
With GameService and a worker running, `GET http://localhost:5000/api/shards` reports the
Shard online within a few seconds. Without GameService a new character and a join get `503`
`shard_group_unavailable`.

Its [commands](GAME_SERVICE_MODULES.md#the-directory-service) run in the same way. Beside a
running DirectoryService of the same checkout, add `--no-build`:

```powershell
dotnet run --no-build --project src/Server/DirectoryService -- holds
```

Expected result: nothing is printed when no character is held, and the exit code is 0.

### Run The Default Worker

```powershell
dotnet run --project src/Server/SimulationWorker
```

SimulationWorker is a headless .NET Generic Host without HTTP routes. Its
configuration names worker `local-simulation-worker-1`, fleet `local-fleet`,
node `local-node-1`, shard `local-shard-1`, and World `development-world-2` on
UDP port `27015`.

Expected result:

- The worker logs `Starting simulation worker local-simulation-worker-1 for
  fleet local-fleet, node local-node-1, shard local-shard-1, and world
  development-world-2 on UDP port 27015` with its runtime id, simulation
  revision, collision revision, and loaded collision chunks. Then it logs the
  actor catalog revision and the World's spawn revision, the realtime transport
  with its protocol version, 30
  ticks and 15 snapshots per second, and `Activated <n> world actors`.
- In the Development environment it warns that the development Bank and
  Recovery Storage access and the development admin tools are enabled, as
  [Development Worker Settings](MANUAL_TESTING.md#development-worker-settings)
  describes.
- `GET http://localhost:5000/api/shards` reports `local-shard-1` online.
- Every 30 seconds the worker logs its network counters and a status line,
  which [Monitoring](MONITORING.md#logs) describes.

A character whose player leaves or loses the connection stays in the world for
`SimulationWorker:LingeringBodySeconds`, 20 seconds by default, as
[Lingering Bodies](SERVICE_FEATURES.md#lingering-bodies) describes. Until it is
gone, the account can enter only that character again. To watch a body longer,
or to wait less while testing, pass another time to one run; the next run
without the option uses the default again:

```powershell
dotnet run --project src/Server/SimulationWorker -- --SimulationWorker:LingeringBodySeconds=60
```

### Run The Stress Arena Shard

GameService seeds two local shards: `local-shard-1` (`Local Shard 1`), which the
default worker binds to Development World 2, and `local-shard-2` (`Local Stress
Arena`), which runs Development World 1, the stress arena. To run both, start a
second worker in another terminal with the `StressArena` launch profile:

```powershell
dotnet run --project src/Server/SimulationWorker --launch-profile StressArena
```

The profile sets worker `local-simulation-worker-2`, shard `local-shard-2`,
World `development-world-1`, and UDP port `27016`, so both workers run side by
side against the same GameService.

Expected result: the second worker logs shard `local-shard-2`, World
`development-world-1`, and UDP port `27016`. `GET /api/shards` lists both
shards online, and CharacterSelect lists `Local Stress Arena` next to `Local
Shard 1`. Joining it loads `DevelopmentWorld1` with the character on the spawn
pad in the middle of the arena. ActiveSimulationBots and StackStressGenerator
target this shard by default; see
[Active Simulation Bots](ACTIVE_SIMULATION_BOTS.md) and
[Stack Stress Testing](STACK_STRESS_TESTING.md).

A shard binds to the World that its worker names on the worker's first
heartbeat. Moving a shard to another World works only while the shard is
offline and drained, as
[Rebind An Offline Shard To Another World](#rebind-an-offline-shard-to-another-world)
describes.

### Content The Services Load

- GameService and SimulationWorker read content from their build output.
  The build copies the required files from `content` and
  `src/Shared/WorldData/Generated`. See [Game Content](../content/README.md#layout)
  for sources and [Configuration Defaults](SERVICE_FEATURES.md#configuration-defaults)
  for overrides.
- Startup validates all of it and stops before any player is admitted when
  something is wrong.
- After a content change, compile it as
  [Game Content](../content/README.md#compile-and-verify) describes, then
  restart the services that read it; `dotnet run` builds them first. Restart
  both after an item, quest or ability catalog change. A mismatch prevents
  placement with `simulation_worker_item_catalog_mismatch`,
  `simulation_worker_quest_catalog_mismatch` or
  `simulation_worker_ability_catalog_mismatch`. A worker that kept running across
  a quest catalog change ends each session at its next quest action with
  `simulation_worker_quest_catalog_mismatch`. A catalog change
  that would invalidate live item state stops GameService; see
  [Reset The Local Development Database](#reset-the-local-development-database).
- A worker stops with `shard_rule_set_unknown` when the rule set that
  GameService names for its shard is not in `content/combat/combat-rules.json`.
- After a change of `content/progression/progression-rules.json`, restart
  GameService; it needs no compile, and the worker does not read it. A running
  worker keeps what GameService last reported of each character and follows the
  new rules for a character at its next change, its next join with a new
  session, or within five minutes, when its next kill credit asks GameService
  again. GameService stops
  when an item or quest requires a level above its `maximumCharacterLevel`.
- GameService also serves the compiled item catalog, quest catalog, ability
  catalog, and the text tables of `src/Shared/WorldData/Generated/Text/en` from
  its output at `/api/content`, as
  [Content Files](SERVICE_FEATURES.md#content-files) describes. After a text
  change, compile the text tables and restart GameService to serve them; it
  refuses to start when a table is invalid.
- For graphics, sounds, scenes and collision, see
  [Asset Releases](DEPLOYMENT.md#asset-releases) and the
  [local download check](MANUAL_TESTING.md#download-an-asset-release).
- For compatible catalog or text changes, leave the client running. After the
  services restart, select Enter World to update the whole set. See
  [What A Change Needs](../content/README.md#what-a-change-needs).
  In the Editor the bundled files equal the served ones, so Play Mode takes
  them from the build; `MMORPG > Tools > Ignore Bundled Content` makes it fetch
  every file, as
  [Content Resolution At Start](UNITY_CLIENT_ARCHITECTURE.md#content-resolution-at-start)
  describes.

### Health Checks

Check DirectoryService on port 5000 and GameService on port 5020:

```powershell
Invoke-RestMethod http://localhost:5000/health/live
Invoke-RestMethod http://localhost:5000/health/ready
Invoke-RestMethod http://localhost:5020/health/live
Invoke-RestMethod http://localhost:5020/health/ready
```

Expected result: liveness reports status `live`, and readiness reports `ready`,
or answers HTTP 503 while PostgreSQL, or in DirectoryService Redis, does not answer, as
[Health And Operations](PROJECT_ARCHITECTURE.md#health-and-operations)
describes.

SimulationWorker has no HTTP surface. Its health check is a one-time run that
loads and validates its configuration and content as a normal start does, then
checks GameService readiness, within the GameService call timeout
`SimulationWorker:GameServiceTimeoutSeconds`, and its UDP port, and exits. Run
it while the normal worker is stopped, because it needs the port:

```powershell
dotnet run --project src/Server/SimulationWorker -- --health-check-only
$LASTEXITCODE
```

Expected result: a `game-service ready at ...` line, a `udp-port ready at ...`
line, and exit code `0`. With GameService stopped, a corrupted collision
chunk, or UDP port 27015 taken, the run exits with a nonzero code.

While a worker runs, check that it owns its UDP socket:

```powershell
Get-NetUDPEndpoint -LocalPort 27015
```

Expected result: an IPv4 and possibly an IPv6 listener on port 27015.

### Stop The Services

Run `./tools/LocalStack.ps1 Stop` from the checkout that started the stack.
It stops the managed processes with GameService and then DirectoryService last. Run
`./tools/LocalStack.ps1 Status` to check that each service is offline.
For work on SocialService alone, follow [social maintenance](#backend-services).

For a manual launch, press Ctrl+C in each service terminal, leaving
GameService and then DirectoryService until last. A clean worker stop marks its Shard offline.
After an unexpected exit, the Shard stays online until the heartbeat
timeout. See [Orderly Shutdown](SERVICE_FEATURES.md#orderly-shutdown).

Both methods leave the database containers running. When no other local
work needs them, `docker compose stop` stops PostgreSQL and Redis and keeps
the data.

## Run The Production-Like Stack

The production-like stack runs the server images in the Production environment, behind a TLS
proxy, with PostgreSQL and Redis that have passwords and publish no port: the way a deployment
runs them. It runs on this machine only and assumes no real host. [Deployment](DEPLOYMENT.md)
describes the stack, every setting, and what a real deployment needs on top. It shares no
port, container, or volume with the development stack, so both can run at once.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Start-DeployStack.ps1
```

Expected result: the script makes `deploy/stack.env` with random secrets when the file does
not exist, which Git ignores and nothing prints, builds the images, starts the containers, waits
until every service is healthy, copies the proxy's root certificate to
`artifacts/deploy-stack/root-ca.crt`, and prints where the stack listens:

| Address | Service |
| --- | --- |
| `wss://localhost:8443/social` | SocialService through the same proxy |
| `https://localhost:8443` | DirectoryService, and each Shard Group below `/groups/<groupId>`, through the TLS proxy; trust the root certificate above to reach them |
| `127.0.0.1:28015/udp` | The SimulationWorker of `local-shard-1`, the address it advertises |
| `127.0.0.1:28017/udp` | The SimulationWorker of `group-2-shard-1`, only with two Shard Groups |

`-ShardGroups 2` gives the stack a second [Shard Group](DEPLOYMENT.md#two-shard-groups), with a
database, secrets, a GameService process and a worker of its own, also when the stack already runs
with one. It keeps the group in later starts, which need no switch for it, and becomes a stack with
one group again only [as a group is removed](DEPLOYMENT.md#remove-a-shard-group).
`-SocialServices 2` gives it a second [SocialService](DEPLOYMENT.md#two-socialservice-instances),
which later starts keep, and `-SocialServices 1` takes it away again.

Use `-BuildOnly` to stamp and build images without starting services.
PostgreSQL and Redis publish no port. A start takes about 40 seconds with the images built and
about a minute and a half from nothing. `-NoBuild` starts the images that are built,
`-Telemetry` exports to the [monitoring stack](MONITORING.md#run-the-monitoring-stack), which must
run first, and `STACK_BIND_ADDRESS`, `PROXY_HTTPS_PORT`, `WORKER_UDP_PORT`, `WORKER_2_UDP_PORT`, and
`WORKER_ADVERTISED_HOST` change the published ports, as
[The Variables](DEPLOYMENT.md#the-variables) describes. A start stops with a message when
another program holds a port.

Play through it with the smoke test:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-DeployStack.ps1
```

Expected result: the script builds the smoke test tool, starts the stack, joins one player who
stays in the world, runs the player path for half a minute of movement, runs the `audit` command of
the GameService image against what the players did, stops and kills each process of
DirectoryService, GameService and SocialService while the first player stays in the world and four
friends write to each other, stops the stack in order,
and prints one line per check. It ends with `Result: every one of <n> checks passed` and exit
code 0 after about four minutes, and leaves nothing running. Its logs, one file per service and
one for each part of the test, are in `artifacts/deploy-smoke/<timestamp>`. The checks are in
[The Smoke Test](DEPLOYMENT.md#the-smoke-test). `-KeepRunning` runs the player path only and
leaves the stack up, `-RemoveVolumes` removes the volumes when it ends, `-NoBuild` and
`-Telemetry` act as for the start, and `-WalkSeconds` sets the length of the movement.
`-ShardGroups 2` gives the stack the second group, as for the start, and adds players who move
between the groups, a group that goes away and comes back, one that is restored from a backup, and
one that is emptied. It takes about twelve minutes. `-SocialServices 2` tests two SocialService
instances, and can be combined with it. The running stack uses about 0.8 GB of
memory, but have 4 GB free, because the build of the images needs more. The stack keeps the
group, so a later test without the switch tests two groups too; `-RemoveVolumes` and then
`tools/New-DeploySecrets.ps1 -Force` begin again with one. A weekly
workflow runs both in CI, and `tools/Verify-Deployment.ps1` checks the deploy files without
starting anything.

Stop the stack in order, as [Update A Deployment](DEPLOYMENT.md#update-a-deployment) describes:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Stop-DeployStack.ps1
```

Expected result: the proxy and every worker stop first, then the GameService processes, then PostgreSQL and
Redis, and the containers and the network are removed. The PostgreSQL data and the proxy's
certificate authority stay in their volumes, so the next start continues where this one ended.
`-RemoveVolumes` also deletes them, which is every account and character of the stack. Every
command of these scripts names the Compose project `shooter-mmo-deploy`, so they never touch
another project's containers, images, networks, or volumes.

To drive the stack by hand, use the project and the files of the scripts:

```powershell
$compose = "compose", "-p", "shooter-mmo-deploy", "-f", "deploy/docker-compose.production-like.yml", "--env-file", "deploy/stack.env"
# With two Shard Groups:
$compose += "-f", "deploy/docker-compose.second-group.yml"
docker @compose ps
docker @compose logs --no-log-prefix game-service
```

## Unity Client
Open `src/Client` in the Unity Editor of the [requirements](#requirements),
with Unity Hub or with `unity open src/Client`, and wait until the import and
script compilation finish. With the [local stack](#backend-services) running, open
`Assets/Scenes/LoginMenu.unity` and enter Play Mode;
[Manual Testing](MANUAL_TESTING.md#shared-setup) walks through the flow.

- The Editor always talks to the DirectoryService of the `local` environment,
  `src/Client/Environments/local.json`, which points to
  `http://localhost:5000`; a player build talks to the environment it was built
  for, as [Build The Client](#build-the-client) describes. The login panel
  cannot change it. The timeouts and how long the client tries to restore a
  lost connection come from `Assets/Content/Config/ClientConfig.asset`;
  [Configuration](UNITY_CLIENT_ARCHITECTURE.md#configuration) describes both.
- After changing the protocol, simulation or transport code, exit Play Mode,
  rebuild affected players and restart the local servers. For mixed builds,
  check [Versioning](REALTIME_PROTOCOL.md#versioning). A worker can support
  an explicitly reviewed older wire version. Simulation and World collision
  revisions still have to match.
- Player builds go to the ignored `Builds` folder below `src/Client`, as
  [Build The Client](#build-the-client) describes, and are never committed.
- Run the Unity tests as [Run The Unity Tests](#run-the-unity-tests) describes.

### Build The Client

`tools/Build-Client.ps1` builds the Windows x64 player headless with IL2CPP,
for one environment, through the Editor build method
`Mmorpg.Client.Editor.ClientPlayerBuild.BuildFromCommandLine`. Close the
Editor of the checkout first: Unity opens a project only once, and the script
refuses to run while the project is open.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Build-Client.ps1 -Environment local -Development -StartCheck
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Build-Client.ps1 -Environment local -StartCheck
```

| Parameter | Meaning |
| --- | --- |
| `-Environment <name>` | The environment file `src/Client/Environments/<name>.json` that the build bakes in |
| `-Development` | A development build; without it the build is a release build |
| `-Publish` | Build and publish a clean release to the local folder for that environment. Includes `-StartCheck`. Development and crowd builds are excluded. |
| `-StartCheck` | Starts the built player once after the build, as [The Start Check](#the-start-check) describes |
| `-OverrideAddress <url>` | With `-StartCheck`: starts the player with `-directoryServiceBaseUrl <url>` and checks that a development build uses that address and a release build ignores it |
| `-Plan` | Prints the environment, the build kind with its settings, the output, and the checks, and runs nothing |
| `-TimeoutMinutes <n>` | Ends Unity after this long, 60 by default |

To offer a new client in the local publication folder, close the Editor
and run `./tools/Build-Client.ps1 -Environment local -Publish`. Preview
with `-Plan`. The environment file determines the server address. The
local player connects to localhost. Nothing is uploaded.

After a successful build and start check, the script writes a ZIP under
`artifacts/published/<environment>`, omitting Unity's non-shipping debug
directories. It then atomically switches `current.json` to the new file.
The [release report](DEPLOYMENT.md#release-impact) checks the environment,
filename and SHA-256 digest. Keep the folder and manifest together. Prior
packages stay available. Regular builds leave the published version alone.

The player goes to `src/Client/Builds/<environment>-<development|release>/`,
which the script empties first, with `MMORPG.exe`. Beside that folder it
writes `<build>.build-summary.txt`, the summary it prints: the result, the
environment, the build kind, the commit and whether the working tree had
changes, the build time, the realtime protocol version and the simulation
revision of the code, which say which servers the build fits, the scripting
backend, the stripping level, the IL2CPP code generation and C++ compiler
configuration, the time, the shipped
size and the size of the debug data that IL2CPP and Burst write beside the
player, and the build errors and warnings and the C++ warnings of IL2CPP by
count. `<build>.build-report.json` and `<build>.unity-build.log` keep the
details. Never share or print the head of the Unity log.

To repeat the [Unity 6.7 shader comparison](UNITY_CLIENT_ARCHITECTURE.md#unity-67-diagnostics),
start two fresh checkouts of the same revision. In the second only, set
Project Settings > Graphics > Shader Build Settings > Fast Build to On
and apply. Close the Editor. Run
`./tools/Build-Client.ps1 -Environment local -CrowdBenchmark` in each.
For a timing comparison, keep the machine idle and run the builds one
at a time. Sum the compiled counts and their CPU seconds across the pass
lines in `src/Client/Builds/local-release-crowd.unity-build.log`. Count
cache hits separately. Use the build summary for elapsed times. Discard
the test builds and leave Fast Build off in the regular checkout.

A Unity run rewrites some tracked files of its own, such as the player
settings that a development build changes for its duration and a hash in the
Addressables settings. The script puts back every such file below
`src/Client/ProjectSettings`, `Packages`, `Assets/AddressableAssetsData`, and
`Assets/Settings` and names it, and it fails with exit code 3 when `git status`
is not what it was before the build; it never touches any other file. A file
there that had local changes before the run gets those changes back, and one
that was deleted before the run stays deleted. `tools/ci/Test-UnityCommon.ps1`
checks each of these cases in a temporary Git repository.

| Exit code | Meaning |
| --- | --- |
| 0 | The player was built and, with `-StartCheck`, passed the start check |
| 1 | The build or the start check failed; the summary and the end of the Unity log say why |
| 2 | The build could not run: an unknown environment, no Unity, or an open project |
| 3 | The build left the working tree changed |

Expected result: the summary with `Result: Succeeded`, `Scripting backend:
IL2CPP`, `Build errors: 0`, and `C++ errors: 0`, then `Built <build> into
...`, exit code 0, and `git status` as before. The first IL2CPP build of a
Library takes the longest; the measured times and sizes are in
[Build Kinds](#build-kinds).

#### Environments

An environment is a checked-in file in `src/Client/Environments`, named after
the environment, and owns the address of DirectoryService for a client, which names the
addresses of the Shard Groups:

```json
{
  "name": "local",
  "directoryServiceBaseUrl": "http://localhost:5000"
}
```

`name` is lowercase letters, digits, and hyphens and equals the file name, and
`directoryServiceBaseUrl` is an absolute http or https URL. A file without that key is
refused with `has no absolute http or https directoryServiceBaseUrl`. `local` is the stack of
[Backend Services](#backend-services) on this machine. To add an environment,
add its file and build with `-Environment <name>`; `ClientEnvironmentTests`
checks every file. The Editor always runs `local`, without a build step; a
player runs the one environment its build baked in, with the build stamp, as
[Environment And Build Stamp](UNITY_CLIENT_ARCHITECTURE.md#environment-and-build-stamp)
describes. A build that this script does not start, from `File > Build
Profiles` or a test player, bakes `local`.

#### Another DirectoryService For Development

A development player and the Editor can talk to another DirectoryService than their
environment's, such as one on another machine; a release build ignores every
such override. `ShardGroups:group-1:PublicAddress` of that DirectoryService must then name
an address of its GameService that this machine reaches:

- Development player: start it with `-directoryServiceBaseUrl <url>`, for example
  `src\Client\Builds\local-development\MMORPG.exe -directoryServiceBaseUrl http://192.168.1.20:5000`.
- Editor: `MMORPG > Tools > DirectoryService Address Override` takes the address,
  which Play Mode uses from its next start; `Use The Local Environment` ends
  the override.

Expected result: the login screen's footer says that the address was
overridden at start, the connection line shows the new address, and the client
log says that the address is overridden at start. A
release build started with the argument logs `A release build ignores the
DirectoryService override <url>.` and keeps its environment's address.

#### Build Kinds

The project settings hold the release kind's values, so a build from `File >
Build Profiles` and a test player of
[Run The Unity Tests](#run-the-unity-tests) are compiled like a release build.
A development build applies its own values for the build, and the script puts
the project settings back afterwards. Why each value was chosen is in
`ClientBuildKindSettings`.

| | Development | Release |
| --- | --- | --- |
| Scripting backend | IL2CPP | IL2CPP |
| Managed stripping | Low | Low |
| IL2CPP code generation | Faster (smaller) builds, `OptimizeSize` | Faster runtime, `OptimizeSpeed` |
| C++ compiler configuration | Release | Master |
| Development build | Yes | No |
| Admin menu, address override, prefilled login | Yes | No |
| Time of a build | 5 min the first time, 1 min the second | 15 min, one build measured |
| Shipped size | 199 MB | 160 MB |
| IL2CPP and Burst debug data beside the player, not shipped | 484 MB | 1,071 MB |

Measured on 2026-11-14 on the reference machine of
[Measured Tiers](STACK_STRESS_TESTING.md#measured-tiers), in a Library that
had imported the project and built the test player of
[Run The Unity Tests](#run-the-unity-tests) once. The release build spent 10 of
its 15 minutes in the C++ link with the whole-program optimization of the
Master configuration. A Library
without any IL2CPP build takes longer the first time. What a release build
leaves out is in
[What A Release Build Leaves Out](UNITY_CLIENT_ARCHITECTURE.md#what-a-release-build-leaves-out).

#### The Start Check

`-StartCheck` starts the built player once in a 1280 by 720 window with
`-logFile <build>.start-check.log`, waits up to two minutes until the log shows
`The content check resolved` and `Login screen shown`, closes it, and fails on
any exception in the log. It prints the client's log lines, among them the
environment, the build stamp, and the login footer.

It proves that the player starts under IL2CPP and stripping: the bootstrap,
Addressables with the configuration, the bundled content and the baked
environment, the text tables through `JsonUtility`, the content check against
the environment's Shard Group, and the login screen with its TextMesh Pro
texts. It does not prove that the client can log in, join a World, or move:
no service needs to run, so the content check falls back to the bundled
content, and nothing reaches a World scene, the realtime protocol, or
LiteNetLib. It does not judge what the screen looks like.

## Run On A Bad Network

Everything else runs on loopback, without delay, loss, or jitter.
`tools/NetworkImpairmentProxy` puts a bad network between the clients and a
worker: a UDP proxy that listens on a port of its own, opens one upstream
socket per client address, so the worker still sees every client apart, and
forwards both directions after the delay of a network profile, or drops or
duplicates a packet. It never reads or changes a payload, so neither the client
nor the worker knows about it: the worker advertises the proxy's port with
`SimulationWorker:AdvertisedUdpPort` and keeps listening on its own, and every
join ticket sends the client to the proxy. The load runner starts it with
`-Network`, as
[Load Runs Under A Network Profile](STACK_STRESS_TESTING.md#load-runs-under-a-network-profile)
describes, and [Play On A Bad Network](MANUAL_TESTING.md#play-on-a-bad-network)
uses it by hand.

### Network Profiles

A profile is a file `tools/load/network-profiles/<name>.json`. The four profiles
split their round trip and its jitter evenly over both directions:

| Profile | Round trip | Jitter | Loss per direction | Duplicated | Line down | Stands for |
| --- | ---: | ---: | --- | ---: | --- | --- |
| `good` | 30 ms | 5 ms | none | none | never | Wired fibre or cable to a server in the same country |
| `normal` | 80 ms | 15 ms | 1 % | none | never | Cable or DSL over Wi-Fi to a server in the same region |
| `poor` | 200 ms | 40 ms | 5 %, a fifth of it in bursts of 4 packets on average | 0.5 % | never | A congested mobile network or a server on another continent |
| `terrible` | 400 ms | 100 ms | 10 %, three tenths of it in bursts of 6 packets on average | 1 % | 3 s every 60 s, the first time 60 s after the client's first packet | A weak mobile signal on the move or a satellite link |

`none` means no proxy, and no profile file may take that name. A profile has a
`description` of the connection it stands for, the objects `clientToServer` and
`serverToClient`, and the `verdict` section that
[Load Runs Under A Network Profile](STACK_STRESS_TESTING.md#load-runs-under-a-network-profile)
describes. The proxy and the load runner read it strictly: an unknown property,
a missing value, or a value out of its range is an error. Each direction has:

| Property | Meaning |
| --- | --- |
| `delayMs` | The one-way delay of every packet, 0 to 10,000 |
| `jitterMs` | Every packet waits the delay plus a jitter drawn evenly from minus to plus this, at most the delay. Packets that are closer together than the jitter's range can overtake each other, and the proxy lets them |
| `lossPercent` | The share of all packets of the direction that is lost, 0 to 99 |
| `duplicatePercent` | The share of the forwarded packets that are sent twice, each copy with its own jitter |
| `burstLoss` | Optional: `sharePercent` of the loss comes in bursts of `averageLengthPackets` on average, the rest falls on single packets |
| `outages` | Optional: everything is dropped for `durationSeconds` every `everySeconds`, the first time `firstAfterSeconds` after the client's first packet |

A burst starts on a packet outside a burst with the probability that makes
bursts drop their share of all packets, and it ends after each of its packets
with the probability one over its average length; the rest of the loss falls on
the packets outside bursts at random. An outage counts from each client's own
first packet, so a client that reconnects with a new socket starts its schedule
again, and in a load run the outages of the bots fall at different times. The
proxy is deterministic for a seed as far as the arrival order allows: each
direction of each client draws from its own random stream, seeded by the seed,
the client's number in the order the proxy first heard from it, and the
direction, and every packet draws the same six numbers whatever its fate, so
the fate of the n-th packet depends only on the seed and n, and on its arrival
time only for an outage.

### Start The Proxy By Hand

Use the individual commands for [DirectoryService](#run-directoryservice),
[GameService](#run-gameservice) and the default worker, giving the worker the proxy's port as its
advertised port:

```powershell
dotnet run --project src/Server/SimulationWorker -- --SimulationWorker:AdvertisedUdpPort=27115
```

Then start the proxy in front of it in another terminal, with a profile name or
the path of a profile file:

```powershell
dotnet run --project tools/NetworkImpairmentProxy --configuration Release -- --profile poor --listen 127.0.0.1:27115 --forward 127.0.0.1:27015
```

Expected result: the proxy prints `Network impairment proxy listening on UDP
127.0.0.1:27115, forwarding to 127.0.0.1:27015 with profile poor (seed 1)` with
the profile's description and what it does to each direction, then a progress
line every 10 seconds. `Ctrl+C` stops it and prints its counts. To change the
profile, stop the proxy and start it again with another one; the worker keeps
running, and a client that loses its line for longer than its 10-second realtime
timeout reconnects. Without the proxy, a client of a worker that advertises
27115 cannot join.

| Option | Default | Meaning |
| --- | --- | --- |
| `--profile <name or file>` | required | A profile of `tools/load/network-profiles`, which the build copies below the proxy, or a profile file |
| `--listen <ip:port>` | required | Where the clients send to |
| `--forward <ip:port>` | required | The worker's own UDP endpoint |
| `--seed <number>` | `1` | The seed of every random decision |
| `--counts <file>` | none | Writes the counts as JSON when the proxy stops |
| `--idle-timeout-seconds <s>` | `30` | Forgets a client that sent and got nothing for this long and closes its upstream socket, so the worker sees it no more |
| `--report-interval-seconds <s>` | `10` | How often the progress line is printed; 0 never |
| `--max-clients <count>` | `2048` | Refuses more clients at once |
| `--allow-non-loopback` | off | Allows a listen or forward address off this machine |

Like the load generator, the proxy refuses a listen or forward address that is
not a loopback address unless `--allow-non-loopback` is given, and it takes IP
addresses only, with `localhost` for `127.0.0.1`. Exit codes: 0 after `Ctrl+C`
or a passed self-test, 1 a failure, 2 invalid options or an invalid profile.

### What The Proxy Counts

For each direction the proxy counts the packets and bytes it received and
forwarded, the duplicated packets, the packets it dropped at random, in bursts,
in outages, and because it fell behind, its send failures, the packets it
discarded when it stopped, the delay it applied, from a packet's arrival to its
send, and its lateness against each packet's due time; and the clients it saw,
at most at once, timed out, and refused, and the processor time it used. It prints them when it stops and
writes them as JSON with `--counts`. A direction keeps at most 200,000 waiting
packets and drops beyond them as overflow, which only a proxy that fell far
behind reaches.

### Delay Accuracy

A proxy that adds its own timer noise measures itself instead of the profile:
an ordinary wait on Windows rounds up to the 15.6 ms system timer tick. Each
direction has its own scheduler thread at the highest thread priority, which
sleeps on a high-resolution waitable timer, the approach of the worker's loop,
until 0.3 ms before the next due time and spins the rest; a new packet wakes it,
because jitter can make it due before the packet it waits for. A spin of 1 ms
gave no better p99 and cost a core more at 6,000 packets per second and
direction, because the thread then spun through the gaps between the packets;
`self-test --spin-ms` measures another spin. Packets due at
the same time leave in the order they arrived. The self-test proves the
accuracy:

```powershell
dotnet run --project tools/NetworkImpairmentProxy --configuration Release -- self-test
```

It runs the proxy in its own process with a constant delay of 40 ms each way
and no jitter or loss in front of an echo server, sends timestamped packets
from 8 client sockets at 100 packets per second each for 20 seconds, and
measures with one clock how much later than the delay each packet arrived at
the server and back at the client. `--delay-ms`, `--seconds`, `--clients`,
`--rate`, `--size`, and `--output <file>` change it. It passes when every packet
arrived and the p99 of the error stays below 2 ms in both directions, and
exits with 0, else with 1. Measured on the reference machine of
[Measured Tiers](STACK_STRESS_TESTING.md#measured-tiers):

| Run | Packets per second and direction | Error p50 / p99 / max, client to server | Error p50 / p99 / max, server to client | Proxy lateness p99 |
| --- | ---: | --- | --- | --- |
| Default, 8 clients at 100 per second | 800 | 0.13 / 0.75 / 7.7 ms | 0.10 / 0.69 / 4.8 ms | 0.66 and 0.58 ms |
| `--clients 100 --rate 60` | 6,000 | 0.12 / 0.56 / 6.7 ms | 0.09 / 0.67 / 14.6 ms | 0.32 and 0.31 ms |

The error includes the two loopback socket hops and the test's own receive
threads; a single packet can still be late by several milliseconds when Windows
schedules another thread, which the p99 stays clear of. Every load run under a
profile checks the proxy again with the validity rule
`network_proxy_lateness_p99_ms`; the `playing-100` runs of
[Measured Under The Profiles](STACK_STRESS_TESTING.md#measured-under-the-profiles)
measured a lateness p99 of 0.51 to 0.54 ms at 1,800 to 3,300 packets per second
and direction, with the proxy at about 0.8 of a core.

### The Client On A Bad Network

The network part of [the live stack test](#run-the-live-stack-test) plays the
running client under a profile and records with the
[client measurements](UNITY_CLIENT_ARCHITECTURE.md#client-measurements): a
walk with a turn about every two seconds, 30 seconds long and 78 under
`terrible`, so that it spans the first outage, then 2 seconds of standing, the
walk back, and Mira's window opened and closed five times, while another
player walks back and forth beside it; then the leaves, each with a join after
it, in a recording of their own. Measured on 2026-11-14 on the reference
machine of [Measured Tiers](STACK_STRESS_TESTING.md#measured-tiers), headless,
with `-Leaves 20` under `good` and `normal`, `-Leaves 100` under `poor` and
`terrible`, and the plain run's 3 on loopback; every run passed:

| | Loopback | `good` | `normal` | `poor` | `terrible` |
| --- | --- | --- | --- | --- | --- |
| Round trip p50 / p95 | below 1 ms | 30 / 31 ms | 80 / 155 ms | 208 / 427 ms | 525 / 829 ms |
| Owner snapshots lost | none | none | 1.2 % | 6.1 % | 20.6 % |
| Silences of a second and more, longest | none | none | none | none | 4, 3.2 s |
| Corrections, p95 / largest | 0.000 / 0.000 m | 0.000 / 0.000 m | 0.000 / 0.000 m | 0.000 / 0.000 m | 0.000 / 8.93 m |
| Hard snaps | none | none | none | none | 1, 0.65 per minute |
| Largest jump of the drawn player | 0.007 m | 0.006 m | 0.005 m | 0.003 m | 9.01 m |
| Drawn player after 2 s of standing, from the worker's | 0.000 m | 0.000 m | 0.000 m | 0.000 m | 0.000 m |
| The other player out of snapshots in the play: share, stalls, longest | none | none | 0.3 %, 6, 0.07 s | 2.4 %, 25, 0.53 s | 13 %, 194, 3.0 s |
| The other player out of snapshots right after the joins: share, longest | none | none | 30 %, 0.41 s | 55 %, 0.49 s | 82 %, 7.8 s (1) |
| Mira's open and close, p50 / p95 | 19 / 41 ms | 46 / 62 ms | 92 / 109 ms | 204 / 1,111 ms | 422 / 720 ms |
| Leaves that ended cleanly | 3 of 3 | 20 of 20 | 20 of 20 | 100 of 100 | 100 of 100 |
| Lost connections, exceptions | none | none | none | none | none |
| Unity time of the run | 104 s | 99 s | 102 s | 276 s | 399 s |

(1) The first leave met the second outage and took 7.9 seconds, cleanly,
while the other player stood; the other 99 leaves took about 0.6 seconds each.

What the profiles show:

- **The prediction holds while the line holds.** Outside the outage every
  owner snapshot of the play confirmed the predicted position to the
  millimeter on every profile, but for one correction of 0.17 m in one
  `terrible` run, so no correction moved the player visibly and the drawn
  player stood exactly where the worker had it: the worker fills a gap of up
  to 15 lost inputs, half a second, with the path before it
  (`AuthoritativePlayerMovement.MaximumFilledInputGap`), which covers every
  loss of the profiles outside an outage.
- **An outage corrects the walking player only by a turn it took meanwhile.**
  Under `terrible` the client walks on through the 3-second outage while none
  of its inputs reach the worker. The worker used to stand after three steps
  and skip ahead to the first input after the outage, so the first owner
  snapshot after it corrected the prediction by the whole walk of the outage:
  8.9 to 9.3 m in three runs on 2026-11-14 and 9.1 and 9.7 m in two on
  2026-11-16, a hard snap that the drawn player shows as a jump of the same
  size in one frame. The worker now walks the path on through the outage, as
  [Server-Authoritative Movement](SERVICE_FEATURES.md#server-authoritative-movement)
  describes, and the inputs after it confirm every step that followed the same
  path. The test's walk turns about every two seconds, so its outage always
  holds a turn, which the worker learns only with the newest inputs after the
  outage: it starts the new path where it walked the old one to, and the
  client is corrected by what it walked on the new path meanwhile. In three
  runs on 2026-11-16 that left one hard snap of 5.72 to 5.78 m, a jump of 5.70
  to 5.77 m, at a quarter of the machine busy. A walk that keeps its path
  through the outage is not corrected at all; `MovementOutageTests` pins both
  cases.
- **Other players freeze when their snapshots run out.** The presentation
  holds a remote entity at its newest state until the next one arrives, with a
  render delay of about 133 ms. A burst of lost snapshots longer than that
  stops the other player for a moment: up to 0.07 s under `normal`, 0.53 s
  under `poor`, and about a second under `terrible` besides the 3 seconds of
  the outage. Right after a join it stands still too until the render clock
  has states to play, for up to half a second under `normal` and worse.
- **Reliable intents wait for resends.** Mira's window answers about one round
  trip after the click, but one lost packet holds it back until LiteNetLib
  resends it, so over three runs the p95 rose to 1.0 to 1.7 seconds under
  `poor` and 0.7 to 2.6 seconds under `terrible`, as for the bots of
  [Measured Under The Profiles](STACK_STRESS_TESTING.md#measured-under-the-profiles).
- **Every leave ends cleanly.** Over every run of the day 60 of 60 leaves
  ended cleanly under `good` and `normal`, 220 of 220 under `poor`, and 217 of
  220 under `terrible`; the 3 that failed ended with `Realtime operation
  failed: The realtime connection closed: RemoteConnectionClose.
  [connection_lost]`, because the worker disconnected a quarter of a second
  after `LeaveAccepted` and so overtook a lost answer. On 2026-11-15 the same
  test failed 0 of 100 leaves under `poor` and 2 of 100 under `terrible`. The
  worker now disconnects only once the client acknowledged the answer and
  carries the answer in the disconnect too, as
  [Realtime UDP Transport](SERVICE_FEATURES.md#realtime-udp-transport)
  describes: on 2026-11-16 100 of 100 leaves ended cleanly under `poor` and
  under `terrible`, every answer on the reliable channel, with a median of 0.3
  and 0.5 seconds and at most 1.4 and 0.83 seconds. These leaves come about a
  second after a join, with the reliable channel otherwise quiet; the load bots
  of [Measured Under The Profiles](STACK_STRESS_TESTING.md#measured-under-the-profiles)
  leave after minutes of play.
- **The round trip reads above the profile under loss.** Its p95 lies 75 to
  430 ms above the profile's round trip under `normal` and worse, more than
  the jitter explains; these runs do not show why.

The test asserts the bounds of `tools/load/network-client-bounds.json` for the
play of each profile and loopback, with the reason of each in the file:

| | Loopback, `good`, `normal`, `poor` | `terrible` |
| --- | --- | --- |
| Hard snaps per minute in the World | 0 | 1.5: one per outage, which comes once a minute, with margin |
| Corrections p95 | 0.05 m | 0.05 m |
| Largest jump of the drawn player | 0.25 m, the size the measurements count as a visible jump | 18 m: the walk over the outage and a round trip, 5 m/s for 3.5 s, for a turn right at its start |

A client that misses a bound under `good` or `normal` has a defect to find,
not a bound to raise.

## Repository Quality Checks

[Continuous Integration](../tests/README.md#continuous-integration) lists
the jobs and [Documentation Changes](../tests/README.md#documentation-changes)
explains when CI can skip them. Use [Checks For A Change](#checks-for-a-change)
for normal development. To run the full local gate when requested, use

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Changes.ps1 -All
```

It starts the test containers when they do not run and stops them afterwards,
fails on any test that was skipped, and also checks the PowerShell syntax of
every script, that Unity tests avoid `WaitForEndOfFrame` and `ShowUtility`, and
that client code checks for a graphics device before creating a `RenderTexture`.
Run individual checks from the repository root in the following order.

```powershell
& .\tools\Test-Changes.ps1 -VerifyRules
& .\tools\ci\Test-UnityCommon.ps1
& .\tools\ci\Test-ClientCrowdCommon.ps1
& .\tools\ci\Test-LoadLifecycle.ps1
& .\tools\ci\Test-ArtViews.ps1
& .\tools\Verify-DependencyPolicy.ps1
& .\tools\art\Verify-ArtAssets.ps1
python -m unittest discover -s tools/art/blender/tests
& .\tools\Verify-Observability.ps1
& .\tools\Verify-Deployment.ps1
dotnet restore Mmorpg.slnx --locked-mode
dotnet format Mmorpg.slnx --verify-no-changes --no-restore
dotnet build Mmorpg.slnx --configuration Release --no-restore
dotnet run --project tools/ItemCatalogCompiler --configuration Release --no-build -- --verify
dotnet run --project tools/WorldActorCompiler --configuration Release --no-build -- --verify
dotnet run --project tools/WorldCollisionCompiler --configuration Release --no-build -- --verify
dotnet run --project tools/QuestCatalogCompiler --configuration Release --no-build -- --verify
dotnet run --project tools/AbilityCatalogCompiler --configuration Release --no-build -- --verify
dotnet run --project tools/TextTableCompiler --configuration Release --no-build -- --verify
dotnet run --project tools/ProtocolGenerator --configuration Release --no-build -- --verify
dotnet test Mmorpg.slnx --configuration Release --no-build --filter "Category!=Benchmark" --logger "trx;LogFileName=test-results.trx"
& .\tools\Verify-TestResults.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Run-UnityTests.ps1
```

Expected result:

- The test selection rules find a rule for every tracked file; see
  [Checks For A Change](#checks-for-a-change).
- `Result: the Unity file restore helpers hold in every case` and `Result: the
  client crowd helpers hold in every case`: the helpers that put a working tree
  back after a Unity run, and those that decide what
  [the crowd measurement](#measure-the-client-with-a-crowd) measures and
  reports.
- `Dependency policy verification passed.`: exact Unity and NuGet versions in
  project, props, and targets files, one `xunit.v3` version across the test
  projects, local package paths, Unity lock coverage, one LiteNetLib version as
  [Dependency Updates](#dependency-updates) requires, and no tracked client
  builds.
- `Verified <n> art asset(s).`: the approvals of every asset below `art/` hold
  for the content of its current `.blend` file, and every model below
  `src/Client/Assets/Art/Models` is the recorded export of one of them. It needs
  no Blender and reads the `.blend` hashes from Git LFS pointers when the files
  are not downloaded;
  [Art Pipeline](ART_PIPELINE.md#review-stages) describes the approvals.
- The art pipeline's Python tests pass.
- `Observability verification passed: collector, Prometheus, alert tests, and
  <n> dashboards.` It needs Docker and leaves nothing running.
- `Result: the deploy files hold every rule`: the Compose file of the
  [production-like stack](#run-the-production-like-stack) renders, no secret has
  a default, no database port is published, every image tag is pinned, every
  service has a health check, a restart policy, and a read-only root file
  system, Git ignores the secrets file, the build context holds no client, art,
  or tests, and the secrets generator makes distinct random secrets and prints
  none. It needs Docker Compose and starts nothing. CI also builds the server
  images in the job `Server images`, which no local check repeats; starting the
  stack builds them.
- Restore accepts every committed `packages.lock.json`, format reports no file
  to change, and the build ends with zero warnings and zero errors.
- Each content verifier and the protocol verifier finds the checked-in
  generated files current, as [Game Content](../content/README.md#compile-and-verify)
  and [Realtime Protocol](REALTIME_PROTOCOL.md#schema-and-generator) describe.
- Every test passes, and `Verify-TestResults.ps1` reports `All <n> tests in <m>
  test result files passed.` The PostgreSQL and Redis integration tests run only
  when `MMORPG_TEST_POSTGRES` and `MMORPG_TEST_REDIS` point to the test
  containers, as [Backend Tests](../tests/README.md#integration-tests-with-the-test-containers)
  describes. Without them those tests are skipped and the verification fails,
  as in CI.
- Both Unity suites pass. With the project open in an Editor, run them there as
  [Run The Unity Tests](#run-the-unity-tests) describes, because the headless
  run cannot start then.

The project files that Unity generates below `src/Client`, and their NuGet lock
files, are ignored by Git, and `src/Client/Directory.Build.props` keeps the
repository build settings away from them.

### Task Preflight

After fetching origin and branching from origin/development, run
`./tools/Start-Task.ps1 -Scope Feature -Path src/Client/Assets/Scripts`
before editing. Choose the scope from [Task Intake](../AGENTS.md#task-intake).
Pass repository-relative paths or folders. Check the current and main
checkouts for overlapping work, earlier failures and running Editors. The
script reports divergence from the fetched base, CLI availability, SDK
resolution, pinned Editor, local environment presence and HTTP readiness.
An offline stack can be normal. Resolve relevant problems before relying
on those services. The preflight starts a local measurement interval.

### Checks For A Change

Choose the checks that fit each stage.

1. While changing code, run the tests that cover it: one test project, narrowed
   with `--filter "FullyQualifiedName~<Class>"` when that is faster, or one
   Unity fixture with `tools/Run-UnityEditorTests.ps1 -Mode EditMode -Filter
   <Fixture>`, as [Run The Unity Tests](#run-the-unity-tests) describes.
2. Before every push, run the checks that the changes of the branch can affect:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Changes.ps1 -Compact
   ```

3. The pull request runs the [CI gate](../tests/README.md#continuous-integration)
   unless it qualifies for the [documentation exception](../tests/README.md#documentation-changes).

`Test-Changes.ps1` compares the checkout with its merge base with
`origin/development`: committed and uncommitted changes and untracked files.
It lists every changed file with the checks it selects and why, runs them, and
ends with a summary. With `-Compact` the full output goes to
`TestResults/checks.log` in this checkout. The next compact run replaces it.
The terminal shows the summary and failures. Both modes select the same checks.

- A .NET file selects the projects that contain it, through the project folder,
  a linked item, or an imported MSBuild file, and every project that references
  them. Those projects are restored and built through a temporary solution
  filter, their test projects run, and `dotnet format` checks the changed C#
  files. A project file or lock file adds the dependency policy, and a
  configuration file of a production or tool project, such as an
  `appsettings.json`, runs every test project, because tests read the
  configuration of other projects.
- Other files follow the `$rules` table at the top of the script. Content, test
  fixtures, and generated World data run every test project, both Unity suites,
  and the content verifiers. The realtime protocol schema runs the protocol
  verifier, the tool tests, and both Unity suites. Unity client and shared
  package files run both Unity suites and any projects that compile their
  linked .NET code. Changes to C# files under `src/Client/Assets/Scripts` also
  run `Mmorpg.Shared.Tests` because `UiTextTests` checks every script against
  the UI text table. A Unity package change adds the dependency policy. Art
  sources and the Blender scripts in `tools/art/blender` run
  `tools/art/Verify-ArtAssets.ps1`, the art pipeline's Python tests in
  `tools/art/blender/tests`, and both Unity suites, because the Editor reads the
  art manifests and a test reads the clip speeds in the animation script.
  Exported art runs the art verification and both Unity suites, the art
  pipeline scripts in `tools/art` run the art verification and the art
  pipeline's Python tests, which read how every script calls Blender and what
  it records, and a retarget map in `tools/art/retarget` the Python tests. The
  game views' helpers `tools/art/ArtViews.ps1`, the shared
  `tools/art/ArtPipelineCommon.ps1`, and their check also run
  `tools/ci/Test-ArtViews.ps1`. The client crowd
  measurement, its helpers, and its Mob variant run
  `tools/ci/Test-ClientCrowdCommon.ps1`, the Mob variant also the tool tests.
  `tools/LoadLifecycle.ps1` runs `tools/ci/Test-LoadLifecycle.ps1`.
  Monitoring configuration runs `tools/Verify-Observability.ps1` and every test
  project, and the test containers' Compose file runs every test project. The
  files of the production-like stack, its Compose files, Dockerfile,
  `.dockerignore`, scripts, and weekly workflow, and `.gitignore` run
  `tools/Verify-Deployment.ps1`.
  [Documentation Changes](../tests/README.md#documentation-changes) lists
  the Markdown files that tests consume and the rules that select them.
  Shared build, format, and test settings and the script itself run the full
  gate, and so does a file that no rule matches. A content compiler's verifier
  runs whenever its tool project is selected, and every changed PowerShell
  script gets a syntax check.
- Every run starts with the check of the test selection rules, the one that
  `-VerifyRules` runs alone. It counts untracked files too, so a new file that
  matches no rule, or a new Markdown file that code names and CI would skip
  for, fails here before the first commit and not first in CI.
- Integration tests run when a selected test project has any. When
  `MMORPG_TEST_POSTGRES` and `MMORPG_TEST_REDIS` are not set, the script reads
  them from `.env`, in a worktree from the `.env` of the main checkout, starts the
  `docker-compose.test.yml` containers when they do not run, and stops the
  containers it started when it ends. A skipped test fails the check, as in CI.
  The `Benchmark` category never runs here or in CI; only
  [its own script](#measure-replication) runs it.
- Independent dependency and art checks can run together. Dependency
  discovery prunes generated bin and obj directories, top-level .claude,
  Git metadata and directory links before descending. Ignored project files
  and untracked inputs remain eligible. After the Release build, format
  verification and the selected read-only content and protocol checks run
  with at most three workers. The .NET Standard projects WorldData and
  GameSimulation produce reference assemblies so the formatter can resolve
  their project references. Each exit code is checked and output stays
  grouped in plan order. `-Sequential` uses one worker and serial suites.
- When both are selected, the Unity suites and .NET tests overlap after the
  Release build and verifiers. Unity writes under `TestResults/Unity`, .NET
  under each project's own directory. The script waits for both results even
  on failure. The reported durations overlap, so their sum can exceed the
  elapsed time. The Unity suites run through `tools/Run-UnityEditorTests.ps1` when an Editor
  has this checkout's project open, and otherwise headless through
  `tools/Run-UnityTests.ps1`. CI runs them headless, where Unity never evokes
  `WaitForEndOfFrame` and has no graphics device, so whenever the Unity suites
  are selected, the check `Unity batchmode rules` fails for a test that yields
  it or opens an editor window with `ShowUtility`. It also fails for client
  code that makes a `RenderTexture` without checking
  `SystemInfo.graphicsDeviceType` against `GraphicsDeviceType.Null`, even with
  `-SkipUnity`.

Options:

| Option | Effect |
| --- | --- |
| `-Plan` | Prints the changed files and the selected checks, and runs nothing |
| `-Compact` | Prints a compact plan or check summary and keeps details in the log |
| `-Sequential` | Runs Unity after .NET to reduce peak memory and CPU use |
| `-Path <paths>` | Checks these repository paths instead of the changes of the branch; with `-Plan` it shows what a change to them would run |
| `-All` | Runs the full gate |
| `-Base <ref>` | Compares with another branch than `origin/development` |
| `-SkipIntegration` | Runs no integration test, so no containers are needed |
| `-SkipUnity` | Leaves the Unity suites to CI |
| `-VerifyRules` | Runs only the check of the rules: fails when a tracked or untracked file matches no rule, a .NET folder file belongs to no project, a rule names an unknown project, the answer of `-CiGate` is wrong for a pinned example, or code names a Markdown file that CI would skip for; CI runs it |
| `-CiGate` | For CI only: writes `skip` when no CI job reads any file that changed from `-Base` to `HEAD`, and `run` otherwise; [Documentation Changes](../tests/README.md#documentation-changes) describes it |

Expected result: the script lists each changed file with its checks, then runs
them, and ends with `Result: every one of <n> selected checks passed` and exit
code 0. A failed check prints its output and gives exit code 1; exit code 2
means the changes or the project files could not be read. A change to one test
file takes about half a minute, and a Unity client change about two minutes.

Keep the rules right: a test that reads a repository file outside its project
and the projects it references needs a rule, as
[Backend Tests](../tests/README.md#test-selection) describes. When CI fails on a
check that the script did not select, fix the failure and add the missing rule
in the same task.

## Dependency Updates

Dependabot proposes NuGet and GitHub Actions updates against `development`
once a month, and the image tags of the Dockerfile and the Compose files in
`deploy`, which are pinned to versions so that it has something to update. Unity Package Manager updates stay manual, because Dependabot does
not own `Packages/manifest.json`: update a Unity package in a focused branch,
let Unity rewrite `packages-lock.json`, and run both Unity suites and the
backend gate before merging. The experimental Unity Pipeline package has its
own steps in
[Unity Editor Automation With Unity CLI](#unity-editor-automation-with-unity-cli).

LiteNetLib must have the same version in
`src/Server/SimulationWorker/Mmorpg.SimulationWorker.csproj`,
`tools/SimulationBotClient/Mmorpg.Tools.SimulationBotClient.csproj`, and the
Unity package `com.revenantx.litenetlib`. `Verify-DependencyPolicy.ps1` fails
when they differ, and Dependabot ignores LiteNetLib, so all three are upgraded
together by hand.

A Dependabot NuGet pull request rewrites only the `packages.lock.json` of the
projects that reference the package directly. Every project that reaches the
package through a `ProjectReference`, such as the test projects, keeps its old
lock file, so CI fails at the locked restore with `NU1004`. Refresh all lock
files on the pull request branch before review, then run the backend gate:

```powershell
gh pr checkout "<number>"
dotnet restore Mmorpg.slnx --force-evaluate
dotnet restore Mmorpg.slnx --locked-mode
git add -- '*packages.lock.json'
git commit -m "Refresh NuGet lock files"
./tools/Test-Changes.ps1 -Compact
git push
```

Expected result: the locked restore succeeds and CI turns green on the pushed
commit. Dependabot stops rebasing a pull request once it carries a commit of
its own, so comment `@dependabot recreate` and refresh again if the pull request
falls behind `development`. Dependabot refreshes an open pull request only in
the directories it was created for, so after a project moves it cannot update
older pull requests. Close them and let the next monthly run, or a manual check
under `Insights > Dependency graph > Dependabot`, propose them again.

### Review And Push

On a clean task branch after committing, run `./tools/Review-Changes.ps1`.
Read its [release impact](DEPLOYMENT.md#release-impact) and resolve any
uncertainty about what needs to ship.
Read the full diff using its printed base and head. Check the intent and
scope, authority and trust boundaries, protocol and client rollout,
performance under load, allocations, concurrency, storage, migrations,
failure handling, tests, visual evidence, docs, secrets and technical debt.
Fix findings and review the new commit. Run the printed command with the
full reviewed SHA. The lead makes this review decision. The script runs
`Test-Changes.ps1 -Compact`, checks that the checkout still matches, pushes
that commit to the task branch and sets its upstream. Do this for every push.
The normal GitHub review and required CI still apply.

Run `./tools/Show-Delivery.ps1` on the task branch or pass `-Number 123`
after a PR wait. `-Json` includes the individual events. The scripts save
local JSON under the main checkout's ignored `TestResults/Delivery`, one
file per observation. A new preflight starts a fresh interval for that
branch. Compare similar scopes, test identities and cache states. Compact
runs report elapsed time, individual checks, log bytes and recognized
failed test names without assertion text. Pushes count successful reviewed
push commands. First commit to merge uses the first push's oldest
first-parent task commit and GitHub's merge time. The wait script records
elapsed polling time and the subset observed waiting for review, accurate
to the polling interval. GitHub job timestamps give queue and execution
time when available. Jobs and review can overlap. Do not sum them into
wall time. Missing timestamps remain unknown. Measurements are best
effort and never decide readiness. No client or service update is needed.

## Pull Request Workflow

Every task reaches `development` through a pull request from its own branch,
as `AGENTS.md` describes under Branches. Two scripts carry a
pull request from opened to merged and cleaned up without anyone watching it.
Both need the GitHub CLI signed in and run in Windows PowerShell 5.1.

Run the following commands in the task checkout. Replace `<number>` with
the pull request number and supply a descriptive merge subject. Wait until
the pull request is ready or needs work.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Wait-PullRequest.ps1 -Number "<number>"
```

The script polls GitHub every 30 seconds and returns as soon as there is
something to act on. Ready means that GitHub reports the expected commit as the
pull request head (the local `HEAD` when the branch is checked out, or
`-HeadCommit`), every check passed, including every check that
`.github/rulesets/development-ci-gate.json` requires, the Codex review bot
(`chatgpt-codex-connector[bot]`) finished a review of the head commit, no
review thread is unresolved, and GitHub reports the pull request mergeable. The
Codex state is read from the bot's summary comment. The bot reviews by itself
only when a pull request opens, so for a later head the script posts an
`@codex review` comment, marked with the head commit in an HTML comment. It
gives the bot 20 minutes (`-CodexWaitMinutes`) after the pull request opens and
after each request, and asks at most twice per head. The bot's
`has_unresolved_findings` flag stays true after its threads are resolved, so
the review threads decide. `-NoWait` evaluates once and never posts.

| Exit code | Meaning | Next step |
| --- | --- | --- |
| 0 | Ready to merge | Run `Complete-PullRequest.ps1` |
| 1 | A check failed; the report links each failed run | Read the log with `gh run view <run-id> --log-failed`, fix, push, wait again |
| 2 | Unresolved review threads; the report links each one | Fix every valid finding, reply, resolve the thread, push, wait again |
| 3 | Merge conflict with `development` | Merge `origin/development` into the branch, resolve, push, wait again |
| 4 | The pull request is not open | Nothing to wait for |
| 5 | Timed out after 120 minutes (`-TimeoutMinutes`) | Check the self-hosted Unity runner, then wait again |
| 6 | Not ready yet (only with `-NoWait`) | Wait without `-NoWait` |
| 7 | GitHub could not be read five times in a row | Check `gh auth status` and the network |
| 8 | Everything else is ready, but the Codex bot did not review the head after two requests | Merge with `-AllowMissingCodexReview` and say in the task summary that the head has no Codex review |

Merge the ready pull request and clean up:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Complete-PullRequest.ps1 -Number "<number>" -Subject "Merge the <what the change does>"
```

The script reads the pull request head once, checks readiness for exactly that
commit, and merges into `development` with a merge commit only while the head
is still that commit, so a push in between is never merged unchecked. The body
defaults to `<pull request title> (#<number>).`. `-AllowMissingCodexReview`
accepts exit code 8 of the readiness check. After the merge the script moves
every open pull request stacked on the branch to `development`, since GitHub
closes a pull request whose base branch is deleted, then deletes the branch on
GitHub, but only while it still points to the merged head and no stacked pull
request failed to move, and
locally: when the current checkout has the branch checked out and no
uncommitted changes, the main checkout switches to `development` and a task
worktree detaches first. It fast-forwards local
`development` wherever it is checked out and lists the remaining worktrees.
Other branches and worktree records stay untouched. For a pull request that is
already merged, the script skips the merge and only runs the cleanup, so
running it again finishes a cleanup that failed halfway, including returning a
detached main checkout to `development`.

Exit code 0 means merged and cleaned up, 1 means nothing was merged, and 2
means merged but the cleanup is incomplete: the remote branch moved after the
merge or a stacked pull request could not move off it, the main checkout could
not return to `development` and was left
detached, the task branch had to stay (uncommitted changes in the current
checkout, another worktree has it checked out, or it has commits that are not
in `development`), or the local `development` does not match
`origin/development` afterwards, usually because uncommitted changes in the
main checkout block the fast-forward or local commits sit on `development`.
The report says which. Never discard those changes to get past exit code 2.
Because the cleanup deletes the head branch on `origin`, the script refuses
pull requests whose head is `main` or `development`, comes from a fork, or has
a branch name with characters other than letters, digits, `.`, `_`, `/`, and
`-`.

Expected result: the pull request shows as merged with a merge commit,
the task branch is gone locally and on origin, unrelated branches remain,
and `development` in the main checkout matches
`origin/development`.

## Unity Editor Automation With Unity CLI

The Unity project includes the Editor automation package `com.unity.pipeline`,
pinned to version `1.0.1`. Together with the Unity CLI it
lets local tools and coding agents such as Claude Code drive a running Editor:
read and change scenes, GameObjects, components, and assets, read the console
and compiler state, evaluate C# in the Editor, enter Play Mode, and run tests.
It replaces the deprecated MCP server in the Unity AI Assistant package and
does not need a Unity AI subscription.

Security rules:

- The Editor server binds only to `127.0.0.1`. Every request needs the bearer
  token from a per-user descriptor file in the ignored `Library/` folder, and
  requests with an `Origin` header are refused, so browser pages cannot reach
  it.
- `script eval` runs arbitrary C# with full Editor access, and some Editor changes
  cannot be undone. Commit or stash work before an agent makes larger Editor
  changes.
- The package runtime assembly compiles only in the Editor and in builds that
  define `ENABLE_PROFILER` (development builds) or `ENABLE_RUNTIME_PIPELINE`.
  Its Player server stays off because the Pipeline Runtime setting
  `enableInBuilds` is `false`. Do not enable `enableInBuilds`,
  `Allow Browser Clients`, or `ENABLE_RUNTIME_PIPELINE` without a reviewed
  reason.

One-time setup on a new machine:

1. Install the Unity CLI with `winget install Unity.CLI` and open a new
   terminal; `unity --version` then answers. Install it this way even when
   Unity Hub offers to install the CLI: Unity Hub 4 runs as an MSIX package,
   also when it is downloaded from the Unity website, so Windows redirects the
   copy of the CLI that Hub writes to `%LOCALAPPDATA%\Unity\bin` into the
   package's own folder below `%LOCALAPPDATA%\Packages`, where `unity` is not
   found.
2. Sign in with `unity auth login`.
3. Open the project with `unity open src/Client`, or through Unity Hub, and wait
   for package import and script compilation to finish. If the Editor was
   already open when the manifest changed, focus the Editor window so that
   Package Manager resolves the change. If Unity Hub lists a project path that
   no longer exists, remove that entry with `Remove from list` and add the
   project with `Add > Add project from disk`, or run
   `unity projects add src/Client` from the repository root.

Unity needs Git on its PATH and access to GitHub for the first
[LiteNetLib resolution](#litenetlib-package-resolution). The Editor should
start without a package warning.

No other manual Editor work is needed. The package is already in the manifest,
so `unity pipeline install` is only needed for a project that does not have it
yet.

Verify the connection from `src/Client`:

```powershell
unity status
unity pipeline list
unity command editor status
```

Expected result:

- `unity status` lists the project as `ready` on a loopback port such as `7800`.
  It sends every running Editor a command that the Pipeline package does not
  know, and the error that logs fails any Unity test running in that Editor,
  including the [Unity CI Runner](#unity-ci-runner)'s on this machine. Use it
  only for this setup check; afterwards ask one Editor with
  `unity command editor status --project-path <path>`.
- `unity pipeline list` reports Pipeline `true`, version `1.0.1`, and
  Server Reachable `true`.
- `editor status` returns `"status":"ready"`.

Useful commands, run from `src/Client` or with `--project-path`:

- `unity command` lists every command the connected Editor exposes.
- `unity command console status` reports the compiler failure state and the
  console counts. `unity command console get --level warning` returns the entries.
- `unity command test run --mode editor --async-tests` starts the EditMode
  suite, `--mode playmode` the PlayMode suite, and `unity command test status`
  reports the run. `tools/Run-UnityEditorTests.ps1` wraps them; use the script
  instead of polling by hand.

Coding agents:

- Unity's official Claude Code plugin, `unity@unity-agent-plugin`, adds Unity
  skills that call the CLI. In the Claude desktop app, open `Plugins > Browse`
  and search for Unity. In a Claude Code terminal, run
  `/plugin marketplace add Unity-Technologies/unity-agent-plugin` and then
  `/plugin install unity@unity-agent-plugin`.
- Agents that can run shell commands should call `unity` directly. It is faster
  and uses fewer tokens than MCP.
- MCP clients that cannot run shell commands can use the CLI MCP server through
  `unity mcp configure <client>`. `unity mcp configure --list` shows the
  supported clients. This repository configures no MCP client.

Review the package changelog before upgrading Pipeline. Update
it in a focused branch with `unity pipeline install --package-version
<version>`, let Unity rewrite `packages-lock.json`, and run both Unity suites
and the backend gate.

### Run The Unity Tests

In the running Editor:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Run-UnityEditorTests.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Run-UnityEditorTests.ps1 -Mode EditMode -Filter InventoryStoragePredictionTests
```

The script talks to the Editor that has its own checkout's `src/Client` open,
so a worktree's script never reaches the Editor of the main checkout;
`-ProjectPath` chooses another project. It leaves Play Mode, refreshes assets so
that changed files compile, and stops at once with the compiler errors when the
scripts do not compile. It also stops before the first run when an open scene
has unsaved changes, because the Test Runner would wait on its save dialog;
save or discard them in the Editor first. Then it starts each run
asynchronously and polls its status every two seconds, across the domain reloads
of Play Mode, until the run completes. It reads the JSON status with counts
and failed tests even when the CLI exits with a failure. Every step has a
limit of 15 minutes (`-TimeoutMinutes`), after which
the script reports the last Editor state and cancels a running test run, so it
never waits without a report. `-Filter` takes substrings of test full names,
such as fixture names, separated by commas, and each filter runs as its own
run; `-FilterType Category` or `Assembly` matches an exact category or part of
an assembly name instead. A filtered run takes a few seconds once the scripts
are compiled. In one EditMode run, the first successful invocation builds
each content compiler in Release. Later invocations run that build against
their own content. The next run builds again. Normal Editor use outside
the test run always asks .NET to check the build.

EditMode tests resolve Addressables from the project's asset database, even
when a previous player build left a packed catalog under `Library`. The test
fixture restores the Editor's runtime path setting after the run.

| Exit code | Meaning |
| --- | --- |
| 0 | Every selected test passed |
| 1 | A test failed, was skipped, or was inconclusive, or a suite has no tests; the report lists each test with its message |
| 2 | The scripts do not compile; the report lists the compiler errors |
| 3 | No running Editor has the project open; open it with `unity open <path>`, or run `tools/Run-UnityTests.ps1` headless |
| 4 | The Editor did not respond or a run timed out, usually because a modal dialog blocks the Editor, or an open scene has unsaved changes |
| 5 | A filter selected no test in any selected mode |

Headless, as CI runs them, while no Editor has the project open:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Run-UnityTests.ps1
```

The script runs the Editor version that `ProjectVersion.txt` pins. An explicit
`-UnityEditorPath` or `UNITY_EDITOR_PATH` runs that Editor. The Unity CLI runs
the tests only when `-UnityCliPath` or `UNITY_CLI_PATH` is set, or when neither
path is set and the CLI exists at `%LOCALAPPDATA%\Unity\bin\unity.exe`;
otherwise the script starts the Editor from the default Unity Hub path. Unity
runs without a graphics device there, so the tests of the `Graphics` category,
which draw, run only in the Editor. The script also leaves out the `LiveStack`
category, which needs the local stack and runs through
[Run The Live Stack Test](#run-the-live-stack-test), and the `ClientCrowd`
category of [Measure The Client With A Crowd](#measure-the-client-with-a-crowd);
the CI Unity gate and `tools/Test-Changes.ps1` run this script, so they leave
them out too. Those tests are also explicit, so `tools/Run-UnityEditorTests.ps1`
needs both a name in `-Filter` and `-IncludeExplicit` to run them.
`-Platform PlayMode` runs one suite, `-TestCategory` replaces the default
category filter `!Graphics;!LiveStack;!ClientCrowd`, and `-Preflight` only checks that Unity is installed and
the project is free. Unity opens a project only once, so the script stops before
it starts Unity while an Editor or another Unity process has the project open.

Expected result: fresh EditMode and PlayMode result files and Unity logs below
`TestResults/Unity`, and both suites reported as passed. As in the backend
gate, a skipped or inconclusive test, or a suite without tests, fails the run.
`Window > General > Test Runner` in the Editor runs the same suites by hand.
An interrupted run ends the Unity process it started and removes the
`InitTestScene` that Unity's PlayMode runner made in `Assets` and deletes only
at the end of a run. After every run the script puts back the Unity-owned
tracked files that Unity rewrote, as [Build The Client](#build-the-client)
describes, and names them.

The `Player` category runs in a built player as well: the pinned goldens of
the shared movement simulation and the realtime protocol, which must give the
same results under IL2CPP as on Mono and .NET. `-Platform StandaloneWindows64`
builds a Windows IL2CPP test player, starts it in a window, and runs the
`Player` category in it:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Run-UnityTests.ps1 -Platform StandaloneWindows64
```

`-PlayerBuild Release`, the default, makes the test player compile like a
release build, with the committed settings; `-PlayerBuild Development` makes
it compile like a development build, whose C++ builds in minutes. In both, the
script passes `-clientTestPlayerBuild` to Unity, and `ClientTestPlayerBuild` in
the EditMode test assembly applies the settings of
[Build Kinds](#build-kinds) to the test player and compiles its C# with the
`Release` code variant of a shipped build instead of the test runner's checked
variant. `-TestCategory` runs another category in the player, as
[Run The Live Stack Test](#run-the-live-stack-test) and
[Measure The Client With A Crowd](#measure-the-client-with-a-crowd) do.

The Unity CLI cannot run a player test, so this run always starts the Editor
of `-UnityEditorPath`, `UNITY_EDITOR_PATH`, or the Unity Hub's default path.
Expected result: `StandaloneWindows64-results.xml` below `TestResults/Unity`
with every test of the category passed, each with a `[PLAYER] IL2CPP` line of
the value it computed, and `Unity StandaloneWindows64 tests passed`. The test
player's build is an IL2CPP build with the C++ configuration of a release
build, measured on the machine of [Build Kinds](#build-kinds) at 21 minutes the
first time and 17 minutes after a small change of the client, most of it in
the C++ link; one that compiles like a development build took 3 minutes. The
test player differs from a shipped build in what the Unity Test Framework needs:
it is a development build with the test assemblies, because it reports its
results through the player connection of a development build. The Editor's
PlayMode suite runs the same category on Mono.

### Run A Load Scenario

Use the [MMO benchmark](BENCHMARK.md) for a suite, scored tasks, resumable
runs and historical comparisons.

`tools/Test-Load.ps1 -Scenario <name>` starts a disposable stack, runs one load
scenario against it, judges it against the quality boundary, and stops what it
started. It needs Docker for the full-stack scenarios and refuses to run while
another process uses its ports, so it can run beside the normal local stack.
The scenarios, the run folder, and the verdict are described in
[Run A Scenario](STACK_STRESS_TESTING.md#run-a-scenario).

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario smoke
```

Expected result: a table in which every rule passes, `Load scenario smoke
passed`, and exit code 0, in about one and a half minutes.

### Measure Replication

`tools/Measure-Replication.ps1` measures the worker's replication path, interest
and snapshots, without a stack: it runs the
[Replication Benchmark](STACK_STRESS_TESTING.md#replication-benchmark) in
Release, prints one table, writes `artifacts/replication/<timestamp>/result.json`,
and prints the difference to `tools/load/baselines/replication.json`. Run it
before and after a change of interest, snapshot encoding, or the byte budgets.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Measure-Replication.ps1
```

Expected result: one block per layout, `spread-500`, `crowd-250`, `crowd-500`
and `crowd-1000`, the fingerprint of the deterministic numbers, the line that they
equal those of every earlier run of the same source state, the difference to
the baseline, and exit code 0. Exit code 1 means that a
run of the same commit and changes had other byte or record numbers.
`-UpdateBaseline` records the run as the baseline.

### Run The Live Stack Test

Every other client test drives the network layer through a fake transport or a
scripted GameService. The live stack test, `LiveStackPlayModeTests` in the
PlayMode assembly, plays one character through the real client code against the
real local stack instead: `ApiClient` registers a fresh account, creates a
character, lists the shards, and asks for the join tickets, and
`RealtimeSimulationClient` joins the default worker over UDP through
`LiteNetLibRealtimeTransport`. It walks the character, leaves, reconnects at once
to the body, drops the line without a leave and reconnects again, drops it once
more and lets the client's own reconnect restore it, leaves and
waits until the body is gone, joins as a new entity at the saved place and
vitals, and leaves again; [Live Stack Test](../tests/README.md#live-stack-test)
lists what each step asserts. Run it after a change to the client's network
layer, the realtime protocol, joins and leaves, lingering bodies, or the saved
place and vitals, and before a playtest. It does not replace the manual checks
in [Manual Testing](MANUAL_TESTING.md), which judge what a person sees.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-LiveStack.ps1
```

The script needs Docker, the `.env` file, the Unity Editor of the
[requirements](#requirements), and a free project: it refuses to run while an
Editor has `src/Client` open, or while a service or worker already uses port
5000, port 5020 or UDP port 27015, so it never meets a stack it did not start. It starts
PostgreSQL and Redis with `docker compose up -d --wait` when they do not run,
builds DirectoryService, GameService and SimulationWorker, starts them in the Development
environment as background processes, each in its own hidden console, waits until
both services answer `/health/ready` and the worker listens and has registered
`local-shard-1`, and runs only the `LiveStack` category headless through
`tools/Run-UnityTests.ps1`. The test checks that every join ticket names the
worker runtime that the script started. When the test ends, passed or failed,
and when the script is interrupted with `Ctrl+C`, the script stops the worker,
GameService and DirectoryService with `Ctrl+C`, so the worker saves its characters and marks itself
offline, ends a service that does not stop within 30 seconds, and stops the
containers that it started; containers that ran before keep running.

Expected result: the lines of the steps `a.` to `h.` with what each observed,
such as the entity ids, the places, `IsReconnect`, and `BodySeconds 20`, the
lines of the network part, then `Live stack test under the network profile
none passed`, exit code 0, and the stack as it was before. A run takes about
two and a half minutes: up to one minute to start the containers, build, and
start the services, and about 100 seconds of Unity, of which the scenario takes
30 seconds, most of them the 20 seconds that the body stays, and the network
part about 50.

| Exit code | Meaning |
| --- | --- |
| 0 | The scenario passed |
| 1 | The test failed; the step lines and the Unity log say where |
| 2 | The stack or Unity could not run the test, for example without Docker, with an open Editor, or with a port in use |

The run also plays the network part, `LiveStackNetworkPlayModeTests`, which
[Live Stack Test](../tests/README.md#live-stack-test) describes, on loopback.
`-Network <profile>` runs the network part alone on a bad network: the script
also builds and starts the network impairment proxy with the profile of
`tools/load/network-profiles`, as [Run On A Bad Network](#run-on-a-bad-network)
describes, on UDP 27115 in front of the worker, which advertises that port, and
stops it last:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-LiveStack.ps1 -Network poor -Leaves 20
```

| Parameter | Meaning |
| --- | --- |
| `-Network <profile>` | The profile between the client and the worker, `none` by default |
| `-Leaves <count>` | How many times the network part leaves and comes back, 3 by default. A leave and a join take one to three seconds, so 100 give a rate of failed leaves in a few minutes |
| `-Platform <Editor\|Player>` | Where the client runs: the headless Editor's Play Mode, the default, or an IL2CPP test player, as [The Live Stack Test In A Player](#the-live-stack-test-in-a-player) describes |
| `-PlayerBuild <Development\|Release>` | With `-Platform Player`: how the test player compiles, like a development build, the default, or like a release build |

The walk lasts 30 seconds, and under a profile with outages until 15 seconds
after the first outage ended, so the measurements see the correction after it.
The log folder keeps the proxy's `network-proxy.json`, the network part's
`live-network-<profile>.json`, and the path of its measurement file, and the
script prints the `[LIVE]` lines of the network part with the proxy's counts.
What the profiles measured is in
[The Client On A Bad Network](#the-client-on-a-bad-network).

#### The Live Stack Test In A Player

`-Platform Player` runs the same tests in a Windows IL2CPP test player instead
of the headless Editor, through `tools/Run-UnityTests.ps1 -Platform
StandaloneWindows64`, with or without `-Network`. It is the proof that the
client works under IL2CPP and managed code stripping in real use: JSON through
`JsonUtility`, the UDP sockets of LiteNetLib, Addressables with a World scene,
and the generated protocol code. The player opens a window while it runs, and
the script reads the `[LIVE]` lines from the player's own log, which it keeps
as `player.log` in the log folder.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-LiveStack.ps1 -Platform Player
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-LiveStack.ps1 -Platform Player -Network normal
```

The test player compiles like a development build by default, whose C++ builds
in about 3 minutes: both kinds strip the same code and run the same C#, so the
proof holds for both, and `-PlayerBuild Release` builds it like a release build
when the C++ of a release build is in question. Expected result: as on the
Editor, with the step lines and the network part's lines, and `Unity
StandaloneWindows64 tests passed`. Measured on 2026-11-14 on the machine of
[Build Kinds](#build-kinds), no `link.xml` entry was needed:

| Run | Result | Time |
| --- | --- | --- |
| `-Platform Player`, development build | Both tests passed: the steps `a.` to `h.`, and the network part on loopback with 0 corrections above 0 m, 3 clean leaves, no exception or error | 7.5 min, of it 6.5 min of Unity with the test player's build |
| `-Platform Player -Network normal`, development build | The network part passed: round trip p50 / p95 81 / 96 ms, 0.94 % owner snapshots lost, no correction above 0 m, the other player starved 1.43 % of its seconds, 3 clean leaves, no exception or error | 6 min |
| `-Platform Player -PlayerBuild Release`, after a release-like test player was built once | Both tests passed, as with the development build | 4 min |

Each run keeps its logs in a new folder below
`%TEMP%\shooter-mmo-live-stack`, which the script prints: the build output, the
output of both services, the Compose output, and the Unity log and result file.
Each run also leaves accounts with one character each in the local database:
`live_<hex>` of the scenario, and `net_<hex>` and `walker_<hex>` of the network
part. A script that is killed, instead of interrupted with `Ctrl+C`,
cannot clean up: stop the two processes whose ids it printed, and run
`docker compose stop` if it had started the containers.

### Measure The Client With A Crowd

These commands use the development stack and database and compare client
kinds, populations and memory cycles in detail. The weighted
[client tasks](BENCHMARK.md#client-tasks) measure the same player against a
disposable stack and give a score.

For the [client route](BENCHMARK.md#client-route), close this project's
Editor and free TCP 5000 and 5020 and UDP 27015. Use `-Route -Platform Editor`
for rendered Play Mode or `-Route -PlayerBuild StandaloneRelease`
for the separate local release. Pick a single population with `-Bots 100`.
The route uses Development World 2 on `local-shard-1` with four added
wolves. The bots idle more often and stay within 40 meters of where they
joined, so the player sees all of them on the whole route.
It registers a fresh local test account and character on each attempt and
uses the Development item command to grant one sword before joining. The
development database retains this data. No service schema changes apply.

`-CheckRoute` selects the same route as a single functional check, by default
with twelve bots and ten seconds standing. It reports background disturbance
without waiting for a quiet host, writes diagnostic evidence and produces
no comparison table. On both route platforms the load monitor checks
Standing and the rest of the route separately. `-MemoryCycles` is available
on either platform. To retry an interrupted standalone check, add
`-ReusePlayer` to `-CheckRoute -PlayerBuild StandaloneRelease`. This runs
the last local benchmark build, even if the source has changed. Check its
printed commit. Omit the switch to rebuild.
The [manual check](MANUAL_TESTING.md#client-benchmark-route) lists commands.
The normal arena runs below keep their separate settings and baselines.

`tools/Measure-ClientCrowd.ps1` measures how the client copes with a crowd of
dressed players and of Mobs, the baseline of
[Crowd Performance](UNITY_CLIENT_ARCHITECTURE.md#crowd-performance). It starts
PostgreSQL and Redis when they do not run, DirectoryService, GameService with the
development bot endpoint, and the stress arena worker, `local-shard-2` with Development World 1
on UDP 27016, where every player stays inside one interest radius. Bot admission
leaves eight of the worker's connections free for players. The
services and the bots run from Release builds, so they take as little of the
machine as they can. Each measurement runs the PlayMode test
`LiveStackCrowdPlayModeTests`, category `ClientCrowd`, in an IL2CPP test player
that compiles like a release build: it enters the arena as a player does and
records the
[client measurements](UNITY_CLIENT_ARCHITECTURE.md#client-measurements) with
the default camera at the spawn. The script makes four kinds of measurement, in
this order; [Crowd Performance](UNITY_CLIENT_ARCHITECTURE.md#crowd-performance)
says what each reports:

| Kind | What the script and the test do |
| --- | --- |
| `Standing` | For each size of `-Bots`, that many [ActiveSimulationBots](ACTIVE_SIMULATION_BOTS.md) that stay online. Once all have joined, the test waits until the client shows a body for every bot and records 60 seconds |
| `Arrival` | In the same runs, the test records the frames from standing in the arena until the whole crowd is shown, from the first frame that began after the World showed; the entry before it, from the start of the frame in which the World scene became active until the World showed, it reports on its own, and it prints every frame of an arrival that took longer than 33.3 ms with what the profiler markers of its suspects took in it. After the standing recording it asks the script to stop the bots, waits until their bodies are gone, lets the client settle for 5 seconds, and reads the memory, then asks for the same number of bots again and records their arrival, from the first bot it knows until all are shown, and the memory a third time |
| `Churn` | `-ChurnBots` bot slots, 200 by default, that log in and out at about three players a second while the test records 60 seconds |
| `Mobs` | For each size of `-Mobs`, 100 and 200 by default, a worker on a World variant with that many walking Wary Frostwolves and no bots. The test records their arrival and 60 seconds with all of them shown |

The standalone release accepts `-MemoryCycles` with `-Only Standing`. It
records the timed frames first. It then samples memory with the full
crowd and, for each cycle, ten seconds after all bots disappeared and
five seconds after the full crowd was visible again. The longer wait
allows for the mesh grace period and delayed graphics buffer release.
Each sample checks both the known and the visible population. The last
process sample at or before that time, at most five seconds old, supplies
private memory. A missing sample prints a dash. Each cycle adds its number before the request name so
replies cannot carry over between cycles.

The test asks for the departure and the return through files in the run's
folder, `crowd-<label>-depart.request` and `crowd-<label>-return.request`,
which the script answers with a `.done` file of the same name once it has
stopped or started the bots; it runs the Unity test in a runspace of its own
process, so it can answer while the test runs. The Mob variant comes from
`tools/load/client-crowd-mobs.json` through `StackStressGenerator world-variant`,
as [World Variant](STACK_STRESS_TESTING.md#world-variant) describes, written
into the run's folder; the script refuses a variant that changes the collision
revision, which the client would refuse at the join. After each crowd size the
script stops the bots and waits until their bodies are gone.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Measure-ClientCrowd.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Measure-ClientCrowd.ps1 -Only Standing -PlayerBuild StandaloneRelease
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Measure-ClientCrowd.ps1 -Only Mobs -Mobs 100
```

For release timings use the second command. It builds once with
`Build-Client.ps1 -Environment local -CrowdBenchmark` and starts that same
Windows executable afresh for each tier. This is a separate local benchmark
in `Builds/local-release-crowd` with the release settings and a driver for
the client's frame recorder. It runs with development mode off and without
test assemblies. Keep this build out of distributions. A normal release
excludes the driver. The script requires a successful exit,
the marker written after the checks, a complete crowd and
`developmentBuild: false` in the IL2CPP result. The ordinary Unity test
players keep development mode on for their connection to the Editor even
when compiled with release settings.

| Parameter | Meaning |
| --- | --- |
| `-Only <kinds>` | The kinds of measurement, `Standing`, `Arrival`, `Churn`, and `Mobs`, every kind by default. `Standing` alone leaves out the departure and the return, `Arrival` alone the standing recording |
| `-Bots <sizes>` | The crowd sizes of `Standing` and `Arrival`, `250,500,1000` by default, maximum 1,000 |
| `-ProjectPath <path>` | Unity project for the player build, normally `src/Client`. A separate checkout with the same client changes allows a build while the main Editor stays open |
| `-ChurnBots <n>` | The bot slots of `Churn`, 200 by default for the separate turnover test, maximum 1,000 |
| `-Mobs <sizes>` | The Mob counts of `Mobs`, `100,200` by default |
| `-Seconds <n>` | How long each standing, churn, and Mob recording lasts, 60 by default |
| `-MemoryCycles <count>` | Departure and return cycles for a standalone recording or route, 0 to 5 (default 0) |
| `-PlayerBuild <Release\|Development\|StandaloneRelease>` | The compilation settings of the Unity test player (Release by default), or a standalone release benchmark for `-Only Standing` |
| `-Attempts <n>` | How many attempts each measurement gets when one does not count, 3 by default |
| `-QuietTimeoutMinutes <n>` | How long a measurement waits for other programs to leave the machine alone, 30 by default |
| `-DisturbedProcessors <n>`, `-DisturbedGpuPercent <n>` | What other programs may use on average, 2.5 processors and 10 % of the 3D engine by default |
| `-LoadSampleGapSeconds <n>` | The longest time within a recording that may pass without a sample of what other programs use, 10 by default |
| `-Platform <Player\|Editor>` | `Editor` measures nothing itself; it keeps the stack and the bots of the first size up for `-HoldMinutes` |

Several sizes or kinds are separated by commas, such as `-Bots 100,200`, also
through `powershell -File`. Every run of the test builds the test player again:
a release-like player takes about 20 minutes after a change of the client and
about 4 minutes without one, as [Build Kinds](#build-kinds) and
[The Live Stack Test In A Player](#the-live-stack-test-in-a-player) measured.
The default run makes six runs of the test, and one kind with one size, such
as `-Only Churn` or `-Only Mobs -Mobs 100`, makes one.

The player opens a 1920 by 1080 window on the desktop for a few minutes per
run, because frame times without a window say nothing about rendering; leave
the machine alone while it runs. Every program that is not part of the
measurement counts against it: another Unity Editor, such as the CI runner's,
a build, a browser, or a game. Before each measurement the script waits up to
`-QuietTimeoutMinutes`, 30 by default, until those programs have used at most
two and a half processors, the background of an ordinary desktop, and 10 % of
the graphics card's 3D engine for thirty seconds. It samples them every few
seconds while the test runs and repeats a measurement during any of whose
recordings they used more: the arrival, the standing, churn, or Mob recording,
and the return. An attempt counts only with proof: one whose test failed, for
example because the client lost its connection, showed fewer bots or Mobs
while it recorded, or saw no bot come and go in the churn, does not count
although it wrote a result, and neither does one after which the bots or the
worker no longer run or not every bot of a crowd is joined, or one whose
samples leave more than `-LoadSampleGapSeconds` of a recording uncovered,
because nothing then shows that it was undisturbed. A sample measures the
time since the sample before it, so a recording counts the samples whose own
interval overlaps it: those taken within it and the first one after its end,
which measures its last seconds, and no later one. A sample that could not
be completed, such as one without the graphics card's use, measured nothing,
so its interval is uncovered, and a recording whose larger part is uncovered
does not count either, however short it is. Part of the
measurement are only the processes that the script started itself, directly
or through another one (the services, the bots, the Unity Editor that builds
the test player, and the player), the project's own Unity Editor, Docker, and
the desktop compositor. Another .NET program or PowerShell script, such as a
load run, counts against the measurement like every other program. The bots
get a secret that the script makes for the run; it neither reads nor changes
`.env`.

Expected result: one line per recording of each attempt with what other
processes used, one table per kind of measurement, `Client crowd measured`, and
exit code 0. The tables are those of
[Crowd Performance](UNITY_CLIENT_ARCHITECTURE.md#crowd-performance): the
standing table with the time until the crowd was shown, the frame times, the
snapshot rate, starvation, and memory per size; the arrivals, the first and the
return, per size; the memory with the crowd, once it left, and with it back;
the churn; and the Mobs. Each run keeps its logs, the test results, the
per-second load samples, the Mob variants, and `crowd-summary.md` in a new
folder below `%TEMP%\shooter-mmo-client-crowd`.

The headless Editor draws nothing, so its frame times say nothing; the Editor's
numbers need an open Editor. `-Platform Editor -Bots <n>` starts the stack and
`n` bots and keeps them up; then run `LiveStackCrowdPlayModeTests` from
`Window > General > Test Runner` in the open Editor, where it measures the
arrival and the standing crowd it finds, prints `[CROWD]` lines to the
Console, and writes its result file below the Editor's temporary cache path.
The departure and the return, the churn, and the Mobs need the script's
answers or its variant, so they run in the test player only.

## Upgrade The Unity Editor

`src/Client/ProjectSettings/ProjectVersion.txt` pins one Editor version for the
project, the CI runner, and the documentation. Upgrade it in a focused branch:

1. Install the new Editor with Unity Hub in the default path on every machine
   that opens the project, including the CI runner machine.
2. In a worktree of the branch, let the new Editor upgrade the project once in
   batch mode, so no dialog stops it. Replace the version and the paths:

   ```powershell
   & "C:\Program Files\Unity\Hub\Editor\<version>\Editor\Unity.exe" -batchmode -projectPath "<worktree>\src\Client" -quit -logFile "<scratch>\upgrade.log"
   ```

   Unity rewrites `ProjectVersion.txt`, `manifest.json`, `packages-lock.json`,
   and the import settings and assets whose serialized format changed. Commit
   these files as Unity wrote them.
3. Read the log for `error CS`, `warning`, and import errors such as
   `Rig Error`. Project code compiles with warnings as errors, as
   [Assemblies](UNITY_CLIENT_ARCHITECTURE.md#assemblies) describes, so an API
   that the new version deprecates fails as `error CS0618`; fix every one in the
   same branch. Never print the head of a Unity log: its command line holds the
   Hub access token.
4. Open the worktree with `unity open <worktree>\src\Client` and run both suites
   with `tools/Run-UnityEditorTests.ps1`.
5. Replace the old version everywhere it is written. `git grep -n
   "<old version>"` lists `README.md`, this document,
   `docs/UNITY_CLIENT_ARCHITECTURE.md`, and the runner label in
   `.github/workflows/ci.yml` and `.github/workflows/unity-player.yml`. Add the
   new label to the runner as
   [Operate The Runner](#operate-the-runner) describes.
6. After the merge, close the old Editor before pulling `development` into a
   checkout, because an old Editor that sees the new packages fails to compile
   them. Then open `src/Client` in the new Editor, which imports the `Library`
   folder again once.

Expected result: the Unity quality gate passes on the new label, and every
checkout opens in the new Editor without compile errors or warnings.

## Unity CI Runner

The `Unity quality gate` job in `.github/workflows/ci.yml` runs both Unity
suites through `tools/Run-UnityTests.ps1` on a self-hosted Windows runner.
GitHub-hosted runners cannot activate a Unity Personal license, so the runner
runs on the development machine under the developer's own Windows account. It
reuses the Unity installation, the Unity CLI sign-in, and the Personal license
that a local headless run uses, so the Unity gate runs only while that account
is signed in. A locked screen is fine. A queued job waits until the runner is
online, and GitHub cancels it after 24 hours.

The scheduled task `GitHub Actions Unity runner`, registered by
`tools/ci/Register-UnityRunnerTask.ps1`, keeps the runner running:

- It starts `C:\actions-runner\run.cmd` at sign-in, after the machine wakes
  from sleep, and every five minutes when the runner is not running. A runner
  that exits for any reason, such as a crash, a killed process, or a network
  failure that ends the listener, comes back on its own within a few minutes.
- Only one runner runs at a time. It has no window that could be closed by
  mistake or paused by a click, and it runs at normal priority instead of the
  Task Scheduler default below normal.
- The Task Scheduler service starts it, so it belongs to no terminal or app. A
  runner started from a terminal of an app, for example a Claude Code session,
  stops when that app closes or updates, and the Unity gate then waits. Never
  start `run.cmd` by hand; use the task.

The job follows the [CI rules](../tests/README.md#continuous-integration).
Start a manual run from `Actions > CI > Run workflow`. Pull requests from forks skip it.
While the repository variable `UNITY_CI_ENABLED` is not `true`, the job shows
as skipped. If Unity is not installed in the default Unity Hub path, the
repository variable `UNITY_EDITOR_PATH` can name the full path to `Unity.exe`.

The workflow `.github/workflows/unity-player.yml` uses the same runner once a
week and on a manual run from `Actions > Unity player > Run workflow`, never
for a pull request. Its job `Unity player build and checks` builds the `local`
development player with `tools/Build-Client.ps1 -Environment local
-Development -StartCheck` and runs the player golden checks with
`tools/Run-UnityTests.ps1 -Platform StandaloneWindows64`, as
[Build The Client](#build-the-client) and
[Run The Unity Tests](#run-the-unity-tests) describe, and uploads the build
summary, the start check's log, and the test results as
`unity-player-results`. Both players open a window on the runner's desktop for
a moment. The runner's job-started hook accepts no scheduled run, so the
weekly schedule, Mondays at 03:17 UTC, starts a GitHub-hosted job that starts a
manual run of the workflow on `development`; the schedule works from the
workflow file of the repository's default branch. The guards are those of the
Unity quality gate: the variable `UNITY_CI_ENABLED` and the hook. A fresh
checkout imports the project and builds IL2CPP without any cache, so the job
may take most of its 150 minutes.

The runner checks the repository out into its own work folder,
`C:\actions-runner\_work\shooter-mmo\shooter-mmo`. That is a separate Unity
project with its own `Library`, so a job can run while an Editor has the main
checkout or a worktree open. Every job starts from a clean checkout and imports
the project again; both suites together take about four minutes.

Security rules, because the repository is public:

- The runner's job-started hook, `tools/ci/Assert-TrustedRunnerJob.ps1`, fails
  every job before its first step unless it is a push, a manual run, or a pull
  request from a branch of `DrottPoker/shooter-mmo`. A condition in the
  workflow cannot protect the runner on its own, because a pull request from a
  fork runs its own copy of the workflow file. Never widen the hook to other
  events such as `pull_request_target`.
- `Settings > Actions > General` requires approval for all external
  contributors, so no workflow of a fork pull request runs before a maintainer
  approves it. Read the workflow changes of such a pull request before
  approving it.
- Jobs run with the rights of the Windows account that runs the runner. Only
  code from branches of this repository reaches it.
- Keep automatic runner updates on. GitHub stops sending jobs to a runner that
  falls more than 30 days behind the latest runner release.

The ruleset `development CI gate`, stored in
`.github/rulesets/development-ci-gate.json`, requires the jobs `Backend checks
and unit tests`, `Integration tests (items)`, `Integration tests (other)`,
`Observability configuration`, and `Unity quality gate` to pass before a commit
reaches `development`. A skipped job counts as passed. When a job name changes,
update the JSON file and the live ruleset together:

```powershell
$rulesetId = ((gh api repos/DrottPoker/shooter-mmo/rulesets | Out-String | ConvertFrom-Json) | Where-Object { $_.name -eq "development CI gate" }).id
gh api -X PUT "repos/DrottPoker/shooter-mmo/rulesets/$rulesetId" --input .github/rulesets/development-ci-gate.json
```

When a merge cannot wait for the runner, a repository admin can set the
ruleset to `Disabled` under `Settings > Rules > Rulesets` and back to `Active`
afterwards.

### Set Up The Runner

Requirements on the machine:

- Unity `6000.7.1f1` in the default Unity Hub path with the module Windows
  Build Support (IL2CPP), which the weekly player build needs, and the Unity
  CLI signed in: `unity preflight` reports `ok` for `auth`, `license`, and
  `terms`, and `unity license status` lists `Unity Personal` as `Assigned`.
- Git for Windows and the GitHub CLI, signed in with admin access to the
  repository.
- An execution policy that runs local scripts: `Get-ExecutionPolicy` reports
  `RemoteSigned` or `Unrestricted`, or
  `Set-ExecutionPolicy -Scope CurrentUser RemoteSigned` sets it. Check and set
  it in a normal PowerShell window from the Start menu: a shell that an MSIX
  app such as the Claude desktop app runs can see its own copy of the registry,
  so it may report `RemoteSigned` while the runner, which the Task Scheduler
  starts, still sees `Restricted` and fails its job-started hook with `running
  scripts is disabled on this system`. Windows PowerShell 5.1 is enough; the
  job does not need PowerShell 7.

Run these commands once from the repository root in a normal PowerShell window,
not as administrator. Replace the version with the latest release from
`https://github.com/actions/runner/releases`.

```powershell
# Download the runner and check it against the checksum in its release notes.
$version = "2.338.0"
$zip = "C:\actions-runner\actions-runner-win-x64-$version.zip"
New-Item -ItemType Directory -Force C:\actions-runner, C:\actions-runner-hooks | Out-Null
gh release download "v$version" --repo actions/runner --pattern "actions-runner-win-x64-$version.zip" --dir C:\actions-runner --clobber
$notes = gh release view "v$version" --repo actions/runner --json body --jq .body
$expected = [regex]::Match($notes, '<!-- BEGIN SHA win-x64 -->([0-9a-f]{64})<!-- END SHA win-x64 -->').Groups[1].Value
if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne $expected) { throw "The runner download does not match its checksum." }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::ExtractToDirectory($zip, "C:\actions-runner")
Remove-Item $zip

# Register the runner. The registration token is valid for one hour and is never printed.
$token = gh api -X POST repos/DrottPoker/shooter-mmo/actions/runners/registration-token --jq .token
& C:\actions-runner\config.cmd --unattended --replace --url https://github.com/DrottPoker/shooter-mmo --token $token --name "$env:COMPUTERNAME-unity" --labels unity-6000.7.1f1 --work _work
Remove-Variable token

# Install the job-started hook outside the runner folder.
Copy-Item tools\ci\Assert-TrustedRunnerJob.ps1 C:\actions-runner-hooks\ -Force
Set-Content C:\actions-runner\.env "ACTIONS_RUNNER_HOOK_JOB_STARTED=C:\actions-runner-hooks\Assert-TrustedRunnerJob.ps1" -Encoding Ascii

# Register the scheduled task that keeps the runner running, and start it.
& .\tools\ci\Register-UnityRunnerTask.ps1

# Enable the job, require approval for fork workflows, and require green CI for development.
gh variable set UNITY_CI_ENABLED --body true --repo DrottPoker/shooter-mmo
gh api -X PUT repos/DrottPoker/shooter-mmo/actions/permissions/fork-pr-contributor-approval -f approval_policy=all_external_contributors
gh api -X POST repos/DrottPoker/shooter-mmo/rulesets --input .github/rulesets/development-ci-gate.json
```

Verify the runner:

```powershell
Get-ScheduledTask -TaskName "GitHub Actions Unity runner"
gh api repos/DrottPoker/shooter-mmo/actions/runners --jq '.runners[] | {id, name, status, labels: [.labels[].name]}'
gh workflow run ci.yml --repo DrottPoker/shooter-mmo --ref development
```

Expected result:

- The task state is `Running`.
- The runner is listed with name `<COMPUTERNAME>-unity`, status `online`, and
  labels `self-hosted`, `Windows`, `X64`, and `unity-6000.7.1f1`.
- The manual CI run passes the `Unity quality gate` job. Its `Set up runner`
  step reports `This self-hosted runner accepted the workflow_dispatch job`,
  the job summary lists both suites as passed, and the run uploads the XML
  results and Unity logs as `unity-test-results`.

To check that the runner recovers on its own, stop its listener while no job
runs, as a crash would:

```powershell
Stop-Process -Name Runner.Listener -Force
```

Expected result: the task state changes to `Ready`. At the next five-minute
check it is `Running` again. Within a few more minutes the newest
`Runner_*.log` in `C:\actions-runner\_diag` contains `Listening for Jobs`, and
GitHub lists the runner as `online`. The whole recovery takes at most about ten
minutes.

### Operate The Runner

- Status: `Settings > Actions > Runners` on GitHub, or the `gh api` command
  above. On the machine,
  `Get-ScheduledTask -TaskName "GitHub Actions Unity runner"` reports
  `Running` while the runner runs, and `Get-ScheduledTaskInfo` on the same task
  shows the last start. Runner logs are in `C:\actions-runner\_diag`, one
  `Runner_*.log` per start.
- Start it now instead of waiting for the next check:
  `Start-ScheduledTask -TaskName "GitHub Actions Unity runner"`.
- Restart it, for example after a change to `C:\actions-runner\.env`, with
  `Stop-ScheduledTask` and then `Start-ScheduledTask` on the same task.
  Stopping cancels a running job. After a hard stop GitHub keeps the old
  session for a few minutes, so the new listener logs
  `A session for this runner already exists` and retries until it connects.
- Keep it stopped with `Disable-ScheduledTask` and then `Stop-ScheduledTask`
  on the task. `Enable-ScheduledTask` and `Start-ScheduledTask` undo that.
- After a change to `tools/ci/Register-UnityRunnerTask.ps1`, run it again. It
  updates the task and leaves a running runner alone; the change applies at the
  next start.
- A job that fails with Unity exit code `198`, `Access token is unavailable`,
  or `No valid Unity Editor license found` lost the Unity sign-in. Fix it as
  [Unity License Errors](#unity-license-errors) describes and rerun the job.
- After a change to `tools/ci/Assert-TrustedRunnerJob.ps1`, copy it to
  `C:\actions-runner-hooks` again. The runner runs that copy, not the
  repository file.
- After a Unity Editor upgrade, install the new Editor on the runner machine
  and change the label in the workflow in the upgrade pull request. Before
  that pull request runs CI, add the new label to the runner, so that it takes
  jobs for both versions while other branches still name the old one. After
  the merge, keep only the new label. The runner id is in the runner listing
  above, and the steps for the project itself are in
  [Upgrade The Unity Editor](#upgrade-the-unity-editor):

  ```powershell
  # Before the upgrade pull request runs CI: add the new label.
  gh api -X POST "repos/DrottPoker/shooter-mmo/actions/runners/<id>/labels" -f "labels[]=unity-<version>"
  # After the merge: keep only the new label.
  gh api -X PUT "repos/DrottPoker/shooter-mmo/actions/runners/<id>/labels" -f "labels[]=unity-<version>"
  ```

- To remove the runner, set `UNITY_CI_ENABLED` to `false`, stop and unregister
  the task, unregister the runner, and delete its folders:

  ```powershell
  gh variable set UNITY_CI_ENABLED --body false --repo DrottPoker/shooter-mmo
  Stop-ScheduledTask -TaskName "GitHub Actions Unity runner"
  Unregister-ScheduledTask -TaskName "GitHub Actions Unity runner" -Confirm:$false
  & C:\actions-runner\config.cmd remove --token (gh api -X POST repos/DrottPoker/shooter-mmo/actions/runners/remove-token --jq .token)
  ```

  Then delete `C:\actions-runner` and `C:\actions-runner-hooks`.

## Operations

### Migrate The Database

DirectoryService and GameService each have a database and a `migrate` command of their
own. The commands below are GameService's. DirectoryService has the same ones for its
database, without anything to seed.

Only the Development environment migrates a database when its service starts.
Everywhere else `Database:RunMigrationsOnStartup` is false: the `migrate`
command applies the pending migrations and seed changes before the new version
starts, and a start refuses a database that is not current, with a message that
names the command. The command reads the same configuration as a start, from
`.env`, the environment, and the `Config` files, and runs no web host. In a
checkout:

```powershell
dotnet run --project src/Server/GameService -- migrate --plan
dotnet run --project src/Server/GameService -- migrate
$LASTEXITCODE
```

Next to a build, the same is `Mmorpg.GameService migrate --plan` and
`Mmorpg.GameService migrate`. `--plan` may stand anywhere after `migrate`, written
exactly so, and configuration arguments may stand before it. Any other argument
that the configuration would silently ignore, such as `--Plan`, `--plan=true`,
`--dry-run`, or a bare word, makes the command print one line that names it and
the usage and exit with code 1 before it connects, so a plan never runs as a
migration.

Expected result: on a database that the last start or `migrate` brought up to
date, `migrate --plan` prints `Pending migrations: none`,
`Pending seed changes: none`, and
`The database is current; migrate would change nothing.`. On an empty database
it lists every migration and every seed change, such as the item and quest
catalog revisions it would mirror, and still changes nothing. `migrate` prints
the migrations it applied and the seed changes, ends with
`The database is current.`, and exits with code 0; a failure prints
`migrate failed:` with the reason and exits with code 1. A migration that waits
longer than `Database:MigrationLockTimeoutMilliseconds` for a lock that other
sessions hold fails this way without applying anything; run `migrate` again
when that traffic has passed. A migration that PostgreSQL ends because it and the
running game waited for each other fails this way too, and `migrate` may run
again at once. So does a migration whose SQL runs longer than
`Database:MigrationCommandTimeoutSeconds`, which names the setting to raise.
Waiting for another process that migrates never fails. A database that a newer
release migrated, which records migrations that this build does not contain, is
refused by `migrate` and `migrate --plan` with `migrate failed: The database is
newer than this build`, the unknown ids, and exit code 1, and nothing is applied
or seeded; start the newer release, or restore a backup from before it migrated,
as [Rolling Back A Release](GAME_SERVICE_MODULES.md#rolling-back-a-release)
describes. What the command does is in
[Running Migrations](GAME_SERVICE_MODULES.md#running-migrations).

### Audit The Economy

The `audit` command runs the
[economy audit](GAME_SERVICE_MODULES.md#economy-audit) once against the
configured database and prints its report. It reads the same configuration as
a start, runs no web host, and writes nothing, so it can run beside a live
GameService. GameService runs the same audit on a schedule outside the
Development environment; locally, run it by hand:

```powershell
dotnet run --project src/Server/GameService -- audit
$LASTEXITCODE
dotnet run --project src/Server/GameService -- audit --json
```

Next to a build, the same is `Mmorpg.GameService audit` and
`Mmorpg.GameService audit --json`. Configuration arguments follow the command,
such as `audit --Audit:ExampleLimit=20`, and `--json` may stand anywhere after
`audit`, written exactly so; an argument that the configuration would silently
ignore is refused like the ones of `migrate`. Beside a GameService that runs from the
same checkout, add `--no-build` before `--`, because a build cannot replace the
files that the running service holds.

Expected result: the report names the snapshot's database time and every check
with what it examined, its violations, and its time, and ends with
`The economy is consistent.`; `$LASTEXITCODE` is `0`. A check that found a
violation is marked `VIOLATED` with its description and up to
`Audit:ExampleLimit` examples by id, the report ends with
`Violations found by <n> checks: <ids>.`, and the exit code is `1`. When the
audit could not run, because the database cannot be reached, `migrate` would
still change it, a newer release migrated it, or a check hit
`Audit:StatementTimeoutSeconds`, the check is
marked `FAILED` or the report says why, `audit failed:` follows on the error
stream, and the exit code is `2`. `--json` prints the same report as one JSON
object with `outcome` (`clean`, `violations`, or `failed`), `exitCode`,
`snapshotAt`, `violations`, `error`, and `checks`, each with its `id`,
`description`, `ran`, `examined`, `violations`, `durationMilliseconds`,
`error`, and `examples`.

### Reset The Local Development Database

GameService refuses to start when a catalog change would invalidate live item
state, and the error names the affected definition, equipment slot, tier, or
character setting. On a local development database the alternative to an
explicit data migration is a reset. **This deletes the whole local PostgreSQL volume, with the
databases of all three services.** Back up any data you need first.

1. [Stop the services](#stop-the-services), including SocialService.
2. From the main checkout, run the following commands. Compose names the
   volume after the checkout folder. A worktree would target a different
   volume.

   ```powershell
   docker compose down -v
   ./tools/LocalStack.ps1
   ```

The stack recreates the databases and their logins, applies
migrations and seeds the current game content. Expect all managed processes
to report ready. Create a new account and character in the client.

### Rebind An Offline Shard To Another World

A shard can change its World only between worker runtimes, never while it
runs. Prepare all target World content before changing a shard:

- Add `content/worlds/<WorldId>/world.json` with the stable identity, client
  scene, bounds, and spawn. Item services such as Bank and Recovery Storage
  come from NPC capabilities in the actor spawns.
- Provide `content/worlds/<WorldId>/collision.json` and its compiled collision
  data below `src/Shared/WorldData/Generated/WorldCollision/<WorldId>`.
- Provide `content/worlds/<WorldId>/actor-spawns.json` with at least one spawn
  and its compiled
  `src/Shared/WorldData/Generated/Worlds/<WorldId>/world-actor-spawns.json`. The
  SimulationWorker loads the World's compiled spawns with the shared actor
  catalog, and both World
  compilers reject a World folder that lacks `world.json`,
  `actor-spawns.json`, or `collision.json`. Shared actor definitions stay below
  `content/actors`.
- Map the authored Unity scene's `WorldId` in
  `Assets/Content/Worlds/world-scene-catalog.json`, then run `MMORPG > Tools >
  Addressables > Apply Client Layout` so the scene becomes an Addressables
  World scene. Do not add it to Build Profiles.

Perform the rebind in this order:

1. Stop the shard's SimulationWorker cleanly with Ctrl+C and wait for its
   graceful offline registration to complete.
2. Confirm that players have left, and let all open durable corpses of that
   shard expire or close through their normal lifecycle. Do not rewrite
   World-local coordinates in PostgreSQL by hand.
3. Change only `SimulationWorker:WorldId` in
   `src/Server/SimulationWorker/Config/appsettings.json`, and verify that the
   selected World folder contains its manifest, collision, and compiled actor
   spawns.
4. Start SimulationWorker. Its first authenticated heartbeat proposes the
   configured World. GameService locks the shard, verifies that the World
   exists in the database, checks the offline rebind blockers, and persists the
   new binding with the worker assignment in one transaction.
5. If the worker stops after GameService returns `shard_world_rebind_blocked`,
   leave it stopped. The error lists active assignments, pending join tickets,
   active simulation sessions, and open corpses. Drain the reported state and
   start the worker again.
6. If GameService returns `simulation_world_not_found`, correct the World
   manifest or the configured `WorldId`, restart GameService so it reconciles
   the World manifests, and then start the worker again.
7. Join through CharacterSelect. Unity resolves the accepted `WorldId` through
   its client catalog before it requests a ticket, checks the exact World that
   placement returns, and loads the mapped scene only after the realtime join
   succeeds.

Expected result: no player can enter during the rebind, stale worker content
cannot claim the shard, and the next worker runtime and the Unity client use the
same World identity. Both development Worlds have complete manifest, scene,
collision, actor, and client catalog baselines, and both scenes are
Addressables World scenes; [Development Worlds](DEVELOPMENT_WORLDS.md)
describes them and the checks to repeat after changing one.

## Troubleshooting

### Errors Of The Local Services

| What it says | What it means, and what to do |
| --- | --- |
| `.env lacks <settings>` | The checkout's `.env` is older than the services. Run `./tools/LocalStack.ps1` once in the checkout that owns the file, usually the main one, and copy the file again to a worktree that has a copy |
| `The accounts are not in the directory's database yet.` | [The accounts](#the-databases-of-the-services) are still in the game's database. Run `./tools/LocalStack.ps1` once |
| `The game must be stopped for that, and this still runs: ...` | The move of the accounts needs a stopped game. Run `./tools/LocalStack.ps1 Stop`. A process on port 5000 that the stack does not know was started by hand or by another checkout: stop it there |
| `This game has not been imported: ...`, from GameService | The accounts are still in the game's database, which is one of your own, so `LocalStack.ps1` leaves it alone. Run [the import](GAME_SERVICE_MODULES.md#the-import-of-a-game) yourself |
| `The accounts of <game> were taken in by another directory's database`, `The game's database did not reach <migration>` | [The Import Of A Game](GAME_SERVICE_MODULES.md#the-import-of-a-game) says what to do in each case |
| A warning that the game has characters and `the directory's database has no account` | This is what a lost directory database looks like. Nobody can play these characters. Stop the stack and restore the directory's database from a backup, as [Restoring A Database](GAME_SERVICE_MODULES.md#restoring-a-database) describes |
| `PostgreSQL has <database> already, with another password than ConnectionStrings__<X> in .env` | The line in `.env` is a new one, and the login in the volume has the password of the earlier one. Nothing changes the password of an existing login. Put the earlier line back, for example from a copy of the file in another checkout |
| `Directory__Secret and ServiceAuthentication__ShardGroups__group-1 in .env must have the same value.` | It is one secret under two names. Give both lines the same value, and restart DirectoryService and GameService |
| `Social:GameServiceBaseUrl is no longer used.` | A setting is left over in `.env`, the environment or the command line. Remove `Social__GameServiceBaseUrl`, and set `Social__DirectoryServiceBaseUrl` only when DirectoryService is not at its default address |
| `The database in ConnectionStrings:<X> belongs to another service` | A line in `.env` names the database of another service. The service changed nothing there. Correct the line |
| The Shard list is empty or every Shard is offline, and GameService logs `was answered with 401 invalid_service_credentials` | DirectoryService does not know the group `group-1`, or not with this secret. Compare the two secrets above, and check that nothing else sets `ServiceAuthentication__ShardGroups__group-1` in the terminal of either service |
| `A call for Shard Group group-1 failed: ... service_contract_mismatch` | DirectoryService and GameService are builds of different commits. Start both again from one checkout |

### LiteNetLib Package Resolution

The former unsigned OpenUPM package could block startup with a
`Packages with Errors` dialog. Unity now reads the `LiteNetLib` folder
of the [upstream repository](https://github.com/RevenantX/LiteNetLib)
using a [Git dependency](https://docs.unity3d.com/6000.0/Documentation/Manual/upm-git.html).
If startup fails, check `git --version` in the environment that starts
Unity, GitHub access and the actual Package Manager diagnostic. Keep
package warnings enabled.

For an upgrade, review the source, changelog and license of the
`<version>-upm` tag. Check the version in its `LiteNetLib/package.json`.
Pin the full commit hash in the client manifest, update the matching
revision and version in `tools/Verify-DependencyPolicy.ps1`, and let Unity
regenerate the lock file. Follow [Dependency Updates](#dependency-updates)
for the corresponding NuGet changes. Run the policy check and the
[Play Mode startup check](MANUAL_TESTING.md#play-mode-checkpoints).

### Unity License Errors

A headless Unity run needs an active Unity Editor entitlement for the exact
installed Editor version. When `tools/Run-UnityTests.ps1` exits with code
`198`, or reports `Access token is unavailable` or `No valid Unity Editor
license found`, the license check failed before any test started, so it is not
a test failure. Restore the license:

1. Exit every Unity Editor process and quit Unity Hub from its notification-area
   icon.
2. Start Unity Hub, sign in, and confirm that a valid Personal or organization
   license is active under `Preferences > Licenses`. Where the Unity CLI is
   used, `unity auth login` signs it in again, `unity license status` lists
   `Unity Personal` as `Assigned`, and `unity preflight` reports `ok` for
   `auth` and `license`.
3. Open this project with the pinned Editor once and wait for package import
   and script compilation to finish without a licensing error.
4. Close the Editor, keep the signed-in Hub session, and run
   `tools/Run-UnityTests.ps1` again.

Expected result: the script writes fresh EditMode and PlayMode result files
below `TestResults/Unity` and reports both suites as passed.
