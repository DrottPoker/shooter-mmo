# Development Worlds

The repository has two development Worlds: a test World with a zone for every
developed feature, and a stress arena that keeps every player and actor in one
interest radius. This document describes what each one is for, their layouts,
how their scenes are composed, rebuilt, and baked, the World Builder, which makes
a World's water and the beds it carves into the terrain from shapes, and the
rules for authoring buildings that open, World collision, and water.

A World is reusable content. A shard references one World at a time and may
change that reference only while the shard is fully offline and drained; see
[Rebind An Offline Shard](LOCAL_DEVELOPMENT.md#rebind-an-offline-shard-to-another-world).

## Checked-In World Registry

| World ID | Unity scene | Purpose | Local shard | Playable bounds | Authoritative spawn |
| --- | --- | --- | --- | --- | --- |
| `development-world-1` | `DevelopmentWorld1` | Stress arena: many bots and clients on a small area | `local-shard-2`, `Local Stress Arena` | X/Z `-31` to `31` | `(0, 0, 0)`, yaw `0` |
| `development-world-2` | `DevelopmentWorld2` | Test World: one zone for every developed feature | `local-shard-1`, `Local Shard 1` | X `-190` to `428`, Z `-190` to `1236`: the surface X/Z `-190` to `190` and the [underground area](#underground-area) from Z `1000` | `(0, 0, -12)`, yaw `0` |

The checked-in SimulationWorker configuration requests `development-world-2`
for `local-shard-1`, and its `StressArena` launch profile requests
`development-world-1` for `local-shard-2` on UDP port `27016`, so both Worlds
run side by side; see
[Run The Stress Arena Shard](LOCAL_DEVELOPMENT.md#run-the-stress-arena-shard).
GameService accepts and persists a shard's World binding only when the shard is
offline and drained.

The client's World scene catalog, `Assets/Content/Worlds/world-scene-catalog.json`,
maps each World id to its scene, and both scenes are Addressables World scenes.
Build Profiles contain only LoginMenu and CharacterSelect; see
[Scene And UI Flow](UNITY_CLIENT_ARCHITECTURE.md#scene-and-ui-flow).

Both scenes are built by checked-in editor builders, so neither is edited by
hand. Each World's content lives in `content/worlds/<WorldId>`:

- `world.json` is the only source of the spawn, the playable bounds, the
  places, and the transitions between them. Its bounds hold every place: the
  surface and, north of `undergroundStartZ`, each underground place. The
  builders read it to place `PlayerSpawn`, to stand the boundary walls around
  the surface place, and to build each underground room on its place, and
  SimulationWorker reads it to spawn characters, clamp movement, and move a
  character through a transition. Its bounds
  stay within 65,535 m of the origin on x and z, and its ground height and spawn
  within 511 m up or down, the range of the
  [Remote Entity Record](REALTIME_PROTOCOL.md#remote-entity-record); a manifest
  beyond that is refused.
- `actor-spawns.json` is the only source of NPC, Mob, and resource node
  positions; the layouts only keep those positions clear. A resource node blocks
  movement with its collision box, which the collision compilers add to the
  World's collision from the compiled actors.
- `collision.json` is the collision the bake writes from the scene; see
  [Rebuild And Bake Workflow](#rebuild-and-bake-workflow).

## Shared Look

The Worlds are a readable greybox, not final art. The colors mean the same thing
in both:

| Color | Meaning |
| --- | --- |
| Green with a grid | Ground. Thin lines every meter, a strong line every 4 meters |
| Light brown | Paths, roads, and zone floors that are only paint |
| Light grey | Town square, booth, and arena floors |
| Blue grey | Buildings, platforms, walls, and pillars |
| Brick red | Roofs |
| Orange | Ramps, stairs, railings, cover, crates, and the bridges |
| Bright green | A movement test the character gets through |
| Bright red | A movement test the character must not get through |
| Brown grey | Rock |
| Dark brown and dark green | Tree trunks and crowns; the dark brown is also the wood of the mine's openings on the surface: the mouth's frame and the shaft top's curb and ladder |
| Water | The stylized water materials of [Water](ART_PIPELINE.md#water) |
| Sand | Beaches, banks, and the ground under water |
| Cyan | Spawn pads, range stripes, and interest markers |
| Charcoal | Boundary walls |
| Black, unlit | The void: a shaft's opening, the dark that the keep's cellar stair ends in, the sides and bottom of a stair down's well, the panel and niche of a mine's frame, the panels at the top of a stair up, drawn toward the room only, and the foundations below the walls of a room's raised part, which cast and receive no shadows. The mine's terrain is its collision only and is not drawn, so the dark shows wherever its floor meshes and its model draw nothing |
| Earth brown | The mine's floor meshes, lit |

The keep's cellars are built of the masonry kit and the mine is a model, both
from Blender with their own painted stone, rock, wood, and iron; see
[Underground Area](#underground-area).

Signs on two posts name every zone and test station, and floor labels give the
measured values, such as `0.34 m` or `42 deg`. Labels are world-space TextMesh
Pro text in the UI font, sharp at any distance: they hide behind walls like any
other surface and never take pointer input. Sign posts, buildings, rocks, and tree trunks collide;
roads, floor paint, sign boards, labels, and tree crowns do not.

## Development World 1: Stress Arena

A 64 by 64 meter walled floor whose diagonal of about 88 m stays inside the
128 m interest enter radius, so every player, bot, NPC, and Mob is visible to
everyone at once. This is the worst case for replication, interest, and Mob AI
load.

| Element | Position or area | Notes |
| --- | --- | --- |
| Ground | `(0, -0.25, 0)`, size `(64, 0.5, 64)` | Four collision chunks |
| Boundary walls | 3 m high, inner faces on X/Z `±31` | |
| Spawn and loot hotspot | `(0, 0, 0)`, 8 by 8 m cyan pad | All bots spawn here; the stress loot hotspot is the spawn |
| Open floor | The center | The 10 m square that stress bots walk from the spawn, X and Z `0` to `10`, stays free |
| Pillars | `(±14, 0, ±14)`, 2 by 3 by 2 m | Give bot route planning detours |
| Low cover | `(±8, 0, -12)`, 6 by 1.2 by 0.8 m | |
| High cover | `(±20, 0, 17)`, 4 by 3 by 0.8 m | |
| Service booth | Mira at `(0, 0, 25)` facing the spawn | Trade, bank, recovery, insurance, and quests |
| Gathering field | Nine Iron Veins, 3 by 3, 4 m apart, centered at `(24, 0, 0)` | Shared veins for gathering contention |
| Wolf pen | X `-31` to `-17`, Z `-7` to `7`, 2 m walls with a 5 m opening to the east | Four Feral Wolves patrol inside and attack players near the opening |
| Platform | 1 m high, X `4` to `16`, Z `-27` to `-21` | A 10 degree ramp from the north and four 0.25 m stairs from the south |

## Development World 2: Test World

A 384 by 384 meter World with a walled town in the center and one test zone in
each direction, 30 to 110 m from the town, so every zone is a short walk away.

```text
                         North (+Z)
+------------------+------------------+------------------+
| Waterside        | Movement course  | Highlands        |
| lake, river,     | steps, slopes,   | hills, peak,     |
| ford, bridge,    | gaps, stairs,    | cliffs, tunnel   |
| sea at the       | bridge, maze,    |                  |
| World's edge     | camera tests     |                  |
+------------------+------------------+------------------+
| Interest road    | Town             | Combat range     |
| to the outpost   | spawn, Mira,     | PvP arena,       |
| 172 m away       | guards, houses   | range lane       |
+------------------+------------------+------------------+
| Wolf woods       | Meadow           | Quarry           |
| wolves and the   | Grey Wolves,     | seven Iron Veins |
| alpha lair       | oak grove        | the mine mouth   |
+------------------+------------------+------------------+
```

### Town

| Element | Position or area | Notes |
| --- | --- | --- |
| Town walls | 3 m high, inner faces on X/Z `±36`, 10 m gates in the middle of each side, corner towers | |
| Spawn | `(0, 0, -12)`, cyan pad | Faces Mira |
| Mira the Quartermaster | `(0, 0, 6)`, facing south | The service hall stands behind her |
| Town guards | `(-4, 0, -33)` and `(4, 0, -33)` | Inside the south gate; a third guard stands in the test house |
| Service hall | X `-9` to `9`, Z `12` to `20`, 6 m high | Routes around it; a click on its roof ends beside it |
| Pilot keep | X `-33` to `-14.6`, Z `14` to `28.4`, the model's origin at `(-22, 0, 23)` turned 180 degrees, the gate at X `-24.25` to `-21.75` on Z `18` facing the square | The [building from Blender](ART_PIPELINE.md#buildings), described below |
| Arcade | Four pillars around X/Z `16` to `28` with a roof at 4 m | Walk under a roof, which fades while the character stands below it |
| Open house | X `-27.5` to `-16.5`, Z `-27.5` to `-16.5`, doorway on the east side at Z `-23.2` to `-20.8` | Walk into a room through a door; the roof fades and the 4 m walls are cut to their base on the camera's side |
| Test house | X `16` to `28`, Z `-15.5` to `-7.5`, turned so its door faces west, at Z `-10.8` to `-9.2` | Two storeys that open, described below |
| Crates | Around `(23, 0, -23)` | Small obstacles |

The test house shows a building that opens, as
[Buildings](GAME_FEATURES.md#buildings) describes, and follows
[Building Authoring](#building-authoring). Its group `TestHouse` stands at
`(22, 0, -11.5)`, turned 180 degrees, so its local east is world west; the
positions below are in the world:

| Part | Position or area | Notes |
| --- | --- | --- |
| Ground storey | Floor at 0, painted light brown, walls 3.05 m high, 0.3 m thick | Two rooms parted at X `22` by a partition with a 1.6 m doorway at Z `-14.3` to `-12.7`; the door and the doorway are 2.3 m high |
| Stairs | X `26.3` to `27.7`, ten 0.33 m steps with 0.5 m treads from Z `-8.3` down to `-13.3` | Along the far wall of the far room, rising southward from their foot at the north wall up to the upper floor at 3.3 m |
| Upper storey | Floor at 3.3 m, 0.25 m thick, walls up to 6.6 m without a door | The floor leaves an opening above the stairs, X `26.2` to `27.7`, Z `-13.3` to `-7.8`, with a 1 m railing along it |
| Guard | `(19, 3.3, -11.5)`, facing the stairs | A town guard on the upper floor, above the first room |
| Roof | X `15.5` to `28.5`, Z `-16` to `-7`, 6.6 to 7 m | |
| Sign | `(13.5, 0, -14)` | `TEST HOUSE`, south of the door |

The pilot keep, `art/Buildings/PilotKeep`, is the imported model placed whole as
a prefab instance named `PilotKeep` below `Town`, so its colliders and its
cutaway are the model's, as [Building Authoring](#building-authoring) describes
for a building from Blender. It replaced the solid northwest house. The model's
origin stands at `(-22, 0, 23)`, turned 180 degrees, so the model's north, its
gate side, faces south across the square, with open ground behind a camera that
follows a character in. A point `(x, z)` of the model's plan in Blender, X east
and Y north, stands at `(-22 - x, 23 - y)` in the World:

| Part | Position or area | Notes |
| --- | --- | --- |
| Ground floor | Floor at 0, the hall west of the partition at X `-20.5`, and east of it the room the model calls its west room | The gate, 2.5 m wide and 3 m high, opens into the hall; the partition's doorway is 2 m wide at Z `22` to `24`; the postern, 2 m wide and 2.6 m high in the angled wall around `(-16.5, 0, 26.5)`, opens into the west room |
| Straight stairs | X `-21.9` to `-27.4`, Z `26.1` to `27.4` | Eleven 0.327 m steps with 0.5 m treads, rising westward to a landing at 3.6 m, a rail on their open side |
| Upper floor | Floor at 3.6 m | The railing along the stair well ends 1.5 m before the east wall, at the top tread; a chamber behind a partition at 45 degrees, and the tower door, 2.6 m high |
| Tower | Center `(-29, 18)`, 3.6 m outer radius | Curved stairs of eleven steps along its wall from the upper floor to its top room at 7.2 m, the top room's floor open over the whole stairs, and its cone roof |
| Upper floor stand | X `-24.6` to `-24.2`, Z `18.7` to `19.1`, 0.9 m high | A wooden stand behind the gate wall that collides, with a candle on it |
| Lights | The gate torch at `(-21.35, 2.1, 17.2)` outside the gate and the hall lantern at `(-24.8, 2.2, 19.4)` inside it, both on the gate wall's upper part; the hall table's candle light at `(-25.8, 1.5, 22.8)`; the stand's at `(-24.4, 5.1, 18.9)`; the tower table's at `(-27.7, 8.7, 18)` | Warm point lights without shadows: the torch at intensity 1 and 5 m range, the lantern at 1.5 and 6 m, the candles at 2 and 5 or 6 m, so a wall beside one is lit warm without blowing out and a candle lights a pool on its table. The torch and the lantern go out while the gate wall is cut, the others while their storey is hidden. The candles glow in `M_PilotKeep_Glow` |
| Look | Every wall, roof, floor, and piece of wood | [Tiling textures](ART_PIPELINE.md#buildings) painted stroke by stroke: light stone courses of 0.55 m that run unbroken around the tower and start above each storey's dark base course, blue slates whose rows run on around the cone, floor boards, planks, and red cloth. A cut wall's top shows one row of stones |
| Sign | `(-18, 0, 14)` | `KEEP`, east of the gate |
| Cellar stair | The well X `-17.6` to `-15.6`, Z `20.4` to `23.4`, along the east wall of the room east of the hall, the model's west room | A stone stair of the model that descends through the floor toward +Z, away from the default camera, with its curbs; the World's ground leaves a hole over it, and the builder adds the dark it ends in, in the group `KeepCellarEntry` below `Town`; described under [Underground Area](#underground-area) |

### Movement Course

North of the town, X `-60` to `50`, Z `64` to `144`. Each station sits just
inside or just outside a movement limit of the shared simulation: the 0.35 m
step height, the 45 degree slope limit, and the 0.7 m body width.

| Station | Position | What it shows |
| --- | --- | --- |
| Step heights | 3 by 3 m pads at X `-20`, `-12`, `-4`, `4`, `12`, south faces at Z `76.5` | Rises of 0.15, 0.25, and 0.34 m are climbed; 0.36 and 0.50 m are not |
| Slopes | Ramps at the same X onto separate 2 m pads, pad south faces at Z `96` | 20, 35, and 42 degrees are climbed; 48 and 60 degrees are not |
| Gaps | A 2.5 m wall at Z `112` from X `0` to `24` with gaps at X `4.25`, `12.25`, `20.25` | 1.5 and 1.0 m gaps are walked through; a 0.6 m gap is walked around |
| Stairs and ledge | Ten 0.30 m steps at X `-32` from Z `108` to a 3 m platform | Routes never step off the ledge: they only drop as far as the 0.4 m ground snap distance, so the way down is the stairs |
| Bridge | 4 m platforms at X `-20` and `20`, Z `136` to `144`, joined by a 4 m wide bridge | The west platform has a 10 degree ramp, the east one 0.25 m stairs; the bridge leaves 3.5 m of headroom below |
| Maze | X `-58` to `-34`, Z `76` to `100`, 6 m lanes | In from the south, out to the north |
| Camera tests | A corridor at X `44`, Z `80` to `92`, with a 2.6 m ceiling, and a 2 m alley between 8 m walls at X `40` to `42`, Z `100` to `116` | Camera collision in tight spaces |

The route planner searches a 0.5 m grid whose cell centers lie on odd multiples
of 0.25 m, and it keeps 0.4 m of clearance from walls. A gap narrower than 1.3 m
is therefore routed only where a cell center has that clearance on both sides,
which is why the station gaps are centered on cell centers.

### Highlands

The terrain test area. A Unity Terrain baked as a collision heightfield, so
hills, a mountain, and a tunnel use the same authoritative movement and route
planning as the boxes. The builder computes every height from a fixed function of
the position, so a rebuild reproduces the same terrain.

| Element | Position or area | Notes |
| --- | --- | --- |
| Terrain | origin `(60, 0, 60)`, size `(128, 40, 128)` | Heightmap resolution `129`, one sample per meter, at least 0.02 m above the ground box |
| Rolling hills | four smooth hills up to 4 m high | Steepest slopes below 19 degrees |
| Peak | summit `(118, 20, 152)` | Faces of about 31 degrees. The east face is the only way up |
| Cliffs | north, south, and west sides of the peak | About 61 degrees, too steep to climb |
| Tunnel | X `107` to `113`, Z `134` to `170` | Arched tunnel 6 m wide and 6.5 m high, along Z through the foot of the peak |
| South portal | Z `134` to `142` | Terrain holes at Z `136` to `141` open the south cliff |
| North portal | Z `162` to `170` | Terrain holes at Z `163` to `168` open the north cliff |

Terrain layers paint grass where the ground is 40 degrees or flatter and rock
where it is steeper. Rock means a slope the character cannot walk up, because the
walkable limit is 45 degrees.

Collision triangles are one-sided. The terrain faces up, so a walker inside the
tunnel passes below it. The tunnel arch faces in, so a walker on the peak passes
above the arch. The arch walls are the only collision that keeps a walker in the
tunnel. Each portal has two wing walls and a crown of boxes around the arch.
Together they seal the edges of the terrain holes, so the space inside the peak
cannot be reached. The terrain, the arch mesh, and the terrain layers are
generated assets below `Assets/Art/Terrain/DevelopmentWorld2`.

### Combat Range

| Element | Position or area | Notes |
| --- | --- | --- |
| PvP arena | 40 by 40 m around `(100, 0, 0)` | A 1.2 m wall that eyes see over, 6 m openings to the west and east, four 4 m full-cover pillars, and two 1 m low covers |
| Range lane | X `130` to `165` at Z `24` to `36` | A cyan start stripe and a stripe every 5 m, labeled up to 35 m, for measuring attack range |

Wolves are the combat targets in Development World 2, and other players are the
targets in the arena when the Shard allows player versus player.

### Interest Road And Outpost

A road leads west from the town to an outpost at `(-172, 0, 0)` with a guard at
`(-170, 0, 0)` and Sergeant Hale at `(-174, 0, 3)`, facing the town, who gives
and takes the outpost quests of the
[development quest chain](../content/README.md#quests). Cyan markers and signs
stand at 64 m (the collision streaming radius of two 32 m chunks), 128 m (the
interest enter radius), and 144 m (the interest exit radius) from the town
center. The outpost is more than 160 m from the spawn and every town actor, so
walking out removes the town from the client and brings the outpost NPCs in,
and walking back reverses it.

### Wolf Woods

| Element | Position or area | Notes |
| --- | --- | --- |
| Feral Wolves | Five in the spawn area X/Z `-120` to `-90` | They patrol `(-116, -116)`, `(-94, -110)`, `(-100, -92)`, and `(-118, -96)` |
| Trees | 16 trees around the wolf area | Trunks collide; crowns only block the view |
| Alpha lair | A ring of seven rocks around `(-160, 0, -160)`, open to the northeast | The Feral Alpha boss stands in the middle |

### Quarry

Seven Iron Veins: a 2 by 2 group 6 m apart around `(84, 0, -84)` and single veins
at `(104, 0, -76)`, `(76, 0, -104)`, and `(106, 0, -106)`, inside rock walls on
the south and east sides. The mouth of the [mine](#the-mine) stands against the
inner face of the east rock wall at Z `-90`: a timber frame in front of a black
niche, the end of the transition `quarry-mine-mouth`.

The mine's second way out, the top of its shaft, lies on open ground in the
World's south-east corner at `(165, 0, -165)`, 92 m from the mouth's arrival,
on flat ground away from every Mob, road, and building.

### Meadow

The meadow south of the town is open ground with six greybox trees, for crowds of
bots and players. Three Grey Wolves, defensive Mobs that only fight back, stand
in its spawn area X `-20` to `-4`, Z `-100` to `-84`, so a yellow nameplate can
be seen and a Mob can be fought without being attacked first. East of them, toward the quarry, the oak grove holds four Oak
Trees, the resource nodes that a Woodcutting Axe chops down, at `(38, 0, -80)`,
`(48, 0, -88)`, `(32, 0, -92)`, and `(42, 0, -100)`, with an `OAK GROVE` sign at
`(28, 0, -74)`.

### Waterside

The water test area in the northwest: a Unity Terrain baked as a heightfield,
four water bodies, a waterfall, a bridge, and the sea where the World ends. The
builder computes the ground from a fixed function of the position, and the World
Builder carves the beds of the water into it, so a rebuild reproduces the same
terrain and water. A `WATERSIDE` sign stands at
`(-60, 0, 60)`, and signs name the lake, the waterfall, the ford, the bridge,
and the sea.

| Element | Position or area | Notes |
| --- | --- | --- |
| Terrain | origin `(-192, 0, 64)`, size `(128, 8, 128)` | A 4 m plateau with one sample per meter that ramps down to the ground over 16 m at its east and south edges |
| Lake `waterside-lake` | center `(-108, 112)`, surface at 3.6 m | The shore lies 13 m from the center and the floor falls 0.3 m per meter, so the water is 0.5 m deep at 11.3 m, 1.2 m deep at 9 m, and at most 3 m deep; the bank rises to the plateau over 2 m |
| Waterfall outcrop | lip at `(-103.5, 124.5)` on the lake's north shore, facing the lake | Rock 10 m wide and 9 m deep with its top at 7.6 m, 4 m above the lake, and a ramp onto it from behind; a channel 3 m wide runs along its top from a spring under a boulder to the lip |
| Stream `waterside-stream` | along the outcrop's channel, surface at 7.5 m | 0.3 m deep, flowing toward the lip ever faster and foaming where it tips over; its surface reaches 0.1 m under the walls up to the lip and 5 cm past it, 2 cm inside the channel |
| Waterfall and pool | the water falls 3.9 m from the lip and lands 1.4 m out, at `(-103.9, 123.2)` | A column that starts 0.6 m before the lip with its top in the stream's surface and fades in over it, as wide as the channel, 3 m, and 0.3 m thick and nearly square where the stream's surface ends, that rounds and grows to 3.7 by 0.9 m as it falls; the lake is 1 m deep in a pool around the landing, so it is waded under the fall; the water churns and foams there, white water boils up, mist rises, and droplets fly |
| River `waterside-river` | from `(-113, 119)` in the lake to `(-149, 150)` at the sea | 8 m wide and 2 m deep; its surface stays level with the lake until it leaves it, then falls to the sea's level, which it reaches at its mouth; its banks rise to the plateau over 3 m, and its channel runs on under the lake's and the sea's water |
| Ford | `(-127.5, 132.8)`, 20 m down the river | 0.8 m deep for 6 m of the river, so it is waded across at the wading speed |
| Bridge | `(-140, 142.8)`, 36 m down the river | A 16 by 4 m deck with its top at 4.2 m, 1 m above the water, from plateau to plateau |
| Sea `waterside-sea` | a quarter disc around the corner `(-192, 192)`, surface at 3 m | The shore lies 60 m from the corner and the floor falls 0.15 m per meter, so the water is 1.2 m deep 52 m from the corner, and keeps falling out to the World's edge, down to a height of 0.1 m; the beach rises to the plateau over 10 m |
| Boundary walls | the north wall starts at X `-146` and the west wall ends at Z `146` | Both end out in deep water, so the sea is the edge of the World between them |
| Sea beyond the World | west and north of the bounds, out to 400 m | Shows only, over a sand floor that does not collide |

The builder writes the plateau and its ramps without any water and paints rock
where the ground is steeper than 40 degrees and grass elsewhere. The terrain is a
[World Builder](#world-builder) terrain with sand as its bed layer, so the lake,
the river, the sea, and the waterfall carve their floors, channel, beach, and
pool into it from their shapes, as the table gives them, and paint them with
sand. The terrain and its layers are generated assets below
`Assets/Art/Terrain/DevelopmentWorld2`.

The water is [World Builder](#world-builder) shapes below `Waterside/Water`: the
lake a `LakeShape` with a round shore of 48 points, the river and the stream
`RiverShape`s, the sea a `SeaShape` whose outline is the quarter disc and whose
horizon sides are west and north, and the waterfall a `WaterfallShape` from the
stream into the lake. The builder sets their values, and the World Builder
writes their surface meshes, the sea beyond the World and its seabed, and the
waterfall's column into the mesh assets next to the terrain. All water surfaces
draw with `M_Water` and the waterfall with `M_Water_Waterfall`, and the surface
meshes carry the data of the [water shader](ART_PIPELINE.md#water): the river
and the stream their flow, faster in the middle and fastest over the ford and
toward the lip, and their foam over the ford and at the lip; the sea its waves
and the foam lines that roll onto its beach; and the lake, a grid of 1 m cells,
the churn and spread around the waterfall's landing. The river's water is still
where it reaches into the lake and into the sea, and the sea's waves and foam
lines calm down at the river's mouth and toward the sea beyond the World, so
every pair of surfaces meets without a seam, and the waterfall's column covers
the end of the stream's surface with its flat top, as `WatersideJunctionTests`
checks.

### Underground Area

The rooms below the surface lie in the underground area, north of
`undergroundStartZ` `1000`, far beyond the surface's boundary walls, as
[Buildings And Underground](GAME_DESIGN.md#buildings-and-underground) decides.
Each room is a place of the World's `world.json`, and a transition is the only
way between places: a character whose position enters the volume of one end
stands at the arrival of the other end. The builder reads the places and the
transitions from `world.json` and builds the cellars on them from their room
maps with `UndergroundRoomBuilder`, called from
`DevelopmentWorld2Builder.Underground.cs`, and the mine in
`DevelopmentWorld2Builder.Mine.cs`. The lower cellar is the first level
reached from another level: the surface leads to the upper cellar, and the upper
cellar to the lower. The mine is the first place with two ways to the surface.

| Place | Kind | Area | Contents |
| --- | --- | --- | --- |
| `surface` | surface | X/Z `-190` to `190` | Everything above; the boundary walls stand around it |
| `keep-cellar-upper` | underground | X `0` to `22`, Z `1000` to `1018` | The pilot keep's upper cellar: a storeroom, a partition across the room with an arched gateway, and a stair down |
| `keep-cellar-lower` | underground | X `0` to `24`, Z `1220` to `1236` | The lower cellar, a crypt with a raised part, 202 m north of the upper cellar |
| `quarry-mine` | underground | X `300` to `428`, Z `1000` to `1128` | The [mine](#the-mine) below the quarry, a natural room of terrain: passages, a hall with pillars and a ledge, a chasm with a bridge, a side drift with Iron Veins, and a shaft up |

Four transitions join them:

| Transition | End | Place | Volume | Arrival |
| --- | --- | --- | --- | --- |
| `keep-cellar-entry` | Keep's cellar stair | `surface` | X `-17.6` to `-15.6`, Y `-2.2` to `-1`, Z `22.4` to `23.4` | `(-16.6, 0, 19.4)`, yaw `180`, in front of the stair's head in the keep's room east of the hall, facing away from it |
| `keep-cellar-entry` | Cellar stair | `keep-cellar-upper` | X `2` to `4`, Y `2` to `4.5`, Z `1017` to `1018` | `(3, 0, 1011)`, yaw `180`, on the floor 3 m south of the stair's foot, facing away from it |
| `keep-cellar-stair` | Stair down | `keep-cellar-upper` | X `18.3` to `19.7`, Y `-2.7` to `-1.5`, Z `1002.3` to `1003.225` | `(19, 0, 1007.5)`, yaw `0`, on the floor 1.5 m north of the stair down's entry, facing away from it |
| `keep-cellar-stair` | Lower cellar stair | `keep-cellar-lower` | X `2` to `4`, Y `2` to `4.5`, Z `1235` to `1236` | `(3, 0, 1229)`, yaw `180`, on the floor 3 m south of the stair's foot, facing away from it |
| `quarry-mine-mouth` | Mine mouth | `surface` | X `114.35` to `115.75`, Y `0` to `2.2`, Z `-90.95` to `-89.05` | `(111.85, 0, -90)`, yaw `270`, 2.5 m west of the volume in the quarry |
| `quarry-mine-mouth` | Mine entry | `quarry-mine` | X `304.25` to `305.65`, Y `3.8` to `6.2`, Z `1063.05` to `1064.95` | `(308.15, 4, 1064)`, yaw `90`, 2.5 m east of the volume in the entry |
| `quarry-mine-shaft` | Shaft foot | `quarry-mine` | X `414.05` to `415.95`, Y `6.8` to `9.2`, Z `1120.35` to `1121.75` | `(415, 7, 1117.85)`, yaw `180`, 2.5 m south of the volume in the shaft's room |
| `quarry-mine-shaft` | Shaft top | `surface` | X `164.3` to `165.7`, Y `0` to `2`, Z `-165.7` to `-164.3` | `(165, 0, -162.3)`, yaw `0`, 2 m north of the volume on the open side |

The way down is the stone stair of the keep's model in the floor of its room
east of the hall, the model's west room, which follows [Buildings](ART_PIPELINE.md#buildings) for a part that
reaches below the ground:

| Part | Position or area | Notes |
| --- | --- | --- |
| Steps | The well X `-17.6` to `-15.6`, Z `20.4` to `23.4` | Six steps of 0.33 m rise and 0.5 m tread descend toward +Z from the head at Z `20.4`, the first's top at -0.33, the sixth's at -1.98 between Z `22.9` and `23.4`, each solid down to -2.5 with a box collider of the model. The volume covers the two lowest steps and reaches above the fourth's top, as a stairwell's does |
| Sill, curbs, and lining | Z `20.2` to `20.4` before the head; X `-17.9` to `-17.6` along the west side and Z `23.4` to `23.7` at the far end; X `-15.6` to `-15.3` along the east side | The sill's top is the ground's. The curbs, 0.3 m wide and 0.5 m above the floor, higher than a step, close the west side and the far end, so the well is entered only at its head; on the east side the lining below the keep's wall continues the wall's inner face down |
| Hole | X `-17.9` to `-15.3`, Z `20.2` to `23.7` | The World's ground leaves it open over the well, the sill, the curbs, and the lining, whose colliders fill it, as [World Scene Composition](#world-scene-composition) describes |
| Dark | X `-17.6` to `-15.6`, Y `-2.5` to `0`, Z `23.4` to `23.7` | A `Void` box that collides below the far curb, built by the builder in the group `KeepCellarEntry` below `Town`, so the stair ends in black |

Each cellar is an underground room built of the
[masonry kit](ART_PIPELINE.md#underground-kits) from its room map,
`content/worlds/development-world-2/rooms/keep-cellar-upper.json` and
`keep-cellar-lower.json`, in the format of
[Underground Room Maps](../content/README.md#underground-room-maps).
`UndergroundRoomBuilder` builds each in its group, `KeepCellarUpper` or
`KeepCellarLower` below `Environment`, on the place's south-west corner, as
[Underground Room Authoring](#underground-room-authoring) describes. A cell is
2 m square: the cell at column `c` and row `r` of a map of `n` rows spans X
`2c` to `2c + 2` and Z `2(n - 1 - r)` to `2(n - r)` from the place's
south-west corner. Both cellars share:

| Part | Position or area | Notes |
| --- | --- | --- |
| Rock | The ring of cells along the place's edges, 2 m wide | No floor. The outer walls stand in it, 0.4 m thick, with their faces on the room's edge, 2 m inside the place's edges |
| Walls | Around the room, 2.5 m high | The kit's `Wall` and `WallB` in turn along each run, a `Post` at each corner: stone under a dark coping, on a dark base 0.3 m high. A wall is cut down to its base while the camera looks at its back |
| Floor | Every flat cell, top at 0 | The builder's floor meshes, `<Group>Floor_<x>_<z>` in chunks of 2 by 2 cells, and box colliders from each cell's top down to 0.5 m below the lowest floor |
| Stair up | The two rock cells north of the room's north-west cell, X `2` to `4`: Z `1014` to `1018` above, `1232` to `1236` below | The kit's `StairUp`: eight steps of 0.3125 m rise and 0.5 m tread rise northward from the room's edge to 2.5 m, the walls' height, on the place's north edge, between two cheeks 0.4 m thick, X `1.6` to `2` and `4` to `4.4`. The two highest treads hold the stair's volume. The builder closes its top with black panels that collide, 2.2 m high: one behind its highest step, on the place's north edge, and one on each cheek along its four highest steps, each drawn on its face toward the stair only, so nobody and no Mob steps off the stair |

The upper cellar, X `2` to `20` and Z `1002` to `1014` inside its walls:

| Part | Position or area | Notes |
| --- | --- | --- |
| Partition | X `14`, from the south wall to the north wall, with an arched gateway at Z `1008` to `1010` | The kit's `Partition` and `PartitionB`, 0.4 m thick and as high as the walls, with posts where it meets the walls and the arch. A part of it is cut down to its base while it stands between the camera and the character. The gateway is the kit's `Arch` with two iron `GateLeaf` pieces, 1 m long and 2 m high, swung open, which collide |
| Storeroom | West of the partition | Barrels at `(9, 1013)`, `(11, 1013)`, `(13, 1013)`, and `(13, 1003)`, crates along the west wall's south end between Z `1002` and `1008` and at `(4.7, 1002.8)`, a table with a candle at `(7, 1005)`, and a stool south of it; all collide, none can be climbed |
| Stair down | X `18` to `20`, Z `1002` to `1006`, in the room's south-east corner, entered from the north | The kit's `StairDown`: a well 1.4 m wide, X `18.3` to `19.7`, and 3.7 m long inside a curb 0.3 m wide and 0.5 m high, higher than a step, on its west, east, and south sides. Eight steps of 0.3125 m rise and 0.4625 m tread descend toward -Z from Z `1006`, the lowest's top at -2.5 between Z `1002.7625` and `1002.3`. The builder adds black collidable boxes 0.2 m thick around the well below the floor's colliders and under its steps, so nobody leaves the steps and nothing shows the room's underside. Its volume covers the two lowest steps |

The lower cellar, X `2` to `22` and Z `1222` to `1232` inside its walls:

| Part | Position or area | Notes |
| --- | --- | --- |
| Raised part | X `16` to `22` across the room's whole depth, top at 1 | Flat cells of level 2. Its stair cells, X `14` to `16` at Z `1224` to `1230`, are the kit's `Stair10`: four steps of 0.25 m rise and 0.5 m tread toward the east each. Beside them, at Z `1222` to `1224` and `1230` to `1232`, the raised part's edge is a 1 m ledge of the floor mesh that nobody climbs, and black foundations close the space below its walls |
| Altar | `(21.4, 1227)` on the raised part | The kit's `Altar` with its light |
| Tombs | Four, centered at X `7` and `13`, at Z `1222.6` along the south wall and `1231.4` along the north wall | The kit's `Tomb`, which collides |
| Pillars | Two at `(9, 1225)` and `(9, 1229)` | The kit's `Pillar`, cut down to its plinth while it stands between the camera and the character, there to judge how much a pillar hides |

Both cellars are lit by the kit's warm point lights without shadows, the only
light underground besides the client's own; see
[Underground Room Authoring](#underground-room-authoring) for the light rule.
Their values come from `tools/art/blender/underground_build/masonry_kit.py`
through the export record: the color `FLAME`, (1.0, 0.342, 0.073) in Blender,
where a light's color is linear, which the export records in sRGB as `#FF9E4C`
and Unity imports as (1.00, 0.62, 0.30), the same warm orange as the mine's
torches, and the power times 0.01 as the intensity:

| Light | Position | Light |
| --- | --- | --- |
| Torches | The kit's `Torch` on an iron stand in the middle of its cell: in the upper cellar at `(7, 1011)` and `(13, 1011)` in the storeroom and at `(19, 1009)` beside the stair down; in the lower cellar at `(5, 1227)` and `(11, 1231)` in the lower part and at `(19, 1223)` on the raised part | Range 7 m, intensity 3, the flame 1.9 m above the floor; each stand collides |
| Candle | On the upper cellar's table | Range 3.5 m, intensity 1.5 |
| Altar | On the altar, 1.35 m above the raised part | Range 4 m, intensity 2.2 |

At most three of these lights reach any renderer of a room, which
`UndergroundRoomBuilder` checks when it builds a room and the Unity tests
check in the scene.

#### The Mine

The mine below the quarry is a natural room: its ground is one terrain of 4 by
4 tiles of 32 m that covers the place, with walls of rock instead of masonry. It
follows the rules of an underground terrain room in
[Underground Room Authoring](#underground-room-authoring). The tiles,
`MineTerrain_<x>_<z>` with the terrain data `TD_DevelopmentWorld2_Mine_<x>_<z>`
in `Assets/Art/Terrain/DevelopmentWorld2`, have their origins at
`(300 + 32x, -20, 1000 + 32z)`, a height range of 40 m, and a sample every
0.5 m, and take their heights from one height function of the world position,
so neighbors meet without a seam. The function has two parts: the floor height
of the open area, the halls and the 5 m wide passages, and outside the open area
the top of the rock, `MineWallHeight`, 2.5 m, above the floor beside it. The
rock's side rises over 0.5 m, so it blocks like a wall. The outer 3 m of the
place are always top of the rock.

The terrain is the mine's collision only: each tile is a `TerrainCollider`
without a `Terrain` component, so nothing of the terrain is drawn, and its
terrain data holds no layers and the smallest paint a terrain allows. A drawn
terrain's rising side would stand over the floor seen from behind a wall that
runs askew: where the rock's top is clamped flat and where the stair of samples
turns, its triangles face east or north or lie flat instead of facing along the
wall, so back-face culling does not hide them, and no paint hides geometry.
Every cell of the terrain whose four corners lie on the top of the rock is a
hole. The baked collision leaves the holes out, as
[Collision Data And Streaming](SERVICE_FEATURES.md#collision-data-and-streaming)
describes, so nothing collides above the rock's top inside the place, a click
over the rock reaches the floor behind it, and nobody stands there, since the
rock's side rises steeper than a character climbs. A chunk of the mine that
holds nothing but holes holds no collision and is not baked. The cells along the rock's side, with a corner below its top, stay, and
the ends of the chasm's curbs that reach into the rock stand in open cells of
its top.

The builder draws the floor as meshes it generates from the same heights: one
per tile that holds floor, `MineFloor_<x>_<z>` at the tile's origin, with the
mesh `M_DevelopmentWorld2_MineFloor_<x>_<z>` in
`Assets/Art/Terrain/DevelopmentWorld2` and the lit earth brown palette
material `M_DevelopmentWorld_MineFloor`. Each receives shadows, casts none, and
has no collider. A cell is floor when all four of its samples lie in the open
area, none lies in the chasm, and its heights differ by at most the rise of
40 degrees over one sample. Each floor cell is drawn as the two triangles that
the collision splits it into, along the diagonal from its lowest to its highest
sample coordinates, at the heights the terrain data stores, so the drawn floor
is the surface a character stands on. Where the rock's foot line, the line the
model's rock face stands on, cuts the corner of a step off, the triangles of
the floor cells in that corner are cut on the line and a new corner takes the
height of its triangle's plane, so the floor ends on the face's straight foot,
also seen from behind the face. A sample's normal is the mean of the floor
triangles around it, weighted by their area and taken over the whole place, so
two tiles agree along their shared edge, a slope shades evenly, and neither the
rock's side nor the chasm beside the floor tilts the light on its edge; the UVs
are world X and Z in meters.
Nothing else is drawn: the chasm, the rock's side and its top, and the steep
cells of the ledge's edge and the ramp's side show the dark beyond the room, and
so does any gap the model's rock face leaves.
`DevelopmentWorld2Builder.MineCells` sorts the cells into floor, chasm, rock,
steep across X, steep across Z, and steep both ways.
`DevelopmentWorld2Builder.MineFootLines` gives the foot line, which mirrors
`contours` of `mine_plan.py`: the edge of the cells whose four samples lie in
the open area, without its collinear points, with each step of single samples
cut straight over at most 1 m along its sides. Both the floor meshes and the
tests read them.

What stands on the terrain is the
[underground room](ART_PIPELINE.md#underground-rooms) model
`art/Underground/QuarryMine`, which
`tools/art/blender/underground_build/quarry_mine.py` builds from the plan in
`mine_plan.py`, the same plan the builder's constants mirror. The builder
places it whole in the group `QuarryMine` below `Environment`, its root on the
place's south-west corner at the World's ground height, not turned. The model
holds:

- the rock's face along the whole edge of the open area, drawn toward the open
  area only, its foot below the floor and its broken top over the rock's top,
  so no gap shows between the floor and the face; over the chasm its foot reaches 2.2 m
  below the floor, into the dark;
- the ledge's face toward the hall and the ramp's side, each with a strip of
  rock that closes its top against the floor above;
- the hall's four rock pillars with their box colliders;
- the timber bridge over the chasm with its rails, and the four stone curbs on
  the chasm's rims, each with its box collider;
- the timber posts, lintel, and knee braces at the mouth of the entry's and the
  shaft's niche, with the posts' colliders, and a ladder up the shaft's panel;
- twelve timber sets that hold the roof where the passages run level: a post at
  each wall, which collides, a cap across them above a character's head, and
  knee braces;
- five torches on iron stands with their lights.

The builder keeps the terrain, the floor meshes, the black tops of the pillars,
and for each opening in the mine the black panel, the cheeks, the floor decal
with the volume, and the click area; the mouth in the quarry and the shaft's top
on the surface stay the builder's greybox.

The parts, with their center points and floor heights:

| Part | Center or area | Floor | Notes |
| --- | --- | --- | --- |
| Entry | X `304` to `315`, Z `1061.5` to `1066.5` | 4 | The frame of `quarry-mine-mouth`'s end 1 against its west face, the panel's front at X `304.25`, Z `1064` |
| Passage to the hall | `(313, 1064)` east to `(326, 1064)`, south to `(326, 1044.5)`, east to `(336, 1044.5)` | 4 | Lit |
| Hall | X `334` to `362`, Z `1034` to `1056`, 28 by 22 m | 4 | The model's four rock pillars, square at foot and head and worn at the waist, each colliding as a box of 1.6 by 1.6 m, `MineWallHeight` high, with the builder's black top, at `(340, 1039)`, `(348, 1039)`, `(340, 1046)`, and `(348, 1046)`; three Feral Wolves at `(344, 1042.5)`, `(353, 1038)`, and `(344, 1049)` |
| Ledge | X `334` to `362`, Z `1051.25` to `1056` | 6.5 | A shelf `MineWallHeight` above the hall; its edge toward the hall is a 2.5 m drop |
| Ramp | X `356.75` to `362`, Z `1044.25` to `1051.25` | 4 to 6.5 | Rises north along the hall's east wall at 19.7 degrees onto the ledge |
| Climb | `(360, 1038)` east to `(380, 1038)`, north to `(380, 1082)` | 4 to 9 | Dark; climbs 5 m between 26 m and 50 m along its line |
| Side drift | From `(370, 1038)` south to `(370, 1016)`, into the room X `362` to `386`, Z `1006` to `1018` | 4 to 2 | A dead end; five Iron Veins on its flat floor at `(365.5, 1009.5)`, `(371, 1008.5)`, `(377, 1008.5)`, `(382.5, 1009.5)`, and `(382.5, 1015)` |
| Hairpin | `(380, 1082)` to `(396, 1066)` | 9 | Turns 135 degrees back to the south-east |
| Chasm | X `403.25` to `409.25` across the passage from `(396, 1066)` to `(416, 1066)` | -6 | 15 m deep, black to its bottom. The model's stone curbs, 0.5 m wide and 0.5 m high, line both rims from the bridge's rails into the rock; each collides from 0.5 m below the floor over 2 m |
| Bridge | X `402` to `410.5`, Z `1064.5` to `1067.5` | 9.05 | The model's timber deck of planks on two beams from floor to floor, with timber rails 0.1 m thick and 0.5 m high along both sides |
| Passage to the shaft | `(416, 1066)` north to `(416, 1112)` | 9 to 7 | Dark |
| Shaft's room | X `408` to `422`, Z `1110` to `1122` | 7 | The frame of `quarry-mine-shaft`'s end 0 against its north face, the panel's front at `(415, 1121.75)`, with the model's ladder up the panel |

The floor eases between its heights with a slope of at most 20 degrees, and no
step on it is higher than 0.3 m. Each opening in the rock is a framed niche:
a black `Void` panel 2.4 m wide and 2.6 m high on the rock, black collidable
cheeks that make a niche 1.4 m deep in front of it, timber posts and a lintel at
the niche's mouth, and a black decal on its floor, which holds the volume. In
the mine the timber is the model's and the rest the builder's, and the panel
and the cheeks are one-sided boxes drawn toward the niche, like the panels at
the top of a cellar's stair up, so they hide nothing while the camera is behind the opening. The
mine mouth in the quarry is the same frame, all of it the builder's, against the east rock wall, with rock
0.4 m thick around the sides and over the top of its niche, without a collider,
so in daylight it reads as a mouth in an outcrop of the wall, and its panel and
cheeks stand whole inside that rock. The
volumes in the mine reach 0.2 m below the floor, since a terrain stores its
heights in 16 bits and a character on it stands up to a millimeter below the
authored height. The shaft's top on the surface is a hatch: a
black 2 m square, X `164` to `166`, Z `-166` to `-164`, with a timber curb 0.3 m
wide and 0.5 m high on its west, south, and east sides, a low sill on its open
north side, and a ladder's top 1 m high.

The mine is lit only from the entry to the hall, by the model's five torches,
each on an iron stand on the floor 0.35 m from the rock, as the cellar's stands
are, and colliding: at the entry's north wall at `(311, 1066.15)`, at the
passage's west wall at `(323.85, 1050)`, at the hall's south wall at
`(344, 1034.35)` and east wall at `(361.65, 1042.5)`, and at the ledge's north
wall at `(345, 1055.65)`. Their values come from `quarry_mine.py` through the
export record, as the cellar's do: the color `#FF9E4C`, which Unity imports as
(1.00, 0.62, 0.30), range 7 m, intensity 3, and the flame 1.9 m above the floor.
The climb, the side drift, the hairpin, the chasm, and the shaft are dark. The
most lights on one tile are the three of the hall on the tile X `332` to `364`,
Z `1032` to `1064`.

The builder names the look of each end's opening, which the client's menu
offers: the keep's cellar stair and the upper cellar's stair down are
`StairsDown`, both stairs up `StairsUp`, the mine mouth `MineEntrance`, the mine's entry `MineExit`, the
shaft's foot `LadderUp`, and the shaft's top `LadderDown`. Their click areas, as
[Underground Room Authoring](#underground-room-authoring) defines them:

| Opening | Click area |
| --- | --- |
| Keep's cellar stair | X `-17.9` to `-15.6`, Y `-2.5` to `0.6`, Z `20.2` to `23.7` |
| Upper cellar's stair up | X `1.6` to `4.4`, Y `0` to `4.8`, Z `1014` to `1018` |
| Upper cellar's stair down | X `18` to `20`, Y `-3` to `0.6`, Z `1002` to `1006.2` |
| Lower cellar's stair up | X `1.6` to `4.4`, Y `0` to `4.8`, Z `1232` to `1236` |
| Mine mouth | X `114.1` to `116.45`, Y `-0.1` to `2.7`, Z `-91.2` to `-88.8` |
| Mine entry | X `304.25` to `305.9`, Y `3.9` to `6.7`, Z `1062.8` to `1065.2` |
| Shaft foot | X `413.8` to `416.2`, Y `6.9` to `9.7`, Z `1120.1` to `1121.75` |
| Shaft top | X `163.7` to `166.3`, Y `-0.1` to `1.1`, Z `-166.3` to `-163.7` |

The client darkens the cellars and the mine and covers the change of place in
black; see [Moving Between Places](GAME_FEATURES.md#moving-between-places).

### Resource Node Placements

Resource nodes are actors, so `actor-spawns.json` places them; the builders only
keep their ground clear and sign their zones. Each one blocks movement with the
collision box of its definition, aligned to the World axes, which
`WorldCollisionCompiler` and the Unity bake add to the World's collision on the
movement layer only: characters and Mobs walk around a vein or an oak's trunk,
while sight and arrows pass it.

| World | Resource node | Placement |
| --- | --- | --- |
| `development-world-1` | Iron Vein | Nine in the gathering field, 3 by 3, 4 m apart, centered at `(24, 0, 0)` |
| `development-world-2` | Iron Vein | Seven in the quarry: a 2 by 2 group 6 m apart around `(84, 0, -84)` and single veins at `(104, 0, -76)`, `(76, 0, -104)`, and `(106, 0, -106)`; five in the mine's side drift on its floor at Y `2`: `(365.5, 1009.5)`, `(371, 1008.5)`, `(377, 1008.5)`, `(382.5, 1009.5)`, and `(382.5, 1015)` |
| `development-world-2` | Oak Tree | Four in the oak grove: `(38, 0, -80)`, `(48, 0, -88)`, `(32, 0, -92)`, and `(42, 0, -100)`, turned 0, 70, 140, and 215 degrees |

## World Scene Composition

Every World scene has three root objects:

- `Environment`, everything the builder generates: the ground, the boundary
  walls, the zones, signs, and labels. It carries the scene's
  `WorldCollisionAuthoring`, and every collider below it that the bake reads is
  World collision.
- `Gameplay`, with `PlayerSpawn`, placed at the spawn of the World's
  `world.json`, a `WorldSceneContext` object whose component references the
  `LocalPlayer.prefab` and `RemotePlayer.prefab` assets and `PlayerSpawn`, and
  `Places`, whose `WorldPlacesAuthoring` holds the places and transitions of
  `world.json` and the look and the click area of every transition end's
  opening, as
  [Places And Transitions](UNITY_CLIENT_ARCHITECTURE.md#places-and-transitions)
  describes. It has no collider. The builders change nothing in `Gameplay`
  apart from the `PlayerSpawn` transform and `Places`.
- One `Directional Light`, the sun, with soft shadows whose quality the
  pipeline asset of the quality level sets; see
  [the shadow maps](UNITY_CLIENT_ARCHITECTURE.md#packages-and-rendering). The
  scene's Sun Source (Lighting window, `RenderSettings.sun`) is this light,
  since the bodies' shadows follow it, as
  [Body Shadows Within Reach Of A View](UNITY_CLIENT_ARCHITECTURE.md#body-shadows-within-reach-of-a-view)
  describes.

The ground is the child `Ground` of `Environment`: one box of the World's
ground size around the origin, 0.5 m thick with its top at 0, in the World's
ground material, whose grid texture tiles once every 4 m over the box's top
face. Where a stair descends below the ground, `BuildGroundAndBoundaries` takes
a hole, and `Ground` is a group of four boxes around it instead, `GroundWest`
and `GroundEast` over the whole depth and `GroundSouth` and `GroundNorth`
between them, which together cover exactly what the one box covers. Each piece
keeps a `BoxCollider` of its size, which the bake reads, and draws its own copy
of the cube mesh, stored in the scene and not as an asset, whose top-face UVs
are the one box's UVs at the same world position, so every grid line stays on
its world coordinate and runs on unbroken across the seams. Development World 2
leaves the hole over the pilot keep's cellar stair; Development World 1 has
none.

A World scene contains no LocalPlayer instance and no camera. After an accepted
join, `WorldSceneContext` creates one LocalPlayer from the assigned prefab at
`PlayerSpawn`, connects it to the authoritative movement state, and connects its
camera, the only gameplay camera and AudioListener. The views of other players
are roots of the World scene, never children of the LocalPlayer. Opening a World
scene directly without a joined session creates no player and reports no
missing reference. Everything else in a running World scene comes from the
client's bootstrap at runtime; see
[Local Player Lifecycle](UNITY_CLIENT_ARCHITECTURE.md#local-player-lifecycle) and
[World Scenes](UNITY_CLIENT_ARCHITECTURE.md#world-scenes).

## Rebuild And Bake Workflow

The builders in `src/Client/Assets/Editor/DevelopmentWorlds` reproduce each
environment completely. A builder opens its scene, configures
`WorldCollisionAuthoring` on the `Environment` root (the World id, chunk size
`32`, the root itself as collision root, and layer mask `3`), replaces every
child of `Environment`, moves `Gameplay/PlayerSpawn` to the spawn and facing in
the World's `world.json`, writes the places and transitions of `world.json` to
`Gameplay/Places` with the opening kind and click area that the layout names
for every transition end, marks the environment static, the water bodies
without `Batching Static`, and saves the scene. A layout that builds a
transition end names its opening with `NameOpening`; a rebuild that leaves an
end without a kind or a valid click area fails. It
never touches other `Gameplay` content and never changes actor content. A
builder writes a palette material only when its color, texture, or smoothness
changes, and then in the form the shader's Inspector keeps, since URP Lit
derives the legacy `_Color` from `_BaseColor` with slightly different floats
whenever it validates a material; a rebuild with the same palette leaves every
material file as it is.

To rebuild and bake both Worlds:

1. Open `src/Client` in Unity, let asset import finish, and exit Play Mode; the
   builders and the bake do not run in Play Mode.
2. Select `MMORPG > Tools > Development Worlds > Rebuild Development World 1
   Environment` and confirm `Rebuild`, then the same for Development World 2. If
   an open scene has unsaved changes, Unity first asks whether to save them, and
   cancelling stops the rebuild. Expected result: the Console reports
   `[DEVELOPMENT WORLD 1] Rebuilt the environment with ...` and
   `[DEVELOPMENT WORLD 2] Rebuilt the environment with ...`, each with its
   collision boxes, meshes, terrains, and water bodies, and `Actor content was
   not changed.`
3. Select `MMORPG > Tools > World Collision > Bake World Scenes` and wait for
   asset import and script compilation to finish.

Expected result: the Console reports `[WORLD COLLISION] Baked world
'development-world-1' at revision <revision> with ... boxes, ... meshes, ...
heightfields, 0 water bodies with 0 deep water edge triangles in 4 chunks, and
... resource node boxes.`, and the same for `development-world-2` with 4 water
bodies and their deep water edges in 159 chunks; the revision is a SHA-256 of
the World's collision. A rebuild and bake without a layout or actor change bakes
the same revisions, so the collision shows no change in Git. A rebuild still
rewrites three files with serialization noise only: the tunnel arch mesh
`M_DevelopmentWorld2_TunnelArch.asset` and the terrain data of the highlands and
of the waterside, `TD_DevelopmentWorld2_Highlands.asset` and
`TD_DevelopmentWorld2_Waterside.asset`, all in
`Assets/Art/Terrain/DevelopmentWorld2`. Restore those three files from Git.

The same works from the command line in a running Editor, as
[Unity Editor Automation With Unity CLI](LOCAL_DEVELOPMENT.md#unity-editor-automation-with-unity-cli)
describes, without the menus' confirmation. Save or discard the changes of
every open scene first: the builders and the bake otherwise wait on Unity's
save dialog. Write a C# file outside the repository with these lines, which
rebuild Development World 2 and bake both Worlds; a first line with
`Mmorpg.Client.Editor.DevelopmentWorld1Builder.RebuildForAutomation();` also
rebuilds Development World 1:

```csharp
Mmorpg.Client.Editor.DevelopmentWorld2Builder.RebuildForAutomation();
Mmorpg.Client.Editor.WorldCollisionBaker.BakeWorldScenes();
return 0;
```

and run it with `unity command eval_file --file <path> --project-path
src/Client`. The command may report that the Editor's main thread timed out
after five seconds while the Editor keeps working; wait until
`unity command editor_status` reports `ready` again, and read the Console with
`unity command console`. The expected result is the same as above.

`Bake World Scenes` validates the World scene catalog against the Addressables
World scenes and bakes every mapped World in one deterministic pass, then
restores the scenes that were open. When several Worlds share one reusable
scene, the scene is opened once and baked once for each of those Worlds, and its
`WorldCollisionAuthoring` World id must be one of them.
`MMORPG > Tools > World Collision > Bake Open Scene` bakes only the open scene.

Before it reads a scene, the bake rebuilds the scene's water and the beds it
carves from its [World Builder](#world-builder) shapes, so it bakes what the
shapes describe, and it stops with a red error at every error the World
Builder's validation finds. `Bake World Scenes` saves a scene, and the assets,
whose water it had to rebuild; after `Bake Open Scene`, save the scene with
`File > Save` to keep the rebuilt water and terrain.

The bake reads the enabled, non-trigger BoxColliders, non-convex MeshColliders,
and TerrainColliders below the collision root; meshes and terrains bake as
one-sided triangles that collide only from their front. It stops with a red
error for any other collider type, a convex MeshCollider, a MeshCollider without
a mesh, a zero scale, and a rotated or scaled Terrain. It also reads the mesh of
every active water body below the collision root as that body's surface, as
[Water Authoring](#water-authoring) describes, and the shared compiler derives
the deep water edges from the surfaces and the ground below them. It adds one
movement-only box per resource node from the World actors, which it compiles
from their authoring; it stops when they differ from the compiled actors, so
save actor changes in Actor Studio or Spawn Authoring, or run the World Actor
Compiler, first. For each World it writes:

- `content/worlds/<WorldId>/collision.json`, the neutral authoring of the scene.
- `src/Shared/WorldData/Generated/WorldCollision/<WorldId>/manifest.json`.
- One `chunk_*.bytes` file per 32 m chunk in the same generated directory.

The bake writes every file to a temporary `.tmp` sibling first and then swaps
them in with a backup of each previous file. If any write or swap fails, the
previous files are restored, so a failed bake never leaves a manifest whose
checksums do not match its chunks. Unity ignores the `.tmp` files.

To change a layout, edit the builder instead of the scene, then rebuild and
bake. To move the spawn or the bounds, edit `world.json` first. To move an actor,
edit `actor-spawns.json` and run the World Actor Compiler, as
[Compile And Verify](../content/README.md#compile-and-verify) describes. Keep
every actor position, patrol point, and the spawn on clear, flat ground; the
layout tests check it.

Keep both scenes as entries with their scene names as addresses in the
`World Scenes` Addressables group, and out of `File > Build Profiles`.
`MMORPG > Tools > Addressables > Apply Client Layout` restores both; see
[Working Rules For New Content](UNITY_CLIENT_ARCHITECTURE.md#working-rules-for-new-content).

## Layout Tests

`tests/Shared/Mmorpg.Shared.Tests/DevelopmentWorldLayoutTests.cs` checks the
baked collision of both Worlds with the shared route planner and movement
simulation:

- Every actor spawn, patrol point, and the World spawn lies inside the bounds on
  ground, with a free 0.6 m radius column above the step height in the scene's
  own collision.
- The tests read the compiled collision chunks, as the server and the client do.
  Every resource node has its box there, on the movement layer only, and a
  character walking straight at the north oak of the grove stops at its trunk,
  while a planned route walks around it.
- The stress arena fits inside one interest radius, and the stress bot square
  from its spawn is free.
- The stress arena hotspots are reachable from its spawn.
- Every movement course station behaves as its label says.
- The town, bridge, maze, camera tests, arena, and highlands routes work, and the
  inside of the peak stays unreachable.
- A route from the plaza goes through the test house's door up its stairs to the
  upper floor, one goes through the partition's doorway into its far room, one
  comes back down from the upper floor to the plaza, and a click on its roof
  ends on open ground beside it.
- A route goes through the pilot keep's gate into its hall, one up its straight
  stairs to their landing at 3.6 m, one on to the middle of its upper floor, one
  from there through the angled partition's door into the chamber, one through
  the tower door on its upper floor, one up the tower's curved stairs to its top
  room at 7.2 m, one from outside the gate all the way to that top room, one
  across the top room on the side of the keep's roof, where the roof's collider
  ends at the tower, and one through the postern into its west room, to a point
  1.5 m north of the cellar stair's far curb.
- The arrivals of both ends of the keep's cellar entry and of the stair between
  the cellars stand on clear ground, a character placed there is grounded at
  once, and each lies in the place of its end. A route from outside the keep's
  gate through the hall and the partition's doorway, round the south end of the
  curb, goes down into the keep's cellar stair only at its head and ends in its
  volume on the fifth step. Below every point of the ground's hole, sampled
  every 0.1 m, collision lies no lower than the lowest step, and on the sill,
  the curbs, and the lining no lower than the ground; a straight walk at the
  well from the west and from the north stops at a curb without falling. In
  each cellar a route from the arrival up the stair up ends in the stair's
  volume. In the upper cellar a route from the arrival passes the gateway in
  the partition and goes down into the stair down only at its north end,
  ending in its volume; in the lower cellar a route from the arrival goes up
  the stair onto the raised part, and a straight walk at the ledge beside the
  stair stops below it. Both cellars are closed: a route from the floor to 5 m
  beyond each wall ends on the floor inside the walls or on the stair up, and
  from the top of a stair up no route or straight walk reaches a cheek's top,
  the north wall's top beside the stair, or the rock past the stair's end.
- The arrivals of both ends of the mine mouth and of the shaft stand on clear
  ground and are grounded at once. A route from the quarry's floor ends in the
  mine mouth's volume, one from the open ground in the shaft top's, one from the
  mine's arrival in the entry's, and one from the far side of the bridge in the
  shaft foot's. In the mine, routes followed to their end by the movement
  simulation go from the arrival into the hall, up the ramp onto the ledge, up
  the 5 m climb to the hairpin, round the hairpin and over the bridge, and down
  into the side drift's room. Over the chasm the route walks on the bridge's deck
  between its rails, and a straight walk at the chasm beside the bridge stops at
  a curb, or at a rail off the deck's side, without falling. A route onto the top
  of the rock, where no ground lies, ends as `Closest` at the closest point a
  character stands on, on the floor below or, where the rock stood level with
  the ledge, on the ledge, and on ground of the baked collision; a route to 5 m
  beyond each edge of the place ends inside it.
- The rules of an underground terrain room: on the mine's terrain every cell
  reached from an arrival lies at most `MineWallHeight` above or below each
  neighbor, apart from the chasm, and is no hole and has no hole beside it; the
  closed 3 m rim of the place is holes, and no arrival lies in one; the chasm is at least 14 m deep and lined by
  curbs higher than a step wherever the bridge is not, and the bridge's rails are
  as high; every actor of the mine stands on a flat patch of floor at the height
  the builder states; and in every checked-in World every spawn and patrol point
  of an aggressive Mob lies at least 20 m from every arrival of its place.
- The waterside lake stops a walker where it gets too deep and plans a click into
  its middle to the edge, a click across it walks around it instead of wading
  along the deep water, its shore is waded at the wading speed and its bank
  rises from the water, the river is crossed over the bridge without touching
  water and through the ford by wading, never through deep water, the sea is
  deep along the open stretch of both bounds, the waterfall's pool is waded and
  its stream is 0.3 m deep, and the four water bodies are baked with their ids.
- The outpost lies beyond the interest exit radius from the town.

The Unity `AuthoredGameplayAssetTests` check that both scenes keep the World
scene composition, that `PlayerSpawn` matches the manifest and the boundary
walls stand around its surface place, south of the underground area, that the
labels are world-space text without raycasts, that every development
World material is used, that every project material is in the form its shader's
Inspector keeps, so selecting one never changes its file, that the waterside has
its lake, river, sea, and stream without colliders, out of static batching, and
with the shared water material, that the waterfall's column and the sea beyond
the World only show, that the World Builder finds no problem in the scene and a
rebuild of its water and its terrain's beds changes nothing, that every building
that opens validates, collides with enabled boxes or non-convex meshes only below
its storeys, keeps a base beside every cut wall, and has a point just behind each
outer wall's face in its storey's footprint, that Development World 2's test
house, open house, arcade, and pilot keep open with their storeys and walls, the
keep as its imported model without changes but its place and static flags, that
Development World 2 has the tunnel's and the keep's twelve mesh colliders, none
convex, that its ground's four pieces tile the one box's square without overlap,
leave exactly the hole over the keep's cellar stair, and draw on their top faces
the one box's UVs at the same world position, read from the cube primitive's own
top face, that the keep's cellar stair matches its transition (the keep's six
step colliders in the builder's well, the hole over the well with its sill,
curbs, and lining, the volume on the two lowest steps behind curbs higher than
a step, the black collidable dark below the far curb, and nothing flat on the
ground drawn over the hole but the keep's own open floor), that the mine
matches its transitions (its
16 terrain tiles on its place with equal heights along every shared edge, each
a `TerrainCollider` without a `Terrain` or a terrain layer, a hole on exactly
every cell whose four corners lie on the
rock's top and no collision within a step below that top there, the model
placed on the place's corner, its four pillars with the builder's black tops,
the chasm's curbs and the bridge's rails higher than a step, each
frame's floor on its end's volume, and the shaft's top with its curbs), that
the mine's model covers its terrain (each rock face over the cells of the edge
it covers, every foot on the terrain, and the bridge's deck from rim to rim),
that the builder's foot line is one closed line with the open area on its left
and the model's: the lowest point of every crease of the rock face lies within
0.14 m inside it and one lies near each of its corners, that the floor meshes
draw exactly the floor's cells inside that line, each corner and triangle's
middle within 2 mm of the collision's surface, every triangle facing up, no
normal leaning more than the steepest floor, and two tiles agreeing on the
normal of a sample they share, that
the baked mine collision matches its terrain across the tile edges away from
the holes, that every
light of the mine is a realtime point light without shadows or a cookie, that
at most three reach any lit piece of it, its floor meshes among them,
and that the mine's five lights are its model's and none stands beyond the
mine's hall, while the scene keeps one
directional light, that the scene names the look and the click area of every
transition end, and that the checked-in bake
holds exactly the scene's boxes, terrain cells, mesh triangles, and water
surfaces, deep water edges where there is water, and one movement-only box per
placed resource node, in the chunks of the surface and the chunks that the
boxes and solid terrain cells of each underground place reach.
`UndergroundRoomSceneTests` checks every room of every World that has a room
map, without naming one: its group holds exactly the layout's pieces at their
places and turns, each drawing the meshes of the kit's model, and besides them
only the floor's meshes and colliders, the foundations, and the dark of its
stairs; its `RoomCutaway` validates and holds every piece that the kit cuts
with the layout's joins, an outer wall with a normal that points away from the
room's floor; a ray down at the middle of every flat cell meets the floor's
collider at the cell's height, and a floor mesh draws the cell's quad there in
the kit floor's material; the volume of every stair's transition lies on its
two far steps and holds their tops, its opening is named with the stair and its
dark as the click area, and its arrival stands on a free floor cell; at most
three of the room's lights, all realtime point lights of the kit without
shadows or a cookie, reach any renderer of it; along every run of wall the
texture coordinates of two neighbors' faces toward the room agree, modulo 1,
where they meet, apart from the dark stone of the base and the coping; the
builder's stair measures are those of the kit's colliders; and a click from
the orbit camera's default pitch outside every outer wall reaches the floor
behind it while the cutaway cuts the wall, and ends on the wall's back face
without the cutaway.
`CutawayWallBuilderTests` checks the builders' wall helper,
`OneSidedWallsTests` that a click passes a one-sided wall everywhere but on
its drawn face seen from the front, and `WorldBuilderTests` that the World's
edge leaves out the underground area.

## Building Authoring

A building that opens above the character's storey, as
[Buildings And Underground](GAME_DESIGN.md#buildings-and-underground) decides,
is a group below the collision root with a `BuildingCutaway` component; the
client reads it as [Building Cutaway](UNITY_CLIENT_ARCHITECTURE.md#building-cutaway)
describes. These rules apply to every World scene.

- Every value is in the building group's local space, so the group may stand
  anywhere and be turned about the vertical axis.
- The building is made of storeys from the ground up, with the roof last. A
  storey is a child group at the building's origin that holds everything of
  that storey: its floor, its walls, the stairs that start on it, railings,
  floor paint, and its lights. The floor slab of an upper storey belongs to that
  storey, so it hides with it. A storey's floor height is the top of its floor,
  and the roof's is its underside; each lies above the one below it.
- Every storey has a footprint: its ground plan as triangles in the local XZ
  plane, out to the outer faces of its walls, with its stair wells and without
  overhangs such as balconies or eaves. A character is inside the building
  where the footprint of a storey above its own covers it, so give the roof the
  outline it covers and a lower wing's roof to the storey it belongs to: a
  character on that roof, in a courtyard, or in the corner beside a tower is
  outside. The building also opens for a character within 3 m of such a
  footprint, and on the way up a stair the storey above shows early only where
  its footprint covers the character, so a stair well belongs to the footprint
  of the storey it leads to. The footprints may differ from storey to storey,
  such as for a tower that is a storey taller than the rest.
- A wall of a storey that is cut has a base and an upper part. The base, the
  lowest 0.3 m, is a box of the wall's group and stays, so a room keeps its
  outline. The upper part and the lintels over the doorways lie in a group named
  `Upper` below the wall's group, the wall's cut root, which the cut hides. A
  wall is an outer wall or a partition between two rooms. An outer wall carries
  a point on its outer face and the unit normal out of the building, and is cut
  while the camera is beyond that face; a partition carries neither. Either is
  cut while it lies between the character and the camera seen from above, which
  its colliders tell. A curved wall is a row of straight outer walls, one per
  piece, each with its own face and normal. Things that are not cut, such as a
  railing, are parts of the storey.
- Every collider below a storey is an enabled, non-trigger `BoxCollider` or
  non-convex `MeshCollider`. The client switches the colliders of a hidden part
  off and passes a ground click through each box of it, a mesh by the bounds of
  its mesh, switches off the colliders of a storey that shows early too, and the
  bake reads them as World collision like any other. Give
  every part a URP Lit material of the palette, so it fades. A glowing
  material, with an emission, fades in a player build too, through the fade
  shader's variant materials of
  [Building Cutaway](UNITY_CLIENT_ARCHITECTURE.md#building-cutaway). The art
  pipeline makes no material with a normal map, a mask map, or an alpha clip, so
  none is supported; such a material would need its own keyword set among the
  variants.
- A light hangs below the part it belongs to and goes out while that part is
  hidden: a lantern on a wall below the wall's upper part, a candle's light
  below its storey. A storey holds at most four lights, as
  [Buildings](ART_PIPELINE.md#buildings) explains, and a light casts no shadow,
  so it shines through walls and floors; keep its range within its room.
- Names below one parent are unique, because the bake names each box by its
  path in the hierarchy.
- The builders make a building with helpers of `DevelopmentWorldBuilder`.
  `OuterCutawayWall` and `CutawayPartition` make one wall along X or Z from one
  end of its center line to the other, between a bottom and a top height, with
  doorways from and to along the wall and as high as given: the base boxes, the
  `Upper` group with the wall above the base and the lintels, and gaps at the
  doorways in both. `OuterCutawayWall` takes the outward normal and returns an
  outer wall whose face point lies on the middle of the wall's outer side;
  `CutawayPartition` returns a partition. `OpenBuilding` takes the building's
  outline as a box and its storeys, gives every storey the outline's rectangle
  as its footprint, adds the `BuildingCutaway` to the building's group,
  configures it, and stops the rebuild when it does not validate.
- A building from Blender follows the convention of
  [Buildings](ART_PIPELINE.md#buildings), and its import makes its colliders,
  its lights, and its configured `BuildingCutaway`, so the builder places the imported model
  whole: `PrefabUtility.InstantiatePrefab` below the collision root, placed and
  turned, with nothing added or removed. `Finish` makes it static like the rest.
  The pilot keep is placed so by `DevelopmentWorld2Builder`, whose rebuild stops
  when the keep's model is missing or imported without its cutaway.

A building must also be walkable by the shared route planner, which searches a
0.5 m grid and keeps 0.4 m of clearance, the body's 0.35 m radius and a 0.05 m
margin:

- A door or doorway is at least 1.5 m wide and 2.2 m high, centered so a cell
  center has its clearance on both sides, as for the
  [movement course gaps](#movement-course).
- A staircase has treads of at least 0.5 m and rises of at most 0.35 m. The
  planner steps from cell to cell, so a shorter tread lets one step skip a step
  and rise twice the step height, which it refuses. Put the step edges on the
  cell borders, the multiples of 0.5 m in world space, or at least off the cell
  centers, so every cell center stands on one step.
- A staircase is entered from its foot: the floor cell in front of the first
  step keeps its clearance from walls and from the second step, which the
  clearance reaches above the step height. Beside the first step the second
  step is too close, so a staircase cannot be entered from its side.
- A gap that a route must pass, such as the way from a staircase's top past a
  railing's end or a wall, is at least 1.3 m wide: 0.4 m of clearance on each
  side and the 0.5 m between two cell centers, so a cell center has its
  clearance in it wherever the grid falls. In a narrower gap the planner finds
  no cell center with its clearance, although the body, 0.7 m wide, fits
  through. The pilot keep's railing ends 1.5 m before the east wall, where a
  1.0 m gap stopped every route at the landing.
- A body is a capsule 2 m high with a 0.35 m radius, and it steps up while its
  back still stands on the step below, so a floor above a staircase is open
  over every step a character climbs. A slab that reaches over a step whose top
  lies less than 2 m below the slab's underside stops the body on the step
  below, although the planner finds the route. The pilot keep's top room is
  open over its whole curved stairs, from 300 to 83 degrees.
- An NPC on an upper floor keeps the height of its spawn, while a Mob is put on
  the first surface below 20 m above its spawn, which would be the roof. Place
  NPCs, not Mobs, on upper floors.

## Underground Room Authoring

An underground room is an open-topped place in the underground area, as
[Buildings And Underground](GAME_DESIGN.md#buildings-and-underground) decides.
A built room, such as either of the keep's cellars in
[Underground Area](#underground-area), is made of an
[underground kit](ART_PIPELINE.md#underground-kits) from a room map. A natural
room, such as the mine, follows the rules of a terrain room at the end of this
section.

To add a room of a kit:

1. Draw its map in `content/worlds/<world-id>/rooms/<place-id>.json`, as
   [Underground Room Maps](../content/README.md#underground-room-maps)
   describes: its cells, levels, partitions, pieces, and the stairs that are its
   openings.
2. Add its place and its transitions to the World's `world.json`: the place of
   kind `underground`, its bounds exactly the map's size, its rectangle north
   of `undergroundStartZ`, inside the World's bounds, and at least 200 m from
   every other underground place; each end in the room with its volume on its
   stair's two far steps, as below, and its arrival on a free floor cell at the
   cell's height, at least 1 m from every volume. The manifest's validation,
   the map's validation against the manifest, and the builder require these,
   and the worker checks at its start that each arrival stands on walkable
   floor.
3. Call `UndergroundRoomBuilder.Build` from the World's builder with the room's
   group name and place id, as `BuildKeepCellarUpper` in
   `DevelopmentWorld2Builder.Underground.cs` does, then rebuild and bake as
   [Rebuild And Bake Workflow](#rebuild-and-bake-workflow) describes.
   `UndergroundRoomSceneTests` finds the new room by its map and checks it.

The builder reads the map and the kit, `art/UndergroundKits/<kit>` as Unity
imported it, and builds the room in its group below `Environment`, whose
origin is the place's south-west corner at the World's ground height:

- A copy of the kit's piece for every piece of the
  [layout](../content/README.md#the-layout), `<Piece>_<index>`, at its place
  and turn: the walls, posts, partitions, arches, gate leaves, stair cells, the
  stairs, and the pieces of the map, each with the kit's meshes, colliders, and
  light.
- A `RoomCutaway` on the group with the layout's footprint and every piece that
  the kit cuts: an outer wall with the point on its back face and its normal out
  of the room, turned into the room's space, and any other piece with the
  pieces it joins. The kit's `UndergroundKitPiece` leaves the scene. So the
  wall nearest the camera and every piece in the camera's way are cut down to
  their base, as **The rooms** under
  [Building Cutaway](UNITY_CLIENT_ARCHITECTURE.md#building-cutaway) describes.
- The floor: one mesh per chunk of 2 by 2 cells that holds a flat cell or the
  top of a ledge, `<Group>Floor_<x>_<z>`, with its mesh asset
  `M_<Scene>_<Group>Floor_<x>_<z>` in the World's terrain folder,
  `Assets/Art/Terrain/<Scene>`. It draws every flat cell as a quad in the kit
  floor's material and every ledge, the upright face between two cells of
  different levels, in the material of the kit wall's base, its texture
  running on across cells and chunks at the scale of the kit's own pieces; it
  receives shadows and casts none. A mesh asset that no chunk makes any more
  is deleted. Below the flat cells stand box colliders, one per run of cells
  of one level along a row, `<Group>FloorBox_<column>_<z>` with the run's
  first column and its row counted from the south, from the cells' top down to
  0.5 m below the room's lowest floor. Stair cells and a stair down have none:
  their pieces collide.
- Black foundations, `<Group>Foundation_<n>`, `Void` boxes without colliders
  below every wall that stands above the room's lowest floor, in the wall's
  thickness from that floor up to the wall, so nothing shows below a raised
  part.
- For a stair up, three black panels that collide, 2.2 m high above the
  flight's top, drawn on their face toward the stair only with
  `DevelopmentWorldBuilder.OneSidedBox`: one 0.2 m thick behind its highest
  step and one on each cheek along its four highest steps, so nobody and no Mob
  steps off the stair. For a stair down, five black collidable `Void` boxes
  0.2 m thick, around its well below the floor's colliders and under its steps,
  so nobody leaves the steps and nothing shows the room's underside. Each
  stair's dark is the group `<Piece>_<index>Dark` at the stair's place.
- The opening of each stair, named with `NameOpening`: `StairsUp` or
  `StairsDown`, with the bounds of the stair's pieces and its dark, raised by
  `OpeningAreaClearance`, as its click area.

The builder stops the rebuild with every error it finds, each naming the map's
file: the map's own errors and those against the manifest, as
[Validation](../content/README.md#validation) lists, after `is no valid room
map:`; a piece that the kit lacks, `the kit <kit> has no piece <piece> for
column <c>, row <r>.`; a cut piece that joins a piece the kit does not cut, or a
`RoomCutaway` that does not validate; a stair whose transition has no end in
the room, `the volume of <transition> in <place> must be x <x0> to <x1> and z
<z0> to <z1>, and its y must hold <y0> and <y1>.` when the volume does not lie
on the stair's two far steps, and `the arrival (<x>, <y>, <z>) of <transition>
in <place> must stand on a free cell of floor at its height.`; and `breaks the
light rule:` with every renderer that more than three lights reach and those
lights. A kit without a model, without its `Floor` or `Wall` piece, or a
missing terrain folder stops it too.

The rules of every underground room:

- The floor's top is at 0 above the World's ground height, a raised cell's 0.5 m
  higher per level. In a room of a kit the outer walls stand in the rock cells
  around the room, inside the place's rectangle, so nothing collides outside
  its place. The room has no ceiling.
- A stair that leads up to a transition rises out of the room through its
  wall, with the rises and treads of a building's staircase, up to the walls'
  height, and holds the transition's volume on its two highest treads, across
  the flight's width, higher than the foot can reach from the floor. The
  masonry kit's `StairUp` has eight steps of 0.3125 m rise and 0.5 m tread
  between two cheeks 0.4 m thick, so its volume holds the tops at 2.1875 m and
  2.5 m; it ends on the place's edge, where its end panel stands.
- A stair that leads down to a transition is a well in the floor, entered from
  one end, with the rises of a building's staircase descending from the floor.
  Its volume covers the two lowest steps across the well's width and holds both
  their tops, since a body on the step above the lowest still rests on that
  edge. The masonry kit's `StairDown` is a well 1.4 m wide and 3.7 m long
  inside a curb higher than a step on every side but the entry, with eight
  steps of 0.3125 m rise and 0.4625 m tread, the lowest's top 2.5 m below the
  floor. The route planner walks down it like any staircase.
- A stair down from the surface inside a building from Blender, such as the
  pilot keep's cellar stair, follows the same rules, but the model builds the
  steps, the curbs, and the lining with their colliders, as
  [Buildings](ART_PIPELINE.md#buildings) describes. The builder passes the hole
  over them to `BuildGroundAndBoundaries`, so the World's ground leaves it open,
  and adds the dark the stair ends in, a `Void` box that collides below the far
  curb. Its click area is the well with its curbs and the dark, from the well's
  bottom to above the curbs. A decal that covers the hole, such as the town's
  square, is laid with `DecalAroundHole`, as four pieces around it, since a
  whole decal would draw over the stair.
- A hatch on the surface is a `Void` decal that does not collide, with its
  volume inset 0.3 m from its edges, and a curb higher than a step on every side
  but the one that faces its arrival, so a character steps onto it from that
  side only.
- Every opening names its look and its click area with
  `DevelopmentWorldBuilder.NameOpening`, where its pieces are built: an
  axis-aligned box in world space around everything the player sees as the
  opening, which the client's menu answers in, as
  [Places And Transitions](UNITY_CLIENT_ARCHITECTURE.md#places-and-transitions)
  describes. Derive it from the constants and rectangles of the pieces, or from
  the bounds of their renderers, and reach `OpeningAreaClearance`, 0.1 m, above
  their top. A hatch's area is its square with the curb around it, from 0.1 m
  below the floor; a stair up's is the whole stair with its cheeks and the black
  panels it ends in, from the front of its first step to the place's edge and
  from the floor, because a pointer on the stair's upper part ends on a panel as
  often as on a step; a stair down's is the well with its curbs and its black
  sides, from its black bottom; a framed niche's, such as a mine mouth, is its
  panel, cheeks, posts, lintel, floor, and ladder, from 0.1 m below the floor,
  derived from the builder's constants also where the model brings the timber;
  and a shaft's top, like a hatch, is its square with the curb, the sill, and
  the ladder's top. The area holds the middle of its end's volume seen from
  above, and no two areas overlap.
- Keep the ways free: nothing but the room's walls and the stair stands within
  1.5 m of an arrival, and a lane at least 1.5 m wide stays free between a
  stair's foot, every gateway, and a stair down's entry. A gateway is at least
  1.5 m wide, as a building's door, and a raised part is reached by stair cells
  whose edge beside them is higher than a step. Furniture that collides is higher than
  a step, so nobody climbs onto it.
- Light a room with the lights of its kit or its model: realtime point lights
  without shadows or a cookie, which the import makes from the export record,
  in holders that stand free, such as a torch on an iron stand, since what
  hangs on an outer wall is cut with the wall or hangs in the air wherever the
  wall is not drawn. A light without shadows
  shines through walls and floors, and URP draws at most four additional
  lights per object, so at most three of a room's lights may reach any lit
  piece of it: a light reaches a piece when the sphere of its range meets the
  piece's bounds. The fourth light on a piece is the player's own, which
  [the client](UNITY_CLIENT_ARCHITECTURE.md#places-and-transitions) adds
  underground. Place the lights, and split pieces where needed, so the rule
  holds; `UndergroundRoomBuilder` checks it for a room of a kit, and the Unity
  tests check it in the scene for every room.
  The unlit void takes no light and does not count, while a model's glowing
  flame is lit and counts. The scene keeps exactly one directional light, the
  sun.
- Name every object the builder adds to a room with the room's group name or
  prefix, such as `KeepCellarUpperFloor_0_0` or `MinePillar01Top`, or below a
  group of the piece it belongs to, such as `StairUp_<index>Dark/EndPanel`, never
  `Ground` or a boundary wall's name, which the tests read as the surface's.

A natural room, such as the [mine](#the-mine), is an underground terrain room:
its ground is a terrain whose steep sides are the walls. The rules above hold
for it where they apply, and these besides, each checked by a layout or Unity
test:

- Cover the place with terrain tiles of at most 32 m, unrotated and unscaled,
  with their heights from one height function of the world position, so the
  tiles meet without a seam in the collision.
- The height function is the floor height of an open area of halls and
  passages, and outside it the top of the rock, `MineWallHeight` above the
  floor beside it, whose side rises steeper than a character climbs. Keep the
  outer 3 m of the place top of the rock, so the room is closed all around.
- The terrain is the collision only: a `TerrainCollider` without a `Terrain`
  component, whose terrain data holds no layers, since a drawn terrain's rising
  side shows over the floor where its triangles do not face along the rock, and
  paint cannot hide geometry. Draw the floor as meshes the builder generates
  from the same heights, one per tile, so no renderer is larger than a tile and
  the light rule can hold: only the floor's cells, a cell whose four samples lie
  in the open area, none in a chasm, and which is not steeper than 40 degrees,
  each as the collision's two triangles, cut on the foot line that the model's
  rock face stands on, so the floor ends where the face does. Draw nothing else
  of the ground, so the rest reads as the dark beyond the room.
- Draw what the floor meshes do not as an
  [underground room](ART_PIPELINE.md#underground-rooms) model over the
  terrain, which the builder places whole with
  `PlaceRoomModel` in the room's group, its root on the place's south-west
  corner at the World's ground height and not turned, and stops the rebuild
  when the model is missing: the rock's face along every steep side,
  drawn toward the open area only, pillars, bridges, curbs, timber, and the
  lights. The model's plan mirrors the builder's constants, the builder
  mirrors the plan's foot line, and the Unity tests check that every face
  covers the terrain: no point of a face over a cell of the edge it covers lies
  more than 0.03 m below the terrain, the rock face's foot stands on the
  builder's foot line, and every foot of a post, pillar, or stand stands within
  0.02 m of the terrain.
- A steep edge inside the room is at most `MineWallHeight` high, so the camera
  sees over it; only a chasm goes deeper.
- A chasm is lined by curbs higher than a step on both rims wherever its bridge
  is not, and its bridge has rails as high on both sides.
- The floor along a passage is at most 20 degrees steep, a ramp at most 25
  degrees, and no step on it is higher than 0.3 m.
- Every actor stands on a flat patch of floor whose height the builder states
  in a named constant, and `actor-spawns.json` uses that height.
- Every spawn and patrol point of an aggressive Mob lies at least 20 m from
  every arrival of its place, so nobody arrives into a fight.
- A transition end's volume on a terrain floor reaches 0.2 m below the floor,
  since a terrain stores its heights in 16 bits and a character on it stands up
  to a millimeter below the authored height.
- The light rule holds per renderer: at most three of the model's lights reach
  any floor mesh or lit piece of the model or the builder.

## Terrain And Mesh Collision Authoring

These rules apply to every World scene, including a future production map.

- Sculpt terrain with a Unity Terrain below the collision root. Keep the Terrain
  unrotated and unscaled. The bake reads every heightmap sample and every terrain
  hole.
- Hills and mountains need no extra collision. Ground steeper than 45 degrees
  blocks like a wall, so paint it so players can tell it apart from walkable
  ground.
- Model caves, overhangs, and tunnel interiors as MeshColliders with Convex
  cleared. Each triangle collides only from its front, the side whose rendered
  face is visible. Point every face toward where players walk. A mirrored
  transform is allowed; the bake keeps the rendered faces in front.
- Where a tunnel enters terrain, cut terrain holes for its opening. Then seal
  every gap between the hole edges and the tunnel with boxes or front-facing mesh
  walls. The space below terrain is otherwise open, because terrain only collides
  from above.
- Leave the world ground box or terrain below tunnel floors, or give the tunnel
  mesh its own floor that faces up.

## World Builder

The World Builder makes parts of a World from shapes, a few values each, that
the Editor turns into what the World shows and bakes. Its shapes are the water,
lakes, rivers, seas, and waterfalls, and the terrains that the water shapes. A
shape is a component in the scene that does nothing in the game; only what it
made takes part, such as a water body's surface mesh or the bed carved into a
terrain. It works in every World scene, and the Development World 2 builder
makes the waterside's water and its beds with it.

Open it with `MMORPG > Tools > World Builder`. The window works on the active
scene:

- `Add` puts a new lake, river, or sea at the middle of the Scene view, at that
  height, below the `Water` group of the scene's collision root, which it
  creates when needed. The new water gets a name and a body id of its own, such
  as `lake-2`, the water material, and the static flags of water, without
  `Batching Static` and `Occluder Static`. `Waterfall from the selected river`
  lets the selected river fall from its last point into the highest lake, sea,
  or other river below it. `Let water shape the selected terrain` adds a
  `WorldBuilderTerrain` to the selected terrain; set its bed layer, such as sand.
- `Shapes` lists the scene's shapes; choose one to select and frame it.
- `Problems` lists what the validation finds; choose one to select its object.
- `Rebuild` rebuilds the scene's water and the beds it carves, `Validate` checks
  it again, and `Bake Collision` bakes the open scene, as `World Collision > Bake
  Open Scene` does.

Shape the selected shape with its handles in the Scene view and its values in
the Inspector:

| Shape | In the Scene view | Values |
| --- | --- | --- |
| `LakeShape` | Drag a point of the shore, Shift+click the shore to add a point there, and Ctrl+click a point to remove it | The shore, a closed outline in the object's X and Z, the size of the surface's cells, and how steeply its floor falls, to how deep, and over how wide a bank it meets the ground; the lake lies at the object's height |
| `SeaShape` | The same for its outline | The outline inside the World, the cell size, how much it waves, over how much water the waves calm down, the horizon sides, how far it runs on beyond the World, the seabed's material and depth, and like a lake its floor and its beach |
| `RiverShape` | Click a point to move it with a position handle and drag the cubes on its banks to set its width there, Shift+click the river's line to add a point there or a + past an end to lengthen it, and Ctrl+click a point to remove it | The points from its start to its end, each with the height of the surface, the width, depth, speed, and foam there; a curve or straight lines through them; the spacing of the surface's rows; how much slower the water flows at the banks; and over how wide a bank its channel meets the ground |
| `WaterfallShape` | Follows its river's last point | The river it falls from, the water body it falls into, which `Fall Into The Water Below` chooses, the speed at which the water leaves the lip, how the fall fades in, spreads, foams, and makes the water below churn, and the pool it digs where it lands |
| `WorldBuilderTerrain` | Sculpt and paint the terrain as usual | The bed layer that paints the beds and banks; `Give The Ground Back` restores what the water changed and removes the component |

Every lake, river, and sea also has a bank reach: how far its surface reaches
past the shore, under the bank that hides it, and `Carves Bed`, cleared for
water that runs on rock, such as the stream above the waterfall. Move, turn, or
lift a shape's object with the usual tools, but keep it level and unscaled.

A terrain with a `WorldBuilderTerrain` takes the beds of the water above it. The
World Builder lowers it to the floor of every lake and sea, which falls from the
shore by the shape's slope down to its deepest and, on a sea's horizon sides,
keeps falling out to the World's edge; to every river's channel, as deep as the
river in its middle below its surface, also where that surface lies at the level
of the lake or sea it starts or ends in, and rising smoothly to the edge of its
water; and to every waterfall's pool. A bank rises from the shore, or from the edge of a river's
water, to the ground around over the shape's bank width. The World Builder never
raises the ground, so water above it leaves it as it is. Each cell of the
terrain's layer map takes the bed layer by the share of the cell that lies on a
bed or a bank, so the bed blends into the ground around it.

The World Builder remembers the ground and the layers it changed in a hidden
part of the terrain data asset, which builds leave out, so this record is saved,
moved, and copied together with the terrain and never out of step with it. It
remembers the layer weights by terrain layer, so adding, removing, or moving a
terrain layer keeps them. Moving or removing water therefore gives the ground
back. Sculpt and paint away from the water as usual; where water lies, a change
by hand becomes the ground that the water carves and paints again, so a sample
sculpted below the bed stays there. The water shapes a terrain only while it carries the component:
removing it, `Give The Ground Back`, or an undo of adding it gives the whole
terrain its ground back, an undo of the removal lets the water shape it again,
and a disabled component leaves the terrain as it is. Terrain data that another
terrain uses too, such as after a terrain object is duplicated, which keeps its
terrain data, is never shaped or given back, since each terrain would carve it
at its own place; give each terrain terrain data of its own. Terrains side by
side all reach a bed that ends at the edge they share, so they meet level there.

The water meshes and the terrains are assets, which a scene's `Don't Save` does
not take back along with the scene's own changes. So the World Builder notes
each scene whose water or beds a rebuild changed until the scene is saved, in
the Editor's preferences, which a compile, Play Mode, and a restart keep. A
moment after a noted scene closes without being saved, the World Builder
rebuilds its water and beds from the saved scene, opening the scene beside the
open ones for that and closing it again, and when the Editor quit or stopped
with such a scene, it does so the next time the Editor starts. After `Save As`,
what the World Builder made belongs to the scene under its new name, so the old
file is not rebuilt. Changes made with Unity's terrain tools are part of the
terrain data, as in every terrain, so `Don't Save` keeps them: undo them with
Ctrl+Z before leaving the scene, or restore the terrain data's file.

The water and the ground follow every change a moment later, also while a shape
is dragged, when a shape is moved, added, or removed, when the ground's
colliders change, and after an undo. The World Builder rebuilds all of a scene's
water at once, because water shapes the water it meets:

- A river whose first or last point lies within 0.5 m of the level of a lake or
  sea whose surface covers it starts or ends in that water: its surface lies at
  that level there and stands still, so they meet without a seam, and a sea's
  waves and foam lines calm down over the river's water. Rivers do not join
  other rivers yet: let a river start or end in a lake or a sea, or fall into
  another river as a waterfall, and keep it apart from other rivers otherwise,
  since two flowing surfaces that overlap meet with a seam, which the
  validation reports.
- A waterfall makes its river's last point a lip exactly as wide as the river,
  falls along the path water takes at its speed down to the surface where the
  water reaches it, also on a river that falls, and makes the water it lands in
  churn and spread. White water, mist, and droplets are particle systems below
  it.
- On its horizon sides, a sea runs on beyond the World's ground, where the
  colliders below the collision root end, as a still surface over a seabed that
  only shows, and its waves calm down toward that edge. Its surface ends exactly
  at that edge, cutting the cells the edge crosses, however the sea is moved or
  turned. Draw its outline out to that edge there. A collider that lies wholly
  in the underground area, from the `undergroundStartZ` of the World's
  `world.json` north, which the World Builder finds through the World id of the
  scene's `WorldCollisionAuthoring`, is not ground, so an underground room never
  moves that edge; a scene without that component or manifest counts every
  collider.
- A shape that is not complete, such as a waterfall without a landing or a
  river with one point, shows nothing until it is. A disabled shape builds
  nothing, and what it made stays as it was: a disabled water shape keeps its
  water, and the bed below it as its values give it.

A rebuild writes a mesh only when it changes, and a terrain's heights and layers
only where they change, so a rebuild without a change marks nothing dirty and
opening a scene changes nothing. A shape keeps the mesh
asset its MeshFilter holds while nothing else uses it: no other shape, no other
object of its scene, such as a disabled lake, and no other scene. A new shape in
a saved scene, or one whose mesh something else uses too, such as a duplicated
lake, the copy of a disabled lake, a shape copied from another scene, or a scene
saved under a new name, gets a mesh asset of its own below
`Assets/Art/Worlds/<scene>`, so an edit never changes other water; a scene that
was never saved keeps its meshes in memory until it is saved and its water
rebuilt. A removed shape leaves its mesh
behind: the validation warns about every mesh below `Assets/Art/Worlds/<scene>`
that no scene uses any more, neither a saved one nor one that is open, and
`Remove Unused Meshes` moves them to the trash.

The validation finds errors, which stop the collision bake, and warnings:

- Errors: a body id that is invalid or used twice; a water body with a collider,
  marked `Batching Static`, without the water shader, or with a mesh that is
  empty or lacks the shader's data; two water bodies that overlap within 0.25 m
  in height but do not agree there; a lake or sea with fewer than three points
  and a river with fewer than two; a waterfall without a river or a landing
  that makes water, such as a disabled shape, a second one from the same river,
  one into its own river, or one whose landing lies less than 0.1 m below its
  lip; and a World Builder terrain whose terrain data another terrain uses too.
- Warnings: a disabled shape, a shape that is tilted or scaled, a water body
  marked `Occluder Static`, water outside the collision root, which the bake
  leaves out, and unused meshes.

A shape, its handles, and what builds from it make one kind of shape;
[Extension Rules](UNITY_CLIENT_ARCHITECTURE.md#extension-rules) says how a new
kind joins the World Builder.

## Water Authoring

Make lakes, rivers, seas, and waterfalls with the [World Builder](#world-builder):
the water it makes follows these rules in every World scene, and its validation
checks them before every bake.

- A water body is a GameObject below the collision root with a MeshFilter, a
  MeshRenderer, and a `WaterBody` component that names its body id and its kind,
  `Lake`, `River`, or `Sea`. Give it no collider. The body id is unique in its
  World and uses lowercase letters, digits, dots, dashes, and underscores, so
  content such as fishing can refer to it.
- Keep a water body static but out of static batching: clear `Batching Static`.
  Static batching merges surfaces into one mesh that the client cannot read, and
  the client reads each surface to put wakes on its waves. The bake stops with
  an error for a water body that is Batching Static. Clear `Occluder Static` on
  water, falling water, and the sea beyond the World too: they are seen through,
  so once occlusion culling is baked they would hide the ground below them.
- The mesh is the water surface. Every triangle faces up, tilted at most about
  26 degrees, so a river can fall toward the sea. Let the surface reach under
  the banks: the terrain hides it there, and water under terrain or inside a box
  counts as dry land. Water inside a cave below terrain is therefore not
  supported yet.
- Shape the beds and banks with the terrain: let the water carve them into a
  World Builder terrain, or sculpt them by hand on other ground. The shared
  compiler samples the water every 0.25 m, measures the depth from the surface down to the first
  ground below it, and places one-sided walls, the deep water edges, along the
  line where the water gets deeper than 1.2 m. They face the shallow side, reach
  from 0.5 m below that line to 0.3 m above the surface, and only block
  movement. A character that fell into deep water walks out through their backs.
- Keep the walking surface of a bridge or pier over deep water at least 0.3 m
  above the water, so it passes over the edges.
- Where water bodies overlap, the highest surface counts. Water beyond the ground
  of the World gets no edges, so a sea can reach to the horizon as a mesh
  without a `WaterBody`, which only shows. The ground is the box around the
  solid shapes, and shapes that lie more than 150 m apart, such as the surface
  and each underground place, are grounds of their own with a box each. So a
  new place far away never changes the edges of the surface, and water over a
  gap without a bed that is wider than 150 m gets no edges at the gap.
- Give the renderer `M_Water`, or one variant of it for all of a zone's water,
  and give the mesh the data the water shader reads: the flow in the second
  texture coordinate, and in the vertex color red where the water foams, green
  where waves lift it, and blue where foam lines roll toward the shore; see
  [Water](ART_PIPELINE.md#water).
- Where two water bodies meet, overlap their surfaces a little and make their
  vertices agree there: the same level, still water, and no waves or foam
  lines. They then meet without a seam.
- A waterfall is a column mesh with the waterfall material and no `WaterBody`,
  from the lip of the water above down to the surface below, where the water
  below foams; its pool, carved into a World Builder terrain or sculpted, lets
  characters wade under the fall.
  The column starts on the water above, with its top in that surface, and fades
  in over the last half meter or so before the lip. It is as wide as the channel
  the water leaves, never wider, and the water above's surface past the lip lies
  within the column's flat top, where the column has faded in fully. The water
  above then turns into the fall without a line; see
  [Water](ART_PIPELINE.md#water). Make the channel as wide as the river at its
  last point.

## Post-Authoring Verification

From the repository root, verify the checked-in collision against its sources
and run the layout tests:

```powershell
dotnet run --project tools/WorldCollisionCompiler -- --verify
dotnet test tests/Shared/Mmorpg.Shared.Tests --configuration Release --filter "FullyQualifiedName~DevelopmentWorldLayoutTests"
```

Expected result: the compiler reports `Collision data verified for world
development-world-1 at revision <revision> with 4 chunks.` and the same for
`development-world-2` with 159 chunks, at the revisions the bake reported, and
every layout test passes. The compiler exits with code 1 when a World's
collision source and its generated data differ. Then run the Unity tests as
[Run The Unity Tests](LOCAL_DEVELOPMENT.md#run-the-unity-tests) describes.
