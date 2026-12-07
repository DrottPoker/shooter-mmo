"""The pieces an underground kit's generator builds with.

A kit is one file of many pieces that a World's builder sets side by side on a grid of CELL meters
to make an underground room. Blender axes: X east, Y north (Unity +Z), Z up. Every piece has its own
root, an empty at the origin, and is built around that origin on the floor's top. The hierarchy is
the underground kit convention of docs/ART_PIPELINE.md:
  <Piece>                        a root, an empty at the origin
    <Piece>_Base                 what stays when the piece is cut down: the base course
    <Piece>_Upper                what the cut hides; a piece with one is cut down toward the camera
      Col_Box_<Piece>            the space the piece takes in plan
    Outside_<Piece>              on the back face of a piece of the outer wall, its +Y out of the room
    <Piece>_<Part>, Col_Box_<Piece>_<Part>, Col_Mesh_<Piece>, Light_<Piece>: everything else of the piece
A wall piece stands with its front on y = 0, its body behind it, and the room on its +Y side.
The drawing parts, UV layouts, colliders, and lights are those of room.py.
"""
import math
import sys

import bpy
from mathutils import Matrix

import room
from room import Part

CELL = 2.0                  # the grid: a wall piece is one cell long
HEIGHT = 2.5                # every underground wall
BASE = 0.3                  # the base course that stays when a piece is cut down

PIECES = []

# The sides of a box by its corners, counterclockwise seen from outside: corners 0 to 3 at the
# bottom from the south-west corner eastward around, 4 to 7 above them.
SIDES = {"bottom": (0, 3, 2, 1), "south": (0, 1, 5, 4), "east": (1, 2, 6, 5), "north": (2, 3, 7, 6),
         "west": (3, 0, 4, 7), "top": (4, 5, 6, 7)}


def piece(name):
    root = room.empty(name)
    PIECES.append(root)
    return root


class Shifted(Part):
    """A part whose faces lie further along their tiles by a shift in meters: a variant of a wall
    piece that shows the next stretch of the tile's stones."""

    def __init__(self, name, parent, shift):
        super().__init__(name, parent)
        self.shift = shift

    def uvs(self, face, mat):
        tile = room.TILE_OF.get(mat.name)
        size = tile.meters if tile is not None else 1.0
        return [(u + self.shift / size, v) for u, v in super().uvs(face, mat)]


def base(root, shift=0.0):
    return Shifted(root.name + "_Base", root, shift)


def upper(root, shift=0.0):
    return Shifted(root.name + "_Upper", root, shift)


def faced_box(part, lo, hi, mats, skip=()):
    """A box whose sides have their own materials: mats gives a side's material, "all" the others'.
    A skipped side is not drawn."""
    (x0, y0, z0), (x1, y1, z1) = lo, hi
    corners = [(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
               (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]
    for side, face in SIDES.items():
        if side not in skip:
            part.add([corners[i] for i in face], [(0, 1, 2, 3)], mats.get(side, mats.get("all")), closed=False)
    return part


def outside(root, y):
    """Marks a piece of the outer wall: a point on its back face, y in the piece's space, and the
    direction out of the room, the marker's +Y."""
    marker = room.empty("Outside_" + root.name, root)
    marker.matrix_basis = Matrix.Translation((0.0, y, 0.0)) @ Matrix.Rotation(math.pi, 4, "Z")
    return marker


def finish(label):
    """Fills every mesh, checks the names, prints each piece's triangles, and saves."""
    for part in room.PARTS:
        part.finish()
    bpy.context.view_layer.update()
    names = [obj.name for obj in room.EXPORT.all_objects]
    bad = [name for name in names if not name.replace("_", "").isalnum()]
    # Everything below a piece carries the piece's name, so no two pieces share a name.
    for root in PIECES:
        owned = tuple(prefix + root.name for prefix in ("", "Col_Box_", "Col_Mesh_", "Light_", "Outside_"))
        bad += [obj.name for obj in root.children_recursive
                if not any(obj.name == own or obj.name.startswith(own + "_") for own in owned)]
    total = 0
    for root in PIECES:
        triangles = 0
        for obj in root.children_recursive:
            if obj.type == "MESH" and not obj.name.startswith("Col_"):
                obj.data.calc_loop_triangles()
                triangles += len(obj.data.loop_triangles)
        total += triangles
        print("%s %s triangles %d" % (label, root.name, triangles))
    print("%s pieces %d, objects %d, triangles %d, lights %d, bad names %s" % (
        label, len(PIECES), len(names), total, len(room.LIGHTS), bad))
    if bad or len(set(names)) != len(names):
        raise SystemExit("%s breaks a rule of the underground kit convention." % label)
    if bpy.data.filepath:
        bpy.ops.wm.save_mainfile()
    else:
        bpy.ops.wm.save_as_mainfile(filepath=sys.argv[sys.argv.index("--") + 1])
