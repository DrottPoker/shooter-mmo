# Scaling Design

This document is the source of truth for how the game grows beyond one
game database: what is split, what stays shared, how a
character moves between the parts, and which rules every new system follows so
that it scales too. How many players one Shard holds is another question, in
[Scale Target](PROJECT_ARCHITECTURE.md#scale-target).

## Status

The design is decided and built in the order of
[Delivery Steps](#delivery-steps). Steps 1 to 5, 7 and 8 and the first part of step 6 are
implemented: [less repeated
traffic](#less-repeated-traffic), [several GameService
processes](#several-gameservice-processes), the [directory as a service of its
own](#the-directory), the
[moves](GAME_SERVICE_MODULES.md#moves) with the [opening
check](GAME_SERVICE_MODULES.md#the-opening-check), [several SocialService
instances](SOCIAL_SYSTEM_DESIGN.md#several-instances), and the
[calculation](CAPACITY.md) of what the servers need. The
[local stack](LOCAL_DEVELOPMENT.md#two-shard-groups) and the [production-like
stack](DEPLOYMENT.md#two-shard-groups) run with one or two Shard Groups, and
characters move between them. One group is the default, and the live game has
one. The
[rules for new systems](#rules-for-new-systems) already apply.

Postponed: the second copy of every database and the choice of a
[managed database service](#managed-databases). Nothing is built for them now,
and both are settled before a second group opens. Until then a broken database
machine means a restore of the last backup, as today.

## Goals

- 100,000 players online on 100 Shards of 1,000, and later 1,000,000 on 1,000
  Shards, by adding servers and not by redesigning.
- The world rules of [Game Design](GAME_DESIGN.md#world-structure) stay:
  accounts, characters and items are global, there are no realms, and a
  character can play on every Shard, one at a time.
- An item or a coin is never lost or doubled, also when a process, a database
  or the network fails in the middle of something.
- A failure stops as few players as possible.
- Europe and North America have servers of their own, and a player uses the same
  character on both. More regions can follow in the same way.
- One developer computer still runs the whole game.

## What Limits The Game Today

SimulationWorkers already scale: every Shard is a process of its own. Behind
them, all Shards share one Shard Group with its one game database, and
SocialService with its one database.

The load grows with the players. These rates follow from the intervals in the
configuration, and the item operations from the mix that the `playing-1000`
load scenario measured, 3.45 per player and minute:

| Per second | 20,000 players | 100,000 | 1,000,000 |
| --- | ---: | ---: | ---: |
| Session checks by clients, one per player every 5 s, until step 1 | 4,000 | 20,000 | 200,000 |
| Simulation lease renewals, one row per player every 10 s, until step 1 | 2,000 | 10,000 | 100,000 |
| Checkpoint rows, at most one per player every 30 s | 667 | 3,333 | 33,333 |
| Item operations | 1,150 | 5,750 | 57,500 |

- The first two rows were not gameplay. They repeated every few seconds that
  nothing had changed, and [step 1](#delivery-steps) removed them. In their place
  each Shard of 1,000 renews one row every 10 seconds, 2 per second at 20,000
  players, and compares its session list once a minute.
- Item operations are the real work. Each one is a transaction with row locks
  and an audit trail in one database. More GameService processes do not help
  when that database is full, so the data itself must be split.
- [Known limit 18](STACK_STRESS_TESTING.md#what-limits-the-next-tier) holds
  the measurements. At 20,000 players on the development computer calls stalled
  together for seconds, because slow round trips to the database filled every
  connection. Step 1 removed 78 percent of the calls, and 20,000 players then
  play without a failed call.
- SocialService runs as one or [several
  instances](SOCIAL_SYSTEM_DESIGN.md#several-instances) on one database, which
  carries the private messages of all of them.

## Shard Groups

A Shard Group is a set of Shards with a GameService and a game database of
their own. DirectoryService holds the little that must be the
same for everyone. Players never see a Shard Group.

```text
                 DirectoryService --- directory database
                 accounts, login sessions, names,
                 the home of every character, the Shard list
                    |                 |                 |
              Shard Group 1     Shard Group 2     Shard Group 3 ...
              GameService (n)   GameService (n)   GameService (n)
              game database     game database     game database
              Shards 1..10      Shards 11..20     Shards 21..30
```

- Every character has one home: the Shard Group whose database holds its
  items, gold, quests and progression. Nobody else has a live copy.
- Everyone on a Shard has their home in that Shard's group. Fighting, looting,
  trading face to face and dying therefore stay one transaction in one
  database, exactly as today.
- A player who joins a Shard of another group brings the character along. The
  [move](#moving-a-character) is part of the join.
- A Shard Group stands in one region, with its workers close to its database. A
  Fleet belongs to one Shard Group. A region that needs several groups has
  several Fleets with the same region code.
- The number of Shards in a group is configuration. The first size is 10
  Shards of 1,000. 10,000 players in one GameService passed on the development
  computer, in a load without deaths, corpses, quests and vendors. 100,000
  players then need 10 groups and 1,000,000 need 100. A group that holds more
  makes the game cheaper to run, which is why [step 1](#delivery-steps) comes
  first.
- The directory does not become the next bottleneck, because it only works when
  somebody logs in or joins. If a player stays for an hour, 1,000,000 players
  are about 280 joins per second.

### Regions

Europe and North America each have Shard Groups of their own, with the workers
and the databases in that region. A character that last played in Europe and
joins a North American Shard moves there with everything it owns, and back the
same way. It is one character with one set of items, never a copy per region.

- Gameplay saves to the database beside the Shard, so an item move never
  crosses the ocean. Only the player's own distance to the Shard is felt.
- DirectoryService runs in one region first. A login, a join or a move from the
  other region crosses the ocean a few times and takes up to about a second
  longer. When the connection between the regions breaks, everyone who plays
  goes on, but the region without the directory has no new logins or joins until
  it is back. A copy of the directory database in the other region can take over
  when the first region is lost, with the
  [opening check](#backups-and-restores).
- An email address and a password hash never leave the directory.
- The Shard list shows the region, and the client can measure the distance to
  each. Shards near the player come first.
- Friends, names, messages and the marketplace are the same in all regions.

### Who Owns What

| Data | Owner | Why |
| --- | --- | --- |
| Accounts, passwords, login sessions, social tickets | Directory | One login for the whole game |
| Chat mutes, block filters, account age and account-wide rights | Directory | They follow the account. A group gets them with each join, and changes as [notes](#notes-to-a-group) |
| Character id, account, unique name, home group and home number | Directory | Names are unique in the whole game, and every service must find a character |
| A preview of each character: level, look and worn equipment | Directory, as a copy | Character select works without asking every group. The home sends it at each release and after each offline change |
| Which character an account plays now, and where | Directory | One active character per account in the whole game. Friends see the Shard from it |
| The public list of Shards with players and status | Directory, as a copy | Groups report it every few seconds |
| Items, gold with its ledger, quests, progression, bars, place and vitals | Home group | Changed by gameplay |
| Shards, workers, assignments, join tickets, simulation sessions | Group | Fenced together with the item operations |
| Corpses, death events, item operations and their audit | Group of the Shard | They belong to the place and to the history |
| Friends, blocks, messages | SocialService | It sends block filters to the directory and asks it about accounts |
| Item, quest and ability catalogs, and texts | Content, mirrored and served by each group | Groups are updated one at a time. A client that joins a group with other content [refreshes](UNITY_CLIENT_ARCHITECTURE.md#content-resolution-at-start) from that group first, as today |

Redis is a cache of the directory. A group uses none, and one that needs a cache
later gets its own.

What the directory owns is in a database that only DirectoryService uses. Both
copies exist: character select asks the homes and shows the preview of a home that
does not answer, and every group reports its Shards every 5 seconds, as
[The Shard List](GAME_SERVICE_MODULES.md#the-shard-list) describes.

### What Every Gameplay Operation Keeps

- No gameplay operation waits for anything outside its group.
- The item transaction kernel, its lock order, its idempotency and its results
  stay as they are. A group is today's GameService with fewer duties.
- A character is changed only in its home group. A character that moved away
  counts as absent in every fragment of `CharactersSql` that finds a character
  to change, and the row lock that every change starts with checks it.

## Joining A Shard

**Implemented**, as [Plays](GAME_SERVICE_MODULES.md#plays) describes in detail.
In a game with one group no join moves a character that has a home.

A play is one visit of one character to one Shard, from the join to the moment
its body leaves. DirectoryService leads the join, because it alone knows where a
character lives and whether the account already plays. An account has at most one
open play, with the one exception below.

1. The client asks DirectoryService to join a Shard with one of its characters.
2. When the account has an open play, DirectoryService asks its group to close
   it unless it has a living session. The group decides in one transaction:
   - No session: it closes the play, also one that it never heard of, and a late
     request for it is refused. The join goes on.
   - A session of the same character on the same Shard: it becomes a reconnect
     to the exact worker, as today.
   - Any other session: the join is refused, as today.
3. DirectoryService locks the account, checks that the login is valid and that
   no play is open, and writes the new play.
4. The target group checks versions and capacity and reserves a place for the
   play.
5. When the character lives in another group, it [moves](#moving-a-character).
6. The target group issues the join ticket in its own transaction, which checks
   the character and the play as today. DirectoryService returns the ticket and
   the worker's endpoint.

DirectoryService holds no lock while it waits for a group.

**How a play ends.** The group ends it in the same transaction that releases the
session or that finds a reservation or a ticket expired. That transaction also
uses up every ticket of the play, and a ticket counts only while its play is
open. The group reports the end until DirectoryService confirms it.
DirectoryService closes a play whose join has not finished within a minute, in
the same way as in step 2.

**When the group does not answer:**

- When the character does not live in that group and no move to it is open, the
  group cannot have it. DirectoryService closes the play at once, and the player
  can pick another Shard. The start of a move checks that its play is open.
- Otherwise the character stays locked, because only its group knows what
  happened. The account's other characters are free again 20 seconds after the
  session lease of 150 seconds, when no worker of a group that is down can still play.
- If only the line between the two is broken, the old character can still be in
  its World during that time. This is the one exception: an account can then have
  two characters in play. They share no items. When the line is back, the group
  ends the old one's connection as for an ended login.

## New Characters

DirectoryService creates a character alone, in one transaction: its id, account,
name and look, and home number 0, which means that it has no home yet. That
birth record is the package of its first move. The first join picks the group,
and that group creates the starting items and gold when it unpacks the record.
Until then the character has a name and a look to show, and no bank to open.

**Implemented**, as [Moves](GAME_SERVICE_MODULES.md#moves) describes in detail,
with one addition: while the game has one group there is nothing to pick, so a
character gets its home right after its creation, in the same request, and with it
its bank.

Deleting a character does not exist today. When it comes, it starts in the
directory, which refuses it while a play or a move is open.

## Moving A Character

A move copies nothing that stays alive on both sides. The source group first
takes the character out of play and seals its belongings in a package. Only
then can the target group unpack it. Every step is one local transaction with
the move id as its key, so each step can be repeated without a second effect.

| Step | Where | What one transaction does |
| --- | --- | --- |
| 1. Start | Directory | Locks the character's entry, checks that no move is open, and records the move with the next home number |
| 2. Seal | Source group | Locks the character, checks that it has no session, no open play and the expected home number, stores the package, marks the character as moved away, and removes the live rows |
| 3. Unpack | Target group | Stores the package under the move id, creates the live rows with the same ids and the new home number, and checks the totals |
| 4. Switch | Directory | Sets the new home and its number and ends the move |
| 5. Confirm | Source group | Marks the package as delivered |

Both groups keep the package for the [recovery window](#backups-and-restores).

**What a failure does:**

- Before the seal committed, the move can be cancelled. The source group
  records the cancelled move id, so a late seal request is refused.
- After the seal committed, the package must arrive somewhere. DirectoryService
  resumes every open move by itself, also after a restart.
- When the target group is down, the character waits in its package and the
  player is told to try again soon.
- When the target refuses the package for good, or confirms a cancel, the same
  package goes home as a new move with the next home number. Without that
  confirmation it goes nowhere else.
- While every database keeps what it committed, two groups never hold live rows
  of one character. At worst it is not playable for a while.

**What moves:** the character's items with their containers and policies,
Recovery Storage, gold, level and experience, quest log, look, bars, place and
vitals. The saved place counts only in the same World, as today. Characters,
items, containers and deliveries have UUIDs, so nothing is renumbered.

**What stays in the source group:** corpses with what lies in them, the history
of item operations and of gold, and the character's row with its name and look,
which its corpses still show. A corpse belongs to its Shard: whoever wants
something from it must go there, as today.

**The audit:** the ledger of the source ends with a `transfer_out` row that
brings the balance to zero, and the ledger of the target starts with a
`transfer_in` row of the same amount and move id. Items leave and arrive with a
transfer kind of their own in the journal, so an item that comes back later is
not taken for one that was destroyed. Each group's economy audit stays complete
by itself, and a check across groups compares the items and the gold of every
package where it left and where it arrived. A birth record counts as a side that
was left.

**Old requests:** a request to a group that the character has left is refused
with `character_moved`, and the client reads the state again, as it does today
after an unknown outcome. A request that names an old revision of the character's
items is refused with `item_state_conflict`, as today. Every move raises that
revision, so a request from before a move also changes nothing when the character
has come back. A client therefore does not name the home number, as this design
first said, and no client has to change for it.

**Different versions:** groups are updated one at a time. The package has a
format version. Before the seal, and before a first move, the target checks that
it reads the format, that it offers the character's look, and that every item and
quest has the same structure in its catalogs, by the fingerprints that the
catalogs already have. Otherwise the Shard answers that it is being updated, and
the character stays where it is. The checks that stop a release from breaking
stored looks, items and quests also read the kept packages.

**How often:** DirectoryService limits the moves of each character. A change of
Shard within a group is not a move and has only the limit of joins.

A character holds at most some hundred rows, with 20 inventory and 40 bank slots,
its bags and its quests. The target is a join of at most two seconds at p99 with a
move. [Moves](GAME_SERVICE_MODULES.md#moves) has what was measured, which is under
one second, also with 90 ms between the two sides.

## Logins And Sessions

A login must end the old login everywhere. One database transaction cannot do
that for two databases, so it takes two:

1. The login commits in the directory, together with a [note](#notes-to-a-group)
   for every group with a play of the account that has not ended. The note names
   the login that ended.
2. The group stores the ended login, uses up its tickets, and marks its
   simulation session. Everything after that works as
   [Account Session End](SERVICE_FEATURES.md#account-session-end) describes. From
   then on the group reserves, issues and accepts nothing for that login, also
   when the note came before the join.

Between the two, the old client can still act for a moment. Normally that is
well under a second. While the services can reach each other it is at most about
20 seconds: 10 until the group has asked for missed notes, and 10 until its
worker has renewed its lease. Nothing can be doubled in that time, because both
logins would play the same character in the same session.

A login never ends by the clock while a character that it entered with has an open
play, so nobody is thrown out of the World by it, as today. Another login of the
account ends as usual.

A group checks the login of a direct client request, such as opening the bank at
character select, with DirectoryService. It may reuse an answer for 10 seconds
for a read, and never for a change. The group itself knows the login of a player
who is in the World. **Implemented**, as
[The Login Of A Request To A Group](GAME_SERVICE_MODULES.md#the-login-of-a-request-to-a-group)
describes.

The client learns the address of a group from DirectoryService and never builds it
itself. All groups can stand behind one public name, with the group in the path, as
in the [production-like stack](DEPLOYMENT.md#ports-and-what-faces-the-internet).

### Notes To A Group

**Implemented**, as [Notes To A Group](GAME_SERVICE_MODULES.md#notes-to-a-group)
describes in detail.

A note tells a group about something that changed for an account that plays
there: an ended login, a mute or a block filter. It commits with the change,
goes out at once, and is repeated until the group confirms it. Each group also
asks every 10 seconds for notes that it missed. A note names the login or the
revision that it is about, so a late or repeated one changes nothing.

## Less Repeated Traffic

**Implemented**, as [Service Features](SERVICE_FEATURES.md#the-session-lease-of-a-worker)
describes in detail. These changes come first. They help at any size, and they
decide how many players a group can hold.

- **Client session check.** In a World, the worker already ends the connection
  when the login ends, and SocialService does the same for its connection.
  The client makes no check of its own while either connection
  is alive, and keeps a slow one, every 30 seconds, for when neither is.
- **Simulation leases.** The lease of a session becomes the lease of its worker
  runtime: one row per Shard is renewed instead of one per player. It lasts as
  long as today's, 150 seconds, so a worker that was cut off for up to its
  [outage tolerance](SERVICE_FEATURES.md#gameservice-outage) still holds every
  player. It is separate from the 30 seconds after which another worker may take
  over. An expired lease is followed by one with a new number, and a session
  lives only on the lease that it began on, so it cannot come alive again.
  Whoever finds the lease expired, a join or the late worker itself, releases
  the sessions.
- **What the worker must know.** The answer to a renewal names only what changed:
  an ended login, a mute, a block filter. It is repeated until the worker
  confirms it.
- **The full comparison.** Once a minute the worker sends the list of its
  sessions with the revisions of what it knows about them. GameService reads,
  repairs what differs, and releases a session that is missing from two lists in
  a row, so a join whose answer is on its way is left alone.
- **Social session check.** SocialService hears about changes instead of
  asking for every connection every 15 seconds. It asks every 2 seconds, in one
  request, for the changes that it has not confirmed. Several instances pass
  them on [between themselves](SOCIAL_SYSTEM_DESIGN.md#the-change-feed-with-several-instances).
- **Checkpoints** stay. They are saved in batches of up to 500 players, and they
  bound what a crash can cost.

## Several GameService Processes

**Implemented**, as [Service
Features](SERVICE_FEATURES.md#several-processes-of-a-service) describes in detail.
A group runs two or more processes on its database, so that one can stop, crash
or be replaced while everyone plays on. It is not a way to more players: the
database is shared, and it is what fills up.

- **The callers choose.** Workers and SocialService hold the address of every
  process and pick one per call. There is no internal load balancer, which would
  be one more part that can stop, and which cannot know whether a call that was
  cut off may be sent again. Only the caller knows that.
- **Each call says whether it may be repeated**, and why that is safe: it reads,
  it has an operation id, or it sets a state. The two calls that consume a ticket
  are never repeated.
- **Nothing in memory that another process needs.** The processes find each
  other only through the database, which refuses a new process that the running
  ones cannot live beside.
- **A release that the running processes and workers can live beside** replaces
  them one at a time. A new service contract or new item and quest catalogs still
  stop the whole group, as [Deployment](DEPLOYMENT.md#update-a-deployment) says.
- **For later steps:** the package of a move, the notes and the plays are calls
  between services of the same kind. Each needs an id of its own and a repeat rule.

## The Directory

**Implemented**, as [The Directory
Seam](GAME_SERVICE_MODULES.md#the-directory-seam) describes in detail. The
directory is a service of its own, DirectoryService, with a database of its own. It
and the groups meet only in a project of interfaces, whose methods are calls between
services.

- **Each side owns its tables**, and neither names the other's in a statement or
  a foreign key.
- **A group keeps what it must know of an account**, its age, mute and block
  filter, from the join on. A ticket consume, a lease renewal and an item
  operation ask nothing of the directory.
- **No call shares a transaction** with the other side, which a guard test
  checks. Whoever asks holds no connection and no lock meanwhile.
- **Each side starts and stops alone.** A group starts and stays ready while the
  directory is down, and the directory while a group is.

## Backups And Restores

A database that goes back in time is the one thing that can double items. If X
took a sword from Y and then moved to another group, a source group from before
that moment gives the sword back to Y while X still has it. The first rule is
therefore that a database does not go back in time.

- Every database has a second copy in the same region that has every commit
  before it is confirmed. A broken machine or disk loses nothing. While only one
  of the two is left, the game goes on and an alarm asks for a new second one.
  This must work before a second group opens.
- The two copies of a database stand on different machines, but a machine can
  hold copies of several databases, workers and GameService processes. Two
  machines can carry several groups and be each other's reserve. How many is
  measured, with room left for one machine to carry both parts.
- Every database also sends its log to another region, a few seconds behind, for
  the case that both copies are lost.
- Going back in time on purpose, for example after a bug that destroyed data, is
  done for the whole game to the same moment, with every database.
  Damage in one group alone is repaired with corrections, not with a restore of
  that group.

**The opening check.** A database that may be behind the others starts closed
and is checked before players come in. It is the same procedure after the loss
of a region, after a restore of the whole game, and for a directory that takes
over in the other region.

- Every group must report its characters with home numbers, its packages and its
  open plays. While one is missing, the databases stay closed.
- Nothing is deleted. What does not count is set aside, where support can see it.
- **Characters:** the highest home number that somebody really has wins, as rows
  or as a package. A group has only one of the two for a number, and two groups
  that have the same number keep the databases closed, because no lost seconds
  explain that. The directory is corrected to it, with a new and higher number. A
  package that wins is unpacked again. For a character that never moved, that is
  its birth record. A move that is open is finished when its package exists, and
  cancelled otherwise.
- **Items:** every item counts its moves between groups. An item that ends, because
  it was used up, sold, merged or destroyed, leaves an end record with its count.
  The highest count in any rows, end record or package wins, and a copy with a
  lower count is set aside, wherever it lies, also in a corpse. With the same
  count, rows and end records win over a package, so an item that was destroyed
  after a move does not come back from the package of that move.
- **Gold and stacks that were split or merged** cannot be followed that way. The
  audit across groups compares every package with what its source group holds
  after the check, and names the characters whose amounts do not add up. Those
  characters stay closed until the difference is corrected, with a record of the
  reason, and everyone else can play. An amount that such a character already
  passed on is followed through the ledger and the item journal, and whoever holds
  it is corrected in the same way. The audit itself changes nothing.
- **Logins:** a directory that was behind ends every login except those that a
  group reports in a living session, so a login that had been replaced does not
  work again and whoever is in a World plays on.
- What only the lost seconds held is lost. A new account registers again, and
  its characters wait in their group for support to connect them. Their names stay
  taken.

[The Opening Check](GAME_SERVICE_MODULES.md#the-opening-check) describes how it is
built, and [Restoring A Database](GAME_SERVICE_MODULES.md#restoring-a-database) the
steps for each database.

Packages are kept at least as long as backups reach back, and the end records of
items at least as long as the packages. [Item
Ends](GAME_SERVICE_MODULES.md#item-ends) describes the records, which are complete
for every way an item can end.

### Managed Databases

The databases will probably run at a managed PostgreSQL service in production,
with Supabase as the first candidate. The services therefore use plain PostgreSQL
only and nothing that belongs to one provider, so the provider can be chosen
late and changed. It must offer:

- Connections straight to the database or through a pooler in session mode, because a pool
  per transaction breaks what belongs to a session. The services prepare their statements,
  GameService takes such locks, and SocialService also
  [chooses how they are planned](SOCIAL_SYSTEM_DESIGN.md#locks-and-statements) when it connects.
- A second copy that has every commit before it is confirmed, with automatic
  takeover, and approved by the provider for production. Copies that lag behind,
  such as ordinary read replicas, do not count.
- Restore to a chosen moment.
- The same region and cloud as the group's GameService. An item move takes 9
  round trips, so every millisecond between them costs 9.

A managed database usually has a machine of its own, so groups then share
machines only for GameService and the workers.

## When A Part Is Down

| Down | Effect |
| --- | --- |
| One worker | Its Shard, as today |
| One GameService process of a group | Nothing while another one runs. A crash can fail a [join or login](SERVICE_FEATURES.md#what-a-stop-costs) that was under way in it |
| A group's database | A few seconds until its second copy takes over. If both are gone, the Shards of that group stop after the [outage tolerance](SERVICE_FEATURES.md#gameservice-outage), and characters that live there cannot play until it is back. The account's other characters can after 170 seconds |
| DirectoryService | It runs as several processes with a second copy of its database. If all of it is gone, whoever is in a World plays on. Nobody can log in, join, change Shard, come back after a lost connection, or open the bank at character select |
| SocialService | No friends and private messages, as today |

## Rules For New Systems

These rules apply now, before a second group exists. They keep the marketplace,
guilds, trading and mail from depending on one database.

1. A gameplay transaction changes data of one Shard Group only.
2. Every new table is owned either by the directory or by a group. No foreign
   key and no SQL statement crosses between the two, and a
   [guard test](GAME_SERVICE_MODULES.md#guard-tests) fails for one that does.
3. Every table with a character in it says whether it moves, stays, or can be
   computed again. A guard test fails for a table without an answer.
4. Value that leaves a group, such as an item for the marketplace, is taken out
   with a note in the same transaction, delivered with an id that counts once,
   and never held by two owners. It is the same pattern as a move.
5. The marketplace, mail and guild banks become services with databases of
   their own, because their users live in different groups. They own what is
   handed to them until they hand it on.
6. Nothing polls a shared service once per player. Ask per Shard in one batch,
   or send what changed. The login of a [direct client
   request](#logins-and-sessions) is the exception, because the player causes it.
7. Something for an offline character goes to its current home, which the
   directory names. The home refuses it with `character_moved` when it is out of
   date, and the sender looks up the home again.
8. A call between services says whether it may be repeated after it was cut off,
   and a call that changes something carries an id that makes a repeat safe. No
   process keeps in memory what another process of the same service must know.

## Security

- Each group has credentials of its own at DirectoryService and can act only
  for characters whose home it is and for plays that were given to it.
- A client only names a Shard and a character. DirectoryService decides whether
  a move is needed and limits how often.
- A package travels only between services, on the private network, and carries
  a checksum. It holds no password, session token or email address.

## SocialService

One instance would hold about 100,000 connections without a margin, as the
[measurement](STACK_STRESS_TESTING.md#one-and-several-socialservice-processes)
shows, and when it stops, everyone loses friends and messages. So SocialService
can run as several instances that share its database, as [Several
Instances](SOCIAL_SYSTEM_DESIGN.md#several-instances) describes. It does not
depend on the Shard Groups.

## Alternatives

| Alternative | Why not |
| --- | --- |
| A bigger database server | Helps for a while and is still used within a group. 57,500 item transactions per second with their audit are not a plan for one server, and a failure stops everyone |
| Only more GameService processes | They share the database that is full |
| A database that spreads itself over servers | An item operation holds its locks over several round trips. With rows on different servers every step waits for the network, and hot rows of one fight end up on several servers |
| Dividing characters by id, whatever Shard they are on | Two players at one corpse would often be in different databases, so every fight and trade would need a transaction across databases |
| Realms that lock a character to a group | The simplest one. It gives up the decided rule that a character can play on every Shard, and friends in different realms could not play together |
| Letting the worker own the items while a player is online | Fewer database writes, but a worker crash could lose or double items. It gives up the [durable item boundary](PROJECT_ARCHITECTURE.md#durable-item-boundary) |

## Delivery Steps

The game stays playable after every step, and each one is one or more pull
requests of its own.

| Step | Result | Proven by |
| --- | --- | --- |
| 1. **Done.** Less repeated traffic, and the cause of the stalls at 20,000 players | More players per group | `shards-5x2000` and `shards-10x2000` before and after, and a worker that is cut off and returns |
| 2. **Done.** Several GameService processes on one database | A process can stop without stopping players | Load runs with two processes in which one is [stopped or killed](STACK_STRESS_TESTING.md#one-and-two-gameservice-processes) and returns |
| 3. **Done.** The directory as a module inside GameService, with its own tables. Every [cross-module statement](GAME_SERVICE_MODULES.md#cross-module-statements) that read accounts or logins together with game data got a replacement | The seam exists, with one process and one database | [Guard tests](GAME_SERVICE_MODULES.md#guard-tests) for tables, statements, foreign keys and shared transactions, and unchanged gameplay tests |
| 4. **Done.** [Plays](GAME_SERVICE_MODULES.md#plays), [notes](GAME_SERVICE_MODULES.md#notes-to-a-group), the package and the [move](GAME_SERVICE_MODULES.md#moves) between two test databases, and the [opening check](GAME_SERVICE_MODULES.md#the-opening-check) | A move is safe | Tests that stop at every step and lose every answer, two joins at once, a login during a join, and each database set back in time, also during a move. Each compares all items and gold |
| 5. **Done.** [DirectoryService](GAME_SERVICE_MODULES.md#the-directory-service) as a process with a database, and the [import](GAME_SERVICE_MODULES.md#the-import-of-a-game) of an existing game | The split is real, still with one group | The whole game and the [smoke test](DEPLOYMENT.md#the-smoke-test) on the new stack |
| 6. **A done, B not started.** A: the game runs with several groups. B: a second copy of every database, and then a second group for players | Two groups carry about twice the players of one | [A load scenario](STACK_STRESS_TESTING.md#one-and-two-shard-groups) with two groups and moves between them, the [smoke test](DEPLOYMENT.md#the-smoke-test) of two groups, and tests with the real services and broken lines between them |
| 7. **Done.** [SocialService on several instances](SOCIAL_SYSTEM_DESIGN.md#several-instances) | Friends and messages scale too, and an instance can stop without taking them away | [Load runs](STACK_STRESS_TESTING.md#one-and-several-socialservice-processes) with one and two instances, tests with broken lines between them, and the [smoke test](DEPLOYMENT.md#the-smoke-test) in which each is stopped and killed |
| 8. **Done.** [What the servers need](CAPACITY.md#the-answer) for 100,000 players, measured part by part on the development computer and calculated | It is known what runs out first, before money is spent | Predictions that are written down before the run they are compared with |
| Later, not decided: a test on rented servers | The parts that one computer cannot show: the network, a bought database, and everything at full size at once | 100,000 simulated players |

Steps 1 and 2 are useful even if the rest changes. The development computer
cannot carry 100,000 players, so it proves correctness and that two groups do
about twice the work of one. Step 8 measures there what each part costs and says
[what that cannot show](CAPACITY.md#what-it-can-and-cannot-show). The test on
rented servers costs money and gets an approval of its own.

## Compatibility And Release

- **Client.** Step 5 shipped a new client, because the login and the join are at
  DirectoryService and the client uses the group's address that it is given. An
  older one tells the player to update. Adding a group or a region later needs no
  client: the Shard list names each group's address, and the texts come from the
  servers. The client of step 5 played in both groups of step 6 unchanged. Only a World
  that the client lacks needs a new one, with or without a new group.
- **Services.** GameService changes in steps 1 to 6, SimulationWorker in steps 1, 2 and 5,
  and SocialService in steps 1, 2, 5 and 7. Workers keep talking only to the GameService
  of their group.
- **Data.** An existing game gives its directory's tables to their own database
  while it is stopped, as [Moving An Existing
  Game](DEPLOYMENT.md#moving-an-existing-game-to-two-services) describes.
- **Going back.** From step 5 the way back is the backup from before it. After step 6
  a group is emptied by moving its characters before it is removed.
- **Contracts.** Accounts, placement and item custody are Foundations. Their
  contracts changed in four places: a lease belongs to the worker runtime
  instead of to each session (step 1), the tables of a group no longer refer
  to accounts and login sessions with foreign keys (step 3), a login ends the old
  one in two transactions instead of one, and a new character gets its items when
  it gets a home (step 4).

## Decisions

1. **Shard Groups with moving characters**, not realms. Europe and North
   America get groups of their own, and the same character plays on both.
2. **The directory** is the only shared part. Whoever is in a World plays on
   without it.
3. **Two rules are softer** with a directory of its own. A login elsewhere
   normally takes effect at once, and in the worst case after about 20 seconds.
   And while the line to a group is broken, one account can have two characters
   in play, which [Game Design](GAME_DESIGN.md#account-and-character-rules) does
   not allow otherwise.
4. **Two copies of every database, on different machines**, before a second
   group opens and not earlier. Machines are shared between groups.
5. **The rules for new systems** apply from now on.
6. **The order of the steps**, starting with less repeated traffic.
