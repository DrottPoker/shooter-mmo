# Game Content

This directory holds every authored gameplay definition. It is the only place
where designers and tools change content by hand or through the Unity content
tools. Compiled data is generated from it and never edited directly.

- For gameplay, see [items](items/README.md), [Mobs](#mob-combat-profiles),
  [quests](#quests), [abilities](#abilities), [combat](#combat-rules),
  [progression](#progression-rules) and [appearance](#character-appearance).
- For maps, see [World manifests](#world-manifest), [underground rooms](#underground-room-maps),
  [collision](#collision-bounds) and [spawns](#spawn-authoring).
- For authoring, see [Unity tools](#unity-content-tools) and [text tables](#text-tables).
  [Compile and verify](#compile-and-verify) changes, then check
  [what to restart or release](#what-a-change-needs).

## Layout

```text
content/
  items/
    catalog.json                    character and economy settings, categories, tags, tool kinds,
                                    equipment slots, families, the stat catalog, the stat rules,
                                    tiers, retired ids
    definitions/<definition-id>.json one item definition per file
    vendors/<vendor-id>.json        one vendor profile per file
  combat/
    combat-rules.json               player combat rules, arrow batching, and Shard rule sets
  characters/
    appearance.json                 the kinds of a character's look, the body models with their
                                    options, and the equipment slots other players see
  progression/
    progression-rules.json          the highest character level, the level curve, Mob experience,
                                    and the level difference rails
  development/
    item-packages.json              item states for the development item tool
  actors/
    catalog.json                    factions, presentation, and activity, respawn, combat,
                                    brain, locomotion, loot, and resource profiles
    definitions/<actor-id>.json     one NPC, Mob, or resource node definition per file
  quests/
    catalog.json                    the active quest limit and the retired quest ids
    definitions/<quest-id>.json     one quest definition per file
  abilities/
    catalog.json                    the catalog id and the global cooldown
    definitions/<ability-id>.json   one ability definition per file
    consumables/<item-id>.json      what using one item does: its effects and cooldown group
  worlds/<world-id>/
    world.json                      World manifest read by both services: id, display name,
                                    client scene, ground height, bounds, places, transitions,
                                    and spawn
    actor-spawns.json               spawn points, groups, areas, and patrol paths
    collision.json                  collision source baked from the World scene
    rooms/<place-id>.json           optional: the map of an underground room built of a kit
```

One file per definition keeps reviews small and lets several people add or
change different definitions without merge conflicts in one large file. The
development Worlds themselves, their scenes, and their layouts are described in
[Development Worlds](../docs/DEVELOPMENT_WORLDS.md).

## Rules

- A definition file is named after its id: `definitions/weapon.training_shortbow.json`
  must contain `"id": "weapon.training_shortbow"`. Ids have at most 128
  characters, use lowercase letters, digits, `.`, `_`, and `-`, start and end
  with a letter or digit, and never use a Windows device name such as `con` or
  `nul` before the first dot.
- The `catalogId` of the item, quest, and ability catalogs is a lowercase
  letter followed by at most 63 lowercase letters, digits, `.`, `_`, or `-`,
  because GameService serves each catalog under its id below `/api/content`.
  The compilers reject any other catalog id.
- A definitions directory contains only `<id>.json` files. Hidden files are
  ignored; any other file or subdirectory fails compilation. `items/vendors`
  follows the same rules: `vendors/vendor.city_general_store.json` must contain
  `"id": "vendor.city_general_store"`. A catalog without vendor profiles may
  omit the directory.
- Every content file carries a format version, and its reader accepts only the
  version it implements. The item catalog format is described in
  [Item Catalog Authoring](items/README.md#authoring-contract). The actor
  catalog and every `actor-spawns.json` share one format, whose version is
  `WorldActorDataFormat.Version` in the WorldData runtime, and the quest catalog
  version is `QuestCatalogFormat.Version`.
- Every directory below `worlds/` except hidden ones is a World and must contain
  `world.json`, `actor-spawns.json`, and `collision.json`. Both World compilers
  fail on an incomplete World instead of skipping it, because the
  SimulationWorker cannot start a World without all three.
- `actor-spawns.json` must declare the `worldId` of its directory, and the World
  directory name must equal the manifest `worldId`.
- Every placed actor stands in a place of its World's `world.json`, and every
  point of its patrol lies in that same place, as
  [World Places](../docs/NPC_AND_MOB_SYSTEM_DESIGN.md#world-places) describes.
  The actor compiler fails otherwise.
- The item, actor, and quest compilers, and the services that load
  `combat-rules.json`, `appearance.json`, and `progression-rules.json`, parse strictly: unknown properties, duplicate
  properties, comments, trailing commas, and missing required values fail.
  `collision.json` is written only by the Unity collision bake.
- Files are written in the canonical format of the Unity content tools, so a save
  without changes produces no diff. Item files, including vendor profiles, use
  ordered DataContract JSON with two-space indentation. Actor and spawn files use
  JsonUtility JSON with four-space indentation and the shortest text for each
  float. EditMode tests fail when a committed item, actor, or spawn file is not
  canonical. Quest files are edited by hand in the same four-space JSON.
- Released definition ids are permanent. Item ids that reached runtime JSON are
  locked by the Item Catalog tool, and persisted state refers to them. A released
  item id that is removed moves to the catalog's retired ids and can never be
  reused.
- `development/item-packages.json` names item definitions for the development
  item tool. Its packages are checked against the compiled catalog by
  `ContentPackagesFitTheCompiledItemCatalog`, so a content change that breaks a
  package fails a test.

The item authoring contract is described in [items/README.md](items/README.md).
The actor and spawn model is described in
[NPC And Mob System Design](../docs/NPC_AND_MOB_SYSTEM_DESIGN.md).

## World Manifest

`world.json` is format 4, `WorldManifestFormat.Version` in the WorldData
runtime, and `WorldManifestValidator` checks it in GameService, in the
SimulationWorker, and in the Unity World builder. The game rule behind places is
decided in [Game Design](../docs/GAME_DESIGN.md) under Buildings And
Underground; this section is the file format.

- `bounds` is the rectangle on x and z that holds every place, at most 65535 m
  from the origin. Movement and routes stay inside it.
- `places` lists the parts of the map a character can be in, each with a unique
  `id`, a `kind` of `surface` or `underground`, and its own `bounds` inside the
  World bounds. Places never overlap or touch, and a World has at least one
  surface place.
- `undergroundStartZ` divides the map: every surface place ends at least 600 m
  south of it, and every underground place lies north of it, at least 200 m
  from every other underground place.
- `spawn` lies inside a surface place, at least 1 m outside every volume.
- `transitions` is the only way between places and may be empty. A transition
  has a unique `id` and exactly two `ends`. Each end names its `placeId`, a
  `volume`, an axis-aligned box inside that place, and an `arrival` with a
  position inside that place and a `yawDegrees`. A character whose position is
  inside the volume of one end stands at the arrival of the other end in the
  same tick. Volumes never overlap, and every arrival lies at least 1 m outside
  every volume, so a character that arrives is not sent back.
- An end with `"arrivalOnly": true` is arrival only: a character arrives at it
  and never goes through it, so the transition leads one way. Such an end
  leaves `volume` out, which reads as a volume of all zeros; a volume with any
  value other than zero is an error. `arrivalOnly` is `false`
  when it is left out, and at most one end of a transition is arrival only.
  The volume rules above and the spawn's clearance count only the volumes of
  ends that can be entered. The end that can be entered still has an arrival.
  Nobody arrives there, but it follows the rules of every arrival: it stands
  on walkable, clear ground inside its place, which the worker checks at start,
  and its `yawDegrees` faces away from the opening, which the client uses to
  turn the camera when a character arrives at the other end.
- Nobody is trapped: from every place that has a transition end, a chain of
  transitions, each entered at an end that can be entered, leads back to the
  place that holds the spawn. A place without a transition end needs no such
  chain.
- Every height, the ground height, the spawn, the volumes, and the arrivals,
  stays within 511 m of 0, which the snapshot record carries.

In a World with [room maps](#underground-room-maps), the underground places and
every transition with an end in one are not written by hand:
`MMORPG > Tools > Development Worlds > Sync Rooms To Manifest`, which the
World's rebuild runs first, writes them from the maps, as
[Underground Room Authoring](../docs/DEVELOPMENT_WORLDS.md#underground-room-authoring)
describes. Only the surface end of an opening whose entrance is `Custom` is
written by hand, and the sync keeps it as it stands. Everything else, the
surface places, the bounds, the spawn, and every other field, is the author's.

Development World 1 has one surface place over its whole bounds and no
transition. Development World 2 has underground places and transitions too,
which [Underground Area](../docs/DEVELOPMENT_WORLDS.md#underground-area)
lists. A World with a cellar below its surface, a stair down to it and back,
and a drop that leads only into it, looks like this:

```json
{
    "formatVersion": 4,
    "worldId": "example-world",
    "displayName": "Example World",
    "clientSceneName": "ExampleWorld",
    "groundHeight": 0.0,
    "bounds": { "minimumX": -200.0, "maximumX": 200.0, "minimumZ": -200.0, "maximumZ": 1000.0 },
    "undergroundStartZ": 800.0,
    "places": [
        { "id": "surface", "kind": "surface", "bounds": { "minimumX": -200.0, "maximumX": 200.0, "minimumZ": -200.0, "maximumZ": 200.0 } },
        { "id": "cellar", "kind": "underground", "bounds": { "minimumX": -50.0, "maximumX": 50.0, "minimumZ": 800.0, "maximumZ": 900.0 } }
    ],
    "transitions": [
        {
            "id": "cellar-stairs",
            "ends": [
                {
                    "placeId": "surface",
                    "volume": { "minimumX": 10.0, "maximumX": 12.0, "minimumY": -1.0, "maximumY": 2.0, "minimumZ": 10.0, "maximumZ": 12.0 },
                    "arrival": { "x": 8.0, "y": 0.0, "z": 11.0, "yawDegrees": 270.0 }
                },
                {
                    "placeId": "cellar",
                    "volume": { "minimumX": -2.0, "maximumX": 0.0, "minimumY": -1.0, "maximumY": 2.0, "minimumZ": 850.0, "maximumZ": 852.0 },
                    "arrival": { "x": 2.0, "y": 0.0, "z": 851.0, "yawDegrees": 90.0 }
                }
            ]
        },
        {
            "id": "cellar-drop",
            "ends": [
                {
                    "placeId": "surface",
                    "volume": { "minimumX": 30.0, "maximumX": 32.0, "minimumY": -1.0, "maximumY": 2.0, "minimumZ": 10.0, "maximumZ": 12.0 },
                    "arrival": { "x": 28.0, "y": 0.0, "z": 11.0, "yawDegrees": 270.0 }
                },
                {
                    "placeId": "cellar",
                    "arrivalOnly": true,
                    "arrival": { "x": 20.0, "y": 0.0, "z": 860.0, "yawDegrees": 0.0 }
                }
            ]
        }
    ],
    "spawn": { "x": 0.0, "y": 0.0, "z": 0.0, "yawDegrees": 0.0 }
}
```

## Underground Room Maps

An underground room that a World builds of an
[underground kit](../docs/ART_PIPELINE.md#underground-kits) is drawn as a map
of cells in `worlds/<world-id>/rooms/<place-id>.json`. The file name is the id
of the room's place in `world.json`. The map is the only source of the room's
place and of the transitions of its openings and drops: the Unity Editor's
Sync Rooms To Manifest writes them into `world.json`, as
[World Manifest](#world-manifest) says. The Unity World builder reads the file
with `JsonUtility`, checks it with `UndergroundRoomMap`, and
`UndergroundRoomLayout` turns it into the pieces of the kit, the floor, and
the room's footprint. No compiler and no service reads it. A generated list of
a World's rooms, `worlds/<world-id>/rooms/room-list.md`, lies beside the maps;
the map loader reads `*.json` files only.

| Field | Meaning |
| --- | --- |
| `formatVersion` | `2`, `UndergroundRoomMap.FormatVersion`, the only version read |
| `kit` | The kit the room is built of, `Masonry` or `Cave` |
| `roundCorners` | Optional boolean for the `Cave` kit. Default `false`. Turn it on to soften bends in the drawn outline at build time. |
| `atmosphere` | Optional lighting preset. Omit for the default underground light or use `Mineral` for blue-green light and closer fog. The builder stores the preset on the scene place. It has no effect on collision or visibility on the server |
| `origin` | The world `x` and `z` of the room's south-west corner, in meters. The place's bounds are the origin plus the map's size, 2 m per column and per row |
| `rows` | The cells, one string per row: the first row is the north row, the first character the west column |
| `levels` | Optional, all cells default to `0`. One character per cell in steps of 0.5 m. `0` to `9` and `a` to `z` encode levels 0 through 35. In `Cave` only, `A` to `Z` encode levels -1 through -26. A slope stores its low end. Rock and the cells of a `StairUp`, `Frame` or `Shaft` ignore the level. |
| `partitions` | Optional, none when left out, `Masonry` only: one character per cell for a wall inside the room on its west or south edge |
| `water` | Optional, no water when left out: one character per cell, `.` for a cell without water, the `mark` of the body of `waterBodies` whose water lies on it, or on a rock cell the `mark` of a water wall of `waterWalls`, as [Water](#water) describes |
| `waterBodies` | Optional, none when left out: the room's bodies of water, each a `mark`, an `id`, a `kind`, `Lake` or `River`, and a `surface`, and for a `River` the body it flows into or the `Outlet` it ends in, `to`, and optionally its `speed` |
| `waterWalls` | Optional, none when left out: the rock walls that water comes into the room through or leaves it through, each a `mark`, the `piece`, `Spout` or `Outlet`, and the `body` whose water comes through it, as [Water Through A Wall](#water-through-a-wall) describes |
| `pieces` | Each a `mark`, the `piece`, the name of a root of the kit's model, `turnDegrees` of 0, 90, 180, or 270, clockwise seen from above, and `east` and `north`, the meters from the cell's center, each from -1 to 1, so a piece can stand on the line between two cells |
| `openings` | Each a `mark`, the `piece`, one of the kit's openings, `toward`, `north`, `east`, `south`, or `west`, the way the opening leads away from its entry edge, the `transition` of the World it is an end of, and optionally `way` and `surface` |
| `drops` | Optional, none when left out: each a `mark`, `facing`, `north`, `east`, `south`, or `west`, the `transition`, and its `surface`. A drop is where a transition that leads only into the room arrives |

An opening's and a drop's fields:

| Field | Meaning |
| --- | --- |
| `surface` | The entrance at the transition's other end on the surface: `entrance`, the name of an entrance of the library, `Hatch`, `Mouth`, `Pit`, or `Custom`; `x` and `z`, its anchor in world meters; and `facing`, `north`, `east`, `south`, or `west`, the way a character walks out of it. `Custom` takes only `entrance`: the surface end is built by other code and written by hand in `world.json`. An opening without `surface` leads to another room: exactly one opening of another map of the World names the same transition. A drop always has a `surface` |
| `way` | An opening's only: `both`, the default when left out, or `out`. With `out` the opening leads only out of the room: its end on the surface is arrival only and its entrance is built in its closed look, so it needs a `surface` whose entrance has one |

The entrances, their measures, what each pairs with, and their closed looks are
in
[Underground Room Authoring](../docs/DEVELOPMENT_WORLDS.md#underground-room-authoring).
A `Hatch` pairs with a `Shaft`, a `Mouth` with a `Frame`, a `Pit` with a drop,
and `Custom` with any opening. A drop's mark stands in one cell of floor
without a piece; its end in the room is arrival only, at the middle of its cell
and the cell's height, facing `facing`, with no opening in the room.

The quarry mine's two openings, for example:

```json
"openings": [
    { "mark": "F", "piece": "Frame", "toward": "west", "transition": "quarry-mine-mouth",
      "surface": { "entrance": "Mouth", "x": 115.75, "z": -90.0, "facing": "west" } },
    { "mark": "L", "piece": "Shaft", "toward": "north", "transition": "quarry-mine-shaft",
      "surface": { "entrance": "Hatch", "x": 165.0, "z": -165.0, "facing": "north" } }
]
```

Each kit has a profile, `UndergroundRoomKit`, with the facts that the map and
the layout need:

| | `Masonry` | `Cave` |
| --- | --- | --- |
| Wall thickness | 0.4 m | 0.6 m |
| Wall variants along a run | `Wall`, `WallB` | `Wall`, `WallB`, `WallC` |
| `partitions` | allowed | not allowed: every character is `.` |
| Slope cells `n`, `e`, `s`, `w` | stair cells with the pieces `Stair05` and `Stair10` | ramps: no piece, the floor slopes |
| Half cells `/`, `\` | not allowed | a `WallDiagonal` |
| Chasm `~`, bridges `=`, `\|` | not allowed | `Curb` and `Bridge` pieces; a bridge crosses a chasm or water. The `Bridge`'s deck is 0.2 m thick and its beams reach 0.46 m below its top |
| Water | none in practice: water lies on no stair cell and borders none, and without ramps nothing leads out of it, so rule 14 fails; nor has the kit a curb for a deep bank | on flat and ramp cells and below a bridge, a `Curb` on every bank beside deep water |
| Water walls | none | `Spout`, `SpoutB`, `SpoutC`, its lip's end 0.25 m out from the wall's line and 1.9 m above its foot, its mouth 0.6 m wide; `Outlet`, `OutletB`, `OutletC`, its mouth 1.4 m wide from 0.9 m below its foot to 0.85 m above it; each with the wall's collider alone |
| Openings | `StairUp`, `StairDown` | `Frame`, `Shaft` |
| Floor margin, the floor drawn in under a wall | 0 | 0.2 m |
| Floor chunk, in cells | 2 | 4 |

A cell is 2 m by 2 m. Column `c` and row `r` count from 0 from the west and
from the north. The room's own space has its origin at the map's south-west
corner, x east, z north, and y up from the World's ground height, so the cell
at column `c`, row `r` of a map of `n` rows spans x from `2c` to `2c + 2` and z
from `2(n - 1 - r)` to `2(n - r)`, and a cell of level `l` has its floor at
`0.5 l` m.

[World Builder](../docs/DEVELOPMENT_WORLDS.md#underground) can paint a cave
and connect its surface entrances directly in this format.

For a cave, draw the outline with `#` and `.` and set `"roundCorners": true`
beside `"kit": "Cave"`. The builder cuts a diagonal through a wide floor
corner or opens half a cell at a thick rock corner. It looks for three
plain, dry floor cells in an L at one height opposite solid rock. The
outer ring, narrow passages, marked cells and hand-drawn `/` and `\`
stay as drawn. A new half cell takes its height from the floor. Keep the
original rock at level `0` in the file. The builder never rewrites the map.
Omit the switch for exact manual control.

For example, the same room with a west entrance `F` looks like this before
and after the build. Only the left column belongs in the map.

```text
Drawn       Built
#########   #########
#.......#   #/.....\#
#.......#   #.......#
F.......#   F.......#
#.......#   #.......#
#.......#   #\...../#
#########   #########
```

The characters of `rows`:

| Character | Cell |
| --- | --- |
| `#` | Rock: no floor |
| `.` | Floor |
| `n`, `e`, `s`, `w` | A slope cell that rises toward north, east, south, or west: a stair cell in `Masonry`, a ramp cell in `Cave` |
| `/` | A half cell whose diagonal wall runs from the cell's south-west corner to its north-east corner |
| `\` | A half cell whose diagonal wall runs from its north-west corner to its south-east corner |
| `~` | A chasm cell: open, without a floor |
| `=`, `\|` | A bridge cell crossed east-west or north-south, over a chasm, or over water when `water` marks the cell |
| Any other ASCII letter | The `mark` of an entry of `pieces`, a floor cell with that piece on it, of `openings`, or of `drops`, a floor cell without a piece |

The characters of `partitions`: `.` nothing, `|` a partition on the cell's
west edge, `_` a partition on its south edge, `L` both, `G` a gateway, an arch
with an iron gate, on its west edge, and `g` a gateway on its south edge.

A mark of `pieces` may stand in many cells. The names that the layout places
itself are not allowed there: `Wall`, `WallB`, `WallC`, `WallDiagonal`,
`Partition`, `PartitionB`, `Post`, `Arch`, `GateLeaf`, `Stair05`, `Stair10`,
`Curb`, `Bridge`, `StairUp`, `StairDown`, `Frame`, `Shaft`, `Floor`, `Spout`,
`SpoutB`, `SpoutC`, `Outlet`, `OutletB`, and `OutletC`.

A mark of a `StairUp` or a `StairDown` stands in exactly two cells, in line
along `toward`. Its entry edge is the edge of the first of them that faces
against `toward`, and the cell across that edge is its entry cell. A `StairUp`
is a flight out of the room through its wall, so its two cells lie in the
rock; a `StairDown` is a well in the room's floor. A mark of a `Frame` or a
`Shaft` stands in exactly one cell, the niche cell in the rock behind the
wall's line that holds the piece; `toward` points from the room into the rock,
the entry cell is the neighbor against `toward`, and the entry edge lies
between the two. The kit's pieces are described with the
[underground kits](../docs/ART_PIPELINE.md#underground-kits).

A cell is solid when it is rock, a cell of a `StairUp`, the niche cell of a
`Frame` or a `Shaft`, or outside the map, and open otherwise. A flat cell is a
`.` or a cell with a piece's mark; half, chasm, and bridge cells are not flat.
A cell's base is its level, for a slope cell its low end. A half cell has two
halves, each a triangle with two of the cell's edges: `/` has a north-west half
and a south-east half, `\` a north-east half and a south-west half. One half
is floor, its open half, and the other is rock.

### Water

Water lies on the floor of a room's cells, which keep their floor below it: the
`water` layer marks the cells and `waterBodies` declares the bodies. The
water follows the rules of the water on the surface, as
[Water Authoring](../docs/DEVELOPMENT_WORLDS.md#water-authoring) gives them:
it is waded from 0.5 m deep at 60 % of the speed and stops a walk where it is
deeper than 1.2 m. A body's fields:

| Field | Meaning |
| --- | --- |
| `mark` | One ASCII letter, declared once, that stands for the body in `water`; the letters of `water` are the marks of the bodies and of the [water walls](#water-through-a-wall) only, apart from the marks of `rows`, and no body and no water wall share a mark |
| `id` | The body's id in the room, lowercase letters and digits in parts joined by single dashes, such as `upper-pond`, unique in it. The builder names the body's objects and meshes by it in Pascal case, such as `UpperPond`, so the ids of a room also give names that differ in more than case. Its id in the World, which the bake and content such as fishing use, is `<place-id>-<id>`, such as `waterside-cave-river`, at most 64 characters long |
| `kind` | `Lake`, still water, or `River`, water that flows into another body |
| `surface` | The height of the body's surface in the room's space, in meters, so the water on a flat cell of level `l` is `surface - 0.5 l` m deep |
| `to` | A `River`'s only: the `mark` of the body it flows into, which may itself be a `River`, but no river flows on round in a ring; or the `mark` of its own `Outlet`, where it ends, as [Water Through A Wall](#water-through-a-wall) describes |
| `speed` | A `River`'s only, optional: how fast it flows in its middle, in m/s, above 0; `0.8` when left out |

World Builder uses ordinary lakes for [painted ponds](../docs/DEVELOPMENT_WORLDS.md#cave-brushes).
It recognizes an unlinked lake named `pond-1`, `pond-2` and so on by its
uniform bed 0.65 m below its surface, without bridges or water walls.
Keep other IDs for hand-authored lakes. The beach is a wet ramp rising
two levels to the bank. For example, on a level-zero floor the pond bed
and low end of the ramp use `B` (-1 m), with the surface at -0.35 m.
This extends the level alphabet of format 2. Existing maps need no conversion.

The waterside cave's river, which flows on into its lake, for example:

```json
"waterBodies": [
    { "mark": "r", "id": "river", "kind": "River", "surface": 1.65, "to": "l", "speed": 0.8 },
    { "mark": "l", "id": "lake", "kind": "Lake", "surface": 1.65 }
]
```

The depth of the water is the surface minus the floor, so a map gives a ford,
a beach, or a deep pool by its levels: a sill of flat cells 0.65 m below the
surface is waded, a ramp that rises out of the water is a beach, and a floor
1.2 m or more below the surface is deep water. The bake's deep water edges are
one-sided: they stop a walker in shallower water where the water reaches
1.2 m, and let a walker already that deep walk out. So a walker never wades
from shallower water into deep water, and a ford whose sill lies 1.2 m or more
below the surface is no way across. A curb keeps a walk on a bank out of deep
water, but not one that leaves a higher floor beside the bank, as water rule 8
below says. The map's rules keep every walker able to
leave the water, as rule 14 below says: since every dry floor beside the
water lies above its surface, water is left up a ramp that rises out of it to
dry floor, and shallow water beside deep water, such as a shelf, needs a way
out of its own. No piece stands in the water. A dry floor beside water lies at
least 0.3 m above its surface, `DeepWaterEdges.HeightAboveSurface` of the
shared simulation: the bake's deep water edges reach that high above the
surface, so one that lay higher than the floor beside the water would stand on
that floor as a wall.

A bridge crosses water as it crosses a chasm, a `=` or `|` in `rows` from a
floor at its level on one end to one on the other, but its cell is a cell of
the water, marked with the body's letter in `water`, between two flat cells of
that body at one level, the bed below it. The bridge's level is its deck's.
Keep the bridge's structure clear of the surface: its deck lies above the
surface by at least the larger of 0.3 m and how far the kit's bridge reaches
below its deck, 0.46 m for `Cave`, so its beams stay out of the water and its
deck above the baked deep water edges. The water runs on below the bridge over the
bed, which is floor, but water below a low bridge is closed to a walker in it:
a walker in the water passes below only where the deck's underside, the
deck's thickness below it, 0.2 m for `Cave`, lies at least a character's
height, 2 m, above the bed. So over a bed at 0 m a `Cave` bridge needs its deck
at 2.5 m, a level above a floor at 2 m, on raised ends that ramps reach, as the
waterside cave's has. Water beyond a lower bridge needs a way out of its own.

Everything else is derived from the cells, by `UndergroundRoomWater`:

- The surface of every body: a mesh that covers exactly its cells, also below
  a bridge, in quads of 1 m, at the body's surface, with the flow and the foam
  that the
  [water shader](../docs/ART_PIPELINE.md#water) reads.
- A river's flow, at its speed: from the cells that share an edge with the body
  it flows into, across that edge, and from every other cell toward its
  neighbors that lie fewer cells from those, so a river flows along its cells
  around a bend and through a change of width. A vertex takes the mean of the
  four quads around it and nothing from a quad outside the body, so the water
  runs at half its speed along a bank.
- A junction, the edges where two bodies of the same surface meet and the
  corners where they touch across a diagonal: the flow and the foam are 0
  there on both sides and come back over 2 m, so the two surfaces meet edge to
  edge at one level, still and without foam, and show no seam.
- Foam where a river runs shallow, full at 0.5 m deep or less and none from
  0.9 m, so it foams over a ford's sill.
- A waterfall where a river flows into a body whose surface lies at least
  0.3 m lower, over the one straight run of edges between them: its lip at the
  run's middle on the river's surface, as wide as the run less 0.1 m at each
  end, as deep as the river there, the water leaving it at 1.6 m/s, and its
  landing where that water reaches the lower surface, which water rule 6 keeps
  over a cell of the lower body. The river foams over the
  last 1.5 m before the lip, and the lower body churns and spreads around the
  landing, as the World Builder's `WaterfallShape` makes a lake do.
- A `Curb` on every bank beside deep water, as [The Layout](#the-layout) says.
- The water that comes in through a `Spout` and leaves through an `Outlet`, as
  [Water Through A Wall](#water-through-a-wall) describes.

#### Water Through A Wall

Water comes into a room through a wall and leaves it through one where a map
draws a water wall: a mark on a rock cell of the `water` layer, beside its
body, that `waterWalls` declares with the kit's piece that stands in the wall
there. The kit's `Spout` brings water in, high in the wall, and its `Outlet`
takes it out, at the water. The masonry kit has neither. A water wall's fields:

| Field | Meaning |
| --- | --- |
| `mark` | One ASCII letter, declared once, that no body and no other water wall has, which stands in `water` on exactly one cell: a rock cell that shares an edge with exactly one cell of its body, a flat cell that is neither a ramp nor below a bridge. That edge holds the piece |
| `piece` | `Spout`, a mouth in the wall from which the water falls into its body, or `Outlet`, a mouth at the water's level into which it flows out; the room's kit has the piece. The map names the kind only; which of the kit's variants stands there is the layout's choice |
| `body` | The `mark` of the body whose water comes through it. A body has at most one `Outlet` |

A `River` that ends in its `Outlet` names the Outlet's mark as its `to`, and
then flows into no body; a `River` that flows into a body has no `Outlet`. A
`Lake` may have an `Outlet`, and any body may have Spouts. The waterside cave's
upper pond, fed through its north wall, and its lake, which drains through its
south wall, for example:

```json
"waterWalls": [
    { "mark": "p", "piece": "Spout", "body": "u" },
    { "mark": "o", "piece": "Outlet", "body": "l" }
]
```

What the layout derives from them:

- The kit's piece of the kind stands on its edge in place of the wall variant
  that would stand there, in that variant's look, such as `SpoutB` for `WallB`,
  at the bank level, with the wall variant as its linings and a movement
  barrier above it, as [The Layout](#the-layout) says.
- A `Spout`'s water falls from the end of its lip, 0.25 m out from the wall's
  line in the middle of its edge and 1.9 m above the wall's foot, 0.06 m deep
  and as wide as the mouth, 0.6 m, less 0.05 m at each side, leaving the lip at
  1 m/s, onto its body's surface. Its column runs from the wall's line
  over the lip and falls with the spray of a waterfall, and its body churns and
  spreads around the landing as below a waterfall. Water rule 9 keeps the
  landing over a cell of the body. The falling water is one object per Spout,
  outside the wall's piece, so it stays in view when the cutaway cuts the wall
  down.
- A `River` that ends in its `Outlet` flows as one that flows into a body, but
  toward the Outlet's edge: the cell in front of the Outlet flows across that
  edge into the mouth, and every other cell toward its neighbors that lie
  fewer cells from it. It has no waterfall and no junction there.
- A `Lake` with an `Outlet` flows toward the Outlet's mouth, 1.4 m wide in the
  middle of its edge, from 3 m away, faster as it nears the mouth, at up to
  0.6 m/s at the mouth, and foams along the mouth, up to 0.6 there and none
  from 1 m out. Water on the rock's side of the wall's line, such as a lake
  that wraps around the end of a thin wall, lies around the wall from the
  mouth and does neither.

### Validation

`UndergroundRoomMap.Validate` returns every error, each a sentence that names
the file and, where it applies, the cell as `column <c>, row <r>` and the mark
of the opening or drop. The rules of the grid, 2 to 7 and 9 to 13, are checked
once the file passes rule 1 and its openings stand in their cells, and rule 14
last, once the map breaks no other rule:

1. `formatVersion` is 2; a map of format 1 is an error that names what format
   2 adds. `kit` names a known kit, `origin` holds `x` and `z`, `rows` is not
   empty and every row has the same length, and `levels`, `partitions`, and
   `water`, when given, have the shape of `rows`. Every character is one the format
   knows and the kit allows, and every opening's `piece` is one of the kit's
   openings. Every mark in `rows` is declared in `pieces`, `openings`, or
   `drops`, every declared mark is used, no mark is declared twice, and a mark
   is one ASCII letter other than `n`, `e`, `s`, and `w`. A `StairUp` or a
   `StairDown` stands in two cells, a `Frame`, a `Shaft`, or a drop in one.
   Every key of the file, at every level, is one of the format's: Unity's
   `JsonUtility` drops a key it does not know, so the loader reads the file's
   keys with its own reader, `UndergroundRoomJson`, and reports an unknown key
   with its path, such as `openings[0].surfce`, and a missing one, such as
   `origin.z` or a surface's `x`. A `Custom` surface gives no `x`, `z`, or
   `facing`.
2. Every cell on the map's outer ring is rock or a cell of a `StairUp`, a
   `Frame`, or a `Shaft`.
3. No two open cells touch only at a corner, with both cells between them
   solid. A half cell counts as open.
4. A slope cell has behind its low end a flat cell at its own level or a slope
   cell of its direction 1 or 2 levels lower, and at its high end a flat cell
   or a slope cell of its direction 1 or 2 levels higher; that difference is
   its rise. So slope cells may follow each other. For a ramp cell, each of the
   two cells beside it is solid, a ramp cell of its direction, level, and
   rise, or a flat cell no higher than its low end or no lower than its high
   end, so no floor crosses the ramp's side. The sides of a stair cell are not
   checked.
5. A `StairUp`: its two cells are in line along `toward`, its entry cell is
   flat, and the four cells beside its two cells are rock.
6. A `StairDown`: its two cells are in line along `toward` and have the same
   level, its entry cell is flat at that level, every other neighbor of its
   cells is rock or a flat cell at that level, and no partition or gateway
   lies on an edge of its cells.
7. A partition or a gateway lies between two flat cells of the same level.
8. A piece's `turnDegrees`, `east`, and `north` are in range, and it names no
   piece that the layout places. An opening's `piece` and `toward`, a drop's
   `facing`, and a surface's `facing` are among the allowed values, and every
   opening and drop names a transition. A surface names a known entrance that
   pairs with its opening's piece or with a drop. An opening's `way` is `both`
   or `out`, and one whose way is `out` has a surface whose entrance has a
   closed look, `Hatch` or `Mouth`. No two openings or drops of the room name
   one transition. A drop does not stand on an opening's entry cell.
9. The room has at least one opening, and every entry cell and every drop is
   reached from the first entry cell by steps between neighboring cells: from a `.` cell to a
   neighboring `.` cell of the same level, through a slope cell between its
   two ends, onto and off a half cell only across the two edges of its open
   half, onto and off a bridge cell's deck only along it, at the same level,
   never onto a chasm cell, and never across a partition; a gateway is passed.
   Below a bridge over water a walker in the water walks on its bed, across
   the bridge and along it to the bed of the bridge's next cell, as on a flat
   cell of the bed's level, where the bridge leaves a walker's height above the
   bed, as water rule 7 says. A cell with a piece does not count as walkable,
   but an entry cell always does. A step into water that reaches 1.2 m deep
   along the edge is made only by a walker already that deep, as water rule 7
   says, so no path leads from the dry floor through deep water.
10. A half cell has exactly one open half: the neighbors across both edges of
    that half are flat cells at the half cell's level, and the neighbors across
    both edges of the other half are solid.
11. Every neighbor of a chasm cell is solid, a chasm cell, a flat cell, or a
    bridge cell that the chasm cell lies beside, north or south of a `=`, west
    or east of a `|`. Every open neighbor has the chasm cell's level.
12. A bridge cell has at each end along it a flat cell without water or a
    bridge cell of its direction at its level, so no water, such as a brook
    that falls into the water below the bridge, lies at a bridge's end; that
    error names the bridge cell and the water. A bridge over a chasm has a
    chasm cell on each side. A bridge over water is a cell of the water and
    has on each side a flat cell of that body, both at one level, its bed, and
    the cells of one bridge over water share their bed. A bridge crosses a
    chasm or water, never a chasm on one side and water on the other. The
    error for a bridge left dry between cells of water says to mark it with
    the body's letter.
13. A `Frame` or a `Shaft`: its entry cell is flat, and its three other
    neighbors are rock or outside the map.
14. Nobody gets stuck: from every floor, dry or under water, whether or not a
    walk leads there, a walk reaches an opening's entry cell by steps between
    neighboring cells that keep their level, follow a slope, or go down. A
    character steps up at most 0.35 m,
    `CharacterCollisionSettings.Default.StepHeight`, less than a level, so it
    drops off a ledge or a ramp's side and climbs only a ramp or a stair cell.
    In the water the walk takes the steps of water rule 7. A cell with a piece
    traps nobody, since the piece blocks the way in as it blocks the way out,
    and a chasm has no floor to stand on: it is
    [closed for walking](#the-layout). Each trap, the neighboring floors
    without a way out, gives one error that names its lowest floor and counts
    the others, such as `the floor at column 10, row 3 (level 4 at 2 m) with 1
    more trapped beside it traps a walker`, and says what would fix it. For
    trapped water it also names each low bridge beside it with its headroom,
    such as `The bridge at column 5, row 3 leaves 1.8 m of headroom and a
    walker needs 2 m, so a walker in the water does not pass below it.`

The water's rules, in `UndergroundRoomMap.Water.cs`. Water rule 1 is checked
with rule 1, and water rules 3 to 9 once water rule 2 holds, after the grid's
rules. A cell's floor along an edge is its height at the edge's two ends, so a
ramp's side counts at both of its heights:

1. Every body of `waterBodies` has a mark of one ASCII letter that no other
   body has, an `id` of lowercase letters and digits in parts joined by single
   dashes that no other body of the room has and that makes a valid id in the
   World, a `kind` of `Lake` or `River`, and a `surface`. The names that the
   builder makes of the ids of one room, each in Pascal case, are unique
   ignoring case, so `pond-a1` and `pond-a-1`, or `pond-a` and `pon-da`, are not
   ids of one room; the error names both ids. A `River` names in `to` another
   body that it flows into, or an `Outlet` whose body is the river itself, and
   has a speed above 0, and the rivers flow into no ring; a `Lake` has neither.
   Every water wall of `waterWalls` has a mark of one ASCII letter that no body
   and no other water wall has, a `piece` of `Spout` or `Outlet` that the
   room's kit has, and a `body` that names a declared body. Every mark of
   `water` is a declared body's or water wall's, every body has at least one
   cell, and every water wall exactly one.
2. Water lies on a flat cell without a piece or on a ramp cell, or below a
   bridge whose sides rule 12 accepts, which reports one whose sides it does
   not; never on a piece's cell, rock, a stair piece's cell, a half cell, a
   chasm cell, an opening's cells or its entry cell, or a drop's cell. The
   error for a piece names the cell and the piece's mark.
3. The cells of one body are connected along their edges.
4. Every flat cell of a body lies below its surface, every ramp cell has its
   low end below it, and below a bridge the bed lies below it.
5. The water stays in: along every edge between a cell of a body and an open
   cell that is not of it, that cell's floor lies at least 0.3 m above the
   surface, so a dry floor beside water is a bank above it and no baked deep
   water edge stands on it. The edges of a junction, to a body of the same
   surface, and of a waterfall, from a river into the lower body it flows
   into, have water on both sides instead. No water borders a chasm, a
   bridge over a chasm, or a stair piece's cell. The floors at the ends of a
   bridge over water are banks as any other, and its deck lies at least the
   larger of 0.3 m and the kit's `BridgeStructureDepth`, 0.46 m for `Cave`,
   above the surface, so the bridge's structure stays out of the water; the
   error names the cell, the deck's and the surface's heights, and the lowest
   level for the bridge and its ends that works. Where two bodies touch at a corner, their
   surfaces are the same or lie at least 0.3 m apart, as for a fall in water
   rule 6, since the World Builder's validation, which the bake runs, requires
   two surfaces that touch within 0.25 m of each other to agree; the error
   names both cells.
6. A `River` shares an edge with the body it flows into, whose surface lies no
   higher. It meets that body at the same surface, a junction, or falls at
   least 0.3 m into it, more than the 0.25 m within which the World Builder's
   validation requires two touching surfaces to agree, over edges that form one
   straight unbroken run, the waterfall's lip. A fall lands over a cell of the
   body it falls into, at the landing the layout gives it, which lies further
   out from the lip the higher the fall; the error gives that distance and
   names the cell the water would land on. A `River` that ends in its `Outlet`
   flows into no body, and water rule 9 holds it instead.
7. A walker moves in water by these steps, in rule 9 and in rule 14, which
   gives every water a way out. The bake's deep water edges are one-sided: they
   stop a walker on dry floor or in shallower water where the water reaches
   1.2 m deep, `WaterRules.BlockDepth`, and let a walker already that deep walk
   on and out. So a step into water that reaches 1.2 m deep at an end of the
   edge between the two cells is made only by a walker already that deep, from
   water that deep along that edge. A walker is that deep on a cell whose
   water reaches 1.2 m everywhere, and on a ramp whose water reaches it only
   toward its low end when it came in at that end; from such a ramp the walk
   starts in its shallower part. So shallow water whose only way on leads into
   deep water traps a walker, such as a shelf beside a deep pool, or a ramp
   down from that shelf into the pool. A bridge over water has two floors: its
   deck, dry and crossed along it, and its bed. A walker in the water walks on
   the bed only where the deck's underside, the kit's `BridgeDeckThickness`
   below the deck, 0.2 m for `Cave`, lies at least a character's height,
   `CharacterCollisionSettings.Default.Height`, 2 m, above the bed. Below a
   lower bridge the water is closed, which is no error by itself, but water
   that it traps is one of rule 14.
8. Wherever the water reaches 1.2 m deep, `WaterRules.BlockDepth`, at an end of
   its edge with a dry open cell, that cell is a flat cell, which
   [the layout](#the-layout) lines with the kit's `Curb`, and the kit has a
   curb. A walk on the bank toward the deep water then stops on the bank
   instead of at the baked deep water edge in the water. The floors at a
   bridge's ends need no curb, since the walk goes on over the bridge. A curb
   stops a walk on the bank's own floor only. A floor that lies higher beside
   a bank, such as a bridge's raised end or a terrace above the bank, is a
   ledge like any other: a straight walk can leave it, pass over the curb's
   top or clear the curb while it falls, and land in the deep water. These
   rules do not keep anybody out of the deep water; rule 14 guarantees the way
   out of it.
9. A water wall's mark stands on a rock cell, not an open cell or an
   opening's, that shares an edge with exactly one cell of its body, and that
   cell is flat, neither a ramp cell nor below a bridge, so the piece stands in
   a straight wall at the bank level over a level bed. A partition, an
   opening, or a piece cannot share that edge, since a partition lies between
   two open cells, an opening's cells are not rock, and water rule 2 keeps
   water off an opening's entry cell and a piece's cell. A body has at most
   one `Outlet`, and a `River` that flows into a body has none: the error says
   to end it in the Outlet instead. A `Spout`'s water lands over a cell of its
   body, at the landing the layout gives it, as water rule 6 asks of a
   waterfall; the error gives the height of the fall and the distance from the
   lip and names the cell the water would land on.

Each water error names the body's mark and the cell and says what would fix
it, such as `the water 'r' at column 9, row 4 would run out over column 10,
row 4, whose floor beside it lies at 1.5 m; a floor beside water lies at least
0.3 m above its surface at 1.65 m. Mark that cell as water of the body, raise
its floor there to at least 1.95 m, or lower the surface to at most 1.2 m.`

Validated with the World's manifest, the map also needs its place to exist, to
be of kind `underground`, and to have exactly the bounds of its origin and
size, `2 * columns` by `2 * rows` meters, and every opening's and drop's
transition to exist with an end in this place. Each of these errors ends by
telling to run Sync Rooms To Manifest, which writes them. The sync stops with
an error that names the values that would work when a room lies outside the
World's bounds or south of `undergroundStartZ`, lies nearer than 200 m to
another room, or has a surface entrance outside every surface place; when an
opening without a surface names a transition that no other map names; and when
the `Custom` end that it keeps is missing from `world.json`. When the written
file would fail `WorldManifestValidator`, it writes nothing and gives the
validator's message.

The planner, which both the sync and the room builder use, also checks where
an opening's end in the room puts an arriving character. The arrival of a
`Frame` or a `Shaft` lies 1.5 m into the room from the wall's line, of a
`StairUp` and a `StairDown` 1 m from the stair's edge, so every arrival lies in
the opening's entry cell, close to the opening. The rules above hold that cell
flat at the opening's level, but allow a piece on it, so the cell must also be
free floor, a `.` without a piece. Otherwise the plan stops with an error that
names the file, the opening's mark, the arrival's world position, the cell, and
that it holds a piece. A drop needs no such check:
its mark makes its own cell a cell of floor without a piece, at that cell's
level, and its end arrives in the middle of that cell.

### The Layout

`UndergroundRoomLayout.Create` builds a valid map into plain data in the
room's space. A piece of the kit has its local +Z on the kit's north, and its
yaw turns +Z toward +X; a wall has the room on its +Z side, a stair cell rises
toward +Z, and a transition stair leads toward -Z.

- An edge between a solid cell and a flat, slope, or chasm cell gets a wall at
  its middle, at the open cell's base, facing into the open cell. The wall's
  variant is the kit's list of wall variants indexed by its place along the
  wall's run in cells, so `Wall` and `WallB` alternate in `Masonry` and
  `Wall`, `WallB`, and `WallC` take turns in `Cave`. The edges of a half cell
  and of a bridge cell get no wall of this kind.
- A wall beside a cell of water stands at the water's bank level instead, the
  lowest level whose floor lies at least 0.3 m above the body's surface, where
  a dry floor beside the water may lie, so its top lies as high as the top of
  a wall beside the bank's dry floor and a walk off a floor above the water
  never steps onto it. Below it, copies of it line the rock down to the bed,
  each 2.3 m below the one above, as many as it takes to reach the bed. A ramp
  cell of water gets the same wall where both ends of its edge lie at or below
  the bank level, lined down to the edge's lower end, and keeps the leaning
  wall of the next bullet where an end rises above the bank level. A surface
  at 1.65 m has its bank level at level 4, 2 m, and one at 3.15 m at level 7,
  3.5 m.
- The edge of a [water wall](#water-through-a-wall) gets the kit's `Spout` or
  `Outlet` of the wall variant that would stand there, the kind's name with
  the variant's suffix, as `UndergroundRoomKit.WaterWallPiece` gives it: `Spout`,
  `SpoutB`, or `SpoutC` in the place of `Wall`, `WallB`, or `WallC`, so the
  rock's tile runs on through it. It stands at the bank level, facing the water as that wall
  would, with the wall variant as its linings down to the bed, so the mouth
  stands once in the wall, and a movement barrier above it as above any wall.
- In a kit with ramps, a wall beside a ramp cell follows the ramp: it stands at
  the mean of the floor's two heights along its edge and has a `Slope`, how far
  its local +X end stands above its local -X end, so it runs from the ramp's
  low end to its high end in one leaning piece. Every other piece, and every
  wall in a kit with stair pieces, has no slope.
- The entry edge of a `StairUp`, a `Frame`, or a `Shaft` gets the opening's
  piece in place of a wall, facing into the entry cell, at its level, with the
  transition's id, and the other edges of the opening's cells get nothing. A
  `StairDown` stands at the middle of its entry edge, at its cells' level, with
  its -Z along `toward`.
- A half cell gets a `WallDiagonal` at its center, at its level, facing its
  open half: yaw 45 for a north-east half, 135 for south-east, 225 for
  south-west, and 315 for north-west.
- An edge between two open cells with a partition gets a `Partition`, and with
  a gateway an `Arch` and two `GateLeaf` pieces that stand open toward the
  marked cell. `Partition` and `PartitionB` alternate along a run.
- An edge between a chasm cell and a flat cell gets a `Curb` at its middle,
  facing the flat cell. A wall on a chasm cell's edge also gets a lining, a
  copy of it 2.3 m lower that lines the chasm below the floor and names the
  wall it lines, so the builder cuts it with that wall. A bridge cell gets a `Bridge` at its center, at its level, along its
  direction.
- An edge between a dry flat cell and a cell of water that reaches 1.2 m deep
  at an end of the edge gets a `Curb` in the same way, at its middle, at the
  flat cell's height, facing it, as on a chasm's rim: the curb's stones stand
  on the water's first 0.4 m, higher than a step, so a walk on the bank toward
  the deep water stops there, as water rule 8 says, and its rock face reaches
  2 m down into the water.
  The edge between a bridge over water and the floor at its end gets none.
- A `Post` stands at every corner of the grid where walls, diagonal walls,
  partitions, arches, or a `StairUp`, a `Frame`, or a `Shaft` end, but not
  where one straight run of walls or of partitions passes whose two pieces end
  there at one height, two diagonal walls in line included. So no post stands
  along a wall that follows a ramp, nor where it meets the level walls at its
  ends. A `Frame` or a `Shaft` ends with a wall's seam, so where it meets a
  wall in line at its height, the run passes too and the opening keeps its
  full width; where it meets a wall at an angle, a post stands. A post stands
  at the lowest height at which those pieces end at its corner and names them,
  so a cut run of wall ends on a cut post. Its place is
  where the middle lines of the walls meet: the corner moved by half the kit's
  wall thickness into the rock of one wall, or, where two walls of different
  rock sides meet, the point where both middle lines cross; a post of
  partitions and arches only stands on the corner. A post of a lined wall gets
  linings too, the end of a wall's linings, each 2.3 m below the one above, as
  many as reach down to the lowest lining's foot of the lined walls at its
  corner, one beside a chasm: they name the first lined wall among the pieces
  that the post joins, so the builder cuts them with that wall, not with the
  post. An arch names the partitions in line with it.
- A stair cell gets `Stair05` for a rise of 0.5 m and `Stair10` for 1 m; a
  ramp cell gets no piece, its floor slopes. A piece's mark gets the named
  piece at the cell's center plus its offset, turned by `turnDegrees`.
- The floor covers every flat cell, under water too, and the bed below every
  bridge over water at the bed's level. The layout also lists every ramp cell
  with its level, rise, and direction, every half cell with its open half, and
  every chasm cell and bridge cell over a chasm with its level, for the builder to
  close, and holds the room's water, `UndergroundRoomLayout.Water`: the
  surface of every body and every waterfall, as [Water](#water) derives them.
- A ledge, an upright face, closes every edge between two open cells whose
  floors differ in height along it, from the lower floor up to the higher,
  with a height at each end, so it follows the side of a ramp. A stair cell
  keeps its level along its sides, because the stair piece brings its own. An
  edge of a chasm or a bridge cell gets no ledge of this kind.
- A bridge's ends have no curb, so the layout closes the rock around them with
  ledges that face the bridge, from the floor's level down 2 m to the chasm's
  bottom, or down to the bed below a bridge over water: one along every edge
  between a flat cell and a bridge cell at the bridge's ends, and, where a
  curb ends at a bridge cell, one on the line between the curb's chasm or
  water cell and the bridge cell, from the floor's edge out by the curb's
  depth, 0.4 m, to the curb's rock face. The sides of a bridge over water get
  none, since the water runs on below it.
- A foundation closes the space under every wall, diagonal wall, `Frame`, and
  `Shaft` above the room's lowest base, so nobody sees under a raised floor;
  under a wall beside a ramp its top follows the wall's foot. A
  wall on a chasm cell's edge or beside water has none of these, since its
  linings close it, but when its lowest lining's foot, 2.3 m below the foot of
  the piece above it, lies above the room's lowest base, a foundation closes
  the space from that base up to that foot.
- The rock around the room is closed for walking up to the room's
  containment height: its highest floor, a ramp's or a stair cell's high end
  included, plus the kit's wall height, 2.5 m, the top of the colliders of its
  walls, diagonal walls, `Frame`, and `Shaft`. Every wall, diagonal wall,
  `Frame`, and `Shaft` whose collider ends below that height, a leaning wall's
  at its high end, gets a barrier above it, from that top up to the
  containment height, along the piece and as deep as the kit's wall behind
  its line, turned with it. A barrier stops walking only: the camera, the
  pointer, sight, and a click pass it, so a walk from a high floor never steps
  onto a low wall's top and falls behind it. A room whose floor lies at one
  level has none, and a `StairUp` gets none, since its flight rises behind its
  edge. Every chasm cell gets such a barrier too, the whole cell from the
  chasm's bottom up to the containment height, also in a room of one level: the
  bottom has no way out, so nobody falls in over a curb or a bridge's rail,
  also not from a higher floor. A bridge cell gets none.
- For a kit with a floor margin, a margin, a face at the floor's height at
  each end, draws the floor in under every wall and diagonal wall on a flat,
  slope, or half cell, and under the 0.3 m at each end of a `Frame`'s or a
  `Shaft`'s edge beside its opening of 1.4 m.
- The footprint covers every open cell grown by the kit's wall thickness on
  every side, the two cells of every `StairUp` grown by it to both sides of
  the flight, and the niche cell of every `Frame` and `Shaft`, not grown.

A small room with a stair up in its north wall, a storeroom in its south-west
corner behind a partition with a gateway, and an east end 0.5 m higher,
reached by a stair cell, with a stair down in its floor to a room of another
map. The stair up leads to a stair inside a building that other code builds,
so its entrance is `Custom`:

```json
{
    "formatVersion": 2,
    "kit": "Masonry",
    "origin": { "x": 0.0, "z": 1000.0 },
    "rows": [
        "#A#####",
        "#A#####",
        "#..e..#",
        "#.....#",
        "#..T.D#",
        "#b...D#",
        "#######"
    ],
    "levels": [
        "0000000",
        "0000000",
        "0000110",
        "0000110",
        "0000110",
        "0000110",
        "0000000"
    ],
    "partitions": [
        ".......",
        ".......",
        "._.....",
        "..|....",
        "..G....",
        "..|....",
        "......."
    ],
    "pieces": [
        { "mark": "T", "piece": "Torch", "turnDegrees": 0, "east": 0.0, "north": 0.0 },
        { "mark": "b", "piece": "Barrel", "turnDegrees": 90, "east": -0.3, "north": 0.0 }
    ],
    "openings": [
        { "mark": "A", "piece": "StairUp", "toward": "north", "transition": "cellar-stairs",
          "surface": { "entrance": "Custom" } },
        { "mark": "D", "piece": "StairDown", "toward": "south", "transition": "deeper-stairs" }
    ]
}
```

A small cave at level 1 with a `Frame` in its west wall that a `Mouth` on the
surface leads into, its north-west and north-east corners cut off by half
cells, a torch, and a drop that a `Pit` on the surface leads into, a chasm
across it with a bridge, and south of the chasm a ramp down to a passage at
level 0 with a `Shaft` in its south wall that leads only out, to a closed
`Hatch`:

```json
{
    "formatVersion": 2,
    "kit": "Cave",
    "origin": { "x": 300.0, "z": 1000.0 },
    "rows": [
        "##########",
        "#/....\\###",
        "F......###",
        "#.T..P.###",
        "###~|~####",
        "###...####",
        "####n#####",
        "###...####",
        "####L#####"
    ],
    "levels": [
        "0000000000",
        "0111111000",
        "0111111000",
        "0111111000",
        "0001110000",
        "0001110000",
        "0000000000",
        "0000000000",
        "0000000000"
    ],
    "pieces": [
        { "mark": "T", "piece": "Torch", "turnDegrees": 0, "east": 0.0, "north": 0.0 }
    ],
    "openings": [
        { "mark": "F", "piece": "Frame", "toward": "west", "transition": "cave-entry",
          "surface": { "entrance": "Mouth", "x": -60.0, "z": -40.0, "facing": "west" } },
        { "mark": "L", "piece": "Shaft", "toward": "south", "transition": "cave-back-way", "way": "out",
          "surface": { "entrance": "Hatch", "x": -20.0, "z": -60.0, "facing": "north" } }
    ],
    "drops": [
        { "mark": "P", "facing": "south", "transition": "cave-pit",
          "surface": { "entrance": "Pit", "x": -40.0, "z": -30.0, "facing": "north" } }
    ]
}
```

## Examine Text And Menu Options

Every actor carries the player-facing text of the right-click world menu,
described in [Game Features](../docs/GAME_FEATURES.md#world-menu):

- Every actor has an `examineText`, one trimmed line of 1 to 200 characters
  without control characters, which Examine shows, such as "Ice crystals rise
  from its white ruff. Its pale blue eyes follow your every move."
- Every capability has a `menuOption`, one trimmed line of 1 to 32 characters,
  the verb the menu shows before the actor's name, such as `Talk-to`, `Trade`,
  or `Mine`. `displayName` still names the service in the interaction panel.
- Capabilities keep their authored order, which is the menu order: the first
  capability is the left-click action. Put a dialogue capability first for a
  `Talk-to` default. Actor Studio's `Move Up` and `Move Down` change the order.

Both texts go into the actor text table, as [Text Tables](#text-tables)
describes; the realtime protocol carries neither.

## Collision Bounds

Every actor definition has `collisionBounds`, the box that blocks character
movement, with the same fields as `interactionBounds`: a center offset from the
actor's position and a size, aligned to the World axes whatever the spawn's yaw.

- A resource node has a box of positive size up to 16 m on each axis. Resource
  nodes never move, and a depleted node keeps its footprint, such as a stump or
  rubble, so one box serves both states.
- NPCs and Mobs set every value to zero. They do not block movement.
- `tools/WorldCollisionCompiler` adds one box per placed resource node from the
  compiled actor catalog and World spawns to the World's collision chunks, on
  the movement layer only, so characters and Mobs walk around a node while
  sight, interaction line of sight, and arrows pass it. The Unity bake adds the
  same boxes, so compile the actors before the collision, as the commands below
  do. Saving in Actor Studio or Spawn Authoring recompiles the collision by
  itself.

## Resource Nodes And Item References

Actor content has three actor kinds: `npc`, `mob`, and `resource_node`. A
resource node is a world object that players gather items from, such as an ore
vein. These rules connect actor content to the item catalog:

- Every capability has a `profileId`. A `vendor` capability names a vendor
  profile of the item catalog, and a `gathering` capability names a resource
  profile of the actor catalog. Every other capability kind leaves it empty.
- `resourceProfiles` in `actors/catalog.json` is required and may be empty. Each
  profile has an `id`, the `requiredToolKind` an item catalog tool kind must
  provide, the `yieldDefinitionId` and `yieldQuantity` gathered per cycle, the
  `cycleSeconds` of one cycle from 0.5 to 60, the `charges` a node holds from 1
  to 1000, and the `respawnSeconds` from 1 to 86400 after which a depleted node
  returns with full charges.
- A resource node has exactly one capability, of kind `gathering`, and gathering
  exists only on resource nodes. Mobs have no capabilities. NPCs and resource
  nodes are invulnerable and leave every activity, respawn, combat, brain,
  locomotion, loot, and corpse field empty; a resource node's charges and
  respawn come from its resource profile. Its presentation archetype must name
  the actor kind `resource_node`.
- Spawn points, groups, and areas place resource nodes like any other actor. A
  patrol path can only be assigned to a Mob spawn.

The shipped resource profile `resource.iron_vein` needs the `pickaxe` tool kind
and yields one `material.iron_ore` every 3 seconds, with 5 charges and a 30
second respawn. The actor `resource.iron_vein`, "Iron Vein", is a neutral,
invulnerable resource node in the `world` faction with the presentation
archetype `resource.iron_vein` and one capability `resource.mine` ("Mine")
that names that profile, and a collision box of 1.2 by 1.0 by 1.2 m on the
ground. The resource profile `resource.oak_tree` needs the
`woodcutting_axe` tool kind and yields one `material.oak_log` at the same pace,
charges, and respawn. The actor `resource.oak_tree`, "Oak Tree", is a resource
node like the vein, with the presentation archetype `resource.oak_tree`, the
tags `resource` and `woodcutting`, and one capability `resource.chop` ("Chop",
menu option "Chop down") that names that profile. The tree is tall, so its
interaction bounds of 4 by 5.6 by 4 m, centered 2.8 m up, cover its crown, and
its collision box of 1.0 by 2.4 by 1.0 m is its trunk.
Their placements are listed in
[Development Worlds](../docs/DEVELOPMENT_WORLDS.md#resource-node-placements).
The Trade capability of `npc.city_services` names the vendor profile
`vendor.city_general_store`.

`WorldActorItemReferences` checks every compiled World's actor data against the
compiled item catalog:

- Mob loot names existing definitions, never a quest item, and at most one
  stack of each.
- Every vendor capability names an existing vendor profile.
- Every resource profile's tool kind exists, and at least one item definition
  provides it.
- Every yield exists, is not a quest item, a Bag, or an item with default
  policies, and its quantity fits one stack.
- Every chance of a Mob's combat profile is at most the highest value of its
  stat in the stat catalog, which no character passes either.

## Mob Combat Profiles

Every entry of `combatProfiles` in `actors/catalog.json` is a Mob's health, its
one attack, and its stats, as
[Mob Profiles](../docs/NPC_AND_MOB_SYSTEM_DESIGN.md#mob-profiles) describes. A
profile is written in one of two ways: with values, or from a Power, described
below. The fields of a profile written with values:

| Field | Allowed |
| --- | --- |
| `id` | A unique id |
| `maximumHealth` | 1 to 1,000,000 |
| `attackStyle`, `attackDamageType` | `melee`, `ranged`, or `magic`, and `normal`, `fire`, `cold`, `nature`, or `shadow` |
| `minimumDamage`, `maximumDamage` | 0 to 100,000, the minimum at most the maximum, and the maximum at least 1 |
| `attackIntervalSeconds` | 0.5 to 60 |
| `attackRange` | Above 0 to 64 |
| `stats` | Required and may be empty: each a `statId` of `critical_chance`, `armor`, `magic_defense`, `penetration`, `block_chance`, or `dodge_chance`, at most once, and a `value` of 1 to 1,000,000; a chance at most 100 and at most its highest value in the stat catalog |
| `statMultiplierPercent` | Required, 1 to 10,000; 100 leaves the values as written |

A profile written from a Power adds a `power` object and leaves
`maximumHealth`, `minimumDamage`, and `maximumDamage` at `0` and `stats` empty,
so its numbers never disagree; a profile that writes both fails validation at
each value field. Its attack style, damage type, interval, range, and
multiplier are written as above:

```json
"power": {
    "value": 180,
    "damageSpreadPercent": 40,
    "weights": [
        { "part": "health", "weight": 50 },
        { "part": "damage", "weight": 50 }
    ]
}
```

| Field | Allowed |
| --- | --- |
| `value` | The Mob Power the author wants, 1 to 10,000,000 |
| `damageSpreadPercent` | 0 to 100: the damage range is the average hit minus and plus this percent of it |
| `weights` | Each a `part` of `health`, `damage`, or one of the six stats above, at most once, with a `weight` of 1 to 1,000,000; `health` and `damage` must be listed, because a Mob without either has no Power, and a part that is not listed gets nothing |

The actor compiler turns the Power into values with the stat catalog and the
stat rules of the compiled item catalog, so a changed value of a stat gives
the Mob new values at the same Power. A part's share is its weight over the
sum of the weights. The defensive parts are `health`, `armor`,
`magic_defense`, `block_chance`, and `dodge_chance`, and the offensive parts
are `damage`, `critical_chance`, and `penetration`. The compiler adds a
character's base health to the Power, as Mob Power takes it off, and divides
that total so that the two sides keep the Power whatever the weights:
each part's value in Gear Power is the total times its weight over the factor
of Mob Power, (P + W) / P, times the square root of the defensive weights' sum
times the offensive weights' sum. P is the Gear Power of one damage per second
as the Power of the attack style, `powerPerDamagePerSecond` times the value of
its Power stat, and W is `weaponDamageGearPowerValueHundredths` of the stat
rules, so the shipped factor is (20 + 6) / 20 = 1.3. An attack style whose
Power stat has no value gives the damage part no share and the Power no
factor, so only that part fails validation.
A part's value then becomes points over its stat's value in the stat catalog:
health points, at least 1; damage per second over the value of the Power stat
of the attack style times `powerPerDamagePerSecond`, which the attack interval
turns into the average hit; and stat points. Each rounds to the nearest whole
number, halves away from zero, so the Power of the values differs a little from
the wanted one. With the weights `health` 50 and `damage` 50, Power 180 and a
base health of 50 make each side (180 + 50) / 1.3 = 176.9: 177 health and
8.85 damage per second, a hit of 17.69 every 2 seconds, which the spread 40
makes 11-25, whose Power is 182.0. A part that gives no valid value fails
validation at
`power.weights[<index>] (<part>)`: a maximum damage below 1, a listed stat that
rounds to 0, a value above its limit, a chance above its highest value in the
stat catalog, and a part whose stat has no Gear Power value. The compiler
works in whole numbers only, with the square root at a fixed scale.

The actor compiler applies `statMultiplierPercent`: it multiplies
`maximumHealth`, `minimumDamage`, `maximumDamage`, and the values of `armor`,
`magic_defense`, and `penetration` by the percent and rounds each to the
nearest whole number, halves away from zero, with the health at least 1. The
chances, the attack interval, and the range stay as written. A product outside
the limits above, such as a `maximumDamage` or a stat that rounds to 0, fails
validation at the profile's field, or at the part of a profile written from a
Power. It multiplies the values that a Power gives in the same way, after they
are computed. The compiled profile holds the final values and no multiplier,
no Power, and no weights, and lists its stats in the order of the stat catalog.
With 250, the Frostwolf's 50 health and 4-9 damage become 125 and 10-23. The
shipped combat profiles use values, have no additional stats, and have the
multiplier 100.

Actor Studio edits combat profiles in both ways and shows each profile's Mob
Power live, as [Actor Studio](#actor-studio) describes. To see the
[Mob Power](../docs/GAME_DESIGN.md#mob-power) of every Mob before the game uses
a change, print the Mob table:

```powershell
dotnet run --project tools/MobTable --configuration Release
```

It compiles the authored actors in memory against the compiled item catalog,
as the actor compiler does, so run the item compiler first after a change of
the stat catalog. It prints one row per Mob definition, sorted by Mob Power:
the actor id, its level, the combat profile, the final health, damage, and
attack interval, the damage per second, the stats, the multiplier, how the
profile is written, `values` or the Power it is written from, such as
`power 180`, and the Mob Power of its final values with one decimal. It writes
nothing, and the Power is in no compiled file.

## Quests

`quests/catalog.json` holds `maximumActiveQuests`, how many quests a character
can have active at once, and `retiredQuestIds`. Every file in
`quests/definitions` is one quest of the model in
[Quest System Design](../docs/QUEST_SYSTEM_DESIGN.md#quest-model). Quest Studio
edits them, as [Quest Studio](#quest-studio) describes:

| Field | Meaning |
| --- | --- |
| `id`, `title` | The permanent quest id and the title |
| `giverActorId`, `turnInActorId` | The NPC definitions that offer and complete the quest, which may be the same |
| `minimumLevel`, `requiredQuestIds` | The character level and the quests completed first that the quest needs |
| `recommendedGearPower` | The whole Gear Power that the quest dialog recommends, 0 to 1,000,000, written by hand by the quest's author. 0, or leaving the field out, means none and shows no line. Every checked-in quest writes it, after `minimumLevel`, and has 0. No server reads it |
| `repeatable` | Whether the quest can be accepted again after its turn-in |
| `tags` | Content tags for authoring and filters |
| `offerText`, `progressText`, `completionText` | What the giver says to offer the quest, what the turn-in NPC says while it is not ready, and what it says at the turn-in |
| `startItems` | Quest items granted at acceptance, each a `definitionId` and a `quantity` |
| `steps` | The steps in order, each an `id` and its `objectives` |
| `rewardGold`, `rewardExperience`, `rewardItems`, `rewardChoiceItems` | The rewards; the player picks one of the choice items. `rewardExperience` is 0 to 1,000,000,000, is authored for every quest, and is granted at the turn-in |

Every objective has an `id`, a `kind`, its line of `text`, a `count`, and the
fields of its kind, and leaves every other field empty:

| Kind | Fields |
| --- | --- |
| `kill` | `actorIds`, the Mobs that count, or `actorTag`, a tag that the Mobs carry |
| `collect` | `itemId`, and for a quest item that Mobs drop, `dropSources`: each an `actorId`, a `chanceBasisPoints`, and a `quantity` |
| `deliver` | `itemId` and `npcActorId`, the NPC who takes the item |
| `talk_to` | `npcActorId` and the `line` that the NPC says; the count is 1 |
| `gather` | `actorIds`, the resource nodes whose yields count |

The compiler checks every quest against the compiled item catalog and the
compiled actors of every World and rejects what
[Validation](../docs/QUEST_SYSTEM_DESIGN.md#validation) lists, within the
[limits](../docs/QUEST_SYSTEM_DESIGN.md#limits). A quest NPC is an NPC with
the `quests` capability, listed first so that a left click opens the quest
dialog. Each quest gets a structural
fingerprint over its steps and its objectives' ids, kinds, and targets, which
stored progress depends on, and the catalog gets a revision over everything.

The checked-in quests are a development chain in Development World 2 between
Mira the Quartermaster in the town and Sergeant Hale, `npc.outpost_sergeant`, at
the outpost:

| Quest | Giver and turn-in | Requires | Objectives | Rewards |
| --- | --- | --- | --- | --- |
| `quest.wolves_at_the_gate`, "Wolves at the Gate" | Mira | | Kill 5 Frostwolves | 20 Gold |
| `quest.pelts_and_fangs`, "Pelts and Fangs" | Mira | Wolves at the Gate | Collect 3 Wolf Pelts and 2 Wolf Fangs, which Frostwolves drop for the quest at a 50 % chance | 10 Gold and Leather Gloves or Leather Boots |
| `quest.letter_for_the_outpost`, "A Letter for the Outpost" | Mira to Sergeant Hale | | Bring the Sealed Letter, a start item | 15 Gold |
| `quest.sergeants_request`, "The Sergeant's Request" | Sergeant Hale | A Letter for the Outpost | Gather 5 ore from Iron Veins, then talk to Mira | 30 Gold |
| `quest.ore_for_the_quartermaster`, "Ore for the Quartermaster" | Sergeant Hale | The Sergeant's Request | Deliver 3 Iron Ore to Mira | 15 Gold |
| `quest.the_alpha`, "The Alpha" | Sergeant Hale | The Sergeant's Request and Wolves at the Gate | Kill the Frostwolf Alpha and collect the Alpha's Fang, which it always drops for the quest | 50 Gold and a choice of the Iron Sword, the Iron Greataxe, the Oak Staff, or the Training Shortbow |

The Wolf Fang and the Alpha's Fang are the quest items `quest_item.wolf_fang`
and `quest_item.alpha_fang`; a quest item belongs to one quest. `QuestContentTests`
checks that the chain keeps its requirements, uses every objective kind, a quest
drop, a reward choice, a start item, a delivery to another NPC, several steps,
and a follow-up that requires two quests, and that Development World 2 places
everything it needs.

## Abilities

`abilities/catalog.json` holds `formatVersion`, `catalogId`, and
`globalCooldownSeconds`, the one global cooldown that every ability shares,
above 0 and at most 10 seconds. Every file in `abilities/definitions` is one
ability of [Ability Definitions](../docs/ABILITY_SYSTEM_DESIGN.md#ability-definitions).
For the client illustration that goes with each id, follow
[Ability Icons](../docs/ART_PIPELINE.md#ability-icons).
Every field is required, except that `weaponRequirement` and `range` may be
`null` or left out where the table allows it:

| Field | Meaning |
| --- | --- |
| `id` | `ability.` followed by a lower_snake name, the file's name |
| `displayName`, `description` | The name and the line of the tooltip, each one trimmed line of at most 64 and 500 characters |
| `combatStyle` | `melee`, `ranged`, `magic`, or `none`; an ability that deals damage has a combat style |
| `weaponRequirement` | `null`, or exactly one of `combatStyle`, a weapon's combat style, and `weaponFamilies`, 1 to 16 weapon families of the item catalog |
| `targetRule` | `hostile`, `friendly_or_self`, `self`, or `none` |
| `range` | `{ "kind": "weapon" }`, the main-hand weapon's range, which needs a weapon requirement, or `{ "kind": "fixed", "distance": <metres> }`, above 0 and at most 64; `null` for `self` and `none` |
| `manaCost` | 0 to 100,000 |
| `castTimeSeconds`, `cooldownSeconds` | 0 to 30 and 0 to 3600; 0 is an instant ability and no cooldown |
| `globalCooldown`, `usableWhileMoving` | Whether the ability starts and obeys the global cooldown, and whether it may be used while moving |
| `effects` | 1 to 4 effects |

An effect has a `kind`, `damage` or `heal`, a `recipient`, `target` or `self`,
a `damageType` for damage, which a heal leaves out, and an `amount` with the
whole numbers `base`, 0 to 100,000, `weaponPercent` and `statPercent`, 0 to
1000, and `stat`, a stat id or `null`. The compiler also rejects:

- An amount whose three parts are all 0, a `statPercent` without a `stat`, and
  a `stat` with a `statPercent` of 0.
- Damage with a `stat` other than `melee_power`, `ranged_power`, or
  `magic_power`; a heal with a `stat` other than `healing_power` or with a
  `weaponPercent`.
- A `weaponPercent` without a weapon requirement, and a damage `weaponPercent`
  whose required weapons have another combat style than the ability.
- Damage on the target without `hostile`, a heal on the target without
  `friendly_or_self`, and an effect on the target of a `self` or `none`
  ability.
- Damage on `self` under every target rule: an ability never damages its
  caster. A heal on `self` is allowed under every target rule.

The checked-in abilities are the first three of the ability system:

| Ability | Use | Amount |
| --- | --- | --- |
| `ability.heavy_strike`, "Heavy Strike" | Melee, a Melee weapon, a hostile target at the weapon's range, instant, 12 s cooldown | 150 % of the weapon roll + 40 % of Melee Power, normal damage |
| `ability.fire_bolt`, "Fire Bolt" | Magic, a Magic weapon, a hostile target within 10 m, the Oak Staff's range, 12 mana, a 2 s cast, 8 s cooldown | 30 + 80 % of Magic Power, fire damage |
| `ability.mend`, "Mend" | No weapon, a friend or the caster within 10 m, 15 mana, a 2 s cast, 10 s cooldown | 25 + 100 % of Healing Power, a heal |

All three obey the global cooldown and cannot be used while moving.
`AbilityContentTests` pins them, and checks that every ability with a
`damage` effect has a `cooldownSeconds` above 0, as
[Pace](../docs/ABILITY_SYSTEM_DESIGN.md#pace) requires; the compiler allows a
cooldown of 0. The compiled catalog lists its abilities in ordinal id order,
which the default ability bar follows, and holds no `null`: an absent weapon
requirement, damage type, or stat is written empty, and an ability without a
target has the range kind `none`.

Every file in `abilities/consumables` is one consumable of
[Consumables](../docs/ABILITY_SYSTEM_DESIGN.md#consumables): what using one
item of a definition does. The file is named after the item, and every field
is required:

| Field | Meaning |
| --- | --- |
| `itemId` | The item definition id, which the item catalog has, and the file's name; one consumable per item. A use spends one carried item, so the item has the category `food` or `potion` and is no bag, weapon, ammunition, or equipment |
| `cooldownGroup` | A lower_snake name of at most 64 characters; every consumable of a group shares one cooldown, and the catalog has at most 16 groups, because the owner's ability state carries every running group and both limits are the realtime protocol's |
| `cooldownSeconds` | Above 0 and at most 3600, the cooldown that a use starts for the whole group |
| `effects` | 1 to 4 effects of the ability effect shape |

A consumable's effect is a `heal` or a `restore_mana`, which restores an
amount of mana, on the `self` recipient, the one who uses the item, with no
`damageType` and an `amount` of a `base` of at least 1 alone: `weaponPercent`
and `statPercent` 0 and `stat` `null`. An ability's effect is never a
`restore_mana`. The checked-in consumables are the two potions:

| Item | Effect | Cooldown |
| --- | --- | --- |
| `potion.minor_healing`, "Minor Healing Potion" | Restores 40 health | 60 s, group `potion` |
| `potion.minor_mana`, "Minor Mana Potion" | Restores 30 mana | 60 s, group `potion` |

`AbilityContentTests` pins them. The compiled catalog lists its consumables in
ordinal item id order, and a worker checks at start that its item catalog has
every consumable's item, still of a consumable kind, as it checks the weapon
families.

## Combat Rules

`combat/combat-rules.json` holds the combat values that belong to no item or
actor. It has no compiler: the SimulationWorker build copies it to
`WorldData/Combat/combat-rules.json` in its output, and the worker validates it
strictly at startup. Edit it by hand and restart the worker. A character's
health and mana are not in this file: their base values are the `health` and
`mana` entries of the stat catalog, as
[Item Catalog Authoring](items/README.md#authoring-contract) describes, and the
equipped gear adds to them. A file that still names `player.maximumHealth` or
`player.maximumMana` is refused for the unknown property. The numbers that
decide how the gear stats count in a hit, and the share of its damage that a
weapon in the off hand deals, are not in this file either: they are the
`statRules` of the item catalog, as
[Item Catalog Authoring](items/README.md#authoring-contract) describes, because
the item compiler needs them for Gear Power. A file that still has a `stats`
section is refused for the unknown property.

| Field | Shipped value | Allowed |
| --- | --- | --- |
| `formatVersion` | The current format | `CombatRulesFormat.Version` in the WorldData runtime |
| `player.respawnDelaySeconds` | 5 | 0 to 300 |
| `player.combatTimeoutSeconds` | 5, the time after the last attack or hit until a combatant leaves combat and starts to regenerate | 0 to 600 |
| `player.healthRegenerationPerSecond` | 1, the health a character out of combat regains every second | 0 to 1,000,000 |
| `player.manaRegenerationPerSecond` | 1, the mana a character out of combat regains every second | 0 to 1,000,000 |
| `player.equipmentLockoutSeconds` | 1 | 0 to 30 |
| `player.attackGlobalCooldownSeconds` | 0.8, the global cooldown that a released auto attack starts, and how long before its end an ability may arrive and wait for it | 0 to 10 |
| `ammunition.batchIntervalSeconds` | 5, the time after the first uncommitted shot until the worker commits the spent arrows | 0.5 to 60 |
| `mobs.killCreditRangeMeters` | 100, the distance from a dying Mob within which each eligible player receives kill credit | 1 to 1,000 |
| `ruleSets` | `mvp-open-risk` with `playerVersusPlayer` `true` | 1 to 64 rule sets with unique, lowercase, sorted ids |

Every Shard in the GameService topology names a rule set, and the worker stops
with `shard_rule_set_unknown` when its Shard names one that this file does not
define. `EveryConfiguredShardRuleSetIsDefined` keeps the checked-in topology and
this file in step.

## Progression Rules

`progression/progression-rules.json` holds the tunable rules of character
levelling: the highest level, the experience each level needs, the experience a
Mob of each level gives, and the rails that a level difference between a
character and a Mob puts on that. It has no compiler: the GameService build
copies it to `WorldData/Progression/progression-rules.json` in its output, and
GameService validates it strictly at startup and owns every result: the highest
character level, what each level needs, and the experience of every Mob kill, as
[Character Progression](../docs/GAME_SERVICE_MODULES.md#character-progression)
describes.

| Field | Shipped value | Allowed |
| --- | --- | --- |
| `formatVersion` | The current format | `ProgressionRulesFormat.Version` in the WorldData runtime |
| `maximumCharacterLevel` | 200, the highest level; experience stops there | 1 to 10,000 |
| `levelCurve.killsAtLevelOne` | 5, the Mobs of level 1 that level 1 needs | Above 0 to 100,000, read to 4 decimals |
| `levelCurve.additionalKillsPerLevel` | 1, how many more Mobs of its own level each level needs than the level before | 0 to 10,000, read to 4 decimals |
| `levelCurve.roundExperienceTo` | 10, the multiple the experience of a level is rounded to | 1 to 1,000,000 |
| `mobExperience.atLevelOne` | 20, what a level 1 Mob gives | 1 to 1,000,000 |
| `mobExperience.perLevel` | 5, what each Mob level adds | 0 to 1,000,000 |
| `mobExperience.partyBonusPercent` | 10, extra XP percent per additional credited player before division | 0 to 100 |
| `levelDifference.minimumLevels` | 5, the smallest distance of every rail, so the rails work at low levels | 0 to 10,000 |
| `levelDifference.higherLevelsCountedPercent` | 25, how far above the character, in percent of its level, a Mob still counts as its own level | 0 to 10,000 |
| `levelDifference.fullExperienceBelowPercent` | 25, how far below the character, in percent of its level, a Mob still gives full experience | 0 to 10,000, at most `noExperienceBelowPercent` |
| `levelDifference.noExperienceBelowPercent` | 50, how far below the character, in percent of its level, a Mob gives nothing | 0 to 10,000 |

The level before `maximumCharacterLevel` may need at most 1,000,000,000,000
experience, so every sum stays exact. The formulas, with whole numbers and
decimal arithmetic throughout, so every machine gets the same result:

- **Mob base experience** of a Mob of level M is
  `atLevelOne + perLevel * (M - 1)`: 20 at level 1, 450 at 87, 1,015 at 200.
- **Experience to the next level** from level L is
  `(killsAtLevelOne + additionalKillsPerLevel * (L - 1))` Mobs of level L,
  times the Mob base experience of level L, rounded to the nearest multiple of
  `roundExperienceTo`, halves away from zero, and at least `roundExperienceTo`.
  It is 100 at level 1, 53,560 at level 100, and 205,030 at level 199; all 199
  levels need 13,941,940. At `maximumCharacterLevel` it is 0.
- **A rail's distance** at character level L for a percent p is
  `max(minimumLevels, floor(L * p / 100))` levels.
- **Higher Mobs:** a Mob more than the distance of
  `higherLevelsCountedPercent` above the character gives what a Mob at that
  distance gives. A level 87 character counts Mobs up to level 108.
- **Full experience:** a Mob at most the distance of
  `fullExperienceBelowPercent` below the character gives its full experience.
- **No experience:** the no experience distance is the distance of
  `noExperienceBelowPercent`, but never less than the full distance. A Mob
  further below than the full distance and at least the no experience distance
  below gives nothing. A level 87 character gets nothing for Mobs of level 44
  and below, and a level 7 character, whose two distances are both 5, nothing
  for level 1.
- **Between the two** the experience falls in a straight line: a Mob `b`
  levels below gets the share `(none - b) / (none - full)` of its experience,
  where `full` and `none` are the two distances, rounded down. A level 87
  character gets 324 of the 340 a level 65 Mob gives.
- **A Mob's own percent** multiplies its experience: 100 gives the plain value
  and 0 gives nothing. Each Mob definition sets it in `experiencePercent`, as
  [NPC And Mob System Design](../docs/NPC_AND_MOB_SYSTEM_DESIGN.md#actor-definitions)
  describes.
- **At least one point** comes from a kill that counts at all.
- **Experience stops at the highest level:** a character at
  `maximumCharacterLevel` gets nothing for any kill and holds no experience.
  Experience is kept per level, never as a total since level 1, and a gain
  that passes a level carries the rest into the next.

To change a value, edit the file and restart GameService. GameService refuses
to start when the file is invalid, and when an item's `requiredCharacterLevel`
or a quest's `minimumLevel` is above `maximumCharacterLevel`;
`ProgressionContentTests` in `Mmorpg.Shared.Tests` fails on the same content
first. `ProgressionRulesTests` pins the shipped numbers above, so a change of
the curve updates those tests on purpose. To see what a change does before the
game uses it, print the level table:

```powershell
dotnet run --project tools/ProgressionTable --configuration Release -- --kills-per-hour 120 --every 10
```

It reads the checked-in file and prints level 1, every tenth level, and the
highest level with the experience to the next level, a same-level Mob's
experience, the Mobs that takes, the minutes at the given kill rate, the hours
to reach the level, the highest Mob level that still counts as itself, and the
highest Mob level that gives nothing, then the total experience and hours to
the highest level. Both options are optional, with the defaults shown.

## Character Appearance

`characters/appearance.json` names what a character's look can be, as
[Equipment Visuals Design](../docs/EQUIPMENT_VISUALS_DESIGN.md#the-look-on-the-server)
describes. It has no compiler: the GameService and SimulationWorker builds copy it
to `WorldData/Characters/appearance.json` in their output, and both validate it
strictly at startup. GameService checks every look it stores against it and
refuses to start when a stored look names an option the file no longer offers;
remove an option only after a data migration moved the looks that use it.
SimulationWorker also picks the looks and outfits of development bots from it.

| Field | Meaning |
| --- | --- |
| `formatVersion` | `CharacterAppearanceFormat.Version` in the WorldData runtime |
| `kinds` | Each kind once, one of `face`, `eyes`, `scar`, `tattoo`, `underwear`, and `hair`, with `required`, exactly one per offered slot instead of at most one, and `changesInGame`, changed in the game after creation |
| `bodyModels` | 1 to 16 body models, the default first, each with at most 16 `offers`: a listed kind, a visual slot for a kind worn per slot such as `legs` for underwear or empty, and 1 to 32 options, the first the default |
| `visibleEquipmentSlots` | At most 8 equipment slot ids, each once, whose items other players see, in the order the worker sends them |

Body model ids and options are named as the body models and their appearance
catalogs in the Unity project name them, such as `Human_Female` and `Freckles`;
`CharacterLookTests` fails when the file and the catalogs disagree. Restart both
services after a change.

## Generated Data

The compilers write deterministic runtime data into the Unity World data package
at `src/Shared/WorldData/Generated/`:

| Generated file | Source | Compiler |
| --- | --- | --- |
| `Items/core.item-catalog.json` | `items/` | `tools/ItemCatalogCompiler` |
| `Actors/core.actor-catalog.json` | `actors/`, with loot, vendor capabilities, and resource profiles checked against `Items/core.item-catalog.json` | `tools/WorldActorCompiler` |
| `Worlds/<world-id>/world-actor-spawns.json` | the World's `actor-spawns.json`, checked against `Actors/core.actor-catalog.json` | `tools/WorldActorCompiler` |
| `WorldCollision/<world-id>/` | the World's `collision.json` and the boxes of its placed resource nodes from the actor catalog and `world-actor-spawns.json` | `tools/WorldCollisionCompiler` |
| `Quests/core.quest-catalog.json` | `quests/`, checked against `Items/core.item-catalog.json`, the actor catalog, and every World's `world-actor-spawns.json` | `tools/QuestCatalogCompiler` |
| `Abilities/core.ability-catalog.json` | `abilities/`, with weapon requirements checked against the weapon families of `Items/core.item-catalog.json` | `tools/AbilityCatalogCompiler` |
| `Text/en/items.text-table.json` | the names in `items/` | `tools/ItemCatalogCompiler` |
| `Text/en/actors.text-table.json` | the names, examine texts, and capability texts in `actors/` | `tools/WorldActorCompiler` |
| `Text/en/quests.text-table.json` | the texts in `quests/` | `tools/QuestCatalogCompiler` |
| `Text/en/abilities.text-table.json` | the names and descriptions in `abilities/` | `tools/AbilityCatalogCompiler` |
| `Text/en/messages.text-table.json` | `text/messages.json` | `tools/TextTableCompiler` |
| `Text/en/ui.text-table.json` | `text/ui.json` | `tools/TextTableCompiler` |

Generated data is committed, so the services and the client run without a
content build step, and CI verifies that it matches its sources. The client
loads collision through Addressables at `WorldCollision/<world-id>/manifest.json`
and `WorldCollision/<world-id>/<chunk>.bytes`; the generated folder is one
Addressables folder entry.

The builds copy what each process reads into its output `WorldData` folder:
GameService gets the item, quest, and ability catalogs, the text tables,
`appearance.json`, and every `world.json`, and SimulationWorker additionally
gets `combat-rules.json`, the actor catalog in `WorldData/Actors/`, and every
World's `world-actor-spawns.json` and collision chunks next to its
`world.json`. GameService serves the ability catalog to clients and runs
nothing with it; SimulationWorker runs with its own copy in
`WorldData/Abilities/`. The actor catalog lies outside
`WorldData/Worlds/`, where every directory is a World. GameService also copies
`development/item-packages.json` and `progression/progression-rules.json`,
which the worker does not read, and ActiveSimulationBots copies the collision
chunks to plan its walks.

The actor compiler writes the shared actor catalog once and one spawn file per
World. A changed actor or profile rewrites only the catalog; a changed spawn
rewrites only its World's spawn file. Each file has its own revision. The spawn
file names the catalog it places actors of by `catalogId` but does not carry the
catalog's revision: if it did, every actor change would rewrite every World file
again. A spawn file that is stale against its catalog is caught twice instead:
`--verify` recompiles both and compares them, and SimulationWorker checks at
startup that the catalog ids agree and that every spawned actor exists in the
catalog. Loot, vendor, and resource references to the item catalog belong to
the catalog alone, so they are checked once, not per World. The Unity Actor
Studio writes the catalog and every World's spawn file on save.

## Text Tables

Player-facing text is written where it is today: the `displayName`, the
`examineText`, the `menuOption`, and the quest texts stay in the content files,
in English. Each content compiler also collects the text of its domain into a
text table, a sorted list of keys and texts with a revision over all of them.
A change to one domain rewrites only that domain's table.

Nobody writes a key. The compiler derives it from the id of what the text
describes, as a path whose segments are separated by `/`:

| Text | Key |
| --- | --- |
| An item's name | `item/<definition-id>/name` |
| A category, tag, tool kind, equipment slot, weapon family, ammunition family, or stat name | `item-category/<id>/name`, `item-tag/<id>/name`, `tool-kind/<id>/name`, `equipment-slot/<id>/name`, `weapon-family/<id>/name`, `ammunition-family/<id>/name`, `stat/<id>/name` |
| A vendor's name and the currency's name | `vendor/<vendor-id>/name`, `currency/name` |
| An actor's name and examine text | `actor/<actor-id>/name`, `actor/<actor-id>/examine` |
| A capability's name and menu option | `actor/<actor-id>/capability/<capability-id>/name` and `.../menu` |
| A faction's name | `faction/<faction-id>/name` |
| A quest's title, offer, progress, and completion text | `quest/<quest-id>/title`, `.../offer`, `.../progress`, `.../completion` |
| An objective's text and the line of a talk-to objective | `quest/<quest-id>/step/<step-id>/objective/<objective-id>/text` and `.../line` |
| An ability's name and description | `ability/<ability-id>/name` and `ability/<ability-id>/description` |

A text that content leaves empty has no entry. A text is at most 2000
characters, has no whitespace around it, and holds no control character but a
line feed; the content rules of each field are stricter.

The client shows item, quest, and actor text and the messages from the tables,
as [Content Text](../docs/UNITY_CLIENT_ARCHITECTURE.md#content-text) describes,
so a table that is not current shows a stale or missing text in the game.
English, `en`, is the only locale; a table names its locale so that translated
tables can sit beside it in `Text/<locale>/`.

The compiled item catalog carries no text. A name is required in `items/` and
goes only into the item text table, so renaming an item, a category, a tag, a
tool kind, an equipment slot, a weapon or ammunition family, a stat, a vendor,
or the currency changes the text table and nothing else: not the compiled catalog, not
its revision, and nothing that a server reads. A compiled item catalog that
holds a name is refused.

The compiled actor catalog and World spawns carry no text either. The names
and examine texts of actors, the names and menu options of their capabilities,
and the names of factions are required in `actors/` and go only into the actor
text table. The name of a presentation archetype is a label for the content
tools and is not compiled. A new text changes neither compiled actor file, no
revision, and no structural fingerprint.

The compiled quest catalog carries no text as well. A quest's title, offer,
progress, and completion text, every objective's text, and the line of a
talk-to objective are required in `quests/` and go only into the quest text
table, so a new wording changes neither the compiled catalog nor its revision,
and GameService and the worker hold no quest text. A compiled quest catalog
that holds a text is refused.

The compiled ability catalog carries no text either. An ability's name and
description are required in `abilities/` and go only into the ability text
table, which the client reads for the ability bar and its tooltips.

So no compiled content holds a text, and no server stores or sends one in its
own data: every text of the content is in a text table, which only the client
reads. GameService serves the compiled text table files as they are, by
revision, as [Content Files](../docs/SERVICE_FEATURES.md#content-files)
describes, without reading a text from them; the Unity client fetches them at
start, as [What A Change Needs](#what-a-change-needs) describes.

### Messages

A server never sends a sentence for the player. It sends a stable code, such
as `item_slot_occupied`, and the client shows its own text for that code. A
failure that the client finds itself, such as a request that timed out or a
catalog that cannot load, has a code of its own, such as `request_timeout`,
and shows the text of that code the same way. No content owns these texts, so
they are written by hand in `text/messages.json`, one entry per code:

| Text | Key |
| --- | --- |
| The text for a code: an error, a closure, or the notice of a committed action, from a server or from the client itself | `message/<code>` |
| The text for every code that has no text of its own, which names the code as `{code}` | `message-unlisted/text` |

A text may hold placeholders, a name in braces such as `{toolKind}`, for the
named values that a server sends with the code; a text uses braces for nothing
else. `gathering_tool_required` reads `{toolKind} required in the Tool slot.`,
and the worker sends the tool kind as a text key, so the client fills in the
name from the item text table.

Give a code a text when a player can meet it in normal play and act on it,
such as a shard that cannot be reached or a client that is out of date. A code
that only a defect or a tampered client produces needs none, and neither does
a protocol violation that the client finds, such as `invalid_join_response` or
`unexpected_join_response`: it shows the unlisted text with the code, and the
English diagnostic of the server or the client is in the client log.
`MessageTextTests` fails for a text whose code neither a server sends nor the
client code names and for a placeholder that no server fills, and
`MessageCoverageTests` fails when a code of the worker's notices, gathering,
combat, or corpse closures has no text, when a code that GameService's API or
the worker makes has neither a text nor a listed reason that a player never meets
it, and when a code that ends a session has no text. A text says in the player's
words what happened and what to do, such as wait and try again, pick another
shard, or log in again, and never names an internal such as a lease, the registry,
or a catalog revision.

### Client Texts

The client's own labels and sentences, such as a window title, a button, or
`Quest accepted: {quest}`, are written by hand in `text/ui.json`, one entry
per text with a key below `ui/`, as `ui/<area>/<name>`: `ui/quests/accept`.
The code names a text by its key and never holds the sentence. A text may hold
placeholders like a message, which the code fills by name, with a plain value
or with another text key, such as `currency/name` for the name of the
currency, or with another client text, such as the reason inside
`The equipped item cannot move into the corpse slot: {reason}`.

To add a text, add its entry to `text/ui.json`, run
`dotnet run --project tools/TextTableCompiler`, and name the key in the code.
`UiTextTests` fails for a key in the client code that has no text and for a
text that no client code names.

The pseudo-locale shows every text of every table with accented vowels, such
as `Qúést Lóg`, and leaves placeholders and rich text tags alone.
`MMORPG > Tools > Pseudo Locale` in the Unity Editor switches it on from the
next start of Play Mode. A text that still reads as plain English on screen
is a literal in the code. The quest windows, the quest tracker, the quest
messages, the reasons the item rules give, and the inventory, equipment,
storage, corpse, and vendor windows with the errors of their controllers, below
`ui/items/`, `ui/inventory/`, `ui/corpse/`, `ui/vendor/`, and `ui/common/` for
words that several windows share, take every text from the table. So do the
login and character screens below `ui/login/` and `ui/characters/`, the status
texts of the combat HUD below `ui/combat/`, the ability tooltips, the weapon
an ability needs, and the fallback when an ability cannot be sent below
`ui/abilities/`, the experience bar and the level-up
banner below `ui/progression/`, and the world menu, its game
messages, the errors of the world interaction controller, and the notice over
a World whose connection is restored below `ui/world/`, and the world menu's
options and Examine texts of a transition's openings below `ui/transitions/`,
one pair per opening kind, such as `ui/transitions/ladder-down` and
`ui/transitions/ladder-down-examine`. The literals of the `Temporary` panels and of the F2 Debug and F3
Admin menus stay English by decision. A technical failure of the API and
realtime clients, the World scene catalog, or the catalog loaders shows the
text of its code from the messages, as [Messages](#messages) describes.

## Compile And Verify

One command compiles everything in the order the compilers need, including the
item and quest fixture catalogs of the tests, and ends with the list of compiled
files that changed:

```powershell
& .\tools\Compile-Content.ps1
```

`-Verify` writes nothing and fails when a compiled file is stale. Use the
command after every content change, after a format change, and to settle a
merge conflict in a compiled file, as
[A Merge Conflict In A Compiled File](#a-merge-conflict-in-a-compiled-file)
describes. It does not write the two kinds of files that the Unity Editor owns,
the item presentation catalog and each World's `collision.json`.

The compilers also run one at a time, which is what the Unity content tools and
CI do. The actor and collision compilers work on every World at once. Every compiler
finds the repository root from the current directory, so it runs from any
directory of the repository. Run the item catalog compiler before the actor
compiler, because actor content refers to item content: the actor compiler reads
`Items/core.item-catalog.json` from the generated root and checks Mob loot,
vendor capabilities, and resource profiles against it. Run the collision and
quest compilers after the actor compiler, because they read the compiled actor
catalog and World spawns; the quest compiler also reads the compiled item
catalog, and so does the ability compiler. From the
repository root:

```powershell
dotnet run --project tools/ItemCatalogCompiler
dotnet run --project tools/WorldActorCompiler
dotnet run --project tools/WorldCollisionCompiler
dotnet run --project tools/QuestCatalogCompiler
dotnet run --project tools/AbilityCatalogCompiler
dotnet run --project tools/TextTableCompiler
```

The text table compiler writes both hand-written tables, the messages and the
client texts.

Add `-- --verify` to check that the committed generated data matches the
content without writing anything; this is what CI runs. Verify mode fails when
authoring, runtime JSON, references, bounds, transforms, fingerprints, ordering,
or a revision diverge, when a World directory lacks one of its three files, or
when generated data exists for content that no longer exists, such as a
`Generated/Worlds/` directory that is no World or any other file next to the
actor catalog or a World's spawn file. A failure returns
exit code 1 and reports what is stale or invalid. Compile mode deletes orphaned
generated data together with its Unity `.meta` file.

Expected result: the item compiler prints the catalog revision with its number
of definitions and a warning line for each item above the Gear Power ceiling of
its required level, which never fails it, as
[Item Catalog Authoring](items/README.md#authoring-contract) describes; the
actor compiler prints the actor catalog revision with its
number of definitions and every World's spawn revision with its number of
runtime instances, the
collision compiler prints every World with its revision and chunk count, and the
quest compiler prints the quest catalog revision with its number of quests, and
the ability compiler the ability catalog revision with its number of abilities.
The item, actor, quest, and ability compilers each also print their text table with its
revision and its number of texts, and the text table compiler prints the
messages table.

`--content-root <directory>` and `--generated-root <directory>` point a compiler
at other directories. The Unity content tools use them to validate candidate
content in a temporary directory before anything is written.

Every compiled file has one text form, whichever tool writes it. The collision
manifest is written by `CollisionWorldManifestJson` in both the collision
compiler and the Unity collision bake, and verify mode compares its text.

### A Merge Conflict In A Compiled File

Every compiled file carries a `revision` line that any change of its content
changes, so two branches that change the same kind of content conflict in the
compiled file even when their authored files merge cleanly. Never resolve such
a conflict by hand:

1. Resolve the conflicts in the authored files below `content/` as usual.
2. Take either side of every compiled file, for example with
   `git checkout --theirs -- src/Shared/WorldData/Generated tests/Fixtures`.
3. Run `& .\tools\Compile-Content.ps1`, which writes every compiled file from
   the merged content, and add the result.

When both branches raised the same format version or took the same migration
id, give the later change the next free number before compiling. GitHub shows compiled files collapsed in a pull request, because
`.gitattributes` marks them as generated.

### What A Change Needs

- Compile changes to items, quests, abilities and texts and commit the
  generated files. Restart the services that load them, as
  [Content The Services Load](../docs/LOCAL_DEVELOPMENT.md#content-the-services-load)
  describes. With compatible formats the next Enter World refreshes the set
  without closing the game. Follow
  [Server-First Updates](../docs/PROJECT_ARCHITECTURE.md#server-first-updates)
  when adding a kind of content.
- Use an [asset release](../docs/DEPLOYMENT.md#asset-releases) for compatible
  art, audio, item presentation, World scenes and their collision. A new
  format that the player cannot read needs a client update.

## Changing A Content Format

Compiled content is never converted. A format change raises the format version,
the compilers write every compiled file again, and every reader accepts exactly
its own version, as [Rules](#rules) says. Old data meets new code in only three
places, and each has its rule:

- The GameService database mirrors the structural fingerprint of every item
  definition and quest and refuses to start when the fingerprint of one in use
  changed, as [Item Catalog](../docs/SERVICE_FEATURES.md#item-catalog) and
  [Quests](../docs/SERVICE_FEATURES.md#quests) describe. A change to a
  fingerprint recipe or to a structural field therefore ships with a migration
  that restamps the stored values from the old fingerprints to the new ones, as
  `SecureContainerRemovalMigration` and `CloakEquipmentRemovalMigration` do.
  `IronSwordOffHandMigration` also writes the equipment slot row that the new
  fingerprint covers, so the mirrored rows match the stamp before the seeder
  writes them again.
- The client's content cache holds files by revision, so a client fetches the
  new revision.
- An older client that meets a newer served format gets
  `client_update_required`.

[Content Resolution At Start](../docs/UNITY_CLIENT_ARCHITECTURE.md#content-resolution-at-start)
describes the last two.

Each compiled document has one `Stamp` function that writes all its hashes
from its content, first the structural fingerprints of its elements and then
the revision: `ItemCatalogCompiler.Stamp`, `QuestCatalogCompiler.Stamp`,
`AbilityCatalogCompiler.Stamp`,
`WorldActorCompiler.StampCatalog` and `WorldActorCompiler.StampSpawns` for the
two actor documents, `TextTable.Stamp`, and
`ItemPresentationCatalogCompiler.Stamp`. Every serialized field of a compiled
document changes the revision through `Stamp`, or is listed as unhashed with its
reason in the hash coverage tests: `ContentHashCoverageTests` in
`Mmorpg.Shared.Tests` and `ItemPresentationHashCoverageTests` in the Unity
EditMode tests. They change each field of a fully populated sample, remove and
swap array elements, and fail with the field to hash when the revision stays the
same. The same tests pin the structural field sets of items and quests, and a
change to one is a decision that needs the migration above.

## Unity Content Tools

`MMORPG > Tools > Item Catalog`, `MMORPG > Tools > Content > Actor Studio`,
`MMORPG > Tools > Content > Spawn Authoring`, and
`MMORPG > Tools > Content > Quest Studio` load these files, validate every
change with the same command-line compilers that CI runs, and write all affected
source and generated files in one transaction that is rolled back on failure.
The tools need `dotnet` on the path, because they run the compilers with
`dotnet run`. The Item Catalog window edits item definitions and vendor profiles,
as [Item Catalog Authoring](items/README.md#unity-editor-workflow) describes.
Actor Studio edits NPCs, Mobs, resource nodes, and combat profiles, Spawn
Authoring places them in a World, and Quest Studio edits the quests and the quest catalog.

Everything else is edited by hand in its `catalog.json`: the item catalog
settings and identities, and the actor catalog's factions, presentation
archetypes, and the other profiles. Two kinds are edited in the tools: Actor
Studio edits the combat profiles, and Spawn Authoring a respawn profile's
population limit and respawn delay.

`MMORPG > Tools > World Collision > Bake Open Scene` bakes collision from the
open World scene into `worlds/<world-id>/collision.json` and the generated
chunks, and `Bake World Scenes` bakes every World scene, as
[Rebuild And Bake Workflow](../docs/DEVELOPMENT_WORLDS.md#rebuild-and-bake-workflow)
describes.

The saved files are the only source: SimulationWorker never reads a scene, and
the command-line compilers rebuild every compiled actor and spawn without Unity.

Actor Studio, Spawn Authoring, and Quest Studio share these behaviors:

- A searchable list with filters and a `Problems` filter. Hold Ctrl or Shift to
  select several entries; one editor then edits all of them, a field whose
  values differ shows a mixed value, a field applies only to the selected
  entries that have it, and a vector edit changes only the edited axis of each
  entry.
- References, such as profiles, presentation archetypes, actors, patrol paths,
  items, and quests, are chosen from dropdowns of the existing entries. A
  reference to a removed entry stays visible, marked as unknown, and fails
  validation.
- Live validation with the shared compiler. A field with a problem turns red,
  the list marks its entry, and the problems panel below names the field path,
  such as `interactionBounds.sizeY`; clicking a problem selects the entry and
  focuses the field. A clean workspace shows `No problems found.`.
- Undo and redo with Ctrl+Z and Ctrl+Y while no text field has keyboard focus;
  every edit, such as a whole drag in the Scene view, is one step. Unsaved
  edits survive script reloads, `Reload` discards them after a confirmation, and
  closing the window asks whether to save them. The tools remember the files
  the edits were made on: when a script reload follows a change of the files on
  disk, such as a `git pull`, the pulled files load as they are. Quest Studio
  then applies the unsaved edits on top of them, quest by quest, and names the
  quests whose edits gave way because the files changed them too; the other
  tools keep the pulled files and say that the edits were not restored.
- A save, and `Preview Changes`, stop when the tool's content files changed on
  disk since it loaded them, list the changed files, and write nothing, so a
  save never deletes or writes over a file it did not load. `Reload` loads
  them.
- `Preview Changes` compiles with the content compiler and lists every canonical
  file, with changed files in bold, or reports `No canonical changes detected.`.
  `Save + Compile` lists the runtime changes for confirmation with
  `Write files`, writes the authoring files and the compiled files in one
  transaction, and deletes the definition file of a removed entry. The actor
  tools write the actor catalog, one file per actor, the spawn file, the
  compiled actor catalog, and the compiled spawns of every World, and then
  recompile the World collision; the preview lists `Recompiled world actors:
  <world-id>` only for another World whose compiled spawns changed, which an
  actor change alone never does; when
  that last step fails, the status says so, and the collision stays stale until
  `tools/WorldCollisionCompiler` runs. `Verify Canonical` runs the compiler's
  verify mode. A save without changes leaves every file byte for byte the same.
- Only the list and the editor shrink with the window; the problems panel, the
  status line, and the action buttons keep their height. A long status is cut
  at a third of the window, and its tooltip shows all of it.

### Actor Studio

Actor Studio edits the shared actor catalog that every World compiles against.
Its list filters by actor kind, faction, capability, tag, and problems. With
several actors selected, kind, faction, disposition, presentation, tags, Mob
lifecycle settings, and interaction and collision bounds edit every selected
actor at once; id, display name, examine text, and capabilities are edited one
actor at a time. A capability's `Profile` dropdown lists the vendor profiles of
the compiled item catalog for a `vendor` capability and the resource profiles
for a `gathering` capability.

1. Open `MMORPG > Tools > Content > Actor Studio`. Create an actor from a
   template with `New NPC`, `New Mob`, or `New Resource Node`, or select actors
   and click `Duplicate`, which copies each with a new unique stable id, such as
   `npc.city_services.copy`.
2. Fill in the `Actor Definition` section: kind, faction, disposition,
   `Stable Actor Id`, `Display Name`, and `Examine Text`. Choose the
   `Presentation Archetype` and add tags with `Add Tag`.
3. For a Mob, set its `Level`, which its nameplate shows, its
   `Experience Percent`, the share of the experience of its level that it
   gives, 100 for a new Mob, and choose the profiles under
   `Combat And Lifecycle`: damage policy, activity, respawn,
   combat, brain, locomotion, and loot profile, corpse persistence (`Live` or
   `Durable`), corpse lifetime, and `Kill Credit`. Use `Tagger` for
   [shared kills](../docs/SOCIAL_SYSTEM_DESIGN.md#shared-kills) or
   `Contributors` for personal boss rolls. In `actors/catalog.json`, a
   loot profile can set `gold` to a nonnegative whole amount (default 0).
   A profile with Gold may have an empty entries array. Set an entry's
   `rare` flag to true for Roll or Pass on shared kills (default false).
   World Actor Studio preserves both settings on save. Edit their values
   in the catalog before opening the Studio.
   NPCs and resource nodes show a note because they are invulnerable.
4. Set the `Authoritative Interaction Bounds`, `Local Center` and `Size`, which
   a front-view preview draws. For a resource node also set `Collision Center`
   and `Collision Size`, the box that blocks walking; for NPCs and Mobs both stay
   zero and cannot be edited.
5. Under `Composable Capabilities`, use `Add Capability`, then set each
   capability's `Stable Capability Id`, `Kind`, `Display Name`, `Menu Option`,
   and, for a vendor or gathering capability, its `Profile`. `Move Up`,
   `Move Down`, and `Remove` change the list, whose order is the menu order.
6. Click `Preview Changes`, then `Save + Compile`, then `Verify Canonical`.

Expected result: the problems panel shows `No problems found.`, the preview
marks the changed files, the save writes them, and verification reports the
same revisions as the save.

Renaming and deleting protect the spawns. A changed `Stable Actor Id` of an
actor that only the edited World places renames the actor and its spawns in one
undo step; an actor that another World places keeps its id, and the status
names that World. `Delete` removes only actors that no spawn places and
otherwise lists the spawns that place them.

Each presentation archetype maps to a prefab in
`Assets/Content/WorldActors/WorldActorPresentationRegistry.asset`. Assign a
prefab in the archetype's `Replaceable Prefab` field; it must be stored below
`Assets/Prefabs/WorldActors`, an Addressables folder entry, and the field
rejects any other prefab. The registry stores it as an Addressables reference
and changes presentation only. To reuse a model with a different texture or
tint, give the new archetype its own [Mob material variant](../docs/ART_PIPELINE.md#prefabs).
An archetype without a prefab shows a tinted
fallback, with one warning, until one is assigned. `Create Presentation
Registry` appears only when the registry asset is missing. How the client shows
actors is described in
[Unity Client Architecture](../docs/UNITY_CLIENT_ARCHITECTURE.md).

#### Combat Profiles

The `Combat Profiles` button in the toolbar switches the list to the combat
profiles of the catalog, and `Actors` switches back. Each row shows the profile
id, how it is written, `values` or the Power it is written from, such as
`power 180`, and its Mob Power, such as `values | Mob Power 129.2`. A Mob's
`Combat Profile` choice in the actor form shows the same Mob Power. Every edit
shares the actors' undo, live validation, preview, and save, and a save writes
`catalog.json` with every profile it did not change byte for byte the same.

1. Select a profile, or click `New`, which copies the selected profile, or
   creates a valid profile written with values when none is selected, with a
   new id such as `mob.feral_alpha.copy`. `Remove` removes the selected
   profiles that no actor uses and names the actors of the others.
2. Edit the `Stable Profile Id`: a rename also renames the profile in every
   actor that uses it, in one undo step. `Used by` names those actors.
3. Under `Attack`, set `Attack Style`, `Damage Type`,
   `Attack Interval Seconds`, `Attack Range`, and `Stat Multiplier %`.
4. Under `Written With`, choose `Values` or `Power`. With `Values`, set
   `Maximum Health`, `Minimum Damage`, `Maximum Damage`, and the stat rows,
   which `Add Stat` and `Remove` change. With `Power`, set the `Power`, the
   `Damage Spread %`, and drag the handle of each part, health, damage, and the
   six Mob stats, from 0 to 100; the number beside it takes any weight up to
   1,000,000. Each row shows the part's share of the Power and the final value
   it gives, such as `Health 50 50 % 177`. Health and damage stop at 1, and a
   stat at 0 is left out of the file. One drag is one undo step.
5. Switching converts the profile in one undo step, so no work is lost and its
   numbers never disagree. From values, the Power is the Mob Power of the
   values before the multiplier, rounded to a whole number, the spread follows
   the damage range, and the weights follow each part's value in Gear Power, at
   most 100, scaled so that the values come back as close as whole numbers
   allow. A profile whose Mob Power rounds below 1, such as a wolf's profile
   with 10 health instead of 50, Power 0, which any armed character beats, has
   no Power that gives its values back,
   so it stays written with values and the status says
   `A Mob that any armed character beats has Power 0, so it cannot be written from a Power.`
   From a Power, the values are the ones the Power gives. A profile with
   a problem stays as it is, and the status says why.
6. The `Result` section shows, after every edit, the final health, the damage
   range and interval, the damage per second with two decimals, each stat after
   the multiplier, and the Mob Power with one decimal. It compiles the one
   profile with the shared actor compiler against the compiled item catalog
   and computes the Power with `MobPower`, as the Mob table does. While the
   profile has a problem it shows `-`, and the problems panel names the field,
   such as `statMultiplierPercent`, or the part, such as
   `power.weights[0] (health)`, whose handle turns red.

Mob Power appears only in the content tools; nothing of it reaches the game.

### Spawn Authoring

Spawn Authoring edits spawn points, groups, areas and patrol paths in a
separate window per World. The menu uses the active scene's manifest, with
`development-world-1` as the fallback. For a scene shared by several Worlds,
use [World Builder](../docs/DEVELOPMENT_WORLDS.md#world-builder) to open the
World named by its collision authoring. Placing an actor there uses the same
pending edits and undo history. Activate the matching scene for handles, new
entries and Ground Snap. Filter the list by type, actor and problems.
With several entries selected, actor, patrol path,
position, yaw, group layout, area settings, and Mob lifecycle settings edit
every selected entry that has them. A new entry gets a generated stable id, such
as `development_world_1.new_point`. Keep every position and patrol
point on clear, flat ground; the
[Layout Tests](../docs/DEVELOPMENT_WORLDS.md#layout-tests) check it.

1. Open `Assets/Scenes/DevelopmentWorld1.unity`, a Scene view, and
   `MMORPG > Tools > Content > Spawn Authoring`. With `Scene Preview` on, the
   Scene view draws every entry and the handles of the selected ones.
2. Create an entry with `New Point`, `New Group`, `New Area`, or
   `New Patrol Path`, which places it at the Scene view pivot, or select one in
   the list or by clicking its marker in the Scene view; Ctrl-click adds to the
   selection. `Duplicate` copies the selection one unit along X, and `Frame`
   frames it in the Scene view.
3. Set the `Stable Id`, the `Actor`, and for a Mob spawn the `Patrol Path`. Move
   the selection with its handle in the Scene view or set `Position` and
   `Yaw Degrees`, and click `Ground Snap` to put it onto the scene collision
   below it. A group has `Rows`, `Columns`, and `Spacing`; an area has
   `Minimum XZ`, `Maximum XZ`, `Count`, and `Seed`; a patrol path has patrol
   points with `Wait Seconds`, edited with `Add Patrol Point`, `Move Up`,
   `Move Down`, and `Remove`.
4. Check `Mob Lifecycle` when the entry places a Mob. Its activity and respawn
   profile and the respawn profile's `Population Limit` and
   `Respawn Delay Seconds` belong to the Mob definition and its respawn profile,
   so a change applies wherever that Mob spawns. `Presentation Preview` shows the
   prefab mapped to the placed actor.
5. Click `Preview Changes`, then `Save + Compile`, then `Verify Canonical`.

Expected result: the preview shows the exact neutral JSON of the spawn file,
the save writes it with the compiled spawns of the World and recompiles the
collision, and verification reports the same revisions. `Ground Snap` reports
when no collider lies below an entry.

Renaming a patrol path updates the spawns that follow it in the same undo step.
`Delete` keeps a patrol path that a remaining spawn still follows and says so.
How to check the result in the running game is in
[Manual Testing](../docs/MANUAL_TESTING.md).

### Quest Studio

Quest Studio edits the files in `quests` and writes the compiled quest catalog,
`src/Shared/WorldData/Generated/Quests/core.quest-catalog.json`. Its list
filters by giver, turn-in NPC, objective kind, tag, and problems. With several
quests selected, giver, turn-in NPC, minimum level, recommended Gear Power,
repeatable, tags, reward Gold, and reward experience edit every selected quest
at once; id, title, texts, requirements, items,
and steps are edited one quest at a time. With no quest selected, the editor
shows the quest catalog's `Maximum Active Quests` and its retired ids.

The dropdowns offer what the compiler accepts: NPCs with the `quests`
capability for the giver, the turn-in NPC, a delivery, and a conversation;
placed Mobs and the tags of placed Mobs for a kill objective; placed resource
nodes for a gathering objective; protected quest items that no other quest
uses for start items, and every item but another quest's quest items for a
collect or delivery objective; ordinary items without policies for rewards;
and for a requirement every quest that does not already require this one,
directly or through others, which would form a cycle. They come from the
compiled items and actors, so after a save in the Item Catalog or Actor Studio,
click `Reload References`, which keeps the quest edits.

`Reload` with unsaved edits asks whether to keep them on top of the files on
disk, quest by quest, or to discard them. A quest file that is not in the form
Quest Studio writes, for example because of a field that the content model does
not know, shows as a warning, because the quest compiler rejects it; a save
writes it in that form. `Verify Canonical` checks the quest files this way too,
like the Unity tests, besides the compiler's verify mode.

1. Open `MMORPG > Tools > Content > Quest Studio`. Create a quest with
   `New Quest`, which offers `Kill Quest`, `Collect Quest`, `Delivery`,
   `Talk-To Quest`, `Gathering Quest`, and `Several Steps`, or select quests and
   click `Duplicate`, which copies each with a new id, such as
   `quest.wolves_at_the_gate_copy`. A template names the first quest NPCs, Mob,
   resource node, and material, and compiles as it is; `Delivery` hands three of
   the material to the second quest NPC. A quest item belongs to one quest, so a
   quest that needs its own start item gets a new quest item from the Item
   Catalog window.
2. Under `Quest`, set the `Stable Quest Id`, `Title`, `Giver`, `Turn-In NPC`,
   `Minimum Level`, `Recommended Gear Power`, which 0 leaves out of the quest
   dialog, and `Repeatable`. Under `Dialog`, write the `Offer Text`,
   `Progress Text`, and `Completion Text`; a line break typed into a text becomes
   a space, because every quest text is one line.
3. Under `Required Quests`, use `Add Requirement` and choose the quests that must
   be completed first, and add tags under `Content Tags`.
4. Under `Start Items`, add the quest items the giver hands out at acceptance.
5. Under `Steps`, each step has its `Step Id` and objectives. Each objective has
   an `Objective Id`, a `Kind`, its tracker `Text`, a `Count`, and the fields
   of its kind: `Targets` with `Listed Mobs` or `Mobs With A Tag` for a kill
   objective, the `Item` and, for a quest item, `Quest Drops` with `Mob`,
   `Chance (basis points)`, and `Quantity` for a collect objective, the `Item`
   and `Deliver To` for a delivery, `Talk To` and the NPC's `Line` for a
   conversation, and the resource nodes for a gathering objective. Changing the
   kind clears the fields the new kind does not use and fills the ones it needs.
   `Add Objective`, `Add Step`, `Move Up`, `Move Down`, `Move Step Up`,
   `Move Step Down`, `Remove`, and `Remove Step` change the order.
6. Under `Rewards`, set the `Reward Gold` and the `Reward Experience`, 0 for a
   new quest, and add `Reward Items` and the `Reward Choice`, none or two to
   six items of which the player picks one.
7. `Quest Chain` shows the selected quest's chain in rows, each row needing
   quests from the rows above it, and `NPC View` lists every quest the chosen
   NPC gives, receives, or appears in. Clicking a quest in either selects it.
8. Click `Preview Changes`, then `Save + Compile`, then `Verify Canonical`.
   The save lists the changes for confirmation, such as
   `Added quest: quest.new_kill`, and writes the quest files and the compiled
   quest catalog.

How to check Quest Studio by hand is in
[Manual Testing](../docs/MANUAL_TESTING.md#quest-studio).

A saved quest's id is permanent, as
[Changing Released Quests](../docs/QUEST_SYSTEM_DESIGN.md#changing-released-quests)
describes. `Delete` removes only quests that no remaining quest requires, says
which ones it kept, and moves the id of a saved quest to the retired ids;
changing the `Stable Quest Id` of a saved quest retires the old id after a
confirmation and updates the quests that require it. A quest that was never
saved is deleted or renamed without a trace. A save also retires every saved
quest that left the catalog and keeps every retired id, even when undo across
a save took the retirement away, and the problems panel names a retired id that
undo brought back. Saved means as Quest Studio last loaded or saved the files:
a new quest or a rename never takes the id of a saved quest, also one that undo
took out of the catalog. To try Quest Studio without
keeping the result, discard the changed files with
`git restore content/quests src/Shared/WorldData/Generated/Quests` and delete
any new definition file before GameService starts, because GameService never
forgets a quest id that it has mirrored.
