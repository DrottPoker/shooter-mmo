using System.Collections.Generic;
using Mmorpg.Client.Gameplay;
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
                var cutaway = new WorldCutaway();
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 3f, 0f))), Is.False, "nothing hidden");

                cutaway.Set(building.Building, 0, true, new[] { Roof });
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 3f, 0f))), Is.True);
                Assert.That(cutaway.Conceals(building.World(new Vector3(4.5f, 7.9f, 3.5f))), Is.True);
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 2.7f, 0f))), Is.False, "below the hidden floor's margin");
                Assert.That(cutaway.Conceals(building.World(new Vector3(5.5f, 3f, 0f))), Is.False, "outside the footprint");
                Assert.That(cutaway.Conceals(new Vector3(0f, 3f, 0f)), Is.False, "the building's local position");

                cutaway.Set(building.Building, 1, true, new[] { Roof });
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 3f, 0f))), Is.False, "on the open storey");
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 6f, 0f))), Is.True, "on the roof");

                cutaway.Set(building.Building, 2, true, new[] { Ground });
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 6f, 0f))), Is.False, "only walls cut on the roof");

                cutaway.Set(null, 0, false, null);
                Assert.That(cutaway.Conceals(building.World(new Vector3(0f, 6f, 0f))), Is.False);
                Assert.That(cutaway.PlayerStorey, Is.EqualTo(-1));
            }
        }

        [Test]
        public void EverySetChangesTheRevision()
        {
            var cutaway = new WorldCutaway();
            var revision = cutaway.Revision;
            cutaway.Set(null, -1, true, new[] { Roof });
            Assert.That(cutaway.Revision, Is.Not.EqualTo(revision));
            Assert.That(cutaway.HidesAnything, Is.True);
            Assert.That(cutaway.HiddenBoxCount, Is.EqualTo(1));
            Assert.That(cutaway.HiddenBox(0).Center, Is.EqualTo(Roof.Center));

            revision = cutaway.Revision;
            cutaway.Set(null, -1, false, null);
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
            cutaway.Set(null, -1, boxes.Length > 0, boxes);
            return cutaway;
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
            return CutawayGroundRay.TryCast(world, cutaway, Down, MaximumDistance, CollisionLayers.CharacterMovement, buffer, out point);
        }
    }
}
