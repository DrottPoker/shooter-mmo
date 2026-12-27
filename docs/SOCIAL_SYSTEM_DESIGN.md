# Social System Design

This document is the source of truth for how players play and talk together:
parties, Shard chat, friends, presence, private messages, blocking, reports
and invitations between Shards. It also names the process responsible for
each part. The base kill rules are in
[Mobs And Encounters](GAME_DESIGN.md#mobs-and-encounters), the corpse rules
are in
[Mob Corpse Lifecycle](INVENTORY_AND_DEATH_LOOT_DESIGN.md#mob-corpse-lifecycle),
and quest credit is in
[Quest System Design](QUEST_SYSTEM_DESIGN.md#objective-kinds).

## Status

See [First Slices](#first-slices) for implemented features and the
remaining reporting work. [Decisions](#decisions) are settled. Values in
**Proposed** sections are starting points for playtests.

## Goals

- The whole game on a Shard works while SocialService is down: fighting, loot,
  quests, parties, and every chat channel of the Shard.
- Friends and private messages work across Shards, and they stay online when a
  SimulationWorker restarts.
- Party members can see who needs healing. Healers earn rewards for keeping
  others alive.
- Strangers can fight together without racing to loot a Mob. Trust still
  matters in the wilderness, where anyone can loot a fallen player.
- Players control who can see them online, who can write to them and which
  conversations interrupt them. They can silence and report abuse.

## Decisions

1. What concerns only players on the same Shard belongs to the Shard's
   SimulationWorker. What crosses Shards or reaches a player who is offline
   belongs to SocialService.
2. A party lives on one Shard, in the memory of its worker. It is never
   stored, and a character that leaves the Shard for another leaves its party.
3. SimulationWorker and SocialService never talk to each other, and neither
   waits for the other. The worker knows GameService only, and SocialService
   DirectoryService only.
4. SocialService is a process of its own with a database of its own. It never
   reads a table of another service, and it decides nothing in the simulation or
   the economy.
5. Clients reach SocialService over a WebSocket with TLS (WSS), beside HTTPS to
   DirectoryService and GameService and UDP to the worker.

## Who Owns What

| Part | Owns |
| --- | --- |
| SimulationWorker | Parties, shared kills, loot allocation, Shard chat, rate limits, delivery filters and recent Shard messages for reports |
| SocialService | Friends, requests, blocks, presence and privacy, conversations, receipts, private message evidence, invitations between Shards and later guilds |
| DirectoryService | Account sessions, character names, social tickets, the Shard block filter copy and chat mutes. It is the only service that SocialService talks to |
| GameService | Shard placement and join tickets, durable rewards, (planned) moderation cases, and what [the directory tells it](GAME_SERVICE_MODULES.md#the-directory-seam) about mutes and filters |
| Unity client | Party frames, loot choices, chat and speech bubbles, privacy controls, notifications and the report form |

A party is gameplay: it decides who may loot, who gets experience, and who may
be attacked. The worker already decides all three in its own memory, so a party
beside them is never out of date and needs no second process to agree.

Two things are given up for this. A party cannot span Shards, which costs
little, because its members could not fight together anyway. And a party ends
when its worker restarts.

## Parties

### Members And Invitations

**Implemented**

- A party has 2 to 4 members. The first accepted invitation creates it, with
  the inviting character as its leader, and it ends when fewer than two
  characters hold a seat.
- Use `Invite to party` on a visible player in the right-click world menu.
  Once an invitation arrives the two players may move apart. Invitations
  by name and `/invite` are deferred.
- A player without a party and a party's leader can invite. An invitation
  lasts 60 seconds. A character that is already in a party cannot be invited,
  and the inviting player is told so. Each recipient can have one pending
  invitation. The worker checks leadership and capacity again on acceptance.
  An offer never reserves a seat. Disconnecting or giving up leadership
  cancels outstanding invitations.
- The invited player gets a notice with `Accept` and `Decline`, never a dialog
  that takes the keyboard in a fight.
- The leader can remove a member and hand the lead to another member. Every
  member can leave at any time, also in combat.

### Keeping A Seat

**Implemented**

- A member whose connection ended keeps its seat, whether it left the World, lost the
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

**Implemented**

- When the first damaging hit tags a Mob, the worker records the character ids
  holding seats in the tagger's party, or just the tagger when playing alone.
  That list stays with the tag until the Mob dies or resets. Joining later
  counts from the next tag. Leaving, removal and disbanding cannot take a
  character off the list.
- At death the worker credits each listed character in the World on that Shard
  within the [kill credit range](../content/README.md#combat-rules), even if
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
  The worker claims each Gold share automatically with kill credit. GameService
  applies the share once under the
  [currency rules](INVENTORY_AND_DEATH_LOOT_DESIGN.md#character-currency).
  If the whole share would exceed the balance limit, XP and quest progress
  still count and the wallet stays unchanged.
- The worker opens the corpse for looting once all its rolls close. The
  lifetime starts then. No current tagged Mob drops Gold or rare items.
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

The last column assumes the same Mobs and ignores rounding. Playtest actual
XP per player per hour at comparable levels and gear, including travel and
respawn waits. Compare solo play with groups of two to four, including a tank
and a healer, on ordinary Mobs and on tougher encounters before tuning the
bonus.

#### World Bosses

For a boss with [contributor credit](GAME_DESIGN.md#mobs-and-encounters),
a player contributes by damaging the boss
or by restoring missing health to another player who has already damaged it
in this fight. Healing a full health target or merely sharing a party gives
no credit. A reset clears both kinds of contribution.

The same range check at death applies to everyone, grouped or solo. Even a
player who both deals damage and heals earns exactly one kill credit and one
personal loot roll. Each contributor gets their full individual XP. Party
loot and XP sharing apply only to tagged Mobs.

### Fighting Beside Each Other

**Implemented**

- Members of one party cannot attack each other, whatever the Shard's rule set
  allows. A click on a member selects it.
- A friendly ability reaches a character that the caster may not attack, as
  [Ability System Design](ABILITY_SYSTEM_DESIGN.md#requirements) describes. A
  party therefore makes healing another player possible on a Shard with player
  versus player.
- Leaving, removal and disbanding restore the Shard's normal combat rules
  immediately. Protection after leaving is deferred.
- A player corpse stays full loot for everyone, members included.

**Proposed**

- Under the [hostile flag](GAME_DESIGN.md#hostile-flag) rules, a player shares
  responsibility for a party member's unlawful attack only by actively helping
  in that fight. Attacking the victim or restoring the aggressor's health
  during the attack counts. Joining the party, standing nearby or healing
  after the fight carries no penalty.

### Party Frames

**Implemented**

- A frame per other member shows its name, level, health, and mana, and
  whether it is dead or disconnected. A crown marks the leader.
- The frames show every member on the Shard, however far away. The worker sends
  membership and connection changes immediately. It samples level and
  vitals twice a second and sends an update only when a value changes.
- A click on a frame selects the member as the
  [target](ABILITY_SYSTEM_DESIGN.md#the-target), so a healer can work from the
  frames. A member that the client does not see cannot be selected.

## Chat On The Shard

### Channels

**Implemented**

| Channel | Reaches | Written with |
| --- | --- | --- |
| Say | Characters within 30 m in the same place | `/say` or `/s` |
| Party | Every connected member of the party | `/party` or `/p` |
| Shard | Every player on the Shard | `/shard` |

The Shard channel has the name of the Shard in the chat window. It is never
called world chat, because several Shards run the same
[World](PROJECT_ARCHITECTURE.md#canonical-terminology).

- Players see messages from the time they join. The worker keeps a short
  window in memory for [reports](#reporting-a-message). Players cannot browse
  that window or replay it on reconnect.
- A dead character can write. A body without a player neither writes nor
  receives.
- The sender sees its own message when the worker sends it out, at the same
  place in the order as everyone else.

### Limits

**Implemented**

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
- One message on the Shard channel goes to as many as 1,000 players at the
  [Scale Target](PROJECT_ARCHITECTURE.md#scale-target). The worker encodes it
  once and spreads the sends over ticks within a budget, so a burst of chat
  never takes a tick from the simulation. When the queue is full, new messages
  on the Shard channel are refused while say and party chat go on.
- The [chat workload](STACK_STRESS_TESTING.md#chat-workload) measures delivery
  under load. The limits remain tuning points.

### Text Rules

- A message is plain text on one line. The server trims it, normalizes it to
  Unicode form C, and refuses an empty one and one with control characters.
- The client draws player text without rich text, so a message cannot change
  its color or size, draw a sprite, or imitate a message of the game.
- A name in the chat window always comes from the server, never from the text.

### The Chat Window

**Implemented**

[Shard Chat](GAME_FEATURES.md#shard-chat) describes the controls, channel
filters and speech bubbles.

- A message has one color per channel. Say bubbles and chat lines share
  the same delivery, filters and blocks.
- A right-click on a message offers `Invite to party` for the usual visible
  target and `Silence for this session`. The latter hides future messages and
  invitations from that account for the simulation session, including a
  reconnect. `Unsilence all` clears the filter. The limit is 200 accounts.
  A message must still be in the worker's evidence window to silence its
  sender. The client never receives the sender's account id.
- The [Social window](GAME_FEATURES.md#social-window) supports friend
  requests, blocks and [private messages](GAME_FEATURES.md#private-messages).
  [Reporting](#reporting-a-message) is planned.

## Friends And Private Messages

### Friends

**Implemented**

- Friendship is between accounts. A player adds a friend by the name of any of
  its characters, which is unique across the game, and the other player accepts
  or declines.
- The request explains that friends can see the character the player is
  using, subject to [presence and privacy](#presence-and-privacy).
- A request is open for 30 days. An account has at most 200 friends and 50 open
  requests that it sent. Up to 200 incoming requests can wait for an answer.

### Presence And Privacy

**Implemented**

Only friends see account presence. The friends list shows each confirmed
Shard. The Shard list groups friends by that same location. SocialService
applies the same visibility rules in both lists, notifications and invitations.
A block takes precedence over every preference.

| Status | What a friend sees |
| --- | --- |
| Online | The player is connected while the location is being confirmed. |
| In World | The current character and Shard confirmed by DirectoryService. |
| Character Select | The player is choosing a character. |
| Away | The player is idle. Activity clears the status. |
| Do Not Disturb | The player wants quiet. Messages still arrive and count as unread, but social alerts are silent. |
| Invisible | The same view as Offline, with no change to the last visible time while hidden. |
| Offline | The player has no social connection. Friends see when they were last visible. |

- SocialService loads the account's visibility preference before announcing
  a connection. Invisible hides the character, Shard, activity and sign-in
  notices, including on reconnect. A friend can still leave an offline
  message. No delivery or read receipt reveals activity while hidden.
- The player can set Do Not Disturb or Invisible. Otherwise the client
  signals Away on inactivity and clears it on return. Away and Do Not
  Disturb leave the confirmed location visible to friends.
- Visibility affects social discovery. A character remains visible in the
  World and in its party. Sending a message identifies the sender.

### Blocking

**Implemented**

- Blocking is between accounts too, so another character does not get around
  it. An account blocks at most 200 others.
- Blocking ends a friendship, hides presence both ways and stops friend
  requests, private messages and Shard invitations. A blocked request gets the same answer as an unknown name.
- On the Shard the worker checks the sender's account against each recipient's
  filter before sending chat or a party invitation. This covers queued sends
  and characters created after the block. The sender gets no indication that
  delivery was suppressed.
- The client sees the name it blocked and an opaque reference for unblocking.
  It never receives the account's character list or a shared identifier on
  messages that would link those characters.
- SocialService owns the block list. On each change it sends DirectoryService a
  versioned copy of the blocked account ids for that recipient. DirectoryService
  keeps the latest copy across restarts and hands it to the Shard Group of the player,
  whose GameService supplies it to the worker at join and on changes through the
  [answers to its registry heartbeat](SERVICE_FEATURES.md#session-changes). Older revisions
  cannot overwrite newer ones. When the social database went back in time, the
  directory has a newer revision than SocialService. The next connection of the player
  then raises the revision past it and publishes the filter again.
- A player can silence an account for the current session even while
  SocialService is down. Choosing `Block` in the World also silences that
  local sender immediately through recent delivery evidence or a matching
  online character name. This temporary silence covers the next filter or
  45 seconds. The permanent filter lasts until an explicit unblock reaches
  the worker. A separate session silence still lasts for that session.
- A permanent block stays pending until SocialService has saved it and
  DirectoryService has acknowledged the copy. SocialService retries unconfirmed
  changes after an outage, including an empty list after the last unblock.
  Previously confirmed blocks stay in force on a fresh login.
- DirectoryService says with each connection which copy it has. When its database went
  back to before a confirmed change, SocialService sends the change again.

### Private Messages

**Implemented**

- The recipient chooses between `Everyone` and `Friends only` (default). Under
  `Everyone`, a stranger can write only to the named character while that
  character is online and visible. A refusal never reveals another character
  on the account. Only friends can leave offline messages.
- Friends share one conversation across characters. Conversations between
  strangers stay specific to the two characters to keep other names private.
  SocialService verifies the sender's name against the account. At character
  select the sender chooses which of their characters to write as. A change
  in friendship never merges old conversations or reveals extra names.
  An old thread stays readable. Start a new conversation after the scope
  changes. A reused character name cannot take over an earlier thread.
- The player can mute a conversation without blocking its sender. Muting
  suppresses notifications and keeps the history and unread count intact.
- SocialService keeps messages for 30 days. Conversation history loads in
  pages, newest first. Each conversation shows its own unread count, which
  excludes expired messages. Opening one conversation leaves the others
  alone.
- Each message follows the [text rules](#text-rules) and holds at most 500
  characters. The limit is 1 message per second with a burst of 5, and at
  most 10 different strangers per hour.

#### Message Receipts

| State | When it advances |
| --- | --- |
| Sent | SocialService commits the message and returns its server id. |
| Delivered | The recipient's client acknowledges receipt of the message. |
| Read | The recipient opens the conversation and the client acknowledges the messages displayed. |

The client reuses its send id on retry. SocialService deduplicates by sender
account and send id. A retry returns the original result. Reusing the id for
another recipient or different text fails. Only acknowledged messages
advance. Fetching the newest page leaves older unread messages unread.
Reconnecting cannot undo a receipt. A notification alone cannot mark a
message as read. [Privacy](#presence-and-privacy) governs which receipts the
sender sees. A receipt acknowledged while hidden or blocked stays private.
A later acknowledgement of a higher state while visible can publish that
new state. A conversation mute removes its badge from the launcher and
leaves its unread count in Messages.

### Invitation To A Shard

**Implemented**

A Shard invitation is a shortcut to ordinary [placement](SERVICE_FEATURES.md#shard-discovery-and-placement).
It never reserves capacity, changes the order of admission or creates a party.

1. A player in a World invites a visible friend on another Shard or at
   Character Select. SocialService checks both connections, the friendship,
   visibility and both sessions with DirectoryService. The destination comes
   from the inviter's confirmed character and Shard.
2. The recipient can decline or accept once within 60 seconds. Each account
   can send up to six invitations per minute, at most one to each friend.
   Up to eight offers can wait on a connection. Offers disappear on
   disconnect, loss of confirmed presence, a block, a change of inviter or
   destination, or when the players are already on the same Shard.
3. Acceptance repeats the checks. Only a confirmed acceptance starts the
   normal leave. The [body stays](GAME_DESIGN.md#the-body-that-stays)
   under the usual rules. The player can cancel the automatic join at
   Character Select. Leaving still takes effect.
4. The client refreshes the Shards and tries the exact destination once
   with the selected character when the body timer permits. GameService
   enforces compatibility, capacity and the
   [one-session rule](GAME_DESIGN.md#account-and-character-rules).
   Another player can take the last place at any time before the ordinary
   join. If the Shard is full or unavailable, or combat delays departure,
   the player stays at Character Select with the normal manual choices.
   There is no queue, automatic retry or fallback to another Shard.

## SocialService

SocialService is an ASP.NET Core process, `src/Server/SocialService`, that runs
as [one or more instances](#several-instances). It shares the configuration and
container probe in Server.Common
and the migration runner and PostgreSQL probe in GameService.Platform.
See [Social API](SERVICE_FEATURES.md#social-api) for the contract.

### Connecting

1. The client asks DirectoryService for a social ticket with its account session.
   The ticket works once and for 30 seconds, and DirectoryService stores only its
   hash.
2. The client opens the WebSocket and sends the ticket as its first message,
   never in the address, where a proxy would log it.
3. SocialService consumes the ticket at DirectoryService with service credentials of
   its own and learns the account, the account session, the names of its
   characters, and its chat mute.
4. On login and reconnect the client replaces its social state with a fresh
   snapshot of preferences, friends, visible presence, requests and blocks.
   Subsequent updates carry changes only. Conversation history and receipts
   belong to [private messages](#private-messages).

An account has one connection, and a newer one replaces the older. The client
connects after the login and stays connected at character select and in the
World. The messages are JSON with a contract version in the first one. A client
whose version does not fit plays without social features instead of being kept
out of the game.

### Keeping Up With DirectoryService

**Implemented**

SocialService hears about changes instead of asking about every connection.
Every 2 seconds it sends one request for all of them, which confirms the
[account changes](SERVICE_FEATURES.md#social-api) that it handled and brings the
ones that remain, together with the Shards whose worker answers.

- A change names an account whose login, place in the World or chat mute
  changed. SocialService then checks that connection at once: DirectoryService
  returns session validity, location and chat mute. A refusal closes the
  connection. So a login elsewhere, a mute and a friend who enters a Shard take
  effect within a few seconds. Only DirectoryService confirms the character and
  Shard.
- The change is confirmed only after its check was answered. A change that was
  missed, also over a restart of either service, comes with the next request.
- An answer names at most 1,000 changes. After a full one the next request goes
  as soon as some of its changes are confirmed and not at the next interval, so
  the restart of a whole region is worked off in seconds.
- A character is shown in its Shard only while that Shard is among the ones
  that answer, so a crashed worker's players leave the lists without a check
  of each one.
- Every connection is also checked soon after it opens, since a change just
  before found nobody to tell, and then about every 10 minutes. That regular
  check finds the one thing that nobody announces, an account session whose
  time ran out while its player is outside the World.
- Checks go in batches of at most 250 sessions with a cap on concurrent
  requests. A join or leave hint from the client can bring one forward.
  Repeated hints coalesce.
- An answer that was not full vouches for every connection without an open
  change. When none comes for 15 seconds, locations become unknown: friends see no
  stale Shard or invitation option, and visible accounts show as Online.
  Invisible and blocked accounts stay hidden.
- If DirectoryService stops answering, each connection has 45 seconds from the
  moment it was last vouched for, initially its ticket. The last known mute
  still applies. Failed retries never extend the deadline. SocialService closes
  each unverified connection at its deadline and requires a fresh ticket.

None of this extends the
[account session](SERVICE_FEATURES.md#account-session-lifetime).
DirectoryService needs no address for SocialService.

### Several Instances

**Implemented**. A player notices no difference between one and several
instances. One is the default. The [local
stack](LOCAL_DEVELOPMENT.md#two-socialservice-instances) and the
[production-like stack](DEPLOYMENT.md#two-socialservice-instances) start two when
asked.

#### How Accounts Are Divided

Any instance takes any account, and an account belongs to the instance that it
is connected to. The proxy sends a new connection to the ready instance with
the fewest. A client whose connection breaks asks for a new ticket and connects
again, as today, and may reach another instance.

The instances meet only in SocialService's own database. They have no
addresses of each other and no connection between them, so two instances that
both work cannot lose each other. An instance that reaches its database and
DirectoryService does everything that a single one does.

| Table | Holds |
| --- | --- |
| `instances` | The running instances, a counter that each one raises every 2 seconds, and whether it hears from DirectoryService |
| `connections` | One row per connected account: its instance, a connection id, the account session, the ticket generation, the client's version, whether it is away, and the place that DirectoryService last answered |
| `notes` | What an instance has to look at: the kind of change and the accounts |
| `shard_offers` | The Shard invitations of the last 60 seconds, open and closed |

#### Notes Between Instances

A note says that something changed and never what. The instance that reads it
looks up what is true now. A repeated, late or reordered note is therefore
harmless, and a note cannot reveal anything: the lookup returns an invisible
account as offline. Notes go only to other instances, so a single one writes
none. Each instance reads its notes about ten times per second and deletes
exactly those that it handled. A note about contacts stays visible until then,
so the reader remembers which ones it acted on.

| Kind | Written when | Goes to | The reader |
| --- | --- | --- | --- |
| Presence | Accounts connected, left, moved, turned away, or changed visibility | Every other instance, one note for all accounts of the last 100 ms | Looks up the accounts that a friend here watches, and closes a connection here that is no longer its account's current one |
| Contacts | A request, friendship or block changed, or a block filter was confirmed | The instance of each account | Loads the account's contacts again |
| Inbox, Receipts | A private message or a receipt was stored | The instance of the account | Tells the client to ask again |
| Check | DirectoryService named a change of the account | The instance of the account | Checks the session, as [below](#the-change-feed-with-several-instances) |
| Offer | A Shard invitation was made | The instance of the recipient | Loads that invitation |

A kind that an instance does not know, from a newer release beside it, counts as
every kind for its accounts.

A note must not miss an account that connects at the same moment:

1. **Everything but presence locks its accounts.** The transaction locks their
   `preferences` rows in account id order, in a statement of its own, and then
   checks, changes and writes the notes. Connecting takes the same lock. So a
   message is stored either before the recipient connects, whose inbox then has
   it, or after, and then the note finds the connection.
2. **Presence is saved first and told second.** The new presence is committed,
   and only then the note is written to every instance. A new connection is
   registered first and reads the presence of its friends second. One of the
   two always sees the other.

Every transaction of a player's command also checks, after its lock, that
`connections` still names the connection that sent it. A replaced connection
that wakes up late can change nothing. `preferences` is always locked before
`connections`, and that before anything else. No database lock is held while
SocialService waits for DirectoryService. What was checked before such a wait is
checked again in the transaction after it.

#### Presence Across Instances

Friends on the same instance see a change at once. For the others an instance
saves its changed accounts about ten times per second, at most 1,000 in one
statement, so a change reaches them within about a quarter of a second.

- A new connection is known in memory first and sends nothing. Then it is
  registered in the database, loads its contacts and reads their presence, and
  only then its client gets the snapshot. A Contacts note that arrives in
  between starts the loading over.
- One look at the database at a time per instance reads remote presence, for
  every account that waits, so an older answer never overwrites a newer one. An
  account that changes during a look waits for the next one. The reader of notes
  waits only for what was asked before it began, so a rush of new connections
  cannot keep it from the next notes.
- A connection here counts before a remote one. When it ends, the account is
  looked up again.
- A load of a player's contacts that a newer choice overtakes starts over. It
  never shows a player who has just turned invisible.
- The reader looks for new Contacts notes after it has read presence and before
  it shows any. Nothing that a player does after a block reaches the blocked
  friend. The friend's list loses the row within about a quarter of a second.
- What concerns many players at once is not written per player. A Shard that
  stops answering is known to every instance from DirectoryService, and an
  instance that hears nothing says so in its own row.
- Once a minute, spread out, each instance compares its connections with their
  rows and looks up its remote friends again. A hint that was lost in a crash
  heals within a minute.

#### One Connection Per Account

`connections` has the account as its key. Connecting replaces the row only when
the ticket generation is newer. The older connection closes when its instance
reads the Presence note, and its late end finds a row with another connection id
and changes nothing. A client may send the same private message again on its
new connection while the old one still handles it. The send id is looked up
again under the lock, so the message is stored once and both get that answer.

#### The Change Feed With Several Instances

Every instance asks DirectoryService every 2 seconds for
[changes](#keeping-up-with-directoryservice). The contract with DirectoryService
stays as it is, and no instance is a leader. The instance looks up every named account in
`connections` first, and confirms nothing while it cannot.

- A change of an account that is connected here is checked and then confirmed.
- A change of an account on another instance is confirmed once a Check note to
  that instance is stored. The reader ignores the revision that it handled last,
  since it usually hears of the change itself too.
- A change of an account without a connection is confirmed at once. A new
  connection makes a check of its own after it is registered.

So an instance that hangs, or that has lost only DirectoryService, cannot fill
the answers of the others with changes that nobody confirms. An answer vouches
for the connections of an instance only after a read of its Check notes that
began after the answer: another instance may have confirmed a change that now
waits as a note. That read and the counter have database connections of their
own, so presence cannot delay them.

#### When An Instance Or A Line Fails

| What happens | Effect |
| --- | --- |
| An instance stops for a release | It reports `stopping`, waits until the proxy has seen it, and closes its connections spread over up to 5 seconds. The clients reconnect to the others |
| An instance crashes | Its clients reconnect to the others within seconds. An instance that has itself seen the counter stand still for 15 seconds marks it as dead, removes its connections and tells the others |
| An instance hangs and returns | It finds its row dead, missing or changed, closes every connection and starts over under a new id |
| An instance loses the database | It is not ready, so the proxy avoids it. After 15 seconds it shows friends on other instances as offline. After 45 seconds nobody has vouched for its connections, and it closes them |
| An instance loses DirectoryService | It is not ready after 10 seconds. Locations of its players become unknown after 15, and it closes the connections after 45. Players on the other instances notice nothing else |
| The database is gone | No social features on any instance. When it returns, each instance raises its own counter before it judges another |

Any instance may continue a cleanup that another one began. It runs apart from
the counter, so a long one never makes a healthy instance look dead. The row of
the dead instance goes last, and once a minute connections and notes of an
unknown instance are removed the same way. `last_visible` becomes the last sign
of life of the instance, and stays untouched for an invisible account.

A message is confirmed to the sender only after it is stored together with its
note. None of these failures loses or doubles one.

#### Limits

- The limits of messages, strangers and Shard invitations are counted in the
  database and are the same with any number of instances. A closed invitation
  keeps its row for its 60 seconds, so it still counts.
- The limits on commands and name lookups per minute are counted by each
  instance. An account has one connection, so it can only gain by reconnecting,
  which needs a new ticket from DirectoryService each time.
- Every instance publishes block filters and removes expired rows. Both can be
  repeated without harm. Once a minute an instance deletes old messages, 10,000 at a time,
  until none is left or 40 seconds have passed. Then it logs a warning, because messages
  may be coming faster than they are deleted.
- Every instance shares one database. Presence costs one row per change, and
  its notes depend on the number of instances and not of players. Private
  messages are the larger part of the work, and they are the same with any
  number of instances.

#### Alternatives

| Alternative | Why not |
| --- | --- |
| Redis to pass messages | One more service that can fail between two instances. It can lose a message without a trace, so the database would still be needed to find what was missed |
| `LISTEN` and `NOTIFY` in PostgreSQL | It saves about 50 ms, but a listener that lost its connection misses everything until it returns, so the notes are needed anyway. Every notifying commit also takes one lock for the whole server |
| Direct connections between the instances | They need addresses and credentials of each other, and two instances that both work can lose each other |
| Dividing accounts by a hash of the id | Friends are still on different instances. The ticket is in the first message, where the proxy cannot see it, so it needs a new client, and every change in the number of instances moves accounts |
| Presence notes only to the instances of the friends | A search for the friends of every changed account, and one note per account and instance instead of one per 100 ms |
| One leader that reads the change feed | Needs an election and a takeover, for a request that costs almost nothing every 2 seconds |
| Changes per instance in DirectoryService | It would have to know every instance and when one is gone for good |
### Slow Connections And Load Tests

**Implemented** queue rules, a [cross-Shard workload](STACK_STRESS_TESTING.md#private-message-workload)
and a [WebSocket benchmark](STACK_STRESS_TESTING.md#socialservice-websocket-benchmark).
Full-stack capacity testing remains planned.

- Send a presence update only when the view allowed for that friend changes.
  Keep just the latest pending state for each friend. Recheck visibility
  before sending so a queued update cannot undo a block or reveal a location.
  The writer tracks changed friendship ids and projects them from live
  state. A new roster or a change to the set of Shard offers requires a
  full comparison so that the client also receives removals.
- Bound each connection's outgoing queue by message count and bytes. If
  combining updates cannot make room, disconnect that slow client. On
  reconnect the snapshot and stored messages restore its state. A slow
  reader cannot stall delivery to other players.
- Size SocialService for all Shards together. At the
  [scale target](PROJECT_ARCHITECTURE.md#scale-target), ten full Shards mean
  10,000 connections, plus players at character select, whose changes come in
  one request every 2 seconds.
  Exercise one instance with increasing populations, busy friend lists,
  private messages, slow readers, simultaneous reconnects and DirectoryService
  outages.
- Measure session check delays, message delivery time, queue sizes, memory and
  database load. Check that healthy sessions are verified on time, retries
  do not duplicate messages, and gameplay stays within the
  [quality boundary](STACK_STRESS_TESTING.md#quality-boundary). Publish a
  capacity figure only for a workload that passes.

### Data

| Table | Holds |
| --- | --- |
| `contacts` | One account pair and the introduction names. Accepting replaces the request expiry with a friendship start time. |
| `blocks` | Opaque reference, owner, target and name at the time of the block |
| `preferences` | Visibility, last visible time, filter revisions, private audience and next send time |
| `conversations` | Sorted account pair, optional corresponding character ids, labels, mute for each side and latest position |
| `private_messages` | Server and client ids, routing and author, text, send time and private and published receipt states |
| `instances`, `connections`, `notes`, `shard_offers` | What [several instances](#how-accounts-are-divided) share while they run |

The `mailboxes` view selects each owner's side of the conversation. One
transaction locks both accounts, looks for the same send id, checks the
connection and the policy, spends the send quota, advances the thread, and
inserts the message with the note to the recipient's instance. Only a send that is
refused is looked up once more by itself, because an earlier copy may have been
stored before a block or a logout.
A failed insert rolls back all those writes. The database orders concurrent
sends by a sequence. Only opaque ids leave the service. History and unread
queries filter on the retention deadline even before the cleanup pass runs.

Accounts and characters are named by the ids of DirectoryService, without foreign
keys, because they live in another database. Names are asked from DirectoryService
and never owned here. The database is on the same PostgreSQL server with a user
of its own, and it has its own migrations, retention and backup. A bounded
connection pool limits its share of database connections. A failure of the
shared PostgreSQL server affects both services.

#### Locks And Statements

Before the database, each process lets one command at a time work with an account.
A message takes the locks of both accounts, always in the same order, and holds them
while it waits for a database connection. So every account has a lock of its own.
When 256 locks were shared by all, players with nothing in common waited for each other,
and in a rush a wait of milliseconds [grew to seconds](CAPACITY.md#what-was-tried).

`SocialStore.Connect` decides how the statements run, for every connection that
serves players:

- **Prepared, with one plan for all values.** Planning each time took more of the
  database than the statements themselves.
- **Row by row through an index.** PostgreSQL keeps a plan while the tables grow. One that was
  made in the first minutes of a new database read every message for each inbox later on, until
  the statistics were renewed. Reading a whole table, or all of an index to join it, is
  therefore the last resort.
- **A player's statement must not use the index of send times.** Nearly every message is younger
  than 30 days, so that index answers with all of them. The statements add the 30 days to
  the send time, which that index cannot answer. Only the cleanup compares the time itself.
  The limit of strangers per hour hides its time in a subquery, so that PostgreSQL never
  takes the last hour for an empty one.
- **Nothing is reset** when a connection goes back to the pool, so a statement must not
  leave a setting or a session lock behind. The start uses a connection of its own.

A new statement must follow these rules. A test makes the plans while the tables are nearly
empty, fills them and counts the rows that sending, reading and confirming messages, loading
contacts and looking up friends then read.

## SimulationWorker

- Parties and chat are realtime features of their own, registered as
  [Registering A Realtime Feature](PROJECT_ARCHITECTURE.md#registering-a-realtime-feature)
  describes. Their state stays on the loop thread. Invitations, chat delivery
  and loot choices use local state, so they need no service call per action.
- Extend the existing [Social family](REALTIME_PROTOCOL.md#parties) with
  chat and reports. Its own reliable ordered channel
  keeps a lost packet or a burst of chat from holding up combat or items.
- Party state names each member's character id and current entity id. The
  worker tells each viewer separately whether a tag includes their character,
  since the party can change during the fight.
- The worker retains the party's loot rotation until its last tag and roll
  end, even if the party disbands. It accepts choices by character and roll
  id, then groups the assigned entries and quest drops by owner under one
  loot group. Both live and durable corpses enforce that ownership on every
  claim. Retries reuse the outcome and grant id.
- A kill credit carries the number of characters sharing the kill, fixed at
  death. GameService applies the split in the transaction that grants the
  experience. Each boss contributor receives an individual credit.

## Moderation

- A chat mute belongs to the account in DirectoryService, with an end time and a
  reason code. The worker gets it with the join and as a
  [session change](SERVICE_FEATURES.md#session-changes), and SocialService with
  the ticket and [as a change](#keeping-up-with-directoryservice), so one mute covers
  every channel. A muted player can still read and play, and sees until when the
  mute lasts.
- A [command of DirectoryService](SERVICE_FEATURES.md#social-api) sets and lifts a mute until
  there is an admin screen.

### Reporting A Message

**Proposed**

Reporting is required before public launch. A player selects `Report` on a
message, chooses a reason and can block the sender immediately. A block
does not depend on a report succeeding.

- The client submits the server message id and reason. The service that
  delivered the message verifies that the reporting account received it
  and supplies the sender, time, channel and original text.
- SimulationWorker gives every Say, party and Shard message a unique id.
  It keeps the text and actual recipients after filtering in memory for up
  to 5 minutes. Limits on entries and bytes can evict older messages sooner.
  A restart clears the window. SocialService checks private messages against
  the recipient's retained conversation.
- Each service sends GameService the verified message and a short excerpt
  from the same channel or conversation. The excerpt includes only messages
  the reporter could see. GameService stores the case separately from chat
  history. Only authorized reviewers can read the evidence. Access is
  audited and case text expires 30 days after submission.
- GameService confirms a report once stored. Retries for the same reporter
  and message return the same case. If the evidence has expired or the
  service is unavailable the player sees why the report could not be filed.
  A report alone never mutes a player.

## When A Part Is Down

These are the current failure modes. [Reporting](#reporting-a-message)
remains a proposal.

| Down | Still works | Does not work |
| --- | --- | --- |
| SocialService | Parties, shared kills, all Shard channels, confirmed blocks and session silencing | Friends, presence, private messages, new invitations between Shards and permanent block changes. The client shows the outage and retries with a growing wait of up to 30 seconds. |
| SimulationWorker | Friends, the social connection and private messages | The affected Shard, its parties and chat. Friends lose the Shard location once the group reports the Shard as offline. |
| GameService | Parties, Shard chat and cached filters within the worker's [outage tolerance](SERVICE_FEATURES.md#gameservice-outage). The social connection, friends, private messages and name lookups go on, because they need DirectoryService only. | The Shards go offline in the friend list, so there are no Shard invitations, and changed filters reach the World late. |
| DirectoryService | Parties, Shard chat and cached filters. Connected friends can message during the [45 second grace period](#keeping-up-with-directoryservice). | New social connections, confirmed locations, Shard invitations, name lookups and Shard filter updates. Unverified social connections close at the deadline. |

A failure of SocialService never blocks a login, a join, or the client's start,
and no message about it covers the World.

## Security And Abuse Controls

- Clients send intents only. The worker and SocialService take the sender's
  account from the connection and verify character ownership on the server.
- Every text, name, list, and queue is bounded, and every intent has a rate
  limit on the server.
- No answer to a blocked player names the block.
- A name lookup answers only for a whole name and has a limit of its own, so it
  cannot be used to list the characters of the game.
- SocialService has service credentials of its own, which open only its routes at
  DirectoryService. If it is taken over, it can change no item, no character, and
  nothing in the World.
- Private messages and report evidence are personal data. Each service
  enforces its retention period, including after a backup restore. Message
  text stays out of logs, traces and metrics, including when a report fails.
- Metrics may name the channel and the outcome of a message, never an account, a
  character, or a party.

## First Slices

Each slice is playable by itself. The first three need no new process.

1. **Implemented**. Parties on the worker have invitations, seats, leadership,
   party frames and friendly targeting between members.
2. **Implemented**. Shared kills with protected credit, party loot, quest progress, experience
   and world boss credit for healers.
3. **Implemented**. Shard chat with channels, optional Say bubbles, account and character
   limits, session silencing, chat mutes and a chat workload for stress tests.
4. **Implemented**. SocialService with tickets, session checks, bounded queues, friends,
   account blocks, Shard filters, presence and privacy controls.
5. **Implemented**. Private conversations with history, receipts, notification preferences
   and load tests across Shards.
6. **Implemented**. Friends in the Shard list and invitations through normal admission.
7. Reporting and review for Shard and private messages before public launch.

## Deferred Work

- The next priorities are guilds, guild chat and Looking for Group.
  SocialService owns guild membership, ranks and group listings. A group
  forms on its Shard through normal party invitations. Guild banks, with their
  money and items, get a service and a database of their own, as
  [Rules For New Systems](SCALING_DESIGN.md#rules-for-new-systems) says.
- Custom channels across Shards, such as trade or language channels, follow.
- Guild alliances and social events come later.
- Raids, or parties of more than four.
- Sharing a quest with the party.
- Party members on a map, once a map exists.
- A word filter.
