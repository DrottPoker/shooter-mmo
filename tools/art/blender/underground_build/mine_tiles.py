"""The tiling textures of the quarry mine, hand-painted by this script the way tiles.py of
building_build paints the keep's: every stroke is placed on purpose, and a stroke that leaves one
edge of a tile comes in at the opposite edge.

Pure Python with numpy, without Blender. A painter returns its tile's pixels in linear color, rows
bottom up. mine_tiles() gives each painted material of the mine its painter and the size of its tile
in meters. See Underground Rooms in docs/ART_PIPELINE.md.
"""
import math
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from room_tiles import N, Canvas, Tile, dressed_stone, image_name, srgb8, tone  # noqa: E402,F401

ROCK_TILE = 3.0             # the rock's tile in meters: a face of WALL_HEIGHT shows most of it once
ROCK = (0.20, 0.175, 0.15)
STONE = (0.16, 0.15, 0.14)
TIMBER = (0.15, 0.095, 0.055)
RUST = (0.30, 0.13, 0.05)

# The rock's beds, bottom up: the height of each bed's top in pixels, and its tone and warmth. The
# last bed ends at the tile's top, where the first begins again.
BEDS = ((228, 0.90, 0.00), (392, 1.07, 0.03), (700, 0.95, -0.02), (858, 1.10, 0.03), (N, 0.99, 0.01))


def _joint(top, x):
    """The height of a bed's top at x: it rolls, and comes back to itself at the tile's edge."""
    turn = 2.0 * math.pi * x / N
    return top + 13.0 * math.sin(turn + top) + 7.0 * math.sin(3.0 * turn + 2.0 * top)


def _facet(c, corners, color, opacity):
    """A flat face of the rock: a shape with straight sides, its corners counterclockwise, of one
    tone and with a crisp edge. What leaves one edge of the tile comes in at the other."""
    xs, ys = [p[0] for p in corners], [p[1] for p in corners]
    x_lo, x_hi = int(math.floor(min(xs))) - 1, int(math.ceil(max(xs))) + 2
    y_lo, y_hi = int(math.floor(min(ys))) - 1, int(math.ceil(max(ys))) + 2
    gx = np.arange(x_lo, x_hi, dtype=np.float32)[None, :]
    gy = np.arange(y_lo, y_hi, dtype=np.float32)[:, None]
    mask = np.ones((y_hi - y_lo, x_hi - x_lo), np.float32)
    for (ax, ay), (bx, by) in zip(corners, corners[1:] + corners[:1]):
        inside = ((bx - ax) * (gy - ay) - (by - ay) * (gx - ax)) / math.hypot(bx - ax, by - ay)
        mask = np.minimum(mask, np.clip(inside + 0.5, 0.0, 1.0))
    index = np.ix_(np.arange(y_lo, y_hi) % N, np.arange(x_lo, x_hi) % N)
    alpha = (mask * opacity)[:, :, None]
    c.px[index] = c.px[index] * (1.0 - alpha) + np.asarray(color, np.float32) * alpha


def rock(color, seed):
    """Rock as the picks left it: a few beds that lie nearly level, each of its own tone, broken
    into flat faces that catch the light on their upper edge, with the joints between two beds open
    in places, cracks across them, the picks' marks in rows, and rust that ran down from a joint."""
    c = Canvas(tone(color, 0.9), seed)
    rng = c.rng
    low = -40
    for top, factor, warm in BEDS:
        own = tone(color, factor, warm)
        radius = 34.0
        rows = int(math.ceil((top + 40 - low) / (radius * 0.8)))
        for row in range(rows):
            y = low + (top + 40 - low) * row / (rows - 1)
            path = [(x, _joint(y, x) if row == rows - 1 else y) for x in range(0, N + 1, 64)]
            c.stroke(path, radius, tone(own, 1.0 + rng.uniform(-0.04, 0.04)), 1.0, 0.7)
        low = top
    # Large soft patches, so no two meters of a face are of one tone.
    for _ in range(16):
        x, y, reach = rng.uniform(0.0, N), rng.uniform(0.0, N), rng.uniform(60.0, 200.0)
        c.stroke(c.line(x, y, x + reach, y + rng.uniform(-60.0, 60.0), 10.0), rng.uniform(60.0, 120.0),
                 tone(color, rng.choice((0.72, 1.24)), rng.uniform(-0.03, 0.05)), 0.30, 0.05, 0.4)
    # The flat faces the rock broke into, the large ones first: each of one tone, with a dark edge
    # where it faces down and a lit one where it faces up, as the light falls from above.
    for number in range(110):
        x, y = rng.uniform(0.0, N), rng.uniform(0.0, N)
        size = 1.0 - 0.6 * number / 110.0
        rx, ry = rng.uniform(46.0, 120.0) * size, rng.uniform(22.0, 56.0) * size
        lean = math.radians(rng.uniform(-30.0, 30.0))
        count = rng.randint(4, 6)
        turns = sorted(2.0 * math.pi * (k + rng.uniform(-0.3, 0.3)) / count for k in range(count))
        corners = [(x + math.cos(lean) * math.cos(t) * rx - math.sin(lean) * math.sin(t) * ry,
                    y + math.sin(lean) * math.cos(t) * rx + math.cos(lean) * math.sin(t) * ry) for t in turns]
        own = tone(color, 1.0 + rng.choice((-1.0, 1.0)) * rng.uniform(0.07, 0.24), rng.uniform(-0.02, 0.03))
        _facet(c, corners, own, rng.uniform(0.6, 0.9))
        for (ax, ay), (bx, by) in zip(corners, corners[1:] + corners[:1]):
            up = (ax - bx) / math.hypot(bx - ax, by - ay)        # the edge's way out of the face, upward
            middle = (x * 0.12 + (ax + bx) * 0.44, y * 0.12 + (ay + by) * 0.44)
            a, b = (ax + (middle[0] - ax) * 0.2, ay + (middle[1] - ay) * 0.2), (bx + (middle[0] - bx) * 0.2, by + (middle[1] - by) * 0.2)
            if up > 0.3:
                c.stroke([a, b], 2.4, tone(own, 1.5), 0.6 * up, 0.5, 0.5)
            elif up < -0.3:
                c.stroke([a, b], 3.0, tone(own, 0.45), -0.7 * up, 0.5, 0.5)
            else:
                c.stroke([a, b], 1.8, tone(own, 0.6), 0.35, 0.5, 0.5)
    # The joint on top of each bed, open in stretches: a dark gap, and the lit lip of the bed below.
    for top, _, _ in BEDS:
        x = rng.uniform(0.0, 120.0)
        while x < N:
            length = rng.uniform(90.0, 300.0)
            path = [(px, _joint(top, px)) for px in range(int(x), int(x + length), 16)]
            if len(path) > 1:
                c.stroke(path, rng.uniform(2.6, 4.4), tone(color, 0.3), 0.9, 0.5, 0.8)
                c.stroke([(px, py - 8.0) for px, py in path], 2.8, tone(color, 1.5), 0.5, 0.4, 0.8)
                c.stroke([(px, py + 15.0) for px, py in path], 13.0, tone(color, 0.55), 0.3, 0.05, 0.6)
            x += length + rng.uniform(20.0, 110.0)
    # Cracks across the beds: a dark line with knees and a lit lip beside it.
    for _ in range(9):
        x, y = rng.uniform(0.0, N), rng.uniform(0.0, N)
        points = [(x, y)]
        for _ in range(rng.randint(3, 6)):
            x, y = x + rng.uniform(-46.0, 46.0), y - rng.uniform(50.0, 120.0)
            points.append((x, y))
        c.stroke(points, 3.0, tone(color, 0.3), 0.9, 0.6, 0.7)
        c.stroke([(px + 4.4, py - 1.0) for px, py in points], 1.7, tone(color, 1.5), 0.5, 0.6, 0.7)
    # The picks' marks: rows of gouges side by side, all leaning one way.
    for _ in range(30):
        x, y = rng.uniform(0.0, N), rng.uniform(0.0, N)
        angle = math.radians(rng.uniform(52.0, 80.0))
        for _ in range(rng.randint(3, 7)):
            length = rng.uniform(26.0, 66.0)
            dx, dy = math.cos(angle) * length, math.sin(angle) * length
            c.stroke([(x, y), (x + dx, y + dy)], 3.4, tone(color, 0.4), 0.75, 0.5, 0.8)
            c.stroke([(x + 4.6, y - 2.0), (x + dx + 4.6, y + dy - 2.0)], 2.0, tone(color, 1.55), 0.55, 0.5, 0.8)
            x, y = x + rng.uniform(14.0, 26.0), y + rng.uniform(-10.0, 10.0)
    # Rust that ran down from a joint.
    for x, joint, reach in ((150, 0, 150.0), (430, 2, 110.0), (585, 2, 190.0), (860, 3, 130.0), (935, 1, 90.0)):
        top = _joint(BEDS[joint][0], x) - 4.0
        c.stroke(c.line(x, top, x + rng.uniform(-12.0, 12.0), top - reach, 5.0), rng.uniform(10.0, 17.0), RUST, 0.3,
                 0.1, 0.85)
    # Grit: small dark pits, each with a lit lip.
    for _ in range(140):
        x, y = rng.uniform(0.0, N), rng.uniform(0.0, N)
        c.stroke([(x, y), (x + rng.uniform(1.0, 5.0), y + rng.uniform(-1.5, 1.5))], rng.uniform(2.0, 4.6),
                 tone(color, 0.45), 0.6, 0.5)
        c.stroke([(x + 0.5, y - 4.0), (x + 3.5, y - 4.0)], 1.3, tone(color, 1.45), 0.4, 0.5)
    return c.px


def timber(color, seed):
    """Rough-sawn timber, its grain along the tile, without a joint: a post or a beam of any length
    is one piece of wood. Dark with age, with the saw's marks across the grain, splits along it, and
    a few knots."""
    c = Canvas(tone(color, 0.7), seed)
    rng = c.rng
    radius = 30.0
    for row in range(24):
        y = (row + 0.5) * N / 24.0
        c.stroke(c.line(0.0, y, N, y, 6.0), radius, tone(color, 1.0 + rng.uniform(-0.22, 0.22), rng.uniform(-0.04, 0.04)),
                 1.0, 0.6)
    # The grain: long dark lines and fewer light ones.
    for _ in range(150):
        x, y, length = rng.uniform(0.0, N), rng.uniform(0.0, N), rng.uniform(220.0, 800.0)
        c.stroke(c.line(x, y, x + length, y + rng.uniform(-9.0, 9.0), 3.5), rng.uniform(1.4, 3.0), tone(color, 0.5),
                 0.6, 0.5, 0.8)
    for _ in range(60):
        x, y, length = rng.uniform(0.0, N), rng.uniform(0.0, N), rng.uniform(160.0, 520.0)
        c.stroke(c.line(x, y, x + length, y + rng.uniform(-6.0, 6.0), 3.0), rng.uniform(1.8, 3.2), tone(color, 1.4),
                 0.4, 0.4, 0.8)
    # The saw's marks: faint lines across the grain.
    x = rng.uniform(0.0, 20.0)
    while x < N - 24.0:
        c.stroke(c.line(x, 0.0, x, N, 2.5), 2.6, tone(color, rng.choice((0.6, 1.3))), 0.2, 0.3)
        x += rng.uniform(26.0, 48.0)
    for x, y, size in ((210, 300, 20.0), (700, 790, 26.0), (880, 160, 16.0)):
        for ring, (factor, alpha) in enumerate(((0.66, 0.6), (0.5, 0.65))):
            rx, ry = size * (2.6 - ring * 0.9), size * (1.3 - ring * 0.35)
            c.stroke([(x + rx * math.cos(a * math.pi / 8), y + ry * math.sin(a * math.pi / 8)) for a in range(17)],
                     2.4, tone(color, factor), alpha, 0.5)
        c.stroke([(x - size * 0.3, y), (x + size * 0.3, y)], size * 0.55, tone(color, 0.3), 0.9, 0.6)
    # Splits along the grain: dark, thin at their ends, with a lit lip.
    for _ in range(18):
        x, y, length = rng.uniform(0.0, N), rng.uniform(0.0, N), rng.uniform(90.0, 320.0)
        path = c.line(x, y, x + length, y + rng.uniform(-8.0, 8.0), 2.5)
        c.stroke(path, 3.4, tone(color, 0.22), 0.9, 0.6, 0.9)
        c.stroke([(px, py - 4.8) for px, py in path], 1.6, tone(color, 1.45), 0.45, 0.5, 0.9)
    # Soot and damp: soft dark patches.
    for _ in range(9):
        x, y, reach = rng.uniform(0.0, N), rng.uniform(0.0, N), rng.uniform(60.0, 180.0)
        c.stroke(c.line(x, y, x + reach, y + rng.uniform(-30.0, 30.0), 8.0), rng.uniform(30.0, 60.0), tone(color, 0.45),
                 0.3, 0.05, 0.5)
    return c.px


def mine_tiles(room):
    """The tiles of the mine's painted materials: the rock of its faces and pillars, the dressed
    stone of its curbs, and its timber."""
    return {
        "M_%s_Rock" % room: Tile(lambda: rock(ROCK, 101), ROCK_TILE, 0.0),
        "M_%s_Stone" % room: Tile(lambda: dressed_stone(STONE, 103), 1.5, 0.0),
        "M_%s_Wood" % room: Tile(lambda: timber(TIMBER, 107), 1.0, 0.0),
    }
