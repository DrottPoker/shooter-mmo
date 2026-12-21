# MMO Benchmark Plan

The goal is to measure how well the game handles different tasks, identify
the next bottleneck and check whether an optimization helps players. Report
the score out of 100, the population verdict and any critical errors separately.

**Aim for 1,000 active players on one Shard, spread over a World.**
Population and local density are independent. A crowd of 1,000 in one place
is a separate challenge. The [Scale Target](PROJECT_ARCHITECTURE.md#scale-target)
owns the current product contract. A new target requires measurements before
it counts as supported capacity.

## How To Use This Plan

Start with the first unchecked package in the four sections below. Each
checkbox covers the work and its acceptance check. Check it in the change
that verifies both. Keep unfinished items visible when splitting a package.
Move settled contracts, commands and manual checks to their
[owning documents](README.md#where-things-belong) and link them here.
Keep results in run artifacts and history in Git.

The tools, commands and thresholds proposed here are design inputs. Use
[Stack Stress Testing](STACK_STRESS_TESTING.md) for existing measurements.
Calibrate the proposed counts, weights, budgets and durations before freezing
v1. Do not tune the score to give a particular build a desired grade.

## 1. Benchmark Core

- [ ] **01. Define the suite and its boundaries.** Formalize the population
  goal in the Scale Target and review dependent workloads against the
  [Realtime Performance Contract](PROJECT_ARCHITECTURE.md#realtime-performance-contract).
  Define a versioned JSON manifest, schemas and hardware profiles. Give each
  task a stable ID, category, difficulty, weight, workload, dependencies,
  seed set, warmup, duration, repetitions, required activity, measurements,
  limits and scoring curves. Reject duplicate IDs, missing dependencies,
  invalid units and inconsistent weights. Load two different suites with
  the same engine and prove that editing one cannot alter the other.
- [ ] **02. Automate execution.** Use a PowerShell entry point and a .NET
  runner under `tools/Benchmark/`. Validate the environment, build once,
  provision isolated data, start services and clients, wait for readiness,
  warm up, run, collect evidence and clean up only resources owned by the
  run. Follow
  [database safety](STACK_STRESS_TESTING.md#full-stack-database-safety).
  Test cancellation, timeout, failure during setup and a successful rerun.
  Resume only if the build, inputs and environment still match.
- [ ] **03. Validate and score.** Implement the [scoring rules](#scoring)
  independently of execution. Test every curve boundary, missing samples,
  a slow generator, a late network proxy, inactive bots, crashes and partial
  runs. Preserve critical failures even if later measurements are missing.
  Recomputing a result from identical inputs must give identical scores.
- [ ] **04. Import and compare evidence.** Adapt the existing
  [load reports](STACK_STRESS_TESTING.md#baselines), playing tiers at 250,
  500 and 1,000, replication, login and logout bursts, SocialService and
  [client crowd runs](LOCAL_DEVELOPMENT.md#measure-the-client-with-a-crowd).
  Keep raw JSON and JSONL, a resolved manifest and a summary per run. Rebuild
  a local SQLite index from those files and reproduce a comparison between
  two commits. Mark older reports with missing inputs as partial evidence.

### Results And Measurement Quality

Record game commit and tree state, build IDs, engine, suite and result schema
versions, content and configuration fingerprints, machine roles, hardware,
OS, runtimes, resolution, quality settings and network profile. Exclude
credentials and personal data. Keep detailed measurements by interval,
repetition and task. Preserve the thresholds and reasons behind each verdict.

Use fixed workloads and a separate set of reserved variants to check that
optimizations generalize. Record background load and actual work completed.
Repeat measurements, report the median and spread, and keep every failure.
Compare like builds on matching hardware and workloads. Flag incompatible
comparisons and distinguish normal variation from a regression.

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

### Scoring

For each task, score a pass as 100 and a failure as 0. Separately map each
performance metric to 0-100 using fixed, direction-aware piecewise linear
curves with capped endpoints. For example, a lower tick time earns more
points even before it meets the budget. Specify the metric weights per task.

1. Combine 60% pass score and 40% performance score per task.
2. Weight tasks within each category. Set fixed category weights within
   each area. Check that the resulting difficulty shares match the plan
   below. Repetitions and extra samples never add weight.
3. Combine 35% Server, 25% Client and 40% End-to-End. Round only for display.

For example, a failed task improving from 45 to 60 performance points
improves from 18 to 24 combined points. Its pass score stays at zero.
Include this case in the scoring tests.

| Difficulty | Typical workload | Proposed share |
| --- | --- | ---: |
| L1 Basic | 100 players | 5% |
| L2 Standard | 250 players | 10% |
| L3 High | 500 players | 15% |
| L4 Target | 1,000 active players | 35% |
| L5 Extreme | Dense or synchronized activity at 1,000 | 20% |
| L6 Challenge | Harder combinations or separately validated higher loads | 15% |

Vary density, Mobs, simultaneous actions, network conditions, database work
and duration independently. Keep scenarios above connection limits confined
to a separately validated benchmark configuration. Never raise production
limits to run a test.

## 2. Server And Client

- [ ] **05. Measure server scaling.** Extend the existing
  [playing workload](STACK_STRESS_TESTING.md#playing-scale) and isolated
  replication checks. Compare 100, 250, 500, 750 and 1,000 players with
  matching activity. Plot cost per active player, CPU, memory, bandwidth,
  queue depth, database work and tick phases. Separate population from
  density. Verify actual activity and quantify instrumentation overhead.
  Preserve histogram bounds and add finer timing where the current buckets
  conceal improvements. Never treat a bucket ceiling as an exact duration.
- [ ] **06. Exercise extremes and endurance.** Cover movement, small fights,
  focus on one Mob, synchronized abilities, crowded towns, equipment,
  inventory, loot contention, chat, bursts, churn and recovery after a
  GameService outage. Run 30-minute and two-hour workloads. Verify memory
  trends, storage growth, state consistency and recovery after load ends.
  Keep unsupported mechanics experimental until real actions can be tested.
- [ ] **07. Automate the Unity client.** Extend the standalone IL2CPP
  [crowd benchmark](UNITY_CLIENT_ARCHITECTURE.md#crowd-performance) beyond
  Standing. Script camera paths, exploration, town entry, crowd arrival,
  departure and return, fast turns, combat, Mobs, effects, gear changes,
  inventory and World reloads. Check population and visible behavior in
  Play Mode against the local stack. Measure a release build with the test
  driver excluded from player distributions.
- [ ] **08. Isolate client costs.** Replay versioned server inputs through
  the same presentation paths as live play. Compare equivalent live and
  replay sequences. Reject missing actors or effects. Collect
  [client measurements](UNITY_CLIENT_ARCHITECTURE.md#client-measurements),
  CPU and GPU time, frame p95/p99, 1% and 0.1% lows, stalls, load and
  spawn times, GC, RAM and VRAM where available. Repeat entry and departure
  cycles to check memory recovery. Verify replay repeatability.

### Proposed Coverage

Each cell gives a category, its task count and its share of that area.
The draft has 120 scored tasks. One run can supply several observations.

| Server (45) | Client (35) | End-to-End (40) |
| --- | --- | --- |
| Simulation 6 / 15% | Rendering 5 / 15% | Responsiveness 6 / 20% |
| Replication 6 / 15% | Animation 4 / 10% | Combat 6 / 15% |
| Combat 6 / 15% | Frame pacing 5 / 20% | Network resilience 6 / 15% |
| AI and pathfinding 5 / 10% | Crowds 5 / 15% | Large battles 5 / 15% |
| Movement 4 / 5% | Memory and GC 4 / 10% | Consistency 5 / 15% |
| Persistence 5 / 10% | World loading 4 / 10% | Login and transitions 4 / 5% |
| Social 3 / 5% | UI 3 / 5% | Recovery 4 / 10% |
| Scalability 4 / 10% | Effects 3 / 10% | Long sessions 4 / 5% |
| Efficiency 3 / 5% | Stability 2 / 5% | |
| Stability 3 / 10% | | |

Use the [quality boundary](STACK_STRESS_TESTING.md#quality-boundary) for
applicable server checks. Define separate remote update expectations for
dense crowds without weakening owner feedback. Calibrate a client target
of 60 FPS on fixed reference hardware, frame p95 at most 16.67 ms, p99 at
most 25 ms and no recurring stalls over 50 ms. Define the measurement window
and stall frequency before scoring. Separate loading from steady play.

## 3. End-To-End

- [ ] **09. Coordinate the full stack.** Support one workstation for local
  diagnostics and separate client, server and load-generator hosts for
  reference runs. Coordinate Unity, GameService, SimulationWorker,
  SocialService, PostgreSQL, Redis and the network proxy. Prove that two
  real clients plus 998 bots count as exactly 1,000 players. Verify cleanup
  after losing a host.
- [ ] **10. Trace player actions.** Correlate input, local prediction,
  server receipt, authoritative result, delivery and the frame that shows
  the result. Test movement, abilities, damage, loot, inventory and login
  until playable. Check what a second client sees during a shared encounter.
  Measure clock uncertainty across hosts and reject timing claims finer
  than the clocks allow. Verify correlation under loss and reordering.
- [ ] **11. Exercise degraded networks and recovery.** Select combinations
  of local, good, normal, poor and terrible connections for the actions
  above, reconnects, crowds and long sessions. Use the existing
  [profile adjustments](STACK_STRESS_TESTING.md#what-a-profile-changes-in-the-verdict).
  Measure corrections, jumps, remote stalls and time to recover. Verify
  authoritative health, inventories and persistence after interruptions.
  Demonstrate that an expected outage and a lost action are distinguishable.
- [ ] **12. Verify Target-1000.** Run the package below. Produce the first
  complete provisional report for all three areas. Demonstrate that a high
  score cannot override a failed capacity check. The benchmark can be
  complete while the game still falls short of its goal.

### Target-1000

Use the reference mix of 400 fighters, 200 gatherers, 300 walkers and 100
traders. Count real clients in the mix. Verify joins, active population,
actions by role and clean departures. Define the expected population during
churn separately from steady play.

Require three passing reference runs of the same build and configuration.
Each covers five and 30 minutes of normal activity, a distinct churn run,
live client play and a normal network profile. Apply all relevant server,
client, responsiveness and integrity checks. Report the first failing
requirement, its measured value and its evidence. Keep dense challenge
tests separate from the population verdict.

## 4. Dashboard And Optimization

- [ ] **13. Build the local dashboard.** Show score, target, critical
  errors, passed tasks and missing evidence together. Navigate by area,
  scenario, scaling curve, commit, hardware and suite. Export HTML,
  Markdown and JSON. Reimport a run and reproduce the same report offline.
- [ ] **14. Compare runs.** Show raw values, scores, variation, new passes,
  regressions and records. Verify with a known slowdown, a noisy repeat
  and incompatible builds. Prevent comparisons across unlike suites,
  hardware profiles or run modes from appearing as score improvements.
- [ ] **15. Rank opportunities.** Show the largest recoverable weighted
  point losses, affected tasks, next thresholds and links to profiles.
  Distinguish measured costs from hypotheses. Test that overlapping
  findings never double count a task and that a potential gain is an
  upper bound. Surface correctness issues before optimization suggestions.
- [ ] **16. Calibrate and freeze v1.** Measure repeatability and elapsed
  time on reference hardware. Validate a held-back workload, check every
  mandatory measurement, lock the suite and capture its first official
  baseline. Rehearse a v2 change and reproduce the original v1 score from
  archived inputs. Publish verified usage and manual checks in the guides.

### Proposed Commands And Schedule

The planned entry point is `./tools/Benchmark.ps1`. The time estimates
below need measurement. Focused runs give diagnostic results only.

| Selection | Time goal | Use |
| --- | --- | --- |
| `-Quick` | 5-10 minutes | Check an edit |
| `-Standard` | 30-60 minutes | Evaluate an optimization |
| `-Full` | 4-8 hours | Score a complete reference suite |
| `-Endurance` | 8-24 hours | Investigate long-term drift |

Support `-Server`, `-Client`, `-EndToEnd`, `-Target 1000`, `-Category Replication`,
`-Scenario server.simulation.playing-1000`, `-Compare Baseline`, `-Suite v1`
and `-Dashboard`. In CI, verify the engine, definitions and deterministic
checks. Run Full regularly on controlled hosts and with Target-1000 before
release. Include Endurance after major architecture changes.

## Moving From V1 To V2

Version the engine, suite, result schema and game build independently.
Keep proposed definitions under `tools/benchmarks/suites/<version>/` and
run data under `artifacts/benchmarks/`. Changing weights or combining existing
workloads should require only suite data. New presentation probes or actions
can require a new benchmark client. Review any production protocol change
under [Server-First Updates](PROJECT_ARCHITECTURE.md#server-first-updates).

1. **Draft.** Put new mechanics and experiments outside the scored suite.
   Consider v2 when scores consistently exceed 90, pass rates exceed 95%,
   categories saturate, important systems change or real bottlenecks go
   undetected. These are review signals, not automatic changes.
2. **Calibrate.** Copy the released suite into a new draft. Add, replace,
   rewrite or remove tasks. Revisit categories, population, difficulty,
   hardware, weights, budgets and scoring. Give changed tasks new identities
   or revisions. Keep several unchanged reference tasks.
3. **Release and freeze.** Pin the complete resolved definitions, shared
   inputs, seeds, replay data, profiles, scoring implementation and compatible
   tools by version and fingerprint. Detect drift before running. Never
   silently rescore published results with new logic.
4. **Compare and retain.** Run v1 and v2 on the same game commit and hosts.
   Start a separate score history for v2. Compare only unchanged measurements
   across generations. Keep v1 selectable while compatible and its reports
   readable afterwards. Preserve a matching build and toolchain for historical
   reproduction. Verify that changing a shared scenario cannot change v1.
