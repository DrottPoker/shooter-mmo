"""The tiling textures of the underground kits, hand-painted by this script: the masonry kit's with
the brushes of building_build/tiles.py and the stones of room_tiles.py, and the cave kit's with the
rock and timber of mine_tiles.py.

Pure Python with numpy, without Blender. A painter returns its tile's pixels in linear color, rows
bottom up. See Underground Kits in docs/ART_PIPELINE.md.
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from mine_tiles import ROCK, ROCK_TILE, STONE, TIMBER, rock, timber  # noqa: E402
from room_tiles import MORTAR, Canvas, Tile, dressed_stone, flagstones, paint_courses, tone, wood  # noqa: E402

WALL_TILE = 4.0             # two pieces of wall side by side, and twice a wall's courses in height
COURSE = 0.4
WALL_COURSES = 5            # the courses of a wall between its base and its coping
VARIANT_SHIFT = WALL_TILE * 0.5     # how far along the tile the second variant of a wall piece lies
WALL_PIXELS = 2048          # the stone tile is twice as long as a piece, so it has twice the pixels


def coursed_stone(color, damp, seed):
    """Ten courses of 0.4 m in a tile of 4 m. A wall shows the five lowest: the two at its foot are
    damp and dark, and water has run down from its top. A piece of wall is 2 m long, so two
    variants of it, one half a tile further along than the other, show every stone of a course
    before one comes again. The stones of a course are laid out by the tile's seed."""
    c = Canvas(tone(MORTAR, 0.8), seed, WALL_PIXELS)
    rng = c.rng
    cracks = ((0.4, 12.0, 0.55), (0.65, -16.0, 0.8), (0.3, -9.0, 0.4))
    chips = ((1, -1), (-1, 1), (1, 1), (-1, -1))
    rows = []
    for course in range(int(round(WALL_TILE / COURSE))):
        # Stones of 0.4 to 0.7 m that fill the tile, lighter the higher they lie in the wall.
        lengths, left = [], WALL_TILE
        while left > 1.1:
            lengths.append(rng.choice((0.4, 0.5, 0.5, 0.6, 0.6, 0.7)))
            left -= lengths[-1]
        lengths += [round(left * 0.5, 2), round(left - round(left * 0.5, 2), 2)] if left > 0.75 else [left]
        height = (course % WALL_COURSES) / (WALL_COURSES - 1.0)
        blocks = []
        for length in lengths:
            crack = rng.choice(cracks) if rng.random() < 0.10 else None
            chip = rng.choice(chips) if rng.random() < 0.12 else None
            factor = 0.76 + 0.30 * height + rng.uniform(-0.07, 0.07)
            blocks.append((length, factor, rng.uniform(-0.03, 0.03), crack, chip))
        rows.append((rng.choice((0.0, 0.15, 0.25, 0.35)) + (0.3 if course % 2 else 0.0), blocks))
    paint_courses(c, color, WALL_TILE, COURSE, rows, 3.5)
    scale = c.size / WALL_TILE
    for wall in range(2):
        foot = wall * WALL_COURSES * COURSE * scale
        # Damp from the floor: soft dark bands over the two lowest courses, heavier at the foot.
        for height, radius, opacity in ((0.08, 46.0, 0.60), (0.24, 66.0, 0.45), (0.46, 80.0, 0.30), (0.70, 66.0, 0.16)):
            y = foot + height * scale
            c.stroke(c.line(0.0, y, c.size, y, 18.0), radius, damp, opacity, 0.05)
        # Water that ran down from the wall's top: streaks that fade on the way down.
        top = foot + WALL_COURSES * COURSE * scale - 36.0
        streaks = ((140, 0.8), (420, 1.3), (660, 0.5), (940, 1.0), (1170, 0.7), (1440, 1.4), (1700, 0.6), (1930, 0.9))
        for x, reach in streaks:
            bottom = top - reach * scale + rng.uniform(-26.0, 26.0)
            c.stroke(c.line(x, top, x + rng.uniform(-13.0, 13.0), bottom, 7.0), rng.uniform(12.0, 21.0), damp, 0.30,
                     0.1, 0.9)
    return c.px


def masonry_tiles(kit, base):
    """The tiles of the masonry kit's painted materials: warm stone and a floor worn light."""
    stone, dark, floor, damp = (0.27, 0.255, 0.225), (0.15, 0.145, 0.135), (0.20, 0.19, 0.175), (0.03, 0.045, 0.028)
    return {
        "M_%s_Stone" % kit: Tile(lambda: coursed_stone(stone, damp, 71), WALL_TILE, base),
        "M_%s_StoneDark" % kit: Tile(lambda: dressed_stone(dark, 73), 1.5, 0.0),
        "M_%s_Floor" % kit: Tile(lambda: flagstones(floor, 79), 3.0, 0.0),
        "M_%s_Wood" % kit: Tile(wood, 1.0, 0.0),
    }


def cave_tiles(kit):
    """The tiles of the cave kit's painted materials, those of the quarry mine on their own seeds: the
    rock of its faces, the darker rock of its tops, backs, and ends, the dressed stone of its curbs,
    the floor's worn stone, and its timber. The rock's tile is the mine's, 3 m."""
    floor = (0.17, 0.145, 0.115)
    return {
        "M_%s_Rock" % kit: Tile(lambda: rock(ROCK, 111), ROCK_TILE, 0.0),
        "M_%s_RockDark" % kit: Tile(lambda: rock(tone(ROCK, 0.55), 113), ROCK_TILE, 0.0),
        "M_%s_Stone" % kit: Tile(lambda: dressed_stone(STONE, 115), 1.5, 0.0),
        "M_%s_Floor" % kit: Tile(lambda: dressed_stone(floor, 117), 2.0, 0.0),
        "M_%s_Wood" % kit: Tile(lambda: timber(TIMBER, 119), 1.0, 0.0),
    }
