# Development Worlds

The repository has two development Worlds: a test World with a zone for every
developed feature, and a stress arena that keeps every player and actor in one
interest radius. This document describes what each one is for, their layouts,
how their scenes are composed, rebuilt and baked, how to use the
[World Builder](#world-builder) by hand or by script, and the rules for
authoring buildings that open, World collision and water.

A World is reusable content. A shard references one World at a time and may
change that reference only while the shard is fully offline and drained; see
[Rebind An Offline Shard](LOCAL_DEVELOPMENT.md#rebind-an-offline-shard-to-another-world).

- Find a location in the [test World](#development-world-2-test-world) or
  the [stress arena](#development-world-1-stress-arena).
- Edit [terrain and props](#world-builder), [buildings](#building-authoring),
  [underground rooms](#underground-room-authoring) or [water](#water-authoring).
- [Rebuild and bake](#rebuild-and-bake-workflow), then
  [verify the result](#post-authoring-verification).

## Checked-In World Registry

| World ID | Unity scene | Purpose | Local shard | Playable bounds | Authoritative spawn |
| --- | --- | --- | --- | --- | --- |
| `development-world-1` | `DevelopmentWorld1` | Stress arena: many bots and clients on a small area | `local-shard-2`, `Local Stress Arena` | X/Z `-31` to `31` | `(0, 0, 0)`, yaw `0` |
| `development-world-2` | `DevelopmentWorld2` | Test World: one zone for every developed feature | `local-shard-1`, `Local Shard 1` | X `-190` to `428`, Z `-190` to `1752`: the surface X/Z `-190` to `190` and the [underground area](#underground-area) from Z `1000` | `(0, 0, -12)`, yaw `0` |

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

Checked-in Editor builders own the base layouts. Use the
[World Builder](#world-builder) for hand-built additions. Each World's content
lives in `content/worlds/<WorldId>`.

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
| Green with a grid | Ground. Thin lines every meter, a strong line every 4 meters. The [meadow](#meadow) has painted ground over the grid |
| Light brown | Paths, roads, and zone floors, except the painted road to the meadow |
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
| Black, unlit | The void: a shaft's opening, the dark that the keep's cellar stair ends in, the sides and bottom of a stair down's well, the panel and niche of the mine mouth's frame, the panels at the top of a stair up, drawn toward the room only, the foundations below the walls of a masonry room's raised part, and the bottom of a chasm, which cast and receive no shadows. Nothing is drawn beyond a masonry room's walls, so the dark shows there; a cave has its [lid of dark rock](#what-the-room-builder-builds) there, which fades to that black |

The keep's cellars are built of the masonry kit and the mine of the cave kit,
both from Blender with their own painted stone, rock, wood, and iron; see
[Underground Area](#underground-area).

Signs on two posts name every zone and test station, and floor labels give the
measured values, such as `0.34 m` or `42 deg`. Labels are world-space TextMesh
Pro text in the UI font, sharp at any distance: they hide behind walls like any
other surface and never take pointer input. Sign posts, buildings, rocks, and tree trunks collide;
roads, floor paint, sign boards, labels, and tree crowns do not.

The orbit camera passes these small single things instead of stopping in front
of them, as [Orbit Camera](GAME_FEATURES.md#orbit-camera) describes:

- every tree and every sign, in both Worlds;
- in Development World 2, the town's four crates, the quarry's two boulders,
  the combat range's four full cover blocks and two low cover blocks, and the
  arcade's four pillars, not its roof;
- in Development World 1, the four pillars and the four cover blocks.

Everything else that collides stops the camera, such as the ground, the
terrain, every wall, building, rock, ramp, stair, platform, and bridge. A
builder marks a new such thing with
`DevelopmentWorldBuilder.CameraPasses(thing)` on the thing's own root, which
adds a `CameraPassable`; `Sign` does it for every sign. Only a thing whose
every collider is an upright box with horizontal sides of at most 6 m may be
marked, which `CameraPassableSceneTests` checks.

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
| Wolf pen | X `-31` to `-17`, Z `-7` to `7`, 2 m walls with a 5 m opening to the east | Four Frostwolves patrol inside and attack players near the opening |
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
| World's edge,    | camera tests     |                  |
| the cave mouth   |                  |                  |
+------------------+------------------+------------------+
| Interest road    | Town             | Combat range     |
| to the outpost   | spawn, Mira,     | PvP arena,       |
| 172 m away       | guards, houses   | range lane       |
+------------------+------------------+------------------+
| Wolf woods       | Meadow           | Quarry           |
| wolves and the   | Wary Frostwolves | seven Iron Veins |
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
| Root cellar hatch | X `-23` to `-21`, Z `-15.5` to `-13.5`, 1 m north of the open house, open toward the north | The way down to the [root cellar](#the-root-cellar), the library's `Hatch`; the builder builds it in the group `TownRootCellarHatchEntrance` below `Environment`, not below `Town` |
| Root cellar pit | X `11` to `13`, Z `-29` to `-27`, in the town's south-east part, open toward the north | The way in only to the [root cellar](#the-root-cellar), the library's `Pit`, in the group `TownRootCellarPitEntrance` below `Environment` |
| Root cellar back way | Against the outer face of the town's west wall, X `-39.8` to `-37`, Z `-23.6` to `-20.4`, facing west | The way out only of the [root cellar](#the-root-cellar), the library's `Mouth` in its closed look, in the group `TownRootCellarBackWayEntrance` below `Environment`; outside the town |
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

Development World 2 has wolves, a passive Rabbit in the [meadow](#meadow),
a [quarry](#quarry) Scorpion and a [waterside](#waterside) Reef Crab.
Players can fight in the arena when the Shard allows player versus player.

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
| Frostwolves | Five in the spawn area X/Z `-120` to `-90` | They patrol `(-116, -116)`, `(-94, -110)`, `(-100, -92)`, and `(-118, -96)` |
| Trees | 16 trees around the wolf area | Trunks collide; crowns only block the view |
| Alpha lair | A ring of seven rocks around `(-160, 0, -160)`, open to the northeast | The Frostwolf Alpha boss stands in the middle |

### Quarry

One Scorpion waits on open ground at the northwest approach to the quarry,
at `(73, 0, -71)`, facing town. It has no patrol path.

Seven Iron Veins: a 2 by 2 group 6 m apart around `(84, 0, -84)` and single veins
at `(104, 0, -76)`, `(76, 0, -104)`, and `(106, 0, -106)`, inside rock walls on
the south and east sides. The mouth of the [mine](#the-mine) stands against the
inner face of the east rock wall at Z `-90`: a timber frame in front of a black
niche, the end of the transition `quarry-mine-mouth`, the library's `Mouth`
that the builder builds below `Environment`, not below `Quarry`.

The mine's second way out, the top of its shaft, lies on open ground in the
World's south-east corner at `(165, 0, -165)`, 91 m from the mouth's arrival,
on flat ground away from every Mob, road, and building.

### Meadow

From the south gate, worn paving gives way to gravel, exposed soil and grass.
The `SouthRoad` decal under `Environment/Roads` covers X -24 to 24 and Z -33
to -116. It overlaps the square by 3 m and fades back to the test grid on the
sides and beyond the wolves.
The [vegetation brush](#painting-vegetation) plantings beside the south road
include both still and wind-enabled grass and flowers.
The [painting](ART_PIPELINE.md#painted-ground) stays on a rebuild. The ground
below still handles movement and clicks. See the
[walk from the gate](MANUAL_TESTING.md#south-road).

The meadow south of the town is open ground with six greybox trees, for crowds of
bots and players. A Rabbit waits at `(8, 0, -64)` on its northern edge. See
[the manual check](MANUAL_TESTING.md#rabbit). Three Wary Frostwolves, defensive
Mobs that only fight back, stand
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
| Reef Crab | `(-168, 3.5, 132)` on the beach | A defensive Mob that fights back when attacked |
| Sea beyond the World | west and north of the bounds, out to 400 m | Shows only, over a sand floor that does not collide |
| Cave mouth | anchored at `(-63.5, 130)` at the foot of the plateau's east ramp, facing east | The library's `Mouth` of `waterside-cave-mouth`, in the group `WatersideCaveMouthEntrance` below `Environment`, the way into the [waterside cave](#the-waterside-cave) and out of it; 32 m east of the waterfall outcrop, clear of the water, the signs, and the movement course |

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
stands at the arrival of the other end. Each room's map is the only source of
its place and of the transitions of its openings: the World's rebuild writes
them into `world.json` with Sync Rooms To Manifest and builds every room from
its map with `UndergroundRoomBuilder`, and every entrance on the surface from
the entrance library, as
[Underground Room Authoring](#underground-room-authoring) describes. The generated
[room list](../content/worlds/development-world-2/rooms/room-list.md) shows
bounds, entrances and directions for each room. The lower cellar is the
first level reached from another level: the surface leads to the upper cellar,
and the upper cellar to the lower. The mine is the first place with two ways to
the surface. The root cellar is the first room added without builder code, its
hatch in the town included, and the first place with ways that lead one way
only: a way out to a boarded mouth and a pit that leads in. The waterside cave
is the first room with water, drawn in its map like its floor.

| Place | Kind | Area | Contents |
| --- | --- | --- | --- |
| `surface` | surface | X/Z `-190` to `190` | Everything above; the boundary walls stand around it |
| `keep-cellar-upper` | underground | X `0` to `22`, Z `1000` to `1018` | The pilot keep's upper cellar: a storeroom, a partition across the room with an arched gateway, and a stair down |
| `keep-cellar-lower` | underground | X `0` to `24`, Z `1220` to `1236` | The lower cellar, a crypt with a raised part, 202 m north of the upper cellar |
| `quarry-mine` | underground | X `300` to `428`, Z `1000` to `1128` | The [mine](#the-mine) below the quarry, built of the cave kit: passages, a hall with pillars and a ledge, a chasm with a bridge, a side drift with Iron Veins, and a shaft up |
| `town-root-cellar` | underground | X `0` to `20`, Z `1440` to `1454` | The [root cellar](#the-root-cellar) below the town, built of the cave kit: a landing below a shaft up, a ramp down, a store with a timber frame that leads out, and an alcove that a pit drops into |
| `waterside-cave` | underground | X `384` to `428`, Z `1416` to `1454` | The [waterside cave](#the-waterside-cave), built of the cave kit and entered from the waterside: a river with a ford and a bridge, a lake with an island and a beach, a spring pool, and a terrace with a pond and a brook that falls into the pool |
| `meadow-rift` | underground | X `0` to `88`, Z `1680` to `1752` | [Meadow Rift](#meadow-rift) with an upper gallery, a waterfall, a raised river crossing, a ford and a lower lake |

Ten transitions join them, two of them one way only, each with an
arrival-only end that has no volume:

| Transition | End | Place | Volume | Arrival |
| --- | --- | --- | --- | --- |
| `keep-cellar-entry` | Keep's cellar stair | `surface` | X `-17.6` to `-15.6`, Y `-2.2` to `-1`, Z `22.4` to `23.4` | `(-16.6, 0, 19.4)`, yaw `180`, in front of the stair's head in the keep's room east of the hall, facing away from it |
| `keep-cellar-entry` | Cellar stair | `keep-cellar-upper` | X `2` to `4`, Y `2` to `4.5`, Z `1017` to `1018` | `(3, 0, 1013)`, yaw `180`, on the floor 1 m south of the stair's foot, facing away from it |
| `keep-cellar-stair` | Stair down | `keep-cellar-upper` | X `18.3` to `19.7`, Y `-2.7` to `-1.5`, Z `1002.3` to `1003.6875` | `(19, 0, 1007)`, yaw `0`, on the floor 1 m north of the stair down's entry, facing away from it |
| `keep-cellar-stair` | Lower cellar stair | `keep-cellar-lower` | X `2` to `4`, Y `2` to `4.5`, Z `1235` to `1236` | `(3, 0, 1231)`, yaw `180`, on the floor 1 m south of the stair's foot, facing away from it |
| `quarry-mine-mouth` | Mine mouth | `surface` | X `114.35` to `115.75`, Y `0` to `2.2`, Z `-90.95` to `-89.05` | `(112.85, 0, -90)`, yaw `270`, 1.5 m west of the volume in the quarry |
| `quarry-mine-mouth` | Mine entry | `quarry-mine` | X `302.8` to `304`, Y `3.8` to `6.2`, Z `1064.3` to `1065.7` | `(305.5, 4, 1065)`, yaw `90`, 1.5 m east of the entry's wall line in the entry |
| `quarry-mine-shaft` | Shaft foot | `quarry-mine` | X `414.3` to `415.7`, Y `6.8` to `9.2`, Z `1122` to `1123.2` | `(415, 7, 1120.5)`, yaw `180`, 1.5 m south of the shaft room's north wall line |
| `quarry-mine-shaft` | Shaft top | `surface` | X `164.3` to `165.7`, Y `0` to `2`, Z `-165.7` to `-164.3` | `(165, 0, -163)`, yaw `0`, 1.3 m north of the volume on the open side |
| `town-root-cellar-hatch` | Shaft foot | `town-root-cellar` | X `4.3` to `5.7`, Y `0.8` to `3.2`, Z `1452` to `1453.2` | `(5, 1, 1450.5)`, yaw `180`, on the landing 1.5 m south of the shaft's wall line |
| `town-root-cellar-hatch` | Hatch | `surface` | X `-22.7` to `-21.3`, Y `0` to `2`, Z `-15.2` to `-13.8` | `(-22, 0, -12.5)`, yaw `0`, 1.3 m north of the volume on the open side |
| `town-root-cellar-back-way` | Boarded mouth | `surface` | None: arrival only | `(-41, 0, -22)`, yaw `270`, 2.9 m west of the mouth's panel, outside the town's west wall |
| `town-root-cellar-back-way` | Frame | `town-root-cellar` | X `18` to `19.2`, Y `-0.2` to `2.2`, Z `1446.3` to `1447.7` | `(16.5, 0, 1447)`, yaw `270`, in the store 1.5 m west of the frame's wall line |
| `town-root-cellar-pit` | Pit | `surface` | X `11.3` to `12.7`, Y `0` to `2`, Z `-28.7` to `-27.3` | `(12, 0, -26)`, yaw `0`, 1.3 m north of the volume on the open side |
| `town-root-cellar-pit` | Drop | `town-root-cellar` | None: arrival only | `(11, 0, 1443)`, yaw `90`, in the middle of the alcove's floor, facing east |
| `waterside-cave-mouth` | Cave mouth | `surface` | X `-63.5` to `-62.1`, Y `0` to `2.2`, Z `129.05` to `130.95` | `(-60.6, 0, 130)`, yaw `90`, 1.5 m east of the volume at the waterside |
| `waterside-cave-mouth` | Cave entry | `waterside-cave` | X `384.8` to `386`, Y `1.8` to `4.2`, Z `1432.3` to `1433.7` | `(387.5, 2, 1433)`, yaw `90`, 1.5 m east of the entry's wall line in the cave |
| `meadow-rift-mouth` | Mouth | `surface` | X `43.05` to `44.95`, Y `0` to `2.2`, Z `-126` to `-124.6` | `(44, 0, -123.1)`, yaw `0` |
| `meadow-rift-mouth` | Frame | `meadow-rift` | X `2.8` to `4`, Y `1.8` to `4.2`, Z `1716.3` to `1717.7` | `(5.5, 2, 1717)`, yaw `90` |
| `meadow-rift-shaft` | Shaft | `meadow-rift` | X `84` to `85.2`, Y `1.8` to `4.2`, Z `1720.3` to `1721.7` | `(82.5, 2, 1721)`, yaw `270` |
| `meadow-rift-shaft` | Hatch | `surface` | X `111.3` to `112.7`, Y `0` to `2`, Z `-147.7` to `-146.3` | `(110, 0, -147)`, yaw `270` |

The way down is the stone stair of the keep's model in the floor of its room
east of the hall, the model's west room, which follows [Buildings](ART_PIPELINE.md#buildings) for a part that
reaches below the ground:

| Part | Position or area | Notes |
| --- | --- | --- |
| Steps | The well X `-17.6` to `-15.6`, Z `20.4` to `23.4` | Six steps of 0.33 m rise and 0.5 m tread descend toward +Z from the head at Z `20.4`, the first's top at -0.33, the sixth's at -1.98 between Z `22.9` and `23.4`, each solid down to -2.5 with a box collider of the model. The volume covers the two lowest steps and reaches above the fourth's top |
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
| Floor | Every flat cell, top at 0 | The builder's floor, drawn by the room's merged meshes, and box colliders from each cell's top down to 0.5 m below the lowest floor |
| Stair up | The two rock cells north of the room's north-west cell, X `2` to `4`: Z `1014` to `1018` above, `1232` to `1236` below | The kit's `StairUp`: eight steps of 0.3125 m rise and 0.5 m tread rise northward from the room's edge to 2.5 m, the walls' height, on the place's north edge, between two cheeks 0.4 m thick, X `1.6` to `2` and `4` to `4.4`. The two highest treads hold the stair's volume. The builder closes its top with undrawn panels that collide, 2.2 m high: one behind its highest step, on the place's north edge, and one on each cheek along its four highest steps, each a one-sided wall facing the stair, so nobody and no Mob steps off the stair |

The upper cellar, X `2` to `20` and Z `1002` to `1014` inside its walls:

| Part | Position or area | Notes |
| --- | --- | --- |
| Partition | X `14`, from the south wall to the north wall, with an arched gateway at Z `1008` to `1010` | The kit's `Partition` and `PartitionB`, 0.4 m thick and as high as the walls, with posts where it meets the walls and the arch. A part of it is cut down to its base while it stands between the camera and the character. The gateway is the kit's `Arch` with two iron `GateLeaf` pieces, 1 m long and 2 m high, swung open, which collide |
| Storeroom | West of the partition | Barrels at `(9, 1013)`, `(11, 1013)`, `(13, 1013)`, and `(13, 1003)`, crates along the west wall's south end between Z `1002` and `1008` and at `(4.7, 1002.8)`, a table with a candle at `(7, 1005)`, and a stool south of it; all collide, none can be climbed |
| Stair down | X `18` to `20`, Z `1002` to `1006`, in the room's south-east corner, entered from the north | The kit's `StairDown`: a well 1.4 m wide, X `18.3` to `19.7`, and 3.7 m long inside a curb 0.3 m wide and 0.5 m high, higher than a step, on its west, east, and south sides. Eight steps of 0.3125 m rise and 0.4625 m tread descend toward -Z from Z `1006`, the lowest's top at -2.5 between Z `1002.7625` and `1002.3`, and a riser closes the well below the floor's edge at Z `1006`. The builder adds black collidable boxes 0.2 m thick around the well below the floor's colliders and under its steps, so nobody leaves the steps and nothing shows the room's underside. Its volume covers the three lowest steps |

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

The mine below the quarry is an underground room built of the
[cave kit](ART_PIPELINE.md#underground-kits) from its room map,
`content/worlds/development-world-2/rooms/quarry-mine.json`, a map of 64 by 64
cells that covers the place. `UndergroundRoomBuilder` builds it in the group
`QuarryMine` below
`Environment` on the place's south-west corner, as
[Underground Room Authoring](#underground-room-authoring) describes; the cells
map to the World as in the cellars. Its walls are the kit's rock, 0.6 m thick
and about 2.5 m high, `Wall`, `WallB`, and `WallC` in turn along each run, with
a `WallDiagonal` across every half cell that cuts a corner, a `Post` where runs
meet or turn, and the floor drawn 0.2 m in under every wall. Each wall and post
is cut down to its base while it stands between the camera and the character.
Its passages are two cells, 4 m, wide. The heights are the map's levels of
0.5 m, so 4 m is level 8:

| Part | Area | Floor | Notes |
| --- | --- | --- | --- |
| Entry | X `304` to `328`, Z `1062` to `1068`, narrower at its north | 4 | The kit's `Frame` of `quarry-mine-mouth`'s end 1 in its west wall, the opening at Z `1064.3` to `1065.7` on the wall's line X `304`; a torch |
| Passage to the hall | X `324` to `328`, from the entry south to Z `1042`, then east into the hall | 4 | A torch on its west wall; timber sets |
| Hall | X `334` to `362`, Z `1034` to `1052`, its south corners cut | 4 | Four `Pillar`s at `(341, 1039)`, `(349, 1039)`, `(341, 1047)`, and `(349, 1047)`; two torches; three Frostwolves at `(344, 1042.5)`, `(353, 1038)`, and `(344, 1049)` |
| Ledge | X `334` to `362`, Z `1052` to `1056`, its north corners cut | 6.5 | A shelf 2.5 m above the hall along its north side, its edge toward the hall a 2.5 m face; a torch |
| Ramp | X `360` to `362`, Z `1042` to `1052` | 4 to 6.5 | Five ramp cells along the hall's east wall that rise north onto the ledge, 0.5 m per cell |
| Climb | X `378` to `382`, from the passage east of the hall at Z `1036` north to Z `1084` | 4 to 9 | Ten ramp cells, Z `1046` to `1066`, rise 5 m toward the north; dark |
| Hairpin | X `378` to `388`, Z `1076` to `1084`, and the passage that runs back south-east from it to Z `1064` | 9 | Turns about 135 degrees back toward the chasm; dark |
| Chasm and bridge | X `404` to `410`, Z `1062` to `1070`, across the passage | 9 | The chasm is open, its black bottom 2 m below the floor; the kit's `Curb`s stand on its rims beside the bridge, the walls on its sides reach down into it as linings, and three `Bridge` cells cross it at Z `1064` to `1066`; below each end of the bridge the floor's edge and the ends of the curbs beside it are faces of rock down to the bottom; dark |
| Way down to the shaft | X `414` to `418`, from the chasm north to Z `1110` | 9 to 7 | Four ramp cells, Z `1076` to `1084`, descend 2 m toward the north; dark |
| Shaft's room | X `408` to `422`, Z `1110` to `1122`, its corners cut | 7 | The kit's `Shaft` of `quarry-mine-shaft`'s end 0 in its north wall, the opening at X `414.3` to `415.7` on the wall's line Z `1122`; dark |
| Drift | X `368` to `372`, from the passage east of the hall at Z `1036` south to Z `1018` | 4 to 2 | Four ramp cells, Z `1024` to `1032`, descend 2 m toward the south; dark |
| Drift's room | X `362` to `386`, Z `1006` to `1018`, its corners cut | 2 | A dead end; five Iron Veins at `(365.5, 1009.5)`, `(371, 1008.5)`, `(377, 1008.5)`, `(382.5, 1009.5)`, and `(382.5, 1015)` |

A wall beside a ramp leans with it from the ramp's low end to its high end, so
no post or step breaks the wall along a ramp. Fifteen of the kit's `TimberSet`s,
two posts and a cap 2.2 m above the floor, stand across the passages: in the
entry, along the passage to the hall and the passage east of it, at the foot
and the head of the climb, beside the bridge on both sides, along the way to
the shaft, and in the drift.

The mine is lit only in its first part, by five of the kit's torches on iron
stands, each colliding: in the entry at `(311, 1067.6)`, on the passage's west
wall at `(324.4, 1051)`, on the ledge at `(345, 1055.6)`, in the hall at
`(359, 1041)` beside the ramp's foot and at `(345, 1034.4)` by its south wall.
The climb, the hairpin, the chasm, the way to the shaft, the shaft's room, the
drift, and the drift's room are dark.

The mine's two ways out are the kit's openings: the `Frame` in the entry, a
timber frame around an opening 1.4 m wide and 2.1 m high with a black niche
1.2 m deep behind it, and the `Shaft` in the shaft's room, the same with a
ladder up the niche's back. Each transition's volume lies on its niche's floor.
On the surface both ends are entrances of the library that the map names, as
[Underground Room Authoring](#underground-room-authoring) describes. The mine
mouth in the quarry's east rock wall is the `Mouth` anchored at
`(115.75, -90)`, facing west, in the group `QuarryMineMouthEntrance` below
`Environment`: a black `Void` panel 2.4 m wide and 2.6 m high on the rock,
black collidable cheeks that make a niche 1.4 m deep in front of it, timber
posts and a lintel at the niche's mouth, and a black decal on its floor, which
holds the volume, with rock 0.4 m thick around the sides, over the top of its
niche, and behind its panel, without a collider, so in daylight it reads as a
mouth in an outcrop of the wall, and its panel and cheeks stand whole inside
that rock. The shaft's top on the surface is the `Hatch` anchored at
`(165, -165)`, facing north, in the group `QuarryMineShaftEntrance`: a black
2 m square, X `164` to `166`, Z `-166` to `-164`, with a timber curb 0.3 m wide
and 0.5 m high on its west, south, and east sides, a low sill on its open north
side, toward its arrival, and a ladder's top 1 m high against the south curb.

The builder names the look of each end's opening, which the client's menu
offers: the keep's cellar stair and the upper cellar's stair down are
`StairsDown`, both stairs up `StairsUp`, the mine and cave mouths
`PassageEntrance`, their entries and the root cellar's frame
`PassageExit`, each shaft's foot
`LadderUp`, each hatch `LadderDown`, the root cellar's pit `PitDown`, and the
boarded mouth of its way out `BoardedMouth`. The root cellar's drop has no
opening. Their click areas, as
[Underground Room Authoring](#underground-room-authoring) defines them:

| Opening | Click area |
| --- | --- |
| Keep's cellar stair | X `-17.9` to `-15.6`, Y `-2.5` to `0.6`, Z `20.2` to `23.7` |
| Upper cellar's stair up | X `1.6` to `4.4`, Y `0` to `4.8`, Z `1014` to `1018` |
| Upper cellar's stair down | X `18` to `20`, Y `-3` to `0.6`, Z `1002` to `1006.2` |
| Lower cellar's stair up | X `1.6` to `4.4`, Y `0` to `4.8`, Z `1232` to `1236` |
| Mine mouth | X `114.1` to `116.45`, Y `-0.1` to `2.7`, Z `-91.2` to `-88.8` |
| Mine entry | X `302.6` to `304`, Y `4` to `6.75`, Z `1064` to `1066` |
| Shaft foot | X `414` to `416`, Y `7` to `9.8`, Z `1122` to `1123.4` |
| Shaft top | X `163.7` to `166.3`, Y `-0.1` to `1.1`, Z `-166.3` to `-163.7` |
| Root cellar's shaft foot | X `4` to `6`, Y `1` to `3.8`, Z `1452` to `1453.4` |
| Root cellar's hatch | X `-23.3` to `-20.7`, Y `-0.1` to `1.1`, Z `-15.8` to `-13.2` |
| Root cellar's frame | X `18` to `19.4`, Y `0` to `2.752`, Z `1446` to `1448` |
| Root cellar's boarded mouth | X `-39.8` to `-37.4`, Y `-0.1` to `2.7`, Z `-23.2` to `-20.8` |
| Root cellar's pit | X `10.7` to `13.3`, Y `-0.1` to `0.6`, Z `-29.3` to `-26.7` |
| Waterside cave's mouth | X `-64.2` to `-61.85`, Y `-0.1` to `2.7`, Z `128.8` to `131.2` |
| Waterside cave's entry | X `384.6` to `386`, Y `2` to `4.752`, Z `1432` to `1434` |

The client darkens the cellars, the mine, the root cellar, and the waterside
cave and covers the change of place in black; see
[Moving Between Places](GAME_FEATURES.md#moving-between-places).

#### The Root Cellar

The root cellar below the town is an underground room built of the
[cave kit](ART_PIPELINE.md#underground-kits) from its room map,
`content/worlds/development-world-2/rooms/town-root-cellar.json`, a map of 10
by 7 cells that covers the place. The builder builds it in the group
`TownRootCellar` below `Environment` on the place's south-west corner, and its
three entrances on the surface in their groups below `Environment`, all from
the map alone; the cells map to the World as in the cellars. It has three
ways:

| Way | In the room | On the surface | Leads |
| --- | --- | --- | --- |
| `town-root-cellar-hatch` | The kit's `Shaft` in the landing's north wall | The library's `Hatch` anchored at `(-22, -14.5)`, facing north, in the group `TownRootCellarHatchEntrance`, 1 m north of the open house | Both ways |
| `town-root-cellar-back-way` | The kit's `Frame` in the store's east wall, its way `out` | The library's `Mouth` in its closed look anchored at `(-38.1, -22)`, facing west, in the group `TownRootCellarBackWayEntrance`, against the outside of the town's west wall | Out only: the frame leads to the boarded mouth, which nobody enters |
| `town-root-cellar-pit` | A drop on the alcove's floor, facing east, with nothing built in the room | The library's `Pit` anchored at `(12, -28)`, facing north, in the group `TownRootCellarPitEntrance`, in the town's south-east part | In only: a character jumps down the pit and lands in the alcove, where nothing leads up |

Its walls are the mine's: the kit's rock, `Wall`, `WallB`, and `WallC` in turn along each
run, a `WallDiagonal` across the half cell that cuts the alcove's corner, and a
`Post` where runs meet or turn.

| Part | Area | Floor | Notes |
| --- | --- | --- | --- |
| Landing | X `2` to `8`, Z `1448` to `1452` | 1 | The kit's `Shaft` of `town-root-cellar-hatch`'s end 0 in its north wall, the opening at X `4.3` to `5.7` on the wall's line Z `1452`; a torch at `(2.6, 1448.6)` |
| Ramp | X `8` to `12`, Z `1448` to `1452` | 1 to 0 | Four ramp cells, two wide, that fall 1 m toward the east |
| Store | X `12` to `18`, Z `1442` to `1452` | 0 | A `Pillar` at `(15, 1449)` and a torch at `(17.4, 1445)`; the kit's `Frame` of `town-root-cellar-back-way`'s end 1 in its east wall, the opening at Z `1446.3` to `1447.7` on the wall's line X `18`, one cell north of the torch |
| Alcove | X `10` to `12`, Z `1442` to `1446` | 0 | West of the store's south part, its north-west half cell closed by the diagonal wall; the drop of `town-root-cellar-pit` arrives in its south cell at `(11, 1443)` |

The hatch stands in the town 1 m north of the open house: its black square X
`-23` to `-21`, Z `-15.5` to `-13.5`, with the curb on its west, south, and east
sides and its sill on the open north side, toward its arrival 22 m west of the
spawn.

The boarded mouth stands outside the town against its west wall, whose outer
face lies on X `-37`, between the south-west tower and the west gate. The
mouth faces west, so its panel's front lies on X `-38.1`, its panel 0.7 m
thick reaches to X `-37.4`, and the rock 0.4 m thick behind the panel,
`CasingBack`, ends on X `-37`, on the wall's face: the outcrop, 3 m high like
the wall, touches the wall without reaching into it. Boards and the black
`Barrier` close its niche, so a character that comes out at its arrival 2.9 m
west of the panel cannot walk back in.

The pit stands in the town's south-east part, its black square X `11` to `13`,
Z `-29` to `-27`, with the curb on its west, south, and east sides and its sill
on the open north side, toward its arrival. A character that jumps down lands
in the alcove facing east, toward the store, and leaves by the frame or up the
ladder.

The bake that added the frame and the pit gave Development World 2 a new
collision revision, so a client and a SimulationWorker of that build are
needed together, and every character's saved position resets to the spawn
once, as [Rebuild And Bake Workflow](#rebuild-and-bake-workflow) describes.

#### The Waterside Cave

The waterside cave is the first room with water: an underground room built of
the [cave kit](ART_PIPELINE.md#underground-kits) from its room map,
`content/worlds/development-world-2/rooms/waterside-cave.json`, a map of 22 by
19 cells that covers the place, whose `water` layer and `waterBodies` give
its five bodies of water and whose `waterWalls` give the `Spout` that feeds the
upper pond and the `Outlet` that drains the lake, as
[Underground Room Maps](../content/README.md#water) describes. The builder
builds it in the group `WatersideCave` below `Environment` on the place's
south-west corner, and its mouth on the surface in the group
`WatersideCaveMouthEntrance`, from the map alone; the cells map to the World as
in the cellars. Its walls are the mine's rock. Its one way is
`waterside-cave-mouth`, both ways: the kit's `Frame` in the cave's west wall
and the library's `Mouth` anchored at `(-63.5, 130)` at the foot of the
waterside plateau's east ramp, facing east.

| Part | Area | Floor | Notes |
| --- | --- | --- | --- |
| West floor | X `386` to `402`, Z `1418` to `1452`, its corners cut, and on east between the river and the lake to X `412`, Z `1428` to `1434` | 2 | The kit's `Frame` of `waterside-cave-mouth`'s end 1 in its west wall, the opening at Z `1432.3` to `1433.7` on the wall's line X `386`; two `Pillar`s at `(395, 1443)` and `(395, 1427)` |
| Ford | X `408` to `410`, Z `1430` to `1442`, across the river | 2 to 1 to 2 | Two ramp cells fall 1 m from the floor south of the river to the sill, X `408` to `410`, Z `1434` to `1438`, and two rise again to the floor north of it; the water stands 0.65 m deep on the sill and shallower up the ramps. East and west of the sill the river's bed falls 1 m over two ramp cells each, the ford's shoulders, to its full depth. One of the two ways across the river, waded |
| Bridge | X `398` to `408`, Z `1442` to `1444`, across the river's north-south arm | 2 to 2.5 to 2 | A ramp cell rises 0.5 m east from the west floor to an end at 2.5, X `400` to `402`; the kit's `Bridge` crosses the river at X `402` to `404` with its deck's top at 2.5, 0.85 m above the water, so its beams, which reach 0.46 m below the deck's top, stay out of it; an end at 2.5, X `404` to `406`, and a ramp cell down 0.5 m east to the north and east floor. The other way across the river, dry. The river runs on below it over its bed at 0, and the deck's underside lies 2.3 m above that bed, more than a walker's 2 m, so a walker in the river passes below it |
| North and east floor | X `404` to `420`, Z `1438` to `1444`, north of the ford, and on along the cave's east side, X `416` to `426`, Z `1418` to `1444` | 2 | Reached over the ford or the bridge |
| Terrace ramp | X `420` to `424`, Z `1438` to `1444` | 2 to 3.5 | Three ramp cells, two wide, that rise north onto the terrace |
| Terrace | X `406` to `426`, Z `1444` to `1452` | 3.5 | 1.5 m above the floors; its edge toward the floor below is a face that nobody climbs, and toward the spring pool a curb, 1.85 m above the pool |
| Island | X `410` to `414`, Z `1422` to `1424`, in the lake | 2 | Dry, its shores lined with curbs; reached from the east floor over the island's sill |
| Island's sill | X `414` to `424`, Z `1422` to `1424` | 2 to 1 to 2 | From the east floor two ramp cells fall 1 m to the sill, X `418` to `420`, and two rise to the island, with the lake on both sides; the water stands 0.65 m deep on the sill |
| Beach | X `400` to `408`, Z `1420` to `1426`, on the lake's west shore | 2 to 0 | Four ramp cells, three wide, that fall 2 m from the west floor into the lake: dry west of X `401.4`, walked at full speed to X `403.4`, waded to X `406.2`, and deep beyond |

The water, every body a `WaterBody` with its id in the World, in the object
`WatersideCaveWater_<Body>`, its id in Pascal case:

| Body | Kind | Cells | Surface | Notes |
| --- | --- | --- | --- | --- |
| `waterside-cave-upper-pond` | Lake | X `414` to `418`, Z `1446` to `1452`, on the terrace | 3.15 | 0.65 m deep on its north cells, its floor at 2.5; two ramp cells, two wide, rise south out of it onto the terrace; fed by the `Spout` in its north wall |
| `waterside-cave-brook` | River | X `406` to `414`, Z `1450` to `1452`, along the terrace's north wall | 3.15 | 0.15 m deep over a floor at 3, walked at full speed; it leaves the pond, which it meets at its level, flows west at 0.8 m/s, foams toward its lip, and falls 1.5 m into the spring pool |
| `waterside-cave-spring-pool` | Lake | X `402` to `406`, Z `1448` to `1452` | 1.65 | 1.65 m deep; the brook's waterfall lands in it, at `(405.12, 1451)`, 0.88 m out from the lip at X `406`, where the water churns and spreads |
| `waterside-cave-river` | River | From the spring pool south along X `402` to `404` to Z `1434`, below the bridge at Z `1442` to `1444`, east along Z `1434` to `1438` to X `416`, and south along X `412` to `416` into the lake, with the ford's two arms on X `408` to `410` | 1.65 | 1.65 m deep, but 0.65 m on the ford's sill and shallower on its ramps; it flows at 0.8 m/s from the spring pool, which it meets at its level, to the lake, on below the bridge, slower along its banks, and foams over the ford |
| `waterside-cave-lake` | Lake | X `400` to `424`, Z `1418` to `1428`, around the island | 1.65 | 1.65 m deep, but on the beach and on the island's sill; drains through the `Outlet` in its south wall |

The waterfall, `WatersideCaveWaterfall_Brook`, is the brook's column with its
boil, mist, and splash, as the World Builder's waterfall builds them: its lip
on the run of the brook's edge with the spring pool, 1.8 m wide and 0.15 m
deep.

The water comes in through the north wall and leaves through the south wall,
by the map's two [water walls](../content/README.md#water-through-a-wall):

| Water wall | Piece | Cell | Notes |
| --- | --- | --- | --- |
| `p` | `Spout`, of `upper-pond` | Column 16, row 0: the north wall at Z `1452`, X `416` to `418`, above the pond's north-east cell | Stands at the pond's bank level, level 7, 3.5 m; its lip's end lies 5.4 m up, at `(417, 1451.75)`, and the water, 0.06 m deep on it, falls 2.31 m to the pond's surface at 3.15 and lands at `(417, 1451.06)`, where the pond churns and spreads. Its falling water is the object `WatersideCaveSpout_16_0` in the group, which stays in view when the cutaway cuts the wall |
| `o` | `Outlet`, of `lake` | Column 15, row 18: the south wall at Z `1418`, X `414` to `416`, below a deep cell of the lake | Stands at the lake's bank level, level 4, 2 m; its mouth reaches from 1.1 m to 2.85 m, around the lake's surface at 1.65, and its foot stays when the cutaway cuts the wall. Within 3 m of the mouth the lake flows toward it, at up to 0.6 m/s at the mouth, and foams along it |

The kit's `Curb`, rough stones 0.5 m high on the water's first 0.4 m over
a face of rock 2 m down, lines every dry floor beside water that reaches the
block depth of 1.2 m, 46 of them: both banks of the river, the spring pool's
shore and the terrace's edge over it, the lake's shores, and the island's. So a
walk on a bank toward deep water stops there, and a dry floor beside water lies
at least 0.3 m above its surface everywhere, as the
[water rules](../content/README.md#validation) require. Two floors lie higher
beside a bank and are ledges, from which a straight walk can land in the deep
water, as water rule 8 says: the bridge's raised ends, X `400` to `402` and
`404` to `406`, Z `1442` to `1444`, a level above the river's banks beside
them, where a walk past the end of the bridge's rail crosses the top of the
bank's curb into the river; and the terrace, where a walk north-west follows
its curb over the spring pool and passes over the curb of the brook's lip,
whose top lies level with the terrace, into the pool. From both, the way out
leads along the beds of the pool and the river, below the bridge, and up the
ford's west shoulder. The bank north of the bridge's east end, X `404` to
`406`, Z `1444` to `1448`, lies at the end's own level, 2.5 m, 1 m below the
terrace: a character that drops onto it from the terrace walks out over the
bridge's end.

The walls beside water stand at its bank level, as the
[layout](../content/README.md#the-layout) places them: beside the spring pool,
the river, and the lake at 2 m, as high as the cave's dry floor, and beside the
upper pond and the brook at 3.5 m, the terrace's floor, each lined with the
kit's wall down to the bed. So the top of the spring pool's north wall lies
about 1 m above the terrace, and a walk from the terrace or the brook's lip
toward the rock north of the pool falls into the pool and stops at that wall.

Six of the kit's torches on iron stands light the cave's edges, each
colliding: at `(386.4, 1437)` north of the entry, `(399, 1451.6)` in the north
of the west floor, `(395, 1418.4)` in its south, `(423, 1451.6)` on the
terrace, and `(425.6, 1431)` and `(425.6, 1421)` on the east floor. The ford,
the river's middle, the island, and the lake's middle lie beyond their reach
and are dark but for the light around the character.

The bake that added the cave gave Development World 2 a new collision
revision, with its five bodies of water and their deep water edges in four
new chunks, and the bake that added its `Spout` and `Outlet` another. Each
time a client and a
SimulationWorker of that build are needed together, and every character's
saved position resets to the spawn once.

#### Meadow Rift

The 44 by 36 cells in `meadow-rift.json` span 88 by 72 m. Both entrances
open onto the 2 m floor. The western frame and eastern shaft are 77 m apart,
beyond a single 64 m route search. The river bridge splits the route in two.
The map selects the `Mineral` light and fog for this place alone.

- The ramps on both sides reach the 4 m gallery. A timber bridge spans the
  western chasm at Z 1741. A spout feeds the shallow spring at Y 3.65.
- The six-meter-wide cascade falls 2 m into the plunge pool. The race flows
  under a raised bridge at Z 1721, deck Y 2.5. At Z 1711 a second crossing
  dips into 0.65 m of water. Its slopes lead back to either bank.
- The race empties into the southern lake, which drains through a wall
  outlet. Sloping shores reach the water from both sides. A higher route on
  the east side climbs to the overlook at `(63, 4, 1693)`.

`DevelopmentWorldLayoutTests.MeadowRift.cs` follows planned paths on the
baked collision and checks heights and water depth at the four crossings.
The scene tests cover clicks through cut walls and the serialized preset.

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
base layout. A builder first runs Sync Rooms To Manifest for its
World, which writes the underground places and their transitions from the room
maps into `world.json`, as
[Underground Room Authoring](#underground-room-authoring) describes, and then
loads the manifest. It opens its scene, configures
`WorldCollisionAuthoring` on the `Environment` root (the World id, chunk size
`32`, the root itself as collision root, and layer mask `3`), keeps direct
children of `Environment` marked with `WorldBuilderGroup`, replaces the other
children, moves `Gameplay/PlayerSpawn` to the spawn and facing in
the World's `world.json`, writes the places and transitions of `world.json` to
`Gameplay/Places` with the opening kind and click area that the layout names
for every transition end, marks the generated environment static, the water bodies
without `Batching Static`, and saves the scene. A layout that builds a
transition end names its opening with `NameOpening`, or, for an arrival-only
end, which has no volume to find it by, with `NameArrivalOpening`; a rebuild
that leaves an end that can be entered without a kind or a valid click area
fails, and an arrival-only end may stay without an opening. It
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
... resource node boxes.`, and the same for `development-world-2` with 14 water
bodies, four at the waterside and five in each of the two caves, and their deep
water edges in 174 chunks. The revision is a SHA-256 of
the World's collision. A rebuild and bake without a layout or actor change bakes
the same revisions, so the collision shows no change in Git. The revision
covers every collider's source path, its place in the scene's hierarchy, too,
so renaming or moving a group that holds colliders gives a new revision even
when no box moves. A new revision needs a client and a worker of the same
build, since a join is refused when their collision revisions differ, and every
character's saved position resets to the World's spawn once, since a saved
position counts only for the revision it was saved at. A rebuild still rewrites
three files with serialization noise only: the tunnel arch mesh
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

and run it with `unity command script eval --file <path> --project-path
src/Client`. The command may report that the Editor's main thread timed out
after five seconds while the Editor keeps working; wait until
`unity command editor status` reports `ready` again, and read the Console with
`unity command console get`. The expected result is the same as above.

`Bake World Scenes` validates the World scene catalog against the Addressables
World scenes and bakes every mapped World in one deterministic pass, then
restores the scenes that were open. When several Worlds share one reusable
scene, the scene is opened once and baked once for each of those Worlds, and its
`WorldCollisionAuthoring` World id must be one of them.
`MMORPG > Tools > World Collision > Bake Open Scene` bakes only the open scene.

Before it reads a scene, the bake rebuilds the terrain and water from the
scene's [World Builder](#world-builder) shapes, so it bakes what the
shapes describe, and it stops with a red error at every error the World
Builder's validation finds. `Bake World Scenes` saves a scene, and the assets,
whose shapes it had to rebuild. After `Bake Open Scene`, save the scene with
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
- The arrivals of both ends of every transition of every checked-in World,
  read from its `world.json`, stand on clear ground, a character placed there
  is grounded at once, and each lies in the place of its end. A World without
  transitions adds no case.
- Nobody walks out of an underground place of any checked-in World: from each
  arrival in the place, the route toward a point 6 m outside the middle of
  each of the place's four sides ends inside the place's bounds.
- A route from outside the keep's gate through the hall and the partition's
  doorway, round the south end of the curb, goes down into the keep's cellar
  stair only at its head and ends in its volume on the fifth step. Below every
  point of the ground's hole, sampled every 0.1 m, collision lies no lower
  than the lowest step, and on the sill, the curbs, and the lining no lower
  than the ground; a straight walk at the well from the west and from the north
  stops at a curb without falling. In
  each cellar a route from the arrival up the stair up ends in the stair's
  volume. In the upper cellar a route from the arrival passes the gateway in
  the partition and goes down into the stair down only at its north end,
  ending in its volume; in the lower cellar a route from the arrival goes up
  the stair onto the raised part, and a straight walk at the ledge beside the
  stair stops below it. Both cellars are closed: a route from the floor to 5 m
  beyond each wall ends on the floor inside the walls or on the stair up, and
  from the top of a stair up no route or straight walk reaches a cheek's top,
  the north wall's top beside the stair, or the rock past the stair's end.
- Every transition end of every checked-in World is walked into: the planner's
  route to the middle of its volume, from its arrival and from 1.25 m to the
  left and to the right of it across its yaw where a body stands there, ends
  with the body inside the volume.
- A route from the quarry's floor ends in the mine mouth's volume, one from
  the open ground in the shaft top's, and in the mine one from each arrival in
  its `Frame`'s or its `Shaft`'s; each niche is
  also walked into at an angle, from the south-east to a point off its middle,
  so no post beside an opening narrows it. In the mine, routes followed to
  their end by the movement simulation walk its parts in legs: from the entry's
  arrival into the hall, up the ramp onto the ledge, down into the drift's
  room, up the climb into the upper passage, over the bridge into the shaft's
  room, and from the shaft's arrival back the same way to the entry's.
  Wherever the route to the ledge climbs, its body is on the ramp, and a
  straight walk at the ledge's face west of the ramp and right beside it stops
  below it. Over the chasm the route walks on the bridge's deck between its
  rails; a straight walk at the chasm from either rim stops at a curb, and one
  off the deck's side at a rail, without falling; the chasm is closed for
  walking up to the passage's containment height, so a fall toward it from up
  to 2 m above a rim or the deck ends on that rim or deck; and the curbs and
  the rails are higher than a step. A
  route onto the top of the rock, south of the hall, west of the ledge, and
  south of the drift's room, ends as `Closest` on the floor it starts from; a
  route to 5 m beyond each edge of the place ends inside it; and every actor of
  the mine stands on a flat patch of floor at the height its part's level
  gives.
- In every checked-in World every spawn and patrol point of an aggressive Mob
  lies at least 20 m from every arrival of its place.
- The waterside lake stops a walker where it gets too deep and plans a click into
  its middle to the edge, a click across it walks around it instead of wading
  along the deep water, its shore is waded at the wading speed and its bank
  rises from the water, the river is crossed over the bridge without touching
  water and through the ford by wading, never through deep water, the sea is
  deep along the open stretch of both bounds, the waterfall's pool is waded and
  its stream is 0.3 m deep, and the four water bodies are baked with their ids.
- `DevelopmentWorldLayoutTests.WatersideCave.cs` walks the waterside cave:
  `collision.json` holds the waterside's four bodies and the cave's five; the
  ford's and the island's sills are 0.65 m deep and waded at 60 % speed, the
  brook 0.15 m deep and walked at full speed, the upper pond waded, and the
  spring pool, the river, and the lake 1.65 m deep; the island and the top of
  the beach are dry, and the river below the bridge, probed from below its
  deck, is 1.65 m deep. Routes from the arrival inside the mouth cross the
  ford's sill or the bridge to the east floor, the island, over its sill, and
  the terrace, and the route to the east floor crosses the bridge; a route
  from one end of the bridge to the other arrives dry; straight walks cross
  the ford, the island's sill, and down the beach, never deeper than the block
  depth, a straight walk over the bridge never touches water, and a walker on
  the river's bed below the spring pool walks below the bridge and out over
  the ford's west shoulder. A straight walk from a dry floor toward deep
  water, from both banks of the river, three shores of the lake, the island,
  and the terrace over the spring pool, stops at the curb, the walker's radius
  before the water's edge, without standing in water; a walk off the bridge's
  deck over either side stops at a rail; a straight walk from each raised end
  of the bridge toward the river beside it, north-east and south-east from the
  west end and south-west from the east end, lands in the river, 1.65 m deep,
  and one north-west from the terrace over the curb of the brook's lip lands in
  the spring pool, so the tests
  notice when these ledges change, and from where each lands a route leads
  along the bed, below the bridge from north of it, and up the ford's west
  shoulder to the floor north of the ford, dry; a wader on a sill who turns
  toward the deep water beside it is stopped by the baked deep water edge; and
  a straight walk north-west from the brook's lip or from the terrace toward
  the rock north of the spring pool, which once stepped onto the pool's north
  wall and fell behind it out of the world, ends on the pool's bed against
  that wall, from where the walker walks out the same way.
- `DevelopmentWorldLayoutTests.RoomContainment.cs` walks every mapped room of
  every development World: from the middle of every floor cell beside the
  room's rock, on a plain floor, a ramp, a bridge's deck, or the bed of water,
  a straight walk toward each of the eight directions, 10 m for 4 seconds,
  never falls below the room's lowest floor or a `StairDown`'s well, and
  never leaves the place's bounds in plan. It covers
  about 3,300 walks in under two seconds; it does not start on props, half
  cells, chasms, openings, or drops, nor from cells away from the rock, and it
  checks straight walks only, not every route. Every room passes it since the
  movement barriers close the rock above low walls; in the quarry mine two
  walks south-west off the ledge's west end once stepped onto the top of the
  hall's west wall, level with the ledge, and fell behind it, and
  `QuarryMineWalkerWhoWalksOffTheLedgeTowardTheHallsWestWallStaysInTheMine`
  keeps them as named cases that end inside the mine, never below the hall's
  floor.
- `DevelopmentWorldLayoutTests.RoomWaysOut.cs` proves on the baked collision
  what rule 14 of the [map](../content/README.md#validation) says of its cells:
  in every mapped room of every development World, the movement simulation walks
  from every arrival to every place it can reach, in steps of 1 m in eight
  directions, falls off ledges included, and from every such place a walk leads
  back to an opening that lets a character out. The six rooms take some five
  seconds. When it was written it found 32 places without a way back in the
  waterside cave, on the bank between the terrace and the river, and 119 in
  Meadow Rift, below the overlook.
- The outpost lies beyond the interest exit radius from the town.

The Unity `AuthoredGameplayAssetTests` check that both scenes keep the World
scene composition, that `PlayerSpawn` matches the manifest and the boundary
walls stand around its surface place, south of the underground area, that the
labels are world-space text without raycasts, that every development
World material is used, that every project material is in the form its shader's
Inspector keeps, so selecting one never changes its file, that the waterside has
its lake, river, sea, and stream besides the rooms' water, and that every body
of water is without colliders, out of static batching, and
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
matches its place and transitions (its room unturned on the place's
south-west corner, the mouth's black floor in the quarry on its end's volume,
and the shaft's top a hatch with curbs higher than a step), that the mine draws
no terrain and its only lights are its five torches', while the scene keeps one
directional light, that the scene names the look and the click area of every
transition end, and that the checked-in bake
holds exactly the scene's boxes, terrain cells, mesh triangles, and water
surfaces, deep water edges where there is water, and one movement-only box per
placed resource node and per movement barrier, in the chunks of the surface and
the chunks that the boxes of each underground place reach.
`UndergroundRoomSceneTests` checks every room of every World that has a room
map, without naming one: its group holds exactly the layout's pieces at their
places and turns, each with all of the kit's colliders, and the room draws
every triangle of the piece in the kit's model where the layout puts it, with
its material and texture coordinates, leaning for a wall beside a ramp;
what a cut hides is drawn by the piece's own object and the rest by the merged
meshes, with the cave relief described below; besides the pieces the group
holds only the merged meshes, the floor's colliders, the chasms' bottoms,
the dark of its stairs, its water, waterfalls, and the falling water of its
Spouts, and its movement barriers; the merged meshes hold the foundations'
boxes and a cave's lid over its cut rock, every triangle of `CaveRockCap` in
the kit's dark rock without a shadow;
the layout's movement barriers stand in it, each an object without a collider
at the barrier's place and turn whose `MovementBarrier` reaches from the top of
its piece's colliders, a leaning wall's high end, up to the room's containment
height, and one more over every chasm cell, from its bottom up to that height,
with none over a bridge; every body of its water
is an object at the body's surface with its `WaterBody`, the body's id and
kind, the layout's surface in a readable mesh whose every triangle faces up,
the water material without shadows, no collider, and neither static batching
nor occlusion, and every waterfall and every `Spout` an object with the
waterfall material, its column from the surface at the lip down to the water
below, and its spray, with exactly one object per `Spout`; the water of every World with rooms validates, and the waterside cave
holds its five bodies, the brook's waterfall, its one `Bridge` over the
river with the river's bed below it as floor, its `Spout` at column 16, row 0
over the upper pond and its `Outlet` at column 15, row 18 beside the lake, each
one piece of the kit's variants of its kind at its water's bank level, and the
Spout's fall of 2.31 m into the pond in its object; its `RoomCutaway` validates and holds every piece
that the kit cuts with the layout's joins, an outer wall with a normal that
points away from the room's floor; a ray down at the middle of every flat cell
meets the floor's collider at the cell's height, and a floor mesh draws the
cell's quad there in the kit floor's material; a ray down at every ramp cell
meets the ramp's collider at the slope's height, at a half cell's open half
the floor's collider, at a chasm cell nothing above its black bottom, at a
bridge cell the deck, and at a bridge over water, below the deck, the bed's
collider at the bed's height, drawn as a floor; the lowest point that a leaning wall draws at each end
lies on the floor in front of it, and its collider reaches from the lower
floor to the wall's height above the higher; the volume of every stair's
transition lies on its two far steps and holds their tops, that of every
`Frame` and `Shaft` on its niche's floor, each opening is named with its pieces
as the click area, and its arrival stands on a free floor cell; the opening of
every `Frame` and `Shaft` is free for its whole width, so a box across it, from
0.5 m in front of the wall's line to its niche's back, meets no collider;
every entrance that the planner gives the maps stands in its group below
`Environment` at its planned place and turn, with exactly its planned boxes by
role, each drawn at its planned bounds in its material and with a collider of
those bounds exactly when it collides, and its opening named with its planned
kind and click area, while every group below `Environment` whose name ends in
`Entrance` is a planned one; at
most three of the room's lights, all realtime point lights of the kit without
shadows or a cookie, reach any renderer of it; along every run of wall the
texture coordinates of two neighbors' faces toward the room agree, modulo 1,
where their feet meet at one height, through a `Spout` or an `Outlet` too,
apart from the dark stone of the base and the coping; the builder's stair, niche, and chasm measures are those of the
kit's colliders, `CurbDepth` is the depth of the kit's `Curb` collider and
of its rock face's top row, the kit's `BridgeDeckThickness` is the depth of
the `Bridge`'s deck collider below its top, and its `BridgeStructureDepth` how
far the `Bridge`'s meshes reach below the deck's top; the kit's `WallHeight`
is the top of the colliders of its walls, its `WallDiagonal`, its `Frame`, and
its `Shaft`, and its `WallThickness` how deep a wall's and a lintel's collider
reach behind the piece's line; the panels at a stair up's top collide as one-sided walls and
draw nothing; every `Void` box of a stair down lies `StairDownVoidGap` behind
the kit's well and steps and joins its neighbors at the corners; every lining
stands at its own place below the cut root of its lined wall, straight below
that wall, the post, or the lining above it, a post's linings below a lined
wall that the post joins, and a water wall's linings its wall variant; every
chasm bottom ends inside the bodies of the walls around it, short of their
back faces; and a click from the orbit camera's default pitch outside
every outer wall reaches the floor behind it while the cutaway cuts the wall,
and ends on the wall's back face without the cutaway, with the scene's one-sided
walls and movement barriers among the boxes that a click passes.
`UndergroundRoomEntranceTests` checks every entrance of the library, open and
in its closed look, in all four facings: its boxes and which of them collide,
its volume inside its click area, its arrival beyond its open side on the
ground, outside its colliders and its click area, its opening kind, and its
click area around its boxes but the rock; a closed entrance has no volume and
something that collides across its way in. `UndergroundRoomPlannerTests` checks
that every World's `world.json` holds the ends that the planner gives its maps,
and the planner's rules on test maps, `UndergroundRoomSyncTests` the sync on a
World in a temporary folder, `UndergroundRoomMapTests` the map's format
and its errors, and `UndergroundRoomWaterTests` the water: each water rule on a
small map with the error that names the cell, among them a shelf of shallow
water beside deep water that traps a walker, a ford too deep to join two
openings, two bodies that touch at a corner, a waterfall that would land
beyond the body it falls into, and a brook on a bridge's end that would fall
through it into the river below, a valid map with water, the curb
on a bank beside deep water, the walls beside a deep and a shallow body and
beside their ramp cells at the bank level with their linings down to the bed,
a leaning wall where a ramp's end rises above the bank level, and as many
linings as reach a bed more than one lining below, a river's flow along an L-shaped course and
through a change of width, its slowdown at a bank, flow and foam 0 on both
sides of a junction, the waterfall's lip, width, and heights, the churn where
it lands, and the foam before the lip and over a shallow sill; and the water
walls: that the cave kit has a `Spout` and an `Outlet` and the masonry kit
neither, each rule on a water wall's declaration, its cell, and its body with
the error that names it, the `Spout` and the `Outlet` on their edges at the
bank level, each the variant of the wall that stands there without it, with
that wall variant as their lining and a barrier above, the
Spout's lip, heights, and landing, and that it lands in the cell in front of
it at the highest and the lowest surface below one bank level, a lake's flow and foam toward its Outlet's mouth, a river's
flow into its Outlet, the same water every time, and the keys of a water wall.
`CutawayWallBuilderTests` checks the builders' wall helper,
`UndrawnBoxesTests` that a click passes a one-sided wall everywhere but on
its front face seen from the front, and a movement barrier from every side, on
the floor and above a wall, to the floor beyond it, two overlapping barriers at
a corner too, that a click on a plain wall's top below a barrier lands on the
top, that a ray grazing a barrier ends, and that the scene's walls and barriers
are read from their boxes, a barrier without a collider;
`MovementBarrierTests` that the bake reads an enabled barrier as one box on the
character movement layer alone, turned and scaled with its object, which a
movement ray meets and combat's queries never do, and refuses a barrier with a
side of zero; and `WorldBuilderTests` that the World's edge leaves out the
underground area.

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

For a cave, start with [Underground in World Builder](#underground).
It edits the same room map as the file workflow below.

An underground room is an open-topped place in the underground area, as
[Buildings And Underground](GAME_DESIGN.md#buildings-and-underground) decides.
Every room in [Underground Area](#underground-area) is made of an
[underground kit](ART_PIPELINE.md#underground-kits) from a room map: a built
room of the masonry kit, a natural room of the cave kit.

The room map is the only source of a room's place and of the transitions of
its openings and drops; `world.json` holds what the map gives, written by Sync
Rooms To Manifest. To add a room of a kit:

1. Draw its map in `content/worlds/<world-id>/rooms/<place-id>.json`, as
   [Underground Room Maps](../content/README.md#underground-room-maps)
   describes: its origin, the world x and z of its south-west corner, north of
   `undergroundStartZ`, inside the World's bounds, and at least 200 m from
   every other room; its cells, levels, partitions, pieces, and water, as
   [Water In A Room](#water-in-a-room) describes; the stairs,
   frames, or shafts that are its openings, each with the entrance on the
   surface it leads to or none when it leads to another room; and its drops.
2. Rebuild and bake as
   [Rebuild And Bake Workflow](#rebuild-and-bake-workflow) describes. The
   rebuild first runs Sync Rooms To Manifest, which writes the room's place and
   every transition of its openings and drops into `world.json`, so nothing is
   written there by hand but the surface end of a `Custom` entrance. No builder
   code names a room: the World's builder calls
   `UndergroundRoomBuilder.BuildRooms` once, which builds every map in the
   World's `rooms` folder in ordinal order of the place id, each in the group
   that `UndergroundRoomBuilder.GroupName` names, the place id in Pascal case,
   so `keep-cellar-upper` builds `KeepCellarUpper`, and every entrance its
   openings and drops name on the surface. `UndergroundRoomSceneTests` finds
   the new room by its map and checks it and its entrances,
   `UndergroundRoomPlannerTests` checks that `world.json` holds what the maps
   give, and `DevelopmentWorldLayoutTests` walks every transition end and every
   underground place of `world.json`.

Adding a way in or out of a room is one more opening or drop in its map, with
the entrance of the library that stands at its other end on the surface; the
rebuild syncs and builds it. The worker still checks at its start that each
arrival stands on walkable floor.

**Naming.** A room's id is its map's file name, lower case with hyphens: the
area first, then what the room is, then a two-digit number when the area has
several of the kind, such as `quarry-mine`, `town-root-cellar`, or
`wolfwoods-den-01`. A transition's id is the room's id plus what the way is,
such as `town-root-cellar-hatch`. This is a convention of this document, which
no code checks.

**The rooms list.** Sync Rooms To Manifest also writes
`content/worlds/<world-id>/rooms/room-list.md`, a generated table with one row per
room in ordinal order of the ids: the place id, the kit, the size in meters,
the bounds in the underground area, and every opening and drop with its mark,
piece, transition, whether it leads both ways, only out, or only in, and its
entrance with its anchor and facing on the surface, or the room an opening
leads to. It starts with a line that says it is generated. The debug menu's
`Place` value names the place the player stands in, so a room can be told
apart in the game; see
[Debug Menu (F2)](GAME_FEATURES.md#debug-menu-f2).

### The Entrance Library

The surface end of a room's opening or drop is an entrance of the library,
`UndergroundRoomEntrance` in `Rooms/UndergroundRoomEntrance.cs`, which the map
names by its `surface`, or `Custom`. An entrance is given its anchor, the x and
z of the map's `surface` in world meters, its facing, the way a character walks
out of it, the World's ground height, and whether it stands open or closed, and
plans its boxes with their roles, its end's volume, none when closed, its
arrival, its opening's kind, the ground point inside its volume by which its
opening is named, and its click area. The builder builds it from its boxes in
the group `<Transition>Entrance` below `Environment`, the transition id in
Pascal case plus `Entrance`, such as `QuarryMineShaftEntrance`, each object
named `<Group><Role>`, and names its opening with `NameOpening`, or with
`NameArrivalOpening` when its end is arrival only. An opening whose way is
`out` gets its entrance's closed look: its surface end is arrival only, so
nobody goes in.

| Entrance | Pairs with | Anchor | Open look | Closed look | Opening kind, open and closed |
| --- | --- | --- | --- | --- | --- |
| `Hatch` | a `Shaft` | The square's middle on the ground | A black `Void` decal 2 m square that does not collide, `Opening`; a timber curb 0.3 m wide and 0.5 m high on the three sides away from the facing, `CurbRight`, `CurbBack`, and `CurbLeft`, which collide; a sill 0.06 m high on the facing's side, `Sill`; and the ladder's top against the back curb, 1 m high, `LadderRailRight`, `LadderRailLeft`, and `LadderRung01` to `03`; right and left as seen by someone who steps in from the open side. Its boxes are in world x and z in a group at the ground height | Curbs on all four sides, `CurbFront` too, under a lid of four planks, `LidPlank01` to `04`, 0.06 m thick across the curbs' outer edges, which collide, and two battens across them, `LidBattenBack` and `LidBattenFront`, which do not; no black square and no ladder | `LadderDown`, `ClosedHatch` |
| `Mouth` | a `Frame` | The middle of its panel's front on the ground | The framed niche of [The Mine](#the-mine): a black panel 2.4 m wide, 2.6 m high, and 0.7 m thick, `Panel`; black cheeks 0.25 m wide that make a niche 1.4 m deep in front of it, `CheekLeft` and `CheekRight`; timber posts 0.25 m square and a lintel 0.2 m high at the niche's mouth, `PostLeft`, `PostRight`, and `Lintel`; a black decal on the niche's floor, `Floor`; and rock 0.4 m thick around the niche's sides, over it, and behind the panel, `CasingLeft`, `CasingRight`, `CasingTop`, and `CasingBack`, without a collider, so a mouth that stands free shows rock from behind. The panel, the cheeks, and the posts collide. Its boxes are in the frame's own space, in a group at the anchor turned to the facing | Four boards 0.3 m high nailed across the posts' outer faces, `Board01` to `04`, which do not collide, and behind them one black box between the posts from the floor to the lintel, `Barrier`, which closes the niche | `PassageEntrance`, `BoardedMouth` |
| `Pit` | a drop | As the `Hatch` | The `Hatch` without its ladder: a character jumps down | None: a pit is only entered | `PitDown` |
| `Custom` | any opening | None | Nothing is built: other code builds the surface end, and its end is written by hand in `world.json`, which the sync keeps | Not available | Named by that code |

An entrance's end, from its anchor and facing on the World's ground:

- A `Hatch`'s and a `Pit`'s volume is the square inset by the curb's width,
  0.3 m, from the ground up 2 m. Its arrival lies 2 m from the anchor toward
  the facing, 1.3 m beyond the volume,
  `UndergroundRoomHatchMeasures.ArrivalDistance`, facing the facing. Its click area is the square with the curb around it, from 0.1 m
  below the ground to 0.1 m above its highest part: the ladder's top, the
  curb, or the closed lid.
- A `Mouth`'s volume is the niche's floor between the posts, from the panel's
  front to the niche's mouth, 2.2 m high. Its arrival lies 2.9 m from the
  anchor toward the facing, 1.5 m in front of the niche,
  `UndergroundRoomMouthMeasures.ArrivalDistance`, facing the facing. Its click area is its panel, cheeks, posts, lintel, and
  floor, with the closed look's boards, from 0.1 m below the floor; the rock
  around is no part of the opening.

Today the keep's cellar stair is the only `Custom` end: a stair inside the
keep's model that `DevelopmentWorld2Builder.Underground.cs` builds. A way that
the library cannot build becomes a new entrance of the library, not custom code
in a World's builder.

### The Ends And Sync Rooms To Manifest

`UndergroundRoomPlanner` gives every place and every transition end of a
World's rooms from their maps alone, without a scene; Sync Rooms To Manifest
writes them, the builder requires `world.json` to hold them, and the tests
compare both with them. A room's place is its map's origin and size. The end in
the room of an opening follows from its piece and of a drop from its cell, with
the constants of `UndergroundRoomPlanner`:

- A `Frame` or a `Shaft`: the volume across the opening and from the wall's
  line to the niche's back, from 0.2 m below the floor to 2.2 m above it; the
  arrival 1.5 m into the room from the wall's line, on the opening's middle, on
  the floor, facing away from the opening.
- A `StairUp`: the volume on its two highest treads across the flight's width,
  from 0.5 m below the flight's top to 2 m above it; the arrival 1 m into the
  room from the stair's edge, on the floor, facing away from it.
- A `StairDown`: the volume on its three lowest steps across the well's width,
  from 0.2 m below the lowest step's top, 1.2 m high; the arrival 1 m into
  the room from the stair's edge, facing away from it.
- A drop: arrival only, at the middle of its cell and the cell's height,
  facing the drop's `facing`, with no volume and no opening in the room.

Every arrival in the room lies in the opening's entry cell, close to the
opening, so a character who arrives sees where they came from. The map's
rules hold the entry cell flat at the opening's level, but allow a piece on
it, so the planner stops with an error when the entry cell holds one, as the
[room map rules](../content/README.md#validation) describe.

The surface end is its entrance's, as above, or the other room's end when the
opening has no surface; the surface end of an opening whose way is `out` is
arrival only, with the open look's arrival.

`MMORPG > Tools > Development Worlds > Sync Rooms To Manifest`, and
`UndergroundRoomSync.SyncWorld`, which the World's rebuild calls first, write
every World's `world.json` from its maps:

- Every underground place is the place of a room: its id is the map's file
  name and its bounds the map's origin and size. Every transition with an end
  in a room has both ends from the planner, an arrival-only end with
  `"arrivalOnly": true` and no `volume`. The surface end of a `Custom` entrance
  is kept as it stands; when it is missing, the sync stops with an error that
  says to write it by hand, and names the room's end that it would write.
- What does not come from maps stays as it is: the surface places, the bounds,
  the spawn, and every other field. An existing place or transition keeps its
  position and a transition the order of its two ends; a new one is appended, a
  new transition with its end outside the room first, of two rooms the lower
  place id first. A place or a transition whose map or opening is gone is
  removed, and the Console logs each removal.
- It writes the file in its own form with `UndergroundRoomJson`, which keeps
  every key in its order and every number that does not change as written:
  two spaces of indentation per level, every object and every non-empty array
  on lines of their own, an empty array as `[]`, the line ends and the file's
  end as they were, and every number it writes with at most four decimals,
  `.0` when it is whole, and never `-0.0`. So a sync with nothing to change
  leaves the file byte for byte, and it writes nothing when the text is
  unchanged.
- It stops with an error that names the values that would work: a room south
  of `undergroundStartZ` or outside the World's bounds, with the bounds it
  needs; two rooms nearer than 200 m, with both and the distance; a room's id
  that is a surface place's; and an entrance outside every surface place, with
  the surface places' bounds. When the result would fail
  `WorldManifestValidator`, it writes nothing and gives the validator's
  message.

### What The Room Builder Builds

`UndergroundRoomAssets` exports each finished group to
`Assets/Prefabs/UndergroundRooms/<Scene>/<Group>.prefab`. The rebuild
synchronizes the [Addressables entries](UNITY_CLIENT_ARCHITECTURE.md#content-loading-with-addressables)
and removes obsolete prefabs in that scene's generated folder. Keep hand-made
assets elsewhere. The saved scene keeps the surface entrances, bounds,
atmospheres, click areas and room addresses. To inspect the full geometry
outside Play Mode, open the generated prefab. The collision bake and scene
checks attach the prefabs temporarily under `Environment` so they see the
same transforms and source paths. Commit the prefabs, their metadata,
Addressables changes and generated terrain assets with the scene.

The builder reads the map and the kit, `art/UndergroundKits/<kit>` as Unity
imported it, and builds the room in its group below `Environment`, whose
origin is the place's south-west corner at the World's ground height:

- A copy of the kit's piece for every piece of the
  [layout](../content/README.md#the-layout), `<Piece>_<index>`, at its place
  and turn: the walls, diagonal walls, posts, partitions, arches, gate leaves,
  stair cells, curbs, bridges, the stairs, frames, and shafts, and the pieces of
  the map, each with the kit's meshes, colliders, and light.
- A wall beside a ramp, a piece with a `Slope`, leans with the ramp: the
  builder shears every mesh of the copy upright, `y + k x` in the piece's own
  frame with `k` its slope per meter, so its ends keep the kit's profile and
  meet the next wall's ends at their heights, and its texture coordinates
  stay. One sheared mesh asset per source mesh and slope,
  `M_<Scene>_<Group>Sheared_<Mesh>_<Rise|Fall><centimeters>`, lies in the
  World's terrain folder beside the merged meshes and is shared by every wall
  that leans by it; an asset that no wall uses any more is deleted. A box
  collider of the copy keeps its footprint and grows to reach from its low
  end's bottom to its high end's top. So a kit's wall that leans must have both
  ends alike and its origin at the middle of its length, as every rock wall of
  the cave kit does.
- A `RoomCutaway` on the group with the layout's footprint and every piece that
  the kit cuts: an outer wall with the point on its back face and its normal out
  of the room, turned into the room's space, and any other piece with the
  pieces it joins. A lining below a chasm's floor or below a wall beside water
  moves below the cut root of its lined wall, keeping its place, so it is cut
  with that wall and nothing of it stays standing over the chasm or the water
  when the wall is cut. A post's linings are the end of the linings of the
  first lined wall that the post joins, so they move below that wall's cut
  root, not the post's: when a cut of another wall at the corner hides the
  post, the standing wall keeps its linings' end and no slot opens beside it.
  The
  kit's `UndergroundKitPiece` leaves the scene. So the wall nearest the camera and
  every piece in the camera's way are cut down to their base, as **The rooms**
  under [Building Cutaway](UNITY_CLIENT_ARCHITECTURE.md#building-cutaway)
  describes.
- The floor: one mesh per chunk of the kit's chunk size, 2 by 2 cells for the
  masonry kit and 4 by 4 for the cave kit, that the merge below joins with its
  neighbors. It draws every
  flat cell as a quad, the bed below every bridge over water as a quad at the
  bed's level, every ramp cell as its slope, the open half of every
  half cell, and, for a kit with a floor margin, the strip that reaches in
  under every wall, all with the kit floor's base texture, and every ledge, the
  upright face between two floors of different heights or below a bridge's
  end, in the material of the kit wall's base, drawn on its side toward the
  lower floor or the bridge only and without a collider, its texture running on across cells and chunks at the scale
  of the kit's own pieces; it receives shadows and casts none. Below the flat
  cells, the half
  cells, and the beds below bridges over water stand box colliders, one per
  run of cells of one level along a row, a bed counted at its own level,
  `<Group>FloorBox_<column>_<z>` with the run's first column and its row
  counted from the south, from the cells' top down to 0.5 m below the room's
  lowest floor; a half cell's box is the whole cell, since the diagonal wall's
  collider closes its rock half. A run of ramp cells has a tilted box,
  `<Group>Ramp_<column>_<z>`, its top face the slope, over an upright box,
  `<Group>RampBox_<column>_<z>`, down to below the lowest floor. Stair cells,
  a stair down, chasm cells, and the decks of all bridges have none: their
  pieces collide.
- Meadow Rift, the quarry mine and the waterside cave use
  [roundCorners](../content/README.md#underground-room-maps). A single pass over the grid turns
  eligible bends into the same half cells as authored diagonals before
  validation, layout, floor shading and collision baking.
- On level ground, straight and diagonal rock walls share a ridge. Each
  wall samples one of four heights at each end in room space. Neighbors
  meet at the same crest, even around a bend. The builder varies the rock
  between the ends in 16 profiles. The wall's upper part and its rock are one
  mesh, `<Upper mesh>_<profile>` in `Assets/Art/Terrain/CaveRelief`, which
  every cave shares, so the cut hides both with one renderer.
  Deep banks keep the curb collider and
  submerged face, with irregular shelves in place of its top stones. Ledge
  lips share the rock submesh. A ramp that crosses a water surface has
  8 by 8 visual subdivisions with up to 4 cm of variation near the
  waterline. The edges and center stay on the collision plane. The water
  mesh, ramp boxes and movement rules are unchanged.
- `CaveFloorShading` makes a linear detail texture and a Lit material
  `M_<Scene>_<Group>Ground` beside each cave's merged meshes. Wall and rim
  segments darken the ground, wet cells tint the adjacent bank and mineral
  variation continues across chunks. All of this is built in the Editor.
- A lid over the cut rock of a cave, so that rock whose wall is cut looks like
  rock and only a chasm looks like a hole. `CaveRockCap` lays it over every solid
  cell within `Reach`, 6 m, of a wall and over the rock half of the half cells,
  also beyond the map's edge. Its edge lies in the middle of the walls' bases,
  0.2 m above their feet and below their tops, so it never shows, and between
  them it runs level or slopes from one wall's height to the next with a little
  roughness. `CaveFloorShading` makes its material, `M_<Scene>_<Group>RockCap`:
  the kit's dark rock at 0.55 of its tone beside a wall, darker than the floor
  there, fading to black at `Reach`. The lid is always drawn, since the walls hide it
  while they stand. It has no collider and casts no shadow, so walking, clicks,
  and the collision are the same with it. A masonry room has none.
- Foundations, boxes without colliders, black in the
  masonry kit and of the dark rock in the cave kit, where the rough stones let
  them show in places, below every wall, diagonal wall, frame, and shaft that
  stands above the room's lowest floor, in the wall's thickness from that floor up to the wall,
  so nothing shows below a raised part. Below a wall that leans beside a ramp
  the box leans with it, its top along the wall's foot. A wall on a chasm's
  edge or beside water gets one more instead, from the lowest floor up to its
  lowest lining's foot, each lining 2.3 m below the piece above it,
  `ChasmLiningDrop`, when that foot lies above the lowest floor, so the rock
  below a high chasm or a high body of water shows no gap.
- Below every run of chasm cells and bridge cells over a chasm along a row, a black collidable
  `Void` box, `<Group>ChasmBottom_<column>_<z>`, 0.2 m thick with its top 2 m
  below the chasm's level, where the curbs' rock ends, grown on every side by
  half the kit's floor margin and wall thickness together, 0.4 m for the cave
  kit, so it ends inside the walls' bodies, short of their back faces, and
  never shows behind a wall. The walls on a chasm's edges reach down to it as
  their linings. A bridge's ends have no curb, so the floor's ledges close the
  rock there, facing the bridge, from its level down to the bottom: under the
  floor's edge toward the bridge, and where a curb ends at the bridge, from the
  floor's edge out to the curb's rock face, `CurbDepth`, 0.4 m, into the
  chasm, as [The Layout](../content/README.md#the-layout) gives them. A
  `MovementBarrier`, `<Group>ChasmBarrier_<column>_<z>`, closes every chasm
  cell for walking, from the bottom up to the room's containment height, so
  nobody ever stands on that bottom. A
  bridge over water has no such box: the ledges at its ends reach down to its
  bed, the river's floor below it.
- For a stair up, three undrawn panels that collide, 2.2 m high above the
  flight's top, each a box collider with a `OneSidedWall` and no renderer, from
  `DevelopmentWorldBuilder.UndrawnOneSidedBox`: one 0.2 m thick behind its
  highest step and one on each cheek along its four highest steps, so nobody
  and no Mob steps off the stair, and nothing black stands over the stair in
  the camera's view. For a stair down, five black collidable `Void` boxes
  0.2 m thick, around its well below the floor's colliders and under its steps,
  so nobody leaves the steps and nothing shows the room's underside. Each box's
  face toward the well lies `StairDownVoidGap`, 0.02 m, behind the kit's face in
  that plane, the well's sides and far end, the flight's near end, and the
  bottom, so the black never flickers through the stone. Each
  stair's dark is the group `<Piece>_<index>Dark` at the stair's place. A frame
  or a shaft brings its black niche in the kit's piece.
- A movement barrier above every wall, diagonal wall, frame, and shaft whose
  collider ends below the room's containment height, the room's highest floor,
  a ramp's high end included, plus the kit's `WallHeight`, 2.5 m:
  `<Group>Barrier_<Piece>_<index>`, an object without a collider at the
  barrier's center and turned with its piece, whose `MovementBarrier` box
  reaches from the top of the piece's collider, a leaning wall's high end, up
  to the containment height, along the piece, 2 m or a diagonal's 2.83 m, and
  the kit's `WallThickness` deep behind the piece's line. The bake reads it as
  a box for character movement alone, so no walker steps from a high floor onto
  a low wall's top and falls behind it, while the camera, the pointer, and
  combat's line of sight pass it and a click passes it from every side. A room
  whose floor lies at one level has none, and a stair up none, since its flight
  rises behind its edge.
- The merged meshes, `<Group>Merged_<x>_<z>_<n>`, which draw all of the above
  that a cut never hides: the bases of the walls, the curbs, banks, props,
  stairs, floor, foundations, black boxes, and the lid. `UndergroundRoomMerge`
  runs last and joins them per 16 m square of the room and by how they are
  shadowed, into one mesh asset each, `M_<Scene>_<Group>Merged_<x>_<z>_<n>` in
  the World's terrain folder, `Assets/Art/Terrain/<Scene>`, with one submesh
  per material. A square that more than three lights reach is halved until the
  [light rule](#underground-room-authoring) holds, so the light stays the same.
  The joined pieces keep their objects for their colliders and lights, and an
  object that holds nothing more is gone. The part of a piece below its cut
  root, water, and anything with a script stay apart. A mesh asset that the
  room no longer draws is deleted. The meshes hold a copy of the kit's shapes,
  so a kit whose model changed needs a rebuild of the Worlds that use it;
  `UndergroundRoomSceneTests` fails until then.
- The opening of each stair, frame, and shaft, named with `NameOpening`:
  `StairsUp` with the bounds of the stair's piece, `StairsDown` with the
  bounds of the stair's piece and its dark, and `PassageExit` for a frame or `LadderUp` for a shaft with the bounds of its
  piece, each raised by `OpeningAreaClearance` as its click area.
- For every opening and drop with a surface, the entrance of the library that
  it names, in the open look or, for an opening whose way is `out`, the closed
  look, in its group `<Transition>Entrance` below `Environment`, as
  [The Entrance Library](#the-entrance-library) describes. A `Custom` entrance
  and an opening that leads to another room build nothing there. A drop builds
  nothing in the room: its end there is arrival only and stays without an
  opening.
- The water of the layout: one object per body, `<Group>Water_<Body>` with the
  body's id in the room in Pascal case, at the body's surface, with a
  `WaterBody` of its id in the World and its kind, and its surface in a mesh
  asset `M_<Scene>_<Group>Water_<Body>` beside the merged meshes, drawn with
  `M_Water` without shadows and without a collider. For every waterfall an
  object `<Group>Waterfall_<River>` at the group's origin with the column of
  the falling water, `M_<Scene>_<Group>Waterfall_<River>`, drawn with
  `M_Water_Waterfall`, and its spray, the boil, the mist, and the splash, all
  built by the World Builder's waterfall code from the layout's fall. For
  every `Spout` the same in an object `<Group>Spout_<c>_<r>`, named by the
  Spout's column and row, with its column in
  `M_<Scene>_<Group>Spout_<c>_<r>`, from the wall's line over the lip down to
  the body; it lies in the group and not below the Spout's piece, so it stays
  in view when the cutaway cuts the wall. The
  rebuild keeps the water bodies out of static batching and the water and the
  falling water out of occlusion, as [Water Authoring](#water-authoring)
  requires, and the bake reads the bodies as any water below the collision
  root.

Before it builds, the builder requires `world.json` to hold every place and
every end that the planner gives the maps; an end that is missing or differs
stops the rebuild with `world.json has no end of the transition ...` or `the
end of the transition ... in world.json differs from the map's,` with the end
that the map gives, both ending with the advice to run Sync Rooms To Manifest.
The builder stops the rebuild with every error it finds, each naming the map's
file: the map's own errors and those against the manifest, as
[Validation](../content/README.md#validation) lists, after `is no valid room
map:`; a piece that the kit lacks, `the kit <kit> has no piece <piece> for
column <c>, row <r>.`; a kit that places one mesh in two ways in its leaning
walls, `the kit <kit> places the mesh <mesh> in two ways, so its sheared copy
cannot be shared.`, or a box collider of a leaning wall that is not upright,
`<collider> is not upright in its piece, so it cannot lean.`; a cut piece that
joins a piece the kit does not cut, or a `RoomCutaway` that does not validate;
and `breaks the light rule:` with every renderer that more than three lights
reach and those lights. A kit without a model, without its `Floor` or `Wall`
piece, or a missing terrain folder stops it too.

### Water In A Room

Water in a room follows the rules of the water on the surface: it is waded
from 0.5 m deep at 60 % speed, stops a walk where it is deeper than 1.2 m, and
is baked with its deep water edges, as [Water Authoring](#water-authoring)
describes. Only its surface is new: the map draws it, and the layout derives
the rest, as [Water](../content/README.md#water) gives it. Only the cave kit
holds water, since a room needs ramps to lead out of it and a curb for a
bank beside deep water. To add water to a room:

1. Give the room's map a `water` layer of the shape of `rows` and a body in
   `waterBodies` for every letter of it: a `Lake`, or a `River` that names the
   body it flows into. Mark the cells the water lies on, flat cells without a
   piece and ramp cells, and give each body an id of lowercase letters and
   digits in parts joined by single dashes, such as `upper-pond`, and the
   height of its surface.
2. Shape the depths with the levels below the surface: the water on a cell is
   the surface minus the cell's floor. A ford is a sill of flat cells less than
   1.2 m below the surface, with ramp cells down to it; a beach is ramp cells
   that rise out of the water; deep water lies 1.2 m or more below. Let the
   floor beside the water lie at least 0.3 m above the surface, as a bank: no
   dry floor lies lower, so the water stays in and no baked deep water edge
   stands on the floor beside it.
3. Give every floor and every water a way out: from every cell a walk that
   keeps its level, follows a ramp, or goes down reaches an opening, since a
   character steps up at most 0.35 m, less than a level. So a floor below a
   ledge needs a ramp or a neighbor at its own level or lower, also where only a
   fall leads down to it. In the water the walk never steps from shallower water into
   water 1.2 m deep, since the baked deep water edges stop a walker there and
   let only one already that deep walk on. Deep water is left up a ramp to the
   floor, and shallow water beside it, such as a shelf or a river's sill, needs
   a way out of its own, since a walker in it cannot step down into the deep
   water. A map with a place that would trap a walker fails with an error that
   names the cell.
4. Let a river flow into a body at its own level, a junction, or fall at least
   0.3 m into a lower one over one straight run of edges, its waterfall's lip.
   The higher the fall, the further out from the lip its water lands, and it
   lands on a cell of the lower body. Two bodies that touch only at a corner
   lie at the same surface or at least 0.3 m apart.
5. To cross water dry, put a bridge over it: a `=` or `|` cell in `rows`,
   marked with the body's letter in `water`, between two flat cells of that
   body at one level, its bed, and with a floor at the bridge's level at each
   end. Keep the bridge's structure clear of the surface: its deck lies at
   least 0.46 m above the water in the cave kit, how far its beams hang below
   the deck, so neither the beams nor the deck stand in the water. The water
   runs on below the bridge, but water below a low bridge is closed to a
   walker in it: a walker in the water passes below only where the deck's
   underside, 0.2 m below the deck, lies at least 2 m, a character's height,
   above the bed. Over a bed at 0 a bridge with its deck at 2.5 lets a walker
   through, so lift the bridge a level above a floor at 2 on raised ends that
   ramps reach, as the waterside cave's does; behind a lower one, the water
   needs a way out of its own, or the map fails with an error that names the
   bridge and its headroom.
6. To bring water in through a wall or take it out through one, draw a water
   wall: a new letter in `water` on the rock cell beside one flat cell of the
   body, neither a ramp nor below a bridge, and an entry in `waterWalls` with
   that `mark`, the `piece`, `Spout` or `Outlet`, and the `body`, as
   [Water Through A Wall](../content/README.md#water-through-a-wall) describes.
   The kit's piece then stands in that wall at the bank level, in the variant
   of the wall it replaces, so the rock runs on through it. A `Spout`'s
   water falls from its lip 1.9 m above the wall's foot onto the body, so give
   the body the cell in front of it. A body has at most one `Outlet`: a lake
   flows toward it, and a river ends in it when its `to` names the Outlet's
   mark instead of a body. Only the cave kit has the two pieces. The waterside
   cave's map draws one of each, as
   [The Waterside Cave](#the-waterside-cave) shows.
7. Rebuild and bake. The builder builds every body, every waterfall, and the
   falling water of every `Spout`, the
   layout puts the kit's `Curb` on every bank beside deep water, so a walk on
   the bank stops there, as on a chasm's rim, and the bake reads the water. A
   floor that lies higher beside a bank, such as a bridge's raised end, is a
   ledge from which a walk can land in the water, as
   [water rule 8](../content/README.md#validation) says.

A map that breaks a rule stops the rebuild with the
[water rules'](../content/README.md#validation) errors, each naming the body
and the cell. The surface's water carves its beds into a terrain; a room's
floor is its bed, and the room's floor colliders lie below the water, never
over it, so the water counts. Below a bridge the bed has its floor and its
collider as a flat cell, and the bridge's deck lies above the water.

### The Rules Of Every Room

The rules of every underground room:

- The floor's top is at 0 above the World's ground height, a raised cell's 0.5 m
  higher per level. The outer walls stand in the rock cells around the room,
  inside the place's rectangle, so nothing collides outside its place. The
  room has no ceiling.
- A stair that leads up to a transition rises out of the room through its
  wall, with the rises and treads of a building's staircase, up to the walls'
  height, and holds the transition's volume on its two highest treads, across
  the flight's width, higher than the foot can reach from the floor. The
  masonry kit's `StairUp` has eight steps of 0.3125 m rise and 0.5 m tread
  between two cheeks 0.4 m thick, so its volume holds the tops at 2.1875 m and
  2.5 m; it ends on the place's edge, where its end panel stands.
- A stair that leads down to a transition is a well in the floor, entered from
  one end, with the rises of a building's staircase descending from the floor.
  Its volume covers the three lowest steps across the well's width and holds
  their tops, so the ground under its middle, where the client's "go down"
  walks, lies inside it from every side of the arrival, and a body on the step
  above the lowest, which still rests on that edge, stands in it too. The
  masonry kit's `StairDown` is a well 1.4 m wide and 3.7 m long
  inside a curb higher than a step on every side but the entry, with eight
  steps of 0.3125 m rise and 0.4625 m tread, the lowest's top 2.5 m below the
  floor. The route planner walks down it like any staircase.
- A frame or a shaft that leads to a transition is an opening in the wall's
  line with a black niche behind it. Its volume lies on the niche's floor,
  across the opening and from the wall's line to the niche's back, and holds
  the floor and the opening's height above it. The cave kit's `Frame` and
  `Shaft` have an opening 1.4 m wide and 2.1 m high and a niche 1.2 m deep. A
  wall in line beside it passes without a post, so the opening keeps its full
  width.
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
- A hatch or a pit on the surface is a `Void` decal that does not collide, with
  its volume inset 0.3 m from its edges, and a curb higher than a step on every
  side but the one that faces its arrival, so a character steps onto it from
  that side only. An entrance in its closed look has no volume and something
  that collides across its way in. The builder builds every entrance of the
  library that a map names, as above.
- Every opening names its look and its click area with
  `DevelopmentWorldBuilder.NameOpening`, where its pieces are built, or, at an
  arrival-only end, with `NameArrivalOpening` by transition and end: an
  axis-aligned box in world space around everything the player sees as the
  opening, which the client's menu answers in, as
  [Places And Transitions](UNITY_CLIENT_ARCHITECTURE.md#places-and-transitions)
  describes. Derive it from the constants and rectangles of the pieces, or from
  the bounds of their renderers, and reach `OpeningAreaClearance`, 0.1 m, above
  their top. A hatch's or a pit's area is its square with the curb around it,
  which holds the sill, the ladder's top, or the closed lid, from 0.1 m below
  the floor; a stair up's is the
  whole stair with its cheeks and the black
  panels it ends in, from the front of its first step to the place's edge and
  from the floor, because a pointer on the stair's upper part ends on a panel as
  often as on a step; a stair down's is the well with its curbs and its black
  sides, from its black bottom; a frame's or a shaft's in a room is its piece;
  a mouth on the surface is its panel, cheeks, posts, lintel, floor, and the
  closed look's boards, from 0.1 m below the floor. The area holds the
  middle of its end's volume seen from above, and no two areas
  overlap.
- Keep the ways free: nothing but the room's walls and the opening stands within
  1.5 m of an arrival, and a lane at least 1.5 m wide stays free between a
  stair's foot, every gateway, and a stair down's entry. A gateway is at least
  1.5 m wide, as a building's door, and a raised part is reached by stair or
  ramp cells whose edge beside them is higher than a step. Furniture that
  collides is higher than a step, so nobody climbs onto it.
- A chasm is lined by curbs higher than a step on its rims wherever its bridge
  is not, and its bridge has rails as high on both sides. It is closed for
  walking from its bottom up, so a higher floor may lie beside its rim.
- Nobody gets stuck: from every floor, dry or under water, a walk that keeps its
  level, follows a slope, or goes down leads to an opening, as rule 14 of the
  [map](../content/README.md#validation) checks.
- Water lies at least 0.3 m below every dry floor beside it, no piece stands
  in it, a bank beside deep water has the same curb as a chasm's rim, and the
  way out of the water never steps from shallower water into deep water, as
  [Water In A Room](#water-in-a-room) describes. A bridge over water keeps its
  structure clear of the surface, and the water below a bridge whose deck
  leaves less than a walker's height above the bed is closed to a walker in
  it.
- Every actor stands on a flat patch of floor at the height of its cell's
  level, and every spawn and patrol point of an aggressive Mob lies at least
  20 m from every arrival of its place, so nobody arrives into a fight.
- Light a room with the lights of its kit: realtime point lights without
  shadows or a cookie, which the import makes from the export record, in
  holders that stand free, such as a torch on an iron stand, since what hangs
  on an outer wall is cut with the wall or hangs in the air wherever the wall
  is not drawn. A light without shadows shines through walls and floors, and
  URP draws at most four additional lights per object, so at most three of a
  room's lights may reach any lit piece of it: a light reaches a piece when the
  sphere of its range meets the piece's bounds. The fourth light on a piece is
  the player's own, which
  [the client](UNITY_CLIENT_ARCHITECTURE.md#places-and-transitions) adds
  underground. Place the lights so the rule holds; `UndergroundRoomBuilder`
  checks it for every room, and the Unity tests check it in the scene. The
  unlit void, the water, the falling water, and its spray take no light of
  the room and do not count. The scene keeps exactly one directional light,
  the sun.
- Name every object the builder adds to a room with the room's group name or
  prefix, such as `KeepCellarUpperFloor_0_0`, or below a group of the piece it
  belongs to, such as `StairUp_<index>Dark/EndPanel`, never `Ground` or a
  boundary wall's name, which the tests read as the surface's.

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

Open `MMORPG > Tools > World Builder` with the scene to edit active in Edit
Mode. Choose a tab and tool, then `Paint in Scene` or `Place in Scene`. Aim at
the surface in the Scene view and click or drag. Alt leaves the mouse free for
navigation. `Repeat` keeps the tool active. Esc ends placement and selects the
last scene object. Ctrl+Z undoes one click or a whole drag.

The pointer picks visible upward-facing colliders in the active scene and
skips triggers. Use `Grid` to snap X and Z in meters and `Surface offset` to
raise or sink props and water. Grid snaps and rows follow hills even when
the terrain rises above the picked points. For a known location, expand
`Exact position`, enter world coordinates or choose `Use Scene pivot`, then
click `Place at XYZ`.
This bypasses picking, grid and offset. A tile always snaps to the tile grid.

### Underground

In a saved development World scene, select `Underground`. Open a Cave map
from the list or choose `New cave`. The other tabs leave the draft in memory.
If the active World changes, return to its scene to finish or discard the draft.

1. For a new room, accept the next free ID or enter a name like
   `forest-cave`. Choose width and depth in 2 m cells (12 to 128 per side,
   limited by the World width). Pick `Mouth` for a passage or `Hatch` for
   a ladder and set the direction the player should face on the surface.
2. Click `Place entrance in Scene`, then click visible flat ground at the
   World's ground height. The arrow points out and the circle marks the
   arrival. Use clear space away from spawn and other openings. A starter
   chamber opens in plan view. The editor finds room in the underground area
   with the required spacing. It can extend the northern World bound on
   apply. The surface keeps its bounds.
3. Drag `Carve` to open a passage or `Fill` to put rock back. Start on
   a floor to carry its height. Set the brush diameter, toggle `Grid` and
   use `Organic corners` to infer diagonal edges while keeping simple
   floor and rock marks. The [cave brushes](#cave-brushes) edit terrain
   inside the room. Gold marks entrances. The rim, landings and authored
   pieces are protected. Use the [map file](../content/README.md#underground-room-maps)
   for masonry, custom waterways, bridges, pieces and links between rooms.
4. Use `Preview` and Alt to orbit the layout. This shows elevations, ramps,
   water, chasms and walls before the detailed rock meshes are built.
   Select any brush to edit. `Surface` or Esc restores the previous Scene view.
5. Under `Surface entrances`, use `Locate` to visit an entrance.
   `Move` keeps its direction unless you change `Surface facing` after
   choosing Move. Pick the new surface point. For `Add entrance`, choose
   a type and direction, click rock beside one straight dry floor edge,
   then click the surface. Both ends belong to the same map. The tool picks a
   transition id that no other way of the World uses. An undo that takes back
   the entrance you are moving ends the move.
6. Ctrl+Z and Redo work per drag or entrance edit until apply. Correct any
   validation message or undo the last change. `Discard` drops the draft.
   Save unrelated scene edits first. `Apply room` saves the map and builds
   the changed room, updating the room list, manifest, surface, scene and
   bundle entries as needed. A surface move alone skips the interior build. If
   the file changed outside the tool while it was open, reload it before
   applying. A map that changed since its room was built says so beside its
   name, and `Apply room` then builds it without an edit in the tool. When the
   build fails, for example on the light rule, every file and the scene stay as
   they were and the draft is kept.
7. Use `Apply + Bake` after the last edit, or use `Bake Collision` once
   for the active scene. Rebuild the local server with the updated collision
   before playing. Commit the map and generated outputs together.

#### Cave brushes

Use the same diameter slider and drag in the Scene view for all brushes.
The label under the pointer shows the cell and height in meters, or the
water surface and body name. White arrows point uphill.

| Tool | How to use it |
| --- | --- |
| Height | `Raise` and `Lower` change dry floor by 0.5 m once per drag, including below the starting height. Drag `Level` from the height to copy. It can flatten dry ramps. |
| Height > Ramp | Paint the lower edge of a 0.5 or 1 m step with flat floor behind it. The ramp faces uphill automatically. A wide brush can make several parallel ramps. Build taller climbs in stages. |
| Water > Paint pond | Drag on flat floor to make a wading pond. The brush lowers the bed by 1 m and makes a ramp back to dry land. A single click needs a second cell for the ramp. Leave a straight shore with a clear landing. Start on a pond to extend it at its bank height. |
| Water > Drain | Paint over a pond to restore its original floor. A single isolated wet cell left by draining is restored too. |
| Chasm | `Cut` opens a gap in level floor and adds a curb at the edge on build. `Restore` brings back the floor at its previous height. Keep a route between entrances. |

Ponds that join become one lake. Splitting one gives the largest part the
old ID and other parts new IDs. Check references before joining or draining
a named pond. The tool leaves rivers, water walls, bridges and custom lakes
to the [map workflow](../content/README.md#water). Keep ponds clear of
chasms. An invalid layout blocks apply until you correct it or undo. A floor
lowered with `Height` that a character could fall onto but not leave is such an
error: give it a ramp, or lower the floor beside it as well.

### Placement

- **Terrain**. In a saved scene choose `Tile` to lay a 128 m square of grass
  at `Ground Y` with a sand bed layer. Centers are multiples of 128 m. Each
  tile has a separate terrain asset below `Assets/Art/Worlds/<scene>`, one
  height sample per meter, 16 m of room below ground and 48 m above. Tiles
  reject overlap with other Unity terrains. Use empty ground and check for
  existing floors or other colliders. Undo removes the tile object and keeps
  the asset for redo. Adding tiles leaves the World's playable bounds alone.
  Use `Raise`, `Lower` or `Level` on Unity Terrain, including the highlands and
  waterside of Development World 2. Box and mesh floors keep their geometry.
  Release to apply one editable stroke across all tiles it reaches. Hardness
  sets the fraction of the radius at full strength. Level uses the first
  point's height. A crossing within a single stroke counts once. Separate
  strokes apply in hierarchy order before the water carves its beds.
- **Water**. Place a `Lake`, `River` or `Sea` at the intended surface height.
  Each gets a unique body id, such as `lake-2`, the water material and the
  static flags of water, without `Batching Static` and `Occluder Static`.
  `Waterfall from the selected river` sends its last point into the highest
  water below it. For existing terrain, select it, choose `Let water shape the
  selected terrain` and set the bed layer on `World Builder Terrain`.
- **Vegetation**. Paint [grass and flowers](#painting-vegetation) on the
  ground. Each drag changes the scene without changing collision or spawns.
- **Props**. Place a greybox `Tree`, `Rock` or `Crate`, or choose a `Prefab`
  or model from the Project window to place linked instances. Set yaw, scale
  and spacing. Drag a row to preview its positions and release to place them.
  Check prefab colliders against the [bake rules](#rebuild-and-bake-workflow).
  For a tree or vein the player can gather from, use `Spawns > Node`.
- **Spawns**. Open a registered World scene. Choose `Node`, `NPC` or `Mob`,
  an actor and a point, group or area, or choose `Patrol` to start a path.
  Each click adds an unsaved entry to that World's
  [Spawn Authoring](../content/README.md#spawn-authoring) window. Review its
  id, markers and settings there. Use `Save + Compile` before baking.
  `Player` previews a change to the authoritative spawn in `world.json`.
  Confirming writes the file immediately and moves `Gameplay/PlayerSpawn`.
  Unity Undo cannot revert that file. Save the scene to keep the marker in
  sync. To reverse the change, place the start at its old position and yaw.

The window creates marked `Landscape`, `Water`, `Vegetation` and `Props` groups
under the collision root or at scene level when there is no root. Keep them
directly under `Environment` in the development Worlds. A full environment
rebuild keeps these groups and reapplies their strokes. It replaces the
generated objects, including edits to their components. Check references from
hand-built objects to generated ones again after that rebuild.

Search `Find shapes and props` and choose a result to select and frame it.
`Problems` links to the object to fix. `Rebuild` reapplies the scene's terrain
and water shapes. Use `Validate`, save the scene and changed assets, then use
`Bake Collision` for the open World as in
[Rebuild And Bake Workflow](#rebuild-and-bake-workflow).

### Painting Vegetation

Choose `Vegetation > Mixed` to paint both grass and flowers, or `Grass` or
`Flowers` to change just one. Start with `Meadow`. A preset sets height, width,
densities and leaf tint. Use `Flower type > Wildflowers` for a mix or pick
Daisy, Buttercup, Violet or Cornflower. A single species leaves other species
in place. To replace a mix, erase the flowers with Wildflowers first.

For a lawn, choose `Grass` and the `Lawn` preset. This keeps existing flowers.
In `Mixed`, Lawn starts with zero flower density and clears matching blooms.
The preset uses 12 cm grass with shorter, finer blades between clumps. Reduce
`Short fill %` for more open ground. At 100% grass and 100% fill the brush
can plant five times as many grass clumps as it can with fill off. Lowering
`Grass %` thins both sizes. Switching presets resets short fill.

1. Set `Grass %` and `Flowers %` independently. They set target densities.
   Painting the same stroke twice leaves it unchanged. Raise a value to fill
   gaps or lower it to thin out the patch. Surviving roots stay put.
2. Set `Height (cm)` down to 3 cm and `Width (mm)` down to 4 mm.
   `Variation %` narrows some blades and varies height and leaf color. `Wind` controls
   the breeze. Passing characters can still bend the plants.
3. Choose `Paint in Scene`. The outer circle shows the radius. `Hardness %`
   sets the inner circle where the brush affects every eligible sample.
   Drag and release to paint. Choose `Erase` or hold Shift as you begin a drag
   to remove just the chosen layer and flower selection. Undo covers the drag.
4. Save the scene. The brush manages the patches under `Vegetation`. Roots
   use world coordinates with one main grass slot, four optional short grass
   slots and one flower slot per ground cell.
   Use the brush to move a planting. Stacked floors share the same slots.
   `Rebuild` adjusts the height of roots on sculpted Unity Terrain. Repaint
   after moving a mesh surface or changing a road, water body or ground tint.

The brush projects onto upward-facing colliders. `Avoid water` checks the
built water surface at rest. `Avoid roads` checks paths and paving in the
Painted Ground mask and the builder's box decals directly under `Roads`.
These filters protect existing plants when thinning too. Erasing ignores
them. `Follow ground tint` blends the Painted Ground material's grass tint
into the leaf color at paint time. Elsewhere the brush uses its leaf tint.

### Scripted edits

Editor scripts can call the same placement methods in `Mmorpg.Client.Editor`.
For example, in a saved scene with empty ground at the origin, the following
adds a tile, a grassy ridge and a tree beside it.

```csharp
var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
WorldBuilderCreate.AddTile(scene, Vector3.zero);
var ridge = new[] { new Vector3(-12, 0, 0), new Vector3(12, 0, 0) };
WorldBuilderCreate.AddStroke(scene, ridge, radius: 6, height: 3);
WorldBuilderCreate.AddProp(scene, WorldProp.Tree, new Vector3(0, 0, 9));
WorldBuilderCreate.PaintVegetation(scene, ridge, new VegetationBrush { width = 0.032f });
var issues = WorldBuilder.Validate(scene);
```

Use `AddLake`, `AddRiver`, `AddSea` or `AddWaterfall` for water. Change shape
values through `SerializedObject` and call `WorldBuilder.Rebuild(scene)` after
editing. In a registered World, `WorldBuilderSpawns.PlaceActor` takes the
scene, entry kind, actor id, world position and yaw. It uses the same unsaved
edits as the window. `SetPlayerStart` requires a confirmation callback.

### Shapes

The Editor turns scene components into terrain heights, layers and water
meshes for the game and collision bake. Edit a selected shape with the Scene
view handles and Inspector.

| Shape | In the Scene view | Values |
| --- | --- | --- |
| `TerrainStroke` | Drag a point, Shift+click a segment to add a point or Ctrl+click a point to remove it. Move the whole object to move the stroke | Radius, hardness and a signed height in meters, or Level at the object's Y. Disable or delete a stroke to remove its effect |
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
water, to the ground around over the shape's bank width. Water never raises
the ground, so water above it leaves it as it is. Each cell of the
terrain's layer map takes the bed layer by the share of the cell that lies on a
bed or a bank, so the bed blends into the ground around it.

The World Builder remembers the ground and the layers it changed in a hidden
part of the terrain data asset, which builds leave out, so this record is saved,
moved, and copied together with the terrain and never out of step with it. It
remembers the layer weights by terrain layer, so adding, removing, or moving a
terrain layer keeps them. Moving or removing a stroke or water gives the ground
back. Changes in Unity's own terrain tools become the new base for strokes
and water. Removing `WorldBuilderTerrain`, choosing `Give The Ground Back`
or undoing its addition restores the ground under the water and keeps the
strokes. Undoing removal lets water shape it again. Disabling the component
freezes both water carving and strokes on that terrain. Terrain data that another
terrain uses too, such as after a terrain object is duplicated, which keeps its
terrain data, is never shaped or given back, since each terrain would carve it
at its own place; give each terrain terrain data of its own. Terrains side by
side all reach a bed that ends at the edge they share, so they meet level there.

The water meshes and the terrains are assets, which a scene's `Don't Save` does
not take back along with the scene's own changes. So the World Builder notes
each scene whose water or terrain a rebuild changed until the scene is saved, in
the Editor's preferences, which a compile, Play Mode, and a restart keep. A
moment after a noted scene closes without being saved, the World Builder
rebuilds its terrain and water from the saved scene, opening the scene beside the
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
  river with one point, shows nothing until it is. A disabled water shape builds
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

Validation blocks baking for a stroke with invalid settings or shared terrain
data. It warns if no terrain is in reach or terrain shaping is disabled.
It also checks the water and scene assets.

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
  supported; a cave is an open-topped room of the underground area instead,
  whose map gives its water, as [Water In A Room](#water-in-a-room) describes.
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
`development-world-2` with 174 chunks, at the revisions the bake reported, and
every layout test passes. The compiler exits with code 1 when a World's
collision source and its generated data differ. Then run the Unity tests as
[Run The Unity Tests](LOCAL_DEVELOPMENT.md#run-the-unity-tests) describes.
