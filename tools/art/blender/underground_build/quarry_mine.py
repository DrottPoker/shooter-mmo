"""Builds the quarry mine's model: what stands on the mine's terrain in Development World 2.

Run it from the repository root on the room's file, which it fills and saves:
  & $env:BLENDER_PATH --background --factory-startup art/Underground/QuarryMine/QuarryMine.blend `
      --python tools/art/blender/underground_build/quarry_mine.py
Without a file it saves to the path after "--". See Underground Rooms in docs/ART_PIPELINE.md.

The World builder lays the mine's floor and the rock around it as a terrain, which collides. The
model is what the terrain cannot draw: the rock's face along the edge of the open area, the hall's
pillars, the bridge over the chasm and the curbs at its rims, the timber of the two framed openings
and of the sets that hold the roof along the passages, and the torches. mine_plan.py holds the
plan, in the room's space: the origin is the south-west corner of the place on the World's ground
height, X east, Y north, Z up.

The rock's face is drawn toward the open area only, as the terrain's side is, so the camera sees
into a passage over the rock on its own side. Seen from behind and above, a face that leans back
turns its front to the camera once the camera looks down steeper than the face leans, so no face of
the rock leans more than MAXIMUM_LEAN from upright, which the camera's steepest pitch of 80 degrees
allows.
"""
import math
import os
import random
import sys

import bpy
from mathutils import Vector

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import mine_plan as plan  # noqa: E402
import room  # noqa: E402
from mine_tiles import image_name, mine_tiles, srgb8  # noqa: E402
from room import Part, collision_block  # noqa: E402

ROOM = "QuarryMine"
MAXIMUM_LEAN = 10.0         # degrees from upright that a face of the rock may lean, either way
COLUMN = (0.5, 0.95)        # the distance between two upright creases of the rock's face
PIECE = 12                  # the creases of one piece of the rock's face
TORCH_WATTS, TORCH_REACH, TORCH_GAP = 300.0, 7.0, 0.35
# The color of every light in the mine, linear as Blender takes it: the warm orange (1.00, 0.62,
# 0.30) in sRGB, as Unity shows it.
FLAME = (1.0, 0.342, 0.073)


def flat(name, color, glow=0.0):
    return room.material("M_%s_%s" % (ROOM, name), color, glow)


TILES = mine_tiles(ROOM)


def painted(name, color):
    """A material with its painted tile."""
    full = "M_%s_%s" % (ROOM, name)
    tile = TILES[full]
    return room.material(full, color, tile=tile, image=room.painted_image(image_name(full), tile.painter(), srgb8))


ROCK = painted("Rock", (0.30, 0.27, 0.24))
STONE = painted("Stone", (0.25, 0.24, 0.23))
WOOD = painted("Wood", (0.25, 0.17, 0.10))
ROCK_TILE = TILES[ROCK.name].meters
IRON = flat("Iron", (0.07, 0.07, 0.08))
GLOW = flat("Glow", (1.0, 0.70, 0.30), 1.0)

root = room.empty(ROOM)
steepest = [0.0]


class Wave:
    """A smooth value between -1 and 1 along a line that closes after its length."""

    def __init__(self, seed, length, period):
        rng = random.Random(seed)
        self.count = max(3, round(length / period))
        self.step = length / self.count
        self.values = [rng.uniform(-1.0, 1.0) for _ in range(self.count)]

    def __call__(self, station):
        position = station / self.step
        index = math.floor(position)
        t = position - index
        t = t * t * (3.0 - 2.0 * t)
        a, b = self.values[index % self.count], self.values[(index + 1) % self.count]
        return a + (b - a) * t


def skin(name, columns, stations, closed=False):
    """The rock's face over upright creases, each a list of points from its foot to its top, given
    in the order in which the open area lies on the left: triangles seen from the open area, in
    pieces of PIECE creases. No triangle leans more than MAXIMUM_LEAN from upright.

    The rock's tile runs along the face and up it: a corner's u is its crease's station, the
    distance along the foot line, counted to the right as the face is seen, and its v is its height,
    so the rock's beds lie level through the whole mine. A closed face has one station more, its
    length, and the stations are stretched so that the tile closes with the face."""
    count = len(columns)
    spans = count if closed else count - 1
    stretch = max(1, round(stations[-1] / ROCK_TILE)) * ROCK_TILE / stations[-1] if closed else 1.0
    limit = math.sin(math.radians(MAXIMUM_LEAN))
    for piece, start in enumerate(range(0, spans, PIECE)):
        part = Part("%s%02d" % (name, piece + 1), root)
        for k in range(start, min(start + PIECE, spans)):
            near, far = columns[k], columns[(k + 1) % count]
            u_near, u_far = -stations[k] * stretch, -stations[k + 1] * stretch
            for row in range(len(near) - 1):
                for corners in ((far[row], near[row], near[row + 1]), (far[row], near[row + 1], far[row + 1])):
                    a, b, c = (Vector(p) for p in corners)
                    normal = (b - a).cross(c - a)
                    if normal.length < 1e-9:
                        continue
                    steepest[0] = max(steepest[0], abs(normal.normalized().z))
                    if abs(normal.normalized().z) > limit:
                        raise SystemExit("%s leans more than %.0f degrees at %s." % (name, MAXIMUM_LEAN, tuple(a)))
                    part.add(corners, [(0, 1, 2)], ROCK, closed=False,
                             uvs=[[(u_far if p in far else u_near, p[2]) for p in corners]])


def stations_of(columns, closed=False):
    """The distance along the foot of a face at each of its creases, and at its end where it closes."""
    feet = [column[0] for column in columns] + ([columns[0][0]] if closed else [])
    result = [0.0]
    for a, b in zip(feet, feet[1:]):
        result.append(result[-1] + math.hypot(b[0] - a[0], b[1] - a[1]))
    return result


def cap(name, tops, backs):
    """The strip that closes the gap between the top of a face and the floor's edge behind it."""
    for piece, start in enumerate(range(0, len(tops) - 1, PIECE)):
        part = Part("%s%02d" % (name, piece + 1), root)
        for k in range(start, min(start + PIECE, len(tops) - 1)):
            corners = [tops[k], backs[k], backs[k + 1], tops[k + 1]]
            a, b, c = (Vector(p) for p in corners[:3])
            if (b - a).cross(c - a).z < 0.0:
                corners.reverse()
            part.add(corners, [(0, 1, 2), (0, 2, 3)], ROCK, closed=False)


def crease(rng, x, y, nx, ny, floor, low, top):
    """One upright crease of the rock's face at a point of its foot line, with the way into the
    rock: four points from below the floor to the top. The foot stands in front of the line, and
    each stretch leans back less than the terrain's side behind it, which leans 0.2 m per meter."""
    height = top - floor
    z1 = floor + height * rng.uniform(0.18, 0.34)
    z2 = floor + height * rng.uniform(0.54, 0.74)
    out0 = -rng.uniform(0.03, 0.13)
    out1 = out0 + (z1 - floor) * rng.uniform(-0.05, 0.15)
    out2 = out1 + (z2 - z1) * rng.uniform(0.0, 0.15)
    out3 = out2 + (top - z2) * rng.uniform(0.03, 0.15)
    return [(x + nx * out, y + ny * out, z) for out, z in ((out0, low), (out1, z1), (out2, z2), (out3, top))]


def broken(corners, rng):
    """A closed foot line as the points of the creases, each with the way into the rock: every
    corner of the line, and the straight runs between two corners broken at uneven distances."""
    points = []
    for k, (ax, ay) in enumerate(corners):
        bx, by = corners[(k + 1) % len(corners)]
        length = math.hypot(bx - ax, by - ay)
        count = max(1, round(length / rng.uniform(*COLUMN)))
        points.append((ax, ay))
        for step in range(1, count):
            t = (step + rng.uniform(-0.25, 0.25)) / count
            points.append((ax + (bx - ax) * t, ay + (by - ay) * t))
    result = []
    for k, (x, y) in enumerate(points):
        (ax, ay), (bx, by) = points[k - 1], points[(k + 1) % len(points)]
        # The open area lies on the left of the line, so the rock lies on its right.
        before, after = math.hypot(x - ax, y - ay), math.hypot(bx - x, by - y)
        nx = (y - ay) / before + (by - y) / after
        ny = -(x - ax) / before - (bx - x) / after
        size = math.hypot(nx, ny)
        result.append((x, y, nx / size, ny / size))
    return result


def rock_face():
    """The rock's face along the foot of the terrain's side: its foot below the floor, and its top
    over the rock's top, broken, so the terrain's side never shows through."""
    for index, line in enumerate(plan.contours()):
        rng = random.Random(1300 + index)
        points = broken(line, rng)
        count = len(points)
        inside = [(x - nx * 0.1, y - ny * 0.1) for x, y, nx, ny in points]
        floors = [plan.nearest(*point)[1] for point in inside]
        crest = Wave(1310 + index, float(count), 5.0)
        columns = []
        for k, (x, y, nx, ny) in enumerate(points):
            floor = floors[k]
            # Where the floor steps, as at the ledge's end, the face reaches down to the lower floor;
            # over the chasm it reaches down into the dark.
            low = min(floors[k - 1], floor, floors[(k + 1) % count]) - (2.2 if plan.in_chasm(*inside[k]) else 0.2)
            top = floor + plan.WALL_HEIGHT + 0.1 + 0.25 * crest(float(k)) + rng.uniform(-0.12, 0.2)
            columns.append(crease(rng, x, y, nx, ny, floor, low, top))
        skin("Rock", columns, stations_of(columns, closed=True), closed=True)


def ledge_and_ramp():
    """The two steep edges inside the hall: the ledge's face toward the hall's floor, and the side of
    the ramp that climbs to the ledge. Their tops are the floor's edge above them, and a strip of
    rock closes each top against that floor."""
    low, high = plan.HALL_FLOOR, plan.HALL_FLOOR + plan.WALL_HEIGHT
    rng = random.Random(1400)
    line = math.floor(plan.LEDGE_EDGE / plan.SAMPLE) * plan.SAMPLE   # the terrain's last low sample
    columns, x = [], plan.RAMP[0] + 0.15
    while x > plan.HALL[0] - 0.2:
        columns.append(crease(rng, x, line, 0.0, 1.0, low, low - 0.2, high))
        x -= rng.uniform(*COLUMN)
    skin("LedgeFace", columns, stations_of(columns))
    cap("LedgeEdge", [column[-1] for column in columns], [(column[-1][0], line + 0.56, high) for column in columns])

    line = math.floor(plan.RAMP[0] / plan.SAMPLE) * plan.SAMPLE
    columns, y = [], plan.RAMP[1] + 0.3
    while y < plan.LEDGE_EDGE + 0.3:
        rise = plan.WALL_HEIGHT * min(1.0, (y - plan.RAMP[1]) / (plan.RAMP[3] - plan.RAMP[1]))
        columns.append(crease(rng, line, y, 1.0, 0.0, low, low - 0.2, low + rise))
        y += rng.uniform(*COLUMN)
    skin("RampSide", columns, stations_of(columns))
    cap("RampEdge", [column[-1] for column in columns], [(line + 0.56, column[-1][1], column[-1][2]) for column in columns])


def pillar(name, x, y):
    """A pillar of rock that the miners left standing: wider at its foot and its head, its waist
    worn, and its head as square as the black the World closes it with."""
    rng = random.Random(sum(map(ord, name)))
    floor = plan.HALL_FLOOR
    half = plan.PILLAR_SIZE * 0.5
    part = Part(name, root)
    rings = []
    for z, middle, corner, loose in ((-0.15, 0.93, 0.86, 0.04), (0.4, 0.84, 0.74, 0.06), (1.15, 0.74, 0.66, 0.06),
                                     (1.9, 0.76, 0.70, 0.05), (plan.WALL_HEIGHT, half, half, 0.0)):
        ring = []
        for index in range(8):
            angle = math.radians(45.0 * index)
            # A side's middle lies on the square's side, a corner on its corner, drawn in by its measure.
            reach = (middle if index % 2 == 0 else corner * math.sqrt(2.0)) + rng.uniform(-loose, loose)
            ring.append((x + math.cos(angle) * reach, y + math.sin(angle) * reach, floor + z))
        rings.append(ring)
    # Around the pillar the tile closes after two widths: each of the eight sides takes a quarter.
    side = 2.0 * ROCK_TILE / 8.0
    for lower, upper in zip(rings, rings[1:]):
        for index in range(8):
            after = (index + 1) % 8
            corners = [lower[index], lower[after], upper[after], upper[index]]
            around = [index * side, (index + 1) * side, (index + 1) * side, index * side]
            uvs = [(u, p[2]) for u, p in zip(around, corners)]
            part.add(corners, [(0, 1, 2), (0, 2, 3)], ROCK, closed=False,
                     uvs=[[uvs[0], uvs[1], uvs[2]], [uvs[0], uvs[2], uvs[3]]])
    collision_block(name, part.obj, (x - half, y - half, floor), (x + half, y + half, floor + plan.WALL_HEIGHT))


def strut(part, a, b, width, depth, mat):
    """A straight timber between two points."""
    a, b = Vector(a), Vector(b)
    axis = (b - a).normalized()
    side = axis.cross(Vector((0.0, 0.0, 1.0)))
    side = side.normalized() if side.length > 1e-6 else Vector((1.0, 0.0, 0.0))
    up = side.cross(axis)
    verts = [tuple(end + side * sx * width * 0.5 + up * sy * depth * 0.5)
             for end in (a, b) for sx, sy in ((-1, -1), (1, -1), (1, 1), (-1, 1))]
    part.add(verts, [(0, 1, 2, 3), (4, 5, 6, 7), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)], mat)


def bridge():
    """The timber bridge over the chasm: planks across two beams, and a rail on each side."""
    x0, y0, x1, y1 = plan.BRIDGE
    top = plan.BRIDGE_TOP
    under = top - plan.BRIDGE_THICKNESS
    rng = random.Random(1500)
    deck = Part("BridgeDeck", root, layout="north")
    for y in (y0 + 0.35, y1 - 0.6):
        deck.block((x0, y, under - 0.26), (x1, y + 0.25, under + 0.01), WOOD)
    planks = 30
    pitch = (x1 - x0) / planks
    for index in range(planks):
        x = x0 + pitch * index
        deck.block((x + 0.012, y0 + rng.uniform(0.0, 0.05), under + 0.01),
                   (x + pitch - 0.012, y1 - rng.uniform(0.0, 0.05), top - rng.uniform(0.0, 0.012)), WOOD)
    collision_block("BridgeDeck", deck.obj, (x0, y0, under), (x1, y1, top))
    rail = plan.RAIL_THICKNESS
    for label, y in (("South", y0), ("North", y1 - rail)):
        part = Part("BridgeRail" + label, root)
        for index in range(5):
            x = x0 + 0.1 + (x1 - x0 - 0.3) * index / 4.0
            part.block((x, y, top), (x + 0.1, y + rail, top + plan.CURB_HEIGHT), WOOD)
        part.block((x0, y + 0.005, top + plan.CURB_HEIGHT - 0.09), (x1, y + rail - 0.005, top + plan.CURB_HEIGHT), WOOD)
        part.block((x0, y + 0.02, top + 0.2), (x1, y + rail - 0.02, top + 0.27), WOOD)
        collision_block("BridgeRail" + label, part.obj, (x0, y, top), (x1, y + rail, top + plan.CURB_HEIGHT))


def curbs():
    """The stone curbs on the chasm's rims beside the bridge, higher than a step. Each collides over
    its whole length, into the rock; it is drawn where it stands in the open."""
    floor = plan.UPPER_FLOOR
    width, height = plan.CURB_WIDTH, plan.CURB_HEIGHT
    south, north = plan.BRIDGE[1], plan.BRIDGE[3]
    edge = plan.PASSAGES[plan.CHASM_PASSAGE][1][0][1]
    rng = random.Random(1600)
    for side, x in (("West", plan.CHASM_WEST - 0.75), ("East", plan.CHASM_EAST + 0.25)):
        for end, y0, y1, open0, open1 in (("South", south - 2.0, south, edge - plan.PASSAGE_WIDTH * 0.5 - 0.1, south),
                                          ("North", north, north + 2.0, north, edge + plan.PASSAGE_WIDTH * 0.5 + 0.1)):
            name = "ChasmCurb" + side + end
            part = Part(name, root)
            outline = [(x + rng.uniform(0.0, 0.04), open0), (x + width - rng.uniform(0.0, 0.04), open0),
                       (x + width - rng.uniform(0.0, 0.04), open1), (x + rng.uniform(0.0, 0.04), open1)]
            tops = {corner: floor + height - rng.uniform(0.0, 0.07) for corner in outline}
            part.prism(outline, floor - 0.1, lambda px, py, tops=tops: tops[(px, py)], STONE)
            collision_block(name, part.obj, (x, y0, floor - 0.5), (x + width, y1, floor + height))


def frame(name, placement, ladder=False):
    """The timber of a framed opening: two posts and a lintel at the niche's mouth, with knee
    braces, and for the shaft a ladder on the black panel. The World adds the black behind it."""
    (fx, fy, fz), (ox, oy) = placement
    rx, ry = oy, -ox

    def at(across, out, up):
        return (fx + rx * across + ox * out, fy + ry * across + oy * out, fz + up)

    def block(part, across, out, up, mat=WOOD):
        a, b = at(across[0], out[0], up[0]), at(across[1], out[1], up[1])
        part.block(tuple(map(min, a, b)), tuple(map(max, a, b)), mat)
        return tuple(map(min, a, b)), tuple(map(max, a, b))

    half, post = plan.FRAME_WIDTH * 0.5, plan.FRAME_POST
    mouth = (plan.NICHE_DEPTH, plan.NICHE_DEPTH + post)
    clear = plan.FRAME_HEIGHT - plan.FRAME_LINTEL
    posts = Part(name + "Posts", root, layout="staves")
    for label, side in (("Left", -1.0), ("Right", 1.0)):
        low, high = block(posts, sorted((side * half, side * (half - post))), mouth, (-0.15, clear))
        collision_block(name + "Post" + label, posts.obj, (low[0], low[1], fz), high)
    top = Part(name + "Lintel", root, layout="north" if abs(ry) > 0.5 else "plain")
    block(top, (-half - 0.25, half + 0.25), (mouth[0] - 0.02, mouth[1] + 0.02), (clear, plan.FRAME_HEIGHT + 0.04))
    middle = (mouth[0] + mouth[1]) * 0.5
    for side in (-1.0, 1.0):
        strut(top, at(side * (half - post), middle, clear - 0.55), at(side * (half - post - 0.5), middle, clear), 0.1, 0.1, WOOD)
    if ladder:
        rails = Part(name + "Ladder", root, layout="staves")
        for side in (-1.0, 1.0):
            block(rails, sorted((side * 0.39, side * 0.45)), (0.01, 0.07), (0.0, plan.FRAME_HEIGHT))
        rungs = Part(name + "LadderRungs", root)
        step = 1
        while 0.3 * step < 2.5:
            block(rungs, (-0.39, 0.39), (0.02, 0.06), (0.3 * step - 0.025, 0.3 * step + 0.025))
            step += 1


def timber_set(name, x, y, along):
    """A set that holds the roof where a passage runs level: a post at each wall, a cap across them,
    and knee braces. The posts collide; the cap lies above a character's head."""
    floor = plan.nearest(x, y)[1]
    ax, ay = (1.0, 0.0) if along == "x" else (0.0, 1.0)
    cx, cy = ay, ax
    reach, half, clear = plan.PASSAGE_WIDTH * 0.5 - 0.22, 0.11, 2.42
    posts = Part(name + "Posts", root, layout="staves")
    cap = Part(name + "Cap", root, layout="north" if along == "x" else "plain")
    for label, side in (("A", -1.0), ("B", 1.0)):
        px, py = x + cx * reach * side, y + cy * reach * side
        if plan.nearest(px, py)[0] > -half:
            raise SystemExit("%s stands in the rock." % name)
        posts.block((px - half, py - half, floor - 0.15), (px + half, py + half, floor + clear), WOOD)
        collision_block(name + "Post" + label, posts.obj, (px - half, py - half, floor), (px + half, py + half, floor + clear))
        strut(cap, (px - cx * half * side, py - cy * half * side, floor + clear - 0.6),
              (px - cx * (half + 0.55) * side, py - cy * (half + 0.55) * side, floor + clear), 0.1, 0.1, WOOD)
    span = reach + 0.34
    low = (x - cx * span - ax * 0.12, y - cy * span - ay * 0.12, floor + clear)
    high = (x + cx * span + ax * 0.12, y + cy * span + ay * 0.12, floor + clear + 0.24)
    cap.block(low, high, WOOD)


rock_face()
ledge_and_ramp()
for number, (px, py) in enumerate(plan.PILLARS):
    pillar("Pillar%02d" % (number + 1), px, py)
bridge()
curbs()
frame("Entry", plan.ENTRY_FRAME)
frame("Shaft", plan.SHAFT_FRAME, ladder=True)
for number, (sx, sy, along) in enumerate((
        (19.5, 64.0, "x"), (26.0, 58.5, "y"), (26.0, 52.5, "y"), (71.0, 38.0, "x"), (70.0, 34.0, "y"),
        (80.0, 43.0, "y"), (80.0, 71.0, "y"), (80.0, 77.5, "y"), (99.5, 66.0, "x"), (113.0, 66.0, "x"),
        (116.0, 97.0, "y"), (116.0, 104.0, "y"))):
    timber_set("Set%02d" % (number + 1), sx, sy, along)
gap = TORCH_GAP
for number, (tx, ty) in enumerate((
        (11.0, plan.ENTRY[3] - gap), (23.5 + gap, 50.0), (44.0, plan.HALL[1] + gap), (plan.HALL[2] - gap, 42.5),
        (45.0, plan.HALL[3] - gap))):
    room.torch(root, "Torch%02d" % (number + 1), (tx, ty, plan.nearest(tx, ty)[1]), IRON, WOOD, GLOW,
               TORCH_WATTS, TORCH_REACH, FLAME)

print("The rock's steepest lean is %.1f degrees." % math.degrees(math.asin(steepest[0])))
room.finish(ROOM)
