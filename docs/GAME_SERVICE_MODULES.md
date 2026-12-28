# GameService Modules

GameService and [DirectoryService](#the-directory-service) are two ASP.NET Core
processes from one compiler-enforced set of modules. GameService is the service of
a Shard Group: a host with the seven modules of play. DirectoryService is the
directory: a host with the module that knows every account. Each has a database of
its own, and they meet in contracts that go over HTTP. This document owns the
module projects, their public surface and composition, the directory seam with the
opening check and the import of a game, table ownership with the foreign key rule,
the access rules, the contracts between modules, the items transaction kernel, the
lock order, the migrations, retention, the economy audit, the module
configuration, the cross-module statements, and the guard tests.

The process boundary is in
[Project Architecture](PROJECT_ARCHITECTURE.md#gameservice), the durable data
model in [Durable Data Model](PROJECT_ARCHITECTURE.md#durable-data-model), the
HTTP routes and their behavior in [Service Features](SERVICE_FEATURES.md), and
the item rules that the kernel enforces in
[Inventory And Death Loot Design](INVENTORY_AND_DEATH_LOOT_DESIGN.md).

## Modules

The references of the projects enforce one dependency order:

```text
                              <- Accounts <- DirectoryService (host)
                             /
Platform <- Accounts.Contracts
                             \
                              <- Characters <- Placement <- Items <- Quests <- Economy <- Operators <- Content <- GameService (host)
```

Accounts is the directory, and Characters to Content are the Shard Group. Neither
references the other, as [The Directory Seam](#the-directory-seam) describes, and
neither host references a module of the other side. `Accounts.Calls` stands beside
them: it references Accounts.Contracts and Platform, only the two hosts reference
it, and no module does.

| Project | Path | References | Owns |
| --- | --- | --- | --- |
| `Mmorpg.GameService.Platform` | `src/Server/GameService.Platform` | `Mmorpg.Server.Common`, `Mmorpg.Server.Telemetry` | What every service on it shares, with the [name of the service as a value](#the-identity-of-a-service): Problem Details results and the HTTP pipeline, token hashing, the Redis connection and its options, `PostgresTransactionScope`, the migration runner, the merge of the migration list, the `migrate` and `audit` commands, the check of the other running processes, `IDatabaseSeeder`, the health routes with their probes, the setup of telemetry, the reading of the configuration sources, the server limits, platform options, the key of an operator and its authorization policy, `IGameServiceModule`, the retention host with its `IRetentionTask` contract and its settings, and the economy audit's host, runner, and report with its `IAuditCheck` contract and its settings. No domain model. |
| `Mmorpg.GameService.Accounts.Contracts` | `src/Server/GameService.Accounts.Contracts` | Platform, `Mmorpg.WorldData` for the choices of a look | What the directory and the group know of each other: interfaces and records, no SQL. Also the rate limits of an account, which routes on both sides carry |
| `Mmorpg.GameService.Accounts.Calls` | `src/Server/GameService.Accounts.Calls` | Platform, Accounts.Contracts, `Mmorpg.Server.Common` | The contracts as [calls between two services](#the-calls-between-two-services): their definitions, credentials, routes and clients. No SQL |
| `Mmorpg.GameService.Accounts` | `src/Server/GameService.Accounts` | Platform, Accounts.Contracts, `Mmorpg.Server.Common`, `Mmorpg.WorldData` | Accounts, account sessions, account authentication, login and registration rate limits, Redis session acceleration with the readiness probe of Redis, chat mutes, bans, what [operators](SERVICE_FEATURES.md#operators) see of the players and do to an account, the entry of every character with its unique name and its home, the list and the creation of characters, and the social tickets, block filters, and routes for SocialService |
| `Mmorpg.GameService.Characters` | `src/Server/GameService.Characters` | Platform, Accounts.Contracts | A character's part in the group: ownership, character currency with its ledger and the audit checks of the ledger, character level and experience with the progression metrics, character looks, character ability and action bars, every character's saved place and vitals, and what character select shows of it |
| `Mmorpg.GameService.Placement` | `src/Server/GameService.Placement` | Platform, Accounts.Contracts, Characters, `Mmorpg.Server.Common`, `Mmorpg.WorldData`, `Mmorpg.GameProtocol` for the join proof and the transport key schedule | World definitions, Fleets, Nodes, Shards, worker authentication, the worker registry, SimulationAssignments, the group's copies of the accounts that play there, join tickets, simulation sessions with the lease of their worker runtime, the notes of what changed for workers, the worker appearance, ability bar, and action bar routes, and Development simulation bots. It decides where a character plays right now. |
| `Mmorpg.GameService.Items` | `src/Server/GameService.Items` | Platform, Accounts.Contracts, Characters, Placement, `Mmorpg.WorldData` | The item catalog with item values, tool kinds, and vendor profiles, item state, the item transaction kernel with its item commands including ammunition batches, the worker item route with its operation kinds, corpses, the death partition, Recovery with its expiry, policies, the retention tasks of item history, the audit checks of item custody and history, the stack stress fixtures, and the Development item tools |
| `Mmorpg.GameService.Quests` | `src/Server/GameService.Quests` | Platform, Accounts.Contracts, Characters, Placement, Items, `Mmorpg.Server.Common`, `Mmorpg.WorldData` | The quest catalog that GameService runs, its mirrored revision and quest identities, every character's quest log with its owner and worker reads, and the quest commands with their worker routes, which run in Items' item transaction kernel |
| `Mmorpg.GameService.Economy` | `src/Server/GameService.Economy` | Platform, Accounts.Contracts, Characters, Placement, Items, Quests, `Mmorpg.Server.Common`, `Mmorpg.WorldData` | NPC vendor purchases and sales and gathering yields: their item commands, which run in Items' item transaction kernel, and their operation kinds on Items' worker item route. It owns no table, migration, meter, route, or setting. |
| `Mmorpg.GameService.Operators` | `src/Server/GameService.Operators` | Platform, Accounts.Contracts, Characters, Placement, Items, Quests, `Mmorpg.Server.Common`, `Mmorpg.WorldData` | What an [operator](SERVICE_FEATURES.md#operators) sees of a character, and the orders for it: gold, experience, a level, or items. An order is an item command, which runs in Items' item transaction kernel. What an operator does to an account belongs to Accounts. |
| `Mmorpg.GameService.Content` | `src/Server/GameService.Content` | Platform, Placement, `Mmorpg.Server.Common`, `Mmorpg.WorldData` | Serving the compiled item, quest and ability catalogs and text tables by revision, exactly the files the other modules load, with the content rate limit. It owns no table and reads no text. |
| `Mmorpg.GameService` (host) | `src/Server/GameService` | every module but Accounts, Accounts.Contracts, Accounts.Calls | `Program.cs`, `GameServiceIdentity`, the configuration loader, the composition of the modules, the connection to the directory, the frozen migration history with the baseline migrations and those of the tables that the directory has now, the list of exported meters, and the shipped configuration and content files |
| `Mmorpg.DirectoryService` (host) | `src/Server/DirectoryService` | Platform, Accounts, Accounts.Contracts, Accounts.Calls, `Mmorpg.Server.Common`, `Mmorpg.Server.Telemetry` | [The service of the directory](#the-directory-service): `Program.cs`, `DirectoryServiceIdentity`, its configuration and composition, the connections to the Shard Groups, the import of a game, and the commands of an operator |

"Placement" avoids collisions with World content (`Mmorpg.WorldData`) and with
the simulation process names. "Platform" holds infrastructure plumbing only, so
it never becomes a shared domain kernel.

Module projects import `src/Server/GameService.Module.props`, which gives them
the ASP.NET Core shared framework and the same global usings that the Web SDK
gives the host.

### The Identity Of A Service

Platform never names a service itself. `PlatformOptions.Service` carries a
`ServiceIdentity`, which has no default, so whoever builds the options names the
service: `GameServiceIdentity.Value` in the GameService host,
`DirectoryServiceIdentity.Value` in the DirectoryService host, and an own value in
SocialService, which uses Platform's migration runner, PostgreSQL probe and
orderly stop.

| Value | GameService | DirectoryService | Used for |
| --- | --- | --- | --- |
| `Name` | `GameService` | `DirectoryService` | Health answers, log lines, and error texts |
| `ProcessName` | `Mmorpg.GameService` | `Mmorpg.DirectoryService` | The name of every PostgreSQL connection, which decides which other processes are of the same service, and the command in usage texts |
| `ProjectPath` | `src/Server/GameService` | `src/Server/DirectoryService` | The `dotnet run` command in the advice to migrate |
| `ContractVersion` | `ServiceContract.Version` | `ServiceCalls.Version` | The comparison with the other running processes |
| `ConnectionStringName` | `Postgres` | `Directory` | The setting of its database, `ConnectionStrings:<name>`, so the two services never read each other's |

### Public Surface

A module publishes only its module class, its options with their nested option
records, and its `Contracts` namespace, which for Accounts is the project
`Mmorpg.GameService.Accounts.Contracts`. Items also publishes `ItemsCommandLine`
for the Development item commands, and Characters and Items publish their checks of
the [economy audit](#economy-audit) as `CharactersAudit.Checks` and
`ItemsAudit.Checks`, so the load tool runs the same checks as the service. Accounts
publishes what an operator does with the directory as `ChatCommandLine` and
`DirectoryOperations`, which take the services of the host that runs the command.
`Mmorpg.GameService.Accounts.Calls` is no module, and what a host needs to connect
the two sides is public there: the routes, the credentials with the rule for their
secret, `ServiceConnection`, `ServiceCaller`, `GroupClient` and `DirectoryClient`.
Everything else is internal. Test projects
reach internals through `InternalsVisibleTo` along the dependency direction, as
[Backend Tests](../tests/README.md#internal-access) lists. A module never grants
another module or any production assembly access to its internals.

| Module | Public types outside `Contracts` |
| --- | --- |
| Accounts | `AccountsModule`, `AccountsModuleOptions`, `PasswordHashingOptions`, `RedisAccelerationOptions`, `ChatCommandLine`, `DirectoryOperations`, `HeldCharacter` |
| Characters | `CharactersModule`, `CharactersModuleOptions`, `CharactersAudit` |
| Placement | `PlacementModule`, `PlacementModuleOptions`, `SimulationWorkerCredentials`, `SimulationTopologyConfig`, `FleetBootstrapConfig`, `SimulationNodeBootstrapConfig`, `ShardBootstrapConfig`, `WorldManifestCatalog`, `DevelopmentSimulationBotOptions` |
| Items | `ItemsModule`, `ItemsModuleOptions`, `ItemCatalogSource`, `ItemOperationsOptions`, `NpcItemLifecycleOptions`, `StackStress.StackStressFixtureOptions`, `Development.DevelopmentItemPackageSource`, `ItemsCommandLine`, `ItemsAudit` |
| Quests | `QuestsModule`, `QuestsModuleOptions`, `QuestCatalogSource` |
| Economy | `EconomyModule` |
| Content | `ContentModule`, `ContentModuleOptions` |

Platform is public except its middleware and exception handler.

Items' `Contracts` namespace is the handler API of the
[Items Transaction Kernel](#items-transaction-kernel) for the commands of the
modules above it, and the SPI of its [worker item route](#worker-item-operations).
It holds only what the commands and operation handlers of those modules use:

| Part | Public types |
| --- | --- |
| Entry | `IItemTransactions`, `ItemTransactionRequest<TCommand>`, `ItemTransactionActor`, `ItemTransactionAuthority`, `SimulationItemTransactionAuthority`, `ItemTransactionLiveAccess` |
| Result | `ItemTransactionResult`, `ItemTransactionError`, `ItemTransactionCharacterRevision`, `ItemTransactionContainerRevision`, `ItemTransactionItemRevision`, `ItemTransactionItemChange`, `ItemPolicySummaryResponse` |
| Handler side | `IItemCommandHandler<TCommand>`, `IItemCommandSource`, `ItemCommandRegistration` and `ItemCommandRegistration<TCommand>`, `ItemTransactionContext` with its facets `ItemActorAuthority`, `ItemTransactionLocks`, `ItemStateReader`, `ItemSlotPlacement`, and `ItemChangeJournal` |
| Models | `CharacterLockRequest`, `LockedCharacterState`, `LockedItem`, `LockedItemPolicy`, `ResolvedItemDefinition` |
| Item primitives | `CarriedAcquisition`, `CarriedStacks`, `ItemLineage`, `LineageItems`, `LineageNeedPlan`, `ItemQuantityConsumption`, `ItemPolicyStates`, `ItemPolicySourceKinds` |
| Error codes | `ItemTransactionErrorCodes`, Items' own codes, and `SimulationItemRejections`, their HTTP statuses |
| Worker responses | `SimulationItemOperationResponse`, `SimulationCharacterStateResponse`, `SimulationCharacterStates` |
| SPIs | `IQuestDropDemand` and `IItemCatalogReferences`, which Quests implements, and `ISimulationItemOperationHandler` with `SimulationItemOperation`, which Economy implements |

A member of a published class that only Items uses stays internal: the
context's connection, transaction, and session, the facets' other loads, slot
rules, and item audits, the registration's handler, actor character, retry
flag, and canonical form, every property of `LockedItemPolicy`, and every
property of the other locked models except `LockedCharacterState.CharacterId`
and what a vendor sale reads of `LockedItem`: its id, definition, quantity,
container, equipment slot, and source container type and lifecycle. The
context's actor, the item and policy loads, the vendor profile load, the Bag
contents check, and the mutation scope lock are public for the economy
commands. The constructors of the context, its facets, the journal, and
`SimulationItemOperation` are internal, because only Items builds them. A
command above Items therefore runs no SQL against item tables: it changes items
only through the facets and the item primitives.

### Composition

Each module implements `IGameServiceModule`: a name, the migrations it owns,
the meters it creates, its service registrations, and its routes. The host
exports exactly the declared meters when telemetry export is enabled, as
described in [Monitoring](MONITORING.md). `GameServiceComposition` in the host
builds the modules in dependency order and is shared by `Program.cs` and the
tests, so services register, hosted services start, and routes map in module
order. `DirectoryServiceComposition` does the same for the one module of
DirectoryService, and starts with the same steps where they are Platform's.

The first word of the command line names a command or is a setting. GameService
knows `migrate` and `audit`. It refuses any other word before it reads its
configuration, so a mistyped command never starts a service, and says of
`chat-mute` and `chat-unmute` that they are
[commands of DirectoryService](#the-directory-service).

GameService starts in this order:

1. Load configuration sources, then validate every option set
   (`GameServiceConfiguration.Load`), and configure telemetry export.
2. Set Kestrel's request limits from the `Http` section and the item operations
   options, and the host's shutdown timeout, as
   [Request Limits](SERVICE_FEATURES.md#request-limits) and
   [Orderly Shutdown](SERVICE_FEATURES.md#orderly-shutdown) describe.
3. Register Platform, the host services, each module, and the directory, whose
   contracts are all calls of one `DirectoryClient`, then check that every
   single-implementation SPI has exactly one implementation. Nothing connects to
   the directory before the first call, and neither the start nor readiness makes
   one, so a group starts and stays ready while DirectoryService is down.
   Characters loads
   the appearance content and the
   [progression rules](../content/README.md#progression-rules) here, and
   Content reads every file it serves; each refuses to start on a missing or
   invalid file, as [Content Files](SERVICE_FEATURES.md#content-files)
   describes for Content.
4. Build the pipeline: the forwarded headers of trusted proxies, when any are
   configured, the API pipeline (response headers, correlation id with the
   client's address, exception handler, status pages, no-store responses),
   authentication, authorization, and the in-process rate limiter, which runs last
   so the account limits know the account. Routing stays implicit, so it runs first
   and the endpoint is known to the rate limiter and the sensitive response
   middleware. DirectoryService has the distributed authentication rate limiter
   between the API pipeline and authentication.
5. Prepare the database through `ServiceDatabaseInitializer`. When
   `Database:RunMigrationsOnStartup` is true, apply the merged migration
   history and run every `IDatabaseSeeder` in module order, as the `migrate`
   command does. When it is false, plan both and refuse to start when a
   migration is pending, a seeder would change something, or the database
   cannot be read, as [Running Migrations](#running-migrations) describes. A
   start with unchanged content reads no table that grows with players. The
   seeders, in module order:
   - Characters' `CharacterAppearanceVerifier` refuses to start when
     `content/characters/appearance.json` no longer offers what a stored look
     names, so such a content change needs a data migration first. It reads
     the looks only when what the storage rule reads changed, as a
     [data step](#data-steps). It covers the characters that live in the group and
     the packages that the group keeps. The look of a character without a home is
     in the directory, and [its first move](#moves) checks it.
   - Placement's `SimulationTopologySeeder` mirrors the World definitions and
     ensures the configured Fleets, Nodes, and Shards, and writes only a row
     that differs from the configuration.
   - Items' `ItemsDatabaseSeeder` has Quests check the item references of the
     quest catalog through `IItemCatalogReferences`, which needs only the quest
     catalog that Quests loaded at registration, refuses an item that requires a
     level above `ICharacterProgression.MaximumLevel` (S84), then mirrors the item catalog
     and recomputes the carry state of every character when the catalog
     revision changed, as a data step.
   - Quests' `QuestCatalogSeeder` refuses a quest whose minimum level is above
     `ICharacterProgression.MaximumLevel` (S85), before it reads the database,
     then mirrors the quest catalog's revision and
     quest ids and refuses to start when a quest left the catalog without being
     retired, a retired id returns, or a quest that characters have active was
     retired or changed its steps or objectives. The revision covers every
     quest id, fingerprint, and retired id, so an unchanged revision is neither
     checked nor written. It reads only quest tables, so it needs nothing that
     Items' seeder mirrors.
6. Run a `--dev-items-*` command through `ItemsCommandLine` and exit, if one is
   given. Hosted services never start in that mode.
7. Map the health routes, each module's routes, then the calls of the directory,
   and run. Items' worker
   item route first builds its handlers of the other operation kinds and
   refuses to start when two handlers share a kind or one takes a kind that the
   route runs itself, as [Worker Item Operations](#worker-item-operations)
   describes. Hosted services start in module order; Content's `ContentRevisionCheck` refuses to start when
   the item or quest catalog it serves is not the revision that Items and Quests
   mirrored, and is skipped with a warning when the database cannot be read.

`GameServiceTestComposition` in the GameService test kit,
`tests/Testing/Mmorpg.GameService.Testing`, builds the same production service
graph for tests with a test-owned data source, Redis acceleration disabled, and
no module background services. Integration tests, the API test hosts, and unit
tests that need a real service instance use it, so constructor changes stay
inside the modules. [Backend Tests](../tests/README.md) describes how a test
gets the directory beside it.

## The Directory Seam

The [scaling design](SCALING_DESIGN.md) splits the game into one directory and
many Shard Groups. The directory is DirectoryService, and a Shard Group is
GameService with its workers. The live game has one group.

### Two Sides

Accounts is the directory. Characters, Placement, Items, Quests, Economy,
Operators and Content are the group. Platform belongs to neither. Each side has a database that
only its own processes use.

| | Directory | Group |
| --- | --- | --- |
| Tables | `accounts`, `account_sessions`, `account_characters`, `account_notes`, `account_plays`, `account_character_previews`, `character_moves`, `character_holds`, `closed_databases`, `retiring_shard_groups`, `shard_group_contacts`, `shard_group_reports`, `social_tickets`, `social_block_filters`, `social_account_changes`, `account_bans`, `operator_actions` | Every other table except `schema_migrations` |
| Routes | `/api/accounts/*`, `/api/characters` (list and create), `/api/character-appearance`, `/api/shards`, `/api/shards/{shardId}/join`, `/api/social/tickets`, `/internal/social/*`, `/internal/directory/*`, `/internal/operator/players/*` | Every other route, also the content, `/internal/group/*`, and `/internal/operator/*` for characters and orders |
| Decides | Who logs in, which login counts, bans, mutes and block filters, which characters an account has, their unique names, where their home is, and which one character plays | Everything about play, also when a [play](#plays) is over |

Neither side names a table of the other in a statement or a foreign key, and
neither side's project references the other's. They meet in one project,
`Mmorpg.GameService.Accounts.Contracts`, which holds interfaces and records and
no SQL. The directory implements some of the interfaces and the group the
others. In the other service each of them is a
[call](#the-calls-between-two-services).

| Contract | Implemented by | What it is for |
| --- | --- | --- |
| `IAccountDirectory` | Accounts | The questions of a group: the facts of accounts, their usernames, and the logins that play right now. Also where it reports the previews of its characters |
| `IAccountLogins` | Accounts | Whose login a token is, for [a request that a client sends to the group](#the-login-of-a-request-to-a-group) |
| `IDirectoryShards` | Accounts | Where a group reports its Shards for [the Shard list](#the-shard-list) |
| `IGroupNotes` | Placement | Stores what the directory [notes](#notes-to-a-group) about an account: a login that ended, a mute, a block filter |
| `IDirectoryNotes` | Accounts | Where a group asks for the notes that it missed, and confirms them |
| `IGroupPlays` | Placement | What the group does with the [plays](#plays) that the directory gives it: issues a join ticket, ends one that is not in the World, and ends a player's connection |
| `IDirectoryPlays` | Accounts | Where a group reports which plays began and ended |
| `ShardGroups` | The host of DirectoryService | The Shard Groups that the directory knows, each with the contracts by which it is reached and the address where players reach it |
| `IGroupShards` | Placement | Which Shards of the group answer. Only the directory of the release before asks |
| `AccountRateLimits` | Each host | The limits per account of the routes on both sides, which `AddAccountRateLimits` registers once for a process |
| `IGroupCharacters` | Characters | Says which looks character creation offers, checks the look of a new character, says what it starts with, and shows the characters that live in the group |
| `IGroupMoves` | Characters | The group's steps of a [move](#moves): describe, check, seal, cancel, unpack and confirm. For [the opening check](#the-opening-check), what the group has of a character, and taking an older home of it out of the game |
| `IGroupItems` | Items | For the opening check: which items here have moved between groups, what is in a package, and taking older copies of items out of the game |

### The Calls Between Two Services

`Mmorpg.GameService.Accounts.Calls` carries the contracts over HTTP between
[DirectoryService](#the-directory-service) and the GameService of each group. The
tests of plays, moves and the opening check run over it too.

- **One definition per call.** `GroupCalls` and `DirectoryCalls` name the path,
  the shapes, the repeat rule and the time limit of each method, and both ends
  use the same definition. The path is `/internal/group/<contract>/<method>` or
  `/internal/directory/<contract>/<method>`. A test fails when a method of a
  contract has no call, or when a call reaches another method.
- **No answer means that nobody knows.** A lost connection, a timeout after 10
  seconds (15 for a batch of plays to settle or report, 60 for the older item
  copies that the opening check sets aside), an error, a refusal, and a body
  that cannot be read are the same to the caller. The directory gets
  `ShardGroupUnavailableException`, and a group gets a 503 with
  `directory_unavailable`, or `directory_closed` when the directory says that
  it is closed. The reason is in the log of the caller and never in the text
  that a player sees.
- **An answer that says "none" is still an answer.** Every body names the
  version of the calls and the value, so an empty body or one from something else
  is never read as "the character does not live here". Only the calls whose
  contract allows it may answer "none" (`MayAnswerNone`).
- **Only a join is never repeated.** `ServiceEndpointHandler` may send any other
  call once more to another process of the service.
- **Each group has a secret of its own**, in the headers `X-Shard-Group-ID` and
  `X-Shard-Group-Secret`, in both directions. The directory takes the group from
  the credentials and never from the body. A group accepts only its own id, so a
  wrong address never reaches the wrong group.
- **A group reaches only its own players.** The directory answers about an
  account when one of its characters lives in the group or has an open play
  there. A preview counts only for a character with that home, and a play that
  the directory did not give to the group is taken only for one. Anything else that
  a group says changes nothing. The exception is
  [the login of a request](#the-login-of-a-request-to-a-group), whose token is the
  proof: every group may ask whose it is, and the question counts as activity of
  the login. `OwnShardGroup` holds the id of the group that the service is.
- **An answer about several plays may leave some out**, because the group could
  not settle them now. The sweep asks about them again later. The opening check
  asks again at once, and the databases stay closed when nothing new comes.
- **A group that hangs costs no other group its answer.** A reported play may
  need to know how another play of the account stands. The directory waits 3
  seconds for each such answer and 8 for one report, and the group reports the
  rest again.
- **Another version of the calls is refused** with `409`
  `service_contract_mismatch`, and the caller reads it as no answer. The version is
  in the header `X-Directory-Contract`, and `ServiceCalls.Version` follows the
  rules of `ServiceContract`.
- **Nothing outside reaches `/internal/*`.** The public entry answers `404` there,
  as [Deployment](DEPLOYMENT.md#ports-and-what-faces-the-internet) describes, and every call still
  needs its credentials.

### What A Side Keeps Of The Other

- **The group keeps a copy of what it must know about an account that plays
  there**, in `simulation_accounts`: when the account was created, its chat
  mute, and its block filter with its revision. The join brings the facts from
  the directory, and every later change brings them again. A ticket consume, a
  registry heartbeat and an item operation therefore ask nothing of the
  directory. The row is also what the group locks where it locked the account.
  The facts carry `facts_revision`, which the directory raises with every change,
  so older facts never replace newer ones.
- **The group remembers which logins ended**, in `simulation_ended_logins`, and
  issues no ticket for one of them.
- **A simulation session knows by itself how its login ended.** The mark of an
  ended login holds the reason, so no gameplay statement reads
  `account_sessions`.
- **The directory keeps an entry for every character** in `account_characters`:
  id, account, unique name, home group and home number. The group's
  `characters` row keeps the account, the name and the home number as its copy.
  A new character has no home, which is number 0, until its [first
  move](#moves). Every character from before has the home `group-1` with number 1.
- **The directory keeps the last preview of every character** in
  `account_character_previews`: level, look, equipment and gold. Character select
  asks the homes, all at once and for two seconds at most, and shows the last
  preview of a home that does not answer. A home reports the preview when a play
  ends, and character select stores each answer. The preview from the higher home
  number counts, and of one home the one that it read later.
- **The directory keeps an entry for every play** in `account_plays`, with the
  login and the Shard's display name. Whether a login may end by the clock,
  whether it may be deleted, and where a player is online are therefore
  questions to its own table.
- **An id across the seam is only an id.** `item_operations.actor_account_id`,
  the account of a character, a ticket, a session and a play, and the login of a
  ticket and a session have no foreign key.

- **The directory keeps the last report of every group** in
  `shard_group_reports`: its Shards and its session lease, for [the Shard
  list](#the-shard-list).
- **The group keeps the login of an open play** in `simulation_plays`: its id and
  the hash of its token, which the order of each ticket brings.

### The Shard List

Every process of a group reports the group's Shards to the directory when it
starts and then every 5 seconds: status, players and room, as the client sees
them, and how long a [session lease](SERVICE_FEATURES.md#the-session-lease-of-a-worker)
lasts. The directory stores the last report of each group and answers
`GET /api/shards` from it, so the list is a few seconds old and costs the group
nothing when many players read it.

- **A group that has been silent for 15 seconds** has all its Shards shown as
  offline. They stay in the list, and a join there says that the Shard does not
  answer, not that it does not exist.
- **The address of a group is the directory's own setting**,
  `ShardGroups:<group-id>:PublicAddress`, whatever the group reports.
  `gameServiceAddress` names it for each Shard, in the list and in the answer of a
  join: an address, or a path below the address that the client uses for the
  directory. `/` is that address itself.
- **The join finds the group of a Shard in the reports.** While the directory
  knows only one group, it asks that one about every id without them. An id that two
  groups report belongs to the first one, by the id of the group. That is a mistake in
  the settings: DirectoryService logs it once as an error, and the alert `ShardInTwoGroups`
  fires.
- **A group that is [emptied](#removing-a-shard-group) is not in the list**, so nobody
  chooses it.
- **The lease says when a silent group has lost its player**, as
  [Plays](#plays) describes. A group that never reported one keeps its players.

A report may come while the directory is closed, because it names no player.
`ShardReportIntegrationTests` covers the list.

### The Login Of A Request To A Group

A client also sends requests straight to the group, such as opening the bank at
character select. Only the directory knows whose login a token is, so the group
checks it there, with the hash of the token:

| Request | How the group knows the login |
| --- | --- |
| A `GET` | From a good answer that the directory gave this process at most 10 seconds ago, counted from the question. Else from the group's own tables when the player is in the World: the open play has the hash, and the simulation session has the same login, which has not ended. So whoever plays can read items, bank and quests while the directory is gone. Else it asks the directory |
| Every other method | It always asks the directory |

An answer that the login is over is never kept, and it removes the one that a
read would still have used. While the directory does not answer, the request gets
`503` `directory_unavailable`, and `directory_closed` while it is closed. It is
never `401`, because the client would log the player out. Every question that
reaches the directory counts as activity of the login, as a request to the
directory itself does.

The policy of these routes is `GroupAccountSession`, and that of the directory's
own routes `AccountSession`. `DirectorySeamTests` fails for a route with the
policy of the other side, and `GroupLoginIntegrationTests` covers the check.

### Notes To A Group

When a login ends, or a mute or a block filter changes, the directory commits
the change together with a row in `account_notes` for each Shard Group where the
account has an open [play](#plays), and then tells those groups. Another group
needs none: a later join brings it the facts and a login that counts.

1. After its commit, and without a connection, the request that made the change
   sends the notes and waits at most 2 seconds for the group. A login or logout
   has given back its
   [slot](SERVICE_FEATURES.md#redis-account-session-acceleration) by then. The
   caller gets the same answer whether the group answered or not.
2. The group stores the notes in one transaction. It renews its copy of the
   account when the facts are newer, remembers the ended login, uses up that
   login's ticket, marks its simulation session, and notes the session for its
   worker.
3. The directory deletes the notes that the group confirmed.

Every process of a group also asks every 10 seconds for the notes that wait, and
stores and confirms them the same way, one account at a time and at most 2
seconds each, so a player whose row is held hardly delays the others. A note
holds only what it is about. The facts are read when it goes out, so a late one
brings the newest.

| What goes wrong | What happens | Who finishes it |
| --- | --- | --- |
| The process stops before its commit | Neither the change nor the note exists | The player or the administrator tries again |
| The process stops after its commit, or the call is lost | The change counts in the directory. In the group the old login can still play and a muted player still chat | The group, within 10 seconds |
| The group stops before its commit, or takes more than 2 seconds | As above | As above |
| The answer or the confirmation is lost | The group has the note, and gets it again | The group, which changes nothing the second time |
| Two notes overtake each other, or one comes twice | The higher `facts_revision` stands, and the mark of an ended login keeps its first time and reason | Nobody has to |
| A note comes before the join of its login | The group remembers the ended login and refuses the ticket | Nobody has to |
| Two processes fetch the same notes | Both store them, one after the other, and each confirmation passes by what the other one deletes | Nobody has to |

So a login elsewhere ends the old one at once, as before, and within about 20
seconds when the call was lost: 10 until the group has asked and 10 until the
worker's next [registry heartbeat](SERVICE_FEATURES.md#session-changes).
`AccountNoteIntegrationTests` loses the request and the answer of every kind of
note, repeats them and changes their order.

### Plays

A play is one visit of one character to one Shard, from the join until the body
leaves the World. The directory opens it, because it alone knows every character
of the account. The Shard's group ends it, because it alone knows whether the
character is in the World. An account has one open play, and so has a character,
which two unique indexes hold.

**A join** is one transaction of the directory and one of the group:

1. The directory locks the account, checks the login, the character and the open
   plays, and writes the play. It commits before it asks anyone.
2. It sends the group an order with the play, its number, and the
   [facts of the account](#what-a-side-keeps-of-the-other). The group checks the
   versions and the room, stores the order and the ticket, and answers.
3. The first order of a play that the group refuses leaves nothing behind: the
   directory deletes the play again.

A reconnect, and a join whose ticket was not used, go on with the open play and
raise the number of its order. The group takes only an order with a higher
number than the last, so one that comes late or twice changes nothing.

**When another play is in the way**, the directory asks that play's group to
settle it. The group ends every play whose character is not in the World,
together with its tickets, also a play that it never heard of, so an order that
is still on its way finds it ended. Such an order uses up the tickets of its own
play only, because the join that ended it may have a ticket already. A play that
is in the World stays, and the join answers `account_character_already_active` or
`character_already_active`. The question carries the number of the last order that
the directory knew, and the group leaves a play alone that a later order renewed.
A question that comes late therefore never takes away a newer ticket.

**Of two joins at once** the later one wins. A join whose new play was ended before
its order arrived gives up with `account_character_already_active`, because the join
that ended it goes on. If it began again, the two would end each other's plays until
both had given up.

**A play ends** in the statement that releases its simulation session: the
trigger `follow_simulation_session` ends it whoever releases the session, so no
release can forget it. The group's process then reports it at once, and every
process of the group repeats every report that the directory has not taken every
10 seconds. A play is reported when it began, when another login took its session
over, and when it ended. A report carries the whole state of the play and an
ended play stays ended, so reports may come twice and in any order.

SocialService hears of a player's place from the directory, which notes the
account in `social_account_changes` in the transaction that stores such a
report. The directory confirms a report only when it stored it: one that meets
another transaction that is storing the same play comes again.

| What goes wrong | What happens | Who finishes it |
| --- | --- | --- |
| The process stops before the play is committed | Nothing happened | The player tries again |
| It stops after that, or the order is lost | A play without a ticket is open. The player is told to try again | The next join goes on with it, or settles it at once for another character. Otherwise the sweep, within 70 seconds |
| The group's answer with the ticket is lost | As above, with a ticket that nobody can use | As above. The next order uses the ticket up |
| An order comes after the play was settled, or twice | It is refused, or changes nothing | Nobody has to |
| The process stops after a release, or the report is lost | The World and the group are right. The directory still has the play | The next join of the account settles it. Otherwise the report is repeated within 10 seconds |
| Two processes report or settle the same play | Both come to the same result | Nobody has to |
| A worker is gone for longer than its [lease](SERVICE_FEATURES.md#the-session-lease-of-a-worker) | Its characters are out of the World, and their sessions are still open | Any process of the group releases them within 10 seconds, which ends their plays, or the next join of the account does |
| The group does not answer | The join answers `503` `shard_group_unavailable`, and the client tries a reconnect again by itself | The player, when the group is back |
| The group of the Shard answers, and the one where the character lives does not | The join answers `503` `character_unavailable`. The account's other characters can play | The player, when the group is back |
| The group of the Shard stops answering before the character came to it | No move is open and the character's home is not that group, so the group can have nothing but a kept place. The next join of the account ends the play in the directory and goes on, also with the same character. The join that opened the play looks once more whether it is open before it asks for its ticket, and otherwise answers `account_character_already_active` | Nobody has to. The place runs out after 60 seconds, and until then the group refuses to seal the character if it came there meanwhile |
| The group does not answer for longer than the lease that it [reported](#the-shard-list) and 20 seconds more | The account's other characters may play again. The play is left behind, and its own character stays with it, because only the group knows what became of it | When the group answers, the sweep ends the connection there as a login elsewhere does |

**The sweep** runs in every process of the directory every 10 seconds. It
settles the plays whose last order is more than 60 seconds old and that never
began, and those that were left behind. Every ticket lasts shorter than those 60
seconds, which the start of GameService checks. An open play also holds its login
past its end, so a login whose time ran out can still ask for its character but
never makes an unfinished play last longer.

**The silence of a group begins anew when a DirectoryService starts.** A directory
that was down heard nothing from any group, so its start counts every group as
heard from now, and nobody's play is left behind because the directory was away.

**A play that the directory does not know** is taken over from the report when
its character lives in the group. That is how a directory that went back in time
hears of those who play. When the account has another open
play, that one is settled first. If it is in the World too, the reported one is
left behind, and while its group does not say how it stands, the report waits.

`PlayIntegrationTests` runs the directory and two groups on a database each and
joins them by a line that a test can cut: before a request arrives, and before
its answer does.

### A Group That Does Not Answer

Several groups share one directory, so a group that is down or hangs must cost only its
own players something. Every call to a group has a time limit, 10 seconds for most, and the
directory never waits for one group before it turns to the next:

- **The rounds that run every 10 seconds**, the sweep of plays, the resume of moves and
  the confirmations, handle all groups at once. The next round begins on time and leaves out
  only what an earlier one still works on.
- **SocialService's exchange** takes the online Shards from the last [reports](#the-shard-list),
  not from the groups.
- **Character select** asks all homes at once, for two seconds at most.
- **The looks of a new character** and the check of them can come from any group. The
  directory asks the first group, and the next one too when no answer has come in two seconds.
  The first answer counts.

### Moves

A move brings a character to a home. The directory leads it and each step is one
transaction of one side with the id of the move as its key, so every step may be
repeated and whoever finds an open move can go on with it. The live game has one
group, so its only moves are the first ones of new characters. The tests move
characters between two groups with a database each.

**A new character** is born in the directory alone, in one transaction: its id,
its unique name, its look and a preview, and no home. The group only checks the
look before that and says what a new character starts with. Its first move is the
one that every character makes:

| Step | Where | What the transaction does |
| --- | --- | --- |
| 1. Start | Directory | Locks the entry, checks that no move is open, gives the character its next home number, and writes the move in `character_moves` |
| 2. Unpack | Group | Stores the package in `character_arrivals` under the id of the move, and creates the character with its look, its starting items and its starting gold |
| 3. Switch | Directory | Writes the home, its number and the preview, and ends the move |

The package of a first move is the look that the character was created with. It
has a format version, and a checksum over the exact text. A group that cannot
read the format or does not offer the look refuses the move. It stores the
refusal for good, so the same move can never arrive later. The join answers
`409` `shard_not_updated`, and the next move gets a new number. A home number is
never given twice.

**The first join picks the home.** The group checks everything that it checks of
any join and keeps a place for the character in `simulation_plays`, for a minute
at most, because a ticket needs a character. Then the character moves in, and the
same order without the reservation gets the ticket.

**While there is one group there is nothing to pick**, so the character gets its
home right after its creation, in the same request.

| What goes wrong | What happens | Who finishes it |
| --- | --- | --- |
| The process stops before the birth is committed | Nothing happened, and the name is free | The player tries again |
| It stops after that, or the group does not answer | The character exists, with its name and its look. Its creation succeeds | The next join, or the resume below |
| The answer of the unpack is lost | The group has the character and the directory does not know | The same. The group answers a repeated unpack with the character as it is now, also when the row of the arrival is deleted, because the character then has the home number of the move |
| Two joins, or a join and the resume, bring the character at once | One move is open for each character, so both go on with the same one | Nobody has to |
| The Shard is full, or the versions do not fit | The group refuses before anything moves | The player picks another Shard |
| The content of the group lost the look that the character was created with | The join answers `409` `shard_not_updated`, and GameService logs the character and the reason as an error at every attempt. Its name and its entry stay | Whoever changes the content, by putting the look back. The next join then moves it in |

**The resume** runs in every process of the directory every 10 seconds. It goes on
with every move that is older than 10 seconds, and while there is one group it
also gives a home to every character that has waited that long for one.

`FirstJoinIntegrationTests` loses the request and the answer of every step,
repeats them, and lets joins of one character to both groups meet.

**A character that lives in another group** moves when it joins a Shard of this
one. The join first keeps a place for it, as for a new character. Then:

| Step | Where | What the transaction does |
| --- | --- | --- |
| 1. Describe | Source | Reads what the character needs: the format of its package, its look, every item and quest that it has with the fingerprint of its structure, and how much it wears in each slot |
| 2. Check | Target | Says whether it offers all of that. Otherwise the join answers `shard_not_updated` and nothing has happened |
| 3. Start | Directory | Locks the entry, checks that the play still wants it and that no move is open, counts the moves of the last 10 minutes, and writes the move with the next home number |
| 4. Seal | Source | Locks the character, checks its home number and that it has no session and no open play (a kept place whose time is out does not count), packs its rows into `character_departures`, deletes them, and marks its row as moved away |
| 5. Unpack | Target | Stores the package in `character_arrivals`, checks it again, creates the same rows, and counts them |
| 6. Switch | Directory | Writes the home, its number and the preview, and ends the move |
| 7. Confirm | Source | Learns within 10 seconds that the package arrived. Only a package that arrived is ever deleted |

Steps 1 and 2 change nothing. They keep a character where it is when the versions
of two groups differ.

**The package** holds the rows of every table that moves, as the tables have them,
with the same ids, and the level, experience and gold of the character. It has a
format version and a checksum. `ICharacterPackagePart` is how a module says which
of its tables move, which of their columns, and which catalogs they name. Three
modules have one: Characters, Items and Quests.

- What is computed is computed again where the character arrives: its carried
  weight, and the steps of its quests that were done under another version of the
  quest.
- Its item state gets the next revision, and every item counts the move in
  `move_count`.
- Gold leaves with a ledger row `transfer_out` and arrives with `transfer_in`.
  Items do the same in the item journal. The id of the row is the id of the move,
  so each side's books stay complete.
- The row in `characters` stays behind with its name and look, for the corpses
  and the history there. `moved_away_at` says that it lives elsewhere, and
  `CharactersSql.ActiveCharacters` leaves it out.
- The catalog seeders of items and quests and the look check at startup read the
  kept packages like the rows of a character that lives there, and a group takes a
  character back under every release that they let through. A release therefore
  never keeps one from coming home.

**What says that a move is over** is a row of the group for each move: a departure
that was sealed, refused or cancelled, or an arrival that was unpacked or refused.
Whoever stores it does the work in the same transaction, and everyone after it gets
the same answer. Rows of moves that happened are trimmed, because the home number of
the character answers after that. A row that says no stays for good, because
nothing else would stop a call that comes a year late.

| What goes wrong | What happens | Who finishes it |
| --- | --- | --- |
| Anything before the start | Nothing happened | The player tries again |
| The process stops after the start, or the seal is not answered | The join answers `503`. The character is sealed or not, and only its group knows | The next join goes on. When nobody joins, the resume cancels the move at the source: a character that was not sealed stays, and one that was goes on to the target |
| A seal comes after its move was cancelled | It is refused | Nobody has to |
| The unpack is not answered | The character is in its package, or in the target already | The next join or the resume repeats it |
| The process stops before the switch | The target has the character and the directory does not know | The same. A repeated unpack answers with the character as it is now |
| The target refuses after the seal, because it was updated meanwhile | The directory ends the move and starts one home in the same transaction, with the same package | The same request. When it stops, the resume |
| The home cannot take it back either | The move stays open, and the package is kept. Other characters go on | The resume, every 10 seconds, once the group offers what is missing |
| The package is damaged on its way | The call fails and stores nothing | The next attempt sends the stored one |
| A group fails at one move every time | The move stays open, and the package is kept. Other characters go on, and the opening check waits for it only when no group has the character. Only a group that does not answer ends the round for its characters. Emptying a group stops after 100 such moves in a row | The resume, every 10 seconds, once the cause is gone. Each attempt logs a warning |
| A process hangs while another one finishes its move, and the character has gone on since | The group answers that the character has left again, or repeats its refusal. The late process stops there and never brings its old package along | Nobody has to |
| A join to another group while a move is open | The open move is cancelled when the character has not left. Otherwise it arrives first | The later join. The earlier one is told that another join replaced it |
| A login ends the join in the middle | The character finishes its move, and the old login gets no ticket | The next join of the new login |

A character leaves a group at most 10 times in 10 minutes. More than that answers
`409` `character_move_limit`. A change of Shard inside a group is no move.

**Requests to the old home.** The client reads its items at character select and
the server accepts item operations for a character outside the World. A group that
the character has left answers both with `409` `character_moved`, so the caller
looks up the home again. A request from before the move that reaches a group where
the character lives again names an old revision of its item state, which every move
raises, and gets `item_state_conflict`. It needs no home number for that, so
clients of every version are safe.

**Speed.** A join with a move makes eight transactions more than one without:
the six steps before the confirm, one that reads where the character lives, and the
second order for the ticket. A join without a move makes none more, because the admission of a join reads
the home anyway. Between the services a join is one call to the group, and a join with a
move is six: two questions before the move, the seal, the unpack, and the order for the
ticket before and after. A seventh ends the unused ticket that the player still has in
the other group, which every join below had. Measured on 2026-12-25 on the development
machine, with DirectoryService and the GameService of two groups as processes of their
own, their databases in one PostgreSQL container, characters with 54 items, whose
package has 37 kB and takes 9 kB in its row, and 100 joins for each value:

| Joins | With a move, median and p99 | Without, median and p99 |
| --- | --- | --- |
| One at a time | 84 and 155 ms | 9 and 15 ms |
| Twelve at once | 110 and 174 ms | 25 and 48 ms |
| One at a time, with 90 ms for each call between the services | 870 and 931 ms | 121 and 138 ms |
| Twelve at once, with 90 ms for each call between the services | 874 and 915 ms | 122 and 140 ms |

The limit is two seconds at p99, so a group on another continent fits. The first moves
of new processes took up to 0.4 seconds, and up to 1.3 with the delay. A move works with
the whole package on both sides, so it feels a busy computer more than other calls:
beside a video render that used 11 of the 24 processors, one at a time took 357 ms in the
median instead of 84. `MoveStatementTests` pins the round trips of
each step to the group's database, seven for a seal and ten for an unpack, and fails
for a statement that no index serves.

**Tests.** `CharacterMoveIntegrationTests` loses each request and each answer,
sends every call again late, also after retention, lets joins, logins, cancels and
two resumes meet, lets a process hang until its character has moved on, damages
packages, changes both groups during the move, and gives each side one connection.
Every test compares every row of every table that moves, in both groups, and audits
both economies. `CharacterTableTests` fails for a table that holds something of a
character without an answer to whether it moves, and for a column of a moving table
that the package leaves out.

### The Opening Check

A database that went back in time knows an older game than the others. Whoever
moved in the seconds that it lost is then in two groups or in none, and so are
the items. The opening check brings the databases together again before anyone
plays. [Backups And Restores](SCALING_DESIGN.md#backups-and-restores) holds the
rules that it follows. The [commands of DirectoryService](#the-directory-service)
run it and release a held character, and [Restoring A
Database](#restoring-a-database) has the steps around it. A game with one group needs
it too, because its directory and its group are two databases.

**Closed.** `closed_databases` names what may be behind: `directory`, or the id of
a group. It is written before a process uses the restored database: into the
restored directory itself, or into the running directory before a group is put
back. While a name is there:

| Closed | What does not work |
| --- | --- |
| The directory | Everything that asks it: logins, character select, joins and the questions of the groups. They answer `503` `directory_closed`, as when the directory does not answer, so no client is logged out and no worker ends a session. Players in a World play on |
| A group | A join to it answers `503`. Its players leave the World |
| Any of them | No character moves between groups, so a join that needs a move answers `503`. A character that lives in an open group joins there, and a new one is born into an open group |

`DirectoryDoor` asks this for every question of a group about play, and the two
authentication handlers for every request of a player and of SocialService. The
round that settles unfinished plays waits, and the command that mutes a player
refuses. A process starts as usual, because the check needs one. A
process goes on with an answer for a second, and with the last one while the
database does not answer, so nobody queues at the door. A join and the start of a
move read the table in their own transaction, and the check begins by locking
`character_moves`, so it sees every move that began before the closing.

**What it does.** `OpeningCheck.RunAsync` goes over everything once and corrects,
then goes over everything again with the same code and corrects nothing. It opens
the databases only when the second pass finds nothing. It may stop anywhere, run
again, and run in two processes at once. While a character or a play is not yet
where it belongs, the first pass leaves the logins, the facts and the items as they
are: it would take the login of a player that the directory does not know yet for
an idle one, and take the items from a character before they were compared.

A group that the settings lack is never asked, so all its characters would look lost.
Each pass, and the audit, therefore first reads every group that the directory's
database names: the closed ones, the homes of characters, the groups of moves and plays
that have not ended, and every group that was ever heard from. When the settings lack one
of them, the check names it and does nothing else: nothing is corrected, nobody is held
and nothing opens.

Each closing has an id, and a database that is closed again gets a new one. The
check reads something, asks whether the same closings still stand, and only then
corrects it. A correction that names what it saw, such as a home number, a move or
the attempt of a play, changes nothing once that is no longer so. The others, which
end logins, take in facts, hold characters or open the databases, hold the rows of
the closings in their transaction. So a check that another one overtook changes
nothing for players who are back, and nobody opens a database that was closed again
after the check looked.

| Part | What it decides |
| --- | --- |
| Players | Everyone in a closed group is disconnected, and the group opens when the last one is gone. A play that the directory lost, in a group that did not go back, is taken in again |
| Characters | `CharacterJudge` picks the home, from what every group has of the character. The highest home number that somebody really has wins. Of a home and a package of the same group and number the group has only one. The directory's entry is corrected to it. A package that wins is unpacked, by an ordinary move with a new home number. A character that is nowhere and never left its first home is born again |
| Logins | When the directory went back, every login ends except those that play in a World. A login that such a player has and the directory lost gets a row again that nobody can log in with. A login that a group heard the end of ends again, also while its body is still in the World, and so does every login that such a login had replaced |
| Facts | When the directory went back, it takes a mute or a block filter that a group knows better, with the group's number, and gives the next facts a higher number than any that a group has seen. A block that no group heard of comes from SocialService at the player's next connection |
| Items | Every item counts its moves in `move_count`. The copy with the highest count wins, and an [end record](#item-ends) wins over a living copy with the same count |
| Amounts | Gold and stacks cannot be followed one by one. A character that arrived with a package that its old group no longer remembers sending is compared with the last package that a group remembers |

**Nothing is deleted.** An older home of a character is packed into
`character_departures` as set aside, and an older copy of an item goes to
`set_aside_items`, with everything that its row had. What is in a bag that is set
aside goes to its owner through Recovery, or stays in the corpse where the bag lay.
Only databases that are closed lose anything that way, with one exception: a
package from a group that went back can bring an older copy to an open group, where
it is set aside after it arrived.

**Held characters.** What the check cannot decide holds one character, and
everyone else plays. `character_holds` says why, with what differs:

| Reason | When | Until it is released |
| --- | --- | --- |
| `amounts_differ` | It arrived with other gold, other stacks or without an item that its old group remembers | It cannot join: `409` `character_closed`. Whoever plays it is disconnected, and the databases open when it has left the World |
| `character_missing` | No group has it, and it had moved before | The same |
| `package_outdated` | Its package holds an item that a group has a newer copy of, and no group can take the package now | The same, and the package stays where it is. Support puts the item right first, because nobody compares it afterwards |
| `character_unknown` | A group has it and the directory has no account for it, because the account was created in the lost seconds | Whoever plays it is disconnected as well. Its name stays taken, for support to connect it to a new account by hand |

A hold is released with a note, as [Restoring A Database](#restoring-a-database)
describes. The row stays, so the same difference never holds the character twice. A
character that is still missing or unknown at a later check is held again. Held
characters can still be seen at character select, and their items there can be moved.

**What stops the opening.** The check names each of these, and the next run finds
whether it is over:

- The settings lack a group that the directory's database names.
- A group, or the session cache in Redis, does not answer.
- Players are still in a closed group, or a held character is still in a World.
  They leave when their sessions run out.
- A character plays in an open group, and the directory still has its older home,
  because the closed group there has not let it go. The player stays in the World
  and keeps the login.
- A database was closed again meanwhile.
- One character has the same home number in two groups, an older home is in a group
  that nobody closed, or one item has the same count in two groups. No lost seconds
  explain these, so the check touches none of them.

A package that its group cannot take now, because the group runs a release that
does not know an item in it, stops nothing by itself. The character waits as it
does while the game is open, and arrives when the group can take it. The check
compares the items of the package, because nobody does later.

**What is lost** is what only the lost seconds held: an account that was created
then, an item that was found then. An item that ended in them exists again, once.

`AuditAsync` is the second pass alone. It is the audit across the groups, which
`opening-check --audit` runs, and every move test ends with it. In a game that is open
it can name a character or an item that is just moving.

`OpeningCheckIntegrationTests` puts each of the three databases back to every step
of a move, ends the check at every call and runs it again, runs two at once, lets
another check overtake it at every call, and lets players move, trade, throw things
away and die on lines that lose calls before one database goes back to any moment.
`CharacterJudgeTests` has every way in which the directory and two groups can
disagree about a character.

### Restoring A Database

Every restore goes back to a backup into an empty database, and the opening check then
brings the databases together. Three rules hold for all of them:

- **Close before anything starts.** `close` writes into the directory's database, and
  whatever starts afterwards sees it. A database that opens before the check has run
  serves players who are in two places.
- **Restore nothing older than `Retention:ItemHistory`,** and nothing that a release
  from before `202612251400_opening_checks` wrote. Packages, end records and moves are
  kept that long after they are settled, and the check needs them.
- **Keep the name of the game's database.** The directory knows the game that it took in
  by the name of its database and the moment of its first migration, which
  [the import](#the-import-of-a-game) asks for.

The commands here are those of the production-like stack, with `$compose` from
[The Production-Like Stack](DEPLOYMENT.md#the-production-like-stack), and its first group.
With [two Shard Groups](DEPLOYMENT.md#two-shard-groups) the second one is `group-2`, with the
services `simulation-worker-group-2` and `game-service-group-2` in place of
`simulation-worker`, `game-service` and `game-service-2`. On a development
machine `dotnet run --project src/Server/DirectoryService -- <command>` runs the same
command with the settings of `.env`. [Back Up PostgreSQL](DEPLOYMENT.md#back-up-postgresql)
names every database with its role and its services, and has the commands that back one up
and that put a backup in its place.

**The database of a group went back, and the directory did not.** Players in another group
play on during all of it.

1. Close the group while DirectoryService runs. No join reaches it from then on, and
   nobody moves between groups. The command prints `Closed until opening-check opens
   them: group-1`.

   ```powershell
   docker @compose run --rm directory-migrate close group-1
   ```

2. Stop the workers of the group, then its GameService processes.

   ```powershell
   docker @compose stop simulation-worker game-service game-service-2
   # The second group:
   docker @compose stop simulation-worker-group-2 game-service-group-2
   ```

3. Restore the backup into an empty database with the same name.
4. Close the group again, with the command of step 1, so a check that began before the
   restore cannot open it.
5. When the backup is from before the import, the directory's old tables are in it
   again. Continue with [A Game From Before The
   Import](#a-game-from-before-the-import), and come back here.
6. Start the group.

   ```powershell
   docker @compose start game-service game-service-2 simulation-worker
   # The second group:
   docker @compose start game-service-group-2 simulation-worker-group-2
   ```

7. Run the check until it prints `The databases are open.` and exits with 0. Until then
   it prints what is left, one problem on each line, and exits with 1.

   ```powershell
   docker @compose run --rm directory-migrate opening-check
   ```

The check ends the plays of the closed group, corrects where its characters live, and
sets older copies of items aside. It can hold a character that arrived with other
amounts than its old group remembers, one that no group has, and one that the
directory does not know.

**The directory's database went back, and the group did not.** Players in a World play
on during all of it.

1. Stop every DirectoryService process.

   ```powershell
   docker @compose stop directory-service directory-service-2
   ```

2. Clear the cached logins in Redis: delete every key that begins with
   `<RedisAcceleration:KeyPrefix>:auth-session:token:`, or wait for
   `RedisAcceleration:SessionCacheTtlSeconds` after the last process stopped.
3. Restore the backup into an empty database.
4. Close the directory before any process starts, so none serves the old rows.

   ```powershell
   docker @compose run --rm directory-migrate close directory
   ```

5. Start DirectoryService. It answers `directory_closed` to whoever asks.

   ```powershell
   docker @compose start directory-service directory-service-2
   ```

6. Run `opening-check`, as in step 7 above, until it exits with 0.

The check takes in the plays that the directory lost, corrects the home of every
character from what the groups have, ends every login except those that play in a
World, and takes mutes and block filters that a group knows better. It can hold a
character whose account was created in the lost seconds, as `character_unknown`.

**All of them went back, to backups from the same moment.** This is the way back after damage
to the whole game. Two backups are never from exactly the same moment, so the check
runs here too.

1. Stop the workers, SocialService, GameService and DirectoryService, in this order.

   ```powershell
   docker @compose stop simulation-worker social-service game-service game-service-2 directory-service directory-service-2
   # With two groups, before that:
   docker @compose stop simulation-worker-group-2 game-service-group-2
   # With two SocialService instances:
   docker @compose stop social-service-2
   ```

2. Clear the cached logins in Redis, as above.
3. Restore the backups of the directory and of every group into empty databases, and the one
   of SocialService from the same moment.
4. Close all of them before any process starts.

   ```powershell
   docker @compose run --rm directory-migrate close directory group-1
   # With two groups:
   docker @compose run --rm directory-migrate close directory group-1 group-2
   ```

5. Start DirectoryService and GameService, then SocialService and the workers.

   ```powershell
   docker @compose start directory-service directory-service-2 game-service game-service-2 social-service simulation-worker
   # With two groups:
   docker @compose start game-service-group-2 simulation-worker-group-2
   # With two SocialService instances:
   docker @compose start social-service-2
   ```

6. Run `opening-check`, as above, until it exits with 0.

Everyone has to log in again. It corrects and can hold what the two cases above say
together.

**Held characters.** After the databases are open, list who waits for support. Each line
has the character id, the name, the reason, the source id and what differs, separated by
tabs.

```powershell
docker @compose run --rm directory-migrate holds
```

Put right what the reason names, and then release the character with a note, which the
command stores. It prints `Character <id> is released.`

```powershell
docker @compose run --rm directory-migrate release-character <character-id> <source-id> "<note>"
```

A release corrects nothing. It only lets the character play, so do not release one
before its cause is gone:

| Reason | Not before |
| --- | --- |
| `amounts_differ` | Its gold and stacks are compared with the details and corrected. The same difference never holds it again |
| `package_outdated` | The item that its package shares with a newer copy is put right, because nobody compares it afterwards |
| `character_missing` | A group has the character again. Otherwise there is nothing to play, and the next check holds it once more |
| `character_unknown` | It belongs to an account again, or support has decided to give it up. The hold is what keeps its name taken |

No command makes these corrections. They are changes to the databases by hand, each
with a record of the reason.

A call between the sides ends within its time limit, and a restore takes longer, so no
call from before the restore arrives after it.

### Removing A Shard Group

A group leaves the game in three steps, each a command of the
[DirectoryService](#the-directory-service). The commands and their order in a running game
are in [Remove A Shard Group](DEPLOYMENT.md#remove-a-shard-group).

1. **`empty-group <group-id> <target-group-id>...`** writes the group into
   `retiring_shard_groups`. From then on its Shards are not in the Shard list, and a join
   there is refused as `shard_not_found`, before anything else happens to the account. Who
   plays there plays on, also after a lost connection. Then it moves every character that is
   out of play with an ordinary [move](#moves), eight at a time and each to the next of the
   targets. When a target refuses a character, for example because its release lacks one of
   the items, the next target is asked. When a group stops answering, the run stops.
2. The command prints what is left: characters in play, held or refused, moves under way
   and packages that are not confirmed. It exits with 0 only when nothing is, and can run
   again at any time, also after it was cut off. `keep-group <group-id>` takes the group
   back into the list, and the characters that moved stay where they are.
3. **`remove-group <group-id>`** makes the directory forget the group. It refuses while the
   settings still name the group, while the group spoke to a DirectoryService within the last
   minute, while a character lives or plays there, also one that no account has and that
   `holds` lists, while a database is closed, and **until `Retention:ItemHistory` has passed**
   since the group began to retire, since its last move, and since the last opening check that
   opened a database. Until then the group's packages are what
   [the opening check](#the-opening-check) needs when the database that took the characters
   goes back to a backup, and a directory that went back may have forgotten the moves
   themselves. So GameService and the database of an emptied group stay up that long, without
   workers.

A backup of the directory from before step 1 does not know that the group is retiring. After
its restore and the opening check, run `empty-group` again. A backup from after the group was
emptied opens without the group, also when the group is gone: the check asks nothing of a
retiring group where no character lives or plays.
`ShardGroupEmptyingIntegrationTests` covers the steps with lost calls, a refusal and a player
who stays.

### Transactions And The Other Side

No contract method takes a transaction of the other side, which two databases
could not have, and no foreign key, trigger or view crosses.
`DirectorySeamTests` fails for one that does. What a side needs to know of the other
one it reads from its own copy, or asks in a transaction of the other side:

| Question | Who answers |
| --- | --- |
| Is this login active, when its end has passed | The directory, from its own plays |
| May this ended login be deleted | The directory, from its own plays |
| Which logins ended, and which facts changed, once a minute | The group reports the logins that play and gets the ended ones and the facts in the answer. The report is also what keeps them from ending by the clock |
| Who is online where, for SocialService | The directory reads its logins, names and plays, and asks the groups only which Shards answer |
| Whose operation is this | Nobody is asked. The id of the account is stored as it is |

Whoever asks holds no connection meanwhile, because the other side may ask back before
it answers. With one held, a pool whose calls all ask at the same time waits for itself.
`APlayerPlaysOnAPoolOfOneConnection` takes a player through these calls with
`Database:MaximumPoolSize` at 1, and retention and the development item tool have a
test like it. The same holds inside a group: an operation never opens a second connection
while it holds one, as `ItemConnectionUseIntegrationTests` checks for items.

### When A Process Stops Between The Two Sides

What asks the other side changes nothing there, except these, which are safe to
repeat and to run in two processes at once:

- The report of the logins that play moves their ends. A repeat moves nothing,
  because an end moves only by more than an hour.
- The comparison stores marks and copies after the answer. When it stops before
  that, the next one a minute later finds the same difference. A copy is
  replaced only while it is still the one that the comparison read, so an old
  answer never undoes a newer mute.
- The comparison goes on when the directory does not answer within 4 seconds,
  which is less than the worker waits. It then uses the group's own copies and
  marks, so whoever is in the World plays on, and it leaves out a session whose
  account has no copy. The next one asks again.
- A note is stored by the group and then deleted by the directory, as
  [Notes To A Group](#notes-to-a-group) lists stop by stop.
- A missing copy of an account is fetched and stored when a session or a ticket
  needs it. Two processes that do it at once store the same facts. The change feed
  asks again at the next heartbeat when the directory does not answer.

When the directory answers that a login is not active, it always says why, and
the group marks the session with that reason. A login without a reason in its
row, from before reasons were stored, reads as ended and not as replaced. A
login that is gone from the table reads as ended, too.

### The Directory Service

`Mmorpg.DirectoryService` is the directory, with a database and a Redis of its own, for
one or several Shard Groups. The client logs in there, lists and creates characters,
and joins a Shard through it. SocialService asks it about accounts.

It serves the directory's routes of [Two Sides](#two-sides), the health routes, and
[the calls of its groups](#the-calls-between-two-services) below
`/internal/directory`. Start, pipeline and shutdown are those of GameService in
[Composition](#composition), without item commands and seeders. Readiness asks
PostgreSQL and Redis and never a group: a group that is gone takes only its own part
with it, and a directory out of rotation would take the logins of all.

`GET /api/content` answers here with an empty manifest of format 2, although the content
belongs to a group and has format 1. Only a client that knows no Shard Groups asks here,
and [Players Who Have Not Updated](DEPLOYMENT.md#players-who-have-not-updated) says what it
shows then.

A public route takes a body of at most 256 KB, as in GameService. A report of a group
is larger, so every call has the limit `ServiceCallEndpoints.MaximumRequestBytes`.

**Settings.** [Configuration Defaults](SERVICE_FEATURES.md#directoryservice) lists the
keys. One error at the start lists every problem of every part and never shows a value.
At least one group is required, and every group needs its secret, the addresses of its
processes and the address where players reach it. An id is compared with its case, and
`directory` cannot be one, because the opening check calls the directory's own database
that. `Audit:Enabled` does nothing here, because the [economy audit](#economy-audit) has
no check of the directory.

**Database.** Its migration history is its own, in `DirectorySchema`: the migrations of
the Accounts module and those of the host. `202612260900_directory_baseline` makes the
directory's 14 tables as GameService's history left them, down to the name of each
constraint, so the import can take the rows over. `202612260910_directory_imports` and
`202612260920_directory_import_contents` belong to the host and say which game the
directory took in and what came. `202612261010_retiring_shard_groups` belongs to the
Accounts module and adds the groups that are
[emptied](#removing-a-shard-group), and `202612280900_operator_moderation` the bans and
the history of what [operators](SERVICE_FEATURES.md#operators) did to accounts.
`DirectorySchemaTests` pins the ids and the SQL, and a
new migration follows the rules of [Migrations](#migrations).

**Commands.** They run instead of the web host, with settings from `.env`, the
environment and the `Config` files. Only `migrate` also takes settings as arguments, so
no other command line can hold a secret. An unknown first word, a wrong argument, and a
command that is written like a setting, such as `--close directory` or `--plan import`,
which would otherwise start the service, print the usage and exit with 1. Every command
but `migrate` refuses a database that is not current.

| Command | What it does | Exit code |
| --- | --- | --- |
| `migrate`, `migrate --plan` | As [Running Migrations](#running-migrations) describes. There is nothing to seed | As there |
| `import`, `import --plan` | [The import of a game](#the-import-of-a-game) | 0 when it is done, also when this directory took in the game before, and 1 when it was refused |
| `import --keep-directory` | Moves the directory's old tables in a [game from before the import](#a-game-from-before-the-import) aside without comparing them | 0 when they are aside, 1 when it was refused |
| `close <name>...` | Closes `directory` or the groups with these ids | 0, and 1 for a name that no database has |
| `opening-check` | Runs [the opening check](#the-opening-check) and prints every problem that is left | 0 when the databases are open, 1 while they stay closed |
| `opening-check --audit` | Prints what the check would find and changes nothing | 0 without findings, else 1 |
| `holds` | Prints every unreleased hold on a line, separated by tabs: character id, name, reason, source id, details | 0 |
| `release-character <character-id> <source-id> <note>` | Releases one hold | 1 when there is no such hold |
| `empty-group <group-id> <target-group-id>...` | Closes a group for new plays and [moves its characters](#removing-a-shard-group) | 0 when the group is empty, 1 while something is left, or when it did nothing |
| `keep-group <group-id>` | Takes a group that is emptied back into the Shard list | 1 when it was not being emptied |
| `remove-group <group-id>` | Makes the directory forget an emptied group that the settings no longer name | 1 while something needs the group |
| `chat-mute <account-id> <minutes> <reason_code>`, `chat-unmute <account-id>` | Mutes an account in chat, and ends a mute, as [Shard Chat](SERVICE_FEATURES.md#shard-chat) describes | 1 when nothing was changed |

### The Import Of A Game

`import` takes the directory's tables out of the database of a GameService and into the
empty database of a DirectoryService, once, while everything that uses either database is
stopped. `import --plan` makes the same checks, prints how many rows would come, and
changes nothing. The game's database is the setting `Import:GameDatabase`.
[Moving An Existing Game](DEPLOYMENT.md#moving-an-existing-game-to-two-services) has the
steps around it, and `tools/LocalStack.ps1` runs it for a
[local database](LOCAL_DEVELOPMENT.md#the-databases-of-the-services).

1. It refuses what it cannot take in: a game from before
   `202612251511_play_login_index`, a database that a service still uses, the
   directory's own database, a directory that has rows or took in another game, a game
   that another directory took in, a database without the directory's tables, a role that
   may not create a schema in the game's database, and tables that are not alike on both
   sides.
2. It locks the tables in the game and gives a character that has no entry in the
   directory's tables its entry.
3. It copies every table in one transaction and compares the number of rows and a sum
   over their hashes on both sides.
4. It moves the old tables into the schema `moved_to_directory` of the game's database.
   They stay there until the next `migrate` of GameService drops them. The tables of the
   group are not touched.
5. It sets the three sequences to where they stood, writes the game with the rows and
   the sum of each table into `directory_imports`, and commits, first the directory and
   then the game.

It may stop anywhere and run again. Whatever fails before the first commit, such as a lock
that somebody holds in the game's database, leaves both databases as they were. Only a stop
between the two commits leaves work: the next run finds the game in `directory_imports`,
compares the game's tables with what came then, whatever the directory did since, and moves
them aside. It refuses when they changed, because then an older GameService ran in between or
the database went back. After the second commit the next run says that this directory took
the game in, also when the old tables are dropped.

GameService never drops tables that nobody took in: `202612260800_directory_moved_out`
fails while `public.accounts` has rows, and names this command.

`tools/LocalStack.ps1` stops in two cases that it cannot settle:

- **`The accounts of <game> were taken in by another directory's database`.** The old tables
  lie aside in the game's database, and the directory that `ConnectionStrings__Directory`
  names did not take in a game with that name. The next `migrate` of GameService would drop
  them, so nothing was started or changed. When the line in `.env` was changed, put the
  former one back. When the directory's database was lost, restore it from its backup. When
  the game's database was restored under another name, give it the former name. When there is
  no such directory any more, go back to the dump from before the import: restore it into an
  empty database for the game, empty the directory's database too, and start again, which
  imports it.
- **`The game's database did not reach <migration>`.** `migrate` of GameService stopped at
  an earlier migration than the one that waits for the import. Nothing was imported. The
  message names the log, whose last lines say which migration failed and why. Put that right
  and start again. The start goes on from where the database is.

The way back is the backup from before the import, because a GameService that runs the
directory itself finds no accounts in the game's database any more.

### A Game From Before The Import

A game's database that was restored to a backup from before the import has the directory's
old tables in it again. GameService's `migrate` refuses it, and `import` refuses it too,
because it is older than what came. When the directory keeps what it has,
`import --keep-directory` moves these tables aside without comparing them. It works only for
the game that this directory took in, which must have the same database name.

**Never use it when an older GameService ran after the import.** The accounts, logins and
characters that players made there are only in the tables that it moves aside, and the next
`migrate` drops them. Compare first, and when anybody played there, that state has to be
brought over by hand or given up on purpose.

1. Stop every process that uses either database, also DirectoryService, and close the group,
   as [Restoring A Database](#restoring-a-database) describes, before anything starts.
2. When the backup is older than `202612251511_play_login_index`, run `migrate` of
   GameService. It applies what it can and then fails with `This game has not been imported`,
   which is what this step wants.

   ```powershell
   docker @compose run --rm migrate
   ```

3. Move the old tables aside. It prints `The directory keeps what it has. The old tables of
   the game database were not compared.` and `The import is done.`

   ```powershell
   docker @compose run --rm directory-migrate import --keep-directory
   ```

4. Run the `migrate` of step 2 again, which drops them and exits with 0.
5. Start DirectoryService and the group, and run the opening check.

## Table Ownership

| Owner | Tables and objects |
| --- | --- |
| Platform | `schema_migrations`; advisory locks `7104202607071600` (one migration) and `7104202611180900` (one whole migrate-and-seed, or the checks of a start without one) |
| Accounts | `accounts`, `account_sessions`, `account_characters`, `account_notes`, the sequence `account_facts_revisions`, `account_plays`, `account_character_previews`, `character_moves`, `character_holds`, `closed_databases`, `retiring_shard_groups`, `shard_group_contacts`, `shard_group_reports`, `social_tickets`, `social_block_filters`, `social_account_changes`, `account_bans`, `operator_actions` |
| Characters | `characters`, including `currency`, `level`, and `experience`, `character_departures`, `character_arrivals`, `character_currency_ledger`, `character_appearances`, `character_ability_bars`, `character_action_bars`, `character_simulation_states`, and `character_data_steps` |
| Placement | `world_definitions`, `shard_group_identity`, `fleets`, `simulation_nodes`, `shards`, `simulation_workers`, `simulation_assignments`, `simulation_accounts`, `simulation_ended_logins`, `simulation_join_tickets`, `character_simulation_sessions`, `simulation_plays`, the sequence `simulation_play_revisions`, `simulation_session_notes`; the trigger function `follow_simulation_session` |
| Quests | `quest_catalogs`, `quest_definitions`, `character_quest_logs`, `character_active_quests`, `character_quest_progress`, and `character_completed_quests`; the quest catalog advisory lock `7104202611042200` |
| DirectoryService | `directory_imports`, in the directory's own database; the advisory lock `7104202612260900`, by which an import knows whether both of its databases are the same one |
| Economy | none; the vendor profiles and tool kinds that it reads are Items' catalog tables |
| Operators | `operator_orders` |
| Content | none |
| Items | every item, container, catalog, Recovery, operation, corpse, and death table, including the catalog's `item_tool_kinds`, `item_definition_tool_kinds`, `vendor_profiles`, `vendor_offers`, and `vendor_sale_categories`, `live_mob_loot_grants`, `set_aside_items`, and `item_data_steps`; the `validate_character_item_state_containers` trigger function, `bootstrap_character_item_state`, and the catalog advisory lock `7104202607151230` |

Accounts' tables and `directory_imports` are in the directory's database, and those of
every other module are in the group's. Each database has a `schema_migrations` of its own.

Foreign keys between modules follow the dependency order only: Placement to
Characters, Quests to Characters (`character_quest_logs.character_id`), Operators to
Characters (`operator_orders.character_id`), and
Items to Characters and Placement (`corpses.shard_id`). None crosses the
[directory seam](#the-directory-seam). For the same reason
`character_currency_ledger.item_operation_id` names the item operation of a
change without a foreign key to `item_operations`. Cascading deletes therefore
cross module boundaries, but no delete path exists for accounts or characters
today. A future delete flow must go through the owners' contracts.

### Foreign Keys

Every foreign key has an index whose leading columns are the key's columns, in
any order, so a delete or key change of a parent row finds the rows that refer
to it through the index instead of scanning the child table. The index is not
partial, or its only condition is that the key is not null, which every lookup
by a value implies. One index serves both a key and the queries for active rows
where it can: the indexes of simulation sessions and join tickets by worker and
by Shard, and of join tickets by account, hold every row, with the released or
consumed time right after the shared column, so the active rows still lie
together. The unique indexes that allow one active row per worker, account, or
character stay partial, beside a plain index for the key.

A key may go without an index only when its parent rows are never deleted or
re-keyed while the game runs: the keys to catalog content, which the seeders
upsert and retire but never delete, and the key of `simulation_workers` to its
Node. `ForeignKeyIndexTests` reads the keys and indexes of a migrated
database and names every other key without an index and where its index
belongs; each exception stands in its allow-list with its reason.

An account or a login is the directory's, so every column of the group that
names one has no foreign key: `characters.account_id`,
`simulation_accounts.account_id`, the account and the login of
`simulation_ended_logins`, `simulation_join_tickets` and `character_simulation_sessions`, and
`item_operations.actor_account_id`.

Like the ledger's `item_operation_id`, two log columns name a row without a
foreign key, because the log row outlives it or is trimmed apart from it:

- `item_operation_changes.item_instance_id` keeps the id of an item that is
  gone. The journal names the item in the row of the change that removed it
  too, so the item's history stays readable after its row was deleted, and
  deleting an item touches no journal row.
- `item_destructions.source_operation_id` keeps the id of the operation that
  destroyed the item without holding the operation's row, so the two can be
  trimmed apart.

`ForeignKeyIndexTests` also fails when one of these columns gets a foreign key,
and `DirectorySeamTests` for any key across the seam.

## Access Rules

- **R1.** A module never writes another module's table directly. It calls a
  method on the owner's contract, which runs in the caller's
  `PostgresTransactionScope`.
- **R2.** A module takes row locks (`FOR UPDATE`, `FOR NO KEY UPDATE`,
  `FOR SHARE`) on another module's rows only through owner contract methods.
- **R3.** A module reads another module's tables inside its own SQL only through
  SQL fragments that the owner publishes in its `*Sql` contract class. Fragment
  arguments are trusted SQL expressions, never user values, and fragments use
  their own aliases. This keeps single-statement atomicity and hot-path round
  trips while the owner keeps control of its SQL text.
- **R4.** The frozen migration history is exempt: the nine baseline migrations,
  the module migrations, the migrations of the directory's tables from when
  GameService had them, and the
  `bootstrap_character_item_state` function that reads `characters`. So is
  [the import of a game](#the-import-of-a-game), which brings the tables of the
  directory from one database to the other.
- **R5.** Foreign keys only point down the dependency order.
- **R6.** Nothing crosses the [directory seam](#the-directory-seam) but the
  contracts of `Mmorpg.GameService.Accounts.Contracts`, which hold no SQL and are
  calls to another service. R1 to R3 give no way around it: the directory publishes
  no fragment, and no method takes a transaction of the other side.

Contract implementations that take a scope always use the caller's connection
and transaction. They never commit, roll back, or open their own connection.
That keeps
RepeatableRead snapshots and the transaction-local `statement_timeout` and
`lock_timeout` that item transactions set.

A contract method can also contribute its statement to the caller's
`PostgresBatch` instead of running it, so the statement shares a round trip
with the caller's own: it takes the batch, adds its own SQL with its parameters,
and returns a `PostgresBatchResult<T>` that the caller reads once the batch ran.
The SQL stays with the owner, so R1 to R3 hold for a batched statement as for any
other. `ICharacterLocks.AddLockActiveForItemMutation`,
`ISimulationSessionAuthority.AddLockForItemMutation`, and
`ISimulationWorkerAuthority.AddGetRuntime` and `AddLockAssignmentForShare` are
such methods, as [Round Trips](#round-trips) describes.

## Contracts

Every method that takes a `PostgresTransactionScope` runs in the caller's
transaction. Authority contracts return stored facts, not verdicts, so the
caller keeps its own check order, error codes, and messages.

| Contract | Owner | Used by | Purpose |
| --- | --- | --- | --- |
| `IAccountDirectory` | Accounts, in Accounts.Contracts | Characters, Placement, Items | What a group asks the directory, each question in a transaction of the directory's own: the facts and the usernames of accounts, and the logins that play right now. It also takes the previews of the group's characters |
| `IAccountLogins` | Accounts, in Accounts.Contracts | Placement | Say whose login the hash of a token is, or why it does not count |
| `IDirectoryShards` | Accounts, in Accounts.Contracts | Placement | Take a group's report of its Shards and its session lease |
| `IGroupNotes` | Accounts.Contracts (SPI) | implemented by Placement | Store what the directory notes about accounts, in one transaction of the group: end the tickets and mark the sessions of logins that ended, and renew the copies of accounts whose mute or block filter changed |
| `IDirectoryNotes` | Accounts, in Accounts.Contracts | Placement | Read the notes that a group has not confirmed, and confirm them |
| `IGroupPlays` | Accounts.Contracts (SPI) | implemented by Placement | Issue the join ticket of a play, settle the plays whose character is not in the World, and end the connection of one |
| `IDirectoryPlays` | Accounts, in Accounts.Contracts | Placement | Take the group's reports of how its plays stand, and answer which ones the directory took |
| `IGroupShards` | Accounts.Contracts (SPI) | implemented by Placement | The Shards whose worker answers |
| `IGroupCharacters` | Accounts.Contracts (SPI) | implemented by Characters | Say which looks character creation offers, check the look of a new character, say what it starts with, and read what character select shows of the group's characters |
| `IGroupMoves` | Accounts.Contracts (SPI) | implemented by Characters | The group's steps of a move, each one transaction that may be repeated: say what a character needs, check whether it could live here, seal it, cancel a move that did not seal it, unpack it, and confirm packages that arrived |
| `ICharacterPackagePart` | Characters (SPI) | implemented by Characters, Items, Quests | Name the tables, columns and catalogs of the module that move with a character, and do what else the module needs when it leaves or arrives |
| `ICharacterPresence` | Characters (SPI) | implemented by Placement | Whether the character is in play in the group, so it cannot be sealed |
| `CharacterPackagesSql` | Characters | Items, Quests | Derived tables of the looks, definitions and rows in the packages that the group keeps, for the checks at startup |
| `ICharacterPreviews` | Characters | Placement | Read what character select shows of a character, for the report at the end of a play |
| `ICharacterLocks` | Characters | Placement, Items | Placement `FOR UPDATE` locks and item mutation `FOR NO KEY UPDATE` locks in ascending id order, the lock of one character also as a statement of the caller's batch, and the `FOR KEY SHARE` lock of a character that a row refers to |
| `ICharacterWallet` | Characters | Items, Quests, Economy | Debit or credit character currency with a `CurrencyChangeSource` and one ledger row, for insurance, vendor trades, the starting balance, quest rewards, and the Development item tool |
| `ICharacterProgression` | Characters | Items, Quests, Placement | The highest character level from the [progression rules](../content/README.md#progression-rules), which the item and quest catalogs must fit at startup; read a character's progression for the join ticket consume; grant experience for a Mob kill, a quest reward, or the Admin menu; and set a character's level for the Development item tool and the Admin menu, as [Character Progression](#character-progression) describes |
| `ICharacterAppearances` | Characters | Placement, Items | Read a character's body model, look, and headwear, also of deleted characters for their corpses, lower or raise the headwear, and store a development look, each checked against the appearance content |
| `ICharacterAbilityBars` | Characters | Placement | Read a character's stored ability bar for the join ticket consume, and store a whole bar of exactly ten slots, each empty or a definition id; whether each ability exists is the SimulationWorker's check |
| `ICharacterActionBars` | Characters | Placement | Read a character's stored action bar for the join ticket consume, and store a whole bar of exactly ten slots, each empty or a definition id; whether each item is a consumable is the SimulationWorker's check |
| `ICharacterSimulationStates` | Characters | Placement | Read a character's saved place and vitals, lock characters `FOR KEY SHARE` before a save, waiting for them in ascending id order or taking only the free ones, and save many states in one statement, as [Character Simulation States](#character-simulation-states) describes |
| `ICharacterLifecycleHandler` | Characters (SPI) | implemented by Items | Create item state and credit the starting balance for a new character |
| `ICharacterPreviewEquipment` | Characters (SPI) | implemented by Items | Read worn slot and definition ids for all characters of the signed-in account in one query, within the repeatable-read transaction of the previews |
| `CharactersSql` | Characters | Placement, Items | The active character derived table, the existing character id fragment, the character level fragment, the currency balance fragment, and the derived table of the ledger rows that name an item operation |
| `SimulationWorkerLeasePolicy` | Placement | Items | The worker heartbeat timeout |
| `ISimulationSessionAuthority` | Placement | Quests, Items | Lock a simulation session for an item mutation, or read it with its worker lease and assignment; both name whether the lease is live and how its account session ended, if it did |
| `ISimulationWorkerAuthority` | Placement | Items | Read or lock a worker's runtime, lease, and Shard assignment; the live item authority's runtime read and assignment share lock are statements of the caller's batch |
| `ISimulationPresence` | Placement | Items | Find a character that is in the world |
| `PlacementSql` | Placement | Items | Shard existence and active simulation session fragments |
| `ISimulationCharacterStateProvider` | Placement (SPI) | implemented by Items | Lock or read a character's carry state and equipment for its simulation session, or read those of many characters in one statement for the session comparison |
| `IQuestDefinitions` | Quests | Quests' own quest commands and routes | The loaded quest catalog: its id, revision, active quest limit, and every quest definition by id |
| `ICharacterQuestLog` | Quests | Quests' own quest commands | Read a character's quest log, or accept, progress, advance, complete, or abandon one of its quests, each raising the log revision |
| `IItemTransactions` and the handler API | Items | Quests, Economy | Run an item command through the item transaction kernel, register commands with an `IItemCommandSource`, and change items in a handler through `ItemTransactionContext` and the item primitives, as [Public Surface](#public-surface) lists |
| `SimulationItemRejections` and `SimulationCharacterStates` | Items | Quests, Economy | The HTTP status of a rejected item transaction by its code, and the acting character's state after a committed worker operation |
| `ISimulationItemOperationHandler` | Items (SPI) | implemented by Economy | Run an operation kind of the worker item route that Items does not run itself, as [Worker Item Operations](#worker-item-operations) describes |
| `IQuestDropDemand` | Items (SPI) | implemented by Quests | What a character's quest asks for from a quest drop, for the corpse rules of quest drops |
| `IItemCatalogReferences` | Items (SPI) | implemented by Quests | Check the item references of the quest catalog against the item catalog before Items' seeder mirrors it |
| `IQuestGatherCredit` | Quests | Economy | Count a gathering yield for the gather objectives of current steps in the yield's item transaction, and name the changed quests in its result |
| `IItemCatalogRevisionProvider` | Placement (SPI) | implemented by Items, also used by Content | Read the mirrored item catalog revision that a placed worker must run and that Content must serve |
| `IServedContent` | Placement (SPI) | implemented by Content | Read the served content revision and the three served catalog revisions at join and reconnect |
| `IQuestCatalogRevisionProvider` | Placement (SPI) | implemented by Quests, also used by Content | Read the mirrored quest catalog revision that a placed worker must run and that Content must serve |
| `IShardWorldLocalStateProbe` | Placement (SPI) | implemented by Items | Count open durable corpses that block a World rebind |
| `ISimulationCharacterOrders` | Placement (SPI) | implemented by Operators | List the open operator orders for the characters that a worker simulates, for the answer to its heartbeat |
| `IItemOverview` | Items | Operators | List the active item definitions, and what a character owns, summed for each place and definition, without a lock |
| `IRetentionTask` | Platform (SPI) | implemented by Accounts, Placement, and Items | Delete a batch of a module's own history rows that are past their retention window, for the retention host, as [Retention](#retention) describes |
| `IAuditCheck` | Platform (SPI) | implemented by Characters and Items | Check the module's own tables, read only, in the snapshot of an economy audit run, as [Economy Audit](#economy-audit) describes |
| `IDatabaseSeeder` | Platform | implemented by Characters, Placement, Items, and Quests | Plan or seed module data after the migrations: Characters checks the stored looks against changed appearance content, Placement mirrors the topology, Items has the quest catalog's item references checked, then mirrors the item catalog and recomputes carry state for a changed catalog, and Quests mirrors the quest catalog. `PlanAsync` names what `SeedAsync` would change and changes nothing |

Every contract and every SPI except `IDatabaseSeeder`,
`ISimulationItemOperationHandler`, `IRetentionTask`, and `IAuditCheck` has exactly one
implementation, registered as a stateless singleton, from the module that owns
the data. For a contract of the directory that is `DirectoryClient`, which calls
DirectoryService. The host composition fails at startup when one of the
single-implementation SPIs has no implementation or more than one, because a
missing one would silently skip required work. `IDatabaseSeeder` has one
implementation per module that verifies or seeds data,
`ISimulationItemOperationHandler` one per operation kind that a module adds to
the worker item route, `IRetentionTask` one per table that a module trims, and
`IAuditCheck` one per check of the economy audit.

No module publishes asynchronous events. The flows above need synchronous
atomicity: a session that is released must end its play in the same
transaction, a character must never exist without item state, and a World
rebind needs exact blocker counts. The flows between the directory and the group
are calls that may be repeated, with durable [notes](#notes-to-a-group) and reports
for what must not be lost.

### Character Wallet

`ICharacterWallet.DebitAsync` and `CreditAsync` take a positive amount and a
`CurrencyChangeSource(Kind, SourceId, ItemOperationId)`. They lock the character
`FOR NO KEY UPDATE`, change `characters.currency`, and append one row to
`character_currency_ledger` with the source kind, source id, item operation id
when there is one, signed delta, balance after, and time, all in the caller's
transaction. A change that would take the balance below zero or above
`CurrencyRules.MaximumBalance` (1,000,000,000,000) returns a failed
`CurrencyChange` and leaves the balance unchanged; the caller chooses its error
code. The source kinds in `CurrencySourceKinds` are `starting_balance`,
`vendor_purchase`, `vendor_sale`, `insurance`, `development`, `quest_reward`,
`mob_kill` and `admin_grant`. `development` is the development item tool's grant to an
offline character, outside any item transaction, and `admin_grant` the grant of
the Admin menu, or what an [operator](SERVICE_FEATURES.md#operators) gave or took, inside one. The ledger
also accepts `opening_balance`, which only the ledger migration wrote, once for
each balance that existed before the ledger. A database check keeps the balance
and every `balance_after` within the same range, which says nothing about their
sum. Each character's ledger deltas sum to its balance because the wallet is the
only writer of either and changes the balance and appends its row in one
transaction; the [economy audit](#economy-audit) checks the sum and every row's
running balance. `CharactersSql.CurrencyOf` lets Items read the
balance in its own statements, such as the item-state snapshot and the
Development item tool's character list.

`CharacterItemStateLifecycleHandler`, the Items implementation of
`ICharacterLifecycleHandler`, bootstraps the new character's item state and
then credits `item_system_settings.starting_currency_balance` with a
`starting_balance` ledger row in the character creation transaction. A zero
starting balance writes nothing. Existing characters keep their balance.

### Character Progression

`characters.level` is the character's level and `characters.experience`, at
least 0, the experience it gathered inside that level, never a total, so a
change of the level curve never changes a stored level.
`ICharacterProgression` is the only writer of both and does every sum through
the shared `ProgressionRules`:

- `ReadAsync` reads a character without a lock and returns a
  `CharacterProgressionSnapshot`: the level, the experience, what the level
  needs (`ExperienceToNextLevel`), and the highest Mob level that gives the
  character no experience. At the highest level the experience and what the
  level needs are 0, and that Mob level is `int.MaxValue`, because no Mob gives
  any experience there. A lowered curve can leave more stored than the level
  needs; the snapshot then shows one less than the level needs, and the next
  grant levels up through the rules, which keep the surplus.
- `GrantExperienceAsync` takes an amount of 0 or more and a source, `quest` or
  `admin`, and `GrantKillExperienceAsync` the Mob's level and experience
  percent, from which the rules decide the experience for the level that the
  character has under the lock. Both lock the active character
  `FOR NO KEY UPDATE`, level up as far as the experience reaches, write the
  level and the experience in one update, which they skip when nothing
  changed, and return a `CharacterExperienceChange` with the snapshots before
  and after and the experience that counted: 0 at the highest level, and up to
  what reaching the highest level took when a grant reaches it. A character at
  or above the highest level stays as stored.
- `SetLevelAsync` locks the character the same way and sets the level and an
  experience of 0.

Each returns null or false for a character that does not exist or is deleted.
No ledger records experience: it is not tradeable, and the item transaction
that grants it is journaled. `CharacterProgressionMetrics` counts the granted
experience and the levels it gained by source, `kill`, `quest`, or `admin`, as
[Monitoring](MONITORING.md#gameservice) describes; a set level counts nothing.

### Character Simulation States

`character_simulation_states` holds one row per character with its last saved
place and vitals: the World id and that World's collision revision when the
state was saved, the position and yaw as `real`, so the simulation's floats come
back bit for bit, health and mana, the simulation session that wrote the row,
the sequence of the state within that session, and the time it was saved. The
row's foreign key to `characters` cascades. The World id and the collision
revision name rows of no other module, so they have no foreign key. Checks keep
the position within 1,000,000 meters of the origin, the yaw within -360 to 360
degrees, health within 1 to 1,000,000, mana within 0 to 1,000,000, and the
sequence above 0, which also refuses a NaN or infinite real.

`ICharacterSimulationStates.ReadAsync` returns a character's row or null.
`SaveManyAsync` upserts a batch in one statement from parallel arrays: a state
replaces the stored row unless the stored row comes from the same simulation
session with an equal or higher sequence, and the method returns the characters
it saved. A batch names each character once. Characters checks no session; the
caller decides which session may write. `LockForSaveAsync` takes the
`FOR KEY SHARE` lock that the foreign key of a first save takes on the
character anyway, in ascending id order, so Placement takes it before it locks
the sessions, as the [lock order](#lock-order) requires.
`LockAvailableForSaveAsync` takes the same lock without waiting, only on the
characters that nothing else holds, and returns them.

Placement is the only caller, in `SimulationSessionService`: the join ticket
consume in `ShardService` reads the row (S67), a release with a final state
saves it in the release's transaction only when that release ended the session
(S68), and a checkpoint saves a batch for the sessions that are their
characters' active, unreleased, and unexpired sessions on the worker and
runtime that sent it (S69).
[Character Place And Vitals](SERVICE_FEATURES.md#character-place-and-vitals)
describes the routes.

## Items Transaction Kernel

Every durable item mutation runs through one item transaction kernel in
`src/Server/GameService.Items/Transactions`. The types of the handler API that
[Public Surface](#public-surface) lists are in the `Mmorpg.GameService.Items.Contracts`
namespace wherever their file lives; the request, result, error code, model,
worker response, and SPI types that need no kernel code are in
`src/Server/GameService.Items/Contracts`.

| Folder | Namespace | Contents |
| --- | --- | --- |
| `Transactions/` | `Mmorpg.GameService.Items` | `ItemTransactionService`, whose one generic `ExecuteAsync` runs every command and implements `IItemTransactions`; the commands of the core and corpse areas with their operation kinds in `ItemTransactionContracts.cs`, and `ItemTransactionRejection` |
| `Kernel/` | `Mmorpg.GameService.Items.Transactions` | `ItemTransactionKernel`, `IItemCommandHandler<TCommand>`, `ItemCommandRegistration<TCommand>`, `IItemCommandSource`, `ItemCommandCatalog`, admission, the canonical request, the operation ledger, outcomes, telemetry, and the persisted JSON options |
| `Context/` | `Mmorpg.GameService.Items.Transactions` | `ItemTransactionContext` with its session and facets, the kernel-owned finalizer, the simulation authority, and the lock types |
| `Domain/` | `Mmorpg.GameService.Items.Transactions.Domain` | Rules and writes shared by several handlers: policy states, Bag aggregate guards, Recovery deliveries, durable corpse records, corpse custody and transfers, the corpse rules of quest drops, the Loot all state, transform and Mob loot rules and writes, new item instances, quantity consumption, item destructions, carried acquisition, and the item primitives of [Areas](#areas) |
| `Handlers/` | `Mmorpg.GameService.Items.Transactions.Handlers` | One stateless handler class per command family and one command source per area; `PlayerDeath/` holds the death handler with its corpse layout writer, custody transfers, and partition models |

A module above Items keeps its item commands in its own `Transactions` folder
with the same layout. Quests has its commands and kinds in
`Transactions/QuestTransactionContracts.cs`, its error codes in
`Transactions/QuestTransactionErrorCodes.cs`, its handlers and command source in
`Transactions/Handlers/`, and its quest rules on the item primitives in
`Transactions/Domain/`, as [Quest Commands](#quest-commands) describes.
Economy has its commands, kinds, and `VendorAccess` in
`Transactions/EconomyTransactionContracts.cs`, its error codes in
`Transactions/EconomyTransactionErrorCodes.cs`, and its handlers and command
source in `Transactions/Handlers/`, as
[Vendor, Gathering, And Ammunition Commands](#vendor-gathering-and-ammunition-commands)
describes.

`Context/CarryStateCalculator` is the one carried-weight rule, shared with the
carry recompute in `CharacterItemStateBootstrapper`. It finds the character's
carried containers and equipped Bag with indexed lookups, as the death
partition does for its source items; a partial index on
`item_instances(equipped_character_id, equipment_slot_id)` supports both.
`Context/ItemOwnershipSql` is the one definition of the character that owns an
item. Outside the kernel, `Development/` holds the process-local Development
item tool and its packages, and `StackStress/` holds the stack stress fixtures,
which register only when `StackStressFixtures:Enabled` is true.

A command reaches the kernel through its registration.
`ItemCommandRegistration<TCommand>` holds everything the kernel needs to know
about one command kind: the persisted operation kind, the actor character that
the live authority check and the operation claim use (none for corpse expiry,
durable Mob corpse creation, and Recovery expiry), the handler, the retried
system operation, operationally significant, policy action, and
`MayRunAfterAccountSessionEnd` flags, and an optional canonical form of the
command for the idempotency payload. Each area has one `IItemCommandSource` in
its module's `Transactions/Handlers/`, next to its
handlers, registered as a singleton by the module that owns the area. A source
builds its own handlers from the services they need and never a handler of
another area:

| Source | Module | Commands |
| --- | --- | --- |
| `CoreItemCommandSource` | Items | Grant, relocate, swap container items, equip, unequip, split, merge, consume quantity, consume equipped ammunition, destroy, and swap Bag aggregates |
| `RecoveryAndPolicyCommandSource` | Items | Add, claim, and expire Recovery deliveries, apply an item policy, and remove insurance |
| `CorpseCommandSource` | Items | Player death, corpse expiry, the player corpse loot, deposit, move, Bag swap, and Loot all, durable Mob corpses, and the live Mob loot grants. It also builds the `CorpseQuestDrops` rules that five of its handlers take, on `IQuestDropDemand`. |
| `QuestCommandSource` | Quests | The quest commands with the Mob kill credit, the Admin menu's quest and progression tools of `QuestCommandHandler`, and `AbandonQuestItemsCommand` |
| `EconomyCommandSource` | Economy | Vendor purchases and sales, and gathering yields, which credit quests through Quests' `IQuestGatherCredit` |
| `OperatorCommandSource` | Operators | The order of an operator |

`ItemCommandCatalog` collects the registrations of every source of every module
and refuses to build, naming both registrations, when two share a command type
or an operation kind. `ItemTransactionService.ExecuteAsync<TCommand>` looks up
the registration of the command's type and runs the kernel with it; a command
type without a registration throws `InvalidOperationException`. The modules
above Items inject it as `IItemTransactions`. The kernel, its ledger and
telemetry, `ItemSimulationAuthority`, `CharacterItemStateLocks`, the sources,
and the catalog are stateless singletons in dependency injection, and
`ItemTransactionService` is scoped.

A new command kind needs a command record in its area's contracts file, an
operation kind constant in its module's kinds class, `ItemOperationKinds` in
Items, `QuestOperationKinds` in Quests, or `EconomyOperationKinds` in Economy, a
handler in its module's `Transactions/Handlers/`, and one registration in its
area's source.
`ItemOperationsMetrics` labels a transaction with its registration's operation
kind, and counts it as a policy action when the registration's `PolicyAction`
flag is set, so a new kind needs no change to the metrics.
`ItemTransactionRoutingTests`, or `QuestTransactionRoutingTests` and
`EconomyTransactionRoutingTests` for a quest or economy kind, needs a route for
it. `ItemCommandCatalogTests`, `QuestCommandCatalogTests`, and
`EconomyCommandCatalogTests` fail when a kind constant of their module has no
registration or a registration of their module names no constant, and pin the
kinds that carry each flag; `EconomyCommandCatalogTests` also requires the
whole catalog to hold exactly the kinds of Items, Quests, and Economy.

`ItemTransactionKernel` owns the whole transaction. In this order it rejects an
invalid operation id or an oversized canonical payload without database access,
opens one connection with one `READ COMMITTED` transaction, sets the
transaction-local `statement_timeout` and `lock_timeout`, validates the actor and
the live simulation session, refuses a command whose registration does not allow
it once the session's account session ended, claims the operation in
`item_operations` or replays its stored result, sets the `item_mutation`
savepoint, runs the handler, finalizes, completes the operation, and commits. A
rejection rolls back to the savepoint and stores the rejected result, except
for a timeout or a retried system operation, which roll back completely and
release the claim. A
transaction whose commit or rollback was attempted is never rolled back again,
so a constraint that fails at COMMIT is returned as an unstored rejection or
propagates with its original error. The timeouts travel with the first
statement that needs them, and statements that nothing decides between share a
round trip, as [Round Trips](#round-trips) describes.

`ItemTransactionContext` is the handler-facing API. It carries the
`ItemTransactionSession` (connection, transaction, operation, actor, and the
`PostgresTransactionScope` for other modules' contracts) and five facets. The
handlers of the modules above Items see the scope, the operation id, the
actor, the facets, and `Reject`, and the facet members that
[Public Surface](#public-surface) publishes; the connection, the transaction,
and every other member stay Items' own:

| Facet | Type | Responsibility |
| --- | --- | --- |
| `Authority` | `ItemActorAuthority` | System, account, NPC service, and live container access, and the capability claims of a live operation |
| `Locks` | `ItemTransactionLocks` | Character state locks (`CharacterItemStateLocks`) and the mutation scope (`ItemMutationScopeLocks`) |
| `State` | `ItemStateReader` | Item, container, definition, policy, equipped tool kind, and vendor profile loads with their ownership and revision checks |
| `Placement` | `ItemSlotPlacement` | Container slot and equipment slot rules, and the character level |
| `Journal` | `ItemChangeJournal` | Audit changes, touched characters and containers, result items, Recovery deliveries, and the named result sections |

The context resolves current definitions and slot data from the mirrored
catalog but delegates stack, equipment, Bag, policy capability, and
integer-weight decisions to the shared WorldData rules. The
kernel does not depend on HTTP, Unity, or SimulationWorker runtime state.
Account, system, and simulation-worker actors are explicit command inputs, and
offline access and exact live-session access are actor requirements that the
kernel enforces while the durable character lock is held.

`ItemTransactionFinalizer` turns the journal into container revisions, carry
weight with the hard cap, character revisions with each touched character's
balance, result item revisions, item changes, and audit rows. The item changes
are the final state of every item an audit change recorded: its definition,
quantity, revision, container slot or equipment slot, and active policies with
their protection source, or `Removed` for an item that no longer exists. A Bag
in the Bag slot also names its contents container and revision, and every item
inside it is reported too, so the client sees the contents of a Bag it just
equipped. A transaction that changed more than 32 items reports none. The
worker turns the item changes into `OwnerItemStateChanged`, described in
[Realtime Protocol](REALTIME_PROTOCOL.md#owner-item-state-changes), so the
client patches its inventory instead of reloading it. Every item write must
therefore record an audit change, which
`ItemTransactionChangeReportIntegrationTests` checks against the inventory
snapshot for every move. A stored result without item changes, as older stored
results are, carries no change and no balance, and the worker then sends no
change. Handlers never commit, roll back, or open a connection, and they reject
only through `ItemTransactionContext.Reject`.

The finalizer also copies the journal's named result sections into
`ItemTransactionResult.Sections`. A command above the kernel sets a section
with `ItemChangeJournal.SetSection(name, value)`, and the value is serialized
with the persisted JSON options when the result is built. Each section is a
top-level key of the stored result JSON, so the journal refuses the name of a
result property, compared without regard to case as stored results are read.
The kernel stores and replays sections without reading them; the code that
writes a section reads it with `ItemTransactionResult.Section(name)`, which
treats a stored `null` as no section, or with
`ItemTransactionResult.ReadSection<TValue>(name)`, which reads it back with the
persisted JSON options. Three sections exist: `questLog`, the quests that a
quest command or a counted gathering yield changed, which Quests'
`QuestLogSection` writes and reads, `progression`, the character's progression
after a quest command that granted experience or set its level, which Quests'
`ProgressionSection` writes and reads, and `questDrops`, the quest drops that a
durable Mob corpse kept, which `QuestDropSection` writes and reads. Results stored before the
sections hold the same keys with the same shapes, and every other stored result
holds `"questLog": null`, so all of them replay their quest parts. A result
written now has no key for a section it does not hold.

`SimulationItemOperationResponse`, the worker's item, quest, and live Mob loot
response, passes every section that holds a value through as a top-level key
after its own properties, as written, so `questLog` keeps its place and shape.
It writes no key for a section that the result does not hold or holds as `null`,
and never one named like one of its own properties. The worker reads a missing
`questLog` as no quest log change, reads `progression` into its response type
without using it yet, and ignores a section it does not read.

`ItemTransactionKernelBoundaryTests` pins the boundary: only `Kernel/` begins,
commits, or rolls back a transaction, uses the savepoint or `set_config`, or
touches `item_operations`; handlers hold only readonly injected state; no
transaction code runs database commands in parallel; handlers take locks in the
order below; only `ItemTransactionRejection` throws a rejection; the kernel never
uses HTTP API error codes; and only the types named in
[Cross-Module Statements](#cross-module-statements), and the command sources
that pass contracts to the handlers they build, use another module's contracts
or SQL fragments. The handler rules, readonly state, the lock order, sequential
commands, rejection only through the context, and no HTTP API error codes, hold
for the item command handlers of every module, each of which lives in its
module's `Transactions/Handlers/` folder.

### Round Trips

Every statement that travels alone costs a network round trip, and an item
operation runs one transaction of dozens of statements. Platform's
`PostgresBatch` sends several statements in one round trip, in the caller's
transaction: the owner of each statement adds it through its own code and reads
its own `PostgresBatchResult<T>` once the batch ran. PostgreSQL still runs every
statement on its own, in the order it was added, each with its own snapshot in
`READ COMMITTED`, so "lock in one statement, read in the next" holds inside a
batch, and the transaction's `statement_timeout` and `lock_timeout` apply to each
statement. A statement binds its parameters as a Dapper command does and reads
its rows with Dapper's mapping. When a statement fails, PostgreSQL skips the rest
of the batch and `ExecuteAsync` throws that statement's error, so a lock timeout,
a deadlock, or a constraint inside a batch ends the transaction as it did when
the statement travelled alone, and the rows read before it keep their results.

Locks, reads, checks, and writes keep one order, whatever travels together. A
run of statements shares a round trip when no statement's text or parameters
depend on an earlier result of the run. A check between two statements moves
after the batch only when that changes nothing observable: the same rejection
with the same message wins in the same order, and a rejected transaction rolls
back, which releases a lock that a later statement of the batch took too. A run
ends before a statement that must not run after a check failed: one that writes,
one that could lock rows of another owner, and one whose parameters come from an
earlier result.

| Run | Statements in one round trip | Where it ends and why |
| --- | --- | --- |
| Prelude of a worker actor | The transaction's settings and the character lock (S22); the session lock (S23), the worker read (S24), and the assignment share lock (S25) | The session lock waits for the character check, because the session of a character that another account owns must not be locked. The other two touch only the acting worker's own rows. A failed session or worker check decides over the result or error of a statement after it, as it did when that statement never ran |
| Claim | The operation claim and the savepoint of its mutation, for an actor that is no worker with the settings | A claim that finds a stored result leaves the savepoint unused |
| Character locks | The characters and then the item states of those that are active | The checks of both follow, so a missing character is found after the locks of the others |
| Mutation scope | The discovery reads; the container, item, and policy locks. The Bag children's read joins the container lock and the item and policy locks wait for it, because it names what they lock | The Bag root lock with its check stays alone |
| Relocation, container swap, and live Mob loot grant | `LockCharacterStatesAndScopeAsync` sends the discovery with the character locks, and the handler's first reads with the last locks: the items and their definitions, and for a relocation and a grant the container and its slots. A definition id comes from the discovery or the command, because an item never changes its definition | The handler's checks, in the order of the reads. A read that one of those results names, such as the target item of a grant, follows in a round trip of its own |
| Audit states | The item row and its policies, also when the item is gone | |
| Writes with their audit states | A write of one statement with the reads of the audit states before and after it, for every handler that changes one item at a time | A write of several statements in one command and a new Bag's contents container keep their own round trips |
| Finalizer | The handler's pending `Writes`, the container revisions, and the new carry state of every touched character; then the character revisions, the item changes, and the result items | The hard cap check, because the character's update writes after it |
| Completion | The audit rows and the operation's completion; the rollback to the savepoint and the stored rejection | The commit stays alone, because a constraint that fails there must be told apart |

`ItemTransactionContext.Writes` holds a handler's last writes unsent, and
`ItemChangeJournal.AddPendingItemAudit` records their audit changes, whose
states are known once the finalizer ran the batch. A handler that reads or
writes after a pending write runs `Writes` itself first, as Loot all does
between its steps; until then the session's `Connection` and `Scope` throw.

The goldens pin the round trips of every operation, and
`ItemTransactionRoundTripTests` states a budget for the most frequent one: a
worker's relocation between two inventory slots takes at most 9 round trips, 33
when every statement travelled alone. An operation holds one connection of the
pool from its first round trip to its last, so their number decides how many
operations a pool serves. The same tests check that a relocation rejects in the
order of its checks, that a lock timeout inside a batch answers
`item_transaction_timeout` and releases the claim, and that a failed session or
worker check wins over a lock timeout of the assignment share lock in its round
trip.

### Prepared Statements

GameService's pool prepares a statement on a connection once that connection
sent it five times, up to `Database:MaximumPreparedStatements` per connection,
so PostgreSQL parses it once instead of on every call. By default PostgreSQL
still plans a prepared statement again for each call when it estimates that the
call's own values give a cheaper plan, as it does for every `= any(@Ids)`. The
kernel's settings therefore include `plan_cache_mode = force_generic_plan` for
the item transaction: its statements find their rows by id, so one plan fits
every value. A handler statement whose best plan depends on its values, such as
a search over a time range, does not belong in an item transaction.

One plan for every value only works when an index leads to the rows. A statement
that finds them through an `or` with a subquery, or by comparing an expression
over joined tables, reads every item in the game, whatever the values are, and
costs more with every new player. Write such a condition as a `union` of indexed
lookups instead, as the finalizer's changed items and `ItemOwnershipSql.IsOwnedBy`
do. The golden tests ask PostgreSQL for the plan of every statement they pin, in a
database with thousands of characters, and fail for one that reads a table of
players' rows without an index condition. They do not judge how many rows that
condition leaves. Write the type of a parameter that PostgreSQL cannot infer,
such as `@CharacterId::uuid` as the result of a `case`, so that check can prepare
the statement.

A connection plans such a statement again when the table's statistics or
definition change. A migration that changes the type of a column that a running
GameService reads fails that statement with `cached plan must not change result
type`, which is one more reason for the expand and contract rule of
[Compatible Migrations](#compatible-migrations).

### Operation Kinds

Every command persists its operation kind in `item_operations`, and the item
metrics label transactions with it, as [Monitoring](MONITORING.md#gameservice)
describes. The callers are the routes in
[HTTP Surface](SERVICE_FEATURES.md#http-surface) and the
system services.

| Operation kind | Command | Handler | Caller |
| --- | --- | --- | --- |
| `grant` | `GrantItemCommand` | `ItemGrantCommandHandler` | Quest grants on the worker route, the Development item tool and its packages, and the stack stress fixtures |
| `relocate` | `RelocateItemCommand` | `ItemRelocationCommandHandler` | Account and worker routes |
| `swap_container_items` | `SwapContainerItemsCommand` | `ItemRelocationCommandHandler` | Worker route |
| `equip`, `unequip` | `EquipItemCommand`, whose optional quantity equips part of a stack into an empty slot, and `UnequipItemCommand` | `ItemEquipmentCommandHandler` | Worker route; Development item packages also equip |
| `split_stack`, `merge_stacks` | `SplitItemStackCommand`, `MergeItemStacksCommand`, whose optional quantity merges part of the source | `ItemStackCommandHandler` | Account and worker routes |
| `consume_quantity` | `ConsumeItemQuantityCommand` | `ItemStackCommandHandler` | No caller outside tests yet |
| `consume_equipped_ammunition` | `ConsumeEquippedAmmunitionCommand` | `AmmunitionConsumptionCommandHandler` | Worker ammunition route |
| `consume_carried_item` | `ConsumeCarriedItemCommand`, which spends one carried item of a definition from the first carried stack: the permanent inventory before the equipped Bag, each by slot, never the Bank, Recovery Storage, or equipment; `item_not_carried` when none is carried | `CarriedItemConsumptionCommandHandler` | Worker route, for the use of a consumable, with the definition id in its `definitionId` field |
| `destroy` | `DestroyItemCommand` | `ItemDestructionCommandHandler` | Account and worker routes |
| `swap_bag_aggregates` | `SwapBagAggregatesCommand` | `BagAggregateCommandHandler` | No caller outside tests yet; it swaps complete Bag aggregates, also between characters |
| `add_recovery_delivery`, `claim_recovery_delivery` | `AddRecoveryDeliveryCommand`, `ClaimRecoveryDeliveryCommand` | `RecoveryDeliveryCommandHandler` | Development item packages add deliveries; the worker route claims them |
| `apply_item_policy`, `remove_insurance_policy` | `ApplyItemPolicyCommand`, `RemoveInsurancePolicyCommand` | `ItemPolicyCommandHandler` | Worker route, for the insurance capability |
| `abandon_quest_items` | `AbandonQuestItemsCommand` | `QuestItemCommandHandler` in Quests | System test tools |
| `accept_quest`, `abandon_quest`, `regrant_quest_items` | `AcceptQuestCommand`, `AbandonQuestCommand`, `RegrantQuestItemsCommand` | `QuestCommandHandler` in Quests | Worker quest route |
| `talk_to_quest_npc`, `deliver_quest_items`, `turn_in_quest` | `TalkToQuestNpcCommand`, `DeliverQuestItemsCommand`, `TurnInQuestCommand` | `QuestCommandHandler` in Quests | Worker quest route |
| `credit_mob_kill` | `CreditMobKillCommand` | `QuestCommandHandler` in Quests | Worker quest route, for every character a Mob's death credits when the Mob gives experience or a quest may count it |
| `admin_set_character_level`, `admin_grant_experience`, `admin_grant_currency` | `AdminSetCharacterLevelCommand`, `AdminGrantExperienceCommand`, `AdminGrantCurrencyCommand` | `QuestCommandHandler` in Quests | Worker quest route, for the Admin menu in the Development environment |
| `operator_order` | `CarryOutOperatorOrderCommand` | `OperatorOrderCommandHandler` in Operators | The order routes, the sweep of open orders in `OperatorOrderHostedService`, and the worker operator order route. The operation id is the order's id, so an order changes the character once, whoever carries it out |
| `process_player_death` | `ProcessPlayerDeathCommand` | `PlayerDeathCommandHandler` | Worker player death route and the Development corpse fixture |
| `expire_corpse` | `ExpireCorpseCommand` | `CorpseExpiryCommandHandler` | `CorpseExpiryHostedService` |
| `loot_corpse_item`, `loot_corpse_partial_stack`, `loot_corpse_item_to_equipment` | `LootCorpseItemCommand`, `LootCorpsePartialStackCommand`, `LootCorpseItemToEquipmentCommand` | `CorpseLootCommandHandler` | Worker corpse route |
| `deposit_corpse_item`, `deposit_corpse_partial_stack` | `DepositCorpseItemCommand`, `DepositCorpsePartialStackCommand` | `CorpseDepositCommandHandler` | Worker corpse route |
| `move_corpse_item`, `move_corpse_partial_stack` | `MoveCorpseItemCommand`, `MoveCorpsePartialStackCommand` | `CorpseInternalMoveCommandHandler` | Worker corpse route |
| `swap_corpse_bag` | `SwapCorpseBagCommand` | `CorpseBagSwapCommandHandler` | Worker corpse route |
| `loot_all_corpse_items` | `LootAllCorpseItemsCommand` | `CorpseLootAllCommandHandler` | Worker corpse route |
| `create_persistent_mob_corpse` | `CreatePersistentMobCorpseCommand` | `MobCorpseCommandHandler` | Worker durable Mob corpse route and the stack stress loot fixture |
| `grant_mob_loot`, `grant_mob_loot_all` | `GrantMobLootCommand`, `GrantMobLootAllCommand` | `MobLootGrantCommandHandler`, `MobLootAllGrantCommandHandler` | Worker live Mob loot routes |
| `expire_recovery_delivery` | `ExpireRecoveryDeliveryCommand` | `RecoveryExpiryCommandHandler` | Item operations maintenance |
| `vendor_purchase`, `vendor_sale` | `PurchaseFromVendorCommand`, `SellToVendorCommand` | `VendorCommandHandler` in Economy | Worker route, through Economy's operation handlers, for the vendor capability |
| `gather_resource` | `GatherResourceCommand` | `GatherResourceCommandHandler` in Economy | Worker route, through Economy's operation handler, for a resource node |

The registrations of `process_player_death`, `create_persistent_mob_corpse`,
`grant_mob_loot`, `expire_corpse`, and `expire_recovery_delivery` mark them as
retried system operations, whose ids need not be random and whose rejections
roll back completely instead of being stored. Those of `process_player_death`,
`create_persistent_mob_corpse`, `expire_corpse`, `apply_item_policy`,
`remove_insurance_policy`, and `abandon_quest_items` mark them as operationally
significant, so their commits are logged at `Information` instead of `Debug`.
Those of `apply_item_policy`, `remove_insurance_policy`, `abandon_quest_items`,
and `process_player_death` mark them as policy actions: each of their
transactions, committed or rejected, counts in the policy actions metric.
Those of `process_player_death`, `consume_equipped_ammunition`, and
`credit_mob_kill` set `MayRunAfterAccountSessionEnd`: they are the work of a
character's body that stays in the world after its account session ended, as
[Account Session End](SERVICE_FEATURES.md#account-session-end) describes, so
they run for a simulation session whose account session ended. For such a
session `ItemSimulationAuthority` refuses every other command, after every
check that ends the session, with `account_session_replaced` or
`account_session_ended`; a new kind is refused unless its registration sets
the flag, and the catalog tests pin the three kinds.
The `claim_recovery_delivery` registration sorts the claimed items by id and
revision for the idempotency payload. `ItemOperationAdmission` checks the
operation id rule and the payload limit before any database access.
[Item Transactions](SERVICE_FEATURES.md#item-transactions) describes both rules
as clients see them.

### Areas

The quest and economy code live in the Quests and Economy modules, above Items,
so the module boundaries keep them apart from the kernel: Items references
neither, and their commands reach the kernel only through Items' `Contracts`.
Corpses, death, and Mob loot stay in Items as their own area, because a corpse
is an item container and their code writes item tables directly:

| Area | Code |
| --- | --- |
| Corpse | The corpse handlers, `PlayerDeath/`, `MobCorpseCommandHandler`, the Mob loot grant handlers, `CorpseCommandSource`, the corpse, durable corpse, Loot all, and Mob loot code in `Domain/` with `CorpseQuestDrops`, `CorpseService`, and the corpse contracts and routes |

Two rules hold inside Items, and `ItemAreaBoundaryTests` enforces both from the
sources:

- The corpse area learns what a quest asks for only through `IQuestDropDemand`,
  which no Items code outside the corpse area uses, and it uses no other SPI
  that the quest code implements.
- The kernel names no quest, vendor, or gathering feature. Its one vendor name
  is `ItemStateReader.LoadVendorAsync`, because the vendor profiles are part of
  the mirrored item catalog.

The item primitives that the quest and economy commands use name no area;
those that they call are public in Items' `Contracts`:

| Primitive | What it does |
| --- | --- |
| `CarriedAcquisition` | Places new items into carried storage by the carried acquisition rule, also stack-sized parts of a larger quantity, and new protected items with a lineage that never merge into an existing stack |
| `ItemLineage` and `LineageItems` | An item's lineage is the source kind and id of its active `protected_on_death` policy, such as `quest_grant` and a quest. `LineageItems` counts the items of a definition with a lineage that a character owns anywhere, computes the part of an offer that a character still lacks toward a wanted total, and removes every lineage item of the quest item category with a destruction reason |
| `LineageNeedPlan` | Shares what a character still lacks between the offers of one transaction, so two drops of one item never take more than is wanted |
| `CarriedStacks` | Counts and takes the carried stacks of a definition that count for a lineage: stacks without an active policy, or with the lineage for an item of the quest item category |
| `ItemQuantityConsumption.RemoveForReasonAsync` | Removes a quantity of an item; a whole item [ends](#item-ends) with the reason |
| `ItemPolicyStates.ToPolicyStates` | Turns an item's policies, which `ItemStateReader.LoadPoliciesAsync` loads, into the inputs of the shared policy rules |
| `ItemStateReader.HasEquippedToolKindAsync` | Whether the character has an item of an active tool kind in the `tool` slot |
| `ItemSlotPlacement.LoadCharacterLevelAsync` | The character's level |
| `ItemActorAuthority.EnsureCapability` | Requires a live operation whose capability claim of a kind names exactly an id, with the caller's error code and message |

Live access carries the city services as flags and every other capability as
a claim: `ItemTransactionLiveAccess.Capabilities` maps a capability kind to
the id that the worker validated. The code that receives a worker operation
sets its own claims: Economy's operation handlers claim the `vendor` kind with
the vendor profile through `VendorAccess`, and the quest route claims the
`quest_npc` kind with the NPC's actor definition through `QuestNpcAccess`. Each
also checks its claim through `EnsureCapability` with its own error code.

Items owns two SPIs that Quests implements, each with exactly one
implementation, which the host's SPI check requires at startup and
`ModuleCompositionTests` pins. `IQuestDropDemand` returns the quantity that the
collect objective of a quest's current step asks for in total, when the drop's
source is one of its drop sources, or 0, and `IItemCatalogReferences` lets the
quest catalog check its item references before Items' seeder mirrors the item
catalog. `CorpseQuestDrops` builds the corpse rules of quest drops on
`IQuestDropDemand` and the lineage primitives: what a quest drop item is, its
lineage policies, which corpse a drop may leave, the need of one drop, the
shared plan, and the Loot all plan. Economy's `GatherResourceCommandHandler`
credits quests through Quests' contract `IQuestGatherCredit`, which
`QuestGatherCredit` implements.

### Item Ends

An item ends when it is used up, sold, merged into another stack, destroyed, or
expires with its corpse or Recovery delivery. `ItemDestructions` is the only code
that deletes a row of `item_instances`, and the same statement writes the end
record in `item_destructions` from the deleted row: the item's id, definition and
quantity, the operation, a reason, and `move_count`, how often the item had moved
between Shard Groups. `ItemEndBoundaryTests` fails for another statement that
deletes items, writes end records, or deletes the containers or characters that
items go with, also in a migration. Every scenario test that audits the economy
checks that each item that its journal knows either exists or has an end record.
The one other way out of a group is a [move](#moves): the seal deletes the rows that
it packed, the item goes on under the same id, and the journal says `transfer_out`.

The records are complete for a reason. When a database comes back from an earlier
moment, items that ended after it exist again. The [opening
check](SCALING_DESIGN.md#backups-and-restores) between groups tells such a copy
from the true item by the highest `move_count`, and by the end record when the
counts are equal.

### Worker Item Operations

The worker item route, `POST /api/simulation-sessions/{id}/item-operations`,
belongs to Items: `SimulationItemMutationService` checks the authenticated
worker and the request's core fields, builds the simulation actor with the city
service access that the worker validated, and runs the kinds of its own
commands: `relocate`, `equip`, `unequip`, `split_stack`, `merge_stacks`,
`swap_container_items`, `destroy`, `claim_recovery_delivery`,
`apply_item_policy`, and `remove_insurance_policy`. It hands every other kind to
the `ISimulationItemOperationHandler` of that kind, and answers a kind without a
handler with `400` and `item_simulation_operation_invalid`.

A module adds an operation kind without an edit in Items: it registers a
stateless singleton that implements `ISimulationItemOperationHandler`, whose
`OperationKind` names the kind and whose `ExecuteAsync` receives a
`SimulationItemOperation`. That holds what the route established: the
authenticated worker and simulation session, the request's core fields, the
simulation actor, and the request fields that Items does not know, which
`SimulationItemOperationRequest` and its access keep as JSON extension data.
The handler names and checks its own fields:

- `ReadFields<TFields>()` and `ReadAccessFields<TFields>()` read the unknown
  fields of the request and of its access into the handler's own record with
  the route's JSON options, so names match without regard to case and numbers
  may come as strings, as on the route. A field of the wrong type refuses the
  request exactly as the route's JSON binding refuses a body: in Development
  with the binding's `BadHttpRequestException`, which the API pipeline answers
  with `400` and `invalid_request`, and otherwise with the bare `400` and the
  binding's Debug entry, which the status code pages complete with `http_error`.
- `HasItem` and `HasInteraction` apply the route's own checks of an item with
  its expected revision and of the validated interaction.
- `Unsupported()` gives the route's answer to a request that its kind cannot
  run.
- `RunAsync` runs the handler's command under the operation's id with the
  actor that the handler passes, after it added the capability claims of its
  kind, and answers like the route: a committed result with the character's
  state afterwards, a rejection as the handler's mapping gives it, which falls
  back to `SimulationItemRejections`.

`SimulationItemOperationHandlers` collects the handlers. Two handlers of one
kind, a handler of a kind that the route runs itself, or a handler without a
kind fail its construction with a message that names both sides, and the route
builds it when its endpoints are mapped, so the conflict stops the start.
`SimulationItemOperationHandlersTests` pins the route's own kinds and these
failures. Economy's `VendorPurchaseOperationHandler`,
`VendorSaleOperationHandler`, and `GatherResourceOperationHandler` are the
handlers today.

### Quest Commands

The quest commands belong to the Quests module, in
`src/Server/GameService.Quests/Transactions`. `QuestsModule` registers
`QuestCommandSource` with Items' item command catalog, and
`SimulationQuestMutationService` runs them through `IItemTransactions`, so each
is an item transaction of the kernel with its operation id, replay, and audit.
They change items only through `ItemTransactionContext` and the item
primitives, change the quest log through `ICharacterQuestLog` in the item
transaction, and take their quest definitions from `IQuestDefinitions`:

- An action at a quest NPC requires the quest access of the live session: its
  `quest_npc` capability claim must name the NPC that the quest needs, which
  `QuestNpcAccess` checks: the giver for `AcceptQuestCommand` and
  `RegrantQuestItemsCommand`, the objective's NPC for `TalkToQuestNpcCommand`
  and `DeliverQuestItemsCommand`, and the turn-in NPC for `TurnInQuestCommand`.
  The worker sets it from the quest capability it validated, never from a
  client value. `AbandonQuestCommand` and `CreditMobKillCommand` need only the
  live session.
- Quest commands lock the character with
  `LockCharacterStateForIdempotentEventAsync`, without an expected character
  revision, because they only fill free carried slots or take items with the
  quest's lineage.
- `AcceptQuestCommand` checks availability with the shared `QuestRules`, the
  character level, and the quest log, and grants every start item as a new
  protected stack with the quest's lineage, the `quest_grant` policy source with
  the quest id, through `CarriedAcquisition.AcquireWithLineageAsync`, which never
  merges into an existing stack. Missing room rejects the acceptance with
  `inventory_full`.
- `AbandonQuestCommand` removes every item with the quest's lineage wherever the
  character owns it, with the `quest_abandoned` destruction reason, through
  `QuestLineage` on the lineage primitive, which `AbandonQuestItemsCommand`
  shares.
- `RegrantQuestItemsCommand` grants the start items that the quest still needs
  and the character no longer owns: the start quantity less what completed
  deliveries took, less what the character owns with the lineage.
- `QuestProgression` counts progress for the counted objectives of the current
  steps, up to each objective's count, and moves a quest whose current step is
  complete to its next step with zero progress. A complete last step waits for
  the turn-in. `CreditMobKillCommand` first grants the kill's experience
  through `ICharacterProgression.GrantKillExperienceAsync` with the Mob's level,
  experience percent and credited count. The same operation credits the
  assigned Gold share through the wallet with a `mob_kill` ledger row
  naming the Mob definition if the balance permits it. The command
  then counts one kill for every kill objective that names the Mob's actor
  definition or one of its tags, as the shared `QuestRules.CountsKill` decides,
  with one `mob_kill_credited` audit entry that names the Mob, its level, the
  experience that counted, the level after, and the changed quests. It always
  sets the `progression` section. `GatherResourceCommand` counts the yield
  for every gather objective of the node's actor definition,
  `QuestRules.CountsGather`, in the gathering transaction when the worker names
  the node's `ResourceActorId`, through Quests' `IQuestGatherCredit`, which
  Economy's gathering command calls and `QuestGatherCredit` implements. A credit
  that no current step asks for changes no quest.
- `TalkToQuestNpcCommand` completes a talk-to objective of the current step, and
  `DeliverQuestItemsCommand` takes the objective's count from carried storage
  and completes a deliver objective. `QuestLineage` counts and takes carried
  stacks of the permanent inventory and the equipped Bag through the
  `CarriedStacks` primitive: ordinary items without an active policy, and quest
  items with the quest's lineage.
- `TurnInQuestCommand` requires the last step to be current with its counted
  objectives complete and its collect objectives covered by carried items, and
  one of the reward choices when the quest offers them. It takes the collected
  items, removes what is left with the quest's lineage with the
  `quest_completed` destruction reason, places the rewards through carried
  acquisition, credits the Gold reward with a `quest_reward` ledger row, grants
  the experience reward through `ICharacterProgression.GrantExperienceAsync`
  when the quest has one, and counts the completion. Its `quest_turned_in`
  audit entry names the Gold, the experience reward and the experience that
  counted, and the reward items, and a turn-in with an experience reward sets
  the `progression` section. Missing room for a reward rejects the whole
  turn-in with `inventory_full`.
- The Admin menu's quest tools are `QuestCommandHandler` commands too, in
  `QuestCommandHandler.Admin.cs`: `AdminAcceptQuestCommand`,
  `AdminCompleteQuestObjectiveCommand`, `AdminCompleteQuestStepCommand`,
  `AdminMakeQuestReadyCommand`, `AdminResetQuestCommand`,
  `AdminResetQuestChainCommand`, and `AdminResetQuestsCommand`. They require
  the simulation worker authority, fill collect objectives through carried
  acquisition, ordinary items in stack-sized parts with
  `CarriedAcquisition.AcquireStacksAsync`, and reset through
  `ICharacterQuestLog.ForgetAsync` and
  `QuestLineage` with the `quest_reset` destruction reason. The progression
  tools `AdminSetCharacterLevelCommand` and `AdminGrantExperienceCommand` set a
  level from 1 to `ICharacterProgression.MaximumLevel` or grant 1 to
  1,000,000,000,000 experience with the `admin` source, each with an audit
  entry, `character_admin_level_set` or `character_admin_experience_granted`,
  and the `progression` section. The currency tool `AdminGrantCurrencyCommand`
  credits 1 to 1,000,000,000,000 gold through `ICharacterWallet.CreditAsync`
  with an `admin_grant` ledger row whose source id is `admin_menu` and whose
  item operation is its own, rejects a balance above the maximum with
  `currency_limit_exceeded`, touches the character so the result carries the
  new balance, and writes the audit entry `character_admin_currency_granted`.
  `SimulationQuestMutationService` routes them only while
  `QuestsModuleOptions.DevelopmentQuestTools` is on, which only the Development
  environment sets.
- The result names the changed quests in its `questLog` section, which
  `QuestLogSection` writes and reads: the quest log revision afterwards and each
  quest's step, the progress of its counted objectives, and its completion
  count. A stored result replays it, and the worker item response passes it
  through as its `questLog`. The `progression` section, which
  `ProgressionSection` writes and reads, names the character's level,
  experience, what the level needs, the highest Mob level without experience,
  the experience that counted, and the levels gained, which a set level may
  make negative. A replay returns the stored section and grants nothing again.
- The quest commands reject with Items' codes and their own,
  `QuestTransactionErrorCodes`. Codes that the item commands also use, such as
  `quest_grant_invalid`, `quest_item_not_needed`, and `inventory_full`, are
  Items' codes. `SimulationQuestRejections` gives the quest codes their HTTP
  status and every other code the status of Items' `SimulationItemRejections`,
  so the worker quest route answers an item code exactly as the worker item
  route does.

### Vendor, Gathering, And Ammunition Commands

The vendor and gathering commands belong to the Economy module, in
`src/Server/GameService.Economy/Transactions`. `EconomyModule` registers
`EconomyCommandSource` with Items' item command catalog and its three operation
handlers with the worker item route. Every economy handler reads all the economy
fields, `definitionId`, `expectedPrice`, `resourceProfileId`, `resourceNodeId`,
`requiredToolKind`, `resourceActorId`, and the access's `vendorProfileId`, so a
field of the wrong type refuses any economy request. The handlers answer a
missing or invalid field with the route's unsupported answer and run the
commands through the route. The commands reject with Items' codes and their
own, `EconomyTransactionErrorCodes`: `vendor_access_required`,
`vendor_offer_unavailable`, `vendor_price_changed`, `vendor_will_not_buy`,
`gathering_tool_required`, and `gathering_yield_invalid`. Codes that other
commands also use, such as `vendor_unavailable` from the vendor profile load,
`currency_insufficient`, and `inventory_full`, are Items' codes.
`SimulationEconomyRejections` gives the economy codes their HTTP status and every
other code the status of Items' `SimulationItemRejections`.
`EconomyOperationValidationTests` pins, through the route's JSON, every answer
that a vendor or gathering request gets before or in its command's own checks.

Both vendor commands require the vendor access of the live session: its
`vendor` capability claim must equal the command's vendor, which `VendorAccess`
checks. The worker sends it from the vendor capability it validated, never from
a client value, and GameService loads that profile with its offers and sale
categories from the active mirrored catalog through
`ItemStateReader.LoadVendorAsync`. `VendorPricing` from
`Mmorpg.WorldData` computes the total, rounded up for a purchase and down for a
sale, so GameService and Unity charge and show the same price.

- `PurchaseFromVendorCommand` checks the expected character revision, the
  vendor offer, a quantity within one stack, and the expected total price,
  debits the wallet with a `vendor_purchase` ledger row, and places the items
  through carried acquisition.
- `SellToVendorCommand` checks the expected character and item revisions, takes
  all or part of one carried, unequipped stack through
  `ItemQuantityConsumption.RemoveForReasonAsync`, which [ends](#item-ends) a whole
  stack with the reason `vendor_sale` or reduces a partial one, and credits the
  wallet with a `vendor_sale` ledger row when the price is positive.
- `GatherResourceCommand` requires the SimulationWorker actor, checks with
  `ItemStateReader.HasEquippedToolKindAsync` that an item with the required
  active tool kind is equipped in the `tool` slot, refuses a Bag or quest item
  as yield, and places the yield through carried acquisition. It takes no
  expected character revision, because gathering must not fail when the player
  moves an item meanwhile; the live session fence and the worker's operation
  id, which it reuses when it retries an uncertain outcome, replace it.
- `ConsumeEquippedAmmunitionCommand` checks the expected item revision, and for
  a batch the expected character revision, that the item is ammunition in the
  character's `ammunition` slot, and that it holds at least the quantity, and
  deletes the stack when the batch spends all of it. `ProcessPlayerDeathCommand`
  accepts the same consumption for the shots that were not committed yet and
  applies it before it partitions the items.

`CarriedAcquisition` in `Domain/` implements the carried acquisition rule of
[Inventory And Death Loot Design](INVENTORY_AND_DEATH_LOOT_DESIGN.md#carried-acquisition)
in one all-or-nothing pass and rejects with `inventory_full` when the rest does
not fit; the finalizer still enforces the 140 percent hard cap.

The audit journal records `vendor_purchase` and `vendor_sale` with the vendor,
definition, quantity, price, and balance before and after, and
`resource_gathered` with the resource profile, node, Shard, worker runtime,
definition, and quantity. Acquired items are recorded as
`vendor_purchase_stack_increased`, `vendor_purchase_item_created`,
`resource_gathered_stack_increased`, and `resource_gathered_item_created`, and
sold items as `item_sold_to_vendor` or `item_quantity_sold_to_vendor`. The error
codes and their HTTP statuses are in
[Error Codes](SERVICE_FEATURES.md#error-codes).

## Lock Order

Every transaction that spans modules takes locks in the order of its side:

```text
Directory: accounts -> operator_actions -> account_bans -> account_sessions -> account_characters -> account_plays -> social_account_changes (ascending account id)

Group: simulation_accounts -> characters (ascending id)
  -> Placement (shards -> join tickets -> simulation sessions -> workers -> assignments -> simulation_plays -> simulation_session_notes)
  -> Items (entitlement advisory lock -> character_item_states ascending -> operator_orders -> containers and items)
```

No transaction holds locks of both sides, because they are in two databases, and
nobody holds a lock of one side while it asks the other.

A step of a [move](#moves) in the directory locks `account_characters`, then
`character_moves` and `account_character_previews`. In the group, a seal locks
`characters` before it stores its row of `character_departures`. The unpack locks
its row of `character_arrivals` before `characters`, and only it does.

[The opening check](#the-opening-check) takes the same locks in the same order, for
one character or one page of 500 logins, accounts or plays in each transaction. Where
it ends logins, takes in facts, or holds characters, it locks the rows of
`closed_databases` before all of them, by name. Nothing else waits for these rows
except a closing.

The account is always locked `FOR NO KEY UPDATE`, never `FOR UPDATE`, and so is
its copy in `simulation_accounts`. Two transactions of one account still wait for
each other. In the directory, a login, a logout, a ban and what else an
[operator](SERVICE_FEATURES.md#operators) does, a mute, a block filter, a character creation, and the opening of a [play](#plays) lock the account. In the
group, the issue of a join ticket, the settling of a play, a ticket consume, and the
[note](#notes-to-a-group) of a login, a logout, a mute or a block filter lock the
copy, so they follow each other there. The note of an ended login then uses up
its tickets and marks its simulation sessions after that, in a statement of its
own. A consume holds its ticket from before it writes its session until it
commits. So the note either finds the ticket and uses it up, or waits for the
consume and then sees the session that it created. A request that stores several
notes takes each of these tables in ascending id order.
`LoginDuringJoinIntegrationTests` holds a join at each of these points.

A pending ticket therefore always belongs to a login that no other login, logout
or revoke has ended, or whose note is on its way. The clock is the one end that writes nothing, so the issue
of a ticket for a login past its end, which only its simulation session still
holds, notes that on the ticket. Its consume returns to that session or answers
`invalid_ticket`; it never creates a session.

An item operation touches no account at all: it writes the id of its actor and
no key refers to it. `AccountRowLockIntegrationTests` holds the locks of such an
operation and checks that it never waits for a login, a logout or a join of the
same player.

A report of plays locks no account: it changes only the plays that it names, in
ascending id order, and the unique indexes refuse a second open play. The
trigger that ends a play runs after the lock of its session, and nothing locks a
session while it holds a play.

The Shard row is the one row that every join, session, corpse, and worker
heartbeat of a Shard touches, so its lock modes are fixed:

| Lock on the `shards` row | Who takes it | Waits for |
| --- | --- | --- |
| `FOR KEY SHARE` | A join ticket, the renewal of a worker heartbeat, and every foreign key insert of a row of the Shard: a ticket, a session, a corpse | Only a World rebind |
| `FOR NO KEY UPDATE` | A worker registration and a worker going offline, which change who owns the Shard | Each other and a World rebind |
| `FOR UPDATE` | Only a World rebind, so no row of the Shard can appear while it counts what blocks it | Everything above |

No normal traffic takes more than `FOR KEY SHARE`, so joins, ticket redeems,
deaths, and heartbeats of one Shard never queue on its row. A worker heartbeat
has two paths. The renewal, every heartbeat that changes nothing but the lease,
updates the worker row and then holds the assignment `FOR SHARE`, the lock of
every item operation, in the lock order. The registration, a first heartbeat, a
new runtime, a takeover, or another World, locks the worker the Shard is
assigned to and its own worker row, then the assignment `FOR UPDATE`, and reads
the assigned worker's health only after that, in a statement of its own, so it
never takes over a worker whose renewal it waited for. A World rebind then
raises its Shard lock to `FOR UPDATE` before it changes anything else. The
registration ends the tickets of a runtime it replaces under these locks and
releases its sessions after them, as described below. Every statement here that
needs a current value
after a lock reads it in the statement after the one that took the lock,
because a statement that waits for a row lock still reads with the snapshot
from before the wait.
A join locks the worker row `FOR NO KEY UPDATE` in a statement of its own and
counts the worker's capacity in the next one, because a statement that waits
for a row lock still counts with the snapshot from before the wait. The lock
serializes the joins of one worker until their ticket is committed and lets the
foreign key insert of a session through. A join reads the catalog revisions
before it, so it holds the lock, which the worker's heartbeat waits for, only
for the count and the ticket insert. `ShardRowLockIntegrationTests` holds each of these locks
and checks who waits.

`ICharacterQuestLog` takes no lock of its own. Its writes run only in
transactions that already hold the character's lock, and the revision upsert
that starts every write locks the quest log row of that character, so a quest
change can wait only on another transaction of the same character, which holds
the character lock first.

Regular traffic never waits for one simulation session while it holds others,
so one slow operation stalls only its own player. The registry heartbeat that
renews the lease of a runtime's sessions touches the worker's row and no session.
A checkpoint, which locks its characters `FOR KEY SHARE` and its sessions
`FOR SHARE`, first takes what is free with `SKIP LOCKED` in one short
transaction. Then it waits for one session that something else held, in a
transaction of its own, and tries the rest together again until none is left, so
every session of the request is saved before the answer. Each transaction
commits on its own, so a request that fails halfway keeps what it did, and the
worker sends it again.

Only the release of a worker's sessions, when the worker goes offline, registers
again after its session lease ran out, or is replaced, waits while it holds
several sessions. It locks them in ascending id order. Every other
statement that waits for a session locks one session at most, and retention
skips locked sessions, so none of them can deadlock with another. A session that
one of them waited for is checked again in its newest version, so a session
released meanwhile is skipped.

A registration ends the sessions of the leases before it with the new epoch and
releases them in a statement of its own after its commit, when it holds neither
the worker nor the assignment. A join that holds one of those sessions waits for
the worker's row, and an item operation then shares the assignment, so under
those locks both could deadlock with it. A failure in between leaves sessions
that are not live, which a join and the
[session comparison](SERVICE_FEATURES.md#session-comparison) release.

A takeover of the Shard by another worker and a worker that goes offline still
release the sessions after they locked the worker, against the order above,
since the assignment must not change before its sessions ended. When one of them
deadlocks with an operation of that runtime, PostgreSQL ends one of the two. A
registration is sent again, and a worker whose going offline failed is replaced
like one that crashed.

A join and a ticket consume that find a session whose worker holds no live lease
lock the worker's row `FOR NO KEY UPDATE` after the session, in the order above,
and decide in the next statement, so a heartbeat that renews at that moment is
either seen or waits.

The two note tables come last. A statement that notes a change for a worker
writes `simulation_session_notes` after it locked the session, and one that
notes a change for SocialService writes `social_account_changes` in ascending
account id. A transaction that locks a row after its note holds the account or
the session of that note, as every writer of the same row does, so two of them
wait for each other at that lock and never at the note. A block filter is stored
under the account's lock for the same reason as a chat mute: a join that is on
its way has either read the new one, or commits its session before the note about
the filter goes out.

The directory keeps at most one outstanding social ticket and one block filter
per account. Issuing a ticket replaces the previous hash and clears up to
64 expired tickets. Consuming deletes it atomically, then checks the exact
account and session. A filter revision survives the last unblock to reject
old copies. Neither table holds a session open.

The session comparison reads without locks, in statements of their own. What it
writes in the group, a copy of an account, the mark of an ended account session,
`missing_since`, and the release of a session that two lists missed, skips a
locked row, which the next comparison meets again. It holds no connection and no
lock while the directory answers it. The directory moves the ends of the reported
account sessions in a statement of its own, which locks those account sessions
`FOR NO KEY UPDATE` in ascending id order, skips the ones that a login or a
logout holds, and locks nothing else. The account session that a token resolve
extends is the only lock of its statement.

A session release that carries a final state and a checkpoint read the
sessions' characters without a lock, lock those characters `FOR KEY SHARE`
through `ICharacterSimulationStates`, and only then lock the sessions, the release `FOR NO KEY UPDATE` and the checkpoint
`FOR SHARE`. A first save of a character's state takes that key share lock
through its foreign key anyway, so taking it first keeps the order of a ticket
consume, which locks the character `FOR UPDATE` before it changes the session.

Ticket consume locks `character_item_states` before
`character_simulation_sessions`. That is safe because it first locks the
character `FOR UPDATE`, which conflicts with the `FOR NO KEY UPDATE` lock that
every item transaction takes on the same character.

An item mutation locks all its characters in ascending id order first, through
`ICharacterLocks`, and then their item states in ascending order. The only
transaction that locks item states without characters is a batch of the carry
recompute, which never waits on a character lock, so this order cannot
deadlock. Item states of deleted characters are never locked.

A durable Mob corpse refers to its owner but changes nothing of that character.
It locks the character `FOR KEY SHARE` before the worker lease, because a join
of the owner locks the character before the worker.
`MobCorpseLockOrderIntegrationTests` checks that the two never deadlock.

Inside Items, a handler takes its locks in this order: the advisory key (the
death event or Mob corpse key), then its characters and their item states in ascending id order, then the
corpse row for corpse interactions, then the mutation scope. The mutation scope
locks Bag aggregate roots, then containers, then ordinary items and Bag
children, then item policies, each in ascending id order. Every operation that
touches a Bag or one of its children therefore takes the Bag aggregate root
lock first.

## Migrations

Migration ids, SQL text, the `schema_migrations` table, and the migration
advisory lock never change. Each migration runs in its own transaction under the
advisory lock and records its id only after its SQL succeeded. The runner
stores no checksum, so `MigrationHistoryTests` pins the id, order, and SHA-256 of
every historic migration's SQL. Shipped migration ids and the identifiers
inside their SQL keep their historical names, such as `auth` and `world` for
what are now GameService and Shard concepts, because changing an applied
migration would break upgrades; the current schema uses only the canonical
topology names.

| # | Id | Owner |
| --- | --- | --- |
| 1 | `202607071600_auth_character_world_join` | host baseline |
| 2 | `202607101200_character_world_sessions` | host baseline |
| 3 | `202607121200_session_ticket_ownership` | host baseline |
| 4 | `202607121500_world_session_ownership` | host baseline |
| 5 | `202607131000_world_registry_heartbeat` | host baseline |
| 6 | `202607131900_single_active_account_session` | host baseline |
| 7 | `202607132100_world_runtime_registration` | host baseline |
| 8 | `202607141200_simulation_topology` | host baseline |
| 9 | `202607141300_single_active_account_simulation_session` | host baseline |
| 10 | `202607151200_item_persistence_foundation` | Items |
| 11 | `202607171200_player_corpse_persistence` | Items |
| 12 | `202607171210_player_death_carry_overflow` | Items |
| 13 | `202607181800_item_operations_hardening` | Items |
| 14 | `202607182100_development_world_identity` | Placement |
| 15 | `202607191200_worker_selected_world_binding` | Placement |
| 16 | `202610141800_release_retryable_operation_claims` | Items |
| 17 | `202610151000_equipped_item_lookup_index` | Items |
| 18 | `202610171200_item_catalog_alignment` | Items |
| 19 | `202610181200_character_level` | Characters |
| 20 | `202610181210_item_level_requirement` | Items |
| 21 | `202610181220_death_event_killer` | Items |
| 22 | `202610181230_worker_item_catalog_revision` | Placement |
| 23 | `202610181240_character_currency_ledger` | Characters |
| 24 | `202610181250_item_economy` | Items |
| 25 | `202610251200_character_appearance` | Characters |
| 26 | `202610261800_live_mob_loot_grants` | Items |
| 27 | `202611011200_remove_secure_container` | Items |
| 28 | `202611021200_remove_cloak_equipment` | Items |
| 29 | `202611021300_expand_permanent_inventory` | Items |
| 30 | `202611021700_reduce_permanent_inventory` | Items |
| 31 | `202611041800_mob_corpse_ownership` | Items |
| 32 | `202611042200_quest_log` | Quests |
| 33 | `202611050900_quest_reward_currency` | Characters |
| 34 | `202611051200_worker_quest_catalog_revision` | Placement |
| 35 | `202611051300_remove_placeholder_quest_items` | Items |
| 36 | `202611101200_corpse_source_character_name` | Items |
| 37 | `202611101300_item_catalog_names_removal` | Items |
| 38 | `202611121200_character_simulation_states` | Characters |
| 39 | `202611131200_simulation_session_account_end` | Placement |
| 40 | `202611141200_character_foreign_key_indexes` | Characters |
| 41 | `202611141210_placement_foreign_key_indexes` | Placement |
| 42 | `202611141220_item_foreign_keys_and_indexes` | Items |
| 43 | `202611141300_item_retention_indexes` | Items |
| 44 | `202611141310_placement_retention_indexes` | Placement |
| 45 | `202611141320_account_session_retention_index` | host directory |
| 46 | `202611141400_character_data_steps` | Characters |
| 47 | `202611141410_item_data_steps` | Items |
| 48 | `202611141420_character_item_state_backfill` | Items |
| 49 | `202611171400_join_ticket_transport_key` | Placement |
| 50 | `202611181200_simulation_session_generation` | Placement |
| 51 | `202611281200_character_experience` | Characters |
| 52 | `202612111200_iron_sword_off_hand` | Items |
| 53 | `202612131200_admin_grant_currency` | Characters |
| 54 | `202612131300_character_ability_bars` | Characters |
| 55 | `202612141200_character_action_bars` | Characters |
| 56 | `202612151200_mob_kill_currency` | Characters |
| 57 | `202612160900_account_chat_mute` | host directory |
| 58 | `202612161500_social_access` | Placement |
| 59 | `202612181200_worker_ability_catalog_revision` | Placement |
| 60 | `202612181800_join_ticket_protocol` | Placement |
| 61 | `202612231200_worker_session_lease` | Placement |
| 62 | `202612240900_account_characters` | host directory |
| 63 | `202612240910_character_directory_entries` | Characters |
| 64 | `202612240920_simulation_accounts` | Placement |
| 65 | `202612240930_item_operation_actor_account` | Items |
| 66 | `202612240940_ended_login_tickets` | Placement |
| 67 | `202612250900_account_notes` | host directory |
| 68 | `202612250910_simulation_ended_logins` | Placement |
| 69 | `202612251000_account_plays` | host directory |
| 70 | `202612251005_join_ticket_plays` | Placement |
| 71 | `202612251010_simulation_plays` | Placement |
| 72 | `202612251100_character_births` | host directory |
| 73 | `202612251110_character_homes` | Characters |
| 74 | `202612251120_play_reservations` | Placement |
| 75 | `202612251200_item_ends` | Items |
| 76 | `202612251300_character_departures` | Characters |
| 77 | `202612251305_currency_transfer_kinds` | Characters |
| 78 | `202612251310_character_move_confirmations` | host directory |
| 79 | `202612251320_open_play_characters` | Placement |
| 80 | `202612251400_opening_checks` | host directory |
| 81 | `202612251410_set_aside_departures` | Characters |
| 82 | `202612251420_set_aside_items` | Items |
| 83 | `202612251421_moved_item_index` | Items |
| 84 | `202612251422_moved_item_end_index` | Items |
| 85 | `202612251500_shard_group_reports` | host directory |
| 86 | `202612251510_play_logins` | Placement |
| 87 | `202612251511_play_login_index` | Placement |
| 88 | `202612260800_directory_moved_out` | host directory |
| 89 | `202612261000_shard_group_identity` | Placement |
| 90 | `202612261020_unused_first_shard` | Placement |
| 91 | `202612271000_item_operation_results` | Items |
| 92 | `202612271001_item_operation_result_index` | Items |
| 93 | `202612280910_operator_orders` | Operators |

The nine baseline migrations stay together in the host's
`LegacyBaselineMigrations` because #1 and #6 touch several modules' tables.
The migrations of the directory's tables stay there too, in `DirectoryMigrations`: the
directory has its own database and history now, and #88 drops what GameService still held
of it.
The table is the history of GameService. That of DirectoryService is under
[The Directory Service](#the-directory-service).

Each module lists its own migrations in `IGameServiceModule.Migrations`, from
its `CharactersSchemaMigrations`, `PlacementSchemaMigrations`,
`QuestsSchemaMigrations`, or `ItemsSchemaMigrations` list. `ServiceSchema` of
Platform merges the host list with the list of every module in the service,
sorted by ordinal id. Startup fails when an id repeats or when the merged list
does not start with the shipped history, so every new migration must sort after
the last shipped one. A new migration also appends its id to
`GameServiceSchema.FrozenHistory`, its id and SQL hash to
`MigrationHistoryTests`, and a row to the table above. `MigrationHistoryTests`
fails for a registered migration that is not in its history, so a migration
cannot ship without its hash, and it compares the three lists with each other,
including the owner column. A new migration of Accounts goes into
`AccountsSchemaMigrations`, `DirectorySchema.FrozenHistory` and
`DirectorySchemaTests` instead.

### Running Migrations

`ServiceDatabaseInitializer` applies the pending migrations and then runs
every seeder. Two things run it: the `migrate` command and a start with
`Database:RunMigrationsOnStartup`, which is true in the Development environment
and false otherwise. What this section says of GameService holds for DirectoryService and
its database too. `Mmorpg.GameService migrate`, the same executable, runs
before the web host starts, prints the migrations it applied and what the
seeders changed, and exits with 0, or prints the failure and exits with 1.
`migrate --plan` prints the pending migrations and what each seeder would
change, such as a catalog revision that differs, and applies nothing. Before
the migrations a seeder's plan reads a missing table as empty, so on a fresh
database it also lists rows that the baseline migrations insert, such as the
first Fleet and Shard. A start with `Database:RunMigrationsOnStartup` false
makes the same plan and refuses to start, with a message that names the
command, when the plan is not empty or the database cannot be read. A deploy
therefore runs `migrate` before the new version starts.
[Migrate The Database](LOCAL_DEVELOPMENT.md#migrate-the-database) shows the
command.

After the verb, the command's own option, `--plan` for `migrate` and `--json`
for `audit`, counts at any position and exactly as written. The configuration's
command line provider silently ignores what it does not understand, so every
other argument must be one that it reads as written: `--key=value`,
`--key value`, `/key=value`, `/key value`, or `key=value`. A bare word, a
switch without a value, a value that looks like another argument, a single
dash, and a near miss of the option, such as `--Plan`, `--plan=true`, or
`--dry-run`, make the command exit with 1 before it reads the configuration or
connects to anything, with one line that names the argument and the usage. A
plan therefore never falls through to a migration.

A database that has recorded migrations, and none of this service's own, belongs to another
service, such as the game's database in the settings of DirectoryService. Every path of
`ServiceDatabaseInitializer` refuses it before it applies, seeds or compares anything: a
start with either setting, `migrate`, its plan, `audit`, and the commands of
DirectoryService. The message names the setting, `ConnectionStrings:Postgres` or
`ConnectionStrings:Directory`, and never its value.

A database can be ahead of the build: it records migrations that the build does
not contain, because a newer release migrated it. `migrate` and `migrate --plan`
refuse it with exit code 1 and a message that names the unknown ids and says
that a newer release migrated it. They apply and seed nothing, because mirroring
this build's catalogs over a newer release's would undo it, and no option
overrides that. A start with `Database:RunMigrationsOnStartup` false goes on
when nothing else is pending, because the expand rule below promises that the
version before runs on the next schema, and logs one warning that names the
unknown ids. When a migration or a seed difference is pending too, it refuses
and says that the database is newer than this build, without advising
`migrate`, which would refuse it. A start with the setting true, the
Development convenience where a developer switches branches, migrates and seeds
as before and logs the same warning. `audit` refuses such a database with exit
code 2, and the scheduled audit logs a warning at each interval instead of
running, because the checks encode this build's schema and rules, which let it
run on the newer schema but do not make its judgment of what the newer release
wrote right: it could report violations that are not there or miss ones that
are. [Rolling Back A Release](#rolling-back-a-release) says when an older build
can run on a newer database.

A migrate-and-seed, which the `migrate` command and a start with
`Database:RunMigrationsOnStartup` run, first takes a second advisory lock,
`7104202611180900`, as a session lock on a connection of its own outside the
pool, so a pool of one connection still has its connection for the work, and
holds it until its last seed is written. A process that finds it taken asks again
every 250 ms and logs once that it waits. It never waits inside one statement,
because that statement would hold a snapshot, and a concurrent index build of
the other process waits for every older snapshot. So two processes never migrate and seed at the
same time, and a build that waited for a newer release reads that release's
ids when its turn comes and refuses, as
[Rolling Back A Release](#rolling-back-a-release) describes, instead of seeding
from a read it made before. A start without migrations holds the same lock while
it checks the database: otherwise a `migrate` that found no other process
running could replace a catalog right after an older build had passed its
checks, and that build would serve with the catalog it has. So a start waits for
as long as a `migrate` runs, also when that builds an index concurrently.
`migrate --plan` only reads and does not take the lock.

The initializer then reads the recorded ids to see whose database it is, and the runner
reads them to see what is pending, so a database without a pending migration sees two
reads. Each pending migration runs in its own transaction: it
takes the transaction form of the advisory lock, then sets the transaction's
`lock_timeout` to `Database:MigrationLockTimeoutMilliseconds`, checks that no
other process recorded the migration meanwhile, runs its SQL with the command
timeout `Database:MigrationCommandTimeoutSeconds`, and records its id.

Two waits are bounded, and two are not. Waiting for the advisory lock, which
another migrating process holds for as long as its migration runs, never times
out: the lock statements pass no command timeout, so Npgsql's 30 seconds do not
cut the wait off, and the `lock_timeout` is set only after the lock is held. The
SQL of a migration runs under its own explicit command timeout, 300 seconds by
default, because the connection's 30 seconds would fail every migration that
runs longer; a migration that exceeds it is cancelled with a message that names
it and the setting, and nothing of it is applied. The lock timeout bounds how
long a statement of the migration waits for a table lock that live traffic
holds. A statement that does not get its lock in time fails with a message that
names the migration and the setting, and nothing of the migration is applied, so
the statements that queue behind its request wait for at most that time. The same
holds when PostgreSQL ends the migration's transaction to resolve a deadlock with
live traffic, which a migration that changes more than one table can meet. It does
not bound a statement that got its lock: an `alter table` that has its lock
holds the table until the migration commits, and every access to the table waits
for it however long the SQL runs, which is why [Compatible Migrations](#compatible-migrations)
keep long work out of a migration. A failed migration runs again with the next
`migrate`.

PostgreSQL builds an index concurrently only outside a transaction. A migration
from `DatabaseMigration.CreateIndexConcurrently` is one
`create index concurrently` statement that names its index. The runner runs it
alone under the session form of the same advisory lock, with neither a lock
timeout nor a command timeout, because a concurrent build blocks no traffic
while it waits and takes as long as its table needs, and records it only
after the index is built. A failed build leaves the index invalid, so the next
run first drops an invalid index of that name with `drop index concurrently`
and builds it again, and keeps a valid one that a run built before it stopped.
`MigrationHistoryTests` pins a migration outside a transaction with its index
name.

### The Group Of A Database

`Directory:ShardGroupId` says which Shard Group a GameService is, `group-1` unless it is
set. The first `migrate`, or the first start that migrates, writes that id into
`shard_group_identity`, and from then on the database belongs to the group. A GameService
of another group refuses to migrate, to plan and to start there, before it changes
anything, and names both ids. Two groups whose connection strings were swapped would
otherwise each report the other's Shards and answer for characters that live elsewhere.

The id never changes. When a new, empty group was claimed under the wrong id, because
its setting was forgotten, drop its database, create it again and run `migrate`.

### Beside A Running Process

`migrate` and a start may happen while [other GameService
processes](SERVICE_FEATURES.md#several-processes-of-a-service) serve the same
database, of the same release or of the one that this one replaces. PostgreSQL
says which ones: every connection carries the name
`Mmorpg.GameService/<service contract version>/<process id>`, so a process that
stopped or crashed is gone from the list at once. DirectoryService does the same with its
own name in its own database. `ServicePeers` reads it and
refuses, before anything is applied or seeded:

- a running process of another service contract version, since each would refuse
  the workers of the other,
- any running process when a seeder that sets `ReplacesRunningCatalog` would
  change something, which are the item and quest catalogs: the running processes
  and the workers go on with the catalogs they started with,
- any running process when an `IRunningCatalogCheck` finds a live worker with
  other content than this build that no seeder mirrors, which is the ability
  catalog: every join to that worker would be refused,
- any running process when `DevelopmentSimulationBots:Enabled` is true, because
  the [development bots](ACTIVE_SIMULATION_BOTS.md) live in the memory of one.

The message names the processes and the reason. A new seeder sets
`ReplacesRunningCatalog` when a process or a worker reads at start what it
writes, and content that no seeder mirrors gets a check. A running `audit`
counts as a process, so a refused `migrate` is run again after it. The check protects against a mistake and not against a race: nobody may
start an old build while a new one migrates.

Two processes that start together take turns: one migrates and seeds, and the
other finds nothing to do. A process that only waits its turn uses the name
`Mmorpg.GameService.Startup` and is not taken for one that serves.

A process that runs while a newer release migrates the database finds out before
its next economy audit, and pauses the audit as a start on such a database does.

### Rolling Back A Release

The schema never rolls back: a migration has no down step, and
`schema_migrations` only grows. To go back to the code of an older release,
start the older build against the database that the newer release migrated. The
expand rule of [Compatible Migrations](#compatible-migrations) keeps every
migration compatible with the version before it, so an older build runs on a
newer schema, and a start without migrations goes on with a warning, only while
the seeded content and the data steps did not change: the mirrored item and
quest catalog revisions and the revisions of the [data steps](#data-steps) must
still be the ones that the older build computes. When the newer release changed
any of them, the older build's start refuses the database as newer than the
build, and `migrate` refuses it too, because mirroring the older catalogs over
the newer ones would undo that release. A release that has also contracted away
a column or table that the older build reads, or that changed how a client joins
or the realtime protocol, cannot be rolled back at all. The way back is then a
backup of the database from before the newer release migrated, restored together
with the older build, so a deploy takes that backup before it runs `migrate`.

### Compatible Migrations

During a deploy the version before a migration still runs against the migrated
database until the new version replaces it, so every migration works with the
code of the version before it. A change of the schema takes two phases:

- Expand: a migration adds only what the running code ignores: new tables, new
  nullable columns or columns with a default, and new indexes. The version that
  uses them ships with it.
- Contract: a later version removes what no running code reads any more, such
  as an old column, table, or constraint, once the version that read it runs
  nowhere.

An expand may also relax a constraint that the running code never relies on.
`202611171400_join_ticket_transport_key` added the nullable `transport_key` of
a join ticket and made `ticket_hash` nullable, because a ticket is found by its
id now and the hash is no longer written. The contract that drops
`ticket_hash`, its unique constraint, and its index is still open. A pending
ticket of the version before has no key and is refused; it lives 30 seconds.
`202611181200_simulation_session_generation` added `session_generation` to
`character_simulation_sessions` with the default 1, which the consume of a
reconnect's ticket raises by one, so the version before still inserts and
updates sessions without naming it, and a session that it rotates keeps its
number until the new version consumes the next ticket. The worker treats a
consume answer without the number as unordered.
`202612231200_worker_session_lease` moved the lease of a simulation session to
its worker's row. A session that the version before created holds no epoch and
is not live for the new version, which releases it at the next registration of
its worker or join of its account. The two versions speak different
[service contracts](SERVICE_FEATURES.md#worker-registration-and-assignment), so
workers are stopped for the update anyway. `expires_at` of a session is still
written, for the version before, and nothing reads it as a lease any more.

`202612260800_directory_moved_out` is a contract. It drops the directory's tables from
the game's database, the triggers `register_account_character`,
`use_up_tickets_with_login`, `use_up_ticket_of_ended_login` and
`give_simulation_session_a_play`, which wrote across both sides for releases that knew
one database, and the schema `moved_to_directory`. It fails while the accounts there have
not been [imported](#the-import-of-a-game). No release that has the accounts inside
GameService runs on the schema after it, so every process is stopped for it and the way
back is a backup, as [Moving An Existing
Game](DEPLOYMENT.md#moving-an-existing-game-to-two-services) describes. A GameService of
such a release that comes up anyway only warns about a database that is newer than its
build. It reports ready, and every request about an account fails.

`202612261000_shard_group_identity` adds the table that says [which group a database
belongs to](#the-group-of-a-database). A release from before it runs on the schema.

`202612271000_item_operation_results` lets a completed item operation lack its
`result_payload` and lets every operation lack its `request_payload`, which the new
version no longer writes and no version ever read. The version before runs on the
schema: it writes both columns, and it answers a repeated call with the results that
both versions store. Only a call that comes back after its result was cleared, more than a
day late, gets a wrong reason from it: that the operation is pending, or, when its session
has ended, that the session is not valid. It runs nothing twice. The contract that drops
`request_payload` is still open. The wider check of the table stays `not valid`, because the
narrower one before it held for every old row and PostgreSQL checks every new one.
`202612271001_item_operation_result_index` builds the index that the clearing of results reads.
After the update every result older than a day is due at once, so a database with days of
history clears them, together with the requests in the same rows, over many passes.
Until then each pass uses its whole budget, the lag of `item_operation_results` starts at the age of the
history, and `RetentionLagHigh` fires. The other tasks keep their turns.

`202612261020_unused_first_shard` removes the Shard `local-shard-1` that the legacy baseline
gives every new database, unless a worker has ever run it. The seeder adds it again where the
settings name it. Without this a second Shard Group would report a Shard of the first one.

`ExpandContractTests` checks the rule for the SQL of every migration after the
legacy baseline. It scans each migration for a dropped table or column, a renamed
table or column, a column that becomes `not null`, and a changed column type, and
fails for a migration that has one unless the migration is in its list of
contract migrations, each with the ids of the expand migrations that it completes
and the tables that another database took over, which must be there and gone from here.
Dropping or renaming a constraint, an index, or a trigger, and relaxing a column,
are the expand side and pass. Four migrations from before the rule, which
renamed or dropped in the release that stopped using the old name, stay in a
list of their own that no new migration joins. A second list holds the
contracts that are still owed, each with the table and column that it drops,
today `202611171400_join_ticket_transport_key` and
`202612271000_item_operation_results`, and the test checks
that every entry names a registered expand and a column that still exists, so
the contract that drops it removes the entry. The check reads the SQL only. A
new column that is `not null` without a default is found by review, and a
release that changes how a client joins or the realtime protocol, as that one
did, cannot mix versions for joins: a client joins only a worker of its
own protocol version, as [Versioning](REALTIME_PROTOCOL.md#versioning)
describes, which is not a schema matter.

A data move over a table that grows with players, such as a recompute or a
backfill of every character or item, is never one statement inside a schema
migration, which would hold its locks on every row it touches until it
commits. It is a recorded step that works in short batches and can run while
the game runs, like the carry recompute in [Data Steps](#data-steps). The first
move that needs more than that shape, such as resuming after its last batch,
builds it.

An index on a large live table is built with `create index concurrently`,
outside a transaction, as above. An index built inside a transaction blocks
every write to its table until it is built; the existing migrations do that at
today's table sizes.

### Data Steps

A data step is seed work over every character that depends on content or fills
a new table. A module
records its steps in a table of its own, Characters in `character_data_steps`
and Items in `item_data_steps`: one row per step with the content revision that
its last complete run used, written only after the run completed. A crash or a
refusal leaves the old revision, and the next seed runs the step again. A seed
with unchanged content reads only the row.

| Step | Module | Revision | What it does |
| --- | --- | --- | --- |
| `appearance_verification` | Characters | A hash of what `CharacterAppearanceCatalog.StorageError` reads: the body models, the kinds, every option that a body model offers per kind and slot, and a rule version that a change of the rule raises | Reads the looks in batches of 1,000 by character id and refuses to start, naming up to five characters, when the content no longer offers one. Every look is checked when it is stored, so only a content change can break one |
| `carry_state_recompute` | Items | The mirrored item catalog revision, because the catalog decides item weights and Bag capacities | Recomputes the carried weight and carry capacity of every active character in batches of 500 by character id. Each batch is a transaction that locks its item states first and writes only the states that changed |

A migration that changes what a step computes, such as one that moves items
between containers, deletes the step's row, so the next seed runs the step
again. The [first move](#moves) of a character bootstraps the item state in the
transaction that creates its row, so no character lacks one; migration
`202611141420_character_item_state_backfill` created it once for any character
from before the item foundation, which every start used to search for.

## Retention

Rows that record what happened, not what is, stay for a window after they ended
and are then deleted, so the database holds a bounded history at any
population. One retention host in Platform runs the tasks of every module, and
each module registers one `IRetentionTask` for each of its own tables, which
deletes only that module's rows (R1). A task has a name, the `task` label of
the [retention metrics](MONITORING.md#gameservice), and a class, `ItemHistory`,
`ItemResult` or `SessionHistory`, whose window the setting of that name under
`Retention` sets, as
[Configuration Defaults](SERVICE_FEATURES.md#configuration-defaults) lists.
`DeleteDueAsync` deletes up to a batch of the rows that ended longer ago than
the window, oldest first, in the transaction that the host gives it, and
returns how many it deleted and the age of the oldest of them that tells the
lag. The host's lag, the `game_service.retention.lag` metric, is that age less
the window, from the first batch of the pass with such a row, and 0 when the
task finished without one. Every row tells the lag except the operation of a
death: it becomes due only when its death event leaves with its closed corpse,
the corpse's lifetime and a window after it completed, and goes in the same
pass, so its age is no lag. The `closed_corpses` lag covers that wait. A task
whose pass failed before it measured a lag has none: the age of the oldest due
row is what the failed batch would have read, so it is unknown while the task
cannot run, and the host drops the task's lag series instead of keeping the
value of an earlier pass, which would show a stuck task as a healthy one. A lag
that a failed pass measured in its first batch is reported. The failure itself
is the counter `game_service.retention.failures`, as
[Monitoring](MONITORING.md#gameservice) describes.

`RetentionHostedService` runs a pass at start and then every
`Retention:IntervalSeconds`, one pass at a time: a pass that outlasts the
interval delays the next one. A pass runs every task once, in registration
order, then again every task whose batch was full, round after round, until no
task deleted a full batch or the pass used its budget, `Retention:PassBudgetPercent`
of the interval. A backlog therefore drains within a pass instead of one batch
per interval, and no task waits behind another's backlog. Each batch is a
transaction of its own with a one-second lock timeout and a statement timeout of
at most 30 seconds. The tasks send their commands with the command timeout of
the connection, 30 seconds unless the connection string sets another, and the
statement timeout stays at least five seconds below it, 25 seconds by default,
so the server ends a slow statement first and the batch fails as a PostgreSQL
error that the pass survives, not as a dropped connection. A batch that fails
is logged, as an error or, for a lock or statement timeout, as a warning, and
counted by its task and its reason, `lock_timeout`, `statement_timeout`, or
`error`, and its task waits for the next pass while the others go on. Every
process runs its own retention host with no leader, so several
passes may run at once, and the tasks stay out of each other's way with
`skip locked` below. The tasks of Accounts run in DirectoryService, and all others in
GameService.

Every task selects its rows with `skip locked` in the order of their
end, through an index in that order, so it locks only the rows it deletes or clears and
never waits for play; retention adds nothing to the [lock order](#lock-order).
What a task decides on never changes once a row is due, so one statement locks
and decides, except for closed corpses, which lock their corpses first and read
whether they are empty in the next statement.

| Task | Module | Class | Deletes | Ended at | Stays while |
| --- | --- | --- | --- | --- | --- |
| `closed_corpses` | Items | ItemHistory | Closed corpses with their death events, sections, snapshots, and closed section containers | `closed_at` | a section holds an item |
| `item_operations` | Items | ItemHistory | Completed item operations with their journal rows, by cascade | `completed_at` | it is pending, or a death event names it |
| `item_operation_results` | Items | ItemResult | Only the stored result of completed item operations; the row stays for `item_operations` | `completed_at` | |
| `item_destructions` | Items | ItemHistory | [End records](#item-ends) | `destroyed_at` | |
| `claimed_recovery_deliveries` | Items | ItemHistory | Claimed Recovery deliveries | `claimed_at` | it is unclaimed; Recovery expiry ends those |
| `live_mob_loot_grants` | Items | ItemHistory | Live Mob loot grants | `granted_at` | |
| `join_tickets` | Placement | SessionHistory | Consumed and expired join tickets | the consume, or the expiry | it is pending |
| `simulation_sessions` | Placement | SessionHistory | Released and expired simulation sessions | the release, or the lease's expiry | it is live, or a join ticket names it |
| `simulation_assignments` | Placement | SessionHistory | Released SimulationAssignments | `released_at` | it is active |
| `ended_logins` | Placement | SessionHistory | Logins that the directory said are over | when the group heard so | |
| `simulation_plays` | Placement | SessionHistory | The group's plays that ended or never began | its end, or its first order | the directory has not taken its report |
| `account_plays` | Accounts | SessionHistory | The directory's plays | `ended_at` | it is open |
| `character_moves` | Accounts | ItemHistory | The moves of characters | `ended_at` | it is open |
| `character_departures` | Characters | ItemHistory | The packages of characters that left the group | `settled_at`, when the directory confirmed that it arrived | it is not confirmed, it says no, because a move that was refused or cancelled never seals the character after all, or [the opening check](#the-opening-check) set it aside |
| `character_arrivals` | Characters | ItemHistory | What characters brought along when they moved to the group, and the moves that it refused | `arrived_at` | the group refused the move, so a repeated call can never bring the character after all |
| `account_sessions` | Accounts | SessionHistory | Account sessions | the token's stored end, also when the session was revoked earlier | a play names it |

The gold ledger, `character_currency_ledger`, is never trimmed. Neither are
`character_holds` and `set_aside_items`, which only [the opening
check](#the-opening-check) fills.

`TableLifecycleTests` keeps the history bounded by giving every table a class,
over the list of tables of `TableOwnershipTests` and over the tables of a
migrated database: reference data, which content, configuration, and the code
set; state of an account; state of a character; history that one of the tasks
above trims, whose name the class carries; or history kept on purpose, with its
reason. A table of character state may also
name the task that trims the part of it that history makes, such as the
containers of closed corpses, and a table may name a second task that clears a
large column of its rows before they leave, as `item_operations` does. The test fails for a table without a class, for a
class that names a task that no module registers, and for a registered task
that trims no classified table, so a new table cannot grow without a bound
unnoticed.

A row that another task's rows name waits for them. Inside a module the task
whose rows name the others runs first: closed corpses before item operations,
whose death event the corpse takes along, and join tickets before simulation
sessions, and the directory's plays before the account sessions, so both go in
one pass. The two sides keep their plays for the same window and never look at
each other's: a login that the directory deleted is only an id in the group. An account
session counts from the stored end of its token, `expires_at`, so a replaced
token answers `account_session_replaced` for its whole lifetime and the window
after it, and the session cache never holds an entry for a deleted row.
Activity moves that end only while the session is active, so it never moves a
session that is due, and an extension never revives a deleted row. A session
that a live simulation session holds past its stored end ends later, when that
simulation session is released, but it stays as long as the play of it, so it is
kept a window after its real end too.

A retried item operation id is answered from `item_operations` while its row
exists. For `Retention:ItemResult`, one day by default, the answer is the stored
result. After that the result is cleared, and the id answers
`item_operation_conflict` without running, because the row still says that the id is
used. Once retention deleted the row,
the same id runs again. Players' ids are
random. The deterministic ids of system operations are safe to run again or are
refused by durable state:

| Id | Why a run after its row went changes nothing |
| --- | --- |
| `player-death-operation` | It derives from a random death event id; the death advanced the character's revision, so a replay is refused, and the worker sends it only with the live simulation session of the death |
| `mob-corpse-create` | It derives from a random Mob death; while the corpse exists its row refuses a second creation, and only the worker runtime that holds the Shard's assignment sends it, which stops retrying once an attempt is answered for good, at its retry horizon, or when it stops |
| `mob-corpse-expiry`, a player corpse's expiry id | The corpse stores it; expiry runs only on open corpses, a closed corpse answers a replay without a change, and a trimmed one is not found |
| `recovery-expiry` | The expiry deleted its delivery, so a replay finds none |
| `mob-loot-grant:<n>`, the id of a live loot grant | It derives from a random Mob death; the worker sends it only while it holds the live corpse, two minutes at most, and with the live simulation session of the looter |
| `mob-corpse-general`, `-equipment`, `-bag`, `mob-loot-entry:<n>`, `mob-loot-item` | Container, loot entry, and item ids of a corpse that is created at most once, never operation ids |

`Retention:ItemHistory` must therefore outlast every retry of a worker
operation and every live corpse. A worker retries an uncertain operation, such
as a quest credit whose answer was lost, until it is answered, but no longer
than its retry horizon, `SimulationWorker:UncertainOperationRetryHorizonSeconds`,
600 seconds by default and an hour at most, which counts only the time
GameService answers, as
[GameService Outage](SERVICE_FEATURES.md#gameservice-outage) describes. The
item history window, 14 days by default, must stay far above that horizon, so
outside the Development environment every window, also that of the results, is at least one day;
either service refuses to start with a shorter one. The Development environment
accepts windows down to three minutes for a soak or a test, which still
outlasts a live corpse; with a window shorter than the horizon, a random
operation id that stays uncertain longer than the window could run twice. A
pass that runs out of its budget is followed by one that starts with
the task that was cut off, so a task that uses the whole budget cannot keep the
tasks behind it from running.

The migrations create every object in the `public` schema, and
`bootstrap_character_item_state` pins its `search_path` to `public`. Each
service therefore needs a database of its own rather than a
schema, which is why every PostgreSQL test gets its own database, as
[Backend Tests](../tests/README.md#databases-and-redis) describes.

## Economy Audit

The economy audit asks the whole database whether the economy holds together:
whether every item instance is in exactly one place, whether every slot,
stack, and definition is valid, whether every character's gold equals its
ledger, and what the retained history says about conservation. Each operation
is transactional and the schema has constraints, but only the audit looks
across all of them. It reads and reports; it repairs nothing. Its maturity is in
[Engineering Standard](PROJECT_OVERVIEW.md#engineering-standard).

Platform holds the runner, the report, the metrics, the hosted service, and the
`Audit:*` settings in `src/Server/GameService.Platform/Audit`; the module that
owns the tables owns each check, as an `IAuditCheck`. A run opens one
connection with one `REPEATABLE READ READ ONLY` transaction, so every check of
the run reads the same snapshot, an operation that commits meanwhile causes no
false alarm, and the run cannot write. Every statement runs under
`Audit:StatementTimeoutSeconds` and a one-second lock timeout, and every check
under a savepoint of its own: a check that fails, such as one that hits the
timeout, is reported as not run, and the next check still reads the same
snapshot. A check is one statement built by `AuditSql.Counted`, which counts
what the check looked at, counts the rows that break it, and returns up to
`Audit:ExampleLimit` of them as examples of ids, codes, and numbers, never a
name. A run ends `clean`, `violations` when any check found one, also when
another could not run, or `failed` when nothing was found but the run or a
check could not run.

Everything that audits runs `AuditRunner` with the checks that the modules
register as `IAuditCheck`, Characters' before Items':

- GameService's `AuditHostedService` runs it at start and then every
  `Audit:IntervalSeconds` while `Audit:Enabled` is on, which it is by default
  everywhere except in the Development environment. It logs and publishes the
  audit metrics, as [Monitoring](MONITORING.md#gameservice) describes. On a
  database that a newer release migrated it logs a warning instead of running,
  as [Running Migrations](#running-migrations) describes.
- The `audit` command runs it once, as
  [Audit The Economy](LOCAL_DEVELOPMENT.md#audit-the-economy) describes. It
  first plans like `migrate --plan` and refuses a database that `migrate` would
  still change, because the checks read the current schema and compare items
  with the catalog that the service runs with.
- The load tool runs it after every full-stack run, through
  `CharactersAudit.Checks` and `ItemsAudit.Checks`, as
  [Stack Stress Testing](STACK_STRESS_TESTING.md#quality-boundary) describes.
- The integration tests of items, corpses, deaths, vendors, gathering, and
  quests end their scenarios with the test kit's `EconomyAudit.AssertCleanAsync`.

### Audit Checks

| Check | Module | Holds when |
| --- | --- | --- |
| `currency_balance_matches_ledger` | Characters | Every character's balance equals the sum of the deltas in its ledger |
| `currency_ledger_running_balance` | Characters | Every ledger row's `balance_after` equals the sum of its character's deltas up to and including it, in the order the rows were written |
| `currency_ledger_reason` | Characters | Every ledger row has a known source kind and a source id that is not blank, and names an item operation exactly when its kind changes gold inside an item transaction: `vendor_purchase`, `vendor_sale`, `insurance`, `quest_reward`, `mob_kill` and `admin_grant` |
| `item_custody_missing` | Items | Every item instance is in a live place, as [Custody Places](#custody-places) defines |
| `item_custody_duplicated` | Items | No item instance is in two places: no container has two owners, and no Recovery delivery names an item that is not stored in it |
| `item_slot_invalid` | Items | Every item's container slot exists and lies within its container's capacity, a corpse equipment slot names its equipment slot, an equipped item's slot is active, and an equipped item or one in a corpse equipment slot fits that slot by its definition |
| `item_slot_shared` | Items | No two items share a container slot or a character's equipment slot. The unique constraints hold this; the check guards a migration that ever weakens them |
| `item_quantity_out_of_range` | Items | Every quantity is at least 1 and at most the definition's stack size and, in an equipment slot or a corpse equipment slot, the slot's maximum quantity |
| `item_definition_unknown` | Items | Every item's definition is active in the current mirrored catalog revision, which a start or `migrate` keeps equal to the catalog the service runs with |
| `item_destroyed_but_present` | Items | No item that an `item_destructions` row names still exists |
| `item_journal_removed_but_present` | Items | No item whose removal a committed operation's journal records still exists |
| `item_journal_quantity_changed` | Items | Every retained committed operation of an Items kind changed quantities only as its kind allows, as [Conservation](#conservation) describes |
| `item_operation_pending_too_long` | Items | No item operation has been pending for `Audit:PendingOperationSeconds` or longer |
| `currency_change_operation_committed` | Items | Every ledger row that names a retained item operation belongs to a committed operation whose actor is the character whose gold changed |

`ItemAuditTests` pins the ids of the Items checks, because the metrics, the
alert, and the load tool's report name them.

### Custody Places

The schema keeps an item's own row in exactly one container slot or one
equipment slot, so where an item is depends on who claims its container. A
claim is live when its container is active and of the kind the claim names:

| Claim | Live when |
| --- | --- |
| A character's item state names its permanent inventory, bank, or Recovery Storage | The container has that type and belongs to that character |
| A corpse section names its container | The corpse is open, and the container is a corpse inventory, corpse equipment, or corpse Bag container as the section's kind says; the Bag section may instead be the contents of the Bag that the same corpse holds in its equipment section |
| A Bag in a character's Bag slot claims its contents container | Always, while the container is active |

An equipped item is in a place when its character has an item state. An item in
Recovery Storage is in a place only through a link to an unclaimed delivery of
that container and character, because a claim takes the delivery as a whole.
`item_custody_missing` reports an item whose container no claim names
(`container_without_owner`), whose only claim is not live
(`container_not_live`, such as an item left in a closed corpse or in the
contents of an unequipped Bag), an equipped item without an item state, and a
Recovery item without its delivery. `item_custody_duplicated` reports an item
whose container two claims name and an item that a Recovery delivery names
while it lies elsewhere.

### Conservation

The journal records every item's state before and after each change, so a
retained committed operation shows how it changed the total of each definition:
the quantity after the last change of each item less the quantity before its
first, with a created item counting from 0 and a removed one ending at 0.
`ItemOperationQuantityEffects` gives every operation kind of Items its effect,
and `ItemAuditTests` requires every kind to have exactly one:

| Effect | Kinds | Holds when |
| --- | --- | --- |
| Moves | Relocations, container and Bag swaps, equips and unequips, splits and merges, adding and claiming Recovery deliveries, policy changes, and every corpse loot, deposit, move, Bag swap, and Loot all | Every definition keeps its total |
| Creates | `grant`, `create_persistent_mob_corpse`, `grant_mob_loot`, `grant_mob_loot_all` | No total falls |
| Removes | `destroy`, `consume_quantity`, `consume_equipped_ammunition`, `consume_carried_item`, `expire_corpse`, `expire_recovery_delivery`, and `process_player_death`, which spends the shots that were not committed yet | No total rises |

The quest, vendor, and gathering kinds belong to Quests and Economy, which the
Items module does not name, so the check leaves them out.

### What The Audit Cannot Answer

Retention trims item history after `Retention:ItemHistory`, as
[Retention](#retention) describes, so no check needs a row that retention
removes, and these questions stay open:

- Whether the total of a definition in the world equals everything ever created
  less everything ever destroyed. The operations, journal rows, and destruction
  records of older creations and removals are gone, and no running count
  exists, so conservation is checked only per retained operation.
- Where the quantity of an item that left longer ago than the window went, and
  whether an item that was destroyed or merged then existed at all.
- Whether a quest, vendor, or gathering operation changed quantities only as it
  should, and whether a committed vendor trade, insurance charge, or quest
  reward wrote its ledger row: the audit checks only the other direction, that
  every ledger row of a retained operation belongs to a committed one. A check
  in Quests or Economy could answer the first two within the window.
- Whether a ledger row's source event happened, once its operation is gone; the
  ledger itself is never trimmed, so the balance and every running balance are
  checked over all time.
- Anything about live Mob loot, which stays in a worker's memory until a grant
  commits it, and about a state that was wrong only between two runs and was
  repaired before the next.

The audit takes no lock beyond the share locks of its reads and keeps its
snapshot open for one run. Every check reads its tables once, through hash
joins or the existing indexes, and the conservation check groups the retained
journal once; no check reads a table once per row of another, so none needs an
index of its own, and the cost of a run grows with the item, ledger, and journal
rows.

## Configuration

Each module validates and owns the keys it reads, and services receive
immutable validated option records instead of reading `IConfiguration`:

| Keys | Owner |
| --- | --- |
| `ConnectionStrings:Postgres` in GameService and `ConnectionStrings:Directory` in DirectoryService, `Database:*`, `HealthChecks:TimeoutMilliseconds`, `RateLimiting:Public:*` | `PlatformOptions` |
| `Http:*`, and `AllowedHosts`, which ASP.NET Core applies and Platform only checks | `HttpServerOptions` of Platform, which `PlatformOptions` carries |
| `Retention:*` | `RetentionOptions` of Platform, which `PlatformOptions` carries |
| `Audit:*` | `AuditOptions` of Platform, which `PlatformOptions` carries; the host reads it with the default of its environment |
| `Auth:SessionIdleLifetimeDays`, `Auth:SessionMaximumLifetimeDays`, `Auth:PasswordHashing:*`, `RateLimiting:Authentication:*`, `Game:MaxCharactersPerAccount`, `RedisAcceleration:*` | `AccountsModuleOptions` |
| `ConnectionStrings:Redis`, `Redis:CommandTimeoutMilliseconds` | `RedisOptions` of Platform, which `AccountsModuleOptions` carries, because only Accounts uses Redis |
| `RateLimiting:AccountActions:*`, `RateLimiting:AccountReads:*` | `AccountRateLimits` of Accounts.Contracts, which each host reads and registers once |
| `Directory:*` | `DirectorySettings` of the GameService host |
| `ShardGroups:*`, `ServiceAuthentication:ShardGroups:*` | `ShardGroupSettings` of the DirectoryService host |
| `Import:GameDatabase` | `ImportSettings` of the DirectoryService host |
| `Characters:AppearancePath`, `Characters:ProgressionRulesPath` | `CharactersModuleOptions` |
| `Simulation:*`, `ServiceAuthentication:SimulationWorkers:*`, `SIMULATION_WORKER_SERVICE_SECRET`, `WorldData:WorldsPath`, `DevelopmentSimulationBots:*`, `ACTIVE_SIMULATION_BOTS_SECRET` | `PlacementModuleOptions` |
| `Quests:CatalogPath` | `QuestsModuleOptions` |
| `Items:*`, `StackStressFixtures:*`, `STACK_STRESS_FIXTURE_SECRET` | `ItemsModuleOptions` |
| `Content:*`, `RateLimiting:Content:*` | `ContentModuleOptions`, which also receives the item and quest catalog paths from the host |
| `Telemetry:*` | Each host, through `TelemetryOptions` of `Mmorpg.Server.Telemetry` |

GameService reads the keys of its own modules and none of Accounts, and DirectoryService
those of Accounts and none of the group. `DirectoryServiceConfiguration.Load` lists every
problem of its keys in one error.

The host loader `GameServiceConfiguration.Load` first validates the required
keys of every module together and throws one `GameService configuration is
invalid:` error that lists every problem. Next it checks the rules that differ
by environment, again in one error: the retention windows, and outside
Development the host names, the PostgreSQL password, the secret of the directory's
calls, and the worker secrets, as
[Hosts, Secrets, And Passwords Outside Development](SERVICE_FEATURES.md#hosts-secrets-and-passwords-outside-development)
describes. It then reads the self-contained
option sets in a fixed order, each with its own error message: the World
catalog, Development simulation bots, stack stress fixtures, NPC item
lifecycle, item operations, the item catalog source, the
quest catalog source, telemetry, the content options, and the Development item
packages. Worker credentials keep the
original key casing, so only an exact worker id matches, and the shared worker
secret applies only when no per-worker secret exists. Items reads the worker
heartbeat timeout through Placement's `SimulationWorkerLeasePolicy` and writes
it into the persisted durable Mob corpse command, so it is part of that
command's idempotency payload. The keys and their defaults are in
[Configuration Defaults](SERVICE_FEATURES.md#configuration-defaults).

## Cross-Module Statements

These are the SQL statements and contract calls that cross a module boundary,
and how each one crosses. Acc is Accounts, Chr is Characters, Plc is Placement,
Qst is Quests, and Itm is Items. R is read, W is write, and L is lock. Code comments refer to
the statement ids. Every row with Acc on one side and another module on the other
crosses the [directory seam](#the-directory-seam), so it is a call to the other service,
which answers in a transaction of its own.

| # | Statement | Foreign access | How it crosses |
| --- | --- | --- | --- |
| S1 | The group uses up the join tickets of a login that ended | Plc W, from Acc | `IGroupNotes.StoreAsync`, after the login, logout or revoke committed |
| S2 | The group marks the simulation session of that login with the time and the reason | Plc W, from Acc | the same call, after S1, in the same round trip |
| S3 | The group asks for the notes that it missed | Acc R, from Plc | `IDirectoryNotes.ReadAsync` in `DirectoryNoteInbox` |
| S4 | The group confirms the notes that it stored | Acc W, from Plc | `IDirectoryNotes.ConfirmAsync` in `DirectoryNoteInbox` |
| S5 | The first move of a character gives it its row, its look and what S6 and S47 add | Chr W, from Acc | `IGroupMoves.UnpackAsync` in `CharacterMoves` |
| S5b | The other steps of a move between groups | Chr R, L, W, from Acc | the other methods of `IGroupMoves` in `CharacterMoves` |
| S5c | A seal and an unpack take the rows of Items and Quests along | Itm W, Qst W | `ICharacterPackagePart`, implemented by each module |
| S5d | A seal checks that the character is not in play | Plc R | `ICharacterPresence`, implemented by Placement |
| S6 | The first move bootstraps item state | Itm W | `ICharacterLifecycleHandler`, implemented by Items |
| S7 | A join asks the group for a ticket and gives it the facts of the account, which the group stores in `simulation_accounts` | Plc W, from Acc | `IGroupPlays.JoinAsync` in `PlayService`, after the play committed; a ticket consume locks the stored copy |
| S8 | Join locks the owned active character | Chr L | `ICharacterLocks.AddLockOwnedActiveForUpdate` in `SimulationPlays`, in one batch with the copy of S7 |
| S9 | Ticket consume locks the character | Chr L | `ICharacterLocks.LockForUpdateAsync` |
| S10 | Ticket consume reads the character name | Chr R | `CharactersSql` fragment |
| S11 | Ticket consume locks carry state | Itm L | `ISimulationCharacterStateProvider.LockForSessionStartAsync` |
| S12 | The session comparison reads the carry states of the live sessions | Itm R | `ISimulationCharacterStateProvider.GetManyAsync` in `SimulationSessionComparisonService` |
| S13 | The session comparison reports the logins that play, which moves their ends, and gets the ended ones with their reasons and the facts of every account | Acc R, L, W, from Plc | `IAccountDirectory.ReportPlayingLoginsAsync` |
| S14 | Session release reads carry state | Itm R | `ISimulationCharacterStateProvider.GetAsync` |
| S15 | World rebind counts open corpses | Itm R | `IShardWorldLocalStateProbe` |
| S17 | Carry recompute batch filters active characters | Chr R | `CharactersSql.ActiveCharacters` |
| S19 | `bootstrap_character_item_state` reads `characters` | Chr R | R4, frozen |
| S20 | Corpse restoration checks the worker lease | Plc R | `ISimulationWorkerAuthority.GetShardLeaseAsync` |
| S21 | Corpse view checks session, worker, and assignment | Plc R | `ISimulationSessionAuthority.GetReadAuthorityAsync` |
| S22 | Live item authority locks the character | Chr L | `ICharacterLocks.AddLockActiveForItemMutation` in `ItemSimulationAuthority`, in the batch of the transaction's timeouts |
| S23 | Live item authority locks the simulation session | Plc L | `ISimulationSessionAuthority.AddLockForItemMutation` in `ItemSimulationAuthority` |
| S24 | Live item authority reads the worker runtime | Plc R | `ISimulationWorkerAuthority.AddGetRuntime` in `ItemSimulationAuthority`, in one batch with S25 |
| S25 | Live item authority shares the assignment | Plc L | `ISimulationWorkerAuthority.AddLockAssignmentForShare` in `ItemSimulationAuthority` |
| S26 | Item mutations lock characters with their item state | Chr L | `ICharacterLocks`, then the item state lock, in `CharacterItemStateLocks` |
| S27 | Offline item mutations check for an active session | Plc R | `ISimulationPresence.FindActiveCharacterAsync` in `CharacterItemStateLocks` |
| S28 | Death and corpse loot lock one character with its item state | Chr L | as S26, in `CharacterItemStateLocks` |
| S29 | Mob corpse creation locks the owner, then the worker lease and assignment | Chr L, Plc L | `ICharacterLocks.LockForReferenceAsync` in `MobCorpseCommandHandler`, then `ISimulationWorkerAuthority.LockLeaseAsync` and `LockAssignmentAsync` in `ItemSimulationAuthority` |
| S30 | Insurance charges character currency | Chr L, W | `ICharacterWallet.DebitAsync` with an `insurance` ledger row in `ItemPolicyCommandHandler` |
| S32 | Operation claims reference the actor character | Chr R | `CharactersSql.ExistingIdOrNull` in `ItemOperationLedger`; the actor account is only an id |
| S33 | Death reads the character name and Shard | Chr R, Plc R | `CharactersSql.ActiveCharacters` and `PlacementSql.ShardExists` in `PlayerDeathCommandHandler` |
| S35 | Recovery expiry scan skips deleted characters | Chr R | `CharactersSql.ActiveCharacters` |
| S36 | Inventory reads check character ownership | Chr R | `CharactersSql.ActiveCharacters` |
| S37 | Development item tool lists characters | Chr R, Acc R, Plc R | `CharactersSql.ActiveCharacters`, `PlacementSql.HasActiveSimulationSession`, then `IAccountDirectory.ReadUsernamesAsync` |
| S38 | Development item tool loads a target | Chr R, Plc R | `CharactersSql.ActiveCharacters`, `PlacementSql.HasActiveSimulationSession` |
| S39 | The Development item tool loads and validates a target | Chr R, Plc R | `CharactersSql.ActiveCharacters`, `PlacementSql.HasActiveSimulationSession` |
| S40 | Baseline migrations #1 and #6 | mixed DDL | R4, frozen |
| S41 | Equipment checks the level requirement against the character level | Chr R | `CharactersSql.LevelOf` in `ItemSlotPlacement` |
| S42 | The Development item tool sets a character's level | Chr L, W | `ICharacterProgression.SetLevelAsync` in `DevelopmentItemToolService` |
| S43 | Join and reconnect compare the worker's item catalog revision with the mirrored one | Itm R | `IItemCatalogRevisionProvider.GetCurrentRevisionAsync` in `SimulationPlays` |
| S44 | Ticket consume, session comparison, and session release read the equipment with the carry state | Itm R | the same `ISimulationCharacterStateProvider` statement as S11, S12, and S14 |
| S45 | A vendor purchase debits character currency | Chr L, W | `ICharacterWallet.DebitAsync` in Economy's `VendorCommandHandler` |
| S46 | A vendor sale credits character currency | Chr L, W | `ICharacterWallet.CreditAsync` in Economy's `VendorCommandHandler` |
| S47 | The first move credits the starting balance | Chr L, W | `ICharacterWallet.CreditAsync` in `CharacterItemStateLifecycleHandler` |
| S48 | The item-state snapshot reads the balance | Chr R | `CharactersSql.CurrencyOf` in `ItemQueryService` |
| S49 | The Development item tool grants currency | Chr L, W | `ICharacterWallet.CreditAsync` in `DevelopmentItemToolService` |
| S50 | The Development item tool lists each character's balance | Chr R | `CharactersSql.CurrencyOf` in `DevelopmentItemToolService` |
| S51 | A committed item transaction reports each touched character's balance | Chr R | `CharactersSql.CurrencyOf` in `ItemTransactionFinalizer` |
| S52 | Ticket consume reads the character's look | Chr R | `ICharacterAppearances.ReadAsync` in `ShardService` |
| S53 | The worker appearance route lowers or raises the headwear, or stores a development look | Chr L, W | `ICharacterAppearances.SetHeadwearLoweredAsync` and `SetDevelopmentLookAsync` in `SimulationAppearanceService` |
| S54 | Durable corpse responses read the looks of their source characters, deleted ones too | Chr R | `ICharacterAppearances.ReadManyAsync` in `CorpseService` |
| S55 | The quest log read checks character ownership | Chr R | `CharactersSql.ActiveCharacters` in `QuestLogQueryService` |
| S56 | Quest commands, also the Admin menu's quest tools, run in the item transaction kernel: they change items, read the character level, and report the acting character's state | Itm R, W; Chr R | `QuestCommandSource` registers them through `IItemCommandSource`; `SimulationQuestMutationService` runs them through `IItemTransactions` and reads the state through `SimulationCharacterStates`; `QuestCommandHandler`, `QuestItemCommandHandler`, and `QuestLineage` use `ItemTransactionContext` and the item primitives; the level through `ItemSlotPlacement.LoadCharacterLevelAsync`, the `CharactersSql.LevelOf` statement of S41 |
| S57 | A quest command's result reports the quests it changed | Itm W | `ItemChangeJournal.SetSection` through `QuestLogSection` in `QuestLogChanges`; the kernel stores the section with the result |
| S58 | A gathering yield counts for the gather objectives of current steps | Qst R, W | Quests' `IQuestGatherCredit` in Economy's `GatherResourceCommandHandler`, implemented by `QuestGatherCredit` |
| S59 | A quest turn-in credits its Gold reward | Chr L, W | `ICharacterWallet.CreditAsync` with a `quest_reward` ledger row in `QuestCommandHandler` |
| S60 | Join and reconnect compare the worker's quest catalog revision with the mirrored one | Qst R | `IQuestCatalogRevisionProvider.GetCurrentRevisionAsync` in `SimulationPlays` |
| S61 | The worker quest log read checks session, worker, and assignment | Plc R | `ISimulationSessionAuthority.GetReadAuthorityAsync` in `SimulationQuestLogService` |
| S62 | A corpse's quest drop asks what its quest asks for | Qst R | `IQuestDropDemand` in `CorpseQuestDrops`, implemented by Quests' `QuestDropDemand` with `IQuestDefinitions` and `ICharacterQuestLog.ReadAsync` |
| S63 | The worker quest drop read checks session, worker, and assignment, and reads what the quests still need and what the owner already has | Plc R, Itm R | `ISimulationSessionAuthority.GetReadAuthorityAsync`, then `QuestDropDemand` and Items' `LineageNeedPlan`, in `SimulationQuestDropService` |
| S64 | Content's startup check compares the served catalogs with the mirrored revisions | Itm R, Qst R | `IItemCatalogRevisionProvider` and `IQuestCatalogRevisionProvider` in one read transaction in `ContentRevisionCheck` |
| S65 | Items' seeder has the quest catalog's item references checked before it mirrors the item catalog | Qst R | `IItemCatalogReferences` in `ItemsDatabaseSeeder`, implemented by Quests' `QuestItemCatalogReferences` on the loaded quest catalog |
| S66 | Vendor trades and gathering yields run in the item transaction kernel: they change items, read vendor profiles and tool kinds of the mirrored catalog, and report the acting character's state | Itm R, W | `EconomyCommandSource` registers them through `IItemCommandSource`; Items' worker item route hands their kinds to Economy's `ISimulationItemOperationHandler` implementations, which run them through `SimulationItemOperation.RunAsync`; `VendorCommandHandler` and `GatherResourceCommandHandler` use `ItemTransactionContext` and the item primitives |
| S67 | Ticket consume reads the character's saved place and vitals | Chr R | `ICharacterSimulationStates.ReadAsync` in `ShardService` |
| S68 | A session release with a final state locks the character and saves the state in the release's transaction | Chr L, W | `ICharacterSimulationStates.LockForSaveAsync` and `SaveManyAsync` in `SimulationSessionService` |
| S69 | A checkpoint locks the free characters of the worker runtime's active sessions and saves their states in one statement, and waits for the held ones one at a time | Chr L, W | `ICharacterSimulationStates.LockAvailableForSaveAsync`, `LockForSaveAsync`, and `SaveManyAsync` in `SimulationSessionService` |
| S70 | The directory asks the group to end the plays that are in the way of a join or never began, and to end the connection of one that was left behind | Plc W, from Acc | `IGroupPlays.SettleAsync` and `DisconnectAsync` in `AccountPlays` |
| S72 | The group reports the plays that began and ended, and the directory notes for SocialService that the places of accounts changed | Acc W, from Plc | `IDirectoryPlays.ReportAsync` in `SimulationPlayReporter` |
| S73 | The economy audit reads the gold ledger rows that name an item operation, to check that each belongs to a committed operation of the same character | Chr R | `CharactersSql.CurrencyLedgerItemOperations` in Items' `ItemHistoryAuditChecks` |
| S74 | A Mob kill credit grants the kill's experience | Chr L, W | `ICharacterProgression.GrantKillExperienceAsync` in `QuestCommandHandler` |
| S75 | A quest turn-in grants its experience reward | Chr L, W | `ICharacterProgression.GrantExperienceAsync` in `QuestCommandHandler` |
| S76 | The Admin menu's progression tools read and set a character's level or grant experience | Chr R, L, W | `ICharacterProgression.ReadAsync`, `SetLevelAsync`, and `GrantExperienceAsync` in `QuestCommandHandler.Admin.cs`; the route checks a level against `MaximumLevel` |
| S77 | Ticket consume reads the character's progression | Chr R | `ICharacterProgression.ReadAsync` in `ShardService` |
| S78 | The Admin menu's currency tool credits gold | Chr L, W | `ICharacterWallet.CreditAsync` with an `admin_grant` ledger row in `QuestCommandHandler.Admin.cs` |
| S79 | Ticket consume reads the character's stored ability bar | Chr R | `ICharacterAbilityBars.ReadAsync` in `ShardService` |
| S80 | The worker ability bar route stores a whole bar | Chr L, W | `ICharacterLocks.LockActiveForItemMutationAsync`, then `ICharacterAbilityBars.SaveAsync` in `SimulationAbilityBarService`, through the shared `SimulationCharacterBarChange` |
| S81 | Ticket consume reads the character's stored action bar | Chr R | `ICharacterActionBars.ReadAsync` in `ShardService` |
| S82 | The worker action bar route stores a whole bar | Chr L, W | `ICharacterLocks.LockActiveForItemMutationAsync`, then `ICharacterActionBars.SaveAsync` in `SimulationActionBarService`, through the shared `SimulationCharacterBarChange` |
| S83 | The SocialService changes route names the Shards whose worker answers | Acc R | `ShardGroupReports` in `SocialEndpoints`, from what the groups reported |
| S84 | Items' seeder refuses an item that requires a level above the highest character level | Chr R | `ICharacterProgression.MaximumLevel` in `ItemsDatabaseSeeder`, before the database is read |
| S85 | Quests' seeder refuses a quest whose minimum level is above the highest character level | Chr R | `ICharacterProgression.MaximumLevel` in `QuestCatalogSeeder`, before the database is read |
| S86 | A chat mute or a block filter renews the group's copy of the account and notes it for the worker | Plc W, from Acc | `IGroupNotes.StoreAsync`, after the change committed |
| S87 | A ticket consume, the change feed, and the session comparison fetch the copies that are missing | Acc R, from Plc | `IAccountDirectory.ReadFactsAsync` through `SimulationAccounts.EnsureAsync` |
| S88 | Character select reads the look, level, Gold, and worn items of an account's characters | Chr R, from Acc | `IGroupCharacters.ReadPreviewsAsync` in `CharacterService` |
| S89 | Character create checks the requested look, and asks what a new character starts with | Itm R, from Acc | `IGroupCharacters.PrepareAsync` in `CharacterService`, `ICharacterLifecycleHandler.ReadStartingCurrencyAsync` |
| S94 | The end of a play reports the preview of its character | Acc W, from Plc | `IAccountDirectory.ReportPreviewsAsync` in `SimulationPlayReporter` |
| S95 | A client's request to the group asks whose login its token is | Acc R, W, from Plc | `IAccountLogins.CheckAsync` in `GroupLogins` |
| S96 | The group reports its Shards and its session lease | Acc W, from Plc | `IDirectoryShards.ReportAsync` in `ShardReporter` |
| S97 | Character creation shows the looks that a group offers | Chr, no tables, from Acc | `IGroupCharacters.ReadAppearancesAsync` in `CharacterService` |
| S98 | An operator order runs in the item transaction kernel: it changes items and reports the character's new state | Itm R, W | `OperatorCommandSource` registers it through `IItemCommandSource`; `CarriedAcquisition` grants the items |
| S99 | An operator order changes the gold, the experience, or the level | Chr L, W | `ICharacterWallet` with an `admin_grant` ledger row whose source is `operator`, and `ICharacterProgression`, in `OperatorOrderCommandHandler` |
| S100 | An order that the system carries out checks that the character is not in the World | Plc R | `ISimulationPresence.FindActiveCharacterAsync` in `OperatorOrderCommandHandler`, after the character's lock |
| S101 | The heartbeat names the open orders of the characters that the worker simulates | Plc R, from Opr | `PlacementSql.SessionsOfWorker` in `OperatorOrders`, called through `ISimulationCharacterOrders` |
| S102 | The sweep of open orders leaves out the characters in the World | Plc R | `PlacementSql.HasActiveSimulationSession` in `OperatorOrders` |
| S103 | A new order needs an active character | Chr R | `CharactersSql.ActiveCharacters` in `OperatorOrders` |
| S104 | An operator reads a character with its gold history, items, and quests in one snapshot | Chr R, Plc R, Itm R, Qst R | `CharactersSql` and `PlacementSql` fragments, `ICharacterProgression.ReadAsync`, `IItemOverview`, and `ICharacterQuestLog.ReadAsync` in `OperatorCharacters` |

Notes on specific statements:

- The wallet's `FOR NO KEY UPDATE` lock in S30, S45, S46, S59, and S78, and the
  progression's in S74 to S76, falls on a character row that the item
  transaction already locked through `ICharacterLocks`, so it adds no lock and
  keeps the lock order.
- S12 and S14 read the carry state through `ISimulationCharacterStateProvider`
  on the same connection right after they read or released the session, so the
  worker may see an item revision that committed in between, which is newer,
  never older. A missing item state still refuses the session, in S12 its own
  entry of the answer and in S14 with `401`, and what the call wrote stays. S12
  reads the carry states of every live session in one statement.
- S15 counts open durable corpses in a second statement in the same transaction
  as Placement's own blocker count. The transaction holds the Shard row
  `FOR UPDATE`, which blocks the foreign key lock that a new corpse needs, so
  the count stays exact.

`TableOwnershipTests` scans the GameService sources for `from`, `join`, `into`,
and `update` on owned tables and fails on any foreign table outside the frozen
migrations.

## Guard Tests

The guard tests live in `tests/Server/Mmorpg.GameService.Tests/Architecture`,
except `GameServiceTelemetryTests` in the root of that project and
`ItemTransactionKernelBoundaryTests` and `ItemAreaBoundaryTests`, which live
with the kernel tests in
`tests/Server/Mmorpg.GameService.Items.Tests/ItemTransactions`. The kernel
boundary test checks the item command handlers of every module.

| Test | What it protects |
| --- | --- |
| `MigrationHistoryTests` | Migration ids, order, SQL hashes, which migrations run outside a transaction with their index, the merge rules, the ids recorded by a fresh database, that every registered migration is in the frozen history, and that the three lists of that history agree |
| `ExpandContractTests` | The expand and contract rule of [Compatible Migrations](#compatible-migrations): a drop, rename, `not null`, or type change belongs to a listed contract or to a migration from before the rule, and the owed contracts are well formed |
| `TableLifecycleTests` | That every table has a class, from reference data to history trimmed by a registered retention task, as [Retention](#retention) describes |
| `MeterInstrumentNamesTests` | The `Mmorpg.GameService.Accounts`, `Mmorpg.GameService.Characters`, `Mmorpg.GameService.Redis`, `Mmorpg.GameService.Items`, `Mmorpg.GameService.Placement`, and `Mmorpg.GameService.Retention` meters and every `game_service.*` instrument that the dashboards and alerts read |
| `TableOwnershipTests` | Rules R1 to R4 for SQL in source files |
| `DirectorySeamTests` | Rule R6: every module and every table is on one side; no source file names a table of the other side, and no contract, no file of Platform, and no file of a host names any table, except the import of a game and the frozen migrations; no foreign key, trigger or view crosses in a migrated database; no project reaches the other side; no interface of Platform is implemented on one side and asked for on the other; no contract method takes a transaction; a group serves no route of the directory; and every route with a login uses the check of its own side |
| `ForeignKeyIndexTests` | In a migrated database, every foreign key has an index that leads with its columns or a reason in the allow-list, no allow-listed key is stale, and the log columns and the ids of accounts and logins in [Foreign Keys](#foreign-keys) have no foreign key |
| `NamespaceBoundaryTests` | A module references other modules only through lower modules' `Contracts` namespaces and Platform, and the DirectoryService host names no module of the group |
| `RouteTableSnapshotTests` | Every route with its methods, authorization policy, rate-limit policy, and no-store metadata. ASP.NET Core matches routes by template precedence and HTTP method, never by registration order, so the snapshot is the routing contract |
| `ModuleDependencyGraphTests` | The compiled references between the GameService assemblies and the host assembly name |
| `ModulePublicSurfaceTests` | Each module's exported types and Platform's internal middleware |
| `ModuleCompositionTests` | Exactly one implementation of every single-implementation SPI and contract, from the module that implements it, including Items' `IQuestDropDemand` and `IItemCatalogReferences` and Quests' `IQuestGatherCredit`, all from Quests, that every contract of the directory is one and the same `DirectoryClient`, and startup failure for a missing or duplicate SPI |
| `GameServiceTelemetryTests` | Every class that owns a `Meter` publishes `MeterName` and is declared by its module's `MeterNames`, or by `PlatformMeters` for Platform, and the dashboards and alert rules reference only published `game_service_*` metrics |
| `ItemTransactionKernelBoundaryTests` | The item transaction kernel boundary described in [Items Transaction Kernel](#items-transaction-kernel), with the handler rules for the item command handlers of every module |
| `ItemAreaBoundaryTests` | The corpse area and kernel rules of [Areas](#areas), from the corpse area's file list |

The item transaction kernel also has golden tests:
`ItemTransactionTraceGoldenTests` compares, byte for byte, the statements and
transaction boundaries that Npgsql logs for one command or kernel path, which of
them share a round trip with the number of round trips, the result, the stored
operation, and its audit journal, and
`QuestTransactionTraceGoldenTests` in `Mmorpg.GameService.Quests.Tests` and
`EconomyTransactionTraceGoldenTests` in `Mmorpg.GameService.Economy.Tests` do
the same for the quest commands they cover and for the vendor and gathering
commands. Any change to item
transaction SQL, its order, or its journal therefore shows up as a reviewed
golden diff, as [Golden Files](../tests/README.md#golden-files) describes. The
same three test classes check the plans of those statements, as
[Prepared Statements](#prepared-statements) describes.

`Mmorpg.DirectoryService.Tests` guards the second host. `DirectorySchemaTests` compares
every column, constraint, index and sequence of the directory's tables with what
GameService's history makes, and pins the directory's own migrations. `DirectoryRoutesTests`
pins its routes and the assemblies that it is made of.
