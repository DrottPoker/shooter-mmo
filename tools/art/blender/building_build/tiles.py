"""The tiling textures of a building, hand-painted by this script.

Hand-painted means here: every stroke is placed by this script on purpose, the way a painter
places it, a block's rows of fill, its lit and shaded edges, its cracks and chips, a plank's grain
lines and knots, a slate's lip. A texture is one square tile that repeats, so a stroke that leaves
one edge of the tile comes in at the opposite edge. Nothing is filled from rules over the model's
faces: the generator lays the faces' UVs in meters over the tile's size, and the tile repeats.

Pure Python with numpy, without Blender, so the tests run it as it is. A painter returns its tile's
pixels in linear color, rows bottom up; srgb8() turns them into the 8-bit sRGB values an image
stores. KEEP_TILES gives each painted material of the pilot keep its painter, the size of its tile
in meters, and the height of a course of stones where it has courses. See Buildings in
docs/ART_PIPELINE.md.
"""
import math
import random
from collections import namedtuple

import numpy as np

N = 1024                    # a tile's size in pixels


def tone(color, factor, warm=0.0):
    return (color[0] * factor * (1.0 + warm), color[1] * factor, color[2] * factor * (1.0 - warm))


class Canvas:
    """A square tile, y up, in linear color. A stroke that leaves one edge comes in at the other.
    size: the tile's size in pixels, for a tile that covers more meters than the others."""

    def __init__(self, base, seed, size=N):
        self.size = size
        self.px = np.empty((size, size, 3), np.float32)
        self.px[:] = base
        self.rng = random.Random(seed)

    def stroke(self, points, radius, color, opacity=1.0, hardness=0.6, taper=0.0):
        """One brush stroke along a line of points: flat inside, soft at its edge, thinner at its ends."""
        xs, ys = [p[0] for p in points], [p[1] for p in points]
        if len(points) > 2 and max(max(xs) - min(xs), max(ys) - min(ys)) + 2 * radius + 4 > self.size - 4:
            # A stroke about as wide as the tile is painted in halves, so its pixels modulo the tile
            # never repeat within one half.
            middle = len(points) // 2
            self.stroke(points[:middle + 1], radius, color, opacity, hardness, taper)
            self.stroke(points[middle:], radius, color, opacity, hardness, taper)
            return
        dabs = []
        for (x0, y0), (x1, y1) in zip(points, points[1:]):
            steps = max(1, int(math.hypot(x1 - x0, y1 - y0) / max(1.0, radius * 0.3)))
            dabs += [(x0 + (x1 - x0) * i / steps, y0 + (y1 - y0) * i / steps) for i in range(steps)]
        dabs.append(points[-1])
        x_lo, x_hi = int(math.floor(min(xs) - radius - 2)), int(math.ceil(max(xs) + radius + 2))
        y_lo, y_hi = int(math.floor(min(ys) - radius - 2)), int(math.ceil(max(ys) + radius + 2))
        gx = np.arange(x_lo, x_hi, dtype=np.float32)[None, :]
        gy = np.arange(y_lo, y_hi, dtype=np.float32)[:, None]
        mask = np.zeros((y_hi - y_lo, x_hi - x_lo), np.float32)
        last = max(1, len(dabs) - 1)
        for i, (x, y) in enumerate(dabs):
            r = radius * (1.0 - taper * abs(2.0 * i / last - 1.0))
            a0, a1 = max(0, int(x - r - 2) - x_lo), min(mask.shape[1], int(x + r + 3) - x_lo)
            b0, b1 = max(0, int(y - r - 2) - y_lo), min(mask.shape[0], int(y + r + 3) - y_lo)
            distance = np.sqrt((gx[:, a0:a1] - x) ** 2 + (gy[b0:b1] - y) ** 2)
            dab = np.clip((r - distance) / (r * (1.0 - hardness) + 0.75), 0.0, 1.0)
            np.maximum(mask[b0:b1, a0:a1], dab, out=mask[b0:b1, a0:a1])
        # The stroke's pixels taken modulo the tile: what leaves one edge comes in at the other.
        index = np.ix_(np.arange(y_lo, y_hi) % self.size, np.arange(x_lo, x_hi) % self.size)
        alpha = (mask * opacity)[:, :, None]
        self.px[index] = self.px[index] * (1.0 - alpha) + np.asarray(color, np.float32) * alpha

    def line(self, x0, y0, x1, y1, sway):
        """The path of a hand-drawn line: straight, with a small sway on the way."""
        length = math.hypot(x1 - x0, y1 - y0)
        pieces = max(2, int(length / 55.0))
        nx, ny = -(y1 - y0) / length, (x1 - x0) / length
        points = []
        for i in range(pieces + 1):
            offset = self.rng.uniform(-sway, sway) if 0 < i < pieces else 0.0
            points.append((x0 + (x1 - x0) * i / pieces + nx * offset, y0 + (y1 - y0) * i / pieces + ny * offset))
        return points


MORTAR = (0.13, 0.12, 0.105)


def paint_block(c, x0, y0, x1, y1, color, gap, crack=None, chip=None, rough=1.0):
    """One stone: rows of fill, mottling, a lit top and left edge, a shaded bottom and right edge."""
    rng = c.rng
    x0, y0, x1, y1 = x0 + gap, y0 + gap, x1 - gap, y1 - gap
    height = y1 - y0
    r = min(34.0, height * 0.5)
    rows = max(2, int(math.ceil((height - 2 * r) / (r * 0.85))) + 1)
    for row in range(rows):
        y = y0 + r + (height - 2 * r) * row / (rows - 1)
        c.stroke(c.line(x0 + r, y, x1 - r, y, r * 0.12), r,
                 tone(color, 1.0 + rng.uniform(-0.02, 0.02) * rough, rng.uniform(-0.01, 0.01)), 1.0, 0.8)
    # The stone's roundness: lighter above its middle, darker below.
    c.stroke(c.line(x0 + r, y1 - height * 0.28, x1 - r, y1 - height * 0.28, 3.0), height * 0.22,
             tone(color, 1.08), 0.35, 0.05)
    c.stroke(c.line(x0 + r, y0 + height * 0.24, x1 - r, y0 + height * 0.24, 3.0), height * 0.22,
             tone(color, 0.88), 0.40, 0.05)
    for _ in range(int(6 * rough)):
        x, y = rng.uniform(x0 + r, x1 - r), rng.uniform(y0 + r * 0.8, y1 - r * 0.8)
        reach = rng.uniform(15.0, 50.0)
        c.stroke(c.line(x - reach, y - rng.uniform(-25.0, 25.0), x + reach, y + rng.uniform(-25.0, 25.0), 5.0),
                 r * rng.uniform(0.3, 0.6),
                 tone(color, 1.0 + rng.choice((-1.0, 1.0)) * rng.uniform(0.06, 0.12) * rough), 0.4, 0.3, 0.6)
    edge = max(4.0, height * 0.035)
    c.stroke(c.line(x0 + r * 0.5, y1 - edge, x1 - r * 0.5, y1 - edge, 1.5), edge, tone(color, 1.20), 0.70, 0.5, 0.3)
    c.stroke(c.line(x0 + edge, y0 + r * 0.5, x0 + edge, y1 - r * 0.5, 1.5), edge, tone(color, 1.10), 0.45, 0.5, 0.3)
    c.stroke(c.line(x0 + r * 0.5, y0 + edge, x1 - r * 0.5, y0 + edge, 1.5), edge * 1.2, tone(color, 0.70), 0.70, 0.5, 0.3)
    c.stroke(c.line(x1 - edge, y0 + r * 0.5, x1 - edge, y1 - r * 0.5, 1.5), edge, tone(color, 0.80), 0.50, 0.5, 0.3)
    if crack is not None:
        # A crack from the top edge down: a dark line with a lit lip beside it.
        cx, lean, depth = crack
        top, bottom = (x0 + (x1 - x0) * cx, y1 - 2.0), (x0 + (x1 - x0) * cx + lean, y1 - height * depth)
        knee = ((top[0] + bottom[0]) * 0.5 + lean * 0.4, (top[1] + bottom[1]) * 0.5)
        c.stroke([top, knee, bottom], 2.2, tone(color, 0.45), 0.85, 0.6, 0.7)
        c.stroke([(top[0] + 3, top[1]), (knee[0] + 3, knee[1]), (bottom[0] + 3, bottom[1])], 1.4,
                 tone(color, 1.22), 0.5, 0.6, 0.7)
    if chip is not None:
        # A corner that broke off shows the mortar, with a lit break.
        corner_x, corner_y = (x0 if chip[0] < 0 else x1), (y0 if chip[1] < 0 else y1)
        c.stroke([(corner_x, corner_y), (corner_x - chip[0] * 6, corner_y - chip[1] * 6)], 11.0, MORTAR, 0.9, 0.7)
        c.stroke([(corner_x - chip[0] * 15, corner_y - chip[1] * 4), (corner_x - chip[0] * 4, corner_y - chip[1] * 15)],
                 2.0, tone(color, 1.2), 0.5, 0.6)


def paint_courses(c, color, size_m, course_m, courses, gap, rough=1.0):
    """Courses of stones. courses: (start, [(length, tone, warm, crack, chip)]) with lengths in meters."""
    scale = c.size / size_m
    for index, (start, blocks) in enumerate(courses):
        x = start * scale
        for length, factor, warm, crack, chip in blocks:
            paint_block(c, x, index * course_m * scale, x + length * scale, (index + 1) * course_m * scale,
                        tone(color, factor, warm), gap, crack, chip, rough)
            x += length * scale


def paint_plank(c, y0, y1, color, joints, knots, gap, nails=False):
    """One plank across the whole tile: fill strokes along the grain, grain lines, edges, joints, knots."""
    rng = c.rng
    y0, y1 = y0 + gap, y1 - gap
    height = y1 - y0
    r = max(6.0, height / 7.0)
    rows = int(math.ceil((height - 2 * r) / (r * 0.75))) + 1
    for row in range(rows):
        y = y0 + r + (height - 2 * r) * row / (rows - 1)
        c.stroke(c.line(0.0, y, c.size, y, r * 0.2), r, tone(color, 1.0 + rng.uniform(-0.07, 0.07)), 1.0, 0.75)
    for _ in range(6):
        y = rng.uniform(y0 + 4.0, y1 - 4.0)
        start = rng.uniform(0.0, c.size)
        c.stroke(c.line(start, y, start + rng.uniform(250.0, 700.0), y + rng.uniform(-5.0, 5.0), 2.5), 1.7,
                 tone(color, 0.68), 0.5, 0.5, 0.8)
    for _ in range(3):
        y = rng.uniform(y0 + 4.0, y1 - 4.0)
        start = rng.uniform(0.0, c.size)
        c.stroke(c.line(start, y, start + rng.uniform(200.0, 500.0), y + rng.uniform(-4.0, 4.0), 2.0), 2.2,
                 tone(color, 1.18), 0.35, 0.4, 0.8)
    c.stroke(c.line(0.0, y1 - 2.5, c.size, y1 - 2.5, 0.8), 2.6, tone(color, 1.25), 0.55, 0.5)
    c.stroke(c.line(0.0, y0 + 3.0, c.size, y0 + 3.0, 0.8), 3.2, tone(color, 0.58), 0.65, 0.5)
    for x, size in knots:
        knot_y = (y0 + y1) * 0.5 + rng.uniform(-0.15, 0.15) * height
        for ring, (factor, alpha) in enumerate(((0.75, 0.45), (0.62, 0.5))):
            rx, ry = size * (2.4 - ring * 0.8), size * (1.3 - ring * 0.35)
            c.stroke([(x + rx * math.cos(a * math.pi / 8), knot_y + ry * math.sin(a * math.pi / 8)) for a in range(17)],
                     1.6, tone(color, factor), alpha, 0.5)
        c.stroke([(x - size * 0.3, knot_y), (x + size * 0.3, knot_y)], size * 0.55, tone(color, 0.40), 0.9, 0.6)
    for x in joints:
        c.stroke(c.line(x, y0, x, y1, 0.6), 2.4, tone(color, 0.35), 0.9, 0.6)
        c.stroke(c.line(x + 4.0, y0 + 3.0, x + 4.0, y1 - 3.0, 0.6), 1.6, tone(color, 1.2), 0.4, 0.5)
        if nails:
            for side in (-1.0, 1.0):
                for nail_y in (y0 + height * 0.25, y0 + height * 0.75):
                    nx = x + side * 18.0
                    c.stroke([(nx, nail_y), (nx + 0.5, nail_y)], 4.2, (0.05, 0.045, 0.04), 0.9, 0.7)
                    c.stroke([(nx - 1.2, nail_y + 1.4), (nx - 0.7, nail_y + 1.4)], 1.3, (0.45, 0.42, 0.38), 0.8, 0.6)


def stone():
    """Six courses of 0.55 m in a tile of 3.3 m, so a storey's wall above its base is six whole courses."""
    c = Canvas(MORTAR, 11)
    crack, long_crack, short_crack = (0.4, 14.0, 0.55), (0.7, -18.0, 0.8), (0.3, -10.0, 0.4)
    paint_courses(c, (0.44, 0.42, 0.37), 3.3, 0.55, [
        (0.00, [(0.90, 1.00, 0.00, None, None), (0.70, 0.86, 0.03, None, (1, -1)), (1.00, 1.08, -0.02, crack, None),
                (0.70, 0.94, 0.02, None, None)]),
        (0.45, [(0.80, 1.12, 0.02, None, None), (1.10, 0.92, -0.03, None, None), (0.60, 0.82, 0.03, None, (-1, 1)),
                (0.80, 1.03, 0.00, None, None)]),
        (0.15, [(1.00, 0.90, 0.03, long_crack, None), (0.75, 1.14, 0.00, None, None), (0.85, 0.98, -0.03, None, None),
                (0.70, 0.84, 0.01, None, (1, 1))]),
        (0.60, [(0.70, 1.06, -0.02, None, None), (0.90, 0.88, 0.02, None, None), (0.90, 1.10, 0.03, short_crack, None),
                (0.80, 0.95, -0.01, None, None)]),
        (0.30, [(0.85, 0.93, 0.00, None, (-1, -1)), (0.65, 1.09, 0.03, None, None), (1.00, 0.85, -0.02, None, None),
                (0.80, 1.02, 0.02, None, None)]),
        (0.75, [(0.75, 1.13, 0.01, None, None), (0.95, 0.96, -0.03, None, None), (0.70, 0.87, 0.02, crack, None),
                (0.90, 1.04, 0.00, None, None)]),
    ], 3.0)
    return c.px


def stone_dark():
    """Four courses of 0.3 m in a tile of 1.2 m: a wall's base is one course."""
    c = Canvas((0.07, 0.065, 0.06), 23)
    paint_courses(c, (0.27, 0.26, 0.25), 1.2, 0.3, [
        (0.00, [(0.65, 1.00, 0.00, None, None), (0.55, 0.90, 0.01, None, (1, 1))]),
        (0.30, [(0.55, 1.08, -0.01, (0.6, 12.0, 0.6), None), (0.65, 0.95, 0.00, None, None)]),
        (0.10, [(0.60, 0.92, 0.01, None, (-1, 1)), (0.60, 1.05, -0.01, None, None)]),
        (0.45, [(0.70, 1.02, 0.00, None, None), (0.50, 0.88, 0.01, (0.4, -9.0, 0.5), None)]),
    ], 5.0, 1.5)
    return c.px


def wood():
    """Five planks of 0.2 m along a tile of 1 m."""
    c = Canvas((0.035, 0.02, 0.012), 37)
    color, width = (0.38, 0.24, 0.13), N / 5.0
    planks = [(0.92, [360], [(820, 9.0)]), (1.06, [800], []), (0.97, [150], [(560, 11.0)]),
              (1.10, [610], []), (0.88, [920], [(300, 8.0)])]
    for index, (factor, joints, knots) in enumerate(planks):
        paint_plank(c, index * width, (index + 1) * width, tone(color, factor), joints, knots, 3.0)
    return c.px


def floor():
    """Eight nailed boards of 0.25 m along a tile of 2 m."""
    c = Canvas((0.05, 0.035, 0.025), 41)
    color, width = (0.36, 0.27, 0.18), N / 8.0
    boards = [(1.00, [200], []), (0.92, [640], [(380, 7.0)]), (1.06, [90, 830], []), (0.96, [480], []),
              (1.08, [720], [(180, 8.0)]), (0.90, [310], []), (1.03, [940], []), (0.95, [560], [(860, 6.0)])]
    for index, (factor, joints, knots) in enumerate(boards):
        paint_plank(c, index * width, (index + 1) * width, tone(color, factor, 0.01 * (index % 3 - 1)),
                    joints, knots, 2.5, True)
    return c.px


def roof():
    """Slates in rows, each row lying over the one below: a lit lower lip, a shadow under the row above."""
    c = Canvas((0.05, 0.07, 0.10), 53)
    color, rng = (0.15, 0.21, 0.31), c.rng
    row_h, slate_w = N / 5.0, N / 6.0
    tones = [[1.00, 0.90, 1.08, 0.95, 1.04, 0.88], [0.94, 1.06, 0.98, 1.10, 0.90, 1.02],
             [1.05, 0.96, 0.89, 1.03, 1.09, 0.93], [0.91, 1.04, 1.00, 0.87, 1.06, 0.97],
             [1.07, 0.93, 1.02, 0.96, 0.90, 1.05]]
    for row in range(5):
        y0 = row * row_h
        for index in range(6):
            x0 = (index + 0.5 * (row % 2)) * slate_w + 3.0
            x1 = x0 + slate_w - 6.0
            own = tone(color, tones[row][index], 0.02 * ((index + row) % 3 - 1))
            r = (x1 - x0) / 6.0
            for column in range(5):
                x = x0 + r + (x1 - x0 - 2 * r) * column / 4.0
                c.stroke(c.line(x, y0 + 5.0 + r, x, y0 + row_h + 6.0, 2.0), r,
                         tone(own, 1.0 + rng.uniform(-0.05, 0.05)), 1.0, 0.8)
            for _ in range(3):
                x = rng.uniform(x0 + 8.0, x1 - 8.0)
                c.stroke(c.line(x, y0 + 30.0, x + rng.uniform(-6.0, 6.0), y0 + row_h - 20.0, 2.0), 2.0,
                         tone(own, rng.choice((0.8, 1.15))), 0.3, 0.4, 0.8)
            c.stroke(c.line(x0 + 10.0, y0 + 11.0, x1 - 10.0, y0 + 11.0, 1.0), 3.5, tone(own, 1.30), 0.6, 0.5, 0.3)
            c.stroke(c.line(x0 + 4.0, y0 + 20.0, x0 + 4.0, y0 + row_h - 10.0, 1.0), 2.2, tone(own, 1.12), 0.4, 0.5)
        # The shadow that the row above casts on this row's upper end.
        c.stroke(c.line(0.0, y0 + row_h - 8.0, N, y0 + row_h - 8.0, 1.5), 13.0, tone(color, 0.38), 0.6, 0.15)
    return c.px


def cloth():
    """A woven red cloth with soft folds."""
    c = Canvas((0.60, 0.10, 0.10), 67)
    color = (0.60, 0.10, 0.10)
    for y in range(16, N, 32):
        c.stroke(c.line(0.0, y, N, y, 0.6), 1.3, tone(color, 0.82), 0.25, 0.5)
    for x, factor, radius, alpha in ((120, 0.55, 40.0, 0.55), (520, 0.60, 34.0, 0.50), (800, 0.52, 44.0, 0.55),
                                     (300, 1.40, 30.0, 0.40), (660, 1.30, 26.0, 0.35), (940, 1.45, 30.0, 0.40)):
        c.stroke(c.line(x, 0.0, x + 12.0, N, 6.0), radius, tone(color, factor), alpha, 0.05)
    return c.px


# A painted material's painter, its tile's size in meters, and the height of one course of
# stones in meters, or None.
Tile = namedtuple("Tile", "painter meters course")
KEEP_TILES = {
    "M_PilotKeep_Stone": Tile(stone, 3.3, 0.55),
    "M_PilotKeep_StoneDark": Tile(stone_dark, 1.2, 0.3),
    "M_PilotKeep_Wood": Tile(wood, 1.0, None),
    "M_PilotKeep_Floor": Tile(floor, 2.0, None),
    "M_PilotKeep_Roof": Tile(roof, 1.5, None),
    "M_PilotKeep_Cloth": Tile(cloth, 0.5, None),
}


def image_name(material):
    """The image of a painted material: M_PilotKeep_Stone paints T_PilotKeep_Stone."""
    return "T_" + material[len("M_"):]


def srgb8(linear):
    """Linear colors as the 8-bit sRGB values an image stores."""
    linear = np.clip(linear, 0.0, 1.0)
    encoded = np.where(linear <= 0.0031308, linear * 12.92, 1.055 * np.power(linear, 1.0 / 2.4) - 0.055)
    return np.round(encoded * 255.0).astype(np.uint8)
