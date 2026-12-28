# Deployment

Use this runbook to operate the [production-like stack](#the-production-like-stack)
on one machine. [Local Development](LOCAL_DEVELOPMENT.md#run-the-production-like-stack)
has the start and stop commands. No real host is deployed.

- Before starting, check [settings](#settings-that-must-be-set),
  [ports](#ports-and-what-faces-the-internet) and [TLS](#tls).
- For a release, [check release impact](#release-impact), [back up PostgreSQL](#back-up-postgresql),
  [update the deployment](#update-a-deployment) and [run the smoke test](#the-smoke-test).
- During an incident, check [health](#health-checks),
  [monitoring signals](#what-to-watch) and [recovery](#after-a-crash).
- For planning, see [sizing](#sizing) and [remaining work](#not-there-yet).

## What A Deployment Consists Of

| Part | What it is | How many | Faces the internet |
| --- | --- | --- | --- |
| Proxy | Ends TLS, sends each request to the service that owns it, sets the forwarded headers. Caddy in the stack | One per public name | TCP 443 |
| DirectoryService | The HTTP API for accounts, logins, the character list, the Shard list and the join | Two or more, so that one can stop. They share a database and Redis, as [Service Features](SERVICE_FEATURES.md#several-processes-of-a-service) describes | Through the proxy only |
| GameService | The HTTP API of one Shard Group: characters in play, placement, items, content, and the routes of the workers | Two or more per group, which share the group's database | Through the proxy only |
| SocialService | Account social features over WSS | One, or [several](SOCIAL_SYSTEM_DESIGN.md#several-instances) that share its database, so that one can stop | Through the proxy only |
| SimulationWorker | The realtime simulation of one Shard over UDP | One per Shard | One UDP port |
| PostgreSQL | The durable authority. DirectoryService, SocialService and each Shard Group have a database and a role each | One server is enough | No |
| Redis | Session acceleration and distributed rate limits of DirectoryService; no game state | One | No |
| Migration jobs | `migrate` of DirectoryService and of GameService, which apply the migrations and seeds and end | Once per update | No |

```text
player ---HTTPS---> proxy ---HTTP---> DirectoryService (n) ---> directory database and Redis
                          |               ^ HTTP + group secret, both ways
                          |               v
                          +--HTTP---> GameService (n) ---> game database
player ---WSS-----> proxy ---WS-----> SocialService ---> social database
                                          +---HTTP + social key---> DirectoryService
player ---sealed UDP---> SimulationWorker ---HTTP + worker secret---> GameService
```

A player talks to the proxy for everything but the game itself, and to the worker's UDP port for
the game. The worker never talks to a player over HTTP and never reaches PostgreSQL: it
asks GameService for everything durable, as [Project Architecture](PROJECT_ARCHITECTURE.md)
describes.
GameService also audits its own database, at start and every hour, as
[The Economy Audit](#the-economy-audit) describes.

## The Images

Build the service targets of `deploy/Dockerfile` from the repository root.

```powershell
docker build -f deploy/Dockerfile --target directory-service -t shooter-mmo/directory-service:local .
docker build -f deploy/Dockerfile --target game-service -t shooter-mmo/game-service:local .
docker build -f deploy/Dockerfile --target social-service -t shooter-mmo/social-service:local .
docker build -f deploy/Dockerfile --target simulation-worker -t shooter-mmo/simulation-worker:local .
```

- The build stage restores all projects with `--locked-mode`, so the lock files decide every
  package, and publishes them in Release as framework-dependent applications. A layer holds only
  the project, lock, and props files for the restore, so it stays cached while only code changes.
- The runtime stages are the official chiseled .NET images of the version the projects target,
  `aspnet` for the three HTTP services and `runtime` for the worker. A chiseled image is Ubuntu without a
  shell, a package manager, or ICU, so globalization is invariant, and it runs as the user `app`,
  never as root. The services write nothing outside `/tmp`, so a read-only root file system works.
- DirectoryService, GameService and SimulationWorker carry their `Config` folders, and the last two the
  [content each service loads](LOCAL_DEVELOPMENT.md#content-the-services-load).
  SocialService reads its settings from the
  environment. The build removes Development settings and item packages so an
  image cannot run Development with its wide-open settings. The Unity client, the art, the
  tools, and the tests never enter the build context, as `.dockerignore` keeps them out.
- With no shell, a health check cannot be `curl`. Each service answers its own, as
  [Health Checks](#health-checks) describes.
- Every image tag is pinned to a version, and Dependabot watches the Dockerfile and the Compose
  files in `deploy` and proposes the newer patch of each tag. Update the .NET runtime image by
  changing all runtime stages and the SDK stage together to the newest patch.
- CI builds all four images for every pull request that changes more than documentation, without
  pushing them anywhere, with layer caching.

## The Production-Like Stack

`deploy/docker-compose.production-like.yml` runs the four service images with PostgreSQL, Redis, and a
Caddy proxy in the Production environment, under the Compose project `shooter-mmo-deploy`. It
shares no port, container, volume, or network with the development stack, the monitoring stack, or
the load stack, and it assumes no real host. The scripts in `tools` start, test, and stop it, as
[Local Development](LOCAL_DEVELOPMENT.md#run-the-production-like-stack) describes. The commands of
this document that start with `docker @compose` run in the repository root, after this line:

```powershell
$compose = "compose", "-p", "shooter-mmo-deploy", "-f", "deploy/docker-compose.production-like.yml", "--env-file", "deploy/stack.env"
```

A stack with [two Shard Groups](#two-shard-groups) needs its second file in every command too, or
Docker Compose takes that group for something that is not part of the stack:

```powershell
$compose += "-f", "deploy/docker-compose.second-group.yml"
```

So does a stack with [two SocialService instances](#two-socialservice-instances):

```powershell
$compose += "-f", "deploy/docker-compose.second-social.yml"
```

| Service | Image | Does | Health check |
| --- | --- | --- | --- |
| `postgres` | `postgres:16.16-alpine` | The databases `shooter_directory`, `shooter_mmo` and `shooter_social`, with their data in the volume `postgres_data` | `pg_isready` |
| `redis` | `redis:7.4.12-alpine` | Redis with a password and no persistence | `redis-cli ping` |
| `directory-init` | `postgres:16.16-alpine` | Provisions the login and the database of the directory if absent | none, it ends |
| `directory-migrate` | the DirectoryService image | `migrate`, once; DirectoryService starts only after it ended with exit code 0. The [operator commands](GAME_SERVICE_MODULES.md#the-directory-service) run in it too | none, it ends |
| `directory-service`, `directory-service-2` | `shooter-mmo/directory-service:local` | The directory on port 8080 inside the stack: two processes with the same settings, either of which can stop | `probe http` of `/health/ready` |
| `migrate` | the GameService image | `migrate`, once; GameService starts only after it ended with exit code 0 | none, it ends |
| `game-service`, `game-service-2` | `shooter-mmo/game-service:local` | The Shard Group `group-1` on port 8080 inside the stack: two processes with the same settings, either of which can stop | `probe http` of `/health/ready` |
| `social-init` | `postgres:16.16-alpine` | Provisions the login and the database of SocialService if absent | none, it ends |
| `social-service` | `shooter-mmo/social-service:local` | Migrates the social database and handles WebSocket connections | `probe http` of `/health/ready` |
| `simulation-worker` | `shooter-mmo/simulation-worker:local` | One worker for `local-shard-1`, UDP port 27015 inside | `probe file` of its health file |
| `proxy` | `caddy:2.11.9-alpine` | TLS on port 8443 inside, to DirectoryService, GameService and SocialService | Caddy's admin API on its loopback |

GameService waits for neither DirectoryService nor SocialService to start, because a group plays
on without them.

Caddy decides by the path, in this order:

| Path | Goes to |
| --- | --- |
| `/internal` and all below it | Nowhere: `404`. These are the calls between the services |
| `/groups/group-1/*` | GameService, without the prefix, which it does not know. What is left is refused too when it begins with `/internal` |
| `/groups/<groupId>/*` of each file in `deploy/caddy` that the stack mounts | GameService of that group, in the same way |
| `/social` | SocialService |
| Everything else | DirectoryService |

The two processes of a service share its requests, as
[Which Process A Call Goes To](SERVICE_FEATURES.md#which-process-a-call-goes-to)
asks of a proxy. `lb_policy client_ip_hash` keeps a client on one process, so
the rate limits that each process counts hold. A process that answers readiness
with anything but success leaves rotation within 3 seconds, and one that refuses
or drops a request gets none for 3 seconds. A request that found no connection
goes to the other process, and so does a `GET` that was cut off. A cut-off `POST`
is answered with a gateway error, because it may have been done.

A connection to `/social` goes to the ready SocialService with the fewest, and
stays there until it ends.

| Network | Holds | Reaches outside |
| --- | --- | --- |
| `edge` | The proxy and the processes of DirectoryService and GameService, with the fixed range `EDGE_SUBNET` | No |
| `social-edge` | The proxy and SocialService | No |
| `backend` | DirectoryService, GameService, SocialService, the setup jobs, the worker, PostgreSQL and Redis | No |
| `public` | The proxy and the worker, where their published ports live | Yes |

`Http:TrustedProxies` of DirectoryService and GameService is the `edge` range, which only the proxy
and these two join, so they trust `X-Forwarded-For` from exactly the proxy. Every
service restarts unless it was stopped, writes its logs through Docker's `json-file` driver with
rotation, and has a read-only root file system with a `tmpfs` for what it writes. The .NET
containers and the proxy also drop every capability and set `no-new-privileges`. The
`stop_grace_period` of each HTTP service is 45 seconds and that of the worker 60, longer than the
shutdown timeouts of their hosts, 30 and 40 seconds, as
[Orderly Shutdown](SERVICE_FEATURES.md#orderly-shutdown) requires. PostgreSQL allows 330
connections, enough for the four pools of 64, 24 for each of two SocialService instances and an
operator. It starts with the log and the memory that [Sizing](#sizing) names.

### Two Shard Groups

`tools/Start-DeployStack.ps1 -ShardGroups 2` gives the stack a second Shard Group, `group-2`, also
when it already runs with one. It writes `SHARD_GROUPS=2` and the [secrets](#the-secrets) of the
group to `deploy/stack.env`, and from then on every script includes
`deploy/docker-compose.second-group.yml`, so no later start or stop leaves the group out. A stack
starts with one group and needs nothing of this.

| Service | Image | Does | Health check |
| --- | --- | --- | --- |
| `group-2-init` | `postgres:16.16-alpine` | Provisions the login and the database `shooter_group_2` if absent | none, it ends |
| `migrate-group-2` | the GameService image | `migrate` of that database, once; it belongs to `group-2` from then on | none, it ends |
| `game-service-group-2` | `shooter-mmo/game-service:local` | The Shard Group `group-2` on port 8080 inside the stack | `probe http` of `/health/ready` |
| `simulation-worker-group-2` | `shooter-mmo/simulation-worker:local` | One worker for `group-2-shard-1`, UDP port 27015 inside | `probe file` of its health file |

The file also tells DirectoryService about the group, gives the proxy `deploy/caddy/group-2.caddy`,
which routes `/groups/group-2/*`, and raises the connections of PostgreSQL to 450. Everything else
of the group is as the first one has it, which `tools/Verify-Deployment.ps1` checks. The group has
one GameService process, because the smoke test takes the whole group away. An update of it is so a
short outage for its players; a real group runs two.

Going back to one group is not a switch, because characters live in the database of the second one.
`tools/Start-DeployStack.ps1 -ShardGroups 1` refuses and says so. [Remove A Shard
Group](#remove-a-shard-group) has the steps.

### Two SocialService Instances

`tools/Start-DeployStack.ps1 -SocialServices 2` gives the stack a second SocialService,
`social-service-2`, also when it already runs with one. It writes `SOCIAL_INSTANCES=2` to
`deploy/stack.env`, and from then on every script includes `deploy/docker-compose.second-social.yml`.
The file adds the service with the settings of the first one and names both to the proxy, in
`SOCIAL_SERVICES`. Both use the database `shooter_social`, and need no address of each other.

`-SocialServices 1` goes back to one. It stops the second instance in order, so its players
reconnect to the first, and nothing is lost. With `-NoBuild` only the proxy is recreated, which
breaks its open connections for a few seconds, and the players in the World notice nothing. Without
it the script also builds the images, and a service whose image or settings changed is recreated
too.

### The Secrets

The stack keeps these in `deploy/stack.env`:

| Secret | Is |
| --- | --- |
| `POSTGRES_PASSWORD` | The login of the game's database, `shooter_mmo`, which also provisions the others |
| `DIRECTORY_DB_PASSWORD` | The login of the directory's database, `shooter_directory` |
| `SOCIAL_DB_PASSWORD` | The login of the social database, `shooter_social` |
| `REDIS_PASSWORD` | Redis, which only DirectoryService uses |
| `SOCIAL_SERVICE_KEY` | What SocialService presents to DirectoryService |
| `GROUP_1_SECRET` | What DirectoryService and the Shard Group `group-1` present to each other |
| `WORKER_1_SECRET` | What the worker `deploy-worker-1` presents to GameService |

Only a stack with two Shard Groups has these, and needs them:

| Secret | Is |
| --- | --- |
| `GROUP_2_DB_PASSWORD` | The login of the database of `group-2`, `shooter_group_2` |
| `GROUP_2_SECRET` | What DirectoryService and the Shard Group `group-2` present to each other |
| `WORKER_2_SECRET` | What the worker `deploy-worker-2` presents to GameService of `group-2` |

No group holds the secret of the other one or of its worker.

`tools/New-DeploySecrets.ps1` makes the file with random hexadecimal values when it does not exist.
To a file that lacks `DIRECTORY_DB_PASSWORD`, `SOCIAL_DB_PASSWORD`, `SOCIAL_SERVICE_KEY` or
`GROUP_1_SECRET` it adds them and changes nothing else. `tools/Start-DeployStack.ps1` does the same
at its start, and adds those of the second Shard Group when the stack gets it. Git ignores the file, the Compose file requires each of
them and has no default for any, and no script prints a secret. The file is the only
place the stack's secrets live; a container sees them as environment variables, which anyone who
can run `docker inspect` on the host can read. A real deployment keeps its secrets in the secret
store of its platform instead.

### The Variables

These have defaults that are no secret and are set in the shell or in `deploy/stack.env`. A value in
the shell wins over the file, as Compose reads them, and the stack's scripts resolve them the same
way, so the port checks, the printed addresses, and the smoke test follow the file too:

| Variable | Default | Sets |
| --- | --- | --- |
| `STACK_BIND_ADDRESS` | `127.0.0.1` | The address that the published ports bind; `0.0.0.0` makes the stack reachable from other machines |
| `PROXY_HTTPS_PORT` | `8443` | The TCP port of the proxy on the host |
| `WORKER_UDP_PORT` | `28015` | The UDP port of the worker on the host, and the port it advertises |
| `WORKER_2_UDP_PORT` | `28017` | The same for the worker of the second Shard Group |
| `WORKER_ADVERTISED_HOST` | `127.0.0.1` | The address that GameService hands to players as the endpoint of a worker |
| `EDGE_SUBNET` | `10.213.77.0/28` | The range of the `edge` network and the trusted proxies; change it when it collides with another Docker network |
| `POSTGRES_MAX_WAL_SIZE` | `4GB` | How much log PostgreSQL writes before it must save all changed pages. Its disk needs this much room beside the data |
| `POSTGRES_SHARED_BUFFERS` | `2GB` | The memory in which PostgreSQL keeps pages. About a quarter of the memory of a machine that has less than 8 GB for it |

`SHARD_GROUPS` in `deploy/stack.env`, 1 when it is absent, says how many Shard Groups the stack has.
The scripts read it from the file only, never from the shell, because it says which containers and
databases exist. `SOCIAL_INSTANCES`, also 1 when it is absent, says the same of the SocialService
instances.

To play from another machine, set `STACK_BIND_ADDRESS=0.0.0.0` and `WORKER_ADVERTISED_HOST` to an
address of this machine that the player can reach, and trust the certificate authority there too.

### The Topology

The stack uses the checked-in topology: the Fleet `local-fleet`, the Node `local-node-1`, and the
Shard `local-shard-1`, which the worker binds to Development World 2. A Shard belongs to one group,
so `group-2` names its two Shards `group-2-shard-1` and `group-2-shard-2` over
`Simulation:Topology`. Its worker runs the first, on the same World, and the second is in no list
until a worker runs it. There is no production World
yet, so the stack runs the development one. A real deployment names its own Fleet, Node, Shards,
and Worlds as [Topology Bootstrap](SERVICE_FEATURES.md#topology-bootstrap) describes.

### Telemetry

`deploy/docker-compose.telemetry.yml` is an overlay that points DirectoryService, GameService and
the worker at the monitoring stack. A Compose profile selects services and cannot change the
settings of one, so the export is an overlay file, started by `tools/Start-DeployStack.ps1
-Telemetry` after the monitoring stack of [Monitoring](MONITORING.md#run-the-monitoring-stack) runs.
With two Shard Groups the script adds `deploy/docker-compose.second-group-telemetry.yml`, which does
the same for the second one. It sets `Telemetry__OtlpEndpoint` to the collector on the monitoring network and joins that network,
which is `shooter-mmo-observability_default` unless `OBSERVABILITY_NETWORK` names another. Each
container has a host name of its own, so the processes of a service report as separate instances.

## Settings That Must Be Set

Use `__` for `:` in environment variables. For example, `Http:TrustedProxies`
becomes `Http__TrustedProxies`. See [Configuration Ownership](PROJECT_ARCHITECTURE.md#configuration-ownership)
for precedence.

Every process of a service has the same values, which `tools/Verify-Deployment.ps1` checks, because a
call may land on any of them. The Compose file sets them for the stack. The values here are those of
`group-1`; the second group has its own id, secret, names and database in their place.
DirectoryService and GameService both need these:

| Setting | Value in the stack | Means |
| --- | --- | --- |
| `DOTNET_ENVIRONMENT` | `Production` | Selects the rules of a deployment; `Development` has local settings the services refuse elsewhere |
| `AllowedHosts` | `localhost` and the names of the service's containers | The host names that requests may name: the public name that the proxy passes on and the names that the other services and the health check use; never `*` |
| `Http:TrustedProxies` | the `edge` range | The proxies whose `X-Forwarded-For` counts, so rate limits see the player and not the proxy |

DirectoryService:

| Setting | Value in the stack | Means |
| --- | --- | --- |
| `ConnectionStrings:Directory` | Database and user `shooter_directory` on `postgres` | The directory's database; the password must be real |
| `ConnectionStrings:Redis` | `redis:6379,password=<secret>` | Redis; the password must be real |
| `Social:ServiceKey` | `SOCIAL_SERVICE_KEY` | The same secret in DirectoryService and SocialService |
| `Operator:ServiceKey` | not set | The key of the [operator routes](SERVICE_FEATURES.md#operators) in DirectoryService and every GameService. The stack leaves them off, because the control panel runs only locally |
| `ServiceAuthentication:ShardGroups:<groupId>` | `GROUP_1_SECRET` | One secret per Shard Group, the same as the group's `Directory:Secret` |
| `ShardGroups:<groupId>:ServiceAddresses` | `http://game-service:8080;http://game-service-2:8080` | Private route from the directory to every process of the group |
| `ShardGroups:<groupId>:PublicAddress` | `/groups/group-1` | Where players reach the group: a full `https` address, or a path below the address of the directory. `/` when both have the same address |

GameService:

| Setting | Value in the stack | Means |
| --- | --- | --- |
| `ConnectionStrings:Postgres` | Database and user `shooter_mmo` on `postgres` | The group's database; the password must be real |
| `Directory:ServiceAddresses` | `http://directory-service:8080;http://directory-service-2:8080` | Private route from the group to every DirectoryService process |
| `Directory:ShardGroupId` | not set, so `group-1` | Which Shard Group the process belongs to. Its [database belongs to that group](GAME_SERVICE_MODULES.md#the-group-of-a-database) from the first migration on |
| `Directory:Secret` | `GROUP_1_SECRET` | The same secret as in DirectoryService |
| `ServiceAuthentication:SimulationWorkers:<workerId>` | the worker's secret | One secret per worker; GameService refuses the shared `SIMULATION_WORKER_SERVICE_SECRET` outside Development |

`Audit:Enabled` needs no setting: it is on outside Development, so GameService audits the economy
at start and every hour, as [The Economy Audit](#the-economy-audit) describes.
`Database:RunMigrationsOnStartup` is false outside Development, so the migration jobs bring the
databases up to date before the services start, and a start refuses a database that is not current.
`Http:ShutdownDrainSeconds`, 10 by default, must be longer than the proxy's health check interval
times the failures it needs, so that nobody still sends requests to a process when it closes, and `Http:ShutdownTimeoutSeconds`, 30, must be shorter than the
runtime's stop grace period. In DirectoryService,
`RedisAcceleration:SessionRevocationMaxConcurrency`, a quarter of
`Database:MaximumPoolSize` by default and at most half of it, bounds the logins and logouts that
wait for Redis at once, as
[Redis Account-Session Acceleration](SERVICE_FEATURES.md#redis-account-session-acceleration)
describes. In GameService, `Simulation:WorkerHeartbeatTimeoutSeconds` and
`Simulation:SessionLeaseLifetimeSeconds`
must fit the workers' timing, as the paragraph after the worker table says.

The stack connects SocialService to DirectoryService and its own database using
the [social settings](SERVICE_FEATURES.md#social-api).

| Setting | Value in the stack | Purpose |
| --- | --- | --- |
| `Social:ServiceKey` | `SOCIAL_SERVICE_KEY` | Same secret as in DirectoryService |
| `Social:DirectoryServiceBaseUrl` | `http://directory-service:8080;http://directory-service-2:8080` | Private route from SocialService to every DirectoryService process |
| `ConnectionStrings:Social` | Database and user `shooter_social` on `postgres` | Dedicated login, provisioned by `social-init` with `SOCIAL_DB_PASSWORD` |

SimulationWorker uses the following settings.

| Setting | Value in the stack | Means |
| --- | --- | --- |
| `DOTNET_ENVIRONMENT` | `Production` | As above |
| `SimulationWorker:SimulationWorkerId` | `deploy-worker-1` | The worker's identity; the key of its secret in GameService |
| `SimulationWorker:FleetId`, `NodeId`, `ShardId`, `WorldId` | the checked-in defaults | The Shard it runs and the World that Shard is bound to |
| `SimulationWorker:GameServiceBaseUrl` | `http://game-service:8080;http://game-service-2:8080` | Where it calls GameService, every process separated by `;`; see [The Call Between Worker And GameService](#the-call-between-worker-and-gameservice) |
| `SimulationWorker:GameServiceSecret` | the worker's secret | The same value as GameService holds for this worker id; at least 32 characters and never a placeholder |
| `SimulationWorker:AdvertisedHost`, `AdvertisedUdpPort` | `127.0.0.1`, `28015` | The endpoint that placement hands to players, which must be reachable from the player's side, so never a wildcard address |
| `SimulationWorker:HealthFilePath` | `/tmp/worker-ready` | The file that its health check reads |
| `SimulationWorker:ShutdownTimeoutSeconds` | `40` | The host's shutdown timeout, which the whole orderly stop shares: at least 6 times `GameServiceTimeoutSeconds` plus 3 seconds, the worker refuses to start with less. The container's `stop_grace_period`, 60 seconds in the stack, must stay at least 5 seconds longer; `tools/Verify-Deployment.ps1` holds the Compose file to it |

The timing of the two sides must hold together, and the worker checks it against the first answer
of the registry, stopping before it plays anyone with one message that names the settings of both
sides when it does not: GameService's `Simulation:WorkerHeartbeatTimeoutSeconds`, 30, must exceed the
worker's `RegistryHeartbeatSeconds` plus `GameServiceTimeoutSeconds` plus one second, and
`Simulation:SessionLeaseLifetimeSeconds`, 150, must be at least the sum that
[GameService Outage](SERVICE_FEATURES.md#gameservice-outage) gives: the outage tolerance, 120, and
the call timeout, one poll of the outage monitor, and one heartbeat retry, 128 seconds with the defaults.
Raise a tolerance or a timeout on the worker only together with the lease.

The worker also refuses, outside Development, the shared secret variable, a secret that is a
placeholder or that the repository publishes, and plain HTTP to a public IP address, as
[Hosts, Secrets, And Passwords Outside Development](SERVICE_FEATURES.md#hosts-secrets-and-passwords-outside-development)
describes. The other settings of the services have defaults that need no change to start; the
tables in [Configuration Defaults](SERVICE_FEATURES.md#configuration-defaults) list them.

## Ports And What Faces The Internet

| Port | Protocol | Service | Faces the internet |
| --- | --- | --- | --- |
| 443, `8443` in the stack | TCP | The proxy | Yes: every HTTP client |
| One per worker, `28015` in the stack, and `28017` for the second Shard Group | UDP | The worker, `27015` inside its container | Yes: every player |
| 8080 | TCP | DirectoryService | Private on `edge` for the proxy and `backend` for GameService and SocialService |
| 8080 | TCP | GameService | Private on `edge` for the proxy and `backend` for workers and DirectoryService |
| 8080 | TCP | SocialService | Private on `social-edge` for the proxy and `backend` for internal traffic |
| 5432 | TCP | PostgreSQL | No |
| 6379 | TCP | Redis | No |
| 2019 | TCP | The proxy's admin API | No: the loopback of its container |

The stack publishes only the first two rows, on `127.0.0.1` unless `STACK_BIND_ADDRESS` says
otherwise, and none of them is a port of the
[development stack](LOCAL_DEVELOPMENT.md#backend-services),
the monitoring stack, or the load stack. A firewall in front of a real host allows exactly
those and nothing else inbound. No proxy in front of the services may forward `/internal/*`, on
any of their public addresses.

The worker admits a player by its UDP address. Behind Docker's userland proxy, as on Docker
Desktop, every player appears to come from one address, so the per-address admission limits of
[UDP Resilience And Quotas](SERVICE_FEATURES.md#udp-resilience-and-quotas) count them together.
On a Linux host Docker forwards the port with its own NAT rules and keeps the player's address.

## TLS

The proxy ends TLS, and the services speak plain HTTP on the private `edge` network, as
[Behind A Proxy](SERVICE_FEATURES.md#behind-a-proxy) describes.

In the stack, Caddy makes a certificate for `localhost` from its own local certificate authority,
with no manual step. The authority lives in the volume `proxy_data`, so it stays the same across
restarts and changes only when the volumes are removed. `tools/Start-DeployStack.ps1` copies its
root certificate to `artifacts/deploy-stack/root-ca.crt`, and a client that trusts that file
reaches the stack. The smoke test trusts exactly that root and nothing else, and refuses any
other certificate. A client on this machine trusts it through the operating system's trust store,
for example by importing the file into the current user's trusted roots on Windows; remove it
again when the stack is gone.

For a real host name and certificate, change the site address in `deploy/Caddyfile` from
`localhost:8443` to the public name, remove `tls internal`, `local_certs`, and
`skip_install_trust`, publish ports 80 and 443, and add the name to `AllowedHosts`. Caddy then
obtains and renews a certificate from a public authority by itself, which needs the name to point
at the host and port 80 to be reachable. With another proxy or a load balancer in front of Caddy,
add its address to `Http:TrustedProxies` and set `Http:ForwardLimit` to the number of proxies in
the chain.

TLS covers the HTTP API only, and the realtime traffic needs none of its own. Everything that a
player and the worker exchange over UDP is encrypted and authenticated by keys that never travel
over UDP, in one mode that no setting turns off, as
[Transport Security](REALTIME_PROTOCOL.md#transport-security) describes. GameService makes a
transport key with every join ticket. The player gets it from DirectoryService, in the
answer of `POST /api/shards/{shardId}/join`, which is why that answer must travel over TLS, and
the worker gets it in the answer of its call that consumes the ticket, as
[Join Tickets And Simulation Sessions](SERVICE_FEATURES.md#join-tickets-and-simulation-sessions)
describes. The player proves that it holds the key before GameService lets a ticket be used, so
someone who sees the ticket id on the wire can neither join with it nor spend it. A join answer
through a proxy without TLS would give the key away, and so would a call between
[a worker](#the-call-between-worker-and-gameservice) or
[the directory](#the-calls-between-directoryservice-and-gameservice) and GameService that is not
private. The worker's UDP port therefore needs a firewall rule and nothing else: no certificate, no
proxy, and no TLS in front of it.

## The Call Between Worker And GameService

The worker calls GameService for everything durable: its registry heartbeats, its session comparisons, its
checkpoints, the join tickets it consumes, and every item, vendor, quest, and death operation.
Each call carries the worker's id and secret in the headers `X-Simulation-Worker-ID` and
`X-Simulation-Worker-Secret`, and the secret is the only thing that stands between a caller and
the authority of a Shard: whoever has it can consume join tickets, release sessions, and commit
operations as the worker. The answer to the call that consumes a join ticket carries the ticket's
transport key, from which the player's sealed realtime traffic is opened, so whoever reads that
answer can read what the player's connection says.

The worker calls the processes directly and chooses one per call itself, as
[Service Features](SERVICE_FEATURES.md#which-process-a-call-goes-to) describes. A load balancer
between them would hide which calls may be repeated when a process stops.

So the call must stay where neither the secret nor the key can be read. In the stack it travels
over the `backend`
network, which has no route out and holds nothing but the stack's own containers. Anywhere else it
must stay on a private network, or go over TLS: point `SimulationWorker:GameServiceBaseUrl` at an
`https` name, through the proxy, which then also forwards the worker routes. The worker refuses
plain HTTP to a public IP address, but it cannot know whether a host name is private, so keeping
the call off the internet is the operator's rule.

The proxy forwards the worker routes below `/groups/group-1` too, and GameService authenticates them. A
request without the right secret gets `401` and the code `invalid_service_credentials`, which the
smoke test checks through the proxy. A deployment whose workers share a private network with
GameService can also refuse those routes at the proxy, with a Caddy matcher on
`/api/simulation-*` that answers `404` for requests from outside that network.

Every worker has its own secret, so one leak names one worker. To rotate a secret, set the new
value in `ServiceAuthentication:SimulationWorkers:<workerId>` of every GameService process and in the
worker's `SimulationWorker:GameServiceSecret`, and restart them; until all run with it, the worker is
refused.

## The Calls Between DirectoryService And GameService

DirectoryService and the GameService of each Shard Group call each other below `/internal`, as
[The Calls Between Two Services](GAME_SERVICE_MODULES.md#the-calls-between-two-services) describes.
Both directions carry the group's secret, and the order of a join answers with the player's transport
key. The rules are those of the worker's call:

- The calls stay on a private network, `backend` in the stack, or go over TLS. The proxy answers
  `404` for `/internal/*`, also below the prefix of a group.
- Each side knows every process of the other and chooses one per call itself, so no load balancer
  stands between them.
- Every group has a secret of its own. To rotate it, set the new value in
  `ServiceAuthentication:ShardGroups:<groupId>` of every DirectoryService process and in
  `Directory:Secret` of every GameService process of the group, and restart them. Until all run with
  it, some calls between them are refused: logins still work, joins of the group can fail, and the
  players in the World play on.

SocialService calls `/internal/social/*` of DirectoryService with `Social:ServiceKey`, over the same
private network.

## Health Checks

| Service | Check | Healthy when |
| --- | --- | --- |
| DirectoryService | `dotnet Mmorpg.DirectoryService.dll probe http http://localhost:8080/health/ready` | `/health/ready` answers 2xx: PostgreSQL and Redis answer, and DirectoryService is not stopping |
| GameService | `dotnet Mmorpg.GameService.dll probe http http://localhost:8080/health/ready` | `/health/ready` answers 2xx: PostgreSQL answers, and GameService is not stopping |
| SocialService | `dotnet Mmorpg.SocialService.dll probe http http://localhost:8080/health/ready` | `/health/ready` answers 2xx: its database answers, it has heard from DirectoryService within 10 seconds, and it is not stopping |
| SimulationWorker | `dotnet Mmorpg.SimulationWorker.dll probe file /tmp/worker-ready 20` | The worker wrote its health file within 20 seconds: its UDP port is bound, its registration lease is valid, and its realtime loop completed a tick in the last 5 seconds |
| Proxy | `wget` of Caddy's admin API on its loopback | Caddy runs and holds its configuration |
| PostgreSQL | `pg_isready` | It accepts connections |
| Redis | `redis-cli ping` | It answers `PONG` with its password |

The images have no shell, `curl`, or `wget`, so each .NET service answers its own check:
`probe` runs before the host and the configuration exist, prints one line, and exits with 0 or 1,
as [Container Health Checks](SERVICE_FEATURES.md#container-health-checks) describes. The worker
has no HTTP surface, so while it is ready it writes a file every 5 seconds and deletes it when it
is not ready and when it stops, and the check reads the file's age.

What the worker's health means: the worker is bound, registered, and playing. The first two do not
prove the third. A realtime loop that hangs, in a deadlock or an endless loop in a handler, leaves
the UDP port bound, and the registration lease is renewed by another service, so the worker would
look alive while nobody could play. The loop therefore stamps the time of every completed tick, and
the health file is written only while the last tick is at most 5 seconds old, 150 ticks, far longer
than any pause the loop takes in normal operation, a garbage collection of milliseconds or a catch-up of
five ticks. When the bound is passed the file is deleted, the check turns unhealthy within about 30 seconds, and the
worker logs one warning for the episode that names how long the loop has been silent; it logs
nothing more until the loop ticks again, and the file then returns by itself. A worker that is
stopping is not judged: the loop stops ticking in the orderly stop, which takes seconds, and the
file is removed at the stop signal anyway.

What it does not mean: unhealthy is a label, not an action. Compose's `restart: unless-stopped`
restarts a container that exits and does nothing for one that is only unhealthy, so in the stack a
hung worker stays unhealthy, and so stays out of `up --wait`, until someone restarts it. An
orchestrator that restarts or replaces unhealthy containers, which a real deployment needs, turns
the label into a recovery. Until then a hung worker gives up its Shard by itself: while its loop has
been silent for more than 5 seconds its registry heartbeat sends no renewal, so after the lease, 30
seconds, GameService takes the Shard offline and places nobody on it, and the worker counts the
episode in `simulation_worker.registry.renewals_withheld` and logs it once. It does not stop itself,
so the container stays up and unhealthy until someone restarts it, and its connected players receive
no snapshots meanwhile. If the loop ticks again, the worker registers again with its next heartbeat.

`--health-check-only` of the worker does not fit a running container. It loads and validates all
configuration and content, which takes seconds, and it needs the UDP port that the running worker
holds, so it always fails there. It is the check of a worker that is not running, such as the last
step before a start.

The readiness of DirectoryService says nothing about its groups, and that of GameService nothing
about the directory, so one that is down never takes the other out of rotation.

The proxy asks each process of DirectoryService and GameService for `/health/ready` every 3 seconds
and sends it no request while it answers anything but 2xx. A process answers 503 from the stop
signal on, so the proxy takes it
out of rotation within one interval, long before its 10-second drain ends.

## Release Impact

Run the first command in a clean checkout for the local stack or the
second for the production-like Compose project on the selected Docker
host. Both compare each component with `HEAD`. Use `-Head` for another
candidate and `-Environment` to select the client channel (default `local`).

```powershell
./tools/Show-ReleaseImpact.ps1
./tools/Show-ReleaseImpact.ps1 -Stack Deploy
```

Read `UPDATE` per running instance and `BUILD CLIENT` against the published
player. Use `-Json` for full versions and the reasons for each row in
`Versions`. Resolve `REVIEW` before relying on the result. Uncommitted
changes are excluded and trigger a warning for every row.

- LocalStack checks the process id, start time, executable, listener and
  assembly version. The two workers have separate rows. A process started
  before build tracking or from a dirty tree can show an `unverified-`
  source revision. Its diff is provisional until the next clean rebuild.
- Compose reads the revision label from the running container's image id.
  Rebuilding a tag alone leaves this result unchanged. Use
  `Start-DeployStack.ps1` to stamp images. The two processes of DirectoryService
  and those of GameService have
  separate rows. Older, unstamped or dirty builds and scaled services need
  manual verification.
- Offline or unmanaged services, missing Git history and missing or invalid
  [published packages](LOCAL_DEVELOPMENT.md#build-the-client) need review.
  The client row shows the release offered in the selected folder. It
  cannot identify the copies installed by players. Track
  [asset releases](#asset-releases) separately.

### Comparing Two Commits

Read **Release impact** in the GitHub Actions CI run summary or in the
local [branch review](LOCAL_DEVELOPMENT.md#review-and-push). CI compares
the proposed merge with its first parent on a pull request and uses the
previous tip on a push to a long-lived branch. Local review compares the
task with its merge base. These reports cover that change only.

Use `./tools/Show-ReleaseImpact.ps1 -Base HEAD^1` for the latest commit
or supply a known baseline with `-Base` to compare any two snapshots.

| Decision | Action |
| --- | --- |
| `SERVER ONLY` | Rebuild and deploy the named services with their [content](LOCAL_DEVELOPMENT.md#content-the-services-load). Restarting an old image keeps its old code and data. The report says whether DirectoryService and GameService can be replaced [one process at a time](#replace-one-process-at-a-time). |
| `PUBLISH ASSETS AND UPDATE SERVER` | Follow [Asset Releases](#asset-releases). Check the installed player supports the assets and has the required shaders and types. |
| `BUILD A NEW CLIENT` | [Build the client](LOCAL_DEVELOPMENT.md#build-the-client) to ship the change. Check [older players](#players-who-have-not-updated) before enforcing new requirements. |
| `REVIEW BEFORE RELEASE` | Resolve uncertain paths and check the existing build before deciding what to publish. |
| `NO GAME UPDATE` | No game changes detected. Check any separate tooling or operations work. |

Read the DirectoryService, GameService, SocialService and SimulationWorker rows even when
the headline calls for a client build or assets. SimulationWorker covers
workers using the affected code or World data. Check the deployment
topology to identify individual instances. Resolve every review item
before choosing a partial rollout. Check database changes on the owning
service. SocialService migrates its own database at startup.

For `SERVER ONLY - SocialService` with compatible contracts, keep
the other services and the workers running. Use the
[local social maintenance commands](LOCAL_DEVELOPMENT.md#backend-services)
in development. A shared change can require more services. For example,
the internal social contracts affect DirectoryService and SocialService, while
chat normalization affects SocialService and SimulationWorker. The contracts
between DirectoryService and GameService affect both. Shared
libraries without a narrower rule include all potential consumers.

The report groups up to three example paths per reason and service set.
Add `-Json` for every path. The `Services` array lists identified targets
both for each path and across the comparison. The aggregate `Server` flag
remains available. Check `Review` even if `Services` is empty, as a new
service or a deployment file can require investigation. `-Head` defaults
to `HEAD`.

The [rules](../tools/ci/ReleaseImpact.ps1) compare committed files,
including deletions and both sides of moves. They flag shared runtime
changes conservatively, inspect generated format declarations and warn
about removed text keys. They assume known data stays compatible. Review
API semantics, asset references and [client compatibility](PROJECT_ARCHITECTURE.md#client-and-server-agreement)
even for a server-only result. A UI fix can require a build to deliver it
while older clients can still play. The report neither proves compatibility
nor blocks deployment. See the [manual check](MANUAL_TESTING.md#release-impact).

## Update A Deployment

An update replaces the images, applies the migrations, and starts the services again. There are two
ways, and what the release changes decides which one:

| The release changes | Way |
| --- | --- |
| DirectoryService, GameService and SocialService only: their code, texts, settings, or migrations that [the version before can run on](GAME_SERVICE_MODULES.md#compatible-migrations) | [One process at a time](#replace-one-process-at-a-time). Everyone plays on |
| The workers, the service contract version, or the item, quest or ability catalogs | [Stop everything](#stop-everything), because a worker and a GameService must agree on them |
| The version of [the calls between DirectoryService and GameService](GAME_SERVICE_MODULES.md#the-calls-between-two-services) | [Stop everything](#stop-everything), because the two refuse each other's calls until both have it |
| From a release whose accounts are in the database of GameService | [Moving An Existing Game To Two Services](#moving-an-existing-game-to-two-services) |

Choosing wrong harms no data. `migrate` refuses to run beside a process that it does not fit,
names the reason and changes nothing, as
[Beside A Running Process](GAME_SERVICE_MODULES.md#beside-a-running-process) describes. Then stop
everything instead.

### Replace One Process At A Time

1. Build the new images and [back up the databases](#back-up-postgresql).
2. Run `migrate --plan`, then `migrate`, of each service that changed, while the old processes
   serve.
3. Replace the first process and wait until it is ready. It says `stopping`, the callers move to
   the other one within its drain, and the new one gets calls when it is ready.
4. Replace the next one in the same way, then those of the other service, and last the
   SocialService instances, also one at a time. Do this only for the services that changed.
5. Run both audits.

In the stack, with `$compose` from [The Production-Like Stack](#the-production-like-stack), for a
release that changes DirectoryService and GameService:

```powershell
./tools/Start-DeployStack.ps1 -BuildOnly
docker @compose run --rm directory-migrate migrate --plan
docker @compose run --rm directory-migrate
docker @compose run --rm migrate migrate --plan
docker @compose run --rm migrate
docker @compose up -d --no-deps --no-build --wait directory-service
docker @compose up -d --no-deps --no-build --wait directory-service-2
docker @compose up -d --no-deps --no-build --wait game-service
docker @compose up -d --no-deps --no-build --wait game-service-2
docker @compose run --rm migrate audit
docker @compose run --rm directory-migrate opening-check --audit
```

SocialService migrates its own database when the first new instance starts, and has no `migrate`
of its own. Replace one instance and then the other:

```powershell
docker @compose up -d --no-deps --no-build --wait social-service
docker @compose up -d --no-deps --no-build --wait social-service-2
```

The players of the instance that stops reconnect to the other within seconds. With a single
instance they are without friends and messages until the new one is ready, and play on meanwhile.
A new instance does not start beside a SocialService from before
[several instances](SOCIAL_SYSTEM_DESIGN.md#several-instances), and says so in its log. The first
command stops the old one before the new one starts, so nothing else is needed.

A second Shard Group is updated in the same way, with `migrate-group-2` and
`game-service-group-2`. It has one process in the stack, so its players wait while that one is
replaced.

`audit` exits with 0 when the economy is consistent. `opening-check --audit` compares the databases
with each other, changes nothing, and prints `The audit found nothing.` A character that moves
through a join or a logout at that moment can be a finding for a few seconds, so run it again
before believing one.

Never replace both processes of a service at once, and never leave two releases side by side for
longer than the update takes. Between step 2 and 4 the old process runs on the new schema, and the
hourly audit of an old GameService pauses.
A release can bring its own short differences for that time, which
[Compatible Migrations](GAME_SERVICE_MODULES.md#compatible-migrations) names.
A client whose requests move to a process with new texts gets the new content the next time it
enters the World.

What players see: nothing, unless they log in, create a character or join in the moment a process
crashes instead of stopping, as [What A Stop Costs](SERVICE_FEATURES.md#what-a-stop-costs) says.

The old release goes back the same way, as long as
[Rolling Back A Release](GAME_SERVICE_MODULES.md#rolling-back-a-release) allows it.

### Stop Everything

The order matters:

1. Build the new images. Nothing changes while they build.
2. Stop the workers. A worker saves the place and vitals of every player in one last checkpoint,
   goes offline, and tells each player `server_shutdown`; a player returns to character select
   and joins again when the worker is back.
3. Stop every GameService process, then every DirectoryService process, so the group reports to the
   directory to the end. Readiness turns to 503 at once, the proxy takes the process out of
   rotation, and it serves what is in flight for the drain, then stops.
4. Run `migrate --plan` of both to see what the new version would change, then `migrate`. A migration
   that waits too long for a lock fails and applies nothing; run it again. The schema never rolls
   back: what an older version can and cannot do against a database that a newer one migrated
   is in [Rolling Back A Release](GAME_SERVICE_MODULES.md#rolling-back-a-release).
5. Start DirectoryService and GameService, in any order, then SocialService and the workers.
   SocialService asks DirectoryService for account
   changes and closes its connections after 45 seconds without an answer. Both services start only
   against a current database, and a
   worker registers when GameService answers. The two must run the same service contract version,
   which the registry heartbeat checks: GameService refuses a heartbeat of another version with
   `service_contract_mismatch`, and the worker logs an error that says which side is older, plays
   nobody, and tries again every heartbeat interval until the older side is updated. That is why the
   workers stop first and start last: no worker of the old version ever calls a GameService of the
   new one, or the other way round, while players are on it.
6. Run both audits once the workers are back, as above,
   so an update that left the databases inconsistent shows at once and not at the next hour.

In the stack, with `$compose` from [The Production-Like Stack](#the-production-like-stack):

```powershell
./tools/Start-DeployStack.ps1 -BuildOnly
docker @compose stop simulation-worker
docker @compose stop game-service game-service-2
docker @compose stop directory-service directory-service-2
docker @compose run --rm directory-migrate migrate --plan
docker @compose run --rm migrate migrate --plan
docker @compose up -d --no-build --wait
docker @compose run --rm migrate audit
docker @compose run --rm directory-migrate opening-check --audit
```

With two Shard Groups, stop `simulation-worker-group-2` with the other worker and
`game-service-group-2` with the other GameService processes, and run `migrate-group-2` wherever
`migrate` stands.

`up` runs every `migrate` job, which the services wait for, recreates the services whose image
changed, and waits until they are healthy. Run the smoke test afterwards with
`-NoBuild`, as [Local Development](LOCAL_DEVELOPMENT.md#run-the-production-like-stack) describes.

What players see: a player on a worker that stops returns to character select with the text of
`server_shutdown`, and the character keeps its place and vitals. While a service is stopped, the
proxy answers requests for it with 503. Without DirectoryService no login and no join succeeds, and
whoever is in the World plays on. Without GameService players log in and see their characters, no
join succeeds, and a worker that stays up
plays on for its outage tolerance, 120 seconds by default, with everything durable paused, as
[GameService Outage](SERVICE_FEATURES.md#gameservice-outage) describes. A short GameService restart
shows no general warning. Players see a message if they try an action that
requires saving during the outage. For an item, quest or ability change, restart
both GameService and the workers with the same catalogs. Text-only changes need GameService alone,
one process at a time.
A worker whose catalogs differ from the served ones cannot receive a player.
Roll back the services and content together, respecting the migration rules
above. The next Enter World can restore an older compatible set from the
build, cache or server.

Distribute clients and join tools that send the
[required fields](SERVICE_FEATURES.md#versions-of-a-join) before enforcing
them. The loading screen needs a new client. Deploy GameService with a
versioned manifest before that client, which refuses entry without the
complete revision. Upgrade GameService and the workers together for the
required heartbeat field. Later compatible data changes follow
[Server-First Updates](PROJECT_ARCHITECTURE.md#server-first-updates).

When retiring a UI label, ship the client that no longer reads it first.
Keep serving the previous compatible text table until older clients that
read the label are retired. For example, a build that still shows the
automatic saving warning would display `[ui/world/saving-paused]` if it
received the new table during an outage.

### Moving An Existing Game To Two Services

A release from before DirectoryService keeps the accounts in the database of GameService. This moves
them, once, into a database of their own, with [the import](GAME_SERVICE_MODULES.md#the-import-of-a-game).
Nobody can play from step 2 until step 9. `tools/LocalStack.ps1` does all of it by itself for a
[local database](LOCAL_DEVELOPMENT.md#the-databases-of-the-services). The production-like stack does
not: the start script adds the missing secrets, and the `migrate` job of GameService then refuses
the game, with `This game has not been imported`, until these steps are done. That changes nothing,
so a stack that was started too early goes on with step 2.

Players need a client that knows the two services. [An older one](#players-who-have-not-updated) is
told to update.

The commands are those of the stack, with the new release checked out and `$compose` from
[The Production-Like Stack](#the-production-like-stack).

1. Add the secrets of the new release, and build its images. The first command prints `Existing
   secrets kept. Added any that a later version needs.`

   ```powershell
   ./tools/New-DeploySecrets.ps1
   ./tools/Start-DeployStack.ps1 -BuildOnly
   ```

2. Send the players out, stop every service, and remove its containers. The database keeps running.

   ```powershell
   docker @compose stop simulation-worker
   docker @compose stop proxy social-service directory-service directory-service-2 game-service game-service-2
   docker @compose rm -f simulation-worker proxy social-service directory-service directory-service-2 game-service game-service-2
   docker @compose ps -a
   ```

   DirectoryService runs already where the stack was started too early, and the import needs its
   database for itself. The last command lists `postgres`, `redis` and ended jobs, and no process of
   the game. **An older GameService must never start again**, here or on another machine: on the new
   database it reports that it is ready, and every request about an account fails.

3. Back up the game's database and the social one, and test both by a restore, as [Back Up
   PostgreSQL](#back-up-postgresql) describes. Keep these two: they are the only way back.
4. Make the directory's database and its tables. The job `directory-init` runs first by itself.

   ```powershell
   docker @compose run --rm directory-migrate
   ```

5. Look at what the import would bring, and compare the number of accounts and characters with what
   the game has. It ends with `This was the plan. Nothing was changed.`

   ```powershell
   docker @compose run --rm directory-migrate import --plan
   ```

   When it asks for `migrate` of GameService first, the game is older than the import can read. Run
   `docker @compose run --rm migrate`, which brings it up to the last step before the move and then
   fails with `This game has not been imported`, and go on here.

6. Import. It prints the rows of each table, that the old tables are in the schema
   `moved_to_directory`, and `The import is done.` A line `import did nothing: <reason>.` means that
   nothing changed; put the reason right and run it again.

   ```powershell
   docker @compose run --rm directory-migrate import
   ```

7. Start the directory and the proxy, and nothing else.

   ```powershell
   docker @compose up -d --no-build --wait directory-service directory-service-2
   docker @compose up -d --no-build --no-deps --wait proxy
   ```

8. Log in with an account that you know, and look for its characters, **before** the next step drops
   the last old copy of the accounts. In PowerShell 7:

   ```powershell
   $account = Get-Credential -Message "Login and password of a known account"
   $body = @{ login = $account.UserName; password = $account.GetNetworkCredential().Password } | ConvertTo-Json
   $login = Invoke-RestMethod https://localhost:8443/api/accounts/login -Method Post -ContentType application/json -Body $body -SkipCertificateCheck
   Invoke-RestMethod https://localhost:8443/api/characters -Headers @{ Authorization = "Bearer $($login.sessionToken)" } -SkipCertificateCheck | ConvertTo-Json -Depth 5
   ```

   The answer has every character of the account, with the level and look that the directory knows.

9. Migrate the game, which drops the schema `moved_to_directory`, and start the rest. Both exit
   with 0.

   ```powershell
   docker @compose run --rm migrate
   ./tools/Start-DeployStack.ps1 -NoBuild
   ```

10. Check that nothing was lost. The economy is consistent, and the databases say the same about
    every character.

    ```powershell
    docker @compose run --rm migrate audit
    docker @compose run --rm directory-migrate opening-check --audit
    ```

11. Back up all three databases from now on, and let the players in.

**The way back** is the backups of step 3, with the release from before: stop everything, restore
both into empty databases, drop `shooter_directory`, and start the old release. Everything that was
played since step 3 is lost, so decide in step 8 and 10, before the players are back. Until step 6
nothing of the game has changed, and the old release can simply start again.

### Add A Shard Group

A second group opens for players only when every database of the game has a second copy, as
[Managed Databases](SCALING_DESIGN.md#managed-databases) says. The players in the first group
play on during all of it, and no client changes: the client reads the Shards and the address
of their group from the directory.

1. Choose the settings of its GameService: the new id in `Directory:ShardGroupId`, a secret of
   its own in `Directory:Secret`, and Shard ids that no other group has.
2. Create an empty database for the group and run `migrate` of GameService with those settings.
   The database [belongs to that group](GAME_SERVICE_MODULES.md#the-group-of-a-database) from
   then on.
3. Add the group to the settings of every DirectoryService process:
   `ShardGroups:<groupId>:ServiceAddresses`, `ShardGroups:<groupId>:PublicAddress` and
   `ServiceAuthentication:ShardGroups:<groupId>`. Restart them [one at a
   time](#replace-one-process-at-a-time). Until the group answers it has no Shards in the list
   and the alert `ShardGroupDown` fires.
4. Send the path or the address of the group to its GameService in the proxy.
5. Start GameService of the group, and then its workers. The Shards come online in the list
   within seconds, and players can choose them.

The group must run the same release of [the calls](#the-calls-between-directoryservice-and-gameservice)
as DirectoryService. A character that the group cannot take, because its release lacks something
that the character has, stays where it is, and the player reads that the Shard is not updated.

In the stack, `tools/Start-DeployStack.ps1 -ShardGroups 2` does all of this for `group-2`, as [Two
Shard Groups](#two-shard-groups) describes. It recreates PostgreSQL, DirectoryService and the proxy
with their new settings, so players of the first group lose their HTTP requests for a moment and
play on.

### Remove A Shard Group

[Removing A Shard Group](GAME_SERVICE_MODULES.md#removing-a-shard-group) says what each command
does. The commands here are those of a stack with [two Shard Groups](#two-shard-groups), with the
`$compose` of both files.

1. Tell the players of the group, and empty it into one or more others. The command prints what
   is left. Run it again until it prints that the group is empty and exits with 0.

   ```powershell
   docker @compose run --rm directory-migrate empty-group group-2 group-1
   ```

2. When only characters in play are left, stop the workers of the group. They write their last
   checkpoint and end the sessions, and the players join a Shard of another group. Run the
   command once more after a minute. From step 1 on no alert says that a Shard of the group is
   offline, so watch the group yourself while it has players.

   ```powershell
   docker @compose stop simulation-worker-group-2
   ```

3. Leave GameService and the database of the group running for as long as `Retention:ItemHistory`
   keeps the moves, 14 days unless it is set. DirectoryService keeps them, so its value counts, and
   GameService should have the same. They hold what brings a character back if the database that took
   it is restored.
4. Stop GameService of the group. Take the group out of the settings of every DirectoryService
   process and restart them one at a time. After a minute, let the directory forget it. The
   command refuses and says why while something still needs the group. When characters or plays
   are left, put the settings back and start its GameService again.

   In the stack, remove the containers of the group, delete the line `SHARD_GROUPS=2` from
   `deploy/stack.env`, and set `$compose` again without the second file. The setting back is that
   line and `tools/Start-DeployStack.ps1`. The secrets of the group may stay in the file.

   ```powershell
   docker @compose rm --stop --force simulation-worker-group-2 game-service-group-2 migrate-group-2 group-2-init
   # Delete the line SHARD_GROUPS=2 from deploy/stack.env, and set $compose with the first file only.
   docker @compose up -d --no-deps --no-build --wait directory-service
   docker @compose up -d --no-deps --no-build --wait directory-service-2
   docker @compose run --rm --no-deps directory-migrate remove-group group-2
   ```

5. Take its path out of the proxy, and delete its database once its last backup is stored. Keep
   that backup for as long as any other backup of the game from before the removal.

   ```powershell
   docker @compose up -d --no-deps --no-build --wait proxy
   docker @compose exec -T postgres dropdb -U shooter_mmo shooter_group_2
   ```

### Asset Releases

Use the Windows x64 Unity project that matches the target player's Unity
version and supported script types. Bake collision, update the World catalog
and run `MMORPG > Tools > Addressables > Apply Client Layout` for new entries.
Place audio under `Assets/Content/Audio`. Use the existing presentation
addresses for graphics. Outside Play Mode, run
`MMORPG > Tools > Addressables > Build Asset Release` or call
`Mmorpg.Client.Editor.ClientAssetReleaseBuild.Build` in the build Editor.

1. Publish the contents of `artifacts/asset-release` to a trusted static HTTPS
   origin. Serve the hash-named `.bundle` and `.bin` files without redirects.
   Upload the immutable `<sha256>.json` index last. Keep previously published
   files available for clients still downloading them. Never publish credentials.
2. Set `Content__AssetReleaseUrl` on GameService to that full index URL
   (`CONTENT_ASSET_RELEASE_URL` in the production-like Compose environment).
   Deploy a client that understands releases before enabling this option.
   GameService pins the hash in its [manifest](SERVICE_FEATURES.md#content-files).
   A host-only move leaves the set revision unchanged.
3. Restart GameService. For new or changed Worlds, deploy the matching World
   definitions, spawns and collision to the workers and update Shard assignments.
   A worker and player must still agree exactly on collision. A short GameService
   restart leaves existing Worlds on their current assets. A worker restart
   returns the player to character select.
4. To roll back, restore the previous URL or clear it for installed assets,
   restore matching server data and restart the affected services. The next
   Enter World uses that complete set. Never mix scene and collision releases.

This channel carries data for existing code. A new component type, missing
player shader variant, changed Unity version or unsupported format needs a
compatible player build. See [the manual check](MANUAL_TESTING.md#download-an-asset-release).

### Players Who Have Not Updated

The [wire compatibility policy](REALTIME_PROTOCOL.md#versioning) allows a
reviewed older protocol when the worker explicitly supports it. The simulation,
active World collision and content must agree. Keep the current client available
before enabling a new requirement. Apply the additive ticket migration first.
An older worker without a compatibility advertisement stays exact. Upgrade
GameService and workers before enabling older wire clients. Historical builds
without content revision support still need the prerequisite client update.

A client that does not know that a Shard Group has an address of its own asks
DirectoryService for the content. It gets a manifest that it cannot read, so the
login screen says at once `This client is out of date. Install the new version to
keep playing.` Login and the character list still work, and Enter World stops with
the same message. It never gets into a World.

Stopping a worker sends players back to character selection. During a
rolling update or rollback, an older worker can refuse a newer client.
[Versions Of A Join](SERVICE_FEATURES.md#versions-of-a-join) maps failures
to codes. [Version Messages](GAME_FEATURES.md#version-messages) shows what
players see.

Watch [join refusals](MONITORING.md#gameservice) by Shard and reason.
The counter measures attempts. A single player can retry several times.
Content revision failures have separate checks.

## Back Up PostgreSQL

Back up every database on one schedule and before every update, directly after each other:

| Database and role | Holds | Stop before its restore, in this order |
| --- | --- | --- |
| `shooter_directory` | Accounts, logins, who owns which character and where it lives, the plays | `directory-service`, `directory-service-2` |
| `shooter_mmo` | The Shard Group `group-1`: characters, items, quests, corpses, places | `simulation-worker`, `game-service`, `game-service-2` |
| `shooter_group_2`, with [two Shard Groups](#two-shard-groups) | The same of `group-2` | `simulation-worker-group-2`, `game-service-group-2` |
| `shooter_social` | Contacts, blocks, preferences, private messages | `social-service`, and `social-service-2` with [two instances](#two-socialservice-instances) |

**Keep them together, because each says things about the others.** The directory knows which
characters exist and who may play them, and a group has the characters themselves. A backup of a
group alone has characters that nobody can log in to, and one of the directory alone has names
without a character. A character that moved between two groups is in the older backup of the one and
the newer backup of the other. Two backups are never from exactly the same moment, so a restore ends with the
opening check, which finds and settles the differences. An older copy must also never overwrite a
newer block filter.

The dumps hold account data, e-mail addresses and password hashes among it. Encrypt them and
restrict who can read them. Redis holds nothing that cannot be
rebuilt, and the proxy's authority and the images are rebuilt from the volumes and the sources.

In the stack, with `$compose` from [The Production-Like Stack](#the-production-like-stack), a
custom-format dump goes to
stdout, which cmd on Windows and any POSIX shell write to a file without changing a byte:

```powershell
cmd /c "docker $compose exec -T postgres pg_dump -U shooter_directory -d shooter_directory -Fc > directory.dump"
cmd /c "docker $compose exec -T postgres pg_dump -U shooter_mmo -d shooter_mmo -Fc > game.dump"
cmd /c "docker $compose exec -T postgres pg_dump -U shooter_social -d shooter_social -Fc > social.dump"
# With two Shard Groups:
cmd /c "docker $compose exec -T postgres pg_dump -U shooter_group_2 -d shooter_group_2 -Fc > group-2.dump"
```

A backup counts when it was restored. Restore each into a scratch database of the same server that
belongs to the same role, compare its tables, and drop it after. For the game:

```powershell
docker @compose exec -T postgres createdb -U shooter_mmo -O shooter_mmo restore_check
cmd /c "docker $compose exec -T postgres pg_restore -U shooter_mmo -d restore_check --no-owner < game.dump"
docker @compose exec -T postgres dropdb -U shooter_mmo restore_check
```

For the others, `-O` of `createdb` and `-U` of `pg_restore` are `shooter_directory`,
`shooter_group_2` or `shooter_social`.

[Restoring A Database](GAME_SERVICE_MODULES.md#restoring-a-database) has the steps for a real
restore, of one database or of all: what to stop, what to close before anything starts, and the
check that opens the databases again. In between, these commands replace the database with its
backup, here that of `group-2`. The others take their own name, role and dump, and `dropdb` refuses
while a service still uses the database:

```powershell
docker @compose exec -T postgres dropdb -U shooter_mmo shooter_group_2
docker @compose exec -T postgres createdb -U shooter_mmo -O shooter_group_2 shooter_group_2
cmd /c "docker $compose exec -T postgres pg_restore -U shooter_group_2 -d shooter_group_2 --no-owner < group-2.dump"
```

Restore `shooter_social` from the same moment as
`shooter_directory`. Its expired requests are ignored even before cleanup. Backups are manual.

## The Economy Audit

GameService audits its own database, which has everything the economy is made of: whether every item
is in exactly one place, whether every slot, stack, and definition is valid, whether every
character's gold equals its ledger, and what the retained history says about conservation. It reads
in one snapshot and repairs nothing. The checks and what they cannot answer are in [Economy
Audit](GAME_SERVICE_MODULES.md#economy-audit), and the settings are the `Audit:*` rows of
[Configuration Defaults](SERVICE_FEATURES.md#gameservice).

- **It runs by itself.** `Audit:Enabled` is on outside Development, so GameService in the stack runs
  the audit at start and then every `Audit:IntervalSeconds`, 3600, which is hourly. Nothing in the
  Compose file sets it. Each run logs one line at `Information`, an `Error` line for every check
  that found a violation with examples by id, and a `Warning` for a check that could not run.
- **It is measured.** The meters `game_service.audit.runs` by outcome, `last_run_timestamp`,
  `last_run_duration`, and `violations` by check go to the monitoring stack with the
  `-Telemetry` overlay, and two alerts watch them: `EconomyAuditViolations`, critical, when a check
  found a violation in its latest run, and `EconomyAuditFailed`, warning, when a run could not run
  every check in two hours. [Monitoring](MONITORING.md#gameservice) lists the meters and
  [the alerts](MONITORING.md#alerts) what each means.
- **An operator runs it by hand** from the GameService image, like `migrate`:

  ```powershell
  docker @compose run --rm migrate audit
  docker @compose run --rm migrate audit --json
  ```

  The exit code is 0 when the economy is consistent, 1 when a check found a violation, and 2 when
  the audit could not run, also when `migrate` would still change the database. It reads the
  database only, so it can run beside a live GameService, and the report names every check with
  what it examined, as
  [Audit The Economy](LOCAL_DEVELOPMENT.md#audit-the-economy) describes. Run it before and after
  an update and after a restore, and keep the report of a violation: the examples name ids and
  never a name.

## After A Crash

What a crash leaves behind, what repairs itself and after how long, what to check, and what is
lost. The leases are the clocks: the registry lease, `Simulation:WorkerHeartbeatTimeoutSeconds`, 30
seconds; the one session lease of a worker, `Simulation:SessionLeaseLifetimeSeconds`, 150 seconds; the join ticket,
`Simulation:JoinTicketLifetimeSeconds`, 30 seconds; a join that never finished, 60 seconds; the checkpoint interval,
`SimulationWorker:CharacterCheckpointSeconds`, 30 seconds; the outage tolerance,
`SimulationWorker:GameServiceOutageToleranceSeconds`, 120 seconds; and the retry horizon of a durable
operation, `SimulationWorker:UncertainOperationRetryHorizonSeconds`, 600 seconds. The facts are owned
by [Project Architecture](PROJECT_ARCHITECTURE.md#runtime-identity-and-assignment-safety) and
[GameService Outage](SERVICE_FEATURES.md#gameservice-outage); this section says what an operator
sees.

| Crash of | What it leaves | What repairs itself | What to check | What is lost |
| --- | --- | --- | --- | --- |
| The worker | Its players' connections time out. At GameService the Shard stays assigned to the dead runtime, and its sessions stay held, so a character cannot join again and the account cannot start another character | The Shard shows offline once the registry lease ended, within 30 seconds. A restarted worker keeps retrying while the previous runtime's lease is live and takes the Shard over then, which releases the old runtime's sessions and tickets at once; without a restart the sessions end when their worker's lease does, within 150 seconds. Players join again once the worker is back | The alerts `SimulationWorkerDown` and `ShardOffline`; `docker compose ps` and the worker's log; `GET /api/shards` after the restart | Place and vitals since the last checkpoint, at most 30 seconds, and the durable work that only the dead process held: arrow shots and quest credits that had not committed. An item action in flight at GameService either committed or did not, and the player sees which after joining |
| One of several processes of DirectoryService or GameService | The calls that were under way in it are cut off. The others get the rest at once | Everything. Calls that may be repeated go to another process, and transactions that were open rolled back, as [What A Stop Costs](SERVICE_FEATURES.md#what-a-stop-costs) describes. Docker starts the process again, and it gets calls when it is ready | The alerts `DirectoryServiceProcessMissing` and `GameServiceProcessMissing`; `docker compose ps` and the log of the process | Nothing. A login, a new character or a join that was under way in it can fail, and the player tries again |
| Every DirectoryService process | Nobody can log in, see their characters, create one or join, and a request that changes something at the group outside the World answers `directory_unavailable`. SocialService closes its connections after 45 seconds. Whoever is in the World plays on, trades and saves as before | Everything, once a process answers: the groups send the plays and Shards that they kept, and collect the notes that waited, within 10 seconds. A play that a group ended meanwhile is reported then. No login ends because the directory was away | The alert `DirectoryServiceDown`; `docker compose ps`, DirectoryService's log, `GET /health/ready` through the proxy | Nothing that was committed |
| Every GameService process of a group | The group's routes answer 503 from the proxy. Players log in and see their characters with the last preview, the group's Shards show as offline after 15 seconds, and a join there says that the Shard does not answer; a joined player keeps playing | A worker plays on for the outage tolerance, 120 seconds, with durable actions paused and a message only on a refused action, then goes on as before when GameService answers, since the session lease outlasts the tolerance. A worker that waited longer stops in order, telling its players `game_service_outage`, and its sessions end by lease or by the replacement that releases them. Work that waits for GameService is retried for up to 600 seconds of GameService answering | `docker compose ps`, GameService's log, `GET /groups/group-1/health/ready` through the proxy; the alerts `GameServiceDown`, `WorkerLostGameService`, and, after a long outage, `AbandonedDurableOperations` | Nothing that was committed. An operation that never committed within its horizon is given up and counted in `abandoned_operations`, which is lost progress: a kill credit or a Mob corpse is dropped, and a death ends the session without a lingering body |
| PostgreSQL | DirectoryService and GameService answer `database_unavailable` or 503 for everything that needs the database, and their readiness is 503, so the proxy takes them out of rotation. The workers see server errors, which count as an outage | Connections come back by themselves when the database answers. A transaction that was open rolled back, and an item operation that is repeated with its operation id returns the committed result. Within the outage tolerance the workers go on as after a GameService restart | The database's own log and health; `migrate --plan` of both services shows nothing pending; the alerts `DirectoryServiceErrorRate`, `GameServiceErrorRate` and `DatabasePoolSaturated`; then both audits | What the database did not acknowledge; its durability is its configuration, not the service's, and backups are in [Back Up PostgreSQL](#back-up-postgresql) |
| Redis | The session cache and the distributed rate limits are gone and nothing durable, since Redis never decides item custody, simulation authority, or durable session truth. DirectoryService, the only one that uses Redis, validates sessions in PostgreSQL and limits per instance. A login or logout writes revocation tombstones to Redis before it commits, so while Redis refuses connections it is answered `session_cache_invalidation_unavailable`, and while Redis stalls only a bounded number at once may wait for it and the rest are answered `auth_busy`. Readiness lists Redis, so it is 503 | The cache refills within its lifetime, 60 seconds, once Redis answers again, and a restarted Redis holds no stale entry that a tombstone would have to guard. GameService and the worker do not use Redis | `docker compose ps`; the alerts `RedisFailures` and `LoginsRefusedAsBusy`. With `RedisAcceleration:Enabled=false` DirectoryService never contacts Redis, readiness ignores it, and a deployment loses the session cache, so every authenticated request reads PostgreSQL, and the limits that span instances, which become per instance | Nothing durable |

A crash of the proxy takes the front door and nothing else: the services and the workers call each
other directly,
and players already in the world are connected to their worker over UDP. Whatever the crash, run
`audit` once everything is back, as [The Economy Audit](#the-economy-audit) describes, then
`docker @compose run --rm directory-migrate opening-check --audit`, which changes nothing either, and
read the alerts of [Monitoring](MONITORING.md#alerts) that fired.

## What To Watch

| What | Where | Healthy |
| --- | --- | --- |
| DirectoryService and GameService are ready | `GET /health/ready` and `GET /groups/<groupId>/health/ready` of each group through the proxy, and the health of each container | `200` with the status `ready` and the name of the service, and every dependency reachable. The proxy answers as long as one process does, so look at the containers too |
| Every Shard is online | `GET /api/shards` | `isOnline` is true with free capacity; false means that no worker with a valid registration holds it, or that its group does not answer |
| Every container is healthy | `docker compose ps` | `healthy`, and the setup jobs exited with 0 |
| No service logs an error | The console logs, level `fail` and `crit` for the .NET services | None |
| The economy audit | The `Error` lines of the scheduled audit in GameService's log, `docker compose run --rm migrate audit`, `migrate-group-2` for the second Shard Group, and the alerts `EconomyAuditViolations` and `EconomyAuditFailed` | The audit ends `clean` and finds no violation |
| The databases agree | `docker compose run --rm directory-migrate opening-check --audit` | `The audit found nothing.` |
| No character is held | `docker compose run --rm directory-migrate holds` | No line |
| The service meters and the alerts | The monitoring stack of [Monitoring](MONITORING.md), with the `-Telemetry` overlay | No alert fires |

[Monitoring](MONITORING.md) owns the metrics, the logs, the dashboards, and the alerts, including
the tick time of the worker, the Shard gauges, the database and Redis counters, and what each
alert means. The alerts have no notification target yet, as
[Not There Yet](#not-there-yet) says, so someone has to look at the dashboards.

### What Players See When A Worker Crashes

A player on a worker that crashed loses the connection and tries to reconnect.
While no worker answers for its session, the join is refused with
`simulation_session_worker_unavailable`, which the client treats as "try
again", as [Restoring A Lost Connection](UNITY_CLIENT_ARCHITECTURE.md#restoring-a-lost-connection)
describes. The refusal starts when the worker's last heartbeat is older than
`Simulation:WorkerHeartbeatTimeoutSeconds`, 30 seconds, and ends at the first of
two moments:

- A replacement runtime registers, which it can once the old registration is
  stale, so about 30 seconds after the crash plus its own start. Its
  registration invalidates the sessions of the old runtime, and the player
  joins the replacement from its last saved state, as
  [Worker Registration And Assignment](SERVICE_FEATURES.md#worker-registration-and-assignment) and
  [Character Place And Vitals](SERVICE_FEATURES.md#character-place-and-vitals)
  describe.
- The worker's session lease runs out, `Simulation:SessionLeaseLifetimeSeconds`, 150
  seconds after its last heartbeat. The next join of the account then releases the
  expired session and places the player on a worker of the Shard that answers,
  or refuses it with `shard_unavailable` while none does.

The player returns alive where the last checkpoint saved it, at most
`SimulationWorker:CharacterCheckpointSeconds`, 30 seconds, of play behind, and a
death that GameService had not committed is lost with it, as
[Character Place And Vitals](SERVICE_FEATURES.md#character-place-and-vitals)
describes. The alerts `SessionsUnreleasedPastLease` and `CharacterCheckpointsFailing`
of [Monitoring](MONITORING.md#alerts) show a worker that lets sessions lapse or
cannot save, before a crash makes it matter.

## Sizing

For what 20,000 players and more need, use [Server Capacity](CAPACITY.md#calculate).

That document owns the measurements, and its answer has the margins for a slower processor and for
a server that is not full. For one Shard on the development computer it says:

| Players on one Shard | Worker processors | Sent to the players | Worker memory |
| --- | --- | --- | --- |
| 250 | 0.24 | 19 Mbit/s | 105 MB |
| 500 | 0.47 | 50 Mbit/s | 150 MB |
| 1,000 | 1.03 to 1.04 | 164 Mbit/s | 265 MB |
| 1,500 | 1.75 | 331 Mbit/s | 390 MB |

- **Worker.** One Shard is one worker, and the worker's loop thread is one core: give it a core
  of its own with room, and one or two more for the threads that send and receive. The worker keeps
  30 ticks per second inside a 33.34 ms budget, and a host that cannot keep it shows in the tick
  time of [Monitoring](MONITORING.md). Two cores and 1 GiB for 500 players, or three cores for
  1,000, is the plan with those margins.
- **GameService.** It held about 250 MiB in the 30-minute soak at 500 players. Two cores and 1 GiB
  is a start here too. Run two, each with room for all the players, because one must carry them while
  the other is away. Its pool of PostgreSQL connections is at most `Database:MaximumPoolSize`, 64.
- **DirectoryService.** Its load comes with the logins, the joins and character select, not with the
  players in the World, and most of it is the [checking of
  passwords](SERVICE_FEATURES.md#password-hashing-lane). Run two, as of GameService, with the same
  pool. Start one more before a rush that is expected, such as an opening, and not during it: a
  process that had just started [refused some logins](CAPACITY.md#what-was-tried) in its first seconds.
- **SocialService.** Run [two instances](#two-socialservice-instances) before some thousand players come.
  With one, a single lost connection made the [slowest logins](CAPACITY.md#what-was-tried) take
  seconds, because the proxy had no other to turn to.
- **PostgreSQL.** The database work grew with the logins, the joins, and the item operations of
  the tiers, with no deadlock and no lock wait above the timeout. Give it a disk with room for the
  history that [Persistence And Maintenance](SERVICE_FEATURES.md#persistence-and-maintenance)
  keeps for 14 days, and memory for its working set. Set `max_connections` above the pools of all
  DirectoryService and GameService processes together, 24 for each SocialService instance, and some for the
  migration jobs and an operator. The stack sets `max_wal_size` to 4 GB and `shared_buffers` to 2 GB
  in place of PostgreSQL's 1 GB and 128 MB, which
  [nearly halved the log](CAPACITY.md#what-was-tried) of a group of 20,000. It also gives the container
  256 MB of `/dev/shm` in place of Docker's 64, which parallel queries need. A database outside the
  stack, such as a managed one, needs the same two settings before 10,000 players come.
- **A second Shard Group.** It needs what the first one needs for its own players: a worker per
  Shard, GameService processes, and a database. DirectoryService and Redis are shared and grow with
  the logins and joins of all groups.
- **Redis.** It holds sessions and counters only; a small instance is enough.
- **The proxy.** It forwards small JSON requests, and the content files once per client start.

A tier holds only when the host that runs it has at least the cores the measurement had left for
it, so a smaller host needs its own measurement before the number is believed.

## The Smoke Test

`tools/Test-DeployStack.ps1` starts the stack, plays through it with no Development switch, stops
it in order, and checks the stop. Exit code 0 means every check held:

- Through the TLS proxy, trusting the stack's own root certificate and nothing else, it registers
  accounts, logs in, creates characters, lists the Shards, asks the Shard's group for items and
  content, joins, moves for half a minute over UDP, leaves, and logs out.
- It checks the readiness of DirectoryService and GameService, that the Development routes are
  absent, that a request that forges
  `X-Forwarded-For` is limited as its real client, that the worker routes refuse a missing
  secret, a wrong secret, another worker's id, and a player's session, and that the calls between the
  services are not reachable from outside.
- After the play, the `audit` command of the GameService image reads the whole database and must
  find the economy that the players left consistent, and `opening-check --audit` of the
  DirectoryService image must find that the databases say the same, both with exit code 0.
- While a player stays in the world, each process of DirectoryService and GameService in turn is
  stopped in order and started
  again, and then each is killed and started again. Another player, whom the proxy keeps on one
  process of each service, asks both without a pause meanwhile. Every question must be answered, none
  after more than 5 seconds.
- The player stays in the world through the stop of the stack. The worker stops first and writes its last
  checkpoint, goes offline, and tells that player `server_shutdown`. GameService stops next, and then
  DirectoryService, each first with its second process and then with the other, and
  a watcher asks the proxy for readiness: it must see `ready`, then `503 stopping` while
  the service still serves, then the proxy taking it out of rotation. Everything else stops, every
  container ends with exit code 0, and no service logged an error.

Four friends stay connected to SocialService meanwhile and write to each other without a pause.
Each SocialService instance is stopped and killed like the other processes. Every message must
arrive exactly once with its receipts, every friend must be shown online again, and nobody may be
away for longer than a minute. With [two instances](#two-socialservice-instances),
`-SocialServices 2`, two friends are on each of them before each stop and kill, and the longest time
away is 15 seconds.

With [two Shard Groups](#two-shard-groups), `tools/Test-DeployStack.ps1 -ShardGroups 2` checks all
of that, and the player path on the Shard of the second group too. After the audits, players of
three new accounts go between the groups:

- One trades with the vendor of the first group, arranges its bars, walks, and joins the other group
  and then the first one again. After each join its item state, gold, level, bars and place are
  those it left with, and it stands in the World within two seconds of choosing the Shard.
- GameService of the second group stops while another player walks and asks in the first group.
  That player notices nothing. The lost Shard is offline in the list within 20 seconds, the
  character that lives there is still listed, and a join is refused as `shard_group_unavailable`
  for that Shard and as `character_unavailable` for one of the first group. After the start the
  character plays again.
- The second group is backed up, a character moves away from it and trades, and its database goes
  back to the backup by the steps of [Restoring A
  Database](GAME_SERVICE_MODULES.md#restoring-a-database). The character that moved has what it had in
  its new group, and the one that stayed has what the backup held, each in one group only.
- `empty-group` empties the second group into the first one, where its characters have the same
  items and gold. Its Shard is not in the list and refuses a join, until `keep-group` takes the
  group back. `remove-group` is not part of it, because it refuses for as long as
  `Retention:ItemHistory` keeps the moves.
- Both economies are audited again, and the databases with each other.

The player path and the players between the groups are `tools/DeploySmokeTest`, built on the bot client library, so it speaks the
client's side of the protocol as the other bots do and changes with them. CI builds the images for
every pull request that changes more than documentation, and `.github/workflows/deploy-smoke.yml` runs the whole test once a week and
on request on GitHub-hosted Linux runners, one with one Shard Group and one with two, keeping the logs of every service for two weeks.

## Not There Yet

- A real host: a server, its operating system, its firewall, and its monitoring of the host itself.
- A domain name and a certificate for it; the stack uses a local authority for `localhost`.
- An image registry. The images are built where they run, and nothing pushes them anywhere.
- Automated deployment: the update steps above are by hand, and nothing rolls back.
- A secret store: the stack keeps its secrets in one environment file, and `docker inspect` shows
  them to anyone with Docker access.
- Scheduled backups and a tested restore routine for PostgreSQL, and any high availability for it.
- The processes of a service on different machines. Those of the stack share one, so they survive a
  crash and an update and not the loss of the machine.
- One worker per Shard beyond the first, and a production topology with its own Fleets, Nodes,
  Shards, and Worlds.
- Alert notifications to a chat or a pager, and a monitoring stack that runs beside a deployment.
- Account recovery: a player who loses a password has no way back in, as the open items of
  accounts in [Project Overview](PROJECT_OVERVIEW.md#maturity-by-system) say.
