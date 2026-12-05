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
        public void TheInteriorNeedsASize()
        {
            Configure(new Bounds(Vector3.zero, new Vector3(10f, 0f, 8f)), Storeys());
            AssertError("The interior needs a size.");
        }

        [Test]
        public void ABuildingNeedsSomethingAboveItsStorey()
        {
            Configure(CutawayTestBuilding.Interior, new[] { Storey(building.Ground, 0f) });
            AssertError("A building needs a storey and something above it, such as a roof.");
        }

        [Test]
        public void EveryStoreyNeedsARootBelowTheBuilding()
        {
            Configure(CutawayTestBuilding.Interior, new[] { Storey(building.Ground, 0f), Storey(null, 3f) });
            AssertError("Storey 1 needs a root below the building.");

            Configure(CutawayTestBuilding.Interior, new[] { Storey(building.Ground, 0f), Storey(outside.transform, 3f) });
            AssertError("Storey 1 needs a root below the building.");

            Configure(CutawayTestBuilding.Interior, new[] { Storey(building.Ground, 0f), null });
            AssertError("Storey 1 needs a root below the building.");
        }

        [Test]
        public void EveryStoreyLiesAboveTheOneBelowIt()
        {
            Configure(CutawayTestBuilding.Interior, new[] { Storey(building.Ground, 0f), Storey(building.Roof, 0f) });
            AssertError("Storey 1 must lie above the storey below it.");
        }

        [Test]
        public void EveryWallNeedsACutRootBelowItsStorey()
        {
            Configure(CutawayTestBuilding.Interior, WithGroundWall(new BuildingCutawayWall(null, Vector3.zero, Vector3.forward, 0.2f, true)));
            AssertError("A wall of storey 0 needs a cut root below the storey.");

            Configure(CutawayTestBuilding.Interior, WithGroundWall(new BuildingCutawayWall(building.CutRoot("UpperNorth"), Vector3.zero, Vector3.forward, 0.2f, true)));
            AssertError("A wall of storey 0 needs a cut root below the storey.");

            Configure(CutawayTestBuilding.Interior, WithGroundWall(null));
            AssertError("A wall of storey 0 needs a cut root below the storey.");
        }

        [Test]
        public void EveryWallNeedsAUnitNormal()
        {
            Configure(
                CutawayTestBuilding.Interior,
                WithGroundWall(new BuildingCutawayWall(building.CutRoot("GroundNorth"), Vector3.zero, new Vector3(0f, 0f, 2f), 0.2f, true)));
            AssertError("A wall of storey 0 needs a unit normal.");
        }

        [Test]
        public void EveryWallNeedsAThickness()
        {
            foreach (var thickness in new[] { 0f, -0.3f, float.NaN })
            {
                Configure(
                    CutawayTestBuilding.Interior,
                    WithGroundWall(new BuildingCutawayWall(building.CutRoot("GroundNorth"), Vector3.zero, Vector3.forward, thickness, true)));
                AssertError("A wall of storey 0 needs a thickness.");
            }
        }

        private void Configure(Bounds interior, BuildingCutawayStorey[] storeys)
        {
            building.Building.Configure(interior, storeys);
        }

        private void AssertError(string expected)
        {
            Assert.That(building.Building.TryValidate(out var error), Is.False);
            Assert.That(error, Is.EqualTo(expected));
        }

        private BuildingCutawayStorey[] Storeys()
        {
            return new[] { Storey(building.Ground, 0f), Storey(building.Roof, 6f) };
        }

        private BuildingCutawayStorey[] WithGroundWall(BuildingCutawayWall wall)
        {
            return new[]
            {
                new BuildingCutawayStorey(building.Ground, 0f, new[] { wall }),
                Storey(building.Roof, 6f)
            };
        }

        private static BuildingCutawayStorey Storey(Transform root, float floor)
        {
            return new BuildingCutawayStorey(root, floor, Array.Empty<BuildingCutawayWall>());
        }
    }
}
