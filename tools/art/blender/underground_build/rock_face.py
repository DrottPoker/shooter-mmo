"""The rock's face that the quarry mine and the cave kit share: upright creases of the rock, each a
list of points from its foot to its top, skinned with triangles that lean at most MAXIMUM_LEAN from
upright, so the top-down camera reads the face as a wall.

Seen from behind and above, a face that leans back turns its front to the camera once the camera
looks down steeper than the face leans, so no face of the rock leans more than MAXIMUM_LEAN from
upright, which the camera's steepest pitch of 80 degrees allows. See Underground Rooms and
Underground Kits in docs/ART_PIPELINE.md.
"""
import math
import random

from mathutils import Vector

MAXIMUM_LEAN = 10.0         # degrees from upright that a face of the rock may lean, either way


class Wave:
    """A smooth value between -1 and 1 along a line that closes after its length."""

    def __init__(self, seed, length, period):
        rng = random.Random(seed)
        self.count = max(3, round(length / period))
        self.step = length / self.count
        self.values = [rng.uniform(-1.0, 1.0) for _ in range(self.count)]

    def __call__(self, station):
        position = station / self.step
        index = math.floor(position)
        t = position - index
        t = t * t * (3.0 - 2.0 * t)
        a, b = self.values[index % self.count], self.values[(index + 1) % self.count]
        return a + (b - a) * t


def stations_of(columns, closed=False):
    """The distance along the foot of a face at each of its creases, and at its end where it closes."""
    feet = [column[0] for column in columns] + ([columns[0][0]] if closed else [])
    result = [0.0]
    for a, b in zip(feet, feet[1:]):
        result.append(result[-1] + math.hypot(b[0] - a[0], b[1] - a[1]))
    return result


def ribbon(near, far, u_near, u_far):
    """The triangles of the face between two creases of as many points, given in the order in which
    the open area lies on the left: each as its row, its corners seen from the open area, their UVs
    in meters, the crease's u and the height, and how far it leans, the sine of its angle from
    upright. A triangle without area is left out."""
    for row in range(len(near) - 1):
        for corners in ((far[row], near[row], near[row + 1]), (far[row], near[row + 1], far[row + 1])):
            a, b, c = (Vector(p) for p in corners)
            normal = (b - a).cross(c - a)
            if normal.length < 1e-9:
                continue
            uvs = [(u_far if p in far else u_near, p[2]) for p in corners]
            yield row, corners, uvs, abs(normal.normalized().z)
