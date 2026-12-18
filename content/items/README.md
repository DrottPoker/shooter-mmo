# Item Catalog Authoring

This directory is the neutral source of truth for the shared item catalog:

- `catalog.json` holds the catalog id, the character item settings, the economy
  settings, categories, tags, tool kinds, equipment slots, weapon and
  ammunition families, the stat catalog, the stat rules, the Gear Power
  ceiling, and the retired ids.
- `definitions/<definition-id>.json` holds exactly one item definition. The file
  name must equal the `id` inside the file.
- `vendors/<vendor-id>.json` holds exactly one vendor profile. The file name
  must equal the `id` inside the file.

`tools/ItemCatalogCompiler` validates all of them and compiles them into
`src/Shared/WorldData/Generated/Items/core.item-catalog.json`, the runtime
catalog that GameService, SimulationWorker, and the Unity client read. The
general content rules are in [../README.md](../README.md), and the item rules
that this content feeds, such as Bags, policies, and vendor trades, are in
[Inventory And Death Loot Design](../../docs/INVENTORY_AND_DEATH_LOOT_DESIGN.md).

## Authoring Contract

`formatVersion` in `catalog.json` names the catalog format. It must equal
`ItemCatalogFormat.Version` in the WorldData runtime, and the compiler rejects
any other version, so a format change updates the compiler, the Item Catalog
window, this content, and the [test fixture catalog](#test-fixture-catalog)
together. The current format is 16, which added the stat rule
`offHandDamagePercent`, the share of its damage that a weapon in the off hand
deals; no reader accepts format 15 or older. The format contains these
separate concepts:

- **Character settings** in `character` set the base carry capacity and the
  slot counts of the permanent inventory and the bank that every new character
  starts with. They are content, not code.
- **Economy settings** in `economy` name the character currency with
  `currencyDisplayName`, such as `Gold`, trimmed and at most 32 characters, and
  set the `startingBalance` every new character receives, from 0 to
  1,000,000,000,000. They are content, not code. The balance itself is
  character state that GameService owns.
- **Categories** define one primary classification per item.
- **Tags** provide many-to-many Bag slot compatibility.
- **Equipment slots** have stable ids and are listed in display order. Each slot
  has a `maximumQuantity`: `1` for a slot that holds one item, more for a slot
  that holds a stack, such as an ammunition slot. The Bag slot must hold one
  item. Item definitions reference compatible slots explicitly.
- **Blocked equipment slots** on a definition stay empty while the item is
  equipped, so a two-handed weapon in the main hand keeps the off hand free and
  nothing can be equipped into a blocked slot. A blocked slot cannot also be a
  compatible slot.
- **Off-hand weapons** are `weapon` definitions whose `equipmentSlots` list
  `off_hand`, for [Dual Wield](../../docs/GAME_DESIGN.md#dual-wield). Such a
  weapon must be of a `melee` weapon family, must list `main_hand` as well, and
  must block no slot, so only a one-handed Melee weapon pairs with another. The
  compiler refuses any other with the definition's path, such as
  `definitions[3].equipmentSlots may contain 'off_hand' only for a melee weapon
  family.`. The Iron Sword fits both hands.
- **Player destroyability** in `playerDestroyable` is required on every
  definition and says whether the player may destroy the item. A protected
  quest item can never be player-destroyable.
- **Default policies** in `defaultPolicies` are server-owned policy ids,
  separate from category and tags: `protected_on_death` and `insured`, as
  [Item Policies](../../docs/INVENTORY_AND_DEATH_LOOT_DESIGN.md#item-policies)
  describes. An `insured` default needs non-stackable equipment.
- **Bag layouts** contain contiguous stable slot indices. General slots
  configure no tags. Specialized slots configure one or more accepted tag ids.
- **Weapon families** in `weaponFamilies` name a combat style (`melee`,
  `ranged`, or `magic`), the ammunition family a `ranged` family fires, and the
  `projectileSpeed` of its attacks in metres per second. A `ranged` family needs
  an ammunition family and a positive speed. A `melee` family has neither and
  hits at once. A `magic` family has no ammunition family, and its attacks cost
  mana instead; the `staff` family's bolts fly at 20 m/s. Every family also
  names its `windupSeconds`, from 0 to 5: an attack starts at once and releases
  its blow, arrow, or bolt that much later, when the body's attack clip strikes
  or looses, so a weapon's `attackIntervalSeconds` must be longer. The families
  are `sword` (0.35 s), `axe` (0.6 s), `bow` (0.8 s), and `staff` (0.15 s).
- **Ammunition families** in `ammunitionFamilies` group ammunition. Any
  ammunition of a weapon family's ammunition family works with every weapon of
  that family.
- **Weapon data** in a definition's `weapon` block names its weapon family and
  damage type (`normal`, `fire`, `cold`, `nature`, or `shadow`), the integer base
  damage roll from `minimumDamage` to `maximumDamage`, the
  `attackIntervalSeconds` between attacks, the attack `range` in metres, and the
  `manaCost` of every attack, from 1 to 1,000,000 for a weapon of a `magic`
  family and 0 for every other weapon. Every `weapon` definition has exactly
  this block, and no other definition has it. The shipped weapons and their
  numbers are listed in [Combat](../../docs/GAME_FEATURES.md#combat).
- **Ammunition data** in a definition's `ammunition` block names its ammunition
  family and the integer damage range from `minimumDamage` to `maximumDamage`
  that every shot rolls and adds to the weapon's roll, as
  [Damage Calculation Order](../../docs/GAME_DESIGN.md#damage-calculation-order)
  describes. Both numbers are required, and a number the block leaves out is
  refused with its field path, such as
  `definitions[0].ammunition.maximumDamage`. The range must satisfy
  `0 <= minimumDamage <= maximumDamage <= 100,000`, so `0` to `0` is ammunition
  that adds nothing. The Bronze Arrow adds 1 to 3. Every `ammunition`
  definition has exactly this block, and no other definition has it.
- **Level requirements** in `requiredCharacterLevel` are at least 1 on every
  definition. GameService refuses to equip an item into any equipment slot while
  the character's level is lower. The compiler accepts up to the absolute limit
  of 10,000; the highest level a character reaches is `maximumCharacterLevel`
  in the [progression rules](../README.md#progression-rules), and GameService
  refuses to start with an item that requires more.
- **Item value** in a definition's `value` is its base price in whole currency
  units, from 0 to 1,000,000,000. Vendors sell and buy at a share of it, and `0`
  means vendors never trade the item.
- **Tool kinds** in `toolKinds` are identities, such as `pickaxe` and
  `woodcutting_axe`, that name what an item serves as a tool for. The list is
  required and may be empty. A resource profile in the actor catalog names the
  tool kind it requires, as
  [Resource Nodes And Item References](../README.md#resource-nodes-and-item-references)
  describes.
- **Definition tool kinds** in a definition's `toolKinds` list at most 8 tool
  kinds. Only a definition compatible with the `tool` equipment slot may have
  tool kinds, because gathering requires an item with the required tool kind
  equipped in that slot, such as the Starter Pickaxe for `pickaxe`.
- **The stat catalog** in `stats` names every [gear stat](../../docs/GAME_DESIGN.md#gear-stats)
  in display order. Each entry has an `id`, a `displayName`, the `baseValue`
  that every character has without gear, a `highestValue` that a character's
  stat never passes, or `0` for none, and its `gearPowerValueHundredths`, the
  Gear Power value of one point in hundredths, so `200` is 2. The ids are
  exactly the stats whose effect is coded in `GearStatIds` in the WorldData
  runtime: `health`, `mana`, `melee_power`, `ranged_power`, `magic_power`,
  `healing_power`, `critical_chance`, `armor`, `magic_defense`, `penetration`,
  `block_chance`, and `dodge_chance`. An unknown id and a missing id both fail
  compilation, and only the order is free. The base and highest values are from
  0 to 1,000,000, a highest value above 0 is at least the base, the base of
  `health` is at least 1, and the Gear Power value is from 0 to 100,000. A
  chance (`critical_chance`, `block_chance`, and `dodge_chance`) counts whole
  percent points and has a highest value from 1 to 100. Every number is a whole
  number.
- **The stat rules** in `statRules` are the six tunables of the stat formulas
  and of Gear Power, as [Gear Stats](../../docs/GAME_DESIGN.md#gear-stats),
  [Gear Power](../../docs/GAME_DESIGN.md#gear-power), and
  [Dual Wield](../../docs/GAME_DESIGN.md#dual-wield) describe. They sit next to
  the stat catalog, where every reader of the stats already looks:
  SimulationWorker reads the first four and `offHandDamagePercent` from the
  compiled catalog for every hit, and the compiler needs
  `weaponDamageGearPowerValueHundredths` for a weapon's Gear Power. The section is required, every number is a whole number, and a
  number the file leaves out is refused with its field path, such as
  `statRules.armorHitFactor`:

  | Field | Shipped value | Allowed |
  | --- | --- | --- |
  | `powerPerDamagePerSecond` | 10, the Power of an attack's combat style that adds 1 damage per second, spread over the attack's interval, so 20 Melee Power adds 5 to an Iron Sword that hits every 2.4 seconds | 1 to 1,000 |
  | `criticalDamageBonusPercent` | 100, how much more a critical hit deals, so 100 doubles it | 0 to 1,000 |
  | `blockReductionPercent` | 75, the share of a blocked hit that the block takes off | 0 to 100 |
  | `armorHitFactor` | 4, how strongly the size of a hit counts against Armor and Magic Defense: a hit loses the share defense / (defense + 4 x the hit), so a defense equal to the hit removes 20 percent; a higher factor makes all defense in the game weaker | 1 to 100 |
  | `weaponDamageGearPowerValueHundredths` | 600, the Gear Power of one point of damage per second of a weapon's or ammunition's own damage, in hundredths like a stat's `gearPowerValueHundredths`, so 600 is 6, far less than the 20 that the same damage is worth as Power on gear | 0 to 100,000 |
  | `offHandDamagePercent` | 50, the share of its whole strike, roll and Power, that a weapon in the off hand of a dual wielder deals, and the share of its own damage that counts in the character's Gear Power there | 1 to 100 |
- **Definition stats** in a definition's `stats` list what the item gives while
  equipped, as `{ "statId": ..., "value": ... }` entries. The list is required
  and may be empty. Each `statId` names a stat of the stat catalog at most once,
  and each `value` is a whole number from -1,000,000 to 1,000,000 that is not
  0, so a stat may also lower what a character has. Only a definition with an
  equipment slot may have stats. The compiled definition lists its stats in the
  order of the stat catalog, whatever order its author wrote, and the Item
  Catalog window saves them in that order.
- **Gear Power** of a definition is never authored. The compiler computes it
  and writes it into the compiled definition as `gearPowerTenths`, in tenths,
  so `375` is a [Gear Power](../../docs/GAME_DESIGN.md#gear-power) of 37.5.
  It is the sum over the item's stats of `value x gearPowerValueHundredths`
  of that stat, and for a definition with a `weapon` block its own damage:
  damage per second, the middle of the damage range over
  `attackIntervalSeconds`, times `weaponDamageGearPowerValueHundredths` of the
  stat rules, whatever the weapon family's combat style. In hundredths the
  weapon adds `(minimumDamage + maximumDamage) x
  weaponDamageGearPowerValueHundredths x 1000 / (2 x interval in
  milliseconds)`, where the interval is rounded to whole milliseconds once.
  Both parts are added in whole numbers and rounded once to tenths, halves away
  from zero, so a negative stat lowers it and an Iron Sword, 11 to 19 every 2.4
  seconds, 6.25 damage per second, has 375. Mana cost and range add nothing, and an
  ammunition definition has no Gear Power of its own: its damage counts in the
  character's Gear Power with the weapon that fires it, at that weapon's speed
  and with the same `weaponDamageGearPowerValueHundredths`, through
  `GearPower.OfAmmunition`, so Bronze Arrows, 1 to 3, add 5 to a Training
  Shortbow of speed 2.40. A weapon in the off hand counts in the character's
  Gear Power with its stats in full and its own damage at
  `offHandDamagePercent`, rounded once, through `GearPower.OfOffHandWeapon`, so
  a second Iron Sword there adds 18.8; the item's own Gear Power, which its
  tooltip shows, stays 37.5. A definition whose Gear Power would pass
  100,000,000 in either direction fails compilation. `GearPower.OfDefinition` in
  the WorldData runtime is the one computation.
- **The Gear Power ceiling** in `gearPowerCeiling` is the most Gear Power an
  item of a required level should have, as
  [Gear Power](../../docs/GAME_DESIGN.md#gear-power) describes: `atLevelOne` for
  `requiredCharacterLevel` 1 and `perLevel` more for every level above it, both
  in whole Gear Power, so 60 and 15 give 60 at level 1, 75 at level 2, and
  195 at level 10. The section is required, every number is a whole number, and
  a number the file leaves out is refused with its field path, such as
  `gearPowerCeiling.perLevel`:

  | Field | Shipped value | Allowed |
  | --- | --- | --- |
  | `atLevelOne` | 60, the ceiling of required level 1 | 0 to 10,000,000 |
  | `perLevel` | 15, what every further required level adds | 0 to 10,000 |

  An item whose Gear Power is above the ceiling of its required level is a
  warning, never an error: the catalog still compiles, saves, and bakes, and an
  author may keep the item as it is. An item exactly at its ceiling has no
  warning, and there is no floor. `tools/ItemCatalogCompiler` prints one line
  per such item to standard output after its summary, on a compile and on
  `--verify`, such as `Warning: armor.leather_jerkin: required level 1 allows
  Gear Power 60, and the item has 62.`, and still exits with 0. The Item
  Catalog window shows the warning on the item's `Required Character Level`
  field, marks the item in the list, and lists the warning in the problems
  panel, as [Unity Editor Workflow](#unity-editor-workflow) describes.
  `ItemCatalogWarnings.Find` in the WorldData runtime is the one check, and
  nothing at run time reads the ceiling. With the shipped values no item is
  above its ceiling: the Iron Greataxe, the highest, has 43.
- **Vendor profiles** in `vendors/` describe what an NPC vendor sells and buys.
  They are described in [Vendor Profiles](#vendor-profiles).
- **Retired ids** in `retired` list every category, tag, equipment slot, and
  definition id that was released and later removed. A retired id can
  never return with any meaning.

Code requires only the ids that rules give a meaning to: the `weapon`,
`ammunition`, `bag`, and `quest_item` categories and the `bag` equipment slot.
The `tool` equipment slot is optional, but only a definition compatible with it
can carry tool kinds. The combat styles, damage types, and stats are a closed
set in code, because the combat rules and the damage colors give each of them a
meaning, and a new stat needs its effect coded once. Every other category, tag, slot, family, tool kind, and vendor is
content.

Unit weight, carry capacity, and the Bag carry-capacity bonus use unitless,
non-negative integer values in `unitWeight`, `baseCarryCapacity`, and
`carryCapacityBonus`. Physical measurement units and decimal weight values are
not part of the contract; do not add such fields. The balance scale is one
ammunition unit `1`, a one-handed weapon about `100`, and base character carry
capacity `2000`, so 1000 spare arrows use half of the base capacity. A
stackable definition may only be compatible with equipment slots that hold more
than one unit, and one equipment slot holds at most the smaller of its own
maximum quantity and the definition's stack size.

Definition ids, tag ids, category ids, equipment slot ids, tool kind ids, stat
ids, vendor ids, and policy ids use canonical lowercase identifiers. They must
not be reused for a different meaning. The catalog id follows the `catalogId`
rule under [Rules](../README.md#rules).

Every authoring field is validated. Unknown JSON properties, duplicate JSON
properties, missing required values, unknown references, duplicate ids, reused
retired ids, duplicate Bag slot indices, non-contiguous Bag layouts, invalid
weights, invalid stack limits, and structurally impossible combinations fail
compilation.

The format deliberately has no definition inheritance, default contents, or
definition-to-definition container references. Catalog reference cycles are
therefore not representable. Future item-instance placement still applies the
pure Bag containment-cycle rule.

### Vendor Profiles

A vendor profile describes what an NPC vendor sells and buys. A `vendor`
capability in actor content names it by `profileId`, so one profile can serve
several NPCs. Prices are named from the player's side and set in basis points
of the item value, where `10000` is the value itself:

- `id` is the vendor id, and `displayName` is shown in the client.
- `offers` is the ordered list of `{ "definitionId": ... }` entries the vendor
  sells, at most 32, each definition once. The client lists the offers in this
  order. An offered definition needs a positive value and no default policies,
  and it can never be a quest item. Offers have no stock limit.
- `purchasePriceBasisPoints` sets what players pay, from 1 to 1,000,000.
- `salePriceBasisPoints` sets what players receive when they sell, from 0 to
  1,000,000.
- `saleCategories` lists the item categories the vendor buys. It can never
  contain `quest_item`, and a vendor never buys an item whose value is 0.
- A vendor must offer at least one item or buy at least one category.

Every vendor's `salePriceBasisPoints` must stay below every vendor's
`purchasePriceBasisPoints` in the catalog, not only its own, so buying from one
vendor and selling to the same or another vendor can never create currency.

`VendorPricing` in the WorldData runtime is the one price rule. The Unity client
shows prices with it and GameService charges them with it, so a shown price and
a charged price cannot differ for the same catalog. A purchase costs
`ceil(value * quantity * purchasePriceBasisPoints / 10000)`, and a sale pays
`floor(value * quantity * salePriceBasisPoints / 10000)`. Both use exact decimal
arithmetic, and a total above the maximum balance of 1,000,000,000,000 is out of
range. A sale whose total rounds down to 0, such as two Bronze Arrows of value
1 at `4000`, is refused with `vendor_will_not_buy`, so the vendor never takes an
item for nothing.

The shipped `vendor.city_general_store`, "General Store", is the profile of the
Trade capability of Mira the Quartermaster (`npc.city_services`). Its file,
[`vendors/vendor.city_general_store.json`](vendors/vendor.city_general_store.json),
lists its offers in display order. It sells at `10000` and buys every category
except quest items at `4000`, so selling three Iron Ore of value 10 there pays
12, and selling one Wolf Pelt of value 15 pays 6.

## Revisions And Structural Changes

The compiler sorts all unordered content before hashing it. Authoring order does
not affect the result, except for equipment slots, the stat catalog, and vendor
offers, whose order is their display order.

- The complete runtime catalog has one deterministic `revision`. It covers the
  format version, the character and economy settings, every identity including
  the tool kinds, the slot quantities and order, the weapon and ammunition
  families, the stat catalog with its order and numbers, the stat rules, the
  Gear Power ceiling, every definition fingerprint, every definition's value, tool
  kinds, combat data, stats, and level requirement, every vendor profile
  including its offer order, and the retired ids. A definition's computed
  `gearPowerTenths` is not hashed, because it follows from hashed content; the
  runtime verifier recompiles the catalog, so a reader always gets the computed
  value whatever the file says.
- Every item definition has a deterministic `structuralFingerprint` covering
  rule-affecting fields: category, tags, weight, stack limit, equipment
  compatibility, blocked equipment slots, player destroyability, default
  policies, and Bag layout.
- Combat data, stats, the stat catalog, the stat rules, the Gear Power
  ceiling, level requirements, values, tool kinds, vendor profiles, economy
  settings, and equipment slot reordering alter the catalog revision but do not
  alter an item's structural fingerprint, because none of them changes custody.
- A name alters neither. Every `displayName`, also of a stat, and the
  `currencyDisplayName` are required here, but the compiler writes them only
  into the item text table, as
  [Text Tables](../README.md#text-tables) describes, so a rename leaves the
  compiled catalog and its revision as they are.
- Structural fingerprints hash their own version,
  `ItemCatalogFormat.StructuralFingerprintVersion`, instead of the catalog format
  version. A new format that only adds non-structural fields, such as values,
  tool kinds, vendor profiles, the economy settings, mana costs, family
  windups, stats, the stat rules, Gear Power, or the Gear Power ceiling,
  therefore keeps every
  persisted definition compatible and needs no item migration or development
  database reset. Change that version only when
  the meaning of a structural field changes, together with the migration that
  [Changing A Content Format](../README.md#changing-a-content-format) describes.
- The client presentation file has its own `presentationRevision`, which covers
  its format version and its entries only, never the rules. A rules change
  leaves the presentation file and its revision as they are, and a presentation
  change leaves the catalog revision and every fingerprint as they are. The
  client accepts a presentation file with any runtime catalog, as
  [Unity Editor Workflow](#unity-editor-workflow) describes for the
  presentation file.

After a compile, inspect the `structuralFingerprint` of every changed definition
in the diff of the runtime catalog. A rules edit that does not touch custody,
such as a value or a level requirement, changes the catalog revision without
changing a structural fingerprint, and a rename changes neither.

GameService mirrors the catalog into PostgreSQL at startup and refuses to start
when the change would invalidate live state. The error names the affected
stable id:

- A structural definition change is accepted only when no item instance uses the
  definition.
- Lowering an equipment slot's maximum quantity is accepted only when no
  equipped stack is larger than the new maximum.
- Changing the character settings is accepted only while no character has item
  state, because every character copies them when its item state is created.
- The economy settings may change at any time. Only characters created later
  receive the new starting balance, and existing characters keep their balance.
- Values, tool kinds, and vendor profiles hold no item state, so they may change
  at any time. A tool kind or vendor profile that leaves the catalog turns
  inactive in the database, and an inactive vendor profile cannot trade.
- The stat catalog, the stat rules, the Gear Power ceiling, the stats of
  definitions, and their Gear Power are not stored in the database, so they
  may change at any time.
- A category, tag, equipment slot, or definition id that exists in the database
  must stay in the catalog or be listed as retired. GameService retires the row
  of a retired definition only when no item instance uses it, and of a retired
  equipment slot only when nothing is equipped in it. A retired row stays in the
  database, so audit records and old corpses keep their references.

Regenerating runtime JSON is never sufficient authorization to invalidate live
state. A change that live state depends on needs an explicit data migration. On
a local development database the documented alternative is a database reset,
described in
[Local Development](../../docs/LOCAL_DEVELOPMENT.md#reset-the-local-development-database).
GameService and SimulationWorker read the catalog from their build output, so
rebuild and restart both after a catalog change.

## Unity Editor Workflow

Open `MMORPG > Tools > Item Catalog` in the Unity project. The window edits the
authoring files in `content/items` and is not a second catalog: its live checks
call the shared compiler in `Mmorpg.WorldData`, and `Validate`, `Save`, and
`Save And Bake` run `tools/ItemCatalogCompiler`, which stays the validation and
structural fingerprint authority for backend development and CI. The window and
the Unity client read catalog JSON through one JsonUtility shape,
`ItemCatalogJson` in the WorldData runtime, so a new catalog field is added
there once.

1. Find definitions in the list by id, name, category, or tag, and narrow it with
   the category, tag, and `Problems` filters. `New`, `Duplicate`, and
   `Remove Draft` create, copy, and remove draft definitions. Hold Ctrl or Shift
   to select several definitions.
2. Edit the gameplay fields of this contract and the separate client
   presentation fields in the same window. With several definitions selected,
   every field applies to all of them, and a field whose values differ shows a
   dash. Id, display name, stats, Bag layout, combat data, and presentation are
   edited one definition at a time. A definition's `Value` field and its `Tool
   Kinds` flags, which list the catalog tool kinds, edit its economy fields. The
   `Stats` section has one row per stat the item gives, with a `Stat` choice
   labelled by the display names of the stat catalog, a whole-number `Value`,
   and `Remove`. `Add Stat` adds the first stat of the catalog that the item
   does not give yet, with the value 1.
3. Fix what the live check finds. A field with a problem turns red, the list
   marks its definition, and choosing a problem in the panel below selects the
   definition and its field. An item above the
   [Gear Power ceiling](#authoring-contract) of its required level is a warning
   instead: its `Required Character Level` field and its list entry get the
   warning style, the panel lists it, and `Validate`, `Save`, and
   `Save And Bake` still work.
4. Undo and redo with Ctrl+Z and Ctrl+Y or the Edit menu; every edit is one step
   in `Edit > Undo History`. Unsaved edits survive script reloads, as
   [Unity Content Tools](../README.md#unity-content-tools) describes, and
   closing the window asks whether to save them.
5. Follow [Item Icons](../../docs/ART_PIPELINE.md#item-icons) for the visual
   references, generation prompt and review. Choose an icon Sprite below `Assets/Content/Items/Icons`, one
   Sprite per file. The folder is an Addressables folder entry, so the window
   stores the icon's address, such as `Items/Icons/<file>.png`, not the image,
   in the presentation file. An item may stay without an icon until approved
   client art exists; the inventory then shows the shared placeholder icon
   `Items/Icons/placeholder.png`.
6. Select `Validate` to run the strict command-line compiler against temporary
   files. It writes nothing.
7. Select `Save` to write `catalog.json`, one file per definition, one file per
   vendor profile, and the client presentation file, without replacing the
   runtime gameplay catalog. The files of removed draft definitions and removed
   vendor profiles are deleted.
8. Select `Save And Bake` to validate and atomically write the authoring files,
   the deterministic runtime gameplay catalog, and the client presentation
   file, and the item text table. Unchanged files are not rewritten, so a
   rename rewrites only the authoring file and the text table. Structural,
   added, and removed definitions are reported against the previous runtime
   catalog, and structural changes require explicit confirmation.

Expected result: before a write the window shows which gameplay and
presentation revisions the change produces, the status then reports `Item
catalog saved and baked successfully.` with the compiler output, and the
`--verify` command under [Compile And Verify](#compile-and-verify) passes.

The `Definitions | Vendors` toolbar toggle switches the window to the vendor
profiles. Vendors mode lists them with a problem filter and `New` and `Remove`
actions. A new profile offers nothing, sells at `10000`, buys at `4000`, and
buys no category until one is chosen. For one selected profile the window edits
`Vendor Id`, `Display Name`, `Selling Price (basis points)` for
`purchasePriceBasisPoints`, `Buying Price (basis points)` for
`salePriceBasisPoints`, the `Buys Categories` flags without the quest item
category, and the ordered offers. `Add Offer` lists only definitions that a
vendor may offer and that the profile does not offer yet, and each offer has
`Up`, `Down`, and `Remove`. Live validation marks findings on the vendor and
field they belong to. Renaming or removing a profile does not change actor
content, so a vendor capability that names the old id fails validation until it
is updated in Actor Studio.

- Definition ids already present in runtime JSON are locked and cannot be
  deleted or reused. Retired ids can never be taken by a new definition. A new
  id remains editable until its first successful bake.
- The character and economy settings, categories, tags, tool kind identities,
  equipment slots, weapon and ammunition families, the stat catalog, the stat
  rules, the Gear Power ceiling, and retired ids are edited by hand in
  `catalog.json`. The window keeps them
  unchanged when it saves. To retire a released definition, move its id to
  `retired.definitions` and delete its definition file.
- The window loads only authoring files that the compiler accepts, so fix a
  hand edit that breaks the catalog before you open it.

Edit the client presentation catalog at
`src/Client/Assets/Content/Items/Presentation/item-presentation-catalog.json`.
Addressables delivers it in the player or an [asset release](../../docs/DEPLOYMENT.md#asset-releases).
It maps every gameplay definition id to an optional icon address below
`Items/Icons/`, an optional prefab presentation key, and the look of the item
on a body. It holds no name: the client reads an item's name from the item
text table, as [Text Tables](../README.md#text-tables) describes.

- `garments` names the garment textures the item shows when worn, such as
  `WoolRobe`, at most four. `loweredGarments` names those it shows instead
  while its wearer has lowered it, such as `WoolHoodDown` for the hood. `dyes`
  holds the colors of their dye channels as `#RRGGBB` with upper-case digits,
  at most three, or none for their natural colors. Lowered garments and dyes
  need garments. The Item Catalog window edits them as comma-separated lists,
  and `ItemGarmentTests` requires that every item of the `head`, `body`, `legs`,
  `hands`, `feet`, or `back` slot shows garments that every body's appearance
  catalog has, in its own slot, with no more dye colors than they have dye
  channels; see [Equipment Visuals Design](../../docs/EQUIPMENT_VISUALS_DESIGN.md#items).
- `attachment` names the attachment an item holds on the socket of its
  equipment slot, such as `IronSword` for the Iron Sword in `main_hand`, or is
  empty. The window edits it as `Attachment`, and `ItemAttachmentTests` requires
  that every body's appearance catalog has it and that every equipment slot of
  the item is its socket; see
  [Attachments](../../docs/EQUIPMENT_VISUALS_DESIGN.md#attachments). A Tool slot
  item may name a tool attachment instead, such as `MiningPickaxe` for the
  Starter Pickaxe and `WoodcuttingAxe` for the Woodcutting Axe, which the body
  holds only while its character gathers; `ToolInUseTests` requires that only
  items of the Tool slot name tools; see
  [Tools In Use](../../docs/EQUIPMENT_VISUALS_DESIGN.md#tools-in-use).

Icon files are client-owned assets below `Assets/Content/Items/Icons` and use
one Sprite per file. Save an icon as a transparent PNG of 256 by 256 pixels. The
client's icon import rules make every image in that folder a UI Sprite, as
[Unity Client Architecture](../../docs/UNITY_CLIENT_ARCHITECTURE.md#item-operations-and-catalog)
describes. The presentation file has its own deterministic presentation
revision, which covers presentation only. The client loads it once, accepts it
when its format version is current and its stored revision matches its entries,
and caches the lookup; it never compares it with the gameplay catalog, so a
rules change needs no new presentation file and no client build for it. An
item without an entry shows the placeholder icon and no garment, attachment, or
tool, and an entry for an id the gameplay catalog does not know is ignored.
Exact coverage stays a rule of the repository: the Item Catalog window adds an
entry for every new definition, drops the entries of removed ones, and refuses
to validate or save a presentation file without exactly one entry per
definition, and `CheckedInPresentationHasExactCoverageAndDeterministicRevision`
in `ItemCatalogEditorTests` requires it of the committed files. Both use
`ItemPresentationCoverage.Check`. Presentation fields never alter gameplay
structural fingerprints, and inventory responses therefore carry definition ids
and instance state, never icons or complete definitions.

A failed validation writes nothing. A failed multi-file bake restores every
previous file. Correct the field paths that the error names, or select `Reload`
to return to the checked-in content, then run the `--verify` command below to
confirm that the checked-in runtime content still matches the authoring files.

## Test Fixture Catalog

`tests/Fixtures/ItemCatalog` holds a second, test-owned catalog in the same
format: `content/items` with neutral `fixture.*` definitions and
`content/development/item-packages.json`, plus its compiled
`generated/Items/core.item-catalog.json`. Rule tests in .NET and Unity use it,
so changing game content or balance never breaks them. Its economy differs from
the game content: the currency is named `Fixture Coins` and new characters start
with a balance of 0. Its only vendor profile, `vendor.fixture_store`, offers
`fixture.arrow`, `fixture.potion`, `fixture.pickaxe`, and `fixture.pack`, sells
at `10000`, and buys every fixture category except quest items at `4000`.
`fixture.pickaxe` provides the `pickaxe` tool kind, and `fixture.tunic` gives
5 Health and 2 Armor; its stat catalog, stat rules, and Gear Power ceiling
have the same numbers as the game content. Recompile it after an
intentional change:

```powershell
dotnet run --project tools/ItemCatalogCompiler -- `
  --content-root tests/Fixtures/ItemCatalog/content `
  --generated-root tests/Fixtures/ItemCatalog/generated
```

`CompiledFixtureCatalogMatchesItsAuthoring` fails when the compiled fixture is
stale.

## Compile And Verify

From the repository root, compile an intentional authoring change:

```powershell
dotnet run --project tools/ItemCatalogCompiler
```

Verify that the checked-in runtime catalog matches the authoring files, as CI
does:

```powershell
dotnet run --project tools/ItemCatalogCompiler -- --verify
```

Expected result: both commands print the catalog id `core`, its SHA-256
revision, and the number of definitions, and they print the same revision. `--verify` writes nothing and returns exit code 1 for
malformed authoring, a definition file whose name does not match its id,
invalid rules, or stale runtime JSON. After the summary, both print one
`Warning:` line for each item above the
[Gear Power ceiling](#authoring-contract) of its required level, which changes
neither the output files nor the exit code; the checked-in content has none.
Neither command needs the Unity Editor.

Run the actor compiler afterwards when actor content refers to a changed item,
as [Compile And Verify](../README.md#compile-and-verify) describes.

To bake the gameplay and presentation catalogs without the window, such as after
editing the authoring files or the presentation file by hand, close the project
in every Unity Editor and run the batch bake; structural changes are baked
without asking:

```powershell
& "C:\Program Files\Unity\Hub\Editor\<version>\Editor\Unity.exe" -batchmode -nographics `
  -projectPath src/Client -executeMethod Mmorpg.WorldData.Editor.Items.ItemCatalogCommandLine.SaveAndBake `
  -quit -logFile -
```

Expected result: the log reports `Baked the item catalog`, and Unity exits with
code 0. A validation failure logs `The item catalog was not baked` and exits
with code 1.
