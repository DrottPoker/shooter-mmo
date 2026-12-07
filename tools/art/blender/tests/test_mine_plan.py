"""The plan of the quarry mine, underground_build/mine_plan.py: the floor's height at known points of
the mine, and the foot line of the rock's face, which must run along the terrain's level cells so the
terrain never shows in front of the face. The World's tests compare the plan with the terrain itself.
Runs without Blender: see blender_source.py."""

import math
import pathlib
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from blender_source import load  # noqa: E402

plan = load("underground_build/mine_plan.py", "contours", "nearest", "height", "in_chasm", "outward", "SIZE", "SAMPLE",
            "STEP_CUT", "WALL_HEIGHT", "WALL_RISE", "HALL", "HALL_FLOOR", "ENTRY_FLOOR", "DRIFT_FLOOR", "SHAFT_FLOOR",
            "UPPER_FLOOR", "CHASM_DEPTH", "LEDGE_EDGE", "RAMP", "PILLARS", "BRIDGE", "CHASM_WEST", "CHASM_EAST")


def level(x, y):
    """Whether the terrain's cell around a point has all four of its samples in the open area."""
    i, j = math.floor(x / plan.SAMPLE), math.floor(y / plan.SAMPLE)
    return all(plan.nearest((i + di) * plan.SAMPLE, (j + dj) * plan.SAMPLE)[0] <= 0.0 for di in (0, 1) for dj in (0, 1))


class MinePlanTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lines = plan.contours()

    def test_the_floor_has_its_height_in_every_part(self):
        for name, point, expected in (
                ("the entry", (10.0, 64.0), plan.ENTRY_FLOOR),
                ("the hall", (44.0, 42.0), plan.HALL_FLOOR),
                ("the ledge", (44.0, 54.0), plan.HALL_FLOOR + plan.WALL_HEIGHT),
                ("the ramp's middle", (59.0, (plan.RAMP[1] + plan.RAMP[3]) * 0.5), plan.HALL_FLOOR + plan.WALL_HEIGHT * 0.5),
                ("the drift room", (74.0, 12.0), plan.DRIFT_FLOOR),
                ("the top of the climb", (80.0, 80.0), plan.UPPER_FLOOR),
                ("the shaft room", (115.0, 116.0), plan.SHAFT_FLOOR),
                ("the chasm", (106.0, 66.0), plan.UPPER_FLOOR - plan.CHASM_DEPTH)):
            with self.subTest(name):
                self.assertTrue(plan.nearest(*point)[0] < 0.0)
                self.assertAlmostEqual(plan.height(*point), expected)

    def test_the_rock_rises_to_its_top_over_the_wall_s_rise(self):
        west = plan.HALL[0]
        self.assertAlmostEqual(plan.height(west - plan.WALL_RISE * 0.5, 40.0), plan.HALL_FLOOR + plan.WALL_HEIGHT * 0.5)
        self.assertAlmostEqual(plan.height(west - plan.WALL_RISE, 40.0), plan.HALL_FLOOR + plan.WALL_HEIGHT)
        self.assertAlmostEqual(plan.height(west - 3.0, 40.0), plan.HALL_FLOOR + plan.WALL_HEIGHT)

    def test_the_chasm_lies_under_the_bridge_only(self):
        self.assertTrue(plan.in_chasm(106.0, 66.0))
        self.assertFalse(plan.in_chasm(plan.CHASM_WEST - 0.1, 66.0))
        self.assertFalse(plan.in_chasm(plan.CHASM_EAST + 0.1, 66.0))
        self.assertLess(plan.BRIDGE[0], plan.CHASM_WEST)
        self.assertGreater(plan.BRIDGE[2], plan.CHASM_EAST)

    def test_outward_points_from_the_open_area_into_the_rock(self):
        x, y = plan.outward(plan.HALL[0], 40.0)
        self.assertAlmostEqual(x, -1.0)
        self.assertAlmostEqual(y, 0.0)

    def test_the_open_area_is_one_piece_with_one_foot_line(self):
        self.assertEqual(len(self.lines), 1)
        line = self.lines[0]
        area = sum(a[0] * b[1] - b[0] * a[1] for a, b in zip(line, line[1:] + line[:1])) * 0.5
        # Counterclockwise: the open area lies on the line's left.
        self.assertGreater(area, 2000.0)
        self.assertEqual(len(set(line)), len(line))

    def test_no_corner_of_the_foot_line_lies_in_the_rock(self):
        for line in self.lines:
            for x, y in line:
                with self.subTest(corner=(x, y)):
                    self.assertLessEqual(plan.nearest(x, y)[0], 1e-9)

    def test_the_terrain_is_level_just_inside_the_whole_foot_line(self):
        for line in self.lines:
            for (ax, ay), (bx, by) in zip(line, line[1:] + line[:1]):
                length = math.hypot(bx - ax, by - ay)
                # A millimeter to the line's left, into the open area.
                nx, ny = -(by - ay) / length * 0.001, (bx - ax) / length * 0.001
                for step in range(1, 8):
                    t = step / 8.0
                    with self.subTest(edge=((ax, ay), (bx, by)), t=t):
                        self.assertTrue(level(ax + (bx - ax) * t + nx, ay + (by - ay) * t + ny))

    def test_a_cut_of_the_foot_line_is_never_flatter_than_one_sample_over_the_cut_s_length(self):
        slanted = 0
        for line in self.lines:
            for (ax, ay), (bx, by) in zip(line, line[1:] + line[:1]):
                dx, dy = abs(bx - ax), abs(by - ay)
                with self.subTest(edge=((ax, ay), (bx, by))):
                    self.assertGreaterEqual(math.hypot(dx, dy), plan.SAMPLE - 1e-9)
                    if dx > 1e-9 and dy > 1e-9:
                        # One cut, or cuts of one slope in a row, as along a passage that runs askew.
                        slanted += 1
                        self.assertGreaterEqual(min(dx, dy) / max(dx, dy), plan.SAMPLE / plan.STEP_CUT - 1e-9)
        self.assertGreater(slanted, 0)

    def test_the_pillars_stand_on_the_hall_s_floor(self):
        for x, y in plan.PILLARS:
            with self.subTest(pillar=(x, y)):
                self.assertLess(y, plan.LEDGE_EDGE)
                self.assertAlmostEqual(plan.height(x, y), plan.HALL_FLOOR)


if __name__ == "__main__":
    unittest.main()
