# Social System Design

This document is the source of truth for how players play and talk together:
parties, chat on a Shard, friends, blocking, private messages, and presence, and
which process owns each of them. The base kill rules are in
[Mobs And Encounters](GAME_DESIGN.md#mobs-and-encounters), the corpse rules
are in
[Mob Corpse Lifecycle](INVENTORY_AND_DEATH_LOOT_DESIGN.md#mob-corpse-lifecycle),
and quest credit is in
[Quest System Design](QUEST_SYSTEM_DESIGN.md#objective-kinds).

## Status

Nothing in this document is implemented. [Decisions](#decisions) are settled.
Everything marked **Proposed**, and every number, is a starting value that a
playtest may change.

## Goals

- The whole game on a Shard works while SocialService is down: fighting, loot,
  quests, parties, and every chat channel of the Shard.
- Friends and private messages work across Shards, and they stay online when a
  SimulationWorker restarts.
- Party members can see who needs healing. Healers earn rewards for keeping
  others alive.
- Strangers can fight together without racing to loot a Mob. Trust still
  matters in the wilderness, where anyone can loot a fallen player.
- A player can always stop another player's words from reaching them.

## Decisions

1. What concerns only players on the same Shard belongs to the Shard's
   SimulationWorker. What crosses Shards or reaches a player who is offline
   belongs to SocialService.
2. A party lives on one Shard, in the memory of its worker. It is never
   stored, and a character that leaves the Shard for another leaves its party.
3. SimulationWorker and SocialService never talk to each other, and neither
   waits for the other. Both know GameService only.
4. SocialService is a process of its own with a database of its own. It never
   reads a table of GameService, and it decides nothing in the simulation or
   the economy.
5. Clients reach SocialService over a WebSocket with TLS (WSS), beside HTTPS to
   GameService and UDP to the worker.

## Who Owns What

| Part | Owns |
| --- | --- |
| SimulationWorker | Party membership, invitations, leader, frame values, tags, kill credit, loot allocation, Shard chat channels, rate limits and filtering before delivery |
| SocialService | Friends, friend requests, blocks, private messages, presence, invitations to another Shard, and later guilds and channels across Shards |
| GameService | Accounts, characters, names, social tickets, Shard membership, chat mutes, a copy of the Shard block filter, and durable grants of items, Gold, experience and quest progress |
| Unity client | Party frames and windows, loot choices, chat, speech bubbles and display preferences |

A party is gameplay: it decides who may loot, who gets experience, and who may
be attacked. The worker already decides all three in its own memory, so a party
beside them is never out of date and needs no second process to agree.

Two things are given up for this. A party cannot span Shards, which costs
little, because its members could not fight together anyway. And a party ends
when its worker restarts.

## Parties

### Members And Invitations

**Proposed**

- A party has 2 to 5 members. The first accepted invitation creates it, with
  the inviting character as its leader, and it ends when fewer than two
  characters hold a seat.
- A player invites a character on the same Shard from the right-click world
  menu, with `Invite to party`, or by name in the party window or with
  `/invite`. Distance does not matter.
- A player without a party and a party's leader can invite. An invitation
  lasts 60 seconds. A character that is already in a party cannot be invited,
  and the inviting player is told so.
- The invited player gets a notice with `Accept` and `Decline`, never a dialog
  that takes the keyboard in a fight.
- The leader can remove a member and hand the lead to another member. Every
  member can leave at any time, also in combat.

### Keeping A Seat

**Proposed**

- A member whose connection ended keeps its seat, whether it left, lost the
  connection, or logged out. While its body stands it counts as any
  [body](GAME_DESIGN.md#the-body-that-stays), and once the body is gone the
  seat stays for 5 more minutes. Entering the same character on the same Shard
  again takes the seat back.
- The other members see the member as disconnected.
- When the leader's connection ended, the lead goes to the connected member
  that has been in the party longest, and it does not go back by itself.
- A seat belongs to the character, not to the account, so another character of
  the account does not take it over.

### Shared Kills

**Proposed**

- When the first damaging hit tags a Mob, the worker records the character ids
  holding seats in the tagger's party, or just the tagger when playing alone.
  That list stays with the tag until the Mob dies or resets. Joining later
  counts from the next tag. Leaving, removal and disbanding cannot take a
  character off the list.
- At death the worker credits each listed character in the World on that Shard
  within the [kill credit range](GAME_DESIGN.md#mobs-and-encounters), even if
  the character dealt no damage. It checks each character independently, so
  the tagger can be out of range without costing anyone else the kill.
- The worker uses that same set for quest objectives, experience and loot.
  For example, if the leader tags a wolf, removes the healer and invites a
  replacement, the nearby healer still earns a share of that wolf. The
  replacement gets no share of it.
- Gathering stays personal. The character that gathers keeps the yield.

#### Party Loot

A tagged Mob rolls its loot table once, however many players it credits.
With one credited player the whole roll belongs to that player. With none,
the [corpse rules](INVENTORY_AND_DEATH_LOOT_DESIGN.md#mob-corpse-lifecycle)
apply. With two or more, the worker divides the roll at death.

| Drop | Who can claim it |
| --- | --- |
| Gold, when a Mob drops it | Each player gets an equal whole share. Leftover units go one each in turn, rotating across kills. |
| Ordinary item or stack | One player per entry, in round robin order across kills, skipping players without credit for this kill. |
| Item marked rare in the loot table | Each credited player can choose `Roll` or `Pass`. The worker picks one winner at random among those who roll, with equal chances. |

- A rare item stays reserved while the choice is open. The prompt leaves
  keyboard focus alone. Each player gets one choice per entry. The worker
  resolves the roll when all have answered or after 30 seconds. Missing
  answers count as `Pass`. If everyone passes, the entry follows the ordinary
  rotation. A party change never reopens a choice.
- Only the assigned character can take an entry, by hand or through
  [Loot all](INVENTORY_AND_DEATH_LOOT_DESIGN.md#loot-all). An item that
  does not fit stays reserved in the corpse until claimed or expired.
  GameService applies each claimed Gold share once under the
  [currency rules](INVENTORY_AND_DEATH_LOOT_DESIGN.md#character-currency).
- [Quest drops](QUEST_SYSTEM_DESIGN.md#quest-drops) roll separately for each
  credited player who needs them. Only that player sees and can take them.

#### Experience

GameService works out the Mob's value for each credited character under the
[progression rules](GAME_DESIGN.md#progression-and-roles). It adds 10 percent
per additional credited character and divides by the number credited. The
bonus and split are progression content.

| Credited players | Share of personal solo XP | Kills per hour relative to solo for equal XP per player |
| ---: | ---: | ---: |
| 1 | 100 % | 1.00x |
| 2 | 55 % | 1.82x |
| 3 | 40 % | 2.50x |
| 4 | 32.5 % | 3.08x |
| 5 | 28 % | 3.57x |

The last column assumes the same Mobs and ignores rounding. Playtest actual
XP per player per hour at comparable levels and gear, including travel and
respawn waits. Compare solo play with groups of two to five, including a tank
and a healer, on ordinary Mobs and on tougher encounters before tuning the
bonus.

#### World Bosses

For a boss with [contributor credit](GAME_DESIGN.md#mobs-and-encounters),
extend the damage rule to healing. A player contributes by damaging the boss
or by restoring missing health to another player who has already damaged it
in this fight. Healing a full health target or merely sharing a party gives
no credit. A reset clears both kinds of contribution.

The same range check at death applies to everyone, grouped or solo. Even a
player who both deals damage and heals earns exactly one kill credit and one
personal loot roll. Each contributor gets their full individual XP. Party
loot and XP sharing apply only to tagged Mobs.

### Fighting Beside Each Other

**Proposed**

- Members of one party cannot attack each other, whatever the Shard's rule set
  allows. A click on a member selects it.
- A friendly ability reaches a character that the caster may not attack, as
  [Ability System Design](ABILITY_SYSTEM_DESIGN.md#requirements) describes. A
  party therefore makes healing another player possible on a Shard with player
  versus player.
- After a member leaves or is removed, it and the party cannot attack each
  other for 10 more seconds, so nobody is removed from a party in order to be
  killed at once.
- A player corpse stays full loot for everyone, members included.
- Under the [hostile flag](GAME_DESIGN.md#hostile-flag) rules, a player shares
  responsibility for a party member's unlawful attack only by actively helping
  in that fight. Attacking the victim or restoring the aggressor's health
  during the attack counts. Joining the party, standing nearby or healing
  after the fight carries no penalty.

### Party Frames

**Proposed**

- A frame per other member shows its name, level, health, and mana, and
  whether it is dead or disconnected. A crown marks the leader.
- The frames show every member on the Shard, however far away. The worker sends
  a member's values when they changed, at most twice a second.
- A click on a frame selects the member as the
  [target](ABILITY_SYSTEM_DESIGN.md#the-target), so a healer can work from the
  frames. A member that the client does not see cannot be selected.

## Chat On The Shard

### Channels

**Proposed**

| Channel | Reaches | Written with |
| --- | --- | --- |
| Say | Characters within 30 m in the same place | `/say` or `/s` |
| Party | Every connected member of the party | `/party` or `/p` |
| Shard | Every player on the Shard | `/shard` |

The Shard channel has the name of the Shard in the chat window. It is never
called world chat, because several Shards run the same
[World](PROJECT_ARCHITECTURE.md#canonical-terminology).

- The worker delivers a message and forgets it. A player who joins sees nothing
  that was written before, and no server stores the text.
- A dead character can write. A body without a player neither writes nor
  receives.
- The sender sees its own message when the worker sends it out, at the same
  place in the order as everyone else.

### Limits

**Proposed**

| Limit | Value |
| --- | --- |
| Length of a message | 200 characters |
| Say and party, per character | 2 per second, with a burst of 5 |
| Shard channel, per character | 1 per 3 seconds, with a burst of 3 |
| Shard channel, per account during its first 24 hours | 1 per 15 seconds, with no burst |
| Shard channel, for the whole Shard | 10 per second |
| Party invitations, per character | 5 per minute |

- Shard chat opens at level 1. GameService supplies the account age at join.
  The new account limit applies across characters on the Shard in addition
  to the usual limits. Reconnecting resets no limit.
- A refused message is answered with a reason, and its text stays in the input
  field.
- One message on the Shard channel goes to as many as 500 players, the
  [Scale Target](PROJECT_ARCHITECTURE.md#scale-target). The worker encodes it
  once and spreads the sends over ticks within a budget, so a burst of chat
  never takes a tick from the simulation. When the queue is full, new messages
  on the Shard channel are refused while say and party chat go on.
- The stress tool gets a chat workload, and the Shard limits are set from what
  it measures.

### Text Rules

- A message is plain text on one line. The server trims it, normalizes it to
  Unicode form C, and refuses an empty one and one with control characters.
- The client draws player text without rich text, so a message cannot change
  its color or size, draw a sprite, or imitate a message of the game.
- A name in the chat window always comes from the server, never from the text.

### The Chat Window

**Proposed**

- The chat window sits in the lower left corner, one list with a color per
  channel and a filter per channel. Like every window it fits each screen size.
- `Enter` opens the input field with the channel used last, and `Enter` again
  sends and gives the keyboard back to the World. `Escape` leaves the field and
  keeps its text.
- A right-click on a name offers `Invite to party`, `Send message`,
  `Add friend`, and `Block`.
- Say also appears in a speech bubble above a visible speaker. Players can
  turn bubbles off and keep reading Say in the window. Both views use the
  same delivered message and respect the Say filter and blocks.
- Private messages show in the same window in a color of their own, so a player
  has one place to read.

## Friends And Private Messages

### Friends

**Proposed**

- Friendship is between accounts. A player adds a friend by the name of any of
  its characters, which is unique across the game, and the other player accepts
  or declines.
- A friend therefore sees whichever character the other plays. This is the cost
  of a friendship that survives a new character, and the request says so.
- The list shows each friend's character and whether it is in the World and on
  which Shard, at character select, or offline and since when.
- A request is open for 30 days. An account has at most 200 friends and 50 open
  requests that it sent.
- Character select shows on which Shards friends play, because that is where a
  player chooses one.

### Blocking

**Proposed**

- Blocking is between accounts too, so another character does not get around
  it. An account blocks at most 200 others.
- Blocking ends a friendship, hides presence both ways and stops friend
  requests, Shard invitations and private messages. SocialService answers
  the blocked player as if the other were offline.
- On the Shard the worker checks the sender's account against each recipient's
  filter before sending chat or a party invitation. This covers queued sends
  and characters created after the block. The sender gets no indication that
  delivery was suppressed.
- The client sees the name it blocked and an opaque reference for unblocking.
  It never receives the account's character list or a shared identifier on
  messages that would link those characters.
- SocialService owns the block list. On each change it sends GameService a
  versioned copy of the blocked account ids for that recipient. GameService
  keeps the latest copy across restarts and supplies it to the worker at join
  and on changes through the
  [session heartbeat](SERVICE_FEATURES.md#session-heartbeat). Older revisions
  cannot overwrite newer ones.
- A player can silence an account for the current session even while
  SocialService is down. Choosing `Block` in the World also silences that
  account immediately on the worker, covering the wait for the next filter.
  Unblocking lifts the silence when the worker applies the new revision.
- A permanent block stays pending until SocialService has saved it and
  GameService has acknowledged the copy. SocialService retries unconfirmed
  changes after an outage, including an empty list after the last unblock.
  Previously confirmed blocks stay in force on a fresh login.

### Private Messages

**Proposed**

- A player can write to every player who is online, and to friends also while
  they are offline. A message to a stranger who is offline is refused, which
  keeps unread spam away.
- SocialService stores a message before it confirms it, and keeps it for 30
  days. A message is at most 500 characters and follows the
  [Text Rules](#text-rules).
- The client picks the id of a message, so a message that is sent again after a
  lost connection is stored once.
- The limit is 1 message per second with a burst of 5, and at most 10 different
  strangers per hour.

### Invitation To A Shard

**Proposed**

- A player can invite a friend who plays on another Shard to its own. The friend
  gets a notice with the Shard's name.
- Accepting leaves the current Shard and joins the other through the normal
  flow, with the same wait until the character has fully left as
  [Account And Character Rules](GAME_DESIGN.md#account-and-character-rules)
  require and the same checks for capacity.
- It is an invitation to the Shard, not to the party. The party invitation
  follows on the Shard as for anyone else.

## SocialService

SocialService is an ASP.NET Core process, `src/Server/SocialService`, with one
instance at first. What it needs of GameService's hosting, migration runner, and
health checks moves to a shared server project when it is built, rather than
being copied.

### Connecting

1. The client asks GameService for a social ticket with its account session.
   The ticket works once and for 30 seconds, and GameService stores only its
   hash.
2. The client opens the WebSocket and sends the ticket as its first message,
   never in the address, where a proxy would log it.
3. SocialService consumes the ticket at GameService with service credentials of
   its own and learns the account, the account session, the names of its
   characters, and its chat mute.
4. SocialService sends the friends, requests, blocks, and unread counts as one
   whole state, and changes from then on. After every reconnect the whole state
   comes again, so no missed change has to be repeated.

An account has one connection, and a newer one replaces the older. The client
connects after the login and stays connected at character select and in the
World. The messages are JSON with a contract version in the first one. A client
whose version does not fit plays without social features instead of being kept
out of the game.

### The Social Heartbeat

Every 15 seconds SocialService sends GameService one batched request with the
account sessions that are connected. GameService answers for each whether it is
still valid, which character is in the World and on which Shard, and the chat
mute. One call therefore covers three needs:

- A connection whose account session ended is closed.
- Presence comes from GameService and never from the client. When a client says
  that it joined or left a Shard, SocialService only asks for that account
  earlier.
- A new mute takes effect within one interval.

The social heartbeat does not extend an account session, and GameService needs
no address of SocialService.

### Data

| Table | Holds |
| --- | --- |
| Friendships | The two accounts, and since when |
| Friend requests | Who asked whom, and until when |
| Blocks | Who blocked whom and which character the player blocked by name |
| Block filter revisions | Each account's latest revision and the revision GameService has acknowledged, even for an empty list |
| Private messages | The id, the two accounts, the sender's character name, the text, and the time |
| Read markers | How far an account has read each conversation |

Accounts and characters are named by their GameService ids, without foreign
keys, because they live in another database. Names are asked from GameService
and never owned here. The database is on the same PostgreSQL server with a user
of its own, and it has its own migrations, retention, and backup.

## SimulationWorker

- Parties and chat are realtime features of their own, registered as
  [Registering A Realtime Feature](PROJECT_ARCHITECTURE.md#registering-a-realtime-feature)
  describes. Their state stays on the loop thread. Invitations, chat delivery
  and loot choices use local state, so they need no service call per action.
- The protocol gets a `Social` family for chat and party intents and answers,
  messages, invitations, party state by revision, members' values, and rare
  item choices and results. The family travels on a reliable ordered channel
  of its own, so a lost packet or a burst of chat cannot hold up combat or
  items.
- Party state names each member's character id and current entity id. The
  worker tells each viewer separately whether a tag includes their character,
  since the party can change during the fight.
- The worker retains the party's loot rotation until its last tag and roll
  end, even if the party disbands. A shared live corpse tracks its credited
  characters, open rolls and owner per entry. The worker checks the character
  and entry on every choice and claim. Retries reuse the outcome and grant id.
- A durable boss corpse still has one owner per contributor. A tagged Mob
  needs durable support for shared claims before it can use a durable corpse.
- A kill credit carries the number of characters sharing the kill, fixed at
  death. GameService applies the split in the transaction that grants the
  experience. Each boss contributor receives an individual credit.

## Moderation

- A chat mute belongs to the account in GameService, with an end time and a
  reason code. The worker gets it with the join and with the session heartbeat,
  and SocialService with the ticket and the social heartbeat, so one mute covers
  every channel. A muted player can still read and play, and sees until when the
  mute lasts.
- A GameService command sets and lifts a mute until there is an admin screen.
- No service writes the text of a message to a log, a trace, or a metric.

## When A Part Is Down

| Down | Still works | Does not work |
| --- | --- | --- |
| SocialService | Parties, shared kills, all Shard channels, confirmed blocks and session silencing | Friends, presence, private messages, invitations to another Shard and changes to permanent blocks. The windows show the outage and the client retries with a growing wait of up to 30 seconds. |
| SimulationWorker | Friends, presence, and private messages | The Shard with its parties and chat. Parties are gone after the restart |
| GameService | Parties, Shard chat and the worker's last block filter within its [outage tolerance](SERVICE_FEATURES.md#gameservice-outage), and private messages between connected players | New social connections, changes to the Shard block filter from SocialService and adding friends by name. Presence shows as unknown. |

A failure of SocialService never blocks a login, a join, or the client's start,
and no message about it covers the World.

## Security And Abuse Controls

- Clients send intents only. The worker and SocialService take the sender from
  the connection and never from a message.
- Every text, name, list, and queue is bounded, and every intent has a rate
  limit on the server.
- No answer to a blocked player names the block.
- A name lookup answers only for a whole name and has a limit of its own, so it
  cannot be used to list the characters of the game.
- SocialService has service credentials of its own, which open only its routes at
  GameService. If it is taken over, it can change no item, no character, and
  nothing in the World.
- Private messages are personal data. Their retention is enforced, and a backup
  is kept as the database is.
- Metrics may name the channel and the outcome of a message, never an account, a
  character, or a party.

## First Slices

Each slice is playable by itself. The first three need no new process.

1. Parties on the worker: invitations, the seat, the leader, the party frames,
   and no attacks between members.
2. Shared kills with protected credit, party loot, quest progress, experience
   and world boss credit for healers.
3. Shard chat with channels, optional Say bubbles, account and character
   limits, session silencing, chat mutes and a chat workload for stress tests.
4. SocialService with tickets, connections, the social heartbeat, friends,
   account blocks and their Shard filters, and presence.
5. Private messages.
6. Invitations to another Shard, and friends in the Shard list.

## Deferred Work

- Guilds with their chat. SocialService owns their members and ranks, while a
  guild bank would be item custody and belongs to GameService.
- Channels across Shards, such as trade or a language.
- Raids, or parties of more than five.
- Sharing a quest with the party.
- Party members on a map, once a map exists.
- Reporting a player, with the messages that the report is about.
- A word filter.
- More than one SocialService instance, which needs a way to pass messages
  between them, such as Redis.
