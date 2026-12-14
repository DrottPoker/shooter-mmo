"""UV checks on the triangles drawn by the client, including overlaps on the same side."""

import numpy as np


def _cross(a, b):
    return a[..., 0] * b[..., 1] - a[..., 1] * b[..., 0]


def overlaps(triangles):
    """Count intersecting interiors. Shared edges and corners are legal."""
    low, high = triangles.min(axis=1), triangles.max(axis=1)
    pairs = []
    active = set()
    for i in np.argsort(low[:, 0]):
        active = {j for j in active if high[j, 0] > low[i, 0]}
        pairs.extend((i, j) for j in active if high[j, 1] > low[i, 1] and high[i, 1] > low[j, 1])
        active.add(i)

    # A separating edge of either triangle rules out an overlap. Test in double precision.
    candidates = np.array(pairs, dtype=int).reshape(-1, 2)
    for first, second in ((0, 1), (1, 0)):
        a, b = triangles[candidates[:, first]], triangles[candidates[:, second]]
        edge = np.roll(a, -1, axis=1) - a
        side = _cross(edge[:, :, None], b[:, None] - a[:, :, None])
        winding = np.sign(_cross(edge[:, 0], edge[:, 1]))
        inside = (side * winding[:, None, None]).max(axis=2)
        candidates = candidates[(inside > 1e-14).all(axis=1)]
    return len(candidates)


def problems(triangles):
    """Report invalid coordinates, collapsed triangles and overlapping UVs of one material."""
    triangles = np.asarray(triangles, dtype=float).reshape(-1, 3, 2)
    if not len(triangles):
        return ["no UV triangles"]
    if not np.isfinite(triangles).all() or triangles.min() < 0 or triangles.max() > 1:
        return ["UVs outside the unit square or not finite"]
    a, b, c = triangles.transpose(1, 0, 2)
    collapsed = int(np.count_nonzero(np.abs(_cross(b - a, c - a)) <= 1e-14))
    if collapsed:
        return [f"{collapsed} collapsed UV triangles"]
    count = overlaps(triangles)
    return [f"{count} overlapping UV triangle pairs"] if count else []
