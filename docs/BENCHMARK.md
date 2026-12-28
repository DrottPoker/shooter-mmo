# MMO Benchmark

Use the benchmark to measure server and client workloads and compare saved
runs. The [v1 manifest](../tools/benchmarks/suites/v1/manifest.json) is a
draft. Its server, [client](#client-tasks) and [live tasks](#live-tasks) run
against a local stack. Replication and Unity also have dedicated runners.
Import their reports or earlier SocialService results. The
[integrated runner](#live-stack) measures two real players alongside the
simulated population. No score verifies the
[population goal](PROJECT_ARCHITECTURE.md#scale-target).

## Running A Suite

From the repository root in Windows PowerShell, use the
[development prerequisites](LOCAL_DEVELOPMENT.md#requirements). Planning,
import and comparison need the pinned .NET SDK. Live runs also need Docker
Desktop with Linux containers, the profile's CPU and memory and free
[load ports](MANUAL_TESTING.md#load-tooling). Client and live tasks also need
the [client build tools](LOCAL_DEVELOPMENT.md#build-the-client), a signed-in
desktop and a closed Unity Editor for this checkout. No manual Unity Editor
steps apply.

```powershell
./tools/Benchmark.ps1 -Plan
./tools/Benchmark.ps1 -Quick
./tools/Benchmark.ps1 -Scenario server.playing-1000
./tools/Benchmark.ps1 -Suite v1 -Full
./tools/Benchmark.ps1 -Dashboard
./tools/Benchmark.ps1 -Panel
```

The [panel](#panel) starts Quick, Standard and Full from buttons and shows how
long each takes.

With no arguments the command validates and lists the full plan with its
minutes of load. Every selection includes declared dependencies once, in
manifest order.

| Selection | Runs | Time on the development workstation |
| --- | --- | --- |
| `-Quick` | The smoke task once, to check an edit | 1.5 minutes, 2.5 with a build |
| `-Standard` | Every weighted task once, to evaluate an optimization | About 2.5 hours, calculated from one attempt of each task |
| `-Full` | Every weighted task with all repetitions | 7 to 8 hours, the sum of the three areas |
| `-Server`, `-Client`, `-Live` | The weighted tasks of one area with all repetitions | About 4 hours, 45 minutes and 3 hours. The first client or live run of a commit also builds the player, about 12 minutes. |
| `-Category <name>` | The weighted tasks of one category | By its tasks |
| `-Scenario <id>` | One task with all repetitions | By the task |
| `-Study <name>`, `-Endurance` | A [diagnostic study](#server-studies) | See `-PlanStudy` |
| `-EndToEnd <case>` | One [live case](#live-stack) | See `-PlanEndToEnd` |

Each seed and repetition gets a new attempt. Exit 0 means success, 1 means
a measured failure or critical error, and 2 means invalid, incomplete,
cancelled or unable to run. Build or shell failures can exit before the
engine starts.

### A Quiet Computer

Before each attempt the runner waits until other programs together use at most
one processor and 5 percent of the graphics card. That takes some ten seconds
on a quiet computer. After two hours of waiting the run ends with exit code 2,
and Resume continues it. Every attempt also records what other programs used
during its load. An attempt above the same limits, or without that record, is
`disturbed`: it stays in the run, does not count, and is measured again. So is
a setup that failed above the limits. After three disturbed attempts of one
sample the run ends in the same way. The load of other programs alone decides
this, never the result, and a critical error counts anyway. An open Unity
Editor counts as another program.

An idle desktop of the reference computer uses 0.3 processors. At 1.3 the load
generator fell behind twice as far among 1,000 players, and the tick p99 rose
from 50 to 100 ms. Close games, builds, video and other heavy programs, and
leave the computer alone during a run. Add `-NoWait` to measure at once, for
example to check that a changed task runs. Disturbed attempts then count, and
the run carries a warning and never an official total.

### Fast And Slow Processors

The reference computer has two kinds of processors. A server task gives the services the fast ones
and the bots, the synthetic Shards and the network proxy the others, with
[`-SplitProcessors`](STACK_STRESS_TESTING.md#run-a-scenario), and keeps the choice in
`processors.json` of each attempt. The databases run in Docker's virtual machine, which cannot be
given its own. The login burst keeps every processor for the services, because it measures how fast
the computer hashes passwords: on 2026-12-27 the 2,000 logins had a median of 44.5 seconds on the
eight fast ones, and failed, and 17.9 seconds on all 24. Client and live tasks leave the choice to
Windows, because their players need the fast processors as much as the services do. So never read a
change of a service's `cpuCores` in one of these tasks as a change of the code.

Before engine 1.5 Windows chose for the server tasks too, and a cost depended on where it put the
worker. On 2026-12-27 one commit with 1,000 players used 1.28 to 1.30 processors that way and 1.05 to
1.06 on the fast ones, and on 2026-12-22 three attempts of one commit used 1.07, 1.14 and 1.38.
Compare refuses those older runs.

### How A Run Works

Only one live benchmark may run per checkout. The runner builds in Release
before sampling. For each attempt it runs
[Test-Load](STACK_STRESS_TESTING.md#run-a-scenario) with an isolated Compose
project, waits for service readiness, warms up before admission and excludes
the admission ramp from the steady interval. The manifest seed applies to
both the generator and any network proxy. The
[database boundary](STACK_STRESS_TESTING.md#full-stack-database-safety)
still applies. Never point a workload at an existing game database.

Use Ctrl+C to cancel. Let the load tool stop its own processes and disposable
containers. If the engine itself is killed, the load tool notices, stops the
run and cleans up in the same way. Windows ends the players and the generator
of a live run with the engine. A task timeout starts cleanup and can take
longer than the measurement deadline. See `artifacts/load/benchmark-<attempt-id>/` for local
diagnostics. The runner archives available evidence before retrying Compose
cleanup. If that cleanup fails, the command reports the error and the saved
run still records any crash or completed judgment. Keep service logs private.

## Server Tasks

| Task | Load | What it asks |
| --- | --- | --- |
| `server.smoke` | 10 bots that move items | Does the stack work at all |
| `server.playing-500`, `-1000`, `-1500`, `-2000` | The reference mix spread over the World for 300 seconds | How far one worker is from its limit as its Shard fills to the connection ceiling |
| `server.battle-500` | 500 fighters and 200 wolves on one field of 40 m | Whether everyone still moves smoothly when everyone sees everyone |
| `server.login-burst-2000` | A full Shard logs in at the same moment | How long players wait after a restart |
| `server.shards-5x2000`, `-10x2000` | The calls of 5 and 10 full Shards, 10,000 and 20,000 players, for 180 seconds | How many Shards one GameService and its database can serve, with DirectoryService beside it |

The first three rows score the tick p99, the input acknowledgement and the
update rate of nearby players. The login burst scores the median and the
longest wait instead. Never shorten it with a weaker password hash.

The last row runs no worker and no World. Synthetic Shards send
[what full workers and their players would send](STACK_STRESS_TESTING.md#game-service-mode),
on schedule also when answers are late, and the task scores how long
GameService takes to answer. A failed call or a session that loses its lease
fails the task. The load, PostgreSQL and the services share the computer, so the
result compares builds and is not a capacity promise for a server host.

## Client Tasks

Standard, Full and `-Client` include the client tasks of the suite. Quick has
none. The first run of a source state builds the
[local benchmark player](LOCAL_DEVELOPMENT.md#measure-the-client-with-a-crowd)
once. Later runs use it again until the source or the built files change.

Each attempt starts a fresh stack without SocialService, the bots and one
release player that renders 1920x1080 in a window at High quality without
VSync or a frame limit. It ignores saved graphics options. The player
registers its own account in the disposable database, enters the World like
any player and starts to record once it shows every bot and Mob of the task.
Leave its window open and do not use the computer meanwhile.

| Task | Player sees | Scored frames |
| --- | --- | --- |
| `client.crowd-250` to `-1500` | 250, 500, 1,000 or 1,500 dressed bots in the stress arena | 60 seconds standing |
| `client.crowd-mobs-1000` | 1,000 bots and 200 walking Mobs | 60 seconds standing |
| `client.route-1000` | 1,000 bots and four wolves around the town | The live steps of the [client route](#client-route): inventory, walking, turning and combat |

Three metrics score. Frame p95 may be at most 16.67 ms and frame p99 at most
25 ms. At most one frame per minute may take over 50 ms, and a recording
below a minute counts as a minute. A missing bot, Mob, combat effect or
replay fails the task. World load, the time until the crowd shows, memory,
CPU and GPU times and the single steps of the route are `detail` values
without a limit or points. The standing part, the second entry into the
World, the last meters to the wolf and the replays of the route do not score
either.

A client that loses its connection, never shows the whole crowd or cannot
finish the route fails the task without points. A client that crashes or
hangs is critical. When the bots or the player do not reach the World, bots
lose their connection before the client fails, or someone closes its window,
the attempt counts as a failed setup and Resume measures it again.

A run is invalid with another resolution, a frame limit, a graphics card
that the host did not report or a player from another source. On a host with
two graphics cards, give the player the same one in Windows every time. The
generator and the services share the host with the player, so the result
describes this host. The limits hold for the reference computer of the
[suite](#suite-contract).
A comparison refuses another graphics card, driver, bot build or
measurement script. A changed player is what it compares. The player's log
and the raw result stay in `artifacts/load/benchmark-<attempt-id>/`.

## Live Tasks

Standard, Full and `-Live` include the end-to-end tasks of the suite. Each
attempt runs a [live case](#live-stack) on this computer: the whole disposable
stack with SocialService, the bots through the network proxy, and two release
players among them. The players use the same build as the client tasks, 1920x1080
in a window and at most 120 frames per second, so two of them leave the graphics
card and the processor room for the rest. Leave both windows open.

| Task | Players | Load |
| --- | --- | --- |
| `live.playing-250`, `-500` | 250 or 500 | 120 seconds of normal play |
| `live.playing-1000`, `-1250` | 1,000 or 1,250 | 300 seconds of normal play |
| `live.churn-1000` | 900 to 1,000 | 300 seconds while 10 percent of the bots cycle each minute |
| `live.poor-network-1000` | 1,000 | 300 seconds on the poor network profile |

Both players repeat a turn, a change of sword and a heal from the first
encounter until the load ends. A player uses an ability that the server
refused again, as a person would, and the whole wait counts. Three metrics
score:

* `world_response_p95_percent` is the time from the input until the frame that
  shows the server's answer, for turns and heals.
* `item_response_p95_percent` is the same for the change of sword, which
  GameService must save first.
* `remote_starved_percent` is how much of the time other characters stood still
  for lack of snapshots, for the worse of both players.

The first two are the 95th percentile over both players in percent of the
response budget of the network profile. The budget is the hard limit of a live
case. A scored task passes at half of it.
A task also needs every check of [Reading Integrated Evidence](#reading-integrated-evidence)
and at least 10 turns, 5 changes of sword and one heal per minute from the two
players together. Reasons name the worse player as `player`. The `detail`
values hold both.

A player that cannot finish fails the task without points. A crash of a player
or a service is critical. A generator or proxy that falls behind makes the
attempt invalid, and so does a player that fails while nothing shows that the
proxy kept up. When the generator or the proxy ends early, evidence is missing
or the clocks are too imprecise, the attempt is not measured. The run then stops
and Resume measures it again. Each attempt is judged once, right after it, and
the archived `integrated.json` is its evidence. The traces of both players stay
in `artifacts/load/benchmark-<attempt-id>/`.

## Server Studies

Use `-PlanStudy` to see the duration, order and population without launching
services. Replace it with `-Study` to run a group. Diagnostic tasks in the
versioned manifest have zero weight and cannot enter Quick, Standard or Full. A study
can also reuse weighted tasks. It never yields an official score.

```powershell
./tools/Benchmark.ps1 -PlanStudy scaling
./tools/Benchmark.ps1 -PlanStudy extremes
./tools/Benchmark.ps1 -PlanStudy endurance
./tools/Benchmark.ps1 -PlanStudy reserved
./tools/Benchmark.ps1 -Scenario server.focus-8
./tools/Measure-Replication.ps1 -Scaling
./tools/Benchmark.ps1 -Analyze artifacts/load/<run>,artifacts/replication-scaling/<run>
```

* **Scaling** holds the role mix, World variant, seed and 300 steady seconds
  constant at 100, 250, 500, 750, 1,000, 1,500 and 2,000 players. Admission and
  poll thread counts come from the individual scenarios. Check the observed
  role counts, completed bots and activity alongside cost per active player.
  Use the [paired replication
  layouts](STACK_STRESS_TESTING.md#replication-benchmark) to distinguish
  population from density.
* **Extremes** covers synchronized [melee](STACK_STRESS_TESTING.md#playing-scale),
  town trading, mixed item transfers and contested loot, worker-only shard
  chat, login and logout bursts, and the 60-second GameService outage.
  Recovery requires the availability notices and a successful durable
  operation after readiness returns.
* **Endurance** runs the 250-player churn workload for 1,800 and 7,200 steady
  seconds. Use `-Scenario server.soak-30min` or `-Scenario server.soak-2h`
  for one duration. Review memory slopes, storage rates, session drift,
  inventory invariants and reconnect checks with the
  [soak evidence](STACK_STRESS_TESTING.md#soak). Short tests cannot establish
  a leak or predict a sustained growth rate.
* **Reserved** holds back 750 players, with and without live clients, and a
  login burst with another seed.
  Run it only after an optimization is finished, to check that the gain
  is not limited to the tuned workloads. Never tune against it.

Open `report.html` beside a run summary. Each row has an independent scale.
Filter by `activity`, `phase`, `queue`, `db` or `MiB`. CPU time and traffic
per player use player-seconds in whole steady worker intervals. The active
population includes regular accounts and synthetic clients. The latter
also appear separately as `syntheticBots`. Unauthenticated peers do not
count. Phase costs are total milliseconds per second. Database counts include admission and
drain. Tick p99 bounds remain the quality input. The optional finer number
is the worst complete interval's nearest-rank p99. Missing samples stay blank.

`-Analyze` reads saved load directories or isolated result files and writes
`report.html` and `measurements.json` in `artifacts/benchmarks/analysis/<id>/`.
This is a diagnostic view of raw results, including failed and invalid runs.
It does not establish comparability, change scores or add history entries.
The load status uses the generator boundary and any available recovery data.
Use a suite run for the additional activity and environment checks.

## Client Route

Use the [local crowd runner](LOCAL_DEVELOPMENT.md#measure-the-client-with-a-crowd)
to verify the visual sequence in Editor Play Mode and measure a separate
local IL2CPP release. Follow the [manual check](MANUAL_TESTING.md#client-benchmark-route).
These runs are diagnostic. The weighted [client tasks](#client-tasks) run the
same route on a disposable stack.

Pass the resulting `crowd-player-*.json` file to
`./tools/Benchmark.ps1 -Analyze <file>` for a chart of each window, including
the live encounter and both replays. Use `-Import` on that file to keep
the numbers in history. Route and standing results have different profiles.
Functional checks carry a diagnostic warning. Compare only matching build
kinds, quality, resolution, hardware, route version, population and load
conditions. See [what is replayed](UNITY_CLIENT_ARCHITECTURE.md#client-benchmark-replay).

## Live Stack

The [live cases](../tools/benchmarks/suites/v1/end-to-end.json) belong to
the selected suite. Copy the suite directory for a new version, change both
version fields and keep the original definitions available. Preview without
starting services using `./tools/Benchmark.ps1 -PlanEndToEnd`. The
[short manual check](MANUAL_TESTING.md#live-stack-benchmark) builds a local
IL2CPP player and exercises the whole route on one Windows workstation.

Use `-EndToEnd smoke|interruption|five|thirty|churn` and
`-Network none|good|normal|poor|terrible`.
The default is normal. The smoke case uses eight bots and a 45-second steady
window. The interruption case runs eight bots for 90 seconds to cross the
first scheduled outage on the terrible profile. The five, thirty and churn cases
use 998 bots for 300, 1800 and 300 seconds. The smaller `playing` cases belong
to the [live tasks](#live-tasks).
The Unity fighter and walking observer occupy slots in the
[target mix](BENCHMARK_PLAN.md#target-1000). Both join before bot admission
and leave after drain. Each complete steady worker interval must show the
planned population. During churn, 10 percent of bots cycle each minute and
the allowed population is 900 to 1000. Require bot joins, completions, exact
role counts, kills, movement, gathering and sales, and zero remaining players
and peers. Churn also requires both types of rejoin with no state mismatch.

### Three Hosts

Use three separate Windows machines with matching clean checkouts and
synchronized clocks on a trusted private test network. Build the benchmark
player once on the client host. Keep ports private. Arrange loopback forwards
to the server for TCP 5500, TCP 5520 and UDP 27035 (27025 for `none`) on both remote
hosts, plus TCP 56432 and 56379 on the generator. Preserve distinct UDP
flows. Share only the disposable server run folder with those hosts, with
read/write access and no offline caching. Service logs are private.
The hosts signal each other through files in that folder. Windows caches
missing files and file sizes of a share for up to ten seconds, which can
delay a start signal. Turn the caches off on both remote hosts from an
elevated prompt, and restore the previous values afterwards:

```powershell
Get-SmbClientConfiguration | Select-Object FileNotFoundCacheLifetime, FileInfoCacheLifetime, DirectoryCacheLifetime
Set-SmbClientConfiguration -FileNotFoundCacheLifetime 0 -FileInfoCacheLifetime 0 -DirectoryCacheLifetime 0
```

The server also needs free TCP 5510 for the isolated SocialService. Its
separate PostgreSQL database and login live in the disposable container.

Run the first command on the server. As soon as it prints the run folder,
use that folder on the two remote machines, replacing the example path.

```powershell
./tools/Benchmark.ps1 -EndToEnd five -Distributed
./tools/Benchmark.ps1 -Participant client -RunDirectory '\\server\load\benchmark-<id>'
./tools/Benchmark.ps1 -Participant generator -RunDirectory '\\server\load\benchmark-<id>'
```

Each participant starts its own local executable from its checkout.
The server allows five minutes for initial contact. An unchanged heartbeat
for 15 seconds cancels the run. Each surviving host stops its own processes.
The server tears down the named Compose project. After a server power loss,
check that project on the recovered host before starting another run.

The server records working set samples of GameService in `game-memory.json` and of
DirectoryService in `directory-memory.json`.
The final judge combines them with worker intervals and the generator's
own heap measurements for the [memory rule](STACK_STRESS_TESTING.md#memory-and-gc-trend).
The remote generator never searches for server processes on its own host.

### Reading Integrated Evidence

The printed `artifacts/load/benchmark-<id>` directory contains the raw
evidence. The separate `artifacts/benchmarks/integrated/<id>` directory
contains `integrated.json` and `report.html`. Read the first failure and
its source, then the checks for each area. The chart includes clock
uncertainty, prediction where observed, worker processing, time from
delivery to display and the longest gap over one second. A single case has no
score. It tells how many requirements it met in each area, which can be most
of them in a run that plays badly. Missing evidence, failed integrity checks
or a single missed requirement still block capacity. Only the
[live tasks](#live-tasks) of a suite have a score.

* **Server** uses the [load verdict](STACK_STRESS_TESTING.md#quality-boundary)
  with its profile adjustments and the population and activity checks above.
* **Client** uses both release players' live windows. A window starts with
  the steady load and ends when the generator reports its end, before the bots
  leave. The fighter fights one encounter in it. Then both players repeat turns,
  sword changes and heals. They ignore saved graphics options and use High
  quality without VSync and at most 120 frames per second. Render scale,
  antialiasing, shadows and texture limit are part of
  the identity that the nine runs must share. Check p95 and p99
  frame time, at most one frame over 50 ms per started minute, remote
  starvation, snapshot delivery and the [per-profile movement bounds](../tools/load/network-client-bounds.json).
* **End-to-end** correlates operation IDs, movement sequences and cumulative
  acknowledgements, entity IDs and the same damage amount and remaining
  health on both screens. After packet loss, match the first movement batch
  received by the worker to its send and a covering acknowledgement. Time
  still starts at the player's original input. Hit events carry no ability ID. The fighter waits
  for the first hit to appear before starting auto-attack. Ambiguous hits
  fail correlation. The login measurement begins at login after
  account setup. Leave and rejoin include a two-second break and a new scene
  load. A player must retain its authoritative inventory and survive with
  at least the previous health, allowing regeneration. A silence over a
  second ends on the next owner snapshot. The terrible profile also needs
  observed outage drops and recovery on both players in windows of 90 seconds
  or longer. Only gaps inside the live window count, because a World load also
  pauses snapshots. Count gaps from 90 percent of the scheduled outage
  through its duration plus the response budget. A missing action always fails correlation.

The participants exchange five clock probes with the server and keep the
shortest round trip. A participant refuses to start when even that one is
less precise than the suite's clock limit. Each request and
reply also bounds the offset between worker and client clocks. Intersect
the intervals and reject inconsistent or overly uncertain measurements.
Input-to-frame times use the shared client clock. Worker times use only
the server clock. The evidence cannot support a cross-host precision finer
than half the offset interval. Treat the response limits as draft budgets.

Run each of `five`, `thirty` and `churn` three times with `-Distributed`
and the normal profile. Supply the nine distinct raw directories as an
array to `./tools/Benchmark.ps1 -Target1000 $directories`. The command
re-reads the evidence, checks the build, machine identities, graphics
settings and configuration and writes `target.json` and a comparison
chart. To inspect one raw directory again, run
`./tools/Benchmark.ps1 -Analyze <directory>`. Both commands check the
receipt recorded after cleanup before re-reading the files.
Only three complete passing sets qualify. Dense challenge tests
stay separate. Keep these directories private and unchanged.

## Saved Runs

Use the run ID printed at startup in place of `<id>`. Repeat the original
`-Suite` for a resume. Keep the checkout unchanged while measuring.

```powershell
./tools/Benchmark.ps1 -Resume <id>
./tools/Benchmark.ps1 -Rescore <id>
./tools/Benchmark.ps1 -History
./tools/Benchmark.ps1 -RebuildIndex
```

Resume verifies the game commit, working tree fingerprint, Release binaries,
host, runtime, engine and resolved suite. The load process inherits Windows
host paths and Docker settings. Service overrides come from the load plan.
The runner fingerprints the services' local `.env` and Release settings
files without saving their contents, together with the load generator and the
network proxy, because changed bots play a different load. A change of these
prevents resume and comparison, and a change detected during a sample
invalidates it. The game content has a fingerprint of its own. Changed content
prevents resume, but [not comparison](#comparing-runs).

Resume retries unmeasured interruptions, setup errors and
[disturbed attempts](#a-quiet-computer). If cancellation arrives during
cleanup, the runner checks for a finished judgment, a crash or a critical
invariant violation before retrying. Measured failures, critical errors and
invalid trials stay in the record. An invalid sample ends its own task and the
others still run. A critical error or failed setup ends the run. Attempts that
do not count stay as warnings with the path to their logs, which block nothing.
Use a fresh run to measure again. Rescore reads local evidence with the
matching engine and does not start the stack.

A pause of the whole computer counts against the server, for example as a tick
resynchronization or one slow operation. Compare `pollLateness.maximumMs` in
the sample's `generator-report.json` with `tickLag.maximumMs` in its
`worker-performance.jsonl`. When both jumped at the same time, the host
paused. Keep the result and measure again on a quiet host. When only the
generator was late, look at `collectionPause` beside it: how long garbage
collections stopped the generator in each second.

Under `artifacts/benchmarks/runs/<id>/`, `manifest.json` holds the resolved
tasks and input fingerprints, `execution.json` records the environment and
attempts, and `summary.json` records the verdict, measurements and reasons.
Attempt folders hold the generator report, judged load summary, worker
intervals and background load. Archive the run directory to preserve that
evidence. `-Import <run-directory>` judges an archived run again with the
matching engine and copies it here, with the same ID and score. A run that
is already saved here keeps its own evidence. Another run with the same ID
is refused. The SQLite file `artifacts/benchmarks/history.sqlite` is a local
index. RebuildIndex replaces its rows transactionally from saved summaries.

### Dashboard

```powershell
./tools/Benchmark.ps1 -Dashboard
./tools/Benchmark.ps1 -Dashboard -Run <id>
```

The command starts nothing. It reads the saved runs and writes
`index.html`, `dashboard.md` and `dashboard.json` to
`artifacts/benchmarks/dashboard/`. The page works offline. The same saved
runs always give identical files. The Markdown file covers one run, by
default the newest suite run. The other two hold every run.

Filter by suite, kind, area, scenario, commit and hardware, then select a
run. The top row keeps score, Target-1000, critical errors, passed tasks and
missing evidence apart. Below it are the opportunities, a scaling curve when
the run varies only the population, the score history of the same selection
and host, the tasks, and comparisons with the previous build and the
baseline. Links lead to the tick phases and generator reports of each
attempt. Unreadable and unfinished runs are listed at the end. Target-1000
counts only for the clean commit that was evaluated.

Live reports that lack a date, commit and host get them when you import their raw
directory with `-Import artifacts/load/benchmark-<id>`. The command keeps
the saved report when the raw files no longer support all its checks.

### Panel

```powershell
./tools/Benchmark.ps1 -Panel
```

The command opens the dashboard at `http://127.0.0.1:5590/` with a button for
Quick, Standard and Full. `-NoBrowser` only prints the address. A second start
opens the panel that already runs. The page shows the finished attempts, the
time left and a button that stops the run, and it loads the new results when
the run ends. A run from the panel measures the same as the command: it builds
the checkout as it is and uses an engine process of its own.

The estimate covers the whole run. For each task it takes the median of its
five newest measured attempts on this processor, with setup and cleanup. A task
without one gets its load time plus the usual setup of its area. Added to that
are the builds, the wait before each attempt and, when the commit has no saved
client, about 12 minutes for its build. Waiting for other programs and
attempts that are measured again come on top.

Keep the window open. Ctrl+C or a closed window stops the run, which then
removes its services by itself. Only programs on this computer reach the panel,
and only its own page can start or stop a run. It works from a copy in
`artifacts/benchmarks/panel/`, so an open panel never blocks a build. Start it
again after a change to the panel or to the suite.

### Comparing Runs

```powershell
./tools/Benchmark.ps1 -Compare <before-id>,<after-id>
./tools/Benchmark.ps1 -SetBaseline <id>
./tools/Benchmark.ps1 -Compare Baseline
```

A baseline applies to one kind, selection and environment. `Baseline`
compares it with the newest matching run after it. The report shows medians with
their range and sample count, the outcome of each task and new records.

A change counts as improved or regressed only with three samples on each side
whose ranges lie apart by more than half of the wider range. Noise
alone passes that rule in about 2 of 100 comparisons. Any other difference is
within variation or unconfirmed. Repeated runs of the same source count as
samples, so three `-Quick` runs before and after an edit are enough. Choose
the number of runs beforehand. Adding runs until a change is confirmed finds
changes that are not there. A run also has dozens of detailed measurements,
so expect one or two false changes among them. Judge the tasks first. A task
that lacks valid samples has no score and is left out, while the finished
tasks of the same run still count. High background load confirms nothing, and
neither does a live run or import with partial evidence. Records count only
runs without those warnings.

Compare refuses different run kinds, selections, hosts, engines, load tools
and service settings. Game content, such as items, Mobs, quests and the World,
is part of the game that a run measures, so it can differ. The comparison then
starts with a note, because the change can come from the content as well as from
the code. To tell them apart, measure the old content with the new code. When
only the suite differs, it shows the measurements of unchanged tasks and no
scores. Imported reports compare the
network conditions, generator settings, graphics API, hardware and display
settings that they recorded. Tick p99 values are histogram bucket upper
bounds.

### Opportunities

The dashboard ranks where a run lost points, correctness first, then missing
evidence, then optimizations by points. Points are parts of the suite's 100.
Each lost point belongs to one finding, so the gains add up to the whole loss
and each gain is an upper bound. The half that a failed task holds back are its
pass points. When it misses several requirements, they form a finding of their
own, because meeting one of them does not recover any. Lost or wrong work
outranks slow work. The next threshold is the next point on the metric's curve.
Measured lines repeat saved numbers. Hypotheses name a likely cause to profile
and are not evidence. A single live case has no weights, so its findings carry
no points.

### Importing Earlier Results

```powershell
./tools/Benchmark.ps1 -Import tools/load/baselines/playing-500.json,tools/load/baselines/replication.json
```

Supply one or more local JSON paths. A load directory supplies `summary.json`
and, when present, the matching `generator-report.json`. Replication and
SocialService directories supply `result.json`. For a client crowd run, pass
the individual player result, with its adjacent `build.json` if available.
Imports store recognized measurements and metadata only. Keep the original
files for the rest. Identical imports reuse the same ID. Earlier reports
lack a resolved suite and always carry a partial evidence warning.

Standalone reports without a graphics API carry a warning. A missing
commit, unknown machine state, different unrecorded settings or noisy host
limits what historical differences can prove. Treat raw differences as leads
for repeat measurements.

## Suite Contract

Use `-Schema` for the manifest JSON schema and `-ResultSchema` for the
summary schema. Put each suite in its own directory named for its version.
Use `-Suite <version> -Plan` to validate references and weights. The runner
resolves load scenarios including inherited settings, validates them through
the load planner and fingerprints the workload, network and quality rules.
A new draft can change independently. Keep shared inputs fixed when comparing
runs. CI resolves every suite in the repository.

`./tools/Benchmark.ps1 -Freeze` lists what still blocks a release. When
nothing does, it writes `lock.json` beside the manifest with fingerprints of
the resolved tasks, scenarios, networks, limits, live cases, engine version,
activity floors and scoring. From then on the runner refuses the suite when
any of them changes. Restore the input or put the change in a new suite
version. Raise the engine version with every change of what the client or live
players do or of how a task is started, because the lock covers only how they are
judged. Commit the lock with the manifest and never edit it. A released suite
cannot load without one.
Archived runs keep their resolved suite, so `-Rescore` still gives the original
score. See the [release steps](BENCHMARK_PLAN.md#moving-from-v1-to-v2).

A frozen suite fixes the test and never the game. Every run builds the game from
the current source:

| Change | Effect on a frozen suite |
| --- | --- |
| Game code, art, UI or game content | The suite runs as before and scores the new game. |
| The bots, the network proxy, service settings, the .NET runtime or the graphics driver | The suite runs, but compare refuses older runs. Measure again and set a new [baseline](#comparing-runs). |
| Something the bots or live players use, such as the login, Development World 2, the sword or the heal | Tasks can fail until the bots or players follow the game. Players that must do something else need a new suite version. |
| Tasks, scenarios, limits or scoring | The runner and CI refuse the suite. Use a new suite version. |

Tasks refer to earlier dependencies, a load scenario and the activity counters
it must exercise. Every requested bot must join and complete. Mixed-role play
also requires both abilities, movement, gathering and sales. Each activity has
a [minimum rate](../tools/Benchmark/ActivityFloor.cs) per player and minute,
well below every healthy run, so a population that mostly stands idle fails.
The Mobs of the World limit the fights, so the rates of fighters count at most
250 of them. A burst must finish all accounts on time, and one that leaves an
account out has no points, because turning players away must never score better
than serving them slowly. The same holds for synthetic Shards that a player
never joined. Warmup, steady duration and timeout are in seconds.
Each metric names its area. Weights total 100 within each category, area and
metric group. The effective shares across the six difficulties must match the
manifest.

The hardware of a suite names its reference computer by processor and graphics
card. Another computer can run the suite, but its results carry a warning and
never an official total. Moving to another reference computer needs a new suite
version. A released score requires all three areas, a complete Full run and that
computer [without other heavy programs](#a-quiet-computer).
Keep invalid measurements and missing samples visible. A critical failure
takes precedence over other verdicts. Check the
[manual procedure](MANUAL_TESTING.md#benchmark-core) after changes.

| Verdict | Meaning |
| --- | --- |
| Passed | The game meets all applicable task requirements. |
| Failed | A valid test exposes a missed requirement, including work the game fails to complete. |
| Critical | A crash, a GameService that never returns from a planned outage, a lost or duplicated item, incorrect authoritative result or persistent divergence blocks acceptance. |
| Invalid | The measuring tools or environment cannot establish a trustworthy result. |
| Incomplete | A required task or repetition is missing. |

Use the existing [validity rules](STACK_STRESS_TESTING.md#validity). A tool
that cannot deliver the workload invalidates the measurement. A game that
cannot handle a delivered workload fails. Never drop failed tasks or
redistribute their weights. Only a complete, valid Full run of a released
suite earns an official total. Show critical errors and target failures
independently of any diagnostic score.

## Scoring

The suite must leave room to improve for a long time. Meeting every limit is
the halfway mark, and full points describe an ambition, not the game of today.

Map each performance metric to 0-100 with a fixed, direction-aware piecewise
linear curve with capped endpoints. Every curve gives exactly 50 points at the
metric's limit. Set its 100 points from what a player or the design could at
best use, never from a measured build:

| Metric | 50 points, the limit | 100 points, the ambition |
| --- | --- | --- |
| Tick p99 | 33.34 ms, the whole tick | 2 ms, so the tick has room for many new systems |
| Input acknowledgement p99 | 150 ms | 40 ms |
| Remote updates p5 | 10 Hz | 30 Hz, one for every server tick |
| Median and longest wait in a login burst | 30 and 60 seconds | 2 and 5 seconds |
| GameService's answer to an item move, p95 and p99 | 150 and 300 ms, so the network and the worker keep the rest of the response budget | 16.67 and 33.34 ms, half a server tick and a whole one |
| GameService's answer to a worker's registry heartbeat, p95 | 250 ms | 10 ms |
| Frame p95 and p99 | 16.67 and 25 ms | 6.94 and 8.33 ms, 144 and 120 frames per second |
| Frames over 50 ms per minute | 1 | 0 |
| World and item response p95 | Half the response budget, 300 ms on the normal network | 15 percent of it, close to what the network itself takes |
| Time that others stand still | 5 percent | 0 percent |

1. The performance score of a task is the weighted sum of its metrics. A
   passed task keeps all of it, so it scores 50 to 100. A failed task keeps
   half, so it scores at most 50 and progress still shows.
2. Weight tasks within each category. Set fixed category weights within
   each area. Check the resulting difficulty shares against the manifest.
   Repetitions and extra samples never add weight.
3. For a released suite, combine 35% Server, 25% Client and 40% End-to-End.
   Round only for display.

For example, a failed task improving from 40 to 60 performance points
improves from 20 to 30. The same 60 points in a passed task count in full.
The performance score uses each metric's median across repetitions and
seeds. Every sample must meet its limits for the task to pass.
