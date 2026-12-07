"""The plan of the quarry mine of Development World 2: its open area and the floor's height, as the
World builder lays its terrain, so the mine's model stands on that terrain.

Pure Python, without Blender. Every measure is in the room's space: the origin is the south-west
corner of the place quarry-mine, X east, Y north (Unity +Z), Z up, so a point (x, y) of the plan is
the World's (ORIGIN[0] + x, ORIGIN[1] + y). The numbers mirror the Mine constants and the MineGround
of src/Client/Assets/Editor/DevelopmentWorlds/DevelopmentWorld2Builder.Mine.cs; the World's tests
compare the model with the terrain. See Underground Rooms in docs/ART_PIPELINE.md.
"""
import math

ORIGIN = (300.0, 1000.0)
SIZE = 128.0
SAMPLE = 0.5                # the terrain has a height every 0.5 m
WALL_HEIGHT = 2.5           # the top of the rock above the floor beside it
WALL_RISE = 0.5             # the rock's side rises over this distance from the open area
PASSAGE_WIDTH = 5.0

# Rectangles are (x0, y0, x1, y1).
ENTRY, ENTRY_FLOOR = (4.0, 61.5, 15.0, 66.5), 4.0
HALL, HALL_FLOOR = (34.0, 34.0, 62.0, 56.0), 4.0
LEDGE_EDGE = 51.25          # north of it the hall's floor is the ledge, WALL_HEIGHT higher
RAMP = (56.75, 44.25, 62.0, 51.25)
DRIFT_ROOM, DRIFT_FLOOR = (62.0, 6.0, 86.0, 18.0), 2.0
SHAFT_ROOM, SHAFT_FLOOR = (108.0, 110.0, 122.0, 122.0), 7.0
UPPER_FLOOR = 9.0
PILLARS = ((40.0, 39.0), (48.0, 39.0), (40.0, 46.0), (48.0, 46.0))
PILLAR_SIZE = 1.6

# A passage: its center line, and its floor as (distance along the line, height): flat before the
# first and after the last, eased between two.
PASSAGES = (
    ("EntryToHall", ((13.0, 64.0), (26.0, 64.0), (26.0, 44.5), (36.0, 44.5)), ((0.0, ENTRY_FLOOR),)),
    ("Climb", ((60.0, 38.0), (80.0, 38.0), (80.0, 82.0)), ((26.0, HALL_FLOOR), (50.0, UPPER_FLOOR))),
    ("Drift", ((70.0, 38.0), (70.0, 16.0)), ((6.0, HALL_FLOOR), (18.0, DRIFT_FLOOR))),
    ("Hairpin", ((80.0, 82.0), (96.0, 66.0)), ((0.0, UPPER_FLOOR),)),
    ("Chasm", ((96.0, 66.0), (116.0, 66.0)), ((0.0, UPPER_FLOOR),)),
    ("ToShaft", ((116.0, 66.0), (116.0, 112.0)), ((8.0, UPPER_FLOOR), (28.0, SHAFT_FLOOR))),
)
CHASM_PASSAGE = 4
CHASM_WEST, CHASM_EAST, CHASM_DEPTH = 103.25, 109.25, 15.0

# The bridge's deck over the chasm, the curbs on both rims, and the rails.
BRIDGE = (102.0, 64.5, 110.5, 67.5)
BRIDGE_TOP = UPPER_FLOOR + 0.05
BRIDGE_THICKNESS = 0.2
CURB_HEIGHT, CURB_WIDTH = 0.5, 0.5
RAIL_THICKNESS = 0.1

# A framed opening: the middle of its black panel's front on the floor, and the way out of the rock.
FRAME_WIDTH, FRAME_HEIGHT, FRAME_POST, FRAME_LINTEL, NICHE_DEPTH = 2.4, 2.6, 0.25, 0.2, 1.4
ENTRY_FRAME = ((4.25, 64.0, ENTRY_FLOOR), (1.0, 0.0))
SHAFT_FRAME = ((115.0, 121.75, SHAFT_FLOOR), (0.0, -1.0))


def _rectangle_distance(x, y, rectangle):
    x0, y0, x1, y1 = rectangle
    outside_x, outside_y = max(x0 - x, x - x1), max(y0 - y, y - y1)
    outside = math.hypot(max(outside_x, 0.0), max(outside_y, 0.0))
    return outside if outside > 0.0 else max(outside_x, outside_y)


def _floor_at(floor, station):
    if station <= floor[0][0]:
        return floor[0][1]
    for (s0, h0), (s1, h1) in zip(floor, floor[1:]):
        if station <= s1:
            t = (station - s0) / (s1 - s0)
            return h0 + (h1 - h0) * (t * t * (3.0 - 2.0 * t))
    return floor[-1][1]


def _passage(x, y, points, floor):
    """The distance from a passage's center line, and the floor's height where it is nearest."""
    best, station, travelled = float("inf"), 0.0, 0.0
    for (ax, ay), (bx, by) in zip(points, points[1:]):
        dx, dy = bx - ax, by - ay
        length = math.hypot(dx, dy)
        t = min(1.0, max(0.0, ((x - ax) * dx + (y - ay) * dy) / (length * length)))
        distance = math.hypot(x - (ax + dx * t), y - (ay + dy * t))
        if distance < best:
            best, station = distance, travelled + t * length
        travelled += length
    return best, _floor_at(floor, station)


def _hall_floor(x, y):
    """The hall's floor, the ledge along its north wall, and the ramp up to the ledge."""
    if y >= LEDGE_EDGE:
        return HALL_FLOOR + WALL_HEIGHT
    if x >= RAMP[0] and y >= RAMP[1]:
        return HALL_FLOOR + WALL_HEIGHT * (y - RAMP[1]) / (RAMP[3] - RAMP[1])
    return HALL_FLOOR


def nearest(x, y):
    """The signed distance of a point from the open area, negative inside, the floor of the part
    that is nearest, and that part's index among the passages, or -1 for a rectangle."""
    best, floor, part = _rectangle_distance(x, y, ENTRY), ENTRY_FLOOR, -1
    hall = _rectangle_distance(x, y, HALL)
    if hall < best:
        clamped = (min(max(x, HALL[0]), HALL[2]), min(max(y, HALL[1]), HALL[3]))
        best, floor, part = hall, _hall_floor(*clamped), -1
    for rectangle, height in ((DRIFT_ROOM, DRIFT_FLOOR), (SHAFT_ROOM, SHAFT_FLOOR)):
        distance = _rectangle_distance(x, y, rectangle)
        if distance < best:
            best, floor, part = distance, height, -1
    for index, (_, points, control) in enumerate(PASSAGES):
        distance, height = _passage(x, y, points, control)
        distance -= PASSAGE_WIDTH * 0.5
        if distance < best:
            best, floor, part = distance, height, index
    return best, floor, part


def in_chasm(x, y):
    distance, _, part = nearest(x, y)
    return distance <= 0.0 and part == CHASM_PASSAGE and CHASM_WEST < x < CHASM_EAST


def height(x, y):
    """The terrain's height at a sample: the floor in the open area, the chasm's bottom in it, and
    the rock's side and top outside."""
    distance, floor, part = nearest(x, y)
    if distance <= 0.0:
        return floor - CHASM_DEPTH if part == CHASM_PASSAGE and CHASM_WEST < x < CHASM_EAST else floor
    return floor + WALL_HEIGHT * min(1.0, distance / WALL_RISE)


def outward(x, y, reach=0.05):
    """The direction away from the open area at a point near its edge: the distance's gradient."""
    dx = nearest(x + reach, y)[0] - nearest(x - reach, y)[0]
    dy = nearest(x, y + reach)[0] - nearest(x, y - reach)[0]
    length = math.hypot(dx, dy)
    return (dx / length, dy / length) if length > 1e-9 else (0.0, 0.0)


STEP_CUT = 2 * SAMPLE       # a step of the foot line is cut straight over at most this length


def contours():
    """The foot of the rock's side as closed lines of (x, y) corners with the open area on their
    left. The terrain is level only in a cell whose four samples all lie in the open area, and it
    rises somewhere in every other cell, whichever way the cell is split into triangles, so the
    foot is the edge of those level cells. Where the open area's edge runs askew or round, that
    edge is a stair of single samples. Each step is cut straight, from the end of its short side to
    at most STEP_CUT along its long side: the cut lies in the level cells, in front of everything
    that rises."""
    count = int(round(SIZE / SAMPLE))
    inside = [[nearest(i * SAMPLE, j * SAMPLE)[0] <= 0.0 for j in range(count + 1)] for i in range(count + 1)]

    def level(i, j):
        return (0 <= i < count and 0 <= j < count
                and inside[i][j] and inside[i + 1][j] and inside[i + 1][j + 1] and inside[i][j + 1])

    # Each side of a level cell that has no level cell beyond it, run with the cell on its left.
    following = {}
    for i in range(count):
        for j in range(count):
            if not level(i, j):
                continue
            for beyond, start, end in (((i, j - 1), (i, j), (i + 1, j)), ((i + 1, j), (i + 1, j), (i + 1, j + 1)),
                                       ((i, j + 1), (i + 1, j + 1), (i, j + 1)), ((i - 1, j), (i, j + 1), (i, j))):
                if not level(*beyond):
                    following.setdefault(start, []).append(end)

    def corners(line):
        return [point for k, point in enumerate(line) if abs(_turn(line[k - 1], point, line[(k + 1) % len(line)])) > 1e-9]

    lines = []
    while following:
        start = min(following)
        line, previous, current = [], None, start
        while True:
            line.append(current)
            choices = following[current]
            # Where two level cells touch at a corner only, the line stays with its own cell: it turns left.
            choice = max(choices, key=lambda end: _turn(previous, current, end)) if previous and len(choices) > 1 else choices[0]
            choices.remove(choice)
            if not choices:
                del following[current]
            previous, current = current, choice
            if current == start:
                break
        line = corners([(i * SAMPLE, j * SAMPLE) for i, j in line])
        cut, removed = [], False
        for k, point in enumerate(line):
            before, after = line[k - 1], line[(k + 1) % len(line)]
            sides = math.dist(before, point), math.dist(point, after)
            removed = _turn(before, point, after) > 0.0 and min(sides) <= SAMPLE + 1e-9 and not removed
            if not removed:
                cut.append(point)
                continue
            # The corner of a step: the line leaves its sides at most STEP_CUT from the corner.
            for end, side in ((before, sides[0]), (after, sides[1])):
                if side > STEP_CUT + 1e-9:
                    t = STEP_CUT / side
                    cut.append((point[0] + (end[0] - point[0]) * t, point[1] + (end[1] - point[1]) * t))
        lines.append(corners(cut))
    return lines


def _turn(a, b, c):
    """Positive where the way from a over b to c turns left: twice the area of the triangle."""
    return (b[0] - a[0]) * (c[1] - b[1]) - (b[1] - a[1]) * (c[0] - b[0])
