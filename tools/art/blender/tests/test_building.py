"""The building rules of building_core.py on small hierarchies whose answer follows from the input, and
every asset.json below art/Buildings against how the PowerShell scripts mark a building. See Buildings
in docs/ART_PIPELINE.md."""

import json
import math
import pathlib
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from art_pipeline import building_core  # noqa: E402
from art_pipeline.building_core import Node  # noqa: E402
from blender_source import REPOSITORY_ROOT  # noqa: E402

BOX = tuple((x, y, z) for z in (-0.5, 0.5) for y in (-1.0, 1.0) for x in (-2.0, 2.0))
SQUARE = ((-5.0, -5.0, 0.0), (5.0, -5.0, 0.0), (5.0, 5.0, 0.0), (-5.0, 5.0, 0.0))


def at(x=0.0, y=0.0, z=0.0, turn=0.0, tilt=0.0):
    """A matrix that turns by `turn` degrees about Z, then tilts by `tilt` degrees about X, and moves."""
    c, s = math.cos(math.radians(turn)), math.sin(math.radians(turn))
    ct, st = math.cos(math.radians(tilt)), math.sin(math.radians(tilt))
    # Rz(turn) @ Rx(tilt)
    return ((c, -s * ct, s * st, x), (s, c * ct, -c * st, y), (0.0, st, ct, z), (0.0, 0.0, 0.0, 1.0))


def lamp(name="Light_Lantern", parent="Wall_0_North_Upper", light_type="POINT", power=500.0, reach=6.0):
    """A light node; by default a point light that hangs on the north wall's upper part."""
    return Node(name, "LIGHT", parent, at(1.0, 4.5, 2.0), light_type=light_type, power=power, reach=reach)


def keep(**changes):
    """A small valid building: two storeys, a footprint each, an outer wall with its upper part and a
    box collider, a partition, and a mesh collider. changes replaces or, with None, removes nodes."""
    nodes = {
        "Keep": Node("Keep", "EMPTY", None),
        "Storey_0_Ground": Node("Storey_0_Ground", "EMPTY", "Keep"),
        "Footprint_0": Node("Footprint_0", "MESH", "Storey_0_Ground", faces=1, vertices=SQUARE),
        "Wall_0_North": Node("Wall_0_North", "MESH", "Storey_0_Ground", at(0.0, 5.0), faces=6, materials=1),
        "Wall_0_North_Upper": Node("Wall_0_North_Upper", "MESH", "Wall_0_North", faces=6, materials=1),
        "Col_Box_Wall_0_North_01": Node("Col_Box_Wall_0_North_01", "MESH", "Wall_0_North_Upper", at(0.0, 4.7, 1.8), faces=6,
                                        vertices=BOX),
        "Partition_0_Hall": Node("Partition_0_Hall", "EMPTY", "Storey_0_Ground", at(1.0, 0.0, turn=45.0)),
        "Partition_0_Hall_Upper": Node("Partition_0_Hall_Upper", "EMPTY", "Partition_0_Hall"),
        "Col_Mesh_Hall": Node("Col_Mesh_Hall", "MESH", "Partition_0_Hall_Upper", faces=12),
        "Storey_1_Roof": Node("Storey_1_Roof", "EMPTY", "Keep", at(z=3.6)),
        "Footprint_1": Node("Footprint_1", "MESH", "Storey_1_Roof", faces=1, vertices=SQUARE),
        "Col_Box_Roof": Node("Col_Box_Roof", "MESH", "Storey_1_Roof", at(z=0.5, tilt=30.0), faces=6, vertices=BOX),
    }
    for name, node in changes.items():
        if node is None:
            nodes.pop(name)
        else:
            nodes[name] = node
    return list(nodes.values())


class BuildingRuleTests(unittest.TestCase):
    def assertProblem(self, nodes, *words):
        errors = building_core.building_errors(nodes)
        self.assertTrue(any(all(word in error for word in words) for error in errors), errors)

    def test_a_building_by_the_convention_has_no_problem(self):
        self.assertEqual(building_core.building_errors(keep()), [])

    def test_the_one_root_is_an_empty(self):
        self.assertProblem(keep(Keep=Node("Keep", "MESH", None, faces=1)), '"Keep"', "empty")
        self.assertProblem(keep() + [Node("Other", "EMPTY", None)], "one root object", "it has 2")

    def test_the_root_holds_only_the_storeys(self):
        self.assertProblem(keep(Banner=Node("Banner", "MESH", "Keep", faces=1)), '"Banner"', "only the storeys")

    def test_storeys_are_numbered_from_zero_without_gaps_and_at_least_two(self):
        renamed = keep(Storey_1_Roof=None, Footprint_1=None, Col_Box_Roof=None)
        self.assertProblem(renamed, "at least two storeys")
        gap = [Node("Storey_2_Roof", "EMPTY", "Keep", at(z=3.6)) if n.name == "Storey_1_Roof"
               else Node("Footprint_2", "MESH", "Storey_2_Roof", faces=1, vertices=SQUARE) if n.name == "Footprint_1"
               else Node(n.name, n.type, "Storey_2_Roof", n.matrix, n.faces, n.materials, n.modifiers, n.vertices)
               if n.parent == "Storey_1_Roof" else n for n in keep()]
        self.assertProblem(gap, "numbered [0, 2]")
        self.assertProblem(keep(Storey_01_Roof=Node("Storey_01_Roof", "EMPTY", "Keep", at(z=7.0))), '"Storey_01_Roof"',
                           "only the storeys")

    def test_each_storey_lies_above_the_one_below_without_a_turn(self):
        self.assertProblem(keep(Storey_1_Roof=Node("Storey_1_Roof", "EMPTY", "Keep", at(z=0.0))), "must lie above")
        self.assertProblem(keep(Storey_1_Roof=Node("Storey_1_Roof", "EMPTY", "Keep", at(z=3.6, turn=10.0))),
                           '"Storey_1_Roof"', "not be turned")
        self.assertProblem(keep(Storey_1_Roof=Node("Storey_1_Roof", "MESH", "Keep", at(z=3.6), faces=1, materials=1)),
                           '"Storey_1_Roof"', "empty")

    def test_every_storey_has_one_flat_footprint_with_faces(self):
        self.assertProblem(keep(Footprint_1=None), '"Storey_1_Roof"', "Footprint_1")
        self.assertProblem(keep(Footprint_1=Node("Footprint_1", "MESH", "Storey_1_Roof", vertices=SQUARE)), "with faces")
        tilted = SQUARE[:3] + ((-5.0, 5.0, 0.2),)
        self.assertProblem(keep(Footprint_1=Node("Footprint_1", "MESH", "Storey_1_Roof", faces=1, vertices=tilted)), "flat")
        raised = Node("Footprint_1", "MESH", "Storey_1_Roof", at(z=0.1), faces=1, vertices=SQUARE)
        self.assertProblem(keep(Footprint_1=raised), "flat")
        # A footprint of another storey, or one below a wall, is in the wrong place.
        self.assertProblem(keep(Footprint_1=Node("Footprint_1", "MESH", "Storey_0_Ground", faces=1, vertices=SQUARE)),
                           '"Footprint_1"', "direct child of storey n")

    def test_a_wall_is_a_direct_child_of_its_storey_turned_about_z_only(self):
        moved = Node("Wall_1_North", "MESH", "Storey_0_Ground", at(0.0, 5.0), faces=6, materials=1)
        upper = Node("Wall_1_North_Upper", "MESH", "Wall_1_North", faces=6, materials=1)
        box = Node("Col_Box_North", "MESH", "Wall_1_North_Upper", faces=6, vertices=BOX)
        self.assertProblem(keep(Wall_1_North=moved, Wall_1_North_Upper=upper, Col_Box_North=box), '"Wall_1_North"',
                           "direct child of storey 1")
        leaning = Node("Wall_0_North", "MESH", "Storey_0_Ground", at(0.0, 5.0, tilt=5.0), faces=6, materials=1)
        self.assertProblem(keep(Wall_0_North=leaning), '"Wall_0_North"', "about Z only")
        nested = Node("Wall_0_Trim", "MESH", "Wall_0_North_Upper", faces=6, materials=1)
        self.assertProblem(keep(Wall_0_Trim=nested), '"Wall_0_Trim"', "direct child of storey 0")

    def test_a_wall_has_one_upper_part_with_a_collider_below_it(self):
        self.assertProblem(keep(Wall_0_North_Upper=None, Col_Box_Wall_0_North_01=None), "Wall_0_North_Upper", "one direct child")
        self.assertProblem(keep(Col_Box_Wall_0_North_01=None), '"Wall_0_North"', "collider proxy below")
        # A collider deeper below the upper part counts, one beside it does not.
        prop = Node("Banner", "MESH", "Wall_0_North_Upper", faces=6, materials=1)
        deep = Node("Col_Box_Wall_0_North_01", "MESH", "Banner", faces=6, vertices=BOX)
        self.assertEqual(building_core.building_errors(keep(Banner=prop, Col_Box_Wall_0_North_01=deep)), [])
        beside = Node("Col_Box_Wall_0_North_01", "MESH", "Wall_0_North", faces=6, vertices=BOX)
        self.assertProblem(keep(Col_Box_Wall_0_North_01=beside), '"Wall_0_North"', "collider proxy below")
        # An upper part named like a wall stands only below its wall.
        loose = Node("Wall_0_North_Upper", "MESH", "Storey_0_Ground", faces=6, materials=1)
        self.assertProblem(keep(Wall_0_North_Upper=loose), '"Wall_0_North_Upper"', "must not end in _Upper")

    def test_a_box_collider_is_the_eight_corners_of_its_bounds(self):
        self.assertIsNone(building_core.box_corner_problem(BOX))
        self.assertIn("8", building_core.box_corner_problem(BOX[:7]))
        self.assertIn("off the corners", building_core.box_corner_problem(BOX[:7] + ((0.0, 0.0, 0.5),)))
        self.assertIn("one vertex on each corner", building_core.box_corner_problem(BOX[:7] + (BOX[0],)))
        self.assertIn("flat", building_core.box_corner_problem(tuple((x, y, 0.0) for x, y, z in BOX)))
        sheared = Node("Col_Box_Roof", "MESH", "Storey_1_Roof", faces=6,
                       vertices=BOX[:7] + ((2.5, 1.0, 0.5),))
        self.assertProblem(keep(Col_Box_Roof=sheared), '"Col_Box_Roof"', "off the corners")

    def test_a_mesh_collider_has_faces_and_every_proxy_lies_below_a_storey_without_a_material(self):
        self.assertProblem(keep(Col_Mesh_Hall=Node("Col_Mesh_Hall", "MESH", "Partition_0_Hall_Upper")), '"Col_Mesh_Hall"', "faces")
        self.assertProblem(keep(Col_Wedge=Node("Col_Wedge", "MESH", "Storey_0_Ground", faces=1)), '"Col_Wedge"',
                           "Col_Box_<Name> or Col_Mesh_<Name>")
        painted = Node("Col_Mesh_Hall", "MESH", "Partition_0_Hall_Upper", faces=12, materials=1)
        self.assertProblem(keep(Col_Mesh_Hall=painted), '"Col_Mesh_Hall"', "has a material")
        bent = Node("Col_Mesh_Hall", "MESH", "Partition_0_Hall_Upper", faces=12, modifiers=1)
        self.assertProblem(keep(Col_Mesh_Hall=bent), '"Col_Mesh_Hall"', "modifiers")
        painted_footprint = Node("Footprint_0", "MESH", "Storey_0_Ground", faces=1, materials=1, vertices=SQUARE)
        self.assertProblem(keep(Footprint_0=painted_footprint), '"Footprint_0"', "has a material")

    def test_only_footprints_and_collider_proxies_are_proxies(self):
        for name in ("Footprint_0", "Col_Box_Step01", "Col_Mesh_Floor"):
            with self.subTest(name=name):
                self.assertTrue(building_core.is_proxy(name))
        for name in ("Wall_0_North", "Ground_Floor", "Collar", "Footprints", "Light_Lantern"):
            with self.subTest(name=name):
                self.assertFalse(building_core.is_proxy(name))

    def test_a_review_sheet_leaves_out_only_a_building_s_proxies(self):
        for name in ("Footprint_0", "Col_Box_Step01", "Col_Mesh_Floor"):
            with self.subTest(name=name):
                self.assertFalse(building_core.drawn(name, building=True))
                self.assertTrue(building_core.drawn(name, building=False))
        for name in ("Keep", "Wall_0_North_Upper", "Light_Lantern", "Footprints"):
            with self.subTest(name=name):
                self.assertTrue(building_core.drawn(name, building=True))

    def test_a_point_light_may_hang_on_a_wall_or_stand_anywhere_below_a_storey(self):
        on_wall = lamp()
        in_room = lamp("Light_Table", "Storey_0_Ground")
        on_base = lamp("Light_Base", "Partition_0_Hall")
        self.assertEqual(building_core.building_errors(keep(Light_Lantern=on_wall, Light_Table=in_room, Light_Base=on_base)), [])

    def test_a_light_is_named_light_and_an_object_named_so_is_a_light(self):
        self.assertProblem(keep(Lantern=lamp("Lantern")), '"Lantern"', "Light_<Name>")
        self.assertProblem(keep(Light_=lamp("Light_")), '"Light_"', "Light_<Name>")
        mesh = Node("Light_Lantern", "MESH", "Wall_0_North_Upper", faces=6, materials=1)
        self.assertProblem(keep(Light_Lantern=mesh), '"Light_Lantern"', "MESH", "point light")

    def test_a_light_is_a_point_light_with_a_power_and_a_reach(self):
        self.assertProblem(keep(Light_Lantern=lamp(light_type="SPOT")), '"Light_Lantern"', "SPOT", "point lights only")
        self.assertProblem(keep(Light_Lantern=lamp(reach=0.0)), '"Light_Lantern"', "Custom Distance")
        self.assertProblem(keep(Light_Lantern=lamp(power=0.0)), '"Light_Lantern"', "positive power")

    def test_a_light_lies_below_a_storey_and_has_no_children(self):
        self.assertProblem(keep(Light_Lantern=lamp(parent="Keep")), '"Light_Lantern"', "below a storey")
        child = Node("Lantern_Glass", "MESH", "Light_Lantern", faces=6, materials=1)
        self.assertProblem(keep(Light_Lantern=lamp(), Lantern_Glass=child), '"Light_Lantern"', "no children")

    def test_a_storey_holds_at_most_four_lights_wherever_they_hang(self):
        four = {f"Light_{n}": lamp(f"Light_{n}", parent) for n, parent in
                (("A", "Storey_0_Ground"), ("B", "Wall_0_North_Upper"), ("C", "Partition_0_Hall_Upper"), ("D", "Partition_0_Hall"))}
        self.assertEqual(building_core.building_errors(keep(**four)), [])
        self.assertProblem(keep(**four, Light_E=lamp("Light_E", "Storey_0_Ground")), '"Storey_0_Ground"', "5 lights", "at most 4")
        # Four more on the storey above are that storey's own.
        above = {f"Light_Up{n}": lamp(f"Light_Up{n}", "Storey_1_Roof") for n in range(4)}
        self.assertEqual(building_core.building_errors(keep(**four, **above)), [])


class BuildingManifestTests(unittest.TestCase):
    def test_every_building_is_a_static_asset_with_one_root_exported_below_models_buildings(self):
        # ArtPipelineCommon.ps1 marks a building by its folder art/Buildings and refuses another target.
        for path in sorted((REPOSITORY_ROOT / "art" / "Buildings").glob("*/asset.json")):
            manifest = json.loads(path.read_text(encoding="utf-8"))
            with self.subTest(asset=path.parent.name):
                self.assertEqual(manifest["kind"], "static")
                self.assertEqual(len(manifest["rootObjects"]), 1)
                self.assertNotIn("socket", manifest)
                self.assertEqual(manifest["target"], f"src/Client/Assets/Art/Models/Buildings/{path.parent.name}.fbx")

    def test_the_scripts_mark_a_building_by_its_folder_and_pass_it_to_the_validation(self):
        common = (REPOSITORY_ROOT / "tools" / "art" / "ArtPipelineCommon.ps1").read_text(encoding="utf-8")
        self.assertIn('-ceq "Buildings"', common)
        self.assertIn('"$script:ArtModelFolder/Buildings/"', common)
        self.assertIn('@("--building")', common)


if __name__ == "__main__":
    unittest.main()
