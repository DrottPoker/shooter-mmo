"""Quality checks of the base characters, run on their art asset files. Each check returns its
report lines and the rules it found broken:

- mesh: the source bodies and their eyeballs, teeth and tongue: open edges, edges shared by more
  than two faces, tiny and sliver faces, mirror error, loose parts, identical body topology, and
  the triangles of each character. Teeth and tongue sit inside the closed mouth cavity and may be
  open at the back.
- seams: the colour difference across every UV seam of the bodies, sampled through the UVs of
  both faces that share the seam edge (sRGB, 0..255). It is a report and breaks no rule.
- parts: the body parts written from the source bodies, where every body part of the male and the
  female has the same topology, the parts close up into one watertight body (every open edge of a
  part is matched by an edge of a neighbouring part), the normals agree across the cuts, and no texel
  of the paint UV map belongs to both sides of the body, so paint can differ between the sides.
- rig: a character after a step against its file before the step: the source body, eyeballs, teeth
  and tongue are unchanged at rest, the body parts are what the source body gives, the art
  pipeline's rig rules hold, the weights are mirror symmetric, and on a skeleton with eyelids the
  closed lids meet edge to edge outside the eyeballs.
- clips: in the Idle, Walk and Jog clips of an animation library, a foot on the ground keeps its
  place when the character moves at the clip's speed."""

import math

import bmesh
import bpy
import numpy as np
from bpy_extras import anim_utils
from mathutils import Vector
from mathutils.kdtree import KDTree

from art_pipeline import bodies

from . import files, uv_checks

CHARACTERS = ("Male", "Female")
BODIES = tuple(f"{label}_Body" for label in CHARACTERS)
MAX_TRIS = 15400  # the upper end of the playable character budget of about 14,000 in docs/ART_PIPELINE.md
TINY_AREA = 1e-6        # m^2 (1 mm^2)
TINY_AREA_HIDDEN = 2.5e-7  # m^2, eye sockets and mouth cavity (small by design, never seen)
HIDDEN_PARTS = (7, 8)   # part attribute: socket, mouth
SLIVER_ANGLE = 5.0      # degrees, smallest angle of a triangle after triangulation
OPEN_ALLOWED = ("_Teeth_", "_Tongue")
# Blender stores custom normals compressed (16 bit per component in a local frame), so the two
# sides of a cut can differ by a few hundredths of a degree; a seam shows from a few degrees.
NORMAL_TOLERANCE = 0.005  # length of the difference vector, about 0.3 degrees
REST_POSITION_TOLERANCE = 1e-6  # m, the rigged mesh at rest against the model
# A foot point is on the ground while it is at most this much above its height in the rest pose;
# on the ground it may slide this much (m), measured while the character moves at the clip's speed.
# The heel point sits this far behind the ankle.
GROUND = 0.004
SLIP_TOLERANCE = 0.015
# From one frame to the next the hips' height may change its step by at most this much (m). A
# smooth gait stays below 6 mm; a single frame that dips shows as a bounce in the game.
JOLT_TOLERANCE = 0.015
# Walk at 30 fps. A sideways snap during heel lift can leave foot slip unchanged.
WALK_KNEE_STEP = 0.020
WALK_KNEE_OFFSET = 0.045
HEEL_BEHIND = 0.045
# Closed, the lids' inner edges meet: at each place across the eye they lie at most LID_SLIT apart
# around the eyeball, and one lies at most LID_STEP nearer to the eye's axis than the other, which
# blending a turn in straight lines gives the upper lid near the corners, where it moves half; and
# no skin of a lid lies further than LID_DEPTH inside its eyeball (m).
LID_SLIT = 0.0003
LID_STEP = 0.0008
LID_DEPTH = 0.0003
# The face is rigid on the head: with the head turned, nodded, and leaned back on the neck by
# FACE_TURNS, the skin at the face's landmarks moves at most FACE_SLIP against the skull, in
# metres. Skin that follows the neck there slides the lids over the eyeballs and parts the lips.
FACE_TURNS = ((("Y", 40),), (("X", 25),), (("X", -25),))
FACE_SLIP = 0.0003
FACE_LANDMARKS = ("forehead", "sellion", "eye_rim", "nose_tip", "subnasale", "upper_lip_line", "lower_lip_line",
                  "mouth_corner", "chin_front")


# ------------------------------------------------------------------------------------- mesh

def _analyse(obj):
    me = obj.data
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.edges.ensure_lookup_table()
    open_edges = sum(1 for e in bm.edges if len(e.link_faces) == 1)
    over_shared = sum(1 for e in bm.edges if len(e.link_faces) > 2)
    wire = sum(1 for e in bm.edges if len(e.link_faces) == 0)
    part = [0] * len(me.polygons)
    if "part" in me.attributes:
        me.attributes["part"].data.foreach_get("value", part)
    tiny = sum(1 for f in bm.faces if f.calc_area() < (TINY_AREA_HIDDEN if part[f.index] in HIDDEN_PARTS else TINY_AREA))
    seen, pieces = set(), 0
    for v in bm.verts:
        if v.index in seen:
            continue
        pieces += 1
        stack = [v]
        seen.add(v.index)
        while stack:
            w = stack.pop()
            for e in w.link_edges:
                o = e.other_vert(w)
                if o.index not in seen:
                    seen.add(o.index)
                    stack.append(o)
    bm.free()
    me.calc_loop_triangles()
    co = [v.co for v in me.vertices]
    min_angle, slivers = 180.0, 0
    for t in me.loop_triangles:
        a, b, c = (co[i] for i in t.vertices)
        angles = []
        for p, q, r in ((a, b, c), (b, c, a), (c, a, b)):
            u, w = q - p, r - p
            angles.append(0.0 if u.length < 1e-12 or w.length < 1e-12 else math.degrees(u.angle(w)))
        m = min(angles)
        min_angle = min(min_angle, m)
        slivers += m < SLIVER_ANGLE
    kd = KDTree(len(co))
    for i, v in enumerate(co):
        kd.insert(v, i)
    kd.balance()
    mirror = max(kd.find(Vector((-v.x, v.y, v.z)))[2] for v in co)
    return {
        "tris": len(me.loop_triangles), "open": open_edges, "over_shared": over_shared, "wire": wire,
        "tiny": tiny, "slivers": slivers, "min_angle": min_angle, "mirror": mirror, "pieces": pieces,
        "sharp": sum(1 for e in me.edges if e.use_edge_sharp),
    }


def extras(label):
    """The eyeballs, teeth and tongue of a character."""
    return sorted((o for o in bpy.data.objects[label].children
                   if o.type == "MESH" and "zone" not in o and not bodies.is_source_body(o)), key=lambda o: o.name)


def mesh(male_path, female_path):
    """Checks the source bodies with their eyeballs, teeth and tongue."""
    files.open_both(male_path, female_path)
    lines = [f"{'object':<26}{'tris':>6}{'open':>6}{'>2':>4}{'tiny':>6}{'sliv':>6}{'minang':>8}"
             f"{'mirror mm':>11}{'pieces':>7}{'sharp':>6}"]
    failures = []
    results = {}
    for label, body in zip(CHARACTERS, BODIES):
        if body not in bpy.data.objects:
            return lines, [f"{label}: the file has no source body {body}"]
        for obj in [bpy.data.objects[body]] + extras(label):
            r = _analyse(obj)
            results[obj.name] = r
            lines.append(f"{obj.name:<26}{r['tris']:>6}{r['open']:>6}{r['over_shared']:>4}{r['tiny']:>6}{r['slivers']:>6}"
                         f"{r['min_angle']:>8.1f}{r['mirror'] * 1000:>11.4f}{r['pieces']:>7}{r['sharp']:>6}")
            if obj.name == body:
                for key in ("open", "over_shared", "wire", "tiny", "slivers"):
                    if r[key] > 0:
                        failures.append(f"{obj.name}: {key} = {r[key]}")
                if r["mirror"] > 1e-6:
                    failures.append(f"{obj.name}: mirror error {r['mirror']}")
                if r["pieces"] != 1:
                    failures.append(f"{obj.name}: {r['pieces']} loose pieces")
            else:
                open_bad = r["open"] and not any(k in obj.name for k in OPEN_ALLOWED)
                if open_bad or r["over_shared"] or r["tiny"] or r["slivers"] or r["mirror"] > 1e-5:
                    failures.append(f"{obj.name}: open {r['open']}, >2 {r['over_shared']}, tiny {r['tiny']}, "
                                    f"slivers {r['slivers']}, mirror {r['mirror']}")
    a, b = (bpy.data.objects[n].data for n in BODIES)
    same = [tuple(p.vertices) for p in a.polygons] == [tuple(p.vertices) for p in b.polygons]
    lines += ["", f"Identical topology {BODIES[0]} / {BODIES[1]}: {'yes' if same else 'NO'}"]
    if not same:
        failures.append("bodies differ in topology")
    for label, body in zip(CHARACTERS, BODIES):
        total = results[body]["tris"] + sum(results[o.name]["tris"] for o in extras(label))
        lines.append(f"{label} character: {total} triangles ({body} + {', '.join(o.name for o in extras(label))})")
        if total > MAX_TRIS:
            failures.append(f"{label}: character has {total} triangles (max {MAX_TRIS})")
    return lines, failures


# ------------------------------------------------------------------------------------ seams

def _texture_of(mat):
    if mat is None or not mat.use_nodes:
        return None
    return next((n.image for n in mat.node_tree.nodes if n.type == "TEX_IMAGE" and n.image is not None), None)


def _sampler(image):
    w, h = image.size
    px = np.empty(w * h * 4, np.float32)
    image.pixels.foreach_get(px)
    px = px.reshape(h, w, 4)[..., :3]

    def sample(uv):
        x = uv[0] * w - 0.5
        y = uv[1] * h - 0.5
        x0, y0 = int(np.floor(x)), int(np.floor(y))
        fx, fy = x - x0, y - y0
        x0, x1 = np.clip([x0, x0 + 1], 0, w - 1)
        y0, y1 = np.clip([y0, y0 + 1], 0, h - 1)
        top = px[y0, x0] * (1 - fx) + px[y0, x1] * fx
        bot = px[y1, x0] * (1 - fx) + px[y1, x1] * fx
        return top * (1 - fy) + bot * fy
    return sample


def _seam_differences(obj):
    me = obj.data
    uv = me.uv_layers["UVMap"].data
    samplers = [_sampler(_texture_of(m)) if _texture_of(m) else None for m in me.materials]
    edge_loops = {}
    for p in me.polygons:
        n = len(p.loop_indices)
        for k in range(n):
            la, lb = p.loop_indices[k], p.loop_indices[(k + 1) % n]
            a, b = me.loops[la].vertex_index, me.loops[lb].vertex_index
            edge_loops.setdefault(tuple(sorted((a, b))), []).append((p, {a: la, b: lb}))
    diffs = []
    worst = (0.0, None)
    for e in me.edges:
        if not e.use_seam:
            continue
        key = tuple(sorted(e.vertices))
        sides = edge_loops.get(key, [])
        if len(sides) != 2:
            continue
        a, b = key
        # A body painted in flat colours until its skin is painted has no texture to compare.
        if any(samplers[p.material_index] is None for p, _loops in sides):
            continue
        for t in (0.15, 0.5, 0.85):
            cols = []
            for p, loops in sides:
                ua, ub = uv[loops[a]].uv, uv[loops[b]].uv
                cols.append(samplers[p.material_index]((ua[0] + (ub[0] - ua[0]) * t, ua[1] + (ub[1] - ua[1]) * t)))
            d = float(np.abs(cols[0] - cols[1]).max() * 255)
            diffs.append(d)
            if d > worst[0]:
                mid = (me.vertices[a].co + me.vertices[b].co) / 2
                worst = (d, tuple(round(c, 3) for c in mid))
    return np.array(diffs), worst


def seams(male_path, female_path):
    """Reports the texture colour difference across the UV seams of both bodies."""
    files.open_both(male_path, female_path)
    lines = []
    for name in BODIES:
        diffs, worst = _seam_differences(bpy.data.objects[name])
        if not len(diffs):
            lines.append(f"{name}: no seam between textured faces")
            continue
        lines.append(f"{name}: {len(diffs)} samples on seams, mean difference {diffs.mean():.1f}, "
                     f"95th percentile {np.percentile(diffs, 95):.1f}, max {worst[0]:.1f} at {worst[1]} (sRGB 0..255)")
    return lines, []


# ------------------------------------------------------------------------------------ parts

def _key(co):
    return tuple(int(round(c * 1e5)) for c in co)


def _check_character(label, lines, failures):
    root = bpy.data.objects[label]
    parts = [c for c in root.children if c.type == "MESH" and "zone" in c]
    others = extras(label)
    tris = sum(len(p.vertices) - 2 for o in parts + others for p in o.data.polygons)
    lines.append(f"{label}: {len(parts)} body parts, {len(others)} eyes/teeth/tongue, {tris} triangles")
    if tris > MAX_TRIS:
        failures.append(f"{label}: {tris} triangles (max {MAX_TRIS})")
    # Open edges of all parts, by position: each must be shared by exactly two parts.
    edges = {}
    normals = {}
    for o in parts:
        me = o.data
        count = {}
        for p in me.polygons:
            for k in p.edge_keys:
                count[k] = count.get(k, 0) + 1
        co = [o.matrix_world @ v.co for v in me.vertices]
        for (a, b), c in count.items():
            if c == 1:
                edges.setdefault(tuple(sorted((_key(co[a]), _key(co[b])))), []).append(o.name)
        cn = np.empty(len(me.loops) * 3, np.float32)
        me.corner_normals.foreach_get("vector", cn)
        cn = cn.reshape(-1, 3)
        boundary = {v for (a, b), c in count.items() if c == 1 for v in (a, b)}
        for li, loop in enumerate(me.loops):
            if loop.vertex_index in boundary:
                normals.setdefault(_key(co[loop.vertex_index]), []).append(cn[li])
    unmatched = [e for e, names in edges.items() if len(names) != 2 or names[0] == names[1]]
    lines.append(f"  cuts between parts: {len(edges)} edges, unmatched {len(unmatched)}")
    if unmatched:
        failures.append(f"{label}: {len(unmatched)} part edges have no neighbour")
    worst = 0.0
    for ns in normals.values():
        ns = np.array(ns)
        worst = max(worst, float(np.max(np.linalg.norm(ns - ns.mean(0), axis=1))))
    lines.append(f"  largest normal difference across a cut: {worst:.6f}")
    if worst > NORMAL_TOLERANCE:
        failures.append(f"{label}: normals differ across a cut ({worst:.4f})")
    head = next(o for o in parts if o["zone"] == "Head")
    face_faces = sum(1 for p in head.data.polygons if head.data.materials[p.material_index].name.startswith("M_Face"))
    lines.append(f"  head faces with the face material: {face_faces}")
    if face_faces == 0:
        failures.append(f"{label}: the head has no face-material faces")
    for o in sorted(parts, key=lambda o: o.name):
        t = sum(len(p.vertices) - 2 for p in o.data.polygons)
        lines.append(f"  {o.name:<20}{t:>6} tris  {', '.join(m.name for m in o.data.materials)}")
    _check_paint_uvs(label, parts, lines, failures)
    return {o["zone"]: o for o in parts}


def _check_paint_uvs(label, parts, lines, failures):
    """Every part has the paint UV map, laid out twice as wide for the materials the source body
    mirrors, and no texel of a material in it belongs to both sides of the body, over all parts
    together."""
    missing = [o.name for o in parts if o.data.uv_layers.get(bodies.PAINT_UV) is None]
    if missing:
        failures.append(f"{label}: the parts {missing} lack the UV map {bodies.PAINT_UV}")
        return
    mirrored = bodies.mirrored_materials(bodies.source_body(label).data)
    for material in sorted({m.name for o in parts for m in o.data.materials}):
        triangles = []
        for obj in parts:
            mesh = obj.data
            uv = np.array([item.uv for item in mesh.uv_layers[bodies.PAINT_UV].data])
            for face in mesh.polygons:
                if mesh.materials[face.material_index].name != material:
                    continue
                # Match the fan split used by the garment coverage checks and the client.
                loops = list(face.loop_indices)
                triangles.extend(uv[[loops[0], loops[k], loops[k + 1]]] for k in range(1, len(loops) - 1))
        failures.extend(f"{label} {material} {bodies.PAINT_UV}: {problem}" for problem in uv_checks.problems(triangles))
        shared = bodies.shared_paint_texels([o.data for o in parts], material, material in mirrored)
        layout = "both sides apart, twice as wide" if material in mirrored else "as the skin UVs"
        lines.append(f"  paint UV map, {material}: {layout}, {shared} texels shared by both sides")
        if shared:
            failures.append(f"{label}: {shared} texels of {material} belong to both sides in the paint UV map")


def parts(male_path, female_path):
    """Checks the body parts of both characters."""
    files.open_both(male_path, female_path)
    lines, failures = [], []
    found = {label: _check_character(label, lines, failures) for label in CHARACTERS}
    differing = [zone for zone, a in found["Male"].items()
                 if zone not in found["Female"]
                 or [tuple(p.vertices) for p in a.data.polygons] != [tuple(p.vertices) for p in found["Female"][zone].data.polygons]]
    failures += [f"{zone}: male and female parts differ in topology" for zone in differing]
    lines.append(f"Identical topology of every part, male and female: {'yes' if not differing else 'NO'}")
    return lines, failures


# -------------------------------------------------------------------------------------- rig

def _rest_meshes(label):
    """Evaluated meshes of a character's children by name: positions, corner normals and UVs. The
    body parts are left out: they are written from the source body, so they follow its edits."""
    depsgraph = bpy.context.evaluated_depsgraph_get()
    found = {}
    for o in bpy.data.objects[label].children:
        if o.type != "MESH" or "zone" in o:
            continue
        evaluated = o.evaluated_get(depsgraph)
        me = evaluated.to_mesh()
        try:
            co = np.array([o.matrix_world @ v.co for v in me.vertices])
            normals = np.empty(len(me.loops) * 3)
            me.corner_normals.foreach_get("vector", normals)
            # A mesh without UVs, such as the rebuilt bodies' teeth, compares as zeros.
            uv = np.zeros(len(me.loops) * 2)
            if me.uv_layers.active:
                me.uv_layers.active.data.foreach_get("uv", uv)
            found[o.name] = (co, normals, uv, [tuple(p.vertices) for p in me.polygons])
        finally:
            evaluated.to_mesh_clear()
    return found


def _mirror_name(name):
    return name[:-2] + {"_L": "_R", "_R": "_L"}[name[-2:]] if name[-2:] in ("_L", "_R") else name


def rig(model_path, rigged_path, label, skeleton_path):
    """Checks a character after a rig step against its file before the step."""
    from art_pipeline import skeleton as skeleton_definition
    from art_pipeline import skinned
    from . import rig as rigging

    lines, failures = [], []
    bpy.ops.wm.open_mainfile(filepath=model_path)
    rigging.normalize(label)
    before = _rest_meshes(label)
    bpy.ops.wm.open_mainfile(filepath=rigged_path)
    after = _rest_meshes(label)
    if sorted(before) != sorted(after):
        failures.append(f"{label}: the rigged meshes {sorted(after)} are not the model's {sorted(before)}")
    moved = turned = 0.0
    for name in sorted(set(before) & set(after)):
        (co0, n0, uv0, f0), (co1, n1, uv1, f1) = before[name], after[name]
        if f0 != f1 or len(co0) != len(co1) or not np.array_equal(uv0, uv1):
            failures.append(f"{name}: the rig changed the faces or UVs of the model")
            continue
        moved = max(moved, float(np.abs(co0 - co1).max()))
        turned = max(turned, float(np.abs(n0 - n1).max()))
    lines.append(f"{label}: at rest, largest change of a position {moved:.2e} m and of a normal {turned:.2e}")
    if moved > REST_POSITION_TOLERANCE or turned > NORMAL_TOLERANCE:
        failures.append(f"{label}: the rig changes the model at rest ({moved:.2e} m, normals {turned:.2e})")
    failures += [f"{label}: {e}" for e in bodies.part_errors(label)]

    skeleton = skeleton_definition.load(skeleton_path)
    exported = [o for o in bpy.data.objects if o == bpy.data.objects[label] or o.parent == bpy.data.objects[label]]
    failures += [f"{label}: {e}" for e in skinned.rig_errors(exported, [bpy.data.objects[label]], skeleton)]

    # Weights: influences per vertex and mirror symmetry.
    influences = {}
    asymmetry = 0.0
    for o in bpy.data.objects[label].children:
        if o.type != "MESH" or "zone" not in o:
            continue
        names = {g.index: g.name for g in o.vertex_groups}
        keyed = {}
        for v, key in zip(o.data.vertices, bodies.place_keys([v.co for v in o.data.vertices])):
            w = {names[g.group]: g.weight for g in v.groups if g.weight > 0}
            influences[len(w)] = influences.get(len(w), 0) + 1
            keyed[key] = w
        for k, w in keyed.items():
            m = keyed.get(bodies.mirror_key(k))
            if m is None:
                failures.append(f"{o.name}: a vertex has no mirror partner")
                break
            mirrored = {_mirror_name(b): x for b, x in m.items()}
            for b in set(w) | set(mirrored):
                asymmetry = max(asymmetry, abs(w.get(b, 0.0) - mirrored.get(b, 0.0)))
    lines.append(f"{label}: vertices by bone count {dict(sorted(influences.items()))}")
    lines.append(f"{label}: largest weight difference to the mirror side {asymmetry:.2e}")
    if asymmetry > 1e-4:
        failures.append(f"{label}: the weights are not mirror symmetric ({asymmetry:.2e})")
    bones = bpy.data.objects[label].data.bones
    lines.append(f"{label}: {len(bones)} bones, {sum(b.use_deform for b in bones)} deforming")
    if skeleton.eyelids is not None:
        found, broken = _lids_closed(label, skeleton.eyelids)
        lines += found
        failures += broken
    _check_deformation(label, lines, failures)
    slip = _face_on_skull(label)
    lines.append(f"{label}: with the head turned and nodded on the neck, the face moves at most {slip * 1000:.2f} mm "
                 "against the skull")
    if slip > FACE_SLIP:
        failures.append(f"{label}: the face moves {slip * 1000:.2f} mm against the skull when the head turns on the neck "
                        f"(at most {FACE_SLIP * 1000:.1f}): its skin follows the neck")
    return lines, failures


def _crossings(points, triangles):
    """Find non-adjacent triangles cutting through each other. Ignore tangency and contact."""
    from mathutils.bvhtree import BVHTree

    tree = BVHTree.FromPolygons(points.tolist(), triangles.tolist(), all_triangles=True)
    pairs = np.array([(i, j) for i, j in tree.overlap(tree) if i < j], dtype=int).reshape(-1, 2)
    a, b = triangles[pairs[:, 0]], triangles[pairs[:, 1]]
    pairs = pairs[~(a[:, :, None] == b[:, None, :]).any(axis=(1, 2))]
    # Each face must straddle the other face's plane by more than a micron.
    for first, second in ((0, 1), (1, 0)):
        a, b = points[triangles[pairs[:, first]]], points[triangles[pairs[:, second]]]
        normal = np.cross(a[:, 1] - a[:, 0], a[:, 2] - a[:, 0])
        distance = np.einsum("ijk,ik->ij", b - a[:, :1], normal)
        tolerance = np.linalg.norm(normal, axis=1) * 1e-6
        pairs = pairs[(distance.min(axis=1) < -tolerance) & (distance.max(axis=1) > tolerance)]
    return pairs


def _section_values(along, values, edges, offset):
    """Interpolate one coordinate at each edge crossing a section plane."""
    delta = along - offset
    a, b = edges[(delta[edges[:, 0]] <= 0) != (delta[edges[:, 1]] <= 0)].T
    return values[a] + (values[b] - values[a]) * delta[a] / (delta[a] - delta[b])


def _section_depth(points, triangles, frame, offset, axis=2):
    """Extent along a local axis where the skin cuts a plane across a bone, in metres."""
    local = (points - frame[:3, 3]) @ frame[:3, :3]
    edges = triangles[:, ((0, 1), (1, 2), (2, 0))].reshape(-1, 2)
    values = _section_values(local[:, 1], local[:, axis], edges, offset)
    return float(np.ptp(values)) if len(values) else 0.0


def _fold_regions(arm, rest, triangles, leg):
    """Tag only the inside of each joint. Different limbs must never share a contact region."""
    centres = rest[triangles].mean(axis=1)
    tags = np.zeros(len(triangles), dtype=int)
    for side, sign in (("R", 1), ("L", -1)):
        joint = arm.data.bones[("LowerLeg_" if leg else "LowerArm_") + side]
        frame = np.array(arm.matrix_world @ joint.matrix_local)
        local = (centres - frame[:3, 3]) @ frame[:3, :3]
        inside = local[:, 2] * (-1 if leg else 1) > 0
        near = (local[:, 1] > -0.5 * joint.parent.length) & (local[:, 1] < 0.5 * joint.length)
        tags[inside & near & (centres[:, 0] * sign > 0)] = sign
    return tags


def _check_profile(arm, rest, posed, triangles, leg, lines, failures):
    """Check the calf and biceps where excessive blending used to hollow them out."""
    part, segment = ("calf", "LowerLeg") if leg else ("biceps", "UpperArm")
    for side, sign in (("R", 1), ("L", -1)):
        bone = arm.pose.bones[f"{segment}_{side}"]
        same_side = triangles[rest[triangles, 0].mean(axis=1) * sign > 0]
        offset = 0.075 if leg else bone.length - 0.075
        before = _section_depth(rest, same_side, np.array(arm.matrix_world @ bone.bone.matrix_local), offset)
        after = _section_depth(posed, same_side, np.array(arm.matrix_world @ bone.matrix), offset)
        description = f"{arm.name} {side} {part}: {before * 1000:.1f} mm at rest, {after * 1000:.1f} mm bent"
        lines.append(description)
        if not (before > 0 and 0.88 <= after / before <= 1.12):
            failures.append(description + " (expected depth within 12% of rest)")


def _check_upper_arm_width(arm, rest, posed, triangles, lines, failures):
    """Catch the pinch high on the arm that an elbow depth check cannot see."""
    for side, sign in (("R", 1), ("L", -1)):
        bone = arm.pose.bones[f"UpperArm_{side}"]
        same_side = triangles[rest[triangles, 0].mean(axis=1) * sign > 0]
        offset = 0.42 * bone.length
        before = _section_depth(rest, same_side, np.array(arm.matrix_world @ bone.bone.matrix_local), offset, axis=0)
        after = _section_depth(posed, same_side, np.array(arm.matrix_world @ bone.matrix), offset, axis=0)
        description = f"{arm.name} {side} upper arm width: {before * 1000:.1f} mm at rest, {after * 1000:.1f} mm lowered"
        lines.append(description)
        if not (before > 0 and 0.8 <= after / before <= 1.15):
            failures.append(description + " (expected 80 to 115% of rest width)")


def _check_armpit(arm, posed, triangles, zones, lines, failures):
    """Measure daylight between the ribs and the upper arm in the front silhouette."""
    edges = {}
    for part in ("Torso", "UpperArms"):
        faces = triangles[zones == part]
        edges[part] = faces[:, ((0, 1), (1, 2), (2, 0))].reshape(-1, 2)
    for side, sign in (("R", 1), ("L", -1)):
        bone = arm.pose.bones[f"UpperArm_{side}"]
        shoulder = (arm.matrix_world @ bone.head).z
        gaps = []
        for percent in range(30, 51):
            share = percent / 100
            level = shoulder - bone.length * share
            torso = _section_values(posed[:, 2], posed[:, 0], edges["Torso"], level) * sign
            arm_side = _section_values(posed[:, 2], posed[:, 0], edges["UpperArms"], level) * sign
            arm_side = arm_side[arm_side > 0]
            if not len(torso) or not len(arm_side):
                failures.append(f"{arm.name} {side} missing armpit section at {share:.0%}")
                continue
            gaps.append(arm_side.min() - torso.max())
        if gaps:
            description = f"{arm.name} {side} largest armpit gap: {max(gaps) * 1000:.1f} mm"
            lines.append(description)
            if max(gaps) > 0.0005:
                failures.append(description + " (expected contact within 0.5 mm with arms lowered)")


def _check_deformation(label, lines, failures):
    """Measure armpit stretch and hip compression, then check local folds in the review poses."""
    from art_pipeline import poses
    from human_base import animate

    arm = bpy.data.objects[label]
    body = bodies.source_body(label)
    mesh = body.data
    mesh.calc_loop_triangles()
    vertices = np.array([tuple(t.vertices) for t in mesh.loop_triangles])
    zones = np.array(bodies.ZONES)[bodies.zones_of(body)[[t.polygon_index for t in mesh.loop_triangles]]]
    rest = bodies.world_positions(body)

    def areas(points, triangles):
        a, b, c = points[triangles].transpose(1, 0, 2)
        return np.linalg.norm(np.cross(b - a, c - a), axis=1)

    tests = {name: pose for name, _, pose in poses.POSES}
    try:
        adduction = 90 - poses.REST_ARM_DROP - animate.IDLE_ARM_ANGLE
        tests["arms_down"] = {"UpperArm_s": (("Z", adduction), ("X", -6), ("Y", -9))}
        tests["knees"] = {"LowerLeg_s": (("X", -118),)}
        tests["jaw"] = {"Jaw": (("X", -26),)}
        tests["closing"] = poses._fist(0.75)
        tests["right_angle"] = {"LowerArm_s": (("X", 90),)}
        for name, parts in (
                ("arms_down", ("UpperArms",)),
                ("arms_up", ("UpperArms", "Torso")),
                ("elbows", ("UpperArms", "Forearms")),
                ("right_angle", ("UpperArms", "Forearms")),
                ("knees", ("Thighs", "Shins")),
                ("sit", ("Thighs", "Shins")),
                ("sit", ("Pelvis", "Thighs")),
                ("sit", ("Hands", "Thighs")),
                ("jaw", ("Head", "Neck")),
                ("closing", ("Hands",)),
                ("fist", ("Hands",))):
            poses.apply(arm, tests[name])
            posed = bodies.world_positions(body.evaluated_get(bpy.context.evaluated_depsgraph_get()))
            triangles = vertices[np.isin(zones, parts)]
            if name == "arms_down":
                _check_upper_arm_width(arm, rest, posed, triangles, lines, failures)
                _check_armpit(arm, posed, vertices, zones, lines, failures)
            folds = np.zeros(len(triangles), dtype=int)
            if name in ("knees", "elbows"):
                folds = _fold_regions(arm, rest, triangles, name == "knees")
            if name in ("arms_up", "knees", "sit", "elbows", "right_angle"):
                ratio = areas(posed, triangles) / np.maximum(areas(rest, triangles), 1e-15)
                low, high = np.where(folds != 0, 0.02, 0.1), 5.0 if name == "arms_up" else 3.0
                lines.append(f"{label} {name} {parts}: triangle areas {ratio.min():.2f} to {ratio.max():.2f} times rest")
                if not np.isfinite(ratio).all() or np.any(ratio < low) or ratio.max() > high:
                    failures.append(f"{label} {name}: triangle area out of range in {parts}")
            if name == "right_angle" or (name == "sit" and "Shins" in parts):
                leg = name == "sit"
                segment = vertices[zones == ("Shins" if leg else "UpperArms")]
                _check_profile(arm, rest, posed, segment, leg, lines, failures)
            pairs = _crossings(posed, triangles)
            first, second = folds[pairs].T
            internal = (first != 0) & (first == second)
            count = int((~internal).sum())
            lines.append(f"{label} {name}: {count} crossing triangle pairs in {parts}, "
                         f"{internal.sum()} inside deep folds")
            if count:
                failures.append(f"{label} {name}: {count} crossing triangle pairs in {parts}")
    finally:
        poses.rest(arm)


def _face_on_skull(label):
    """Turns, nods, and leans back the head of a rigged character on its neck and measures how far
    the skin at the face's landmarks moves against the skull, which the head bone carries."""
    from art_pipeline import poses

    arm = bpy.data.objects[label]
    body = bodies.source_body(label)
    rest = bodies.world_positions(body)
    world = np.array(arm.matrix_world)
    marks = np.array([point for key in FACE_LANDMARKS if f"lmw_{key}" in arm
                      for point in np.array(arm[f"lmw_{key}"], float).reshape(-1, 3)])
    marks = marks @ world[:3, :3].T + world[:3, 3]
    rows = np.unique([int(np.argmin(np.linalg.norm(rest - mark, axis=1))) for mark in marks])
    head = arm.pose.bones["Head"]
    worst = 0.0
    try:
        for turns in FACE_TURNS:
            poses.apply(arm, {"Head": turns})
            evaluated = body.evaluated_get(bpy.context.evaluated_depsgraph_get())
            me = evaluated.to_mesh()
            try:
                posed = np.array([tuple(body.matrix_world @ me.vertices[int(v)].co) for v in rows])
            finally:
                evaluated.to_mesh_clear()
            skull = np.array(arm.matrix_world @ head.matrix @ head.bone.matrix_local.inverted() @ arm.matrix_world.inverted())
            carried = rest[rows] @ skull[:3, :3].T + skull[:3, 3]
            worst = max(worst, float(np.linalg.norm(posed - carried, axis=1).max()))
    finally:
        poses.rest(arm)
    return worst


def _lids_closed(label, lids):
    """Closes the lids of a rigged character as its skeleton says and measures, per eye, how far
    apart the lids' inner edges stay, each vertex from the other lid's edge at its place across the
    eye, around the eyeball and toward the eye's axis, and how far the lids' skin lies inside the
    eyeball, at the corners, the middle, and the edges' middles of every skin face the lids move, in
    front of the eyeball's centre."""
    from art_pipeline import poses

    from . import lids as eyelids
    from . import rig as rigging

    arm = bpy.data.objects[label]
    body = bodies.source_body(label)
    rest = bodies.world_positions(body)
    part = np.zeros(len(body.data.polygons), np.int32)
    body.data.attributes["part"].data.foreach_get("value", part)
    faces = [tuple(p.vertices) for p in body.data.polygons]
    scale = float(rest[:, 2].max()) / rigging.REFERENCE_HEIGHT
    poses.apply(arm, poses.eyelids(lids))
    evaluated = body.evaluated_get(bpy.context.evaluated_depsgraph_get())
    me = evaluated.to_mesh()
    try:
        closed = np.array([tuple(body.matrix_world @ v.co) for v in me.vertices])
    finally:
        evaluated.to_mesh_clear()
        poses.rest(arm)
    moved = np.linalg.norm(closed - rest, axis=1) > 1e-7
    lines, failures = [], []
    for eye, _upper, _lower in lids.eyes:
        ball = bodies.world_positions(bpy.data.objects[f"{label}_Eye_{eye[-1]}"])
        centre = (ball.min(0) + ball.max(0)) / 2
        radius = float(ball[:, 0].max() - ball[:, 0].min()) / 2
        upper, lower = eyelids.lids(rest, eyelids.edge_cycle(rest, faces, part, centre, eyelids.REACH * scale))
        slit = step = 0.0
        for one, other in ((upper, lower), (lower, upper)):
            # A turn about the X axis keeps a vertex's place across the eye.
            across, _angles = eyelids.profile(rest, other, centre)
            sign = 1.0 if rest[other[-1]][0] > rest[other[0]][0] else -1.0
            for v in one[1:-1]:
                there = np.array([np.interp(rest[v][0] * sign, across, closed[other, k]) for k in range(3)]) - centre
                here = closed[v] - centre
                near, far = float(np.hypot(here[1], here[2])), float(np.hypot(there[1], there[2]))
                turn = abs(math.atan2(here[2], here[1]) - math.atan2(there[2], there[1]))
                slit = max(slit, turn * min(near, far))
                step = max(step, abs(near - far))
        depth = 0.0
        for face, kind in zip(faces, part):
            if kind != 0 or not moved[list(face)].any() or np.linalg.norm(rest[face[0]] - centre) > eyelids.REACH * scale:
                continue
            corners = closed[list(face)]
            for point in np.vstack([corners, corners.mean(0, keepdims=True), (corners + np.roll(corners, -1, 0)) / 2]):
                if point[1] >= centre[1]:
                    depth = max(depth, radius - float(np.linalg.norm(point - centre)))
        lines.append(f"{label} {eye} closed: the lids' inner edges lie at most {slit * 1000:.2f} mm apart around the "
                     f"eyeball and {step * 1000:.2f} mm toward its axis, their skin at most {depth * 1000:.2f} mm inside it")
        for name, value, tolerance in (("apart around the eyeball", slit, LID_SLIT), ("apart toward its axis", step, LID_STEP),
                                       ("inside the eyeball", depth, LID_DEPTH)):
            if value > tolerance:
                failures.append(f"{label} {eye}: the closed lids lie {value * 1000:.2f} mm {name} "
                                f"(at most {tolerance * 1000:.1f})")
    return lines, failures


# ------------------------------------------------------------------------------------ clips

def _grip(arm):
    """How the fingers of the library's hand pose Grip lie around the handle on its body's hand."""
    from bpy_extras import anim_utils
    from mathutils import Quaternion

    from . import grip

    action = bpy.data.actions.get(grip.CLIP)
    if action is None or not action.slots:
        return [], []
    turned = {}
    for fc in anim_utils.action_get_channelbag_for_slot(action, action.slots[0]).fcurves:
        bone = fc.data_path.split('"')[1]
        if fc.data_path.endswith("rotation_quaternion") and bone.endswith("_R"):
            turned.setdefault(bone[:-2], [1.0, 0.0, 0.0, 0.0])[fc.array_index] = fc.evaluate(0.0)
    turns = {bone: np.array(Quaternion(q).normalized().to_matrix()) for bone, q in turned.items()}
    measured = grip.measure(grip.read_hand(arm), turns)
    return grip.report(measured), grip.problems(measured)


def hips_jolt(heights, loop):
    """The largest change of the hips' step from one frame to the next, in the unit of heights:
    how far a frame's height lies from the line between its neighbours, twice. The heights of a
    looping clip end with the first frame again, and its last step is followed by its first."""
    steps = [b - a for a, b in zip(heights, heights[1:])]
    if loop and steps:
        steps.append(steps[0])
    return max((abs(b - a) for a, b in zip(steps, steps[1:])), default=0.0)


def knee_track(samples):
    """Largest lateral step and offset from the hip-ankle midpoint on one side of a walk."""
    step = max((abs(a[1] - b[1]) for a, b in zip(samples, samples[1:])), default=0.0)
    offset = max((abs(knee - (hip + ankle) / 2) for hip, knee, ankle in samples), default=0.0)
    return step, offset


def clips(path, label):
    """Checks that a foot on the ground keeps its place in the Idle, Walk and Jog clips of an
    animation library on the armature label, when the character moves at the clip's speed, that
    the hips' height has no jolt from one frame to the next in them, and that the fingers of its hand pose Grip lie on the handle and not in it. The art pipeline checks
    the rules of every clip at its approval."""
    from mathutils import Vector

    from . import animate

    bpy.ops.wm.open_mainfile(filepath=path)
    lines, failures = [], []
    arm = bpy.data.objects[label]
    found, broken = _grip(arm)
    lines += found
    failures += broken
    scene = bpy.context.scene
    arm.animation_data_create()
    heels, ground = {}, {}
    for side in ("R", "L"):
        bone = arm.data.bones[f"Foot_{side}"]
        ankle = bone.head_local
        heels[side] = bone.matrix_local.inverted() @ Vector((ankle.x, ankle.y - HEEL_BEHIND, 0.012))
        ground[(side, "heel")] = 0.012 + GROUND
        ground[(side, "ball")] = arm.data.bones[f"Toes_{side}"].head_local.z + GROUND
    for name, speed in animate.CLIPS.items():
        action = bpy.data.actions.get(name)
        if action is None:
            continue
        arm.animation_data.action = action
        arm.animation_data.action_slot = action.slots[0]
        frames = int(action.frame_range[1])
        tracks = {}
        knees = {"R": [], "L": []}
        hips = []
        for f in range(frames + 1):
            scene.frame_set(f)
            travelled = speed * f / animate.FPS
            hips.append((arm.matrix_world @ arm.pose.bones["Hips"].head).z)
            for side in ("R", "L"):
                if name == "Walk":
                    knees[side].append(tuple(arm.pose.bones[f"{part}_{side}"].head.x
                                             for part in ("UpperLeg", "LowerLeg", "Foot")))
                heel = arm.pose.bones[f"Foot_{side}"].matrix @ heels[side]
                for point, where in (("ball", arm.pose.bones[f"Toes_{side}"].head), ("heel", heel)):
                    p = arm.matrix_world @ where
                    tracks.setdefault((side, point), []).append((p.z < ground[(side, point)], p.y + travelled))
        if name == "Walk":
            for side, samples in knees.items():
                step, offset = knee_track(samples)
                detail = (f"{label} {name} knee {side}: lateral step {step * 1000:.1f} mm, "
                          f"offset from the hip-ankle midpoint {offset * 1000:.1f} mm")
                lines.append(detail)
                if step > WALK_KNEE_STEP or offset > WALK_KNEE_OFFSET:
                    failures.append(f"{detail} exceeds the walking limits")
        slip = 0.0
        for track in tracks.values():
            run = []
            for on_ground, y in track + [(False, 0.0)]:
                if on_ground:
                    run.append(y)
                    continue
                if len(run) > 2:
                    slip = max(slip, max(run) - min(run))
                run = []
        jolt = hips_jolt(hips, bool(action.get("loop", True)))
        lines.append(f"{label} {name}: {frames} frames, {speed:.1f} m/s, hips {min(hips):.3f} to {max(hips):.3f} m, "
                     f"largest slip of a foot on the ground {slip * 1000:.1f} mm, "
                     f"largest jolt of the hips {jolt * 1000:.1f} mm")
        if slip > SLIP_TOLERANCE:
            failures.append(f"{label} {name}: a foot slides {slip * 1000:.1f} mm on the ground")
        if jolt > JOLT_TOLERANCE:
            failures.append(f"{label} {name}: the hips' height jolts {jolt * 1000:.1f} mm from one frame to the next, "
                            f"which shows as a bounce in the game")
    arm.animation_data.action = None
    return lines, failures


# ---------------------------------------------------------------------------------- compare

def _mesh_snapshot(me):
    arrays = {}
    layers = [(f"uv_{u.name}", u.data, "uv", 2) for u in me.uv_layers]
    for name, collection, attr, width in [("co", me.vertices, "co", 3), ("normals", me.corner_normals, "vector", 3)] + layers:
        values = np.empty(len(collection) * width, np.float64)
        if len(collection):
            collection.foreach_get(attr, values)
        arrays[name] = values.tobytes()
    return dict(arrays, faces=[tuple(p.vertices) for p in me.polygons],
                face_flags=[(p.material_index, p.use_smooth) for p in me.polygons],
                edge_flags=[(tuple(e.vertices), e.use_seam, e.use_edge_sharp) for e in me.edges],
                uv_maps=[(u.name, u.active, u.active_render) for u in me.uv_layers],
                attributes=sorted(a.name for a in me.attributes))


def _snapshot(path):
    """Everything of a character file that shows or that later stages read, by name: also the
    armature's bones and pose, the skin weights, and the animation clips."""
    bpy.ops.wm.open_mainfile(filepath=path)
    data = {"collections": {c.name: (sorted(o.name for o in c.objects), sorted(k.name for k in c.children))
                            for c in bpy.data.collections}}
    depsgraph = bpy.context.evaluated_depsgraph_get()
    for o in bpy.data.objects:
        entry = {"type": o.type, "data": o.data.name if o.data else None, "parent": o.parent.name if o.parent else None,
                 "matrix": np.array(o.evaluated_get(depsgraph).matrix_world).tobytes(),
                 "constraints": [(c.type, c.name, c.enabled) for c in o.constraints],
                 "visibility": (o.hide_viewport, o.hide_render, o.hide_get()),
                 "modifiers": [(m.type, m.name, m.show_viewport, m.show_render) for m in o.modifiers],
                 "props": {k: repr(o[k].to_list() if hasattr(o[k], "to_list") else o[k]) for k in o.keys()}}
        if o.type == "MESH":
            # The evaluated mesh, with modifiers and shape keys applied, as validation and export see it.
            evaluated = o.evaluated_get(depsgraph)
            me = evaluated.to_mesh()
            try:
                entry.update(_mesh_snapshot(me), materials=[s.material.name if s.material else None for s in o.material_slots])
            finally:
                evaluated.to_mesh_clear()
            names = [g.name for g in o.vertex_groups]
            entry["weights"] = (names, [tuple((names[g.group], g.weight) for g in v.groups) for v in o.data.vertices],
                                [(m.type, getattr(m, "object", None) and m.object.name,
                                  getattr(m, "use_deform_preserve_volume", None)) for m in o.modifiers])
        if o.type == "ARMATURE":
            entry["bones"] = [(b.name, b.parent.name if b.parent else None, b.use_deform, b.use_connect,
                               np.array(b.matrix_local).tobytes(), b.length, sorted(c.name for c in b.collections))
                              for b in o.data.bones]
            entry["pose"] = [(pb.name, pb.rotation_mode, tuple(pb.location), tuple(pb.rotation_quaternion), tuple(pb.scale))
                             for pb in o.pose.bones]
            entry["armature"] = (o.data.display_type, o.data.pose_position, o.show_in_front)
            ad = o.animation_data
            entry["animation"] = None if ad is None else (ad.action.name if ad.action else None, len(ad.nla_tracks))
        data["object " + o.name] = entry
    for a in bpy.data.actions:
        curves = []
        for slot in a.slots:
            channelbag = anim_utils.action_get_channelbag_for_slot(a, slot)
            for fc in (channelbag.fcurves if channelbag else []):
                points = np.empty(len(fc.keyframe_points) * 6)
                fc.keyframe_points.foreach_get("co", points[:len(fc.keyframe_points) * 2])
                fc.keyframe_points.foreach_get("handle_left", points[len(fc.keyframe_points) * 2:len(fc.keyframe_points) * 4])
                fc.keyframe_points.foreach_get("handle_right", points[len(fc.keyframe_points) * 4:])
                curves.append((slot.identifier, fc.data_path, fc.array_index, points.tobytes(),
                               [k.interpolation for k in fc.keyframe_points], fc.extrapolation))
        data["action " + a.name] = (tuple(a.frame_range), a.use_frame_range, a.use_fake_user,
                                    {k: repr(a[k]) for k in a.keys()}, sorted(curves))
    scene = bpy.context.scene
    data["scene"] = (scene.render.fps, scene.render.fps_base, scene.frame_start, scene.frame_end)
    for m in bpy.data.materials:
        nodes, links = [], []
        if m.node_tree is not None:
            for n in m.node_tree.nodes:
                values = tuple((s.identifier, repr(tuple(s.default_value) if hasattr(s.default_value, "__len__") else s.default_value))
                               for s in n.inputs if hasattr(s, "default_value") and not s.is_linked)
                settings = tuple((p, repr(getattr(n, p))) for p in ("interpolation", "extension", "projection",
                                                                    "distribution", "subsurface_method", "target")
                                 if hasattr(n, p))
                nodes.append((n.name, n.bl_idname, getattr(getattr(n, "image", None), "name", None), values, settings))
            links = [(link.from_node.name, link.from_socket.identifier, link.to_node.name, link.to_socket.identifier)
                     for link in m.node_tree.links]
        data["material " + m.name] = (sorted(nodes), sorted(links))
    for i in bpy.data.images:
        w, h = i.size
        px = np.empty(w * h * 4, np.float32)
        i.pixels.foreach_get(px)
        # Packed or not matters: the art pipeline only accepts packed textures.
        data["image " + i.name] = (tuple(i.size), i.colorspace_settings.name, i.source, i.packed_file is not None,
                                   px.tobytes())
    return data


def compare(a, b):
    """Whether two character files hold the same characters: objects, meshes, UVs, normals,
    edge flags, materials, textures and custom properties. Files Blender saved again differ in
    their bytes but not in this content."""
    first, second = _snapshot(a), _snapshot(b)
    differences = sorted(k for k in set(first) | set(second) if first.get(k) != second.get(k))
    lines = [f"{'same content' if not differences else 'different content'}: {a} and {b}"]
    lines += [f"  differs: {k}" for k in differences[:20]]
    return lines, differences
