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
- Registration, content downloads after an update, the bank, Shard chat, block
  filters, telemetry and backups.
- Players who behave unlike the bots, and attacks.
- SocialService in a rush. Its players come and go as on a level evening, and in a
  rush about twice as many log in every second.
- The deleting of old logins in the directory's database, and more than 3,000,000 of
  them. 100,000 players make about 17 million in the 14 days that they are kept.
- What a second GameService process of a group costs extra, and the requests to
  GameService that pass the proxy, a few for each player and hour.

A test on rented servers can show the first four. It is a later
[step](SCALING_DESIGN.md#delivery-steps) that costs money and has not been decided.

## Calculate

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Get-Capacity.ps1
```

It measures nothing. It reads the saved runs and the assumptions, prints the
answer for 20,000, 100,000 and 1,000,000 players, and writes the page
`artifacts/capacity/answer/capacity.html` with everything behind it.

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
| `measurements.json` | One record for each part and size: what it used, what it may be used for, and why. Runs of other server code or of another computer never stand beside each other: collecting new ones removes them |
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
   was too low, processor times that no run measured are raised by the worst miss.
   Memory, traffic and the database log have no margin at all.
9. **Computers** have 16 processors and 64 GB. Every database has a copy on another
   computer, and every shared service has one process more than it needs.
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
