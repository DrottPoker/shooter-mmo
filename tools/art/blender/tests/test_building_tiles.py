"""The tiling textures a building is painted with: a stroke wraps around the tile, a painter paints the
same pixels every time, and every tile of the pilot keep is 1024 pixels square and continues across its
edges, so it repeats without a seam. Runs without Blender: see blender_source.py. It needs numpy."""

import pathlib
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from blender_source import load  # noqa: E402

tiles = load("building_build/tiles.py", "N", "Canvas", "KEEP_TILES", "image_name", "srgb8", numpy=True)
keep = load("building_build/pilot_keep.py", "H", "BASE")
np = __import__("numpy")
# The tile cut short by this many pixels, which no longer continues across its edges.
CUT = 37


def seam_problem(pixels, axis: int) -> str | None:
    """None when the tile's first and last line across the axis continue each other like the
    neighbour lines inside it: their mean difference is at most the 99th percentile of the mean
    differences of the neighbour pairs inside the tile. A tile that does not wrap fails here."""
    values = pixels.astype(np.float64)
    others = tuple(a for a in range(values.ndim) if a != axis)
    inside = np.abs(np.diff(values, axis=axis)).mean(axis=others)
    seam = float(np.abs(np.take(values, 0, axis=axis) - np.take(values, -1, axis=axis)).mean())
    bound = float(np.percentile(inside, 99))
    return None if seam <= bound else f"the seam differs by {seam:.2f}; neighbours inside by at most {bound:.2f}"


class BuildingTileTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.painted = {name: tile.painter() for name, tile in tiles.KEEP_TILES.items()}

    def test_a_stroke_that_leaves_one_edge_comes_in_at_the_opposite_edge(self):
        n = tiles.N
        canvas = tiles.Canvas((0.0, 0.0, 0.0), 1)
        canvas.stroke([(n - 6.0, 500.0), (n + 6.0, 500.0)], 4.0, (1.0, 1.0, 1.0), 1.0, 1.0)
        canvas.stroke([(300.0, -6.0), (300.0, 6.0)], 4.0, (1.0, 1.0, 1.0), 1.0, 1.0)
        self.assertEqual(canvas.px[500, n - 4, 0], 1.0)
        self.assertEqual(canvas.px[500, 4, 0], 1.0)
        self.assertEqual(canvas.px[4, 300, 0], 1.0)
        self.assertEqual(canvas.px[n - 4, 300, 0], 1.0)
        self.assertEqual(canvas.px[500, 20, 0], 0.0)
        self.assertEqual(canvas.px[20, 300, 0], 0.0)

    def test_a_canvas_of_another_size_wraps_at_its_own_edges(self):
        n = 2 * tiles.N
        canvas = tiles.Canvas((0.0, 0.0, 0.0), 1, n)
        self.assertEqual((canvas.size, canvas.px.shape), (n, (n, n, 3)))
        canvas.stroke([(n - 6.0, 1500.0), (n + 6.0, 1500.0)], 4.0, (1.0, 1.0, 1.0), 1.0, 1.0)
        self.assertEqual(canvas.px[1500, n - 4, 0], 1.0)
        self.assertEqual(canvas.px[1500, 4, 0], 1.0)
        self.assertEqual(canvas.px[1500, tiles.N, 0], 0.0)
        # A long stroke is painted in halves by the canvas's own size, so it covers the whole width once.
        canvas.stroke(canvas.line(0.0, 300.0, n, 300.0, 0.0), 4.0, (1.0, 1.0, 1.0), 1.0, 1.0)
        self.assertTrue((canvas.px[300, :, 0] == 1.0).all())

    def test_painting_a_tile_twice_gives_the_same_pixels(self):
        for name, tile in tiles.KEEP_TILES.items():
            with self.subTest(name):
                self.assertTrue(np.array_equal(tile.painter(), self.painted[name]))

    def test_every_tile_is_1024_pixels_square_and_named_for_its_material(self):
        self.assertEqual(tiles.N, 1024)
        for name, pixels in self.painted.items():
            with self.subTest(name):
                self.assertEqual(pixels.shape, (1024, 1024, 3))
                self.assertEqual(tiles.srgb8(pixels).dtype, np.uint8)
                self.assertRegex(tiles.image_name(name), r"^T_PilotKeep_[A-Za-z]+$")

    def test_every_tile_continues_across_its_edges(self):
        for name, pixels in self.painted.items():
            encoded = tiles.srgb8(pixels)
            for axis, edges in ((1, "left and right columns"), (0, "top and bottom rows")):
                with self.subTest(name, edges=edges):
                    self.assertIsNone(seam_problem(encoded, axis))
            with self.subTest(name, check="a tile cut short fails"):
                cut = encoded[:-CUT, :-CUT]
                self.assertTrue(seam_problem(cut, 0) or seam_problem(cut, 1))

    def test_a_storey_wall_above_its_base_shows_whole_courses(self):
        for name, tile in tiles.KEEP_TILES.items():
            if tile.course is not None:
                with self.subTest(name):
                    courses = tile.meters / tile.course
                    self.assertAlmostEqual(courses, round(courses))
        stone = tiles.KEEP_TILES["M_PilotKeep_Stone"]
        self.assertAlmostEqual(stone.meters, keep.H - keep.BASE)
        self.assertAlmostEqual(tiles.KEEP_TILES["M_PilotKeep_StoneDark"].course, keep.BASE)


if __name__ == "__main__":
    unittest.main()
