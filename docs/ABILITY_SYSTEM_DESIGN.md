# Ability System Design

This document is the source of truth for abilities: the pace they give combat,
the effects they are built from, what an ability definition holds, how an
ability's amount is calculated, cooldowns and casting, the target, the ability
bar and the action bar, and how the services share the authority. The auto
attack, dual wield, the gear stats, and the damage calculation order are in
[Combat Model](GAME_DESIGN.md#combat-model), which this document builds on.
Consumable items and their cooldowns follow the item rules of
[Inventory And Death Loot Design](INVENTORY_AND_DEATH_LOOT_DESIGN.md), and how a
Mob is defined is in [NPC And Mob System Design](NPC_AND_MOB_SYSTEM_DESIGN.md).

## Status

Implemented: the [ability definitions](#ability-definitions) as content, compiled
and validated into the ability catalog, as
[Abilities](../content/README.md#abilities) describes, with three abilities:
Heavy Strike, Fire Bolt, and Mend. The [amount](#amounts) calculation is shared
code. The one target of the [auto attack](GAME_DESIGN.md#auto-attack) exists,
as [Combat](GAME_FEATURES.md#combat) describes.

Implemented as well: using an instant ability whose effects all deal damage to a
hostile target. SimulationWorker takes an intent in the combat phase of the next
tick, checks the [requirements](#requirements) there, refuses an ability out
of range or while moving, spends the mana and the arrow, starts the ability's
own cooldown and the global cooldown, puts the caster in combat, rolls the
damage at once, and answers. The damage goes through the hit path of the auto
attack: a Melee ability's at once, and a Magic or Ranged ability's when its
projectile lands after the flight; the target enters combat when the hit
reaches it. It sends the owner
its running cooldowns on the join and after every change. Heavy Strike works end
to end. A released ability
plays the caster's attack clip as a placeholder, and a Magic or Ranged one
flies the projectile of its weapon's attacks up to the impact tick that its
release names. The messages are in
[Realtime Protocol](REALTIME_PROTOCOL.md).

Implemented as well: [casting](#casting) of a damage ability with a cast time,
which Fire Bolt proves. The cast starts in the combat phase with the global
cooldown and spends nothing, holds the auto attack, and releases at its release
tick through the same code as an instant ability; it cancels on the causes of
[Casting](#casting) as built. A Damage effect of a Magic or Ranged ability
flies at the projectile speed of the caster's main-hand weapon and lands
through the projectile path of the auto attack; this holds for an instant one
too. The client shows the character's own cast in a cast bar above the message
line, marks the slot of the cast, says that a press during the cast is not
sent, and walks no approach while the cast runs, as
[Combat](GAME_FEATURES.md#combat) describes.

Implemented as well: the Heal effect and the friendly target rule with the
caster as the fallback, which Mend proves. SimulationWorker resolves the
recipient at the target step of the [requirements](#requirements) and never
refuses a heal for its target: the named target when it is another living
character in the caster's view that the caster may not attack, by the same
rule that refuses an attack on it, and the caster in every other case, such as
no target, a Mob, a character that may be attacked, or a dead or unseen one.
Range and line of sight hold only toward another character. A heal needs no
weapon and never engages: it neither changes the attack target nor starts or
stops an attack, and it never changes its recipient's combat; it puts the
caster in combat only when another recipient is in combat as the heal lands,
and a heal on the caster itself leaves the caster's combat as it was. Its cast
holds the auto attack like any cast. The heal lands at the release, never as a
projectile, restores its amount up to the maximum health, and is never
critical, dodged, blocked, or reduced; it makes no random roll, so the damage
rolls after it stay as they were. `Healed` tells every viewer the health
restored, and the client shows it as a green number over the recipient. The
client sends a heal on a friend with the friend's id and every other heal
with no target, walks to a friend out of the range first, and never walks for
a heal on the character itself, as [Combat](GAME_FEATURES.md#combat)
describes.

Implemented as well: [the target](#the-target) in the client. A click selects
or attacks, `Tab` picks hostiles, a ring on the ground marks the target, and
the target frame and the abilities use it, as
[Combat](GAME_FEATURES.md#combat) describes.

Implemented as well: the ability catalog for GameService and the client, and
[the ability bar](#the-ability-bar-and-the-action-bar) in a combat HUD with a
player frame and a target frame. GameService serves the compiled catalog as a
content file, and the client resolves it at start like the other catalogs,
without their restart check, as
[Client And Server Agreement](PROJECT_ARCHITECTURE.md#client-and-server-agreement)
describes. The
bar has ten slots and shows the character's stored bar as the worker sends it;
the keys 1 to 9 and 0 or a click use a slot on the selected target. A slot shows a placeholder icon, its key, the running
cooldown and the global cooldown, and why it cannot be used now. A slot that
shows Out of range attacks a hostile target, which walks the character in, and
uses the ability once it stands still in range, as
[Combat](GAME_FEATURES.md#combat) describes. Every refusal shows its reason on a
line above the bar, and a tooltip shows the ability's numbers for the
character. The Debug menu (F2) keeps its Abilities tab as a check.

Implemented as well: the stored ability bar. GameService stores each
character's bar of ten slots, so it follows the character to every Shard and
client, and checks only its shape. A character without a stored bar, such as a
new one, and every development bot get the default bar: the abilities of the
catalog in ordinal id order from slot 1, as many as the slots take. This rule
stands in for [ability progression](#deferred-work), which decides later which
abilities a character has. SimulationWorker refuses an ability that is not on
the bar, right after the check that the ability exists, and stores a change
that names only abilities of its catalog; the bar can change at any time, also
in combat, and a change leaves the cooldowns as they are. A stored ability that
the worker's catalog lacks shows as an empty slot and stays stored until the
player puts something else in that slot. How the servers
implement it is in
[Target-Based Combat](SERVICE_FEATURES.md#target-based-combat).

Implemented as well: the Abilities window, which `K` opens. It lists every
ability of the catalog, which every character knows until
[ability progression](#deferred-work) decides which it has, and the player
drags an ability from it onto a slot of the bar. While the window is open, the
slots of the bar can be dragged too, to trade places or to empty a slot; with
it closed they do not drag, so a fight never rearranges the bar by accident.
One drop is one stored change of the whole bar, and the slots change only when
the worker sends the stored bar. The Debug menu's Abilities tab keeps its bar
section as a check. What the player sees is in [Combat](GAME_FEATURES.md#combat).

Implemented as well: [consumables](#consumables), with the Minor Healing Potion
and the Minor Mana Potion, which share one cooldown group; their numbers are in
[Abilities](../content/README.md#abilities). A right-click on a carried potion in
the inventory uses it, the worker checks it and GameService spends one, and the
tooltip shows what it restores and its cooldown, as
[Combat](GAME_FEATURES.md#combat) describes.

Implemented as well: [the action bar](#the-ability-bar-and-the-action-bar), a
second row of ten slots directly above the ability bar. GameService stores each
character's action bar of ten item definitions beside its ability bar and
checks only its shape; a character without a stored bar has an empty one, and
SimulationWorker stores a change only when every item on it is a consumable of
its catalog. A slot shows the item's icon, its key `Shift+1` to `Shift+0`, how
many the character carries in the Permanent Inventory and the equipped Bag, and
the running cooldown of the item's group; a slot of an item the character
carries none of is dimmed and keeps its item. A key or a click uses the item
through the same item operation as a right-click in the inventory. An item
dragged from any inventory window, also the Bank or a corpse, onto a slot puts
its definition there and stays where it was; any other item is refused with a
reason. While an inventory window is open, the action bar's slots can be
dragged to trade places or to empty a slot. What the player sees is in
[Combat](GAME_FEATURES.md#combat), and how the servers implement it is in
[Target-Based Combat](SERVICE_FEATURES.md#target-based-combat).

Planned: everything else below, in the order of [First Slices](#first-slices):
the target rules of the caster only and of no target, other action bar entries
such as food, drink, and mounts, the cast of other characters and of the target
in the target frame,
status effects, the Interrupt effect, cast animations and effects, and the icon
of a definition.

## Goals

- Combat is slower than in World of Warcraft. An ability is a decision, not a
  beat in a rotation.
- The auto attack stays the backbone of a fight, so weapon speed, dual wield,
  and gear keep their meaning.
- A new ability, potion, on-hit effect, or Mob ability is content, not code.
- The server decides everything. The client sends what the player wants and
  shows the result.
- An ability's tooltip shows the real numbers for the character that reads it.

## Decisions

1. Combat has two layers. [Effects](#effects) are the small things the server
   can do to a target, and several kinds of [triggers](#triggers) point at
   them. An ability is one kind of trigger.
2. Not everything is an ability. The auto attack keeps its own system and
   shares the damage rules. Quest rewards, trade, the Bank, and crafting stay
   the transactions of GameService that they are.
3. A character has one target, hostile or friendly. There is no second,
   friendly target and no focus target.
4. The ability bar has ten slots for abilities. A separate action bar has ten
   slots for everything else that is used, such as food, drink, potions, and
   mounts.
5. There are no player-made macros. A slot runs exactly one ability or one
   item.
6. An ability's amount is a flat base, a share of the weapon's damage, and a
   share of one stat, each part optional per ability.
7. Mobs use the same ability system with definitions of their own.
8. For now every ability is open to every character, and both bars can be
   changed freely. How abilities are earned is decided later.

## Pace

- The auto attack deals about half of a character's damage or more. Several
  seconds with nothing to press is normal and intended.
- Most abilities have a cooldown of 8 to 30 seconds. No ability exists only to
  fill the time between others, so no damage ability is free of a cooldown.
- A cast takes 1.5 to 3 seconds, long enough that standing still for it is a
  choice.
- Fights last long enough for a decision to matter, as the
  [time to kill](GAME_DESIGN.md#pvp-combat) and
  [Mob Power](GAME_DESIGN.md#mob-power) set.

These are the frame for content. The value of each ability is set in content
and tuned in play.

## Effects

An effect is one thing SimulationWorker does to one recipient. Each kind is
written once in code and takes its numbers from content.

| Effect | What it does |
| --- | --- |
| Damage | Deals an [amount](#amounts) of one damage type as an attack of one combat style |
| Heal | Restores an [amount](#amounts) of health |
| Restore mana | Restores an amount of mana up to the maximum, only from a [consumable](#consumables) |
| Apply status | Puts a status effect on the recipient for a time: a buff, a debuff, damage or healing over time, a slow, or a root |
| Remove status | Removes status effects of a kind, such as a cleanse |
| Move | Moves the caster, such as a dash or a blink |
| Interrupt | Ends the recipient's cast |
| Threat | Changes threat, such as a taunt, once [threat](GAME_DESIGN.md#threat) exists |

- Every effect names its recipient: the target of the trigger, or the one who
  triggered it. An ability holds a list of effects, so one ability may damage
  its target and heal its caster. The first abilities hold one effect each.
- Damage and Heal are the first effects built, and Restore mana for the
  potions. Status effects are a slice of their own, because they need time,
  stacking rules, and a place in the interface.

## Triggers

A trigger decides when effects happen and what they cost.

| Trigger | Started by | Rules of its own |
| --- | --- | --- |
| Ability | A slot of the ability bar, or a Mob's brain | Everything in [Ability Definitions](#ability-definitions) |
| On-hit effect | A hit of an auto attack | Triggers per hit, at full strength also from the off hand, as [Dual Wield](GAME_DESIGN.md#dual-wield) describes |
| Consumable | A slot of the action bar, or the item in the inventory | Spends the item; has its cooldown group and never the global cooldown, as [Consumables](#consumables) describes |
| Mob ability | The Mob's brain | The same definitions as a player's ability, in a catalog entry of its own |

The auto attack is not a trigger of this system. It keeps its swing timers and
windups, and it shares the damage rules with the Damage effect.

## Ability Definitions

Abilities are authored as content and compiled into an ability catalog, as
[Game Content](../content/README.md) describes for the other catalogs. A
definition holds:

| Field | Meaning |
| --- | --- |
| Id, name, description, icon | Identity and the texts of the tooltip |
| Combat style | Melee, Ranged, Magic, or none, which decides the attack rules of its damage |
| Weapon requirement | None, a combat style, or weapon families, checked against the main hand |
| Target rule | A hostile target, a friendly target with the caster as the fallback, the caster only, or no target |
| Range | The reach to the target; a Melee ability may use the weapon's range |
| Mana cost | Spent when the ability releases |
| Cast time | Zero for an instant ability |
| Cooldown | The ability's own cooldown |
| Global cooldown | Whether the ability starts and obeys the global cooldown |
| Usable while moving | Whether it may be used, and keeps casting, while the character moves |
| Effects | The list of [effects](#effects), each with its recipient and its amount |

In content the fields are `id`, `displayName`, `description`, `combatStyle`,
`weaponRequirement`, `targetRule`, `range`, `manaCost`, `castTimeSeconds`,
`cooldownSeconds`, `globalCooldown`, `usableWhileMoving`, and `effects`, with
the values and rules that [Abilities](../content/README.md#abilities) lists. The
icon is not a field yet.

- An attack ability generally requires a weapon of its combat style. Healing,
  defensive, movement, and utility abilities usually require none.
- Ground-targeted abilities, aimed with the cursor, add a target rule of their
  own in a later slice.
- A Mob's abilities are definitions in the same catalog format that no player
  can put on a bar. A Mob's combat profile names the abilities it may use, and
  its brain decides when.

## Amounts

The amount of a Damage or Heal effect is the sum of three optional parts:

```text
amount = base + weapon share x weapon roll + stat share x stat
```

| Part | Rule |
| --- | --- |
| Base | A fixed whole number. It does not grow with the character for now; growth by level or rank is added with ability progression |
| Weapon share | A percentage of one roll of the main-hand weapon's damage range, also for a dual wielder. A Ranged ability with a weapon share spends ammunition as an attack does and adds the ammunition's roll |
| Stat share | A percentage of one stat: Melee Power, Ranged Power, Magic Power, or Healing Power |

Examples of the shape, not of final values:

| Ability | Amount |
| --- | --- |
| A heavy Melee strike | 100 % of weapon damage + 40 % of Melee Power |
| A fire bolt | 30 + 80 % of Magic Power |
| A staff spell that follows the staff | 50 % of weapon damage + 60 % of Magic Power |
| A heal | 25 + 100 % of Healing Power |

- A Magic ability may have a weapon share or leave it out. Without one, a staff
  improves the spell through the Magic Power it carries.
- The amount replaces steps 1 to 3 of the
  [Damage Calculation Order](GAME_DESIGN.md#damage-calculation-order) up to the
  critical hit: the Power stat is not added a second time. From the critical
  hit on, a Damage effect follows the same order as an auto attack of its
  combat style: critical hit, dodge, block, Armor or Magic Defense with
  Penetration, and the elemental modifier.
- A Power stat is worth more in a stat share than in an auto attack, where ten
  points add one damage per second. An ability with a high stat share is
  therefore what rewards a character that gathers Power.
- Healing uses Healing Power and never Magic Power, as
  [Healing](GAME_DESIGN.md#healing) decides. A heal is never dodged, blocked, or
  reduced by a defense.
- All amounts are whole numbers, calculated with the deterministic math of the
  rest of combat: the weapon share and the stat share are added and divided by
  100 once, rounded half away from zero, and an amount is never below 0.
- The tooltip shows the amount for the reading character, with its parts, such
  as `62 damage (30 + 80 % Magic Power)`.

## Using An Ability

### Requirements

SimulationWorker accepts an ability only when all of this holds, and answers
with the reason otherwise, which the client shows:

- The ability is on the character's ability bar.
- The character is alive and not held by the
  [equipment change lockout](GAME_DESIGN.md#equipment-changes).
- The weapon requirement is met, the mana is there, and so are the arrows that a
  Ranged ability with a weapon share spends, one for each of its shots.
- The ability's cooldown and, when it obeys it, the global cooldown are over.
- The target fits the target rule and is in line of sight. A friendly ability
  has no refusal of its target: it lands on the caster when the target is not
  a friend, and an ability on the caster needs neither range nor sight.
- The character stands still, or the ability is usable while moving.

### Range

- SimulationWorker refuses an ability on a target out of range, and one that
  is not usable while moving while the character moves. It never walks for an
  ability.
- The client walks into range first, as it does for the auto attack, and sends
  the intent on arrival. A new move order from the player cancels it. For a
  hostile ability the walk is the auto attack's approach; for a friendly ability
  on a friend it walks toward the friend into the ability's range without an
  attack and without changing the target, and on the caster it never walks.
- An ability that is usable while moving does not walk. Out of range, it is
  refused.

### Casting

- An instant ability releases at once.
- An ability with a cast time starts its cast, shows a cast bar, and releases
  when the cast ends. The mana is spent and the cooldown starts at the release.
- A cast passes the same checks as an instant ability when it starts, and spends
  neither mana nor ammunition then. A character that casts is refused every
  ability, with "You are already casting."; that check comes directly after the
  equipment change lockout.
- SimulationWorker advances the casts in the combat phase after the projectiles
  that land and before the ability intents, in entity id order. Each tick it
  cancels a cast, in this order, when the caster died or left; when the ability
  is not usable while moving and the caster moves or has left the place where
  the cast started by more than 1 cm, the distance at which a walk counts a
  waypoint as reached, along the ground or up or down, so a walk that started
  and stopped between two combat phases, a teleport, and a fall cancel it as
  well; when the target died, left,
  or is no longer a valid target; and when the caster's equipment changed, the
  equipment change lockout holds it, or its weapons no longer meet the weapon
  requirement. At the release tick it cancels the cast without line of sight to
  the target, without the mana, or without the arrows of a Ranged ability with
  a weapon share, and releases it otherwise. Range is not checked again at the
  release.
- Between these checks a cast is cancelled at once, also of an ability usable
  while moving, when the caster's client joins again, since the new connection
  never saw the cast start, and when the caster changes place through a
  transition or an admin teleport.
- A friendly cast keeps the recipient it started with, whatever the client
  selects since. A recipient that is another character ends the cast when it
  died, left the caster's view, left the simulation, or may now be attacked,
  such as when the Shard starts to allow player versus player; a cast on the
  caster itself has no recipient to lose. At the release only a recipient that
  is another character needs line of sight.
- An Interrupt effect will cancel a cast too. A cancelled cast costs no mana and
  starts no cooldown of its own.
- Taking damage neither delays nor cancels a cast. Changing the ability bar or
  the selected target does not cancel it either.
- A Damage effect of a Magic or Ranged ability flies like the auto attack of the
  caster's main-hand weapon and lands after the flight; a Melee ability, and a
  weapon without a projectile, hits at the release.

### Cooldowns

- Every ability has its own cooldown.
- The global cooldown is 1.5 seconds. It starts when an ability that obeys it
  is used, at the start of a cast, and a cancelled cast does not give it back.
- Defensive and movement abilities are generally free of the global cooldown,
  set per ability.
- Consumables never start or obey the global cooldown. Each has a cooldown
  group, such as the shared potion cooldown of
  [Magic And Mana](GAME_DESIGN.md#magic-and-mana), as
  [Consumables](#consumables) describes.
- Mana and ammunition are the only resources. No ability builds or spends a
  resource of its own.

### Abilities And The Auto Attack

- An instant ability goes beside the auto attack. It does not reset a swing
  timer and does not cancel an attack that winds up.
- While a cast runs, no auto attack starts, and an attack that winds up when
  the cast starts is cancelled at no cost. After the cast, the auto attack
  begins again as after any interruption, with the rhythm rule of
  [Dual Wield](GAME_DESIGN.md#dual-wield).
- An ability used on a hostile target starts the auto attack on it, when the
  character was not attacking it already.
- A friendly ability never engages: it keeps the attack target and starts no
  attack. An attack on a hostile goes on after the heal's cast as after any
  cast.

### Consumables

A consumable is an item definition that the ability catalog names with its
cooldown group, its cooldown, and one to four effects, as
[Abilities](../content/README.md#abilities) describes. As built:

- A consumable lands on its user only, with a Heal or a Restore mana effect of
  a base amount: no weapon share, no stat share, no random roll, and never a
  critical hit. A heal sends `Healed`; restored mana sends no event.
- The use is an item operation in the character's queue of item operations. The
  worker checks it when it starts there, not when it arrives, in this order:
  the character lives, the item is a consumable, no other use of the character
  is on its way, its cooldown group is not cooling down, and at least one
  effect would restore something. A character whose combat is not active,
  such as during a place change, is refused with `combat_unavailable`, as an
  ability intent is. A refused use never reaches GameService.
- GameService spends one item of the definition from the first carried stack:
  the Permanent Inventory before the equipped Bag, each by slot. Never the
  Bank, Recovery Storage, or equipment.
- A committed spend starts the group's cooldown at once, and the effects land
  in the next combat phase, after the abilities and before the attacks. A
  failed spend starts nothing.
- A character that dies while the spend is on its way keeps the spent item and
  the started cooldown but gets no effect, also when it lives again by the time
  the spend commits. The combat session marks the use as void when the death
  begins. A character that lives on through a place change or a reconnect
  during the spend gets the effects. A character that is dead when the effects
  would land gets nothing either.
- An answer of GameService that may hide a commit, a timeout, an unreachable
  service, or a server error, asks again with the same operation id, at most
  three calls in all, half a second apart, which GameService answers from the
  stored result once the first call committed. Every repeated call counts as
  `retried` in `simulation_worker.combat.consumables`. When every call ends so,
  the use ends as not committed, counts as `uncertain`, starts no cooldown,
  and the client reloads its inventory. Such a use may still have spent the
  item without an effect: that is the one way a potion can be lost.
- A use needs no global cooldown and starts none. It ignores the equipment
  lockout, a cast, movement, combat, range, and the bars, cancels nothing, and
  leaves the attack target and the combat state as they were.
- Every consumable of one group shares its cooldown, so the two potions share
  one. The cooldowns live in the simulation beside the ability cooldowns and
  are lost at a logout.

## The Target

A character has one target at a time. The client keeps it; the worker keeps
only the target of the auto attack, and every ability intent names its target.

- A left click on a Mob, or on a character that can be attacked, makes it the
  target and attacks it, as [Auto Attack](GAME_DESIGN.md#auto-attack)
  describes.
- A left click on a character that cannot be attacked makes it the target
  without any action, so a heal can follow, and ends an attack on another
  target, because the one target is no longer the hostile. Party frames do the
  same for a visible living member.
- `Tab` makes the nearest hostile the target: a character that may be attacked
  by the rule of the click, within 40 m, in front of the camera, and in line of
  sight from the character's eyes. Each further press goes on to the next
  nearest that this round of presses has not picked, and after the last one
  the round starts again from the nearest. A target that changes in any other
  way starts a new round. `Tab` keeps what the character does: a character
  that attacks goes on attacking the new target, and a character that does not
  attack only selects it.
- `Escape` with nothing else to close releases the target and ends the attack.
- Any other action in the world except examining and inviting to a party, such
  as walking away, talking, or gathering, ends the attack, or the character
  would turn back by itself, and keeps the target, so the next ability or click
  goes on with it.
- An auto attack that starts on another target, such as one an ability started,
  makes that the target. An auto attack that ends, whatever ended it, keeps the
  target.
- The target stays until the player picks another or releases it with `Escape`,
  or until it dies or leaves the view, the character dies, or the connection
  ends.
- A ring on the ground marks the target, red for a hostile and green for a
  character that cannot be attacked.

How the target rule of an ability reads the target:

| Target rule | Hostile target | Friendly target | No target |
| --- | --- | --- | --- |
| Hostile | Used on it | Refused with a notice | Refused with a notice |
| Friendly, caster as fallback | Used on the caster | Used on it | Used on the caster |
| Caster only | Used on the caster | Used on the caster | Used on the caster |

An attack ability never picks a hostile for the player. A healer that wants to
heal another character clicks it first and clicks the hostile again to go on
fighting.

The target frame shows the target's name, health, cast, and status effects.

## The Ability Bar And The Action Bar

| | Ability bar | Action bar |
| --- | --- | --- |
| Slots | 10 | 10 |
| Holds | Abilities | Usable items and other actions that are not abilities: food, drink, potions, mounts |
| Global cooldown | Per ability | Never |

- Neither bar grows. A new ability takes the place of another on the ability
  bar instead of adding a bar.
- A slot shows its icon, its key, the cooldown as it runs, and why it cannot be
  used now: no mana, out of range, wrong weapon, or no fitting target.
- An action bar slot names an item definition, not one stack. It shows how many
  the character carries, in the Permanent Inventory and the equipped Bag but
  never the Bank, and uses one from the inventory; the worker picks the stack as
  for any use. A slot keeps its item when the character carries none, dimmed
  with the count 0, and a use of it says so and sends nothing.
- As built, the action bar holds consumables only: the worker refuses a bar
  with any other item, and the client refuses such a drop before it sends.
  Food, drink, and mounts join it when they exist.
- The ability bar uses the keys `1` to `9` and `0`, and the action bar `Shift`
  with the same digits. With `Shift` held a digit uses only the action bar.
- Both bars are stored for the character, so they follow it to every Shard and
  client.
- For now both bars can be changed at any time. Whether a change is locked in
  combat is decided with ability progression. The client lets the ability
  bar's slots be dragged only while the Abilities window is open, and the
  action bar's only while an inventory window is open, so a fight never
  rearranges a bar by accident.

## Authority

| Part | Owns |
| --- | --- |
| Content and the catalog compiler | Ability definitions, their validation, and the shared rules that the server and the client both read |
| SimulationWorker | Every requirement, the cast, the cooldowns, the consumable cooldown groups, the amounts, the effects, status effects, and Mob abilities |
| GameService | The stored bars of a character, and the item transaction that spends a consumable |
| Unity client | The bars, the target frame, the cast bar, the notices, and the animations |

- The client sends one intent per use: the ability and the entity it is used
  on. The intent always names its target, so how a client picks the target can
  change without a change to the server.
- SimulationWorker takes an intent when it arrives only as far as the peer,
  the message, and the rate limit go. The ability takes effect in the combat
  phase of the next tick, in the order the intents arrived, after the
  projectiles that land and before the attacks, so its damage and a death it
  causes follow the same path as an attack's, and the answer goes out there.
- The client never predicts an ability. It shows what the server reports:
  started, released, cancelled, refused with a reason, and the cooldowns of the
  owning character.
- Cooldowns live in the simulation. Whether a long cooldown survives a logout
  is decided when an ability needs it.
- A consumable's use goes the path of the item operations: the worker checks
  it, GameService spends the item, and the worker starts the cooldown group and
  applies the effects. The client sends the item definition and never predicts
  the cooldown or the effect.

## First Slices

Slices 1 to 6 are built.

1. The foundation on the server: the ability catalog, the intent, the
   requirements, the cooldowns, the cast, and the Damage and Heal effects with
   their amounts.
2. One instant Melee ability on a hostile target, which proves the path from
   the key to the damage.
3. The ability bar and the target frame in the client, with `Tab`.
4. One Magic ability with a cast time and a mana cost, which proves casting,
   cancelling, and the pause of the auto attack.
5. One heal, which proves Healing Power, the friendly target, and the caster as
   the fallback.
6. The action bar with the first consumables.
7. Status effects, and on-hit effects on top of them.
8. Mob abilities.
9. Ground-targeted abilities with their aiming.

## Deferred Work

- Ability progression: how abilities are earned, and whether the base amount
  grows by level or by rank.
- Threat effects and the taunt, with the threat system.
- Channeled abilities.
- A weapon special attack with its own energy, as
  [Attacks And Abilities](GAME_DESIGN.md#attacks-and-abilities) mentions.
- Walking into a hostile ability's own range: the client walks in through the
  auto attack's approach, which stops at the weapon's range, so a hostile
  ability whose fixed range is shorter than the weapon's stops short and its
  queued use drops after five seconds.

## Open Questions

- Which abilities exist beyond the first three?
- Can a heal be a critical hit? As built, none is.
- Does a consumable cooldown survive a logout? As built, it is lost.
- Does a Mob's cast show the same cast bar and obey the same interrupt rules as
  a player's?
- Which status effects exist first, and how do two of the same kind stack?
