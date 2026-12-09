"""Builds the masonry kit: the pieces of a built underground room, such as a cellar or a crypt.

Run it from the repository root on the kit's file, which it fills and saves:
  & $env:BLENDER_PATH --background --factory-startup art/UndergroundKits/Masonry/Masonry.blend `
      --python tools/art/blender/underground_build/masonry_kit.py
Without a file it saves to the path after "--". See Underground Kits in docs/ART_PIPELINE.md.

Every piece is built around its own origin on the floor's top, X east, Y north, Z up. A piece of
wall stands with its front on y = 0, its body behind it, and the room on its +Y side; a partition
stands on the line between two cells, centered on y = 0; a stair cell rises to the north; a stair
that is a transition leads from the wall's front line away from the room, to -Y.
"""
import math
import os
import sys

from mathutils import Matrix, Vector

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import room  # noqa: E402
import kit  # noqa: E402
from kit import BASE, CELL, HEIGHT  # noqa: E402
from kit_tiles import VARIANT_SHIFT, masonry_tiles  # noqa: E402
from room import Part, collision_block, collision_box  # noqa: E402
from room_tiles import image_name, srgb8  # noqa: E402

KIT = "Masonry"
HALF = CELL * 0.5
T = 0.4                     # a wall's thickness, an outer wall's and a partition's
COPING = 0.2                # the dark course on a wall's top
LIP = 0.02                  # how far a coping reaches over the wall's face
RISE = 0.25                 # a step of a stair cell
FLIGHT_STEPS, FLIGHT_TREAD = 8, 0.5     # a stair that is a transition: 2.5 m over 4 m
FLIGHT_RISE = HEIGHT / FLIGHT_STEPS
WELL_DEPTH = 0.3            # how far a stair down's body reaches below its lowest step
WELL_CURB, WELL_CURB_HEIGHT = 0.3, 0.5  # the curb around a stair down, inside its two cells
TORCH_WATTS, TORCH_REACH, TORCH_FLAME = 300.0, 7.0, 1.9
CANDLE_WATTS, CANDLE_REACH = 150.0, 3.5
ALTAR_WATTS, ALTAR_REACH = 220.0, 4.0
# The color of every light, linear as Blender takes it: the warm orange (1.00, 0.62, 0.30) in sRGB.
FLAME = (1.0, 0.342, 0.073)


def flat(name, color, glow=0.0):
    return room.material("M_%s_%s" % (KIT, name), color, glow)


TILES = masonry_tiles(KIT, BASE)


def painted(name, color):
    """A material with its painted tile."""
    full = "M_%s_%s" % (KIT, name)
    tile = TILES[full]
    return room.material(full, color, tile=tile, image=room.painted_image(image_name(full), tile.painter(), srgb8))


STONE = painted("Stone", (0.45, 0.43, 0.40))
STONE_DARK = painted("StoneDark", (0.25, 0.24, 0.23))
FLOOR = painted("Floor", (0.33, 0.31, 0.29))
WOOD = painted("Wood", (0.38, 0.24, 0.13))
IRON = flat("Iron", (0.07, 0.07, 0.08))
WAX = flat("Wax", (0.80, 0.74, 0.58))
GLOW = flat("Glow", (1.0, 0.70, 0.30), 1.0)


def wall_body(root, y0, y1, faces, shift=0.0):
    """A length of wall between y0 and y1: the base that stays, and above it the courses and the
    coping that the cut hides, with the box of the whole piece. faces names the sides of coursed
    stone; the others are dark."""
    kit.faced_box(kit.base(root, shift), (-HALF, y0, 0.0), (HALF, y1, BASE), {"all": STONE_DARK}, skip=("bottom",))
    upper = kit.upper(root, shift)
    mats = {"all": STONE_DARK}
    mats.update({side: STONE for side in faces})
    kit.faced_box(upper, (-HALF, y0, BASE), (HALF, y1, HEIGHT - COPING), mats, skip=("bottom", "top"))
    lips = {"south": y0 - LIP if "south" in faces else y0, "north": y1 + LIP if "north" in faces else y1}
    kit.faced_box(upper, (-HALF, lips["south"], HEIGHT - COPING), (HALF, lips["north"], HEIGHT), {"all": STONE_DARK})
    collision_block(root.name, upper.obj, (-HALF, y0, 0.0), (HALF, y1, HEIGHT))
    return upper


def wall(name, shift=0.0):
    """A length of the outer wall: the room on +Y, rock behind it. The second variant shows the
    other half of the stone's tile, so the two side by side show no stone twice."""
    root = kit.piece(name)
    wall_body(root, -T, 0.0, ("north",), shift)
    kit.outside(root, -T)


def partition(name, shift=0.0):
    """A length of a wall inside a room, with a face to each side."""
    wall_body(kit.piece(name), -T * 0.5, T * 0.5, ("north", "south"), shift)


def post():
    """The post where walls meet: a little wider and higher than a wall, so it takes in their ends."""
    root = kit.piece("Post")
    kit.base(root).block((-0.25, -0.25, 0.0), (0.25, 0.25, BASE + 0.03), STONE_DARK)
    upper = kit.upper(root)
    kit.faced_box(upper, (-0.23, -0.23, BASE + 0.03), (0.23, 0.23, HEIGHT - COPING + 0.06), {"all": STONE},
                  skip=("bottom", "top"))
    upper.block((-0.26, -0.26, HEIGHT - COPING + 0.06), (0.26, 0.26, HEIGHT + 0.06), STONE_DARK)
    collision_block("Post", upper.obj, (-0.23, -0.23, 0.0), (0.23, 0.23, HEIGHT + 0.06))


def pillar():
    """A pillar that stands free: a plinth that stays, and an eight-sided shaft with a capital."""
    root = kit.piece("Pillar")
    kit.base(root).block((-0.4, -0.4, 0.0), (0.4, 0.4, BASE), STONE_DARK)
    upper = kit.upper(root)
    upper.block((-0.34, -0.34, BASE), (0.34, 0.34, BASE + 0.1), STONE_DARK)
    turn = math.pi / 8.0
    upper.lathe((0.0, 0.0), [(BASE + 0.1, 0.30), (2.05, 0.30)], 8, STONE, turn)
    upper.lathe((0.0, 0.0), [(2.05, 0.30), (2.25, 0.41)], 8, STONE_DARK, turn)
    upper.block((-0.4, -0.4, 2.25), (0.4, 0.4, HEIGHT), STONE_DARK)
    collision_block("Pillar", upper.obj, (-0.4, -0.4, 0.0), (0.4, 0.4, HEIGHT))


def arch():
    """The arch over a gateway of one cell in a partition. All of it is hidden by the cut."""
    root = kit.piece("Arch")
    upper = kit.upper(root)
    spring, crown, top, half = 2.0, 2.2, HEIGHT - COPING, T * 0.5
    curve = [(-HALF + CELL * k / 10.0, spring + (crown - spring) * math.sin(math.pi * k / 10.0)) for k in range(11)]
    outline = curve + [(HALF, top), (-HALF, top)]
    count = len(outline)
    verts = [(x, -half, z) for x, z in outline] + [(x, half, z) for x, z in outline]
    faces = [tuple(range(count)), tuple(range(count, 2 * count))]
    faces += [(i, (i + 1) % count, count + (i + 1) % count, count + i) for i in range(count)]
    upper.add(verts, faces, STONE)
    kit.faced_box(upper, (-HALF, -half - LIP, top), (HALF, half + LIP, HEIGHT), {"all": STONE_DARK})
    collision_block("Arch", upper.obj, (-HALF, -half, spring), (HALF, half, HEIGHT))


def gate_leaf():
    """One leaf of an iron gate, swung open: its hinge at the origin, the leaf along +Y."""
    root = kit.piece("GateLeaf")
    part = Part("GateLeaf_Bars", root)
    for z0, z1 in ((0.05, 0.11), (0.97, 1.03), (1.90, 1.96)):
        part.block((0.0, 0.0, z0), (0.05, 1.0, z1), IRON)
    for y in (0.0, 0.95):
        part.block((0.0, y, 0.05), (0.05, y + 0.05, 2.0), IRON)
    for index in range(5):
        y = (index + 1) / 6.0
        part.block((0.012, y - 0.013, 0.11), (0.038, y + 0.013, 2.0), IRON)
    collision_block("GateLeaf", part.obj, (0.0, 0.0, 0.0), (0.1, 1.0, 2.0))


def flight(part, x0, x1, start, direction, steps, tread, rise, bottom, first=1):
    """Steps as one shape, from y = start on: step n has its top at rise * n, from n = first. A
    direction of -1 runs the steps to -Y."""
    outline = []
    for step in range(steps):
        z = rise * (first + step)
        outline += [(start + direction * tread * step, z), (start + direction * tread * (step + 1), z)]
    end = start + direction * tread * steps
    part.beam([(start, bottom)] + outline + [(end, bottom)], x0, x1, STONE_DARK)


def stair_cell(name, steps):
    """A cell of stair that rises to the north by steps of RISE, with a box below every step."""
    root = kit.piece(name)
    part = Part(name + "_Steps", root)
    tread = CELL / steps
    flight(part, -HALF, HALF, -HALF, 1.0, steps, tread, RISE, 0.0)
    for step in range(steps):
        collision_block("%s_Step%02d" % (name, step + 1), part.obj, (-HALF, -HALF + tread * step, 0.0),
                        (HALF, -HALF + tread * (step + 1), RISE * (step + 1)))


def cheek(base, upper, name, x0, x1, y0, y1, face):
    """A wall beside a stair that leads out of the room: its face toward the stair is coursed."""
    kit.faced_box(base, (x0, y0, 0.0), (x1, y1, BASE), {"all": STONE_DARK}, skip=("bottom",))
    kit.faced_box(upper, (x0, y0, BASE), (x1, y1, HEIGHT - COPING), {face: STONE, "all": STONE_DARK},
                  skip=("bottom", "top"))
    kit.faced_box(upper, (x0 - (LIP if face == "west" else 0.0), y0, HEIGHT - COPING),
                  (x1 + (LIP if face == "east" else 0.0), y1, HEIGHT), {"all": STONE_DARK})
    collision_block(name, upper.obj, (x0, y0, 0.0), (x1, y1, HEIGHT))


def stair_up():
    """The stair out of the room, a transition: eight steps from the wall's front line up to the
    wall's top, 4 m behind it, between two walls that are cut with the room's wall."""
    root = kit.piece("StairUp")
    base, upper = kit.base(root), kit.upper(root)
    length = FLIGHT_STEPS * FLIGHT_TREAD
    flight(base, -HALF, HALF, 0.0, -1.0, FLIGHT_STEPS, FLIGHT_TREAD, FLIGHT_RISE, 0.0)
    for step in range(FLIGHT_STEPS):
        collision_block("StairUp_Step%02d" % (step + 1), base.obj, (-HALF, -FLIGHT_TREAD * (step + 1), 0.0),
                        (HALF, -FLIGHT_TREAD * step, FLIGHT_RISE * (step + 1)))
    cheek(base, upper, "StairUp_West", -HALF - T, -HALF, -length, -T, "east")
    cheek(base, upper, "StairUp_East", HALF, HALF + T, -length, -T, "west")
    kit.outside(root, -T)


def stair_down():
    """The stair down out of the room, a transition: a well in the floor of two cells, with eight
    steps down from the edge at y = 0 and a curb on its three other sides, inside the two cells."""
    root = kit.piece("StairDown")
    inner, length, depth = HALF - WELL_CURB, 2.0 * CELL - WELL_CURB, FLIGHT_STEPS * FLIGHT_RISE
    tread = length / FLIGHT_STEPS
    part = Part("StairDown_Steps", root)
    bottom = -depth - WELL_DEPTH
    flight(part, -inner, inner, 0.0, -1.0, FLIGHT_STEPS, tread, -FLIGHT_RISE, bottom)
    for step in range(FLIGHT_STEPS):
        collision_block("StairDown_Step%02d" % (step + 1), part.obj, (-inner, -tread * (step + 1), bottom),
                        (inner, -tread * step, -FLIGHT_RISE * (step + 1)))
    # The well's sides, seen from the stair only: each face's corners run counterclockwise seen from
    # inside the well.
    well = Part("StairDown_Well", root)
    well.add([(-inner, -length, bottom), (-inner, 0.0, bottom), (-inner, 0.0, 0.0), (-inner, -length, 0.0)],
             [(0, 1, 2, 3)], STONE_DARK, closed=False)
    well.add([(inner, 0.0, bottom), (inner, -length, bottom), (inner, -length, 0.0), (inner, 0.0, 0.0)],
             [(0, 1, 2, 3)], STONE_DARK, closed=False)
    well.add([(inner, -length, bottom), (-inner, -length, bottom), (-inner, -length, 0.0), (inner, -length, 0.0)],
             [(0, 1, 2, 3)], STONE_DARK, closed=False)
    # The riser from the first step up to the floor's edge, seen when one looks back up the stair.
    well.add([(-inner, 0.0, -FLIGHT_RISE), (inner, 0.0, -FLIGHT_RISE), (inner, 0.0, 0.0), (-inner, 0.0, 0.0)],
             [(0, 1, 2, 3)], STONE_DARK, closed=False)
    curb = Part("StairDown_Curb", root)
    for name, lo, hi in (("West", (-HALF, -2.0 * CELL, 0.0), (-inner, 0.0, WELL_CURB_HEIGHT)),
                         ("East", (inner, -2.0 * CELL, 0.0), (HALF, 0.0, WELL_CURB_HEIGHT)),
                         ("End", (-inner, -2.0 * CELL, 0.0), (inner, -length, WELL_CURB_HEIGHT))):
        curb.block(lo, hi, STONE_DARK)
        collision_block("StairDown_Curb" + name, curb.obj, lo, hi)


def floor():
    """A cell of floor. A room's builder draws the floor itself, with this piece's material."""
    root = kit.piece("Floor")
    Part("Floor_Slab", root).add([(-HALF, -HALF, 0.0), (HALF, -HALF, 0.0), (HALF, HALF, 0.0), (-HALF, HALF, 0.0)],
                                 [(0, 1, 2, 3)], FLOOR, closed=False)


def torch():
    """A burning torch in an iron stand on the floor. It stands free, so no cut touches its light."""
    root = kit.piece("Torch")
    part = Part("Torch_Stand", root)
    part.lathe((0.0, 0.0), [(0.0, 0.17), (0.03, 0.17), (0.07, 0.04)], 8, IRON)
    part.lathe((0.0, 0.0), [(0.05, 0.022), (1.58, 0.022)], 6, IRON)
    part.lathe((0.0, 0.0), [(1.56, 0.05), (1.76, 0.115)], 8, IRON)
    part.lathe((0.0, 0.0), [(1.60, 0.04), (1.82, 0.085)], 6, WOOD)
    part.lathe((0.0, 0.0), [(1.80, 0.06), (1.90, 0.10), (1.99, 0.065), (2.16, 0.005)], 6, GLOW)
    collision_block("Torch", part.obj, (-0.17, -0.17, 0.0), (0.17, 0.17, 1.76))
    room.light("Torch", part.obj, (0.0, 0.0, TORCH_FLAME), TORCH_WATTS, TORCH_REACH, FLAME)


def candle(part, x, y, z):
    """A candle in an iron stick, standing at a height."""
    part.lathe((x, y), [(z, 0.05), (z + 0.015, 0.05), (z + 0.03, 0.014), (z + 0.09, 0.014), (z + 0.10, 0.034),
                        (z + 0.115, 0.034)], 6, IRON)
    part.lathe((x, y), [(z + 0.11, 0.017), (z + 0.24, 0.017)], 6, WAX)
    part.lathe((x, y), [(z + 0.24, 0.006), (z + 0.275, 0.020), (z + 0.34, 0.003)], 6, GLOW)


def barrel_shape(part, x, y):
    part.lathe((x, y), [(0.0, 0.33), (0.2, 0.375), (0.5, 0.40), (0.8, 0.375), (1.0, 0.33)], 12, WOOD, smooth=True)
    part.lathe((x, y), [(0.15, 0.378), (0.24, 0.392)], 12, IRON, caps=False, smooth=True)
    part.lathe((x, y), [(0.76, 0.392), (0.85, 0.378)], 12, IRON, caps=False, smooth=True)


def barrel():
    root = kit.piece("Barrel")
    part = Part("Barrel_Staves", root, layout="staves")
    barrel_shape(part, 0.0, 0.0)
    collision_block("Barrel", part.obj, (-0.4, -0.4, 0.0), (0.4, 0.4, 1.0))


def barrels():
    """Three barrels that stand together in one cell."""
    root = kit.piece("Barrels")
    part = Part("Barrels_Staves", root, layout="staves")
    for index, (x, y) in enumerate(((-0.45, -0.42), (0.45, -0.42), (0.0, 0.40))):
        barrel_shape(part, x, y)
        collision_block("Barrels_%02d" % (index + 1), part.obj, (x - 0.4, y - 0.4, 0.0), (x + 0.4, y + 0.4, 1.0))


BOX_FACES = [(0, 1, 3, 2), (4, 5, 7, 6), (0, 1, 5, 4), (2, 3, 7, 6), (0, 2, 6, 4), (1, 3, 7, 5)]


def crate_shape(part, name, x, y, z, size, yaw=0.0):
    """A crate of planks in a frame: posts at its corners and rails between them, around a core that
    lies a little deeper. yaw in degrees, clockwise seen from above, as Unity turns it."""
    matrix = Matrix.Translation((x, y, z)) @ Matrix.Rotation(math.radians(-yaw), 4, "Z")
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


def crate():
    root = kit.piece("Crate")
    crate_shape(Part("Crate_Planks", root), "Crate", 0.0, 0.0, 0.0, 1.2)


def crate_stack():
    """A crate with a smaller one on it, turned a little."""
    root = kit.piece("CrateStack")
    part = Part("CrateStack_Planks", root)
    crate_shape(part, "CrateStack_Lower", 0.0, 0.0, 0.0, 1.2)
    crate_shape(part, "CrateStack_Top", 0.05, 0.05, 1.2, 0.9, 15.0)


def table():
    """A table along X with a candle on it, and the candle's light."""
    root = kit.piece("Table")
    part = Part("Table_Top", root)
    part.block((-1.0, -0.5, 0.76), (1.0, 0.5, 0.84), WOOD)
    for sx in (-1.0, 1.0):
        for sy in (-1.0, 1.0):
            cx, cy = sx * 0.88, sy * 0.38
            part.block((cx - 0.05, cy - 0.05, 0.0), (cx + 0.05, cy + 0.05, 0.76), WOOD)
        part.block((sx * 0.88 - 0.03, -0.38, 0.20), (sx * 0.88 + 0.03, 0.38, 0.28), WOOD)
    part.block((-0.88, -0.03, 0.20), (0.88, 0.03, 0.28), WOOD)
    candle(part, 0.5, 0.1, 0.84)
    collision_block("Table", part.obj, (-1.0, -0.5, 0.0), (1.0, 0.5, 0.84))
    room.light("Table", part.obj, (0.5, 0.1, 1.24), CANDLE_WATTS, CANDLE_REACH, FLAME)


def stool():
    root = kit.piece("Stool")
    part = Part("Stool_Seat", root)
    part.lathe((0.0, 0.0), [(0.40, 0.20), (0.45, 0.20)], 10, WOOD, smooth=True)
    for index in range(3):
        angle = math.radians(90.0 + index * 120.0)
        cx, cy = 0.13 * math.cos(angle), 0.13 * math.sin(angle)
        part.block((cx - 0.025, cy - 0.025, 0.0), (cx + 0.025, cy + 0.025, 0.40), WOOD)
    collision_block("Stool", part.obj, (-0.2, -0.2, 0.0), (0.2, 0.2, 0.45))


def tomb():
    """A stone coffin along X with a ridged lid."""
    root = kit.piece("Tomb")
    part = Part("Tomb_Chest", root)
    part.block((-1.1, -0.5, 0.0), (1.1, 0.5, 0.12), STONE_DARK)
    part.block((-1.0, -0.42, 0.12), (1.0, 0.42, 0.58), STONE)

    def ridge(_, py):
        return 0.66 + 0.14 * (1.0 - abs(py) / 0.48)

    for y0, y1 in ((-0.48, 0.0), (0.0, 0.48)):
        part.prism([(-1.08, y0), (1.08, y0), (1.08, y1), (-1.08, y1)], 0.58, ridge, STONE_DARK)
    collision_block("Tomb", part.obj, (-1.1, -0.5, 0.0), (1.1, 0.5, 0.8))


def altar():
    """An altar along Y with two candles on it, and one light between them."""
    root = kit.piece("Altar")
    part = Part("Altar_Stone", root)
    part.block((-0.5, -1.1, 0.0), (0.5, 1.1, 0.10), STONE_DARK)
    part.block((-0.42, -1.0, 0.10), (0.42, 1.0, 0.78), STONE)
    part.block((-0.5, -1.1, 0.78), (0.5, 1.1, 0.90), STONE_DARK)
    candle(part, 0.0, -0.6, 0.90)
    candle(part, 0.0, 0.6, 0.90)
    collision_block("Altar", part.obj, (-0.5, -1.1, 0.0), (0.5, 1.1, 0.90))
    room.light("Altar", part.obj, (0.0, 0.0, 1.35), ALTAR_WATTS, ALTAR_REACH, FLAME)


wall("Wall")
wall("WallB", VARIANT_SHIFT)
partition("Partition")
partition("PartitionB", VARIANT_SHIFT)
post()
pillar()
arch()
gate_leaf()
stair_cell("Stair05", 2)
stair_cell("Stair10", 4)
stair_up()
stair_down()
floor()
torch()
barrel()
barrels()
crate()
crate_stack()
table()
stool()
tomb()
altar()
kit.finish(KIT)
