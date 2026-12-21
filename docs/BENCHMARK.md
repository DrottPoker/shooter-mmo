# MMO Benchmark

Use the benchmark to measure server and client workloads and compare saved
runs. The [v1 manifest](../tools/benchmarks/suites/v1/manifest.json) is a
draft. Its server tasks run against a local stack. Replication and Unity
also have dedicated runners. Import their reports or earlier SocialService
results. The [implementation plan](BENCHMARK_PLAN.md) tracks end-to-end
work. A diagnostic server score leaves the
[population goal](PROJECT_ARCHITECTURE.md#scale-target) unverified.

## Running A Suite

From the repository root in Windows PowerShell, use the
[development prerequisites](LOCAL_DEVELOPMENT.md#requirements). Planning,
import and comparison need the pinned .NET SDK. Live runs also need Docker
Desktop with Linux containers, the profile's CPU and memory and free
[load ports](MANUAL_TESTING.md#load-tooling). No Unity Editor steps apply.

```powershell
./tools/Benchmark.ps1 -Plan
./tools/Benchmark.ps1 -Quick
./tools/Benchmark.ps1 -Scenario server.playing-1000
./tools/Benchmark.ps1 -Suite v1 -Full
```

With no arguments the command validates and lists the full plan. Quick
selects the smoke workload. Scenario accepts a task ID. Both include declared
dependencies once, in manifest order. Full runs the weighted tasks in this suite.
Each seed and repetition gets a new attempt. Exit 0 means success, 1 means
a measured failure or critical error, and 2 means invalid, incomplete,
cancelled or unable to run. Build or shell failures can exit before the
engine starts.

Only one live benchmark may run per checkout. The runner builds in Release
before sampling. For each attempt it runs
[Test-Load](STACK_STRESS_TESTING.md#run-a-scenario) with an isolated Compose
project, waits for service readiness, warms up before admission and excludes
the admission ramp from the steady interval. The manifest seed applies to
both the generator and any network proxy. The
[database boundary](STACK_STRESS_TESTING.md#full-stack-database-safety)
still applies. Never point a workload at an existing game database.

Use Ctrl+C to cancel. Let the load tool stop its own processes and disposable
containers. A task timeout starts cleanup and can take longer than the
measurement deadline. See `artifacts/load/benchmark-<attempt-id>/` for local
diagnostics. The runner archives available evidence before retrying Compose
cleanup. If that cleanup fails, the command reports the error and the saved
run still records any crash or completed judgment. Keep service logs private.

## Server Studies

Use `-PlanStudy` to see the duration, order and population without launching
services. Replace it with `-Study` to run a group. Diagnostic tasks in the
versioned manifest have zero weight and cannot enter Quick or Full. A study
can also reuse weighted tasks. It never yields an official score.

```powershell
./tools/Benchmark.ps1 -PlanStudy scaling
./tools/Benchmark.ps1 -PlanStudy extremes
./tools/Benchmark.ps1 -PlanStudy endurance
./tools/Benchmark.ps1 -Scenario server.focus-8
./tools/Measure-Replication.ps1 -Scaling
./tools/Benchmark.ps1 -Analyze artifacts/load/<run>,artifacts/replication-scaling/<run>
```

* **Scaling** holds the role mix, World variant, seed and 300 steady seconds
  constant at 100, 250, 500, 750 and 1,000 players. Admission and poll thread
  counts come from the individual scenarios. Check the observed role counts,
  completed bots and activity alongside cost per active player. Use the
  [paired replication layouts](STACK_STRESS_TESTING.md#replication-benchmark)
  to distinguish population from density.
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
The client run is independent of the weighted server tasks.

Pass the resulting `crowd-player-*.json` file to
`./tools/Benchmark.ps1 -Analyze <file>` for a chart of each window, including
the live encounter and both replays. Use `-Import` on that file to keep
the numbers in history. Route and standing results have different profiles.
Functional checks carry a diagnostic warning. Compare only matching build
kinds, quality, resolution, hardware, route version, population and load
conditions. See [what is replayed](UNITY_CLIENT_ARCHITECTURE.md#client-benchmark-replay).

## Saved Runs

Use the run ID printed at startup in place of `<id>`. Repeat the original
`-Suite` for a resume. Keep the checkout unchanged while measuring.

```powershell
./tools/Benchmark.ps1 -Resume <id>
./tools/Benchmark.ps1 -Rescore <id>
./tools/Benchmark.ps1 -History
./tools/Benchmark.ps1 -RebuildIndex
./tools/Benchmark.ps1 -Compare <before-id>,<after-id>
```

Resume verifies the game commit, working tree fingerprint, Release binaries,
host, runtime, engine and resolved suite. The load process inherits Windows
host paths and Docker settings. Service overrides come from the load plan.
The runner fingerprints the services' local `.env` and Release settings
files without saving their contents. Changes prevent resume and comparison,
and a change detected during a sample invalidates it.

Resume retries unmeasured interruptions or setup errors. If cancellation
arrives during cleanup, the runner checks for a finished judgment, a crash
or a critical invariant violation before retrying. Measured failures,
critical errors and invalid trials stay in the record. Use a fresh run to
measure again. Rescore reads local evidence
with the matching engine and does not start the stack.

Under `artifacts/benchmarks/runs/<id>/`, `manifest.json` holds the resolved
tasks and input fingerprints, `execution.json` records the environment and
attempts, and `summary.json` records the verdict, measurements and reasons.
Attempt folders hold the generator report, judged load summary, worker
intervals and background load. Archive the run directory to preserve that
evidence. The SQLite file `artifacts/benchmarks/history.sqlite` is a local
index. RebuildIndex replaces its rows transactionally from saved summaries.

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

Compare prints before, after and signed differences for common measurements.
It refuses unlike kinds, selections and profile fingerprints. These include
recorded network conditions and generator settings for load tests, and the
recorded graphics API, hardware and display settings for a crowd. Standalone
reports without a graphics API carry a warning. A missing
commit, unknown machine state, different unrecorded settings or noisy host
limits what historical differences can prove. Tick p99 values are histogram
bucket upper bounds. Treat raw differences as leads for repeat measurements.

## Suite Contract

Use `-Schema` for the manifest JSON schema and `-ResultSchema` for the
summary schema. Put each suite in its own directory named for its version.
Use `-Suite <version> -Plan` to validate references and weights. The runner
resolves load scenarios including inherited settings, validates them through
the load planner and fingerprints the workload, network and quality rules.
A new draft can change independently. Keep shared inputs fixed when comparing
runs. A frozen suite also needs the [release checks](BENCHMARK_PLAN.md#moving-from-v1-to-v2).

Tasks refer to earlier dependencies, a load scenario and the activity
counters it must exercise. Every requested bot must join and complete.
Mixed-role play also requires both abilities, movement, gathering and sales. A burst
must finish all accounts on time. Warmup, steady duration and timeout are in
seconds. Weights total 100 within each category, area and metric group.
The effective shares across the six difficulties must match the manifest.

The draft limits execution to local server load. A released score requires
all three areas, a complete Full run and a clean reference environment.
Keep invalid measurements and missing samples visible. A critical failure
takes precedence over other verdicts. Check the
[manual procedure](MANUAL_TESTING.md#benchmark-core) after changes.

| Verdict | Meaning |
| --- | --- |
| Passed | The game meets all applicable task requirements. |
| Failed | A valid test exposes a missed requirement, including work the game fails to complete. |
| Critical | A crash, lost or duplicated item, incorrect authoritative result or persistent divergence blocks acceptance. |
| Invalid | The measuring tools or environment cannot establish a trustworthy result. |
| Incomplete | A required task or repetition is missing. |

Use the existing [validity rules](STACK_STRESS_TESTING.md#validity). A tool
that cannot deliver the workload invalidates the measurement. A game that
cannot handle a delivered workload fails. Never drop failed tasks or
redistribute their weights. Only a complete, valid Full run of a released
suite earns an official total. Show critical errors and target failures
independently of any diagnostic score.

## Scoring

For each task, score a pass as 100 and a failure as 0. Separately map each
performance metric to 0-100 using fixed, direction-aware piecewise linear
curves with capped endpoints. For example, a lower tick time earns more
points even before it meets the budget. Specify the metric weights per task.

1. Combine 60% pass score and 40% performance score per task.
2. Weight tasks within each category. Set fixed category weights within
   each area. Check the resulting difficulty shares against the manifest.
   Repetitions and extra samples never add weight.
3. For a released suite, combine 35% Server, 25% Client and 40% End-to-End.
   Round only for display.

For example, a failed task improving from 45 to 60 performance points
improves from 18 to 24 combined points. Its pass score stays at zero.
The performance score uses each metric's median across repetitions and
seeds. Every sample must meet its limits for the task to pass.
