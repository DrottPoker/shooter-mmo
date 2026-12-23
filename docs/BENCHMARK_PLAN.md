# MMO Benchmark Plan

The goal is to measure how well the game handles different tasks, identify
the next bottleneck and check whether an optimization helps players. Report
the score out of 100, the population verdict and any critical errors separately.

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

Use [Benchmark Core](BENCHMARK.md) for available commands and
[Stack Stress Testing](STACK_STRESS_TESTING.md) for existing measurements.
Calibrate the proposed counts, weights, budgets and durations before freezing
v1. Do not tune the score to give a particular build a desired grade.

## 1. Benchmark Core

- [x] **01. Define the suite and its boundaries.** Formalize the population
  goal in the Scale Target and review dependent workloads against the
  [Realtime Performance Contract](PROJECT_ARCHITECTURE.md#realtime-performance-contract).
  Define a versioned JSON manifest, schemas and hardware profiles. Give each
  task a stable ID, category, difficulty, weight, workload, dependencies,
  seed set, warmup, duration, repetitions, required activity, measurements,
  limits and scoring curves. Reject duplicate IDs, missing dependencies,
  invalid units and inconsistent weights. Load two different suites with
  the same engine and prove that editing one cannot alter the other.
- [x] **02. Automate execution.** Use a PowerShell entry point and a .NET
  runner under `tools/Benchmark/`. Validate the environment, build once,
  provision isolated data, start services and clients, wait for readiness,
  warm up, run, collect evidence and clean up only resources owned by the
  run. Follow
  [database safety](STACK_STRESS_TESTING.md#full-stack-database-safety).
  Test cancellation, timeout, failure during setup and a successful rerun.
  Resume only if the build, inputs and environment still match.
- [x] **03. Validate and score.** Implement [scoring](BENCHMARK.md#scoring)
  independently of execution. Test every curve boundary, missing samples,
  a slow generator, a late network proxy, inactive bots, crashes and partial
  runs. Preserve critical failures even if later measurements are missing.
  Recomputing a result from identical inputs must give identical scores.
- [x] **04. Import and compare evidence.** Adapt the existing
  [load reports](STACK_STRESS_TESTING.md#baselines), playing tiers at 250,
  500 and 1,000, replication, login and logout bursts, SocialService and
  [client crowd runs](LOCAL_DEVELOPMENT.md#measure-the-client-with-a-crowd).
  Keep raw JSON and JSONL, a resolved manifest and a summary per run. Rebuild
  a local SQLite index from those files and reproduce a comparison between
  two commits. Mark older reports with missing inputs as partial evidence.

### Calibration Targets

Apply the [measurement and scoring contract](BENCHMARK.md#suite-contract).
Keep reserved variants separate when checking whether optimizations
generalize. Record resolution, quality settings and client build IDs with
client runs. Verify the proposed distribution before freezing the suite.

| Difficulty | Typical workload | Share |
| --- | --- | ---: |
| L1 Basic | A small population that must always work | 4% |
| L2 Standard | 500 players | 4% |
| L3 Target | 1,000 active players | 12% |
| L4 High | 1,500 players, churn or a route at 1,000 | 24% |
| L5 Extreme | Dense or synchronized activity, or a poor network | 32% |
| L6 Challenge | A full Shard of 2,000 players, 1,500 in view of one client, or 1,250 in the whole game | 24% |

Four fifths of the points ask for more than normal play at the target
population: half of them more players, the other half harder conditions. So
the suite keeps asking for more after the target holds.

Vary density, Mobs, simultaneous actions, network conditions, database work
and duration independently. No scenario exceeds the worker's connection
ceiling, which is a product decision. Never raise production limits to run a
test.

## 2. Server And Client

- [x] **05. Measure server scaling.** Extend the existing
  [playing workload](STACK_STRESS_TESTING.md#playing-scale) and isolated
  replication checks. Compare 100, 250, 500, 750 and 1,000 players with
  matching activity. Plot cost per active player, CPU, memory, bandwidth,
  queue depth, database work and tick phases. Separate population from
  density. Verify actual activity and quantify instrumentation overhead.
  Preserve histogram bounds and add finer timing where the current buckets
  conceal improvements. Never treat a bucket ceiling as an exact duration.
- [x] **06. Exercise extremes and endurance.** Cover movement, small fights,
  focus on one Mob, synchronized abilities, crowded towns, equipment,
  inventory, loot contention, chat, bursts, churn and recovery after a
  GameService outage. Support 30-minute and two-hour workloads. Verify memory
  trends, storage growth, state consistency and recovery after load ends.
  Keep unsupported mechanics experimental until real actions can be tested.
  - [x] Verify the [study plans](BENCHMARK.md#server-studies), paired replication
    layouts, archived load analysis, short synchronized combat and recovery.
  - [ ] Deferred measurement runs for 05 and 06. Run the five-tier full-stack
    study and complete extremes and endurance studies on a quiet machine.
    Inspect both the 30-minute and two-hour trends before drawing capacity
    or long-term stability conclusions.
- [x] **07. Automate the Unity client.** Extend the standalone IL2CPP
  [crowd benchmark](UNITY_CLIENT_ARCHITECTURE.md#crowd-performance) beyond
  Standing. Script camera paths, exploration, town entry, crowd arrival,
  departure and return, fast turns, combat, Mobs, effects, gear changes,
  inventory and World reloads. Check population and visible behavior in
  Play Mode against the local stack. Measure a release build with the test
  driver excluded from player distributions.
- [x] **08. Isolate client costs.** Replay versioned server inputs through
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
of 60 FPS on the reference computer, frame p95 at most 16.67 ms, p99 at
most 25 ms and no recurring stalls over 50 ms. Define the measurement window
and stall frequency before scoring. Separate loading from steady play.

## 3. End-To-End

The [live stack](BENCHMARK.md#live-stack) keeps implementation checks
separate from reference measurements.

- [x] **09a. Coordinate the full stack.** Support one workstation for local
  diagnostics and separate client, server and load-generator hosts for
  reference runs. Coordinate Unity, GameService, SimulationWorker,
  SocialService, PostgreSQL, Redis and the network proxy. The short run
  measured ten players with two release clients and eight bots. The roster
  test verifies 998 bots plus two players. Heartbeat expiry is tested
  with a simulated clock and stack cleanup after a client failure
  was observed locally.
- [ ] **09b. Validate three physical hosts.** Observe 1,000 players on the
  worker and verify cleanup after losing a remote host. Suite v1 does not
  depend on this, because its reference is one workstation (16c).
- [x] **10. Trace player actions.** Correlate input, local prediction,
  server receipt, authoritative result, delivery and the frame that shows
  the result. Test movement, abilities, damage, loot, inventory and login
  until playable. Check what a second client sees during a shared encounter.
  Measure clock uncertainty across hosts and reject timing claims finer
  than the clocks allow. Verify correlation under loss and reordering.
- [x] **11. Exercise degraded networks and recovery.** Select combinations
  of local, good, normal, poor and terrible connections for the actions
  above, reconnects, crowds and long sessions. Use the existing
  [profile adjustments](STACK_STRESS_TESTING.md#what-a-profile-changes-in-the-verdict).
  Measure corrections, jumps, remote stalls and time to recover. Verify
  authoritative health, inventories and persistence after interruptions.
  Demonstrate that an expected outage and a lost action are distinguishable.
  In a 90-second terrible-profile check both clients resumed snapshots
  after about 3.1 seconds and retained inventory after rejoin. The run
  failed latency checks. A test removes responses during a recorded gap
  and verifies that the action is still required.
- [x] **12a. Implement the Target-1000 decision.** Check the exact
  998-bot roster with two player slots and require three distinct sets.
  Automated cases reject 999 active players at a 99 percent pass rate,
  repeated evidence, a missing run, changed builds and local diagnostics.
- [ ] **12b. Verify Target-1000.** Run the package below. Produce the first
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

- [x] **13. Build the local dashboard.** Show score, target, critical
  errors, passed tasks and missing evidence together. Navigate by area,
  scenario, scaling curve, commit, hardware and suite. Export HTML,
  Markdown and JSON. Reimport a run and reproduce the same report offline.
- [x] **14. Compare runs.** Show raw values, scores, variation, new passes,
  regressions and records. Verify with a known slowdown, a noisy repeat
  and incompatible builds. Prevent comparisons across unlike suites,
  hardware profiles or run modes from appearing as score improvements.
- [x] **15. Rank opportunities.** Show the largest recoverable weighted
  point losses, affected tasks, next thresholds and links to profiles.
  Distinguish measured costs from hypotheses. Test that overlapping
  findings never double count a task and that a potential gain is an
  upper bound. Surface correctness issues before optimization suggestions.
- [x] **16a. Prepare the freeze.** Lock a suite and detect drift before a
  run. Measure repeatability and elapsed time on the development
  workstation. Hold back a workload. Rehearse a v2 change and reproduce
  the original v1 score from archived inputs. Publish verified usage and
  manual checks in the guides.
- [x] **16b. Score the client.** Add weighted [client tasks](BENCHMARK.md#client-tasks)
  that the runner schedules like the server tasks. Draft limits and curves
  come from the [calibration targets](#calibration-targets) and the
  development workstation.
- [x] **16d. Load GameService like a game with several full Shards.** All
  Shards share one GameService, PostgreSQL and Redis, but every run so far
  had a single Shard. Simulate the other ones: send the calls that full
  workers and their players would send, on schedule also when answers are
  late, without simulating their Worlds. Include the session check that every
  client repeats, which no load run sent before. Score the response times and
  fail a run that loses a session lease or an operation. Choose the number of
  Shards from what the reference computer can generate validly. This comes
  before the freeze in 16c.
- [ ] **16c. Calibrate and freeze v1.** Add scored
  [end-to-end tasks](BENCHMARK.md#live-tasks) that the runner can schedule.
  Repeat the calibration on the reference computer, check every mandatory
  measurement, freeze the suite and capture its first official baseline.
  The reference is the development workstation that the manifest names, not
  the three hosts of 09b. Scores are comparable over time on that computer.
  The services, the bots and the players share it, so a score says nothing
  about a server on its own host and does not verify Target-1000 (12b).

### Schedule

Use Quick to check an edit and Standard to evaluate an optimization. Run Full
regularly on controlled hosts and with Target-1000 before a release. Include
Endurance after major architecture changes. The
[selections](BENCHMARK.md#running-a-suite) list measured times.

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
