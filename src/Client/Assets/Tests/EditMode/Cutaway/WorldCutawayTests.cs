using System.Collections.Generic;
using Mmorpg.Client.Gameplay;
using Mmorpg.Client.Worlds;
using Mmorpg.GameSimulation;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // What the building cutaway hides, as its readers see it: a ray that passes the hidden parts,
    // the ground click that reaches the floor below a hidden roof, and the characters that stand
    // on a hidden storey.
    public sealed class WorldCutawayTests
    {
        private const float MaximumDistance = 100f;

        // The test building's parts as boxes in the world: its roof slab from 6 to 6.2, its upper
        // floor from 2.8 to 3, and its ground floor from -0.2 to 0.
        private static readonly CutawayBox Roof = new CutawayBox(new Vector3(0f, 6.1f, 0f), Quaternion.identity, new Vector3(5.2f, 0.1f, 4.2f));
        private static readonly CutawayBox Upper = new CutawayBox(new Vector3(0f, 2.9f, 0f), Quaternion.identity, new Vector3(5f, 0.1f, 4f));
        private static readonly CutawayBox Ground = new CutawayBox(new Vector3(0f, -0.1f, 0f), Quaternion.identity, new Vector3(5f, 0.1f, 4f));

        private static readonly Ray Down = new Ray(new Vector3(0f, 20f, 0f), Vector3.down);

        [Test]
        public void ARayThatHitsAHiddenPartGoesOnJustBehindIt()
        {
            var cutaway = Hiding(Roof, Upper);

            Assert.That(cutaway.TryPassHiddenPart(Down.origin, Down.direction, 13.8f, out var resume), Is.True);
            Assert.That(resume, Is.EqualTo(14f + WorldCutaway.ResumeBeyondPart).Within(0.0001f));
            Assert.That(cutaway.TryPassHiddenPart(Down.origin, Down.direction, 17f, out resume), Is.True);
            Assert.That(resume, Is.EqualTo(17.2f + WorldCutaway.ResumeBeyondPart).Within(0.0001f));

            // A hit within the tolerance above the roof's top lies in it; the direction need not be a unit.
            Assert.That(cutaway.TryPassHiddenPart(Down.origin, Vector3.down * 3f, 13.76f, out resume), Is.True);
            Assert.That(resume, Is.EqualTo(14f + WorldCutaway.ResumeBeyondPart).Within(0.0001f));
        }

        [Test]
        public void ARayThatHitsNoHiddenPartStops()
        {
            var cutaway = Hiding(Roof);

            Assert.That(cutaway.TryPassHiddenPart(Down.origin, Down.direction, 13.7f, out _), Is.False, "above the roof");
            Assert.That(cutaway.TryPassHiddenPart(Down.origin, Down.direction, 17f, out _), Is.False, "the upper floor is not hidden");
            Assert.That(cutaway.TryPassHiddenPart(Down.origin, Vector3.zero, 13.8f, out _), Is.False, "no direction");
            Assert.That(Hiding().TryPassHiddenPart(Down.origin, Down.direction, 13.8f, out _), Is.False, "nothing hidden");
        }

        [Test]
        public void OfOverlappingHiddenPartsTheRayGoesOnBehindTheFarthest()
        {
            // From the roof's top at 6.2 down to 5.
            var deeper = new CutawayBox(new Vector3(0f, 5.6f, 0f), Quaternion.identity, new Vector3(1f, 0.6f, 1f));
            var cutaway = Hiding(Roof, deeper);

            Assert.That(cutaway.TryPassHiddenPart(Down.origin, Down.direction, 13.8f, out var resume), Is.True);
            Assert.That(resume, Is.EqualTo(15f + WorldCutaway.ResumeBeyondPart).Within(0.0001f));
        }

        [Test]
        public void AGroundClickReachesTheFloorBelowTheHiddenParts()
        {
            var world = World(Roof, Upper, Ground);
            var buffer = new CollisionQueryBuffer();

            Assert.That(Cast(world, null, buffer, out var point), Is.True);
            Assert.That(point.y, Is.EqualTo(6.2f).Within(0.001f), "without a cutaway the roof");
            Assert.That(Cast(world, Hiding(), buffer, out point), Is.True);
            Assert.That(point.y, Is.EqualTo(6.2f).Within(0.001f), "while nothing is hidden the roof");
            Assert.That(Cast(world, Hiding(Roof), buffer, out point), Is.True);
            Assert.That(point.y, Is.EqualTo(3f).Within(0.001f));
            Assert.That(Cast(world, Hiding(Roof, Upper), buffer, out point), Is.True);
            Assert.That(point.y, Is.EqualTo(0f).Within(0.001f));
            Assert.That(Cast(world, Hiding(Roof, Upper, Ground), buffer, out _), Is.False, "nothing below");
        }

        [Test]
        public void AGroundClickGivesUpBehindTooManyHiddenParts()
        {
            var slabs = new List<CutawayBox>();
            for (var index = 0; index <= CutawayGroundRay.MaximumPasses; index++)
            {
                slabs.Add(new CutawayBox(new Vector3(0f, 15f - index, 0f), Quaternion.identity, new Vector3(5f, 0.1f, 4f)));
            }

            var withGround = new List<CutawayBox>(slabs) { Ground };
            var world = World(withGround.ToArray());
            var buffer = new CollisionQueryBuffer();

            Assert.That(Cast(world, Hiding(slabs.ToArray()), buffer, out _), Is.False);

            slabs.RemoveAt(slabs.Count - 1);
            Assert.That(Cast(world, Hiding(slabs.ToArray()), buffer, out var point), Is.True);
            Assert.That(point.y, Is.EqualTo(15f - CutawayGroundRay.MaximumPasses + 0.1f).Within(0.001f), "the last slab, not hidden");
        }

        [Test]
        public void ACharacterOnAHiddenStoreyIsConcealed()
        {
            using (var building = new CutawayTestBuilding(new Vector3(30f, 2f, -10f), Quaternion.Euler(0f, 30f, 0f)))
            {
                var decision = new BuildingCutawayDecision(new[] { building.Building });
                var cutaway = new WorldCutaway();
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 3f, 0f))), Is.False, "nothing hidden");

                Open(cutaway, decision, building.World(new Vector3(2f, 0f, 0f)));
                Assert.That(cutaway.OpenBuildingCount, Is.EqualTo(1));
                Assert.That(cutaway.OpenBuilding(0), Is.SameAs(building.Building));
                Assert.That(cutaway.OpenStorey(0), Is.EqualTo(0));
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 3f, 0f))), Is.True);
                Assert.That(cutaway.Conceals(building.World(new Vector3(4.5f, 7.9f, 3.5f))), Is.True);
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 2.7f, 0f))), Is.False, "below the hidden floor's margin");
                Assert.That(cutaway.Conceals(building.World(new Vector3(5.5f, 3f, 0f))), Is.False, "outside the footprint");
                Assert.That(cutaway.Conceals(new Vector3(0f, 3f, 0f)), Is.False, "the building's local position");

                Open(cutaway, decision, building.World(new Vector3(2f, CutawayTestBuilding.UpperFloor, 0f)));
                Assert.That(cutaway.OpenStorey(0), Is.EqualTo(1));
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 3f, 0f))), Is.False, "on the open storey");
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 6f, 0f))), Is.True, "on the roof");

                // On the roof nothing covers the character, so the building closes.
                Open(cutaway, decision, building.World(new Vector3(2f, CutawayTestBuilding.RoofUnderside, 0f)));
                Assert.That(cutaway.OpenBuildingCount, Is.Zero, "on the roof");
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 6f, 0f))), Is.False, "nothing above the roof");

                decision.Clear();
                cutaway.Set(decision, false, null);
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 6f, 0f))), Is.False);
                Assert.That(cutaway.OpenBuildingCount, Is.Zero);
            }
        }

        // The local character climbs the stairs and sees over the upper floor, which shows early:
        // another character on it shows, and one on the roof above it is concealed. 1 m below
        // the floor the camera's focus is clear of the floor slab, so the floor does not cover
        // the character from the camera straight above.
        [Test]
        public void ACharacterOnAStoreyThatShowsEarlyIsNotConcealed()
        {
            using (var building = new CutawayTestBuilding())
            {
                var decision = new BuildingCutawayDecision(new[] { building.Building });
                var cutaway = new WorldCutaway();
                Open(cutaway, decision, new Vector3(2f, 0f, 0f));
                Open(cutaway, decision, new Vector3(2f, CutawayTestBuilding.UpperFloor - 1f, 0f));
                Assert.That(cutaway.OpenStorey(0), Is.EqualTo(1));
                Assert.That(cutaway.Conceals(new Vector3(0f, CutawayTestBuilding.UpperFloor, 0f)), Is.False, "on the upper floor");
                Assert.That(cutaway.Conceals(new Vector3(0f, CutawayTestBuilding.RoofUnderside, 0f)), Is.True, "on the roof");
            }
        }

        // Two buildings are open at once, each above its own storey: the character stands on the
        // upper floor of one, and the other, 3 m higher up, stands in the camera's way.
        [Test]
        public void ACharacterOnAHiddenStoreyOfAnyOpenBuildingIsConcealed()
        {
            using (var building = new CutawayTestBuilding())
            using (var other = new CutawayTestBuilding(new Vector3(0f, 3f, -14f), Quaternion.identity))
            {
                var decision = new BuildingCutawayDecision(new[] { building.Building, other.Building });
                var cutaway = new WorldCutaway();
                var character = new Vector3(2f, CutawayTestBuilding.UpperFloor, 0f);
                decision.Decide(character, CutawayTestBuilding.Focus(character), new Vector3(2f, 10f, -24f));
                cutaway.Set(decision, decision.HidesAnything, null);

                Assert.That(cutaway.OpenBuildingCount, Is.EqualTo(2));
                Assert.That(cutaway.OpenBuilding(0), Is.SameAs(building.Building));
                Assert.That(cutaway.OpenStorey(0), Is.EqualTo(1));
                Assert.That(cutaway.OpenBuilding(1), Is.SameAs(other.Building));
                Assert.That(cutaway.OpenStorey(1), Is.EqualTo(0));

                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 6f, 0f))), Is.True, "on the roof of the one");
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 3f, 0f))), Is.False, "on the open storey of the one");
                Assert.That(cutaway.Conceals(other.World(new Vector3(0f, 3f, 0f))), Is.True, "on the upper floor of the other");
                Assert.That(cutaway.Conceals(other.World(Vector3.zero)), Is.False, "on the ground floor of the other");
                Assert.That(cutaway.Conceals(new Vector3(0f, 6f, -7f)), Is.False, "between them");
            }
        }

        [Test]
        public void EverySetChangesTheRevision()
        {
            var cutaway = new WorldCutaway();
            var revision = cutaway.Revision;
            cutaway.Set(null, true, new[] { Roof });
            Assert.That(cutaway.Revision, Is.Not.EqualTo(revision));
            Assert.That(cutaway.HidesAnything, Is.True);
            Assert.That(cutaway.HiddenBoxCount, Is.EqualTo(1));
            Assert.That(cutaway.HiddenBox(0).Center, Is.EqualTo(Roof.Center));
            Assert.That(cutaway.OpenBuildingCount, Is.Zero, "no decision");

            revision = cutaway.Revision;
            cutaway.Set(null, false, null);
            Assert.That(cutaway.Revision, Is.Not.EqualTo(revision));
            Assert.That(cutaway.HiddenBoxCount, Is.Zero);
        }

        [Test]
        public void PassingHiddenPartsAllocatesNothing()
        {
            var world = World(Roof, Upper, Ground);
            var buffer = new CollisionQueryBuffer();
            var cutaway = Hiding(Roof, Upper);
            var found = true;

            Assert.That(
                ManagedAllocations.Of(() =>
                {
                    found &= cutaway.TryPassHiddenPart(Down.origin, Down.direction, 13.8f, out _);
                    found &= Cast(world, cutaway, buffer, out _);
                }),
                Is.Zero);
            Assert.That(found, Is.True);
        }

        private static WorldCutaway Hiding(params CutawayBox[] boxes)
        {
            var cutaway = new WorldCutaway();
            cutaway.Set(null, boxes.Length > 0, boxes);
            return cutaway;
        }

        // Opens the building around the character with the camera straight above it.
        private static void Open(WorldCutaway cutaway, BuildingCutawayDecision decision, Vector3 character)
        {
            decision.Decide(character, CutawayTestBuilding.Focus(character), character + (Vector3.up * 12f));
            cutaway.Set(decision, decision.HidesAnything, null);
        }

        private static DynamicCollisionWorld World(params CutawayBox[] boxes)
        {
            var world = new DynamicCollisionWorld(16f);
            for (var index = 0; index < boxes.Length; index++)
            {
                var box = boxes[index];
                world.Upsert(new CollisionBox(
                    (ulong)(index + 1),
                    CollisionLayers.CharacterMovement,
                    new SimulationVector3(box.Center.x, box.Center.y, box.Center.z),
                    new SimulationVector3(box.HalfExtents.x, box.HalfExtents.y, box.HalfExtents.z),
                    SimulationQuaternion.Identity));
            }

            return world;
        }

        private static bool Cast(ICollisionWorld world, WorldCutaway cutaway, CollisionQueryBuffer buffer, out Vector3 point)
        {
            return CutawayGroundRay.TryCast(world, cutaway, null, Down, MaximumDistance, CollisionLayers.CharacterMovement, buffer, out point);
        }
    }
}
