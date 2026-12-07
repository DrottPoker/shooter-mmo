"""The tiling textures of the keep's cellar, underground_build/room_tiles.py, held as test_building_tiles.py
holds the keep's: a painter paints the same pixels every time, and every tile of both rooms is 1024
pixels square, in range, and continues across its edges, so it repeats without a seam. Each material
of a room's table is painted by the generator, a wall's tile shows whole courses above its base, and
the store room's stone is not the crypt's. The brushes are those of building_build/tiles.py, whose
strokes test_building_tiles.py holds. Runs without Blender: see blender_source.py. It needs numpy."""

import pathlib
import re
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from blender_source import load, source_text  # noqa: E402
from test_building_tiles import CUT, seam_problem  # noqa: E402

# room_tiles.py takes its brushes from tiles.py by an import that load() does not run.
BRUSHES = ("MORTAR", "N", "Canvas", "image_name", "paint_courses", "srgb8", "tone", "wood")
tiles = load("building_build/tiles.py", *BRUSHES, numpy=True)
room_tiles = load("underground_build/room_tiles.py", "room_tiles", "WALL_TILE", "COURSE", numpy=True,
                  **{name: getattr(tiles, name) for name in BRUSHES})
room = load("underground_build/room.py", "WALL_HEIGHT", "BASE")
np = __import__("numpy")
ROOMS = ("KeepCellarUpper", "KeepCellarLower")


class RoomTileTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tables = {name: room_tiles.room_tiles(name, room.BASE) for name in ROOMS}
        cls.painted = {(name, material): tile.painter()
                       for name, table in cls.tables.items() for material, tile in table.items()}

    def test_painting_a_tile_twice_gives_the_same_pixels(self):
        for (name, material), pixels in self.painted.items():
            with self.subTest(material):
                self.assertTrue(np.array_equal(self.tables[name][material].painter(), pixels))

    def test_every_tile_is_1024_pixels_square_in_range_and_named_for_its_room(self):
        for (name, material), pixels in self.painted.items():
            with self.subTest(material):
                self.assertEqual(pixels.shape, (1024, 1024, 3))
                self.assertTrue(np.isfinite(pixels).all())
                self.assertGreaterEqual(float(pixels.min()), 0.0)
                self.assertLessEqual(float(pixels.max()), 1.0)
                self.assertEqual(tiles.srgb8(pixels).dtype, np.uint8)
                self.assertRegex(material, rf"^M_{name}_[A-Za-z]+$")
                self.assertEqual(tiles.image_name(material), "T_" + material[len("M_"):])

    def test_every_tile_continues_across_its_edges(self):
        for (name, material), pixels in self.painted.items():
            encoded = tiles.srgb8(pixels)
            for axis, edges in ((1, "left and right columns"), (0, "top and bottom rows")):
                with self.subTest(material, edges=edges):
                    self.assertIsNone(seam_problem(encoded, axis))
            with self.subTest(material, check="a tile cut short fails"):
                cut = encoded[:-CUT, :-CUT]
                self.assertTrue(seam_problem(cut, 0) or seam_problem(cut, 1))

    def test_every_tile_of_a_table_is_a_material_the_generator_paints(self):
        painted = set(re.findall(r'painted\("([A-Za-z]+)"', source_text("underground_build/keep_cellar.py")))
        for name, table in self.tables.items():
            for material, tile in table.items():
                with self.subTest(material):
                    self.assertTrue(callable(tile.painter))
                    self.assertGreater(tile.meters, 0.0)
                    self.assertIn(material[len(f"M_{name}_"):], painted)

    def test_a_wall_above_its_base_shows_whole_courses(self):
        courses = room_tiles.WALL_TILE / room_tiles.COURSE
        self.assertAlmostEqual(courses, round(courses))
        self.assertAlmostEqual(room_tiles.WALL_TILE, room.WALL_HEIGHT - room.BASE)
        for name, table in self.tables.items():
            with self.subTest(name):
                stone = table[f"M_{name}_Stone"]
                self.assertAlmostEqual(stone.meters, room_tiles.WALL_TILE)
                self.assertAlmostEqual(stone.base, room.BASE)

    def test_the_store_room_s_stone_is_warmer_than_the_crypt_s(self):
        for part in ("Stone", "StoneDark", "Floor"):
            upper = self.painted[("KeepCellarUpper", f"M_KeepCellarUpper_{part}")]
            lower = self.painted[("KeepCellarLower", f"M_KeepCellarLower_{part}")]
            with self.subTest(part):
                self.assertFalse(np.array_equal(upper, lower))

                def warmth(pixels):
                    mean = pixels.reshape(-1, 3).mean(axis=0)
                    return float(mean[0] / mean[2])

                self.assertGreater(warmth(upper), warmth(lower))


if __name__ == "__main__":
    unittest.main()
