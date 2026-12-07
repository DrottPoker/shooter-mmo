"""The rules of an underground room's hierarchy on plain data, so they are tested without Blender. See
Underground Rooms in docs/ART_PIPELINE.md.

An underground room is a static asset below art/Underground whose one root object, an empty at the
origin, holds what the room draws and collides, without storeys or a cutaway. An outer wall
Wall_<Name> is a drawn mesh, a direct child of the root turned about Z only, one flat face on y = 0 in
its own space whose faces all point to +Y, into the room, with exactly one child Col_Box_<Name>, the
wall's whole box: not turned in the wall's space, its +Y face on y = 0, and covering the drawn face in
x and z. Collider proxies Col_Box_<Name> and Col_Mesh_<Name> and point lights Light_<Name> follow the
building rules anywhere below the root, and at most MAX_LIGHTS_PER_MESH lights reach any drawn mesh.
The names of the building convention are errors. validate.py reads the Export collection into Node
records and adds what room_errors finds. Only the standard library."""

import re

from .building_core import (COLLIDER_PREFIX, BOX_PREFIX, LIGHT_PREFIX, Node, collider_errors, light_errors,
                            proxy_surface_errors, transform, turned_about_z, unrotated)

WALL_PREFIX = "Wall_"
WALL_PATTERN = re.compile(r"^Wall_[A-Za-z0-9][A-Za-z0-9_]*$")
# The names of a building's storeys, footprints, partitions, and cut parts, which a room has none of.
BUILDING_PREFIXES = ("Storey_", "Footprint_", "Partition_")
BUILDING_SUFFIX = "_Upper"
# URP lights an object with at most four additional lights, and the player's own light in an
# underground place is one of them.
MAX_LIGHTS_PER_MESH = 3
TOLERANCE = 1e-3


def is_proxy(name: str) -> bool:
    """A collider proxy: read on import, never drawn, outside the triangle budget and the material
    rules."""
    return name.startswith(COLLIDER_PREFIX)


def _space_of_root(node: Node, by_name: dict[str, Node], root: str) -> tuple[tuple[float, ...], ...]:
    """The node's matrix in the root's space: its own matrix and those of its parents below the root."""
    matrix = node.matrix
    parent = by_name.get(node.parent) if node.parent is not None else None
    while parent is not None and parent.name != root:
        matrix = tuple(tuple(sum(parent.matrix[row][i] * matrix[i][column] for i in range(4)) for column in range(4))
                       for row in range(4))
        parent = by_name.get(parent.parent) if parent.parent is not None else None
    return matrix


def _root_bounds(node: Node, matrix: tuple[tuple[float, ...], ...]) -> tuple[list[float], list[float]] | None:
    """The axis-aligned bounds in the root's space of the corners of the node's own bounds."""
    if len(node.bounds) != 2:
        return None
    low, high = node.bounds
    corners = [transform(matrix, (x, y, z)) for x in (low[0], high[0]) for y in (low[1], high[1]) for z in (low[2], high[2])]
    return ([min(c[axis] for c in corners) for axis in range(3)], [max(c[axis] for c in corners) for axis in range(3)])


def reaches(light: tuple[float, float, float], reach: float, low: list[float], high: list[float]) -> bool:
    """Whether a light at a point reaches bounds: the closest point of the bounds lies at most its
    reach away."""
    closest = [min(max(light[axis], low[axis]), high[axis]) for axis in range(3)]
    return sum((light[axis] - closest[axis]) ** 2 for axis in range(3)) <= reach * reach


def room_errors(nodes: list[Node]) -> list[str]:
    """The problems of an underground room's hierarchy, each a sentence that names the object."""
    errors: list[str] = []
    by_name = {node.name: node for node in nodes}
    children: dict[str | None, list[Node]] = {}
    for node in nodes:
        children.setdefault(node.parent, []).append(node)

    roots = children.get(None, [])
    if len(roots) != 1:
        return [f"An underground room has one root object, an empty at its origin; it has {len(roots)}."]
    root = roots[0]
    if root.type != "EMPTY":
        errors.append(f'The root object "{root.name}" of an underground room must be an empty.')

    for node in sorted(nodes, key=lambda n: n.name):
        if node.name.startswith(BUILDING_PREFIXES) or node.name.endswith(BUILDING_SUFFIX):
            errors.append(f'"{node.name}" is a name of the building convention; an underground room has no storeys, '
                          "footprints, partitions, or parts the cutaway hides.")
        if node.type == "LIGHT" or node.name.startswith(LIGHT_PREFIX):
            errors.extend(light_errors(node, children.get(node.name, []), "an underground room", None))
        if node.name.startswith(COLLIDER_PREFIX):
            errors.extend(collider_errors(node))
            errors.extend(proxy_surface_errors(node))
        if node.name.startswith(WALL_PREFIX):
            errors.extend(_wall_errors(node, root, children.get(node.name, [])))
    errors.extend(_light_reach_errors(nodes, by_name, root.name))
    return errors


def _wall_errors(wall: Node, root: Node, wall_children: list[Node]) -> list[str]:
    """The problems of an outer wall: one flat face toward the room, its local +Y, with its box."""
    if not WALL_PATTERN.match(wall.name):
        return [f'The wall "{wall.name}" must be named Wall_<Name>.']
    if wall.type != "MESH" or wall.faces == 0:
        return [f'The wall "{wall.name}" must be a drawn mesh with faces.']
    errors = []
    if wall.parent != root.name:
        errors.append(f'The wall "{wall.name}" must be a direct child of the root "{root.name}".')
    if not turned_about_z(wall.matrix, TOLERANCE):
        errors.append(f'The wall "{wall.name}" may be turned about Z only, so its +Y points into the room horizontally.')
    if any(abs(vertex[1]) > TOLERANCE for vertex in wall.vertices):
        errors.append(f'The wall "{wall.name}" has a vertex off its plane; every vertex lies on y = 0 in its own space.')
    if any(abs(normal[0]) > TOLERANCE or abs(normal[1] - 1.0) > TOLERANCE or abs(normal[2]) > TOLERANCE
           for normal in wall.normals):
        errors.append(f'The wall "{wall.name}" has a face whose normal is not +Y; a wall is one flat face drawn toward '
                      "the room, its local +Y.")

    boxes = [child for child in wall_children if child.name.startswith(BOX_PREFIX)]
    for other in sorted(child.name for child in wall_children if not child.name.startswith(BOX_PREFIX)):
        errors.append(f'The wall "{wall.name}" has the child "{other}"; a wall\'s only child is its box Col_Box_<Name>.')
    if len(boxes) != 1:
        errors.append(f'The wall "{wall.name}" needs exactly one child Col_Box_<Name>, its whole box; it has {len(boxes)}.')
        return errors

    box = boxes[0]
    if len(box.vertices) != 8 or not wall.vertices:
        # The collider rules name a box that is no box.
        return errors
    if not unrotated(box.matrix, TOLERANCE):
        errors.append(f'The box "{box.name}" of the wall "{wall.name}" must not be turned in the wall\'s space.')
        return errors
    corners = [transform(box.matrix, vertex) for vertex in box.vertices]
    front = max(corner[1] for corner in corners)
    if abs(front) > TOLERANCE:
        errors.append(f'The box "{box.name}" of the wall "{wall.name}" must have its +Y face on the wall\'s plane, '
                      f"y = 0 in the wall's space; it lies at {front:.3f} m.")
    for axis, label in ((0, "x"), (2, "z")):
        if (min(c[axis] for c in corners) > min(v[axis] for v in wall.vertices) + TOLERANCE
                or max(c[axis] for c in corners) < max(v[axis] for v in wall.vertices) - TOLERANCE):
            errors.append(f'The box "{box.name}" of the wall "{wall.name}" must cover the drawn face in {label}.')
    return errors


def _light_reach_errors(nodes: list[Node], by_name: dict[str, Node], root: str) -> list[str]:
    """At most MAX_LIGHTS_PER_MESH lights reach a drawn mesh, both in the root's space."""
    lights = []
    for node in nodes:
        if node.type == "LIGHT" and node.reach > 0.0:
            matrix = _space_of_root(node, by_name, root)
            lights.append((node.name, (matrix[0][3], matrix[1][3], matrix[2][3]), node.reach))
    errors = []
    for node in sorted(nodes, key=lambda n: n.name):
        if node.type != "MESH" or is_proxy(node.name):
            continue
        bounds = _root_bounds(node, _space_of_root(node, by_name, root))
        if bounds is None:
            continue
        reaching = sorted(name for name, point, reach in lights if reaches(point, reach, *bounds))
        if len(reaching) > MAX_LIGHTS_PER_MESH:
            errors.append(f'{len(reaching)} lights reach the mesh "{node.name}": {", ".join(reaching)}; at most '
                          f"{MAX_LIGHTS_PER_MESH} may, since URP lights an object with at most four and the player's own "
                          "light is the fourth.")
    return errors
