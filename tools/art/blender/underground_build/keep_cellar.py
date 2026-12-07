"""Builds the two rooms of the keep's cellar: the store room below the keep and the crypt below it.

Run it from the repository root on a room's file, which it fills and saves:
  & $env:BLENDER_PATH --background --factory-startup art/Underground/KeepCellarUpper/KeepCellarUpper.blend `
      --python tools/art/blender/underground_build/keep_cellar.py
The file's name says which room it builds. Without a file it saves to the path after "--" and
builds the room named after that path. See Underground Rooms in docs/ART_PIPELINE.md.

Every measure is in the room's space: the origin is the south-west corner of the room's place on
the floor's top, X east, Y north, Z up. The rooms' places, stairs, and transitions are those of
content/worlds/development-world-2/world.json, which the World builder checks the model against.
"""
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import room  # noqa: E402
from room_tiles import image_name, room_tiles, srgb8  # noqa: E402
from room import BASE, WALL_HEIGHT, WALL_THICKNESS, Part, collision_block, collision_box, cuts  # noqa: E402

ROOM = os.path.splitext(os.path.basename(bpy.data.filepath or sys.argv[sys.argv.index("--") + 1]))[0]

T = WALL_THICKNESS
STAIR_STEPS, STAIR_RISE, TREAD, STAIR_WIDTH = 9, 0.33, 0.5, 2.0
TORCH_HEIGHT, TORCH_GAP = 1.9, 0.3   # the flame's height, and how far a torch stands from its wall
TORCH_WATTS, TORCH_REACH = 300.0, 7.0
CANDLE_WATTS, CANDLE_REACH = 150.0, 3.5
FLAME = (1.0, 0.62, 0.30)   # the color of every light in the cellar


def flat(name, color, glow=0.0):
    return room.material("M_%s_%s" % (ROOM, name), color, glow)


TILES = room_tiles(ROOM, BASE)


def painted(name, color):
    """A material with its painted tile, or of one color where the room has no tile for it."""
    full = "M_%s_%s" % (ROOM, name)
    if full not in TILES:
        return flat(name, color)
    tile = TILES[full]
    return room.material(full, color, tile=tile, image=room.painted_image(image_name(full), tile.painter(), srgb8))


STONE = painted("Stone", (0.45, 0.43, 0.40))
STONE_DARK = painted("StoneDark", (0.25, 0.24, 0.23))
FLOOR = painted("Floor", (0.33, 0.31, 0.29))
WOOD = painted("Wood", (0.38, 0.24, 0.13))
IRON = flat("Iron", (0.07, 0.07, 0.08))
WAX = flat("Wax", (0.80, 0.74, 0.58))
GLOW = flat("Glow", (1.0, 0.70, 0.30), 1.0)

root = room.empty(ROOM)


def outer_walls(width, depth):
    """The four outer walls, each face between the room's inner corners. The north and south
    walls' boxes reach to the place's corners, so the boxes together close the place."""
    room.wall(root, "North", (T, depth - T), (width - T, depth - T), (0.0, -1.0), STONE, STONE_DARK, reach=T)
    room.wall(root, "South", (T, T), (width - T, T), (0.0, 1.0), STONE, STONE_DARK, reach=T)
    room.wall(root, "West", (T, T), (T, depth - T), (1.0, 0.0), STONE, STONE_DARK)
    room.wall(root, "East", (width - T, T), (width - T, depth - T), (-1.0, 0.0), STONE, STONE_DARK)


def stair_up(depth):
    """The stair to the room above: nine steps along the west wall up to the north wall's top."""
    foot = depth - T - STAIR_STEPS * TREAD
    stair = Part("Stair", root)
    for step in range(1, STAIR_STEPS + 1):
        lo, hi = (T, foot + TREAD * (step - 1), 0.0), (T + STAIR_WIDTH, foot + TREAD * step, STAIR_RISE * step)
        stair.block(lo, hi, STONE_DARK)
        collision_block("Stair_Step%02d" % step, stair.obj, lo, hi)


def torch(name, x, y):
    """A burning torch in an iron stand on the floor, and its light in the flame. It stands free, so
    it looks the same from every side: what hangs on an outer wall hangs in the air wherever the
    wall is not drawn."""
    part = Part(name, root)
    part.lathe((x, y), [(0.0, 0.17), (0.03, 0.17), (0.07, 0.04)], 8, IRON)
    part.lathe((x, y), [(0.05, 0.022), (1.58, 0.022)], 6, IRON)
    part.lathe((x, y), [(1.56, 0.05), (1.76, 0.115)], 8, IRON)
    part.lathe((x, y), [(1.60, 0.04), (1.82, 0.085)], 6, WOOD)
    part.lathe((x, y), [(1.80, 0.06), (1.90, 0.10), (1.99, 0.065), (2.16, 0.005)], 6, GLOW)
    collision_block(name, part.obj, (x - 0.17, y - 0.17, 0.0), (x + 0.17, y + 0.17, 1.76))
    room.light(name, part.obj, (x, y, TORCH_HEIGHT), TORCH_WATTS, TORCH_REACH, FLAME)


def candle(name, x, y, z):
    """A candle in an iron stick, standing at a height, and its light above the flame."""
    part = Part(name, root)
    part.lathe((x, y), [(z, 0.05), (z + 0.015, 0.05), (z + 0.03, 0.014), (z + 0.09, 0.014), (z + 0.10, 0.034),
                        (z + 0.115, 0.034)], 6, IRON)
    part.lathe((x, y), [(z + 0.11, 0.017), (z + 0.24, 0.017)], 6, WAX)
    part.lathe((x, y), [(z + 0.24, 0.006), (z + 0.275, 0.020), (z + 0.34, 0.003)], 6, GLOW)
    room.light(name, part.obj, (x, y, z + 0.4), CANDLE_WATTS, CANDLE_REACH, FLAME)


def barrel(name, x, y):
    part = Part(name, root, layout="staves")
    part.lathe((x, y), [(0.0, 0.33), (0.2, 0.375), (0.5, 0.40), (0.8, 0.375), (1.0, 0.33)], 12, WOOD, smooth=True)
    part.lathe((x, y), [(0.15, 0.378), (0.24, 0.392)], 12, IRON, caps=False, smooth=True)
    part.lathe((x, y), [(0.76, 0.392), (0.85, 0.378)], 12, IRON, caps=False, smooth=True)
    collision_block(name, part.obj, (x - 0.4, y - 0.4, 0.0), (x + 0.4, y + 0.4, 1.0))


BOX_FACES = [(0, 1, 3, 2), (4, 5, 7, 6), (0, 1, 5, 4), (2, 3, 7, 6), (0, 2, 6, 4), (1, 3, 7, 5)]


def crate(name, x, y, z, size, yaw=0.0):
    """A crate of planks in a frame: posts at its corners and rails between them, around a core that
    lies a little deeper. yaw in degrees, clockwise seen from above, as Unity turns it."""
    matrix = Matrix.Translation((x, y, z)) @ Matrix.Rotation(math.radians(-yaw), 4, "Z")
    part = Part(name, root, matrix)
    h, w, e = size * 0.5, size * 0.11, 0.025

    def box(lo, hi):
        verts = [tuple(matrix @ Vector((cx, cy, cz))) for cz in (lo[2], hi[2]) for cy in (lo[1], hi[1])
                 for cx in (lo[0], hi[0])]
        part.add(verts, BOX_FACES, WOOD)

    box((-h + e, -h + e, e), (h - e, h - e, size - e))
    for sx in (-1.0, 1.0):
        for sy in (-1.0, 1.0):
            box((min(sx * h, sx * (h - w)), min(sy * h, sy * (h - w)), 0.0),
                (max(sx * h, sx * (h - w)), max(sy * h, sy * (h - w)), size))
    for z0, z1 in ((0.0, w), (size - w, size)):
        for side in (-1.0, 1.0):
            box((-h + w, min(side * h, side * (h - w)), z0), (h - w, max(side * h, side * (h - w)), z1))
            box((min(side * h, side * (h - w)), -h + w, z0), (max(side * h, side * (h - w)), h - w, z1))
    collision_box(name, part.obj, matrix @ Matrix.Translation((0.0, 0.0, h)), (h, h, h))


def table(x, y):
    part = Part("Table", root)
    part.block((x - 1.0, y - 0.5, 0.76), (x + 1.0, y + 0.5, 0.84), WOOD)
    for sx in (-1.0, 1.0):
        for sy in (-1.0, 1.0):
            cx, cy = x + sx * 0.88, y + sy * 0.38
            part.block((cx - 0.05, cy - 0.05, 0.0), (cx + 0.05, cy + 0.05, 0.76), WOOD)
        part.block((x + sx * 0.88 - 0.03, y - 0.38, 0.20), (x + sx * 0.88 + 0.03, y + 0.38, 0.28), WOOD)
    part.block((x - 0.88, y - 0.03, 0.20), (x + 0.88, y + 0.03, 0.28), WOOD)
    collision_block("Table", part.obj, (x - 1.0, y - 0.5, 0.0), (x + 1.0, y + 0.5, 0.84))


def stool(name, x, y):
    part = Part(name, root)
    part.lathe((x, y), [(0.40, 0.20), (0.45, 0.20)], 10, WOOD, smooth=True)
    for index in range(3):
        angle = math.radians(90.0 + index * 120.0)
        cx, cy = x + 0.13 * math.cos(angle), y + 0.13 * math.sin(angle)
        part.block((cx - 0.025, cy - 0.025, 0.0), (cx + 0.025, cy + 0.025, 0.40), WOOD)
    collision_block(name, part.obj, (x - 0.2, y - 0.2, 0.0), (x + 0.2, y + 0.2, 0.45))


def gate_leaf(name, x, y0, y1):
    """One leaf of the iron gate, swung open against the wall's east face."""
    part = Part(name, root)
    for z0, z1 in ((0.05, 0.11), (0.97, 1.03), (1.90, 1.96)):
        part.block((x, y0, z0), (x + 0.05, y1, z1), IRON)
    for y in (y0, y1 - 0.05):
        part.block((x, y, 0.05), (x + 0.05, y + 0.05, 2.0), IRON)
    bars = 5
    for index in range(bars):
        y = y0 + (y1 - y0) * (index + 1) / (bars + 1)
        part.block((x + 0.012, y - 0.013, 0.11), (x + 0.038, y + 0.013, 2.0), IRON)
    collision_block(name, part.obj, (x, y0, 0.0), (x + 0.1, y1, 2.0))


def inner_wall(name, x, y0, y1):
    """A piece of the wall inside the store room: it stands whole, with a coping on its top."""
    part = Part(name, root)
    half = T * 0.5
    part.block((x - half, y0, 0.0), (x + half, y1, BASE), STONE_DARK)
    part.block((x - half, y0, BASE), (x + half, y1, WALL_HEIGHT - 0.14), STONE)
    part.block((x - half - 0.05, y0, WALL_HEIGHT - 0.14), (x + half + 0.05, y1, WALL_HEIGHT), STONE_DARK)
    collision_block(name, part.obj, (x - half, y0, 0.0), (x + half, y1, WALL_HEIGHT))


def tomb(name, x, y):
    part = Part(name, root)
    part.block((x - 1.1, y - 0.5, 0.0), (x + 1.1, y + 0.5, 0.12), STONE_DARK)
    part.block((x - 1.0, y - 0.42, 0.12), (x + 1.0, y + 0.42, 0.58), STONE)

    def ridge(_, py):
        return 0.66 + 0.14 * (1.0 - abs(py - y) / 0.48)

    for y0, y1 in ((y - 0.48, y), (y, y + 0.48)):
        part.prism([(x - 1.08, y0), (x + 1.08, y0), (x + 1.08, y1), (x - 1.08, y1)], 0.58, ridge, STONE_DARK)
    collision_block(name, part.obj, (x - 1.1, y - 0.5, 0.0), (x + 1.1, y + 0.5, 0.8))


def pillar(name, x, y):
    part = Part(name, root)
    part.block((x - 0.4, y - 0.4, 0.0), (x + 0.4, y + 0.4, 0.3), STONE_DARK)
    part.block((x - 0.34, y - 0.34, 0.3), (x + 0.34, y + 0.34, 0.4), STONE_DARK)
    turn = math.pi / 8.0
    part.lathe((x, y), [(0.4, 0.325), (2.5, 0.325)], 8, STONE, turn)
    part.lathe((x, y), [(2.5, 0.325), (2.7, 0.43)], 8, STONE_DARK, turn)
    part.block((x - 0.4, y - 0.4, 2.7), (x + 0.4, y + 0.4, WALL_HEIGHT), STONE_DARK)
    collision_block(name, part.obj, (x - 0.4, y - 0.4, 0.0), (x + 0.4, y + 0.4, WALL_HEIGHT))


def build_upper():
    """The store room, 20 by 14 m: a wall with an iron gate divides it, and a stairwell in the
    east part leads down to the crypt."""
    width, depth = 20.0, 14.0
    well = (17.5, 2.0, 19.5, 5.0)
    outer_walls(width, depth)
    room.floor(root, "Floor", cuts(T, width - T, (well[0],)), cuts(T, depth - T, (well[1], well[3])), FLOOR, well)
    room.floor_colliders(root, "Floor", cuts(0.0, width, (well[0], well[2])), cuts(0.0, depth, (well[1], well[3])),
                         well)
    stair_up(depth)

    # The wall across the room, with an arched gateway of 2 m and the gate's two leaves open.
    inner_wall("InnerWallSouth", 12.0, T, 6.0)
    inner_wall("InnerWallNorth", 12.0, 8.0, depth - T)
    arch = Part("InnerWallArch", root)
    curve = [(6.0 + 2.0 * k / 10.0, 2.3 + 0.4 * math.sin(math.pi * k / 10.0)) for k in range(11)]
    arch.beam(curve + [(8.0, WALL_HEIGHT - 0.14), (6.0, WALL_HEIGHT - 0.14)], 11.75, 12.25, STONE)
    arch.block((11.70, 6.0, WALL_HEIGHT - 0.14), (12.30, 8.0, WALL_HEIGHT), STONE_DARK)
    collision_block("InnerWallArch", arch.obj, (11.75, 6.0, 2.3), (12.25, 8.0, WALL_HEIGHT))
    gate_leaf("GateLeafSouth", 12.25, 5.0, 6.0)
    gate_leaf("GateLeafNorth", 12.25, 8.0, 9.0)

    # The stairwell: six steps down southward, and a curb on its two open sides.
    steps = Part("StairDown", root)
    for step in range(1, 7):
        lo, hi = (well[0], well[3] - TREAD * step, -2.5), (well[2], well[3] - TREAD * (step - 1), -STAIR_RISE * step)
        steps.block(lo, hi, STONE_DARK)
        collision_block("StairDown_Step%02d" % step, steps.obj, lo, hi)
    for name, lo, hi in (("StairwellCurbWest", (well[0] - 0.3, well[1] - 0.3, 0.0), (well[0], well[3], 0.5)),
                         ("StairwellCurbSouth", (well[0], well[1] - 0.3, 0.0), (well[2], well[1], 0.5))):
        Part(name, root).block(lo, hi, STONE_DARK)
        collision_block(name, root, lo, hi)

    for index, (x, y) in enumerate(((0.95, 0.95), (1.85, 0.95), (0.95, 1.85), (4.6, 13.0), (5.5, 13.0), (5.05, 12.1))):
        barrel("Barrel%02d" % (index + 1), x, y)
    crate("Crate01", 8.0, 12.8, 0.0, 1.2)
    crate("Crate02", 8.05, 12.85, 1.2, 0.9, 15.0)
    crate("Crate03", 9.5, 12.9, 0.0, 1.0, -10.0)
    crate("Crate04", 10.6, 1.2, 0.0, 1.2)
    crate("Crate05", 10.6, 1.2, 1.2, 0.8, -20.0)
    table(6.0, 2.5)
    stool("Stool01", 5.6, 3.45)
    stool("Stool02", 6.4, 1.55)
    candle("Candle01", 6.5, 2.6, 0.84)
    torch("Torch01", 3.5, T + TORCH_GAP)
    torch("Torch02", 6.8, depth - T - TORCH_GAP)
    torch("Torch03", width - T - TORCH_GAP, 8.5)


def build_lower():
    """The crypt, 24 by 12 m: tombs along the walls, two pillars, and a raised part in the east
    with an altar, reached by three steps."""
    width, depth = 24.0, 12.0
    edge, top = 16.0, 3 * STAIR_RISE
    outer_walls(width, depth)
    room.floor(root, "Floor", cuts(T, edge), cuts(T, depth - T), FLOOR)
    room.floor_colliders(root, "Floor", cuts(0.0, width), cuts(0.0, depth))
    stair_up(depth)

    for index, (y0, y1) in enumerate(zip(cuts(T, depth - T), cuts(T, depth - T)[1:])):
        name = "Platform%02d" % (index + 1)
        Part(name, root).box((edge, y0, 0.0), (width - T, y1, top), STONE_DARK, FLOOR)
        collision_block(name, root, (edge, y0, 0.0), (width - T, y1, top))
    steps = Part("PlatformSteps", root)
    for step in range(1, 4):
        lo, hi = (edge - TREAD * (4 - step), 3.0, 0.0), (edge - TREAD * (3 - step), 9.0, STAIR_RISE * step)
        steps.block(lo, hi, STONE_DARK)
        collision_block("PlatformSteps_Step%02d" % step, steps.obj, lo, hi)

    altar = Part("Altar", root)
    altar.block((19.5, 4.9, top), (20.5, 7.1, top + 0.10), STONE_DARK)
    altar.block((19.58, 5.0, top + 0.10), (20.42, 7.0, top + 0.78), STONE)
    altar.block((19.5, 4.9, top + 0.78), (20.5, 7.1, top + 0.90), STONE_DARK)
    collision_block("Altar", altar.obj, (19.5, 4.9, top), (20.5, 7.1, top + 0.90))
    candle("Candle01", 20.0, 5.4, top + 0.90)
    candle("Candle02", 20.0, 6.6, top + 0.90)

    for index, (x, y) in enumerate(((5.0, 1.1), (11.5, 1.1), (5.0, 10.9), (11.5, 10.9))):
        tomb("Tomb%02d" % (index + 1), x, y)
    pillar("Pillar01", 8.0, 3.5)
    pillar("Pillar02", 8.0, 8.5)
    torch("Torch01", 9.0, T + TORCH_GAP)
    torch("Torch02", 9.0, depth - T - TORCH_GAP)


{"KeepCellarUpper": build_upper, "KeepCellarLower": build_lower}[ROOM]()
room.finish(ROOM)
