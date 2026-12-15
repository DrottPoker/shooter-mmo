# Game Design

This document is the product source of truth: what the game is, its setting and
world, progression, movement, buildings and underground, combat, PvP and crime,
professions and economy,
UI principles, and the MVP with its slices. Item, inventory, currency, vendor,
and death rules are in
[Inventory And Death Loot Design](INVENTORY_AND_DEATH_LOOT_DESIGN.md), the
world actor model of NPCs, Mobs, and resource nodes is in
[NPC And Mob System Design](NPC_AND_MOB_SYSTEM_DESIGN.md), quests are in
[Quest System Design](QUEST_SYSTEM_DESIGN.md), and parties, chat, and friends
are in [Social System Design](SOCIAL_SYSTEM_DESIGN.md). What is implemented
is described from the player's side in [Game Features](GAME_FEATURES.md) and
from the server's side in [Service Features](SERVICE_FEATURES.md).

## Status

Implemented:

- Accounts with several characters, a body model and look chosen at character
  creation, and Shard selection with one active session per character.
- Click-to-move movement that wades through water and stops at deep water, the
  orbit camera, and the right-click world menu with Examine.
- [Buildings that open](#buildings-and-underground) when the character comes
  close, above the character's storey or the one it climbs to, with their walls
  cut on the camera's side.
- The item foundation: inventory, equipment, Bags, the Bank, Recovery Storage,
  insurance, carry weight, the death partition, and corpses.
- One currency, Gold, and one NPC vendor.
- Gathering from shared resource nodes: Mining Iron Veins with a pickaxe and
  Woodcutting Oak Trees with a Woodcutting Axe, without profession experience.
- Target-based auto attack with four weapons: the Training Shortbow (Ranged,
  spends arrows), the Iron Sword (Melee, one hand, and a second one in the off
  hand makes a [dual wielder](#dual-wield)), the Iron Greataxe (Melee, both
  hands), and the Oak Staff (Magic, spends mana). Attacks wind up per
  weapon family, equipment changes hold attacks briefly, health and mana
  regenerate out of combat, dead characters respawn, and player versus player
  follows the Shard's rule set. All damage is Normal.
- [Gear stats](#gear-stats): items carry stats, a character's stats are its
  base values plus its gear, and they decide every hit through Power, critical
  hits, dodging, blocking, Armor, Magic Defense, and Penetration. Items show
  their stats and their [Gear Power](#gear-power), and the Equipment window
  shows the character's.
- Mobs that patrol, detect players, chase, attack, and walk home past their
  leash, with loot, corpses, and respawn: the Feral Wolf and the Feral Alpha
  boss. The first player who damages a Mob tags it and alone may loot it,
  while the Feral Alpha gives every player who damaged it a loot roll of their
  own.
- A durable character level that gates equipment. Characters gain experience
  from Mob kills and quest rewards and level up, with an experience bar and a
  level-up on screen.
- Worn clothes, armor, weapons, and shields show on the body, and a gathering
  tool shows in the hands while it is used, as
  [Equipment Visuals Design](EQUIPMENT_VISUALS_DESIGN.md) describes.
- A character whose player leaves or loses the connection stays in the world
  for 20 seconds, longer while it is attacked, and its player resumes it by
  coming back in time, as
  [Logout And Disconnect Rules](#logout-and-disconnect-rules) describes.

Planned, as this document describes: abilities and the ability bar,
elemental damage and resistances, threat, healing abilities with Healing
Power, potions, food, and drinking, movement impairments, Movement Speed,
talents, an editor for Mob combat profiles, profession levels and crafting, the
other gathering professions, open-topped underground places and the transition
that leads there, tunnels whose ground above fades, gameplay rule areas with
their own body times, the hostile flag
and criminal reputation, achievements and the cloaks they reward, and player
trading. Quests have their own document,
[Quest System Design](QUEST_SYSTEM_DESIGN.md), with its own status, and so do
abilities, in [Ability System Design](ABILITY_SYSTEM_DESIGN.md), and parties,
chat, and friends, in [Social System Design](SOCIAL_SYSTEM_DESIGN.md). The status
of the whole project is in [Project Overview](PROJECT_OVERVIEW.md).

Each section says what of it is implemented. Its rules are grouped as
**Decided** product rules, **Proposed** baselines that fit the decisions and
still need prototypes and playtests before they are locked, and **Open**
questions. Numbers are starting values for tuning, not final balance.

## Core Decisions

| Area | Decision |
| --- | --- |
| Identity | A classless, profession and economy driven open-world MMORPG with safe cities and a dangerous full-loot wilderness |
| Setting | World of Warcraft style high fantasy; technology is a cultural trait of some peoples; fantasy weapons only |
| Races | Humans only for now |
| Progression | No classes; gear, perks, and talents form the build; one character level that only unlocks; every profession levels to 100 |
| Movement and camera | Click to move without visible tiles; a freely rotating camera with zoom |
| Buildings and underground | Real geometry in the seamless World; a building opens above the character's storey; underground places have no ceiling, are built of pieces whose walls are cut down toward the camera as a building's are, and lie in an underground area apart from the surface, reached through transitions |
| Combat | Target based, a blend of Old School RuneScape and RuneScape 3 without tiles or a tick feel; stand still to attack; the auto attack carries a fight and abilities are decisions on long cooldowns |
| Combat styles | Melee, Ranged, and Magic, open to everyone; gear stats, not armor types, decide what a character is strong and weak against |
| Combat resources | Mana and ammunition only; every ability has its own cooldown |
| Abilities | One target; an ability bar of ten slots and an action bar of ten slots for items; no player-made macros; as [Ability System Design](ABILITY_SYSTEM_DESIGN.md) describes |
| Damage types | Normal by default; Fire, Cold, Nature, and Shadow are situational and come from the weapon |
| Roles | Tank, damage, and healer come from the build and the threat system |
| PvP | The same numbers as PvE; about 10-20 seconds to kill in an even duel; loot is the reward, never experience |
| Death | Full loot with exceptions; death never costs experience |
| Professions | Five gathering and eight crafting professions; trading is a playstyle |
| Economy | NPC driven at first, player driven later |

## Vision And Identity

### Core Identity

The game is a classless, profession and economy driven, persistent open-world
MMORPG. It draws on RuneScape for its world, professions, and click-to-move
combat, on World of Warcraft for its city hubs, setting, dungeons, and roles,
and on full-loot games for the risk of the wilderness. It should feel like:

- A large persistent open world.
- Safe cities with NPCs, quests, banks, crafting, trade, and social systems.
- Classless character progression.
- Professions and the economy as progression pillars as important as combat.
- Third-person combat in a readable, stylized world.
- PvP as one path to progression, not the whole game.
- A wilderness that is a high-risk, high-reward area with full loot and social
  tension.

### Design Philosophy

> Civilization protects progression. Wilderness accelerates progression. Crime
> enables shortcuts, but creates long-term consequences.

The game must not become a kill-on-sight game. The wilderness is dangerous, but
players need reasons to cooperate, trade, escort, negotiate, hunt criminals, or
form temporary alliances. PvP creates risk and stories. The long-term glue of
the game is character progression, professions, crafting, the economy, social
systems, exploration, and decisions about risk and reward.

### Why Target-Based Combat

Aim-and-shoot combat leaves PvE without decisions: shooting a stationary boss
through magazine after magazine, or shooting ordinary Mobs, feels boring and
awkward. The goal is the RuneScape, World of Warcraft, and Final Fantasy
feeling, where the player is active, uses a few actions at the right moments,
and makes decisions, and where dungeons are deliberate encounters instead of a
stream of enemies. Combat and movement are therefore RuneScape-like, with a
smooth modern presentation: the feel is a blend of Old School RuneScape and
RuneScape 3, without tiles and without a clunky tick-based feel.

### The Game Loop

A player prepares in a safe city, leaves to gather, hunt, and quest, and takes
greater risks in the wilderness for rarer resources and better loot. An
encounter with another player can end in cooperation, flight, or a fight. The
player returns to a city, or as a criminal to an outlaw camp, to sell, craft,
bank, and progress. The first playable version of this loop is the
[MVP](#mvp).

## Setting

Implemented: the human base characters, fantasy items, and the first fantasy
models. The world map itself is not authored yet; the two development Worlds
are test maps, described in [Development Worlds](DEVELOPMENT_WORLDS.md).

### Decided

- The world is World of Warcraft style high fantasy with magic everywhere. Its
  base is medieval fantasy: castles, forests, taverns, and magic.
- Technology is cultural. Specific peoples, such as goblins, dwarves, and
  gnomes, build firearms and machines; the rest of the world does not. The
  "modern" feeling exists in pockets tied to those cultures.
- Magic and technology exist side by side without being treated as opposites.
- Weapons are fantasy weapons. Firearms are fantasy firearms, such as an
  improvised goblin pistol. Real-world firearm models such as an M4A1 or an
  AK-47 do not exist in this world.
- Art is stylized low to mid poly with exaggerated proportions, strong
  silhouettes, and clear colors, so characters and actors stay readable from a
  zoomed-out camera that turns freely. Models and textures lean toward fantasy
  instead of copying real objects. The style of everything follows the water:
  fantasy realism with a slightly cartoony touch, believable light and materials
  in clear colors, never photorealistic. The human base characters are the exception
  and stay realistic. The rules are in
  [Art Pipeline](ART_PIPELINE.md#art-direction-for-models-and-textures).
- Lakes, rivers, waterfalls, and the sea are stylized in the World of Warcraft
  way, with clear colors and visible foam, and must look very good. The look is
  implemented; its colors are adjustable per zone, so a zone can have darker
  water, as [Water Looks](ART_PIPELINE.md#water-looks) describes.
- Only humans are playable for now, with a male and a female body. Later races
  are fixed body types of their own, as
  [Equipment Visuals Design](EQUIPMENT_VISUALS_DESIGN.md#future-races-and-base-models)
  describes.

### Proposed

- The tone mixes epic threats with humor, for example goblin inventions that
  occasionally misfire.
- Each culture can own a city hub with its own style, professions, and weapon
  craft.

## World Structure

Implemented as the topology foundation: Worlds, Shards, global character data,
and one active session per character.

### Decided

- The game is one large persistent open world, not a set of extraction
  instances. Instances may exist later, but the main wilderness is a permanent
  explorable area.
- The World is the shared map and content. Players choose a Shard, a copy of
  the World's simulation that may have its own rule set. There are no realms.
- Accounts, characters, items, the Bank, currency, progression, professions,
  quest state, and reputation are global across every region and Shard, and so
  are the later marketplace, friends, guilds, and private messages.
- Live state belongs to one Shard: positions, combat, NPCs and Mobs, resource
  node charges, interactions, live corpses, encounters, local world events,
  loot containers in the world, and parties and the chat of the Shard.
- A character can play on every Shard, but only on one at a time, and switches
  only after it fully left its current Shard.
- The canonical terms and the topology are in
  [Project Architecture](PROJECT_ARCHITECTURE.md#topology-model). A Shard is
  never split into Zones or copied into Layers.
- Deep sea is the edge of the World map instead of walls. The sea reaches past
  the playable bounds to the horizon, and its deep water stops characters well
  before the bounds. Development World 2 tries this in its northwest corner.

## Progression And Roles

Implemented: the durable character level, which gates equipment through item
level requirements, and the levelling rules as tunable content, with every
value and formula in
[Progression Rules](../content/README.md#progression-rules). Every Mob carries
an experience percent and every quest an experience reward. GameService grants
experience for every credited Mob kill and for a quest turn-in, and levels the
character up, as
[Character Progression](GAME_SERVICE_MODULES.md#character-progression)
describes. The client shows it as
[Level And Experience](GAME_FEATURES.md#level-and-experience) describes.
Everything else in this section is planned.

### Decided

- There are no classes. Everyone has access to the same kinds of actions, and
  the build, made of gear, perks, and talents, decides the play style.
- Tank, damage, and healer roles come from the build, not from a class. Combat
  style (Melee, Ranged, or Magic) and role are separate choices: a tank can be a
  melee or a ranged build. Roles work through [Threat](#threat).
- Each character has one character level. Combat experience from Mobs, quests,
  and completed bosses and dungeons raises it.
- PvP kills give no experience. The reward for PvP is loot. This prevents kill
  trading between friends or between a player's own characters.
- Dying never costs experience. Full loot and the corpse are already the death
  penalty.
- The character level gives no stats by itself. It only unlocks things, and
  power comes from gear and the build. An item can require a character level,
  which stops a new character from equipping top-tier gear at once.
- Each character level grants one talent point. Talents form a large open
  talent library: points go into stats, perks, or other options, with no fixed
  path. Builds can differ completely at similar levels: one character puts its
  points into raw stats while another takes only perks.
- Talents have ranks with escalating cost. Rank 1 costs 1 point, rank 2 costs 2
  points, and so on up to rank 10. A talent at rank 10 costs 55 points in total,
  so every further point in the same talent gives less.
- Talents can be respecced for a fee at a city NPC. The fee grows with the
  number of spent talent points, which makes respecs a currency sink while still
  allowing mistakes to be corrected.
- There is no intended long-term level cap, and each level needs more
  experience than the one before. The first release uses a temporary cap of
  200, set as content, to observe how progression plays out before the cap is
  raised or removed. Experience stops at the cap: a character at the highest
  level gains none, and when the cap is raised everyone continues from the old
  cap with no stored experience.
- The time a level takes grows in a straight line, as in World of Warcraft
  Classic, instead of bending upward toward the end. A level needs as much
  experience as a number of Mobs of that level give, and that number grows by
  the same amount every level. The first values aim at about 170 hours of Mob
  kills alone to level 200. Every number is a first draft that is tuned in
  content, without a code change.
- A character keeps its level and the experience it has gathered inside that
  level, never a total. A change of the curve therefore never moves a level
  that a character already has.
- A Mob gives experience by its own level, times its own percent, which makes a
  boss worth more. The difference to the character's level does not decide the
  experience, because strength sits in gear: a character in strong gear fights
  Mobs above its level for more experience, and a character in weak gear
  fights Mobs below it and levels more slowly, but not for nothing.
- Wide rails around the character's level only stop abuse. A Mob far above the
  character counts as a Mob a fixed share of the character's level above it, so
  a low character cannot be carried through the levels. A Mob far below gives
  less and then nothing, so a high character cannot farm Mobs that cannot hurt
  it.
- Nothing scales with a character's strength: not Mobs, not quests, not loot.
  A Mob's level and values are fixed for every player.
- Gear is not made for a level. An item has its values and a level that a
  character needs to use it, and players choose what to invest in: after a
  loss, a high character may only afford weak gear. Rarity says how hard an
  item is to get and how sought-after it is, not how strong it is; a rare
  weapon can be weak and still valuable to collectors.
- A higher level gives a slight advantage through more talent points, as a
  reward for progress. Because a level gives no direct strength and talent ranks
  get more expensive, a well-played lower-level character, for example level 60,
  can still beat a level 90 character.
- Every profession has its own experience and level, independent of the
  character level and of other professions. The maximum profession level is
  100. Every character can learn and level every profession, with no limit on
  how many.

### Gear Stats

Implemented, except Movement Speed, which arrives with mounts: the stat
catalog and the stats on items exist in the item catalog, as
[Item Catalog Authoring](../content/items/README.md#authoring-contract)
describes, today's items carry the first values below, and an item's tooltip
lists its stats, as
[Player Inventory Foundation](GAME_FEATURES.md#player-inventory-foundation)
describes. The server gives every character the base values plus the stats of
the gear it wears, and every hit and heal uses them, as
[Combat](GAME_FEATURES.md#combat) describes with the values that hold. The
character window, the Equipment window, shows the character's stats with the
Armor and Magic Defense example, as
[Player Inventory Foundation](GAME_FEATURES.md#player-inventory-foundation)
describes. Gear gives a character its strength through stats.

#### Decided

- Stats are raw. An item says what it gives, such as +32 Health, and every stat
  does one thing. No base attribute, such as a stamina that becomes health, is
  converted into several effects behind the number.
- An item can carry any number of stats with free values. Which stats an item
  carries is its author's choice: no slot or material has a fixed set, and
  rarity multiplies nothing. A value may be negative.
- Stats are content. A stat catalog names every stat, says what it does, and
  holds its value per point for [Gear Power](#gear-power). Putting a stat on
  an item or changing a number needs no code change. A new kind of stat needs
  its effect coded once and is content after that.
- Every stat exists on every character with a base value, also when no gear
  carries it. A character's stats are its base values plus the sum of the gear
  it wears. Talents, potions, and food later add to the same stats. The server
  computes them and is the authority, and the client only shows them.
- The first stats, with the numbers the stat catalog starts with. The base is
  what a character has without gear, and the value is what one point counts
  for in [Gear Power](#gear-power):

  | Stat | One point gives | Base | Highest | Value |
  | --- | --- | --- | --- | --- |
  | Health | 1 maximum health | 50 | none | 1 |
  | Mana | 1 maximum mana | 100 | none | 0.5 |
  | Melee Power | 0.1 damage per second with Melee weapons | 0 | none | 2 |
  | Ranged Power | 0.1 damage per second with Ranged weapons | 0 | none | 2 |
  | Magic Power | 0.1 damage per second with Magic weapons | 0 | none | 2 |
  | Healing Power | Stronger healing, as [Healing](#healing) describes | 0 | none | 2 |
  | Critical Chance | 1 % chance that an attack is a critical hit, which deals 100 % more damage | 0 % | 40 % | 3 |
  | Armor | Less physical damage, which Melee and Ranged deal | 0 | none | 2 |
  | Magic Defense | Less magic damage | 0 | none | 2 |
  | Penetration | 1 of the target's Armor or Magic Defense does not count | 0 | none | 2 |
  | Block Chance | 1 % chance to block an incoming attack, which reduces it by 75 % | 0 % | 30 % | 2 |
  | Dodge Chance | 1 % chance to dodge an incoming attack, which then deals nothing | 0 % | 10 % | 3 |
  | Movement Speed | Faster walking; arrives later | | | |

  The damage stats follow the three [combat styles](#combat-styles), so a
  build commits to a style through its gear. Every number is a starting value
  in content.
- A Power stat adds damage per second, not a percentage. Ten points give 1
  damage per second with weapons of that style, spread over the weapon's attack
  interval, so a slow and a fast weapon gain the same from the same Power. With
  20 Melee Power, an Iron Sword that hits for 11-19 every 2.4 seconds hits for
  16-24. A point is then worth the same on every weapon, which a percentage
  would not give and which Gear Power as a sum needs.
- Armor is measured against the size of the hit. A physical hit loses the share
  Armor / (Armor + 4 x the hit), so Armor equal to the hit removes 20 % and
  Armor of four times the hit removes half. A hit of 100:

  | Armor | Removed | The hit becomes |
  | --- | --- | --- |
  | 50 | 11 % | 89 |
  | 100 | 20 % | 80 |
  | 200 | 33 % | 67 |
  | 400 | 50 % | 50 |
  | 800 | 67 % | 33 |

  So Armor protects well against attacks of its own class and little against a
  far stronger attacker, and it needs no highest value: a hit is never reduced
  to nothing. The hit that is measured is the damage after the attacker's Power
  and critical hit and before a block. A few heavy hits therefore pass Armor
  better than many light ones, and so does a critical hit. The factor 4 is one
  number in content that makes all Armor in the game weaker or stronger.
- Magic Defense works against magic damage as Armor works against physical
  damage.
- Penetration is one stat for both: it lowers the target's Armor when the
  attack is physical and its Magic Defense when the attack is magic, point for
  point and never below zero. A Mob can carry it too. The first items carry
  none.
- Only the chances have a highest value in the stat catalog, which a
  character's stat never passes however much gear carries it: Dodge Chance
  10 %, Block Chance 30 %, and Critical Chance 40 %, so no character becomes one
  that is never hit. Health, Mana, the Power stats, Armor, Magic Defense, and
  Penetration have none.
- Blocking needs no shield. Block Chance is a stat like the others and any
  item may carry it; shields are the items that usually do.
- An incoming attack is first dodged or not, then blocked or not, and then
  reduced by Armor or Magic Defense.
- Health regeneration and mana regeneration are not gear stats for now. Every
  character keeps the same regeneration, as
  [Health, Death, And Respawn](#health-death-and-respawn) describes.
- Movement Speed arrives later than the other stats, with mounts and with
  abilities that change how fast a character moves. No item carries it until
  then.
- Dodging and blocking work against every attack, also arrows and magic.
- A hit that is not dodged deals at least 1 damage.
- A Mob has the same stats as a character. Everything but its health and its
  damage is 0 until its author sets it, so the Mobs of today fight as before.
- The character window shows Armor and Magic Defense with an example, such as
  the share they remove from a hit of a given size, because the share depends
  on the hit.
- The first values of the items that exist today, with the Gear Power they
  give:

  | Item | Stats | Gear Power |
  | --- | --- | --- |
  | Leather Jerkin | +4 Armor, +10 Health | 18 |
  | Nasal Helm | +3 Armor, +5 Health | 11 |
  | Leather Boots | +2 Armor, +1 % Dodge Chance | 7 |
  | Leather Gloves | +2 Armor, +1 % Critical Chance | 7 |
  | Heater Shield | +3 Armor, +10 % Block Chance | 26 |
  | Copper Ring | +5 Health | 5 |
  | Wool Robe, every color | +4 Magic Defense, +4 Magic Power | 16 |
  | Wool Hood, every color | +2 Magic Defense, +5 Mana | 6.5 |

  The shirts, the trousers, and the cloaks carry no stats. The weapons keep
  their damage, and the Mobs of today keep their values. Armor on gear is a
  small number, on the scale of a hit and not of health, which is why a point
  of it is worth more than a point of Health. With the leather pieces and the
  helm, 11 Armor, a Feral Wolf deals about 30 % less, the Feral Alpha about
  22 % less, and an Iron Sword about 16 % less.
- The list grows. A later system brings its own stats, such as the elemental
  resistances and a threat multiplier.

#### Proposed

- Armor and Magic Defense sit mostly on armor pieces and show as an item's
  base line, apart from its other stats.

### Gear Power

Implemented: the item compiler
computes the Gear Power of every item and stores it in the compiled item
catalog, and the content tools warn about an item above the ceiling of its
required level, as
[Item Catalog Authoring](../content/items/README.md#authoring-contract)
describes. An item's tooltip shows its Gear Power, as
[Player Inventory Foundation](GAME_FEATURES.md#player-inventory-foundation)
describes. A character's Gear Power shows in the character window, the
Equipment window, as the same section describes. Because strength sits in
gear, a level says little about what a character can beat, so
content recommends a Gear Power instead of a level.

- Gear Power is the value of the stats on gear. Every stat has a value per
  point in the stat catalog. An item's Gear Power is the sum of its stats times
  their values, as the table in [Gear Stats](#gear-stats) lists them. A
  weapon's own damage counts 6 per point of damage per second, a value of its
  own in content, so an Iron Sword with 6.25 damage per second has Gear Power
  37.5. That is far less than the 20 that the same damage is worth as Power on
  gear, and it is meant to be: every character holds a weapon, so its base
  damage says little about how well a character is geared, and a weapon should
  count like about two pieces of armor, not like all the armor together. A
  character's Gear Power is the sum of the gear it wears. A weapon in the off
  hand of a [Dual Wield](#dual-wield) counts its own damage at the off-hand
  share, as the off hand deals it, and its stats in full.
- Ammunition counts in the character's Gear Power together with the weapon
  that fires it: its damage range as damage per second at that weapon's speed,
  valued like the weapon's own damage. Arrows that add 1-3 on a bow of speed
  2.40 are 2 / 2.4, about 0.83 damage per second, so 5 Gear Power.
  Arrows without a bow in hand count nothing. An arrow has no Gear Power of its
  own, because the number depends on the bow: its tooltip shows what it gives
  with the bow the character holds, such as Gear Power 5 with Training
  Shortbow, and no Gear Power otherwise. The bow's own number never changes
  with the arrows, so two bows always compare.
- A player always sees Gear Power as a whole number, on an item and for the
  character: an Iron Sword worth 37.5 shows Gear Power 38. The
  character's number is the exact sum of its gear, rounded once, so it may
  differ by a point from the numbers on its items added together. The content
  tools show the exact value with its decimal.
- It is computed from the values that the gear actually has, never authored
  and never derived from rarity. It is a scale of its own, not the scale of a
  Mob's level.
- Only gear counts. Talents and level points never change it, so nobody is
  pushed to spend points on raw strength for a better number.
- A stat counts whether or not the build can use it, such as strength while the
  character holds a bow. That keeps the number simple and predictable.
- The values per stat are a judgement that is tuned in content, so Gear Power
  is a guide and not an exact measure. Abilities and mechanics are outside the
  number, so a fight can go differently from what it says.
- A Mob's strength is measured with the same values, as
  [Mob Power](#mob-power) describes: a character whose Gear Power equals a
  Mob's Power is roughly an even auto attack fight for it.
- It guides the player: on items, in the character window, and as the
  recommended Gear Power of a quest, which the quest's author writes by hand. A
  quest may have none, and nothing computes it from the quest's Mobs. The
  server never blocks or scales anything by it, and the experience rails use
  the character's level, because gear changes in a second.
- The content tools warn when an item's Gear Power is above a ceiling for its
  required level. The ceiling is a safety net against authoring mistakes and
  internal to the tools: nothing in the game enforces it, players never see
  it, and an author may keep an item above it. There is no floor.

### Proposed

- Progression mainly adds options, such as new abilities, perks, and tools,
  rather than only larger numbers. Scaling Mob health purely with level creates
  long fights against damage sponges.
- Character levels unlock abilities in the shared ability pool.
- Stat talents and perk talents are balanced against each other so neither is
  the obvious choice. A point in stats gives a modest bonus, which also keeps
  level differences from becoming large raw power gaps in PvP.
- The escalating rank cost applies to every ranked talent, stats and perks
  alike. Some perks may have only one rank.
- Because every profession is open to everyone, interdependence between players
  comes from time and risk rather than restrictions. Reaching level 100 in a
  profession is a large time investment, and the best recipes need rare
  materials from dangerous areas such as the Wilderness and bosses.

## Movement And Camera

Implemented: click-to-move, one walk speed scaled by carry weight and wading,
deep water that stops movement, the orbit camera, and the world menu. The
controls and their values are in
[Player Movement](GAME_FEATURES.md#player-movement),
[Orbit Camera](GAME_FEATURES.md#orbit-camera), and
[World Menu](GAME_FEATURES.md#world-menu).

### Decided

- Movement is click to move. It is smooth and continuous, with no visible
  tiles. Routes are planned around obstacles on a fine internal grid sampled
  from the baked collision, which the player never sees or feels. Holding the
  button after a click on the ground steers the walk toward the pointer, so
  the character can be guided without clicking again and again.
- The client plans the route and moves at once. SimulationWorker follows the
  same waypoints with authoritative collision, so prediction matches the
  server. Mobs plan their routes with the same shared planner.
- There is one walking speed, scaled by carry weight. There is no sprint, jump,
  or aim.
- Characters wade but never swim. Shallow water is walked at full speed, water
  from about knee deep slows the walk, and water deeper than about chest deep
  stops movement at its edge, like a slope too steep to climb. Deep water is
  therefore never entered, so a corpse and its loot always stay reachable, and
  fords and bridges are the ways across a river. The depth limits are shared
  simulation rules, and the block depth is baked into every World's collision
  as walls along deep water, so the shoreline follows the terrain.
- A route takes the fastest way, not the shortest: it walks around wading water
  when that is quicker than wading through, and wades a ford when going around
  takes longer.
- Water stops neither sight nor arrows, and Mobs follow the same water rules.
- The camera orbits the character freely and zooms, as in RuneScape. The cursor
  is always free.
- Every world action goes through one menu, as in RuneScape. A right click lists
  every option for every target under the cursor, nearest first, then Walk here
  and Examine. A left click runs the top option at once: walk on the ground,
  attack a Mob, talk to an NPC, gather from a resource node, or loot a corpse.
  An option walks into range before it starts, and Examine shows a short
  description from content.
- A character must stop moving before attacking. Auto attacks and most
  abilities require standing still.
- Starting to move cancels channeled and cast-time abilities.
- A small number of abilities are explicitly usable while moving, for example a
  dash or blink, defensive abilities, and selected short instant abilities. This
  creates a constant choice between dealing damage and staying safe, gives
  telegraphed boss attacks real counterplay, and limits kiting, so that Ranged
  does not beat Melee for free.

### Proposed

- Running uses run energy that drains faster with higher carried weight, which
  connects directly to the
  [carry-weight rules](INVENTORY_AND_DEATH_LOOT_DESIGN.md#carry-weight-and-encumbrance).
- Examine also shows a Mob's elemental weakness once resistances exist.
- A baked navigation grid replaces the on-demand sampling of the collision if
  larger Worlds need it.
- Boats or ferries may carry characters across water later. Swimming is not
  ruled out for good.

## Buildings And Underground

Implemented: buildings that open while the character is inside them or close
to them, or while they stand between the camera and the character, hide
everything above the character's storey or, on the way up a stair, above the
storey it sees over, and cut their walls on the camera's side; the clicks that
pass hidden parts; and the characters hidden on hidden storeys, as
[Buildings](GAME_FEATURES.md#buildings) describes; and places with the
transitions between them, with five open-topped underground places in
Development World 2, the pilot keep's upper cellar, reached down a stone stair
through the keep's floor, and its lower cellar, a crypt with a raised part reached down a stairwell in
the upper cellar's floor, the first level reached from another level, both
built of pieces from a kit whose walls are cut down toward the camera, a
large mine below the quarry, built of a kit of rock and timber, entered through
a mine mouth and left up a shaft to another spot of the surface, whose rock
walls, ramps, ledge, and chasm with a bridge are the first natural underground
room, a root cellar of the same rock below the town, reached down a shaft
from a hatch, and a cave of the same rock entered from the waterside, the
first water underground: a river crossed by a ford, a lake with an island, a
spring pool, and a brook that falls into it from a terrace; transition ends
that are arrival only, which the root cellar's way out to a boarded mouth
outside the town's west wall and its pit down from the town use; the fade
through black over a move between places, with the camera's turn, and the dark
look of an underground place, its black fog, its faint light from above, the
warm light of torches and candles, and the faint light around the player's own
character, as
[Moving Between Places](GAME_FEATURES.md#moving-between-places) describes; and
the dark silhouette of the player's own character where a solid thing hides it,
as [Orbit Camera](GAME_FEATURES.md#orbit-camera) describes. Planned: tunnels
under terrain whose ground fades. Only the walls and roofs of buildings and
rooms open. A tunnel under terrain and everything else, such as a tree, a
cliff, a prop, a pillar, a bridge, or a timber frame, stay solid in the
picture. Outdoors the camera passes small single things, such as a tree trunk
or a sign post, and world barriers, such as the ground, a wall, or a bridge,
pull it in front of them.

The camera always looks down at the character, and every action is a click in
the world. A roof or wall between the camera and the character therefore hides
the character and takes the click. So the game builds its places the way World
of Warcraft does, as real geometry in one seamless World, and shows them the way
RuneScape does, opened above the character.

### Decided

- Buildings, caves, and tunnels are real geometry in the World, in the picture
  and in the baked collision. A building is never a separate place behind a
  loading screen.
- A building is authored in storeys. A building opens while the player's
  character is inside it or comes close to it, so the player sees in before
  the character walks through the door, or while it stands between the camera
  and the character. Several buildings can be open at once, and a character
  that walks along a street opens the buildings it passes.
- An open building hides everything above the highest storey that shows: the
  storeys above it and the roof. That is the storey the character stands on,
  or, on the way up a stair, the storey above once the character sees over its
  floor, so the player sees where the stair leads. The storey above shows early
  only while it does not come between the camera and the character: while its
  floor, railings, or props would cover the character from the camera's side,
  it stays hidden until the character stands on it. On the way down the storey
  below shows one step below the floor. The storeys below stay. Walls of the
  storeys that show, from the character's own up, that face the camera or
  stand between the camera and the character are cut down or fade as well, so
  the building opens toward the camera like a doll's house.
- Which storey the character is on comes from the building's authored storeys
  and the character's position and way up or down, never from where the camera
  is. The camera decides three things only: whether a building it looks past
  opens at all, which walls are cut, and whether the storey above shows early
  on a stair. So while the camera turns, the storey the character stands on and
  everything below it stay, and only the storey above may show or hide.
- A closed building in the camera's way would pull the camera in against the
  character, for example when the character leaves a house with the camera
  behind it or walks behind a house. So such a building opens instead, and the
  camera stays out.
- A hidden part takes no click: the pointer reaches the floor and the targets
  behind it. A character, NPC, or Mob that stands on a hidden storey is hidden
  with it, with its name and its menu options.
- Opening a building is presentation only. Roofs, walls, and floors stay in the
  authoritative collision, so they stop movement, line of sight, and
  projectiles for everyone alike, and SimulationWorker knows nothing about what
  a client hides.
- A roof is no hiding place by rule. The server sends the characters near a
  player as it does outdoors, whether a roof covers them or not, so there is no
  sight system for buildings.
- Short tunnels, arcades, and overhangs keep their ceiling, which fades like a
  roof while the character is below it. Ground above a tunnel that must fade is
  a mesh, not terrain.
- Large caves, mines, cellars, and dungeons have an open top: they have no
  ceiling, and darkness takes its place. They lie where nothing is above them,
  not below the ground they are entered from, and a transition leads there. A
  cave right below the surface would need the whole hill hidden, and would put
  the players above and below it in the same interest area and under the same
  pointer.
- A World is one flat map with one coordinate system, and the map has two
  parts: the surface, where characters walk outdoors, and the underground
  area, which begins at a border far away from the surface. Nothing lies
  between the two, no ground and no way. The underground area is neither a
  level below the World nor a World of its own, only a part of the map that
  lies further away.
- Every cave, cellar, and deeper level is an underground place of its own
  somewhere in the underground area, with empty darkness between it and every
  other place. Where a place lies has nothing to do with where its entrance
  lies on the surface: two caves that are entered 30 m apart lie at least
  200 m apart.
- An underground place lies at least 600 m from the surface, which is further
  than the camera sees, and at least 200 m from every other underground place,
  which is further than the fog lets a player see and than the server sends
  characters. So a player in a place sees that place only, with black around
  it, and never the surface, another place, or a character in another place.
- A transition is the only thing that connects places. It has two ends, each
  on the surface or in an underground place, and the server moves a character
  that walks into one end to the arrival point of the other. A cave within a
  cave is therefore a transition between two underground places. The move
  stays within the World: no change of Worlds and no loading screen.
- An end of a transition can be arrival only: a character arrives there and
  cannot go back through it, so a way can lead only into a place, such as a
  drop into a cave, or only out of it, such as a tunnel that comes out on the
  surface. The other end can always be entered. An arrival-only end has no
  volume to walk into, and its opening, where it has one, offers only Examine.
- Nobody can be trapped: from every place that has a transition end, a chain
  of transitions, each entered at an end that can be entered, leads back to
  the place that holds the spawn. Any other surface place counts as a place
  like a cave. A World that breaks this rule does not load.
- A transition looks like an opening that ends in darkness, such as a mine
  mouth, a stair, a shaft, or a cellar hatch, and walking into the darkness
  goes through. A click on the opening offers going through as its first
  option and walks the character there. The picture fades to black, stays
  black until the client has arrived, and fades in again. The camera keeps its
  angle to the direction of travel.
- The walls of an underground place are bodies with a thickness, as a
  building's are, and not faces: every wall is 2.5 m high, a built wall is
  0.4 m thick and rock 0.6 m, and each has a base of 0.3 m. Rock has an uneven
  top, back, and base around those measures. A face drawn toward the room
  only looks whole while it is flat, but a rugged rock face seen along itself
  shows some of its folds and not others, as shards.
- An underground room is built of pieces from a kit on a grid of 2 m: lengths
  of wall, partitions, corner posts, pillars, stairs, openings, and props. A
  new room is a small map of where its floor is and takes no new art.
- Each piece of a room's walls is cut down to its base on its own, by the two
  rules that cut a building's wall: a piece of the outer wall while the camera
  is behind it, and any piece, also a partition or a pillar, while it stands
  between the camera and the character, within 0.3 m of the line between
  them seen from above. A corner post is cut with a piece that meets at it,
  so a cut run of wall ends cleanly. A cut piece fades as a building's wall
  does and its base stays, so the camera's side of a room is a low kerb the
  player sees in over. Only the room the character stands in is cut.
- The top of a wall and the rock around a room are open darkness, and the
  dark around a stair is drawn toward the room only. A click through a cut
  piece reaches the floor behind it. The walls stay whole in the collision.
  The camera passes through everything underground instead of being pulled
  in. No light hangs on the part of a wall that is cut: torches stand on the
  floor, so cutting a wall never changes the light of the room.
- The ground of an underground place rises and falls as it does on the
  surface, under the same movement rules: slopes, steps, stairs, ramps,
  ledges, and bridges. Differences in height that lie beside each other belong
  to one place. What would lie right below something else becomes a place of
  its own with a transition, because the camera looks from above. A steep edge
  inside a place covers the character like a wall, so the height of a wall
  applies to it too.
- An underground place is lit by a black background, black fog that ends
  sight, a faint cool light from straight above that gives bodies their
  shadow, warm lights from torches and fires, and a faint light around the
  player's own character.
- Only the walls and roofs of buildings and underground rooms open for the
  character. Everything else, such as a tree, a cliff, a prop, a pillar, a
  bridge, or a timber frame, stays solid and may hide the player's own
  character. Where it does, a dark silhouette of the character shows on it, so
  the player sees that the character stands behind it; none shows where the
  character is visible or on the character itself. This holds in every place:
  on the surface, in buildings, and underground. Other characters, NPCs, and
  Mobs show no silhouette.
- Outdoors the camera passes small single things, such as props, tree trunks,
  boulders, sign posts, cover blocks, crates, and corpses, so they may stand
  between the camera and the character, where the silhouette shows the
  character. World barriers stop the camera: the ground and terrain, mountains
  and big rock, walls, buildings, stairs, platforms, and bridges. A thing is a
  world barrier unless it is marked as one the camera passes, so a new wall or
  floor is never passed by mistake. Underground the camera passes everything.
- Darkness is presentation only. It hides nobody: the server sends the
  characters near a player as it does outdoors, and SimulationWorker knows
  nothing about what a client lights.
- A character may go through a transition while it fights. It loses its own
  target, and every character and Mob that attacks it loses its target too. A
  Mob never follows through a transition and never fights a character in
  another place: a Mob that chased the character turns to another attacker
  beside it or goes home, without waiting for its leash. A projectile in
  flight still hits, but its hit does not bring the Mob after a character that
  has left.
- A character that changes place in any other way, such as a respawn from
  underground at the World's spawn, leaves its old place under the same rules.
- A character that dies underground respawns at the World's spawn, and its
  corpse stays where it fell. A character that logs out underground comes back
  there, under the same rule as on the surface. A dead character and a body
  that its player left behind do not go through a transition.
- A chasm is edged with stone higher than a step, so no character walks out
  into the darkness.
- Water underground follows the rules of the water on the surface: it is
  waded, slows the walk from about knee deep, stops it at deep water, and stops
  neither sight nor arrows. A bank beside deep water is edged with stone higher
  than a step, as a chasm is, so a walk along the bank toward the water stops
  on the bank; a floor that lies higher beside a bank is a ledge, and a walk
  off it can land in the water, as the
  [room map rules](../content/README.md#validation) say. A
  character in shallower water never wades on into deep water, while one that
  fell into deep water walks out of it. Nobody gets stuck in the water: from
  wherever a character can stand in it, a way that never climbs a ledge and
  never wades from shallower into deep water leads out to dry floor.

### Proposed

- The fog ends sight at about 70 m. The picture fades to black in 0.25 s and
  fades in again in 0.35 s.
- Instances may use the same transition later.

### Open

- May a player choose to hide every roof all the time, as in RuneScape?
- Is a character protected when it arrives through a transition? A character
  that waits at the arrival point can strike the newcomer while that player's
  picture is still black.
- May a transition have a condition, such as a key, a character level, or a
  finished quest?

## Combat Model

Implemented: [Auto Attack](#auto-attack), [Dual Wield](#dual-wield) without
on-hit effects, [Health, Death, And Respawn](#health-death-and-respawn),
[Equipment Changes](#equipment-changes), [Defense](#defense), and the first
five steps of the [Damage Calculation Order](#damage-calculation-order), with
Normal damage only. Everything else in this section is planned. The implemented behavior and its current
values are in [Combat](GAME_FEATURES.md#combat).

### Auto Attack

#### Decided

- Combat is target based. Selecting a Mob, or another character where player
  versus player is allowed, walks into the weapon's range, stops, and
  attacks on the weapon's interval until the target dies or becomes invalid, or
  the player chooses another action, such as walking elsewhere. Moving between
  attacks is allowed; standing still is the price of every attack. Walking into
  range never clears the target.
- SimulationWorker resolves range, line of sight, attack timing, hits, and
  damage. The client never predicts combat, and shooter-style lag compensation
  is not needed.
- Every attack has a windup that its weapon family sets. The attack starts at
  once and releases its blow, arrow, or bolt when the windup ends, so the body's
  attack animation winds up before the hit. The weapon's interval runs from the
  start, so the windup leaves the damage per second unchanged, and an arrow or
  mana is spent only at the release. Anything that stops an attack before it
  releases, such as a step or a new target, cancels it at no cost, and the next
  attack may start at once. A target that walks on during the windup stays in
  reach within a small margin beyond the weapon's range. A Mob's attack lands at
  once.
- An attack hits unless the target dodges it, and a hit may be blocked, as
  [Gear Stats](#gear-stats) describes. Damage starts as a uniformly random
  whole number between the weapon's minimum and maximum, plus a roll of the
  ammunition's own range, and follows the [Damage Calculation Order](#damage-calculation-order).
- Arrows and bolts fly at their weapon family's speed and hit after their
  flight time. An arrow is spent even when its target dies before it arrives.
  Melee blows hit at once.
- There is no unarmed attack. Without a weapon, without arrows of the bow's
  ammunition family, or without enough mana for a staff, the character keeps its
  target, shows why it cannot attack, and attacks again once the cause is gone.
  A weapon in the off hand alone is no weapon either: the main hand must hold
  one.

### Dual Wield

#### Decided

- A one-handed Melee weapon in the main hand and another in the off hand make
  a dual wielder. A shield in the off hand changes nothing, and only a Melee
  weapon pairs with another: a bow or a staff takes both hands.
- Each hand attacks on its own weapon's interval, and only one attack is in its
  windup at a time. A hand that comes due in the other's windup starts right
  after that release and counts its interval from its real start.
- The hands alternate evenly: whenever the attacking begins, or begins again
  after a step, a new target, a lockout, or anything else interrupted it, the
  hand that starts first, the main hand when both are ready, sets the other
  hand half that hand's interval behind it, never before its own timer. Two
  weapons of one speed then strike in an even rhythm again instead of in pairs.
- In a running rhythm, when both hands are ready, the main hand goes first,
  unless the off hand became ready earlier: a hand that waited for the other's
  windup goes before the other attacks again, so a quick main hand never
  starves the off hand.
- A step, a new target, or anything else that stops an attack cancels only the
  attack in its windup, and only that hand's timer starts over. An equipment change holds
  both hands for the lockout of [Equipment Changes](#equipment-changes).
- The off hand deals a share of its whole strike, its roll plus the Power, set
  as `offHandDamagePercent` in the stat rules of
  [Item Catalog Authoring](../content/items/README.md#authoring-contract) and
  50 % today,
  rounded half away from zero, before a critical hit doubles it. A dodge, a
  block, and Armor apply to every hit on its own, and a hit that is not dodged
  deals at least 1.
- Both attacks reach only as far as the shorter of the two weapons, so the
  character walks into the range that both hands share.
- A two-handed weapon hits harder per blow, and dual wield hits more often.
  The two are balanced on their own, with no shared damage budget. Dual wield
  is the choice for effects that trigger on a hit: such an effect, once on-hit
  effects exist, triggers on every hit at full strength, also from the off
  hand. On-hit effects are planned and not implemented.

### Health, Death, And Respawn

#### Decided

- Every character has health and mana. Both regenerate slowly and only out of
  combat, and a combatant leaves combat a few seconds after its last attack or
  hit. Mobs do not regenerate; a Mob heals fully when it walks home after a
  fight. The maximum health and mana are the Health and Mana
  [gear stats](#gear-stats): the base values of the stat catalog plus the gear
  the character wears. A character without gear has 50 health: the base is
  kept low on purpose, so that the health on gear counts for much and a new
  character without armor is fragile. The regeneration and the respawn timing are content,
  listed in [Combat Rules](../content/README.md#combat-rules).
- A character at 0 health dies. It stays dead for a few seconds and then
  respawns with full health and mana at the World spawn. Its items follow the
  [death partition](INVENTORY_AND_DEATH_LOOT_DESIGN.md#player-death-partition),
  and its corpse stays where it fell.
- Every death, of a Mob or a player, produces one authoritative death event that
  records its killer, a Mob or a character, for audit and for future reputation
  rules.
- Mana potions restore mana. How potions, food, and drinking let a character
  recover is in [Magic And Mana](#magic-and-mana) and
  [Combat Cost By Style](#combat-cost-by-style); none of them is implemented
  yet.

### Equipment Changes

#### Decided

- Individual equipment items can be changed freely during combat.
- Every change of the item in an equipment slot holds attacks for about 1
  second, so switching stays possible and meaningful, for example to counter an
  opponent's combat style, while rapid high-APM switching as in Old School
  RuneScape gives no advantage.
- A change refreshes the lockout instead of stacking it: several changes in
  quick succession hold attacks until about 1 second after the last one.
- The lockout applies in and out of combat, so the server needs no separate
  in-combat state for equipment rules.
- The lockout starts whenever a different item, or no item, sits in any
  equipment slot, also when the last arrow of the equipped stack is spent.
  Topping up or splitting the equipped arrow stack keeps the same item and does
  not lock. While an item operation that may change equipment runs, attacks wait
  for its result.
- Movement stays available during the lockout, and so will consumables, so a
  player can still reposition or drink a potion while switching.
- Abilities and spells follow the same lockout once they exist.

### Combat Styles

#### Decided

There are three combat styles: Melee, Ranged, and Magic. Every character can
train and use every style. Players choose the style that fits the situation.

- No rule ties a style to a kind of armor. Heavy, light, and cloth are not
  armor types with rules of their own: what an item is made of decides its look
  and the profession that crafts it, and its stats decide everything in combat.
  A rule per type would bring classes in through the back door and punish
  hybrid builds.
- What a character is strong and weak against follows from its
  [gear stats](#gear-stats). Armor reduces physical damage, which Melee and
  Ranged deal, and Magic Defense reduces magic damage, so a character that
  invests in one is open to the other.
- Melee and Ranged differ through range, ammunition, and having to reach the
  target, not through armor.
- Gear favors a style through the stats it carries, and an item may carry a
  negative stat, such as a metal chest piece that lowers Magic Power. That is
  set per item and shows on the item. The first items carry no negative stats;
  they are added in content if playtests show that every build wears the same
  gear or that player versus player lacks counters.

### Attacks And Abilities

Abilities, their pace, their amounts, their cooldowns, the target, and the two
bars are in [Ability System Design](ABILITY_SYSTEM_DESIGN.md). This section
holds what they mean for the combat model.

#### Decided

- The auto attack carries a fight, and an ability is a decision on a long
  cooldown. Combat must not become a RuneScape 3 style rotation across many
  ability bars. Decisions come from timing, positioning, and reacting to the
  encounter, not from managing a large number of buttons.
- Abilities come from one shared pool that every character can access. Players
  choose freely which abilities go on their ability bar.
- Each ability has its own cooldown. There is no shared combat resource such as
  RuneScape 3 adrenaline, because a build-and-spend resource drives the
  rotation feel this design avoids. Mana and ammunition are the only combat
  resources.
- A weapon special attack with its own energy, as in Old School RuneScape, may
  be added later if weapons need more identity.

#### Proposed

- Ground-targeted abilities are aimed with the cursor, for example area damage,
  a thrown bomb, or a directional shot. The cursor is free because movement is
  click based.
- Gear and talents can grant a short dash or blink for avoiding mechanics.
- Two saved equipment loadouts can be swapped with one key as a convenience. A
  swap includes the matching ammunition. It is a feature of its own and needs no
  second weapon slot, because the equipment slots are `main_hand` and
  `off_hand`. A loadout swap is one equipment change and has the same short
  attack lockout as changing a single item.

### Defense

Implemented: the defensive [gear stats](#gear-stats), which armor items such as
the leather armor and the Heater Shield carry, as
[Combat](GAME_FEATURES.md#combat) describes.

#### Decided

- There is no active defensive mechanic for now: no protection prayers and no
  auras. This can be revisited later.
- Defense comes from [gear stats](#gear-stats): Armor, Magic Defense, Block
  Chance, and Dodge Chance.

#### Proposed

- Telegraphed attacks are countered through movement, positioning, and the few
  abilities that are usable while moving, not through a defensive toggle.
- Both elements and combat styles are handled through preparation before a
  fight: the gear a character wears and the potions it brings.

### Threat

Implemented: not yet. Until threat tables exist, a Mob whose target dies or
becomes invalid turns to the attacker that dealt it the most damage, as
[Mobs And Encounters](#mobs-and-encounters) describes.

#### Decided

- Mobs choose targets through a threat table, as in World of Warcraft. Each Mob
  keeps a threat value for every character it is fighting.
- Damage generates threat against the damaged Mob.
- Healing generates threat, split across the Mobs that are fighting the healed
  character.
- A Mob attacks the character with the highest threat.
- Tank builds get a threat multiplier from gear or talents and a taunt ability.
  Damage builds manage their threat so they do not pull Mobs off the tank.
- Threat only controls Mob targeting. Players always choose their own targets,
  so threat has no role in PvP.

#### Proposed

- A Mob switches target only when another character reaches about 120% of the
  current target's threat. The margin prevents targets from flickering between
  characters with similar threat.
- Taunt immediately gives the tank the highest threat on the taunted Mob. It is
  an ability like any other and takes a slot of the ability bar.
- A threat table only contains characters that are in combat with that Mob, so
  it stays small and fits the central Mob scheduling.

### Healing

Implemented: regeneration out of combat, and Mend, the first healing ability,
which heals a friendly character or the caster by an amount that grows with
Healing Power, as [Ability System Design](ABILITY_SYSTEM_DESIGN.md#status)
describes.

#### Decided

- Every character can use every ability, including healing abilities.
- Healing effectiveness comes from Healing Power, a
  [gear stat](#gear-stats) of its own that talents also raise. A character
  without it can heal, but too weakly to fill the healer role.
- Healing does not follow Magic Power. A healer can therefore fight in any
  combat style, and a Magic build is not a healer for free.
- A healer is therefore a build commitment, not an unlocked ability.

#### Proposed

- Healing Power uses the same gear and talent budget as damage and defense, so
  a dedicated healer gives up some damage or defense.
- Swapping into healing gear during a fight works like any other equipment
  change, at the cost of the attack lockout and the carried weight of the extra
  gear.
- Healing abilities cost mana, which makes mana management the core skill of
  healer builds.
- Allies are targeted by clicking them in the world or in party frames.

### Damage Types

Implemented: the five damage types exist in content, and every implemented
weapon and Mob attack deals Normal damage. No damage modifier applies yet.

#### Decided

| Damage type | Role |
| --- | --- |
| Normal | Default damage type for most weapons |
| Fire | Situational element |
| Cold | Situational element |
| Nature | Situational element |
| Shadow | Situational element |

- Normal damage is the standard. Elements are situational choices.
- All three combat styles can deal elemental damage, because the element comes
  from the weapon. A staff can be Fire or Cold. A sword, bow, or firearm can also
  carry an element.

#### Proposed

Each element has a recognizable effect and a consistent color used in damage
numbers, visual effects, ground telegraphs, and UI:

| Damage type | Color | Possible effect |
| --- | --- | --- |
| Normal | White | No extra effect |
| Fire | Orange | Burning damage over time |
| Cold | Light blue | Slow |
| Nature | Green | Poison, possibly reduced healing |
| Shadow | Purple | Life steal |

### Resistances And Weaknesses

#### Decided

- Potions and gear can grant elemental resistance.
- Resistance is a small advantage that makes content easier when the player
  knows which element they will face. It is never required to complete content.
- Mobs can be weak to an element.

#### Proposed

| Modifier | Starting value |
| --- | --- |
| Resistance potion | 10-15% less damage from one element |
| Resistance from gear | Small bonus, at most about 20-25% total |
| Mob weak to an element | 15-25% more damage from that element |
| Mob with its own element | Takes reduced damage from that element |

- Player resistance is capped well below immunity.
- Elemental resistance on gear is a secondary bonus, not a reason to carry
  complete extra gear sets.
- Players learn weaknesses through visible design (a fire creature looks fire
  based), the Examine action, and possibly a bestiary that fills in as Mobs are
  defeated.

### Damage Calculation Order

Implemented: the first five steps, as [Combat](GAME_FEATURES.md#combat)
describes. The elemental modifier of step 6 arrives with resistances.

#### Proposed

1. The weapon provides base damage and the damage type.
2. Ammunition adds its own damage roll for Ranged weapons.
3. The attacker's Power stat of the weapon's combat style adds damage, an
   off-hand attack keeps its [share](#dual-wield) of the result, and a critical
   hit doubles the hit.
4. The target may dodge the attack, which then deals nothing. An attack that
   is not dodged may be blocked, which reduces it by 75 %.
5. The target's Armor reduces physical damage and its Magic Defense reduces
   magic damage, regardless of element. The attacker's Penetration is taken
   off first, and the share is measured against the hit before a block, as
   [Gear Stats](#gear-stats) describes.
6. A small elemental modifier is applied last: weakness increases damage,
   resistance reduces it, and otherwise nothing changes.

This keeps Normal damage a safe default and prevents elemental weapons from
bypassing armor and becoming strictly better against armored targets.

## Weapons And Ammunition

Implemented: the bow family with Bronze Arrows, the sword and axe families for
Melee, the staff family for Magic, the ammunition slot, and per-shot ammunition
consumption. Crossbows, fantasy firearms, more ammunition tiers, and elemental
weapons are planned. The weapons and their values are in
[Combat](GAME_FEATURES.md#combat).

### Decided

- The weapon decides the damage type. Ammunition never changes the element, so
  changing element means changing weapon.
- Most weapons deal Normal damage, especially early in progression.
- Elemental weapons are special items with a built-in damage type that players
  find, loot, or craft. Crafting creates a new weapon whose item definition
  carries the element. It never modifies an existing weapon.
- A weapon's damage type is fixed by its item definition. It can never be
  changed, added, or removed. There is no enchanting or other element
  modification.
- A two-handed weapon, such as a bow, the greataxe, or a staff, keeps the off
  hand empty. A one-handed weapon can be paired with an off-hand item such as a
  shield, or, for a one-handed Melee weapon that fits the off hand, with a
  second weapon of that kind for [Dual Wield](#dual-wield). The slot rules are
  in [Equipment](INVENTORY_AND_DEATH_LOOT_DESIGN.md#equipment).
- Ranged includes bows, crossbows, and fantasy firearms.
- Ammunition is consumed and comes in tiers, like RuneScape arrows.
- Used ammunition is never recovered. Every shot consumes one unit, and no
  ammunition is left on the ground. This makes ammunition a steady economy sink
  and keeps demand for crafted ammunition.
- Each Ranged weapon family uses its own ammunition family, such as arrows for
  bows.
- There is no tier restriction between weapon and ammunition. Any ammunition of
  the correct family works with any weapon of that family.
- A weapon has a damage range and a speed. The speed is the seconds between two
  auto attacks, so a higher number is a slower weapon, and the two give the
  weapon's damage per second: 10-16 at speed 2.20 is 13 / 2.2, about 5.9. The
  tooltip shows all three.
- The weapon provides the main damage. Ammunition has a damage range of its
  own, such as 1-3, which every shot rolls and adds to the weapon's roll. It is
  a flat range and not a percentage, so an arrow reads as plainly as a weapon
  and is worth the same on every bow. Better ammunition is held back by its
  required level, so strong arrows do not reach a new character with a weak
  bow.
- The lowest ammunition tier is very cheap. Ranged is the only style that costs
  money per attack, and new players must not be priced out of it.
- A dedicated equipment slot holds the ammunition as one weightless stack, like
  every other equipped item, while ammunition carried in the inventory has
  normal weight. The slot's cap and its death rules are in
  [Equipment](INVENTORY_AND_DEATH_LOOT_DESIGN.md#equipment).

### Proposed

Weapon families and their feel:

| Family | Ammunition | Feel |
| --- | --- | --- |
| Bow | Arrows | Fast, quiet, lower damage per shot |
| Crossbow | Bolts | Slower, stronger, piercing |
| Fantasy firearm | Shot and powder | Slow reload, high damage, loud |

- Ammunition damage grows with the tier, for example from 1-3 to 6-10.
- Gear or perks may later grant a chance to save ammunition on a shot. A saved
  unit is simply not consumed. It never becomes a ground item.
- Weapon tiers can be expressed through the culture and craftsmanship behind
  them, for example:
  1. Goblin scrap pistol: cheap and unreliable.
  2. Human flintlock: stable and dependable.
  3. Dwarven rifled gun: precise and heavy.
  4. Rune-etched rifle: magic and powder combined at the highest tier.

## Magic And Mana

Implemented: the Oak Staff with its mana cost, mana regeneration, the magic
bolt, and the Minor Mana Potion, which shares the potion cooldown with the
Minor Healing Potion, as [Consumables](ABILITY_SYSTEM_DESIGN.md#consumables)
describes; its numbers are in [Abilities](../content/README.md#abilities).
Drinking while resting is planned.

### Decided

- Magic auto attacks cost mana instead of materials. Each magic weapon sets the
  mana of one attack, and a character's mana pool is fixed; both are content.
- Mana regenerates slowly and only out of combat.
- Mana potions restore mana. Every potion shares one potion cooldown, which
  never starts or obeys the global cooldown.
- The cost of magic is time and risk: a caster has to stop and drink, and deals
  no damage while doing so.
- The first staff deals Normal damage. Elemental staffs are special weapons.

### Proposed

| | During combat | Between fights |
| --- | --- | --- |
| Source | Mana potion | Drink while resting |
| Effect | Fast, partial restore | Slow, large restore |
| Limit | Shared potion cooldown | Interrupted by attacking or taking damage |
| Cost | More expensive, crafted by Alchemy | Cheap |

- The shared potion cooldown prevents chaining potions to ignore mana.
- Mana management becomes a skill for healer builds, as in classic World of
  Warcraft.

## Combat Cost By Style

### Proposed

| Style | Auto attack cost | Economic link |
| --- | --- | --- |
| Ranged | Ammunition | Arrows, bolts, shot |
| Magic | Mana | Mana potions |
| Melee | Nothing | Takes more damage and uses more food and healing |

Eating food during combat delays the next attack, as in RuneScape. Together
with drinking for mana, no style gets free recovery during a fight.

## Mobs And Encounters

Implemented: the Feral Wolf, the Feral Alpha boss, and the defensive Grey Wolf
with the Mob rules below, one attack each, and no abilities. How a Mob is
defined, scheduled, and
respawned is in [NPC And Mob System Design](NPC_AND_MOB_SYSTEM_DESIGN.md), and
the wolves' behavior in [Combat](GAME_FEATURES.md#combat).

### Decided

- A Mob spawns, idles or patrols, detects nearby players, moves toward its
  target, attacks, takes damage, dies, drops loot, and respawns after a delay.
- An aggressive Mob, such as a wolf, attacks a living player it can see within
  its detection range. A defensive Mob fights only once it is attacked. An
  attack always starts a fight, also one that the Mob dodges and that deals no
  damage.
- Every Mob has a level, which decides the experience the Mob is worth, as
  [Progression And Roles](#progression-and-roles) describes. The level changes
  no combat value; the Mob's author sets both. How strong a Mob is, is a
  separate number, its [Mob Power](#mob-power), so two Mobs of one level may
  differ in strength.
- A nameplate over every living Mob near the player shows its name, its level,
  and its health as a bar with the numbers in it. The bar is red for an
  aggressive Mob and yellow for a defensive one, so players see which Mobs
  attack on sight. The bar slides to a new value quickly instead of jumping, so
  a hit reads as a hit.
- A Mob gives up and walks home when it is farther than its leash range from
  where the fight started, or when it neither hit nor was hit for a while. It
  cannot be damaged on the way and arrives with full health, so it cannot be
  pulled away and shot down for free. A patrolling Mob then resumes its patrol.
- Until threat tables exist, a Mob whose target dies or becomes invalid turns
  to the valid attacker that dealt it the most damage, then to the nearest
  player it detects, and otherwise walks home.
- Mob loot is rolled from the Mob's loot table at each death and lies in its
  corpse for the players the Mob credits. Loot feeds the economy, such as the
  wolf pelts that the vendor buys. Normal Mob corpses are short-lived, and a
  boss can keep a durable corpse like a player's; the corpse rules are in
  [Mob Corpse Lifecycle](INVENTORY_AND_DEATH_LOOT_DESIGN.md#mob-corpse-lifecycle).
- The first player who damages a Mob tags it, as in World of Warcraft Classic.
  Only the tagger gets credit for the kill, which counts for quests and later for
  experience, and only the tagger may loot the corpse. Other players see that
  someone else tagged the Mob because its nameplate turns grey, and they may
  still fight it. How a party shares a tag and what it brings is in
  [Shared Kills](SOCIAL_SYSTEM_DESIGN.md#shared-kills).
- A tag lasts until the Mob dies or gives up and walks home, so a Mob that
  resets is free for everyone again. The tagger gets credit only within 100 m
  of the Mob when it dies. A Mob that credits no one, because its tagger left or
  is too far away, leaves a corpse that everyone may loot.
- Selected world bosses give contributor credit instead, set in their content:
  every player who damaged the boss during the fight and is within 100 m when
  it dies gets credit, and each of them gets a loot roll of their own, which
  only that player sees in the corpse. Such a boss is never tagged.
- The Feral Alpha is the first boss: stronger than a wolf, slower to return,
  with a durable corpse, and with contributor credit.
- Player and Mob values are tuned together: the starting weapon values keep a
  duel between equally equipped characters inside the PvP time-to-kill target,
  and an ordinary Mob dies to a few attacks.

### Mob Power

Implemented: Mob stats, the stat multiplier, Mob Power in the tools, and both
ways to write a Mob, with values or from a Power with shares, in content and in
Actor Studio, as
[NPC And Mob System Design](NPC_AND_MOB_SYSTEM_DESIGN.md#mob-profiles)
describes. A Mob's level decides its experience, and its Power says how strong
it is.

- Mob Power is computed from the Mob's own combat values with the stat values
  that Gear Power uses, so the two numbers compare: equal numbers mean roughly
  an even auto attack fight. What a character has without gear, such as its
  base health, is subtracted on the Mob's side. The comparison is a guide and
  not exact: because a weapon's own damage counts less in Gear Power than it
  is worth in a fight, a character with a strong weapon and weak armor is
  stronger than its number says, and one with a weak weapon and strong armor
  is weaker, by up to about a fifth.
- Mob Power is the Gear Power that a balanced character would need for an even
  fight. The Mob has a defensive side, its health, Armor, Magic Defense, Block
  Chance, and Dodge Chance at their values, and an offensive side, its damage
  per second counted as the Power that would give it, 20 per point of damage
  per second, with its Critical Chance and Penetration at their values. The
  square root of the two sides multiplied is the strength that each side of a
  balanced character must reach. The character needs it once as defense, less
  its base health, and once as offense, which costs only 6 / 20 of it in Gear
  Power, because that is what a weapon's damage counts. So the Mob's Power is
  1.3 times the square root, less the base health of a character, and never
  below 0. A Mob with much health and little damage thereby fights weaker than
  the sum of its values says. The Feral Alpha, with 240 health and 7-12 damage
  every 2.4 seconds, has a defensive side of 240 and an offensive side of
  about 79, so its Power is 1.3 x sqrt(240 x 79) - 50, about 129. A Feral
  Wolf, with 50 health and 4-9 damage every 1.8 seconds, has Power 28. A Mob
  that comes out below 0 has Power 0: any armed character beats it.
- Level and Power are separate. Two Mobs of one level may have different
  Powers, and an elite has far more Power than an ordinary Mob of its level.
- Mob Power is internal, a number for balancing in the content tools. Players
  never see it, and the client does not receive it.
- A Mob is authored in one of two ways. Its author sets a Power and divides it
  between the Mob's stats with a share per stat, and the tools compute the
  values. Damage is divided as damage per second, so the author still decides
  how often the Mob attacks. Or its author sets the values, and the tools
  compute the Power. A Mob uses one of the two, so its numbers never disagree.
- Every Mob has a stat multiplier, 1 by default. It scales the Mob's values,
  and with them its Power, and leaves its level: an elite may have 2.5, and a
  Mob that proves too strong is set to 0.9.
- A changed value of a stat gives a Mob that is authored from a Power new
  values at the same Power, and a Mob with authored values a new Power.
- Experience follows the level, so an elite is worth more only through its own
  experience percent.
- Nothing scales by Mob Power at run time: a Mob's values are the same for
  every player.

### Proposed

- An elite shows a marker on its nameplate, because its level does not tell
  how strong it is.
- Ordinary Mobs appear in small groups of about 3-5 that are a real threat,
  instead of large crowds that die instantly.
- Mobs have jobs: casters that must be interrupted, healers that must be
  controlled or killed first, patrols that must be timed, and armored Mobs that
  reward the right combat style.
- Mobs of a group assist each other.
- Dungeons vary their pace with rests between pulls, exploration, and possibly
  puzzles. Mana and food recovery naturally create the pull, fight, recover
  rhythm of classic World of Warcraft dungeons.
- Elite Mobs and bosses carry the long fights and the mechanics. Bosses have
  phases and telegraphed attacks that players avoid by moving and positioning.
- Attacks the player is expected to avoid have a windup of at least about
  300-500 ms, so players can react through network latency on a
  server-authoritative simulation.
- Mobs gain an investigate behavior once sound or ability content exists.

## PvP And Crime

### PvP Combat

The Shard's rule set allows player versus player on the development Shard.
[Party members](SOCIAL_SYSTEM_DESIGN.md#fighting-beside-each-other) cannot
attack each other. PvP and PvE use the same numbers. The game applies the equipment
lockout, records the killer with every death and leaves the body behind
after a leave or a lost connection. Movement impairments and their counters are
planned.

#### Decided

- Time to kill is medium. A 1v1 fight between equally geared players lasts
  about 10-20 seconds of sustained damage. Potions and healing can extend it.
- PvP balances two feelings. The attacked player should feel able to escape or
  fight back. The attacker should feel able to catch the target and stop it from
  getting away.
- Movement impairment abilities exist, such as slows and roots, and so do
  counters to them, for example a potion that removes them.
- Skill decides the outcome in both directions. A skilled attacker can kill
  quickly, and a skilled defender can survive for a long time.
- Players can change equipment during a fight at the cost of the
  [equipment lockout](#equipment-changes).
- PvP and PvE use the same numbers. Abilities, weapons, and effects have no
  separate PvP values. PvE balance is adjusted on the Mob side, mainly through
  Mob health and defense.
- Logging out or disconnecting outside a safe city leaves the character's body
  in the world for a time that every hit it takes starts again, as
  [Logout And Disconnect Rules](#logout-and-disconnect-rules) describes. Logout
  cannot be used to escape a fight.
- Where player versus player is allowed is a Shard rule today. Gameplay rule
  areas later restrict it to the open risk area, as
  [Gameplay Rule Areas](#gameplay-rule-areas) describes.

#### Proposed

- Player health and damage are tuned first for the PvP time-to-kill target. Mob
  values are then set around the player values.
- Mob definitions can resist or ignore movement impairments, for example bosses
  that cannot be rooted, so impairments tuned for PvP do not trivialize PvE
  encounters.
- Movement impairments are slows and roots. Long hard stuns that remove all
  control are avoided, because losing all control while full loot is at stake
  feels unfair.
- Repeated impairments on the same target have diminishing returns, so a target
  can never be kept rooted until it dies.
- A cleanse potion removes movement impairments and shares the potion cooldown
  with healing and mana potions. Every potion use becomes a choice between
  health, mana, and freedom of movement.
- A root does not stop attacks, because attacking already requires standing
  still. Roots therefore mainly stop escapes and melee chasers, while slows also
  punish players who reposition.
- The Cold slow and the Nature reduced healing are natural PvP tools, which
  gives elemental weapons a PvP role in addition to Mob weaknesses.
- Run energy that drains faster with carried weight makes a heavily loaded
  player easier to catch, which strengthens the Wilderness risk and reward.

### Hostile Flag

Planned. PvP should be possible, but the game should encourage interesting
social decisions rather than constant kill-on-sight behavior. The direction:

- Players receive a hostile flag when they attack or damage another
  non-criminal player first.
- The flag lasts around 15 minutes.
- Hostile players cannot safely enter larger cities.
- Other players can attack hostile players without penalty.
- Guards may stop or attack hostile players near lawful areas.

### Criminal Reputation

Planned. Criminal status is a reputation with several levels, not a simple
boolean. The levels could be Lawful or Trusted, Neutral, Suspicious, Criminal,
Outlaw, and Notorious or Most Wanted; the names can change. Criminal status
deepens when a player repeatedly commits crimes, such as attacking or killing
neutral or lawful players.

### Criminal Consequences And Recovery

Planned. Consequences can include:

- Some NPCs refuse to trade or help.
- Higher prices and taxes.
- Restricted access to large cities, where guards attack or block entry.
- Reduced or more expensive insurance.
- Bounty hunter gameplay.
- Other players can kill criminals without penalty.
- Main city services become unavailable at higher criminal levels.

Players can reduce criminal status over time or through payment or atonement:
paying fines, completing atonement tasks, waiting out lower-level reputation
damage, turning in contraband or bounty targets, or using special NPCs.

### Criminal Gameplay

Planned. Criminal status is punishing but still playable, a dangerous lifestyle
rather than a dead end. Criminal players get alternate systems: outlaw camps,
black markets, fence NPCs, smuggling quests, illegal vendors, and later
criminal factions. An NPC that turns hostile toward a criminal, such as a city
guard, stays an NPC; disposition changes, not actor kind, as
[NPC And Mob System Design](NPC_AND_MOB_SYSTEM_DESIGN.md#faction-disposition-and-invulnerability)
describes.

## Gameplay Rule Areas

Not implemented. Rule areas wait until the project has a larger authored map
with meaningful locations and boundaries; the development Worlds are test maps
and define no areas. Until then, player versus player follows the Shard's rule
set everywhere, NPC services and resource nodes work wherever they are placed,
and the death rules are the same everywhere.

### Decided

- Gameplay rule areas are authored content policies inside the World. They are
  never represented as SimulationAssignments or worker ownership boundaries.
- The first version keeps two areas: the Safe City Rule Area and the Open Risk
  Rule Area. Everything outside the safe city is unsafe. Civilized and
  wilderness areas can be split into separate policies later.

The **Safe City Rule Area** has:

- No PvP.
- Instant logout.
- NPC vendor, bank, Recovery Storage, and insurance NPC access.
- Equipment and inventory management.
- Later crafting stations, quest NPCs, and social services.

The **Open Risk Rule Area** has:

- PvP.
- Simple Mobs.
- Gathering and loot containers.
- Management of carried inventory under the server's action and policy rules.
- Durable corpse custody at death under the current protection rules.
- A body that stays in the world after logout, as
  [Logout And Disconnect Rules](#logout-and-disconnect-rules) describes.

### Direction

The world is divided into legal and safety areas rather than only PvP-on and
PvP-off areas:

- **Cities** are safe hubs: no PvP, quest givers, the bank, crafting stations,
  the marketplace, profession trainers and vendors, social areas, guards, and
  later guild and player services. Large cities restrict or deny access to
  heavily criminal players.
- **Civilized areas** are safer open-world areas outside the cities, with
  regular quests, professions, gathering, Mobs, and medium-tier progression.
  PvP may be technically possible there, but attacking or killing a player
  causes severe criminal penalties, so killing someone needs a strong reason.
- **The Wilderness** is a permanent high-risk area with full PvP, full loot on
  death with the usual exceptions, rare resources, dangerous Mobs, high-value
  loot, criminal activity, outlaw camps and black markets, and later world
  bosses or other contested content. It also gives players reasons to
  cooperate, not only to kill on sight.

## Logout And Disconnect Rules

Implemented with one body time for the whole world: until gameplay rule areas
exist, a body stays 20 seconds everywhere. The table of body times per rule
area below is the later design.

### The Body That Stays

Implemented. When a joined player's connection ends while its session goes on,
the character's body stays in the world without a player. This holds alike for
a voluntary leave, a lost or timed-out connection, and a connection that the
server ends because the client broke the protocol, flooded it, or failed. The
leave is answered at once, so the player returns to character select, and the
answer says how long the body stays.

- The body stands where it was and does not move: its walk ends, an attack in
  its windup is cancelled and its target dropped, gathering stops, and an open
  corpse or interaction closes. It does not fight back.
- Everything else stays live. Other players see it, Mobs and players can target
  and hit it, it takes damage and regenerates as usual, and it counts as a
  player for Mobs and nearby world actors.
- The body stays 20 seconds after the connection ended. Every hit it takes
  sets its end to 20 seconds after that hit when that is later, with no upper
  limit, so a fight keeps it in the world.
- When its time is up, the body leaves the world, and its place and vitals are
  saved as at any leave.
- A body that dies dies as any player: the death event, the corpse, and the
  loot rules apply. It never respawns: once its death committed, it leaves the
  world, saved as its respawn would leave it, at the World spawn with full
  health and mana.
- A player who enters the same character again while the body stands resumes
  it where it stands, with its health and mana, and its time ends.
- A connection that the network lost, and only that, keeps the World on the
  player's screen: a notice says that the connection was lost and counts down
  20 seconds while the client enters the same character again by itself, which
  resumes the body. After those seconds, or when the join is refused for good,
  the player returns to character select, which says that the connection could
  not be restored. Every end that the server or the client decided returns to
  character select, or to the login screen when the account session ended,
  with the reason.
- After a voluntary leave, character select shows how long the body still
  stands, counting down. The count is the least time, since hits extend it, so
  it never keeps the player from entering.
- While the body stands, the account cannot enter another character; it is
  told that its previous character is still in the world for a short while.
- The spent arrows and the quest credits of the character still commit while
  the body stands, and a kill that the body tagged or helped with still counts
  for its quests.
- An action that the player sent just before the connection ended, such as
  moving, equipping, or looting an item, still completes, and the body shows its
  outcome: what it wears, carries, and looted. The body leaves only after that
  action completed.
- Logging the account out, logging in again, or letting the account session
  expire does not shorten the body: it stays its full time whatever the player
  does. A new login or a logout from elsewhere throws a client that still plays
  the character out within the session heartbeat interval, or at once when it
  asks for an item, corpse, quest, or look change, and the character stays as a
  body. The new login may enter the same character and resume the body; another
  character waits until the body is gone.
- The body leaves at once only when its session itself ends: when its lease
  expired because nobody renewed it, when GameService no longer accepts the
  session, such as after a newer worker runtime took the Shard over, and when
  the worker stops, which saves it like a connected player.
- Development bots follow the same rules.

### What A Character Keeps

Implemented. A character keeps where it stands, the way it faces, its health,
and its mana across a leave, a logout, a disconnect, and a worker restart, and
enters the World again in that place with those vitals. The place counts only
in the World it was saved in and only while that World's collision is
unchanged, so a saved place is never inside geometry that moved; otherwise the
character enters at the World spawn, still with its health and mana. Logging
out does not heal: a wounded character comes back wounded and regenerates as
usual. Dying and respawning are unchanged, as
[Health, Death, And Respawn](#health-death-and-respawn) describes: a character
that logs out while dead comes back as its respawn would leave it, at the World
spawn with full health and mana. The worker saves every 30 seconds, a body
too, and whenever a character leaves the world, so a crash of the worker loses
at most the last 30 seconds.

### Decided

Logout behavior depends on the character's current gameplay rule area:

| Rule area | The character's body stays in the Shard after logout or disconnect |
| --- | --- |
| Safe City | No, logout is instant |
| Open Risk | 5 minutes |
| Civilized, later | About 30 seconds |
| Wilderness, later | About 5 minutes |

- A player who reconnects while the body is still in the world resumes control
  of that same body.
- Combat resets or extends the timer, so players cannot use logout or a
  disconnect to avoid danger.

## Professions

Implemented: Mining and Woodcutting gathering without experience or levels. No
other profession exists yet. Profession definitions, recipes, crafting
stations, and resource nodes for the other gathering professions are planned.

### Decided

Gathering professions:

| Profession | Produces |
| --- | --- |
| Mining | Ore, stone, and gems |
| Woodcutting | Wood for bows, crossbows, and staffs |
| Herbalism | Herbs for Alchemy |
| Hunting | Hides, meat, and bones, including skinning |
| Fishing | Fish for Cooking |

Crafting professions:

| Profession | Produces |
| --- | --- |
| Smithing | Metal weapons, metal armor, and arrowheads |
| Leatherworking | Leather armor |
| Tailoring | Cloth armor |
| Fletching | Bows, crossbows, arrows, and bolts |
| Tinkering | Fantasy firearms, shot and powder, and gadgets such as bombs |
| Artificing | Staffs, other magic weapons, and relics |
| Alchemy | Healing, mana, resistance, and cleanse potions |
| Cooking | Food |

- Profession levels and experience are defined in
  [Progression And Roles](#progression-and-roles).
- Each armor material has its own crafting profession: Smithing for metal,
  Leatherworking for leather, and Tailoring for cloth. The material decides no
  combat rule; an item's [gear stats](#gear-stats) do.
- Elemental weapons are crafted in the normal weapon profession and require
  rare elemental materials, for example fire essence from fire Mobs.
- Tinkering belongs to the technology cultures, such as goblins, dwarves, and
  gnomes.
- Trading is a playstyle, not a profession with experience.
- There is no Salvaging for now. Breaking items down into materials can be
  added later, either as its own profession or as part of the crafting
  professions.

### Gathering

#### Decided

- Gathering requires a tool of the resource node's tool kind in the Tool
  equipment slot, such as a pickaxe for an Iron Vein or a Woodcutting Axe for an
  Oak Tree. A better tool later needs content only.
- One click gathers continuously: one guaranteed yield every cycle until the
  node depletes, carried storage is full, the weight cap is reached, the tool is
  unequipped, or the player moves or closes the interaction.
- Resource nodes are shared by every player on the Shard. A node holds a few
  charges, depletes for everyone when the last is taken, and returns after a
  respawn delay. Everyone gathering it stops when it depletes.
- Node charges are live Shard state, so a server restart refills every node; a
  durable node state can become an opt-in later, as for boss corpses.
- A yield goes into carried storage by the
  [carried acquisition](INVENTORY_AND_DEATH_LOOT_DESIGN.md#carried-acquisition)
  rule, and gathered resources can be sold to an NPC vendor.
- There is no gathering success chance and no profession experience yet; both
  belong to profession progression.
- Fishing needs no resource node and is not implemented yet. A character fishes
  in any water whose water body has a fishing table, with a fishing rod in the
  Tool slot, from land or from wading water. Every water body, or region of the
  sea, has its own fishing table, so different waters give different fish.

The resource node rules of the actor model are in
[Resource Nodes And Gathering](NPC_AND_MOB_SYSTEM_DESIGN.md#resource-nodes-and-gathering).

### Proposed

- Healing gear is mainly made by Tailoring and Artificing.
- Farming may be added later.

### Interdependence

Professions create real interdependence between players. Gatherers bring rare
materials from dangerous places, crafters turn them into weapons, armor,
potions, and food, traders move goods between cities, criminals smuggle or rob,
bounty hunters hunt criminals, and guilds may control resource areas.

## Economy

Implemented: one currency, Gold, with a starting balance, and one NPC vendor
with fixed prices. The currency and vendor rules are in
[Character Currency](INVENTORY_AND_DEATH_LOOT_DESIGN.md#character-currency) and
[Vendor Trades](INVENTORY_AND_DEATH_LOOT_DESIGN.md#vendor-trades).

### Decided

- The economy starts simple and NPC driven, with vendors and simple crafting,
  and becomes player driven later.
- There is one currency, a balance on the character instead of an item. It
  stays with the character on death and is global across every Shard.
- Vendors sell at an item's full value and buy at a smaller share of it, so
  buying and selling back never creates currency.
- Currency leaves the economy through vendor purchases and insurance, and later
  through talent respec fees. Consumed ammunition, potions, and food keep a
  steady demand for crafted goods.
- An auction house, direct player trading, regional markets, and advanced
  crafting wait until the core item and economy transactions are stable.

## Account And Character Rules

Implemented, except character deletion and changing a look in the game.

- Accounts support multiple characters from the beginning. The MVP allows at
  most 5 characters per account, a GameService setting.
- Character data is persistent.
- Each character owns its inventory, equipment, Bag custody, bank, Recovery
  Storage, currency, profession progress, quest state, and reputation state.
- Bank contents and capacity are per character, not account-wide.
- An account has one active client session, and one account and one character
  have at most one active simulation session at a time across every Fleet and
  Shard.
- Shard switching is allowed only after the character has fully left its
  current simulation session.
- Character creation chooses a body model and a look. Hair can later be changed
  in the game, such as at a barber; the rules are in
  [Equipment Visuals Design](EQUIPMENT_VISUALS_DESIGN.md#the-look-on-the-server).
- A new character starts with the starting currency balance.

## Achievements And Cloaks

Not implemented. Until the cloak window exists, no item can be worn as a cloak;
what that means in the game is in
[Game Features](GAME_FEATURES.md#characters-and-their-looks).

### Decided

- Cloaks are rewards for achievements that a character wears to show them off.
  A cloak is not a regular item: no vendor sells one, and it is not worn from
  the inventory.
- A character puts on a cloak it has earned in a window of its own.

### Open

- Which achievements exist, and which cloak each one rewards.
- Whether a cloak is earned by the character or by the account, and whether
  it can be lost.

## UI And UX Principles

### Proposed

RuneScape 3 shows what happens when interfaces accumulate over many years:
legacy and new layouts mixed, too many windows, too many abilities, and small
icons. This project sets rules from the start:

- Cap the number of active abilities. The ability bar has ten slots, and a new
  ability replaces an old one on it instead of adding a bar.
- Show danger in the world, not in the interface: ground markers and clear
  animations instead of meters and popups.
- Use a minimal HUD by default and show more only when it is needed.
- Keep a fixed layout where each element always lives in the same place.
- Put consumables on the action bar, with keys of their own, instead of
  clicking them in the inventory.

The inventory windows are the first permanent UI: dark panels with gold frames
and serif headings, at fixed places on the screen, on a UI kit whose theme holds
the whole look, so a new design changes the theme rather than the windows. The
other panels are still explicitly temporary, so they can move onto the kit and
follow these rules without migration. The inventory layout rules are in
[Inventory UI Layout](INVENTORY_AND_DEATH_LOOT_DESIGN.md#inventory-ui-layout).

## MVP

The MVP is a working agreement, not a permanent design lock. It keeps the first
build focused enough to become playable without losing the long-term identity,
and it avoids becoming a large feature collection before its loop works.

### Core Loop

The MVP proves this loop:

1. The player creates or selects a character.
2. The player selects and joins a Shard running the shared World content.
3. The player spawns in a safe city.
4. The player prepares inventory, equipment, Bag, and bank.
5. The player leaves the city into an unsafe open-world area.
6. The player gathers or loots a resource.
7. The player sells it to a simple NPC vendor or keeps it for later crafting.
8. The player fights a simple Mob or another player.
9. A player death applies transactional protection and corpse-loot rules.
10. The player returns to a city to claim Recovery Storage, bank, sell, equip,
    and prepare again.

Every step works today in the development Worlds, except that the safe city and
the unsafe area are not yet rule areas.

### MVP Slices

The MVP is built in named slices:

| Slice | Status | Scope |
| --- | --- | --- |
| Project foundation | Complete | Repository structure, backend solution, local infrastructure, configuration, and canonical topology |
| Account, character, and Shard join | Complete | Registration, login, characters, placement, exact-runtime tickets, and one active session per character |
| Unity connection and movement | Complete | Unity API and UDP flow, entity lifecycle, spatial interest, click-to-move with client-planned paths, prediction, reconciliation, interpolation, and checksummed collision |
| SimulationWorker performance baseline | Complete | Headless stress clients, active bots, visibility and packet reuse, bounded backpressure, and repeatable baselines |
| Items, inventory, equipment, and carry weight | Complete | The slot inventory, equipment with the ammunition slot, Bags, the Bank, Recovery Storage, carry weight and encumbrance, item policies, and insurance, as [Inventory And Death Loot Design](INVENTORY_AND_DEATH_LOOT_DESIGN.md) decides them |
| Vendor and gathering | Complete | One NPC vendor, persistent Gold, shared resource nodes gathered with a tool in the Tool slot, gathering through the item transaction service, and buying from and selling to the vendor |
| Target-based combat and simple Mob | Complete | Ranged, Melee, and Magic weapons with consumed ammunition or mana, target selection and auto attack, health and Normal damage, authoritative death events, aggressive Mobs with live loot, and a boss with a durable corpse |
| Death, Recovery, and corpse looting | Complete | The death partition, Recovery Storage, durable and live corpses, concurrent looting, Bag swaps, Loot all, insurance, and the combat death producer |
| Gameplay rule areas and presence lifecycle | Partly complete | Done: a body that stays 20 seconds everywhere after a leave or a lost connection, also across a logout or a new login, kept longer by every hit, and reconnect to the same body. Deferred until a larger authored map exists: content-authored Safe City and Open Risk rule areas, instant logout in the Safe City, and a five-minute body in the Open Risk area |

## Deferred Features

These do not block the first playable MVP:

- The civilized and wilderness rule-area split.
- The hostile flag, criminal reputation, and bounty hunting.
- Parties, chat, friends, private messages, and guilds, as
  [Social System Design](SOCIAL_SYSTEM_DESIGN.md) describes.
- An auction house, direct player trading, and regional markets.
- Crafting and professions beyond the first gathering loop.
- Advanced Mobs and bosses beyond the first boss.
- Insured stack quantities.

## Open Questions

- Should character deletion be available in the MVP?
- Should Shard switching have a cooldown after logout?
- Which races, if any, are added later, and do they affect access to cultural
  technology?
- What are the names and thresholds of the criminal reputation levels?
- Does gathering get a success chance per cycle once profession levels exist?
- The ability questions, such as which abilities exist and how they are
  earned, are in the
  [open questions of the ability design](ABILITY_SYSTEM_DESIGN.md#open-questions).
- The item balance questions, such as Bank unlocks and Recovery Storage expiry,
  are in the
  [open questions of the inventory design](INVENTORY_AND_DEATH_LOOT_DESIGN.md#open-questions).
