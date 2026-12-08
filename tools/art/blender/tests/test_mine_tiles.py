"""The tiling textures of the quarry mine, underground_build/mine_tiles.py, held as test_room_tiles.py
holds the shared stones: a painter paints the same pixels every time, and every tile is 1024 pixels square,
in range, and continues across its edges, so it repeats without a seam. The table's materials are those
the generator paints, and the rock's beds close with the tile. The brushes are those of
building_build/tiles.py, whose strokes test_building_tiles.py holds. Runs without Blender: see
blender_source.py. It needs numpy."""

import pathlib
import re
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from blender_source import load, source_text  # noqa: E402
from test_building_tiles import CUT, seam_problem  # noqa: E402

# The modules take their brushes from each other by imports that load() does not run.
BRUSHES = ("MORTAR", "N", "Canvas", "image_name", "paint_courses", "srgb8", "tone", "wood")
tiles = load("building_build/tiles.py", *BRUSHES, numpy=True)
room_tiles = load("underground_build/room_tiles.py", "Tile", "dressed_stone", numpy=True,
                  **{name: getattr(tiles, name) for name in BRUSHES})
mine_tiles = load("underground_build/mine_tiles.py", "mine_tiles", "BEDS", "ROCK_TILE", "_joint", numpy=True,
                  Tile=room_tiles.Tile, dressed_stone=room_tiles.dressed_stone,
                  **{name: getattr(tiles, name) for name in ("N", "Canvas", "image_name", "srgb8", "tone")})
np = __import__("numpy")
ROOM = "QuarryMine"


class MineTileTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.table = mine_tiles.mine_tiles(ROOM)
        cls.painted = {material: tile.painter() for material, tile in cls.table.items()}

    def test_painting_a_tile_twice_gives_the_same_pixels(self):
        for material, pixels in self.painted.items():
            with self.subTest(material):
                self.assertTrue(np.array_equal(self.table[material].painter(), pixels))

    def test_every_tile_is_1024_pixels_square_in_range_and_named_for_the_mine(self):
        for material, pixels in self.painted.items():
            with self.subTest(material):
                self.assertEqual(pixels.shape, (1024, 1024, 3))
                self.assertTrue(np.isfinite(pixels).all())
                self.assertGreaterEqual(float(pixels.min()), 0.0)
                self.assertLessEqual(float(pixels.max()), 1.0)
                self.assertRegex(material, rf"^M_{ROOM}_[A-Za-z]+$")
                self.assertEqual(tiles.image_name(material), "T_" + material[len("M_"):])

    def test_every_tile_continues_across_its_edges(self):
        for material, pixels in self.painted.items():
            encoded = tiles.srgb8(pixels)
            for axis, edges in ((1, "left and right columns"), (0, "top and bottom rows")):
                with self.subTest(material, edges=edges):
                    self.assertIsNone(seam_problem(encoded, axis))
            with self.subTest(material, check="a tile cut short fails"):
                cut = encoded[:-CUT, :-CUT]
                self.assertTrue(seam_problem(cut, 0) or seam_problem(cut, 1))

    def test_the_table_s_materials_are_those_the_generator_paints(self):
        painted = set(re.findall(r'painted\("([A-Za-z]+)"', source_text("underground_build/quarry_mine.py")))
        self.assertEqual({material[len(f"M_{ROOM}_"):] for material in self.table}, painted)
        for material, tile in self.table.items():
            with self.subTest(material):
                self.assertTrue(callable(tile.painter))
                self.assertGreater(tile.meters, 0.0)

    def test_the_rock_s_beds_close_with_the_tile(self):
        tops = [top for top, _, _ in mine_tiles.BEDS]
        self.assertEqual(tops, sorted(set(tops)))
        self.assertGreater(tops[0], 0)
        self.assertEqual(tops[-1], tiles.N)
        for top in tops:
            with self.subTest(top):
                self.assertAlmostEqual(mine_tiles._joint(top, 0.0), mine_tiles._joint(top, float(tiles.N)))
        self.assertAlmostEqual(self.table[f"M_{ROOM}_Rock"].meters, mine_tiles.ROCK_TILE)

    def test_the_three_tiles_differ(self):
        rock, stone, wood = (self.painted[f"M_{ROOM}_{name}"] for name in ("Rock", "Stone", "Wood"))
        self.assertFalse(np.array_equal(rock, stone))
        self.assertFalse(np.array_equal(rock, wood))
        # Timber is warmer than rock: more red against blue.
        warmth = [float(p.reshape(-1, 3).mean(axis=0)[0] / p.reshape(-1, 3).mean(axis=0)[2]) for p in (rock, wood)]
        self.assertGreater(warmth[1], warmth[0])


if __name__ == "__main__":
    unittest.main()
