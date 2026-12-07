"""The rules of a building's hierarchy on plain data, so they are tested without Blender. See Buildings
in docs/ART_PIPELINE.md.

A building is a static asset below art/Buildings whose one root object, an empty at the origin, holds
exactly its storeys, Storey_<n>_<Name> from 0 up without gaps, the roof last, each an empty at its
floor height without rotation. A storey holds one flat footprint Footprint_<n>, its walls
Wall_<n>_<Name> and partitions Partition_<n>_<Name>, each turned about Z only with exactly one direct
child <wall>_Upper, what the cutaway hides, and anything else it draws. Collider proxies Col_Box_<Name>,
a box in its own space, and Col_Mesh_<Name>, a mesh with faces, may sit anywhere below a storey, and
every wall has one below its upper part. Footprints and proxies have no material, are never drawn, and
do not count toward the triangle budget. Point lights Light_<Name> may sit anywhere below a storey,
at most MAX_LIGHTS_PER_STOREY below one, each with a power and a reach and no children; one below a
wall's upper part goes out with the wall. validate.py reads the Export collection into Node records
and adds what building_errors finds. Only the standard library."""

import re
from dataclasses import dataclass, field

STOREY_PATTERN = re.compile(r"^Storey_(0|[1-9][0-9]*)_[A-Za-z0-9][A-Za-z0-9_]*$")
FOOTPRINT_PATTERN = re.compile(r"^Footprint_(0|[1-9][0-9]*)$")
WALL_PATTERN = re.compile(r"^(Wall|Partition)_(0|[1-9][0-9]*)_[A-Za-z0-9][A-Za-z0-9_]*$")
UPPER_SUFFIX = "_Upper"
COLLIDER_PREFIX = "Col_"
BOX_PREFIX = "Col_Box_"
MESH_PREFIX = "Col_Mesh_"
FOOTPRINT_PREFIX = "Footprint_"
LIGHT_PREFIX = "Light_"
LIGHT_PATTERN = re.compile(r"^Light_[A-Za-z0-9][A-Za-z0-9_]*$")
# URP lights an object with at most four additional lights, and a storey's floor is one object.
MAX_LIGHTS_PER_STOREY = 4
TOLERANCE = 1e-4


@dataclass(frozen=True)
class Node:
    """One object of the Export collection: its name, its type as Blender names it, its parent's name
    (None for a root), its matrix in its parent's space as four rows, and for a mesh its face count, its
    material slots, its modifiers, and the vertices in its own space that a rule reads; for a light its
    type as Blender names it, its power in watts, and its reach, the custom distance, or 0 without one.
    The rules of an underground room also read the normals of a mesh's faces and the low and high
    corners of a mesh's bounds, both in its own space."""
    name: str
    type: str
    parent: str | None
    matrix: tuple[tuple[float, ...], ...] = ((1.0, 0.0, 0.0, 0.0), (0.0, 1.0, 0.0, 0.0),
                                             (0.0, 0.0, 1.0, 0.0), (0.0, 0.0, 0.0, 1.0))
    faces: int = 0
    materials: int = 0
    modifiers: int = 0
    vertices: tuple[tuple[float, float, float], ...] = field(default_factory=tuple)
    light_type: str = ""
    power: float = 0.0
    reach: float = 0.0
    normals: tuple[tuple[float, float, float], ...] = field(default_factory=tuple)
    bounds: tuple[tuple[float, float, float], ...] = field(default_factory=tuple)


def is_proxy(name: str) -> bool:
    """A footprint or a collider proxy: read on import, never drawn, outside the triangle budget and
    the material rules."""
    return name.startswith(COLLIDER_PREFIX) or name.startswith(FOOTPRINT_PREFIX)


def drawn(name: str, building: bool) -> bool:
    """Whether a review sheet draws an exported object: every one, except a building's footprints and
    collider proxies, which the game never draws either."""
    return not (building and is_proxy(name))


def unrotated(matrix: tuple[tuple[float, ...], ...], tolerance: float = TOLERANCE) -> bool:
    return all(abs(matrix[row][column] - (1.0 if row == column else 0.0)) <= tolerance
               for row in range(3) for column in range(3))


def turned_about_z(matrix: tuple[tuple[float, ...], ...], tolerance: float = TOLERANCE) -> bool:
    """Whether the matrix turns only about Z: its Z axis stays Z and nothing else leans into it."""
    return (abs(matrix[2][2] - 1.0) <= tolerance
            and all(abs(matrix[2][i]) <= tolerance and abs(matrix[i][2]) <= tolerance for i in (0, 1)))


def transform(matrix: tuple[tuple[float, ...], ...], point: tuple[float, float, float]) -> tuple[float, float, float]:
    return tuple(sum(matrix[row][i] * point[i] for i in range(3)) + matrix[row][3] for row in range(3))


def box_corner_problem(vertices: tuple[tuple[float, float, float], ...]) -> str | None:
    """None when the vertices are exactly the eight corners of their bounds, a box with some size on
    every axis."""
    if len(vertices) != 8:
        return f"has {len(vertices)} vertices; a box has 8, the corners of its local bounds"
    low = [min(v[axis] for v in vertices) for axis in range(3)]
    high = [max(v[axis] for v in vertices) for axis in range(3)]
    if any(high[axis] - low[axis] <= TOLERANCE for axis in range(3)):
        return "is flat; a box has a size on every axis"
    corners = set()
    for vertex in vertices:
        corner = []
        for axis in range(3):
            if abs(vertex[axis] - low[axis]) <= TOLERANCE:
                corner.append(0)
            elif abs(vertex[axis] - high[axis]) <= TOLERANCE:
                corner.append(1)
            else:
                return "has a vertex off the corners of its local bounds; a box collider is a box in its own space, placed and turned by its object"
        corners.add(tuple(corner))
    if len(corners) != 8:
        return "does not have one vertex on each corner of its local bounds"
    return None


def building_errors(nodes: list[Node]) -> list[str]:
    """The problems of a building's hierarchy, each a sentence that names the object."""
    errors: list[str] = []
    by_name = {node.name: node for node in nodes}
    children: dict[str | None, list[Node]] = {}
    for node in nodes:
        children.setdefault(node.parent, []).append(node)

    roots = children.get(None, [])
    if len(roots) != 1:
        return [f"A building has one root object, an empty at its origin; it has {len(roots)}."]
    root = roots[0]
    if root.type != "EMPTY":
        errors.append(f'The root object "{root.name}" of a building must be an empty.')

    # The storeys, the only children of the root, from the ground up.
    storeys: dict[int, Node] = {}
    for node in sorted(children.get(root.name, []), key=lambda n: n.name):
        match = STOREY_PATTERN.match(node.name)
        if match is None:
            errors.append(f'"{node.name}" is a child of the root "{root.name}"; the root holds only the storeys, '
                          "Storey_<n>_<Name>, and everything else lies below a storey.")
            continue
        number = int(match.group(1))
        if number in storeys:
            errors.append(f'"{node.name}" and "{storeys[number].name}" are both storey {number}.')
            continue
        storeys[number] = node
        if node.type != "EMPTY":
            errors.append(f'The storey "{node.name}" must be an empty.')
        if not unrotated(node.matrix):
            errors.append(f'The storey "{node.name}" must not be turned; only its height places it.')
    if len(storeys) < 2:
        errors.append("A building has at least two storeys, Storey_0_<Name> and one above it, such as the roof.")
    if storeys and sorted(storeys) != list(range(len(storeys))):
        errors.append(f"The storeys are numbered {sorted(storeys)}; number them from 0 up without gaps.")
    ordered = [storeys[number] for number in sorted(storeys)]
    for lower, upper in zip(ordered, ordered[1:]):
        if upper.matrix[2][3] <= lower.matrix[2][3] + TOLERANCE:
            errors.append(f'The storey "{upper.name}" at {upper.matrix[2][3]:.3f} m must lie above "{lower.name}" '
                          f"at {lower.matrix[2][3]:.3f} m.")

    storey_of: dict[str, int] = {}
    for number, storey in storeys.items():
        stack = [storey.name]
        while stack:
            for child in children.get(stack.pop(), []):
                storey_of[child.name] = number
                stack.append(child.name)

    footprints: dict[int, list[Node]] = {number: [] for number in storeys}
    lights: dict[int, list[str]] = {number: [] for number in storeys}
    for node in sorted(nodes, key=lambda n: n.name):
        parent = by_name.get(node.parent) if node.parent is not None else None
        number = storey_of.get(node.name)

        if node.type == "LIGHT" or node.name.startswith(LIGHT_PREFIX):
            misplaced = f'The light "{node.name}" must lie below a storey.' if number is None else None
            errors.extend(light_errors(node, children.get(node.name, []), "a building", misplaced))
            if number is not None and node.type == "LIGHT":
                lights[number].append(node.name)

        if node.name.startswith(FOOTPRINT_PREFIX):
            match = FOOTPRINT_PATTERN.match(node.name)
            if match is None or parent is None or storeys.get(int(match.group(1))) is not parent:
                errors.append(f'The footprint "{node.name}" must be Footprint_<n>, a direct child of storey n.')
                continue
            footprints[int(match.group(1))].append(node)
            if node.type != "MESH" or node.faces == 0:
                errors.append(f'The footprint "{node.name}" must be a mesh with faces, the storey\'s outline seen from above.')
            elif any(abs(transform(node.matrix, v)[2]) > TOLERANCE for v in node.vertices):
                errors.append(f'The footprint "{node.name}" must be flat at its storey\'s floor, every vertex at height 0 '
                              "in the storey's space.")

        if node.name.startswith(COLLIDER_PREFIX):
            if number is None:
                errors.append(f'The collider proxy "{node.name}" must lie below a storey.')
            errors.extend(collider_errors(node))

        if is_proxy(node.name):
            errors.extend(proxy_surface_errors(node))

        wall = WALL_PATTERN.match(node.name)
        upper_of_wall = (parent is not None and node.name == parent.name + UPPER_SUFFIX
                         and WALL_PATTERN.match(parent.name) is not None)
        if wall is not None and not upper_of_wall:
            storey = storeys.get(int(wall.group(2)))
            if storey is None or parent is not storey:
                errors.append(f'The wall "{node.name}" must be a direct child of storey {wall.group(2)}.')
                continue
            if node.name.endswith(UPPER_SUFFIX):
                errors.append(f'The wall "{node.name}" must not end in {UPPER_SUFFIX}, the name of a wall\'s cut part.')
                continue
            if not turned_about_z(node.matrix):
                errors.append(f'The wall "{node.name}" may be turned about Z only, so its +Y points out horizontally.')
            uppers = [child for child in children.get(node.name, []) if child.name == node.name + UPPER_SUFFIX]
            if len(uppers) != 1:
                errors.append(f'The wall "{node.name}" needs one direct child "{node.name}{UPPER_SUFFIX}", the part the '
                              "cutaway hides.")
                continue
            below, stack = [], [uppers[0].name]
            while stack:
                for child in children.get(stack.pop(), []):
                    below.append(child.name)
                    stack.append(child.name)
            if not any(name.startswith(COLLIDER_PREFIX) for name in below):
                errors.append(f'The wall "{node.name}" needs a collider proxy below "{uppers[0].name}", which tells '
                              "where the wall lies in plan.")

    for number, storey in sorted(storeys.items()):
        if len(footprints[number]) != 1:
            errors.append(f'The storey "{storey.name}" needs one footprint, Footprint_{number}, its outline seen from above.')
        if len(lights[number]) > MAX_LIGHTS_PER_STOREY:
            errors.append(f'The storey "{storey.name}" holds {len(lights[number])} lights; URP lights an object with at most '
                          f"{MAX_LIGHTS_PER_STOREY}, and a storey's floor is one object.")
    return errors


def collider_errors(node: Node) -> list[str]:
    """The problems of a collider proxy's name and shape: Col_Box_<Name>, a box in its own space, or
    Col_Mesh_<Name>, a mesh with faces."""
    if node.name.startswith(BOX_PREFIX) and len(node.name) > len(BOX_PREFIX):
        problem = box_corner_problem(node.vertices) if node.type == "MESH" else "is no mesh"
        return [f'The box collider "{node.name}" {problem}.'] if problem is not None else []
    if node.name.startswith(MESH_PREFIX) and len(node.name) > len(MESH_PREFIX):
        return [f'The mesh collider "{node.name}" must be a mesh with faces.'] if node.type != "MESH" or node.faces == 0 else []
    return [f'"{node.name}": a collider proxy is named Col_Box_<Name> or Col_Mesh_<Name>.']


def proxy_surface_errors(node: Node) -> list[str]:
    """A footprint or a collider proxy is never drawn, so it has no material, and it is read as it is,
    so it has no modifiers."""
    errors = []
    if node.materials:
        errors.append(f'"{node.name}" has a material; a footprint or a collider proxy is never drawn and has none.')
    if node.modifiers:
        errors.append(f'"{node.name}" has modifiers; a footprint or a collider proxy is read as it is, without them.')
    return errors


def light_errors(node: Node, children: list[Node], holder: str, misplaced: str | None) -> list[str]:
    """The problems of a light, or of an object named like one: a point light Light_<Name> with a
    power, a reach, and no children. holder names what holds it, such as "a building", and misplaced
    is the problem of where it lies, or None where it may lie."""
    if node.type != "LIGHT":
        return [f'"{node.name}" is a {node.type}; an object named Light_<Name> is a point light.']
    errors = []
    if not LIGHT_PATTERN.match(node.name):
        errors.append(f'The light "{node.name}" must be named Light_<Name>.')
    if node.light_type != "POINT":
        errors.append(f'The light "{node.name}" is a {node.light_type} light; {holder} holds point lights only.')
    if node.reach <= 0.0:
        errors.append(f'The light "{node.name}" needs Custom Distance on with a positive distance, its reach in Unity.')
    if node.power <= 0.0:
        errors.append(f'The light "{node.name}" needs a positive power.')
    if misplaced is not None:
        errors.append(misplaced)
    if children:
        errors.append(f'The light "{node.name}" must have no children.')
    return errors
