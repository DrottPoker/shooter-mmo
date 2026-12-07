"""The pieces an underground room's generator builds with.

Blender axes: X east, Y north (Unity +Z), Z up. One unit is one meter. The room's origin is the
south-west corner of its place on the floor's top. The hierarchy is the underground room convention
of docs/ART_PIPELINE.md:
  <Room>                         the root, an empty
    Wall_<Name>                  an outer wall piece: one flat face, drawn toward the room only;
                                 its origin lies on that face and its local +Y points into the room
      Col_Box_<Name>             the wall's whole box, behind the face
    Col_Box_<Name>               a box collider: a box in its own space
    Col_Mesh_<Name>              a mesh collider
    Light_<Name>                 a point light: its color, power, and reach go to Unity
    everything else              is drawn as it is
Every vertex is placed by the generator, in the room's space. The generic pieces, the Export
collection, painted images, materials, empties, closed shapes, and box meshes, come from
model_build/shapes.py.
"""
import math
import os
import sys

import bpy
from mathutils import Matrix, Vector, geometry

# The generic pieces that the generators of static models share.
sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), os.pardir, "model_build"))

from shapes import EXPORT, box_mesh, empty, painted_image, solid  # noqa: E402,F401
import shapes  # noqa: E402

WALL_HEIGHT = 3.0           # an outer wall, and the most a part of the room rises above the floor
WALL_THICKNESS = 0.5
BASE = 0.3                  # the darker course at a wall's foot
FLOOR_THICKNESS = 0.5       # how far the floor's colliders reach below its top
MAXIMUM_PIECE = 8.0         # the longest side of a floor or wall piece, so few lights reach one
SHARP = 40.0                # the angle in degrees from which a smooth shape keeps an edge
MAXIMUM_LIGHTS = 3          # lights that may reach one drawn piece; the fourth is the player's own

TILE_OF = {}                # a painted material's tile, by the material's name
PARTS = []
LIGHTS = []


def material(name, color=(1.0, 1.0, 1.0), glow=0.0, tile=None, image=None):
    """A material of one color, or with a tile, whose painted image repeats over the Base Color. One
    that glows shines in its own color, which Unity makes its emission. Its viewport color is its
    color."""
    mat = shapes.material(name, color, glow, image if tile is not None else None)
    mat.diffuse_color = (*color, 1.0)
    if tile is not None:
        TILE_OF[name] = tile
    return mat


def room_matrix(obj):
    """The object's matrix in the room's space: the root stands at the origin, not turned."""
    matrix = Matrix.Identity(4)
    while obj is not None:
        matrix = obj.matrix_basis @ matrix
        obj = obj.parent
    return matrix


def place(obj, parent, placement=None):
    EXPORT.objects.link(obj)
    obj.parent = parent
    if placement is not None:
        obj.matrix_basis = room_matrix(parent).inverted() @ placement


class Part:
    """One mesh object, filled with shapes given in the room's space.

    Its layout says how its UVs are laid (see uvs): "plain" with u along an upright face and v up,
    "staves" with u up and v along the face, for wood whose grain stands, and "north" with u north
    on a flat face, for timber that lies from south to north."""

    def __init__(self, name, parent, placement=None, layout="plain"):
        self.mesh = bpy.data.meshes.new(name)
        self.obj = bpy.data.objects.new(name, self.mesh)
        place(self.obj, parent, placement)
        self.layout = layout
        self.verts, self.faces, self.slots, self.materials, self.smooth = [], [], [], [], []
        self.given = []
        PARTS.append(self)

    def add(self, verts, faces, mat=None, clean=False, closed=True, smooth=False, uvs=None):
        """A shape. An open one keeps the winding of its faces as given: each is seen from the side
        where its corners run counterclockwise. An open shape may give its faces' UVs itself, in
        meters, one per corner of each face, where a texture must run on over faces that do not lie
        in one plane, as along the rock of a mine."""
        if closed:
            if uvs is not None:
                raise ValueError("Only an open shape gives its own UVs.")
            verts, faces = solid(verts, faces, clean)
        offset = len(self.verts)
        self.verts += [tuple(v) for v in verts]
        self.faces += [tuple(i + offset for i in face) for face in faces]
        if mat is not None and mat not in self.materials:
            self.materials.append(mat)
        self.slots += [self.materials.index(mat) if mat is not None else 0] * len(faces)
        self.smooth += [smooth] * len(faces)
        self.given += list(uvs) if uvs is not None else [None] * len(faces)
        return self

    def prism(self, outline, z0, z1, mat=None, clean=False):
        """An outline of (x, y) points from z0 up to z1; either may be a function of (x, y)."""
        count = len(outline)
        bottom = [(x, y, z0(x, y) if callable(z0) else z0) for x, y in outline]
        top = [(x, y, z1(x, y) if callable(z1) else z1) for x, y in outline]
        faces = [tuple(range(count)), tuple(range(count, 2 * count))]
        for i in range(count):
            j = (i + 1) % count
            faces.append((i, j, count + j, count + i))
        return self.add(bottom + top, faces, mat, clean)

    def block(self, lo, hi, mat=None):
        (x0, y0, z0), (x1, y1, z1) = lo, hi
        return self.prism([(x0, y0), (x1, y0), (x1, y1), (x0, y1)], z0, z1, mat)

    def box(self, lo, hi, mat, top=None):
        """A box whose top may be of another material, as a raised floor's is."""
        (x0, y0, z0), (x1, y1, z1) = lo, hi
        verts = [(x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0),
                 (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)]
        self.add(verts, [(0, 3, 2, 1), (0, 1, 5, 4), (1, 2, 6, 5), (2, 3, 7, 6), (3, 0, 4, 7)], mat, closed=False)
        return self.add(verts[4:], [(0, 1, 2, 3)], top or mat, closed=False)

    def beam(self, outline, x0, x1, mat=None):
        """An outline of (y, z) points from x0 east to x1."""
        count = len(outline)
        verts = [(x0, y, z) for y, z in outline] + [(x1, y, z) for y, z in outline]
        faces = [tuple(range(count)), tuple(range(count, 2 * count))]
        for i in range(count):
            j = (i + 1) % count
            faces.append((i, j, count + j, count + i))
        return self.add(verts, faces, mat)

    def lathe(self, center, profile, sides, mat=None, turn=0.0, caps=True, smooth=False):
        """A shape turned around an upright axis through center (x, y): rings of (z, radius), bottom
        first. Without caps it is an open band, seen from outside. A smooth one is shaded round,
        with an edge where its faces meet at more than SHARP degrees, as at its caps."""
        cx, cy = center
        ring = [(math.cos(turn + 2.0 * math.pi * i / sides), math.sin(turn + 2.0 * math.pi * i / sides))
                for i in range(sides)]
        verts = [(cx + c * r, cy + s * r, z) for z, r in profile for c, s in ring]
        faces = []
        for k in range(len(profile) - 1):
            for i in range(sides):
                j = (i + 1) % sides
                faces.append((k * sides + i, k * sides + j, (k + 1) * sides + j, (k + 1) * sides + i))
        if caps:
            last = (len(profile) - 1) * sides
            faces += [tuple(range(sides)), tuple(range(last, last + sides))]
        return self.add(verts, faces, mat, clean=caps, closed=caps, smooth=smooth)

    def uvs(self, face, mat):
        """A face's UVs, one per corner, in meters over its material's tile (1 m for a material
        without a tile), from the corners in the room's space:
          an upright face: u along the face, v the height above the tile's base, so a wall above
            its base course shows whole courses; for "staves" the two change places;
          a flat face: u east, v north; for "north" u north, v west;
          a sloped face: u along its lower edge, v up the slope.
        u is to the right as the face is seen from its front, so nothing is mirrored."""
        points = [Vector(self.verts[i]) for i in face]
        tile = TILE_OF.get(mat.name)
        size = tile.meters if tile is not None else 1.0
        base = tile.base if tile is not None else 0.0
        n = geometry.normal(points)
        if abs(n.z) > 0.95:
            if self.layout == "north":
                return [(p.y / size, -p.x / size) for p in points]
            return [(p.x / size, p.y / size) for p in points]
        if abs(n.z) < 0.05:
            t = Vector((-n.y, n.x)).normalized()
            if self.layout == "staves":
                return [(p.z / size, -p.xy.dot(t) / size) for p in points]
            return [(p.xy.dot(t) / size, (p.z - base) / size) for p in points]
        t = Vector((0.0, 0.0, 1.0)).cross(n).normalized()
        s = n.cross(t)
        return [(p.dot(t) / size, p.dot(s) / size) for p in points]

    def laid(self, face, mat, given):
        """A face's UVs: those it was given, in meters, over its material's tile, or those of uvs."""
        if given is None:
            return self.uvs(face, mat)
        tile = TILE_OF.get(mat.name)
        size = tile.meters if tile is not None else 1.0
        return [(u / size, v / size) for u, v in given]

    def finish(self):
        inverse = room_matrix(self.obj).inverted()
        self.mesh.from_pydata([tuple(inverse @ Vector(v)) for v in self.verts], [], self.faces)
        for mat in self.materials:
            self.mesh.materials.append(mat)
        self.mesh.polygons.foreach_set("material_index", self.slots)
        if any(self.smooth):
            self.mesh.polygons.foreach_set("use_smooth", self.smooth)
            self.mesh.set_sharp_from_angle(angle=math.radians(SHARP))
        if self.materials:
            # A drawn part's one UV map; collider proxies have no material and none.
            layer = self.mesh.uv_layers.new(name="UVMap")
            layer.data.foreach_set("uv", [value for face, slot, given in zip(self.faces, self.slots, self.given)
                                          for uv in self.laid(face, self.materials[slot], given) for value in uv])
        self.mesh.update()


def collision_box(name, parent, placement, half):
    """A box collider: a box around its own origin, placed by a matrix in the room's space."""
    obj = bpy.data.objects.new("Col_Box_" + name, box_mesh("Col_Box_" + name, half))
    place(obj, parent, placement)
    return obj


def collision_block(name, parent, lo, hi):
    low, high = Vector(lo), Vector(hi)
    return collision_box(name, parent, Matrix.Translation((low + high) * 0.5), tuple((high - low) * 0.5))


def light(name, parent, position, watts, reach, color):
    """A point light at a position in the room's space. Unity gets its color, its power as
    intensity, and its reach as range."""
    data = bpy.data.lights.get("Light_" + name) or bpy.data.lights.new("Light_" + name, "POINT")
    data.type = "POINT"
    data.color = color
    data.energy = watts
    data.use_custom_distance = True
    data.cutoff_distance = reach
    data.shadow_soft_size = 0.05
    obj = bpy.data.objects.new("Light_" + name, data)
    place(obj, parent, Matrix.Translation(position))
    LIGHTS.append((obj.name, Vector(position), reach))
    return obj


def torch(root, name, position, iron, wood, glow, watts, reach, color, flame=1.9):
    """A burning torch in an iron stand on the floor at a position, and its light in the flame, that
    high above the floor. It stands free, so it looks the same from every side: what hangs on a wall
    hangs in the air wherever the wall is not drawn."""
    x, y, z = position
    part = Part(name, root)
    part.lathe((x, y), [(z, 0.17), (z + 0.03, 0.17), (z + 0.07, 0.04)], 8, iron)
    part.lathe((x, y), [(z + 0.05, 0.022), (z + 1.58, 0.022)], 6, iron)
    part.lathe((x, y), [(z + 1.56, 0.05), (z + 1.76, 0.115)], 8, iron)
    part.lathe((x, y), [(z + 1.60, 0.04), (z + 1.82, 0.085)], 6, wood)
    part.lathe((x, y), [(z + 1.80, 0.06), (z + 1.90, 0.10), (z + 1.99, 0.065), (z + 2.16, 0.005)], 6, glow)
    collision_block(name, part.obj, (x - 0.17, y - 0.17, z), (x + 0.17, y + 0.17, z + 1.76))
    light(name, part.obj, (x, y, z + flame), watts, reach, color)
    return part


def pieces(length):
    """How many equal pieces of at most MAXIMUM_PIECE a length is built of."""
    return max(1, math.ceil(length / MAXIMUM_PIECE - 0.0001))


def cuts(low, high, inner=()):
    """The edges of the pieces between low and high: equal pieces of at most MAXIMUM_PIECE between
    every two of the edges that must be kept."""
    edges = [low] + [value for value in sorted(inner) if low < value < high] + [high]
    result = [low]
    for a, b in zip(edges, edges[1:]):
        count = pieces(b - a)
        result += [a + (b - a) * (i + 1) / count for i in range(count)]
    return result


def wall(root, name, start, end, toward, stone, stone_dark, height=WALL_HEIGHT, thickness=WALL_THICKNESS,
         reach=0.0):
    """An outer wall from start to end, both on its face toward the room, in pieces of at most
    MAXIMUM_PIECE: each one flat face with a base course, drawn toward the room only, and the
    wall's whole box behind it. toward is the direction into the room. The boxes of the first
    and the last piece reach further than the face by reach, into the corner behind the next wall."""
    a, b, n = Vector(start), Vector(end), Vector(toward).normalized()
    count = pieces((b - a).length)
    turn = Matrix.Rotation(math.atan2(-n.x, n.y), 4, "Z")
    for index in range(count):
        p0, p1 = a + (b - a) * index / count, a + (b - a) * (index + 1) / count
        middle, half = (p0 + p1) * 0.5, (p1 - p0).length * 0.5
        full = "%s%02d" % (name, index + 1)
        part = Part("Wall_" + full, root, Matrix.Translation((middle.x, middle.y, 0.0)) @ turn)
        # Seen from the room, the face's right is the wall's local -X.
        right = Vector((-n.y, n.x))
        for z0, z1, mat in ((0.0, BASE, stone_dark), (BASE, height, stone)):
            low, high = middle - right * half, middle + right * half
            part.add([(low.x, low.y, z0), (high.x, high.y, z0), (high.x, high.y, z1), (low.x, low.y, z1)],
                     [(0, 1, 2, 3)], mat, closed=False)
        before, after = (reach if index == 0 else 0.0), (reach if index == count - 1 else 0.0)
        along = (p1 - p0).normalized()
        center = (p0 - along * before + p1 + along * after) * 0.5 - n * (thickness * 0.5)
        collision_box(full, part.obj, Matrix.Translation((center.x, center.y, height * 0.5)) @ turn,
                      (half + (before + after) * 0.5, thickness * 0.5, height * 0.5))


def floor(root, name, x_edges, y_edges, mat, hole=None, z=0.0):
    """The floor's drawn top: one flat piece between every two edges, but not over the hole
    (x0, y0, x1, y1), whose edges must be among the edges given."""
    for column, (x0, x1) in enumerate(zip(x_edges, x_edges[1:])):
        for row, (y0, y1) in enumerate(zip(y_edges, y_edges[1:])):
            if hole is not None and x0 >= hole[0] - 0.001 and x1 <= hole[2] + 0.001 \
                    and y0 >= hole[1] - 0.001 and y1 <= hole[3] + 0.001:
                continue
            Part("%s_%d_%d" % (name, column, row), root).add(
                [(x0, y0, z), (x1, y0, z), (x1, y1, z), (x0, y1, z)], [(0, 1, 2, 3)], mat, closed=False)


def floor_colliders(root, name, x_edges, y_edges, hole=None):
    for column, (x0, x1) in enumerate(zip(x_edges, x_edges[1:])):
        for row, (y0, y1) in enumerate(zip(y_edges, y_edges[1:])):
            if hole is not None and x0 >= hole[0] - 0.001 and x1 <= hole[2] + 0.001 \
                    and y0 >= hole[1] - 0.001 and y1 <= hole[3] + 0.001:
                continue
            collision_block("%s_%d_%d" % (name, column, row), root, (x0, y0, -FLOOR_THICKNESS), (x1, y1, 0.0))


def finish(label):
    """Fills every mesh, checks the names and the light rule, prints the counts, and saves."""
    for part in PARTS:
        part.finish()
    bpy.context.view_layer.update()
    names = [obj.name for obj in EXPORT.all_objects]
    bad = [name for name in names if not name.replace("_", "").isalnum()]
    drawn = [obj for obj in EXPORT.all_objects if obj.type == "MESH" and not obj.name.startswith("Col_")]
    triangles, crowded, longest = 0, [], 0.0
    for obj in drawn:
        obj.data.calc_loop_triangles()
        triangles += len(obj.data.loop_triangles)
        matrix = room_matrix(obj)
        points = [matrix @ v.co for v in obj.data.vertices]
        low = Vector((min(p.x for p in points), min(p.y for p in points), min(p.z for p in points)))
        high = Vector((max(p.x for p in points), max(p.y for p in points), max(p.z for p in points)))
        longest = max(longest, high.x - low.x, high.y - low.y)
        reaching = [light_name for light_name, position, reach in LIGHTS
                    if (Vector((min(max(position.x, low.x), high.x), min(max(position.y, low.y), high.y),
                                min(max(position.z, low.z), high.z))) - position).length <= reach]
        if len(reaching) > MAXIMUM_LIGHTS:
            crowded.append((obj.name, reaching))
    print("%s objects %d, drawn meshes %d, triangles %d, box colliders %d, mesh colliders %d, lights %d, "
          "longest piece %.2f, pieces with too many lights %s, bad names %s" % (
              label, len(names), len(drawn), triangles, sum(name.startswith("Col_Box_") for name in names),
              sum(name.startswith("Col_Mesh_") for name in names), len(LIGHTS), longest, crowded, bad))
    if crowded or bad or len(set(names)) != len(names):
        raise SystemExit("%s breaks a rule of the underground room convention." % label)
    if bpy.data.filepath:
        bpy.ops.wm.save_mainfile()
    else:
        bpy.ops.wm.save_as_mainfile(filepath=sys.argv[sys.argv.index("--") + 1])
