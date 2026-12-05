using System;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // The development World builders' wall helpers: a cut wall is a base that stays and an Upper
    // group that the cut hides, with gaps at its doorways and lintels above them. An outer wall
    // faces out through its outer face; a partition has no face. OpenBuilding gives every storey
    // the building's outline as its footprint.
    public sealed class CutawayWallBuilderTests
    {
        private const float Tolerance = 0.0001f;

        private GameObject building;
        private Transform storey;
        private Material material;

        [SetUp]
        public void SetUp()
        {
            material = new Material(Shader.Find(CutawayTestBuilding.LitShaderName));
            building = new GameObject("Building");
            storey = new GameObject("GroundStorey").transform;
            storey.SetParent(building.transform, false);
        }

        [TearDown]
        public void TearDown()
        {
            UnityEngine.Object.DestroyImmediate(building);
            UnityEngine.Object.DestroyImmediate(material);
        }

        [Test]
        public void AWallWithADoorwayHasABaseAnUpperPartAGapAndALintel()
        {
            var wall = DevelopmentWorldBuilder.OuterCutawayWall(
                storey,
                "EastWall",
                new Vector2(5.85f, -3.7f),
                new Vector2(5.85f, 3.7f),
                0f,
                3.05f,
                0.3f,
                material,
                Vector3.right,
                new CutawayDoorway(-2.3f, -0.7f, 2.3f));

            var group = storey.Find("EastWall");
            Assert.That(group, Is.Not.Null);
            Assert.That(Names(group), Is.EquivalentTo(new[] { "Base01", "Upper", "Base02" }));
            var upper = group.Find("Upper");
            Assert.That(Names(upper), Is.EquivalentTo(new[] { "Wall01", "Lintel01", "Wall02" }));

            AssertBox(group.Find("Base01"), new Vector3(5.7f, 0f, -3.7f), new Vector3(6f, 0.3f, -2.3f));
            AssertBox(group.Find("Base02"), new Vector3(5.7f, 0f, -0.7f), new Vector3(6f, 0.3f, 3.7f));
            AssertBox(upper.Find("Wall01"), new Vector3(5.7f, 0.3f, -3.7f), new Vector3(6f, 3.05f, -2.3f));
            AssertBox(upper.Find("Wall02"), new Vector3(5.7f, 0.3f, -0.7f), new Vector3(6f, 3.05f, 3.7f));
            AssertBox(upper.Find("Lintel01"), new Vector3(5.7f, 2.3f, -2.3f), new Vector3(6f, 3.05f, -0.7f));

            // Nothing stands in the doorway below the lintel, also not the base.
            foreach (var box in group.GetComponentsInChildren<BoxCollider>(true))
            {
                Assert.That(Contains(box.transform, new Vector3(5.85f, 0.15f, -1.5f)), Is.False, box.name);
                Assert.That(Contains(box.transform, new Vector3(5.85f, 2.2f, -1.5f)), Is.False, box.name);
            }

            Assert.That(wall.CutRoot, Is.SameAs(upper));
            Assert.That(wall.Exterior, Is.True);
            Assert.That(Vector3.Distance(wall.OutsidePoint, new Vector3(6f, 0f, 0f)), Is.LessThan(Tolerance), "on the outer face");
            Assert.That(wall.OutwardNormal, Is.EqualTo(Vector3.right));
        }

        [Test]
        public void EveryBoxCollidesAndDrawsWithTheMaterial()
        {
            var partition = DevelopmentWorldBuilder.CutawayPartition(
                storey, "Partition", new Vector2(0f, -3.7f), new Vector2(0f, 3.7f), 0f, 3.05f, 0.3f,
                material, new CutawayDoorway(1.2f, 2.8f, 2.3f));
            Assert.That(partition.Exterior, Is.False);
            Assert.That(partition.CutRoot, Is.SameAs(storey.Find("Partition/Upper")));

            var renderers = storey.GetComponentsInChildren<MeshRenderer>(true);
            Assert.That(renderers.Length, Is.EqualTo(5));
            foreach (var renderer in renderers)
            {
                Assert.That(renderer.sharedMaterial, Is.SameAs(material), renderer.name);
                var collider = renderer.GetComponent<Collider>();
                Assert.That(collider, Is.InstanceOf<BoxCollider>(), renderer.name);
                Assert.That(collider.enabled, Is.True, renderer.name);
                Assert.That(collider.isTrigger, Is.False, renderer.name);
                Assert.That(renderer.gameObject.isStatic, Is.True, renderer.name);
            }
        }

        [Test]
        public void AWallAlongXWithoutDoorwaysIsOneBaseAndOneUpperBox()
        {
            var wall = DevelopmentWorldBuilder.OuterCutawayWall(
                storey, "NorthWall", new Vector2(6f, 3.85f), new Vector2(-6f, 3.85f), 3.3f, 6.6f, 0.3f,
                material, Vector3.forward);

            var group = storey.Find("NorthWall");
            Assert.That(Names(group), Is.EquivalentTo(new[] { "Upper", "Base01" }));
            Assert.That(Names(group.Find("Upper")), Is.EquivalentTo(new[] { "Wall01" }));
            AssertBox(group.Find("Base01"), new Vector3(-6f, 3.3f, 3.7f), new Vector3(6f, 3.6f, 4f));
            AssertBox(group.Find("Upper/Wall01"), new Vector3(-6f, 3.6f, 3.7f), new Vector3(6f, 6.6f, 4f));
            Assert.That(Vector3.Distance(wall.OutsidePoint, new Vector3(0f, 3.3f, 4f)), Is.LessThan(Tolerance));
            Assert.That(wall.OutwardNormal, Is.EqualTo(Vector3.forward));
        }

        [Test]
        public void ADoorwayOpenToTheTopHasNoLintel()
        {
            DevelopmentWorldBuilder.OuterCutawayWall(
                storey, "EastWall", new Vector2(-16.75f, -27f), new Vector2(-16.75f, -17f), 0f, 4f, 0.5f,
                material, Vector3.right, new CutawayDoorway(-23.2f, -20.8f, 4f));

            var upper = storey.Find("EastWall/Upper");
            Assert.That(Names(upper), Is.EquivalentTo(new[] { "Wall01", "Wall02" }));
            AssertBox(upper.Find("Wall01"), new Vector3(-17f, 0.3f, -27f), new Vector3(-16.5f, 4f, -23.2f));
            AssertBox(upper.Find("Wall02"), new Vector3(-17f, 0.3f, -20.8f), new Vector3(-16.5f, 4f, -17f));
        }

        [Test]
        public void AWallThatDoesNotFitIsRefused()
        {
            Assert.Throws<ArgumentException>(() => DevelopmentWorldBuilder.OuterCutawayWall(
                storey, "Diagonal", Vector2.zero, Vector2.one, 0f, 3f, 0.3f, material, Vector3.right));
            Assert.Throws<ArgumentException>(() => DevelopmentWorldBuilder.OuterCutawayWall(
                storey, "Low", Vector2.zero, new Vector2(4f, 0f), 0f, DevelopmentWorldBuilder.WallBaseHeight, 0.3f,
                material, Vector3.forward));
            Assert.Throws<ArgumentException>(() => DevelopmentWorldBuilder.OuterCutawayWall(
                storey, "Outside", Vector2.zero, new Vector2(4f, 0f), 0f, 3f, 0.3f, material, Vector3.forward,
                new CutawayDoorway(3f, 5f, 2.3f)));
            Assert.Throws<ArgumentException>(() => DevelopmentWorldBuilder.OuterCutawayWall(
                storey, "Overlapping", Vector2.zero, new Vector2(8f, 0f), 0f, 3f, 0.3f, material, Vector3.forward,
                new CutawayDoorway(1f, 3f, 2.3f),
                new CutawayDoorway(2f, 4f, 2.3f)));
        }

        [Test]
        public void OpenBuildingConfiguresTheCutawayAndRefusesOneThatDoesNotValidate()
        {
            var roof = new GameObject("Roof").transform;
            roof.SetParent(building.transform, false);
            var wall = DevelopmentWorldBuilder.OuterCutawayWall(
                storey, "NorthWall", new Vector2(-2f, 1f), new Vector2(2f, 1f), 0f, 3f, 0.3f, material, Vector3.forward);
            var outline = new Bounds(new Vector3(0f, 1.75f, 0.075f), new Vector3(4f, 3.5f, 2.15f));

            var cutaway = DevelopmentWorldBuilder.OpenBuilding(
                building.transform,
                outline,
                new CutawayStorey(storey, 0f, wall),
                new CutawayStorey(roof, 3f));

            Assert.That(building.GetComponent<BuildingCutaway>(), Is.SameAs(cutaway));
            Assert.That(cutaway.Storeys.Select(entry => entry.Root), Is.EqualTo(new[] { storey, roof }));
            Assert.That(cutaway.Storeys.Select(entry => entry.FloorHeight), Is.EqualTo(new[] { 0f, 3f }));
            Assert.That(cutaway.Storeys[0].Walls.Single(), Is.SameAs(wall));
            Assert.That(cutaway.Storeys[1].Walls, Is.Empty);
            foreach (var entry in cutaway.Storeys)
            {
                var footprint = entry.Footprint;
                Assert.That(footprint.Length, Is.EqualTo(6), "two triangles");
                Assert.That(BuildingCutawayRules.FootprintContains(footprint, new Vector2(-2f, -1f)), Is.True, "a corner");
                Assert.That(BuildingCutawayRules.FootprintContains(footprint, new Vector2(1.9f, 1.1f)), Is.True);
                Assert.That(BuildingCutawayRules.FootprintContains(footprint, new Vector2(0f, 1.2f)), Is.False, "beyond the outline");
                Assert.That(BuildingCutawayRules.FootprintContains(footprint, new Vector2(2.1f, 0f)), Is.False, "beyond the outline");
            }

            var other = new GameObject("Other");
            try
            {
                Assert.Throws<InvalidOperationException>(() => DevelopmentWorldBuilder.OpenBuilding(
                    other.transform,
                    outline,
                    new CutawayStorey(storey, 0f),
                    new CutawayStorey(roof, 3f)));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(other);
            }
        }

        private static string[] Names(Transform parent)
        {
            return Enumerable.Range(0, parent.childCount).Select(index => parent.GetChild(index).name).ToArray();
        }

        // Every box lies at the origin of its storey's groups, so its local box is the
        // building's.
        private static void AssertBox(Transform box, Vector3 min, Vector3 max)
        {
            Assert.That(box, Is.Not.Null);
            Assert.That(box.localRotation, Is.EqualTo(Quaternion.identity), box.name);
            var halfSize = box.localScale * 0.5f;
            Assert.That(Vector3.Distance(box.localPosition - halfSize, min), Is.LessThan(Tolerance), box.name + " min");
            Assert.That(Vector3.Distance(box.localPosition + halfSize, max), Is.LessThan(Tolerance), box.name + " max");
        }

        private static bool Contains(Transform box, Vector3 point)
        {
            var bounds = new Bounds(box.localPosition, box.localScale);
            return bounds.Contains(point);
        }
    }
}
