"""The rules of an underground room of underground_core.py on small hierarchies whose answer follows from
the input, every asset.json below art/Underground against how the PowerShell scripts mark an
underground room, and the light of a room's review sheet against the client's. See Underground Rooms
in docs/ART_PIPELINE.md."""

import json
import pathlib
import re
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from art_pipeline import underground_core  # noqa: E402
from art_pipeline.building_core import Node  # noqa: E402
from blender_source import REPOSITORY_ROOT  # noqa: E402


def at(x=0.0, y=0.0, z=0.0):
    """A matrix that moves without turning."""
    return ((1.0, 0.0, 0.0, x), (0.0, 1.0, 0.0, y), (0.0, 0.0, 1.0, z), (0.0, 0.0, 0.0, 1.0))


def box(low, high):
    """The eight corners of a box from its low and high corners."""
    return tuple((x, y, z) for z in (low[2], high[2]) for y in (low[1], high[1]) for x in (low[0], high[0]))


def lamp(name="Light_Torch", parent="Room", matrix=None, light_type="POINT", power=100.0, reach=3.0):
    """A light node; by default a point light in the room above the floor."""
    return Node(name, "LIGHT", parent, matrix if matrix is not None else at(2.0, 3.5, 2.0),
                light_type=light_type, power=power, reach=reach)


def floor(name="Floor", matrix=None):
    """A drawn floor of 4 by 4 m below the room, its top at 0."""
    return Node(name, "MESH", "Room", matrix if matrix is not None else at(), faces=1, materials=1,
                bounds=((0.0, 0.0, -0.1), (4.0, 4.0, 0.0)))


# The floor's box collider: 4 by 4 m and 0.1 m thick, its top at 0.
FLOOR_BOX = box((-2.0, -2.0, -0.05), (2.0, 2.0, 0.05))


def room(**changes):
    """A small valid room: a floor with a box collider, a mesh collider for a stair, and a torch.
    changes replaces or, with None, removes nodes."""
    nodes = {
        "Room": Node("Room", "EMPTY", None),
        "Floor": floor(),
        "Col_Box_Floor": Node("Col_Box_Floor", "MESH", "Room", at(2.0, 2.0, -0.05), faces=6, vertices=FLOOR_BOX),
        "Col_Mesh_Stair": Node("Col_Mesh_Stair", "MESH", "Room", faces=4),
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
        self.assertEqual(underground_core.room_errors(room()), [])

    def test_the_one_root_is_an_empty(self):
        self.assertProblem(room(Room=Node("Room", "MESH", None, faces=1)), '"Room"', "empty")
        self.assertProblem(room() + [Node("Other", "EMPTY", None)], "one root object", "it has 2")

    def test_the_names_of_the_building_convention_are_errors(self):
        for name in ("Storey_0_Ground", "Footprint_0", "Partition_Hall", "Ledge_Upper"):
            with self.subTest(name=name):
                self.assertProblem(room(**{name: Node(name, "EMPTY", "Room")}), f'"{name}"', "building convention")

    def test_collider_proxies_follow_the_building_rules_anywhere_below_the_root(self):
        seven = Node("Col_Box_Floor", "MESH", "Room", at(2.0, 2.0, -0.05), faces=6, vertices=FLOOR_BOX[:7])
        self.assertProblem(room(Col_Box_Floor=seven), '"Col_Box_Floor"', "8")
        self.assertProblem(room(Col_Mesh_Stair=Node("Col_Mesh_Stair", "MESH", "Room")), '"Col_Mesh_Stair"', "faces")
        self.assertProblem(room(Col_Wedge=Node("Col_Wedge", "MESH", "Room", faces=1)), '"Col_Wedge"',
                           "Col_Box_<Name> or Col_Mesh_<Name>")
        painted = Node("Col_Mesh_Stair", "MESH", "Room", faces=4, materials=1)
        self.assertProblem(room(Col_Mesh_Stair=painted), '"Col_Mesh_Stair"', "has a material")
        bent = Node("Col_Mesh_Stair", "MESH", "Room", faces=4, modifiers=1)
        self.assertProblem(room(Col_Mesh_Stair=bent), '"Col_Mesh_Stair"', "modifiers")
        deep = Node("Col_Mesh_Stair", "MESH", "Floor", faces=4)
        self.assertEqual(underground_core.room_errors(room(Col_Mesh_Stair=deep)), [])

    def test_a_light_is_a_point_light_named_light_with_a_power_a_reach_and_no_children(self):
        self.assertProblem(room(Light_Torch=lamp(light_type="SPOT")), '"Light_Torch"', "SPOT",
                           "an underground room holds point lights only")
        self.assertProblem(room(Light_Torch=lamp(reach=0.0)), '"Light_Torch"', "Custom Distance")
        self.assertProblem(room(Light_Torch=lamp(power=0.0)), '"Light_Torch"', "positive power")
        self.assertProblem(room(Lantern=lamp("Lantern")), '"Lantern"', "Light_<Name>")
        mesh = Node("Light_Glow", "MESH", "Room", faces=6, materials=1)
        self.assertProblem(room(Light_Glow=mesh), '"Light_Glow"', "MESH", "point light")
        flame = Node("Flame", "MESH", "Light_Torch", faces=6, materials=1)
        self.assertProblem(room(Flame=flame), '"Light_Torch"', "no children")
        hanging = lamp(parent="Floor")
        self.assertEqual(underground_core.room_errors(room(Light_Torch=hanging)), [])

    def test_at_most_three_lights_reach_a_drawn_mesh(self):
        three = {f"Light_{n}": lamp(f"Light_{n}", matrix=at(1.0 + n, 2.0, 1.0)) for n in range(3)}
        self.assertEqual(underground_core.room_errors(room(Light_Torch=None, **three)), [])
        four = dict(three, Light_3=lamp("Light_3", matrix=at(2.0, 1.0, 1.0)))
        self.assertProblem(room(Light_Torch=None, **four), '"Floor"', "4 lights", "Light_0, Light_1, Light_2, Light_3")
        # A light whose reach ends before the mesh's bounds does not reach it; one whose reach ends on
        # them does. The floor ends at x = 4.
        far = dict(three, Light_Far=lamp("Light_Far", matrix=at(9.0, 2.0, -0.05), reach=4.9))
        self.assertEqual(underground_core.room_errors(room(Light_Torch=None, **far)), [])
        touching = dict(three, Light_Far=lamp("Light_Far", matrix=at(9.0, 2.0, -0.05), reach=5.0))
        self.assertProblem(room(Light_Torch=None, **touching), '"Floor"', "Light_Far")

    def test_lights_and_meshes_are_placed_in_the_root_s_space_through_their_parents(self):
        three = {f"Light_{n}": lamp(f"Light_{n}", matrix=at(1.0 + n, 2.0, 1.0)) for n in range(3)}
        holder = Node("Sconces", "EMPTY", "Room", at(10.0, 0.0, 0.0))
        # 10 m east of the root, turned back 8 m west and 2 m north: over the floor.
        nested = lamp("Light_Nested", "Sconces", at(-8.0, 2.0, 1.0))
        self.assertProblem(room(Light_Torch=None, Sconces=holder, Light_Nested=nested, **three), '"Floor"', "Light_Nested")
        # The floor moved 20 m east is out of every light's reach.
        moved = floor(matrix=at(20.0, 0.0, 0.0))
        self.assertEqual(underground_core.room_errors(room(Light_Torch=None, Floor=moved, Sconces=holder,
                                                           Light_Nested=nested, **three)), [])

    def test_collider_proxies_count_no_lights(self):
        four = {f"Light_{n}": lamp(f"Light_{n}", matrix=at(1.0 + n, 2.0, 1.0)) for n in range(4)}
        far_floor = floor(matrix=at(50.0, 0.0, 0.0))
        # The floor's box collider lies in the reach of all four lights.
        collider = Node("Col_Box_Floor", "MESH", "Room", at(2.0, 2.0, -0.05), faces=6,
                        vertices=FLOOR_BOX, bounds=((-2.0, -2.0, -0.05), (2.0, 2.0, 0.05)))
        self.assertEqual(underground_core.room_errors(room(Light_Torch=None, Floor=far_floor, Col_Box_Floor=collider,
                                                           **four)), [])

    def test_a_light_reaches_bounds_whose_closest_point_lies_within_its_reach(self):
        low, high = [0.0, 0.0, 0.0], [1.0, 1.0, 1.0]
        self.assertTrue(underground_core.reaches((0.5, 0.5, 0.5), 0.1, low, high))
        self.assertTrue(underground_core.reaches((2.0, 0.5, 0.5), 1.0, low, high))
        self.assertFalse(underground_core.reaches((2.0, 0.5, 0.5), 0.99, low, high))
        self.assertFalse(underground_core.reaches((2.0, 2.0, 0.5), 1.4, low, high))
        self.assertTrue(underground_core.reaches((2.0, 2.0, 0.5), 1.42, low, high))

    def test_only_collider_proxies_are_proxies(self):
        for name in ("Col_Box_Floor", "Col_Mesh_Stair"):
            with self.subTest(name=name):
                self.assertTrue(underground_core.is_proxy(name))
        for name in ("Rock_North", "Floor", "Light_Torch", "Collar"):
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
