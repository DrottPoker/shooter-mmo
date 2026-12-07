"""The rules of an underground kit of underground_kit_core.py on small hierarchies whose answer follows from
the input, and every asset.json below art/UndergroundKits against how the PowerShell scripts mark an
underground kit. See Underground Kits in docs/ART_PIPELINE.md."""

import json
import math
import pathlib
import sys
import unittest

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))

from art_pipeline import underground_kit_core  # noqa: E402
from art_pipeline.building_core import Node  # noqa: E402
from blender_source import REPOSITORY_ROOT  # noqa: E402


def at(x=0.0, y=0.0, z=0.0, turn=0.0, tilt=0.0, scale=1.0):
    """A matrix that scales, turns by `turn` degrees about Z, then tilts by `tilt` degrees about X, and moves."""
    c, s = math.cos(math.radians(turn)), math.sin(math.radians(turn))
    ct, st = math.cos(math.radians(tilt)), math.sin(math.radians(tilt))
    return ((c * scale, -s * ct * scale, s * st * scale, x), (s * scale, c * ct * scale, -c * st * scale, y),
            (0.0, st * scale, ct * scale, z), (0.0, 0.0, 0.0, 1.0))


def box(low, high):
    """The eight corners of a box from its low and high corners."""
    return tuple((x, y, z) for z in (low[2], high[2]) for y in (low[1], high[1]) for x in (low[0], high[0]))


def mesh(name, parent, matrix=None):
    return Node(name, "MESH", parent, matrix if matrix is not None else at(), faces=6, materials=1)


def collider(name, parent, matrix=None):
    return Node(name, "MESH", parent, matrix if matrix is not None else at(0.0, -0.2, 1.25), faces=6,
                vertices=box((-1.0, -0.2, -1.25), (1.0, 0.2, 1.25)))


def lamp(name, parent, light_type="POINT", power=300.0, reach=7.0):
    return Node(name, "LIGHT", parent, at(0.0, 0.0, 1.9), light_type=light_type, power=power, reach=reach)


def kit(**changes):
    """A small valid kit: a piece of the outer wall with its base, its cut part, its box, and its
    marker; a pillar; an arch, a cut part without a base; a barrel with a box; and a torch with its
    light. changes replaces or, with None, removes nodes."""
    nodes = {
        "Wall": Node("Wall", "EMPTY", None),
        "Wall_Base": mesh("Wall_Base", "Wall"),
        "Wall_Upper": mesh("Wall_Upper", "Wall"),
        "Col_Box_Wall": collider("Col_Box_Wall", "Wall_Upper"),
        "Outside_Wall": Node("Outside_Wall", "EMPTY", "Wall", at(0.0, -0.4, 0.0, turn=180.0)),
        "Pillar": Node("Pillar", "EMPTY", None),
        "Pillar_Base": mesh("Pillar_Base", "Pillar"),
        "Pillar_Upper": mesh("Pillar_Upper", "Pillar"),
        "Col_Box_Pillar": collider("Col_Box_Pillar", "Pillar_Upper"),
        "Arch": Node("Arch", "EMPTY", None),
        "Arch_Upper": mesh("Arch_Upper", "Arch"),
        "Col_Box_Arch": collider("Col_Box_Arch", "Arch_Upper"),
        "Barrels": Node("Barrels", "EMPTY", None),
        "Barrels_Staves": mesh("Barrels_Staves", "Barrels"),
        "Col_Box_Barrels_01": collider("Col_Box_Barrels_01", "Barrels_Staves"),
        "Col_Mesh_Barrels_Lid": Node("Col_Mesh_Barrels_Lid", "MESH", "Barrels", faces=4),
        "Torch": Node("Torch", "EMPTY", None),
        "Torch_Stand": mesh("Torch_Stand", "Torch"),
        "Light_Torch": lamp("Light_Torch", "Torch_Stand"),
    }
    for name, node in changes.items():
        if node is None:
            nodes.pop(name)
        else:
            nodes[name] = node
    return list(nodes.values())


class UndergroundKitRuleTests(unittest.TestCase):
    def assertProblem(self, nodes, *words, triangles=None):
        errors = underground_kit_core.kit_errors(nodes, triangles)
        self.assertTrue(any(all(word in error for word in words) for error in errors), errors)

    def assertValid(self, nodes, triangles=None):
        self.assertEqual(underground_kit_core.kit_errors(nodes, triangles), [])

    def test_a_kit_by_the_convention_has_no_problem(self):
        self.assertValid(kit())

    # Rule 1: one or more roots, each an empty with the identity transform and a name of letters and
    # digits from a capital.
    def test_a_kit_has_root_objects(self):
        self.assertProblem([], "one or more root objects")

    def test_a_piece_is_an_empty_at_the_origin_named_with_letters_and_digits_from_a_capital(self):
        self.assertProblem(kit(Torch=Node("Torch", "MESH", None, faces=6, materials=1)), '"Torch"', "empty")
        self.assertProblem(kit(Torch=Node("Torch", "EMPTY", None, at(2.0, 0.0, 0.0))), '"Torch"', "origin")
        self.assertProblem(kit(Torch=Node("Torch", "EMPTY", None, at(turn=90.0))), '"Torch"', "not turned")
        self.assertProblem(kit(Torch=Node("Torch", "EMPTY", None, at(scale=2.0))), '"Torch"', "not scaled")
        for name in ("torch", "Torch_Tall", "2Torch"):
            with self.subTest(name=name):
                self.assertProblem(kit() + [Node(name, "EMPTY", None)], f'"{name}"', "letters and digits")
        self.assertValid(kit() + [Node("Stair05", "EMPTY", None)])

    # Rule 2: every object below a root carries its piece's name.
    def test_every_object_below_a_piece_carries_its_name(self):
        self.assertProblem(kit(Lantern=mesh("Lantern", "Torch")), '"Lantern"', 'piece "Torch"', "Torch_<Part>")
        self.assertProblem(kit(Pillar_Cap=mesh("Pillar_Cap", "Torch")), '"Pillar_Cap"', 'piece "Torch"')
        self.assertProblem(kit(Col_Box_Barrel=collider("Col_Box_Barrel", "Barrels_Staves")), '"Col_Box_Barrel"',
                           "Col_Box_Barrels")
        self.assertProblem(kit(Light_Torch=lamp("Light_Lamp", "Torch_Stand")), '"Light_Lamp"', "Light_Torch")
        self.assertProblem(kit(Outside_Wall=None, Outside_Pillar=Node("Outside_Pillar", "EMPTY", "Wall",
                                                                       at(0.0, -0.4, 0.0, turn=180.0))),
                           '"Outside_Pillar"', "Outside_Wall")
        self.assertProblem(kit(Outside_Wall=Node("Outside_Wall_North", "EMPTY", "Wall")), '"Outside_Wall_North"',
                           "exactly Outside_Wall")

    def test_a_name_of_the_piece_wallb_is_never_a_name_of_the_piece_wall(self):
        self.assertProblem(kit(Col_Box_Wall=collider("Col_Box_WallB", "Wall_Upper")), '"Col_Box_WallB"',
                           'piece "Wall"')
        self.assertProblem(kit(WallB_Trim=mesh("WallB_Trim", "Wall")), '"WallB_Trim"', 'piece "Wall"')
        self.assertProblem(kit(Light_Torch=lamp("Light_TorchB", "Torch_Stand")), '"Light_TorchB"', 'piece "Torch"')
        wall_b = [Node("WallB", "EMPTY", None), mesh("WallB_Upper", "WallB"), collider("Col_Box_WallB", "WallB_Upper")]
        self.assertValid(kit() + wall_b)

    def test_a_name_may_carry_a_tail_after_its_piece_s_name(self):
        tails = {"Col_Box_Barrels_02": collider("Col_Box_Barrels_02", "Barrels"),
                 "Col_Mesh_Barrels_Step_01": Node("Col_Mesh_Barrels_Step_01", "MESH", "Barrels", faces=4),
                 "Barrels_Hoops_Iron": mesh("Barrels_Hoops_Iron", "Barrels_Staves")}
        self.assertValid(kit(**tails))
        self.assertValid(kit(Light_Torch=lamp("Light_Torch_Flame", "Torch_Stand")))
        self.assertProblem(kit(Col_Box_Barrels_01=collider("Col_Box_Barrels_", "Barrels")), '"Col_Box_Barrels_"')

    def test_the_names_of_buildings_and_rooms_are_a_piece_s_own_names_below_a_piece_of_that_name(self):
        # Rule 2 keeps them out of every other piece, so a kit has no rule of its own about them.
        self.assertValid(kit())
        self.assertProblem(kit(Wall_North=mesh("Wall_North", "Pillar")), '"Wall_North"', 'piece "Pillar"')
        self.assertProblem(kit(Storey_0_Ground=Node("Storey_0_Ground", "EMPTY", "Pillar")), '"Storey_0_Ground"',
                           'piece "Pillar"')
        partition = [Node("Partition", "EMPTY", None), mesh("Partition_Base", "Partition"),
                     mesh("Partition_Upper", "Partition"), collider("Col_Box_Partition", "Partition_Upper")]
        self.assertValid(kit() + partition)

    # Rule 3: the base and the cut part.
    def test_the_base_and_the_cut_part_are_meshes_and_direct_children_at_the_piece_s_origin(self):
        self.assertProblem(kit(Wall_Upper=Node("Wall_Upper", "EMPTY", "Wall")), '"Wall_Upper"', "must be a mesh")
        self.assertProblem(kit(Wall_Base=mesh("Wall_Base", "Wall_Upper")), '"Wall_Base"', "direct child")
        self.assertProblem(kit(Wall_Base=mesh("Wall_Base", "Wall", at(0.0, 0.0, 0.3))), '"Wall_Base"', "origin")
        self.assertProblem(kit(Wall_Upper=mesh("Wall_Upper", "Wall", at(turn=90.0))), '"Wall_Upper"', "not turned")

    def test_a_piece_has_at_most_one_base_and_one_cut_part(self):
        twice = kit() + [mesh("Wall_Upper", "Wall")]
        self.assertProblem(twice, '"Wall"', "2 objects Wall_Upper", "at most one")

    def test_a_base_needs_a_cut_part_and_a_cut_part_no_base(self):
        self.assertProblem(kit(Pillar_Upper=None, Col_Box_Pillar=collider("Col_Box_Pillar", "Pillar_Base")),
                           '"Pillar"', "Pillar_Base", "no Pillar_Upper")
        self.assertValid(kit())

    # Rule 4: below the cut part a box and no light.
    def test_a_cut_part_has_a_box_below_it_at_any_depth(self):
        self.assertProblem(kit(Col_Box_Arch=None), '"Arch_Upper"', "box collider")
        mesh_only = Node("Col_Mesh_Arch", "MESH", "Arch_Upper", faces=4)
        self.assertProblem(kit(Col_Box_Arch=None, Col_Mesh_Arch=mesh_only), '"Arch_Upper"', "box collider")
        deep = kit(Arch_Keystone=mesh("Arch_Keystone", "Arch_Upper"), Col_Box_Arch=collider("Col_Box_Arch", "Arch_Keystone"))
        self.assertValid(deep)

    def test_no_light_hangs_below_a_cut_part(self):
        torch = [Node("Lamp", "EMPTY", None), mesh("Lamp_Base", "Lamp"), mesh("Lamp_Upper", "Lamp"),
                 collider("Col_Box_Lamp", "Lamp_Upper"), mesh("Lamp_Bracket", "Lamp_Upper"), lamp("Light_Lamp", "Lamp_Bracket")]
        self.assertProblem(kit() + torch, '"Light_Lamp"', '"Lamp_Upper"', "never hangs")
        on_base = torch[:4] + [lamp("Light_Lamp", "Lamp_Base")]
        self.assertValid(kit() + on_base)

    # Rule 5: the marker of a piece of the outer wall.
    def test_the_marker_is_an_empty_and_a_direct_child_without_children(self):
        self.assertProblem(kit(Outside_Wall=Node("Outside_Wall", "MESH", "Wall", faces=1, materials=1)),
                           '"Outside_Wall"', "empty")
        self.assertProblem(kit(Outside_Wall=Node("Outside_Wall", "EMPTY", "Wall_Upper")), '"Outside_Wall"', "direct child")
        self.assertProblem(kit(Wall_Mark=Node("Wall_Mark", "EMPTY", "Outside_Wall")), '"Outside_Wall"', "no children")

    def test_the_marker_is_turned_about_z_only_and_not_scaled(self):
        for turn in (0.0, 90.0, 180.0, 33.0):
            with self.subTest(turn=turn):
                self.assertValid(kit(Outside_Wall=Node("Outside_Wall", "EMPTY", "Wall", at(0.0, -0.4, 0.0, turn=turn))))
        self.assertProblem(kit(Outside_Wall=Node("Outside_Wall", "EMPTY", "Wall", at(0.0, -0.4, 0.0, turn=180.0, tilt=10.0))),
                           '"Outside_Wall"', "about Z only")
        self.assertProblem(kit(Outside_Wall=Node("Outside_Wall", "EMPTY", "Wall", at(0.0, -0.4, 0.0, scale=2.0))),
                           '"Outside_Wall"', "not scaled")

    def test_the_marker_needs_a_base_and_a_cut_part(self):
        marker = Node("Outside_Arch", "EMPTY", "Arch", at(0.0, -0.4, 0.0, turn=180.0))
        self.assertProblem(kit(Outside_Arch=marker), '"Outside_Arch"', "Arch_Base", "Arch_Upper")
        self.assertProblem(kit(Outside_Wall=None, Outside_Torch=Node("Outside_Torch", "EMPTY", "Torch")), '"Outside_Torch"',
                           "Torch_Base")

    # Rule 6: one light per piece.
    def test_a_piece_holds_at_most_one_light(self):
        second = lamp("Light_Torch_Second", "Torch")
        self.assertProblem(kit(Light_Torch_Second=second), '"Torch"', "2 lights", "Light_Torch, Light_Torch_Second")

    # Rule 7: the drawn triangles of a piece.
    def test_a_piece_draws_at_most_its_triangles_and_collider_proxies_count_none(self):
        self.assertEqual(underground_kit_core.MAX_PIECE_TRIANGLES, 1500)
        self.assertValid(kit(), {"Barrels_Staves": 1500, "Col_Box_Barrels_01": 12, "Col_Mesh_Barrels_Lid": 400})
        self.assertValid(kit(), {"Wall_Base": 700, "Wall_Upper": 800, "Col_Box_Wall": 12})
        self.assertProblem(kit(), '"Wall"', "1501 triangles", "at most 1500",
                           triangles={"Wall_Base": 700, "Wall_Upper": 801})
        # Every piece counts its own.
        self.assertValid(kit(), {"Wall_Base": 1000, "Pillar_Base": 1000, "Arch_Upper": 1000})

    # Rule 8: collider proxies and lights follow the building rules.
    def test_collider_proxies_follow_the_building_rules(self):
        self.assertProblem(kit(Col_Box_Pillar=Node("Col_Box_Pillar", "MESH", "Pillar_Upper", faces=5,
                                                   vertices=box((0, 0, 0), (1, 1, 1))[:7])), '"Col_Box_Pillar"', "8")
        self.assertProblem(kit(Col_Mesh_Barrels_Lid=Node("Col_Mesh_Barrels_Lid", "MESH", "Barrels")), '"Col_Mesh_Barrels_Lid"',
                           "faces")
        self.assertProblem(kit(Col_Wedge_Barrels=Node("Col_Wedge_Barrels", "MESH", "Barrels", faces=1)), '"Col_Wedge_Barrels"',
                           "Col_Box_<Name> or Col_Mesh_<Name>")
        painted = Node("Col_Mesh_Barrels_Lid", "MESH", "Barrels", faces=4, materials=1)
        self.assertProblem(kit(Col_Mesh_Barrels_Lid=painted), '"Col_Mesh_Barrels_Lid"', "has a material")
        bent = Node("Col_Mesh_Barrels_Lid", "MESH", "Barrels", faces=4, modifiers=1)
        self.assertProblem(kit(Col_Mesh_Barrels_Lid=bent), '"Col_Mesh_Barrels_Lid"', "modifiers")

    def test_a_light_is_a_point_light_with_a_power_a_reach_and_no_children(self):
        self.assertProblem(kit(Light_Torch=lamp("Light_Torch", "Torch_Stand", light_type="SPOT")), '"Light_Torch"', "SPOT",
                           "an underground kit holds point lights only")
        self.assertProblem(kit(Light_Torch=lamp("Light_Torch", "Torch_Stand", reach=0.0)), '"Light_Torch"', "Custom Distance")
        self.assertProblem(kit(Light_Torch=lamp("Light_Torch", "Torch_Stand", power=0.0)), '"Light_Torch"', "positive power")
        self.assertProblem(kit(Light_Torch=Node("Light_Torch", "MESH", "Torch", faces=6, materials=1)), '"Light_Torch"',
                           "point light")
        self.assertProblem(kit(Torch_Flame=mesh("Torch_Flame", "Light_Torch")), '"Light_Torch"', "no children")

    def test_only_collider_proxies_are_proxies(self):
        for name in ("Col_Box_Wall", "Col_Mesh_Stair_Ramp"):
            with self.subTest(name=name):
                self.assertTrue(underground_kit_core.is_proxy(name))
        for name in ("Wall_Upper", "Outside_Wall", "Light_Torch", "Collar"):
            with self.subTest(name=name):
                self.assertFalse(underground_kit_core.is_proxy(name))


class UndergroundKitManifestTests(unittest.TestCase):
    def test_every_underground_kit_is_a_static_asset_exported_below_models_underground_kits(self):
        # ArtPipelineCommon.ps1 marks an underground kit by its folder art/UndergroundKits and refuses
        # another target.
        for path in sorted((REPOSITORY_ROOT / "art" / "UndergroundKits").glob("*/asset.json")):
            manifest = json.loads(path.read_text(encoding="utf-8"))
            with self.subTest(asset=path.parent.name):
                self.assertEqual(manifest["kind"], "static")
                self.assertGreaterEqual(len(manifest["rootObjects"]), 1)
                self.assertNotIn("socket", manifest)
                self.assertEqual(manifest["target"], f"src/Client/Assets/Art/Models/UndergroundKits/{path.parent.name}.fbx")

    def test_the_scripts_mark_an_underground_kit_by_its_folder_and_pass_it_to_the_validation(self):
        common = (REPOSITORY_ROOT / "tools" / "art" / "ArtPipelineCommon.ps1").read_text(encoding="utf-8")
        self.assertIn('-ceq "UndergroundKits"', common)
        self.assertIn('"$script:ArtModelFolder/UndergroundKits/"', common)
        self.assertIn('@("--underground-kit")', common)
        self.assertIn("UndergroundKit = $undergroundKit", common)


if __name__ == "__main__":
    unittest.main()
