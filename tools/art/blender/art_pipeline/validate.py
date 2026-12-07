"""Checks the Export collection against the art pipeline rules before an approval or export."""

import re

import bpy

from . import bodies, building_core, skinned, underground_core, underground_kit_core
from . import skeleton as skeleton_definition
from .scene import EXPORT_COLLECTION, export_collection, export_objects, root_objects, triangle_count

NAME_PATTERN = re.compile(r"^[A-Za-z][A-Za-z0-9_]*$")
MATERIAL_PATTERN = re.compile(r"^M_[A-Za-z0-9_]+$")
# The review stages of each kind, in order. An animation library is an armature with handmade
# clips, without meshes, so its only stage is the animation.
STAGES = {"static": ("model",), "skinned": ("model", "rig", "animation"), "animations": ("animation",)}
# What each kind exports up to its rig stage, and from it on. The model stage of a skinned asset
# leaves an armature to the rig stage's rules.
OBJECT_TYPES = {"static": {"MESH", "EMPTY"}, "skinned": {"MESH", "EMPTY", "ARMATURE"}, "animations": {"ARMATURE"}}
# A building, an underground room, or an underground kit may also hold point lights, Light_<Name>, which
# building_core.py, underground_core.py, and underground_kit_core.py check.
BUILDING_OBJECT_TYPES = {"MESH", "EMPTY", "LIGHT"}
RIGGED_OBJECT_TYPES = {"MESH", "ARMATURE"}
# Kinds with an armature from their first stage on.
ARMATURE_KINDS = {"animations"}
# Kinds whose materials may take the Base Color from one packed image, such as a painted body or a
# hand-painted prop.
TEXTURED_KINDS = {"skinned", "static"}
TOLERANCE = 1e-4
# The one root object of an attachment, at the point of its socket where it is held.
GRIP_ROOT = "Grip"


# A material may glow with a flat emission, such as a magic crystal.
EMISSION_INPUTS = ("Emission Color", "Emission Strength")


def principled_inputs(material: bpy.types.Material) -> dict[str, bpy.types.NodeSocket] | None:
    """The flat Base Color, Metallic, Roughness, and emission of the material's only Principled BSDF."""
    if material.node_tree is None:
        return None
    nodes = [n for n in material.node_tree.nodes if n.type == "BSDF_PRINCIPLED"]
    if len(nodes) != 1:
        return None
    inputs = {name: nodes[0].inputs[name] for name in ("Base Color", "Metallic", "Roughness") + EMISSION_INPUTS}
    return None if any(socket.is_linked for socket in inputs.values()) else inputs


def surface_problem(material: bpy.types.Material) -> str | None:
    """None when the material's only Principled BSDF feeds the Surface of its only Material
    Output, so the approved look is what renders."""
    if material.node_tree is None:
        return "has no nodes"
    nodes = material.node_tree.nodes
    bsdfs = [n for n in nodes if n.type == "BSDF_PRINCIPLED"]
    outputs = [n for n in nodes if n.type == "OUTPUT_MATERIAL"]
    if len(bsdfs) != 1 or len(outputs) != 1:
        return "must hold one Principled BSDF and one Material Output"
    links = outputs[0].inputs["Surface"].links
    if len(links) != 1 or links[0].from_node != bsdfs[0] or links[0].from_socket.name != "BSDF":
        return "must connect its Principled BSDF straight to the Surface of the Material Output"
    return None


def textured_principled_problem(material: bpy.types.Material) -> str | None:
    """None when the material is one Principled BSDF with flat Metallic and Roughness and a
    Base Color that is flat or comes straight from one Image Texture packed into the file."""
    problem = surface_problem(material)
    if problem is not None:
        return problem
    nodes = material.node_tree.nodes
    bsdfs = [n for n in nodes if n.type == "BSDF_PRINCIPLED"]
    images = [n for n in nodes if n.type == "TEX_IMAGE"]
    others = [n for n in nodes if n.type not in ("BSDF_PRINCIPLED", "TEX_IMAGE", "OUTPUT_MATERIAL")]
    if len(images) > 1 or others:
        return "must hold one Principled BSDF, at most one Image Texture, and the output, nothing else"
    bsdf = bsdfs[0]
    if bsdf.inputs["Metallic"].is_linked or bsdf.inputs["Roughness"].is_linked:
        return "must have a flat Metallic and Roughness"
    if any(bsdf.inputs[name].is_linked for name in EMISSION_INPUTS):
        return "must have a flat emission"
    base = bsdf.inputs["Base Color"]
    if images:
        image_node = images[0]
        links = base.links
        if len(links) != 1 or links[0].from_node != image_node or links[0].from_socket.name != "Color":
            return "must feed its Image Texture's Color straight into the Base Color"
        if any(socket.is_linked for socket in image_node.inputs):
            return "must read its Image Texture with the default UV map"
        image = image_node.image
        if image is None or image.packed_file is None:
            return "must use an image that is packed into the .blend file (File > External Data > Pack Resources)"
    elif base.is_linked:
        return "must have a flat Base Color or one Image Texture feeding it"
    return None


def _is_identity_scale(obj: bpy.types.Object) -> bool:
    return all(abs(s - 1.0) <= TOLERANCE for s in obj.scale)


def _is_at_origin(obj: bpy.types.Object) -> bool:
    return (all(abs(v) <= TOLERANCE for v in obj.location)
            and all(abs(v) <= TOLERANCE for v in obj.rotation_euler)
            and obj.rotation_mode == "XYZ")


def _layer_collection(layer: bpy.types.LayerCollection, name: str) -> bpy.types.LayerCollection | None:
    if layer.collection.name == name:
        return layer
    for child in layer.children:
        found = _layer_collection(child, name)
        if found is not None:
            return found
    return None


def validate(kind: str, roots: list[str], triangle_budget: int | None, stage: str = "model",
             skeleton_path: str | None = None, clips: list[str] | None = None, rig_source: str | None = None,
             rig_root: str | None = None, building: bool = False,
             underground_room: bool = False, underground_kit: bool = False) -> tuple[list[str], int]:
    """Return the problems found and the total exported triangle count. The rules of every review
    stage up to the given one apply. An animation library has no triangle budget, and its armature
    must be the rig_root armature of the rig_source file. A building also follows the building
    rules of building_core.py, and its footprints and collider proxies count no triangles. An
    underground room follows the rules of underground_core.py and an underground kit those of
    underground_kit_core.py, and their collider proxies count no triangles."""
    errors: list[str] = []
    export_collection()
    layer = _layer_collection(bpy.context.view_layer.layer_collection, EXPORT_COLLECTION)
    if layer is None or layer.exclude:
        errors.append(f'The "{EXPORT_COLLECTION}" collection must be included in the view layer.')

    allowed_types = OBJECT_TYPES.get(kind)
    if allowed_types is None:
        return [f'Asset kind "{kind}" is not supported yet.'], 0
    if stage not in STAGES[kind]:
        return [f'A {kind} asset has no review stage "{stage}".'], 0
    reached = STAGES[kind][:STAGES[kind].index(stage) + 1]
    rigged = "rig" in reached or kind in ARMATURE_KINDS
    if "rig" in reached:
        allowed_types = RIGGED_OBJECT_TYPES
    elif building or underground_room or underground_kit:
        allowed_types = BUILDING_OBJECT_TYPES

    def proxy(obj: bpy.types.Object) -> bool:
        return ((building and building_core.is_proxy(obj.name))
                or (underground_room and underground_core.is_proxy(obj.name))
                or (underground_kit and underground_kit_core.is_proxy(obj.name)))

    objects = export_objects()
    for obj in objects:
        if not NAME_PATTERN.match(obj.name):
            errors.append(f'Object "{obj.name}" must use only letters, digits, and underscores.')
        if obj.type not in allowed_types:
            errors.append(f'Object "{obj.name}" is a {obj.type}; a {kind} asset exports only '
                          f'{", ".join(sorted(allowed_types))}.')
        if not _is_identity_scale(obj):
            errors.append(f'Object "{obj.name}" has scale {tuple(round(s, 4) for s in obj.scale)}; '
                          "apply the scale (Ctrl+A > Scale).")
        if obj.type == "MESH":
            errors.extend(_mesh_errors(obj, kind, proxy(obj)))

    actual_roots = [o.name for o in root_objects()]
    if sorted(actual_roots) != sorted(roots):
        errors.append(f"The root objects are {sorted(actual_roots)}; the manifest expects {sorted(roots)}.")
    for root in root_objects():
        if not _is_at_origin(root):
            errors.append(f'Root object "{root.name}" must sit at the origin without rotation, '
                          "because its origin is the actor position in the game.")
        if kind == "skinned":
            errors += bodies.part_errors(root.name)
        # An attachment's root Grip only marks where it is held; its meshes hang below it. From the
        # rig stage of a skinned attachment on, Grip is the armature that moves its parts.
        if roots == [GRIP_ROOT]:
            if rigged:
                if root.type != "ARMATURE":
                    errors.append(f'The root object "{GRIP_ROOT}" of a rigged attachment must be its armature.')
            elif root.type != "EMPTY" or not root.children:
                errors.append(f'The root object "{GRIP_ROOT}" of an attachment must be an empty with the meshes as its children.')

    if rigged:
        skeleton = skeleton_definition.load(skeleton_path)
        errors += skinned.rig_errors(objects, root_objects(), skeleton, meshes_allowed=kind not in ARMATURE_KINDS)
        arm = skinned.armature_of(objects)
        if "animation" in reached and arm is not None:
            errors += skinned.animation_errors(arm, clips or [], skeleton)
        if kind in ARMATURE_KINDS and arm is not None:
            if not rig_source or not rig_root:
                errors.append("An animation library needs the rig source file and its armature to compare with.")
            else:
                errors += skinned.rig_source_errors(arm, rig_source, rig_root)

    if building:
        errors += building_core.building_errors(_building_nodes(objects))
    if underground_room:
        errors += underground_core.room_errors(_building_nodes(objects, room=True))
    if underground_kit:
        # The proxies' vertices, as for a building, and each mesh's triangles for the budget of its piece.
        errors += underground_kit_core.kit_errors(_building_nodes(objects),
                                                  {o.name: triangle_count(o) for o in objects if o.type == "MESH"})
    triangles = sum(triangle_count(o) for o in objects if not proxy(o))
    if triangle_budget is not None and triangles > triangle_budget:
        errors.append(f"The asset has {triangles} triangles; the budget is {triangle_budget}.")
    return errors, triangles


def _building_nodes(objects: list[bpy.types.Object], room: bool = False) -> list[building_core.Node]:
    """The Export collection as the building rules read it: every object's matrix in its parent's
    space, the vertices of the footprints and collider proxies, and what a light is and how far it
    reaches. For the rules of an underground room also the vertices and face normals of every wall as
    the export writes it, with its modifiers applied, and the bounds of every mesh."""
    exported = set(objects)
    depsgraph = bpy.context.evaluated_depsgraph_get() if room else None
    nodes = []
    for obj in objects:
        parent = obj.parent if obj.parent in exported else None
        matrix = parent.matrix_world.inverted() @ obj.matrix_world if parent is not None else obj.matrix_world
        mesh = obj.data if obj.type == "MESH" else None
        light = obj.data if obj.type == "LIGHT" else None
        if room:
            read = mesh is not None and underground_core.is_proxy(obj.name)
        else:
            read = mesh is not None and building_core.is_proxy(obj.name)
        vertices = tuple(tuple(v.co) for v in mesh.vertices) if read else ()
        normals = ()
        bounds = ()
        if room and mesh is not None:
            corners = [tuple(corner) for corner in obj.bound_box]
            bounds = (tuple(min(c[axis] for c in corners) for axis in range(3)),
                      tuple(max(c[axis] for c in corners) for axis in range(3)))
            if obj.name.startswith(underground_core.WALL_PREFIX):
                evaluated = obj.evaluated_get(depsgraph)
                drawn = evaluated.to_mesh()
                try:
                    vertices = tuple(tuple(v.co) for v in drawn.vertices)
                    normals = tuple(tuple(p.normal) for p in drawn.polygons)
                finally:
                    evaluated.to_mesh_clear()
        nodes.append(building_core.Node(
            name=obj.name, type=obj.type, parent=parent.name if parent is not None else None,
            matrix=tuple(tuple(row) for row in matrix),
            faces=len(mesh.polygons) if mesh is not None else 0,
            materials=len(obj.material_slots), modifiers=len(obj.modifiers),
            vertices=vertices,
            light_type=light.type if light is not None else "",
            power=float(light.energy) if light is not None else 0.0,
            reach=float(light.cutoff_distance) if light is not None and light.use_custom_distance else 0.0,
            normals=normals, bounds=bounds))
    return nodes


def _mesh_errors(obj: bpy.types.Object, kind: str, proxy: bool = False) -> list[str]:
    """A building's footprints and collider proxies, and an underground room's or kit's collider
    proxies, are never drawn, so only the building, room, and kit rules check them beyond their faces."""
    errors: list[str] = []
    mesh = obj.data
    if not mesh.polygons:
        return [f'Mesh "{obj.name}" has no faces.']
    if proxy:
        return errors
    if not obj.material_slots:
        errors.append(f'Mesh "{obj.name}" has no material.')
    used = {p.material_index for p in mesh.polygons}
    for index, slot in enumerate(obj.material_slots):
        if slot.material is None:
            errors.append(f'Mesh "{obj.name}" has an empty material slot {index}.')
        elif not MATERIAL_PATTERN.match(slot.material.name):
            errors.append(f'Material "{slot.material.name}" on "{obj.name}" must be named like the Unity '
                          "material it maps to, for example M_Resource_IronVeinRock.")
        elif kind in TEXTURED_KINDS:
            problem = textured_principled_problem(slot.material)
            if problem is not None:
                errors.append(f'Material "{slot.material.name}" {problem}.')
            elif any(n.type == "TEX_IMAGE" for n in slot.material.node_tree.nodes) and mesh.uv_layers.active is None:
                # The Image Texture reads the active UV map.
                errors.append(f'Mesh "{obj.name}" uses the texture of "{slot.material.name}" but has no UV map.')
        elif principled_inputs(slot.material) is None:
            errors.append(f'Material "{slot.material.name}" must be one Principled BSDF with a flat Base Color, '
                          "Metallic, Roughness, and emission, without textures or other nodes feeding them.")
        elif (problem := surface_problem(slot.material)) is not None:
            errors.append(f'Material "{slot.material.name}" {problem}.')
        if index not in used:
            errors.append(f'Mesh "{obj.name}" has an unused material slot {index}; remove it.')
    return errors
