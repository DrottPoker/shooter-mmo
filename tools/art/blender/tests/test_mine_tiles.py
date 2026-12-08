"""The mine's rock and timber, underground_build/mine_tiles.py, held as test_room_tiles.py holds the
shared stones: a painter paints the same pixels every time, and every tile is 1024 pixels square, in
range, and continues across its edges, so it repeats without a seam. The rock's beds close with the
tile. The brushes are those of building_build/tiles.py, whose strokes test_building_tiles.py holds,
and test_kit_tiles.py holds the cave kit's tiles that kit_tiles.py paints with them. Runs without
Blender: see blender_source.py. It needs numpy."""

import pathlib
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from blender_source import load  # noqa: E402
from test_building_tiles import CUT, seam_problem  # noqa: E402

# The module takes its brushes from tiles.py by an import that load() does not run.
BRUSHES = ("N", "Canvas", "image_name", "srgb8", "tone")
tiles = load("building_build/tiles.py", *BRUSHES, numpy=True)
mine_tiles = load("underground_build/mine_tiles.py", "rock", "timber", "BEDS", "ROCK", "ROCK_TILE", "TIMBER",
                  "_joint", numpy=True, **{name: getattr(tiles, name) for name in BRUSHES})
np = __import__("numpy")


class MineTileTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.painters = {
            "rock": lambda: mine_tiles.rock(mine_tiles.ROCK, 101),
            "timber": lambda: mine_tiles.timber(mine_tiles.TIMBER, 107),
        }
        cls.painted = {name: painter() for name, painter in cls.painters.items()}

    def test_painting_a_tile_twice_gives_the_same_pixels(self):
        for name, pixels in self.painted.items():
            with self.subTest(name):
                self.assertTrue(np.array_equal(self.painters[name](), pixels))

    def test_every_tile_is_1024_pixels_square_and_in_range(self):
        for name, pixels in self.painted.items():
            with self.subTest(name):
                self.assertEqual(pixels.shape, (1024, 1024, 3))
                self.assertTrue(np.isfinite(pixels).all())
                self.assertGreaterEqual(float(pixels.min()), 0.0)
                self.assertLessEqual(float(pixels.max()), 1.0)

    def test_every_tile_continues_across_its_edges(self):
        for name, pixels in self.painted.items():
            encoded = tiles.srgb8(pixels)
            for axis, edges in ((1, "left and right columns"), (0, "top and bottom rows")):
                with self.subTest(name, edges=edges):
                    self.assertIsNone(seam_problem(encoded, axis))
            with self.subTest(name, check="a tile cut short fails"):
                cut = encoded[:-CUT, :-CUT]
                self.assertTrue(seam_problem(cut, 0) or seam_problem(cut, 1))

    def test_the_rock_s_beds_close_with_the_tile(self):
        tops = [top for top, _, _ in mine_tiles.BEDS]
        self.assertEqual(tops, sorted(set(tops)))
        self.assertGreater(tops[0], 0)
        self.assertEqual(tops[-1], tiles.N)
        for top in tops:
            with self.subTest(top):
                self.assertAlmostEqual(mine_tiles._joint(top, 0.0), mine_tiles._joint(top, float(tiles.N)))
        self.assertGreater(mine_tiles.ROCK_TILE, 0.0)

    def test_timber_is_warmer_than_rock(self):
        # More red against blue.
        rock, wood = self.painted["rock"], self.painted["timber"]
        self.assertFalse(np.array_equal(rock, wood))
        warmth = [float(p.reshape(-1, 3).mean(axis=0)[0] / p.reshape(-1, 3).mean(axis=0)[2]) for p in (rock, wood)]
        self.assertGreater(warmth[1], warmth[0])


if __name__ == "__main__":
    unittest.main()
