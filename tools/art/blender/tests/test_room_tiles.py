"""The shared stones of the underground kits and rooms, underground_build/room_tiles.py, held as
test_building_tiles.py holds the keep's: a painter paints the same pixels every time, and every stone
is 1024 pixels square, in range, and continues across its edges, so it repeats without a seam, and
another seed paints another stone. The brushes are those of building_build/tiles.py, whose strokes
test_building_tiles.py holds. Runs without Blender: see blender_source.py. It needs numpy."""

import pathlib
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from blender_source import load  # noqa: E402
from test_building_tiles import CUT, seam_problem  # noqa: E402

# room_tiles.py takes its brushes from tiles.py by an import that load() does not run.
BRUSHES = ("MORTAR", "N", "Canvas", "image_name", "paint_courses", "srgb8", "tone", "wood")
tiles = load("building_build/tiles.py", *BRUSHES, numpy=True)
room_tiles = load("underground_build/room_tiles.py", "dressed_stone", "flagstones", numpy=True,
                  **{name: getattr(tiles, name) for name in BRUSHES})
np = __import__("numpy")
COLOR = (0.32, 0.29, 0.25)
SEED = 7


class RoomTileTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.painters = {"dressed_stone": room_tiles.dressed_stone, "flagstones": room_tiles.flagstones}
        cls.painted = {name: painter(COLOR, SEED) for name, painter in cls.painters.items()}

    def test_painting_a_stone_twice_gives_the_same_pixels(self):
        for name, pixels in self.painted.items():
            with self.subTest(name):
                self.assertTrue(np.array_equal(self.painters[name](COLOR, SEED), pixels))

    def test_another_seed_paints_another_stone(self):
        for name, pixels in self.painted.items():
            with self.subTest(name):
                self.assertFalse(np.array_equal(self.painters[name](COLOR, SEED + 1), pixels))

    def test_every_stone_is_1024_pixels_square_and_in_range(self):
        for name, pixels in self.painted.items():
            with self.subTest(name):
                self.assertEqual(pixels.shape, (1024, 1024, 3))
                self.assertTrue(np.isfinite(pixels).all())
                self.assertGreaterEqual(float(pixels.min()), 0.0)
                self.assertLessEqual(float(pixels.max()), 1.0)
                self.assertEqual(tiles.srgb8(pixels).dtype, np.uint8)

    def test_every_stone_continues_across_its_edges(self):
        for name, pixels in self.painted.items():
            encoded = tiles.srgb8(pixels)
            for axis, edges in ((1, "left and right columns"), (0, "top and bottom rows")):
                with self.subTest(name, edges=edges):
                    self.assertIsNone(seam_problem(encoded, axis))
            with self.subTest(name, check="a stone cut short fails"):
                cut = encoded[:-CUT, :-CUT]
                self.assertTrue(seam_problem(cut, 0) or seam_problem(cut, 1))


if __name__ == "__main__":
    unittest.main()
