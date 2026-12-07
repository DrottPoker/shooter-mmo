"""The rules of an underground room of underground_core.py on small hierarchies whose answer follows from
the input, every asset.json below art/Underground against how the PowerShell scripts mark an
underground room, and the light of a room's review sheet against the client's. See Underground Rooms
in docs/ART_PIPELINE.md."""

import json
import math
import pathlib
import re
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from art_pipeline import underground_core  # noqa: E402
from art_pipeline.building_core import Node  # noqa: E402
from blender_source import REPOSITORY_ROOT  # noqa: E402


def at(x=0.0, y=0.0, z=0.0, turn=0.0, tilt=0.0):
    """A matrix that turns by `turn` degrees about Z, then tilts by `tilt` degrees about X, and moves."""
    c, s = math.cos(math.radians(turn)), math.sin(math.radians(turn))
    ct, st = math.cos(math.radians(tilt)), math.sin(math.radians(tilt))
    return ((c, -s * ct, s * st, x), (s, c * ct, -c * st, y), (0.0, st, ct, z), (0.0, 0.0, 0.0, 1.0))


def box(low, high):
    """The eight corners of a box from its low and high corners."""
    return tuple((x, y, z) for z in (low[2], high[2]) for y in (low[1], high[1]) for x in (low[0], high[0]))


# The north wall's drawn face: 4 m long and 3 m high on its plane y = 0, every face toward +Y.
FACE = ((-2.0, 0.0, 0.0), (2.0, 0.0, 0.0), (2.0, 0.0, 3.0), (-2.0, 0.0, 3.0))
UP = ((0.0, 1.0, 0.0),)
# The wall's box behind the face: 0.5 m thick, a little longer than the face.
WALL_BOX = box((-2.25, -0.25, -1.5), (2.25, 0.25, 1.5))


def wall(name="Wall_North", parent="Cellar", matrix=None, vertices=FACE, normals=UP, node_type="MESH"):
    """A wall node; by default the north wall at y = 4, turned so its +Y points south into the room."""
    return Node(name, node_type, parent, matrix if matrix is not None else at(2.0, 4.0, turn=180.0),
                faces=1 if node_type == "MESH" else 0, materials=1, vertices=vertices, normals=normals,
                bounds=((-2.0, 0.0, 0.0), (2.0, 0.0, 3.0)))


def wall_box(name="Col_Box_North", parent="Wall_North", matrix=None, vertices=WALL_BOX):
    """The north wall's box, by default 0.25 m behind the face and from the floor up, so its +Y face lies
    on the wall's plane."""
    return Node(name, "MESH", parent, matrix if matrix is not None else at(0.0, -0.25, 1.5), faces=6, vertices=vertices)


def lamp(name="Light_Torch", parent="Cellar", matrix=None, light_type="POINT", power=100.0, reach=3.0):
    """A light node; by default a point light in the room near the north wall."""
    return Node(name, "LIGHT", parent, matrix if matrix is not None else at(2.0, 3.5, 2.0),
                light_type=light_type, power=power, reach=reach)


def floor(name="Floor", matrix=None):
    """A drawn floor of 4 by 4 m below the room, its top at 0."""
    return Node(name, "MESH", "Cellar", matrix if matrix is not None else at(), faces=1, materials=1,
                bounds=((0.0, 0.0, -0.1), (4.0, 4.0, 0.0)))


def cellar(**changes):
    """A small valid room: a north wall with its box, a floor with a box collider, a mesh collider for
    a stair, and a torch. changes replaces or, with None, removes nodes."""
    nodes = {
        "Cellar": Node("Cellar", "EMPTY", None),
        "Wall_North": wall(),
        "Col_Box_North": wall_box(),
        "Floor": floor(),
        "Col_Box_Floor": Node("Col_Box_Floor", "MESH", "Cellar", at(2.0, 2.0, -0.05), faces=6,
                              vertices=box((-2.0, -2.0, -0.05), (2.0, 2.0, 0.05))),
        "Col_Mesh_Stair": Node("Col_Mesh_Stair", "MESH", "Cellar", faces=4),
        "Light_Torch": lamp(),
    }
    for name, node in changes.items():
        if node is None:
            nodes.pop(name)
        else:
            nodes[name] = node
    return list(nodes.values())


class UndergroundRoomRuleTests(unittest.TestCase):
    def assertProblem(self, nodes, *words):
        errors = underground_core.room_errors(nodes)
        self.assertTrue(any(all(word in error for word in words) for error in errors), errors)

    def test_a_room_by_the_convention_has_no_problem(self):
        self.assertEqual(underground_core.room_errors(cellar()), [])

    def test_the_one_root_is_an_empty(self):
        self.assertProblem(cellar(Cellar=Node("Cellar", "MESH", None, faces=1)), '"Cellar"', "empty")
        self.assertProblem(cellar() + [Node("Other", "EMPTY", None)], "one root object", "it has 2")

    def test_the_names_of_the_building_convention_are_errors(self):
        for name in ("Storey_0_Ground", "Footprint_0", "Partition_Hall", "Ledge_Upper"):
            with self.subTest(name=name):
                self.assertProblem(cellar(**{name: Node(name, "EMPTY", "Cellar")}), f'"{name}"', "building convention")

    def test_a_wall_is_a_drawn_mesh_named_wall_and_a_direct_child_of_the_root(self):
        self.assertProblem(cellar(Wall_North=wall(node_type="EMPTY")), '"Wall_North"', "drawn mesh")
        self.assertProblem(cellar(Wall_=wall("Wall_")), '"Wall_"', "Wall_<Name>")
        nested = wall(parent="Floor")
        self.assertProblem(cellar(Wall_North=nested), '"Wall_North"', "direct child of the root")

    def test_a_wall_is_turned_about_z_only(self):
        for turn in (0.0, 90.0, 33.0, 270.0):
            with self.subTest(turn=turn):
                self.assertEqual(underground_core.room_errors(cellar(Wall_North=wall(matrix=at(2.0, 4.0, turn=turn)))), [])
        self.assertProblem(cellar(Wall_North=wall(matrix=at(2.0, 4.0, turn=180.0, tilt=5.0))), '"Wall_North"', "about Z only")

    def test_a_wall_is_one_flat_face_on_its_plane_toward_plus_y(self):
        near = FACE[:3] + ((-2.0, 0.0009, 3.0),)
        self.assertEqual(underground_core.room_errors(cellar(Wall_North=wall(vertices=near))), [])
        off = FACE[:3] + ((-2.0, 0.002, 3.0),)
        self.assertProblem(cellar(Wall_North=wall(vertices=off)), '"Wall_North"', "off its plane")
        self.assertProblem(cellar(Wall_North=wall(normals=((0.0, -1.0, 0.0),))), '"Wall_North"', "normal is not +Y")
        self.assertProblem(cellar(Wall_North=wall(normals=UP + ((0.0, 0.0, 1.0),))), '"Wall_North"', "normal is not +Y")

    def test_a_wall_has_its_box_as_its_only_child(self):
        self.assertProblem(cellar(Col_Box_North=None), '"Wall_North"', "exactly one child", "it has 0")
        second = wall_box("Col_Box_North2")
        self.assertProblem(cellar(Col_Box_North2=second), '"Wall_North"', "exactly one child", "it has 2")
        torch = Node("Sconce", "MESH", "Wall_North", faces=6, materials=1)
        self.assertProblem(cellar(Sconce=torch), '"Wall_North"', '"Sconce"', "only child")
        on_wall = lamp(parent="Wall_North")
        self.assertProblem(cellar(Light_Torch=on_wall), '"Wall_North"', '"Light_Torch"', "only child")

    def test_a_wall_s_box_is_not_turned_and_has_its_plus_y_face_on_the_plane(self):
        self.assertProblem(cellar(Col_Box_North=wall_box(matrix=at(0.0, -0.25, 1.5, turn=10.0))), '"Col_Box_North"',
                           "not be turned")
        self.assertProblem(cellar(Col_Box_North=wall_box(matrix=at(0.0, -0.35, 1.5))), '"Col_Box_North"', "+Y face",
                           "-0.100")
        self.assertProblem(cellar(Col_Box_North=wall_box(matrix=at(0.0, 0.0, 1.5))), '"Col_Box_North"', "+Y face")
        # Within the tolerance of 1 mm the face lies on the plane.
        self.assertEqual(underground_core.room_errors(cellar(Col_Box_North=wall_box(matrix=at(0.0, -0.2509, 1.5)))), [])

    def test_a_wall_s_box_covers_the_drawn_face_in_x_and_z_and_may_reach_further(self):
        short = box((-1.5, -0.25, -1.5), (2.25, 0.25, 1.5))
        self.assertProblem(cellar(Col_Box_North=wall_box(vertices=short)), '"Col_Box_North"', "cover", "in x")
        low = box((-2.25, -0.25, -1.5), (2.25, 0.25, 1.0))
        self.assertProblem(cellar(Col_Box_North=wall_box(vertices=low)), '"Col_Box_North"', "cover", "in z")
        deep = box((-3.0, -0.25, -2.5), (3.0, 0.25, 2.0))
        self.assertEqual(underground_core.room_errors(cellar(Col_Box_North=wall_box(vertices=deep))), [])

    def test_collider_proxies_follow_the_building_rules_anywhere_below_the_root(self):
        self.assertProblem(cellar(Col_Box_North=wall_box(vertices=WALL_BOX[:7])), '"Col_Box_North"', "8")
        self.assertProblem(cellar(Col_Mesh_Stair=Node("Col_Mesh_Stair", "MESH", "Cellar")), '"Col_Mesh_Stair"', "faces")
        self.assertProblem(cellar(Col_Wedge=Node("Col_Wedge", "MESH", "Cellar", faces=1)), '"Col_Wedge"',
                           "Col_Box_<Name> or Col_Mesh_<Name>")
        painted = Node("Col_Mesh_Stair", "MESH", "Cellar", faces=4, materials=1)
        self.assertProblem(cellar(Col_Mesh_Stair=painted), '"Col_Mesh_Stair"', "has a material")
        bent = Node("Col_Mesh_Stair", "MESH", "Cellar", faces=4, modifiers=1)
        self.assertProblem(cellar(Col_Mesh_Stair=bent), '"Col_Mesh_Stair"', "modifiers")
        deep = Node("Col_Mesh_Stair", "MESH", "Floor", faces=4)
        self.assertEqual(underground_core.room_errors(cellar(Col_Mesh_Stair=deep)), [])

    def test_a_light_is_a_point_light_named_light_with_a_power_a_reach_and_no_children(self):
        self.assertProblem(cellar(Light_Torch=lamp(light_type="SPOT")), '"Light_Torch"', "SPOT",
                           "an underground room holds point lights only")
        self.assertProblem(cellar(Light_Torch=lamp(reach=0.0)), '"Light_Torch"', "Custom Distance")
        self.assertProblem(cellar(Light_Torch=lamp(power=0.0)), '"Light_Torch"', "positive power")
        self.assertProblem(cellar(Lantern=lamp("Lantern")), '"Lantern"', "Light_<Name>")
        mesh = Node("Light_Glow", "MESH", "Cellar", faces=6, materials=1)
        self.assertProblem(cellar(Light_Glow=mesh), '"Light_Glow"', "MESH", "point light")
        flame = Node("Flame", "MESH", "Light_Torch", faces=6, materials=1)
        self.assertProblem(cellar(Flame=flame), '"Light_Torch"', "no children")
        hanging = lamp(parent="Floor")
        self.assertEqual(underground_core.room_errors(cellar(Light_Torch=hanging)), [])

    def test_at_most_three_lights_reach_a_drawn_mesh(self):
        three = {f"Light_{n}": lamp(f"Light_{n}", matrix=at(1.0 + n, 2.0, 1.0)) for n in range(3)}
        self.assertEqual(underground_core.room_errors(cellar(Light_Torch=None, **three)), [])
        four = dict(three, Light_3=lamp("Light_3", matrix=at(2.0, 1.0, 1.0)))
        self.assertProblem(cellar(Light_Torch=None, **four), '"Floor"', "4 lights", "Light_0, Light_1, Light_2, Light_3")
        # A light whose reach ends before the mesh's bounds does not reach it; one whose reach ends on
        # them does. The floor ends at x = 4.
        far = dict(three, Light_Far=lamp("Light_Far", matrix=at(9.0, 2.0, -0.05), reach=4.9))
        self.assertEqual(underground_core.room_errors(cellar(Light_Torch=None, **far)), [])
        touching = dict(three, Light_Far=lamp("Light_Far", matrix=at(9.0, 2.0, -0.05), reach=5.0))
        self.assertProblem(cellar(Light_Torch=None, **touching), '"Floor"', "Light_Far")

    def test_lights_and_meshes_are_placed_in_the_root_s_space_through_their_parents(self):
        three = {f"Light_{n}": lamp(f"Light_{n}", matrix=at(1.0 + n, 2.0, 1.0)) for n in range(3)}
        holder = Node("Sconces", "EMPTY", "Cellar", at(10.0, 0.0, 0.0))
        # 10 m east of the root, turned back 8 m west and 2 m north: over the floor.
        nested = lamp("Light_Nested", "Sconces", at(-8.0, 2.0, 1.0))
        self.assertProblem(cellar(Light_Torch=None, Sconces=holder, Light_Nested=nested, **three), '"Floor"', "Light_Nested")
        # The floor moved 20 m east is out of every light's reach; the wall is left out.
        moved = floor(matrix=at(20.0, 0.0, 0.0))
        self.assertEqual(underground_core.room_errors(cellar(Light_Torch=None, Wall_North=None, Col_Box_North=None,
                                                             Floor=moved, Sconces=holder, Light_Nested=nested, **three)), [])

    def test_collider_proxies_count_no_lights(self):
        four = {f"Light_{n}": lamp(f"Light_{n}", matrix=at(1.0 + n, 2.0, 1.0)) for n in range(4)}
        far_floor = floor(matrix=at(50.0, 0.0, 0.0))
        far_wall = wall(matrix=at(52.0, 4.0, turn=180.0))
        # The floor's box collider lies in the reach of all four lights.
        collider = Node("Col_Box_Floor", "MESH", "Cellar", at(2.0, 2.0, -0.05), faces=6,
                        vertices=box((-2.0, -2.0, -0.05), (2.0, 2.0, 0.05)), bounds=((-2.0, -2.0, -0.05), (2.0, 2.0, 0.05)))
        self.assertEqual(underground_core.room_errors(cellar(Light_Torch=None, Floor=far_floor, Wall_North=far_wall,
                                                             Col_Box_Floor=collider, **four)), [])

    def test_a_light_reaches_bounds_whose_closest_point_lies_within_its_reach(self):
        low, high = [0.0, 0.0, 0.0], [1.0, 1.0, 1.0]
        self.assertTrue(underground_core.reaches((0.5, 0.5, 0.5), 0.1, low, high))
        self.assertTrue(underground_core.reaches((2.0, 0.5, 0.5), 1.0, low, high))
        self.assertFalse(underground_core.reaches((2.0, 0.5, 0.5), 0.99, low, high))
        self.assertFalse(underground_core.reaches((2.0, 2.0, 0.5), 1.4, low, high))
        self.assertTrue(underground_core.reaches((2.0, 2.0, 0.5), 1.42, low, high))

    def test_only_collider_proxies_are_proxies(self):
        for name in ("Col_Box_Wall", "Col_Mesh_Stair"):
            with self.subTest(name=name):
                self.assertTrue(underground_core.is_proxy(name))
        for name in ("Wall_North", "Floor", "Light_Torch", "Collar"):
            with self.subTest(name=name):
                self.assertFalse(underground_core.is_proxy(name))


class UndergroundRoomManifestTests(unittest.TestCase):
    def test_every_underground_room_is_a_static_asset_with_one_root_exported_below_models_underground(self):
        # ArtPipelineCommon.ps1 marks an underground room by its folder art/Underground and refuses
        # another target.
        for path in sorted((REPOSITORY_ROOT / "art" / "Underground").glob("*/asset.json")):
            manifest = json.loads(path.read_text(encoding="utf-8"))
            with self.subTest(asset=path.parent.name):
                self.assertEqual(manifest["kind"], "static")
                self.assertEqual(len(manifest["rootObjects"]), 1)
                self.assertNotIn("socket", manifest)
                self.assertEqual(manifest["target"], f"src/Client/Assets/Art/Models/Underground/{path.parent.name}.fbx")

    def test_the_scripts_mark_an_underground_room_by_its_folder_and_pass_it_to_the_validation(self):
        common = (REPOSITORY_ROOT / "tools" / "art" / "ArtPipelineCommon.ps1").read_text(encoding="utf-8")
        self.assertIn('-ceq "Underground"', common)
        self.assertIn('"$script:ArtModelFolder/Underground/"', common)
        self.assertIn('@("--underground-room")', common)


class UndergroundRoomSheetTests(unittest.TestCase):
    def test_the_sheet_lights_a_room_as_the_client_lights_an_underground_place(self):
        # preview.py imports bpy, so its constants are read from its source.
        preview = (REPOSITORY_ROOT / "tools" / "art" / "blender" / "art_pipeline" / "preview.py").read_text(encoding="utf-8")
        client = (REPOSITORY_ROOT / "src" / "Client" / "Assets" / "Scripts" / "Gameplay" / "Places"
                  / "UndergroundEnvironment.cs").read_text(encoding="utf-8")

        def triple(source: str, pattern: str) -> tuple[float, ...]:
            match = re.search(pattern, source)
            self.assertIsNotNone(match, pattern)
            return tuple(float(value.rstrip("f")) for value in match.group(1).split(","))

        self.assertEqual(triple(preview, r"UNDERGROUND_AMBIENT_SRGB = \(([^)]*)\)"),
                         triple(client, r"Ambient = new Color\(([^)]*)\)"))
        self.assertEqual(triple(preview, r"UNDERGROUND_SUN_SRGB = \(([^)]*)\)"),
                         triple(client, r"SunColor = new Color\(([^)]*)\)"))
        intensity = re.search(r"SunIntensity = ([0-9.]+)f;", client)
        self.assertIsNotNone(intensity)
        self.assertIn(f"UNDERGROUND_SUN_STRENGTH = {intensity.group(1)} * math.pi", preview)


if __name__ == "__main__":
    unittest.main()
