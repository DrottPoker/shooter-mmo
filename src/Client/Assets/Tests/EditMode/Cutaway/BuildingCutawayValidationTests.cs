using System;
using Mmorpg.Client.Worlds;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // A building opens only when its values hold together; each problem has its own error.
    public sealed class BuildingCutawayValidationTests
    {
        private CutawayTestBuilding building;
        private GameObject outside;

        [SetUp]
        public void SetUp()
        {
            building = new CutawayTestBuilding();
            outside = new GameObject("Outside");
        }

        [TearDown]
        public void TearDown()
        {
            building.Dispose();
            UnityEngine.Object.DestroyImmediate(outside);
        }

        [Test]
        public void AGoodBuildingValidates()
        {
            Assert.That(building.Building.TryValidate(out var error), Is.True, error);
            Assert.That(error, Is.Empty);
        }

        [Test]
        public void ABuildingNeedsSomethingAboveItsStorey()
        {
            Configure(new[] { Storey(building.Ground, 0f) });
            AssertError("A building needs a storey and something above it, such as a roof.");
        }

        [Test]
        public void EveryStoreyNeedsARootBelowTheBuilding()
        {
            Configure(new[] { Storey(building.Ground, 0f), Storey(null, 3f) });
            AssertError("Storey 1 needs a root below the building.");

            Configure(new[] { Storey(building.Ground, 0f), Storey(outside.transform, 3f) });
            AssertError("Storey 1 needs a root below the building.");

            Configure(new[] { Storey(building.Ground, 0f), null });
            AssertError("Storey 1 needs a root below the building.");
        }

        [Test]
        public void EveryStoreyLiesAboveTheOneBelowIt()
        {
            Configure(new[] { Storey(building.Ground, 0f), Storey(building.Roof, 0f) });
            AssertError("Storey 1 must lie above the storey below it.");
        }

        [Test]
        public void EveryStoreyNeedsAFootprintOfWholeTriangles()
        {
            var footprints = new[]
            {
                null,
                new Vector2[0],
                new[] { Vector2.zero, Vector2.right },
                new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one }
            };
            foreach (var footprint in footprints)
            {
                Configure(new[] { Storey(building.Ground, 0f), new BuildingCutawayStorey(building.Roof, 6f, footprint, null) });
                AssertError("Storey 1 needs a footprint of whole triangles.");
            }
        }

        // A storey's collider triangles are optional, but those it has are whole triangles.
        [Test]
        public void EveryStoreysColliderTrianglesAreWholeTriangles()
        {
            var triangle = new[] { Vector3.zero, Vector3.right, Vector3.forward };
            foreach (var points in new[] { new[] { Vector3.zero }, new[] { Vector3.zero, Vector3.right, Vector3.forward, Vector3.one } })
            {
                Configure(new[] { Storey(building.Ground, 0f), WithColliderTriangles(points) });
                AssertError("Storey 1 needs collider triangles of three points each.");
            }

            foreach (var points in new[] { null, Array.Empty<Vector3>(), triangle })
            {
                Configure(new[] { Storey(building.Ground, 0f), WithColliderTriangles(points) });
                Assert.That(building.Building.TryValidate(out var error), Is.True, error);
            }
        }

        [Test]
        public void EveryWallNeedsACutRootBelowItsStorey()
        {
            Configure(WithGroundWall(new BuildingCutawayWall(null)));
            AssertError("A wall of storey 0 needs a cut root below the storey.");

            Configure(WithGroundWall(new BuildingCutawayWall(building.CutRoot("UpperNorth"), Vector3.zero, Vector3.forward)));
            AssertError("A wall of storey 0 needs a cut root below the storey.");

            Configure(WithGroundWall(null));
            AssertError("A wall of storey 0 needs a cut root below the storey.");
        }

        [Test]
        public void AnOuterWallNeedsAUnitNormalAndAPartitionNone()
        {
            Configure(WithGroundWall(new BuildingCutawayWall(building.CutRoot("GroundNorth"), Vector3.zero, new Vector3(0f, 0f, 2f))));
            AssertError("An outer wall of storey 0 needs a unit normal.");

            Configure(WithGroundWall(new BuildingCutawayWall(building.CutRoot("GroundNorth"), Vector3.zero, Vector3.zero)));
            AssertError("An outer wall of storey 0 needs a unit normal.");

            Configure(WithGroundWall(new BuildingCutawayWall(building.CutRoot("GroundNorth"))));
            Assert.That(building.Building.TryValidate(out var error), Is.True, error);
        }

        // The cutaway finds where a wall lies from the colliders below its cut root.
        [Test]
        public void EveryWallNeedsAnEnabledSolidColliderBelowItsCutRoot()
        {
            var empty = new GameObject("EmptyCut").transform;
            empty.SetParent(building.Ground, false);
            Configure(WithGroundWall(new BuildingCutawayWall(empty)));
            AssertError("A wall of storey 0 needs an enabled collider below its cut root.");

            var wall = new BuildingCutawayWall(building.CutRoot("GroundNorth"));
            var collider = building.ColliderOf("GroundNorthWall");
            collider.enabled = false;
            Configure(WithGroundWall(wall));
            AssertError("A wall of storey 0 needs an enabled collider below its cut root.");

            collider.enabled = true;
            collider.isTrigger = true;
            AssertError("A wall of storey 0 needs an enabled collider below its cut root.");

            collider.isTrigger = false;
            Assert.That(building.Building.TryValidate(out var error), Is.True, error);
        }

        private void Configure(BuildingCutawayStorey[] storeys)
        {
            building.Building.Configure(storeys);
        }

        private void AssertError(string expected)
        {
            Assert.That(building.Building.TryValidate(out var error), Is.False);
            Assert.That(error, Is.EqualTo(expected));
        }

        private BuildingCutawayStorey[] WithGroundWall(BuildingCutawayWall wall)
        {
            return new[]
            {
                new BuildingCutawayStorey(building.Ground, 0f, CutawayTestBuilding.Footprint, new[] { wall }),
                Storey(building.Roof, 6f)
            };
        }

        private BuildingCutawayStorey WithColliderTriangles(Vector3[] points)
        {
            return new BuildingCutawayStorey(building.Roof, 6f, CutawayTestBuilding.Footprint, Array.Empty<BuildingCutawayWall>(), points);
        }

        private static BuildingCutawayStorey Storey(Transform root, float floor)
        {
            return new BuildingCutawayStorey(root, floor, CutawayTestBuilding.Footprint, Array.Empty<BuildingCutawayWall>());
        }
    }
}
