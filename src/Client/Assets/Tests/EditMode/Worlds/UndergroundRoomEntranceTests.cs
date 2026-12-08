using System.Collections.Generic;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Worlds;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // Every entrance of the library that is built, open and in its closed look where it has one,
    // in all four facings: its boxes and which of them collide, its volume inside its opening, its
    // arrival beyond its open side on the ground outside its own colliders, its opening kind, and
    // its click area around its boxes. A closed entrance has no volume and something that collides
    // across the way in.
    public sealed class UndergroundRoomEntranceTests
    {
        private const float Tolerance = 0.001f;
        private const float GroundHeight = 0.5f;

        // Half of a character's height above the ground, along the way in.
        private const float WayInHeight = 0.25f;

        private static readonly Vector2 Anchor = new Vector2(10f, -20f);

        private static readonly UndergroundRoomDirection[] Facings =
        {
            UndergroundRoomDirection.North, UndergroundRoomDirection.East, UndergroundRoomDirection.South, UndergroundRoomDirection.West
        };

        // The opening kind of each built entrance, open and closed, and the boxes that collide.
        private static readonly Dictionary<string, (TransitionOpeningKind Open, TransitionOpeningKind Closed)> Kinds =
            new Dictionary<string, (TransitionOpeningKind Open, TransitionOpeningKind Closed)>
            {
                ["Hatch"] = (TransitionOpeningKind.LadderDown, TransitionOpeningKind.ClosedHatch),
                ["Mouth"] = (TransitionOpeningKind.PassageEntrance, TransitionOpeningKind.BoardedMouth),
                ["Pit"] = (TransitionOpeningKind.PitDown, TransitionOpeningKind.None)
            };

        private static readonly Dictionary<string, string[]> OpenColliders = new Dictionary<string, string[]>
        {
            ["Hatch"] = new[] { "CurbLeft", "CurbBack", "CurbRight" },
            ["Mouth"] = new[] { "Panel", "CheekLeft", "CheekRight", "PostLeft", "PostRight" },
            ["Pit"] = new[] { "CurbLeft", "CurbBack", "CurbRight" }
        };

        private static readonly Dictionary<string, string[]> ClosedColliders = new Dictionary<string, string[]>
        {
            ["Hatch"] = new[] { "CurbLeft", "CurbBack", "CurbRight", "CurbFront", "LidPlank01", "LidPlank02", "LidPlank03", "LidPlank04" },
            ["Mouth"] = new[] { "Panel", "CheekLeft", "CheekRight", "PostLeft", "PostRight", "Barrier" }
        };

        [Test]
        public void TheLibraryKnowsItsEntrances()
        {
            Assert.That(UndergroundRoomEntrance.All.Select(entrance => entrance.Name), Is.EqualTo(new[] { "Hatch", "Mouth", "Pit", "Custom" }));
            Assert.That(UndergroundRoomEntrance.All.Where(entrance => !entrance.IsCustom).Select(entrance => entrance.Name), Is.EquivalentTo(Kinds.Keys));
            Assert.That(UndergroundRoomEntrance.All.Where(entrance => entrance.HasClosedLook).Select(entrance => entrance.Name), Is.EquivalentTo(ClosedColliders.Keys));
            Assert.That(UndergroundRoomEntrance.Hatch.PairsWith(UndergroundRoomOpeningKind.Shaft), Is.True);
            Assert.That(UndergroundRoomEntrance.Hatch.PairsWith(UndergroundRoomOpeningKind.Frame), Is.False);
            Assert.That(UndergroundRoomEntrance.Mouth.PairsWith(UndergroundRoomOpeningKind.Frame), Is.True);
            Assert.That(UndergroundRoomEntrance.Mouth.PairsWith(UndergroundRoomOpeningKind.Shaft), Is.False);
            Assert.That(UndergroundRoomEntrance.Pit.PairsWithDrop, Is.True);
            Assert.That(UndergroundRoomEntrance.Custom.PairsWith(UndergroundRoomOpeningKind.StairUp), Is.True);
            Assert.That(UndergroundRoomEntrance.GroupName("quarry-mine-shaft"), Is.EqualTo("QuarryMineShaftEntrance"));
            Assert.That(() => UndergroundRoomEntrance.Pit.Plan(Anchor, UndergroundRoomDirection.North, 0f, true), Throws.InvalidOperationException);
            Assert.That(() => UndergroundRoomEntrance.Custom.Plan(Anchor, UndergroundRoomDirection.North, 0f, false), Throws.InvalidOperationException);
        }

        [Test]
        public void EveryOpenEntranceLetsACharacterInAndOutInEveryFacing()
        {
            foreach (var entrance in UndergroundRoomEntrance.All.Where(candidate => !candidate.IsCustom))
            {
                foreach (var facing in Facings)
                {
                    var name = entrance.Name + " facing " + facing;
                    var plan = entrance.Plan(Anchor, facing, GroundHeight, false);
                    AssertLook(plan, OpenColliders[entrance.Name], Kinds[entrance.Name].Open, name);
                    Assert.That(plan.Volume.HasValue, Is.True, name);
                    var volume = plan.Volume.Value;
                    Assert.That(volume.min.y, Is.EqualTo(GroundHeight).Within(Tolerance), name);
                    Assert.That(volume.size.x, Is.GreaterThan(1f), name);
                    Assert.That(volume.size.z, Is.GreaterThan(1f), name);
                    Assert.That(volume.size.y, Is.GreaterThan(1.8f), name);
                    Assert.That(Inside(plan.Area, new Vector3(volume.min.x, GroundHeight, volume.min.z)) && Inside(plan.Area, new Vector3(volume.max.x, GroundHeight, volume.max.z)),
                        Is.True, name + ": the volume lies in the click area, seen from above");
                    Assert.That(Inside(plan.Area, new Vector3(plan.GroundPoint.x, GroundHeight, plan.GroundPoint.y)), Is.True, name + ": the ground point");
                    Assert.That(volume.Contains(new Vector3(plan.GroundPoint.x, volume.center.y, plan.GroundPoint.y)), Is.True, name + ": the ground point");

                    // The arrival lies outside the volume by the World's clearance, and the way in
                    // from it is free.
                    Assert.That(Gap(volume, plan.Arrival), Is.GreaterThanOrEqualTo(WorldPlaceRules.MinimumArrivalClearance), name);
                    Assert.That(Blocker(plan, plan.Arrival, volume.center), Is.Null, name + ": the way in");
                }
            }
        }

        [Test]
        public void EveryClosedEntranceHasNoVolumeAndBlocksTheWayInInEveryFacing()
        {
            foreach (var entrance in UndergroundRoomEntrance.All.Where(candidate => candidate.HasClosedLook))
            {
                foreach (var facing in Facings)
                {
                    var name = entrance.Name + " closed, facing " + facing;
                    var plan = entrance.Plan(Anchor, facing, GroundHeight, true);
                    var open = entrance.Plan(Anchor, facing, GroundHeight, false);
                    AssertLook(plan, ClosedColliders[entrance.Name], Kinds[entrance.Name].Closed, name);
                    Assert.That(plan.Closed, Is.True, name);
                    Assert.That(plan.Volume.HasValue, Is.False, name);
                    Assert.That(Vector3.Distance(plan.Arrival, open.Arrival), Is.LessThan(Tolerance), name + ": the arrival is the open look's");
                    Assert.That(Blocker(plan, plan.Arrival, open.Volume.Value.center), Is.Not.Null, name + ": nothing closes the way in");
                }
            }
        }

        // Boxes, colliders, kind, the arrival on the ground facing the facing outside every
        // collider and the click area, and the click area around every box but the rock that
        // stands around a mouth.
        private static void AssertLook(UndergroundRoomEntrancePlan plan, string[] colliders, TransitionOpeningKind kind, string name)
        {
            var roles = plan.Boxes.Select(box => box.Role).ToArray();
            Assert.That(roles, Is.Unique, name);
            Assert.That(plan.Boxes.Where(box => box.Collides).Select(box => box.Role), Is.EquivalentTo(colliders), name);
            Assert.That(plan.Boxes.Where(box => box.Decal).All(box => !box.Collides), Is.True, name);
            Assert.That(plan.OpeningKind, Is.EqualTo(kind), name);
            Assert.That(plan.Arrival.y, Is.EqualTo(GroundHeight).Within(Tolerance), name);
            var facing = Vector2.SignedAngle(new Vector2(plan.Arrival.x - Anchor.x, plan.Arrival.z - Anchor.y), Vector2.up);
            Assert.That(Mathf.DeltaAngle(facing, plan.ArrivalYaw), Is.EqualTo(0f).Within(0.01f), name + ": the arrival faces away from the entrance");
            Assert.That(Inside(plan.Area, plan.Arrival), Is.False, name + ": the arrival lies in the click area");
            foreach (var box in plan.Boxes)
            {
                var bounds = World(plan, box);
                Assert.That(box.Decal ? box.Size.x > 0f && box.Size.z > 0f : box.Size.x > 0f && box.Size.y > 0f && box.Size.z > 0f, Is.True, name + " " + box.Role);
                if (box.Collides)
                {
                    Assert.That(Gap(bounds, plan.Arrival), Is.GreaterThan(0.5f), name + ": the arrival beside " + box.Role);
                }

                if (box.Material != UndergroundRoomEntranceMaterial.Rock)
                {
                    Assert.That(Inside(plan.Area, bounds.min) && Inside(plan.Area, bounds.max), Is.True, name + ": " + box.Role + " lies outside the click area");
                }
            }
        }

        // The world box of a box of the plan.
        private static Bounds World(UndergroundRoomEntrancePlan plan, UndergroundRoomEntranceBox box)
        {
            var matrix = Matrix4x4.TRS(plan.GroupPosition, Quaternion.Euler(0f, plan.GroupYaw, 0f), Vector3.one);
            var bounds = new Bounds(matrix.MultiplyPoint3x4(box.Center), Vector3.zero);
            for (var corner = 0; corner < 8; corner++)
            {
                var offset = new Vector3((corner & 1) == 0 ? -0.5f : 0.5f, (corner & 2) == 0 ? -0.5f : 0.5f, (corner & 4) == 0 ? -0.5f : 0.5f);
                bounds.Encapsulate(matrix.MultiplyPoint3x4(box.Center + Vector3.Scale(offset, box.Size)));
            }

            return bounds;
        }

        // The first collider met on the way from the arrival to the point, at WayInHeight above
        // the ground, or null.
        private static string Blocker(UndergroundRoomEntrancePlan plan, Vector3 from, Vector3 to)
        {
            from.y = to.y = GroundHeight + WayInHeight;
            var steps = Mathf.CeilToInt(Vector3.Distance(from, to) / 0.02f);
            foreach (var box in plan.Boxes.Where(candidate => candidate.Collides))
            {
                var bounds = World(plan, box);
                for (var step = 0; step <= steps; step++)
                {
                    if (bounds.Contains(Vector3.Lerp(from, to, step / (float)steps)))
                    {
                        return box.Role;
                    }
                }
            }

            return null;
        }

        private static bool Inside(Bounds area, Vector3 point)
        {
            return point.x >= area.min.x - Tolerance && point.x <= area.max.x + Tolerance
                && point.y >= area.min.y - Tolerance && point.y <= area.max.y + Tolerance
                && point.z >= area.min.z - Tolerance && point.z <= area.max.z + Tolerance;
        }

        // How far the point lies from the box on the ground, x and z.
        private static float Gap(Bounds box, Vector3 point)
        {
            var x = Mathf.Max(0f, Mathf.Max(box.min.x - point.x, point.x - box.max.x));
            var z = Mathf.Max(0f, Mathf.Max(box.min.z - point.z, point.z - box.max.z));
            return Mathf.Sqrt((x * x) + (z * z));
        }
    }
}
