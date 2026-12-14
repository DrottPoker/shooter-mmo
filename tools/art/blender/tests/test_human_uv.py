"""Regression cases for the UV checks on a whole material."""

import pathlib
import sys
import unittest

try:
    import numpy as np
except ModuleNotFoundError as error:
    if error.name != "numpy":
        raise
    raise unittest.SkipTest("Install numpy from requirements.txt to run the UV checks") from None

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))

from human_base import uv_checks  # noqa: E402


class UvChecks(unittest.TestCase):
    def setUp(self):
        self.face = [(0, 0), (1, 0), (0, 1)]

    def test_shared_edges_and_corners_are_legal_in_either_winding(self):
        neighbour = [(1, 0), (0, 1), (1, 1)]
        for order in (neighbour, neighbour[::-1]):
            self.assertEqual([], uv_checks.problems([self.face, order]))
        tip = [(0.5, 0.5), (1, 0.75), (0.75, 1)]
        self.assertEqual([], uv_checks.problems([self.face, tip]))

    def test_crossing_edges_containment_and_identical_faces_overlap(self):
        for other in ([(0, 0.7), (0.7, 0), (1, 1)], [(0.1, 0.1), (0.2, 0.1), (0.2, 0.2)], self.face[::-1]):
            self.assertEqual(["1 overlapping UV triangle pairs"], uv_checks.problems([self.face, other]))

    def test_subpixel_overlap_is_detected(self):
        nearly_clear = [(1, 0), (0, 1), (0.5, 0.499999)]
        self.assertTrue(uv_checks.problems([self.face, nearly_clear]))

    def test_invalid_triangles(self):
        for value in (np.nan, np.inf, -0.01, 1.01, 0):
            self.assertTrue(uv_checks.problems([[(0, 0), (value, 0), (0, 1)]]))
