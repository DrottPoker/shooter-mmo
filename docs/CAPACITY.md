# Server Capacity

This document owns how the game calculates what its servers need for a number of
players: how each part is measured, how the calculation works, what it assumes,
what it was checked against, and the answer. The runs are made on the
development computer. No server is rented for them.

## What It Can And Cannot Show

Every part of the servers is measured alone, in several sizes. What there are many
of, such as Shards and Shard Groups, is measured at its full size and multiplied.
What all players share, DirectoryService and SocialService, gets the traffic of all
players for real, without the rest of the game.

It does not prove that 100,000 real players work. Not measured:

- The network between real servers, and its delay.
- A bought database: its processors, its disk and its limits. The test databases
  keep their files in memory, so a write costs no disk. The answer gives the
  log that a real disk has to take.
- Problems that only show when everything runs at full size at once.
- A processor of another kind. The plan has a margin for one, which is an
  assumption.
- The SimulationWorker on a Linux server. The answer has it on Windows. In Docker's virtual machine
  on the same computer it [cost about as much](#what-was-tried).
- Registration, content downloads after an update, the bank, Shard chat, block
  filters, telemetry and backups.
- Players who behave unlike the bots, and attacks.
- SocialService in a rush. Its players come and go as on a level evening, and in a
  rush about twice as many log in every second.
- The deleting of old logins in the directory's database, and more than 3,000,000 of
  them. 100,000 players make about 17 million in the 14 days that they are kept.
- Deleting old private messages, which only runs once messages are 30 days old.
- What a second GameService process of a group costs extra, and the requests to
  GameService that pass the proxy, a few for each player and hour.

A test on rented servers can show the first four. It is a later
[step](SCALING_DESIGN.md#delivery-steps) that costs money and has not been decided.

## The Answer

Measured on 2026-12-26 and 27 on one computer with 24 logical processors (Intel Core Ultra 7
270K Plus, 32 GB), with 1,000 players in a Shard and 10,000 in a group. *Uses* is what
the parts used or are calculated to use on this computer. *Plan* has the margins for a
slower processor and a server that is not full, a copy of every database, and two GameService
processes for a group that can each carry it alone. Redis has no copy: while it is gone, logouts and logins that end another one
[are refused](SERVICE_FEATURES.md#redis-account-session-acceleration), and everybody else plays on.

| | 20,000 players | 100,000 players | 1,000,000 players |
| --- | --- | --- | --- |
| Shards and groups | 20 in 2 | 100 in 10 | 1,000 in 100 |
| SimulationWorker, uses / plan | 21 / 52 processors, measured and multiplied | 104 / 260, measured and multiplied | 1,040 / 2,600, measured and multiplied |
| GameService, uses / plan | 2.3 / 11, measured and multiplied | 11 / 57, measured and multiplied | 114 / 569, measured and multiplied |
| Game databases, uses / plan | 4.6 / 23, measured and multiplied | 23 / 114, measured and multiplied | 228 / 1,140, measured and multiplied |
| DirectoryService, uses / plan | 2.3 / 8, calculated | 10 / 25, measured and multiplied | 101 / 360, extrapolated |
| Directory database, uses / plan | 0.7 / 5, calculated | 1.5 / 8, measured and multiplied | 24 / 170, extrapolated |
| SocialService, uses / plan | 0.6 / 2, calculated | 2.5 / 9, extrapolated | 46 / 165, extrapolated |
| Social database, uses / plan | 0.7 / 5, calculated | 4.6 to 5.0 / 36, extrapolated | Out of reach of one database |
| Proxy, uses / plan | 0.5 / 1.7, extrapolated | 1.9 / 7, extrapolated | 19 / 67, extrapolated |
| Game traffic to the players | 3.3 Gbit/s | 16 Gbit/s | 164 Gbit/s |
| History of 14 days, [about half since](#what-to-improve-first) | 2.3 TB | 11.7 TB | 117 TB |
| Computers with 16 processors and 64 GB | 19 | 40, and a larger one with a copy for the social database | 346, and databases that must be split first |
| Runs out first | The game's database of a group, with 4.7 times what is needed | The social database, with 1.5 times what is needed | The social database |

One run found each of these limits:

| Part | Held | Did not hold |
| --- | --- | --- |
| One Shard | 1,500 players, with the worker's loop 55 percent busy and p99 of a tick at most 33.3 of 33.3 ms | Not found on a quiet computer |
| One group | 20,000 players, p99 14 ms | Not found |
| DirectoryService, two processes | The whole traffic of 100,000 players, p99 222 ms, and the visits of 800,000 | The visits of 1,000,000, with this computer full |
| SocialService, two processes | 80,000 players, p99 359 ms. 60,000 who do twice as much, p99 573 ms | Not found |

What that means:

- **20,000 players** fit in every part with the whole margin.
- **A Shard of 1,000 players** has the margin for a processor that is 1.5 times slower, since 1,500
  held here, but nothing beyond it. That run had one quiet attempt. Three attempts
  while other programs took 8 to 15 processors for a moment broke the limit of the slowest
  ticks, so a Shard this full needs processors that nothing else takes.
- **100,000 players**: no part is known to be too small. SocialService has not been measured with
  100,000 connections since its messages became cheaper. The clients need more
  memory than this computer had free, and two tries stopped before everyone was connected.
  What such a number of players does was measured with fewer connections: 50,000 did
  as much as 100,000 with 3.8 processors in the database, and 60,000 as much as 120,000 with 5.9.
  All calls were answered. Before the change all 100,000 connected, but it was too slow.
- **The social database costs more for each player when they do more.** From the
  work of 100,000 to that of 120,000 players its processors rose by 56 percent, in one run of
  each. With the margins, 100,000 players need a database server of about 18 processors and a
  copy of it.
- **1,000,000 players** need the social database, the directory's database and Redis
  split over several servers. That is another design. The numbers for them are far
  beyond every run and only say that it cannot be done with one of each.
- The network costs more than the processors may suggest: every player gets 0.16
  Mbit/s with 1,000 in a Shard and 0.22 with 1,500. It rises with the players around them.

## Checked Against Real Runs

The predictions came from smaller runs only and were saved before the larger ones
began. `-Compare` shows every value for the code that the saved runs measured, so not the two
of SocialService or those of the worker before it became cheaper.

| Prediction | Predicted | Measured | Miss |
| --- | ---: | ---: | ---: |
| Shard with 1,000 players, processors of the worker, before it became cheaper | 0.86 | 1.07 | +25 % |
| Shard with 1,000 players, traffic to the players, before it became cheaper | 171 Mbit/s | 261 Mbit/s | +53 % |
| Shard with 1,250 players, processors of the worker | 1.31 | 1.38 | +5 % |
| Shard with 1,250 players, traffic to the players | 221 Mbit/s | 247 Mbit/s | +12 % |
| Shard with 1,500 players, processors of the worker | 1.59 | 1.75 | +10 % |
| Shard with 1,500 players, traffic to the players | 278 Mbit/s | 331 Mbit/s | +19 % |
| Group with 10,000 players, GameService | 0.79 | 0.76 to 0.77 | -3 to -4 % |
| Group with 10,000 players, database | 1.69 | 1.88 to 1.89 | +11 to +12 % |
| Group with 20,000 players, GameService | 1.55 | 1.46 | -6 % |
| Group with 20,000 players, database | 3.32 | 4.74 | **+43 %** |
| SocialService with 100,000 players, both processes, before its messages became cheaper | 2.57 | 2.01 | -22 %, it did not hold |
| SocialService with 100,000 players, database, before its messages became cheaper | 6.6 to 7.4 | 9.4 | +27 %, it did not hold |

So the calculation is good for the services and too low for the parts whose cost rises
faster than the players. That is why the answer multiplies Shards and groups of a size that was
measured, and raises what is calculated by 43 percent. A crowd costs a Shard more than its
number, because everyone sees more of the others.

The game's database did the same work for each call in a group of 20,000 as in one of
10,000, counted in blocks read, but its busiest statements took 18 to 63 percent
longer, 36 percent together. The likely reason is that the clients, the services and
the database share one computer, and then a database server of its own needs less. That
is not proven.

## What Was Tried

- **A worker that costs less.** The same bots in the same World, 300 seconds of normal play:

  | SimulationWorker, one Shard | Before | After |
  | --- | ---: | ---: |
  | 500 players, traffic to the players | 74 Mbit/s | 50 Mbit/s |
  | 1,000 players, traffic to the players | 261 Mbit/s | 164 Mbit/s |
  | 1,250 players, traffic to the players | 379 Mbit/s | 247 Mbit/s |
  | 1,500 players, traffic to the players | 444 Mbit/s | 331 Mbit/s |
  | 1,000 players, processors | 1.07 | 1.03 to 1.04 |
  | 1,500 players, processors | 1.83 | 1.75 |
  | 1,500 players, memory | 841 MB | 390 MB |
  | 1,500 players, pauses for freeing memory | 25.7 ms a second | 3.0 ms a second |
  | 1,500 players, worst p99 of a tick in ten seconds | 50 ms, failed | 33.3 ms, held |
  | 1,500 players, updates of others left out for lack of room, per player and snapshot | 212 | 39 |

  At 1,500 the budget of each player was full before, so part of the saving became
  smoother movement in a crowd in place of less traffic. What did it:

  - Another player or creature takes [8 to 12 bytes](REALTIME_PROTOCOL.md) in a snapshot in
    place of 14, without depending on any earlier packet, so a lost or late one costs nothing more.
  - A player who takes out or puts away a tool sends that tool and not the whole look, and the
    state of a combatant takes only the bytes that its numbers need.
  - The pool of packets has room for those that wait for an answer. A full Shard allocated new
    ones all the time, and freeing them made the slowest ticks.
  - The connections are checked a quarter at a time, which took 26 ms a second and now 8.

  Clients of the previous protocol version are still served with the old, larger messages and within
  the same budgets. No run measured a Shard full of them.
- **Worker changes without a gain that could be measured.** Windows' own socket calls, no IPv6 and a
  slower timer in the network library. They were dropped.
- **Worker changes that were not built.** Sending only what changed since the last snapshot that arrived
  needs memory for each pair of players and a repair after every loss, for bytes that are now
  few. Holding combat messages until the next snapshot delays them. Sending the
  clients' receipts together with their input makes the server send again too early on a fast line.
- **Receipts.** SocialService read the settings of every player for each receipt. With
  60,000 players the database used 10.8 processors, and 4.1 after it reads only the accounts
  of that message. This is fixed.
- **Messages that waited for seconds.** With the traffic of 100,000 players the slowest messages
  took 3 to 38 seconds, although the database answered in 3 to 6 ms. A message held two
  of 256 locks that all accounts shared, also while it waited for a database connection, so players
  who had nothing in common queued behind each other. Every account now has a lock of its own.
- **Messages that cost too much.** PostgreSQL kept the plans that it made while the tables were
  nearly empty, and then read every message for an inbox and 162,000 index entries for one
  receipt. That is the likely reason why some runs grew dearer until the tables were analyzed. Where the
  plans were good, making them again for each message cost twice as much as running them. The
  [statements and how they are planned](SOCIAL_SYSTEM_DESIGN.md#locks-and-statements) are changed.

  | SocialService, two processes | Before | After |
  | --- | ---: | ---: |
  | 30,000 players, processors of the database | 1.7 | 1.0 |
  | 60,000 players, processors of the database | 4.1 | 2.2 |
  | 80,000 players, processors of the database | 7.7 | 3.0 |
  | 80,000 players, p99 of a message to a friend | 338 ms | 257 ms |
  | 50,000 players who do twice as much, processors of the database | 9.5 to 12.9 | 3.8 |
  | The same, p99 of a message to a friend | 3.5 and 30 s | 0.27 s |
  | The same, failed calls of 160,000 | 29,253 in one of two runs | 0 |
  | 60,000 players who do twice as much, processors of the database | Not measured | 5.9 |
  | The same, p99 of a message to a friend | Not measured | 0.39 s |

  The two doubled runs before the change were also profiled, which costs the database extra.

- **Many packets in one call.** A program outside the repository sent what a Shard with 1,500 players
  sends, 78,750 packets a second of 493 bytes on average to 1,500 addresses, and received 45,000
  small ones, on 2026-12-27 on the same computer. Linux ran in Docker's virtual machine. *Bunched* is
  `sendmmsg` with two packets to the same player joined where their sizes allow it (GSO), and `recvmmsg`.

  | Processors used | One packet at a time | Bunched |
  | --- | ---: | ---: |
  | Windows, sending to the same computer | 1.17 | Not tried |
  | Linux, sending to the same computer | 0.10 | 0.08 |
  | Linux, sending through Docker's network to another container | 0.18 | 0.12 |
  | Linux, sending to a device that discards everything | 0.06 | 0.04 to 0.05 |
  | Windows, receiving | 0.12 | Not tried |
  | Linux, receiving | 0.04 | 0.02 to 0.03 |

  Bunching saves at most 0.08 processors for a full Shard, so it is not worth another network
  layer. A real network card and a rented server were not measured. The program sends in one tight loop,
  and there a packet cost Windows almost three times what it costs in the worker, so the table does not
  say what the worker gains on Linux. The next point does.
- **The whole worker on Linux.** The same built files, bots and World with `tools/Test-Load.ps1 -Linux`, which
  runs the services and the bots in Docker's virtual machine, on 2026-12-27, 60 to 120
  seconds of normal play:

  | SimulationWorker, one Shard | Windows | Linux |
  | --- | ---: | ---: |
  | 1,000 players, processors | 1.01 | 0.90 |
  | 1,500 players, processors | 1.83 | 1.69 and 1.84 |
  | 1,500 players, worst p99 of a tick in ten seconds | 33.3 ms, held | 33.3 ms, held, and 50 ms, failed |

  So Linux saves about a tenth with 1,000 players and nothing certain with 1,500, and it gives a Shard no
  room for more players. The threads at 1,500 players show why:

  | Processors used | Windows | Linux |
  | --- | ---: | ---: |
  | The game itself, on the loop thread | 0.55 | 0.63 |
  | The thread that sends, in the program / in the system | 0.22 / 0.39 | 0.24 / 0.17 |
  | The thread that receives, in the program / in the system | 0.25 / 0.17 | 0.33 / 0.12 |
  | The rest | 0.18 | 0.20 |

  The system's part is halved, but it is only a third of the worker on Windows, and the program's own part
  is larger on Linux. The threads on Windows come from a run in which other programs took up to 5
  processors and 1,378 of the 1,500 players joined, so its column is somewhat low. The next point
  splits the two network threads further. A run with 2,000 players says nothing, because other programs
  took more than 10 processors during it.
  The virtual machine does not say which processors are fast, so the worker may have
  run on slower ones than on Windows.
- **What the two network threads do.** A profiler looked at both threads about a thousand times a second
  for 40 seconds, in two runs on Linux with 1,500 players on 2026-12-27. The runs differ by at most 3
  percentage points in any row:

  | Share of the processor time | Both threads | The one that sends | The one that receives |
  | --- | ---: | ---: | ---: |
  | The system sends | 23% | 44% | 1% |
  | The system receives | 6% | 0% | 12% |
  | Asking the system whether a packet waits, two calls for each packet | 10% | 0% | 21% |
  | Encryption | 23% | 20% | 26% |
  | Our code around the encryption: finding the keys of the player, checks and counters | 9% | 7% | 11% |
  | Network library: finding the player | 4% | 0% | 8% |
  | Network library: the queue of reliable messages | 7% | 14% | 0% |
  | Network library: the rest | 19% | 16% | 22% |

  The two threads use about 0.85 processors together, so a tenth of the table is less than 0.1
  processors. The profiler itself costs up to 0.2 more, so only the shares count.

  One player in 16 was also counted for 20 seconds in the second run. The worker receives about 83,000
  packets a second and sends 81,000. Of the received ones 44% carry nothing but a receipt for reliable
  messages. The bots may send more of them than the game does, because they look for packets every 3 ms
  and the game's network library every 15 ms. Joining the packets that leave for the same player at the same
  time would save only 3% of those sent.
- **More log and memory for the game's database.** `max_wal_size` 4 GB and
  `shared_buffers` 2 GB, with 20,000 players in a group: 10.5 MB/s of log in place of 18.7, and
  as many processors, 4.9 beside 4.7. The load tests still run with PostgreSQL's own values, so the
  answer has the larger log.
- **One SocialService process behind the proxy.** No call failed, but in four of six
  runs with 2,500 to 10,000 players the slowest logins or World entries took 1.3 to 4.0
  seconds, over the limit of 1 second, whatever the number of players. A single lost
  connection attempt makes the proxy avoid that process for three seconds, and with one
  process there is no other. Two processes held 5,000 and 10,000.
- **DirectoryService right after its start.** Under the logins of a full rush it refused about 60
  in the first 13 seconds and then took every login in 0.18 seconds. The measurement
  warms it up first.

## What To Improve First

In the order in which the measurements put it:

1. **The worker's two network threads.** The worker uses more than half of all processors, and
   these threads are about half of it, [also on Linux](#what-was-tried). No single part of
   them stands out: the largest, sending and encryption, take about 0.2 processors each. Two
   smaller parts look possible to shrink. Neither was tried, and the savings are the most that the profile allows,
   of about 1.8 processors with 1,500 players:

   - Read packets until none waits, in place of asking the system twice for each: 0.09.
   - Find the player and the keys once for each packet, in place of once in the network
     library and once in our code: 0.1, and probably less, because the checks and
     counters around the keys remain.
2. **History.** Before 2026-12-27 one operation of normal play took about 3.3 KB for 14 days, and a player
   makes about 200 an hour. That is the 11.7 TB in [The Answer](#the-answer). Since then GameService does not store
   the request and clears the answer [after a day](GAME_SERVICE_MODULES.md#retention):

   | Part of an item operation | Share before | Kept now |
   | --- | ---: | --- |
   | The request as it came | 21% | Not at all. A repeated call is recognized by its hash |
   | The answer as it was sent | 28% | 1 day, for a repeated call |
   | The items before and after | 33% | 14 days, for the economy audit, and whoever looks for a lost item |
   | Ids, times, the hash and the indexes | 18% | 14 days |

   So 14 days for 100,000 players should take 6 to 7 TB. That is calculated, from these shares and from a
   run with 100 players and short windows, in which the row of an operation shrank from about 1,190 to 200 bytes
   when its answer was cleared, and the space was used again. The runs of the answer are from before
   the change, and the next measurement of a group replaces them. To store even less, keep fewer days.

3. **Settings before many players come.** The [production-like stack](DEPLOYMENT.md#sizing) has the larger
   `max_wal_size` and `shared_buffers`. Left to whoever runs the servers: the same two on a
   database outside the stack, two SocialService processes, and DirectoryService processes that
   are started before a rush and not during it.

## Calculate

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Get-Capacity.ps1
```

It measures nothing. It reads the saved runs and the assumptions, prints the
answer for 20,000, 100,000 and 1,000,000 players, and writes the page
`artifacts/capacity/answer/capacity.html` with everything behind it. Both begin with the
parts whose servers have changed since they were measured. The answer still uses their runs
and is then for the older code.

| Option | Meaning |
| --- | --- |
| `-Players 50000,200000` | Other numbers of players |
| `-PlayersPerShard`, `-PlayersPerGroup` | The sizes to split them in, 1,000 and 10,000 by default |
| `-Collect <folder>` | Reads a new measurement into `tools/capacity/measurements.json` |
| `-Predict <part> -At <players>` | Writes down what a run of that size will show, from smaller runs only. A prediction is never changed |
| `-Compare` | Shows each prediction beside the later runs of its size |

A group of 10,000 players is the choice here, so 100,000 players are 10 groups. A
run of 20,000 players in one group is the check, not the plan: a smaller group
stops fewer players when it fails.

`tools/capacity` holds the files:

| File | Content |
| --- | --- |
| `measurements.json` | One record for each part and size: what it used, what it may be used for, and why. Runs of other server code or of another computer never stand beside each other: collecting new ones removes them. Code counts only for the parts that run it: SocialService's own for `social` and `proxy-social`, and SimulationWorker's with the simulation and the realtime protocol for `worker`, except the keys and the join proof, which every part uses. After a change only those parts are measured again |
| `assumptions.json` | What nobody measured |
| `predictions.json` | The predictions, with the runs that they came from |

## Measure

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Measure-Capacity.ps1
```

It takes some hours and needs a computer that nothing else uses. `-Plan` prints the
steps and starts nothing. `-Parts group,social` and `-Steps group-*` choose some.
Every step waits until other programs are quiet. A step that
[may be used for nothing](#what-a-run-may-be-used-for), for example because
another program started in the middle of it, runs again last, at most four times in
all. What still says nothing is named at the end, and `-Folder <folder>` goes on
with an earlier measurement and repeats only those. It refuses to start with
uncommitted changes below `src` or `content`, because a result is filed under the
commit. Then collect the folder, on the computer that measured.

To check the calculation, measure in this order: the smaller steps, collect,
`-Predict` for the larger size, and then the larger step. A prediction uses only
smaller runs of the same server code on the same computer.

| Part | What runs | Driver |
| --- | --- | --- |
| `worker` | One real Shard with 250 to 1,500 bots over UDP | [`playing` scenarios](STACK_STRESS_TESTING.md#playing-scale) |
| `group` | GameService and its database with 500 to 20,000 players in synthetic Shards of 1,000. `group-history` keeps history for four minutes only, so it deletes as much as it writes | [Game-service mode](STACK_STRESS_TESTING.md#game-service-mode) |
| `directory` | DirectoryService with 100,000 players online, at multiples of their traffic, and all of them returning at once | [DirectoryService Under Load](STACK_STRESS_TESTING.md#directoryservice-under-load) |
| `social` | SocialService with up to 100,000 connections | [SocialService processes](STACK_STRESS_TESTING.md#one-and-several-socialservice-processes) |
| `proxy` | The real Caddy configuration with TLS in front of both | The same two |

During a step `Mmorpg.Tools.Benchmark capacity watch` writes the running totals of
the computer, every server process and every container once a second, and of every
database every fifth second. A process or container that is missing or lost during
an interval makes the run worthless and never cheap.
The drivers write when each phase began and ended, so every part is measured in
the same way and by a program outside the run.

**Processors.** On a computer with two kinds of processors the services get the fast
ones and the bots and clients the others. Docker's virtual machine cannot be given
its own.

### What A Run May Be Used For

| Use | When |
| --- | --- |
| Cost and limit | It held, other programs used at most 2.5 processors, 1 GB of memory was always free, and the computer was at most 70 percent busy |
| Limit: it held | The same, but the computer was busier. What a call costs then says more about the computer |
| Limit: it failed | A rule of the run failed, fewer than 98 percent of the players joined or of the calls were sent, or a request took more than a second at p99 |
| Nothing | The computer was disturbed, the generator fell behind, or the run broke. A run that failed counts as disturbed when other programs used more than 2.5 processors in any reading, because a short burst is enough to break a rule about the slowest answers. It stays in the list with the reason |

A limit found while the whole computer was above 85 percent busy is the computer's
and not the part's, and a service that had used up the processors it was given can
get more. In both cases the answer says "at least".

An answer of DirectoryService or SocialService is timed from when its call was due, so a
load generator that sends late looks like a slow service. A failed run is therefore no
limit when the generator sent more than 250 ms late at p99, or when its lateness is
enough to explain why the slowest answers took more than a second. In the three failed
runs with 100,000 players in SocialService it was 150, 69 and 104 ms.

## How The Calculation Works

1. **Cost at a size.** A size that was run gives its lowest and highest cost. Between
   two sizes it is a straight line between them, and beyond the largest a straight
   line through all of them or through the last two, whichever is higher. The answer names which: *measured*, *measured,
   multiplied*, *calculated between runs* or *extrapolated*. Below the smallest
   run the cost of that run counts, which is too much and never too little.
2. **Shards and groups** are multiplied.
3. **Two corrections of a group.** The synthetic Shards make no deaths, corpses, quests
   or purchases. A real World is compared with a synthetic Shard of the same size, the
   one closest to the size that is planned. The second correction is for deleting old
   history. Processor time, log and transactions each get their own two. What the real
   World adds is an amount for every Shard, and the deleting is a factor. Neither
   makes a cost lower.
4. **Old logins.** The runs of DirectoryService start with empty tables. One run with
   3,000,000 old logins gives the factor for them, at every size.
5. **A rush.** The visits of players are counted for the end of a rush, in which the
   number online went from half to all in 30 minutes: new players come as fast as
   before, and those who leave are replaced.
6. **Passwords** are counted by themselves, because one login costs more processor time than
   the rest of a visit.
7. **SocialService** costs more with more processes, because more friends are on another one.
   Runs with one and two give the difference. With 20 friends a change goes to nearly
   every other process, so the extra cost grows with the number of processes.
8. **The plan** is the highest cost, times 1.5 because a rented processor may be slower,
   divided by 0.6 because no server should be fuller than that. When a prediction
   was too low, processor times that no run measured are raised by the worst miss, and by
   at least the worst one ever, `worstKnownMiss` in `assumptions.json`. A new measurement
   starts without predictions, and its calculated numbers are no surer for that.
   Memory and the traffic of the proxy also fill at most 60 percent of a computer. The 32 GB of a
   database, the other traffic and the database log have no margin at all.
9. **Computers** have 16 processors and 64 GB. Every database has a copy on another
   computer, every group has two GameService processes on different computers with room for
   the whole group in each, and every shared service has one process more than it needs.
10. **What runs out first** is the part whose limit is closest to what is needed.
   Only a part with a known limit is ranked. A database counts with the
   processors of one computer, because it cannot be spread. Every limit has the margin
   of 1.5 for a slower processor, so 1 means that it is just enough there.

Docker's own work and that of Windows has no counter. The list of runs shows it
as a column of its own, and no cost includes it. The containers of another project
are in that column too and do not make a run worthless, so stop them before a measurement
or read the column.

The database log is the least certain value. PostgreSQL writes whole pages after each
checkpoint, every five minutes or 1 GB of log, so an interval of a minute
that holds one writes several times as much as the interval beside it.
