"""The generic pieces that the generators of static models build with, in Blender: the Export
collection, a painted tile packed into the file, a material of one color or with a tile, an empty, a
closed shape with its faces turned outward, and the mesh of a box collider proxy.

A generator, such as building_build/pilot_keep.py or underground_build/room.py, keeps its own space,
parts, UV layouts, walls, lights, and plan, and imports this module by its folder:
  sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), os.pardir, "model_build"))
Importing it empties the Export collection of the open file, as a generator starts from an empty
model, and removes the meshes that nothing uses. The tile painters stay free of Blender; a painted
image takes their 8-bit encoding, srgb8, as an argument. See docs/ART_PIPELINE.md.
"""
import os
import tempfile

import bmesh
import bpy
import numpy as np


def _export_collection():
    """The open file's Export collection, linked to its scene and emptied."""
    collection = bpy.data.collections.get("Export")
    if collection is None:
        collection = bpy.data.collections.new("Export")
        bpy.context.scene.collection.children.link(collection)
    for old in list(collection.all_objects):
        bpy.data.objects.remove(old, do_unlink=True)
    for old in list(bpy.data.meshes):
        if old.users == 0:
            bpy.data.meshes.remove(old)
    return collection


EXPORT = _export_collection()


def painted_image(name, pixels, srgb8):
    """The image of a painted tile, packed into the file as a PNG the way paint.py stores one: from
    memory, with a path relative to the file. A second run paints the same image again. srgb8 turns
    the tile's linear pixels into the 8-bit values the image stores."""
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


def material(name, color=(1.0, 1.0, 1.0), glow=0.0, image=None):
    """A material of one color, or with a painted image that repeats over the Base Color. One that
    glows shines in its own color, which Unity makes its emission."""
    mat = bpy.data.materials.get(name) or bpy.data.materials.new(name)
    nodes = mat.node_tree.nodes
    bsdf = nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = 0.0
    bsdf.inputs["Roughness"].default_value = 0.85
    bsdf.inputs["Emission Color"].default_value = (*color, 1.0) if glow > 0.0 else (1.0, 1.0, 1.0, 1.0)
    bsdf.inputs["Emission Strength"].default_value = glow
    if image is not None:
        node = next((n for n in nodes if n.type == "TEX_IMAGE"), None) or nodes.new("ShaderNodeTexImage")
        node.image = image
        node.extension = "REPEAT"
        node.interpolation = "Linear"
        node.location = (bsdf.location.x - 320.0, bsdf.location.y)
        mat.node_tree.links.new(node.outputs["Color"], bsdf.inputs["Base Color"])
    return mat


def empty(name, parent=None, loc=(0.0, 0.0, 0.0)):
    """An empty in the Export collection, below its parent at a location in the parent's space."""
    obj = bpy.data.objects.new(name, None)
    obj.empty_display_size = 0.3
    EXPORT.objects.link(obj)
    obj.parent = parent
    obj.location = loc
    return obj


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


def box_mesh(name, half):
    """The mesh of a box collider proxy: a box around its own origin with half its size in each axis,
    its eight vertices on the corners of its bounds."""
    hx, hy, hz = half
    verts = [(x, y, z) for z in (-hz, hz) for y in (-hy, hy) for x in (-hx, hx)]
    faces = [(0, 1, 3, 2), (4, 5, 7, 6), (0, 1, 5, 4), (2, 3, 7, 6), (0, 2, 6, 4), (1, 3, 7, 5)]
    verts, faces = solid(verts, faces)
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(verts, [], faces)
    return mesh
