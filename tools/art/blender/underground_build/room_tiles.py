"""The tiling textures of the keep's cellar, hand-painted by this script the way tiles.py of
building_build paints the keep's: every stroke is placed on purpose, and a stroke that leaves one
edge of a tile comes in at the opposite edge.

Pure Python with numpy, without Blender. A painter returns its tile's pixels in linear color, rows
bottom up. ROOM_TILES gives each painted material of a room its painter, the size of its tile in
meters, and the height above the floor where the tile's lower edge lies on an upright face. See
Underground Rooms in docs/ART_PIPELINE.md.
"""
import math
import os
import sys
from collections import namedtuple

# The brushes and the keep's wood are those of the buildings' tiles.
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), os.pardir, "building_build"))

from tiles import MORTAR, N, Canvas, image_name, paint_courses, srgb8, tone, wood  # noqa: E402,F401

WALL_TILE = 2.7             # an outer wall above its base course: six courses of 0.45 m
COURSE = 0.45


def wall_stone(color, damp, seed):
    """Six courses of 0.45 m in a tile as high as a wall above its base, so the tile's rows are the
    wall's: the two lowest courses are damp and dark, and water has run down from the top."""
    c = Canvas(tone(MORTAR, 0.8), seed)
    rng = c.rng
    crack, long_crack, short_crack = (0.4, 12.0, 0.55), (0.65, -16.0, 0.8), (0.3, -9.0, 0.4)
    rows = [
        (0.00, [(0.80, 0.80, 0.00, None, None), (0.60, 0.72, 0.02, None, (1, -1)), (0.70, 0.86, -0.02, None, None),
                (0.60, 0.76, 0.01, None, None)]),
        (0.35, [(0.70, 0.90, 0.02, crack, None), (0.90, 0.80, -0.02, None, None), (0.50, 0.94, 0.02, None, None),
                (0.60, 0.84, 0.00, None, (-1, 1))]),
        (0.10, [(0.90, 0.96, 0.02, None, None), (0.60, 1.10, 0.00, None, None), (0.70, 0.90, -0.03, long_crack, None),
                (0.50, 1.03, 0.01, None, None)]),
        (0.50, [(0.60, 1.08, -0.02, None, None), (0.80, 0.93, 0.02, None, (1, 1)), (0.70, 1.12, 0.03, None, None),
                (0.60, 0.98, -0.01, None, None)]),
        (0.25, [(0.75, 0.97, 0.00, None, None), (0.55, 1.10, 0.03, short_crack, None), (0.85, 0.91, -0.02, None, None),
                (0.55, 1.05, 0.02, None, None)]),
        (0.60, [(0.65, 1.12, 0.01, None, (-1, -1)), (0.80, 0.99, -0.03, None, None), (0.60, 0.90, 0.02, None, None),
                (0.65, 1.06, 0.00, None, None)]),
    ]
    paint_courses(c, color, WALL_TILE, COURSE, rows, 3.0)
    scale = N / WALL_TILE
    # Damp from the floor: soft dark bands over the two lowest courses, heavier at the foot.
    for height, radius, opacity in ((0.10, 34.0, 0.60), (0.28, 50.0, 0.45), (0.52, 60.0, 0.30), (0.78, 50.0, 0.16)):
        y = height * scale
        c.stroke(c.line(0.0, y, N, y, 14.0), radius, damp, opacity, 0.05)
    # Water that ran down from the wall's top: streaks that fade on the way down.
    for x, reach in ((130, 0.9), (410, 1.5), (560, 0.6), (790, 1.2), (955, 0.8)):
        top = N - 30.0
        bottom = top - reach * scale + rng.uniform(-20.0, 20.0)
        c.stroke(c.line(x, top, x + rng.uniform(-10.0, 10.0), bottom, 5.0), rng.uniform(9.0, 16.0), damp, 0.30,
                 0.1, 0.9)
    return c.px


def dressed_stone(color, seed):
    """Stone dressed with a chisel, without joints: the steps, curbs, plinths, and copings it covers
    are each one stone, and their own edges are the joints."""
    c = Canvas(color, seed)
    rng = c.rng
    for _ in range(150):
        x, y, reach, angle = rng.uniform(0.0, N), rng.uniform(0.0, N), rng.uniform(40.0, 130.0), rng.uniform(0.0, math.pi)
        dx, dy = math.cos(angle) * reach, math.sin(angle) * reach
        c.stroke(c.line(x - dx, y - dy, x + dx, y + dy, 8.0), rng.uniform(28.0, 64.0),
                 tone(color, 1.0 + rng.uniform(-0.24, 0.24), rng.uniform(-0.02, 0.02)), 0.50, 0.1, 0.5)
    # The chisel's marks: short strokes, all leaning one way, each dark with a lit lip.
    for _ in range(900):
        x, y, length = rng.uniform(0.0, N), rng.uniform(0.0, N), rng.uniform(18.0, 52.0)
        angle = math.radians(rng.uniform(40.0, 62.0))
        dx, dy = math.cos(angle) * length, math.sin(angle) * length
        c.stroke([(x, y), (x + dx, y + dy)], 2.4, tone(color, 0.50), 0.60, 0.5, 0.8)
        c.stroke([(x + 3.2, y - 2.2), (x + dx + 3.2, y + dy - 2.2)], 1.6, tone(color, 1.40), 0.45, 0.5, 0.8)
    for _ in range(26):
        x, y = rng.uniform(0.0, N), rng.uniform(0.0, N)
        c.stroke([(x, y), (x + rng.uniform(2.0, 7.0), y + rng.uniform(-2.0, 2.0))], rng.uniform(3.0, 6.0),
                 tone(color, 0.50), 0.6, 0.5)
        c.stroke([(x + 1.0, y - 4.5), (x + 5.0, y - 4.5)], 1.4, tone(color, 1.3), 0.4, 0.5)
    return c.px


def flagstones(color, seed):
    """Four rows of flagstones of 0.75 m in a tile of 3 m, worn smooth: each slab its own tone."""
    c = Canvas(tone(MORTAR, 0.7), seed)
    crack, short_crack = (0.45, 10.0, 0.7), (0.6, -8.0, 0.45)
    rows = [
        (0.00, [(1.00, 1.00, 0.00, None, None), (0.70, 0.86, 0.02, None, None), (1.30, 1.08, -0.02, crack, None)]),
        (0.45, [(0.80, 1.10, 0.02, None, None), (1.20, 0.92, -0.02, None, (1, 1)), (1.00, 0.84, 0.02, None, None)]),
        (0.20, [(1.10, 0.90, 0.01, None, (-1, 1)), (0.90, 1.12, 0.00, None, None), (1.00, 0.97, -0.03, short_crack, None)]),
        (0.70, [(0.70, 1.06, -0.02, None, None), (1.30, 0.89, 0.02, None, None), (1.00, 1.04, 0.02, None, None)]),
    ]
    paint_courses(c, color, 3.0, 0.75, rows, 4.0, 0.7)
    return c.px


# A painted material's painter, its tile's size in meters, and the height above the floor of the
# tile's lower edge on an upright face.
Tile = namedtuple("Tile", "painter meters base")


def room_tiles(room, base):
    """The tiles of a room's painted materials. The store room's stone is warm and its floor worn
    light; the crypt's is colder and darker, with more damp."""
    if room == "KeepCellarUpper":
        stone, dark, floor, damp = (0.27, 0.255, 0.225), (0.15, 0.145, 0.135), (0.20, 0.19, 0.175), (0.03, 0.045, 0.028)
        seeds = (71, 73, 79)
    else:
        stone, dark, floor, damp = (0.20, 0.21, 0.215), (0.12, 0.125, 0.13), (0.155, 0.16, 0.165), (0.02, 0.04, 0.03)
        seeds = (83, 89, 97)
    tiles = {
        "M_%s_Stone" % room: Tile(lambda: wall_stone(stone, damp, seeds[0]), WALL_TILE, base),
        "M_%s_StoneDark" % room: Tile(lambda: dressed_stone(dark, seeds[1]), 1.5, 0.0),
        "M_%s_Floor" % room: Tile(lambda: flagstones(floor, seeds[2]), 3.0, 0.0),
    }
    if room == "KeepCellarUpper":
        tiles["M_%s_Wood" % room] = Tile(wood, 1.0, 0.0)
    return tiles
