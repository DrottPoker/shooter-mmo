"""Builds the cave kit: the pieces of a natural underground room, such as a mine or a cave.

Run it from the repository root on the kit's file, which it fills and saves:
  & $env:BLENDER_PATH --background --factory-startup art/UndergroundKits/Cave/Cave.blend `
      --python tools/art/blender/underground_build/cave_kit.py
Without a file it saves to the path after "--". See Underground Kits in docs/ART_PIPELINE.md.

Every piece is built around its own origin on the floor's top, X east, Y north, Z up. A piece of
rock wall stands with its front on y = 0 or behind it, its body behind it, and the room on its +Y
side. Rock pieces stand side by side and any one of them may be cut down while its neighbor is not,
so every piece of rock wall is a closed body, and at both of its ends it has the same cross-section,
the seam profile: its front straight up at SEAM_FRONT, its top flat at HEIGHT, its back at
SEAM_BACK, and its base's top at BASE. Between its ends the rock is free within the limits FRONT,
TOP, BACK, and BASE_TOP. The front is the rock's face of rock_face.py, upright creases skinned with
triangles that lean at most MAXIMUM_LEAN; its top, back, and ends are the dark rock. Every crease
comes from a fixed seed, so the script always builds the same kit.
"""
import math
import os
import random
import sys

from mathutils import Vector

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import room  # noqa: E402
import kit  # noqa: E402
from kit import BASE, CELL, HEIGHT  # noqa: E402
from kit_tiles import cave_tiles  # noqa: E402
from mine_tiles import image_name, srgb8  # noqa: E402
from rock_face import MAXIMUM_LEAN, ribbon  # noqa: E402
from room import Part, collision_block, strut  # noqa: E402

KIT = "Cave"
HALF = CELL * 0.5
DIAGONAL = CELL * math.sqrt(2.0)        # a wall that crosses a cell from corner to corner
# The seam profile at both ends of every piece of rock wall, and the heights of its creases there.
SEAM_FRONT, SEAM_BACK = -0.05, -0.6
SEAM_HEIGHTS = (0.0, BASE, 0.95, 1.55, 2.1, HEIGHT)
# The limits of the rock between the ends: the front's y, the top, the back's y, and the base's top.
FRONT, TOP, BACK, BASE_TOP = (-0.18, 0.0), (2.3, 2.7), (-0.7, -0.5), (0.25, 0.35)
SLOPE = 0.15                # the most the front moves in y per meter of height, under MAXIMUM_LEAN
SPAN = 0.25                 # about the distance between two creases of a wall's front
FREE = 0.6                  # how far from a seam the rock is wholly free of the seam profile
OPENING, OPENING_HEIGHT, NICHE = 1.4, 2.1, 1.2      # a frame's opening and the niche behind it
JAMB = (-0.16, -0.04)       # the front's y beside and above an opening, inside the frame's timber
FRAME_POST, FRAME_DEPTH, LINTEL = 0.18, 0.2, 0.2    # the frame's timber
HOOD = (-1.4, -0.45, 0.95, TOP[0])  # the rock around a niche: its back, front, half width, and top
POST_HEIGHT, POST_SQUARE, POST_MARGIN = 2.6, 0.6, 0.04  # a post covers the square with this margin
SET_WIDTH, SET_POST, SET_CLEAR = 4.0, 0.22, 2.2     # a timber set over a passage
SET_X = 1.85                # where a timber set's posts stand
CURB_HEIGHT, CURB_DEPTH, CHASM_DEPTH = 0.5, 0.4, 2.0
RAIL_HEIGHT = 1.0
# A spout's mouth: its width, its height, the height of its lower edge, and how far its lip of
# stone reaches into the room, where the water leaves it.
SPOUT_WIDTH, SPOUT_HEIGHT, SPOUT_SILL, SPOUT_REACH = 0.6, 0.35, 1.9, 0.25
# An outlet's mouth: its width, and how far it reaches below and above the wall's foot. The wall
# stands at the water's bank level, so the surface lies 0.3 m to 0.8 m below its foot.
OUTLET_WIDTH, OUTLET_BELOW, OUTLET_ABOVE = 1.4, 0.9, 0.85
MOUTH_DARK = 0.02           # the black of a mouth stands this far in front of the wall's line
TORCH_WATTS, TORCH_REACH, TORCH_FLAME = 300.0, 7.0, 1.9
# The color of every light, linear as Blender takes it: the warm orange (1.00, 0.62, 0.30) in sRGB.
FLAME = (1.0, 0.342, 0.073)
# The three variants of a wall piece show the rock this far further along its tile, so a run of
# Wall, WallB, and WallC shows one stretch of rock of three cells, which is two rock tiles. A piece
# that stands in a wall's place, a Spout or an Outlet, has the same three variants, named with the
# variant's suffix, so the rock runs on through it wherever it stands.
WALL_OFFSETS = {"Wall": 0.0, "WallB": CELL, "WallC": 2.0 * CELL}
LIMIT = math.sin(math.radians(MAXIMUM_LEAN))


def flat(name, color, glow=0.0):
    return room.material("M_%s_%s" % (KIT, name), color, glow)


TILES = cave_tiles(KIT)


def painted(name, color):
    """A material with its painted tile."""
    full = "M_%s_%s" % (KIT, name)
    tile = TILES[full]
    return room.material(full, color, tile=tile, image=room.painted_image(image_name(full), tile.painter(), srgb8))


ROCK = painted("Rock", (0.30, 0.27, 0.24))
ROCK_DARK = painted("RockDark", (0.17, 0.15, 0.13))
STONE = painted("Stone", (0.25, 0.24, 0.23))
FLOOR = painted("Floor", (0.28, 0.24, 0.19))
WOOD = painted("Wood", (0.25, 0.17, 0.10))
IRON = flat("Iron", (0.07, 0.07, 0.08))
GLOW = flat("Glow", (1.0, 0.70, 0.30), 1.0)
VOID = flat("Void", (0.0, 0.0, 0.0))
steepest = {}


def facing(corners, direction):
    """The corners of a flat face, turned so that the face looks along direction."""
    a, b, c = (Vector(p) for p in corners[:3])
    return list(corners) if (b - a).cross(c - a).dot(Vector(direction)) > 0.0 else list(reversed(corners))


def face(part, corners, mat, direction):
    part.add(facing(corners, direction), [tuple(range(len(corners)))], mat, closed=False)


def quad(part, corners, mat, direction):
    """A face of four corners that need not lie in one plane, as two triangles."""
    a, b, c, d = corners
    face(part, [a, b, c], mat, direction)
    face(part, [a, c, d], mat, direction)


def clamp(value, limits):
    return min(max(value, limits[0]), limits[1])


class Crease:
    """One upright crease of a rock wall at x: the heights of its points from the foot to the top,
    the front's y at each, the back's y, and the height of the ridge along the middle of its top."""

    def __init__(self, x, heights, fronts, back, ridge):
        self.x, self.heights, self.fronts, self.back, self.ridge = x, list(heights), list(fronts), back, ridge
        self.front = [(x, y, z) for y, z in zip(self.fronts, self.heights)]
        self.rear = [(x, back, z) for z in self.heights]
        self.middle = (x, (self.fronts[-1] + back) * 0.5, ridge)


def seam(x):
    return Crease(x, SEAM_HEIGHTS, [SEAM_FRONT] * len(SEAM_HEIGHTS), SEAM_BACK, HEIGHT)


def crease(rng, x, weight, beside_seam=False, front=FRONT, opening=False):
    """A crease of the free rock. weight is 0 at a seam and 1 from FREE on, so the rock grows out of
    the seam profile. Each stretch of the front moves at most SLOPE per meter of height, and more
    often back than forth, so the rock recedes toward its top. Beside a seam the front's foot keeps
    the seam's line, so the base's first face looks straight into the room."""
    heights = [0.0, rng.uniform(*BASE_TOP), rng.uniform(0.8, 1.1), rng.uniform(1.4, 1.7),
               OPENING_HEIGHT if opening else rng.uniform(1.95, 2.2), rng.uniform(*TOP)]
    line = rng.uniform(front[0] + 0.03, front[1] - 0.01)
    fronts = [clamp(line + rng.uniform(-0.015, 0.015), front), line]
    for k in range(2, len(heights)):
        fronts.append(clamp(fronts[-1] + rng.uniform(-SLOPE, 0.6 * SLOPE) * (heights[k] - heights[k - 1]), front))
    back = rng.uniform(*BACK)
    ridge = min(TOP[1], heights[-1] + rng.uniform(-0.04, 0.1))
    blend = lambda at_seam, free: at_seam + (free - at_seam) * weight  # noqa: E731
    heights = [blend(s, h) for s, h in zip(SEAM_HEIGHTS, heights)]
    if opening:
        heights[4] = OPENING_HEIGHT
    fronts = [clamp(blend(SEAM_FRONT, y), front) for y in fronts]
    if beside_seam:
        fronts[0] = fronts[1] = SEAM_FRONT
    return Crease(x, heights, fronts, blend(SEAM_BACK, back), blend(HEIGHT, ridge))


def head_crease(rng, x):
    """A crease of the rock over an opening: from the opening's top, inside the lintel, to its top."""
    low = rng.uniform(*JAMB)
    top = rng.uniform(2.5, TOP[1])
    high = clamp(low + rng.uniform(-SLOPE, 0.6 * SLOPE) * (top - OPENING_HEIGHT), JAMB)
    return Crease(x, (OPENING_HEIGHT, top), (low, high), rng.uniform(*BACK), min(TOP[1], top + rng.uniform(-0.04, 0.08)))


def stations(rng, x0, x1, count):
    """The x of count + 1 creases from x0 to x1, the inner ones at uneven distances."""
    return [x0] + [x0 + (x1 - x0) * (k + rng.uniform(-0.2, 0.2)) / count for k in range(1, count)] + [x1]


def weight(x, x0, x1):
    return min(1.0, min(x - x0, x1 - x) / FREE)


def span(name, base, upper, a, b, offset, first_a=0, first_b=0):
    """The rock between the creases a and b, west to east, from their points first_a and first_b up:
    the front, its back, its top, and where both creases reach the floor, the base's top. The front's
    lowest row is the base's, the rest the upper part's. The front's u runs to the right as the room
    sees it, so westward, the rock's tile shifted by offset; its v is the height."""
    fa, fb, ra, rb = a.front[first_a:], b.front[first_b:], a.rear[first_a:], b.rear[first_b:]
    grounded = fa[0][2] == 0.0 and fb[0][2] == 0.0
    for row, corners, uvs, lean in ribbon(fa, fb, -(a.x + offset), -(b.x + offset)):
        steepest[name] = max(steepest.get(name, 0.0), lean)
        if lean > LIMIT:
            raise SystemExit("%s leans more than %.0f degrees at %s." % (name, MAXIMUM_LEAN, tuple(corners[0])))
        (base if grounded and row == 0 else upper).add(corners, [(0, 1, 2)], ROCK, closed=False, uvs=[uvs])
    for row in range(len(ra) - 1):
        face(base if grounded and row == 0 else upper, [ra[row], rb[row], rb[row + 1], ra[row + 1]], ROCK_DARK, (0, -1, 0))
    quad(upper, [fa[-1], fb[-1], b.middle, a.middle], ROCK_DARK, (0, 0, 1))
    quad(upper, [a.middle, b.middle, rb[-1], ra[-1]], ROCK_DARK, (0, 0, 1))
    if grounded:
        quad(base, [fa[1], fb[1], rb[1], ra[1]], ROCK_DARK, (0, 0, 1))


def end(base, upper, c, direction, upper_rows=True):
    """The end of a body of rock at the crease c, looking along direction: the base's row, and the
    upper rows unless they are hidden. The top row meets the ridge, so no edge ends on another."""
    rows = len(c.heights) - 1
    face(base, [c.front[0], c.front[1], c.rear[1], c.rear[0]], ROCK_DARK, direction)
    if not upper_rows:
        return
    for row in range(1, rows - 1):
        face(upper, [c.front[row], c.front[row + 1], c.rear[row + 1], c.rear[row]], ROCK_DARK, direction)
    low_front, low_rear = c.front[rows - 1], c.rear[rows - 1]
    face(upper, [low_front, c.front[rows], c.middle], ROCK_DARK, direction)
    face(upper, [low_front, c.middle, low_rear], ROCK_DARK, direction)
    face(upper, [c.middle, c.rear[rows], low_rear], ROCK_DARK, direction)


def check(name, creases):
    """Stops when a crease leaves the limits of the rock or an end leaves the seam profile."""
    for c in creases:
        full = len(c.heights) == len(SEAM_HEIGHTS)
        problems = [label for label, ok in (
            ("front", all(FRONT[0] - 1e-9 <= y <= FRONT[1] + 1e-9 for y in c.fronts)),
            ("top", TOP[0] - 1e-9 <= c.heights[-1] <= TOP[1] + 1e-9 and TOP[0] - 1e-9 <= c.ridge <= TOP[1] + 1e-9),
            ("back", BACK[0] - 1e-9 <= c.back <= BACK[1] + 1e-9),
            ("base", not full or BASE_TOP[0] - 1e-9 <= c.heights[1] <= BASE_TOP[1] + 1e-9)) if not ok]
        if problems:
            raise SystemExit("%s leaves the limits of the rock (%s) at x = %.3f." % (name, ", ".join(problems), c.x))
    for c in (creases[0], creases[-1]):
        if c.fronts != [SEAM_FRONT] * len(SEAM_HEIGHTS) or c.back != SEAM_BACK or c.heights != list(SEAM_HEIGHTS) \
                or c.ridge != HEIGHT:
            raise SystemExit("%s has no seam profile at x = %.3f." % (name, c.x))


def rock_wall(name, length, seed, offset):
    """A length of the outer wall of rock, from x = -length/2 to length/2, as a closed body. Gives
    its base and the part the cut hides, for what a piece adds to its wall."""
    root = kit.piece(name)
    rng = random.Random(seed)
    x0, x1 = -length * 0.5, length * 0.5
    xs = stations(rng, x0, x1, round(length / SPAN))
    creases = [seam(x0)] + [crease(rng, x, weight(x, x0, x1), k in (1, len(xs) - 2)) for k, x in enumerate(xs)
                            if 0 < k < len(xs) - 1] + [seam(x1)]
    check(name, creases)
    base, upper = kit.base(root, offset), kit.upper(root, offset)
    for a, b in zip(creases, creases[1:]):
        span(name, base, upper, a, b, offset)
    end(base, upper, creases[0], (-1, 0, 0))
    end(base, upper, creases[-1], (1, 0, 0))
    collision_block(name, upper.obj, (x0, SEAM_BACK, 0.0), (x1, 0.0, HEIGHT))
    kit.outside(root, SEAM_BACK)
    return base, upper


def block(part, lo, hi, mat):
    part.block(tuple(map(min, lo, hi)), tuple(map(max, lo, hi)), mat)


def frame(name, seed, ladder=False):
    """The way in or out of a mine in the wall's line: rock around an opening, a timber frame of two
    posts and a lintel at its front, and behind it a niche whose walls, back, and ceiling are black,
    as the mine's framed openings end in the dark. For the shaft a ladder stands against the niche's
    back and leads up into the black. Only the jambs' base stays when the piece is cut down."""
    root = kit.piece(name)
    rng = random.Random(seed)
    base, upper = kit.base(root), kit.upper(root)
    side, inner = OPENING * 0.5, OPENING * 0.5 + 0.01
    jamb = HALF - 0.06
    west = [seam(-HALF), crease(rng, -jamb, weight(-jamb, -HALF, HALF), True, JAMB, True),
            crease(rng, -inner, weight(-inner, -HALF, HALF), False, JAMB, True)]
    heads = [head_crease(rng, x) for x in stations(rng, -inner, inner, 5)[1:-1]]
    east = [crease(rng, inner, weight(inner, -HALF, HALF), False, JAMB, True),
            crease(rng, jamb, weight(jamb, -HALF, HALF), True, JAMB, True), seam(HALF)]
    check(name, west + heads + east)
    for a, b in zip(west, west[1:]):
        span(name, base, upper, a, b, 0.0)
    over = [west[-1]] + heads + [east[0]]
    for index, (a, b) in enumerate(zip(over, over[1:])):
        span(name, base, upper, a, b, 0.0, 4 if index == 0 else 0, 4 if index == len(over) - 2 else 0)
    for a, b in zip(east, east[1:]):
        span(name, base, upper, a, b, 0.0)
    end(base, upper, west[0], (-1, 0, 0))
    end(base, upper, east[-1], (1, 0, 0))
    # The jambs' sides toward the opening: the base's only; above it the posts and the niche cover them.
    end(base, upper, west[-1], (1, 0, 0), upper_rows=False)
    end(base, upper, east[0], (-1, 0, 0), upper_rows=False)

    # The rock around the niche, behind the wall's line.
    back, front, width, top = HOOD
    for x, direction in ((-width, (-1, 0, 0)), (width, (1, 0, 0))):
        face(upper, [(x, front, 0.0), (x, back, 0.0), (x, back, top), (x, front, top)], ROCK_DARK, direction)
    face(upper, [(-width, back, 0.0), (width, back, 0.0), (width, back, top), (-width, back, top)], ROCK_DARK, (0, -1, 0))
    face(upper, [(-width, front, top), (width, front, top), (width, back, top), (-width, back, top)], ROCK_DARK, (0, 0, 1))

    # The niche, black inside: its sides, back, and ceiling from the timber back, and its floor.
    niche = Part(name + "_Niche", upper.obj)
    timber_back, deep = -FRAME_DEPTH, -NICHE
    for x, direction in ((-side, (1, 0, 0)), (side, (-1, 0, 0))):
        face(niche, [(x, timber_back, 0.0), (x, deep, 0.0), (x, deep, OPENING_HEIGHT), (x, timber_back, OPENING_HEIGHT)],
             VOID, direction)
    face(niche, [(-side, deep, 0.0), (side, deep, 0.0), (side, deep, OPENING_HEIGHT), (-side, deep, OPENING_HEIGHT)],
         VOID, (0, 1, 0))
    face(niche, [(-side, timber_back, OPENING_HEIGHT), (side, timber_back, OPENING_HEIGHT), (side, deep, OPENING_HEIGHT),
                 (-side, deep, OPENING_HEIGHT)], VOID, (0, 0, -1))
    face(niche, [(-side, 0.0, 0.0), (side, 0.0, 0.0), (side, deep, 0.0), (-side, deep, 0.0)], VOID, (0, 0, 1))

    # The timber at the opening's front: two posts, a lintel, and a knee brace in each upper corner.
    posts = Part(name + "_Posts", upper.obj, layout="staves")
    for sign in (-1.0, 1.0):
        block(posts, (sign * side, -FRAME_DEPTH, 0.0), (sign * (side + FRAME_POST), -0.02, OPENING_HEIGHT), WOOD)
    lintel = Part(name + "_Lintel", upper.obj)
    lintel.block((-HALF + 0.04, -FRAME_DEPTH - 0.01, OPENING_HEIGHT), (HALF - 0.04, -0.01, OPENING_HEIGHT + LINTEL), WOOD)
    middle = -FRAME_DEPTH * 0.5 - 0.01
    for sign in (-1.0, 1.0):
        strut(lintel, (sign * side, middle, OPENING_HEIGHT - 0.45), (sign * (side - 0.4), middle, OPENING_HEIGHT), 0.09, 0.09, WOOD)
    if ladder:
        rails = Part(name + "_Ladder", upper.obj, layout="staves")
        for sign in (-1.0, 1.0):
            block(rails, (sign * 0.39, deep + 0.01, 0.0), (sign * 0.45, deep + 0.07, OPENING_HEIGHT), WOOD)
        rungs = Part(name + "_Rungs", upper.obj)
        for step in range(1, int(OPENING_HEIGHT / 0.3)):
            rungs.block((-0.39, deep + 0.02, 0.3 * step - 0.025), (0.39, deep + 0.06, 0.3 * step + 0.025), WOOD)

    collision_block(name + "_JambWest", upper.obj, (-HALF, back, 0.0), (-side, 0.0, HEIGHT))
    collision_block(name + "_JambEast", upper.obj, (side, back, 0.0), (HALF, 0.0, HEIGHT))
    collision_block(name + "_Lintel", upper.obj, (-side, SEAM_BACK, OPENING_HEIGHT), (side, 0.0, HEIGHT))
    collision_block(name + "_NicheBack", upper.obj, (-side, back, 0.0), (side, deep, OPENING_HEIGHT))
    collision_block(name + "_NicheFloor", base.obj, (-side, deep, -0.2), (side, 0.0, 0.0))
    kit.outside(root, SEAM_BACK)


def dark(name, parent, half, low, high):
    """The black of a mouth in a wall's face, just in front of the wall's line, so the stones around
    it stand out of the dark."""
    face(Part(name, parent), [(-half, MOUTH_DARK, low), (half, MOUTH_DARK, low), (half, MOUTH_DARK, high),
                              (-half, MOUTH_DARK, high)], VOID, (0, 1, 0))


def spout(name, offset):
    """A rock wall that water pours out of: a wall like the others, and high in its face a mouth of
    stone, two jambs, a head, and a lip with a low cheek at each side that carries the water out
    over the room, with black behind them. The water leaves the lip's end at
    (0, SPOUT_REACH, SPOUT_SILL). All of the mouth goes when the wall is cut down. Its variants are
    one shape and differ only in where the rock's tile lies."""
    upper = rock_wall(name, CELL, 2701, offset)[1].obj
    rng = random.Random(2702)
    half, top = SPOUT_WIDTH * 0.5, SPOUT_SILL + SPOUT_HEIGHT
    behind = FRONT[0] - 0.04            # the stones reach in behind the rock's front
    mouth = Part(name + "_Mouth", upper)
    for sign in (-1.0, 1.0):
        block(mouth, (sign * half, behind, SPOUT_SILL - 0.13), (sign * (half + 0.2 + rng.uniform(0.0, 0.04)),
                                                               0.12 + rng.uniform(0.0, 0.03), top + 0.02), STONE)
    block(mouth, (-half - 0.27 - rng.uniform(0.0, 0.03), behind, top), (half + 0.27 + rng.uniform(0.0, 0.03), 0.16, top + 0.2), STONE)
    lip = Part(name + "_Lip", upper)
    block(lip, (-half - 0.06, behind, SPOUT_SILL - 0.13), (half + 0.06, SPOUT_REACH, SPOUT_SILL), STONE)
    for sign in (-1.0, 1.0):
        block(lip, (sign * half, 0.12, SPOUT_SILL), (sign * (half + 0.07), SPOUT_REACH, SPOUT_SILL + 0.09), STONE)
    dark(name + "_Dark", upper, half, SPOUT_SILL, top)


def outlet(name, offset):
    """A rock wall that water leaves a room through: a wall like the others, and at its foot a low
    mouth of rough rock, three stones up each side, a stone in each upper corner, and a head across
    them, with black between them from below the water up to the head. The wall stands at the
    water's bank level, so the mouth reaches OUTLET_BELOW under its foot, into the water. Its foot,
    the two lower stones of each side and the black between them, stays when the wall is cut down,
    so the mouth still shows at the water. Its collider is the wall's alone: a box over the stones
    would stand through the water's surface, and the bake takes a box there for dry land and walls
    the deep water off in front of it. Its variants are one shape and differ only in where the
    rock's tile lies."""
    base, upper = (part.obj for part in rock_wall(name, CELL, 2801, offset))
    rng = random.Random(2802)
    half, behind = OUTLET_WIDTH * 0.5, FRONT[0] - 0.04
    foot, stones = Part(name + "_Foot", base), Part(name + "_Stones", upper)
    for sign in (-1.0, 1.0):
        low = -OUTLET_BELOW
        for part, high in ((foot, -0.28 + rng.uniform(-0.05, 0.05)), (foot, BASE), (stones, OUTLET_ABOVE - 0.1)):
            block(part, (sign * (half - 0.06 - rng.uniform(0.0, 0.06)), behind, low),
                  (sign * (half + 0.2 + rng.uniform(0.0, 0.08)), 0.13 + rng.uniform(0.0, 0.09), high - 0.012), ROCK)
            low = high
        block(stones, (sign * (half - 0.36 - rng.uniform(0.0, 0.06)), behind, OUTLET_ABOVE - 0.38 - rng.uniform(0.0, 0.05)),
              (sign * (half - 0.04), 0.17 + rng.uniform(0.0, 0.04), OUTLET_ABOVE - 0.1), ROCK)
    block(stones, (-half - 0.24 - rng.uniform(0.0, 0.05), behind, OUTLET_ABOVE - 0.1),
          (half + 0.24 + rng.uniform(0.0, 0.05), 0.24, OUTLET_ABOVE + 0.22), ROCK)
    dark(name + "_FootDark", base, half, -OUTLET_BELOW, BASE)
    dark(name + "_Dark", upper, half, BASE, OUTLET_ABOVE)


def ring(rng, z, middle, corner, loose, rise=0.0):
    """Eight points around the origin at height z: a side's middle at middle, a corner on the corner of
    a square of half width corner, each moved by up to loose, and each lifted by up to rise."""
    points = []
    for index in range(8):
        angle = math.radians(45.0 * index)
        reach = (middle if index % 2 == 0 else corner * math.sqrt(2.0)) + rng.uniform(-loose, loose)
        points.append((math.cos(angle) * reach, math.sin(angle) * reach, z + rng.uniform(-rise, rise)))
    return points


def column(name, base, upper, rings, around, cut):
    """A column of rock through rings of eight points, bottom up: the sides, with the rock's tile
    around it, around meters a side, and a dark cap on the base's top ring, cut, and on the top. The
    rings below cut belong to the base."""
    for level, (lower, higher) in enumerate(zip(rings, rings[1:])):
        part = base if level < cut else upper
        for index in range(8):
            after = (index + 1) % 8
            corners = [lower[index], lower[after], higher[after], higher[index]]
            us = [index * around, (index + 1) * around, (index + 1) * around, index * around]
            uvs = [(u, p[2]) for u, p in zip(us, corners)]
            for triangle in ((0, 1, 2), (0, 2, 3)):
                a, b, c = (Vector(corners[i]) for i in triangle)
                steepest[name] = max(steepest.get(name, 0.0), abs((b - a).cross(c - a).normalized().z))
            part.add(corners, [(0, 1, 2), (0, 2, 3)], ROCK, closed=False, uvs=[[uvs[0], uvs[1], uvs[2]], [uvs[0], uvs[2], uvs[3]]])
    for part, top, lift in ((base, rings[cut], 0.0), (upper, rings[-1], 0.04)):
        center = (0.0, 0.0, sum(p[2] for p in top) / 8.0 + lift)
        for index in range(8):
            face(part, [top[index], top[(index + 1) % 8], center], ROCK_DARK, (0, 0, 1))


def covers(points, half):
    """Whether the ring covers the square of half width half around the origin."""
    def inside(x, y):
        return all((b[0] - a[0]) * (y - a[1]) - (b[1] - a[1]) * (x - a[0]) > 0.0 for a, b in zip(points, points[1:] + points[:1]))
    return all(inside(sx * half, sy * half) for sx in (-1.0, 1.0) for sy in (-1.0, 1.0))


def post():
    """The rock post where runs of wall meet or turn: an irregular column that takes in the seam
    profile ends of the walls around it, a stump that stays and the rest above it."""
    root = kit.piece("Post")
    rng = random.Random(2201)
    rings = [ring(rng, z, middle, corner, loose, rise) for z, middle, corner, loose, rise in (
        (0.0, 0.42, 0.38, 0.01, 0.0), (0.33, 0.41, 0.375, 0.015, 0.02), (1.05, 0.39, 0.365, 0.02, 0.05),
        (1.85, 0.40, 0.37, 0.02, 0.05), (POST_HEIGHT, 0.38, 0.355, 0.015, 0.04))]
    for points in rings:
        if not covers(points, POST_SQUARE * 0.5 + POST_MARGIN):
            raise SystemExit("Post does not cover the square of %.1f m around its center." % POST_SQUARE)
    upper = kit.upper(root)
    column("Post", kit.base(root), upper, rings, 3.0 / 8.0, 1)
    collision_block("Post", upper.obj, (-0.4, -0.4, 0.0), (0.4, 0.4, POST_HEIGHT))


def pillar():
    """A free-standing pillar of rock, as the mine's: wider at its foot and its head, its waist worn,
    on a stump that stays."""
    root = kit.piece("Pillar")
    rng = random.Random(2301)
    rings = [ring(rng, z, middle, corner, loose, rise) for z, middle, corner, loose, rise in (
        (0.0, 0.62, 0.55, 0.02, 0.0), (BASE, 0.60, 0.53, 0.03, 0.02), (1.1, 0.52, 0.46, 0.04, 0.0),
        (1.85, 0.53, 0.47, 0.04, 0.0), (POST_HEIGHT, 0.60, 0.54, 0.02, 0.0))]
    base, upper = kit.base(root), kit.upper(root)
    column("Pillar", base, upper, rings, 2.0 * 3.0 / 8.0, 1)
    collision_block("Pillar", upper.obj, (-0.6, -0.6, 0.0), (0.6, 0.6, POST_HEIGHT))


def curb():
    """The edge of a floor toward a chasm or deep water: rough curb stones higher than a step on the
    first 0.4 m beyond the floor's edge, toward -Y, over the chasm or the water, and below them the
    rock's face down into it. Nothing of it is cut."""
    root = kit.piece("Curb")
    rng = random.Random(2401)
    stones = Part("Curb_Stones", root)
    cuts = [-HALF] + [-HALF + 0.5 * k + rng.uniform(-0.06, 0.06) for k in (1, 2, 3)] + [HALF]
    for x0, x1 in zip(cuts, cuts[1:]):
        outline = [(x0 + 0.008, -CURB_DEPTH + rng.uniform(0.0, 0.02)), (x1 - 0.008, -CURB_DEPTH + rng.uniform(0.0, 0.02)),
                   (x1 - 0.008, -rng.uniform(0.0, 0.02)), (x0 + 0.008, -rng.uniform(0.0, 0.02))]
        tops = {corner: CURB_HEIGHT - rng.uniform(0.0, 0.05) for corner in outline}
        stones.prism(outline, -0.05, lambda px, py, tops=tops: tops[(px, py)], STONE)
    collision_block("Curb", stones.obj, (-HALF, -CURB_DEPTH, 0.0), (HALF, 0.0, CURB_HEIGHT))
    # The rock's face under the curb, its top on the curb's front, straight at both ends. Seen from
    # the chasm, east is to the left, so the creases run from east to west.
    face_part = Part("Curb_Rock", root)
    heights, line = (-CHASM_DEPTH, -1.35, -0.65, 0.0), -CURB_DEPTH
    xs = stations(rng, -HALF, HALF, 8)
    creases = []
    for k, x in enumerate(xs):
        ys = [line]                 # from the top down
        for high, low in zip(heights[::-1], heights[::-1][1:]):
            free = clamp(ys[-1] + rng.uniform(-SLOPE, SLOPE) * (high - low), (-0.5, -0.32))
            ys.append(free if 0 < k < len(xs) - 1 else line)
        creases.append([(x, y, z) for y, z in zip(reversed(ys), heights)])
    creases.reverse()
    for near, far in zip(creases, creases[1:]):
        for _, corners, uvs, lean in ribbon(near, far, near[0][0], far[0][0]):
            steepest["Curb"] = max(steepest.get("Curb", 0.0), lean)
            if lean > LIMIT:
                raise SystemExit("Curb leans more than %.0f degrees at %s." % (MAXIMUM_LEAN, tuple(corners[0])))
            face_part.add(corners, [(0, 1, 2)], ROCK, closed=False, uvs=[uvs])


def bridge():
    """One cell of a timber bridge over a chasm, running along Y: planks across two beams, the deck's
    top on the floor's, and a railing along each side."""
    root = kit.piece("Bridge")
    rng = random.Random(2501)
    deck = Part("Bridge_Deck", root)
    planks = 10
    pitch = CELL / planks
    for index in range(planks):
        y = -HALF + pitch * index
        deck.block((-HALF + rng.uniform(0.0, 0.04), y + 0.008, -0.2), (HALF - rng.uniform(0.0, 0.04), y + pitch - 0.008,
                                                                     -rng.uniform(0.0, 0.012)), WOOD)
    collision_block("Bridge_Deck", deck.obj, (-HALF, -HALF, -0.2), (HALF, HALF, 0.0))
    beams = Part("Bridge_Beams", root, layout="north")
    for sign in (-1.0, 1.0):
        block(beams, (sign * 0.5, -HALF, -0.46), (sign * 0.75, HALF, -0.19), WOOD)
    posts = Part("Bridge_Posts", root, layout="staves")
    rails = Part("Bridge_Rails", root, layout="north")
    for label, sign in (("West", -1.0), ("East", 1.0)):
        outer, inner = sign * HALF, sign * (HALF - 0.1)
        for y in (-0.5, 0.5):
            block(posts, (outer, y - 0.05, 0.0), (inner, y + 0.05, RAIL_HEIGHT - 0.09), WOOD)
        block(rails, (outer - sign * 0.005, -HALF, RAIL_HEIGHT - 0.09), (inner + sign * 0.005, HALF, RAIL_HEIGHT), WOOD)
        block(rails, (outer - sign * 0.02, -HALF, 0.45), (inner + sign * 0.02, HALF, 0.52), WOOD)
        collision_block("Bridge_Rail" + label, rails.obj, (min(outer, inner), -HALF, 0.0), (max(outer, inner), HALF, RAIL_HEIGHT))


def timber_set():
    """The support over a passage 4 m wide, its cap beam along X: a post at each side and a cap across
    them, with knee braces. The posts' feet stay; the rest is hidden by the cut, and the cap's
    collider lies overhead, as the masonry kit's arch's does."""
    root = kit.piece("TimberSet")
    base, upper = kit.base(root), kit.upper(root)
    base.layout = upper.layout = "staves"
    half = SET_POST * 0.5
    cap = Part("TimberSet_Cap", upper.obj)
    for label, sign in (("West", -1.0), ("East", 1.0)):
        x = sign * SET_X
        kit.faced_box(base, (x - half, -half, 0.0), (x + half, half, BASE), {"all": WOOD}, skip=("bottom",))
        kit.faced_box(upper, (x - half, -half, BASE), (x + half, half, SET_CLEAR), {"all": WOOD}, skip=("bottom", "top"))
        strut(cap, (x - sign * half, 0.0, SET_CLEAR - 0.55), (x - sign * (half + 0.5), 0.0, SET_CLEAR), 0.1, 0.1, WOOD)
        collision_block("TimberSet_Post" + label, upper.obj, (x - half, -half, 0.0), (x + half, half, SET_CLEAR))
    cap.block((-SET_WIDTH * 0.5 - 0.05, -0.12, SET_CLEAR), (SET_WIDTH * 0.5 + 0.05, 0.12, SET_CLEAR + 0.24), WOOD)
    collision_block("TimberSet_Cap", upper.obj, (-SET_WIDTH * 0.5 - 0.05, -0.12, SET_CLEAR),
                    (SET_WIDTH * 0.5 + 0.05, 0.12, SET_CLEAR + 0.24))


def torch():
    """A burning torch in an iron stand on the floor, as the masonry kit's. It stands free, so no cut
    touches its light."""
    root = kit.piece("Torch")
    part = Part("Torch_Stand", root)
    part.lathe((0.0, 0.0), [(0.0, 0.17), (0.03, 0.17), (0.07, 0.04)], 8, IRON)
    part.lathe((0.0, 0.0), [(0.05, 0.022), (1.58, 0.022)], 6, IRON)
    part.lathe((0.0, 0.0), [(1.56, 0.05), (1.76, 0.115)], 8, IRON)
    part.lathe((0.0, 0.0), [(1.60, 0.04), (1.82, 0.085)], 6, WOOD)
    part.lathe((0.0, 0.0), [(1.80, 0.06), (1.90, 0.10), (1.99, 0.065), (2.16, 0.005)], 6, GLOW)
    collision_block("Torch", part.obj, (-0.17, -0.17, 0.0), (0.17, 0.17, 1.76))
    room.light("Torch", part.obj, (0.0, 0.0, TORCH_FLAME), TORCH_WATTS, TORCH_REACH, FLAME)


def floor():
    """A cell of rock floor. A room's builder draws the floor itself, with this piece's material."""
    root = kit.piece("Floor")
    Part("Floor_Slab", root).add([(-HALF, -HALF, 0.0), (HALF, -HALF, 0.0), (HALF, HALF, 0.0), (-HALF, HALF, 0.0)],
                                 [(0, 1, 2, 3)], FLOOR, closed=False)


for wall_name, wall_seed in (("Wall", 2101), ("WallB", 2102), ("WallC", 2103)):
    rock_wall(wall_name, CELL, wall_seed, WALL_OFFSETS[wall_name])
rock_wall("WallDiagonal", DIAGONAL, 2104, 0.0)
post()
pillar()
curb()
bridge()
frame("Frame", 2601)
frame("Shaft", 2602, ladder=True)
for wall_name, offset in WALL_OFFSETS.items():
    outlet("Outlet" + wall_name[len("Wall"):], offset)
for wall_name, offset in WALL_OFFSETS.items():
    spout("Spout" + wall_name[len("Wall"):], offset)
timber_set()
torch()
floor()
print("The rock's steepest lean per piece: %s" % ", ".join(
    "%s %.1f" % (name, math.degrees(math.asin(value))) for name, value in steepest.items()))
kit.finish(KIT)
