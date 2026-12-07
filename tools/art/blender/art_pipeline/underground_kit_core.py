"""The rules of an underground kit's hierarchy on plain data, so they are tested without Blender. See
Underground Kits in docs/ART_PIPELINE.md.

An underground kit is a static asset below art/UndergroundKits whose root objects are its pieces: lengths
of wall, posts, pillars, stairs, and props that a World's builder sets side by side on a grid to make an
underground room. A piece is an empty at the origin named <Piece>, letters and digits from a capital, and
every object below it carries its name: drawn meshes <Piece>_<Part>, collider proxies Col_Box_<Piece> and
Col_Mesh_<Piece>, and a point light Light_<Piece>, each optionally followed by _<tail>, and the marker
Outside_<Piece>. A cut piece has a direct child <Piece>_Upper, what the building cutaway hides, with a box
collider below it that tells where the piece lies in plan and no light, and optionally <Piece>_Base, what
stays. A piece of the outer wall also has Outside_<Piece>, an empty on its back face whose +Y points out
of the room. A piece holds at most one light and at most MAX_PIECE_TRIANGLES drawn triangles. Collider
proxies and lights follow the building rules. validate.py reads the Export collection into Node records
and adds what kit_errors finds. Only the standard library."""

import re

from .building_core import (BOX_PREFIX, COLLIDER_PREFIX, LIGHT_PREFIX, MESH_PREFIX, Node, collider_errors,
                            light_errors, proxy_surface_errors, turned_about_z, unrotated)

PIECE_PATTERN = re.compile(r"^[A-Z][A-Za-z0-9]*$")
# The tail a name of a piece may carry after the piece's name.
TAIL = r"(_[A-Za-z0-9][A-Za-z0-9_]*)?"
BASE_SUFFIX = "_Base"
UPPER_SUFFIX = "_Upper"
OUTSIDE_PREFIX = "Outside_"
# The drawn triangles of one piece, so a room of many pieces stays within its budget.
MAX_PIECE_TRIANGLES = 1500
TOLERANCE = 1e-4


def is_proxy(name: str) -> bool:
    """A collider proxy: read on import, never drawn, outside the triangle budget and the material
    rules."""
    return name.startswith(COLLIDER_PREFIX)


def is_light(node: Node) -> bool:
    return node.type == "LIGHT" or node.name.startswith(LIGHT_PREFIX)


def _identity(matrix: tuple[tuple[float, ...], ...]) -> bool:
    return unrotated(matrix, TOLERANCE) and all(abs(matrix[row][3]) <= TOLERANCE for row in range(3))


def _unscaled_turn_about_z(matrix: tuple[tuple[float, ...], ...]) -> bool:
    """Turned about Z only, with its X and Y axes of unit length."""
    return turned_about_z(matrix, TOLERANCE) and all(
        abs(matrix[0][column] ** 2 + matrix[1][column] ** 2 - 1.0) <= TOLERANCE for column in (0, 1))


def name_problem(node: Node, piece: str) -> str | None:
    """None when the name carries its piece's name as rule 2 of the convention asks."""
    name = node.name
    escaped = re.escape(piece)
    if name.startswith(COLLIDER_PREFIX):
        if not (name.startswith(BOX_PREFIX) or name.startswith(MESH_PREFIX)):
            # collider_errors names the problem.
            return None
        if re.match(rf"^Col_(Box|Mesh)_{escaped}{TAIL}$", name):
            return None
        return f'The collider proxy "{name}" of the piece "{piece}" must be Col_Box_{piece} or Col_Mesh_{piece}, optionally followed by _<Name>.'
    if is_light(node):
        if re.match(rf"^Light_{escaped}{TAIL}$", name):
            return None
        return f'The light "{name}" of the piece "{piece}" must be Light_{piece}, optionally followed by _<Name>.'
    if name.startswith(OUTSIDE_PREFIX):
        if name == OUTSIDE_PREFIX + piece:
            return None
        return f'The marker "{name}" of the piece "{piece}" must be named exactly {OUTSIDE_PREFIX}{piece}.'
    if re.match(rf"^{escaped}_[A-Za-z0-9][A-Za-z0-9_]*$", name):
        return None
    return (f'"{name}" lies below the piece "{piece}" and must carry its name: {piece}_<Part>, Col_Box_{piece}, '
            f"Col_Mesh_{piece}, Light_{piece}, or {OUTSIDE_PREFIX}{piece}.")


def kit_errors(nodes: list[Node], triangles: dict[str, int] | None = None) -> list[str]:
    """The problems of an underground kit's hierarchy, each a sentence that names the object.
    triangles gives the drawn triangles of each mesh by name, for the budget of a piece."""
    errors: list[str] = []
    by_name = {node.name: node for node in nodes}
    children: dict[str | None, list[Node]] = {}
    for node in nodes:
        children.setdefault(node.parent, []).append(node)

    roots = sorted(children.get(None, []), key=lambda n: n.name)
    if not roots:
        return ["An underground kit has one or more root objects, its pieces."]
    for root in roots:
        errors.extend(_piece_errors(root, by_name, children, triangles or {}))
    return errors


def _below(name: str, children: dict[str | None, list[Node]]) -> list[Node]:
    found, stack = [], [name]
    while stack:
        for child in children.get(stack.pop(), []):
            found.append(child)
            stack.append(child.name)
    return sorted(found, key=lambda n: n.name)


def _piece_errors(root: Node, by_name: dict[str, Node], children: dict[str | None, list[Node]],
                  triangles: dict[str, int]) -> list[str]:
    errors = []
    piece = root.name
    if not PIECE_PATTERN.match(piece):
        errors.append(f'The piece "{piece}" must be named with letters and digits only, starting with a capital letter.')
    if root.type != "EMPTY":
        errors.append(f'The piece "{piece}" must be an empty.')
    if not _identity(root.matrix):
        errors.append(f'The piece "{piece}" must sit at the origin, not turned and not scaled.')

    below = _below(piece, children)
    for node in below:
        problem = name_problem(node, piece)
        if problem is not None:
            errors.append(problem)
        if is_light(node):
            errors.extend(light_errors(node, children.get(node.name, []), "an underground kit", None))
        if node.name.startswith(COLLIDER_PREFIX):
            errors.extend(collider_errors(node))
            errors.extend(proxy_surface_errors(node))

    parts = {}
    for suffix in (BASE_SUFFIX, UPPER_SUFFIX):
        found = [node for node in below if node.name == piece + suffix]
        for node in found:
            if node.type != "MESH":
                errors.append(f'"{node.name}" must be a mesh.')
            if node.parent != piece:
                errors.append(f'"{node.name}" must be a direct child of the piece "{piece}".')
            if not _identity(node.matrix):
                errors.append(f'"{node.name}" must sit at its piece\'s origin, not turned and not scaled.')
        if len(found) > 1:
            errors.append(f'The piece "{piece}" has {len(found)} objects {piece}{suffix}; it has at most one.')
        parts[suffix] = found[0] if found else None
    base, upper = parts[BASE_SUFFIX], parts[UPPER_SUFFIX]
    if base is not None and upper is None:
        errors.append(f'The piece "{piece}" has {base.name} but no {piece}{UPPER_SUFFIX}; what stays of a piece is '
                      "what its cut leaves.")
    if upper is not None:
        under = _below(upper.name, children)
        if not any(node.name.startswith(BOX_PREFIX) for node in under):
            errors.append(f'"{upper.name}" needs a box collider Col_Box_{piece} below it, which tells where the piece '
                          "lies in plan.")
        for node in under:
            if is_light(node):
                errors.append(f'The light "{node.name}" hangs below "{upper.name}"; a light never hangs on what the cut '
                              "hides.")

    marker = by_name.get(OUTSIDE_PREFIX + piece)
    if marker is not None and marker in below:
        if marker.type != "EMPTY":
            errors.append(f'The marker "{marker.name}" must be an empty.')
        if marker.parent != piece:
            errors.append(f'The marker "{marker.name}" must be a direct child of the piece "{piece}".')
        if children.get(marker.name):
            errors.append(f'The marker "{marker.name}" must have no children.')
        if not _unscaled_turn_about_z(marker.matrix):
            errors.append(f'The marker "{marker.name}" may be turned about Z only and not scaled, so its +Y points '
                          "out of the room horizontally.")
        if base is None or upper is None:
            errors.append(f'The marker "{marker.name}" marks a piece of the outer wall, which needs both '
                          f"{piece}{BASE_SUFFIX} and {piece}{UPPER_SUFFIX}.")

    lights = [node.name for node in below if is_light(node)]
    if len(lights) > 1:
        errors.append(f'The piece "{piece}" holds {len(lights)} lights, {", ".join(lights)}; a piece holds at most one.')

    drawn = sum(triangles.get(node.name, 0) for node in below if node.type == "MESH" and not is_proxy(node.name))
    if drawn > MAX_PIECE_TRIANGLES:
        errors.append(f'The piece "{piece}" draws {drawn} triangles; a piece draws at most {MAX_PIECE_TRIANGLES}.')
    return errors
