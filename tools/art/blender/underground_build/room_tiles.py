"""The stones that the tiling textures of the underground kits and rooms share, hand-painted the way
tiles.py of building_build paints the keep's: every stroke is placed on purpose, and a stroke that
leaves one edge of a tile comes in at the opposite edge. kit_tiles.py and mine_tiles.py paint their
tiles with them and take the brushes from here.

Pure Python with numpy, without Blender. A painter returns its tile's pixels in linear color, rows
bottom up. A Tile gives a painted material its painter, the size of its tile in meters, and the
height above the floor where the tile's lower edge lies on an upright face. See Underground Kits and
Underground Rooms in docs/ART_PIPELINE.md.
"""
import math
import os
import sys
from collections import namedtuple

# The brushes and the keep's wood are those of the buildings' tiles.
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), os.pardir, "building_build"))

from tiles import MORTAR, N, Canvas, image_name, paint_courses, srgb8, tone, wood  # noqa: E402,F401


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
