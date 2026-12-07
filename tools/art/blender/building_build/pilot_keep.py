"""Builds the pilot keep, the building that takes every part of the building chain.

Run it from the repository root on the asset's file, which it fills and saves:
  & $env:BLENDER_PATH --background --factory-startup art/Buildings/PilotKeep/PilotKeep.blend `
      --python tools/art/blender/building_build/pilot_keep.py
then record the content with tools/art/Update-ArtContent.ps1 -Asset art/Buildings/PilotKeep. Without
a file it saves to the path after "--". See Buildings in docs/ART_PIPELINE.md.

Blender axes: X east, Y north (Unity +Z), Z up. One unit is one meter. The
hierarchy is the building convention of docs/ART_PIPELINE.md:
  PilotKeep                      the root, an empty
    Storey_<n>_<Name>            an empty at the storey's floor height, the roof last
      Footprint_<n>              the storey's outline, flat, read on import and not drawn
      Wall_<n>_<Name>            an outer wall: its base, origin on the outer face, local +Y out
      Partition_<n>_<Name>       an inner wall: its base
        <wall>_Upper             what the cutaway hides, with what hangs on the wall
      Col_Box_<Name>             a box collider: a box in its own space
      Col_Mesh_<Name>            a mesh collider
      Light_<Name>               a point light: its color, power, and reach go to Unity
      everything else            stays while the storey shows
Every outline is given in the storey's space and every vertex is placed by this script.

The keep is colored with one tiling texture per material, painted by tiles.py. Every drawn part has
one UV map, UVMap, laid in meters over the tile's size: see Part.uvs.
"""
import math
import os
import sys
import tempfile

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector, geometry

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from tiles import KEEP_TILES, image_name, srgb8  # noqa: E402

T = 0.6                     # outer wall thickness
PT = 0.4                    # partition thickness
BASE = 0.3                  # height of the wall base that stays when the wall is cut
H = 3.6                     # storey height
SLAB = 0.25
TC = Vector((7.0, 5.0))     # tower center, on the keep's north-east corner
TR_OUT, TR_IN, TR_CORE = 3.6, 3.0, 1.4
RIDGE, EAVE = 2.9, 0.4
RISE = H / 11.0             # 11 risers of 0.327 m per storey
TREAD = 0.5
ARC_BOX = 15.0              # the widest piece of a curved wall that one box collider stands for
# The stair down to the cellar, in the west room along the west wall: its well, the y of its
# head in the north, and six steps that descend southward below the ground.
CELLAR_X0, CELLAR_X1 = -6.4, -4.4
CELLAR_HEAD, CELLAR_STEPS, CELLAR_RISE = 2.6, 6, 0.33
CELLAR_FOOT = CELLAR_HEAD - CELLAR_STEPS * TREAD
CELLAR_BOTTOM = -2.5        # how far down the well's pieces reach
CURB, CURB_HEIGHT = 0.3, 0.5  # the well's lining, which stands above the floor as a curb
SILL = 0.2                  # the stone sill before the first step

scene = bpy.context.scene
EXPORT = bpy.data.collections.get("Export")
if EXPORT is None:
    EXPORT = bpy.data.collections.new("Export")
    scene.collection.children.link(EXPORT)
for old in list(EXPORT.all_objects):
    bpy.data.objects.remove(old, do_unlink=True)
for old in list(bpy.data.meshes):
    if old.users == 0:
        bpy.data.meshes.remove(old)


TILE_OF = {}                # a painted material's tile, by the material's name


def painted_image(name, pixels):
    """The image of a painted tile, packed into the file as a PNG the way paint.py stores one: from
    memory, with a path relative to the file. A second run paints the same image again."""
    height, width = pixels.shape[:2]
    image = bpy.data.images.get(name) or bpy.data.images.new(name, width, height, alpha=False)
    if tuple(image.size) != (width, height):
        image.scale(width, height)
    image.colorspace_settings.name = "sRGB"
    rgba = np.ones((height, width, 4), np.float32)
    rgba[:, :, :3] = srgb8(pixels) / 255.0
    image.pixels.foreach_set(rgba.ravel())
    image.update()
    with tempfile.TemporaryDirectory() as scratch:
        path = os.path.join(scratch, name + ".png")
        image.filepath_raw = path
        image.file_format = "PNG"
        image.save()
        with open(path, "rb") as f:
            png = f.read()
    image.filepath_raw = "//%s.png" % name
    image.pack(data=png, data_len=len(png))
    image.source = "FILE"
    return image


def material(name, color=(1.0, 1.0, 1.0), glow=0.0, tile=None):
    """A material of one color, or with a tile, whose painted image repeats over the Base Color. One
    that glows shines in its own color, which Unity makes its emission."""
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    nodes = mat.node_tree.nodes
    bsdf = nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["Roughness"].default_value = 0.85
    bsdf.inputs["Emission Color"].default_value = (*color, 1.0) if glow > 0.0 else (1.0, 1.0, 1.0, 1.0)
    bsdf.inputs["Emission Strength"].default_value = glow
    if tile is not None:
        node = next((n for n in nodes if n.type == "TEX_IMAGE"), None) or nodes.new("ShaderNodeTexImage")
        node.image = painted_image(image_name(name), tile.painter())
        node.extension = "REPEAT"
        node.interpolation = "Linear"
        node.location = (bsdf.location.x - 320.0, bsdf.location.y)
        mat.node_tree.links.new(node.outputs["Color"], bsdf.inputs["Base Color"])
        TILE_OF[name] = tile
    return mat


def painted(name):
    return material(name, tile=KEEP_TILES[name])


STONE = painted("M_PilotKeep_Stone")
STONE_DARK = painted("M_PilotKeep_StoneDark")
WOOD = painted("M_PilotKeep_Wood")
ROOF = painted("M_PilotKeep_Roof")
FLOOR = painted("M_PilotKeep_Floor")
CLOTH = painted("M_PilotKeep_Cloth")
GLOW = material("M_PilotKeep_Glow", (1.0, 0.70, 0.30), 1.0)
FLAME = (1.0, 0.72, 0.42)   # the color of every light in the keep


def empty(name, parent=None, loc=(0.0, 0.0, 0.0)):
    obj = bpy.data.objects.new(name, None)
    obj.empty_display_size = 0.3
    EXPORT.objects.link(obj)
    obj.parent = parent
    obj.location = loc
    return obj


def storey_matrix(obj):
    """The object's matrix in the space of its storey."""
    matrix = Matrix.Identity(4)
    while obj is not None and not obj.name.startswith("Storey_"):
        matrix = obj.matrix_basis @ matrix
        obj = obj.parent
    return matrix


def solid(verts, faces, clean=False):
    """One closed shape with its faces turned outward and its larger faces as triangles."""
    bm = bmesh.new()
    corners = [bm.verts.new(v) for v in verts]
    for face in faces:
        bm.faces.new([corners[i] for i in face])
    if clean:
        # A sloped top that meets the bottom leaves doubled vertices and empty faces.
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=0.0001)
        bmesh.ops.dissolve_degenerate(bm, edges=bm.edges, dist=0.0001)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    large = [face for face in bm.faces if len(face.verts) > 4]
    if large:
        bmesh.ops.triangulate(bm, faces=large)
    bm.verts.index_update()
    result = ([tuple(v.co) for v in bm.verts], [tuple(v.index for v in face.verts) for face in bm.faces])
    bm.free()
    return result


PARTS = []


def turned(angles):
    """Angles in radians, each turned by whole turns to lie within half a turn of the first."""
    return [angles[0] + (a - angles[0] + math.pi) % (2.0 * math.pi) - math.pi for a in angles]


class Part:
    """One mesh object, filled with shapes given in the storey's space.

    Its layout says how its UVs are laid (see uvs): "plain", "round" for a part around the tower,
    "wall" for a straight wall with its frame (a point on its first face, the direction out of that
    face, and its thickness), "tower" for a piece of the tower wall, and "cone" for the tower roof."""

    def __init__(self, name, parent, placement=None, layout="plain", frame=None):
        self.mesh = bpy.data.meshes.new(name)
        self.obj = bpy.data.objects.new(name, self.mesh)
        EXPORT.objects.link(self.obj)
        self.obj.parent = parent
        if placement is not None:
            self.obj.matrix_basis = storey_matrix(parent).inverted() @ placement
        self.layout, self.frame = layout, frame
        self.verts, self.faces, self.slots, self.materials = [], [], [], []
        PARTS.append(self)

    def add(self, verts, faces, mat=None, clean=False):
        verts, faces = solid(verts, faces, clean)
        offset = len(self.verts)
        self.verts += verts
        self.faces += [tuple(i + offset for i in face) for face in faces]
        if mat is not None and mat not in self.materials:
            self.materials.append(mat)
        self.slots += [self.materials.index(mat) if mat is not None else 0] * len(faces)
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

    def uvs(self, face, mat):
        """A face's UVs, one per corner, in meters over its material's tile, from the corners in the
        storey's space (1 m for a material without a tile):
          a vertical face: u along the face, v the height above the wall base, so every storey's wall
            above its base shows whole courses; on a cylinder around the tower ("round", "tower"), u
            around the tower, a whole number of tiles in a turn;
          a flat face: u east, v north;
          a sloped face: u along its eave, v up the slope;
          the top and bottom faces of a "wall" or "tower": u along the wall, v across it, so the
            thickness is one course of its stones;
          the "cone": u around the tower, a whole number of tiles in a turn at the eave, v up the
            slope from the eave.
        u is to the right as the face is seen from its front, so nothing is mirrored."""
        points = [Vector(self.verts[i]) for i in face]
        tile = TILE_OF.get(mat.name)
        size = tile.meters if tile is not None else 1.0
        n = geometry.normal(points)
        if abs(n.z) > 0.95:
            if self.layout in ("wall", "tower") and tile is not None and tile.course is not None:
                return self.across(points, n.z > 0.0, size, tile.course / size)
            return [(p.x / size, p.y / size) for p in points]
        if abs(n.z) < 0.05:
            if self.layout in ("round", "tower"):
                radii = [(p.xy - TC).length for p in points]
                if max(radii) - min(radii) < 0.01 and min(radii) > 1.0:
                    turns = round(2.0 * math.pi * radii[0] / size)
                    # Seen from inside the tower, u runs the other way round.
                    middle = sum(points, Vector((0.0, 0.0, 0.0))) / len(points)
                    side = 1.0 if n.xy.dot(middle.xy - TC) > 0.0 else -1.0
                    angles = turned([math.atan2(p.y - TC.y, p.x - TC.x) for p in points])
                    return [(side * a / (2.0 * math.pi) * turns, (p.z - BASE) / size) for a, p in zip(angles, points)]
            t = Vector((-n.y, n.x)).normalized()
            return [(p.xy.dot(t) / size, (p.z - BASE) / size) for p in points]
        if self.layout == "cone":
            turns = round(2.0 * math.pi * (TR_OUT + EAVE) / size)
            fall = math.sqrt(1.0 - n.z * n.z)
            eave = [i for i, p in enumerate(points) if (p.xy - TC).length > 0.01]
            angles = turned([math.atan2(points[i].y - TC.y, points[i].x - TC.x) for i in eave])
            u = [None] * len(points)
            for i, a in zip(eave, angles):
                u[i] = a / (2.0 * math.pi) * turns
            # The apex lies on every facet; each gives it the middle of its own eave.
            apex = sum(u[i] for i in eave) / len(eave)
            return [(apex if value is None else value, p.z / fall / size) for value, p in zip(u, points)]
        t = Vector((0.0, 0.0, 1.0)).cross(n).normalized()
        s = n.cross(t)
        return [(p.dot(t) / size, p.dot(s) / size) for p in points]

    def across(self, points, top, size, course):
        """The UVs of a wall's top or bottom face: u along the wall as on its first face, around the
        tower for a tower piece; v from 0 at the first face to one course at the other."""
        if self.layout == "tower":
            turns = round(2.0 * math.pi * TR_OUT / size)
            angles = turned([math.atan2(p.y - TC.y, p.x - TC.x) for p in points])
            uvs = [(a / (2.0 * math.pi) * turns, (TR_OUT - (p.xy - TC).length) / (TR_OUT - TR_IN) * course)
                   for a, p in zip(angles, points)]
        else:
            origin, out, depth = self.frame
            t = Vector((-out.y, out.x))
            uvs = [(p.xy.dot(t) / size, (origin - p.xy).dot(out) / depth * course) for p in points]
        # Seen from below, v runs the other way, so the face is not mirrored.
        return uvs if top else [(u, course - v) for u, v in uvs]

    def finish(self):
        inverse = storey_matrix(self.obj).inverted()
        self.mesh.from_pydata([tuple(inverse @ Vector(v)) for v in self.verts], [], self.faces)
        for mat in self.materials:
            self.mesh.materials.append(mat)
        self.mesh.polygons.foreach_set("material_index", self.slots)
        if self.materials:
            # A drawn part's one UV map; collider proxies and footprints have no material and none.
            layer = self.mesh.uv_layers.new(name="UVMap")
            layer.data.foreach_set("uv", [value for face, slot in zip(self.faces, self.slots)
                                          for uv in self.uvs(face, self.materials[slot]) for value in uv])
        self.mesh.update()


def collision_box(name, parent, placement, half):
    """A box collider: a box around its own origin, placed by a matrix in the storey's space."""
    hx, hy, hz = half
    verts = [(x, y, z) for z in (-hz, hz) for y in (-hy, hy) for x in (-hx, hx)]
    faces = [(0, 1, 3, 2), (4, 5, 7, 6), (0, 1, 5, 4), (2, 3, 7, 6), (0, 2, 6, 4), (1, 3, 7, 5)]
    verts, faces = solid(verts, faces)
    mesh = bpy.data.meshes.new("Col_Box_" + name)
    mesh.from_pydata(verts, [], faces)
    obj = bpy.data.objects.new("Col_Box_" + name, mesh)
    EXPORT.objects.link(obj)
    obj.parent = parent
    obj.matrix_basis = storey_matrix(parent).inverted() @ placement
    return obj


def collision_block(name, parent, lo, hi):
    low, high = Vector(lo), Vector(hi)
    collision_box(name, parent, Matrix.Translation((low + high) * 0.5), tuple((high - low) * 0.5))


def prop(name, parent, lo, hi, mat, collide=True):
    """A box that stands on a floor or hangs on a wall; one on a floor is in the way."""
    part = Part(name, parent).block(lo, hi, mat)
    if collide:
        collision_block(name, part.obj, lo, hi)
    return part


def light(name, parent, position, watts, reach):
    """A point light at a position in the storey's space. Unity gets its color, its power as
    intensity, and its reach as range. Below a wall's upper part it goes out with the wall;
    below a storey it shines while the storey shows."""
    data = bpy.data.lights.get("Light_" + name) or bpy.data.lights.new("Light_" + name, "POINT")
    data.type = "POINT"
    data.color = FLAME
    data.energy = watts
    data.use_custom_distance = True
    data.cutoff_distance = reach
    data.shadow_soft_size = 0.05
    obj = bpy.data.objects.new("Light_" + name, data)
    EXPORT.objects.link(obj)
    obj.parent = parent
    obj.matrix_basis = storey_matrix(parent).inverted() @ Matrix.Translation(position)
    return obj


def arc(radius, a0, a1, step=7.5):
    """Points on a circle around the tower center from angle a0 to a1, in degrees."""
    steps = max(1, round(abs(a1 - a0) / step))
    return [(TC.x + radius * math.cos(math.radians(a0 + (a1 - a0) * i / steps)),
             TC.y + radius * math.sin(math.radians(a0 + (a1 - a0) * i / steps)))
            for i in range(steps + 1)]


def sector(r0, r1, a0, a1, step=7.5):
    return arc(r1, a0, a1, step) + arc(r0, a1, a0, step)


def line_hit(p, d, q, e):
    """Where the line through p along d meets the line through q along e."""
    t = ((q.x - p.x) * e.y - (q.y - p.y) * e.x) / (d.x * e.y - d.y * e.x)
    return p + d * t


def inset(outline, distance):
    """A counterclockwise outline moved inward, with mitred corners."""
    result = []
    count = len(outline)
    for i in range(count):
        before, here, after = Vector(outline[i - 1]), Vector(outline[i]), Vector(outline[(i + 1) % count])
        d0, d1 = (here - before).normalized(), (after - here).normalized()
        n0, n1 = Vector((-d0.y, d0.x)), Vector((-d1.y, d1.x))
        if abs(d0.x * d1.y - d0.y * d1.x) < 1e-6:
            result.append(tuple(here + n0 * distance))
        else:
            result.append(tuple(line_hit(before + n0 * distance, d0, here + n1 * distance, d1)))
    return result


def storey_index(storey):
    return storey.name.split("_")[1]


def straight(storey, name, face_a, face_b, back_a, back_b, openings=(), kind="Wall", height=H):
    """A straight wall between its two faces, each given by its end points.

    For an outer wall the first face is the outer one. The ends may be mitred, so
    the two faces can differ in length. openings: (from, to, bottom, top) along
    the first face from face_a, heights above the floor. A window is closed for
    collision; a door, an opening from the floor, is open. Returns the upper part."""
    fa, fb, ba, bb = (Vector(p) for p in (face_a, face_b, back_a, back_b))
    length = (fb - fa).length
    d = (fb - fa) / length
    left = Vector((-d.y, d.x))
    if left.dot(ba - fa) > 0.0:
        # Turn the wall so its local +Y points from the back to the first face.
        fa, fb, ba, bb, d, left = fb, fa, bb, ba, -d, -left
        openings = [(length - t, length - f, lo, hi) for f, t, lo, hi in openings]
    middle = (fa + fb) * 0.5
    turn = Matrix.Rotation(math.atan2(d.y, d.x), 4, "Z")
    full = "%s_%s_%s" % (kind, storey_index(storey), name)
    half = length * 0.5
    depth = -left.dot(ba - fa)
    frame = (fa.copy(), left.copy(), depth)
    base = Part(full, storey, Matrix.Translation((middle.x, middle.y, 0.0)) @ turn, "wall", frame)
    upper = Part(full + "_Upper", base.obj, layout="wall", frame=frame)
    back0, back1 = d.dot(ba - fa) - half, d.dot(bb - fa) - half

    def at(x, y):
        return tuple(middle + d * x + left * y)

    def quad(x0, x1, b0=None, b1=None):
        return [at(x0, 0.0), at(x1, 0.0), at(x1 if b1 is None else b1, -depth), at(x0 if b0 is None else b0, -depth)]

    cuts = sorted(openings)
    starts = [(-half, back0)] + [(t - half, t - half) for f, t, lo, hi in cuts]
    ends = [(f - half, f - half) for f, t, lo, hi in cuts] + [(half, back1)]
    for (x0, b0), (x1, b1) in zip(starts, ends):
        if x1 - x0 > 0.001:
            base.prism(quad(x0, x1, b0, b1), 0.0, BASE, STONE_DARK)
            upper.prism(quad(x0, x1, b0, b1), BASE, height, STONE)
    for f, t, lo, hi in cuts:
        if lo > 0.001:
            base.prism(quad(f - half, t - half), 0.0, min(lo, BASE), STONE_DARK)
            if lo > BASE:
                upper.prism(quad(f - half, t - half), BASE, lo, STONE)
        if hi < height - 0.001:
            upper.prism(quad(f - half, t - half), hi, height, STONE)

    def box(number, x0, x1, z0, z1):
        center = middle + d * ((x0 + x1) * 0.5) - left * (depth * 0.5)
        collision_box("%s_%02d" % (full, number), upper.obj,
                      Matrix.Translation((center.x, center.y, (z0 + z1) * 0.5)) @ turn,
                      ((x1 - x0) * 0.5, depth * 0.5, (z1 - z0) * 0.5))

    doors = [(f - half, t - half, hi) for f, t, lo, hi in cuts if lo <= 0.001]
    edges = [min(-half, back0)] + [x for f, t, hi in doors for x in (f, t)] + [max(half, back1)]
    number = 0
    for x0, x1 in zip(edges[0::2], edges[1::2]):
        number += 1
        box(number, x0, x1, 0.0, height)
    for f, t, hi in doors:
        if hi < height - 0.001:
            number += 1
            box(number, f, t, hi, height)
    return upper


def curved(storey, name, a0, a1, exterior, door=None, slit=False, height=H):
    """A piece of the tower wall between two angles.

    Its origin is the middle of its outer face and its local +Y points radially
    out, so the plane it faces the outside with is the tangent at its middle. Its
    colliders are boxes of at most ARC_BOX degrees; a slit is closed for collision."""
    center = (a0 + a1) * 0.5
    mid = math.radians(center)
    full = "%s_%s_%s" % ("Wall" if exterior else "Partition", storey_index(storey), name)
    base = Part(full, storey, Matrix.Translation((TC.x + TR_OUT * math.cos(mid), TC.y + TR_OUT * math.sin(mid), 0.0))
                @ Matrix.Rotation(mid - math.pi * 0.5, 4, "Z"), "tower")
    upper = Part(full + "_Upper", base.obj, layout="tower")
    solids = [(a0, a1, 0.0)]
    if door is not None:
        d0, d1 = center - 18.0, center + 18.0
        base.prism(sector(TR_IN, TR_OUT, a0, d0), 0.0, BASE, STONE_DARK)
        base.prism(sector(TR_IN, TR_OUT, d1, a1), 0.0, BASE, STONE_DARK)
        upper.prism(sector(TR_IN, TR_OUT, a0, d0), BASE, height, STONE)
        upper.prism(sector(TR_IN, TR_OUT, d1, a1), BASE, height, STONE)
        upper.prism(sector(TR_IN, TR_OUT, d0, d1), door, height, STONE)
        solids = [(a0, d0, 0.0), (d1, a1, 0.0), (d0, d1, door)]
    elif slit:
        s0, s1 = center - 3.0, center + 3.0
        base.prism(sector(TR_IN, TR_OUT, a0, a1), 0.0, BASE, STONE_DARK)
        upper.prism(sector(TR_IN, TR_OUT, a0, s0), BASE, height, STONE)
        upper.prism(sector(TR_IN, TR_OUT, s1, a1), BASE, height, STONE)
        upper.prism(sector(TR_IN, TR_OUT, s0, s1), BASE, 1.2, STONE)
        upper.prism(sector(TR_IN, TR_OUT, s0, s1), 2.6, height, STONE)
    else:
        base.prism(sector(TR_IN, TR_OUT, a0, a1), 0.0, BASE, STONE_DARK)
        upper.prism(sector(TR_IN, TR_OUT, a0, a1), BASE, height, STONE)
    number = 0
    for b0, b1, bottom in solids:
        pieces = max(1, math.ceil((b1 - b0) / ARC_BOX - 0.001))
        for piece in range(pieces):
            c0, c1 = b0 + (b1 - b0) * piece / pieces, b0 + (b1 - b0) * (piece + 1) / pieces
            angle, spread = math.radians((c0 + c1) * 0.5), math.radians(c1 - c0) * 0.5
            inner = TR_IN * math.cos(spread)
            radius = (inner + TR_OUT) * 0.5
            number += 1
            collision_box("%s_%02d" % (full, number), upper.obj,
                          Matrix.Translation((TC.x + radius * math.cos(angle), TC.y + radius * math.sin(angle),
                                              (bottom + height) * 0.5))
                          @ Matrix.Rotation(angle - math.pi * 0.5, 4, "Z"),
                          (TR_OUT * math.tan(spread), (TR_OUT - inner) * 0.5, (height - bottom) * 0.5))
    return upper


def footprint(storey, outline):
    Part("Footprint_" + storey_index(storey), storey).add(
        [(x, y, 0.0) for x, y in outline], [tuple(range(len(outline)))])


# ---- The plan -------------------------------------------------------------------
# Keep corners, counterclockwise: north-west, the two ends of the angled
# south-west wall, south-east, and where the east and north walls meet the tower.
A, B, C, D = (-7.0, 5.0), (-7.0, -2.0), (-4.0, -5.0), (7.0, -5.0)
E, F = (7.0, TC.y - TR_OUT), (TC.x - TR_OUT, 5.0)
AI, BI, CI, DI = inset([A, B, C, D, E, F], T)[:4]
REACH = math.sqrt(TR_OUT ** 2 - T ** 2)            # where an inner face meets the tower
EI, FI = (7.0 - T, TC.y - REACH), (TC.x - REACH, 5.0 - T)

tower_outside = arc(TR_OUT, -90.0, 180.0)           # the three quarters outside the keep
keep_outline = [A, B, C, D] + tower_outside
tower_outline = arc(TR_OUT, 0.0, 352.5)

# The tower wall: three pieces inside the keep, the middle one with the door on
# the diagonal, and six outer pieces of 45 degrees.
INNER = [("TowerSouth", 247.5, 270.0, None), ("TowerDoor", 202.5, 247.5, 2.6), ("TowerWest", 180.0, 202.5, None)]
OUTER = [("Tower%03d" % a, float(a), a + 45.0) for a in (270, 315, 0, 45, 90, 135)]


def keep_walls(storey, ground):
    walls = {}
    north = [(1.15, 3.65, 0.0, 3.0)] if ground else [(1.4, 3.4, 1.0, 2.6)]     # the gate, x -0.25..2.25
    walls["North"] = straight(storey, "North", F, A, FI, AI, north + [(7.4, 8.4, 1.0, 2.6)])
    walls["West"] = straight(storey, "West", A, B, AI, BI, [(3.0, 4.0, 1.0, 2.6)])
    postern = [(1.12, 3.12, 0.0, 2.6)] if ground else [(1.62, 2.62, 1.0, 2.6)]  # a door of 2 m in the angled wall
    walls["SouthWest"] = straight(storey, "SouthWest", B, C, BI, CI, postern)
    south = [(0.5, 1.5, 1.0, 2.6)] + ([] if ground else [(6.0, 7.0, 1.0, 2.6)])
    walls["South"] = straight(storey, "South", C, D, CI, DI, south)
    walls["East"] = straight(storey, "East", D, E, DI, EI, [(3.5, 4.5, 1.0, 2.6)])
    return walls


def tower_walls(storey, with_keep, inner_height=H):
    if with_keep:
        for name, a0, a1, door in INNER:
            curved(storey, name, a0, a1, False, door=door, height=inner_height)
        pieces = OUTER
    else:
        pieces = OUTER + [("Tower180", 180.0, 225.0), ("Tower225", 225.0, 270.0)]
    for index, (name, a0, a1) in enumerate(pieces):
        curved(storey, name, a0, a1, True, slit=index % 2 == 0)


root = empty("PilotKeep")

# ---- Storey 0: the ground floor -------------------------------------------------
# The World's ground carries the characters here; the floor only covers it.
ground = empty("Storey_0_Ground", root, (0.0, 0.0, 0.0))
footprint(ground, keep_outline)
# The floor is open over the cellar stair's well and its lining, from the west edge.
ground_slab = inset(keep_outline, 0.05)
cellar_well = [(ground_slab[0][0], CELLAR_HEAD), (CELLAR_X1 + CURB, CELLAR_HEAD),
               (CELLAR_X1 + CURB, CELLAR_FOOT - CURB), (ground_slab[0][0], CELLAR_FOOT - CURB)]
Part("Ground_Floor", ground).prism(ground_slab[:1] + cellar_well + ground_slab[1:], -0.05, 0.02, FLOOR)
ground_walls = keep_walls(ground, True)
# A wall that stands below the floor of the storey above ends under that floor.
tower_walls(ground, True, H - SLAB)
hall = straight(ground, "Hall", (-1.3, -4.4), (-1.3, 4.4), (-1.7, -4.4), (-1.7, 4.4),
                [(3.4, 5.4, 0.0, 2.6)], "Partition", H - SLAB)
# Straight stairs along the south wall of the hall, from the foot in the west,
# with a rail on the open side.
stairs = Part("Ground_Stairs", ground)
stairs_rail = Part("Col_Mesh_Ground_StairsRail", stairs.obj)
for step in range(11):
    x0, height = -0.1 + step * TREAD, (step + 1) * RISE
    stairs.block((x0, -4.4, 0.0), (x0 + TREAD, -3.1, height), WOOD)
    collision_block("Ground_Stairs_Step%02d" % (step + 1), stairs.obj, (x0, -4.4, 0.0), (x0 + TREAD, -3.1, height))
    rail = ((x0, -3.1, 0.0), (x0 + TREAD, -3.0, min(height + 1.0, H)))
    stairs.block(*rail, WOOD)
    stairs_rail.block(*rail)
# The stair down to the cellar. The World's ground leaves a hole here, which these pieces
# fill: the steps, solid down to the well's bottom, a sill before the first step, and the
# well's lining, which stands above the floor as a curb higher than a step on the open side
# and at the far end. Below the far end's curb the World closes the well with the dark that
# the stair ends in.
cellar_stairs = Part("Ground_CellarStairs", ground)
for step in range(CELLAR_STEPS):
    y1, top = CELLAR_HEAD - step * TREAD, -(step + 1) * CELLAR_RISE
    lo, hi = (CELLAR_X0, y1 - TREAD, CELLAR_BOTTOM), (CELLAR_X1, y1, top)
    cellar_stairs.block(lo, hi, STONE_DARK)
    collision_block("Ground_CellarStairs_Step%02d" % (step + 1), cellar_stairs.obj, lo, hi)
# The sill's top is the ground's height; it is drawn up to the floor that covers it.
cellar_stairs.block((CELLAR_X0, CELLAR_HEAD, CELLAR_BOTTOM), (CELLAR_X1, CELLAR_HEAD + SILL, -0.05), STONE_DARK)
collision_block("Ground_CellarStairs_Sill", cellar_stairs.obj,
                (CELLAR_X0, CELLAR_HEAD, CELLAR_BOTTOM), (CELLAR_X1, CELLAR_HEAD + SILL, 0.0))
prop("Ground_CellarStairs_CurbEast", ground, (CELLAR_X1, CELLAR_FOOT - CURB, CELLAR_BOTTOM),
     (CELLAR_X1 + CURB, CELLAR_HEAD + SILL, CURB_HEIGHT), STONE_DARK)
prop("Ground_CellarStairs_CurbSouth", ground, (CELLAR_X0, CELLAR_FOOT - CURB, 0.0),
     (CELLAR_X1, CELLAR_FOOT, CURB_HEIGHT), STONE_DARK)
# The lining below the west wall, whose inner face it continues downward.
prop("Ground_CellarStairs_LiningWest", ground, (CELLAR_X0 - CURB, CELLAR_FOOT - CURB, CELLAR_BOTTOM),
     (CELLAR_X0, CELLAR_HEAD + SILL, 0.0), STONE_DARK)
# What stands on the floor stays when a wall is cut; what hangs on a wall goes with its upper part.
prop("Ground_Table", ground, (2.6, -0.4, 0.0), (5.0, 0.8, 0.9), WOOD)
prop("Ground_BenchNorth", ground, (2.8, 1.1, 0.0), (4.8, 1.5, 0.5), WOOD)
prop("Ground_BenchSouth", ground, (2.8, -1.1, 0.0), (4.8, -0.7, 0.5), WOOD)
prop("Ground_Chest", ground, (-2.7, -4.3, 0.0), (-1.7, -2.9, 0.8), WOOD)
prop("Ground_CrateLarge", ground, (7.6, 6.0, 0.0), (8.6, 7.0, 1.0), WOOD)
prop("Ground_CrateSmall", ground, (8.3, 4.6, 0.0), (9.0, 5.3, 0.7), WOOD)
prop("Ground_Banner", ground_walls["North"].obj, (-3.2, 4.35, 1.2), (-2.2, 4.4, 3.0), CLOTH, False)
prop("Ground_Lantern", ground_walls["North"].obj, (2.65, 4.15, 2.0), (2.95, 4.4, 2.4), GLOW, False)
prop("Ground_Torch", ground_walls["North"].obj, (-0.75, 5.0, 1.8), (-0.55, 5.2, 2.3), GLOW, False)
prop("Ground_Shelf", hall.obj, (-1.3, 2.0, 1.5), (-0.95, 4.0, 1.6), WOOD, False)
# The lantern's and the torch's lights hang on the gate wall and go out when it is cut; the
# candle on the table stands on the floor, so the hall keeps a light.
light("HallLantern", ground_walls["North"].obj, (2.8, 3.6, 2.2), 150.0, 6.0)
light("GateTorch", ground_walls["North"].obj, (-0.65, 5.8, 2.1), 100.0, 5.0)
prop("Ground_TableCandle", ground, (3.7, 0.1, 0.9), (3.9, 0.3, 1.2), GLOW, False)
light("HallTable", ground, (3.8, 0.2, 1.5), 200.0, 5.0)

# ---- Storey 1: the upper floor --------------------------------------------------
upper = empty("Storey_1_Upper", root, (0.0, 0.0, H))
footprint(upper, keep_outline)
slab = inset(keep_outline, 0.05)
well = [(-0.1, -4.95), (-0.1, -3.0), (5.4, -3.0), (5.4, -4.95)]      # open over the stairs
for floor in (Part("Upper_Floor", upper), Part("Col_Mesh_Upper_Floor", upper)):
    floor.prism(slab[:3] + well + slab[3:], -SLAB, 0.0, FLOOR if floor.obj.name == "Upper_Floor" else None)
# The top tread is level with this floor, so the railing ends before it and
# leaves 1.5 m to the east wall: a route needs 1.3 m to pass a gap.
prop("Upper_RailingNorth", upper, (-0.2, -3.0, 0.0), (4.9, -2.9, 1.0), WOOD)
prop("Upper_RailingWest", upper, (-0.2, -4.4, 0.0), (-0.1, -3.0, 1.0), WOOD)
keep_walls(upper, False)
tower_walls(upper, True)
# A partition at 45 degrees closes a chamber in the north-west corner.
along, across = Vector((-1.0, -1.0)).normalized(), Vector((1.0, -1.0)).normalized()
front, back = Vector((-1.5, 4.4)) + across * PT / 2, Vector((-1.5, 4.4)) - across * PT / 2
north_face, west_face = (Vector((0.0, 4.4)), Vector((1.0, 0.0))), (Vector((-6.4, 0.0)), Vector((0.0, 1.0)))
straight(upper, "Chamber", line_hit(front, along, *north_face), line_hit(front, along, *west_face),
         line_hit(back, along, *north_face), line_hit(back, along, *west_face), [(2.65, 4.65, 0.0, 2.6)], "Partition")
prop("Upper_Bed", upper, (-6.2, 3.1, 0.0), (-4.2, 4.2, 0.6), CLOTH)
prop("Upper_Stand", upper, (2.2, 3.9, 0.0), (2.6, 4.3, 0.9), WOOD)
prop("Upper_StandCandle", upper, (2.3, 4.0, 0.9), (2.5, 4.2, 1.2), GLOW, False)
light("UpperStand", upper, (2.4, 4.1, 1.5), 200.0, 6.0)
# A curved stair along the tower wall to the tower's top room: 11 risers of 13
# degrees, counterclockwise from 300 degrees, with a rail on the inner side.
for tower_stairs in (Part("Upper_TowerStairs", upper, layout="round"), Part("Col_Mesh_Upper_TowerStairs", upper)):
    wood = WOOD if tower_stairs.obj.name == "Upper_TowerStairs" else None
    for step in range(11):
        b0, height = 300.0 + step * 13.0, (step + 1) * RISE
        tower_stairs.prism(sector(TR_CORE, TR_IN, b0, b0 + 13.0, 6.5), 0.0, height, wood)
        tower_stairs.prism(sector(TR_CORE - 0.1, TR_CORE, b0, b0 + 13.0, 6.5), 0.0, min(height + 1.0, H - SLAB), wood)

# ---- Storey 2: the keep's roof and the tower's top room -------------------------
top = empty("Storey_2_Top", root, (0.0, 0.0, 2 * H))
footprint(top, keep_outline)


def slope(x, y):
    return RIDGE * (1.0 - abs(y) / 5.0)


def roof_low(x, y):
    return slope(x, y) - 0.05


def roof_high(x, y):
    return slope(x, y) + 0.25


notch = arc(TR_OUT, 270.0, 180.0)                   # around the tower, from the east wall to the north wall
north_roof = [(-7.0 - EAVE, 0.0), (7.0 + EAVE, 0.0), (7.0 + EAVE, E[1] - 0.02)] + notch + \
    [(F[0], 5.0 + EAVE), (-7.0 - EAVE, 5.0 + EAVE)]
south_roof = [(-7.0 - EAVE, 0.0), (-7.0 - EAVE, -2.0 - EAVE), (-4.0 - EAVE, -5.0 - EAVE),
              (7.0 + EAVE, -5.0 - EAVE), (7.0 + EAVE, 0.0)]
roof = Part("Top_Roof", top)
roof.prism(north_roof, roof_low, roof_high, ROOF)
roof.prism(south_roof, roof_low, roof_high, ROOF)
# Each slope collides as a tilted box where its outline is a rectangle, and as a
# mesh where the tower or the angled wall cuts it, so nothing collides where no
# roof is drawn: a box over the whole north slope would cross the tower's top room.
pitch = math.atan2(RIDGE, 5.0)
run = (5.0 + EAVE) * 0.5
for side, sign, west, east in (("North", 1.0, -7.0 - EAVE, F[0]), ("South", -1.0, C[0] - EAVE, 7.0 + EAVE)):
    collision_box("Top_Roof" + side, roof.obj,
                  Matrix.Translation(((west + east) * 0.5, sign * run, slope(0.0, run) + 0.1))
                  @ Matrix.Rotation(-sign * pitch, 4, "X"),
                  ((east - west) * 0.5, run / math.cos(pitch), 0.15 * math.cos(pitch)))
Part("Col_Mesh_Top_RoofNorthEast", roof.obj).prism(
    [(F[0], 0.0), (7.0 + EAVE, 0.0), (7.0 + EAVE, E[1] - 0.02)] + notch, roof_low, roof_high)
Part("Col_Mesh_Top_RoofSouthWest", roof.obj).prism(
    [(-7.0 - EAVE, 0.0), (-7.0 - EAVE, -2.0 - EAVE), (C[0] - EAVE, -5.0 - EAVE), (C[0] - EAVE, 0.0)], roof_low, roof_high)
# The gables and the wedge over the angled wall close the roof space.
GABLES = [("WestNorth", [(-7.0, 0.0), A, AI, (-7.0 + T, 0.0)]), ("WestSouth", [(-7.0, 0.0), (-7.0 + T, 0.0), BI, B]),
          ("SouthWest", [B, BI, CI, C]), ("EastSouth", [D, (7.0, 0.0), (7.0 - T, 0.0), DI]),
          ("EastNorth", [(7.0, 0.0), E, EI, (7.0 - T, 0.0)])]
gables = Part("Top_Gables", top)
for name, outline in GABLES:
    gables.prism(outline, 0.0, slope, STONE, True)
    Part("Col_Mesh_Top_Gable" + name, gables.obj).prism(outline, 0.0, slope, None, True)
# The tower's floor, open over the whole stairs from 300 to 83 degrees, with
# railings: a character needs headroom from the first step it climbs under it.
for tower_floor in (Part("Top_TowerFloor", top, layout="round"), Part("Col_Mesh_Top_TowerFloor", top)):
    visible = tower_floor.obj.name == "Top_TowerFloor"
    tower_floor.prism(sector(TR_CORE, TR_OUT - 0.05, 83.0, 300.0), -SLAB, 0.0, FLOOR if visible else None)
    tower_floor.prism(arc(TR_CORE, 0.0, 352.5), -SLAB, 0.0, FLOOR if visible else None)
    tower_floor.prism(sector(TR_CORE - 0.1, TR_CORE, 300.0, 443.0), 0.0, 1.0, WOOD if visible else None)
    tower_floor.prism(sector(TR_CORE, TR_IN, 298.0, 300.0), 0.0, 1.0, WOOD if visible else None)
prop("Top_TowerTable", top, (5.2, 4.4, 0.0), (6.2, 5.6, 0.9), WOOD)
prop("Top_TowerCandle", top, (5.6, 4.9, 0.9), (5.8, 5.1, 1.2), GLOW, False)
light("TowerTable", top, (5.7, 5.0, 1.5), 200.0, 5.0)
tower_walls(top, False)

# ---- Storey 3: the tower's roof ---------------------------------------------------
cap = empty("Storey_3_TowerRoof", root, (0.0, 0.0, 3 * H))
footprint(cap, tower_outline)
rim = arc(TR_OUT + EAVE, 0.0, 337.5, 22.5)
cone = ([(x, y, 0.0) for x, y in rim] + [(TC.x, TC.y, 4.2)],
        [tuple(range(len(rim)))] + [(i, (i + 1) % len(rim), len(rim)) for i in range(len(rim))])
Part("TowerRoof_Cone", cap, layout="cone").add(*cone, ROOF)
Part("Col_Mesh_TowerRoof_Cone", cap).add(*cone)

for part in PARTS:
    part.finish()

names = [obj.name for obj in EXPORT.all_objects]
bad = [name for name in names if not name.replace("_", "").isalnum()]
drawn = [obj for obj in EXPORT.all_objects
         if obj.type == "MESH" and not obj.name.startswith(("Col_", "Footprint_"))]
triangles = 0
for obj in drawn:
    obj.data.calc_loop_triangles()
    triangles += len(obj.data.loop_triangles)
images = {node.image.name for obj in drawn for slot in obj.material_slots
          for node in slot.material.node_tree.nodes if node.type == "TEX_IMAGE"}
print("PILOT_KEEP objects %d, drawn meshes %d, triangles %d, box colliders %d, mesh colliders %d, lights %d, "
      "painted images %d, bad names %s" % (
          len(names), len(drawn), triangles, sum(name.startswith("Col_Box_") for name in names),
          sum(name.startswith("Col_Mesh_") for name in names), sum(name.startswith("Light_") for name in names),
          len(images), bad))

if bpy.data.filepath:
    bpy.ops.wm.save_mainfile()
else:
    bpy.ops.wm.save_as_mainfile(filepath=sys.argv[sys.argv.index("--") + 1])
