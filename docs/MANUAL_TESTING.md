# Manual Testing

How to check features by hand in the running game. Every check lists its steps
and ends with the expected result. What each feature does is described in
[Game Features](GAME_FEATURES.md). The automated tests run through
`tools/Test-Changes.ps1` and CI, as
[Checks For A Change](LOCAL_DEVELOPMENT.md#checks-for-a-change) describes.

**Find a check**

| What changed | Start with |
| --- | --- |
| Local services or login | [Shared setup](#shared-setup), [account flow](#account-character-and-shard-flow), [lost connection](#a-lost-connection), [shutdown](#stop-everything) |
| Movement or the World | [Movement and camera](#movement-and-camera), [World menu](#world-menu), [actors](#world-actors-and-npc-services), [World Builder](#world-builder) |
| Items or rewards | [Test items](#development-tools-for-testing), [inventory](#inventory-and-equipment), [vendor](#vendor), [gathering](#gathering), [quests](#quests), [loot](#corpses-and-loot) |
| Multiplayer | [Second client](#add-a-second-client), [parties](#parties), [chat](#shard-chat), [friends](#social-window), [messages](#private-messages), [invitations](#shard-invitations) |
| Combat | [Target](#the-target), [gear](#gear-stats-in-a-fight), [abilities](#abilities), [potions](#drinking-a-potion), [experience](#experience-for-kills-and-quests) |
| Art or content updates | [Character looks](#character-looks-and-garments), [art](#art-in-the-game), [content at startup](#the-client-resolves-its-content-at-start), [assets](#download-an-asset-release), [ability updates](#update-abilities-with-the-client-open) |
| Network or performance | [Transport](#sealed-realtime-transport), [bad network](#play-on-a-bad-network), [crowds](#client-under-a-crowd), [load](#load-tooling) |
| Backend or tooling | [A service that does not answer](#a-service-that-does-not-answer), [opening check](#the-opening-check), [API smoke test](#backend-api-smoke-test), [join versions](#versions-of-a-join), [database](#database-checks), [production-like stack](#production-like-stack), [test runner](#check-the-test-runner) |

## When To Use It

- After a change that a player can see or that changes a flow, run the sections
  of the features it touches before opening the pull request.
- Before a playtest or after a large merge, run the [shared setup](#shared-setup),
  the [account flow](#account-character-and-shard-flow), and the sections of the
  features in focus.
- When a feature gains something a player can try, add or change its checks
  here in the same change, written once, in the section of its feature.

Manual checks confirm what only a person can judge, such as how a model, an
animation, or a flow looks and feels, and that the parts work together on the
real stack. They never replace the automated tests.

## Release Impact

From a clean checkout run `./tools/Show-ReleaseImpact.ps1`. Expect one
row per local service instance, including StressArena, and the published
client. Compare with `./tools/LocalStack.ps1 Status`. A stopped service
or an unverified build needs review. Use `-Stack Deploy` for the
production-like stack. Building a new image while leaving an older
container running should still show the older version.

Preview with `./tools/Build-Client.ps1 -Environment local -Publish -Plan`.
The published client should stay unchanged, or show `unpublished` before
the first publication. To test publication in a disposable checkout, close
its Unity Editor, remove `-Plan` from the command and wait for the build
and start check. Run `./tools/Show-ReleaseImpact.ps1 -Json` and compare
the client version with `artifacts/published/local/current.json`. Expect
the same commit. A regular build must leave that manifest untouched.

From a clean checkout, run the following without opening Unity.

```powershell
./tools/Show-ReleaseImpact.ps1 -Base HEAD
./tools/Show-ReleaseImpact.ps1 -Base HEAD^1 -Json
./tools/Show-ReleaseImpact.ps1 -Base 472d3641^1 -Head 472d3641
./tools/ci/Test-ReleaseImpact.ps1
```

Expect `NO GAME UPDATE` for identical commits. Compare the JSON paths
with `git diff --name-only --no-renames HEAD^1 HEAD`. In a checkout with
history, the third command compares a social performance fix with its
parent. Expect `SERVER ONLY - SocialService`, no GameService or
SimulationWorker update and the local social maintenance commands. Leave
the services running while checking the report. The fixture checks
should pass, including the case where a later server change follows an
unpublished client change. On a pull request check the CI run summary
for [release impact](DEPLOYMENT.md#release-impact) against the base.

## Play Mode Checkpoints

1. Use a local development stack and a stopped Play Mode. With the pinned
   Editor and CLI installed, run the following from the repository root.
   The command can open its own Editor and start the local services.
   To verify package resolution, start with the Editor closed and run
   `./tools/art/Capture-GameViews.ps1 -Scenario World`. Expect it to open
   Unity, enter the World, save `World-screen.png` and close its Editor
   without a package dialog or a manual click.

   ```powershell
   ./tools/art/Capture-GameViews.ps1 -Scenario Login,World,Inventory,Equipment,Abilities,Quests,Characters -Resolution 1280x720,1024x768
   ```

2. Inspect the new folder in `artifacts/play-mode`. Expect seven screen
   captures, fourteen additional camera renders with UI at the requested
   sizes and a successful `capture.json`. Check the HUD, window text and
   layout, character preview and final selection screen. Camera renders
   supplement the real Game view and do not resize the Editor. Review any
   warnings in the Console. An error during the scenario fails the run.
3. For an ability and a change of World, run
   `./tools/art/Capture-GameViews.ps1 -Scenario World,Cast,SwitchWorld,Characters -AbilityId ability.mend`.
   Expect the worker to confirm the cast and the character to enter the
   stress arena after leaving the first World. If using a running stack,
   start both shards with `./tools/LocalStack.ps1` first.
4. The local `scenario_views` account persists. Its first run creates a
   character. For `Equip`, provide `-ItemId` and `-SlotId` for an item
   in that character's permanent inventory. Expect the confirmed slot in
   Equipment. For `Attack`, have a visible Mob in range. Expect an accepted
   attack intent on the nearest visible Mob. These optional actions affect
   that character. Missing prerequisites fail the run.
5. To inspect one idle World in Unity 6.7, close this project's Editor
   and run `./tools/art/Capture-GameViews.ps1 -Scenario World -ProfileWorld`.
   Recording replaces the Profiler history, so the script opens its own
   Editor and closes it afterwards. Check the usual picture and report,
   plus `World.data` and `World-profile.json` in the same folder. Load the
   data in Window > Analysis > Profiler and select CPU Usage > New Timeline
   (Experimental) to follow schedules, dependencies, workers and waits.
   The JSON lists the top markers containing `Job` on the main thread
   and across all threads. The name filter can miss jobs. Check that
   `graph.metrics.executionName` is `LocalPlayerCamera` and `graph.passes`
   contains the render passes for that camera.
   The graph comes from a separate frame after recording.
   Keep the files local. Editor samples include Editor overhead and do
   not measure a release crowd.

Use each checkpoint once. Login comes first when present and Characters
last. The script restores the start scene and stops the services and Editor
it started. Check player-facing changes in person as well.

## Shared Setup

Every section starts from here unless it says otherwise.
[Local Development](LOCAL_DEVELOPMENT.md#backend-services) describes the
services and what they log. Joining needs no scene, prefab or Inspector
edits. Authoring and build checks give their own setup steps.

### Start The Stack

With Docker Desktop running, use PowerShell in the repository root.

```powershell
./tools/LocalStack.ps1
./tools/LocalStack.ps1 Status
```

Expect DirectoryService, GameService, both workers and SocialService to report
ready. Run the start command again and check that all five process ids stay
the same. See [Social Window](#social-window) for the maintenance check.

For tests that need a service terminal, Ctrl+C or custom launch arguments,
stop the managed processes with `./tools/LocalStack.ps1 Stop` first. Use the
[manual launch commands](LOCAL_DEVELOPMENT.md#backend-services) in separate
terminals. Start only the processes the check needs. Close those processes
before returning to the managed stack.

For a matching-build test, rebuild affected players and restart changed
services. [Content update tests](#update-abilities-with-the-client-open)
deliberately keep the client open.

### Join With The Unity Client

1. Open `src/Client` with the [pinned Unity Editor](LOCAL_DEVELOPMENT.md#requirements) and wait for the import to finish.
2. Open `Assets/Scenes/LoginMenu.unity` and enter Play Mode.
3. Open the `Create Account` tab, enter a unique `Email` and `Username`, and
   click `Create Account`; or log in with an existing account on the `Log In`
   tab.
4. In CharacterSelect, enter a name, click `Create Character`, choose the
   character and `Local Shard 1`, and click `Enter World`.

Expect the loading screen to name Local Shard 1 and cover the selection
buttons through the first World view. Fast checks may finish within a frame.
Pressing Enter again must not start another join. A new character stands
on the town spawn pad, 18 m south of Mira the Quartermaster.
[Development Worlds](DEVELOPMENT_WORLDS.md#development-world-2-test-world) maps
the zones that the checks below visit.

Many checks need items first. Give them while the character is offline, as
[Development Tools For Testing](#development-tools-for-testing) describes, then
join.

### Add A Second Client

Checks with two players run the Unity Editor as one client and a Windows player
as the other:

1. Close the Unity Editor of the checkout, build the development player of the
   `local` environment, and open the Editor again:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/Build-Client.ps1 -Environment local -Development -StartCheck
   ```

2. Run `src\Client\Builds\local-development\MMORPG.exe` next to the Editor and
   log in with another account.

Expected result: the script ends with `Start check passed` and `Built
local-development`, its build summary names the realtime protocol version and
the simulation revision of the code, the player reaches LoginMenu with
`Environment local · Development build <commit>` and the same two versions in
its footer, and it joins the same shard as the Editor client. Rebuild it after every change to the client, the protocol, or
the shared simulation. [Build The Client](LOCAL_DEVELOPMENT.md#build-the-client)
describes the script.

### Stop Everything

1. Exit Play Mode and close every standalone player.
2. Stop any bots with Ctrl+C. For managed services, run
   `./tools/LocalStack.ps1 Stop` followed by `./tools/LocalStack.ps1 Status`.
   For a manual launch, follow [Stop The Services](LOCAL_DEVELOPMENT.md#stop-the-services).
3. When no other work needs the containers, run `docker compose stop`
   followed by `docker compose ps`.

Expect DirectoryService, GameService, both workers and SocialService to be offline. After
stopping the containers the Compose list should have no running services.

## Development Tools For Testing

These tools work only in the Development environment, which `dotnet run` uses.

### Inventory Item Grants Window

`MMORPG > Tools > Inventory Item Grants` in the Unity Editor gives an offline
character items, test packages, Gold, and a durable corpse. It never writes to
PostgreSQL itself: before every command it builds GameService in Release, which
takes a few seconds when nothing changed, and runs one of the
[development item commands](SERVICE_FEATURES.md#development-item-commands).
They accept only the Development environment, a local database, and an offline
character, because they cannot update the live state of a worker that owns a
joined character.
[Unity Client Architecture](UNITY_CLIENT_ARCHITECTURE.md#development-item-tools)
describes how the window works.

1. Start PostgreSQL, Redis, and GameService. No separate build is needed, and
   GameService may keep running.
2. Create the character in the client, then leave the shard or exit Play Mode.
3. Open `MMORPG > Tools > Inventory Item Grants`. Expected result: the toolbar
   shows `Building GameService...` and then `GameService command running...`,
   and `Target` lists every local character with its account, online state,
   item count, weight, and capacity.
   The item list under `Give Individual Item` names every item as the game
   does, such as `Iron Sword (weapon.iron_sword)`: GameService lists ids, and
   the window reads the names from the item text table.
4. Select the offline character. To give one item, choose it under `Give
   Individual Item` with a quantity and the destination `Permanent Inventory`
   or `Bank`, and click `Give Item`. Expected result: the
   status reports the grant, and the character row shows the new item count,
   weight, and revision at once.
5. To give a [test package](#test-packages), choose it under `Give Test
   Package` and click `Give Package`. Expected result: an empty character
   receives exactly the package's items. A package needs a character with no
   items and no Recovery deliveries, so the package controls are unavailable
   afterwards, while individual grants stay available.
6. To give Gold, enter a positive `Amount` under `Give Currency`, 100 by
   default, and click `Give Currency`. Expected result: `Granted <amount>
   currency to <character>, who now has <balance>.`, and `Balance` shows the new
   value. The grant goes through the character's wallet and writes a
   `development` row to the currency ledger. A grant above the maximum balance
   of 1,000,000,000,000 is rejected and changes nothing. Never set currency with
   SQL, which would bypass the ledger.
7. To create a durable player corpse, keep `Shard Id` at `local-shard-1`, enter
   a free World position such as `(0, 0, -10)`, beside the Development World 2
   spawn, and click `Create Durable Corpse`. The selected character is the one
   who died: an empty character first receives the Full Inventory Test Pack,
   and a character with items dies with what it has. A character whose only
   items are pending Recovery deliveries cannot be used. Expected result:
   `Created corpse <id> for <character> on local-shard-1 at (0, 0, -10). Restart
   SimulationWorker so it restores the durable corpse.` The corpse expires five
   minutes after its creation. Restart SimulationWorker before joining.

GameService rejects an invalid request, such as a stack above its size or a
grant above the 140 percent carry limit, without a partial transaction. When a command fails, the window says why
and logs the complete output, with the stack trace, as one error in the Unity
Console:

- When GameService does not compile, the window reports `GameService could not
  be built, so the tool did not run an older build.` with the first compiler
  errors, and runs nothing.
- When GameService stops before it answers, for example because the local
  database does not match the source, the window shows the exception message
  first, such as `GameService failed before it returned a development item
  response: Npgsql.PostgresException (0x80004005): 42703: column "sort_order"
  does not exist`.

Closing the window, a script reload, the five-minute build timeout, or the
60-second command timeout ends the running build or command together with every
process it started.

### Test Packages

The packages come from `content/development/item-packages.json`, which
GameService copies next to its build output. Before the first grant, the tool
checks a package against the current item catalog. A package that names an
unknown definition, exceeds a stack size, equips an item into a slot that
cannot hold it or that another equipped item blocks, or no longer reaches its
exact expected load is rejected with a message that names the package and every
problem, and nothing is granted.

| Package | Command id | What it gives |
| --- | --- | --- |
| Full Inventory Test Pack | `full_inventory` | An equipped Traveler's Pack with Minor Healing Potions, Iron Ore, and 100 Bronze Arrows in its specialized slots; a spare Traveler's Pack, the Training Shortbow, the Leather Jerkin, the Starter Pickaxe, a Copper Ring, Cooked Trout, and a Sealed Letter in Permanent Inventory; Iron Ore stacks of 20 and 19, one potion, 10 arrows, and a third Traveler's Pack in the Bank; and one Recovery delivery of ore and potions. Carry weight `1040 / 2500` |
| Equipment Test Pack | `equipment` | A Traveler's Pack, the Training Shortbow with 500 Bronze Arrows, the Iron Sword, the Heater Shield, the Oak Staff, the Iron Greataxe, the Leather Jerkin, the Starter Pickaxe, the Woodcutting Axe, and two Copper Rings in Permanent Inventory |
| Stack Split And Merge Pack | `stack_operations` | Pairs of ore, potion, and arrow stacks in the Bank |
| Encumbrance 100% Pack | `encumbrance_100` | Carry weight exactly at the base capacity, `2000 / 2000` |
| Encumbrance 140% Pack | `encumbrance_140` | Carry weight exactly at the 140 percent limit, `2800 / 2000` |
| Recovery Delivery Pack | `recovery_delivery` | One Recovery delivery with ore and potions |
| Outfits Test Pack | `outfits` | Every item of clothing and armor that shows a garment, with the wool robe and hood in every color, in Permanent Inventory |

### Development Item Commands

The commands behind the window also run from a terminal, for automation or as a
fallback, with the same guards.
[Development Item Commands](SERVICE_FEATURES.md#development-item-commands)
lists what each one does. First list the characters, then choose the id
of an offline test character. Keep the build step so the commands use
current code and content.

```powershell
dotnet run --project src/Server/GameService --configuration Release -- --dev-items-list
$characterId = [guid](Read-Host "Offline test character ID")
```

Run only the command needed for the check. The package requires a fresh,
empty character.

```powershell
dotnet run --project src/Server/GameService --configuration Release -- --dev-items-grant $characterId material.iron_ore 20 bank
dotnet run --project src/Server/GameService --configuration Release -- --dev-items-package $characterId full_inventory
dotnet run --project src/Server/GameService --configuration Release -- --dev-items-corpse $characterId local-shard-1 0 0 -10
dotnet run --project src/Server/GameService --configuration Release -- --dev-items-level $characterId 5
dotnet run --project src/Server/GameService --configuration Release -- --dev-items-currency $characterId 500
```

`--dev-items-level` is how a level requirement is tested: it sets a level
without playing for it and resets the experience inside the level to 0. Every
character starts at level 1, and GameService refuses to equip an item whose
`requiredCharacterLevel` is higher with
`equipment_level_requirement_not_met`. Every shipped item requires level 1, and
the highest level is `maximumCharacterLevel` in
[Progression Rules](../content/README.md#progression-rules); a level above it
fails with "The level must be between 1 and the highest level 200".

### Development Worker Settings

The checked-in `src/Server/SimulationWorker/Config/appsettings.Development.json`
turns on two development capabilities, which
[Configuration Defaults](SERVICE_FEATURES.md#configuration-defaults) describes.
SimulationWorker refuses to start with either of them outside the Development
environment:

- `DevelopmentItemInteractions:GlobalBankAndRecoveryAccess` opens the Bank and
  Recovery Storage everywhere, so inventory checks need no NPC. The worker logs
  `Development global Bank and Recovery Storage access is enabled.` Without it,
  the Bank and Recovery Storage need an open interaction with an NPC that
  offers them, as in production; insurance always needs the insurance NPC.
- `DevelopmentAdmin:Enabled` turns on the tools of the
  [Admin menu (F3)](#admin-menu-f3). The worker logs `Development admin tools
  are enabled`.

To turn one off for a run, set its variable in the worker's terminal before
starting it, and remove the variable afterwards:

```powershell
$env:DevelopmentItemInteractions__GlobalBankAndRecoveryAccess = "false"
dotnet run --project src/Server/SimulationWorker
Remove-Item Env:DevelopmentItemInteractions__GlobalBankAndRecoveryAccess
```

`DevelopmentAdmin__Enabled` works the same way.

### Admin Menu And Development Bots

- The Admin menu (F3) changes the look, the walk speed, and the position of
  your character, restores its health and mana, and makes it invulnerable; see
  [Admin Menu (F3)](#admin-menu-f3).
- [Active Simulation Bots](ACTIVE_SIMULATION_BOTS.md) runs a synthetic
  population next to Unity players, by default on the stress arena. The checks
  of crowds, bodies, and looks use it.

### Look Into The Database

Some checks read PostgreSQL. Run a query through the container, so that no
credential appears on the command line:

```powershell
docker compose exec postgres sh -lc 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "<query>"'
```

This reads the database of GameService. Accounts, logins, plays and the names of
characters are in the database of DirectoryService:

```powershell
docker compose exec postgres sh -lc 'psql -U "$POSTGRES_USER" -d shooter_directory -c "<query>"'
```

Expected result: `psql` prints the rows. Only read with SQL: item and currency
changes always go through GameService.

## Account, Character, And Shard Flow

The live stack test, `tools/Test-LiveStack.ps1`, checks the network side of the
join, the leave, the reconnect to a body, and the saved place automatically on
the real stack, as
[Run The Live Stack Test](LOCAL_DEVELOPMENT.md#run-the-live-stack-test)
describes. Run it first after a change to them; the checks below still judge
what only a person sees, such as the screens, the messages, and the body in the
world.

### Login Menu

1. Enter Play Mode from `LoginMenu`.

The Skiffer form should appear over a mountain lake, with the crest centered
on the top rim and the caret in `Password`. Switch from `Log In` to
`Create Account` and back. The amber line should follow the selected tab.
Check that Tab and Shift+Tab move the field highlight with the caret and the
password stays masked. The bottom of the screen shows `DirectoryService:
http://localhost:5000`, the address of the `local` environment, and
`Request Timeout: 10 seconds` and `Realtime Timeout: 10 seconds`, the values of
`Assets/Content/Config/ClientConfig.asset`, and above it `Environment local ·
Unity Editor`. No field changes the endpoint.

### A Release Build And The Address Override

Close the Unity Editor of the checkout first.

1. Build and start the development player with another DirectoryService address:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/Build-Client.ps1 -Environment local -Development -StartCheck -OverrideAddress http://127.0.0.1:5999
   ```

   Expected result: `Start check passed`, and the printed client lines show
   `The DirectoryService address is overridden at start: http://127.0.0.1:5999.`
   and a `Login screen shown` line with `Development build` and the override
   sentence.
2. Build and start the release player the same way, without `-Development`.
   Expected result: `Start check passed`, the client lines show `A release
   build ignores the DirectoryService override http://127.0.0.1:5999.`, and the
   `Login screen shown` line names `Release build` and `DirectoryService:
   http://localhost:5000`.
3. With the stack running, start `src\Client\Builds\local-release\MMORPG.exe`,
   log in, enter the World, and press `F3` and `F2`. Expected result: the
   login screen's footer shows `Environment local · Release build <commit> ·
   Built <time> UTC · Protocol <number> · Simulation <revision>`, which are the
   realtime protocol version and simulation revision of this build.
   Check [compatibility](REALTIME_PROTOCOL.md#versioning). No development
   login is filled in, `F3` opens nothing,
   and `F2` opens the Debug menu, whose Network tab shows the environment and
   the stamp under Build and says that recording is available in the Editor
   and development builds only.
4. In the Editor, open `MMORPG > Tools > DirectoryService Address Override`, enter
   `http://127.0.0.1:5999`, click `Use This Address`, and enter Play Mode from
   `LoginMenu`. Expected result: the footer shows `DirectoryService:
   http://127.0.0.1:5999` and the warning that the address was overridden at
   start. Click `Use The Local Environment` afterwards; the next Play Mode
   shows `http://localhost:5000` again without the warning.

### Login Keys And Errors

1. Enter Play Mode from `LoginMenu` while DirectoryService is stopped, and press
   `Enter`. Expected result: the card shows `DirectoryService at
   http://localhost:5000 does not answer. Is it running? [network_error]` in
   red under the button, and the form is enabled again.
2. Start DirectoryService, open `Create Account`, and press `Tab` and `Shift+Tab`.
   Expected result: the caret moves between `Email`, `Username`, and
   `Password`, and `Tab` writes no character.
3. On `Log In`, enter a wrong password and press `Enter`. Expected result: the
   card shows `Login or password is incorrect. [invalid_credentials]`, and the
   password field takes the caret with its text selected.

### A Busy DirectoryService At Login

The [password hashing lane](SERVICE_FEATURES.md#password-hashing-lane) refuses
logins with `auth_busy` when its queue is full. A lane of one thread and one
second of waiting fills with a few parallel logins.

1. Stop DirectoryService, and start it again in its terminal with a lane of one
   thread, one second of waiting, and an authentication limit that the flood
   below does not reach:

   ```powershell
   $env:Auth__PasswordHashing__MaxConcurrency = "1"
   $env:Auth__PasswordHashing__MaxWaitSeconds = "1"
   $env:RateLimiting__Authentication__PermitLimit = "1000"
   dotnet run --project src/Server/DirectoryService
   ```

2. In another terminal, send one wrong login every 25 milliseconds for 15
   seconds without waiting for the answers, so the lane is refilled the moment
   a place frees. The loop stays below the 1,000 requests of the limit; wait a
   minute before a second flood, because the client shares that limit:

   ```powershell
   Add-Type -AssemblyName System.Net.Http
   $client = [System.Net.Http.HttpClient]::new()
   $body = '{"login":"nobody_here","password":"WrongPass123!"}'
   $end = (Get-Date).AddSeconds(15)
   while ((Get-Date) -lt $end) {
       $null = $client.PostAsync("http://localhost:5000/api/accounts/login", [System.Net.Http.StringContent]::new($body, [System.Text.Encoding]::UTF8, "application/json"))
       Start-Sleep -Milliseconds 25
   }
   ```

3. While it runs, enter Play Mode from `LoginMenu` and log in with an existing
   account. Expected result: the status line under the button reads `The game
   service is busy. Trying again in 1 s (retry 1 of 5). Esc or a change to the
   form stops it.` in yellow, counts down, and the client sends the login again
   by itself; once the flood ends, the login succeeds without a click and
   CharacterSelect loads. The DirectoryService log shows `[AUTH] Password hashing
   refused a verify with auth_busy` at most every 30 seconds, and the Unity
   Console a `Login waits for a busy DirectoryService` line per retry. After five
   retries the client stops and shows the busy text; press Log In again.
4. Run the flood again, log in, and press `Esc` while the line counts down.
   Expected result: the line reads `Stopped trying again. Send the form when
   you are ready.`, and no further request leaves; typing in a field stops the
   wait the same way.
5. Stop DirectoryService, clear the variables with
   `Remove-Item Env:Auth__PasswordHashing__*, Env:RateLimiting__Authentication__PermitLimit`,
   and start it again.

### Register, Create, And Join

1. Open `Create Account`, enter a unique `Email` and `Username`, and click
   `Create Account`.
2. In CharacterSelect, which opens the creation for a new account, enter a
   name and press `Enter`; then choose `Local Shard 1` and click `Enter World`.
3. Press F2 and open the Debug menu's `Network` tab.

Expected result:

- CharacterSelect lists each shard as `<name>` over `LOCAL  ·  Local
  Development`, with `Online <players> / <capacity>` in green or a dimmed
  `Offline` that cannot be chosen. A created character is chosen at once and
  shows `Human Male  ·  100 gold`, or `Human Female`, under its name.
- The [loading screen](GAME_FEATURES.md#shard-entry-and-exit) covers the
  transition into `DevelopmentWorld2`. No HUD appears over a black World.
  The local player appears only after the accepted join, at the World's spawn.
- The `Network` tab shows the state `Joined`, `local-shard-1 /
  development-world-2`, worker `local-simulation-worker-1` with its runtime, the
  endpoint `127.0.0.1:27015 / v<n>` with the current protocol version, and an
  increasing observed server tick. The other tabs show the 30 Hz simulation and
  15 Hz snapshot rates, client FPS and frame timing, the prediction backlog,
  reconciliations, the round trip time, the snapshot age, packet and payload
  rates, the estimated snapshot loss, and the entities the client knows. The
  menu never shows the worker's CPU, memory, capacity, or total player and bot
  counts; those appear only in the worker terminal and in the metrics.
- SimulationWorker logs the joined simulation session.
- The Unity Console shows this sequence for a login; a registration logs
  `Validating registration details for username '<username>'.` and `Account
  '<username>' (<account-id>) registered and logged in.` as its first two
  lines instead:

  ```text
  [AUTH] Validating login credentials for username '<username>'.
  [AUTH] Account '<username>' (<account-id>) logged in.
  [CLIENT] Character '<name>' (<character-id>) is requesting access to shard 'local-shard-1'.
  [AUTH] DirectoryService issued a short-lived join ticket for character '<name>' on shard 'local-shard-1'.
  [CLIENT] Opening UDP connection to SimulationWorker 'local-simulation-worker-1' runtime '<worker-runtime-id>' at 127.0.0.1:27015/udp for shard 'local-shard-1'.
  [CLIENT] UDP transport connected to 127.0.0.1:27015/udp. Sending the join request with the ticket's proof to SimulationWorker.
  [SIMULATION] Account '<account-id>' with character '<name>' (<character-id>) connected to shard 'local-shard-1' for world 'development-world-2' through worker 'local-simulation-worker-1' runtime '<worker-runtime-id>'. Simulation session '<simulation-session-id>' controls network entity '<entity-id>'.
  [CLIENT] Server-authoritative movement is active at 30 ticks per second with 15 snapshots per second. Player versus player is allowed on this Shard.
  ```

- An authentication, API, transport, timeout, protocol, or SimulationWorker
  rejection appears as a red Console error with its category and stable error
  code. No password, bearer token, join ticket, transport key, service secret,
  or simulation session token ever appears in the Console.

### Leave And Log Out

1. Press F2 and click `Leave Shard`.
2. Click `Log Out`.

Expected result: `Leave Shard` gets the server's acknowledgement at once,
closes UDP, and returns to CharacterSelect with the same character and shard
chosen, and SimulationWorker logs the leave. The character's body stays in the
world, as [The Body That Stays](#the-body-that-stays) describes, and the
character's page reads `This character is still in the world for about 20 more
seconds. Enter World takes over its body where it stands.`, counting down to
`1` and then disappearing. `Log Out`
revokes the login at DirectoryService before the client clears its local state and
returns to LoginMenu, whose `Log In` tab shows the account's login name. The
logout does not shorten the body: within 10 seconds, with its next registry
heartbeat, the worker logs `The account session of simulation session <id> ended with
account_session_ended; its connection ends and its body stays.`, and the body
still leaves 20 seconds after the leave, when the worker logs `The body of
character <name> (<character-id>) left shard local-shard-1: left_shard.` with
its simulation session.

### A Login Past Its End In The World

Needs a character that entered `Local Shard 1`, as
[Register, Create, And Join](#register-create-and-join) describes.

1. As [Look Into The Database](#look-into-the-database) describes for
   DirectoryService, put the login past its idle end and its maximum lifetime:
   `update account_sessions set created_at = now() - interval '100 days',
   expires_at = now() - interval '1 hour' where revoked_at is null and
   account_id = (select id from accounts where username = '<your login>');`.
2. Stay in the World for two minutes: walk, open the inventory, and talk to
   Mira.
3. Press F2, click `Leave Shard`, and wait at CharacterSelect for one minute.

Expected result: in step 2 the client stays in the World and everything works,
because the clock never ends the login of a player in the World. In step 3
CharacterSelect works while the body stays. A few seconds after the
body left the world, about 20 seconds after the leave, the client returns to
LoginMenu, whose card says `Your login has expired. Log in again.` Without a
running SocialService it takes up to 30 seconds more, because the client's own
check finds it then.

### Place And Vitals Across A Logout

Needs the stack and a character that entered `Local Shard 1`, as
[Register, Create, And Join](#register-create-and-join) describes. For step 6
start the second worker with the `StressArena` launch profile too.

1. Walk well away from the spawn and turn to face a landmark.
2. Lose some health, for example by letting a Frostwolf bite you, and spend
   some mana with a staff if you carry one. Walk out of combat and note the
   health and mana in the combat HUD.
3. Press F2, click `Leave Shard`, wait at least 25 seconds, so the body left
   the world and its state was saved with the release, and click `Enter World`
   again.
4. Read the stored row through [Look Into The Database](#look-into-the-database)
   with the query `select world_id, position_x, position_z, yaw_degrees,
   health, mana, session_sequence, saved_at from character_simulation_states;`.
5. While the character stands somewhere else away from the spawn, stop the
   worker with `Ctrl+C`, start it again, and click `Enter World` again.
6. Leave and, after 25 seconds, enter `Local Stress Arena` with the same
   character, then leave and, after 25 seconds, enter `Local Shard 1` again.
7. Die, for example to the wolves, press F2 and click `Leave Shard` while
   `You died` counts down, and enter again.

Expected result:

- After step 3 the character appears where it left, facing the landmark, with
  the health and mana it had when it left; out of combat it then regenerates as
  usual. The worker logs no warning about character states.
- Step 4 shows one row with `development-world-2`, the place, the yaw, the
  health, and the mana of the leave, and a `session_sequence` above 0.
- In step 5 the worker logs `Saved the place and vitals of 1 of 1 players at
  shutdown.` while it stops, and the character enters at the place where the
  worker stopped.
- In step 6 the stress arena, another World, places the character at its spawn
  with the health and mana it had. Back on `Local Shard 1` the saved place is
  in the stress arena's World, so the character enters at the spawn of
  Development World 2, with the health and mana it had in the stress arena.
- After step 7 the character enters at the World spawn with full health and
  mana, as a respawn would leave it.
- A character that never entered a World enters at the spawn with full health
  and mana.

### The Body That Stays

Needs the stack, the [second client](#add-a-second-client), two accounts with a
character each, the first one with a second character too, and a bow and
arrows or a staff for the second account's character. A worker started with
`dotnet run --project src/Server/SimulationWorker -- --SimulationWorker:LingeringBodySeconds=60`
keeps a body a minute instead of 20 seconds, which leaves more time to watch,
and the steps below then have a minute where they say 20 seconds; restart the
worker without the option afterwards.

1. Join `Local Shard 1` with the first account in the Editor and with the
   second account in the standalone player. Walk both to the wolf woods
   southwest of the town, and keep the standalone player a little away from the
   wolves.
2. With the Editor character next to a wolf, press F2 and click `Leave Shard`.
   Watch the place from the standalone player.
3. In the Editor, enter the World again with the same character within 20
   seconds of the leave.
4. Leave again with the Editor character, this time far from the wolves, and
   attack its body from the standalone player every few seconds for longer than
   20 seconds; then stop.
5. Leave once more and, within 20 seconds, choose the account's other character
   and click `Enter World`.
6. Join with the Editor character, stand still somewhere, and close the Editor
   Play Mode without leaving, so the connection simply ends; then enter the
   World again from Play Mode within 20 seconds.
7. Join with the Editor character next to a wolf, click `Leave Shard`, and at
   once click `Log Out`. Watch the place from the standalone player.
8. Join with the Editor character away from the wolves, then log into the same
   account again, for example with `POST /api/accounts/login` and the body
   `{ "login": "<username>", "password": "<password>" }`. Log into the Editor
   again within 20 seconds and enter the same character.

Expected result:

- After step 2 the Editor returns to CharacterSelect at once and counts the
  body's 20 seconds down on the character's page, while the
  standalone player still sees the character standing where it left: it does
  not move, its health bar stays, and the wolves attack it. Each bite keeps it
  in the world. It either dies, leaves a corpse that the standalone player can
  loot under the usual rules, and disappears without a respawn, or, when the
  wolves leave it alone, it disappears 20 seconds after the last bite. The
  worker logs `The body of character <name> (<character-id>) left shard
  local-shard-1: died.` or `...: left_shard.`, each with its simulation
  session.
- In step 3, entering within the time resumes the body: the character stands
  where the body stood, with the health and mana the body had, and the
  standalone player never sees it disappear and appear again. A body that died
  before step 3 is gone, and the character enters at the World spawn with full
  health and mana instead.
- In step 4 the body stays as long as the attacks go on and disappears 20
  seconds after the last hit, and the next entry starts at its place with the
  health it had left.
- In step 5 the other character's page reads `<name> is still in the world for
  about <n> more seconds. Another character can enter once it is gone.`, and
  `Enter World` reads `Another character on this account is still in the world.
  A character stays for a short while after it leaves; try again in a moment.`;
  after the body is gone `Enter World` works.
- In step 6 the body stays as after a leave, and entering again within 20
  seconds resumes it where it stood.
- In step 7 the logout does not shorten the body: the standalone player sees it
  stand its full 20 seconds after the leave, longer while the wolves bite, or
  die, as in step 2. The worker logs `The account session of simulation session
  <id> ended with account_session_ended; its connection ends and its body
  stays.` within 10 seconds, and later `...: left_shard.` or `...: died.`, never
  `session_revoked`.
- In step 8 the Editor is thrown out within 10 seconds of the second login and
  returns to LoginMenu, whose card reads `This account logged in from another
  client.`, as
  [One Active Account Session](#one-active-account-session) describes, while
  the standalone player still sees the character standing. Entering it again
  from the new login within 20 seconds resumes the body where it stood; another
  character of the account gets the message of step 5 until the body is gone.

### A Death That Waits For GameService

Needs the stack, the Editor character in the wolf woods of `Local Shard 1` with
an item in its bag, and the worker and GameService as separate processes, as
[Local Development](LOCAL_DEVELOPMENT.md) starts them. The worker plays on for
up to 120 seconds without GameService, so everything below takes less than that.

1. Wait for the character to have been saved: the worker's `character
   checkpoint` runs every 30 seconds, so wait a minute after walking to a
   place.
2. Stop GameService. Walk the character into a wolf and let the wolf kill it;
   the character lies dead without a saving warning.
3. Stop the worker with Ctrl+C within the 120 seconds, then start GameService
   and the worker again and enter the World with the same character.

Expected result: the character enters alive where the checkpoint of step 1 left
it, with the health it had then and the item in its bag, and no corpse lies
where it died. The worker logged `GameService does not answer, so the uncommitted
shots and Mob kill credits of <n> sessions are not committed at shutdown` and
no death was committed, as
[Character Place And Vitals](SERVICE_FEATURES.md#character-place-and-vitals)
describes.

### Presence In The Metrics

Needs the stack, the monitoring stack of [Monitoring](MONITORING.md) with both
services exporting, and the Editor character in the World.

1. In the Prometheus UI, query `simulation_worker_presence_lingering_bodies`.
2. Press F2, click `Leave Shard`, and query again every few seconds.
3. Enter the World again with the same character within 20 seconds, leave once
   more, and let the 20 seconds pass.
4. Query `sum by (reason) (simulation_worker_presence_bodies_ended_total)` and
   `sum by (result) (simulation_worker_presence_reconnects_total)`.

Expected result: the gauge reads 1 from step 2 until the body goes and 0 after
it; `simulation_worker_realtime_players_real` drops by one at the leave and the
body is not counted there. After step 4 `bodies_ended` has `resumed` 1 and
`time_up` 1 for this worker, and `reconnects` has `resumed` 1. Within a
minute `simulation_worker_presence_checkpoint_states_total{outcome="saved"}`
has grown, and `game_service_placement_character_states_total` shows
`source="checkpoint", outcome="saved"` and, after the last leave,
`source="release"`.

### A Lost Connection

Needs the stack and an account with two characters, the first one in the World
of `Local Shard 1` in the Editor, as
[Register, Create, And Join](#register-create-and-join) describes. The client
finds a silent line after its 10-second realtime timeout, so the worker stays
silent longer than that. On Windows, Resource Monitor suspends a process: run
`resmon`, open the `CPU` tab and find `Mmorpg.SimulationWorker.exe` under
`Processes`. Match the PID of port `27015` from `./tools/LocalStack.ps1 Status`
or `Get-NetUDPEndpoint -LocalPort 27015`. Right-click that process for `Suspend Process` and `Resume Process`.
Blocking the UDP port does not work, because the Windows Firewall does not
filter loopback traffic.

1. Walk away from the spawn, open the Inventory with `I`, and suspend the
   worker. When the notice appears after about 10 seconds, click the ground and
   turn the camera with the arrow keys. About 5 seconds later, resume the
   worker.
2. Suspend the worker again for 65 seconds. Check the client at 8, 12, 35,
   59 and 62 seconds. Resume the worker and press `Refresh` after its next
   successful heartbeat. The client must stay at selection.
3. Click `Enter World` with the same character. Press F2, click `Leave Shard`,
   choose the other character, and click `Enter World` within 20 seconds.

Expected result:

- In step 1, a notice in the upper middle of the screen reads `CONNECTION LOST`
  and `Trying to reconnect to the world... 50 s left.`, counting down. The World stays:
  the character stands where it was, the click does not move it, the camera
  turns, other players, NPCs, and Mobs disappear, the health and mana panel
  hides, and the Inventory stays open. The Console holds `[CLIENT] The
  connection of simulation session '<id>' was lost. 60 s from last
  contact to give up.` with the reason, and a failed attempt adds `Reconnect attempt <n> failed;
  trying again:`. A few seconds after the resume the notice goes and the
  character stands where it stood, with its health and mana; the panel, NPCs,
  Mobs, and players come back, clicks walk again, and the Console holds `... was
  restored as '<id>' after <n> attempts, resuming the character's body.` No
  scene loads.
- In step 2, the notice is hidden at 8 seconds. Expect roughly 48, 25 and
  1 seconds left at 12, 35 and 59 seconds. A missing worker heartbeat
  does not cut the countdown short. At 60 seconds from the last packet
  the client returns to CharacterSelect, still signed in. At 62 seconds
  expect `Lost connection to the world. Select a shard to try again.`
  above the selection frame. `Local Shard 1` reads `Offline` while the worker
  is suspended and `Online` again after the resume and `Refresh`. The worker
  log holds no `Stopping` line.
- In step 3 the character enters where it stood. After the leave, the
  character's page counts its body down, and the other character's page reads
  `<name> is still in the world for about <n> more seconds. Another character
  can enter once it is gone.` Its `Enter World` shows `Another character on this
  account is still in the world. A character stays for a short while after it
  leaves; try again in a moment.`, and works once the count has ended.

### One Of Two GameService Processes Goes Away

Stop a running local stack, start it with two GameService processes, and enter
the World of `Local Shard 1` in the Editor with a character that has items:

```powershell
./tools/LocalStack.ps1 Stop
./tools/LocalStack.ps1 Start -GameServices 2
```

1. Fight a wolf and move items in the Inventory while you stop the second
   process, and start it again:

   ```powershell
   ./tools/LocalStack.ps1 Stop GameService-2
   ./tools/LocalStack.ps1 Start GameService-2
   ```

2. Do the same with the first one, `GameService`.
3. Kill one of them without a stop, with the process id that `./tools/LocalStack.ps1 Status`
   prints, and start it again as above:

   ```powershell
   Stop-Process -Id <pid> -Force
   ```

4. Stop the stack with `./tools/LocalStack.ps1 Stop`. The next start has one
   GameService again.

Expected result: in every step the character stays in the World, and items, loot,
trades and quests work without a message. A stop is not felt at all. After a kill
one action can take 2 to 3 seconds, because Windows needs two to report that
nobody listens on a port any more. The worker's log in
`artifacts/local-stack` says that GameService at that address is stopping or not
reachable and later that it is ready again, and never `items, trade, and quests
are paused`. A login and a join work too. While the first process is away the client's own
calls to the group, such as opening the bank at character select, fail, because
DirectoryService names only that address to the local client.

### GameService Goes Away For A Minute

Needs the stack, GameService started from its own terminal with
`dotnet run --project src/Server/GameService`, and a character with a bow and
arrows in the World of `Local Shard 1` in the Editor, near the wolves of
Development World 2, as [Register, Create, And Join](#register-create-and-join)
describes. Keep the worker's console in view.

1. Stop GameService with `Ctrl+C` in its terminal. Wait 15 seconds.
2. Walk, shoot a wolf until it dies, and loot nothing yet. Then open the
   Inventory with `I` and drag an item to another slot, open the dead wolf's
   corpse, talk to Mira and try a quest action, start mining at an ore node, and
   lower the hood in the character window.
3. Start GameService again with the same command within the minute.
4. Repeat the item move of step 2 and loot the wolf's corpse.
5. Stop GameService again and wait two and a half minutes. Then start
   GameService and the worker again and enter the World with the same
   character.

Expected result:

- In step 1, within about 10 seconds the worker logs one warning
  `GameService does not answer the registry heartbeat (auth_service_unavailable);
  items, trade, and quests are paused until it answers again.`, and then
  `Simulation worker registry heartbeat failed ... auth_service_unavailable`
  every 2 seconds. The character stays in the World. Expect no saving
  warning over the World or in the game messages. If GameService comes
  back before you try an action that needs saving, the whole interruption
  should pass silently.
- In step 2, walking and fighting work, the wolf dies and leaves its corpse, and
  every other action is refused at once with `The server can't save that
  change right now. Please try again in a moment.` in the
  Inventory's status line, the corpse window, the interaction panel, and the
  quest log. The item returns to its slot. With Inventory open, check that
  no duplicate `Item move undone` message appears at the lower left.
  An action sent in the first seconds of the outage, before the
  worker noticed it, may take up to 5 seconds and then fail with the text of
  `auth_service_unavailable` or `auth_service_timeout` instead.
- In step 3, within 2 seconds after GameService is ready the worker logs
  `GameService answers the registry heartbeat again after <time>; durable
  actions resume.` Every window clears the saving error automatically.
  Any other refusal stays. The arrows shot during the outage leave the arrow
  count once, a wolf that a quest asked for counts once, and the place and
  vitals are saved right away.
- In step 4 the item moves and the corpse opens and loots as usual, and the
  Inventory's status line stays empty.
- In step 5, about 120 seconds after the last answered heartbeat the worker logs
  the critical line `GameService has not answered a registry heartbeat for
  <time>, longer than the outage tolerance of 00:02:00. Stopping the worker in
  order.` and stops. There is no advance warning. The client leaves
  the World and signs out to LoginMenu. The notice ends with
  `Sign in again when the service is back.` Restarting the stack must
  leave the game at LoginMenu until the player signs in.
  After the restart the character enters at the place of its last checkpoint,
  which was at most 30 seconds before the outage.

### A Service That Does Not Answer

Needs the managed stack of [Start The Stack](#start-the-stack) with both workers, the Editor
with a character in the World of `Local Shard 1`, and the
[second client](#add-a-second-client) at LoginMenu with an account of its own.

1. Stop DirectoryService:

   ```powershell
   ./tools/LocalStack.ps1 Stop DirectoryService
   ```

2. For 45 seconds walk, cast an ability, open the Inventory and move an item in the Editor.
   Expected result: everything works, and no message shows. The Social window loses its
   connection after a while.
3. In the second client press `Log In`. Expected result: the card shows `DirectoryService at
   http://localhost:5000 does not answer. Is it running? [network_error]`, and the form is
   enabled again.
4. Start it again, and log in and enter the World with the second client:

   ```powershell
   ./tools/LocalStack.ps1 Start DirectoryService
   ```

   Expected result: both work without a restart of anything else, the first player never left
   the World, and the Social window connects again by itself.
5. Press F2 and click `Leave Shard` in the second client. When its characters show, stop
   GameService. Do step 6 within two minutes, because a worker stops itself after that time,
   as [GameService Goes Away For A Minute](#gameservice-goes-away-for-a-minute) shows:

   ```powershell
   ./tools/LocalStack.ps1 Stop GameService
   ```

   Wait 20 seconds and press `Refresh` in the second client. Expected result: the characters
   are listed as they were when the group last answered, with level, gold and figure, and the
   list takes up to two seconds longer. Both Shards show `Offline` and cannot be chosen. The
   player in the World goes on walking and fighting.
6. Start GameService, wait ten seconds and press `Refresh`:

   ```powershell
   ./tools/LocalStack.ps1 Start GameService
   ```

   Expected result: both Shards are online, and `Enter World` works.

### Two Shard Groups

Needs the Editor and the [second client](#add-a-second-client), each with an account of its own.
Start the stack with [both groups](LOCAL_DEVELOPMENT.md#two-shard-groups).

```powershell
./tools/LocalStack.ps1 Stop
./tools/LocalStack.ps1 Start -ShardGroups 2
```

1. Log in and enter `Local Shard 1`. Note the character's gold, items, equipment, quests and
   place, and leave the Shard.
2. Choose `Group 2 Shard 1` and enter the World. Expected result: it takes no noticeably longer
   than before, and gold, items, equipment, quests and place are the same. Pick up or move an
   item and leave.
3. Enter `Local Shard 1` again. Expected result: the change from the second group is there, and
   nothing is there twice.
4. Make friends between the two clients and let them play in one group each. Expected result:
   each shows the other as online with the name of the Shard, and whispers arrive.
5. Leave the Shard in the Editor and stop the second group:

   ```powershell
   ./tools/LocalStack.ps1 Stop Group-2
   ```

   Press `Refresh` after 20 seconds. Expected result: its Shards show `Offline` and cannot be
   chosen, a character that lives there is still listed, and the player in `Local Shard 1` plays
   on. Entering `Local Shard 1` with the character that lives in the stopped group is refused
   with a message that says so, and works with every other character.
6. Start it again with `./tools/LocalStack.ps1 Start Group-2` and refresh. Expected result: the
   character enters either Shard with everything that it had.

### Remembered Choices And Shortcuts

Needs an account with two characters and the stack with both workers.

1. Choose the second character and `Local Stress Arena`, enter the World, and
   exit Play Mode.
2. Enter Play Mode from `LoginMenu` and press `Enter`.

Expected result: `Log In` shows the account's login name; after the login,
CharacterSelect chooses the second character and `Local Stress Arena`. A double
click on a character, or `Enter`, enters the World with it. Stopping the stress
arena worker and pressing `Refresh` chooses `Local Shard 1` instead, and with no
worker running, `Enter World` is disabled and the line above it reads `No shard
is online. Start a SimulationWorker, then press Refresh.`

### The Stress Arena Shard

1. Start the stress arena worker as in [Start The Stack](#start-the-stack).
2. Join `Local Stress Arena` from CharacterSelect.

Expected result: CharacterSelect lists `Local Stress Arena` online next to
`Local Shard 1`, and the join loads `DevelopmentWorld1` with the character on
the spawn pad in the middle of the walled arena.

## Client Stability

### Sharp Text

1. Open the Game view at a small size, such as 1280 by 720, and at full HD, and
   go through LoginMenu, CharacterSelect, the World with the inventory (I), a
   vendor, the world menu (right-click Mira), the Debug menu (F2), the Admin
   menu (F3), and a death. Expected result: every text is sharp at both sizes,
   text fields show their placeholder, caret, and selection inside their box,
   the world menu box fits its longest row, and the death overlay, the combat
   message, and the world menu's hover text have a black outline. The signs and
   floor labels of the World are sharp up close and from afar.

### The Sun's Shadows

1. Join Development World 2 and stand on the town square in the sun. Zoom the
   camera in and out and tilt it between its limits. Expected result: the
   character's shadow on the ground shows the body's outline, the arms and the
   legs apart, with a soft edge and no steps or blocks at any zoom.
2. Walk to the sign in front of the pilot keep and look at the shadows of its
   posts and of the keep on the ground. Expected result: their edges are
   straight and soft, without a sawtooth.
3. Turn the camera low over the square and look toward the far side of the
   town. Expected result: the shadows of the houses stay smooth out to the town
   walls, and no line across the ground shows where the shadows get coarser.

### Crowd Shadows At The Edge Of The Picture

A body casts the sun's shadow only while that shadow can reach the picture, as
[Body Shadows Within Reach Of A View](UNITY_CLIENT_ARCHITECTURE.md#body-shadows-within-reach-of-a-view)
describes.

1. Start the stress arena worker, start 200 to 400 development bots on it as
   [Active Simulation Bots](ACTIVE_SIMULATION_BOTS.md) describes, and join
   `Local Stress Arena` in the Unity Editor's Play Mode.
2. Turn the camera slowly, then quickly, all the way around, and watch the
   shadows of the bodies that stand just outside the picture, at its bottom and
   side edges. Expected result: their shadows fall into the picture as soon as
   it shows the ground they fall on; no shadow appears late, pops in, or is
   missing, also not at the first frame after a quick turn.
3. Zoom out to the camera's largest distance at its lowest pitch and turn
   again. Expected result: the same, also for the bodies far away.
4. Open the Scene view next to the Game view and look around the crowd in it.
   Expected result: every body in the Scene view casts its shadow there.

The game has no switch for the rule. For a comparison, run a C# file with
`unity command script eval` in the Editor's Play Mode that sets
`Mmorpg.Client.Gameplay.BodyShadowScheduler.Active = false;`, and one that sets
it back to `true`. Expected result: with the rule off, every body casts, and the
picture shows no shadow that it lacked with the rule on.

### Content Text From The Text Tables

The client shows item, quest, and actor text from the text tables, as
[Content Text](UNITY_CLIENT_ARCHITECTURE.md#content-text) describes.

1. Join the World, open the inventory (I) and the quest log (L), right-click
   Mira, a wolf, and an Iron Vein, examine each, and talk to Mira. Expected
   result: every item, equipment slot, and vendor name, every quest title and
   text, every actor name and nameplate, every menu verb such as `Trade` and
   `Mine`, every examine text, and every service name in the interaction panel
   reads as before, and nothing shows in square brackets.
2. Stop Play Mode. In
   `src/Shared/WorldData/Generated/Text/en/items.text-table.json`, delete the
   entry of `item/tool.starter_pickaxe/name`, start Play Mode, and join.
   Expected result: the Console shows the error
   `The text tables are unavailable, so content text shows as keys`, because
   the table no longer matches its revision, and every item, quest, and actor
   shows its key in brackets, such as `[item/tool.starter_pickaxe/name]`. Restore the
   file with `git restore src/Shared/WorldData/Generated/Text`.

### A Rename Changes Only The Text Table

The compiled item catalog, the item tables of GameService, the compiled
actors, and the compiled quest catalog carry no text, as
[Text Tables](../content/README.md#text-tables) describes.

1. Note the output of `git status --short`. Open `MMORPG > Tools > Item Catalog`,
   change the display name of the Iron Sword, and bake. Expected result:
   `git status --short` lists `content/items/` and
   `src/Shared/WorldData/Generated/Text/en/items.text-table.json` as changed,
   and not `src/Shared/WorldData/Generated/Items/core.item-catalog.json`.
2. Start Play Mode without restarting GameService or the worker and open the
   inventory. Expected result: the sword shows its new name, and the client
   joins as before, because the catalog revision did not change. Restore the
   files with `git restore content/items src/Shared/WorldData/Generated/Text`.
3. Open `MMORPG > Tools > Content > Actor Studio`, change the examine text of
   the Frostwolf, and save. Expected result: `git status --short` lists
   `content/actors/` and `Generated/Text/en/actors.text-table.json`, and neither
   `Generated/Actors/core.actor-catalog.json` nor any `world-actor-spawns.json`. Start Play Mode without restarting the worker and
   examine a wolf: the new text shows. Restore the files with
   `git restore content/actors src/Shared/WorldData/Generated/Text`.
4. Open `MMORPG > Tools > Content > Quest Studio`, change the offer text of
   `Pelts and Fangs`, and save. Expected result: `git status --short` lists
   `content/quests/` and `Generated/Text/en/quests.text-table.json`, and not
   `Generated/Quests/core.quest-catalog.json`. Start Play Mode without
   restarting GameService or the worker and talk to the quest's NPC: the new
   text shows. Restore the files with
   `git restore content/quests src/Shared/WorldData/Generated/Text`.

### Item Stats In The Item Catalog Window

The stat catalog and the stats on items are content, as
[Item Catalog Authoring](../content/items/README.md#authoring-contract)
describes.

1. Open `MMORPG > Tools > Item Catalog` and select the Leather Jerkin.
   Expected result: the `Stats` section shows two rows, `Health` 10 and
   `Armor` 4, and the problems panel is empty.
2. Set the `Armor` value to 0. Expected result: the value turns red, the list
   marks the Leather Jerkin, and the problem reads
   `stats[1].value must not be 0 ...`. Press Ctrl+Z: the value is 4 again and
   the problem is gone.
3. Select `Add Stat`. Expected result: a third row `Mana` 1 appears. Choose
   `Health` in its `Stat` choice: the problem
   `stats contains duplicate stat 'health'` appears. Undo both edits with
   Ctrl+Z twice.
4. Change the `Armor` value to 5 and select `Save And Bake`. Expected result:
   the save reports no structural change, `git diff` of
   `src/Shared/WorldData/Generated/Items/core.item-catalog.json` shows the new
   value and revision and no changed `structuralFingerprint`, and
   `content/items/definitions/armor.leather_jerkin.json` lists `health` before
   `armor`. Restore the files with
   `git restore content/items src/Shared/WorldData/Generated`.
5. Select the Leather Jerkin again and set its `Armor` value to 26, which
   raises its Gear Power from 18 to 62, above the 60 that required level 1
   allows. Expected result: no field turns red; the `Required Character Level`
   field shows the warning style, the list marks the Leather Jerkin as a
   warning, and the problems panel lists
   `requiredCharacterLevel 1 allows Gear Power 60, and the item has 62.`.
   Set `Required Character Level` to 2: the warning is gone, because level 2
   allows 75. Press Ctrl+Z to bring it back, then select `Save And Bake`.
   Expected result: the save succeeds, and the status shows the compiler
   output with the line
   `Warning: armor.leather_jerkin: required level 1 allows Gear Power 60, and the item has 62.`.
   From the repository root, `dotnet run --project tools/ItemCatalogCompiler -- --verify`
   prints the same line after its summary and exits with 0. Restore the files
   with `git restore content/items src/Shared/WorldData/Generated` and select
   `Reload` in the window.

### Ammunition Damage In The Item Catalog Window

Ammunition carries a damage range of its own, as
[Item Catalog Authoring](../content/items/README.md#authoring-contract)
describes.

1. Open `MMORPG > Tools > Item Catalog` and select the Bronze Arrow. Expected
   result: the `Combat` section shows `Has Ammunition Data` on, `Ammunition
   Family` `Arrow (arrow)`, `Minimum Damage` 1, and `Maximum Damage` 3, and the problems
   panel is empty.
2. Set `Minimum Damage` to 4. Expected result: `Maximum Damage` turns red, the
   list marks the Bronze Arrow, and the problem reads
   `ammunition.maximumDamage must satisfy 0 <= minimum <= maximum <= 100000.`.
   Press Ctrl+Z: the value is 1 again and the problem is gone. Set
   `Minimum Damage` to -1: `Minimum Damage` turns red with the same rule for
   `ammunition.minimumDamage`. Press Ctrl+Z.
3. Set both fields to 0. Expected result: no problem, because ammunition that
   adds nothing is valid. Press Ctrl+Z twice.
4. Select the Iron Ore and turn on `Has Ammunition Data`. Expected result: the
   new fields show `Minimum Damage` 0 and `Maximum Damage` 0. Press Ctrl+Z.
   Expected result: the Iron Ore has no ammunition data again and the window
   has no unsaved changes.

### Client Texts And The Pseudo-Locale

The client's own labels come from the `ui` text table, as
[Client Texts](../content/README.md#client-texts) describes.

1. In the Unity Editor, choose `MMORPG > Tools > Pseudo Locale`, so the menu
   entry is checked, and start Play Mode from the LoginMenu scene. Expected
   result: every label, tab, button, field placeholder, field hint, and the
   connection line of the login screen shows with accented vowels, such as
   `Lóg Ín`, `Créáté Áccóúnt`, and `Émáíl ór úsérnámé`; so do the status
   lines `Lóggíng ín...` and `Lóggéd ín ás ...`. On the character screen,
   the title, Refresh, Log Out, the headings, the character and shard rows,
   `Éntér Wórld`, the hints, the creation page with its `Nóné` look option,
   and the summary such as `1 cháráctér  ·  1 óf 1 shárd ónlíné` show the
   same. Only the game title, which a `Temporary` panel draws, stays English.
   Join, accept a quest at Mira, and
   open the quest log (L). Expected result: every text of the quest dialog,
   the quest log, the quest tracker, and the quest messages shows with
   accented vowels, such as `Qúést Lóg`, `Áccépt`, and
   `Qúést áccéptéd: Pélts ánd Fángs`, and so does every item, actor, and quest
   text. Right-click the ground, Mira, a wolf, and a corpse. Expected result:
   `Wálk héré`, `Éxámíné`, `Áttáck`, `Lóót`, and `Córpsé óf ...` show with
   accented vowels, and so does the examine text of a corpse. Attack a wolf
   and watch the status line of the combat HUD: `Áttáckíng`, `Óút óf rángé`,
   or `Nó tárgét`, and the mana and arrow lines such as `Máná 95 / 100` and
   `Árróws 482`, show with accented vowels; the HUD's own `Health` and
   `In combat` stay English. A label that still reads as plain English is a
   literal in the code. Texts that stay English by decision are the literals
   of the `Temporary` panels, the F2 Debug menu, and the F3 Admin menu.
   A technical failure that the client finds, such as a shard that cannot be
   reached, shows the text of its code with accented vowels too; only a text
   table that cannot be read at all shows the keys of the texts.
   Open the inventory (I) and drag an item onto an equipment slot that does
   not take it, then right-click an item that is not equipment. Expected
   result: the refusal messages show with accented vowels, such as
   `Thé ítém ís nót cómpátíblé wíth thís éqúípmént slót.` and
   `Ríght-clíck éqúíps éqúípmént; drág thís ítém tó móvé ít.`
   Open the Equipment (C) and Inventory (I) windows and hover an equipped item,
   an empty equipment slot, and the hood button if it shows. Ctrl+click a stack
   and cancel the split dialog, then drag an item out of the windows and cancel
   the destroy dialog. Talk to Mira, open the Bank and Trade tabs, buy an item,
   and drop an item on the Sell slot; kill a wolf and open its corpse. Expected
   result: every window title, tab, section heading, button, tooltip line,
   carry meter label, balance, price, dialog, and message shows with accented
   vowels, such as the buttons `Lóót Áll` and `Cáncél` and the tooltip line
   `Éqúíppéd ín` followed by the slot name; titles and headings show the same
   in capitals. Only numbers and the `x` of a stack count stay as they are.
2. Choose `MMORPG > Tools > Pseudo Locale` again and restart Play Mode.
   Expected result: every text reads as plain English again.

### Messages By Code

The client shows its own text for every code that a server sends, as
[Messages](../content/README.md#messages) describes.

1. On the login screen, log in with a wrong password. Expected result: the
   status reads `The login or the password is incorrect.`, with no code after
   it.
2. Join the World with a Woodcutting Axe in the Tool slot; the Inventory Item
   Grants window gives one. Right-click an Iron Vein and choose `Mine`.
   Expected result: the interaction panel reads
   `Pickaxe required in the Tool slot.`, and the Console holds a line that
   starts with `Message [gathering_tool_required]:` and names the tool
   kind by its id. With an empty Tool slot the client refuses by itself and
   sends nothing.
3. Open the vendor at Mira and buy an item. Expected result: the trade window
   reads `Purchased.`
4. Stop Play Mode. In `content/text/messages.json`, delete the entry of
   `message/vendor_purchased`, run `dotnet run --project tools/TextTableCompiler`,
   start Play Mode, and buy an item again. Expected result: the trade window
   reads `That did not work. [vendor_purchased]`, the text for a code without a
   text of its own. Restore both files with
   `git restore content/text src/Shared/WorldData/Generated/Text`.
5. A failure that the client finds itself shows the text of its code too. Stop
   Play Mode, start it again, and log in. On the character screen, end the
   SimulationWorker process without a graceful stop, for example by closing
   its terminal window, so the list still shows the shard as online, and
   click `Enter World`. Expected result: within the 10-second realtime timeout
   the status reads the text of a realtime code, such as
   `The shard did not answer in time. Try again shortly.` or
   `The connection to the shard was lost. Try again shortly.`, with no English
   diagnostic on screen, and the Console holds a line that starts with
   `Message [realtime_timeout]:` or `Message [connection_lost]:` followed by
   the diagnostic, such as `The realtime connection closed: ConnectionFailed.`
   Then stop DirectoryService and click `Refresh`. Expected result: the status
   reads `DirectoryService at http://localhost:5000 does not answer. Is it running?
   [network_error]`, and the Console holds a line that starts with
   `[CLIENT] API request failed: network_error:` followed by Unity's own
   explanation.

### Windows, Escape, And Keys While Typing

The window manager closes one thing per Escape and keeps every key of the
interface away from a text field; see
[UI Window Manager](UNITY_CLIENT_ARCHITECTURE.md#ui-window-manager).

Before the window checks, start the local stack with `./tools/LocalStack.ps1`,
open `Assets/Scenes/LoginMenu.unity` and enter Play Mode. Check the login and
character screens, including the selected tab, masked password, character
selection and centered Social button. Check both screens at 1366 by 768
and on an ultrawide display. The landscape fills the screen without
stretching. Both selection columns fit in one frame. Select a character
and a shard. Each selected row should have an amber edge. Open New Character,
step through the look options and cancel. Check that the selected rows
remain marked. Enter a World and select a target.
Social should sit at the top right. Track an active quest. Its title,
objective marker and right-aligned count should appear below Social with
the world visible behind them. Click the ground through the objective.
The character should move. Press Enter to focus chat, then Escape. Only
focused chat should darken its backdrop. Open Social with O and check
that a presence change updates the friend label and keeps the search text.

Open Inventory with I and Ctrl+click a stack of at least two items. Click
outside the quantity dialog and press L. The dialog should stay on top and
the quest log should stay closed. Press Enter to confirm. Only the quantity
dialog should accept Enter. Cancel the carry with Escape, then press Enter
again to focus chat. Leave chat and close Inventory before continuing.

1. Join Development World 2, walk to Mira the Quartermaster, and choose `Trade`.
   Expected result: the interaction panel, Inventory, and the storage window on
   its `Trade` tab open. Press L and C. Expected result: the quest log and
   Equipment open, and the quest log, which opened after the storage window,
   draws over it where the two meet.
2. Ctrl+click a stack in the Inventory window. Expected result: the
   `SPLIT STACK` question opens over every window. Press Escape six times.
   Expected result: each press closes one thing and nothing else: the question,
   Equipment, the quest log, the storage window, Inventory, and then the
   interaction panel with Mira's interaction. The panel then shows
   `The interaction closed.`, which the seventh Escape dismisses. With no
   target left, the eighth opens the game menu. Press Escape to close it.
3. Press B and L, click the Inventory window's frame, and press Escape.
   Expected result: Inventory closes first, although the quest log opened after
   it, and the next Escape closes the quest log.
4. Press B, click into the search field, and type `ore`, then press B, I, C, L,
   F2, and F3. Expected result: every letter goes into the field as text, and no
   window or menu opens or closes. Press Escape. Expected result: the field loses
   its caret, keeps `ore`, and Inventory stays open. Press Escape again.
   Expected result: Inventory closes.
5. Press F2 and F3, then Escape twice. Expected result: the Admin menu closes,
   then the Debug menu. Right-click the ground, press F2, and press Escape.
   Expected result: the world menu closes first, and the Debug menu stays open
   until the next Escape.
6. Attack a wolf with no window open and press Escape. Expected result: the
   attack ends. Choose `Pick a spot` in the Admin menu's `Movement` tab and
   press Escape. Expected result: `Teleport cancelled.`, and the Admin menu stays
   open until the next Escape.

### Game Menu

1. Join Development World 2. Select a target, open Inventory with B and the
   quest log with L. Press Escape four times. Each press does one thing,
   in order. The log closes, Inventory closes, the target clears, and the
   game menu opens.
2. Click the ground beside the menu and press B and Tab. The character stays
   put, Inventory stays closed and no target appears. Click `Settings` and
   visit `Game`, `Interface`, `Graphics`, `Keybindings` and `Sound`. The
   heading follows the selection. Only Graphics has controls.
3. Press Escape twice. The first returns to the game menu and the second
   closes it. Open it again and double-click `Logout`. Expect one leave and
   the same countdown as in [Leave And Log Out](#leave-and-log-out). Click
   `Enter World` without signing in again.
4. Open the menu and click `Exit Game`. The player closes. In the Editor,
   Play Mode stops and the Editor stays open.

### Graphics Settings

1. [Start the stack](#start-the-stack) from the same commit as the client,
   [join a World](#join-with-the-unity-client) and open Escape -> Settings ->
   Graphics. In the Editor, screen mode and resolution follow the Game view
   and their buttons are disabled.
2. Select Low. Expect 75% render scale, Low textures and shadows, and MSAA
   off. Change the scale one step. The preset reads Custom. Switch to Sound
   and back. The draft remains. Press Escape, reopen Settings and verify the
   previous applied values and a disabled Apply button.
3. With VSync off select 60 FPS. Turn VSync on and verify that the limit is
   locked. Turn it off again and check that 60 returns. Select Low and Apply.
   Check the terrain and distant shadows. Reopen the client and join again.
   Low and 60 FPS should still be selected.
4. For display changes, close the Editor and [build the Windows player](#add-a-second-client).
   Run `src\Client\Builds\local-development\MMORPG.exe`, join a World, change
   screen mode or resolution along with the quality preset and click Apply.
   Leave the countdown alone. After 15 seconds the old display and preset
   return. Repeat with Escape and Revert for an immediate return.
5. Apply another supported resolution, click Keep changes and restart the
   player. Verify the new display and quality. Restore the original display
   and confirm it. Click Defaults and Apply to return to High, VSync off
   and Unlimited without another display prompt.

### Busy Buttons And Lost Connections

1. Double-click `Create Account`, `Create Character`, `Refresh`, `Enter World`,
   and `Leave Shard`. Expected result: only one operation starts each time, and
   the controls stay disabled until it ends.
2. Stop SimulationWorker and click `Enter World`. Expected result:
   CharacterSelect shows a structured error and loads no World scene: after a
   graceful stop the join is refused with `shard_unavailable` at once, and a worker
   that ended without one yields a realtime network or timeout error after the
   10-second realtime timeout.
3. Start SimulationWorker again, join, and click `Leave Shard`. Expected result:
   only one leave runs, CharacterSelect loads after the acknowledgement, the
   worker logs the leave and, once the body left, the end of the body, and a
   snapshot that arrives during the leave causes no `invalid_snapshot_delivery`
   error.
4. Join again and stop SimulationWorker with `Ctrl+C` while the World scene is
   open. Expect CharacterSelect with `The shard shut down. Try joining again
   in a moment.` The account stays signed in. Restart the worker and wait.
   The player stays at selection. Refresh the list, choose the shard and
   select Enter World to play. A lost line to the same runtime still follows
   [A Lost Connection](#a-lost-connection).
5. While the client shows CharacterSelect, log into the same account
   elsewhere, for example with `POST /api/accounts/login` and the body
   `{ "login": "<username>", "password": "<password>" }`, which revokes the
   client's session. Expected result: within about five seconds, or at the next
   `Refresh`, the client clears all local state and returns to
   LoginMenu, whose card reads `This account logged in from another client.`

### One Active Account Session

Needs the [second client](#add-a-second-client).

1. Join `local-shard-1` with character one in the standalone player.
2. In the Editor, log into the same account. Selecting another character is
   possible only after this login has replaced the first session.
3. Wait up to five seconds and read the standalone player's log.
4. Join `local-shard-1` with character two from the Editor.

Expected result: the standalone player is disconnected, clears its account and
shard state, and returns to LoginMenu, whose card reads `This account logged in
from another client.`, and its log has an `[AUTH]` message that the account
logged in from another client, with `account_session_replaced`. The
first character stays in the world as a body for 20 seconds after the
disconnect, as [The Body That Stays](#the-body-that-stays) describes, so step 4
is refused with the message that another character is still in the world until
the body is gone. Only the second session stays authorized, and only its
character stays connected.

## Movement And Camera

### Click To Move And The Orbit Camera

Keep the Game view focused in Development World 2.

1. Left-click the ground a few meters in front of the character. Expected
   result: a small yellow disc marks the destination. The character starts
   walking on the next simulation tick without a visible server round trip,
   turns toward its direction of travel, stops on the disc, and the disc
   disappears.
2. From the spawn, click the ground behind the service hall north of Mira, so
   that the straight line crosses the hall, and watch the Debug menu's
   `Movement` tab. Expected result: the character walks around the hall, never
   into it. The tab shows the path, the current waypoint, and the latest plan
   with its search nodes and milliseconds, and frames do not stall while it
   plans.
3. Click the roof of the service hall. Expected result: the character walks to
   the closest reachable point beside the hall and stops there.
4. Click a new spot while the character walks. Expected result: the new click
   replaces the route at once.
5. Left-click the ground a few meters ahead and keep the button down, then move
   the pointer in a wide arc around the character, over Mira, and over the
   Debug menu, and release it. Expected result: the character keeps walking
   toward the ground under the pointer and turns with it, the yellow disc
   follows the pointer, and the path id in the `Movement` tab rises about ten
   times a second while the pointer moves. Over Mira it walks on instead of
   talking, over the menu it keeps its route, and after the release it walks
   to the last disc and stops. Hold the button with the pointer still a few
   meters ahead of the character. Expected result: it keeps walking, because
   the camera follows it and the ground under the pointer moves ahead.
6. Drag with the middle mouse button, then hold each arrow key. Expected result:
   dragging turns and tilts the camera around the character, left and right
   turn it, up and down tilt it, and the tilt stops at 10 and 80 degrees. Open
   the inventory, click its search field, type a word, and hold the left and
   right arrow keys. Expected result: the caret moves through the word and the
   camera stays still; after Escape the arrow keys turn the camera again.
7. Scroll the mouse wheel both ways. Expected result: each notch zooms by about
   15 percent between 0.6 and 10 meters, and the zoom eases instead of jumping.
   Fully zoomed in, the camera stays about 30 centimeters from the head and the
   shoulders at every tilt.
8. Walk so that the service hall stands between the character and the camera.
   Expected result: the camera moves in front of the hall at once and eases
   back out afterwards. The service hall is solid; buildings that open are in
   [Buildings That Open](#buildings-that-open).
9. At the camera's start height and distance, stand with each of these between
   the character and the camera: a tree trunk, such as the meadow tree at
   `(-24, 0, -78)`, the posts of the `MIRA` sign at `(-6, 0, 3)`, a quarry
   boulder at `(96, 1, -90)`, and a full cover block of the combat range at
   `(92, 2, -8)` and its low cover at `(100, 0.5, 12)`. Expected result: the
   camera keeps its distance and the thing stands in front of the character,
   with the character's dark silhouette on it where it hides the character.
   Then do the same behind the town wall, the quarry's south wall at
   `(96, 2.5, -118)`, a rock of the Alpha lair around `(-160, 0, -160)`, and a
   hill of the highlands terrain. Expected result: the camera moves in front of
   each at once, as before, and eases back out afterwards.
10. With the Debug menu open, click and scroll on it. Expected result: the
    character does not move and the camera does not zoom.
11. Hover Mira the Quartermaster, then left-click her from more than three
    meters away and keep the button down. Expected result: `Talk-to Mira the
    Quartermaster / 9 more options` appears next to the pointer. The character
    walks to about 2.5 meters from her and stops, and her interaction panel
    opens; moving the pointer while holding does not steer it.
12. Press Escape. Expected result: the interaction closes.

Throughout, the cursor stays visible and free. WASD, Shift, Space, F1, and E do
nothing, and the right mouse button opens the [world menu](#world-menu). The
`Movement` tab reports no hard snaps, the latest position correction stays near
zero while the character walks, and the SimulationWorker terminal shows no
`unknown_movement_path` or `invalid_movement_input` error.

### The Movement Course

The movement course north of the town tests every limit of the shared
movement simulation. Each station has a sign and floor labels, and
[Development Worlds](DEVELOPMENT_WORLDS.md#movement-course) lists what each one
must show. Bright green marks a test the character gets through and bright red
one it must not get through.

1. Confirm that the Debug menu's `Movement` tab shows `Server authoritative with
   client prediction` and the `Network` tab an increasing observed server tick.
2. Click spots far apart, and click a new spot to change direction sharply
   while the character walks.
3. Walk through the town's north gate to the course. Click the top of each step
   pad and each slope pad, the far side of the wall with the gaps, the platform
   at the top of the stairs and then the ground below its ledge, and both ends
   of the bridge.
4. Click a spot halfway up a walkable slope and wait at least three seconds
   there.
5. Click beyond the World's boundary wall.
6. Watch the Unity Console and the SimulationWorker terminal while moving for
   at least 30 seconds, then stop SimulationWorker while the character moves.

Expected result:

- Input stays responsive, because the client predicts the same fixed-step rules
  as SimulationWorker. The server tick rises steadily, snapshots acknowledge
  input without protocol errors, and normal snapshots cause no repeated large
  snaps on flat ground, slopes, or steps.
- The character gets through every green test and through no red one. Routes
  lead around walls and through the gaps that are wide enough, and they take
  the stairs instead of stepping off the ledge.
- Steps and short drops change height smoothly instead of snapping the
  rendered character or the camera to each step.
- The character walks down the stairs at the same speed as up them and as on
  flat ground, without darting forward at each step.
- Standing on the slope leaves the character still, and its feet stay on the
  slope surface while it moves and while it stands.
- A route against the boundary ends at the closest reachable point, and a route
  that collision blocks ends after half a second instead of pushing against the
  wall.
- Stopping SimulationWorker clears the simulation session and returns the
  client to CharacterSelect.

A client whose baked World data or compiled movement rules differ from those of
the worker, such as an old standalone build, refuses to start movement and
reports a collision or simulation revision error.

### Buildings That Open

The test house stands about 16 m east of the spawn in Development World 2, with
its door facing the spawn, and a town guard stands on its upper floor;
[Town](DEVELOPMENT_WORLDS.md#town) gives the positions and
[Buildings](GAME_FEATURES.md#buildings) the behavior.

1. From the spawn, walk straight toward the door of the test house with the
   camera behind the character, and through the door into its first room.
   Expected result: about 3 m before the door wall, and before the character
   reaches the door, the roof and the upper storey fade away within about 0.2
   seconds and the door wall drops to its base, so the room, the stairs, and
   the partition show from above. The light and the shadows inside the room
   stay as they were, and the guard upstairs is not visible.
2. Turn the camera slowly all the way around with the arrow keys. Expected
   result: the outer walls that face the camera drop to a 0.3 m base and the
   walls on the far side stand, so with the camera over a corner the two walls
   on its side are cut, like a doll's house. As the camera passes a corner, the
   cut moves on to the next wall. The partition is cut while it lies between the
   camera and the character seen from above. The roof and the upper storey stay
   hidden throughout.
3. Click the middle of the front door so the character stands in its frame, then
   turn the camera a full turn with the arrow keys, once at the default pitch
   and once at the lowest. Expected result: the door wall is cut down to its
   base the whole time, also while the camera looks along the wall from inside,
   and the camera never jumps in to the character. Step one meter into the room
   and the door wall stands again while the camera is inside.
4. Click the floor of the far room, beyond the partition, where the hidden roof
   would be under the pointer, and then the floor behind a cut wall. Expected
   result: the character walks to each spot, because the clicks pass the hidden
   roof and the cut wall. A wall standing at full height still takes a click.
5. Hover the spot above the first room where the guard stands upstairs, then
   right-click it. Expected result: no name and no option of the guard appear,
   and the click acts on what shows under the pointer, such as `Walk here` on
   the floor.
6. Walk through the partition's doorway and up the stairs. Expected result:
   about halfway up, once the feet are 1.5 m below the upper floor, the upper
   storey fades in with the guard on it, while the ground floor stays, so the
   floor the stairs lead to shows before the character arrives. The roof stays
   hidden, and the walls of both storeys on the camera's side drop to their
   base. Click the upper floor while the character is still on the stairs: it
   walks up there. Walking back down, the upper storey stays until the feet are
   more than one step below its floor, then fades away with the guard and stays
   hidden all the way down, without flickering back.
7. Walk out of the house through the door toward the plaza at the default
   pitch, with the camera behind the character, over the house. Expected
   result: the camera stays at its distance through the door and outside, and
   never jumps in to the character. The house stays open while the camera
   looks across it and while the character is within 4 m of it, and once the
   camera's line is clear of the house, about 8 m west of the door, the roof,
   the upper storey, and every wall fade back, and the guard shows on the
   upper floor again where the camera can see it.
8. Walk around to the north side of the house, about 2 m from its wall, and
   walk along the wall with the camera south of the character, so the house
   stands between them, and then with the camera north of the character.
   Expected result: the house is open either way, because the character is
   near it, and the camera stays at its distance. With the camera south the
   walls on the camera's side drop to their base; with the camera north the
   north wall beside the character drops to its base, since the camera is
   beyond its face. Walk north, away from the house, with the camera behind
   the character: the house closes and fades back about 4 m from the wall.
9. Walk into the open house in the southwest corner of the town through its
   east doorway, and under the arcade's roof in the northeast. Expected result:
   in the open house the roof fades and the walls on the camera's side drop to
   their base; under the arcade the roof fades and the four pillars stay. Both
   open about 3 m before the character reaches them and come back once it is
   more than 4 m away.
10. Walk to the pilot keep in the northwest corner of the town, the building
    from Blender, and look at it from the square, more than 4 m from its walls,
    with the camera behind the character. Expected result: the keep stands
    closed, a stone keep with an
    angled corner, a round tower with a cone roof, and the `KEEP` sign east of
    the gate, and the camera stays at its distance. Its walls show painted
    stone blocks in courses over a dark base course, which run unbroken from
    the gate wall around the tower and repeat without a smeared or stretched
    edge; the roofs show rows of blue slates that run on around the cone
    without a seam between its facets.
11. Walk straight toward the gate with the camera behind the character, then
    through the gate into the hall, and turn the camera a full turn at a pitch
    of about 40 degrees. Expected result: about 3 m before the gate wall, within
    about 0.2 seconds, the roof, the upper floor, and the tower above the
    ground floor fade away and the gate wall drops to its base; the
    outer walls and the tower pieces on the camera's side drop to their dark
    base and the far ones stand, and the partition to the west room is cut while
    it lies between the camera and the character. The table, the benches, and
    the stairs stay. A fading wall keeps its stones while it fades, a cut
    wall's top shows one row of stones, and the floor shows its boards.
12. Walk through the partition's doorway into the west room and out through the
    postern in the angled wall, with the camera behind the character. Expected
    result: the camera stays at its distance through the postern and outside,
    and the keep closes and fades back once the character is more than 4 m
    from it and the camera's line is clear of it.
13. From the hall, click the middle of the upper floor, then the top step of the
    curved stairs in the tower, and then the floor of the tower's top room.
    Expected result: the character walks up the straight stairs and past the
    railing's end onto the upper floor without stopping, then through the tower
    door and up the curved stairs along the tower wall without stopping, and
    into the top room at 7.2 m. With the camera at either end of the straight
    stairs, the upper floor fades in from the seventh step, about 1.5 m below
    the floor, and the whole character shows in the stair well; on the curved
    stairs the top room fades in from the seventh step as well; in both the
    tower's cone roof stays hidden. Walk up the straight stairs again with the
    camera on the gate side, looking across the upper floor at the stairs.
    Expected result: the upper floor stays hidden while it would lie between
    the camera and the character, so the character stays in view, and it fades
    in from the tenth step, with the head and the upper body above the stair's
    rail. Stop on the seventh step with the camera at an end of the stairs and
    turn the camera slowly to the gate side. Expected result: the upper floor
    fades out once, partway through the turn, and stays hidden without
    flickering; the camera stays at its distance throughout.
14. Stand in the square before the gate, more than 4 m from it, with the camera
    behind the character, then walk into the hall and turn the camera until the
    gate wall is cut.
    Expected result: outside, the torch east of the gate lights the wall around
    the gate warm, with the stones still readable and no wall blown out to
    white. Inside, the lantern lights the hall near the gate and the
    candle on the hall table glows with a small warm light around the table.
    While the gate wall is cut, the torch and the lantern go out and the
    table candle's light stays; when the wall stands again, both shine again.
15. With the character in the hall, where the upper floor and the tower top
    room are hidden, look at the hall floor below the stand and the tower table.
    Expected result: no light of their candles reaches the hall, since a hidden
    storey's lights are out. Walk up the straight stairs: as the upper floor
    fades in, the candle on the stand fades in with it, glowing through the fade
    and not popping in after it, and its light shines on the stand. Walking back
    down, the candle fades away with the storey.

Throughout, the camera is not pulled in by a hidden roof, a cut wall, or a
storey that shows early on a stair, and the
character walks into, through, and out of the house as it does outdoors. At
the lowest pitch the stairs still pull the camera in, as the limits of
[Building Cutaway](UNITY_CLIENT_ARCHITECTURE.md#building-cutaway) say, and the
camera passes the sign posts in front of the house.

### Rooms Behind An Opening

The client loads an underground room before the character reaches it, as
[Room lifetime](UNITY_CLIENT_ARCHITECTURE.md#places-and-transitions) describes.
Needs the stack, a character in `Local Shard 1` and the Unity Editor.

1. In Play Mode, find the object with `PlaceTransitionPresenter` in the
   Hierarchy. At the spawn it has no child `UndergroundRoom`.
2. Walk toward the quarry's mine mouth at (115, 0, -90). About 30 m from it an
   inactive `UndergroundRoom` with the mine appears. The first time the Editor
   reads the room's assets in one long frame, which a built client loads in the
   background. Walk away and back, and it appears without a hitch.
3. Walk in. The picture fades to black and back without staying black, and the
   same object is now active.
4. Walk out again. It is inactive and stays while you are near. Walk 40 m away
   and it is gone.
5. In the keep's upper cellar, expect two: the upper cellar, active, and the
   lower one, inactive. Go down the stair and they change places.

### Merged Room Meshes

What a cut never hides in an underground room is drawn by a few large meshes, as
[Underground Room Authoring](DEVELOPMENT_WORLDS.md#underground-room-authoring)
describes. Needs the stack, a character in `Local Shard 1` and the Unity Editor.

1. In Play Mode, walk into the mine at (115, 0, -90) with the Game view's
   Statistics open. Expect about 1,100 draw calls inside the mouth.
2. Turn the camera once around the character. The upper part of each wall
   toward the camera fades out with the rock on it, its base and the floor
   stay, and it comes back when the camera has passed.
3. Look at the floor, the bases of the walls and the torches' light. There is
   no seam, no jump in the light and no missing piece at the squares' edges.
4. In Meadow Rift, click the rocks at the water's edge and try to walk through
   them. They look as before and still stop the character.

### The Keep's Cellar

The pilot keep's cellar stair leads to its upper cellar, and a stair down there
to the lower cellar, both underground rooms built of the masonry kit;
[Underground Area](DEVELOPMENT_WORLDS.md#underground-area) gives the positions.
Needs the stack and a character in `Local Shard 1`. For step 8 add a second
client, as [Add A Second Client](#add-a-second-client) describes, and let its
character stand in the keep's room east of the hall, the one with the chest.

1. Walk through the keep's gate and the hall's partition doorway into the room
   east of the hall, and right-click the stone stair that descends through its
   floor along the east wall. Choose `Examine`, then right-click its stone curb,
   a lower step, and the black end below the floor in turn and close each menu.
2. Left-click the stair's top step, and watch the screen and the HUD.
3. In the upper cellar, click around the storeroom, onto the barrels, the
   crates, the table, the stool, and a torch stand, then click beyond each wall.
   Turn the camera with the middle mouse button once around the room, slowly,
   and at each side click the floor just inside the wall nearest the camera.
4. Stand in the storeroom close to the wall across the room, turn the camera
   until it looks at the character through that wall from the east part, and
   click the floor of the storeroom beside the character. Then walk through the
   arched gateway in that wall into the east part.
   Right-click the stair down in the floor of the east part's south-east corner
   and choose `Examine`, then right-click its curb, a lower step, and a black
   side of the well in turn and close each menu, and finally left-click any
   step that the camera shows.
5. In the lower cellar, walk between the pillars to the raised part at the east
   end and up its stair to the altar. Walk back down, and click the top of the
   raised part's edge south of the stair from below it.
6. Right-click the first step of the stair in the lower cellar's north wall,
   then left-click it.
7. In the upper cellar, right-click the middle of the stair in its north wall,
   then left-click it.
8. With the second client watching, walk down the keep's cellar stair again.
9. Walk down the stair in the upper cellar's floor into the lower cellar, press
   F2, click `Leave Shard`, wait at least 25 seconds, and click `Enter World`
   again. Then walk up both stairs back to the keep.

Expected result:

- In step 1 the menu shows `Climb down the stairs` first, then `Walk here` and
  `Examine`, and `Examine` writes `Stairs that lead down into the dark.` in the
  game messages. The menus on the curb, the lower step, and the black end also
  show `Climb down the stairs` first. No ground shows over the steps, and
  outside the keep, in line with the stair to its south and north, the
  ground's grid runs on unbroken across the lines where the World's ground is
  split around the stair's hole.
- In step 2 the character walks onto the stair from its open south side, never
  over the curb, and down the steps, and the stair ends in black. On the two
  lowest steps the picture fades to black within a quarter of a second while
  the HUD stays readable, and fades in on the stone-flagged floor of a room of
  masonry walls just south of a stone stair that leads up out of the room's
  north-west corner, the character facing into the room and the camera at the
  same angle behind it as before. The picture never shows the keep and the
  cellar mixed, and never jumps without the black. The cellar is dark: a black
  background, a faint cool light from straight above with the character's
  shadow below it, and a faint warm light around the character. Two torches on
  iron stands and a candle on the table light the storeroom warmly, and a third
  torch stands in the east part beside the stair down. The black fog starts 35 m away, beyond the small
  room.
- In step 3 the character walks anywhere on the floor between the furniture,
  and a click on a barrel, a crate, the table, the stool, or a torch stand
  walks it beside it, never onto it. A click beyond a far wall walks it to the
  wall and stops, and a click beyond the wall nearest the camera, where no floor
  lies, does not move it. The camera passes through the walls instead of being
  pulled in front of them. From every side the walls stand whole with their
  stone faces and dark copings, apart from the walls whose backs face the
  camera: those are cut down to their dark base, 0.3 m high, together with the
  posts at their ends, so the whole floor shows, with the dark beyond its edge
  on the camera's side. While the camera turns, a cut wall fades back up a
  second after the camera no longer looks at its back, and the next one fades
  down at once; nothing else fades or drops. The stone of each wall
  runs on from piece to piece without a seam. A click on the floor just inside
  the cut wall, over its base, walks the character there.
- In step 4 the part of the wall across the room that stands between the
  camera and the character is cut down to its base while it stands in the
  camera's way, and comes back when the camera turns away; the click on the
  storeroom's floor behind it walks the character there. The character passes
  under the gateway's arch between the two open iron gate leaves.
  The menu on the stair down shows `Climb down the stairs` first and
  `Examine` says `Stairs that lead down into the dark.`; the menus on the
  curb, the lower step, and the black side also show `Climb down the stairs`
  first, never only `Walk here`. The left click on any step walks the
  character to the well's north end and down the steps, never over a curb; the
  well's sides below the floor are black. On the three lowest steps the picture
  fades to black and fades in on the lower cellar's floor just south of its
  stair, facing into the crypt.
- In step 5 the character walks up the stair onto the raised part, 1 m above
  the floor, and the click on the edge beside it walks it up the stair instead,
  or stops it below the edge; it never climbs the edge. The edge is a stone face
  as high as the raised part, and nothing shows under the raised part from any
  side. Two torches light the lower part, past the tombs and the two pillars,
  and a third torch and the altar's own light the raised part.
- In step 6 the menu shows `Climb up the stairs` first. The left click walks
  the character up the stair between its cheeks; the picture fades to black and
  fades in with the character in the upper cellar north of the stair down,
  facing away from it.
- In step 7 the menu shows `Climb up the stairs` first and `Examine` says
  `Stairs that lead up into the dark.`. The left click walks the character up
  the stair; the picture fades to black, and fades in with the character in the
  keep just south of the cellar stair's head, facing away from it, in the
  current surface light. It never steps from the stair onto a cheek or a wall top, and no
  black panel stands over the stair's top or its cheeks.
- In step 8 the second client sees the first character walk down the stair and
  vanish on its lowest steps, and does not see it in the cellar, and its own
  picture does not fade. When the first comes back up the cellar's stair, the
  second client sees it appear south of the keep's cellar stair.
- In step 9 the character enters in the lower cellar where it left, not at the
  spawn, without a fade of its own but in the cellar's darkness, and both
  stairs still lead back to the keep.

### The Mine

The mine mouth in the quarry's east rock wall leads into the mine, an
underground room built of the cave kit, and a shaft in its far north-east part
leads up to the surface;
[The Mine](DEVELOPMENT_WORLDS.md#the-mine) gives the map and the positions.
Needs the stack and a character in `Local Shard 1`.

1. Walk to the quarry south-east of the town and right-click the timber frame
   against the inner face of its east rock wall. Choose `Examine`, then
   left-click the frame.
2. In the mine, right-click the frame behind the character and close the menu.
   Walk the lit passage south to the hall. On the way, turn the camera to look
   along a rock wall from both ends, and stand so that a wall stands between
   the camera and the character.
3. In the hall, walk between its four pillars and stand so that a pillar stands
   between the camera and the character. Then click the floor of the passage
   behind a cut wall, and the top of the rock beside the hall.
4. Walk up the ramp along the hall's east wall onto the ledge, then click the
   hall's floor below the ledge's edge. Walk back up to the ledge's west end
   and click the top of the rock south-west of it, beyond the hall's west wall,
   then the hall's floor just inside that wall.
5. Walk toward a Frostwolf in the hall until it attacks, then run back along
   the passage to the entry, left-click its frame, and go back in through the
   mine mouth.
6. From the hall's east side walk the dark passage east and north up the climb,
   round the sharp bend, and over the bridge. On the way, click into the chasm
   beside the bridge from both rims, and click beyond the bridge's rails.
7. Walk back to the climb's foot and south down the drift to its room with the
   five Iron Veins.
8. Let the wolves of the hall kill the character, and wait for the respawn.
9. Go back in through the mine mouth, past the wolves, over the bridge, and
   north to the shaft's room. Right-click the ladder in the frame at its north
   wall, choose `Examine`, then left-click the ladder.
10. On the surface, right-click the black square with the ladder's top, choose
    `Examine`, then left-click it.

Expected result:

- In step 1 the menu shows `Enter the passage` first, and `Examine` writes
  `A timber frame in the rock. A passage leads into the dark.`. The character
  walks into the frame's black niche, the picture fades to black and fades in with
  the character in the mine 1.5 m in front of the cave kit's timber frame,
  facing into the mine. The mine is dark beyond the torches, its floor worn
  stone, its walls painted rock about 2.5 m high with an open top, so the
  camera sees over them to the floor beyond. Everything beyond the walls is
  black.
- In step 2 the menu shows `Go through the passage` first. Torches on iron
  stands light the entry, the passage, and the hall, and timber sets stand across the
  passages, their posts at the walls. Seen along its length a rock wall shows
  whole, or cut down to its base piece by piece where it stands between the
  camera and the character, with its posts; it never breaks into shards or
  shows gaps between its pieces. A wall between the camera and the character
  is cut down to its base.
- In step 3 a pillar between the camera and the character is cut down to its
  foot. The click on the floor behind a cut wall walks the character there. A
  click on the top of the rock walks the character on the floor, never onto
  the rock.
- In step 4 the character walks up the ramp onto the ledge, 2.5 m above the
  hall's floor. The wall beside the ramp leans with it, without posts or steps
  along it. The click below the ledge's edge walks it back down the ramp,
  never over the edge. The click on the rock beyond the hall's west wall, whose
  top lies level with the ledge, never puts the character on that wall's top
  or behind it, and the click on the hall's floor inside that wall walks it
  there down the ramp.
- In step 5 the wolf follows at most 30 m from its spawn, never through the
  frame, then gives up and walks back to its place in the hall. The character
  comes out in the quarry west of the mouth, facing west. Back in the mine the
  wolf stands in the hall again, and no wolf stands within 20 m of the entry's
  arrival.
- In step 6 the climb, the bend, the bridge, and the passages beyond have no
  torches and are dark but for the light around the character. The floor rises
  5 m without a step. The chasm is open to its black bottom, and the timber
  bridge between the curbs on its rims reaches from rim to rim. The character
  crosses the chasm on the bridge. A click into the chasm walks the character
  to the curb on the rim and stops, or around over the bridge; a click beyond a
  rail stops it at the rail. It never enters the chasm.
- In step 7 the floor falls 2 m into the drift's room, which is dark, and the
  five Iron Veins stand on its flat floor.
- In step 8 the character respawns at the World spawn in the town, as after any
  death.
- In step 9 the menu shows `Climb up the ladder` first, and `Examine` says
  `A ladder that leads up a shaft to daylight.`. The character walks into the
  frame, and the picture fades in with the character on the surface in the
  World's south-east corner, north of the black square, facing north, in
  the current surface light.
- In step 10 the menu shows `Climb down the ladder` first, and `Examine` says
  `A ladder in a shaft that leads down into the dark.`. The character walks
  onto the square from its open north side, past the timber curb on its other
  sides, and fades in in the shaft's room 1.5 m in front of the ladder, facing
  away from it.

### The Root Cellar

A hatch in the town, north of the open house, leads down a shaft into the root
cellar, an underground room built of the cave kit from its room map and
`world.json` alone. A timber frame in its store leads out only, to a boarded
mouth outside the town's west wall, and a pit in the town's south-east part
leads in only;
[The Root Cellar](DEVELOPMENT_WORLDS.md#the-root-cellar) gives the map and the
positions. Needs the stack and a character in `Local Shard 1`, with a client
and a SimulationWorker of the same build: the bake that added the frame and
the pit gave Development World 2 a new collision revision, so a character's
saved position from before resets to the spawn once.

1. From the spawn, walk 22 m west to the black square with a ladder's top just
   north of the open house. Right-click it, choose `Examine`, then left-click
   it. In the root cellar, right-click the ladder in the frame behind the
   character and close the menu. Walk east down the ramp from the landing into
   the store, round its pillar, and into the alcove at its south-west corner;
   on the way, stand so that a wall stands between the camera and the
   character. Walk back up the ramp to the landing, right-click the ladder,
   choose `Examine`, then left-click it.
2. Go down the hatch again, walk down the ramp into the store, right-click the
   timber frame in its east wall, choose `Examine`, then left-click it.
3. Right-click the boarded mouth in front of the character and choose
   `Examine`. Then walk straight at the boards, and left-click the mouth.
4. Walk around the town's walls into the town and to the black square with a
   curb in its south-east part, about 12 m east and 16 m south of the spawn.
   Right-click it, choose `Examine`, then left-click it.
5. Where the character landed, look for a way up: walk around the alcove and
   right-click its floor and walls.

Expected result:

- In step 1 the hatch works both ways as before. Its menu shows `Climb down
  the ladder` first, and `Examine` says `A ladder in a shaft that leads down
  into the dark.`. The square has a timber curb on its west, south, and east
  sides and a low sill on its open north side. The character walks onto the
  square from the north, past the curb, the picture fades to black and fades
  in with the character on the landing 1.5 m in front of the ladder's frame,
  facing away from it. The root cellar is dark beyond its two torches, its
  walls painted rock about 2.5 m high with an open top. Everything beyond the
  walls is black. The ladder's menu shows `Climb up the ladder` first. The
  ramp falls 1 m from the landing to the store's floor without a step, and the
  wall beside it leans with it, without posts or steps along it. The pillar
  collides, and a torch on an iron stand lights each end of the room. A wall
  between the camera and the character is cut down to its base, and the
  diagonal wall closes the alcove's corner. Going up, `Examine` says `A ladder
  that leads up a shaft to daylight.`; the character walks into the frame, and
  the picture fades in with the character on the surface north of the black
  square, facing north, in the current surface light, about 22 m west of the spawn.
- In step 2 the frame stands one cell north of the store's east torch. Its menu
  shows `Go through the passage` first, and `Examine` says `A timber frame in
  the rock. A passage leads out.`. The character walks into the frame's black
  niche, the picture fades to black and fades in with the character outside
  the town's west wall, in the current surface light, about 3 m west of a boarded mouth in a
  rock outcrop against the wall, facing away from it.
- In step 3 the menu shows `Walk here` and `Examine` and no option that leads
  through. `Examine` says `Boards nailed across a timber frame in the rock. It
  only opens from the inside.`. Walking against the boards stops the character
  at them; the left click walks it to the boards and no further, and nothing
  fades.
- In step 4 the square has a curb on its west, south, and east sides and a low
  sill on its open north side, without a ladder. The menu shows `Jump down`
  first, and `Examine` says `A pit in the ground that drops into the dark.
  There is no climbing back up.`. The character walks onto the square from the
  north, the picture fades to black and fades in with the character in the
  store's alcove, facing east toward the store.
- In step 5 there is no way up where the character landed: no ladder, no
  opening, and no menu but `Walk here` on the alcove's floor and walls. The
  ladder in the landing and the timber frame in the store lead out.

### The Waterside Cave

A timber frame at the foot of the waterside plateau's east side leads into the
waterside cave, an underground room of the cave kit whose map gives it water:
a river from a spring pool to a lake, a ford, a bridge, an island, a beach, a
terrace with a pond and a brook that falls into the spring pool, water that
pours into the pond out of the north wall, and a mouth in the south wall
through which the lake drains;
[The Waterside Cave](DEVELOPMENT_WORLDS.md#the-waterside-cave) gives the map
and the positions. Needs the stack and a character in `Local Shard 1`, with a
client and a SimulationWorker of the same build: the bakes that added the cave
and then its water walls each gave Development World 2 a new collision
revision, so a character's saved position from before resets to the spawn
once. Open the Debug menu with F2 and keep its `Overview` tab in view.

1. From the town's north gate walk west to the `WATERSIDE` sign at
   `(-60, 0, 60)`, then about 70 m north along the foot of the plateau's east
   side to the timber frame in a rock outcrop at `(-63.5, 0, 130)`, facing
   east. Right-click it, choose `Examine`, then left-click it.
2. In the cave, right-click the frame behind the character and close the menu.
   Walk east to the river's west bank, then click the river's water just
   beyond the curb in front of the character. Walk north along the bank and
   click the spring pool's water just beyond the curb on its west side.
3. Click the floor east of the river, near the torch on the cave's east wall.
   On the way, stop on the bridge's deck and click the river's water just
   beyond its north rail and then beyond its south rail. Then, from the
   river's east bank north of the bridge, look along the river below the
   bridge with the camera pitched low.
4. Walk back over the ford to the floor between the river and the lake and
   click the lake's water just beyond the curb on its shore. Then walk to the
   top of the beach on the lake's west shore, click the water about 2.5 m east
   of the dry floor, and then about 2 m further east.
5. Click the island in the lake.
6. Walk up the ramp in the east onto the terrace, wade through the pond at its
   north side, and walk west along the brook to its lip. On the way, stop in
   the pond and look at its north wall, first from the south, then with the
   camera turned to look at the character from the north, so the cutaway cuts
   that wall down. Look down at the waterfall into the spring pool, then click
   the spring pool from the terrace's edge.
7. Turn the camera to look along the river where it leaves the spring pool and
   where it flows into the lake, and along the brook where it leaves the pond.
   Then turn on `Collision around you` near the ford.
8. Turn `Collision around you` off, walk onto the island, and look south-east
   across the lake at the cave's south wall, then turn the camera to look at
   the character from the south, so the cutaway cuts that wall down.
9. Walk onto the bridge's east end at `(405, 2.5, 1443)`, click the bank north
   of it at `(405, 2.5, 1447)`, below the terrace, and then click the floor east
   of the bridge.

Expected result:

- In step 1 the menu shows `Enter the passage` first, and `Examine` writes
  `A timber frame in the rock. A passage leads into the dark.`. The character
  walks into the frame's black niche, the picture fades to black and fades in
  with the character in the cave 1.5 m in front of its timber frame, facing
  east into the cave. The cave is dark beyond its torches, its walls painted
  rock about 2.5 m high with an open top.
- In step 2 the frame's menu shows `Go through the passage` first. Every bank
  beside the deep water is lined with a curb of rough stones. The click into
  the river walks the character to the curb on its bank and stops there,
  without wading, and so does the click into the spring pool; the character
  never stands in water.
- In step 3 the route goes up a short ramp onto the bridge's west end, over
  the bridge between its rails, and down a ramp off its east end, the shorter
  of the two ways across; `Water depth` says `Not in water` all the way. The
  clicks beyond the rails never take the character off the deck into the
  water. The bridge's beams stand
  clear above the water, and the river runs on below the bridge, with room
  for a character in it to walk below the deck.
- In step 4 the way back over the ford goes down the ford's ramp into the
  water and over its sill. On the sill `Water depth` shows about `0.65 m` and
  `wading at 60 % speed`, and the character visibly slows down; it never
  enters the deep water beside the sill. The click into the lake stops the
  character at the curb on the shore. Down the beach the water rises up the
  character's legs: after the
  first click `Water depth` shows about `0.6 m`, wading at 60 % speed, after
  the second about `1.1 m`, still wading; a few decimeters further out the
  water is too deep to enter.
- In step 5 the route goes over the ford to the east floor and from there over
  the island's sill, waded at 60 % speed, onto the dry island.
- In step 6 the pond is waded at 60 % speed, and the brook is about 0.15 m
  deep and walked at full speed. High in the pond's north wall, east of the
  brook, a mouth of stone with black behind it pours a narrow sheet of water
  off its stone lip, about 2.3 m down into the pond, which foams and churns
  where it lands, about 1 m out from the wall. When the cutaway cuts the wall
  down, the mouth goes with it, but the falling water stays in view. The
  brook flows west and foams before its
  lip, falls 1.5 m as a curved body of water into the spring pool, and the
  pool foams and churns where it lands, with white water and mist. The click
  into the spring pool stops the character at the curb on the terrace's edge.
- In step 7 the water flows from the spring pool along the river into the
  lake, slower along its banks, and foams over the ford. Where the river meets
  the spring pool and the lake and where the brook meets the pond, the water
  runs on without an edge, a step in color, or a darker patch. The collision
  view draws the water surfaces in blue and the deep water edges as pink walls
  along the deep parts of the river, the lake, and the spring pool.
- In step 8 a low mouth of rough stones, about 1.4 m wide, stands in the south
  wall south-east of the island, black between its stones from below the
  water up to its head, about 1.2 m above the water. Within about 3 m of it
  the lake's surface draws toward the mouth, faster as it nears it, and foams
  white along it; the rest of the lake lies still. When the cutaway cuts the
  wall down, the mouth's foot still shows at the water.
- In step 9 the character walks from the bridge's end onto the bank without a
  step and back out the same way. A character that fell onto that bank from the
  terrace could once not leave it.

### Meadow Rift

In the Hierarchy, search for `t:RoomCutaway` during the walk below. Expect
none on the surface far from every opening, Meadow Rift active underground
and none again 40 m from its openings. Repeat at a different entrance such as
the keep cellar. Walk down another level and back up. After each fade only the
current room is active, and at most one more waits inactive.
Try leaving the game inside a room and rejoining. The first visible frame
must have its floor, walls and water in place.

Start the [local services](LOCAL_DEVELOPMENT.md#backend-services), open
`Assets/Scenes/LoginMenu.unity` in the Unity Editor, enter Play Mode and
join Local Shard 1 in Development World 2. Coordinates below are X, Y, Z.

1. Walk into the north-facing mouth at `(44, 0, -126)`. Expect the fade to
   reveal the west entry at `(5.5, 2, 1717)` with cooler light and closer
   fog. Turn the camera behind the near wall and click the floor through it.
   The near ridges disappear with the wall, the base stays and the far
   rocks vary in height. Look for continuous shadows at their feet. The
   crest should carry across the diagonal corners as you rotate the camera.
2. Go north up the ramps, cross the chasm at `(25, 4, 1741)` and walk
   across the shallow spring. Look down at the waterfall from the east.
3. Return to the main floor. Cross at `(43, 2.5, 1721)` on dry boards,
   then at `(43, 1, 1711)` in water. Expect wading only in the latter.
   The deeper water beside the ford stops the character.
   Check that the rocky lip tracks the deep bank and leaves the ford open.
   The wet strip and waterline should run smoothly across floor chunks.
4. From the east landing at `(82.5, 2, 1721)`, click the overlook at
   `(63, 4, 1693)`. Expect the character to climb the ramp without catching
   on its side. Walk back to the shaft at `(84, 2, 1721)` and use it. Expect
   daylight or the current night lighting at `(110, 0, -147)`. Reenter
   through the hatch and leave through the western frame to check both
   reverse journeys.
5. Enter the quarry mine through the hatch at `(165, 0, -165)`. Walk from
   `(415, 7, 1115)` to `(415, 7, 1087)` and back. The passage bends east
   around rock near `(419, 7, 1095)`. The visible wall should match the
   bend the character walks around.
6. In the mine's hall, walk back and forth past the four pillars without
   turning the camera, so each pillar passes between the camera and the
   character. Expect a pillar to drop as it comes in the way and to come back
   once, a second after it left. No pillar or wall drops and comes back at once.
   The Frostwolves there attack, so bring a character that survives them.
7. In the rift, click the shore below the overlook at `(55, 2, 1689)`, then the
   main floor north of it. Expect the character to walk there and back. A
   character that fell onto that shore from the overlook could once not leave it.
8. Stand at `(20, 2, 1726)` and at `(66, 2, 1700)` and turn the camera once
   around the character. Expect dark stone inside every rock whose walls are cut,
   clearly darker than the floor, and at the rift's outer walls stone that fades
   to black without an edge. No black hole shows in or beside a rock. Look down
   into the chasm at `(25, 4, 1741)`: it alone is black. A click on the dark
   stone still walks the character toward the floor behind or beside it.

To check editing, exit Play Mode and toggle `roundCorners` in
`content/worlds/development-world-2/rooms/meadow-rift.json`. Use
`MMORPG > Tools > Development Worlds > Rebuild Development World 2 Environment`
and inspect the Meadow Rift prefab. Automatic diagonals should disappear
when the flag is off. Drawn diagonals, ramps and the map text should stay
in place. Restore the flag, rebuild and use
`MMORPG > Tools > World Collision > Bake World Scenes` before playing again.

### Underground Room Details

The stair panels, the black around a stair down, and the chasm's linings show
nothing that does not belong to the room. Needs the stack and a character in
`Local Shard 1`, with a client and a SimulationWorker of the same build.

1. Go down the keep's cellar stair into the upper cellar. Stand on the floor
   just south of the stair up in the north-west corner, then turn the camera
   with the middle mouse button once around the character, slowly, and look
   along the stair from the east and from the south. Walk up the stair's lower
   steps and click the top of each cheek and the rock beyond the stair's end.
2. Walk through the gateway into the east part and stand at the north end of
   the stair down in its south-east corner. Turn the camera once around the
   character, slowly, with the camera pitched as low and as high as it goes,
   and look down the well at its sides, its far end, and below its steps.
3. Go to the mine, walk to the bridge over the chasm, and stand in its middle.
   Turn the camera once around the character, slowly, so that each wall on the
   chasm's two sides stands in turn between the camera and the character, and
   look down into the chasm beside the bridge and along its sides.

Expected result:

- In step 1 the stair's top steps and cheeks show their stone from every side,
  and no black panel stands over them. The clicks on a cheek's top and beyond
  the stair's end walk the character up the stair at most; it never steps onto
  a cheek, a wall top, or the rock past the stair.
- In step 2 the well's sides, its far end, the riser below the floor's edge
  at its north end, and the steps' fronts show their stone without black
  stripes or flicker through it while the camera turns; below the floor the
  well ends in black.
- In step 3 a wall on the chasm's side between the camera and the character is
  cut down to its base together with its stone below the floor, so nothing of
  it hangs in the chasm, and the whole wall comes back with it when the camera
  turns away. The chasm's black bottom ends at the walls: no black edge shows
  behind a wall that stands, and nothing of the room's underside shows below
  the walls. Below each end of the bridge the floor's edge and the ends of the
  curbs beside it are rock down to the chasm's bottom, with no black hole or
  slot under them.

### The Character's Silhouette

Where a solid thing hides the player's own character, a dark silhouette of the
character shows on it, as [Orbit Camera](GAME_FEATURES.md#orbit-camera)
describes. Needs the stack and a character in `Local Shard 1`, best dressed in
the net shirt, whose holes the silhouette keeps; for step 4 add a second client,
as [Add A Second Client](#add-a-second-client) describes.

1. Outdoors in Development World 2, walk below the crown of a tree, such as the
   meadow tree at `(-24, 0, -78)`, and stand about 4 m north of its trunk, with
   the camera north of the character at its start height, so the crown stands
   between the camera and the character. Then step behind the trunk, so the
   trunk stands between the camera and the character: the camera passes the
   trunk and keeps its distance. Then walk out from under the crown, and zoom
   in until the character's arms cross its body.
2. Go down the keep's cellar stair and stand behind a barrel or a crate in the
   storeroom, with the camera low on the other side of it.
3. Go to the mine and stand behind a timber set of a passage, then on the
   bridge over the chasm with its rail between the camera and the character.
4. Let the second client's character stand between the first client's camera
   and the first client's character. Then turn the second client's camera until
   the first client's character hides the second client's character.

Expected result:

- Where the tree's crown or trunk, the barrel or crate, the timber, or the rail
  hides the character, a dark, half-transparent silhouette in the character's
  shape shows on it, with its garments, hair, and held items and with the holes
  of the net shirt open, and it moves with the character. Where the character is
  visible, it draws as always, with no dark tint.
- No silhouette shows on the character itself, also not where an arm or a held
  item passes behind its own body, and overlapping parts show one even shade.
- In step 4 each client shows the silhouette of its own character only: the
  first client on the second client's character, and the second client on the
  first client's character. Neither shows a silhouette of the other
  character.
- The character select and the paper doll of the equipment window show the
  character as before, without a silhouette.

### Day And Night

1. With the local stack running, open the client with `unity open src/Client`.
   Play `Assets/Scenes/LoginMenu.unity`, enter Local Shard 1 and walk to the
   [waterside](#water). Lower the orbit camera with the middle mouse button.
2. Press F3 and select `Time`. Select `Sunrise` facing east across the
   water and `Sunset` facing west. The disc, cloud edges, reflected color and
   glints on ripples should agree. At `Noon` look for blue sky, light clouds
   and short shadows. At `Midnight` face north for the moon. Look for stars
   between the clouds, a silvery reflection and readable terrain away from lamps.
   Look out to sea near the northwest corner. The haze should blend across
   the whole surface without a straight line at the edge of the World.
3. At midnight click `-1 min` and then `+1 min`. Expect 23:59 and 00:00.
   Drag the slider. The light should follow the time and stay paused when
   you let go. Try `1x` and `10x`, then pause. Only the sky clock should stop.
4. At noon, lower the camera and pick a cloud near a fixed landmark. Expect
   a few broad banks with blue sky between them. Hold the camera still and
   use `60x` to watch a full cycle in 75 seconds. Close and reopen F3 during
   playback. The preview should keep running. The cloud should drift less than
   a degree over the whole cycle and keep its outline as the light changes.
   Check for a smooth midnight wrap and fading shadows at twilight. Use
   `Pause`, drag the slider and resume world time. The clouds should keep
   their gentle pace and position through each change. Check the same
   views at the normal camera angle. Repeat on Mobile when targeting that tier.
5. Enter the keep's cellar, change the preview and return. The cellar keeps its
   own light and the surface shows the new time immediately. A second client on
   the Shard should stay on world time throughout. Choose `Resume world time`.
   Both clients should agree again, including after a reconnect.
6. In Play Mode open `MMORPG > Tools > World Time`. Pick a time there and
   close the editor window. World time should resume. Open it again, take
   control from F3, then close the editor window. The F3 preview should remain.

### Water

The waterside in the northwest of Development World 2 has a lake with a
waterfall, a river with a ford and a bridge, and the sea where the World ends;
[Development Worlds](DEVELOPMENT_WORLDS.md#waterside) gives the positions.
Open the Debug menu with F2 and keep its `Overview` tab in view.

1. Walk from the town's north gate west past the movement course to the
   `WATERSIDE` sign at `(-60, 0, 60)` and up onto the plateau.
2. Walk to the lake's sign and click the middle of the lake. Then click the far
   side of the lake, straight across its middle.
3. Walk around the lake to the waterfall on its north shore, wade into the pool
   under the fall, then take the ramp behind the rock up to the stream and look
   down past the lip into the pool.
4. Walk around the lake and click across the river 10 m downstream of the
   `FORD` sign, then click back across, 10 m downstream of the `BRIDGE` sign.
5. Walk to the `SEA` sign, wade into the shallows of the beach, stand still for
   a few seconds, then click toward the open corner of the World, where the
   boundary walls end in the sea.
6. Turn on `Collision around you` near the lake.
7. Turn the overlay off. Look along the water toward the bridge and orbit
   until it leaves the frame. Use F3 to watch sunset and midnight at the
   lake and the waterfall. Compare the sea on PC and Mobile. Visit the
   cellar spring and approach a lamp by the water.

Expected result:

- The water is clear and light in the shallows, with the sand and moving light
  patterns showing through, and turns deep blue further out. Shore foam
  breaks into patches with gaps in calm water. The ripples on the lake keep
  moving, the large and the small ones in different directions, so the still
  water stays in motion. In the river they run downstream and
  foam in patches over the ford. The sea rolls in uneven swells with lines
  of foam toward the beach. Where the river
  meets the lake and the sea, seen from above and from the beach, the water
  runs on without an edge, a step in color, or a darker patch.
- Reflected clouds move with the sky. On PC, visible parts of the bridge
  and waterfall appear in the water and fade near the screen edge. Mobile keeps the sky
  reflection. At twilight the ripple shading changes smoothly. Spray, mist
  and rings take on the night colors. The spring stays sheltered from the
  outside sky and catches local lamplight.
- While the character stands in water, a ring spreads from its legs now and
  then. While it walks, ripples trail behind and droplets splash up around
  its legs and fall back. A Mob in water does the same. In the sea the rings
  ride up and down on the waves as they spread, never floating above a trough
  or sinking into a crest.
- The waterfall slides glassy over the rock's lip, falls in thin streaks that
  rush down and stretch as they fall, with the rock showing through, and turns
  white at its foot, where the pool foams, white water boils up, and mist rises.
  From the side and from above it is a curved body of water that grows thicker
  as it falls, with soft edges, never a flat sheet or a line. Where the stream
  tips over the lip, seen from the ramp above, from the pool in front, and up
  close at the rock's corners, the stream turns into the fall without a line, a
  bright edge, or a strip of water sticking out past the fall, and the fall
  starts exactly as wide as the channel, with no water beside the rock. Seen
  from above the lip, the pool's turquoise water and foam show through the
  falling water, never a pale, dry bed.
  The pool is waded at 60 % speed, and the stream on the rock is 0.3 m deep and
  walked at full speed.
- In shallow water `Water depth` shows less than `0.50 m, full speed`, and the
  character walks at its normal pace. From 0.5 m deep it shows `wading at 60 %
  speed`, and the character visibly slows down.
- The click into the lake walks to where the water is about 1.1 m deep and
  stops there, without being pushed back or snapping. The click across the lake
  walks around it at full speed in the shallow edge or on the shore, and
  `Water depth` never shows `wading at 60 % speed` on the way.
- The route across the river wades through the ford, slower in the middle, and
  the route back crosses the bridge without touching the water; no route enters
  the deep middle of the river.
- The walk toward the corner stops in the sea about 52 m from the corner, far
  inside the World's bounds; the sea reaches past the walls to the horizon.
- The collision view draws the water surfaces in blue and the deep water edges
  as pink walls along the deep parts of the lake, the river, and the sea.

### A World Scene Without A Join

1. Open `Assets/Scenes/DevelopmentWorld2.unity` directly and press Play.
2. Press F2.

Expected result: the scene, its spawn, and its references load, but no local
player, gameplay camera, or input object is created, no missing-reference
error appears, and the Debug menu reports `No active simulation session. Local
player is not spawned.` Movement is tested only through the join flow, because
a local player stands for an accepted presence in the World.

## World Menu

Give the character the [Equipment Test Pack](#test-packages) first, and equip
the Training Shortbow with the Bronze Arrows and the Starter Pickaxe.

1. Move the pointer over Mira without clicking. Expected result: next to the
   pointer, `Talk-to Mira the Quartermaster / 9 more options` appears with her
   name in yellow. Over bare ground nothing appears.
2. Right-click Mira. Expected result: a menu headed `Choose Option` opens at
   the pointer with `Talk-to`, `Trade`, `Bank`, `Recover`, `Insure`, `Quests`,
   `Turn-in`, and `Craft Mira the Quartermaster`, then `Walk here`, `Examine Mira
   the Quartermaster`, and `Cancel`.
3. Choose `Examine Mira the Quartermaster`. Expected result: the menu closes,
   the character does not move, and the bottom left corner shows "She keeps the
   city's stores, its accounts, and whatever the dead leave behind." The
   message fades out after about 12 seconds.
4. Right-click Mira from a distance and choose `Trade`. Expected result: the
   interaction panel says `Walking to Mira the Quartermaster...`, the character
   walks to her, the interaction opens, and the storage window opens beside
   Inventory on the `Trade` tab without a click in the panel. Right-click her again and choose `Bank`.
   Expected result: the Character Bank opens at once, without walking.
5. Walk away, then left-click Mira. Expected result: the character walks to her
   and the interaction panel opens with her capabilities, the same as
   `Talk-to`.
6. Right-click the ground. Expected result: only `Walk here` and `Cancel`. Move
   the pointer well away from the menu. Expected result: the menu closes.
   Right-click again, then press Escape or left-click the ground. Expected
   result: the menu closes and the character does not walk.
7. With the pickaxe in the `Tool` slot, right-click an Iron Vein in the quarry.
   Expected result: `Mine Iron Vein` in cyan, `Walk here`, `Examine Iron Vein`,
   and `Cancel`. Choose `Mine Iron Vein`. Expected result: the character walks
   to the vein and starts mining.
8. Walk to the wolf woods southwest of the town and right-click a wolf.
   Expected result: `Attack Frostwolf`, `Walk here`, `Examine Frostwolf`, and
   `Cancel`; when another target, such as a second wolf, stands behind it, its
   options follow in distance order. Choose `Examine Frostwolf` while
   attacking. Expected result: the attack goes on, and "Ice crystals rise from its
   white ruff. Its pale blue eyes follow your every move." appears. Right-click
   the ground and press Escape.
   Expected result: the menu closes and the attack goes on. Choose `Walk here`.
   Expected result: the attack ends, the character walks, and the wolf stays the
   target.
9. Kill a wolf and right-click its corpse. Expected result: `Loot Corpse of
   Frostwolf` in orange, `Walk here`, `Examine Corpse of Frostwolf`, and
   `Cancel`. Left-click the corpse. Expected result: the character walks to it
   and the corpse opens.
10. Let a wolf kill the character. Expected result: while `You died` counts
    down, neither click opens a menu or moves the character.

## World Actors And NPC Services

### Interest Range

1. Walk west from the town along the interest road to the outpost at
   `(-172, 0, 0)`, past the cyan markers at 64, 128, and 144 meters.
2. Walk back to the town.

Expected result: on the way out, Mira and the town guards disappear from the
client and the outpost guard and Sergeant Hale appear; on the way back it
reverses. Right-clicking Sergeant Hale offers `Quests` first, the option of
every quest NPC.

### Open And Close An Interaction

1. Left-click Mira. Expected result: the character walks to about 2.5 meters
   from her, and the interaction panel opens only after the server accepts it,
   with the capabilities she offers this player. A capability that is not
   implemented yet, such as `Talk` or `Crafting`, reports `This capability is
   not available yet.` in red (`world_interaction_capability_deferred`), never a
   local success.
2. Stand north of the service hall, so that the hall hides Mira from the
   camera, and click where she stands behind it. Expected result: the hall takes
   the click, the character walks toward it, and no interaction opens.
3. Open the interaction within range, then click the ground more than 3.5
   meters away. Expected result: the server closes that interaction. Escape
   also closes an open interaction.
4. With the [second client](#add-a-second-client), open Mira in both clients.
   Expected result: both interactions stay open side by side.
5. With Mira's interaction open, click a corpse. Expected result: Mira's
   interaction closes first and the corpse opens; a player has one open
   interaction at a time.

### Bank And Recovery Storage At Mira

Give the character the Full Inventory Test Pack, and start the worker without
the development access, as
[Development Worker Settings](#development-worker-settings) shows:

```powershell
$env:DevelopmentItemInteractions__GlobalBankAndRecoveryAccess = "false"
dotnet run --project src/Server/SimulationWorker
```

1. Join, press F3, choose `Open Bank` on the `Storage` tab, and move a Bank
   item into Permanent Inventory. Expected result: the item moves back at once,
   flashes red, and the game messages say `Item move undone:` with the reason
   that the character is outside validated bank access (`bank_access_required`).
2. Left-click Mira and click `Open Character Bank` in the interaction panel.
   Expected result: `Character Bank is open while this interaction stays open.`,
   and the storage window opens beside Inventory on its `Bank` tab, titled
   `MIRA THE QUARTERMASTER`, with a `Recovery` tab beside it. Moving an item
   between the Bank and Permanent Inventory now commits.
3. Click `Open Recovery Storage`. Expected result: the storage window shows
   Recovery Storage, and the prepared delivery can be claimed.
4. Walk away until the interaction closes. Expected result: the storage window
   closes with it. Open the Bank from the Admin menu again and move a Bank item.
   Expected result: the move is undone again with the same reason.

Remove the variable with
`Remove-Item Env:DevelopmentItemInteractions__GlobalBankAndRecoveryAccess`
when finished.

### Insurance

Mira offers one-death insurance, for 100 Gold with the checked-in GameService
settings. While the character is offline, give it a `weapon.training_shortbow`
in Permanent Inventory. A new character starts with 100 Gold, enough for one
policy; give more with `Give Currency` for repeated tries. Then join, right-click
Mira, and choose `Insure`.

1. In the `Insurance` section, click `Insure: Training Shortbow`. Expected
   result: the button turns into `Insured, remove: Training Shortbow`, the
   item's tooltip lists `Insured (Insurance NPC)`, and the balance drops by 100
   Gold. The item can hold only one active policy.
2. Click `Insured, remove: Training Shortbow`. Expected result: the item stays
   and loses its insurance.
3. Walk more than 3.5 meters away, or out of sight. Expected result: the
   interaction closes, as every interaction does.
4. Left-click Mira. Expected result: the interaction opens on `Quests`, the
   first option of her menu, which says that the quest dialog is not available
   yet.

The [currency ledger](#look-into-the-database) has an `insurance` row for the
charge. After a death, Recovery Storage labels a consumed insurance as
`Recovered: consumed insurance` and a protected item as `Recovered: protected on
death`.

### After A Worker Restart

1. Restart SimulationWorker, then join again.

Expected result: the worker logs `Activated <n> world actors from revision
<revision>`, the actors come back from the compiled World data with new runtime
identities, and no old actor or interaction survives.

### The Ability Catalog At Worker Start

1. Start SimulationWorker as [Start The Stack](#start-the-stack) describes.
2. Change `"manaCost": 12` to `"manaCost": 13` in
   `src/Shared/WorldData/Generated/Abilities/core.ability-catalog.json`, start
   the worker again, then undo the change with
   `git restore src/Shared/WorldData/Generated/Abilities`.

Expected result: in step 1 the worker logs `Loaded ability catalog core
revision <revision> with 3 abilities.` In step 2 it stops at startup with `The
compiled ability catalog is invalid: runtime ability catalog revision does not
match its content.` GameService checks the copy it serves the same way at its
start, and the client's ability bar reads it, as [Abilities](#abilities)
describes.

## Quests

For each of the dialog, window size and marker checks, start with a fresh
character in [Development World 2](#join-with-the-unity-client). Earlier
quest progress changes the available options.

### The Quest Dialog

1. Left-click Mira the Quartermaster, whose first option is `Quests`.
   Expected result: the quest dialog opens at the left edge of the screen,
   titled `MIRA THE QUARTERMASTER`, and lists `! A Letter for the Outpost` and
   `! Wolves at the Gate`. `Pelts and Fangs` is missing, because it needs Wolves
   at the Gate first.
2. Choose `Wolves at the Gate`. Expected result: Mira's offer text,
   `Frostwolves slain 0/5` under `OBJECTIVES`, and `20 Gold` under `REWARDS`,
   with `Back` and `Accept` below.
3. Press `Accept`. Expected result: the game messages say
   `Quest accepted: Wolves at the Gate`, and the dialog lists
   `? Wolves at the Gate (in progress)`.
4. Kill a Frostwolf at the gate. Expected result: the game messages say
   `Frostwolves slain 1/5`. After the fifth, they also say
   `Wolves at the Gate is ready to turn in.`
5. Open Mira's quests again and choose `? Wolves at the Gate (Complete)`, then
   press `Complete`. Expected result: Mira's completion text, the game messages
   say `Quest completed: Wolves at the Gate`, the balance grows by 20 Gold, and
   the dialog offers `! Pelts and Fangs`.
6. Accept `A Letter for the Outpost`. Expected result: a Sealed Letter appears
   in the inventory, and the game messages say
   `Quest accepted: A Letter for the Outpost` and
   `A Letter for the Outpost is ready to turn in.`, because the letter is all
   the sergeant asks for. Put it into the Character Bank at Mira and open her
   quests again. Expected result: the letter does not show as lost. Take it out
   of the Bank again.
7. Walk away from Mira while the dialog is open. Expected result: the dialog
   closes with the interaction.
8. Look at the right edge of the screen. Expected result: the tracker shows
   `A Letter for the Outpost` with `Ready to turn in`.
9. Press `L`. Expected result: the quest log opens beside the dialog's place
   with `ACTIVE 1 / 25` and `A Letter for the Outpost (Ready)`, and lists
   `Wolves at the Gate` under `COMPLETED`. Choose the letter quest. Expected
   result: `Sealed Letter delivered 1/1`, `Ready to turn in.`, its text, and
   `Abandon` below. Press `C`. Expected result: the Equipment window opens at
   the left edge, and the quest log moves right so the paper doll covers
   nothing; open Mira's quests again and the dialog stands beside the Equipment
   window too. Press `C` again. Expected result: both move back.
10. Press `I` to open the inventory, press `Abandon`, and press Escape.
    Expected result: only the question closes; the inventory and the log stay
    open. Press `Abandon`, then `Abandon` in the question. Expected result: the
    game messages say `Quest abandoned: A Letter for the Outpost`, the Sealed
    Letter leaves the inventory, the quest leaves the log, the tracker hides,
    and Mira offers the quest again. Press `L` again. Expected result: the log
    closes.

### The Quest Windows On Every Screen Size

Follow the [quest setup](#quests) and set the Game view to 2560x1080.

1. Press F3, choose `Quests`, press `Accept` under every quest that shows it,
   and close the Admin menu. Press `L` and choose `Wolves at the Gate` in the
   log. Expected result: the log starts at the same height below the player
   frame as the inventory windows and ends above the action bar, its refusal
   line, and the cast bar's place, with room above that for a rising `+N XP`
   label, so it covers no slot and no key. Its list and the quest's text scroll
   with the wheel.
2. Left-click Mira the Quartermaster and choose `Quests`. Expected result: the
   dialog opens at the left edge of the screen, beside the bars, and never
   reaches lower than just above the experience bar's row. Press `C`. Expected
   result: the Equipment window opens at the left edge, the dialog and the log
   move right, and both now end above the bars at once. Press `C` again.
   Expected result: both move back.
3. With the dialog and the log open, set the Game view to 1920x1080 and then
   to 1024x768. Expected result: each change fits both windows at once; they
   start at the same height as before, neither covers the bars, and what does
   not fit scrolls.

### Quest Markers

Use the [quest setup](#quests) before accepting any quests.

1. Look at Mira the Quartermaster beside the spawn. Expected result: a yellow
   `!` floats over her head. It grows as you walk closer, and a click on it
   goes through to the world behind it.
2. Accept `Wolves at the Gate` at Mira. Expected result: the yellow `!` stays,
   because she still offers `A Letter for the Outpost`. Accept that quest too.
   Expected result: Mira shows a grey `?`, because the wolves are not done.
3. Walk to Sergeant Hale at the outpost at `(-172, 0, 0)`. Expected result: a
   yellow `?` over him, because the Sealed Letter is ready to hand in. Turn the
   quest in. Expected result: his marker turns into a yellow `!` for
   `The Sergeant's Request`.
4. Kill five Frostwolves and walk back to Mira. Expected result: a yellow `?`
   over her for `Wolves at the Gate`.

The EditMode tests `QuestClientTests` and `WorldQuestMarkerTests` cover the
marker rules, including the grey `!` of a quest that needs a higher level,
which Development World 2 has none of.

### Quest Drop Messages

Continue with a character that completed Wolves at the Gate, as
[The Quest Dialog](#the-quest-dialog) describes.

1. Accept `Pelts and Fangs` at Mira and kill Frostwolves at the gate.
   Expected result: about every other wolf, the game messages say
   `Frostwolf dropped Wolf Fang for Pelts and Fangs.`, and that wolf's corpse
   holds the Wolf Fang. Loot it. Expected result: the game messages say
   `Wolf Fangs 1/2`.
2. Once you carry two Wolf Fangs, kill another Frostwolf. Expected result: no
   drop message, because the quest needs no more fangs.

### The Development Chain

This check plays every quest of Development World 2 in order with one
character. Apply the `equipment` test package to a new character, as
[Test Packages](#test-packages) describes, join Development World 2, and equip
the Iron Sword and, in the Tool slot, the Starter Pickaxe. The Admin menu's
`Invulnerable` and teleport, in [Admin Menu (F3)](#admin-menu-f3), shorten the
fights and the walks without changing any quest rule.

1. At Mira, accept `Wolves at the Gate` and `A Letter for the Outpost`. Kill
   five Frostwolves in the woods around `(-105, 0, -105)` and loot each corpse
   with `Loot all`. Expected result: `Frostwolves slain 1/5` up to `5/5`, then
   `Wolves at the Gate is ready to turn in.`, and Wolf Pelts in the inventory.
2. Turn in Wolves at the Gate at Mira. Expected result: 20 Gold more, and the
   dialog offers `Pelts and Fangs` at once. Choose it. Expected result: the
   offer already counts the carried pelts, such as `Wolf Pelts 1/3`. Accept it.
3. Kill and loot Frostwolves until the quest is ready. Expected result: about
   every other wolf, `Frostwolf dropped Wolf Fang for Pelts and Fangs.`, the
   counts reach `Wolf Pelts 3/3` and `Wolf Fangs 2/2`, and the game messages
   say `Pelts and Fangs is ready to turn in.`
4. Turn it in at Mira. Expected result: `Complete` waits for a reward choice.
   Choose `Leather Boots` and press `Complete`. Expected result: 10 Gold more,
   three Wolf Pelts and both Wolf Fangs leave the inventory, the Leather Boots
   arrive, and Mira says `There is nothing more to do here for now.`
5. At Sergeant Hale at `(-174, 0, 3)`, turn in A Letter for the Outpost.
   Expected result: 15 Gold more, the Sealed Letter leaves the inventory, and
   Hale offers `The Sergeant's Request`. Accept it.
6. Mine an Iron Vein in the quarry around `(84, 0, -84)`. Expected result:
   `Iron Ore mined 1/5` up to `Iron Ore mined 5/5`, then
   `Quest updated: The Sergeant's Request`, and the tracker shows
   `Tell the Quartermaster 0/1`. Without a tool in the Tool slot, the vein
   answers `Equip a gathering tool in the Tool slot to gather here.`
7. At Mira, choose `The Sergeant's Request: Tell the Quartermaster` and press
   `Continue`. Expected result: her line, `Tell the Quartermaster 1/1`, and
   `The Sergeant's Request is ready to turn in.` Turn the quest in at Hale.
   Expected result: 30 Gold more, and Hale offers `The Alpha` and
   `Ore for the Quartermaster`. Accept both.
8. At Mira, choose `Ore for the Quartermaster: Iron Ore handed to the Quartermaster`
   and press `Hand over`. Expected result: three of the mined Iron Ore leave
   the inventory, the game messages say
   `Ore for the Quartermaster is ready to turn in.`, and Hale shows a yellow
   `?`. Turn the quest in at Hale. Expected result: 15 Gold more.
9. Kill the Frostwolf Alpha at `(-160, 0, -160)` and loot its corpse. Expected
   result: `Frostwolf Alpha slain 1/1` and
   `Frostwolf Alpha dropped Alpha's Fang for The Alpha.`, and after the loot
   `Alpha's Fang 1/1` and `The Alpha is ready to turn in.`
10. Turn it in at Hale, choosing a weapon. Expected result: 50 Gold more, the
    Alpha's Fang leaves the inventory, the chosen weapon arrives, and Hale says
    `There is nothing more to do here for now.` Press `L`. Expected result:
    `ACTIVE 0 / 25` and all six quests under `COMPLETED`, and the balance is
    140 Gold above where it started.

### Quest Studio

This check runs in the Unity Editor outside Play Mode and leaves every file as
it was. How to make quests with Quest Studio is in
[Quest Studio](../content/README.md#quest-studio).

1. Open `MMORPG > Tools > Content > Quest Studio`. Expected result: the list
   shows the six development quests, the status says `Loaded 6 quests.`, and
   the problems panel shows `No problems found.`.
2. Select `Pelts and Fangs` and scroll down to `Quest Chain`. Expected result:
   three rows, first `A Letter for the Outpost` and `Wolves at the Gate`, then
   `Pelts and Fangs`, outlined as the selected quest, and
   `The Sergeant's Request`, then `Ore for the Quartermaster` and `The Alpha`,
   each with its giver and turn-in NPC. Below, `NPC View` shows Mira the
   Quartermaster with `Gives (3)`, `Receives (2)`, and `Appears In (2)`, which
   are `Ore for the Quartermaster` and `The Sergeant's Request`.
   Click `The Alpha`. Expected result: the list selects The Alpha.
3. Choose `New Quest > Kill Quest`. Expected result: `New Kill Quest`
   (`quest.new_kill`) is selected, given and taken back by Mira, with one step
   that asks for five kills of a placed Mob, and the problems panel still shows
   `No problems found.`.
4. Set the objective's `Count` to 0. Expected result: the field turns red, the
   list marks the quest, and the problems panel says
   `New Kill Quest (quest.new_kill): steps[0].objectives[0].count must be between 1 and 1000.`
   Click the list and press Ctrl+Z. Expected result: the count is 5 again, and
   the problem is gone.
5. Click `Preview Changes`. Expected result: the preview lists the quest files
   and the compiled quest catalog, with
   `content/quests/definitions/quest.new_kill.json (changed)` and
   `Generated/Quests/core.quest-catalog.json (changed)` in bold, and its summary
   says `Added quest: quest.new_kill`. Close it.
6. Select `Wolves at the Gate`, Ctrl-click `Pelts and Fangs`, and click
   `Delete`. Expected result: the question lists only `quest.pelts_and_fangs`,
   because The Alpha requires Wolves at the Gate, and says that saved quests
   leave their ids as retired ids. Click `Cancel`.
7. Select `A Letter for the Outpost` and click `Add Requirement` until it stops
   adding. Expected result: it adds `Pelts and Fangs` and `Wolves at the Gate`
   and never `The Sergeant's Request`, `Ore for the Quartermaster`, or
   `The Alpha`, which already require the letter. Press Ctrl+Z twice.
8. Copy `content/quests/definitions/quest.wolves_at_the_gate.json` to
   `quest.pulled_hunt.json` in the same folder and replace
   `quest.wolves_at_the_gate` in the copy with `quest.pulled_hunt`, as a
   `git pull` would add a quest. Click `Save + Compile`. Expected result: the
   status says that the content files changed on disk since Quest Studio loaded
   them and names `quests/definitions/quest.pulled_hunt.json`, and nothing is
   written or retired.
9. Click `Reload`, then `Discard my edits`. Expected result: the list shows
   `quest.pulled_hunt` and no longer `quest.new_kill`. Delete
   `quest.pulled_hunt.json` again and click `Reload`. Expected result:
   `git status` shows no change below `content/quests` or
   `src/Shared/WorldData/Generated/Quests`.
10. Select `Wolves at the Gate`, set `Recommended Gear Power` to 120, and click
    `Save + Compile`. Expected result: the quest file holds
    `"recommendedGearPower": 120` right after `"minimumLevel": 1`. Start the
    local stack, enter Play Mode, and open Mira's quests with a character that
    has not taken Wolves at the Gate, as
    [The Quest Dialog](#the-quest-dialog) describes. Choose
    `Wolves at the Gate`. Expected result: `Recommended Gear Power 120` stands
    below Mira's offer text and above `OBJECTIVES`. Choose
    `A Letter for the Outpost`. Expected result: no such line and no empty gap.
    Leave Play Mode, stop the stack, and restore the files with
    `git checkout -- content/quests src/Shared/WorldData/Generated/Quests`.
    Expected result: `git status` shows no change below them.

The EditMode tests `QuestStudioServiceTests` and `QuestStudioViewTests` save,
delete, rename, and undo across saves in a temporary copy of the content, and
check that a save stops for files that changed on disk, that unsaved edits
apply on top of pulled files after a script reload and survive content that
fails to load, that undo never frees a saved id, and that a file with an
unknown field shows as a warning and fails `Verify Canonical`.

### Quest Commands On The Worker Quest Route

The worker runs the quest actions through the quest dialog, and the same routes
are checked against a real PostgreSQL database through the GameService services
and the worker's own GameService client, with the test quests of
[Quest Catalog Fixture](../tests/README.md#quest-catalog-fixture). Start the
test containers with `docker compose -f docker-compose.test.yml up -d --wait`,
set `MMORPG_TEST_POSTGRES` and `MMORPG_TEST_REDIS` to their values in `.env`,
and run:

```powershell
dotnet test tests/Server/Mmorpg.GameService.Quests.Tests --configuration Release --filter "FullyQualifiedName~QuestCommandIntegrationTests|FullyQualifiedName~QuestProgressIntegrationTests|FullyQualifiedName~QuestDropIntegrationTests"
```

Expected result: 25 tests pass. Each one joins a character to the Shard and
checks one outcome:

- Accepting `quest.fixture.wolves` at Mira starts it at step `hunt` with the
  `wolves` objective at 0, and accepting `quest.fixture.errand` grants one
  `fixture.letter` with the quest's lineage. The wrong NPC, a missing required
  quest, a full inventory, and a second acceptance are refused and change
  nothing.
- Two credited Frostwolf kills bring `wolves` to 2, and a third changes
  nothing; a kill credit takes the up to 32 tags an actor may carry, and a
  quest that the catalog does not hold never holds back the credit of the
  others. The gathering yields that count for the errand are checked in
  [Vendor And Gathering Commands On The Worker Item Route](#vendor-and-gathering-commands-on-the-worker-item-route).
- The worker route refuses a request that names another quest catalog with
  `simulation_worker_quest_catalog_mismatch` and changes nothing, and a kill
  credit with more than 32 tags with `400`.
- Talking to Mira and handing over one `fixture.ore` complete the errand's
  first step, take the ore, and move the quest to step `return`.
- Turning in the errand takes the letter, removes a spare letter with the
  lineage from the Bank with the `quest_completed` reason, credits 5 Gold with
  a `quest_reward` ledger row, and counts one completion. Turning in the wolves
  needs both kills and one of the three reward choices, and places the potion
  and the chosen item; without room for them, nothing changes.
- Abandoning the errand removes its letter with the `quest_abandoned` reason,
  and Mira grants a lost start item again, never a second one.
- With `quest.fixture.trophies` accepted, two live Frostwolf quest drops each
  grant a `fixture.trophy` with the quest's lineage, and a third, one before the
  acceptance, one from a Wary Frostwolf, and one that names no quest are refused.
  Loot all takes the two trophies the quest needs and leaves the third in the
  corpse. A durable Mob corpse keeps the trophy its owner needs, which the owner
  then loots, and is not created when its only loot is a trophy nobody needs.
  Three trophies in one durable corpse keep only the two the quest needs, and
  Loot all then takes only the one still needed. A durable corpse with 23
  entries of its own loot keeps one needed trophy in its last entry, and
  neither a trophy for a quest that is not active nor a second needed trophy
  takes that place. The durable corpse's answer lists the two trophies it kept,
  also when the worker asks again, and none for a corpse of ore alone.
- The worker's quest drop read for three rolled trophies answers the two the
  quest needs, and after one trophy was looted only one; before the acceptance
  and for a Wary Frostwolf it answers none, and another session token is refused
  with `simulation_session_invalid`.

Then run the worker's side of the same actions:

```powershell
dotnet test tests/Integration/Mmorpg.Integration.Tests --configuration Release --filter "FullyQualifiedName~QuestFlowIntegrationTests"
dotnet test tests/Server/Mmorpg.SimulationWorker.Tests --configuration Release --filter "FullyQualifiedName~RealtimeQuestTests|FullyQualifiedName~CharacterQuestLogStoreTests|FullyQualifiedName~SimulationSessionReleaseServiceTests"
```

Expected result: every test passes. The worker reads the joining character's
quest log, refuses the errand at the guard with `quest_npc_access_required`,
accepts it at Mira, which grants the letter, and abandons it, which takes the
letter back; each action reaches the player as a `QuestLogChanged` from the
revision before it, sent before the action's result. Through the same routes, a
credited Frostwolf kill brings the hunt's `wolves` to 1 once, also when the
worker asks again with the same operation, a Wary Frostwolf counts for nothing, and
an Iron Vein yield with the pickaxe brings the errand's `ore` to 1. With the
trophies accepted, the worker's quest drop read for three rolled trophies
answers two, a trophy looted with the quest's lineage counts, and the next
read answers one. A join whose
quest log cannot be read, or that GameService answers with another quest
catalog, is rejected and released, and a development bot never reads a quest
log. A reconnect whose read fails for a moment keeps the quest log it holds,
marked stale, a read older than that log never takes it back, and a session
released before its peer took it over drops its log. Of a burst of 20 quest
intents, the first twelve pass the shared rate limit and the ones beyond it
fail with `world_interaction_rate_limited`, and an abandon of an unknown or
inactive quest or an objective the quest lacks fails with GameService's code
without reaching GameService. An abandon that committed behind lost answers is
refused when sent again, after a `QuestLogChanged` with `ReloadRequired` from
revision 3 to 4.

Then run the worker's kill and gathering credits:

```powershell
dotnet test tests/Server/Mmorpg.SimulationWorker.Tests --configuration Release --filter "FullyQualifiedName~RealtimeQuestCreditTests|FullyQualifiedName~GatheringQuestLogTests|FullyQualifiedName~QuestProgressFilterTests|FullyQualifiedName~RealtimeGatheringTests"
```

Expected result: every test passes. An archer on the wolves hunt kills a
Frostwolf, and the worker sends one `credit_mob_kill` for `mob.feral_wolf` with its
tags, level, and experience percent; the player gets a `QuestLogChanged` without
an operation id that moves `wolves` to 1. A kill that no quest asks for still
sends one credit, for the experience, and changes no quest log; only a kill of
a Mob with experience percent 0 that no quest asks for sends nothing. A credit whose
answers are lost, or whose transaction the database rolled back with
`item_transaction_timeout`, asks again with the same operation id until it
commits, and an
abandon sent after two kills waits for both credits, also after a reconnect
from another client. A kill while the hunt's accept is in flight counts once the
accept committed. A leave waits for the credit of the last kill and survives
a death while it waits, a wolf that a player tagged and another player killed
after the tagger started to leave credits nobody, and a stopping worker counts
the kills that still wait
in the lane, deciding each one after the one before it, so a Wary Frostwolf behind
the Frostwolf that finishes a step counts for the next step. An Iron Vein yield
names `resource.iron_vein`
while the errand needs ore and none once the ore is done, a retry sends the same
request, and a lost answer makes the worker read the quest log again.

Then run the worker's quest drops:

```powershell
dotnet test tests/Server/Mmorpg.SimulationWorker.Tests --configuration Release --filter "FullyQualifiedName~RealtimeQuestDropTests|FullyQualifiedName~QuestDropRollerTests|FullyQualifiedName~MobCorpseLifecycleServiceTests|FullyQualifiedName~MobDeathCorpseRejectionTests"
```

Expected result: every test passes. An archer on `quest.fixture.trophies` kills
a Frostwolf, and its corpse holds the wolf's own loot and then a
`fixture.trophy` that names the quest; the archer gets a `QuestDropInCorpse`
for the trophy, and looting it sends the quest with the grant. A wolf without loot of its own leaves a corpse with only the trophy,
and none when GameService answers that the quest needs no more trophies. A
player without the quest gets no trophy, and the worker asks GameService
nothing. The read uses the owner's session token after a reconnect, and when
the wolf's own loot leaves one free entry, only a trophy that GameService says
the quest needs takes it. A lost answer of the quest drop read fails the
corpse, which the Mob retries, an owner whose session ended or who has none
on the worker gets no trophy, and a durable corpse sends every rolled trophy
to GameService with the quest. The quest drops that GameService says a durable
corpse kept become the drops its owner hears of, and an answer that names a
drop the worker never asked for is refused. A corpse that GameService can
never create, such as one refused with `mob_corpse_invalid` for a quest drop
that is not a protected quest item, lets the Mob leave without it, while a
timeout or an unreachable GameService retries the corpse.

Then run the client's quest state and dialog rules in the Unity Editor:

```powershell
./tools/Run-UnityEditorTests.ps1 -Mode EditMode -Filter QuestClientTests,QuestRewardFitTests,QuestTrackerTests,QuestWindowFitTests,TemporaryAdminQuestTabTests
./tools/Run-UnityEditorTests.ps1 -Mode PlayMode -Filter QuestWindowsPlayModeTests
```

Expected result: every test passes. The quest log loads for the character and
its catalog and refuses another catalog revision, an invalid bundled catalog
keeps its reason for every character, realtime changes apply in revision order
and a gap asks for a reload, Mira lists her offers by title, the ready turn-in,
the errand's talk, delivery, and lost letter, a change writes the accepted,
progress, completed, and abandoned notices, carried letters write the trophies'
progress and readiness once, the first change after the notices start tells a
quest's readiness, and trophies that the inventory loads after the log tell
nothing. A failed read is tried again after a growing delay, the quest log lists
the active quests with their objectives and the completed ones, and the tracker
shows each quest's objectives or that it is ready. A quest dialog and a quest
log longer than any screen end at the bottom of their places on four screen
shapes, above the bars where they stand over them, and scroll the rest, also
after an Equipment window moves them. Rewards top up stacks and
take free slots, the trophies and a stack of ore that a turn-in takes make room,
and a reward past the hard cap or the balance limit is refused with its reason.
The Admin menu's Quests tab rebuilds only while it shows, and in a loaded World
the quest dialog and the quest log stand beside an open Equipment window.

## Debug Menu (F2)

1. Join and press F2. Expected result: the Debug menu opens in the top-right
   corner on its `Overview` tab with your position, `Place` `surface`, facing,
   and collision chunk, `Water depth` says `Not in water`, and
   `Ground at pointer` follows the pointer over the ground.
   `Collision around you` is off. Press `Copy player` and paste somewhere: the
   clipboard holds `x, y, z (surface)`.
2. Turn on `Collision around you`. Expected result: within about 24 m of you,
   the ground boxes show their edges, and the gate posts and the hall walls
   show red box edges. Walk to the highlands northeast of the town, around
   `(85, 2, 80)`. Expected result: the terrain shows as a green triangle net
   with the steep cliff faces in yellow, `Shapes shown` counts the shapes, and
   the frame rate stays high. In the quarry the resource node boxes are orange.
3. Turn on `Path you follow` and click the ground far away. Expected result: a
   cyan line runs from you along the rest of the route.
4. Press F2 to close the menu. Expected result: the lines disappear. Press F2
   again. Expected result: they come back, since the settings stay on until the
   client restarts.
5. Turn on `Tint bodies: you purple, players orange, bots blue`. Expected
   result: your skin turns faintly purple, a second client's character faintly
   orange, and bots faintly blue, while eyes, teeth, and tongue keep their
   colors. Turn it off. Expected result: every body shows its own skin. The
   setting is off in a new installation and is kept between sessions.
6. Open the `Network` tab, scroll down to `Measurements`, turn on
   `Record measurements to a file`, walk for half a minute, and turn it off.
   Expected result: the `File` row names a file below the persistent data path,
   `%USERPROFILE%\AppData\LocalLow\Mmorpg\MMORPG\measurements`, ending in
   `-debug-menu.jsonl`; while it records, the section shows the p95 correction
   with the hard snaps, the largest jump, the starved share of remote entities,
   and the intents answered with their p95. The file holds one JSON line per
   five seconds and a last line with `"kind":"summary"`. The round trip, the
   snapshot age and loss, and the reconciliations of the other tabs are the
   same numbers with and without the recording.
7. In Development World 2, keep the menu open on `Overview`, walk to the root
   cellar's hatch in the town, 1 m north of the open house at `(-22, 0, -14.5)`,
   and go down it. Expected result: `Place` shows `surface` in the town and
   `town-root-cellar` after the change of place, and `Copy player` then puts
   `x, y, z (town-root-cellar)` on the clipboard.

## Admin Menu (F3)

The worker must log `Development admin tools are enabled`.

1. Press F3. Expected result: the Admin menu opens below the player frame, and
   its footer says `The admin tools are on.`
2. On the `Movement` tab press `3x`, then click the ground far away. Expected
   result: the footer says `Walk speed 300%: done.`, `3x` is highlighted, you
   walk three times as fast without stutter, and the Debug menu's `Movement`
   tab shows `15.0 m/s (300% of the World's)` and no hard snaps. Press `1x`.
3. Press `Pick a spot`, then left-click the ground a few meters away. Expected
   result: you appear there at once, and the footer says `Teleport to ...:
   done.` Right-click the ground. Expected result: the world menu offers
   `Teleport here` after `Walk here`, and choosing it teleports too. Press `Pick
   a spot` and then Escape. Expected result: `Teleport cancelled.`
   Teleport across the World, to a place more than 100 m from you and every
   other player. Expected result: you appear there standing on the ground after
   a moment, within a few tenths of a second, the footer says `done.` only
   then, and you do not fall through the terrain; the worker logs no
   `collision streaming failed`.
4. On the `Combat` tab turn on `Invulnerable`, teleport to the wolf woods around
   `(-105, 0, -105)`, and let a wolf bite you. Expected result: the bites show
   no damage, and your health stays full. Turn it off, take a bite, and press
   `Restore health and mana`. Expected result: health and mana are full again,
   and the tab shows `50 / 50, mana 100 / 100`.
5. On the `Storage` tab press `Open Bank`, then `Open Recovery Storage`.
   Expected result: the storage window opens beside the Inventory window on the
   Bank with `Bank` and `Recovery` tabs, then switches to Recovery Storage.
6. The `Look` tab is checked in
   [The Look Tab Of The Admin Menu](#the-look-tab-of-the-admin-menu), the
   `Quests` tab in [The Quests Tab Of The Admin Menu](#the-quests-tab-of-the-admin-menu),
   the `Level` tab in
   [The Level Tab Of The Admin Menu](#the-level-tab-of-the-admin-menu), and the
   `Gold` tab in [The Gold Tab Of The Admin Menu](#the-gold-tab-of-the-admin-menu).
   Check the `Time` tab in [Day And Night](#day-and-night).
7. Stop SimulationWorker and start it again with
   `$env:DevelopmentAdmin__Enabled = "false"`, join, and press F3. Expected
   result: the tabs are greyed out, and the footer says `The admin tools are
   off: only a SimulationWorker in the Development environment allows them.`
   Remove the variable afterwards.

### The Quests Tab Of The Admin Menu

Join Development World 2 with a new character, press F3, and choose `Quests`.

1. Expected result: every quest of Development World 2 by title, with
   `available` for Wolves at the Gate and A Letter for the Outpost and
   `needs an earlier quest` for the rest.
2. Press `Accept` under Pelts and Fangs. Expected result: the footer says
   `Accept Pelts and Fangs: done.`, the game messages say
   `Quest accepted: Pelts and Fangs`, and the quest shows `active, step 1 of 1`
   with `Complete step`, `Make ready`, `Complete: Wolf Pelts`,
   `Complete: Wolf Fangs`, `Reset`, and `Reset with follow-ups`.
3. Press `Complete: Wolf Fangs`. Expected result: two Wolf Fangs appear in the
   inventory, and the game messages say `Wolf Fangs 2/2`. Press `Make ready`.
   Expected result: three Wolf Pelts appear, and the game messages say
   `Wolf Pelts 3/3` and `Pelts and Fangs is ready to turn in.`
4. Press `Reset with follow-ups`. Expected result: the Wolf Fangs leave the
   inventory, the Wolf Pelts stay, the game messages say
   `Quest abandoned: Pelts and Fangs`, and the quest shows
   `needs an earlier quest` again.
5. Accept Wolves at the Gate, press `Complete: Frostwolves slain`, and turn
   the quest in at Mira. Expected result: Mira completes it as usual, and the
   tab shows it as `completed`. Press `Reset all quests`. Expected result:
   Wolves at the Gate shows `available` again.

The GameService tests `QuestAdminIntegrationTests` and the worker tests
`RealtimeQuestTests` cover the same tools, also the refusal outside
Development.

### The Level Tab Of The Admin Menu

Join Development World 2 with a new character, press F3, and choose
`Level`, the progression tools. Expected result: the tab label `Level` shows at
the size of the other tab labels.

1. Expected result: `Now` reads `Level 1, 0 / 100 XP`.
2. Type `0` into the field beside `Set level` and press it, then type `0` beside
   `Grant experience` and press it. Expected result: nothing is sent, and the
   tab says `Enter a level from 1 to 10,000.` and then
   `Enter an amount of experience from 1 to 1,000,000,000.`
3. Type `5` beside `Set level` and press it. Expected result: the footer says
   `Set level 5: done.`, the tab `Done.`, `Now` reads `Level 5, 0 / 360 XP`, and
   the experience bar, the banner, and the golden motes show the level-up to 5.
4. Type `1500` beside `Grant experience` and press it. Expected result: `Done.`,
   `+1,500 XP` rises over the bar, the bar runs over the top once, and `Now`
   reads `Level 8, 140 / 660 XP`, with one banner for `Level 8`.
5. Set level `2`. Expected result: `Now` and the bar read `Level 2` with no
   experience, and neither a banner nor motes show.
6. Set level `10000`. Expected result: the tab shows GameService's refusal,
   because the progression rules' highest level is lower, and the level stays.
7. Set level `200`, the highest level of the progression rules. Expected
   result: the bar is full and says `Highest level`, `Now` reads
   `Level 200, highest level`, and every Mob's level on its nameplate is grey.

### The Gold Tab Of The Admin Menu

Join Development World 2 with a new character, press I to open the Inventory
window, press F3, and choose `Gold`. Expected result: the tab label `Gold`
shows, and every tab label of the row, `Movement` as well, shows at the same
size; a longer label has a wider tab.

1. Expected result: `Now` reads `100 gold`, the starting balance, and the
   Inventory window's balance shows the same 100.
2. Type `0` beside `Grant gold` and press it. Expected result: nothing is sent,
   and the tab says `Enter an amount of gold from 1 to 1,000,000,000.`
3. Type `250000` beside `Grant gold` and press it. Expected result: the footer
   says `Grant 250,000 gold: done.`, the tab `Done.`, `Now` reads
   `250,100 gold`, and the Inventory window's balance shows 250,100.
4. Leave to CharacterSelect. Expected result: the character's line shows
   `250100 gold`. Join again. Expected result: `Now` still reads `250,100 gold`.
5. In the GameService database, run
   `select source_kind, source_id, delta, item_operation_id from character_currency_ledger order by id desc limit 1;`.
   Expected result: `admin_grant`, `admin_menu`, `250000`, and the operation id
   of the grant.

The GameService tests `AdminCurrencyIntegrationTests` and the worker test
`GrantCurrencyRunsThroughGameServiceAndAnswersAfterTheBalance` cover the same
tool, also the refusal outside Development and above the maximum balance.

## Inventory And Equipment

Each item move shows at once, before the server answers, and the server still
decides every move: a rejected move jumps back, flashes red, and the game
messages at the lower left say `Item move undone:` with the reason.

### Carry State Of A New Character

1. Join with a new character, press F2, and open the `Movement` tab.
2. Leave to CharacterSelect and join the same character again.

Expected result: the tab shows `Carry weight / capacity` `0 / 2000` and `Item
revision / movement` with the committed revision and `100%`. After the rejoin
the same carry values and revision return, and movement works.

### Inventory Slot Theme

When checking a new checkout that ran headless tests before opening the Editor,
verify that the Inspector preview has a dark rim and a shaded center on first
open. A solid grey square indicates a cached SVG without rasterized artwork.

1. Select `Assets/Content/Config/UiTheme.asset` in the Project window. In the
   Inspector, choose an item Sprite in **Preview only**, then change **Preview
   tint**. The same item appears in Normal and Hover with a different
   background hue. Changing the preview leaves the asset unmodified. Temporarily
   raise **Slot Size** to 80. The rim and hover light keep their widths as the
   center grows. Restore the original size before entering Play Mode.
2. With Inventory open in Play Mode, note the current slider values. Set
   **Stone Texture** to zero. The rock faces disappear and the gradient stays.
   Set **Background Tint** to zero. Only the dark slot remains under the icon.
   Set **Hover Light** to zero. The tooltip still works. Restore each value.
   Empty slots keep the same rim throughout. Inspect another asset and return
   to check that the preview choices reset.

### Inventory Windows

Give a new offline character the Full Inventory Test Pack, then join. The
development worker opens the Bank and Recovery Storage everywhere, and the
Admin menu (F3) opens them on its `Storage` tab.

1. Press B. Expected result: the Inventory window opens at the right edge below
   the HUD. Look for clipped silver corners, a centered serif title,
   an amber mark on the divider, a search field, `1040 / 2500` over the carry meter with
   `Load 41.6% | Move speed 100%`, 20 slots in four rows of five with no heading
   above them, `TRAVELER'S PACK` with the Bag's seven slots below them in the
   same columns, and `100 Gold` with a coin at the bottom. Press I. Expected
   result: the window closes; I and B toggle the same window.
2. Press C. Expected result: the Equipment window opens at the left edge with
   your character on a pedestal in the middle, five slots down its left side and
   five down its right side, as far from both edges of the window, four slots
   close together in a row below, and `<n> / 14` in its header. No slot shows a
   name. Hover the empty slots. Expected result: the tooltips name `Head`,
   `Shoulders`, `Body`, `Legs`, and `Feet` down the left side, `Neck`, `Hands`,
   `Ring 1`, `Ring 2`, and `Bag` down the right side, and `Main Hand`,
   `Off Hand`, `Ammunition`, and `Tool` in the row below. There is no `Back`
   slot, and no item of the catalog equips to `Shoulders` yet. Press B. Expected
   result: Inventory opens again, and Equipment stays where it was.
3. Press F3 and choose `Open Bank` on the `Storage` tab. Expected result: the
   storage window opens directly left of Inventory with `Bank` and `Recovery`
   tabs and the Bank in rows of five. Neither other window moves.
4. Close each window with its `X`. Expected result: an `X` closes only its
   window. Press B and C, press F3 and choose `Open Bank`, and press Escape four
   times. Expected result: each Escape closes one thing, the newest first: the
   storage window, the Admin menu, Equipment, and Inventory, while the cursor
   stays free.
5. Look at the slots and hover items. Expected result: every slot is a square
   of the same size with the same thin neutral rim. The bow, pack, and ring
   have distinct silhouettes over shaded stone. No second frame surrounds
   the item. The stone fades toward the center. A soft light appears just
   inside the rim on hover and clears on exit. The stack quantity sits in
   the lower-right corner and the Sealed Letter shows a `P`. Empty slots are
   darker. Empty equipment slots show a
   faint picture of what they take, such as a helmet or a ring, and the empty
   specialized Traveler's Pack slots a potion, an ore, or arrows. A tooltip
   shows the item's name, category, quantity, weight, equipment slots,
   policies, and slot, for an occupied specialized slot also its accepted types.
   The tooltip of the Leather Jerkin shows `+10 Health` and `+4 Armor` below
   `Equips to Body`, then `Gear Power 18`, and the tooltip of the Copper Ring
   shows `+5 Health` and `Gear Power 5`. The Training Shortbow, which has no
   stats, shows `10-18 Damage`, `Speed 2.40`, `5.8 damage per second`, and
   `Gear Power 35`, and the Iron Sword `Gear Power 38`, a whole number for its
   37.5. The Bronze Arrows show
   `Adds 1-3 Damage` right below `Equips to Ammunition` and no Gear Power line
   while the main hand is empty or holds the Iron Sword. With the Training
   Shortbow equipped they show `Gear Power 5 with Training Shortbow` below it,
   in the inventory and in the Ammunition slot alike, and the bow's own tooltip
   still shows `Gear Power 35`. An item with neither damage nor stats, such as the Iron Ore, shows no
   such line.
   With the Outfits Test Pack, the Leather Boots show `+2 Armor` and
   `+1 % Dodge Chance`. The carry meter is cyan up to its marker.
6. Type `ore` into the search field, then `MATERIAL`, then clear it. Expected
   result: every item whose name or category does not contain the text dims, in
   all open windows, and typing `b`, `c`, `i`, or `l` there never toggles a
   window; the full check of the keys while typing is
   [Windows, Escape, And Keys While Typing](#windows-escape-and-keys-while-typing).
7. With the windows open, left-click the ground beside them, right-click it,
   and scroll there, then do the same on a window. Expected result: the world is
   not dimmed. Beside the windows the character walks, keeps steering while the
   button stays down, the world menu opens, and the camera zooms. On a window
   nothing reaches the world: the character stays, and the wheel scrolls the
   window.
8. Press B and C, choose `Open Bank` on the Admin menu's `Storage` tab, close
   the Admin menu, and set the Game view to 1920x1080 and then to 1024x768,
   with the windows open. Expected result: at both sizes all three windows
   start at the same height below the player frame. The Bank's window, which
   stands over the right end of the bars, ends above the action bar, its
   refusal line, and the cast bar's place, with room above that for a rising
   `+N XP` label, so it covers no slot and no key, and its slots scroll with
   the wheel. Equipment ends above chat, with all chat tabs visible and
   clickable. Scroll down to the last stat if needed. Inventory on the right
   ends above the experience row. Each resize fits the open windows at once.

### Equip, Unequip, And Swap

1. Drag the Training Shortbow, the Leather Jerkin, the Starter Pickaxe, or the
   Copper Ring from Permanent Inventory onto a compatible empty equipment slot,
   then back onto an empty Permanent slot. Expected result: valid targets
   light up green and invalid ones red, the dragged icon with its quantity
   trails beside the pointer without covering the target, the slot it came from
   fades while you drag, and the item lands where you drop it.
   The carry meter drops by the item's weight when it is equipped and regains
   it when the item returns to carried storage.
2. Drag a second compatible item onto an occupied equipment slot. Expected
   result: the two swap, and the previously equipped item takes the slot the
   new one came from.
3. Equip the shortbow. Expected result: `Off Hand` shows a lock on a red slot,
   and its tooltip names the shortbow.
4. Click a slot without dragging. Expected result: nothing moves.
5. With Equipment open, start dragging the Copper Ring and hold it. Expected
   result: `Ring 1` and `Ring 2` glow softly in gold and slowly pulse, and no
   other equipment slot does. Drop it back on its slot, then drag the Iron Ore.
   Expected result: the glow ends with the drop, and no equipment slot glows for
   the ore.

### Gear Raises The Maximum Health

Needs the stack and a character in `Local Shard 1` with the
[Equipment Test Pack](#test-packages), out of combat and at full health, with
nothing on its body.

1. Read the top-left frame. Expected result: `Health 50 / 50`.
2. Equip the Leather Jerkin, which gives +10 Health. Expected result: the frame
   shows `Health 50 / 60` at once; equipping does not heal.
3. Wait about 10 seconds. Expected result: the health climbs by 1 every second
   to `Health 60 / 60`.
4. Unequip the jerkin into Permanent Inventory. Expected result:
   `Health 50 / 50` at once.
5. Equip the jerkin again and wait for `Health 60 / 60`. Press F2, click
   `Leave Shard`, wait at least 25 seconds, and click `Enter World`. Expected
   result: the character comes back with the jerkin on at `Health 60 / 60`,
   not at 50.

### Stats And Gear Power In The Equipment Window

Needs the stack and a character in `Local Shard 1` with the
[Equipment Test Pack](#test-packages), with no weapon, shield, armor, or ring
equipped; shirts and trousers carry no stats.

1. Press C and read the block below the equipment slots. Expected result: a
   line, then `Gear Power 0`, then two columns of six stats in the order Health,
   Mana, Melee Power, Ranged Power, Magic Power, Healing Power down the left and
   Critical Chance, Armor, Magic Defense, Penetration, Block Chance, Dodge
   Chance down the right: `Health 50`, `Mana 100`, every other stat `0`, and
   the three chances as `0 %`. Armor and Magic Defense of 0 show no example
   line. The window still ends well above the bottom of a 1920x1080 screen.
2. Equip the Leather Jerkin and the Heater Shield. Expected result: at once,
   together with `Health 50 / 60` in the top-left frame, the block shows
   `Gear Power 44`, `Health 60`, `Armor 7` with `15 % off a hit of 10` below
   it, and `Block Chance 10 %`; nothing else changes.
3. Unequip both into Permanent Inventory. Expected result: the block shows the
   values of step 1 again. Equip the Bronze Arrows alone: still `Gear Power 0`.
   Equip the Training Shortbow as well: `Gear Power 40`, the bow's 35 plus 5
   for arrows of 1-3 at the bow's speed of 2.40. Swap the bow for the Iron
   Sword: `Gear Power 38`, its 37.5 alone, because a sword fires no arrows.
   Unequip all three.
4. Equip both again, press F2, click `Leave Shard`, wait at least 25 seconds,
   and click `Enter World`. Expected result: the block shows the values of
   step 2 as soon as the Equipment window opens.
5. For a local test, stop GameService and SimulationWorker, set
   `statRules.weaponDamageGearPowerValueHundredths` in
   `content/items/catalog.json` to `1200`, run
   `dotnet run --project tools/ItemCatalogCompiler`, and start both services.
   Expected result: the Training Shortbow's tooltip shows `Gear Power 70`, and
   with the Bronze Arrows equipped beside it the block shows `Gear Power 80`;
   no stat changes. With the field removed, the compiler stops with
   `statRules.weaponDamageGearPowerValueHundredths is required and must be between 0 and 100000.`.
   Undo the change with
   `git restore content/items src/Shared/WorldData/Generated`, run the
   compiler again, and restart both services.

### Character Preview

1. Press C. Expected result: your character stands on the pedestal facing you
   and breathes in its idle, dressed as the body in the world, with its hair and
   helmet, and holding its weapons. Its edges are clean against the window, with
   no dark box around it.
2. Drag left and right across the character. Expected result: it turns around
   its height and stops when you stop; the world camera does not move, and the
   character in the world does not walk.
3. Equip and unequip the Leather Jerkin and the Training Shortbow. Expected
   result: the character in the window changes at once, together with the body
   in the world.
4. Start mining an Iron Vein with the Starter Pickaxe and press C. Expected
   result: the body in the world swings the pickaxe, and the character in the
   window stands in its idle without it.
5. On the Admin menu's `Look` tab, press `>` on the `Body` row and then on the
   `Hair` row. Expected result: the window shows the woman at once, then with the
   other hair.
6. Close the window. Expected result: nothing of the stage shows in the world,
   and the frame rate is the same as before the window opened.

### Ammunition

1. Hold Shift and drag the 100 Bronze Arrows from the Bag's ammunition slot onto
   the empty `Ammunition` equipment slot. Expected result: the slot glows while
   you drag, the dragged icon shows `50`, no window asks, 50 land in the slot,
   50 stay in the Bag, and the weight drops by 50.
2. Hold Shift and drag the Bag's 50 arrows onto the equipped stack. Expected
   result: 25 top it up to `75`, and 25 stay in the Bag.
3. Hold Shift and drag the equipped arrows onto the Bag's arrows. Expected
   result: 37 go back, the Bag shows `62`, and 38 stay equipped.
4. Shift+right-click the Bag's arrows. Expected result: 31 top up the equipped
   stack to `69`, and 31 stay in the Bag.
5. Ctrl+click the equipped arrows. Expected result: a `SPLIT STACK` window asks
   for a quantity, starting at `34`. Enter `40` and press Enter. Expected
   result: the arrow icon with `40` follows the pointer. Click the ground beside
   the windows. Expected result: the character does not walk, and the arrows
   are put back. Ctrl+click the arrows again, choose `40`, and click the
   Leather Jerkin. Expected result: the game messages say why, and the arrows
   stay on the pointer. Click an empty Permanent slot. Expected result: 29 stay
   equipped, the 40 land there, and the weight rises by 40.
6. Drag the 40 arrows onto the Bag's arrows, then drag the equipped stack onto
   them. Expected result: the Bag shows `100` again, and the weight is back at
   `1040 / 2500`.

### Bags And Specialized Slots

1. Drag the empty Traveler's Pack from Permanent Inventory into a general slot
   of the equipped Bag and back. Drag the empty Traveler's Pack in the Bank to
   Permanent Inventory and back. Expected result: every move commits.
2. Drag the equipped Traveler's Pack, which holds items, onto ordinary
   Permanent, Bag, and Bank slots. Expected result: every destination rejects
   it, because a Bag with items moves only as a whole aggregate.
3. Drag the potions, the ore, and the arrows out of their specialized slots and
   back. Drag the shortbow onto a specialized slot. Expected result: the
   supplies move freely, and the specialized slot rejects the shortbow.

### Bank Stacks And Swaps

1. In the Bank, hold Shift and drag the Iron Ore stack of 20 onto an empty Bank
   slot. Then drag the new stack back onto its peer. Expected result: 10 stay,
   10 form a new stack, which can be moved once the server has confirmed it, and
   the merge restores 20. Hold Shift and drag the 20 onto the stack of 19.
   Expected result: 10 top it up to 29. A Shift drag onto the potion lights red.
2. Shift+right-click the Iron Ore stack of 29 in the Bank. Expected result: 14
   top up the Iron Ore in the Bag's ore slot to 19, and 15 stay in the Bank.
   Shift+right-click the Bag's 19 ore. Expected result: 9 top up the first Bank
   ore stack.
3. Drag two unlike items between compatible occupied ordinary slots. Expected
   result: they exchange slots. Repeat against an incompatible specialized slot.
   Expected result: neither moves.

### Destroy An Item

1. Drag the Cooked Trout out of the Inventory window and drop it on the world.
   Expected result: the character does not walk, and a `DESTROY ITEM` window
   asks whether to destroy the Cooked Trout, with its quantity when it is a
   stack. Press `Cancel`. Expected result: the trout
   stays. Drop it outside again and press `Destroy`. Expected result: the trout
   disappears at once and stays gone after a rejoin.
2. Drop the Sealed Letter outside. Expected result: no dialog opens, and the
   game messages say `This item cannot be destroyed by the player.`
3. Hold Shift and drag half of the Iron Ore stack outside. Expected result: no
   dialog opens, and the game messages say
   `Drag the whole stack out of the windows to destroy it.`

### Recovery Deliveries

1. On the `Recovery` tab, drag either item of the prepared delivery onto a
   Permanent or Bank slot. Expected result: the whole delivery leaves Recovery
   Storage, and both of its items appear in the chosen container.

### Carry Weight And Encumbrance

Start from `1040 / 2500` with the Bank stacks of the Full Inventory Test Pack.

1. Move the Bank ore stack of 20 to Permanent Inventory. Expected result:
   `2240 / 2500`.
2. Move the Bank ore stack of 19. Expected result: `3380 / 2500`, above 100
   percent, so the speed drops and the carry meter turns amber past its marker.
3. Move the single Bank potion, then the empty Bank Traveler's Pack. Expected
   result: `3400 / 2500`, then exactly `3500 / 2500` with `Load 140%` and
   `Move speed 20%`; the carry meter is full and red.
4. Try to move the Bank arrows into carried storage. Expected result: the
   target lights red, the server would reject the move, and the weight stays
   at `3500 / 2500`.
5. Walk. Expected result: the character walks at a fifth of its speed, and
   the body walks slower without sliding.

The Encumbrance 100% and 140% packs give a fresh character the two limits
directly.

### Right-Click Moves

Give the character the Equipment Test Pack.

1. Press C and B and right-click an equippable item in Permanent Inventory.
   Expected result: it lands in its equipment slot at once; a ring takes
   `Ring 1` and a second ring `Ring 2`. Right-click an equipped item. Expected
   result: it goes back to the first free inventory slot.
2. With the Heater Shield equipped, right-click the Training Shortbow. Expected
   result: the shield moves to the inventory, and the bow takes the main hand.
3. Open the Bank from the Admin menu and right-click an inventory item, then a
   Bank item. Expected result: the first goes into the Bank, topping up a stack
   of the same item, and the second comes back to the inventory.
4. Close the storage window and right-click an item that has nowhere to go,
   such as an ore. Expected result: the game messages say why nothing moved.

The right-click at a vendor and on corpse items is checked in [Vendor](#vendor)
and [Loot All](#loot-all).

### Rejoin

1. Leave to CharacterSelect and join again. Press B.
2. Open the Bank and Recovery Storage from the Admin menu several times.

Expected result: every item location, quantity, carry value, and the revision
come back without loss or duplication, and the item labels stay stable.

## Vendor

Mira's `Trade` capability opens the General Store. It sells every offer of
`content/items/vendors/vendor.city_general_store.json` at its item's value with
unlimited stock, and buys every carried item with a value except quest items
for 40 percent of the value, rounded down on the total, without buyback.

1. Join with a new character and press B. Expected result: the bottom of the
   Inventory window shows `100 Gold`; an existing character keeps its balance.
2. Left-click Mira and choose `Trade`. Expected result: the interaction reports
   `Trade is open while this interaction stays open.`, and the storage window
   opens beside Inventory on its `Trade` tab, titled `GENERAL STORE`, with
   `You have 100 Gold`. The offers are listed in the profile's order: the Bronze Arrow,
   the Minor Healing Potion, the Minor Mana Potion, the Cooked Trout, the
   Starter Pickaxe, the Woodcutting Axe, the clothes, the wool robe and hood in their three colors,
   the Nasal Helm, and then the Iron Sword, the Oak Staff, the Iron
   Greataxe, and the Heater Shield, each with its icon and unit price, such as
   `50 Gold each` for the Starter Pickaxe. Each offer has a quantity field, `1`
   by default, and a button that names the total while you type, such as
   `Buy 50 Gold`.
3. Click `Buy 50 Gold` next to the Starter Pickaxe. Expected result: the
   Trade tab reports `Purchased.`, the pickaxe appears in carried storage at
   once, and the balance shows `50 Gold`.
4. Mine five Iron Ore as [Mining](#mining) describes, return to Mira, choose
   `Trade`, and drag the ore stack onto the `Sell` slot. Expected result: the
   slot shows the ore's icon, and its tooltip names `Iron Ore` and `Offered to
   General Store`; a quantity field shows the whole stack, and the button reads
   `Sell 5 for 20 Gold`. Enter a smaller quantity to sell part of the stack, or
   click `Cancel` to discard the sale.
5. Click the sell button. Expected result: the Trade tab reports `Sold.`, the stack
   shrinks by the sold quantity, and the balance rises by 4 Gold per ore,
   rounded down on the total.
6. Right-click a carried item while the `Trade` tab shows. Expected result: it
   shows in the `Sell` slot with `Sell <n> for <total>`, and nothing is sold
   until you confirm.
7. Read the newest ledger rows:

   ```powershell
   docker compose exec postgres sh -lc 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c "select character_id, source_kind, delta, balance_after from character_currency_ledger order by id desc limit 10;"'
   ```

   Expected result: the character has a `starting_balance` row of `100`, a
   `vendor_purchase` row of `-50`, and one `vendor_sale` row per sale, and each
   `balance_after` is the previous balance plus `delta`.

### Vendor And Gathering Commands On The Worker Item Route

The Economy module runs the vendor and gathering operations of the worker item
route. Its tests check them against a real PostgreSQL database through the
route's JSON, its services, and the item transaction kernel. Start the test
containers and set the variables as in
[Quest Commands On The Worker Quest Route](#quest-commands-on-the-worker-quest-route),
and run:

```powershell
dotnet test tests/Server/Mmorpg.GameService.Economy.Tests --configuration Release
```

Expected result: every test passes and none is skipped. Among them, purchases,
sales, and gathering yields commit with their ledger rows and carried placement;
every invalid part of a vendor or gathering request gets its pinned status,
code, and message from the route, a field of the wrong type in Development and
in Production alike; the vendor and gathering traces match their goldens; and
two gathering yields of an Iron Vein bring the errand's `ore` to 2, with the
quest log change in the worker response.

## Gathering

An Iron Vein yields one Iron Ore every 3 seconds to a character with a pickaxe
in the `Tool` slot. It holds 5 ore for everyone together, and a depleted vein
returns after 30 seconds. An Oak Tree works the same with a Woodcutting Axe and
yields Oak Logs. The quarry with seven Iron Veins lies southeast of the town,
and the oak grove with four Oak Trees south of the town behind the `OAK GROVE`
sign; the stress arena has nine Iron Veins east of its spawn.

### Mining

1. With the Starter Pickaxe in carried storage but not equipped, left-click an
   Iron Vein. Expected result: the character walks into range and the
   interaction opens, but the panel reports `Equip a gathering tool in the Tool
   slot to gather here.` and nothing is mined.
2. Press C, drag the pickaxe onto the `Tool` slot, and click `Mine` in the
   interaction panel. Expected result: mining starts. The panel shows `Mine...`
   with a progress bar that fills every 3 seconds and `Gathered <n> Iron Ore.`,
   every ore appears in carried storage, and the carry weight rises. From now
   on, clicking an Iron Vein starts mining as soon as its interaction opens.
3. Keep mining. Expected result: after the fifth ore the vein switches to its
   depleted model for every client, mining stops, and the panel reports `The
   resource node is depleted.` The depleted vein cannot be targeted, and about
   30 seconds later it returns and can be mined again.
4. Start mining a vein that has ore left, then click the ground. Expected
   result: mining stops as soon as the character moves, no further ore arrives,
   and the panel reports `Moving stopped gathering.` until the interaction
   closes.
5. With the [second client](#add-a-second-client), mine the same vein with
   both. Expected result: both clients see the vein deplete at the same moment,
   and the second player's mining stops then too.

### Woodcutting

1. Buy a Woodcutting Axe from Mira for 50 Gold, or grant the Equipment Test
   Pack, which holds both tools. With the pickaxe still in the `Tool` slot, walk
   through the town's south gate to the oak grove and left-click an Oak Tree.
   Expected result: the character walks around to the trunk, the interaction
   opens, the panel reports `Woodcutting Axe required in the Tool slot.` at
   once, and no gathering starts.
2. Click the ground on the far side of the tree. Expected result: the character
   walks around the trunk, never through it.
3. Drag the Woodcutting Axe onto the `Tool` slot and choose `Chop down Oak
   Tree` in the tree's world menu. Expected result: the panel shows `Chop...`
   with a progress bar and `Gathered <n> Oak Log.`, one log every 3 seconds.
   After the fifth log the tree turns into a stump with a pale cut face and wood
   chips for every client, and about 30 seconds later the whole oak returns.
4. Sell the logs at Mira. Expected result: `Sell 5 for 20 Gold`.

### Tools In The Hands

Give the character the Equipment Test Pack.

1. Equip the Iron Sword in `Main Hand`, the Heater Shield in `Off Hand`, and the
   Starter Pickaxe in `Tool`. Expected result: the character holds the sword
   and the shield, and no pickaxe.
2. Mine an Iron Vein. Expected result: when mining starts, the sword and the
   shield disappear, and the character holds the pickaxe in both hands and
   swings it, two strokes per ore.
3. Click the ground. Expected result: the character stops swinging and walks at
   once; as soon as mining stops, the pickaxe disappears and the sword and the
   shield are back.
4. Equip the Woodcutting Axe in `Tool` and chop an Oak Tree. Expected result:
   the character swings the axe diagonally down while it chops, and once it
   stops, the axe disappears and the hands hold what they held before.
5. With the second client watching, mine a vein with the first. Expected
   result: the second client sees the first character hold and swing the
   pickaxe while it mines, and put it away when it stops.
6. Walk the second client about 80 m away while the first mines, stop the
   mining, and walk back. Expected result: the first character holds its sword
   and shield when the second client comes near, not the pickaxe.

## Server Capacity

No Unity Editor steps are needed, and nothing is measured or started by:

```powershell
./tools/Get-Capacity.ps1 -Players 20000,100000,1000000
./tools/Get-Capacity.ps1 -Compare
./tools/Measure-Capacity.ps1 -Plan
```

The first prints, for each number of players, the Shards, the Shard Groups, the
computers, what runs out first and one line for every kind of server, without a
line about a missing run. It ends with the path of a page: open it and check that
it shows the same numbers. The second prints each prediction beside what was
measured, and the third a table of the steps.

To try the measurement itself, run its smallest step in about three minutes:

```powershell
./tools/Measure-Capacity.ps1 -Steps group-500 -Folder artifacts/capacity/try
```

It ends with exit code 0 and `group-500/run.json` in that folder, and leaves no
`shooter-mmo-stack-stress` container behind.

## SocialService Benchmark

With Docker running and the [test settings](../tests/README.md#databases-and-redis)
in `.env`, run from the repository root. No Unity Editor steps are needed.

```powershell
./tools/Measure-Social.ps1 -Players 1000 -GroupSize 100
```

Expect one passing benchmark and a JSON result with 1000 connections,
11880 presence updates, 500 delivered and acknowledged letters and 1000
session updates. Repeat with `-Players 5000` for five times those counts.
Check the [phase timings](STACK_STRESS_TESTING.md#socialservice-websocket-benchmark)
and verify that any container the script started is gone.

Real SocialService processes are measured with 8 GB of free memory by:

```powershell
./tools/Measure-SocialInstances.ps1 -Instances 1 -Players 10000
```

Expect one table with six phases after about two minutes, as [One And Several
SocialService Processes](STACK_STRESS_TESTING.md#one-and-several-socialservice-processes)
describes, and no `Mmorpg.SocialService` process or test container afterwards.

To check that messages do not wait for each other, let every player do twice as much:

```powershell
./tools/Measure-SocialInstances.ps1 -Instances 2 -Players 10000 -Multiple 2 -Phases normal
```

Expect the row `normal` with True under `held` after about two minutes, so every call was
answered and the slowest 1 percent of each kind took less than a second.

## DirectoryService Load

With Docker running, the [test settings](../tests/README.md#databases-and-redis) in
`.env` and 8 GB of free memory, run from the repository root. No Unity Editor steps
are needed.

```powershell
./tools/Measure-Directory.ps1 -Players 500 -Seconds 3
./tools/Measure-Directory.ps1 -Players 500 -Seconds 3 -Proxy
```

Expect a table with `logins`, `visits x1` to `visits x8`, `whole` and `return` from the
first and `requests x200` to `requests x1000` from the second, each with True under
`held` and 0 under `failed`, as [DirectoryService Under
Load](STACK_STRESS_TESTING.md#directoryservice-under-load) describes. Afterwards no
`Mmorpg.DirectoryService` process and no container named `shooter-mmo-tests-` or
`shooter-mmo-proxy-` is left.

## Social Window

[Start the stack](#start-the-stack) and [add a second client](#add-a-second-client).
Sign in on different accounts with at least one character each. Keep both
clients on Character Select.

1. On Character Select press `O`. Check Friends, Requests and Blocked.
   Type a name with an o in it. The field keeps focus and Enter does not
   enter the World. Escape leaves the field. Press `O` to close and reopen.
2. Enter the other character's whole name and choose Add friend. Check
   the privacy explanation and accept in Requests on the other client.
   Each sees the other at Character Select. Enter the World on one client.
   The other should see its active character and Shard after verification.
3. In the World use `O` to choose Do Not Disturb, then Invisible. Check
   the first status retains the location and the second shows Offline.
   Join the same Shard on the second client. Run
   `./tools/LocalStack.ps1 Stop Social`. Expect Social offline.
   Keep moving and send a Shard message. Both clients should receive it.
   Run `./tools/LocalStack.ps1 Start Social`. Wait up to 30 seconds for
   the next retry. The friendship returns and Invisible stays hidden,
   without logging in or joining again. Run `./tools/LocalStack.ps1 Status`
   and check that only the SocialService process id changed.
4. Choose Visible. Right-click a received chat
   line, choose Block and confirm. Check the friendship disappears, the
   filter finishes saving and chat and party invitations stop. Unsilence
   all must leave the block in force. Reconnect as a different character
   on the blocked account. The same restrictions apply.
5. On Blocked choose Unblock. After the worker heartbeat chat can arrive
   again. No friendship returns until a new request is accepted.

## Shard Invitations

Use the [Social window setup](#social-window) with two visible friends
and [both local Shards](LOCAL_DEVELOPMENT.md#run-the-stress-arena-shard).
For a capacity test run the second worker in its own terminal with two places.

```powershell
dotnet run --project src/Server/SimulationWorker --launch-profile StressArena -- --SimulationWorker:MaxConnections=2
```

1. Enter Local Stress Arena as A. At Character Select on B check that A
   appears on that row. Have A press `O`, open Friends and choose Invite
   here. On B open Requests, check A's name and the destination, then
   decline. Neither client should move.
2. Enter Local Shard 1 as B. After the one-minute invitation limit,
   invite B again. Before accepting, use a third account to join Local
   Stress Arena. It should take the last place. On B choose Join Shard.
   Check that B leaves normally and stays at Character Select. The arena
   shows Full. Refresh and normal selection still work. B must never enter
   another Shard automatically.
3. Free the last place and wait for the body to leave. Invite B at
   Character Select with a character chosen. Accept and check that B enters
   A's Shard without joining a party.
4. Repeat from different Worlds with room at the destination. Check the
   body countdown and Cancel transfer. Cancel once and check that B stays
   at Character Select. Repeat without cancelling and check that B enters
   A's Shard after the countdown.
5. Leave an offer unanswered for 60 seconds. It should disappear. Repeat
   with the inviter going Invisible or blocking the recipient while the
   offer is open. No old offer should move either player.

## Private Messages

Use the [Social window setup](#social-window) with two accounts. Start
at Character Select with two characters on one account. When available
use different Shards for the two players.

1. Accept a friendship. Press `O`, choose **Message** beside the friend,
   choose a character beside **Write as** and send `<b>hello</b>`.
   The tags appear literally. Expect Delivered after the other client
   receives the message and Read once its focused window shows the row.
2. Sign the recipient out. Send a message and expect Sent. Sign back in
   and check that delivery resumes. With more than eight unread messages,
   open the newest page and check that older rows stay unread until seen.
   Open **Older** and **Newest** and check for missing or duplicate rows.
3. Mute the conversation. A new message increments Messages without
   adding a launcher badge. Try Do Not Disturb, then Invisible. Reading
   while Invisible must leave the sender's receipt unchanged.
4. Switch characters. Friends keep their thread. Remove the friendship
   and try sending again. The old thread is readable. With Friends only
   the send fails and leaves the draft. Choose Everyone on the recipient,
   enter the World visibly and address the exact active name in Messages.
   Expect a separate conversation. An offline, hidden or blocked target
   gets the same generic refusal. No alternative character is offered.
5. Restart SocialService as in [Social Window](#social-window). Check that one
   pending send appears at most once and earlier receipts survive.
   Sign out and check that another account cannot see the previous inbox.
   No Unity asset or Inspector changes are required.

### Two SocialService Instances

The local client connects to the first instance only, so this check uses the production-like
stack, whose proxy divides the players. It needs 4 GB of free memory.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-DeployStack.ps1 -SocialServices 2
```

Expected result: every line is `[ok]`. `friends on every instance` says that the four friends are
connected to both, and `friends before ...` the same before each stop and kill. The lines
`social-service stop`, `social-service kill` and the same for `social-service-2` say how long each
was away, and `every letter arrived` and `no letter twice` count the messages. `nobody away for
long` names the longest time that a friend was without a connection, usually about 5 seconds.

On the local stack, [start a second instance](LOCAL_DEVELOPMENT.md#two-socialservice-instances)
beside the first and do the checks above again. Expected result: nothing differs. Stop and start
`SocialService-2` meanwhile. Nothing happens in the clients.

## Shard Chat

Use the [party setup](#parties) with two accounts in sight on Local Shard 1.
No assets or scenes need editing. Use matching builds of all participants.

1. Press Enter, type `/s Hello <b>team</b>` and press Enter again. Check
   both clients for one copy, with the real name, literal tags and a Say
   bubble. Check that hotkeys work again after sending. Turn off Bubbles,
   then Say. Only the latter should hide the line in the list too.
2. Walk over 30 m away. Say stops reaching the other character. Before
   grouping, `/p ready` shows a refusal and keeps the text. Group up and
   send again. It reaches the other member even at a distance. Start a
   draft, press Escape, then Enter. The draft and last channel remain.
3. Send `/shard Hello`. The real Shard name labels it. On a new account
   immediately repeat it and check the wait notice and retained input.
   Rejoin the World. There is no replay and the wait still applies.
4. Right-click a received line and silence the sender. Check that messages
   and new party invitations from that account stop. Choose Unsilence all
   and check that they resume.
5. On a disposable stack set and lift a mute with the
   [operator commands](SERVICE_FEATURES.md#shard-chat). Allow ten seconds
   after each change. While muted the account sees a local end
   time and can read, move and play, but every send is refused.

Run the repeatable load check with the local stack stopped.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario chat-500
```

Check the [chat measures](STACK_STRESS_TESTING.md#chat-workload) for successful
echoes, bounded refusals, nonzero deliveries and no unexpected failures.

## Parties

[Start the stack](#start-the-stack) and [add a second client](#add-a-second-client).
Join Local Shard 1 on separate accounts. Keep both characters in view.

1. Right-click the second character and choose `Invite to party`. The usual
   left-click action stays first. Decline once, then invite again and accept.
   Both players see 2 / 4 and the leader has a crown. On a fresh invitation
   left unanswered, the buttons disappear after one minute.
2. Click the other member's frame. The friendly target appears. Tab skips
   that member. In range, cast Mend on a wounded member and check the health
   and mana updates. Moving out of sight keeps the frame but prevents a new
   selection from it.
3. With extra accounts, fill three seats, invite two more and have both
   accept. Exactly one joins and the other sees that the party is full.
   Hand over leadership with `...` and `Make leader`. The crown moves and
   only the new leader can remove another member.
4. Disconnect the leader. The oldest connected member gets the crown, and
   the missing member still occupies a seat. Rejoin with that character on
   the same Shard within five minutes. Its frame returns to normal and the
   new leader keeps the crown.
5. Use `Remove` and `Leave`. A party with one remaining seat disappears.
   On the development PvP Shard the former members can target one another
   for attack immediately.

### Shared Kills

Use the [party setup](#parties) and equip the attacker with the
[Equipment Test Pack](#test-packages). Use level 1 characters with the
same active wolf kill objective.

1. With two nearby members, kill a level 2 Frostwolf. Only one player
   needs to attack. Both get 13 XP and one objective count. Other players
   see the grey nameplate. The two members see one body and can claim only
   their assigned stacks. Loot All respects ownership. A full inventory
   leaves the stack reserved. Check the rotation across several kills,
   counting every dropped stack, including arrows.
2. After the first hit, remove the other player and invite a replacement.
   Finish the same fight. The original member still gets credit in range
   and the replacement gets none. Repeat with the tagger beyond 100 m.
   The remaining eligible member gets all 25 XP. Reset the Mob and tag
   again to check that the new roster applies.
3. At the Frostwolf Alpha, damage the boss with one character. Restore missing
   health to that character with Mend on another. Keep a third nearby
   without assisting. The first two receive individual rewards, the third
   receives none. Healing only full health does not qualify.
4. For rare items and Gold, run the isolated fixture from the repository
   root. It supplies test drops without changing the shipped economy.

```powershell
dotnet test tests/Server/Mmorpg.SimulationWorker.Tests --filter "FullyQualifiedName~SharedKill"
```

Expect one stack per entry, one winner per rare stack, rotating remainders,
and unchanged claim rights after the party disbands. In a test catalog
with a rare entry, check the countdown and `Roll` / `Pass` below the
frames, including a 30 second timeout with no votes.

## Combat

In Development World 2, five Frostwolves patrol the wolf woods southwest of
town, the Frostwolf Alpha stands in its lair at `(-160, 0, -160)`, and three
defensive Wary Frostwolves stand in the meadow south of town around
`(-12, 0, -92)`. A [Scorpion](#scorpion) guards the approach to the quarry.
A [Reef Crab](#reef-crab-and-mob-appearances) lives on the beach.
Give the character the Equipment Test Pack.

### Bow Combat Loop

1. Join `local-shard-1`. Expected result: SimulationWorker registers its shard
   without `shard_rule_set_unknown`. The Console shows `[CLIENT]
   Server-authoritative movement is active at 30 ticks per second with 15
   snapshots per second. Player versus player is allowed on this Shard.`, and
   the top-left combat frame shows `Health 50 / 50`, `Mana 100 / 100` with a
   full blue bar, and `No arrows equipped`, with no attack status line.
2. Press C and equip the Training Shortbow in `Main Hand` and the Bronze Arrows
   in `Ammunition`. Expected result: the frame shows `Arrows 500`.
3. Walk to the wolf woods with several clicks and hover a wolf. Expected
   result: `Attack Frostwolf` appears next to the pointer with the number of
   further options.
4. Left-click a wolf from more than 10 m away. Expected result: the target frame
   shows `Frostwolf` with `50 / 50`, the character walks to about 9 m and
   stops, the status reads `Attacking`, arrows fly, white damage numbers from 11
   to 21, the bow's 10 to 18 plus the arrow's 1 to 3, rise above the wolf's
   nameplate, its health bar slides down, and the arrow count
   drops by one per shot in the frame and in the inventory's `Ammunition` slot.
5. Click the ground while it fights. Expected result: the character walks there
   and does not turn back, the status line leaves the player frame, which grows
   shorter, the shooting stops, the arrow count stays, and the target frame
   stays with the wolf. Click the wolf again, and press Escape with no window
   open. Expected result: the shooting stops and the target frame closes. With
   the Equipment window still open, the first Escape closes it and the attack
   goes on.
6. Attack a wolf until it dies. Expected result: the target frame closes, the
   wolf leaves a corpse, and a new wolf appears at its spawn after 30 seconds.
   The corpse holds a Wolf Pelt and sometimes Bronze Arrows; looting it is
   checked in [Mob Corpses](#mob-corpses).
7. Unequip the bow and click a wolf. Expected result: the character does not
   walk, and the status reads `No weapon equipped`. Without arrows it reads `No
   ammunition`, and right after equipping the bow again it reads `Equipment
   changed` for about 1 second, during which the character cannot shoot.
8. Equip a small stack of arrows, such as 10 bought from Mira, and shoot until
   they run out. Expected result: the character keeps its target and reports
   `No ammunition`. A few seconds later, once the spent arrows are committed,
   the inventory and a fresh login show the same arrow count as the frame.
9. Shoot two or three arrows at a wolf, note the arrow count in the frame, and
   stop SimulationWorker with Ctrl+C within 5 seconds of the first shot, before
   the spent arrows are committed. Expected result: the worker logs
   `[SIMULATION] Realtime transport stopped.` before `Simulation worker
   local-simulation-worker-1 runtime <runtime> was marked offline.`. Start the
   worker again and log in. Expected result: the inventory shows the arrow count
   that the frame showed before the stop.

### The Target

Equip the Training Shortbow with Bronze Arrows and walk to the meadow south of
the town, where three defensive Wary Frostwolves stand, so they never attack first.

1. Stand about 15 m from the wolves with the camera turned toward them and press
   Tab. Expected result: a red ring lies flat on the ground under the nearest
   Wary Frostwolf, a little wider than its body, and the target frame shows
   `Wary Frostwolf` with `50 / 50` inside a red-edged health bar. The
   character neither walks nor shoots, and the player frame shows no attack
   status.
2. Press Tab three more times. Expected result: the ring moves to the next
   nearest wolf, then to the third, and then back to the nearest. The ring
   draws through no wall or wolf and throws no shadow.
3. Turn the camera with the arrow keys until no wolf is on screen and press Tab.
   Expected result: nothing changes; the ring stays under its wolf.
4. Turn back, press B, click into the inventory search field, and press Tab.
   Expected result: the target stays; press Escape twice to leave the field and
   close the window.
5. Left-click the wolf with the ring. Expected result: the status reads
   `Attacking`, the character walks into range and shoots, and the ring stays.
   Press Tab. Expected result: the ring moves to the next nearest wolf, the
   character turns to it, walks into range if it must, and shoots at it.
6. Press Escape with no window open. Expected result: the ring disappears, the
   target frame closes, the shooting stops, and the player frame shows no
   attack status.
7. Attack a Wary Frostwolf until it dies. Expected result: the ring disappears with
   the target frame when it dies.
8. Lure a Frostwolf more than 30 m from where its fight started, so it turns
   home, and hover it. Expected result: the wolf is still the target, the target
   frame shows it with `Returning home`, the red ring follows it home, and
   nothing is shot; `Select Frostwolf` appears next to the pointer. Press Escape
   and left-click the wolf. Expected result: the frame and the ring come back,
   and nothing is shot.
9. Press Tab while the character stands, then click the ground a few times and
   hold the button to steer a walk. Expected result: the character walks, and the
   ring and the target frame stay. Open a corpse, mine a vein, or talk to an NPC
   with the wolf as target. Expected result: the ring and the frame stay. Press
   Tab. Expected result: they move to another wolf. Press Escape until no window
   or panel is open, and once more. Expected result: they go.

To check the friendly ring, [form a party](#parties) and select the other
member. Expect a green ring and `Select <name>` even on a PvP Shard.
`Tab` skips that member.

### Gear Stats In A Fight

Needs a character with the Equipment Test Pack and the Leather Boots and Leather
Gloves, such as from the Outfits Test Pack, near the Frostwolves.

1. Without armor, let a Frostwolf bite the character a dozen times and note the
   damage numbers above the character. Expected result: plain white numbers from
   4 to 9.
2. Equip the Leather Jerkin, the Leather Boots, and the Leather Gloves, and let
   the wolf bite again. Expected result: with 8 Armor the numbers are lower, 3
   to 7, so the wolf bites for less than before; now and then, about one bite in a
   hundred, `Dodged` rises in light grey instead of a number, and the health
   stays.
3. Equip the Heater Shield in the off hand and let the wolf bite a few dozen
   times. Expected result: about one bite in ten shows its number followed by
   `(Blocked)`, such as `2 (Blocked)`, about a quarter of the damage, never 0.
4. To see critical hits and dodges quickly, raise a chance for a local test:
   stop GameService and SimulationWorker, set the `critical_chance` value in
   `content/items/definitions/armor.leather_gloves.json` and the
   `dodge_chance` value in `content/items/definitions/armor.leather_boots.json`
   to `40`, run `dotnet run --project tools/ItemCatalogCompiler`, and start
   both services again. Equip the gloves and attack a wolf with the Iron Sword.
   Expected result: the gloves give at most 40 percent, and about 4 hits in 10
   show a larger number with an exclamation mark, such as `24!`, about twice a
   normal hit. With the boots on, about 1 bite in 10 shows `Dodged`, since Dodge
   Chance stops at 10 percent. Undo the change with
   `git restore content/items src/Shared/WorldData/Generated/Items`, run the
   compiler again, and restart both services.

### Mob Stats And Mob Power

A Mob's stats and stat multiplier are in its combat profile, which is written
with values or from a Power, as
[Mob Combat Profiles](../content/README.md#mob-combat-profiles) describes, and
its Mob Power shows only in the Mob table.

1. Print the Mob table:
   `dotnet run --project tools/MobTable --configuration Release`. Expected
   result is six rows sorted by Mob Power with a multiplier of `100 %`.
   The Rabbit comes first, then the two smaller wolves, the Reef Crab and
   the Scorpion at Power `28.1`, then the Frostwolf Alpha at Power `129.2`.
2. For a local test, stop GameService and SimulationWorker, and in
   `content/actors/catalog.json` give the `mob.feral_wolf` combat profile the
   stats `{ "statId": "armor", "value": 20 }` and
   `{ "statId": "dodge_chance", "value": 10 }`. Run
   `dotnet run --project tools/WorldActorCompiler` and print the Mob table
   again. Expected result: both wolves show `armor 20, dodge_chance 10` and Mob
   Power `71.0`, and the Frostwolf Alpha keeps `129.2`.
3. Start both services, and attack a Frostwolf with the Iron Sword. Expected
   result: the damage numbers are 8 to 15 instead of 11 to 19, and about one hit
   in ten shows `Dodged`. To see that a dodge starts a fight, raise
   `dodge_chance` to 100 in the profile and its `highestValue` in
   `content/items/catalog.json` for this test, compile both, and shoot an idle
   Wary Frostwolf, which shares the profile, with the Training Shortbow. Expected
   result: the first arrow shows `Dodged`, the wolf keeps its full health and
   its nameplate stays untagged, and it runs to the character and bites.
4. Set `statMultiplierPercent` of the same profile to `250` and remove the
   stats, then compile and print the table. Expected result: both wolves show
   125 health, `10-23`, `250 %`, and Mob Power `146.8`, now above the Frostwolf
   Alpha. A value of `0` or a stat such as `health` stops the compiler with an
   error that names the field, such as
   `combatProfiles[1].statMultiplierPercent must be between 1 and 10000.`.
   Undo the change with
   `git restore content/actors src/Shared/WorldData/Generated`, run the
   compiler again, and restart both services.
5. Write the same profile from a Power: set its `maximumHealth`,
   `minimumDamage`, and `maximumDamage` to `0`, and add a comma after
   `"statMultiplierPercent": 100` and then the field
   `"power": { "value": 180, "damageSpreadPercent": 40, "weights": [ { "part": "health", "weight": 50 }, { "part": "damage", "weight": 50 } ] }`.
   Run `dotnet run --project tools/WorldActorCompiler` and print the Mob table.
   Expected result: both wolves show 177 health, `10-22` every `1.8 s`, DPS
   `8.89`, `power 180` in the `Written` column, and Mob Power `180.6`, a little
   above 180 because the values are whole numbers. In
   `src/Shared/WorldData/Generated/Actors/core.actor-catalog.json` the profile
   holds these values and no `power`. With `maximumHealth` set back to `50`, the
   compiler stops with
   `combatProfiles[1].maximumHealth must be 0 when power is set, because the Power gives the values.`,
   and with the weight of `damage` removed it stops with
   `combatProfiles[1].power.weights must list damage, because a Mob without damage has no Power.`.
   Undo the change with
   `git restore content/actors src/Shared/WorldData/Generated` and run the
   compiler again.

### Combat Profiles In Actor Studio

Actor Studio edits combat profiles with values or from a Power and shows their
final values and Mob Power, as
[Actor Studio](../content/README.md#combat-profiles) describes. No service needs
to run.

1. Open `MMORPG > Tools > Content > Actor Studio` and click `Combat Profiles` in
   the toolbar. Expected result: the list shows `mob.feral_alpha` with
   `values | Mob Power 129.2` and `mob.feral_wolf` with
   `values | Mob Power 28.1`, and the problems panel shows `No problems found.`.
2. Select `mob.feral_alpha`. Expected result: `Used by` names the Frostwolf Alpha,
   and the `Result` section shows `Health 240`, `Damage 7-12 every 2.4 s`,
   `Damage Per Second 3.96`, `Stats none`, and `Mob Power 129.2`.
3. Set `Written With` to `Power`. Expected result: `Power` 129,
   `Damage Spread %` 26, the `Health` handle at 100 with `75.2 %` and `240`,
   the `Damage` handle at 33 with `24.8 %` and `7-12`, the six stats at 0, and
   the same `Result` as before.
4. Drag the `Health` handle to 50. Expected result: the shares, the values, and
   the `Result` follow the handle while it moves; at 50 the row shows
   `60.2 %` and `169`, the `Result` shows `Health 169` and
   `Damage 10-17 every 2.4 s`, and `Mob Power 129.3`, about the same Power.
   Drag the `Damage` handle to the left end: it stops at 1.
5. Press Ctrl+Z once. Expected result: the whole drag of the `Damage` handle is
   undone in one step; press Ctrl+Z again and the `Health` handle is back at
   100 with `Health 240`. Press Ctrl+Z once more: `Written With` is `Values`
   and the profile has its values again.
6. Select `mob.feral_wolf` and, for this local test, set its
   `Maximum Health` to `10`. Expected result: `Mob Power 0.0`, because
   1.3 x sqrt(10 x 72.2) - 50 is below 0 and any armed character beats it. Set
   `Written With` to `Power`. Expected result: the switch is refused,
   `Written With` stays `Values`, the profile keeps 10 health and `4-9`, and
   the status reads
   `The profile stays written with values. A Mob that any armed character beats has Power 0, so it cannot be written from a Power.`.
   Press Ctrl+Z once. Expected result: the wolf has 50 health and
   `Mob Power 28.1` again, so the refused switch left no undo step of its own.
   Select `mob.feral_alpha` again.
7. Click `New`. Expected result: `mob.feral_alpha.copy` appears, written with
   the same values, and is selected; `Used by no actor.`. Click
   `Preview Changes`, then `Save + Compile` and confirm `Write files`.
   Expected result: `git diff` shows the new profile added to
   `content/actors/catalog.json` and to
   `src/Shared/WorldData/Generated/Actors/core.actor-catalog.json`, and every
   other profile's text unchanged. Select `mob.feral_alpha` and click `Remove`:
   nothing is removed, and the status names the Frostwolf Alpha that uses it.
8. Restore the files with
   `git restore content/actors src/Shared/WorldData/Generated` and click
   `Reload` in the window.

### Weapons And Their Attacks

1. With the shortbow and arrows equipped, attack a wolf from about 9 m and
   watch the character. Expected result: the character holds the bow in the
   left hand, turns into an archer's stance with the right foot back, takes the
   string with the right hand, and draws it to the jaw while the bow bends and
   an arrow lies on the string. At the loose, 0.8 s after the attack starts, the
   string springs back and that arrow flies to the wolf, where the damage
   number rises. Click the ground right after the shot. Expected result: the
   character walks away while the arrow still flies and hits.
2. Attack a wolf and click the ground during the draw, before the loose.
   Expected result: the attack ends with a short fade, the arrow on the string
   disappears, no arrow flies, and the arrow count stays the same.
3. On both body models, equip the Iron Greataxe in `Main Hand` and attack a
   wolf. Watch from both front corners. The character steps forward on the
   left foot and turns through the swing as the damage number rises. Both
   hands stay on the haft during the swing. The elbows clear the torso and
   the wrists stay in line with the forearms through recovery. The left hand
   lets go on the return to idle. The right wrist stays relaxed in front
   of the hip.
4. Equip the Iron Sword and attack a wolf. Expected result: the character walks
   up to the wolf, into the sword's 2.5 m reach, and hits without an arrow;
   every attack is a cut with a step in, landing as the damage number rises,
   and the damage numbers show 11 to 19.
5. Watch these attacks from the second client. Expected result: it shows the
   same clips, the drawn string, and the arrows.

### Dual Wield

These checks cover the rules, the numbers, and the windows. Needs a second Iron
Sword: buy one from Mira with `Trade`.

1. Equip the Iron Sword in `Main Hand`, hover the second sword in the inventory,
   and right-click it. Expected result: the tooltip shows
   `Off hand: 50% damage` right after `6.3 damage per second` and still
   `Gear Power 38`; the right-click puts the sword into `Off Hand`. The
   Equipment window's Gear Power rises from the one sword's 38 to 56, as the
   off-hand sword counts its damage at half.
2. Attack a Wary Frostwolf. Expected result: the character walks into the swords'
   2.5 m reach, a damage number rises about every 1.2 seconds, and the numbers
   alternate between the main hand's 11 to 19 and the off hand's 6 to 10. A
   critical hit or a block shows as for any hit.
3. Click the ground in the middle of the fight and attack again. Expected
   result: the attack resumes with the main hand, and the blows come again
   about 1.2 seconds apart, alternating between the hands, not in pairs.
4. Move the off-hand sword to the inventory during the fight. Expected result:
   the status reads `Equipment changed` for a second, and then only 11 to 19
   rise, about every 2.4 seconds.
5. Put the Heater Shield into `Off Hand` and right-click the second sword.
   Expected result: the sword replaces the one in `Main Hand`, which goes to the
   inventory, and the shield stays. In a fight every hit shows 11 to 19, about
   every 2.4 seconds.
6. Move the sword out of `Main Hand` while a sword is in `Off Hand`, and attack.
   Expected result: the status reads `No weapon equipped` and no attack starts.
7. Equip the Training Shortbow, with `Off Hand` empty, and right-click an Iron
   Sword in the inventory. Expected result: the sword goes to `Main Hand`, the
   bow goes to the inventory slot the sword left, and `Off Hand` stays empty.

**Dual wield visuals.** Needs the [second client](#add-a-second-client) on
another character, near the first.

1. Equip an Iron Sword in `Main Hand` and the second in `Off Hand`. Expected
   result: the character holds a sword in each hand, both hands closed on the
   grips, also while it walks and jogs. Press C: the character on the Equipment
   window's pedestal holds both swords too. The second client sees both swords
   on the first character.
2. Attack a Wary Frostwolf and watch the swings from the side. Expected result: the
   cuts alternate right, left, right: the right hand's cut steps in with the
   left foot, and the left hand's cut is its mirror, the left arm cocking and
   cutting the same way and the step going in with the right foot, each landing
   as its damage number rises. The second client shows the same alternation.
3. Put the Heater Shield into `Off Hand`. Expected result: the shield replaces
   the left sword, and every attack is a cut with the right hand.

### Magic And Mana

1. Equip the Oak Staff in `Main Hand`. Expected result: the character holds the
   staff upright beside its right hip with the elbow bent and the crystal near
   its head, also while it walks and jogs; a shield in the off hand goes to the
   inventory, because the staff takes both hands.
2. Left-click a wolf from more than 10 m away. Expected result: the character
   walks to about 9 m and stops, and every 2.4 seconds it thrusts the staff
   toward the wolf while its left hand points at it. A glowing blue-white bolt
   leaves the crystal and flies to the wolf, white damage numbers of 10 to 18
   rise, and `Mana` in the combat frame drops by 5 per bolt.
3. Keep attacking until the mana runs out. Expected result: at 0 to 4 mana the
   status reads `Not enough mana`, the target stays selected, and no bolt flies.
   About 5 seconds after the last attack or hit, `In combat` disappears, and
   health and mana rise by 1 per second; at 5 mana the character casts again by
   itself.
4. Press F3 and, on the `Combat` tab, press `Restore health and mana`. Expected
   result: health and mana fill up at once.
5. Choose `Trade` at Mira. Expected result: the General Store sells the Oak
   Staff for 120 Gold.
6. Watch the cast from the second client. Expected result: it shows the staff
   held upright, the cast, and the bolt the same way.

### Abilities

Abilities are used from the ability bar at the bottom center, as
[Combat](GAME_FEATURES.md#combat) describes. Equip an Iron Sword in
`Main Hand`, or one in each hand, with no gear that adds Melee Power: the
Equipment window shows `Melee Power 0`. The steps expect the default bar,
Fire Bolt, Heavy Strike, and Mend in slots 1 to 3 and the rest empty, which a
new character has and [The Stored Ability Bar](#the-stored-ability-bar) puts
back at its end.

1. Look at the bar without a target. Expected result: ten separate square slots
   just above the experience bar, with the keys `1` to `9` and `0`
   in bold white with a dark outline in their top left corners. Fire Bolt's
   orange flame is dark in slot 1 because it needs a magic weapon. Heavy
   Strike's blue sword in slot 2 is dim with a bright red border because it
   needs a target. Mend's star and green leaves in slot 3 are fully bright.
   No initials cover the art. Slots 4 to 10 are empty frames.
2. Press `2`. Expected result: `You need a target.` shows in yellow with a
   dark outline on a line just above the bar, and fades out after about 3
   seconds.
3. Hover slot 2 with the mouse. Expected result: a tooltip in the inventory
   tooltip's look reads `Heavy Strike`, `No cost`, `2.5 m range`, `Instant`,
   `12 s cooldown`, the description in grey, and `Deals 17 to 29 damage`.
   Slot 1 reads `12 Mana`, `10 m range`, `2 s cast`, `8 s cooldown`, and
   `Deals 30 damage (30 + 80% of Magic Power)`, and slot 3 `15 Mana`, `10 m range`,
   `On yourself or a friendly target`, `2 s cast`, `10 s cooldown`, and
   `Heals 25 (25 + 100% of Healing Power)`. Each tooltip stands
   above the bar with a small gap, centered on its slot, covers no slot or key,
   and stays inside the screen, also for slot 1 and slot 10. Unequip the sword:
   slot 2's tooltip reads `Weapon range` and `Deals 150% of weapon damage + 40%
   of Melee Power`. Equip the Training Shortbow instead: slot 2's tooltip reads
   the same, since a bow is no melee weapon. Equip the sword again.
4. Press Tab until the ring lies under a Wary Frostwolf about 8 m away, without
   attacking it. Expected result: slot 2 has a red edge, out of range. Press
   `2`. Expected result: the character attacks the wolf, walks to it, and once
   it stands there cuts with Heavy Strike: slot 2 flashes, a damage number of
   17 to 29 rises, or 34 to 58 with an exclamation mark for a critical hit, and
   the sword's next number of 11 to 19 rises about 2.7 seconds after it, never
   together with it.
5. Watch the bar after the strike. Expected result: slot 2 darkens with a sweep
   that runs back over 12 seconds. The sword stays behind a large bright
   number with a dark outline that counts `12` down in whole seconds and then
   `2.9`, `2.8`, and so on below 3 seconds, and the flash of the strike never
   hides the number. Slot 3 shows a sweep without a number for the 1.5 seconds
   of the global cooldown.
6. Press `2` again within 12 seconds. Expected result: `Not ready yet.` Look at
   the slots of abilities without a cooldown at each blow of the sword.
   Expected result: a short sweep of 0.8 seconds runs over them. Once Heavy
   Strike's cooldown ended, press `2` right as a blow's number rises. Expected
   result: Heavy Strike lands by itself when the sweep ends, 0.8 seconds after
   the blow, and the next blow a whole swing later. Do the same once more and
   press Escape before the strike lands. Expected result: no strike follows, its
   cooldown does not start, and the line above the bar stays empty.
7. Press `1`. Expected result: `You need a magic weapon.`, and Fire Bolt's
   slot stays dark with the sword equipped. Nothing else happens.
   [Casting Fire Bolt](#casting-fire-bolt) uses Fire Bolt with a staff, and
   [Casting Mend](#casting-mend) uses Mend.
8. Once Heavy Strike's cooldown ended, equip the Training Shortbow with Bronze
   Arrows and attack a Wary Frostwolf, which the character shoots from a distance.
   Expected result: slot 2 is much darker. Press `2`. Expected result:
   `You need a melee weapon.`
9. Attack a Wary Frostwolf with the sword until its health bar is low, and finish it
   with `2`. Expected result: the wolf dies at the strike's damage number, as
   from a blow of the sword: it plays its death, its corpse opens with loot as
   [Mob Corpses](#mob-corpses) describes, and the experience bar gains what a
   Wary Frostwolf gives, as for any kill.
10. Use Heavy Strike on a Wary Frostwolf from the second client's character as well.
    Expected result: the first client sees the other character cut at once and
    the damage number rise.
11. Once Heavy Strike's cooldown ended, walk next to a Wary Frostwolf and press Tab
    until the ring lies under it, without attacking it, then left-click slot 2.
    Expected result: the strike lands as with the key, and the character goes on
    attacking the wolf with the sword, with the status `Attacking` and the ring
    still under the wolf. The click does not walk the character.
12. Select a wolf about 8 m away with Tab, press `2`, and before the character
    arrives click the ground elsewhere, or press Tab to another wolf. Expected
    result: no Heavy Strike follows; the waiting use is dropped without a
    message, also when the character stops in reach of the wolf, which stays
    the target after the click. Select a wolf on the far side of a wall or a
    building, so the walk takes more than 5 seconds, and press `2`. Expected
    result: after 5 seconds `Out of range.` shows and no Heavy Strike follows.
13. Open the Admin menu (F3), click into a text field of its `Progression` tab,
    and type `2`. Expected result: the digit goes into the field and no ability
    is used. Let the wolves kill the character and press `2` before the respawn.
    Expected result: nothing is used. Every ability icon is much darker.
14. Once Heavy Strike's cooldown ended, attack a Wary Frostwolf with the sword and
    walk about 35 m away with clicks on the ground, until the wolf turns back
    and runs home. Right-click the wolf while it runs. Expected result: the
    menu offers `Select Wary Frostwolf` and no `Attack`. Press Escape to close it.
    Expected result: the ring still lies under the wolf, the target frame shows
    `Returning home`, and slot 2 has the red border. Press `2`. Expected
    result: the character neither attacks the wolf nor walks toward it, and the
    line above the bar says `The target cannot be attacked.` Once the wolf
    stands at its place again, slot 2 shows out of range, and `2` attacks it
    and walks in as in step 4.

The client walks back into the weapon's reach as soon as the target is out of
reach or sight, and an out-of-range press walks in before it sends, so
`ability_out_of_range`, `ability_line_of_sight_blocked`, `ability_moving`, and
`ability_equipment_lockout` are hard to bring about on purpose here; the
worker's tests cover them, and the EditMode test
`CombatHudTests.EveryAbilityAndCombatRefusalHasItsOwnText` covers their texts.

### Casting Fire Bolt

Fire Bolt has a 2 second cast, as [Combat](GAME_FEATURES.md#combat) describes.
It needs a Magic weapon in `Main Hand`: give the offline character the
`Equipment Test Pack`, which holds the Oak Staff, or the Oak Staff alone under
`Give Individual Item`, with the
[Inventory Item Grants Window](#inventory-item-grants-window), then join, equip
the Oak Staff, and keep no gear that adds Magic Power, so the Equipment window
shows `Magic Power 0`. Join with the default bar, Fire Bolt on slot 1, and open the
Debug menu (F2) on its `Abilities` tab beside the game.

1. Look at slot 1 without a target, then select a Wary Frostwolf about 6 m away with
   Tab, without attacking it. Expected result: Fire Bolt's flame is dim with
   a red border without a target and fully bright with the wolf in range.
2. Note the mana in the player frame and press `1`. Expected result: a cast bar
   shows centred just above the line above the ability bar, never over the bar,
   the line, or the panels above it. It reads `Fire Bolt` on the left and the
   seconds left on the right, `1.9` down to `0.1`, and fills from left to
   right in gold over 2 seconds. Slot 1 wears a gold border while the cast runs,
   and the 1.5 second global cooldown starts at once: the Debug menu's
   `Cooldowns` reads `global <seconds> s` and counts down. The mana and slot 1's own cooldown do not change
   during the cast, the character does not attack the wolf with the staff, and
   the Debug menu's `Cast` line reads
   `ability.fire_bolt until tick <n>, <s> s left` and counts down.
3. Watch the release. Expected result: the cast bar and the gold border go
   away, the mana drops by 12, slot 1 starts its 8 second cooldown, the
   character plays the staff's attack as a placeholder, and the staff's glowing
   blue-white bolt leaves the crystal and flies to the wolf. The damage number
   of 30, or 60 with an exclamation mark for a critical hit, rises over the wolf
   as the bolt lands, not at the release. Fire Bolt's bolt looks like the
   staff's own bolts. After the release
   the staff's own attacks of 10 to 18 start again, the first one 2.4 seconds
   after the bolt left. `Cast` reads
   `none`.
4. Once Fire Bolt's cooldown ended, press `1` and, during the cast, press `2`
   and `1`. Expected result: `You are already casting.` shows on the line above
   the bar each time, nothing is sent, and the cast goes on. Then press
   `ability.heavy_strike` under `Use on your target` in the Debug menu during a
   cast. Expected result: `Last result` reads
   `ability.heavy_strike: ability_casting`, and the cast goes on.
5. Once the cooldown ends, press `1` and click the ground to walk
   during the cast. Expected result: the cast bar flashes red and
   fades out, `Cast cancelled.` shows on the line above the bar, the character
   walks, the mana stays as it was, slot 1 starts no cooldown, and the global
   cooldown sweep runs out as it would.
6. Press `1` at a wolf that the second client's character attacks, and let the
   second character kill it during the cast. Expected result: the cast bar
   flashes red, `Cast cancelled.` shows, and no mana is spent.
7. Select a wolf about 15 m away and press `1`. Expected result: the character
   attacks the wolf and walks in as for any ability out of range, and casts once
   it stands in range. The staff's auto attack may start as the character
   arrives, before the cast begins, and its bolt may land during the cast with a
   damage number of 10 to 18; the cast is not cancelled by it. While the cast
   runs the character does not walk again, also when the wolf moves; a walk you
   order still walks and cancels the cast.
8. Equip the Iron Sword during a cast. Expected result: the cast is cancelled
   as in step 5, and slot 1 darkens with the sword. Equip the Oak Staff again.

A cast that has no line of sight or too little mana at its release, a dual
wielder's attack rhythm after a cast, and a cast that crosses the wrap of the
worker's tick are hard to bring about on purpose here; the worker's
`AbilityTickTests` cover them, and the EditMode tests cover the cast bar's
layout on every supported screen size.

### Casting Mend

Mend heals the character or a friendly target after a 2 second cast, as
[Combat](GAME_FEATURES.md#combat) describes. Join with the default bar, Mend on
slot 3, an Iron Sword in `Main Hand`, and no gear that adds Healing Power, so
the Equipment window shows `Healing Power 0`, and open the Debug menu (F2) on
its `Abilities` tab beside the game.

1. Without a target and with full health, look at slot 3 and press `3`.
   Expected result: slot 3 is fully bright, never with a red border. The cast
   bar reads `Mend` and fills in gold over 2 seconds, slot 3 wears the gold
   border, and the global cooldown starts at once. At the release the mana
   drops by 15, slot 3 starts its 10 second cooldown, and no number rises, since
   nothing was missing. The Debug menu's `Last result` reads
   `ability.mend: used`.
2. Attack a Wary Frostwolf with the sword and let it bite until the player frame
   shows about 20 health missing, then press `3` with the wolf still the
   target. Expected result: the character stops swinging during the cast while
   the ring stays under the wolf. At the release a green `+25`, or less when
   less was missing, rises over the character, never more than the missing
   health, and the player frame and the health bar over the character rise by
   it at once. After the cast the sword's attack on the wolf goes on in its
   rhythm with the status `Attacking`; the heal neither ended nor changed it.
3. Wait until slot 3's 10 second cooldown has run out, let another wolf hurt
   the character, and kill it. Close the Debug menu when it is open, because
   `Escape` closes it first, then release the target with `Escape` and press
   `3` with no target. Expected result: the heal lands on the character as in
   step 2. A wolf that is left alive keeps biting, and its bites can kill the
   character.
4. Once Mend's cooldown ends, press `3` and click the ground to walk
   during the cast. Expected result: the cast bar flashes red,
   `Cast cancelled.` shows, no mana is spent, and slot 3 starts no cooldown.
5. Join a second client on Local Shard 1. Stay outside a party for this
   step. The other character is hostile under the local PvP rules, so a
   click on it attacks it and walks into the sword's range. Click it, wait
   until the walk ends and the character swings at it, and once Mend's
   cooldown has run out press `3`. Expected result: the cast holds the sword,
   the ring stays under the other character, and Mend heals the first
   character itself, not the other one; after the cast the attack on the other
   character goes on. A press during the walk answers `You must stand still.`
   instead. Press `Escape` to end the attack.
6. [Form a party](#parties) with the second character. Have that character
   take damage and stay in view more than 10 m away. Select the member's
   frame and press `3` when Mend is ready. Expect a green ring, a red slot
   border while out of range and an approach without attacking. The cast
   starts in range. Both clients see the green number if the member is
   still missing health.
7. Repeat in range. If the member dies or leaves view during the cast,
   expect the cast to cancel.

### The Stored Ability Bar

The ability bar is stored with the character, as
[Combat](GAME_FEATURES.md#combat) describes. The Abilities window changes it,
as [The Abilities Window](#the-abilities-window) checks, and the Debug menu
(F2) changes it too on its `Abilities` tab, in the `Ability bar` section, which
this check uses. Join with a character
whose bar was never changed, such as a new one, with an Iron Sword in
`Main Hand`.

1. Open the Debug menu's `Abilities` tab. Expected result: `Bar` reads
   `1: ability.fire_bolt`, `2: ability.heavy_strike`, and `3: ability.mend`,
   the slots of the HUD's bar, and `Last change` reads `none yet`.
2. Step `Slot` to `10 (key 0)` with `<`, press
   `Place ability.heavy_strike`, step `Slot` to `2 (key 2)` with `>`, and press
   `Clear slot`. Expected result: `Last change` reads `stored` after each, `Bar`
   reads `1: ability.fire_bolt`, `3: ability.mend`, and
   `10: ability.heavy_strike`, and the HUD shows Heavy Strike on slot 10 and an empty
   frame on slot 2.
3. Select a Wary Frostwolf next to the character with Tab and press `0`. Expected
   result: Heavy Strike lands as from slot 2 before.
4. Press `ability.heavy_strike` under `Use on your target` once its cooldown
   ended, then step `Slot` to `10 (key 0)` and press `Clear slot`, and press
   `ability.heavy_strike` under `Use on your target` again. Expected result:
   the first lands; after the change `Last result` reads
   `ability.heavy_strike: ability_not_on_bar` and the line above the HUD's bar
   says `That ability is not on your bar.`
5. Place Heavy Strike in slot 10 again, then press `Place ability.mend` twice
   quickly. Expected result: the status line reads
   `Placing ability.mend in slot 10.`, `Last change` reads `stored`, `Bar`
   ends with `10: ability.mend`, and the HUD shows Mend on slot 10. The local
   worker answers a change within a few milliseconds, so the second press
   comes after the answer; a press while a change still waits would send
   nothing and read `Your ability bar is still being saved.` in the status
   line, which the EditMode tests cover. Change the bar while the character
   fights and while it is dead. Expected result: every change is `stored` and
   no cooldown on the bar restarts or ends.
6. Leave the Shard and join again. Expected result: the bar is the one stored
   last. With the second worker of the `StressArena` launch profile running,
   join its Shard with the same character. Expected result: the same bar.
7. Start development bots, as [Bots That Play](#bots-that-play) describes.
   Expected result: they join and play without errors; a bot has the default
   bar and cannot change it, which the worker's tests check.
8. Put back the bar that the other sections expect: place `ability.fire_bolt`
   in slot 1, `ability.heavy_strike` in slot 2, and `ability.mend` in slot 3,
   and clear slots 4 to 10. Expected result: `Bar` reads
   `1: ability.fire_bolt`, `2: ability.heavy_strike`, and `3: ability.mend`,
   and the HUD shows Fire Bolt, Heavy Strike, and Mend on slots 1 to 3 and empty frames on
   slots 4 to 10.

The default bar is the abilities of the catalog in id order, which the worker
gives a character without a stored bar. The worker's tests cover the refusals
that are hard to bring about here, such as `ability_bar_invalid` for an id the
catalog lacks and `ability_bar_rate_limited`.

### The Abilities Window

The Abilities window changes the ability bar by drag and drop, as
[Combat](GAME_FEATURES.md#combat) describes. Join with the default bar, Fire Bolt,
Heavy Strike and Mend on slots 1 to 3. Select a Wary Frostwolf next to the
character with Tab.

1. Press `K`. Expected result: the `Abilities` window opens at the bottom,
   right of the center column and above where a `+N XP` label rises, with a
   hint and three rows: Fire
   Bolt `12 Mana, 2 s cast, 8 s cooldown`, Heavy Strike
   `No cost, Instant, 12 s cooldown`, and Mend
   `15 Mana, 2 s cast, 10 s cooldown`, each with the same art as on the bar,
   at full brightness without a key or timer. The character, the wolf, the
   bar, the frames and the game messages stay in view.
2. Hover each row, the last one too. Expected result: the ability's tooltip
   shows left of the window with a small gap, level with the row, inside the
   screen, and never over the window, the bar, or the line above the bar.
3. Press `I` and drag Heavy Strike's tile over an item of Inventory and then
   onto slot 5. Expected result: the same blue sword follows the pointer
   over the windows at full brightness. No tooltip shows. Every slot glows,
   and slot 5 shows a brighter highlight while the pointer is over it.
   After the drop slot 5 shows Heavy Strike.
4. Drag Mend's tile onto slot 1. Expected result: Mend replaces Fire Bolt
   in slot 1.
5. Drag slot 1 onto slot 5. Expected result: while you drag, slot 1 fades and
   does not glow. After the drop slot 1 shows Heavy Strike and slot 5 Mend.
6. Drag slot 5 onto the ground beside the bar, then drag slot 3 onto the
   window. Expected result: both slots empty, and the character does not walk.
7. Start a drag of slot 1 and press `Escape`, then start one and right-click
   with the pointer over an item in Inventory. Expected result: the drag ends
   each time without a change, the window stays open after `Escape`, no world
   menu opens, and the item stays where it was. Press `I` to close Inventory.
8. Click slot 1 with the window open, then drag it a little and let go over
   slot 1 itself. Expected result: the click uses Heavy Strike on the wolf; the
   drag uses nothing and changes nothing.
9. Press `K` again, or `Escape`, or the close button, then try to drag slot 1.
   Expected result: the window closes, the slot does not drag, and a click
   still uses it.
10. Leave the Shard and join again. Expected result: the bar is the one stored
    last. Put back the default bar with the window: Fire Bolt on 1, Heavy
    Strike on 2, Mend on 3, and slots 4 to 10 empty.

A drop while the last change still waits for the worker shows
`Your ability bar is still being saved.` on the line above the bar and changes
nothing; the local worker answers within milliseconds, so the EditMode tests
cover it, and a change the worker refuses shows its reason on that line.

### Drinking A Potion

A right-click on a carried potion drinks it, as
[Combat](GAME_FEATURES.md#combat) describes. Join with a new character, which
has 100 Gold, 50 health, and 100 mana, and the default bar with Mend on slot 3.
At Mira's `Trade` tab buy one Minor Healing Potion and two Minor Mana Potions,
25 Gold each, close the interaction, open the Debug menu (F2) on its
`Abilities` tab beside the game, and press `I`.

1. Hover the Minor Healing Potion, then a Minor Mana Potion. Expected result:
   the tooltips add `Use: Restores 40 health.` and `Use: Restores 30 mana.`,
   each with `Cooldown: 1 min`.
2. With full health and mana, right-click the Minor Healing Potion. Expected
   result: the line above the bar says `That would have no effect.`, the
   potion stays, nothing is marked red, `Item cooldowns` reads `none`, and the
   Inventory window shows no refusal text and its grid does not move.
3. Mana regenerates only out of combat, so spend it in a fight. Select a Wary
   Frostwolf in the meadow south of the town and attack it. While the fight goes on,
   press `3`, wait out Mend's 10 second cooldown, and press `3` again, so Mend
   spends its 15 mana twice; if the wolf dies first, attack the next one. Note
   the mana and, while the status still reads `Attacking` or the wolf still
   bites, right-click a Minor Mana Potion. Expected result: within a tick the
   mana rises by at most 30 and never above its maximum, whatever it was
   before, the stack drops by one, `Item cooldowns` reads about `potion 60.0 s`
   and counts down, and both potions' tooltips add `Ready in 60 s`, which
   counts down while the tooltip shows.
4. Right-click the other Minor Mana Potion while the cooldown runs. Expected
   result: the line says `That is not ready yet.`, the potion stays, and the
   Inventory window shows no refusal text and its grid does not move.
5. Select a Wary Frostwolf, attack it, and let it bite until about 20 health is
   missing. Once `Item cooldowns` reads `none`, right-click the Minor Healing
   Potion while the sword swings. Expected result: a green number rises over
   the character, never more than the missing health and at most `+40`, the
   health rises by it, the potion is gone, and the attack goes on with the
   status `Attacking`. The global cooldown of the bar does not start.
6. Wait out the cooldown while out of combat. Attack a Wary Frostwolf again and
   press `3`, so Mend spends 15 mana in the fight, wait out its cooldown, press
   `3` once more, and right-click the last Minor Mana Potion during the 2
   second cast. Expected result: the cast goes on and lands, the potion is
   gone, and the mana rose by at most 30 and never above its maximum before
   Mend spent its 15 at the end of the cast.
7. Buy one more potion and open Mira's `Trade` tab. Right-click the potion.
   Expected result: it goes into the `Sell` slot instead of being drunk. A
   Shift+right-click on a stack of two moves half of it, as before. With
   Mira's Bank tab shown after `Open Character Bank`, a right-click moves the
   potion to the Bank, and neither the Inventory window nor the Bank window
   shows a refusal text from the earlier steps.

The worker's `ConsumableTickTests` cover what is hard to bring about here: a
use behind another, a death or a reconnect while the spend is on its way, an
answer of GameService that may hide a commit, a failed spend, and the
equipment lockout. The cooldown is lost at a logout.

### The Action Bar

The action bar holds potions above the ability bar, as
[Combat](GAME_FEATURES.md#combat) describes. Join with a new character, whose
action bar is empty and which has 100 Gold, and the default ability bar. At
Mira's `Trade` tab buy two Minor Healing Potions and one Minor Mana Potion,
close the interaction, and press `I`.

1. Look at the HUD. Expected result: a second row of ten empty slots of the
   same size stands directly above the ability bar, with the keys `S1` to `S0`
   in their corners.
2. Drag the stack of Minor Healing Potions from Inventory onto slot `S1`, and
   the Minor Mana Potion onto slot `S2`. Expected result: while you drag, the
   slot under the pointer shows a green highlight; after each drop the slot
   shows the potion's icon with `2` and `1` in its bottom right corner, and
   both stacks stay where they were in Inventory.
3. Drag an Iron Sword, or any item that is not a potion, onto slot `S3`.
   Expected result: the slot shows a red highlight while you drag, the drop
   changes nothing, the item stays, and the game messages say
   `That item cannot be placed on the action bar.`
4. Hover slot `S1`. Expected result: the Minor Healing Potion's tooltip shows
   above the bars with `Carried 2`, its `Use:` line, and its cooldown, inside
   the screen and over no slot.
5. Close Inventory, select a Wary Frostwolf in the meadow south of the town, and let
   it bite until about 20 health is missing. Press `Shift+1`. Expected result:
   a green number rises over the character, the count on `S1` drops to `1`,
   and both `S1` and `S2` darken with one sweep and count the shared cooldown
   down in seconds in their upper right corner, clear of the count below and
   of the key. `1` on the ability bar was not used.
6. Press `Shift+2` while the cooldown runs. Expected result: the line above
   the bars says `That is not ready yet.`, and `S2` still reads `1`.
7. Press `1`. Expected result: Fire Bolt starts on the wolf, as before the
   action bar; the action bar is not used.
8. Once the cooldown ended, rest the pointer on `S1` and click it with the
   left button while health is missing. Expected result: the last healing
   potion is drunk, `S1` turns grey and dark with the count `0` and keeps the
   potion's icon, and its tooltip stays with `Carried 0`. Click `S1`
   again. Expected result: the line above the bars says
   `You do not carry that item.` and nothing else happens.
9. Press `I`, drag slot `S2` onto slot `S5`, then drag slot `S5` onto slot
   `S1`. Expected result: the mana potion moves to `S5`, and then `S1` and
   `S5` trade places. Drag slot `S5` onto the ground beside the bars. Expected
   result: `S5` empties and the character does not walk.
10. With Inventory open, try to drag slot `S1` onto the ability bar, and with
    `K` open drag Fire Bolt's tile onto the action bar and an ability bar slot
    onto the action bar. Expected result: no drop changes either bar, and no
    message shows. Close Inventory and try to drag `S1`. Expected result: the
    slot does not drag, and a click still uses it.
11. Leave the Shard and join again. Expected result: the action bar is the one
    stored last, with the counts of what the character carries.

A drop while the last change still waits for the worker shows
`Your action bar is still being saved.` on the line above the bars and changes
nothing; the local worker answers within milliseconds, so the EditMode tests
cover it. The worker's tests cover a bar with an item that is not a consumable,
`action_bar_invalid`, and `action_bar_rate_limited`.

### The Combat HUD On Every Screen Size

The HUD must fit every supported screen without overlap, as
[Combat HUD](UNITY_CLIENT_ARCHITECTURE.md#combat-hud) describes. Join, select a
Wary Frostwolf with Tab so the target frame shows, and open the interaction panel of
an NPC nearby. In the Game view, pick each of these sizes in turn: 1280x720,
1920x1080, 2560x1080, 3840x2160, and 1024x768.

Expected result at every size: the player frame in the top left corner with the
name, numeric level badge, health and mana bars with outlined values, the attack
status during an attack, and the arrow count; the target frame at the top
center with the wolf's name, `Level 1`, health, and a thin red border around
the health bar. The ability bar is centered above the experience bar and the action
bar directly above it, as wide and with slots of the same size, its `S1` to
`S0` keys and carried counts readable; a refusal line, such as
`You need a target.` after `2` without a target, just above the action bar;
the interaction panel above that line; the game messages panel at the bottom
left, beside the interaction panel; and after a kill, a gained `+N XP` label
right of the interaction panel, above the bar. Nothing overlaps or leaves the
screen, the bars' slots keep their size, and the key labels, the counts, and
the refusal line still read clearly at 1024x768. Hover a slot of each bar: the
tooltip stands above both bars and the refusal line, inside the screen. With the interaction panel still open,
press `K`: the Abilities window stands right of the interaction panel, below
the frames, and above the bar, its message line, and a rising `+N XP` label,
clear of the game messages panel; its rows read clearly, and the tooltip of the
last row stands left of the window, inside the screen and above the bar. After
a death, the
player frame shows `Dead` and the respawn countdown under the `You died`
overlay.

### Wolves

1. Walk to within about 8 m of a wolf and stand still. Expected result: the
   wolf notices the character, runs to it, and bites, the health in the frame
   drops, and the character gets a small health bar over its head.
2. Walk away about 35 m. Expected result: the wolf turns back, the target frame
   shows `Returning home`, arrows do no damage while it runs, and it arrives at
   its place with full health.
3. Walk more than 150 m away from the wolf woods and back toward them while the
   pack patrols, so that the wolves come into view at about 128 m while they
   walk. Expected result: each wolf appears where it is and walks on at its own
   speed; none rushes ahead for a moment to catch up.

The wolves of Development World 2 share one patrol path and move as a pack, so
three or four of them kill a lone archer in about 10 seconds.

### Rabbit

1. [Run the local stack and client](LOCAL_DEVELOPMENT.md#backend-services)
   and join Development World 2. Walk south to the [meadow](DEVELOPMENT_WORLDS.md#meadow)
   at `(8, 0, -64)`. Approach the level 1 Rabbit and stand beside it. Its bar
   is green, it looks around and flicks its ears, and it ignores you.
2. Land a single weak hit and cancel auto-attack. The Rabbit hops away from
   you for about 6 m on open ground, then idles there. It never targets or
   damages you. A second hit can change its direction and reduce its health.
3. Defeat it. Its legs fold and its ears settle as it falls on its side.
   It holds that pose briefly and disappears without loot or experience. Check that
   the Rabbit respawns at its original spot after 30 seconds.

### Reef Crab And Mob Appearances

1. [Run the local stack and client](LOCAL_DEVELOPMENT.md#backend-services).
   Join Development World 2 on Local Shard 1 with a character ready for
   combat. Go to the [beach](DEVELOPMENT_WORLDS.md#waterside) near
   `(-168, 3.5, 132)`. The Reef Crab has a red shell, amber eyes and two
   different claws. From the front and side, check that the shell curves
   gently across the top and the turquoise barnacles sit above it.
   It idles without attacking nearby players.
2. Attack the crab and move away a few meters. It runs sideways. Stop and
   watch three attacks. The narrow claw snaps, the large claw swings down,
   then the narrow claw snaps again. Each strike has one combat result.
3. Defeat the crab. Its body sinks as the legs fold and its claws settle
   on the ground. Its shell stays on top throughout. On the sloping beach,
   check from the side that the legs and claws follow the sand as the body
   becomes a corpse. Loot 1 Gold.
4. In a local test, follow the [material variant steps](ART_PIPELINE.md#prefabs)
   for `M_Mob_GreyWolf`. Give the variant a distinct tint and a second wolf
   texture. Rebuild the creature presentations and rejoin. Only the Wary
   Frostwolves and their corpses should change. Revert both overrides.
5. With the Editor open, run
   `./tools/Run-UnityEditorTests.ps1 -Mode EditMode -Filter CreaturePresentationTests`.
   Expect all tests to pass, including the sideways run, upright collapse,
   attack alternation and material checks.

### Scorpion

1. [Run the local stack and client](LOCAL_DEVELOPMENT.md#backend-services)
   and join Development World 2. Approach the [quarry](DEVELOPMENT_WORLDS.md#quarry)
   from town. Stop about 12 m away. Zoom in and turn the camera. The level 2
   Scorpion is about 1.32 m long. Its raised tail reaches roughly halfway
   up a standing character and sways while it waits. Check the eight legs,
   blue-black plates, amber markings and two pincers.
2. Walk within 8 m and stand still. The Scorpion runs up with quick, low
   steps. Its shell and raised tail stay steady as the legs cycle.
   Watch at least three attacks. It strikes with both claws, thrusts its
   stinger forward over its head, then uses its claws again. Each attack
   produces one combat result. The tail returns to its arch between strikes.
3. Kill it. The legs fold and the tail settles on the ground. Click the
   corpse to collect one Bronze Arrow. Leave the detection range and watch
   the Scorpion return to its starting spot after 30 seconds.

### Mob Nameplates

1. Walk south out of the town gate into the meadow, toward the three Wary
   Frostwolves. Expected result: once a wolf is within 40 m, a nameplate appears
   over it, also at full health: `Wary Frostwolf` over a thin yellow bar with `50/50`
   in it and `1` to the right of the bar, as tall as the bar. All text is sharp
   and white with a black outline, also with the Game view zoomed in. The wolves
   do not come for the character.
2. Walk toward a Wary Frostwolf from 40 m away. Expected result: its nameplate starts
   at a little over half size and grows until it is full size at about 10 m,
   always resting just above the wolf.
3. Walk to the wolf woods southwest of the town. Expected result: every Frostwolf
   within 40 m has a red bar with `50/50` and level `2`, and a nearer
   nameplate draws over a farther one. At the lair the Frostwolf Alpha has a red bar
   with `240/240` and level `5`. A wolf farther than 40 m has no nameplate.
4. With the shortbow, attack a Wary Frostwolf. Expected result: each hit slides the
   bar and its numbers down to the new health in about 0.3 seconds, for example
   from `50/50` through the numbers in between to `32/50`, instead of jumping;
   the damage number rises above the nameplate, the target frame shows the new
   health at once, and the Wary Frostwolf now bites back.
5. Kill it. Expected result: its nameplate disappears with it, and the wolf
   that returns 30 seconds later shows `50/50` at once.
6. Walk away from a wolf until it is more than 40 m away. Expected result: its
   nameplate disappears, and it comes back when the character walks closer.

### Death And Respawn

1. Press B and C to open the Inventory and Equipment windows, and let the
   Frostwolf Alpha or several wolves kill the character.

Expected result: `You died` with `Respawning in 5 s` counting down appears
above the open windows, clicks do nothing while the character is dead, and
the inventory shows at once that every carried and equipped item is gone.
The body falls and lies on its back. After the respawn the character stands at
the World spawn with full health and does not walk on, its items lie in its
corpse at the place of death, and the wolves walk home. Loot the corpse back as
[A Player Corpse](#a-player-corpse) describes.

### Player Versus Player

1. With the [second client](#add-a-second-client) on another character, attack
   it with the first until it dies.

Expected result: the target's client shows `You died`, one corpse with its
lootable items appears where it fell, and the character respawns at the spawn
after 5 seconds. Both clients stay connected. The Shard's rule set allows this
on `local-shard-1`.

### A Shot In Flight Over An Opening

Needs the [second client](#add-a-second-client) on another character, and an Oak
Staff in both characters' main hand. A bolt flies half a second over its 10 m,
longer than an arrow, so jump the moment it leaves the staff and try again when
it landed first. The pit with the wooden frame in the town of Development
World 2, at `(12, 0, -28)`, leads down into the root cellar.

1. Stand the second character at the northern edge of the pit, near
   `(12, 0, -26.5)`, and the first at `(12, 0, -18)`. Attack the second character
   with the first, press Escape as the bolt leaves, and walk the second into the
   pit in the same moment. Expected result: the second character comes out in
   the cellar, the bolt hits it there from behind, a damage number rises over it
   and its health falls. In the first client the bolt flies on to the pit and
   the same number rises where the character disappeared.
2. Let the second character come up again and change places: the first stands at
   the edge, attacks, and walks into the pit as its bolt leaves. Expected
   result: the bolt hits the second character, which loses health, while the
   first is already in the cellar and sees no number.
3. Stay in the cellar with the first character. Expected result: no second bolt
   leaves, because the attack ended as it changed place.

No opening lies within bow range of a Mob. The worker tests
`RealtimePlaceTransitionTests` cover a Mob that is hit after its shooter left:

```powershell
dotnet test tests/Server/Mmorpg.SimulationWorker.Tests --configuration Release --filter "FullyQualifiedName~RealtimePlaceTransitionTests"
```

### Another Player's Health After A Fight

1. With the [second client](#add-a-second-client) on another character, attack
   it with the first client's shortbow from about 9 m until it has lost about a
   third of its health, then press Escape. Expected result: after every hit the
   first client's target frame shows the lower health at once, and a small
   health bar appears over the other character.
2. Press C, move the bow from `Main Hand` to the inventory, and click the other
   character, so it stays in the target frame without being attacked. Expected
   result: the status reads `No weapon equipped`. About 5 seconds after the last
   hit `In combat` leaves the target frame, and then the health rises by 1
   every second, such as `67 / 100`, `68 / 100`, while the bar over the
   character grows in small even steps without jumping back, until it
   disappears at full health. The second client's own frame shows the same
   numbers at the same moments, within a fraction of a second.
3. While the health still rises, equip the bow again and unequip it after the
   first hit. Expected result: the target frame and the bar show the lower
   health and `In combat` at once, and about 5 seconds after the hit the health
   rises again from there.

### A Fight Seen From 60 And 90 Metres

A viewer within 70 m of a fight sees all of it, and one farther away only its
outcome, as [Detail Radius](SERVICE_FEATURES.md#detail-radius) describes. Needs
the [second client](#add-a-second-client); the first character fights, the
second watches, and the F2 Debug menu shows where each stands.

1. Equip the first character with the Training Shortbow and the Bronze Arrows
   and let it attack a Wary Frostwolf in the meadow around `(-12, 0, -92)`. Stand
   the second character about 60 m north of the wolf, near `(-12, 0, -32)`.
   Expected result: the second client shows the archer draw and loose every
   shot, the arrows fly, the damage numbers rise over the wolf, and the wolf's
   health bar slides down with each hit, as next to the fight.
2. Walk the second character to about 90 m north of the fight, near
   `(-12, 0, -2)`, and let the first attack another Wary Frostwolf. Expected
   result: the archer plays no draw, no arrow flies, and no damage number
   rises, and nothing keeps hanging: no bow stays drawn and no arrow stays in
   the air. When the wolf dies, it falls at once.
3. While the first character still fights, walk the second one back toward
   the fight. Expected result: from about 70 m on, the next shot draws, flies,
   and hits as in step 1, and the wolf shows its current health at once
   without first sliding through the hits before.

### Combat On The Playtest Dashboard

1. Start the monitoring stack as [Monitoring](MONITORING.md) describes, fight
   for a while, and open the MMORPG Playtest dashboard.

Expected result: the `Combat` panel shows the attacks, hits, deaths, engaged
and moving Mobs, and Mob routes, the `Tick phases` panel shows the Mob and
combat phases, and the `Arrows and deaths` panel shows the committed arrow
batches.

## Corpses And Loot

A corpse opens in the storage window beside the Inventory window. Every move
between a corpse and carried storage shows on both sides at once.

### Mob Corpses

A Mob corpse lies as the Mob's own model in the last pose of its Death clip,
turned as it died; a Mob without a model of its own lies as a generic capsule.
A Frostwolf's corpse lives in the worker for 120 seconds, and the Frostwolf
Alpha's is durable for 600 seconds. Actor Studio (`MMORPG > Tools > Content >
Actor Studio`) shows these values as `Corpse Persistence` and `Corpse Lifetime
Seconds` of each Mob.

1. Kill a wolf and click its corpse. Expected result: the character walks to
   it, and the corpse opens. The wolf lies on its side.
2. Drag every item into the inventory. Expected result: after the last item the
   corpse disappears, the storage window closes, and the game messages say
   `The corpse is empty.`
3. Drag a wolf's Bronze Arrows onto your equipped Bronze Arrows, and its pelt
   onto a Wolf Pelt stack in the inventory. Expected result: both stacks are
   topped up. Dropping wolf loot on a different item is rejected, because a
   live Mob corpse cannot take an item back. Hold Shift while you drag a wolf's
   arrows, and Ctrl+click them. Expected result: the whole stack moves, and no
   `SPLIT STACK` window opens, because a creature's corpse gives whole items.
4. Open a wolf corpse and leave it alone. Expected result: after 120 seconds it
   closes with its window, and the game messages say
   `The corpse expired and is no longer available.`
5. Kill a wolf, then restart SimulationWorker before its corpse expires, and
   join again. Expected result: the wolf corpse is gone, because a live corpse
   exists only in the worker.
6. Kill the Frostwolf Alpha, which has 240 health; `Invulnerable` from the Admin
   menu helps. Expected result: its corpse holds three Wolf Pelts and sometimes
   a Copper Ring. Restart SimulationWorker and join again. Expected result: the
   Alpha's corpse lies where it died with the same loot, and it expires 10
   minutes after the kill.

### Tagged Mobs

Join one character in the Editor and another in the
[second client](#add-a-second-client), both with a Training Shortbow and Bronze
Arrows, and walk both to the Frostwolves in the wolf woods of Development World
2.

1. Shoot a wolf with the first character. Expected result: in the second client
   the wolf's nameplate bar turns grey, while it stays red in the first.
2. Shoot the same wolf with the second character too, until it dies. Expected
   result: the first character's corpse menu offers `Loot Corpse of Frostwolf`,
   while the second client's right-click menu on the corpse offers only
   `Examine Corpse of Frostwolf` and `Walk here`. The first character opens and
   loots the corpse as usual.
3. Shoot a wolf with the first character and run away until the wolf gives up
   and walks home. Expected result: the grey bar in the second client turns red
   again as the wolf turns home, and the next player to hit it tags it.
4. Fight the Frostwolf Alpha with both characters until it dies; `Invulnerable`
   from the Admin menu helps. Expected result: the Alpha's nameplate never turns
   grey, and each character finds one Alpha corpse that it may loot, with its
   own loot. A third character that did not fight sees one corpse that offers
   only `Examine`. After a SimulationWorker restart, each character still finds
   its own corpse.

### Experience For Kills And Quests

GameService grants experience on the server, and the client shows what the
worker sends, as [Level And Experience](GAME_FEATURES.md#level-and-experience)
describes; the check compares both with the database. A Frostwolf is level 2 with
`experiencePercent` 100 in `content/actors/definitions/mob.feral_wolf.json`, so
by the [progression rules](../content/README.md#progression-rules) it gives a
level 1 or 2 character `20 + 5 * (2 - 1)` = 25 experience, and level 1 needs 100
to reach level 2, which needs 150.
`dotnet run --project tools/ProgressionTable --configuration Release -- --every 1`
prints both: the experience each level needs, and what a Mob of each level
gives, 25 in the row of level 2. Create a new character with the local stack running,
take its id from `--dev-items-list` as
[Development Item Commands](#development-item-commands) shows, give it the
[Equipment Test Pack](#test-packages), and after each step read its progression as
[Look Into The Database](#look-into-the-database) shows, with the query
`select level, experience from characters where id = '<characterId>';`.

1. Before any kill. Expected result: `1 | 0`. CharacterSelect shows
   `Level 1  ·  Human Male  ·  ...` for the character, and in the World the
   experience bar at the bottom centre says `Level 1`, is empty, and shows
   `0 / 100 XP`, without a `+` text. The Equipment window (`C`) shows `LEVEL 1`
   over the paper doll. The Frostwolves' level `2` on their nameplates is white.
2. Accept `Wolves at the Gate` at Mira and kill one Frostwolf in the wolf woods
   of Development World 2. Expected result: `1 | 25`, and the quest tracker
   counts one wolf of five. The bar slides to a quarter, shows `25 / 100 XP`,
   and `+25 XP` rises in violet with a dark outline above its right end and
   fades. The outlined level and XP remain legible on either side of the
   thin bar over green ground.
3. Kill three more Frostwolves. Expected result: `2 | 0`: the fourth kill
   brings the experience to 100, which makes level 2 with nothing left over. On
   the fourth kill the bar runs to full and starts again from empty, it says
   `Level 2` and `0 / 150 XP`, the banner `Level up` over `Level 2` shows in the
   upper third of the screen for about three seconds, outlined and readable
   over the sky, a burst of bright golden motes rises from the feet to above the
   head and is easy to see at 1080p, and the Equipment window shows `LEVEL 2`
   at once. A second client that sees the character sees the motes too, without
   a banner.
4. Kill the fifth Frostwolf and turn the quest in at Mira. Expected result:
   `2 | 25` after the kill, and `2 | 145` after the turn-in, which adds the
   quest's `rewardExperience` of 120 in
   `content/quests/definitions/quest.wolves_at_the_gate.json`. The bar shows
   `25 / 150 XP` and then `145 / 150 XP`, with `+25 XP` and `+120 XP`.
5. Leave the shard. Expected result: CharacterSelect shows `Level 2` for the
   character. Join again. Expected result: the bar shows `Level 2` and
   `145 / 150 XP` at once, without a `+` text or a banner.
6. Set the level to 8 on the Admin menu's `Level` tab, as
   [The Level Tab Of The Admin Menu](#the-level-tab-of-the-admin-menu)
   shows. Expected result: the level of the Wary Frostwolves (1) and the Frostwolves
   (2) on their nameplates turns grey at once, because a level 8 character gets
   no experience from Mobs more than 5 levels below it, and the Frostwolf Alpha's 5
   stays white; the `No XP at or below` column of the progression table shows
   2 in the row of level 8. Set level 7. Expected result: only the Wary Frostwolves'
   1 is grey. Set level 2. Expected result: every level is white.

### Loot All

Create a durable corpse at `(0, 0, -10)` from a second offline character, as
[Inventory Item Grants Window](#inventory-item-grants-window) describes, give
the looter the Equipment Test Pack, restart SimulationWorker, and join the
looter.

1. Walk to the corpse and open it. Right-click a corpse item. Expected result:
   equipment takes a free equipment slot, never replacing an equipped item,
   arrows of the equipped kind top up the equipped stack, and anything else goes
   to the inventory.
2. Click `Loot All`. Expected result: the corpse empties at once as far as there
   is room: equipment fills free slots, arrows top up the equipped stack, a
   corpse Bag takes an empty Bag slot with its contents, and the rest fills the
   inventory. What does not fit stays in the corpse, and when nothing fits, the
   game messages say `Nothing in the corpse fits in your equipment or
   inventory.`
3. Kill a Frostwolf, open its corpse, and click `Loot All`. Expected result:
   the pelt goes to the inventory, and the empty corpse closes with its window
   and the message `The corpse is empty.`

### A Player Corpse

A combat death, as in [Death And Respawn](#death-and-respawn), leaves a durable
player corpse that lasts five minutes. The development fixture creates the same
corpse without a fight. Give the source character the Equipment Test Pack, so
its corpse holds several weapons, and use a looter with an empty `Main Hand`.

1. Leave the shard, open `MMORPG > Tools > Inventory Item Grants`, select the
   source character, and note `Balance` under `Give Currency`. Create a durable
   corpse from it as
   [Inventory Item Grants Window](#inventory-item-grants-window) describes.
   Expected result: the corpse is created through the same death pipeline as a
   combat death and holds the character's lootable items, and `Balance` is
   unchanged, because Gold stays with the character.
2. Restart SimulationWorker and join the looter. Expected result: the corpse
   lies beside the spawn as the body of the source character lying on its back
   in its look.
3. Open the corpse. Expected result: the Inventory window opens at its place,
   and the storage window opens left of it, titled with the source character's
   name and the time the corpse expires, with the corpse's equipment, inventory,
   and Bag sections and `Close` and `Loot All` below them. An empty corpse
   equipment slot shows the picture of its type, such as a helmet, and its
   tooltip names it, such as `Head`.
4. Drag the corpse's Iron Sword onto your empty `Main Hand`, then its Oak Staff
   onto your occupied `Main Hand`. Expected result: the first drop equips the
   sword, and the second puts the staff in `Main Hand` and the sword in the
   corpse slot the staff left. With Bronze Arrows equipped, the corpse's arrows
   dropped on them top up the `Ammunition` slot.
5. Drag a carried item into an empty corpse slot, then drop two complete items
   that cannot merge onto each other in both directions. Expected result: the
   deposit stays in the corpse, each valid drop on an occupied slot swaps the
   two items in one step, and the corpse stays open.
6. Move a corpse item to another corpse slot, split half of a corpse stack into
   another corpse slot with a Shift drag, merge compatible corpse stacks, and drop two complete corpse
   items that cannot merge onto each other. Expected result: each commits as a
   move inside the corpse, the last one as a swap, and the character's weight
   and item-state revision do not change.
7. Drop a corpse item on a corpse equipment slot of its type, then on one of
   another type. Expected result: the compatible slot accepts it, and the other
   rejects it without moving either item.
8. Ctrl+click a corpse stack and press Escape in the `SPLIT STACK` window.
   Expected result: only the window closes; the corpse and the windows stay
   open, and nothing moves. Ctrl+click it again, press Enter, and press Escape.
   Expected result: the part on the pointer is put back, and the corpse and the
   windows stay open.
9. Shift+right-click a corpse stack. Expected result: half of it, rounded down,
   tops up a carried stack of its kind or takes the first free carried slot,
   and the rest stays in the corpse.
10. With the `Ammunition` slot empty, hold Shift and drag the corpse's Bronze
    Arrows onto it. Expected result: the slot glows while you drag, half of the
    arrows land in it, and the rest stays in the corpse. Shift+right-click the
    rest. Expected result: half of them top up the equipped arrows.

### Two Clients At One Corpse

Create three disposable accounts with one character each: an offline corpse
source and two looters. Give both looters the Full Inventory Test Pack while
they are offline, so each has an equipped Bag with items, and create the corpse
from the source at `(0, 0, -10)`. Start or restart SimulationWorker after the
corpse exists, then join one looter in the Editor and the other in the
[second client](#add-a-second-client).

1. Click the corpse in both clients. Expected result: both looters walk into
   range and open the same corpse view.
2. Drag two different corpse items into valid empty carried slots at nearly the
   same time. Expected result: both moves appear in both views, with no lost or
   duplicated item. Then drag the same remaining item in both clients at once.
   Expected result: exactly one client gets it, and the other receives a stable
   error and then the current state.
3. Ctrl+click a corpse stack in one client, choose a quantity, and click a valid
   destination, while the other loots from the same stack. Expected result: no
   quantity ever becomes negative, and the total is kept. A partial deposit of
   a compatible stack into the corpse keeps the total too.
4. In one client, drag a child item of the corpse's Bag. At the same time, in
   the other client, drag the corpse Bag onto your occupied `Bag` equipment
   slot. Expected result: only a complete compatible outcome commits, no Bag
   aggregate is split, and both clients agree afterwards.
5. Create a fresh corpse, restart SimulationWorker before its five minutes end,
   and join again. Expected result: the corpse comes back at `(0, 0, -10)` with
   its original expiry. At the expiry it disappears and closes any open view,
   without getting a new five-minute lifetime.

## Character Looks And Garments

The body model, the look, the hair, and whether the hood is down are stored
with the character, and every client shows them. Garments come from equipped
items.

### Character Creation

Run `./tools/LocalStack.ps1` with the current build. Open
`Assets/Scenes/LoginMenu.unity` in the Unity Editor and enter Play Mode.
Check both 1920 x 1080 and 1366 x 768.

1. Log in and click `New Character`. Expected result: below `Name`, the `Body`
   buttons `Human Male`, chosen, and `Human Female`, and the `Look` rows `Face:
   Stubble`, `Eyes: Teal`, `Scar: None`, `Tattoo: None`, `Underwear (legs):
   Briefs`, and `Hair: None`, each with `<` and `>`.
2. Click `Human Female`, choose `Face: Freckles`, `Eyes: Hazel`, and `Hair: Dark
   Brown Hair`, and step through the tattoos. The figure changes before saving.
   Drag it to check both sides, change the body quickly twice, then choose the
   desired options again. Enter a name and press `Create Character`. The list
   selects the new character and the figure keeps the look you chose.
3. Join with it. Expected result: the woman shows the freckled face, hazel
   eyes, and the dark brown hair, in her underwear, a bra and briefs.
4. Equip clothing, a hood and a weapon. Lower the hood and leave the shard.
   At CharacterSelect, press `Refresh`. Check the outfit and hood against the
   character you just played. Turn the figure sideways to see the sword tip.
5. Switch characters quickly. Only the last selection should remain visible.
   Open `New Character` again, check that the new figure has no equipped
   items, then cancel. The selected character and its equipment return.

### The Look Tab Of The Admin Menu

GameService must run in the Development environment, as `dotnet run` does.

1. Join with a male character, press F3, and open the `Look` tab. Expected
   result: it starts with the `Body` row, `Human_Male` with the note
   `creation`, followed by rows for the face, the eyes, the paint layers, and
   the hair, each noted `creation` or `in game` for when a player chooses it.
2. Press `>` on the `Face` row, which shows `Stubble`, then on the `Eye` row,
   which shows `Teal`. Expected result: the rows show `Clean` and `Brown`, and
   the body shows the clean-shaven face and brown eyes at once; zoom in with the
   mouse wheel to see them.
3. Press `>` on the `Scar` row, which shows `none`. Expected result: `Scar`, and
   a pale scar runs over the brow, the outer corner of the right eye, and down
   the cheek.
4. Press `>` on the `Tattoo` row, which shows `none` and `in game`. Expected
   result: `ForearmRunes`, six runes, f u þ a r k, in a column down the outside
   of the left forearm between two thin lines, in dark blue-black ink, and
   nothing on the right forearm. Press `>` again. Expected result: `Tattoo`, a
   round rune emblem on the upper breastbone and an armband around each upper
   arm, and the runes are gone. Press `>` once more to remove it.
5. Press `>` on the `Hair` row. Expected result: `DarkBrownHair`, and the
   character gets straight dark brown hair with a middle parting and a short
   fringe that covers the ears and falls to the shoulders.
6. The `Underwear (legs)` row, `Briefs`, offers no `none`, because underwear is
   always worn.
7. Leave the shard and join again. Expected result: the body keeps the face,
   the scar, the eyes, the tattoo, and the hair.
8. Press `>` on the `Body` row. Expected result: the row shows `Human_Female`,
   and your character is the woman at once, on the same spot, with her own
   face and eye rows, `Blush` or `Freckles` and `Teal` or `Hazel`, and the
   `Underwear (body)` row, `Bra`. The tattoos sit at the same places on her
   body. She walks and jogs like the man, without errors in the Console. Press
   `>` again. Expected result: the man is back, with the face and eyes you chose
   for him before.

Against a GameService outside the Development environment the game messages
show `Only a Development GameService changes a body model or a look; character
creation chooses them.`, and nothing changes.

### Garments From Items

Give the offline character the Outfits Test Pack, join, and press C. Check each
step on the man and, after `>` on the `Body` row of the Admin menu, on the
woman.

1. Drag `Wool Trousers` onto `Legs`, then `Leather Jerkin` onto `Body`.
   Expected result: at each drop the body wears the brown wool trousers, and
   then the leather jerkin over them at the waist, both as meshes of their own
   close to the skin. The jerkin has short sleeves, no collar, and an open V
   laced across, where the skin shows between the laces. The skin under the
   garments is hidden except near their edges, so nothing shows through when
   you walk and turn, and a look into a sleeve, into the V, or at the hips below
   the hem shows skin, never a hole in the body. On the woman standing still,
   no skin shows through the jerkin at the shoulder seams.
2. Drag `Linen Shirt` onto `Body`. Expected result: the linen shirt takes the
   jerkin's place, and the jerkin moves into the shirt's inventory slot, since
   a body wears one chest piece. Stand, walk, and jog, and look at both hips up
   close from the front, the back, and each side. Expected result: no piece of
   the trousers shows through the shirt above its hem when you stand or walk, on
   the left hip as on the right; in the jog a sliver of the trousers may show at
   the back of the hip just above the hem, as
   [Project Overview](PROJECT_OVERVIEW.md#status-by-area) lists as open. A look
   up under the hem shows the trousers going on inside, never a hole or the
   background. Drag the shirt back into the inventory. Expected
   result: the trousers are whole again up to their waistband.
3. Choose `Tattoo` on the `Tattoo` row of the Admin menu and drag `Net Shirt`
   onto `Body`. Expected result: the tattoo and the skin show through the
   meshes of the net, and on the woman the bra too, since the net shirt does not
   hide underwear.
4. Wear `Wool Trousers`, `Leather Boots`, `Long-Sleeved Linen Shirt`, and
   `Leather Gloves`. Expected result: the trousers are tucked into brown leather
   boots that reach the middle of the calf, and brown leather gloves with five
   fingers that follow the hands cover the shirt's cuffs. No toes or fingertips
   show through, and nothing of the trousers or the sleeves shows through the
   boots or the gloves when you walk, jog, and turn; a look into a boot's shaft
   or a glove's cuff shows the trouser leg or the sleeve going on inside. The
   soles sink about 1 cm into the ground. Drag the boots and gloves back into
   the inventory. Expected result: the bare feet and hands are back, whole.
5. Wear `Leather Boots` and `Wool Robe`, then `Long-Sleeved Linen Shirt`, then
   `Wool Robe` again. Expected result: the robe reaches the ankles with the
   boots showing below it, and the shirt and the robe replace each other, since
   both are chest pieces. The robe's skirt starts just below the navel and falls
   straight over the hips, wider toward the hem, without showing the shape of
   the legs. With `Wool Trousers` under the robe, the trousers are not drawn.
6. Walk, jog, stop, and turn in the robe. Expected result: the skirt follows the
   legs and settles when you stop, no leg pokes out through the skirt, and no
   hole shows anywhere.
7. Wear `Long-Sleeved Linen Shirt`, choose `DarkBrownHair` on the `Hair` row,
   then wear `Wool Hood` on `Head`. Expected result: the hair falls to the
   shoulders. The grey-brown hood covers the head, with the fringe and a little
   hair at the sides of the face showing in its opening; the hair is pressed
   flat under it and comes through nowhere, and the hood's short collar lies
   over the neck.
8. Wear `Nasal Helm` on `Head`. Expected result: the helmet takes the hood's
   place, and the hood moves into the inventory. A pointed riveted iron helmet
   sits above the brows and the ears with the leather lining showing below the
   iron and the nasal down in front of the nose, and the hair, pressed flat
   under it, hangs out below it to the shoulders. Choose `none` on the `Hair`
   row. Expected result: a bald head under the helmet; the hair is part of the
   look, not an item.
9. Walk, jog, and turn with the hood and with the helmet. Expected result:
   nothing of the hair or the shirt shows through the hood or the helmet, and a
   look up under them from below and behind shows the hair and the shirt whole,
   never a hole or the background.

Drag the items back into the inventory and the bare body is back. What a
character wears comes from its equipment, so it is the same after a new join.

### Dye Colors

1. At Mira's General Store, buy the Wool Robe for 40 Gold and the Blue Wool
   Robe for 60 Gold with the 100 Gold of a new character. Drag `Wool Robe` onto
   `Body`. Expected result: the undyed grey-brown wool robe reaches the ankles.
2. Drag `Blue Wool Robe` onto `Body`. Expected result: the robe turns medium
   blue with the same folds, hems, and stitches, and the grey-brown robe moves
   into the inventory slot the blue one came from.
3. With the Outfits Test Pack, wear `Blue Wool Robe`, `Blue Wool Hood`, and
   `Leather Boots`. Expected result: the robe and the hood are the same medium
   blue. With `Red Wool Robe` and `Red Wool Hood` they are the same warm madder
   red, and with `Wool Robe` and `Wool Hood` undyed grey-brown.
4. Switch to the woman. Expected result: she wears the same items in the same
   colors.

### Cloaks Cannot Be Worn

Cloaks will be achievement rewards worn from a window of their own, so no item
equips to the `back` slot; see
[Game Design](GAME_DESIGN.md#achievements-and-cloaks).

1. Press C. Expected result: the paper doll has no `Back` slot, and the cell
   right of `Neck` is empty.
2. Leave the shard and give the character a `Wool Cloak` with the
   [Inventory Item Grants Window](#inventory-item-grants-window), then join
   again and press B. Expected result: the cloak lies in Permanent Inventory.
   Right-clicking it reports `Right-click equips equipment; drag this item to
   move it.`, and dragging it lights no equipment slot green.
3. Open Mira's `Trade`. Expected result: the offers list no cloak, and with
   the cloak on the `Sell` slot the button reads `Sell 1 Wool Cloak for 14
   Gold`.
4. A character that wore a cloak before migration
   `202611021200_remove_cloak_equipment` ran: open the `Recovery` tab at an NPC
   that offers Recovery Storage. Expected result: a delivery
   `Recovered: cloaks can no longer be worn` holds the cloak, and dragging it
   onto a Permanent Inventory slot moves it there.

### Lower And Raise The Hood

1. Wear `Wool Hood` and `Wool Robe`, and press C. Expected result: a small
   hood button shows at the Equipment window's `Head` slot, and its tooltip
   says `Lower Wool Hood`.
2. Press it. Expected result: the hood falls back onto the shoulders, the button
   turns cyan, and its tooltip says `Raise Wool Hood`. Press it again to raise
   the hood.
3. Leave the shard with the hood lowered and join again. Expected result: the
   hood is still down.

### Other Players, Bots, And Corpses

1. Join the same shard near the first character with the
   [second client](#add-a-second-client). Expected result: each client shows
   the other player in its own body model, look, hair, robe, and hood.
   Lowering or raising the hood, changing an item, or stepping the `Face` and
   `Body` rows of the Admin menu in the first client changes the character in
   the second within a moment, and the change stays after leaving and joining
   again.
2. Start the stress arena worker, start development bots on it as
   [Active Simulation Bots](ACTIVE_SIMULATION_BOTS.md) describes, and join
   `Local Stress Arena`. Expected result: the bots show both bodies, about half
   each, with varied faces, eyes, hair, and outfits of shirts, trousers, boots,
   and robes, and none wears a cloak. Some hold weapons, such as a sword, a shield, both, a
   shortbow, or a staff, but never a shield together with a weapon that takes
   both hands. Each bot keeps its body and look while it walks in and out of
   view.
3. Let the dressed character die, such as to the wolves. Expected result: the
   dying body keeps its clothes until the respawn, then the corpse lies there
   in the character's body and look, with the hood as it was, wearing the robe
   and the hood. Loot the robe from the corpse with the second character.
   Expected result: the robe leaves the lying body at once.

### Bodies Show Only Dressed

A body shows only once the content of its whole look is loaded, as
[Body Content](UNITY_CLIENT_ARCHITECTURE.md#body-content) describes. In the
Editor every load takes the simulated delay of the Addressables settings, 0.1 s,
so the waiting is short but real; with `Play Mode Script > Use Existing Build`
after a content build, as
[Client Project And Content Loading](#client-project-and-content-loading)
describes, the loads read the built bundles.

1. Join with a dressed character that has hair. Expected result: after
   CharacterSelect the screen is black for a moment with the interface over it,
   and the World then shows the character in its hair and clothes; it never
   shows the character in its underwear. The Console shows `[CLIENT] Entered the
   World ... ms after the scene started: the content of the local look was
   loaded after ... ms, and the first view with the ... players in view was
   ready.`, or, with many players in view in the Editor, that the first view
   showed at its cap of 1000 ms.
2. Join the same shard near the first character with the
   [second client](#add-a-second-client), wearing a robe and the hood, and walk
   toward the first. Expected result: the first client shows the second
   character only once it is whole, with its hair, robe, and hood, never in
   part of it or in its underwear.
3. In the second client, put on an item that nobody in view wears, such as a
   shield or a staff, then raise and lower the hood. Expected result: the first
   client shows the character in its old look until the new one shows whole, a
   moment later; no frame shows it without a garment or with an empty hand that
   should hold the item.
4. Walk the first character more than 140 m away from the second and back
   within a few seconds, then again after half a minute. Expected result: the
   second character shows whole both times; the Console shows no `[BODY
   CONTENT]` error.
5. Let the second character die and respawn, and walk the first character to
   its corpse from out of view. Expected result: the corpse shows the body as it
   died, in the look and garments still in it, once it shows at all.

### Near And Far Players

The worker sends a player's record only when it is due, nearest first, as
[Entity Registry And Replication](SERVICE_FEATURES.md#entity-registry-and-replication)
describes.

1. Start GameService and the default worker, start twelve development bots on
   Development World 2 with
   `dotnet run --project tools/ActiveSimulationBots --configuration Release -- --ActiveSimulationBots:ShardId local-shard-1 --ActiveSimulationBots:MinimumActiveBots 12 --ActiveSimulationBots:MaximumActiveBots 12 --ActiveSimulationBots:MinimumBehaviorSeconds 8 --ActiveSimulationBots:MaximumBehaviorSeconds 12`,
   whose walks of 40 to 60 m carry bots beyond 58 m within minutes, and join
   at the World spawn. In the F2 Debug menu, turn on `Record measurements to a
   file`. Expected result: a bot that walks within about 50 m moves as
   smoothly as the local player, and `Remote starved / longest` stays at 0 %
   while the bots walk.
2. Watch a bot that walks more than 58 m away. Expected result: it walks
   smoothly too, about 0.4 s behind the worker instead of 0.13 s, without
   stepping five times a second, freezing, or jumping.
3. Watch a bot that stops, near and far. Expected result: it stands where it
   stopped, without sliding on and back, and stays there, although its record
   now comes about once a second.
4. Watch a bot walk across 50 m toward the spawn or across 58 m away from it.
   Expected result: no jump and no pause at the border; at most its walk looks
   an eighth slower or faster for about a second.
5. Walk about 140 m away from the bots and back, so that bots come into view
   at about 128 m while they walk. Expected result: such a bot appears, stands
   for about a fifth of a second, and then walks on at its own speed; it never
   rushes ahead to catch up.
6. Watch a bot more than 58 m away that stands for a while and then walks off.
   Expected result: it starts at its own speed or a little slower and never
   walks faster than it does afterwards, neither at the start nor a moment
   later.

### A Crowd Enters A View A Budget At A Time

A connection gets at most 128 entities into its view between two of its
refreshes, the nearest first, and only while its reliable queue has room for
them, as [Interest Management](SERVICE_FEATURES.md#interest-management)
describes, so a crowd can never fill the reliable queue that disconnects a peer,
however slowly the client acknowledges.

1. Start the infrastructure, DirectoryService, GameService, and the stress arena worker as
   [Active Simulation Bots](ACTIVE_SIMULATION_BOTS.md#run-the-local-population)
   describes, and start 200 bots, more than one view takes at once, all inside
   one interest radius:

   ```powershell
   dotnet run --project tools/ActiveSimulationBots --configuration Release -- --ActiveSimulationBots:MinimumActiveBots 200 --ActiveSimulationBots:MaximumActiveBots 200
   ```

2. Join `Local Stress Arena` with the Unity client once the bots have joined.
   Expected result: the bots come into view around the character within about a
   second of the first picture, the nearest first and a few a frame, not all at
   once. The client is not disconnected, the stress arena worker's log has no
   line `Disconnecting UDP peer`, and a second client that joins the same way
   sees the crowd the same.
3. With the [monitoring stack](MONITORING.md#run-the-monitoring-stack) running,
   open Explore in Grafana and read
   `simulation_worker_realtime_interest_entries_deferred_total`. Expected
   result: the series with `cause="burst"` grew while the bots and the client
   joined, and both causes stay at the same value while the crowd stands, since
   nothing waits any more. The counter
   `simulation_worker_realtime_peers_disconnected_total` has no series.
4. Leave the client, and join again through the `poor` profile of the network
   impairment proxy, a round trip of 200 ms, as
   [Play On A Bad Network](#play-on-a-bad-network) describes. Expected result:
   the 200 bots fill in over a second or two instead of a second: 400 packets
   at a window of 64 per round trip take about 1.3 s, and the loss of the
   profile slows it further, a few bots at a time and still nearest first; the
   client is not disconnected, and the worker log has no line `Disconnecting
   UDP peer`. The `cause="queue"` series grew while the crowd filled in.
5. Run the worker-level checks of a crowd of 700 entities around one
   connection, on a line that keeps up and on lines with a round trip of 200 and
   400 ms, of a client that acknowledges nothing for three seconds, and of a
   player who is moved out of a crowd of 900 into one of 300:

   ```powershell
   dotnet test tests/Server/Mmorpg.SimulationWorker.Tests --configuration Release --filter "FullyQualifiedName~EntryBurstTests"
   ```

   Expected result: seven tests pass; with `--logger "console;verbosity=detailed"`
   each prints how long the crowd took to be in the view, under a second on a
   line that keeps up, and to be delivered, about 5 s at 200 ms and 10 s at
   400 ms.

## Art In The Game

The models, materials, clips, catalogs, prefabs, and item presentation of
every approved asset are committed, so no Unity Editor step is needed before
these checks. [Art Pipeline](ART_PIPELINE.md#assets) describes each asset.

### Tiling World Textures

1. Run `./tools/LocalStack.ps1` and [join](#join-with-the-unity-client) the
   World containing the changed surface. Find an open stretch spanning several
   tiles and a boundary with another surface. The reference meadow lies
   beyond the south gate of Development World 2.
2. Walk along the boundary at normal zoom. Zoom in and inspect the joins.
   Expect steady detail, consistent scale and continuous paving or board
   joints where present. Watch for seams, flicker and sliding detail.
3. Zoom out. Drag with the middle mouse button to look nearly straight down
   at the ground or face a wall squarely. Inspect the stretch from this angle
   and again after turning about 45 degrees. Look for mirrored V shapes,
   swirls, diagonal bands, checkerboards or identical marks at fixed intervals.
   Reject any unintended pattern, even if it appears at only one angle.
4. Capture the normal and wide views. For revisions, compare before and after
   from the same spot with matching light, camera angle and zoom. Report the
   location, views and result for each surface.

### South Road

1. Run `./tools/LocalStack.ps1` and [join](#join-with-the-unity-client)
   Development World 2 on Local Shard 1. Walk south between the two guards.
2. Cross the gate at `(0, 0, -36)`. Look down the road and turn back. Expect
   worn paving at the gate and a gravel track with uneven earthen margins.
   Zoom in and out. Check that the stones stay put and the player casts a
   shadow across the paving and gravel in sunlight.
3. Walk past the Meadow sign to `(0, 0, -78)`. Expect the track to peter out
   in green grass. Follow steps 2 to 4 of the [tiling check](#tiling-world-textures)
   on the open meadow and the road edges. Expect uneven patches of green
   and fine strokes that stay in place as you turn and zoom in.
4. Click on both verges and walk back to town. Expect the same movement
   across every surface, with no flicker or rectangular edge across the
   track. The other three roads still use the test palette.

### Resource Node Models

1. In Unity, open `Assets/Prefabs/WorldActors/Resource_IronVein.prefab`.
   Expected result: the Inspector names it a Prefab Variant of
   `Resource_IronVein`, with the children `Available` and `Depleted`, both
   enabled in the prefab. `Available` shows grey faceted rocks with orange ore,
   and `Depleted` the same rocks with broken flat tops, rubble, and no ore.
2. In the game, walk to the quarry. Expected result: each Iron Vein, about
   1.5 m wide and 1 m high, shows rust-orange ore from every camera angle, and a
   click on the rocks opens it. A depleted vein shows the depleted model and
   returns with ore about 30 seconds later.
3. Open `Assets/Prefabs/WorldActors/Resource_OakTree.prefab`. Expected result: a
   Prefab Variant of `Resource_OakTree` with `Available` and `Depleted`.
   `Available` shows a twisted brown trunk on five roots under a broad crown of
   faceted dark and light green clumps, with four large golden acorns hanging
   below its rim, and `Depleted` the stump cut at knee height with a pale cut
   face, two splinters, the same roots, and wood chips.
4. In the game, walk to the `OAK GROVE` sign at `(28, 0, -74)`. Expected
   result: four Oak Trees around `(40, 0, -90)`, each about 5.6 m high, three
   times the character, turned differently, and a click anywhere on a tree,
   crown included, opens it. A felled tree shows the stump and returns whole
   about 30 seconds later.

### Human Bodies In Blender

1. Run `tools/art/Sync-HumanBase.ps1` on a clean art checkout after a model
   edit. Open `artifacts/human-base/Human_Base_Rig.blend` and play the
   timeline. Check both bodies from the front, back and side. The armpits
   should open gradually and the thigh should blend into the seated pelvis.
   From the side, compare the calf just below the knee and the biceps above
   the elbow with their shape at rest. Look for an abrupt notch in the calf
   or a hollow across the upper arm. Contact inside a deep fold is expected.
   The outside of the joint should stay rounded as it bends. Repeat with
   trousers and short sleeves. From the front, check the centre seam and both
   sides of the shirt hem. The seam should rise with the thighs without a
   sharp central pinch. Check the hands against the thighs as the hips lower.
   Compare the inside of the elbow at a right angle and in the full bend.
   From behind, check the outline below each
   shoulder blade with the arms lowered and swinging.
2. Zoom in on the hands and the face. The curled fingers should stay apart.
   Compare the open hand, fist and grip from the palm and knuckle sides.
   Scrub the closing and opening strokes. The little finger should curl
   toward the palm and the thumb should clear the index finger in both
   directions. Check the finger taper and webbing with and without gloves.
   The eyelids should meet across the eye without exposing a strip of the
   eyeball. Inspect the jaw and underside of the chin as the mouth opens.
3. Check `artifacts/human-base/report.txt` for the deformation ranges and
   matching part boundaries. Inspect the toe islands in the UV Editor on
   both feet. Every toe should have room for paint on either side of the seam.
4. Review the fitted shirt with trousers and boots, long sleeves with gloves,
   and the robe with boots. Look along the hems, cuffs and waistband in the
   seated and overhead poses. No skin or inner layer should show through a
   covering layer. Inspect hair and headwear again with the head turned.
   In the Unity Wardrobe, layer the lowered hood over the cloak and robe.
   Check the nape and the lower corners of the cloak from behind at rest,
   then play the walk and jog on both bodies. In the Blender game views,
   inspect `CloakRobe` at frame 7 of `OneHandStrike` from behind. Both
   corners of the cloak should remain outside the robe. Check `Net` at frame
   12 of `GreataxeSwing` for gaps in the net across the shoulder. Run
   `./tools/Run-UnityEditorTests.ps1 -Filter ClothChainSolverTests` to check
   the first jogging steps and the transition between cloth detail levels
   on both bodies. The leg contact stays within 1 mm of its allowed depth.
5. Scrub a complete `Walk` and `Jog` cycle on each body in Blender with
   boots on. Watch from the front through heel lift and toe off. Knees
   should track the stride without snapping sideways and the boots should
   clear each other. Check the folded knee again from the side in `Jog`.
   Complete the [art review](ART_PIPELINE.md#review-approve-and-export-an-asset)
   before exporting.
6. In `MMORPG > Tools > Art Pipeline > Wardrobe`, select each body in turn
   without outer clothing. Play `Idle` for four seconds from the front,
   side and back. The heels stay down and the knees stay soft as the weight
   shifts. The male torso narrows below the ribs. Zoom in on both armpits.
   The biceps should meet the ribs in a soft crease without a persistent
   strip of background through the fold. A little overlap is fine. Check
   that the hands clear the hips and the elbows keep their shape. Play
   `Walk` and watch the fold open as the arm swings away. Repeat with
   `LinenLongShirt` and gloves and check that the sleeves follow the arms.
   Switch to `NetShirt`, play `Jog` and follow each armhole from behind.
   The mesh pattern should continue across the moving sleeve seam.
   Toggle `IronGreataxe` and watch the right wrist and elbow from above.
   The hand follows the forearm and the upper arm keeps its width.
7. In Development World 2, watch a Wary Frostwolf near `(-12, 0, -92)`.
   Its ears flick and its head turns. Check the white ruff, blue coat and
   turquoise ice crystals from the front, side and above. In the wolf woods
   near `(-105, 0, -105)`, watch a Frostwolf walk, gallop and lunge with its jaws
   open. Its paws should stay planted during contact. When it dies it falls
   onto its side and the legs settle. The Frostwolf Alpha in the lair is
   larger and darker. For a repeatable check in the open Editor run
   `./tools/Run-UnityEditorTests.ps1 -Mode EditMode -Filter CreaturePresentationTests`.
   The imported mesh stays within 12 mm of the floor at its deepest contact.

### Human Bodies And Clips

1. In Unity, open `Assets/Prefabs/Player/HumanMaleBody.prefab`. Expected
   result: a Prefab Variant of `Human_Male` with an `Animator` that uses
   `HumanLocomotion` and the avatar `Human_MaleAvatar`, a
   `CharacterLocomotionAnimator`, and a `PlayerBodyAppearance` with the skin
   materials `M_Body_Male` and `M_Face_Male`. `HumanFemaleBody.prefab` is the
   same for `Human_Female`, with `Human_FemaleAvatar`, `M_Body_Female`, and
   `M_Face_Female`.
2. Open `Assets/Prefabs/Player/LocalPlayer.prefab`. Expected result:
   `PlayerVisual` has no child and a `PlayerBodySlot` whose `Models` is
   `PlayerBodyModels`, which lists `Human_Male` first, then `Human_Female`.
3. Join with a new character. Expected result: the character is the male body
   in underwear, standing in `Idle` and breathing.
4. Click the ground 15 m away. Watch from the side and from behind, and
   repeat with the female body. At 5 m/s the runner leans forward, pushes off
   through the toes and lifts the trailing heel. Each knee swings forward
   with the opposite arm. The feet land near the center line without sliding.
   Check that the strides repeat smoothly and the body returns to `Idle` on arrival.
5. Let the wolves kill an unarmed character several times. Watch for both
   falls. `Death` drops backward over one hip and ends on the back with one
   knee bent. `DeathForward` drops to the knees and lands face down with
   the head turned. The upper arms should keep their shape. Each death
   has an independent 50/50 chance, so repeats are normal. The body holds
   its pose until the countdown ends, then stands in `Idle` at the spawn.
   To check each clip directly, select `Death` and `DeathForward` in the
   Wardrobe with each human body.
6. Watch another character die from the second client, and join a client while
   a character is dead. Expected result: the other body falls the same way and
   lies until it respawns; a client that joins later sees it lying in the end
   pose without falling again. After the respawn, its corpse stays at the place
   of death as the same body lying in the same pose and direction, and a click
   on it opens the corpse.
7. Stand within a few meters of another character, or turn the camera with the
   middle mouse button to face your own character and zoom in, and watch for
   half a minute; then open the Equipment window (`C`). Expected result: the
   eyes blink about every four seconds, irregularly between two and six seconds
   apart, each blink a quick close and open of both lids together, and now and
   then twice in quick succession. The figure in the Equipment window blinks
   too. Characters further than about 25 m from the camera do not blink; the
   distance counts from the camera, not from your character, which the orbit
   camera can be up to 10 m away from.
8. Die, or watch another character die, as in steps 5 and 6. Expected result:
   the eyes close as the body falls and stay closed while it lies dead, also
   for a client that joins while it lies there; the corpse left after the
   respawn lies with closed eyes; and the respawned body has open eyes and
   blinks again.

### Weapons And Tools In The Wardrobe

`MMORPG > Tools > Art Pipeline > Wardrobe` shows a body on a checkered ground
with chosen garments, paint, and attachments, and plays its clips.

1. Tick `IronSword` and `HeaterShield` under `Attachments`, and play `Idle`,
   `Walk`, and `Jog` on both bodies. Expected result: the sword lies in the
   closed right hand with the blade forward, the shield hangs from the closed
   left hand outward along the forearm with its point down, both follow the
   hands, and `Held` lists both.
2. Tick `OakStaff` instead, and play `Idle`, `Walk`, `Jog`, and `Cast`.
   Expected result: a knotted oak staff about 1.7 m long with a silver-shod
   foot, a leather grip between two silver bands, a twig with two oak leaves,
   and four roots that hold a glowing blue crystal. The right hand holds it
   upright beside the hip with the elbow bent, also while walking and jogging,
   and `Cast` thrusts it forward again and again while the left hand points
   ahead.
3. Tick `MiningPickaxe` and play `Mine` on both bodies. Expected result: the
   body lifts the pickaxe over its right shoulder and strikes it down in front
   of it every 1.5 s, both hands on the haft, the left one on the leather wrap
   near the butt. Tick `WoodcuttingAxe` instead and play `Chop`. Expected
   result: the axe is lifted over the right shoulder and hewn diagonally down
   to the left.
4. In the game, equip the Iron Sword and the Heater Shield. Expected result:
   the character holds them at once, as in the Wardrobe, and unequipping one
   opens its hand. Equip the Training Shortbow. Expected result: it takes the
   main hand and blocks the off hand, so the sword and the shield go to the
   inventory and the bow sits in the left hand.

### Garments In The Wardrobe

Pick each body in turn in `Body`.

1. Tick `WoolTrousers` and `LeatherJerkin`. Expected result: the body wears
   both, and `Drawn` reads `WoolTrousers, LeatherJerkin`. Press `Jog`. Expected
   result: the body jogs, the ground moves along under it at 5.0 m/s with the
   feet planted on it while they are down, each cycle runs to its end before
   the next, and the jerkin follows the arms and the torso; only at the armpits
   can a little skin come through as the arms swing. Drag in the view to see
   the body from every side and scroll to come closer: below the hem the hips
   are whole, the V shows the chest between the laces, and a look up into a
   sleeve shows the arm going on inside. Press `Death`. Expected result: the
   body falls and lies on its back in the jerkin.
2. Tick `WoolTrousers`, `LeatherBoots`, `LinenLongShirt`, and `LeatherGloves`.
   Expected result: `Drawn` lists all four. Press `Walk`, `Jog`, and `Death`.
   Expected result: the boots follow the feet and bend at the front of the
   ankle, the gloves' fingers follow the hands, and the body falls and lies in
   the outfit.
3. Tick `LeatherBoots`, `WoolRobe`, and `WoolCloak`. Expected result: the
   cloak lies on the trapezius beside the neck, not on the shoulder muscle, and
   fans out in front from a large round bronze clasp on each side, with the
   throat and the chest free. Its back hangs from the nape between the arms and
   falls straight over the skirt, with no skirt showing through it and no bulge
   in the middle of the back. Press `Walk`, `Jog`, and `Death`, and drag around
   the body. Expected result: the skirt and the cloak swing with the steps, the
   legs stay inside the skirt and in front of the cloak, the cloak is pushed
   back by legs that kick back, the cloak lies over the skirt, and its inside
   shows from the front. During `Jog`, set `Playback` to a tenth and
   watch a complete stride in profile. The back should lift over the boot
   without a sharp fold at the waist. From the front quarter, follow
   each knee from its highest point until the opposite leg takes over.
   Expect a rounded bend over the knee, no sudden crease at the hip
   and a hem that still swings below the knee. Repeat in `Walk` and
   check both `Springs` settings.
   During `Death` and `DeathForward` the front should pass over both knees as
   the body folds. Follow each hand from
   `Idle` through the crouch and the landing, also with `LeatherGloves`.
   Both hands should move past the skirt without sinking into it.
   Check the forearms from both sides as the elbows open in turn.
   Repeat with just the robe and then the cloak with `LinenShirt` and
   `WoolTrousers`. Inspect the hem from behind as the legs trade places.
   Look for a shallow fold between the knees, a narrower back below
   the hips and a softly uneven lower edge. The two hems should stay
   separate even at the highest kick. On the female body, also watch
   the front just below the waist as the thighs fold up in `Death`.
4. Tick `LinenLongShirt`, `WoolTrousers`, and `WoolCloak`. Expected result:
   the cloak lies flat under the hood area and gathers below it. The
   long folds broaden toward the turned hem, with the corners rising
   slightly at the sides. Inspect it at rest and from behind during
   `Jog`. The shoulder line should hold steady while the hem swings.
5. Tick `LinenLongShirt`, `WoolCloak`, `DarkBrownHair`, and `WoolHoodUp`.
   Expected result: `Drawn` lists all four, the hair falls to the shoulders
   over the cloak, and it is pressed flat under the hood, whose short collar
   lies over the neck and the cloak, ending above the bronze clasps. Tick `WoolHoodDown` and then `IronNasalHelm` instead of the hood up,
   and press `Walk`, `Jog`, and `Death`. Expected result: the hair takes its own
   form under the lowered hood, whose bag stays on the upper back, and its
   pressed form under the helmet; the helmet moves with the head, and neither
   the hair nor the cloak comes through the hood or the helmet. Drag the view
   below and behind the head while it walks: the hair, the shirt, and the
   cloak's back show whole under the hood and the helmet, never a hole or the
   background.

### Folds And Recovery

In `MMORPG > Tools > Art Pipeline > Wardrobe`, try both bodies with
`LeatherBoots` and each of `WoolCloak`, `WoolRobe` and the two together.
Wear a shirt and trousers under the cloak when the robe is off.

1. Enable `Springs`. Play `Jog stop jog` from the side. The top should
   follow the torso while the hem trails past the heel. At the stop the
   folds should drop back into place within half a second without a kick.
2. Watch `Turn 180` from behind at a quarter of normal speed. The folds
   should open gradually along the back, the cloak should stay over the
   skirt and neither edge should cross a sleeve.
3. Play `Spin 720` at normal speed. The skirt should widen toward the hem
   and hang close again after the turn. Untick `Springs` to check the
   distant pose. There should be no extra lift or trailing motion.

### Cloth Timing

Outside Play Mode, run `MMORPG > Tools > Art Pipeline > Benchmark Cloth`.
Expect one Console message with median and 95th percentile milliseconds for
100, 200, and 400 jogging bodies in both garments. The same message
also lists the combined vertex and triangle counts for each body with
both garments and boots, followed by three pairs of CPU skinning times
in microseconds per character. The Editor can be busy for the duration
of the run. Compare three runs with the same Editor and
Burst settings and no other work running. See
[Measuring The Cloth](EQUIPMENT_VISUALS_DESIGN.md#measuring-the-cloth).

Run `./tools/Run-UnityEditorTests.ps1 -Mode EditMode -Filter Cloth`
and `python -B -m unittest discover -s tools/art/blender/tests -p test_cloth_core.py`
from the repository root. Expect all selected tests to pass, including the
shared drape fixtures and the frame-by-frame motion checks.

### Game Views Captured From The Game

[Capturing The Views From The Game](ART_PIPELINE.md#capturing-the-views-from-the-game)
describes the capture. Start without a stack and without an Editor on the
checkout, so the script shows that it starts and stops both.

1. Run `.\tools\art\Render-ArtViews.ps1 -Outfit Linen -Body Male`, then
   `.\tools\art\Capture-GameViews.ps1 -Outfit Linen -Body Male`. Expected result:
   the script starts the containers, DirectoryService, GameService, and the default worker, opens
   an Editor, enters Play Mode from `LoginMenu`, captures 37 views in a few
   seconds, closes the Editor, stops the services and the containers it
   started, deletes the copy of `.env` in a worktree, and ends with exit code 0
   in about two minutes; `git status` shows nothing new, and no `dotnet.exe`
   whose command line holds `MSBuild.dll` is left from the run. Run it again.
   Expected result: the same, signed in to the account `capture_views` that the
   first run on the database registered, with its character `Capture Views`.
2. Open `artifacts/art-views/game/Linen_Male.png`. Expected result: per view the
   Blender look on grey beside the game's picture in the town, the same body,
   outfit, pose, and framing. The rest views overlap 1.000: the body stands in
   the same place of the picture to the pixel. The views from yaw 215 are lit
   from the front in both; from yaw 35 the game shows the body's shaded back
   with its shadow on the ground. The attack frames hold the hands open, where
   the Blender view curls the fingers.
3. Run `.\tools\art\Capture-GameViews.ps1 -Outfit CloakRobe -Body Female -Pose
   Rest,Jog08` while the stack runs and the Editor is open. Expected result: it
   uses both, leaves both running, and the robe's skirt and the cloak lie as in
   the Blender view at rest and swing out in `Jog08`.
4. Run `.\tools\art\Render-ArtViews.ps1 -Outfit Linen -Body Female`, then
   `.\tools\art\Capture-GameViews.ps1 -Outfit Linen -Body Female` and open
   `artifacts/art-views/game/Linen_Female.png`. Expected result: the result
   line says `0 of 14 pose(s) over the bone budget of 10 mm`, `Bones on
   Female` gives about 5 mm on average, and on the sheet every clip frame of the
   female stands, reaches, and leans as in the game's picture, with `bones
   <mean>/<largest> mm` beside each overlap; `BowShot21` holds the bow arm out
   and the string hand at the chin in both, and only the fingers differ, open in
   the game and curled in the Blender view.

## World Builder

Check the [World Builder](DEVELOPMENT_WORLDS.md#world-builder) in Unity Edit
Mode without the stack. With saved scenes and the Editor open, run
`powershell -NoProfile -ExecutionPolicy Bypass -File tools/Run-UnityEditorTests.ps1 -Mode EditMode -Filter WorldBuilderCaveBrushTests,WorldBuilderCaveTests,WorldBuilderPlacementTests,WorldBuilderVegetationTests,WaterSurfacesTests,TerrainCarvingTests,WorldActorSpawnAuthoringViewTests`
from the repository root. All selected tests should pass.

### Vegetation Brush

Use a disposable checkout for this check. There are no Unity setup steps.

1. Open `Assets/Scenes/DevelopmentWorld2.unity` in Edit Mode. Choose
   `MMORPG > Tools > World Builder > Vegetation > Mixed`. With Meadow and a
   7 m radius, click `Paint in Scene` and drag along the south road from
   (0, 0, -45) to (0, 0, -72). Expect grass and small clusters of flowers
   along the verge and in the meadow, with the center of the road clear.
2. Use `Exact position > Place at XYZ` twice on the same patch. The second
   click should change nothing. Switch to Grass, raise and lower the density
   and try a width of 20 mm. Repaint at the same point. Surviving roots
   should stay fixed and the flowers should remain unchanged.
3. Choose `Flowers > Flower type > Daisy`. Paint at high density, then
   Shift-drag to remove daisies. Expect the other species and grass to stay.
   Undo once, save and reopen the scene. The daisies should be back.
4. Run `./tools/LocalStack.ps1` from the repository root. Open
   `Assets/Scenes/LoginMenu.unity`, enter Play Mode and join the World.
   Run through the painted verge near (3, 0, -60). Expect a light breeze,
   bending at the feet and recovery behind the player. Check the same effect
   near a passing mob. Walk away and back. The same clumps should reappear.
5. In Edit Mode, select `Grass` and the `Lawn` preset. Paint near (3, 0, -71).
   Try `Short fill %` at 0, 50 and 100 on the same spot. Check that the
   shorter grass fills gaps without moving the taller clumps or flowers.
   Save and rejoin from LoginMenu. Stand still, then run through the lawn.
   Nearby tips should move slightly at different times without a rolling wave.
   Turn off Wind and repaint. Expect still grass that bends underfoot.

### Cave painting and entrances

Use a disposable checkout for the save and bake steps. They create real
World content. Open `Assets/Scenes/DevelopmentWorld2.unity` in Edit Mode
and choose `MMORPG > Tools > World Builder > Underground`.

1. Open `meadow-rift`. Check the blue water and gold openings. Drag Fill
   over dry floor and water. Only eligible dry floor changes. Undo and
   redo the stroke. Preview the walls and return to the surface with Esc.
   Discard. Expect no map, scene or prefab changes.
2. Choose New cave with the default size and a north-facing Mouth. Choose
   Place entrance in Scene and click level ground near (62, 0, -138).
   Drag Carve east from the starter chamber, then Fill a corner. Undo
   the fill. Toggle Organic corners and Grid. Expect the same endpoints,
   a continuous passage and no disk changes.
3. Apply room. Reopen the new map and verify the passage. Add a Hatch
   on a straight rock edge at the far end, then pick ground near
   (80, 0, -138). Undo with Move chosen for the hatch. Expect the move to
   end with a message and no error in the Console. Redo. Apply room. Locate
   and move the hatch to (80, 0, -142).
   Apply + Bake. Check `git status --short` for the map, list, manifest,
   scene, room assets, Addressables entry and collision. Existing room
   prefabs should be untouched.
4. Commit in the disposable checkout. Change one floor mark of the new map to
   rock in a text editor and open the map again. Expect `map changed since the
   room was built` beside its name. Apply room. Expect the note to go away,
   and `The room is up to date` when you apply once more. Then add four pieces
   `Torch` close together in the text editor and apply. Expect an error about
   the light rule and only the map in `git status --short`.
5. Start the [local stack](LOCAL_DEVELOPMENT.md) with the new bake.
   In Play Mode walk into the mouth, follow the passage and leave by
   the ladder. Expect to arrive outside the moved hatch. Walk back the
   other way. Check that the client releases the room when you walk 40 m
   away from both openings, as [Rooms Behind An Opening](#rooms-behind-an-opening)
   describes.

### Cave brushes

In a disposable checkout, start a new cave in DevelopmentWorld2 as above.
Carve a broad chamber. Use separate areas of level floor for these checks.

1. With `Height > Raise`, drag over a patch twice. Expect a 1 m plateau
   even where a drag doubles back. Paint `Ramp` along its low side. Check
   that the arrows point uphill. Try `Lower` below the starting floor.
   Expect an error that the floor `traps a walker` and no apply while the pit
   has no ramp. Paint a `Ramp` out of it and the error goes away. Use `Level`
   from the original floor to flatten that patch.
2. With `Water`, drag on level-zero floor. Expect a blue pond and an
   uphill arrow. Extend from the pond. Drain a strip through its middle
   leaving room for two beaches. Check two water IDs, then undo the split.
3. With `Chasm`, cut a strip on dry floor. Restore part of it and redo
   the stroke after undo. Check that Preview shows the height step, ramp,
   water and dark opening. Until apply, expect no changed map or prefab.
4. Apply room and reopen the cave. Check the same heights and pond.
   Apply + Bake and restart the local stack. In Play Mode, walk into
   the pond and back out, up the ramp and around the gap. Expect wading,
   a reachable plateau and no path onto the chasm. Exit the cave and walk
   40 m away. The room and its pond should unload.

### Terrain, props and spawns

1. Create a Basic (URP) scene and save it under a new unused name, for
   example `Assets/BrushCheck.unity`. Open `MMORPG > Tools > World Builder`.
   Choose `Terrain > Tile > Exact position`, enter `(0, 0, 0)` and click
   `Place at XYZ`. Repeat at `(128, 0, 0)`. Expect two adjacent grass tiles.
   The same position again gives an overlap message and leaves two tiles.
2. Choose `Raise`, set height to 3 m, click `Paint in Scene`, drag across the
   join at X 64 and press Esc. Expect one ridge with a continuous seam. Change
   the stroke radius in the Inspector, disable and re-enable the stroke, then
   use `Lower` and `Level`. Check that Ctrl+Z reverses one drag at a time.
3. Use `Props > Tree`, spacing 5 m, then `Place in Scene`. Drag quickly over
   about 30 m of flat grass. Expect a row with five meters between trunks.
   Press Esc, search for `Tree`, choose a result and check that it is framed.
   Ctrl+Z removes the whole row. Drag quickly across the ridge between two
   low points. Expect trees on the crest as well as on both sides. Snap a
   point uphill using `Grid` and check its height at the snapped location.
   Place a Project prefab with `Props > Prefab`.
   It should retain its prefab link. Save and reopen the scene and click
   `Rebuild`. The hill keeps its height and the prop stays in place.
4. Open `Assets/Scenes/DevelopmentWorld2.unity`. Choose `Spawns > Node`, an
   iron vein, `Point` and `Place in Scene`. Click clear ground in the quarry.
   Expect a selected, unsaved entry for `development-world-2` in Spawn
   Authoring. Undo the entry. Try `Spawns > Player` on clear surface ground
   and cancel the confirmation. The spawn marker and files stay unchanged.
5. Return to `Assets/Scenes/LoginMenu.unity`. Delete only the test scene
   and its new `Assets/Art/Worlds/BrushCheck` folder in the Project window.

### Water and discarded edits

Use an unsaved scene, then Development World 2. Avoid Unity's native terrain
tools here because their changes to terrain data survive `Don't Save`.

1. Exit Play Mode, select `File > New Scene`, choose `Basic (URP)`, and click
   `Create`. Add `GameObject > 3D Object > Plane` and give it the position
   `(0, -3, 0)` and the scale `(12, 1, 12)`.
2. Open `MMORPG > Tools > World Builder` and choose `Water > Lake`. Expand
   `Exact position`, enter `(0, 0, 0)` and click `Place at XYZ`. Repeat with
   `Sea` at `(-40, -1, 0)` and `River` at `(0, 1.5, -14)`.
3. Select `Lake`. Drag a corner of its shore outward. Hold Shift and move the
   mouse along the shore, then click once. Select `Sea`, hold Ctrl, and click
   its points until three are left.
4. Select `River`, click its far end over the lake, and drag the cube on one of
   its banks outward. Hold Shift and click the + past that end, then press
   Ctrl+Z.
5. Click `Waterfall from the selected river`. Select `Lake`, drag it 1 m down
   with the Move tool, and press Ctrl+Z.
6. Select `River Waterfall`, clear its `Landing` in the Inspector, then click
   `Fall Into The Water Below`.
7. Open `Assets/Scenes/DevelopmentWorld2.unity`, choose `Don't Save`, and look
   at the World Builder window.
8. Select `Environment/Waterside/Water/Lake` and, in the Scene view, drag it
   slowly about 5 m south with the Move tool's blue arrow. Then press Ctrl+Z.
9. Select `Environment/Waterside/WatersideTerrain`, click `Give The Ground Back`
   in its `World Builder Terrain` component, choose `Give It Back`, and then
   press Ctrl+Z.
10. Select `Environment/Waterside/Water/Lake` and drag it about 5 m south again.
    Then open `Assets/Scenes/LoginMenu.unity` and choose `Don't Save`.
11. Open `Assets/Scenes/DevelopmentWorld2.unity`, look at the lake, and open
    `Assets/Scenes/LoginMenu.unity` again.

Expected result:

- Each click in step 2 adds the water below a `Water` group, named `Lake`,
  `Sea`, and `River`, with the ids `lake`, `sea`, and `river`. The window lists
  the three shapes and `No problems found.`
- A selected lake or sea shows its outline in light blue with a point at each
  corner. While a point is dragged, the water follows it. With Shift held, a
  green + follows the mouse along the shore, and the click adds a point there.
  With Ctrl held, the sea's points turn red, a click removes one, and the last
  three turn grey and stay.
- A selected river shows a line along its middle, thin lines along its banks,
  and a point at each end. The clicked point gets a position handle and a cube
  on each bank; dragging a cube widens the river there. With Shift held, a +
  shows past each end, and its click lengthens the river, which Ctrl+Z undoes.
- The waterfall falls from the river's end into the lake, as wide as the river,
  and the lake churns and foams where it lands. While the lake moves down, the
  waterfall falls further, and Ctrl+Z brings both back.
- Without a landing the waterfall disappears and `Problems` shows `River
  Waterfall: A waterfall falls into a water body: choose its Landing.`; `Fall
  Into The Water Below` brings it back.
- For Development World 2 the window lists `WatersideTerrain`, `Lake`, `River`,
  `Sea`, `Stream`, and `WaterfallSheet` with `No problems found.`
- While the lake is dragged, its floor, its bank, and their sand follow it a
  moment behind the mouse, and the plateau and its grass come back where it
  was. Ctrl+Z puts the lake, its floor, and its sand back as they were.
- `Give The Ground Back` flattens the waterside to its plateau, without beds,
  banks, or sand, so the lake, the river, and the sea inside the terrain lie
  hidden below it, and removes the component.
  Ctrl+Z brings the component back, and a moment later the beds and the sand
  are back as before.
- After `Don't Save` in step 10 the Console shows `[WORLD BUILDER] Rebuilt the
  terrain and water of Assets/Scenes/DevelopmentWorld2.unity from the saved scene,
  since its unsaved changes were thrown away.`, and in step 11 the lake, its
  floor, its sand, and the foam where the waterfall lands are where they were
  before step 8. `git status` shows no changed file.

## Client Project And Content Loading

1. Open `src/Client` and wait for the import. Expected result: the Console
   shows no compiler error, and each top-level folder below `Assets/Scripts`
   holds one assembly definition, with a `csc.rsp` beside it.
2. Add the line `#warning probe` inside any class below
   `src/Client/Assets/Scripts` or `src/Shared/GameSimulation/Runtime`, then run
   `powershell -NoProfile -ExecutionPolicy Bypass -File tools/Run-UnityEditorTests.ps1 -Mode EditMode -Filter ClientAssemblyArchitectureTests`.
   Expected result: the Console shows `error CS1030: #warning: 'probe'`, and the
   script prints only that line under `Compile errors:` and ends with exit code
   2, because project code compiles with warnings as errors. Remove the line and
   run the script again. Expected result: the scripts compile and the tests pass.
3. Open `Window > Asset Management > Addressables > Groups`. Expected result:
   the groups `Client Content`, `Item Icons`, `World Actor Prefabs`, `World
   Collision`, `World Scenes`, `Underground Rooms`, `Underground Kits`, `Body
   Content`, `Shared World Content` and `Shared Dependencies` exist,
   `World Scenes` holds `DevelopmentWorld1` and `DevelopmentWorld2`, and `Body
   Content` holds an entry per garment of each body, per attachment, and per
   image of an option or a paint layer, with addresses that start with
   `Bodies/`. Run `MMORPG > Tools > Art Pipeline > Update Appearance Catalogs`
   twice. Expected result: the Console says `Every appearance catalog, its
   content, and its Addressables entries are up to date.`, and `git status`
   shows no change.
4. Open `File > Build Profiles`. Expected result: the scene list holds only
   `LoginMenu` and `CharacterSelect`.
5. Join `Local Shard 1` from LoginMenu. Expected result: CharacterSelect shows
   `Loading DevelopmentWorld2.` briefly, the World scene opens with the local
   player and the authored NPC, Mob, and resource node prefabs, the Console has
   no warning or error, and `Leave Shard` in the Debug menu returns to
   CharacterSelect.
6. Run `MMORPG > Tools > Addressables > Apply Client Layout` twice. Expect a
   valid layout both times and no changes to the committed groups. Build the
   Addressables content with `Debug Build Layout` enabled, as
   [Unity Client Architecture](UNITY_CLIENT_ARCHITECTURE.md#content-loading-with-addressables)
   describes. In the newest Addressables Report, expect no duplicate assets
   under `Potential Issues`. Both World scenes should depend on the same
   `Shared World Content` bundle.
7. Switch the Play Mode Script to `Use Existing Build` and repeat step 5.
   Expect the same result, including visible player models and readable text.
   Switch back to `Use Asset Database` afterwards.

## Two Clients

These checks need the [second client](#add-a-second-client) and two accounts.

1. Join `local-shard-1` with a different character in each client, and click
   to walk with each while watching it from the other.

Expected result: each client has one predicted local player and one view of the
other character, a root of the World scene in the Hierarchy; the local player
is never duplicated. The other character moves smoothly instead of jumping
between the 15 snapshots per second, and after a short network or frame stall
its motion returns to its normal small delay instead of keeping extra delay.
Leaving or disconnecting removes its view at once, without waiting for a
snapshot timeout.

The other two-client checks sit with their features:
[one active account session](#one-active-account-session),
[NPC interactions side by side](#open-and-close-an-interaction),
[shared resource nodes](#mining), [weapon clips](#weapons-and-their-attacks),
[player versus player](#player-versus-player),
[looting one corpse together](#two-clients-at-one-corpse), and
[looks, garments, and corpses](#other-players-bots-and-corpses).

## Sealed Realtime Transport

Every UDP datagram of a joined client is encrypted and authenticated, as
[Transport Security](REALTIME_PROTOCOL.md#transport-security) describes. This
check shows that what someone on the path sends is dropped, counted, and
changes nothing for the player.

1. [Join with the Unity client](#join-with-the-unity-client) and walk.
2. Watch the worker terminal for its `Worker status` line, which comes every
   `NetworkMetricsLogSeconds`.
3. While the character walks, send three forged datagrams to the worker from
   PowerShell: one in the sealed format that no key made, one clear owner
   channel packet, and one of no known kind:

   ```powershell
   $udp = [System.Net.Sockets.UdpClient]::new()
   $sealed = [byte[]](1, 0, 0, 0, 0, 1, 0, 0, 0) + [byte[]]::new(40)
   $clear = [byte[]](0, 1, 0, 0, 14) + [byte[]]::new(20)
   $unknown = [byte[]](7, 7, 7)
   foreach ($datagram in @($sealed, $clear, $unknown)) {
       [void]$udp.Send($datagram, $datagram.Length, "127.0.0.1", 27015)
   }
   $udp.Dispose()
   ```

Expected result: while one character plays, the status line names the
datagrams per second in both directions and the sealing overhead in the form
`datagrams <n> received/s and <n> sent/s with <n> KiB/s of sealing, 0.0
dropped/s`, where the sealing rate is 25 bytes for every datagram of both
directions together. After the forged datagrams the next status line shows a
dropped rate above 0, and with the [monitoring stack](MONITORING.md#run-the-monitoring-stack)
`simulation_worker_realtime_datagrams_dropped_total` grows for the reasons
`unauthenticated`, `clear_not_allowed`, and `malformed`. The worker answers none
of them and logs nothing for them, and the character walks on without a hitch
or a disconnect. The forged datagrams come from another endpoint than the
client's; the tests of `RealtimeSealedTransportTests` send them from the
client's own endpoint through a relay on the path, with the same result.

## Play On A Bad Network

Every other check runs on loopback. This one puts the network impairment proxy
between the Editor and the default worker, as
[Run On A Bad Network](LOCAL_DEVELOPMENT.md#run-on-a-bad-network) describes,
so prediction, corrections, other players, combat, and the reconnect meet late,
lost, and duplicated packets. Run it after a change to the client's network
layer, movement prediction, remote players, the reconnect, or the realtime
protocol, and before a playtest.

1. Start PostgreSQL, Redis, DirectoryService, and GameService as in [Start The
   Stack](#start-the-stack), then the default worker with the proxy's port as
   its advertised port, and the proxy with the `good` profile, each in its own
   terminal:

   ```powershell
   dotnet run --project src/Server/SimulationWorker -- --SimulationWorker:AdvertisedUdpPort=27115
   dotnet run --project tools/NetworkImpairmentProxy --configuration Release -- --profile good --listen 127.0.0.1:27115 --forward 127.0.0.1:27015
   ```

2. Join `Local Shard 1` with the Editor and press F2.
3. Click a far point of the ground, then a point behind you, and walk a route
   with turns for half a minute; stand still; attack a Wary Frostwolf in the meadow
   south of the town until it dies and loot it; open Mira and sell an item; leave
   with `Leave Shard` and enter again.
4. Stop the proxy with `Ctrl+C` and start it again with `normal`, then `poor`,
   then `terrible`, and repeat steps 3 under each. A restarted proxy forwards
   from a new port, so the worker no longer knows the client: the client loses
   its connection at once, with `PeerNotFound` in the Console, reconnects by
   itself, and keeps its World and its place, as
   [A Lost Connection](#a-lost-connection) describes. Under `terrible`, keep
   walking for more than a minute: the outage falls 60 seconds after the proxy
   first heard from the client, and every join starts that count again.

Expected result, as far as the network part of the live stack test measured
it in
[The Client On A Bad Network](LOCAL_DEVELOPMENT.md#the-client-on-a-bad-network):

- The proxy prints its profile with what it does to each direction, a progress
  line every 10 seconds with one client, and when it stops, its counts: the
  share it dropped in each direction near the profile's loss, an applied delay
  near half the round trip, and a lateness p99 well below 1 ms.
- The F2 round trip reads about 30 ms under `good` and 80 ms under `normal`,
  where a lost packet can lift it to about 250 ms for a moment. Under `poor` and
  `terrible` it reads about 200 and 450 to 550 ms and jumps with lost packets,
  up to about 470 and 870 ms.
- Under every profile the character starts to walk at the click, because the
  client predicts it. While the line holds, F2's latest correction stays at
  0.000 m and its hard snaps at 0, because every owner snapshot confirms the
  prediction, and a character that stands still stands where the worker has it.
  The client never leaves the World by itself, under `terrible` neither, and
  the Console shows no error.
- Under `terrible` the line is down for 3 seconds once a minute, the first
  time 60 seconds after the proxy first heard from the client, which is when
  it entered the World; the proxy's progress line counts the packets it
  dropped in outages. To see the path continuation, click a point about 25 m
  away about 57 seconds after you entered the World, two or three seconds
  before the outage, and do not click again until it is over. The other
  players and the Mobs freeze where their last snapshot left them, your
  character walks on along its path and the camera follows it, and when the
  line comes back nothing jumps: F2's hard snaps stay at 0 and its latest
  correction near 0.000 m, because the worker walked the same path on. A path
  that ends during the outage ends there on both sides. Click another point
  during the outage instead, and when the line comes back the character moves
  to where the worker kept walking the old path, and the new path goes on
  from there: smoothly when that is less than 3 m away, otherwise as a jump
  that F2 counts as a hard snap. No `CONNECTION LOST` notice appears, because
  3 seconds stay below the 10-second realtime timeout.
- Another player who walks moves smoothly under `good`. Under `normal` it stops
  for up to a tenth of a second now and then, under `poor` for up to about half
  a second, and under `terrible` for up to about a second besides the outage,
  where its last snapshot stops it until the next one arrives. Right after you
  enter the World under `normal` and worse, it stands still for up to half a
  second before it starts to move.
- Mira's window opens about one round trip after the click, but a lost packet
  holds it back: in the measured runs at most about 70 ms under `good` and
  120 ms under `normal`, and up to 1.7 seconds under `poor` and 2.6 seconds
  under `terrible`.
- `Leave Shard` shows the body's countdown under every profile, also after
  minutes of walking and fighting, and the Console shows no `connection_lost`.
  A leave takes about one round trip; a lost answer adds LiteNetLib's resend,
  up to about a second under `terrible`, or up to the worker's 2 seconds, after
  which the answer comes with the disconnect: the Console then shows `The
  realtime connection closed with LeaveAccepted in its data before it arrived
  on its channel`. A leave that meets the outage of `terrible` takes
  until the line is back and ends the same way. A Character Select without the
  countdown and with `connection_lost` in the Console is a defect to record
  with the profile.
- What to look for, and to record with the profile when it shows: a jump of
  the character without an outage or after an outage without a click in it,
  other players or wolves jumping, an
  attack, a loot, or a trade that takes long to answer or answers twice, and a
  reconnect that does not come back. The live stack test plays no attack, loot,
  or trade, so only this check covers them.

## Client Benchmark Route

Close the Editor for this checkout. Check the [local prerequisites and
database effects](LOCAL_DEVELOPMENT.md#measure-the-client-with-a-crowd).
From the repository root run these commands separately.

```powershell
./tools/Measure-ClientCrowd.ps1 -CheckRoute -Platform Editor
./tools/Measure-ClientCrowd.ps1 -CheckRoute -PlayerBuild StandaloneRelease -MemoryCycles 2
./tools/Benchmark.ps1 -Analyze <path-to-crowd-player-json>
```

Leave the player open until it exits by itself. Closing it early invalidates
the attempt. Retry the standalone check with `-ReusePlayer` to use the
same local build. Expect the result folder to contain JSON and a v1 combat file.
Check the pictures of the crowd, sword, south gate and reloaded town.
The Editor captures the player camera without overlay UI. Use the
standalone check for inventory windows and rising numbers. In each combat
image look for a wolf and the red ring. Confirm twelve bot bodies, matching
Mob and effect counts in all three windows, a successful reload and two
departure and return cycles in the standalone run. Review the memory
samples after each departure for persistent growth. The chart should
separate standing, movement, inventory, turns, live combat and both
replays. No manual Editor actions are needed during the runs.

## Client Under A Crowd

The crowd measurement judges a change of how the client copes with many players
and Mobs in view and over a long session by numbers, as
[Measure The Client With A Crowd](LOCAL_DEVELOPMENT.md#measure-the-client-with-a-crowd)
describes. Run it after a change to bodies, looks, the body caches, remote
players, Mob presentation, or anything that spawns and destroys their objects,
and compare its tables with the baselines of
[Crowd Performance](UNITY_CLIENT_ARCHITECTURE.md#crowd-performance). Close the
Unity Editor of this checkout, games, browsers with video, and other heavy
programs first, and leave the machine alone while it runs.

1. Measure every kind, or one kind while iterating:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/Measure-ClientCrowd.ps1
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/Measure-ClientCrowd.ps1 -Only Standing -PlayerBuild StandaloneRelease
   ```

   Standing and arrival run at 250, 500 and 1,000. For the second command
   expect one local release build, three 60-second recordings and three rows
   in `crowd-summary.md`. Check the JSON for `developmentBuild: false`, the
   full population in `fewestShownBots`, frame p95 and remote starvation.
   To check memory retention, keep the same player open through two
   departures and returns with this command.

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/Measure-ClientCrowd.ps1 -Only Standing -PlayerBuild StandaloneRelease -Bots 1000 -MemoryCycles 2
   ```

   Expect one timed recording and five memory rows with 1,000, 0,
   1,000, 0 and 1,000 known bots. Compare the two empty samples and the
   two returns separately. Check the mesh and material counts alongside
   the memory readings. A peak during loading alone cannot show retention.

   For a visual check in
   an already open Editor, run the first command below, wait for the joined
   count, then run the second in another terminal. Keep the Game view visible.

   ```powershell
   ./tools/Measure-ClientCrowd.ps1 -Platform Editor -Bots 1000 -HoldMinutes 4
   ./tools/Run-UnityEditorTests.ps1 -Mode PlayMode -Filter LiveStackCrowdPlayModeTests -IncludeExplicit
   ```

   Watch for a mix of pauses, short adjustments, sustained walks, turns and
   approaches. The test should remain connected and show the whole crowd
   throughout the recording. Only the Player run measures departure and return.

2. Watch the test player's window during a run.

Expected result:

- A 1920 by 1080 window shows the arena from the spawn: the bots appear around
  the player, stand and walk for a minute, leave, and come back; in the churn
  bots keep appearing and vanishing; in the Mob runs Wary Frostwolves walk around
  the four corners of the arena and never attack the player, and when they
  first come into view they appear a few a frame, the nearest first, each with
  its nameplate.
- The script prints one table per kind and `Client crowd measured`, and exits
  with code 0. In the standing table every size keeps the columns of the
  baseline; the arrival and Mob tables have a `World entry / activation frame`
  column, the time from the start of the frame in which the World scene became
  active until the World showed and that frame's own length, which the arrival
  does not count; the arrival table has a `first` and a `return` row per size,
  the `return` row without an entry; the
  memory table has three rows per size, `with the crowd`, `crowd gone`, and
  `crowd back`, with the bots the client knew, 0 once the crowd left, and the
  entries of the body caches and of the body content; the churn
  shows spawns and despawns of about 3 a second; and the Mob table shows every
  Mob shown.
- Every bot appears dressed in its whole look, the nearest first, never in part
  of it; a bot in a combination of garments no bot showed before appears a frame
  or two after its build on a worker thread ends. Once the crowd left, the body
  meshes fall to the few the World keeps, the default look of each body model and
  the looks of the local player and its preview, the material copies to those
  they show, and the garment and attachment entries to those of the local
  player's look and its preview; the player log shows `[CLIENT] Prepared 2 body
  models` once per World.
- The player log of no run shows `Non-Legacy animations cannot be sampled`, and
  the `[CLIENT] Entered the World` line of a crowd run says that the first view
  with the players in view was ready or showed at its cap.
- What to look for, and to record with the run's folder: frames over 33.3 ms
  in an arrival, each with its `in it` line of what the profiler markers took in
  that frame, memory, body cache, or body content entries that stay up once
  the crowd left or grow with the crowd that came back, and an attempt that the script
  repeats again and again because other programs disturbed it.

## Check The Test Runner

From the repository root, run these commands in PowerShell.

```powershell
./tools/Test-Changes.ps1 -Compact -Plan -Path content/text/ui.json
Get-Content TestResults/checks.log -TotalCount 6
./tools/Test-Changes.ps1 -Compact -Path tools/ci/Test-QualityGate.ps1
```

Expect a short plan with both .NET and Unity, a detailed reason for the
selection in the log and a passing summary for the helper checks. The
helpers simulate failure and missing results without opening Unity.

## Benchmark Core

Use the [load prerequisites](#load-tooling) from a clean checkout. No Unity
Editor steps are required. Run the following in PowerShell.

```powershell
./tools/Benchmark.ps1 -Plan
./tools/Benchmark.ps1 -Schema | ConvertFrom-Json
./tools/Benchmark.ps1 -ResultSchema | ConvertFrom-Json
./tools/Benchmark.ps1 -Quick
./tools/Benchmark.ps1 -History
```

Expect the plan to include `server.playing-1000` without starting services.
Both schemas should parse, with `tasks` in the manifest properties and
`scores` in the result properties. History should include the new run.
Quick runs the ten-bot smoke test and prints a run ID and diagnostic score
on a healthy host. Check the activity, verdicts and measurement warnings
in the [saved run](BENCHMARK.md#saved-runs). No official total or population
claim appears. Its disposable containers and services should be gone.

Substitute that ID for `<id>` in the following commands.

```powershell
./tools/Benchmark.ps1 -Resume <id>
./tools/Benchmark.ps1 -Rescore <id>
./tools/Benchmark.ps1 -Import tools/load/baselines/playing-500.json
./tools/Benchmark.ps1 -RebuildIndex
```

Expect no second measured attempt, identical scores, a partial historical
import and both IDs in the rebuilt history. Compare two matching runs with
`./tools/Benchmark.ps1 -Compare <before-id>,<after-id>`. Expect the two
commits and deltas. A different scenario or host should block comparison. After
a change in `content`, expect the comparison and a first note that the game
content differs.

To check the [wait for a quiet computer](BENCHMARK.md#a-quiet-computer), start
a program that uses several processors, such as a build, and then `-Quick`.
Expect a line that names the program and no attempt while it runs. The attempt
starts within a minute after the program ends. Start the program again during
the load. Expect that the attempt does not count because it was disturbed by
other programs, a second attempt once it is quiet, and the first one as a
warning in the saved run. With `-NoWait` the same program does not delay the
run, which gets the warning `High background load.`

To check the load of [several Shards](STACK_STRESS_TESTING.md#game-service-mode),
run the small scenario, about 1.5 minutes, and then the scored tasks, about 45
minutes on a quiet computer.

```powershell
./tools/Test-Load.ps1 -Scenario shards-smoke
./tools/Benchmark.ps1 -Category shards
```

Expect the first to pass with 100 joined players and every kind of call without
a failure. The second should name joined players instead of bots while it runs,
and give both tasks a verdict with `item_move_p95_ms`, `item_move_p99_ms` and
`registry_heartbeat_p95_ms`. A task whose players could not all join has no points.
No load container or service should be left.

### Client Tasks

Use the prerequisites of the [client tasks](BENCHMARK.md#client-tasks). Close
the Unity Editor of this checkout, games and browsers with video. No manual
Unity Editor steps are required.

```powershell
./tools/Benchmark.ps1 -Scenario client.crowd-250
./tools/Benchmark.ps1 -Scenario client.route-1000
./tools/Benchmark.ps1 -Dashboard
```

Expect the first command to build the player once, about 12 minutes, and the
second to say that it uses that player. In each attempt a window shows the
stress arena full of dressed characters, or the walk through the south gate
and the fight with a wolf. It closes by itself. Expect three attempts per
task, a verdict per task and frame p95, p99 and stalls in the
[saved run](BENCHMARK.md#saved-runs). The dashboard should list the runs under
the client area and link each attempt to its `crowd-run.json`. Afterwards no
player, bot, service or benchmark container should be left.

Close the window of the player by hand during another run. Expect the run to
stop at once as incomplete, the same clean state and that `-Resume <id>`
measures the attempt again. Expect a run from a changed client file to build
again.

### Benchmark Dashboard

No services or Unity Editor steps are needed. Use a checkout with a few saved
runs, or run Quick first.

```powershell
./tools/Benchmark.ps1 -Dashboard
Invoke-Item artifacts/benchmarks/dashboard/index.html
./tools/Benchmark.ps1 -SetBaseline <before-id>
./tools/Benchmark.ps1 -Compare Baseline
./tools/Benchmark.ps1 -Freeze
```

Expect the page to open without a server or network. V1 shows "Not official"
and Target-1000 stays "Not verified" until nine reference runs pass. Change a
filter and select another run in the list. The run, its opportunities and its
charts should follow. Point at a chart to read its values. Check a narrow
window and the dark theme of Windows. The baseline comparison should name both
commits, and single samples should read "unconfirmed". `-Freeze` should list
the missing end-to-end area and leave no `lock.json`. Run `-Dashboard` twice
and expect identical files.

To confirm a known slowdown, run Quick three times, commit a temporary delay
in the worker's tick on a throwaway branch, run Quick three more times and
compare. Expect the changed measurements to read "regressed". Compare two
runs of the same commit and expect no confirmed change.

### Control Panel Operations

Needs Docker Desktop and the [monitoring settings](MONITORING.md#run-the-monitoring-stack)
in `.env`. No manual Unity Editor steps are required.

1. Run `./tools/ControlPanel.ps1` while nothing else runs. Expect the browser to
   open Operations with "The game services are stopped" and the parts of the map
   offline.
2. Press **Start monitoring**, and when it is done **Start the game services**.
   Expect the output of the scripts while they work, then "Everything runs", a
   green frame around every part, and numbers on the connections within a minute.
3. Join with the Unity client or start
   [bots](ACTIVE_SIMULATION_BOTS.md#run-the-local-population). Expect the players or
   bots and their traffic between Players and Worlds, and lines in the charts below.
   Compare one chart with **Open Grafana**. Expect the same values.
4. Move the pointer over a chart. Expect a line with the time and every value. Choose
   another dashboard, filter and period. Expect the charts to follow.
5. Press **Restart** at SocialService and confirm. Expect it to go offline and come
   back, while the players stay in the World.
6. Close the panel with Ctrl+C. Expect the page to say that the panel is closed, and
   the game to go on. Start the panel again. Expect the page to load itself again.
7. Start Quick on the Benchmark page and open Operations. Expect it to say that a
   run measures, with its buttons off.
8. Press **Stop the game services** and **Stop monitoring**. Expect `docker ps` to list
   only the PostgreSQL and Redis of the local stack, which keep the characters.

### Control Panel Admin

No manual Unity Editor steps are required beyond Play Mode.

1. Run `./tools/ControlPanel.ps1`. With the game services stopped, expect Admin to
   say that DirectoryService does not answer. Start the services on Operations and
   go back. Expect the totals and the newest players.
2. Search for a part of a character's name. Expect its account. Choose it, and
   expect the account, its characters and their numbers.
3. Join with that character in the Unity client. Expect the open player to
   show the Shard within five seconds. Give 100 gold with a reason. Expect the order to wait and then
   be done, and the gold in the client to rise, within about ten seconds. Do the same
   with an item and a level.
4. Leave the World and give gold again after the body is gone. Expect the order to be
   done at once.
5. Take more gold than the character has. Expect a failed order that says why, and
   the same balance.
6. Join again and ban the player for one hour. Expect the client to be disconnected
   and a new login to say that the account is banned. Lift the ban and expect the
   login to work.
7. Start Quick on the Benchmark page and open Admin. Expect it to say that a run
   measures.

### Benchmark Panel

Use the prerequisites of [a suite run](BENCHMARK.md#running-a-suite). Quick
needs Docker Desktop. No manual Unity Editor steps are required.

```powershell
./tools/Benchmark.ps1 -Panel
```

Expect the browser to open the Benchmark page with three buttons, each with a time
and a clock time when the run would be done. Press Quick. Expect the buttons to
turn off, the current task and the time left to show, and after two to three
minutes "Quick finished and passed" with the new run open below. Press Quick
again and then Stop the run. Expect "Quick was stopped" within a minute, and no
benchmark container in `docker ps`. Start Quick once more and close the
PowerShell window. Expect the page to say that the panel is closed, and the
services and the container to be gone within a minute. The saved
`index.html` of `-Dashboard` has no buttons and names the panel's command.

### Server Studies

Check all three [study plans](BENCHMARK.md#server-studies) and the two
endurance durations before scheduling long runs. For a short check run
`./tools/Test-Load.ps1 -Scenario focus-8 -DurationSeconds 45 -RecoverySeconds 30`
then `./tools/Benchmark.ps1 -Analyze artifacts/load/<run>`. Open the printed
HTML file. Expect eight joins and equipment changes, accepted strikes,
nonzero kills, tick bounds and sampled timing, and zero remaining players
and backlog. Inspect the volley count. A short run can miss a synchronized
attack. The full task requires at least two fighters in one volley.

Run `./tools/Measure-Replication.ps1 -Scaling` and analyze the printed
directory. Expect ten paired layouts, matching movement counts within
each pair and the cost of sampling. Check that the normal baseline remains
unchanged. No Unity Editor steps apply.

### Live Stack Benchmark

Use the [live stack prerequisites](BENCHMARK.md#live-stack) and Docker
Desktop on Windows. Close Unity for the build. No manual Editor actions
are required.

```powershell
./tools/Benchmark.ps1 -PlanEndToEnd
./tools/Build-Client.ps1 -Environment local -CrowdBenchmark
./tools/Benchmark.ps1 -EndToEnd smoke -Network normal
```

Expect 998 bots and two players in each target plan, and fewer in the
`playing` cases of the live tasks. The short case uses
eight bots and two release clients. Inspect the printed evidence directory
for both player traces, the worker trace and the load summary. Open the
HTML report and check both observations of the same damage event, the
inventory after rejoin and zero remaining players. A failed performance
check can still produce a complete report. Pass the raw smoke directory
to `./tools/Benchmark.ps1 -Target1000 <directory>` and expect a refusal.
For a short outage test, run
`./tools/Benchmark.ps1 -EndToEnd interruption -Network terrible`.
Inspect the dropped packets and the time until owner snapshots return on
each client. A lost operation must fail even during an expected outage.
To check interruption, stop one test player during admission. Expect a
failed run, the other player to exit and the named project to disappear
from `docker compose ls`. Repeat it and end `Mmorpg.Tools.Benchmark` in Task
Manager instead. Expect both players and the generator to exit at once, and
the services and the named project to be gone within two minutes.

For a scored [live task](BENCHMARK.md#live-tasks), run:

```powershell
./tools/Benchmark.ps1 -Scenario live.playing-250
./tools/Benchmark.ps1 -Dashboard
```

Expect three attempts. In each of them two windows show the town, a fight with
a wolf, and then a character that turns, changes its sword and heals until both
windows close by themselves. Expect the three response and starvation metrics
in the [saved run](BENCHMARK.md#saved-runs), the task under the end-to-end area
of the dashboard and no player, service or container afterwards. Another
computer than the suite's reference adds a warning.

## Load Tooling

Needs Docker Desktop running and no local stack on TCP 5500 and UDP 27025, and
UDP 27035 for a run under a network profile.
[Stack Stress Testing](STACK_STRESS_TESTING.md#run-a-scenario) describes the
command, the scenarios, and the rules of the table it prints. Run the smoke and
playing smoke checks after a change to `tools/Test-Load.ps1`,
`tools/StackStressGenerator`, `tools/SimulationBotClient`, or the stress fixture
routes, and the reference and hotspot checks after a change that the
[playing scenarios](STACK_STRESS_TESTING.md#what-the-playing-scenarios-are-for)
are for. Close games, browsers with video, and other heavy programs first: the
services and the generator share the machine.

### The Smoke Scenario

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario smoke
```

Expected result: the services start, ten bots join, walk, move inventory items,
and deposit into and loot from the shared corpse for 40 seconds, leave, and log
out. Every rule of the table reads `pass`, the script prints
`Load scenario smoke passed` and exits with code 0, and no `Mmorpg.*` process
and no `shooter-mmo-stack-stress` container is left. A run takes about one and
a half minutes.

### The Smoke Scenario On Linux

Needs the image `shooter-mmo/game-service:local`; the script says how to build it.
No manual Unity Editor steps are required.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario smoke -Linux
```

Expected result: the same as above, and while it runs, `docker ps` shows four
containers whose names start with `shooter-mmo-stack-stress-linux-` and no `Mmorpg.*`
service runs on Windows. The log lines `SimulationWorker stopped`, `GameService stopped`
and `DirectoryService stopped` show that each service stopped in order. None of the
containers is left.

### Moves Between Two Shard Groups Under Load

Needs TCP 5521 and 56433 free as well. No manual Unity Editor steps are required.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario groups-smoke
```

Expected result: in about two minutes 80 players join in two
[Shard Groups](STACK_STRESS_TESTING.md#two-shard-groups) and move back and forth.
The output has a `Call group_move` line without a failure and one `Shard Group`
line for each group. Every rule reads `pass`: `misplaced_characters`,
`group_item_difference`, `group_gold_difference` and `opening_check_findings`
measure 0, and their notes name as many items and as much gold as were given. No
`Mmorpg.*` process and no `shooter-mmo-stack-stress` container is left.

### One Lease Renewal Per Worker

Run the smoke scenario with GameService's request lines in its log, then count
the requests that keep the players' sessions alive:

```powershell
[Environment]::SetEnvironmentVariable("Logging__LogLevel__Microsoft.AspNetCore.Hosting.Diagnostics", "Information")
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario smoke
[Environment]::SetEnvironmentVariable("Logging__LogLevel__Microsoft.AspNetCore.Hosting.Diagnostics", $null)
$log = Get-ChildItem artifacts/load -Directory | Sort-Object Name | Select-Object -Last 1 |
    ForEach-Object { Join-Path $_.FullName "game-service.log" }
(Select-String -Path $log -Pattern "Request starting .*/api/simulation-workers/[^/]+/heartbeat").Count
(Select-String -Path $log -Pattern "Request starting .*/session-comparison").Count
(Select-String -Path $log -Pattern "Request starting .*/session-heartbeat").Count
```

Expected result: the run passes as [The Smoke Scenario](#the-smoke-scenario)
describes. The first count is one request per 10 seconds that the worker runs,
whatever the number of bots. The second is one per minute, so 1 or 2. The third
is 0, because that route no longer exists.

### The Smoke Scenario On A Normal Network

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario smoke -Network normal
```

Expected result: the plan reads `Network profile normal: the bots join through
the network impairment proxy ... on UDP 27035, which forwards to the worker on
UDP 27025`, and the worker advertises 27035. The script starts the proxy before
the services and stops it last, with `NetworkImpairmentProxy stopped`.
After the judge's service log classes it prints the proxy's counts: 10 clients,
about 1 % dropped at random in each direction and none in bursts or outages, an
applied delay with a p50 near 40 ms and a p99 below 47.5 ms, and a lateness
p99 well below 1 ms. In the table `input_acknowledgement_p99_ms` reads `<= 245
ms` with the note that names the profile's allowance of 95 ms,
`owner_snapshot_gaps` passes as not applicable with the measured gaps in its
note, `network_proxy_lateness_p99_ms` passes, and every other rule reads
`pass`. A `bot_failures` of one or two `connection_closed` is the known leave
finding of
[Measured Under The Profiles](STACK_STRESS_TESTING.md#measured-under-the-profiles),
not a fault of the tooling. The script prints `Load scenario smoke under the
network profile normal passed`, says that there is no baseline for smoke under `normal`, keeps
`network-proxy.json` and `network-proxy.log` in the run folder, and leaves no
`Mmorpg.*` process. A run takes about one and a half minutes.

### A Login Burst And A Logout Burst

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario login-burst
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario logout-burst
```

Expected result: before the ramp the generator prints `Registered 400 of 400
burst accounts` and `Registered 500 of 500 burst accounts`. Ten seconds into
the steady interval it prints `Login burst: 400 accounts at once` or `Logout
burst: 500 accounts at once` and, after it, `The login burst ended: 400 of 400
completed, 400 within 60 s`, with some hundred `auth_busy refusals` on the
reference machine, or `The logout burst ended: 500 of 500 completed, 500
within 60 s, 0 auth_busy refusals`. In the table `burst_incomplete_accounts`,
`worker_heartbeat_failures`, `auth_service_timeouts`, and
`http_unexpected_failures` read `pass`, the burst's note names its refusals,
retries, and median and longest seconds, and the DirectoryService log holds no
`Redis session revocation tombstones could not be stored`. Each run takes about
three minutes.

### GameService Goes Away Under Load

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario outage-60s -Plan
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario outage-60s
```

Expected result: the plan prints a `GameService outage:` line that names the
request and window files and says that the script stops GameService 60 s into
the steady interval and starts it again 60 s after the stop, and both services
get `Logging__Console__FormatterName = simple` and the timestamp settings. The
run prints `Asked tools/Test-Load.ps1 to stop GameService for 60 s`, `The
generator asked for the GameService outage`, `GameService stopped in <n> s`,
some `Bot <n> item state reload failed` lines while GameService is away,
`Starting GameService again 60 s after the stop`, and `GameService is ready
again <n> s after the stop`; no bot fails. After the verdict it prints a
`GameService outage:` block: the worker noticed the outage a few seconds after
the stop and the return within about 2 seconds of the readiness, all 100 bots
heard one notice of each kind, the refusals and in-flight failures inside the
window are counted as expected with none outside it, and the first durable
action committed a few seconds after the readiness. In the table the four
`outage_` rules, `worker_heartbeat_failures`, `http_unexpected_failures`, and
`item_invariant_violations` read `pass`, and `gameplay_unexpected_failures`
passes with a note that names what the outage explains, as
[GameService Outage Scenario](STACK_STRESS_TESTING.md#gameservice-outage-scenario)
describes. The
run folder holds `outage-request.json`, `outage-window.json`, and
`game-service-2.log`, and every log entry of both services starts with its UTC
time. A run takes about seven minutes.

### One GameService Process Stops Under Load

```powershell
./tools/Test-Load.ps1 -Scenario shards-smoke -GameServices 2 -StopGameService kill -DurationSeconds 90
./tools/Test-Load.ps1 -Scenario playing-smoke -GameServices 2 -StopGameService orderly -DurationSeconds 90
```

Expected result: the script starts two GameService processes, and 20 s into the
steady interval it kills or stops the first one and starts it again 20 s later.
Both runs pass with no failed call. The output names the calls that went to the
other process and the longest time an operation took meanwhile, and every rule
reads `pass`, among them `game_service_stop_longest_ms`, `item_invariant_violations`
and, in the second run, `worker_heartbeat_failures`. In the second run every bot stays
joined. A run takes about four minutes.

### Bots That Play

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario playing-smoke
```

Expected result: the script writes the World variant and says that its
collision revision differs from the checked-in one, because the variant adds 8
Iron Veins, so a Unity client cannot join this run. The generator registers,
equips, and logs in 20 accounts, and the bots join Development World 2 as 8
fighters, 2 of them with bows, 4 gatherers, 6 walkers, and 2 traders, equip
their kits, and are teleported to their home grounds. For 90 seconds the
fighters hunt and loot wolves, some die and walk back to their corpses, the
gatherers open the veins and gather Iron Ore until each vein depletes, the
traders sell pelts, buy arrows, and move items at Mira, and the walkers walk.
Then every bot leaves and logs out. The generator prints the role mix and
counters such as `kills`, `gatherYields`, and `vendorSales` above zero, the
gameplay table lists the `gather_*`, `vendor_*`, and `item_move` operations
without an unexpected rejection, every rule reads `pass`, the validity rules
included, and the script prints `Load scenario playing-smoke passed` in about
three and a half minutes.

### The Reference Scenarios

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario playing-100 -DurationSeconds 180
```

Expected result: the script writes the reference variant with 416 added actors,
296 wolves and 120 resource nodes, and says that a Unity client cannot join.
The generator provisions 100 accounts without a failure and prints
`rateLimitWaits` of 0 or more for registration and login, and the bots join as
40 fighters, 10 of them with bows, 20 gatherers, 30 walkers, and 10 traders.
After the steady interval the report shows `vendorTrips`, `gatherYields`, and
`kills` above zero, `loot_all` with no or almost no `inventory_full`, and the
validity rules read `pass`. The verdict is `passed`, or `failed` with the
failing quality rules and their numbers, which is a finding about the stack at
100 players to record, not a failure of the check. A run takes about six
minutes. `playing-250` and `playing-500` run the same way and, without
`-DurationSeconds`, for their 300-second steady interval; `playing-500` needs
an otherwise idle machine and takes about ten minutes. Its validity rules
must pass, or the run could not measure: the script then prints
`could not measure` and exits with code 2.

### Playing With 250, 500 And 1000 Bots

```powershell
./tools/Test-PlayingScale.ps1 -Plan
./tools/Test-PlayingScale.ps1
```

Expect three full-stack plans with the same World variant and 300 steady
seconds each. The second command saves three tables under `artifacts/load`.
Expect `Playing scale passed through 1000 bots` only when every tier passes.
Check the 1,000 row for 1,000 joined bots and the activity table for Heavy Strike, Mend, gathering,
sales and varied walks. See [Playing Scale](STACK_STRESS_TESTING.md#playing-scale)
for the rules and single-tier command.

### A Crowded Vendor

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario hotspot-100
```

Expected result: 100 traders are teleported into the town, walk up to Mira,
and trade there in visits of two to five trades: the gameplay table lists
`vendor_open`, `vendor_sale`, `vendor_purchase`, `vendor_close`, and
`item_move`, each with hundreds of requests and no unexpected rejection, and
the counters show `vendorSales`, `vendorPurchases`, and `traderItemMoves`
above zero. All 100 players stand in one interest radius; the remote update
rate may fall below 15 Hz there by design, and the verdict shows whether it
stays above the boundary. The validity rules read `pass`. A run takes about
four minutes.

### Players Who Come And Go

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario soak-10min -Bots 20 -DurationSeconds 180
```

Expected result: the generator prints `Churn: 10 percent of the bots leave and
come back every minute, 3 leaves in the first 105 s of the steady interval`.
During the steady interval bots stand still, leave, and come back, the worker
log shows their bodies leaving with `left_shard` for the ones that come back
after their body is gone, and the gameplay table lists `leave`, `rejoin_body`,
and `rejoin_saved` with no unexpected rejection, both rejoin kinds at least once.
The counters show `leaves` and `rejoinsBody` and `rejoinsSaved` above zero and
`rejoinChecksFailed` at 0. Every report interval prints a `Drift:` line, and the
worst drift of the steady interval reads 0 sessions without a bot that may hold
one and 0 playing bots without a session. After
the run the script prints `GameService stopped` and `SimulationWorker stopped`
with their seconds, never `did not stop on Ctrl+C`, also when it was started
from Git Bash, keeps `postgres.log` and `redis.log` in the run folder, prints
the service log classes, the deaths per bot and ten minutes of every role, the
memory of the worker, GameService, and the generator, and the ten tables that
grew the most, and the verdict is `passed` with `process_memory_growth` not
applicable. A run takes about four minutes.

### The Soak

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario soak-10min
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario soak-30min
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-Load.ps1 -Scenario soak-500-30min
```

Expected result: `soak-10min` takes about 15 minutes, `soak-30min` about 40,
and `soak-500-30min` about 45, on an otherwise idle machine; the last one still
fails `simulation_tick_p99_ms` in some runs, as
[The 30 Minute Soak](STACK_STRESS_TESTING.md#the-30-minute-soak) says. All
three churn their bots as above, `process_memory_growth`
is judged, and the verdict lists the growth of every process in its note. With
their retention windows of four minutes, `retained_table_growth` and
`retention_lag` are judged too, and the script prints a `Retention:` line with
the two operation tables at the retention sample and at the end and the worst
lag. The summary in the run folder carries the ten tables that grew the most,
Redis, the worst drift values, the retention numbers, the memory of every
process, the deaths per role, the churn counters, and the service log classes; [Soak](STACK_STRESS_TESTING.md#soak)
says how to read them. A `failed` verdict with numbers is a finding about the
stack to record, not a failure of the check; a `could not measure` result means
the generator fell behind. Both `soak-10min` rehearsals of 2026-11-14 failed
`process_memory_growth` on GameService alone, whose working set rose 23 to 28
MiB from the second to the last fifth, as
[Memory Limit](STACK_STRESS_TESTING.md#memory-limit) records; every other rule
passed, with 87 and 88 leaves and no failed rejoin check.

No manual Unity Editor steps are required for these checks.

## Backend API Smoke Test

These checks call the services directly from PowerShell: DirectoryService on port
5000, and GameService, the service of the Shard Group, on port 5020. Start PostgreSQL,
Redis, DirectoryService and GameService; the shard checks also start and stop the default
worker.

### Account And Character

```powershell
$suffix = [Guid]::NewGuid().ToString("N").Substring(0, 12)
$auth = Invoke-RestMethod http://localhost:5000/api/accounts/register `
  -Method Post `
  -ContentType "application/json" `
  -Body (@{
    email = "smoke-$suffix@example.test"
    username = "smoke_$suffix"
    password = "TestPass123!"
  } | ConvertTo-Json)
$headers = @{ Authorization = "Bearer $($auth.sessionToken)" }
$character = Invoke-RestMethod http://localhost:5000/api/characters `
  -Method Post `
  -Headers $headers `
  -ContentType "application/json" `
  -Body (@{ name = "Smoke $($suffix.Substring(0, 8))" } | ConvertTo-Json)
$auth.sessionId
$character.id
```

Expected result: the registration returns a session token and a `sessionId`,
and the character is created. Token-bearing responses carry `Cache-Control:
no-store` and `Pragma: no-cache`.

### A Login That Lasts While It Is Used

Continue with `$auth` and `$headers` of [Account And Character](#account-and-character):

1. Read the session as [Look Into The Database](#look-into-the-database)
   describes for DirectoryService, with `select created_at, expires_at, expires_at - created_at as
   lifetime from account_sessions where id = '<sessionId>';`.
2. Pull its end closer, as if the client had not been used for 13 days:
   `update account_sessions set expires_at = now() + interval '1 day' where id =
   '<sessionId>';`.
3. Wait 65 seconds, so the session cache has no entry for the token, call
   `Invoke-RestMethod http://localhost:5000/api/accounts/session -Headers
   $headers`, and read the session again.
4. Wait 65 seconds more, call it again, and read the session again.

Expected result: in step 1 the lifetime is `14 days` and `expires_at` equals
`$auth.expiresAt`. After step 3 `expires_at` lies 14 days from now again, and
after step 4 it is unchanged, because activity writes the end at most once an
hour.

### Item Reads

```powershell
$snapshot = Invoke-RestMethod "http://localhost:5020/api/characters/$($character.id)/item-state" -Headers $headers
$snapshot.permanentInventory.slots.Count
$snapshot.bank.slots.Count
$snapshot.currency
$snapshot.carriedWeight
$snapshot.carryCapacity
```

Expected result: `20`, `40`, `100`, `0`, and `2000`: the slot counts, the starting balance, and the base capacity of
`content/items/catalog.json`. The snapshot is empty but complete, and it holds
definition ids and item state only, no client icon, repeated definition data,
operation payload, or credential.

### Content Files

GameService serves the catalogs and text tables without a login, as
[Content Files](SERVICE_FEATURES.md#content-files) describes. In any shell with
`curl`:

```powershell
curl.exe -i http://localhost:5020/api/content
```

Expected result: `200` with `Cache-Control: no-cache`, an `ETag`, and a JSON
manifest with `formatVersion` `1` and one entry each for `item-catalog`,
`quest-catalog`, and `ability-catalog`, all with the id `core`, then one
`text-table` entry with the locale `en` per file in
`src/Shared/WorldData/Generated/Text/en`: `abilities`, `actors`, `items`,
`messages`, `quests`, and `ui`. Every entry has a `revision`, a `sizeBytes`,
and a `url` below `/api/content/`.

Then fetch one file and compare its revision with the manifest, in `pwsh`:

```powershell
$manifest = Invoke-RestMethod http://localhost:5020/api/content
$entry = $manifest.files | Where-Object { $_.kind -eq "text-table" -and $_.id -eq "ui" }
$file = Invoke-WebRequest -Uri "http://localhost:5020$($entry.url)"
$file.StatusCode
$file.Headers.'Cache-Control'
$file.Headers.ETag
($file.Content | ConvertFrom-Json).revision -eq $entry.revision
$file.RawContentLength -eq $entry.sizeBytes
(Invoke-WebRequest -SkipHttpErrorCheck -Uri "http://localhost:5020/api/content/item-catalog/core/$('0' * 64)").StatusCode
```

Expected result: `200`, `public, max-age=31536000, immutable`, the ETag
`"<revision>"`, `True`, `True`, and `404` for the unknown revision, whose body
has the code `content_not_found`. The file is byte for byte
`src/Shared/WorldData/Generated/Text/en/ui.text-table.json`. Sending
`If-None-Match` with the manifest's ETag to `/api/content` returns `304`. The
old route `/api/item-catalog` returns `404`. The Unity client fetches these
files at start, as the next check shows. The same call on port 5000 returns a
manifest with `formatVersion` `2` and no files, for
[clients that are too old](DEPLOYMENT.md#players-who-have-not-updated).

### The Client Resolves Its Content At Start

The client first checks its catalogs and text tables against the Shard Group at
start, as
[Content Resolution At Start](UNITY_CLIENT_ARCHITECTURE.md#content-resolution-at-start)
describes. With the stack from [Start The Stack](#start-the-stack) running:

1. In the Unity Editor, turn on `MMORPG > Tools > Ignore Bundled Content`; the
   menu item shows a check mark. Enter Play Mode from LoginMenu. Expected
   result: for a moment the entry screen shows only the title and
   `Checking for updated game content...`, then the login form. The Console
   logs one `Content ... from Downloaded.` line for each of the nine files:
   `item-catalog core`, `quest-catalog core`, `ability-catalog core`, and
   `text-table en/abilities`, `en/actors`, `en/items`, `en/messages`,
   `en/quests`, and `en/ui`.
2. Log in, join, press F2, and open the `Network` tab. Expected result: the
   `Content` section lists the nine files, each with the first 8 characters of
   its revision and `downloaded`, and `Fell back to bundled` says `No`. The
   files are in
   `%USERPROFILE%\AppData\LocalLow\Mmorpg\MMORPG\content`, one per folder,
   named by revision.
3. Leave Play Mode and enter it again. Expected result: the log and the F2
   `Content` section say `Cache` and `cache` for every file.
4. Leave Play Mode, stop DirectoryService, and enter Play Mode again. Expected
   result: after at most about 6 seconds the login form shows, the Console
   warns `The Shard list could not be read: ...` and `The client runs with its
   bundled content [content_unavailable]: No
   Shard is known that could serve the content.`, and a login attempt shows the
   unreachable DirectoryService text as before. Start DirectoryService again, log in,
   and join: F2 lists every file as `bundled`, and `Fell back to bundled` says
   `Yes: content_unavailable.` with the reason. With GameService stopped instead, which
   serves the files, the reason is `The content manifest could not be fetched: ...`.
5. Turn `Ignore Bundled Content` off again. Expected result: the next Play Mode
   lists every file as `bundled` with `Fell back to bundled` `No`, because the
   bundled files equal the served ones.

### Download An Asset Release

Use Windows x64, the matching Unity Editor and two PowerShell terminals
at the repository root. Start with no content overrides. Keep the Editor
outside Play Mode for the publication step.

1. Run `MMORPG > Tools > Addressables > Build Asset Release`. Expect the
   Console to print an index file named by its SHA-256. For new assets, first
   follow [Asset Releases](DEPLOYMENT.md#asset-releases). To test an audio
   change, put a test clip under `Assets/Content/Audio` in a publishing
   checkout and publish from there. A second checkout can run the client
   without the new source file.
2. In the first terminal serve only the release directory.

```powershell
python -m http.server 48921 --bind 127.0.0.1 --directory artifacts/asset-release
```

3. In the second terminal point the local stack at the printed index.
   Copy the release directory to the serving checkout when publishing elsewhere.

```powershell
$index = Get-ChildItem artifacts/asset-release -Filter *.json |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
./tools/LocalStack.ps1 Stop
$env:Content__AssetReleaseUrl = "http://127.0.0.1:48921/$($index.Name)"
./tools/LocalStack.ps1
```

4. Open LoginMenu, enter Play Mode, sign in, choose Local Shard 1 and
   select Enter World. Expect download progress on a cold cache, followed
   by the selected scene with working movement and collision. The first
   terminal shows an index, a catalog and missing bundles. The value of
   `Mmorpg.Client.Core.ClientAssets.ReleaseRevision` matches the index name
   without `.json`. Leave the shard and enter again. Expect no new bundle
   requests. Stop the file server before entering a new release to check a
   failed download. The player stays at selection. Restore it and try again.
5. Keep Play Mode running and roll back to the installed assets.

```powershell
./tools/LocalStack.ps1 Stop
Remove-Item Env:Content__AssetReleaseUrl
./tools/LocalStack.ps1
```

6. Expect CharacterSelect to stay open until the player refreshes the list
   and enters. The release revision is then empty. Stop Play Mode, run
   `./tools/LocalStack.ps1 Stop` and stop the first terminal with Ctrl+C.

### Update Abilities With The Client Open

Run the following from the repository root in PowerShell 7 with the default
local stack. Use a fresh scratch directory outside the Unity project. No
persistent Editor setup is required.

1. Enter Play Mode from LoginMenu. Sign in, enter Local Shard 1 and check
   Heavy Strike in Abilities. Note the name and cooldown. Leave Play Mode
   running throughout.
2. Build an isolated patch and restart the local stack with it. These
   environment variables apply only to this PowerShell process and its
   children. Start with no overrides for these paths.

```powershell
$patch = (New-Item -ItemType Directory -Path "artifacts/catalog-test-$([guid]::NewGuid())").FullName
Copy-Item content/abilities "$patch/abilities" -Recurse
New-Item -ItemType Directory "$patch/Generated/Items" | Out-Null
Copy-Item src/Shared/WorldData/Generated/Items/core.item-catalog.json "$patch/Generated/Items"
Copy-Item src/Shared/WorldData/Generated/Text "$patch/Generated/Text" -Recurse
$file = "$patch/abilities/definitions/ability.heavy_strike.json"
$ability = Get-Content -Raw $file | ConvertFrom-Json
$ability.cooldownSeconds += 1
$ability.displayName += " Test"
$ability | ConvertTo-Json -Depth 20 | Set-Content $file -Encoding utf8NoBOM
dotnet run --project tools/AbilityCatalogCompiler --configuration Release -- --content-root $patch --generated-root "$patch/Generated"
./tools/LocalStack.ps1 Stop
$env:Content__AbilityCatalogPath = "$patch/Generated/Abilities/core.ability-catalog.json"
$env:SimulationWorker__AbilityCatalogPath = $env:Content__AbilityCatalogPath
$env:Content__TextTablesPath = "$patch/Generated/Text/en"
./tools/LocalStack.ps1
```

3. After the worker returns, refresh the Shard list and select Enter World.
   Expect the new name and one extra second in Abilities. F2 > Network shows
   only the ability catalog and its text table changed. The other files keep
   their revisions. Entering again with unchanged content needs no download.
4. To check a partial deployment, stop the stack, remove just the worker
   override and start it again. Enter World must report that the Shard is
   updating its abilities. No player enters with different catalogs.
5. Restore the normal stack. Refresh the list and enter the World. Expect the
   original name and cooldown without leaving Play Mode. Stop Play Mode and
   remove the scratch directory created above after the stack is restored.

```powershell
./tools/LocalStack.ps1 Stop
Remove-Item Env:Content__AbilityCatalogPath, Env:SimulationWorker__AbilityCatalogPath, Env:Content__TextTablesPath -ErrorAction SilentlyContinue
./tools/LocalStack.ps1
```

### Item HTTP Contract

`-SkipHttpErrorCheck` needs PowerShell 7, so run this in `pwsh` with `$headers`
and `$character` from above:

```powershell
$itemStateResponse = Invoke-WebRequest -Uri "http://localhost:5020/api/characters/$($character.id)/item-state" -Headers $headers
$bankResponse = Invoke-WebRequest -Uri "http://localhost:5020/api/characters/$($character.id)/bank" -Headers $headers
$recoveryResponse = Invoke-WebRequest -Uri "http://localhost:5020/api/characters/$($character.id)/recovery" -Headers $headers
@($itemStateResponse, $bankResponse, $recoveryResponse).StatusCode
@($itemStateResponse, $bankResponse, $recoveryResponse) | ForEach-Object { $_.Headers.'Cache-Control' }
```

Expected result: the status codes are `200`, `200`, and `200`, and every
character response reports `no-store`.

### Quest Log HTTP Contract

With `$headers` and `$character` from above:

```powershell
$questLog = Invoke-WebRequest -Uri "http://localhost:5020/api/characters/$($character.id)/quests" -Headers $headers
$questLog.StatusCode
$questLog.Headers.'Cache-Control'
$questLog.Content | ConvertFrom-Json | Format-List
```

Expected result: `200` and `no-store`, and for a character without quests a
`questLogRevision` of `0`, empty `activeQuests` and `completedQuests`, and the
`questCatalogRevision` that GameService logged as `Mirrored quest catalog core
revision <revision>` at its first start with that catalog. The same request
with another account's session returns `404` with the code
`character_quests_not_found`.

### Shard Topology And Registration

1. With DirectoryService and GameService running and no worker, call
   `Invoke-RestMethod http://localhost:5000/api/shards`.
2. Start SimulationWorker and call it again.
3. Stop SimulationWorker with Ctrl+C and call it again.
4. Start SimulationWorker, end it without a graceful stop, for example by
   closing its terminal window, wait longer than the worker heartbeat timeout,
   30 seconds by default, and call it again.

Expected result: `local-shard-1` is offline before the first heartbeat, online
while fresh heartbeats arrive, offline after the graceful stop, and
offline after the heartbeat timeout following the ungraceful stop, each time with the
next report of the group, which comes every 5 seconds. The response
shows each shard's World, fleet, region, rule set, player count, capacity, and the address
of its group, but never a worker host, port, or runtime.

### A Short GameService Outage

1. Join with the Unity client, as
   [Join With The Unity Client](#join-with-the-unity-client) describes.
2. Stop GameService with Ctrl+C, and start it again at once with
   `dotnet run --project src/Server/GameService --no-build`, so it is away for
   about ten seconds.

Expected result: while GameService is away, the worker logs `Simulation worker
registry heartbeat failed` with `auth_service_unavailable`, and
no session is invalidated. Once GameService is ready, the next registry heartbeat
renews the one lease of every session, and the character stays in the World
without a disconnect.

### A Worker That Is Cut Off And Returns

A worker that GameService does not hear from for longer than the
[session lease](SERVICE_FEATURES.md#the-session-lease-of-a-worker) loses all its
sessions, also when it comes back. The outage tolerance normally stops the
worker first, so tests that move the clock hold the rules. With the
[test databases](LOCAL_DEVELOPMENT.md) running:

```powershell
dotnet test tests/Integration/Mmorpg.Integration.Tests --configuration Release --filter "FullyQualifiedName~WorkerSessionLeaseFlow"
```

Expected result: every test passes. They drive the worker's real client and
session store against the real routes: a login elsewhere that arrives although
the answer and its confirmation were lost, a worker that is cut off for longer than its
lease and returns to find its sessions ended, a join whose answer was lost and
that the second comparison releases, and a session that only the worker holds.

### Join Ticket

With the worker running and the shard online:

```powershell
$protocol = (Get-Content src/Shared/GameProtocol/Schema~/realtime-protocol.json -Raw | ConvertFrom-Json).protocol.version
$simulation = (Select-String -Path src/Shared/GameSimulation/Runtime/GameSimulationCompatibility.cs -Pattern 'Revision = "([^"]+)"').Matches[0].Groups[1].Value
$content = (Invoke-RestMethod http://localhost:5020/api/content).contentRevision
$world = (Invoke-RestMethod http://localhost:5000/api/shards |
  ForEach-Object { $_ } | Where-Object id -eq "local-shard-1").worldId
$collision = (Get-Content "src/Shared/WorldData/Generated/WorldCollision/$world/manifest.json" -Raw | ConvertFrom-Json).Revision
$request = @{
  characterId = $character.id
  protocolVersion = $protocol
  simulationRevision = $simulation
  contentRevision = $content
  worldId = $world
  collisionRevision = $collision
}
$join = Invoke-RestMethod http://localhost:5000/api/shards/local-shard-1/join `
  -Method Post `
  -Headers $headers `
  -ContentType "application/json" `
  -Body ($request | ConvertTo-Json)
$join.shard.id
$join.shard.worldId
$join.endpoint
$join.joinTicketId
[Convert]::FromBase64String($join.transportKey).Length
```

The request uses the checked-in code and collision manifest for the selected
World and the current content revision. GameService checks all of them as
[Versions Of A Join](#versions-of-a-join) shows. Expected result: `local-shard-1`,
`development-world-2`, an endpoint that
names `local-simulation-worker-1`, its current runtime, host `127.0.0.1`, and
UDP port `27015`, which the public shard list never shows, a ticket id, and a
transport key of `32` bytes. The ticket is short-lived and is consumed only by
the UDP handshake of a client, which proves the key without sending it; no HTTP
route of the worker takes it. In the database the pending ticket holds its key
until the consume or a newer ticket clears it:

```text
select id, octet_length(transport_key) as key_bytes, consumed_at from simulation_join_tickets order by created_at desc limit 3;
```

### Versions Of A Join

Use the variables from [Join Ticket](#join-ticket) on a matching local
stack. [Versioning](REALTIME_PROTOCOL.md#versioning) defines the one
reviewed older wire version. Read it from the compatibility code so that
the test does not assume every previous version works.

```powershell
function Test-ShardJoin($Fields) {
  $body = (@{ characterId = $character.id } + $Fields) | ConvertTo-Json
  try {
    $reply = Invoke-RestMethod http://localhost:5000/api/shards/local-shard-1/join `
      -Method Post -Headers $headers -ContentType "application/json" -Body $body
    $reply.endpoint.protocolVersion
  }
  catch {
    if ([int]$_.Exception.Response.StatusCode -ne 409) { throw }
    ($_.ErrorDetails.Message | ConvertFrom-Json).code
  }
}
$v = [int]$join.endpoint.protocolVersion
$sim = $join.endpoint.simulationRevision
$source = "src/Shared/GameProtocol/Runtime/RealtimeCompatibility.cs"
$previous = [int](Select-String -Path $source -Pattern 'Previous = (\d+);').Matches[0].Groups[1].Value
Test-ShardJoin @{}
Test-ShardJoin @{ protocolVersion = $previous - 1; simulationRevision = $sim; contentRevision = $content }
Test-ShardJoin @{ protocolVersion = $v + 1; simulationRevision = $sim; contentRevision = $content }
Test-ShardJoin @{ protocolVersion = $v; simulationRevision = "another-simulation"; contentRevision = $content }
Test-ShardJoin @{ protocolVersion = $v; simulationRevision = $sim; contentRevision = $content; worldId = $join.shard.worldId; collisionRevision = "another-collision" }
Test-ShardJoin @{ protocolVersion = $v; simulationRevision = $sim; contentRevision = $content }
Test-ShardJoin @{ protocolVersion = $v; simulationRevision = $sim; contentRevision = $content; worldId = "another-world"; collisionRevision = "another-collision" }
$data = @{ worldId = $world; collisionRevision = $collision; simulationRevision = $sim }
Test-ShardJoin ($data + @{ protocolVersion = $v })
Test-ShardJoin ($data + @{ protocolVersion = $v; contentRevision = "stale" })
Test-ShardJoin ($data + @{ protocolVersion = $previous; contentRevision = $content })
```

| Request, in order | Expected output |
| --- | --- |
| Missing versions | `incompatible_protocol` |
| Older than the supported pair | `incompatible_protocol` |
| Newer than the worker | `shard_not_updated` |
| Wrong simulation | `incompatible_simulation` |
| Wrong collision for this World | `incompatible_world_data` |
| Missing World and collision | `incompatible_world_data` |
| Collision for a different World | `shard_world_changed` |
| Missing content revision | `client_update_required` |
| Stale content revision | `content_refresh_required` |
| Supported older client with current content | The value of `$previous` |

All requests except the last return HTTP 409 and leave the outstanding ticket
intact. With monitoring enabled, expect the first seven to increment
`game_service_placement_join_refusals_total` by Shard and reason. Each
successful request replaces the pending ticket. The helper prints only the
selected version or error code.

To verify the wire translation separately, run

```powershell
dotnet test tests/Shared/Mmorpg.Shared.Tests --filter FullyQualifiedName~RealtimeCompatibilityTests --verbosity quiet
```

Expect the reviewed pair to translate only the messages that changed and
reject a switch of versions on the same connection.

For the player-facing check, use a build with an unsupported wire version
against the local stack. On CharacterSelect, choose the online Shard and
press `Enter World`. Expect the loading screen to close and the
[version message](GAME_FEATURES.md#version-messages) to appear without
entering the World. Repeat with a matching build and expect
the World to load. In an open Editor, test the same refusals during
reconnect without modifying the worker registry.

```powershell
./tools/Run-UnityEditorTests.ps1 -Mode EditMode -Filter WorldReconnectTests
```

Expect the fixture to pass. A version refusal ends the retry and returns
the player to CharacterSelect with the reason.

### Logout And Session Revocation

```powershell
Invoke-RestMethod http://localhost:5000/api/accounts/logout -Method Post -Headers $headers
Invoke-RestMethod http://localhost:5000/api/characters -Headers $headers
```

Expected result: the logout returns `204 No Content`, and the next call with
the same token fails with `401 Unauthorized`. A logout also consumes pending
join tickets and marks the simulation sessions of that account session, which
go on until the character's body leaves the world. An
authenticated session revokes one of its account's sessions, its own included,
with `DELETE /api/accounts/sessions/{sessionId}`, which also returns `204`.

### Behind A Proxy, The Limits, And The Orderly Stop

These steps check [Behind A Proxy](SERVICE_FEATURES.md#behind-a-proxy) and
[Rate Limits](SERVICE_FEATURES.md#rate-limits) on the local stack. Your
terminal plays a proxy on the same host.

1. Stop DirectoryService, and start it again with 127.0.0.1 as a trusted proxy, a
   login limit of two, an account read limit of three, and a drain of ten
   seconds:

   ```powershell
   $env:Http__TrustedProxies = "127.0.0.1"
   $env:RateLimiting__Authentication__PermitLimit = "2"
   $env:RateLimiting__AccountReads__PermitLimit = "3"
   $env:Http__ShutdownDrainSeconds = "10"
   dotnet run --project src/Server/DirectoryService
   ```

   Expected result: the log shows `Client addresses come from X-Forwarded-For
   of the trusted proxies 127.0.0.1.`

2. In another terminal, send three empty logins for one client and one for
   another, and show the status of each and the headers of the last:

   ```powershell
   function Send-Login([string]$Client) {
       try {
           Invoke-WebRequest http://localhost:5000/api/accounts/login -Method Post `
             -ContentType "application/json" -Body '{"login":"","password":""}' `
             -Headers @{ "X-Forwarded-For" = $Client } -UseBasicParsing
       }
       catch { $_.Exception.Response }
   }
   1..3 | ForEach-Object { [int](Send-Login "203.0.113.5").StatusCode }
   $other = Send-Login "203.0.113.6"
   [int]$other.StatusCode
   $other.Headers["X-Content-Type-Options"]
   ```

   Expected result: `400`, `400`, `429`, then `400` and `nosniff`. The client
   behind the proxy has its own window, and the third login of the first client
   got `429` with `rate_limit_exceeded` and a `Retry-After`.

3. Register an account as [Account And Character](#account-and-character)
   does, call `Invoke-WebRequest http://localhost:5000/api/accounts/session
   -Headers $headers -UseBasicParsing` four times in a row, then register a
   second account and call the route once with its token. Expected result:
   `204` three times, then `429` with a `Retry-After`, and `204` for the second
   account, because the read limit counts per account.

4. Press Ctrl+C in the DirectoryService terminal, and in the other terminal read
   readiness at once and then every second:

   ```powershell
   1..12 | ForEach-Object {
       try { (Invoke-WebRequest http://localhost:5000/health/ready -UseBasicParsing).StatusCode }
       catch { if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { "refused" } }
       Start-Sleep -Seconds 1
   }
   ```

   Expected result: `503` about ten times, with the body status `stopping`,
   while DirectoryService logs that it still serves for 10 s, then `refused` once it
   has stopped. In Development without the variable it stops at once.

5. Clear the variables and start both services outside Development with the
   local `.env`:

   ```powershell
   Remove-Item Env:Http__*, Env:RateLimiting__*
   $env:ASPNETCORE_ENVIRONMENT = "Production"
   dotnet run --project src/Server/DirectoryService --no-launch-profile
   dotnet run --project src/Server/GameService --no-launch-profile
   ```

   Expected result: neither starts. The error `DirectoryService configuration is
   invalid` lists `AllowedHosts`, the missing `ServiceAddresses` and `PublicAddress` of
   `ShardGroups:group-1`, and the Redis connection without a password. The error
   `GameService configuration is invalid` lists `AllowedHosts`, the missing
   `Directory:ServiceAddresses`, and the shared `SIMULATION_WORKER_SERVICE_SECRET` with
   the per-worker setting `ServiceAuthentication:SimulationWorkers:<workerId>`. Remove the
   variable with `Remove-Item Env:ASPNETCORE_ENVIRONMENT` and start the services again as
   usual.

### The Health Routes Carry No Limit

Stop DirectoryService, start it with a lower public limit, and read the health routes
more often than that limit:

```powershell
$env:RateLimiting__Public__PermitLimit = "2"
dotnet run --project src/Server/DirectoryService
```

In another terminal:

```powershell
1..3 | ForEach-Object {
    try { [int](Invoke-WebRequest http://localhost:5000/api/shards -UseBasicParsing).StatusCode }
    catch { [int]$_.Exception.Response.StatusCode }
}
1..30 | ForEach-Object { [int](Invoke-WebRequest http://localhost:5000/health/live -UseBasicParsing).StatusCode } |
    Sort-Object -Unique
```

Expected result: the shard list answers `200`, `200`, and `429` with a `Retry-After`, and every
one of the 30 liveness checks answers `200` although that address spent its public limit.
Readiness answers `200` or `503` with the state of its dependencies, never `429`. Clear the
variable with `Remove-Item Env:RateLimiting__Public__PermitLimit` and start DirectoryService
again as usual.

### A Proxy's Error Page Is An Outage

This checks [GameService Outage](SERVICE_FEATURES.md#gameservice-outage) against what a proxy
answers while GameService restarts behind it, not against a lost connection. Join with the Unity
client, as [Join With The Unity Client](#join-with-the-unity-client) describes. Stop GameService with
Ctrl+C and, in its place, listen on its port with a stand-in that answers every request like a
proxy's error page:

```powershell
$listener = [System.Net.HttpListener]::new()
$listener.Prefixes.Add("http://localhost:5020/")
$listener.Start()
while ($true) {
    $context = $listener.GetContext()
    $context.Response.StatusCode = 502
    $context.Response.ContentType = "text/html"
    $bytes = [Text.Encoding]::UTF8.GetBytes("<html><body>502 Bad Gateway</body></html>")
    $context.Response.OutputStream.Write($bytes, 0, $bytes.Length)
    $context.Response.Close()
}
```

Wait about 20 seconds, press Ctrl+C in the stand-in's terminal, and start GameService again.

Expected result: the worker logs `Simulation worker registry heartbeat failed ... auth_service_unavailable`
and `GameService does not answer the registry heartbeat (auth_service_unavailable)`, never
`invalid_auth_response`. The character stays in the World without a warning
or disconnect. Once GameService answers, the worker logs `GameService answers
the registry heartbeat again`, and that heartbeat renewed the session lease. In the monitoring
stack, `simulation_worker_game_service_call_failures_total` counts the failed calls under the route
group `registry` with the reason `no_problem`.

### Timing Settings That Cannot Work

1. Start GameService with a session lease shorter than the worker's outage tolerance and start the
   worker:

   ```powershell
   $env:Simulation__SessionLeaseLifetimeSeconds = "60"
   dotnet run --project src/Server/GameService
   dotnet run --project src/Server/SimulationWorker
   ```

   Expected result: the worker registers, logs one critical message `The timing settings of worker
   local-simulation-worker-1 and of GameService cannot work together` that names `session lease of 60 s
   (Simulation:SessionLeaseLifetimeSeconds)` and `SimulationWorker:GameServiceOutageToleranceSeconds`,
   goes offline, and exits. `GET /api/shards` shows the Shard offline. Clear the variable and start
   GameService again.

2. Start the worker with a shutdown timeout that cannot cover its stop:

   ```powershell
   $env:SimulationWorker__ShutdownTimeoutSeconds = "10"
   dotnet run --project src/Server/SimulationWorker
   ```

   Expected result: the worker does not start. Its error `SimulationWorker configuration is invalid`
   says that `SimulationWorker:ShutdownTimeoutSeconds` must be at least 6 times
   `SimulationWorker:GameServiceTimeoutSeconds` plus 3 seconds, 33 with the default call timeout.
   Remove the variable with `Remove-Item Env:SimulationWorker__ShutdownTimeoutSeconds`.

### Database Checks

Read the item foundation as
[Look Into The Database](#look-into-the-database) describes, with these
queries:

```text
select catalog_id, revision, is_current from item_catalog_revisions order by applied_at;
select count(*) as active_characters_missing_item_state from characters c left join character_item_states s on s.character_id = c.id where c.deleted_at is null and s.character_id is null;
select worker.id, worker.quest_catalog_revision = catalog.revision as runs_mirrored_quests from simulation_workers worker cross join quest_catalogs catalog where worker.is_online;
```

Expected result: catalog `core` has exactly one row with `is_current` true, and
`active_characters_missing_item_state` is `0`. After a change to the item
catalog, GameService logs one entry when it applies the new catalog revision at
startup. Every online worker shows `runs_mirrored_quests` as true.

### The Directory And The Shard Group Agree

DirectoryService and GameService each have a database, and
[The Directory Seam](GAME_SERVICE_MODULES.md#the-directory-seam) says what each keeps of
the other. Play for a few minutes with one character in the World. Then read the
database of DirectoryService, as [Look Into The Database](#look-into-the-database)
describes:

```text
select count(*), md5(string_agg(id::text || account_id::text || name, ',' order by id)) as characters from account_characters where deleted_at is null;
select id as play, character_id from account_plays where ended_at is null and started_at is not null order by id;
select count(*) as notes_that_no_group_confirmed from account_notes where noted_at < now() - interval '1 minute';
select count(*) as characters_without_a_home from account_characters where home_number = 0 and deleted_at is null;
select count(*) as moves_that_nobody_finished from character_moves where ended_at is null and started_at < now() - interval '1 minute';
select count(*) as characters_without_a_preview from account_characters c left join account_character_previews p on p.character_id = c.id where p.character_id is null and c.deleted_at is null;
select (select count(*) from closed_databases) + (select count(*) from character_holds) as what_an_opening_check_left;
```

And the database of GameService:

```text
select count(*), md5(string_agg(id::text || account_id::text || name, ',' order by id)) as characters from characters where deleted_at is null and moved_away_at is null;
select play_id as play, character_id from character_simulation_sessions where released_at is null order by play_id;
select (select count(*) from character_departures) + (select count(*) from characters where moved_away_at is not null) as characters_that_left_their_group;
select count(*) as items_that_an_opening_check_set_aside from set_aside_items;
```

Expected result: the first query gives the same count and the same sum on both sides, and
the second one the same rows, up to 10 seconds after somebody entered or left the World.
Every other count is `0`.

A character cannot leave its group while there is only one. The
[moves](GAME_SERVICE_MODULES.md#moves) between groups and [the opening
check](GAME_SERVICE_MODULES.md#the-opening-check) after one database went back in time
run in tests only, with a database for the directory and one for each of two groups:

```powershell
dotnet test tests/Server/Mmorpg.GameService.Placement.Tests --configuration Release --filter "FullyQualifiedName~CharacterMove|FullyQualifiedName~OpeningCheck"
```

It needs the test containers, as [Integration Tests](../tests/README.md#integration-tests-with-the-test-containers)
describes. Expected result: every test passes.

Then create a character and try its name again, in other letters such as
`ASTRID` for `Astrid`, on the same and on another account. Expected result:
CharacterSelect refuses the second one, because the name is taken.

### The Opening Check

[The opening check](GAME_SERVICE_MODULES.md#the-opening-check) keeps a restored database
closed until both agree. This closes the directory without a restore, with the managed
stack running and a character in the World. Logins that do not play end in it.

1. Close the directory, and read what is held:

   ```powershell
   dotnet run --project src/Server/DirectoryService -- close directory
   dotnet run --project src/Server/DirectoryService -- holds
   ```

   Expected result: `Closed until opening-check opens them: directory`, and nothing for the
   holds.
2. Log in with a second client. Expected result: `The game is being checked and opens again
   soon. Try again in a while.` with the code `directory_closed`. The character in the
   World plays on.
3. Look without changing anything, and then run the check:

   ```powershell
   dotnet run --project src/Server/DirectoryService -- opening-check --audit
   dotnet run --project src/Server/DirectoryService -- opening-check
   $LASTEXITCODE
   ```

   Expected result: the audit ends with `The audit found nothing.` or names the logins that
   the check would end, and changes nothing. The check ends with `The databases are open.`
   and `0`. When it says `The databases stay closed. Run the check again when the problems
   are solved.`, it has named the problem above.
4. Log in with the second client and join. Expected result: both work, and the first
   character never left the World.

### The Shard List And The Login Of A Group

A Shard Group reports its Shards to the directory and asks it whose login a request
is, as [The Shard List](GAME_SERVICE_MODULES.md#the-shard-list) and
[The Login Of A Request To A Group](GAME_SERVICE_MODULES.md#the-login-of-a-request-to-a-group)
describe. With the stack from [Start The Stack](#start-the-stack) running:

1. Read the list and the report behind it, the second one as
   [Look Into The Database](#look-into-the-database) describes for DirectoryService:

   ```powershell
   Invoke-RestMethod http://localhost:5000/api/shards | Format-Table id, isOnline, gameServiceAddress
   ```

   ```text
   select group_id, session_lease_seconds, now() - reported_at as age from shard_group_reports;
   ```

   Expected result: the Shards of the local stack are online and
   `gameServiceAddress` is `http://localhost:5020`. The report of `group-1` is less
   than about 6 seconds old.
2. Stop the worker of one Shard and read the list again until it changes. Expected
   result: that Shard is offline soon after its worker has lost its place, as in
   [Shard Topology And Registration](#shard-topology-and-registration). Start the
   worker again.
3. Log in, open the bank and the quests at character select, and join. Move an item
   in the World. Expected result: everything works as before.
4. Log in with the same account in a second client while the first one is at
   character select. Move an item in the first client. Expected result: it is
   logged out with the notice about the other login, and the item did not move.

The tests go through what happens while the directory is closed or does not answer:

```powershell
dotnet test tests/Server/Mmorpg.GameService.Placement.Tests --configuration Release --filter "FullyQualifiedName~GroupLogin|FullyQualifiedName~ShardReport"
dotnet test tests/Server/Mmorpg.GameService.Tests --configuration Release --filter "FullyQualifiedName~ClosedDirectory"
```

Expected result: every test passes.

### The Migrate Command And A Start Without Migrations

Stop GameService, keep PostgreSQL running, and plan, then apply,
what a start would do. DirectoryService has the same commands for its database:

```powershell
dotnet run --project src/Server/GameService -- migrate --plan
dotnet run --project src/Server/GameService -- migrate
$LASTEXITCODE
```

Expected result: on a database that GameService started on with the current
code, the plan prints `Pending migrations: none`, `Pending seed changes: none`,
and `The database is current; migrate would change nothing.`; on an older one
it lists the missing migrations and seed changes and changes nothing. `migrate`
prints what it applied, ends with `The database is current.`, and `$LASTEXITCODE`
is `0`. Neither starts the web host.

Check that a plan never runs as a migration, whatever the order of the
arguments. The last two refuse before they connect, so they also work with
PostgreSQL stopped:

```powershell
dotnet run --project src/Server/GameService -- migrate --Retention:BatchSize=500 --plan
dotnet run --project src/Server/GameService -- migrate --Plan
$LASTEXITCODE
dotnet run --project src/Server/GameService -- migrate --dry-run
$LASTEXITCODE
```

Expected result: the first prints the plan and changes nothing. The other two
print one line, such as `migrate did not run: '--Plan' is not the option --plan,
which is written exactly so, without a value.`, followed by the usage, and
`$LASTEXITCODE` is `1`.

Then start GameService the way every environment but Development does, and make
the database fall behind once, as [Look Into The Database](#look-into-the-database)
describes:

```powershell
$env:Database__RunMigrationsOnStartup = "false"
dotnet run --project src/Server/GameService
```

```text
update quest_catalogs set revision = repeat('a', 64) where catalog_id = 'core';
```

Expected result: the first start reports ready without migrating. After the
update, stop GameService and start it again with the variable set: it stops
with `GameService refuses to start: Database:RunMigrationsOnStartup is false,
and the database is not current.`, lists
`Quest catalog core: mirror revision <revision>; the database holds aaaa...`,
and names `Mmorpg.GameService migrate`. Run
`dotnet run --project src/Server/GameService -- migrate`, which prints
`Quest catalog core: mirrored revision <revision>; was aaaa...`, and the next
start with the variable reports ready. Remove the variable with
`Remove-Item Env:Database__RunMigrationsOnStartup` before you start GameService
for anything else.

Now play the part of a rollback to an older build: record a migration that this
build does not know, as [Look Into The Database](#look-into-the-database)
describes.

```text
insert into schema_migrations (id) values ('209912315959_from_a_newer_release');
```

```powershell
dotnet run --project src/Server/GameService -- migrate --plan
dotnet run --project src/Server/GameService -- migrate
$LASTEXITCODE
$env:Database__RunMigrationsOnStartup = "false"
dotnet run --project src/Server/GameService
```

Expected result: `migrate --plan` and `migrate` each print `migrate --plan
failed:` or `migrate failed:` with `The database is newer than this build`
and `209912315959_from_a_newer_release`, apply and seed nothing, and
`$LASTEXITCODE` is `1`. The start reports ready and logs one warning that
names the unknown migration. Change a catalog revision again with the update
above and the start refuses, says that the database is newer than this build,
and does not advise `migrate`. Clean up with
`delete from schema_migrations where id = '209912315959_from_a_newer_release';`
and `Remove-Item Env:Database__RunMigrationsOnStartup`.

A second start of GameService with unchanged content logs no
`Database seed change` line: it neither recomputes the carry state nor reads the
stored looks.

### The Economy Audit

Play for a few minutes with a client: buy and sell at Mira, gather, loot a
wolf, die, and loot your corpse, as the sections above describe. Then audit the
local database from a second terminal while GameService keeps running. The
running service holds its build output, so the command runs that build:

```powershell
dotnet run --project src/Server/GameService --no-build -- audit
$LASTEXITCODE
dotnet run --project src/Server/GameService --no-build -- audit --json
```

Expected result: the report lists every check of
[Audit Checks](GAME_SERVICE_MODULES.md#audit-checks) as `ok` with what it
examined, ends with `The economy is consistent.`, and `$LASTEXITCODE` is `0`;
the JSON form says `"outcome": "clean"` and `"exitCode": 0`. No line names a
player or a character by name. A violation, which the integration tests plant
on purpose, would be marked `VIOLATED` with examples by id and exit with `1`.

Then stop GameService and start it with the scheduled audit on and a short
interval:

```powershell
$env:Audit__Enabled = "true"
$env:Audit__IntervalSeconds = "60"
dotnet run --project src/Server/GameService
```

Expected result: right after the start and then every minute GameService logs
`Economy audit ran <n> of <n> checks in <ms> ms: 0 violations in 0 checks, 0
checks could not run.` With the monitoring stack running, as
[Run The Monitoring Stack](MONITORING.md#run-the-monitoring-stack) describes,
Prometheus shows `game_service_audit_violations` at `0` for every check and
`game_service_audit_runs_total{outcome="clean"}` growing, and neither
`EconomyAuditViolations` nor `EconomyAuditFailed` fires. Remove both variables,
or close the terminal, before you start GameService for anything else.

### Logs

Keep GameService and a worker running for a few minutes while a client plays.

Expected result: GameService periodically logs an item summary with
transaction, contention, lifecycle, corpse, Recovery, and Recovery expiry
counts, and the worker's status line separates real players from bots and live
from durable corpses. No password, session token, join ticket, service secret,
or command body appears in either terminal.

### Retention

Start GameService with short retention windows, so its history is trimmed while
you watch:

```powershell
$env:Retention__ItemHistory = "00:06:00"
$env:Retention__ItemResult = "00:03:00"
$env:Retention__SessionHistory = "00:03:00"
$env:Retention__IntervalSeconds = "15"
dotnet run --project src/Server/GameService
```

Join with a client, move and destroy a few items, and leave and join again a
few times over eight minutes. Then read the oldest rows, as
[Look Into The Database](#look-into-the-database) describes:

```text
select min(completed_at), now() - min(completed_at) as oldest from item_operations where completed_at is not null;
select result_payload is null as cleared, count(*), max(now() - completed_at) as oldest from item_operations where completed_at is not null group by 1;
select count(*) from item_operations where request_payload is not null and created_at > now() - interval '5 minutes';
select count(*) from character_simulation_sessions where coalesce(released_at, expires_at) < now() - interval '4 minutes';
```

Expected result: from three minutes after the first item move on, GameService
logs `Retention pass deleted <n> rows` with `item_operation_results` among the
tasks, and from six minutes on also with `item_operations`, about every 15
seconds. Operations older than about three and a half minutes are cleared, no
operation holds its request, the oldest completed operation stays younger than about
six and a half minutes, unless a death event of an open or recently closed
corpse holds it, and no ended simulation session older than four minutes is
left. The client keeps playing throughout. Remove the four variables, or
close the terminal, before you start GameService for anything else.

To see a stuck task, hold a lock on one of its tables while GameService runs
with the same variables. In `psql`, as [Look Into The Database](#look-into-the-database)
describes, leave this transaction open:

```text
begin;
lock table item_destructions in access exclusive mode;
```

Expected result: about every 15 seconds GameService logs `Retention task
item_destructions gave up a batch with 55P03` at warning level, never at error
level, and the other tasks keep deleting. With the monitoring stack running,
`game_service_retention_failures_total{task="item_destructions",reason="lock_timeout"}`
grows by one per pass, `game_service_retention_lag_seconds{task="item_destructions"}`
has no series while the task fails, and `RetentionTaskFailing` fires once the
failures have gone on for several minutes. After `rollback;` the next pass
deletes the due rows, the counter stops, the lag series returns with the time
that the rows waited, and the alert resolves.

## Production-Like Stack

Check the [production-like stack](DEPLOYMENT.md#the-production-like-stack)
with Docker Desktop running. It can run beside the local development stack.

1. Start it:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/Start-DeployStack.ps1
   ```

   Expected result: the script builds the service images, waits until every service is healthy, and
   prints `https://localhost:8443`, the UDP address `127.0.0.1:28015`, and the path of the root
   certificate `artifacts/deploy-stack/root-ca.crt`.

2. Look at the containers and at what faces the outside:

   ```powershell
   docker compose -p shooter-mmo-deploy -f deploy/docker-compose.production-like.yml --env-file deploy/stack.env ps --all
   ```

   Expect `postgres`, `redis`, `directory-service`, `directory-service-2`, `game-service`,
   `game-service-2`, `social-service`, `simulation-worker` and `proxy` to be healthy. The
   one-shot jobs, such as `migrate` and `directory-migrate`, should have exited successfully.
   Only the
   proxy's `8443` and the worker's `28015/udp` are published on `127.0.0.1`.

3. Call DirectoryService, and then GameService, through the proxy, trusting only the stack's
   own authority:

   ```powershell
   curl.exe --ssl-no-revoke --cacert artifacts/deploy-stack/root-ca.crt https://localhost:8443/health/ready
   curl.exe --ssl-no-revoke --cacert artifacts/deploy-stack/root-ca.crt https://localhost:8443/api/shards
   curl.exe --ssl-no-revoke --cacert artifacts/deploy-stack/root-ca.crt https://localhost:8443/groups/group-1/api/content
   ```

   Expected result: readiness is `ready` with PostgreSQL and Redis reachable, the Shard list
   names `local-shard-1` with `isOnline` true and `gameServiceAddress` `/groups/group-1`, and
   the content manifest there lists its files. The same call without `--cacert` fails with a
   certificate error, because nothing but the stack's authority vouches for the certificate.

4. Play through it with the smoke test, which stops the stack when it ends:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-DeployStack.ps1
   ```

   Expected result: every line is `[ok]`, the registrations, logins, characters, joins, half a
   minute of movement over UDP for three players, the leaves, and the logouts; the worker routes
   answer `401 invalid_service_credentials`, the Development routes answer `404`, and a forged
   `X-Forwarded-For` is limited as one client. Then the `audit` command of the GameService image
   reports `The economy is consistent.` with exit code 0, and `the databases agree` that
   `opening-check --audit` found nothing. Then lines such as `directory-service stop` and
   `game-service-2 kill` say how long each process of DirectoryService and GameService was away, and
   `no question unanswered` names the longest wait of a player meanwhile, well below a second. The
   stop part shows the hold player told `server_shutdown`, both services answering `503 stopping`
   through the proxy before they go, the worker's last checkpoint, no error in any log, and exit
   code 0 for every container. The script ends with `Result: every one of <n> checks passed`, and
   `docker ps` lists no container of the project `shooter-mmo-deploy`.

5. Give the stack a second [Shard Group](DEPLOYMENT.md#two-shard-groups) and let players move between
   the groups. Have at least 4 GB of memory free:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/Test-DeployStack.ps1 -ShardGroups 2
   ```

   Expected result: every line is `[ok]` as before, and the player path runs on
   `group-2-shard-1` too. `move to the second group` and `move back to the first group` say that the
   character has the same items, gold, level, bars and place, and their `time` lines are below two
   seconds. While `game-service-group-2` is away, `first group plays on` names the longest wait of a
   player there. `items of the character that had left` and `items of the character that went back`
   follow the restore, `items of ... after the emptying` the emptying, and both audits run once more
   at the end. The steps that the script took with Docker are in `group-steps.log` below
   `artifacts/deploy-smoke/<timestamp>`.

6. Stop what is left and remove the stack's data:

   ```powershell
   powershell -NoProfile -ExecutionPolicy Bypass -File tools/Stop-DeployStack.ps1 -RemoveVolumes
   ```

   Expected result: the containers, the network, and the volumes `shooter-mmo-deploy_postgres_data`,
   `shooter-mmo-deploy_proxy_data`, and `shooter-mmo-deploy_proxy_config` are gone, and
   `deploy/stack.env` stays for the next start, with its number of Shard Groups.
   `tools/New-DeploySecrets.ps1 -Force` makes a new one for one group.
