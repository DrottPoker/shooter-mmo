"""The tiling textures of the underground kits, underground_build/kit_tiles.py, held as
test_room_tiles.py holds the shared stones: a painter paints the same pixels every time, and every tile
is square, in range, and continues across its edges, so it repeats without a seam. For the masonry kit,
the wall's stone is one tile of two pieces' length with twice the pixels, a wall shows whole courses
between its base and its coping, and the two halves of the tile, which the two variants of a wall piece
show, are not the same stones. For the cave kit, the rock's tile is the mine's, and the three wall
pieces in a row close with it. The brushes are those of building_build/tiles.py, whose strokes
test_building_tiles.py holds, and the mine's rock and timber of mine_tiles.py, which
test_mine_tiles.py holds. Runs without Blender: see blender_source.py. It needs numpy."""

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
room_tiles = load("underground_build/room_tiles.py", "Tile", "dressed_stone", "flagstones", numpy=True,
                  **{name: getattr(tiles, name) for name in BRUSHES})
MINE = ("rock", "timber", "ROCK", "ROCK_TILE", "STONE", "TIMBER")
mine_tiles = load("underground_build/mine_tiles.py", *MINE, numpy=True,
                  Tile=room_tiles.Tile, dressed_stone=room_tiles.dressed_stone,
                  **{name: getattr(tiles, name) for name in ("N", "Canvas", "image_name", "srgb8", "tone")})
kit_tiles = load("underground_build/kit_tiles.py", "masonry_tiles", "cave_tiles", "WALL_TILE", "COURSE",
                 "WALL_COURSES", "VARIANT_SHIFT", "WALL_PIXELS", numpy=True,
                 Tile=room_tiles.Tile, dressed_stone=room_tiles.dressed_stone, flagstones=room_tiles.flagstones,
                 **{name: getattr(tiles, name) for name in ("MORTAR", "Canvas", "paint_courses", "tone", "wood")},
                 **{name: getattr(mine_tiles, name) for name in MINE})
kit = load("underground_build/kit.py", "CELL", "HEIGHT", "BASE")
masonry = load("underground_build/masonry_kit.py", "COPING")
cave = load("underground_build/cave_kit.py", "WALL_OFFSETS", CELL=kit.CELL)
np = __import__("numpy")
KIT = "Masonry"
STONE = f"M_{KIT}_Stone"
CAVE = "Cave"


class KitTileTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.table = kit_tiles.masonry_tiles(KIT, kit.BASE)
        cls.painted = {material: tile.painter() for material, tile in cls.table.items()}

    def test_painting_a_tile_twice_gives_the_same_pixels(self):
        for material, pixels in self.painted.items():
            with self.subTest(material):
                self.assertTrue(np.array_equal(self.table[material].painter(), pixels))

    def test_every_tile_is_square_in_range_and_named_for_the_kit(self):
        for material, pixels in self.painted.items():
            with self.subTest(material):
                size = kit_tiles.WALL_PIXELS if material == STONE else tiles.N
                self.assertEqual(pixels.shape, (size, size, 3))
                self.assertTrue(np.isfinite(pixels).all())
                self.assertGreaterEqual(float(pixels.min()), 0.0)
                self.assertLessEqual(float(pixels.max()), 1.0)
                self.assertRegex(material, rf"^M_{KIT}_[A-Za-z]+$")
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
        painted = set(re.findall(r'painted\("([A-Za-z]+)"', source_text("underground_build/masonry_kit.py")))
        self.assertEqual({material[len(f"M_{KIT}_"):] for material in self.table}, painted)
        for material, tile in self.table.items():
            with self.subTest(material):
                self.assertTrue(callable(tile.painter))
                self.assertGreater(tile.meters, 0.0)

    def test_a_wall_shows_whole_courses_between_its_base_and_its_coping(self):
        stone = self.table[STONE]
        self.assertAlmostEqual(stone.meters, kit_tiles.WALL_TILE)
        self.assertAlmostEqual(stone.base, kit.BASE)
        self.assertAlmostEqual(kit.BASE + kit_tiles.WALL_COURSES * kit_tiles.COURSE + masonry.COPING, kit.HEIGHT)
        # The tile holds the wall's courses twice, so a wall starts on a course at either height.
        self.assertAlmostEqual(kit_tiles.WALL_TILE, 2 * kit_tiles.WALL_COURSES * kit_tiles.COURSE)

    def test_the_stone_tile_is_two_pieces_long_with_a_piece_s_pixels_for_each(self):
        self.assertAlmostEqual(kit_tiles.WALL_TILE, 2 * kit.CELL)
        self.assertAlmostEqual(kit_tiles.VARIANT_SHIFT, kit.CELL)
        self.assertEqual(kit_tiles.WALL_PIXELS, 2 * tiles.N)

    def test_the_two_variants_of_a_wall_piece_show_other_stones(self):
        stone = self.painted[STONE]
        half = kit_tiles.WALL_PIXELS // 2
        rows = int(round(kit_tiles.WALL_COURSES * kit_tiles.COURSE / kit_tiles.WALL_TILE * kit_tiles.WALL_PIXELS))
        first, second = stone[:rows, :half], stone[:rows, half:]
        self.assertGreater(float(np.abs(first - second).mean()), 0.01)

    def test_the_tiles_differ(self):
        dark, floor, wood = (self.painted[f"M_{KIT}_{name}"] for name in ("StoneDark", "Floor", "Wood"))
        self.assertFalse(np.array_equal(dark, floor))
        self.assertFalse(np.array_equal(dark, wood))
        # The coping's stone is darker than the wall's.
        self.assertLess(float(dark.mean()), float(self.painted[STONE].mean()))


class CaveTileTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.table = kit_tiles.cave_tiles(CAVE)
        cls.painted = {material: tile.painter() for material, tile in cls.table.items()}

    def test_painting_a_tile_twice_gives_the_same_pixels(self):
        for material, pixels in self.painted.items():
            with self.subTest(material):
                self.assertTrue(np.array_equal(self.table[material].painter(), pixels))

    def test_every_tile_is_square_in_range_and_named_for_the_kit(self):
        for material, pixels in self.painted.items():
            with self.subTest(material):
                self.assertEqual(pixels.shape, (tiles.N, tiles.N, 3))
                self.assertTrue(np.isfinite(pixels).all())
                self.assertGreaterEqual(float(pixels.min()), 0.0)
                self.assertLessEqual(float(pixels.max()), 1.0)
                self.assertRegex(material, rf"^M_{CAVE}_[A-Za-z]+$")
                self.assertEqual(tiles.image_name(material), "T_" + material[len("M_"):])

    def test_every_tile_continues_across_its_edges(self):
        for material, pixels in self.painted.items():
            encoded = tiles.srgb8(pixels)
            for axis, edges in ((1, "left and right columns"), (0, "top and bottom rows")):
                with self.subTest(material, edges=edges):
                    self.assertIsNone(seam_problem(encoded, axis))

    def test_the_table_s_materials_are_those_the_generator_paints(self):
        painted = set(re.findall(r'painted\("([A-Za-z]+)"', source_text("underground_build/cave_kit.py")))
        self.assertEqual({material[len(f"M_{CAVE}_"):] for material in self.table}, painted)
        for material, tile in self.table.items():
            with self.subTest(material):
                self.assertTrue(callable(tile.painter))
                self.assertGreater(tile.meters, 0.0)
                self.assertEqual(tile.base, 0.0)

    def test_the_rock_is_the_mine_s_rock_and_its_tops_and_backs_are_darker(self):
        rock, dark = (self.painted[f"M_{CAVE}_{name}"] for name in ("Rock", "RockDark"))
        for name in ("Rock", "RockDark"):
            self.assertAlmostEqual(self.table[f"M_{CAVE}_{name}"].meters, mine_tiles.ROCK_TILE)
        self.assertLess(float(dark.mean()), float(rock.mean()))

    def test_the_tiles_differ(self):
        names = ("Rock", "RockDark", "Stone", "Floor", "Wood")
        for i, first in enumerate(names):
            for second in names[i + 1:]:
                with self.subTest(first=first, second=second):
                    self.assertFalse(np.array_equal(self.painted[f"M_{CAVE}_{first}"],
                                                    self.painted[f"M_{CAVE}_{second}"]))

    def test_the_three_wall_pieces_in_a_row_close_with_the_rock_s_tile(self):
        # Wall, WallB, and WallC each go on along the rock where the one before ends, and the three
        # together are whole tiles long, so a run of them shows no seam in the rock.
        offsets = cave.WALL_OFFSETS
        self.assertEqual(list(offsets), ["Wall", "WallB", "WallC"])
        for index, offset in enumerate(offsets.values()):
            with self.subTest(index=index):
                self.assertAlmostEqual(offset, index * kit.CELL)
        tiles_long = len(offsets) * kit.CELL / mine_tiles.ROCK_TILE
        self.assertAlmostEqual(tiles_long, round(tiles_long))


if __name__ == "__main__":
    unittest.main()
