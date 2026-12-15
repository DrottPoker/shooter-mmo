# Social System Design

This document is the source of truth for how players play and talk together:
parties, chat on a Shard, friends, blocking, private messages, and presence, and
which process owns each of them. Who gets credit for a kill without a party is
in [Mobs And Encounters](GAME_DESIGN.md#mobs-and-encounters), the corpse rules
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
- Playing together is worth it: a party shares its kills, sees how its members
  are doing, and can heal them.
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
| SimulationWorker | Parties with their invitations, members, and leader; the shared tag, loot, and credit of a party's kills; what the party frames show; the Shard, party, and say channels with their limits |
| SocialService | Friends, friend requests, blocked players, private messages, presence, invitations to another Shard, and later guilds and channels across Shards |
| GameService | Accounts, characters, and names; the ticket for SocialService; which character is in the World and on which Shard; the chat mute of an account; the experience and the quest counts of a shared kill |
| Unity client | The windows and frames, the chat window, and hiding the words of blocked players |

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

- A tag belongs to the tagger and through the tagger to its party. Every member
  that is in the World within the kill credit range when the Mob dies is
  credited, whether or not it dealt damage.
- The party that counts is the one the tagger holds a seat in as the Mob dies.
  A character that joined during the fight is credited, and one that left is
  not. A tagger that is gone or too far away does not take the kill from the
  members that are there.
- A Mob rolls its loot once, as for one player, so a party brings no more items
  into the economy than its kills do. The corpse belongs to every credited
  member, and each of them may take from it, first come, first served. Who is
  credited is fixed as the Mob dies, so joining or leaving later changes
  nothing.
- A [quest drop](QUEST_SYSTEM_DESIGN.md#quest-drops) stays personal: it is
  rolled for every credited member that needs it, and only that member sees it.
- A kill counts for the kill objectives of every credited member.
- The credited members share the Mob's experience evenly, with 10 percent on
  top for every member beyond the first. The split and the bonus are content of
  the progression rules. What the Mob is worth is worked out for each member
  from its own level, with the same rails as for one player, before the split,
  so a strong member cannot carry a low one through the levels.

| Credited members | Each gets |
| ---: | ---: |
| 1 | 100 % |
| 2 | 55 % |
| 3 | 40 % |
| 4 | 32.5 % |
| 5 | 28 % |

- A world boss with contributor credit does not change: every player who
  damaged it gets credit and a loot roll of its own, in a party or not.
- Gathering is not shared. The yield belongs to the character that gathers.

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
| Shard channel, for the whole Shard | 10 per second |
| Party invitations, per character | 5 per minute |

- A refused message is answered with a reason, and its text stays in the input
  field.
- The limits count per character, so a reconnect does not start them again.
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
- Blocking ends a friendship, hides presence both ways, and stops friend
  requests and private messages. SocialService enforces these and answers the
  blocked player as if the other were offline.
- On the Shard the blocking player's own client hides the messages of blocked
  players and declines their party invitations. The worker knows nothing of
  blocks, which is safe because the filter protects only the player who runs it.
- SocialService gives the client the character ids of every account it blocked.
  The client keeps this list per account on disk, so blocking works on the
  Shard also when SocialService is down at the start.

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
| Blocks | Who blocked whom |
| Private messages | The id, the two accounts, the sender's character name, the text, and the time |
| Read markers | How far an account has read each conversation |

Accounts and characters are named by their GameService ids, without foreign
keys, because they live in another database. Names are asked from GameService
and never owned here. The database is on the same PostgreSQL server with a user
of its own, and it has its own migrations, retention, and backup.

## SimulationWorker

- Parties and chat are realtime features of their own, registered as
  [Registering A Realtime Feature](PROJECT_ARCHITECTURE.md#registering-a-realtime-feature)
  describes. Their state is confined to the loop thread and needs no call to
  GameService, so both go on through a GameService outage.
- The protocol gets a `Social` family: a chat intent with its answer and the
  chat message, and a party intent with its answer, the invitation, the whole
  party state by revision, and the members' values.
- The family travels on a reliable ordered channel of its own. Nothing else
  depends on its order, so a lost packet or a burst of chat never holds back
  combat or items.
- The party state names each member's character id and current entity id, so the
  client can tell that a Mob tagged by a member is also its own.
- A live Mob corpse belongs to a set of characters instead of one. A durable Mob
  corpse has one owner at GameService, which stays enough while only bosses with
  contributor credit leave one. The first tagged Mob with a durable corpse needs
  the set there too.
- A kill credit says how many members share the kill, and GameService applies
  the split of the progression rules in the same transaction that grants the
  experience today.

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
| SocialService | Everything on the Shard: parties, shared kills, say, party, and Shard chat, and blocking from the stored list | Friends, presence, private messages, and invitations to another Shard. The windows say that they are unavailable, and the client connects again by itself, with a growing wait of up to 30 seconds |
| SimulationWorker | Friends, presence, and private messages | The Shard with its parties and chat. Parties are gone after the restart |
| GameService | Parties and Shard chat within the worker's [outage tolerance](SERVICE_FEATURES.md#gameservice-outage), and private messages between players who are connected | New connections to SocialService and adding a friend by name. Presence shows as unknown until GameService answers |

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
2. Shared kills: the party's tag, loot, quest credit, and experience.
3. Chat on the Shard: say, party, and Shard, the chat window, the limits, the
   chat mute, and the chat workload of the stress tool.
4. SocialService: the process, the ticket, the connection, the social heartbeat,
   friends, blocking, and presence.
5. Private messages.
6. Invitations to another Shard, and friends in the Shard list.

## Deferred Work

- Guilds with their chat. SocialService owns their members and ranks, while a
  guild bank would be item custody and belongs to GameService.
- Channels across Shards, such as trade or a language.
- Raids, or parties of more than five.
- Loot rules such as round robin or a roll for an item.
- Sharing a quest with the party.
- Party members on a map, once a map exists.
- Reporting a player, with the messages that the report is about.
- A word filter.
- More than one SocialService instance, which needs a way to pass messages
  between them, such as Redis.

## Open Questions

- Does a party that shares its loot first come, first served need a roll for
  rare items from the start?
- Should say show as a speech bubble over the character as well?
- May a character write on the Shard channel from level 1, or does a minimum
  level keep spam accounts out?
- What does a party mean for the hostile flag, once it exists: does a member
  share the crime of another?
