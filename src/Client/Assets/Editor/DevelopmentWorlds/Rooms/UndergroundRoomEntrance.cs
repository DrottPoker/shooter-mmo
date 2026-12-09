using System;
using System.Collections.Generic;
using System.Globalization;
using Mmorpg.Client.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // An entrance of the library on the surface, at the other end of a room's opening or drop, as
    // Underground Room Authoring in docs/DEVELOPMENT_WORLDS.md describes. An entrance is given an
    // anchor, x and z in world meters, a facing, the way a character walks out of it, the World's
    // ground height, and whether it stands open or closed, and plans its boxes, its transition
    // end, and its opening. Closed is the look of an end that is arrival only: nobody goes in.
    internal abstract class UndergroundRoomEntrance
    {
        public static readonly UndergroundRoomEntrance Hatch = new HatchEntrance();
        public static readonly UndergroundRoomEntrance Mouth = new MouthEntrance();
        public static readonly UndergroundRoomEntrance Pit = new PitEntrance();
        public static readonly UndergroundRoomEntrance Custom = new CustomEntrance();

        public static readonly IReadOnlyList<UndergroundRoomEntrance> All = new[] { Hatch, Mouth, Pit, Custom };

        // The name of the entrance in a map, and in its group's and objects' names.
        public abstract string Name { get; }

        // Whether nothing is built and the surface end is written by hand in world.json.
        public virtual bool IsCustom
        {
            get { return false; }
        }

        // Whether the entrance has a look for an end that is arrival only.
        public abstract bool HasClosedLook { get; }

        // Whether the entrance leads into a drop of a room, a transition that only leads in.
        public virtual bool PairsWithDrop
        {
            get { return false; }
        }

        // What the entrance pairs with, for messages: "pairs with a Shaft".
        public abstract string PairingText { get; }

        // The names of every entrance, for messages: "Hatch, Mouth, Pit, and Custom".
        public static string KnownNames
        {
            get { return Names(All, "and"); }
        }

        // The entrances of a drop, for messages.
        public static string DropEntranceNames
        {
            get { return Names(Select(entrance => entrance.PairsWithDrop), "or"); }
        }

        // The entrances with a closed look, for messages.
        public static string ClosedEntranceNames
        {
            get { return Names(Select(entrance => entrance.HasClosedLook), "or"); }
        }

        // The group below Environment of the entrance of a transition: the transition's id in
        // Pascal case and Entrance, so quarry-mine-shaft gives QuarryMineShaftEntrance.
        public static string GroupName(string transitionId)
        {
            return UndergroundRoomBuilder.PascalCase(transitionId) + "Entrance";
        }

        // The entrances of an opening of the kind, for messages.
        public static string EntranceNamesFor(UndergroundRoomOpeningKind kind)
        {
            return Names(Select(entrance => entrance.PairsWith(kind)), "or");
        }

        public static bool TryFind(string name, out UndergroundRoomEntrance entrance)
        {
            foreach (var candidate in All)
            {
                if (string.Equals(candidate.Name, name, StringComparison.Ordinal))
                {
                    entrance = candidate;
                    return true;
                }
            }

            entrance = null;
            return false;
        }

        // Whether the entrance may stand at the other end of an opening of the kind.
        public abstract bool PairsWith(UndergroundRoomOpeningKind kind);

        // The entrance at the anchor, facing the way a character walks out of it, on the ground.
        public abstract UndergroundRoomEntrancePlan Plan(Vector2 anchor, UndergroundRoomDirection facing, float groundHeight, bool closed);

        // The arrival distance toward the facing from the anchor, on the ground, facing that way.
        protected static void Arrive(UndergroundRoomEntrancePlan plan, Vector2 anchor, UndergroundRoomDirection facing, float groundHeight, float distance)
        {
            var point = anchor + (UndergroundRoomDirections.Plan(facing) * distance);
            plan.Arrival = new Vector3(point.x, groundHeight, point.y);
            plan.ArrivalYaw = UndergroundRoomDirections.Yaw(facing);
        }

        private static List<UndergroundRoomEntrance> Select(Func<UndergroundRoomEntrance, bool> predicate)
        {
            var selected = new List<UndergroundRoomEntrance>();
            foreach (var entrance in All)
            {
                if (predicate(entrance))
                {
                    selected.Add(entrance);
                }
            }

            return selected;
        }

        private static string Names(IReadOnlyList<UndergroundRoomEntrance> entrances, string last)
        {
            var names = new List<string>();
            foreach (var entrance in entrances)
            {
                names.Add(entrance.Name);
            }

            return names.Count == 0 ? "none" : UndergroundRoomText.List(names, last);
        }

        // A hatch: a black square SquareSize on a side around the anchor, a timber curb higher
        // than a step on its three sides away from the facing, a low sill on the facing's side,
        // and the top of a ladder against the curb across from it. Its end's volume is the square
        // inset by the curb, from the ground up VolumeHeight. Closed, curbs stand on all four
        // sides under a lid of planks that collides, without the square and the ladder. Its boxes
        // are in world x and z and in y above the ground, in a group at the ground height.
        private class HatchEntrance : UndergroundRoomEntrance
        {
            protected const float SquareSize = UndergroundRoomHatchMeasures.Size;
            protected const float CurbWidth = UndergroundRoomHatchMeasures.CurbWidth;
            protected const float CurbHeight = UndergroundRoomHatchMeasures.CurbHeight;

            public override string Name
            {
                get { return "Hatch"; }
            }

            public override bool HasClosedLook
            {
                get { return true; }
            }

            public override string PairingText
            {
                get { return "pairs with a Shaft"; }
            }

            // Whether the open look has the ladder's top.
            protected virtual bool HasLadder
            {
                get { return true; }
            }

            protected virtual TransitionOpeningKind OpenKind
            {
                get { return TransitionOpeningKind.LadderDown; }
            }

            public override bool PairsWith(UndergroundRoomOpeningKind kind)
            {
                return kind == UndergroundRoomOpeningKind.Shaft;
            }

            public override UndergroundRoomEntrancePlan Plan(Vector2 anchor, UndergroundRoomDirection facing, float groundHeight, bool closed)
            {
                if (closed && !HasClosedLook)
                {
                    throw new InvalidOperationException("The entrance " + Name + " has no closed look.");
                }

                const float half = SquareSize * 0.5f;
                var square = Rect.MinMaxRect(anchor.x - half, anchor.y - half, anchor.x + half, anchor.y + half);
                var plan = new UndergroundRoomEntrancePlan(this, closed)
                {
                    GroupPosition = new Vector3(0f, groundHeight, 0f),
                    GroupYaw = 0f,
                    GroundPoint = square.center,
                    OpeningKind = closed ? TransitionOpeningKind.ClosedHatch : OpenKind
                };

                var top = closed
                    ? CurbHeight + UndergroundRoomHatchMeasures.LidThickness + UndergroundRoomHatchMeasures.BattenThickness
                    : HasLadder ? UndergroundRoomHatchMeasures.LadderHeight : CurbHeight;
                var area = new Bounds();
                area.SetMinMax(
                    new Vector3(square.xMin - CurbWidth, groundHeight - DevelopmentWorld2Builder.OpeningAreaClearance, square.yMin - CurbWidth),
                    new Vector3(square.xMax + CurbWidth, groundHeight + top + DevelopmentWorld2Builder.OpeningAreaClearance, square.yMax + CurbWidth));
                plan.Area = area;
                if (!closed)
                {
                    var volume = new Bounds();
                    volume.SetMinMax(
                        new Vector3(square.xMin + CurbWidth, groundHeight, square.yMin + CurbWidth),
                        new Vector3(square.xMax - CurbWidth, groundHeight + UndergroundRoomHatchMeasures.VolumeHeight, square.yMax - CurbWidth));
                    plan.Volume = volume;
                }

                Arrive(plan, anchor, facing, groundHeight, UndergroundRoomHatchMeasures.ArrivalDistance);
                PlaceBoxes(plan, square, facing, closed);
                return plan;
            }

            // The boxes, measured along the axis toward the open side and across it: the square's
            // back edge and front edge on the first, its two edges and its middle on the second.
            // Each is named by its role, the curbs, the ladder's rails, and the lid's planks on
            // the right or the left of someone who steps in from the open side.
            private void PlaceBoxes(UndergroundRoomEntrancePlan plan, Rect square, UndergroundRoomDirection openSide, bool closed)
            {
                var alongZ = openSide == UndergroundRoomDirection.North || openSide == UndergroundRoomDirection.South;
                var sign = openSide == UndergroundRoomDirection.North || openSide == UndergroundRoomDirection.East ? 1f : -1f;
                var low = alongZ ? square.yMin : square.xMin;
                var high = alongZ ? square.yMax : square.xMax;
                var back = sign > 0f ? low : high;
                var front = sign > 0f ? high : low;
                var acrossLow = alongZ ? square.xMin : square.yMin;
                var acrossHigh = alongZ ? square.xMax : square.yMax;
                var acrossMiddle = alongZ ? square.center.x : square.center.y;
                var width = alongZ ? square.width : square.height;

                // Seen from the open side, facing in, the right hand points along -across when the
                // low edge is on the right.
                var inward = -UndergroundRoomDirections.Plan(openSide);
                var right = new Vector2(inward.y, -inward.x);
                var lowIsRight = Vector2.Dot(right, alongZ ? Vector2.right : Vector2.up) < 0f;
                var lowSide = lowIsRight ? "Right" : "Left";
                var highSide = lowIsRight ? "Left" : "Right";

                Vector3 Point(float across, float y, float along) => alongZ ? new Vector3(across, y, along) : new Vector3(along, y, across);

                var curbOuter = back - (sign * CurbWidth);
                var frontOuter = closed ? front + (sign * CurbWidth) : front;
                var sideMiddle = (curbOuter + frontOuter) * 0.5f;
                var sideLength = Mathf.Abs(frontOuter - curbOuter);
                var curbY = CurbHeight * 0.5f;
                if (!closed)
                {
                    plan.Add("Opening", UndergroundRoomEntranceMaterial.Void, false, true,
                        new Vector3(square.center.x, 0f, square.center.y), new Vector3(square.width, 0f, square.height));
                }

                plan.Add("Curb" + lowSide, UndergroundRoomEntranceMaterial.Wood, true, false,
                    Point(acrossLow - (CurbWidth * 0.5f), curbY, sideMiddle),
                    Point(CurbWidth, CurbHeight, sideLength));
                plan.Add("CurbBack", UndergroundRoomEntranceMaterial.Wood, true, false,
                    Point(acrossMiddle, curbY, back - (sign * (CurbWidth * 0.5f))),
                    Point(width, CurbHeight, CurbWidth));
                plan.Add("Curb" + highSide, UndergroundRoomEntranceMaterial.Wood, true, false,
                    Point(acrossHigh + (CurbWidth * 0.5f), curbY, sideMiddle),
                    Point(CurbWidth, CurbHeight, sideLength));
                if (closed)
                {
                    PlaceLid(plan, Point, acrossMiddle, front, sign, width, sideMiddle, sideLength);
                    return;
                }

                plan.Add("Sill", UndergroundRoomEntranceMaterial.Wood, false, false,
                    Point(acrossMiddle, UndergroundRoomHatchMeasures.SillHeight * 0.5f, front + (sign * (CurbWidth * 0.5f))),
                    Point(width + (CurbWidth * 2f), UndergroundRoomHatchMeasures.SillHeight, CurbWidth));
                if (!HasLadder)
                {
                    return;
                }

                // The ladder's top rises above the square against the back curb.
                const float rail = UndergroundRoomHatchMeasures.LadderRail;
                const float railOffset = UndergroundRoomHatchMeasures.LadderRailOffset;
                const float ladderHeight = UndergroundRoomHatchMeasures.LadderHeight;
                var ladder = back + (sign * (rail * 0.5f));
                plan.Add("LadderRail" + lowSide, UndergroundRoomEntranceMaterial.Wood, false, false,
                    Point(acrossMiddle - railOffset, ladderHeight * 0.5f, ladder),
                    Point(rail, ladderHeight, rail));
                plan.Add("LadderRail" + highSide, UndergroundRoomEntranceMaterial.Wood, false, false,
                    Point(acrossMiddle + railOffset, ladderHeight * 0.5f, ladder),
                    Point(rail, ladderHeight, rail));
                for (var rung = 1; rung <= UndergroundRoomHatchMeasures.LadderRungs; rung++)
                {
                    plan.Add("LadderRung" + rung.ToString("00", CultureInfo.InvariantCulture), UndergroundRoomEntranceMaterial.Wood, false, false,
                        Point(acrossMiddle, UndergroundRoomHatchMeasures.LadderRungSpacing * rung, ladder),
                        Point((railOffset * 2f) - rail, UndergroundRoomHatchMeasures.LadderRungHeight, UndergroundRoomHatchMeasures.LadderRungDepth));
                }
            }

            // The closed look's fourth curb on the open side, and the lid on the curbs: planks
            // along the way in that collide, from the back curb's outer edge to the front curb's,
            // and two battens across them that do not.
            private static void PlaceLid(
                UndergroundRoomEntrancePlan plan,
                Func<float, float, float, Vector3> point,
                float acrossMiddle,
                float front,
                float sign,
                float width,
                float sideMiddle,
                float sideLength)
            {
                plan.Add("CurbFront", UndergroundRoomEntranceMaterial.Wood, true, false,
                    point(acrossMiddle, CurbHeight * 0.5f, front + (sign * (CurbWidth * 0.5f))),
                    point(width, CurbHeight, CurbWidth));

                const int planks = UndergroundRoomHatchMeasures.LidPlanks;
                var outer = width + (CurbWidth * 2f);
                var gap = UndergroundRoomHatchMeasures.LidGap;
                var plankWidth = (outer - (gap * (planks - 1))) / planks;
                var lidY = CurbHeight + (UndergroundRoomHatchMeasures.LidThickness * 0.5f);
                for (var plank = 0; plank < planks; plank++)
                {
                    // Counted from the low edge across, which lies on the right or the left.
                    var across = acrossMiddle - (outer * 0.5f) + (plankWidth * 0.5f) + (plank * (plankWidth + gap));
                    plan.Add("LidPlank" + (plank + 1).ToString("00", CultureInfo.InvariantCulture), UndergroundRoomEntranceMaterial.Wood, true, false,
                        point(across, lidY, sideMiddle),
                        point(plankWidth, UndergroundRoomHatchMeasures.LidThickness, sideLength));
                }

                var battenY = CurbHeight + UndergroundRoomHatchMeasures.LidThickness + (UndergroundRoomHatchMeasures.BattenThickness * 0.5f);
                var battenOffset = (sideLength * 0.5f) - UndergroundRoomHatchMeasures.BattenInset;
                foreach (var (role, offset) in new[] { ("LidBattenBack", -sign * battenOffset), ("LidBattenFront", sign * battenOffset) })
                {
                    plan.Add(role, UndergroundRoomEntranceMaterial.Wood, false, false,
                        point(acrossMiddle, battenY, sideMiddle + offset),
                        point(outer, UndergroundRoomHatchMeasures.BattenThickness, UndergroundRoomHatchMeasures.BattenWidth));
                }
            }
        }

        // A pit: the hatch's square, curbs, and sill without the ladder, which a character jumps
        // down into. It is the surface end of a drop and has no closed look.
        private sealed class PitEntrance : HatchEntrance
        {
            public override string Name
            {
                get { return "Pit"; }
            }

            public override bool HasClosedLook
            {
                get { return false; }
            }

            public override bool PairsWithDrop
            {
                get { return true; }
            }

            public override string PairingText
            {
                get { return "pairs with a drop"; }
            }

            protected override bool HasLadder
            {
                get { return false; }
            }

            protected override TransitionOpeningKind OpenKind
            {
                get { return TransitionOpeningKind.PitDown; }
            }

            public override bool PairsWith(UndergroundRoomOpeningKind kind)
            {
                return false;
            }
        }

        // A mouth: a framed niche against a rock face that leads into a room's passage, its
        // anchor the middle of its panel's front on the ground and its facing the way out of the
        // rock. A black panel on the face, black cheeks that make a niche NicheDepth deep in
        // front of it, timber posts and a lintel at the niche's mouth, a black floor, and rock
        // around the niche's sides, over it, and behind the panel, so in daylight it reads as a
        // mouth in an outcrop. Its end's volume is the niche's floor between the posts,
        // VolumeHeight high. Closed, boards are nailed across the niche's mouth and one black
        // collider closes it. Its boxes are in the frame's own space, in a group at the anchor
        // turned to the facing.
        private sealed class MouthEntrance : UndergroundRoomEntrance
        {
            public override string Name
            {
                get { return "Mouth"; }
            }

            public override bool HasClosedLook
            {
                get { return true; }
            }

            public override string PairingText
            {
                get { return "pairs with a Frame"; }
            }

            public override bool PairsWith(UndergroundRoomOpeningKind kind)
            {
                return kind == UndergroundRoomOpeningKind.Frame;
            }

            public override UndergroundRoomEntrancePlan Plan(Vector2 anchor, UndergroundRoomDirection facing, float groundHeight, bool closed)
            {
                const float width = UndergroundRoomMouthMeasures.Width;
                const float height = UndergroundRoomMouthMeasures.Height;
                const float post = UndergroundRoomMouthMeasures.Post;
                const float lintel = UndergroundRoomMouthMeasures.Lintel;
                const float depth = UndergroundRoomMouthMeasures.NicheDepth;
                const float panel = UndergroundRoomMouthMeasures.PanelThickness;
                const float casing = UndergroundRoomMouthMeasures.Casing;
                var yaw = (float)UndergroundRoomDirections.Yaw(facing);
                var panelFront = new Vector3(anchor.x, groundHeight, anchor.y);
                var plan = new UndergroundRoomEntrancePlan(this, closed)
                {
                    GroupPosition = panelFront,
                    GroupYaw = yaw,
                    OpeningKind = closed ? TransitionOpeningKind.BoardedMouth : TransitionOpeningKind.PassageEntrance
                };

                var inside = width - (post * 2f);
                var side = (width - post) * 0.5f;
                plan.Add("Panel", UndergroundRoomEntranceMaterial.Void, true, false,
                    new Vector3(0f, height * 0.5f, -panel * 0.5f), new Vector3(width, height, panel));
                plan.Add("CheekLeft", UndergroundRoomEntranceMaterial.Void, true, false,
                    new Vector3(-side, height * 0.5f, depth * 0.5f), new Vector3(post, height, depth));
                plan.Add("CheekRight", UndergroundRoomEntranceMaterial.Void, true, false,
                    new Vector3(side, height * 0.5f, depth * 0.5f), new Vector3(post, height, depth));
                plan.Add("Floor", UndergroundRoomEntranceMaterial.Void, false, false,
                    new Vector3(0f, 0.02f, depth * 0.5f), new Vector3(inside, 0.02f, depth));
                plan.Add("PostLeft", UndergroundRoomEntranceMaterial.Wood, true, false,
                    new Vector3(-side, (height - lintel) * 0.5f, depth + (post * 0.5f)), new Vector3(post, height - lintel, post));
                plan.Add("PostRight", UndergroundRoomEntranceMaterial.Wood, true, false,
                    new Vector3(side, (height - lintel) * 0.5f, depth + (post * 0.5f)), new Vector3(post, height - lintel, post));
                plan.Add("Lintel", UndergroundRoomEntranceMaterial.Wood, false, false,
                    new Vector3(0f, height - (lintel * 0.5f), depth + (post * 0.5f)), new Vector3(width, lintel, post));

                // Rock around the niche's sides and over it, and behind the panel. It has no
                // collider: the panel and the cheeks inside it collide.
                var casingLength = panel + depth;
                var casingZ = (depth - panel) * 0.5f;
                var casingSide = (width + casing) * 0.5f;
                plan.Add("CasingLeft", UndergroundRoomEntranceMaterial.Rock, false, false,
                    new Vector3(-casingSide, (height + casing) * 0.5f, casingZ), new Vector3(casing, height + casing, casingLength));
                plan.Add("CasingRight", UndergroundRoomEntranceMaterial.Rock, false, false,
                    new Vector3(casingSide, (height + casing) * 0.5f, casingZ), new Vector3(casing, height + casing, casingLength));
                plan.Add("CasingTop", UndergroundRoomEntranceMaterial.Rock, false, false,
                    new Vector3(0f, height + (casing * 0.5f), casingZ), new Vector3(width, casing, casingLength));
                plan.Add("CasingBack", UndergroundRoomEntranceMaterial.Rock, false, false,
                    new Vector3(0f, (height + casing) * 0.5f, -(panel + (casing * 0.5f))), new Vector3(width + (casing * 2f), height + casing, casing));

                if (closed)
                {
                    PlaceBoards(plan);
                }

                var rotation = Quaternion.Euler(0f, yaw, 0f);
                var volume = new Bounds(panelFront + (rotation * new Vector3(0f, UndergroundRoomMouthMeasures.VolumeHeight * 0.5f, depth * 0.5f)), Vector3.zero);
                volume.Encapsulate(panelFront + (rotation * new Vector3(-inside * 0.5f, 0f, 0f)));
                volume.Encapsulate(panelFront + (rotation * new Vector3(inside * 0.5f, UndergroundRoomMouthMeasures.VolumeHeight, depth)));
                if (!closed)
                {
                    plan.Volume = volume;
                }

                plan.GroundPoint = new Vector2(volume.center.x, volume.center.z);

                // The panel is drawn whole; the timber reaches the niche's mouth, Post beyond the
                // cheeks, and the closed look's boards lie on it. The rock around is no part of
                // the opening.
                var front = depth + post + (closed ? UndergroundRoomMouthMeasures.BoardThickness : 0f);
                var area = new Bounds(panelFront + (rotation * new Vector3(-width * 0.5f, -DevelopmentWorld2Builder.OpeningAreaClearance, -panel)), Vector3.zero);
                area.Encapsulate(panelFront + (rotation * new Vector3(width * 0.5f, height + DevelopmentWorld2Builder.OpeningAreaClearance, front)));
                plan.Area = area;
                Arrive(plan, anchor, facing, groundHeight, UndergroundRoomMouthMeasures.ArrivalDistance);
                return plan;
            }

            // Boards nailed across the posts' outer faces, which do not collide, and behind them
            // one black box between the posts from the floor to the lintel, which closes the
            // niche.
            private static void PlaceBoards(UndergroundRoomEntrancePlan plan)
            {
                const float width = UndergroundRoomMouthMeasures.Width;
                const float height = UndergroundRoomMouthMeasures.Height;
                const float post = UndergroundRoomMouthMeasures.Post;
                const float depth = UndergroundRoomMouthMeasures.NicheDepth;
                const float board = UndergroundRoomMouthMeasures.BoardThickness;
                var opening = height - UndergroundRoomMouthMeasures.Lintel;
                var spacing = opening / UndergroundRoomMouthMeasures.Boards;
                for (var index = 0; index < UndergroundRoomMouthMeasures.Boards; index++)
                {
                    plan.Add("Board" + (index + 1).ToString("00", CultureInfo.InvariantCulture), UndergroundRoomEntranceMaterial.Wood, false, false,
                        new Vector3(0f, spacing * (index + 0.5f), depth + post + (board * 0.5f)),
                        new Vector3(width, UndergroundRoomMouthMeasures.BoardHeight, board));
                }

                plan.Add("Barrier", UndergroundRoomEntranceMaterial.Void, true, false,
                    new Vector3(0f, opening * 0.5f, depth + (post * 0.5f)),
                    new Vector3(width - (post * 2f), opening, post));
            }
        }

        // Nothing is built: the surface end of the transition is built by other code and written
        // by hand in world.json.
        private sealed class CustomEntrance : UndergroundRoomEntrance
        {
            public override string Name
            {
                get { return "Custom"; }
            }

            public override bool IsCustom
            {
                get { return true; }
            }

            public override bool HasClosedLook
            {
                get { return false; }
            }

            public override string PairingText
            {
                get { return "pairs with any opening"; }
            }

            public override bool PairsWith(UndergroundRoomOpeningKind kind)
            {
                return true;
            }

            public override UndergroundRoomEntrancePlan Plan(Vector2 anchor, UndergroundRoomDirection facing, float groundHeight, bool closed)
            {
                throw new InvalidOperationException("The entrance Custom is built by other code; it has no plan.");
            }
        }
    }

    // The measures of a hatch and a pit, in meters.
    internal static class UndergroundRoomHatchMeasures
    {
        // The square's side, and the curb around it, CurbWidth wide and higher than a step.
        public const float Size = 2f;
        public const float CurbWidth = 0.3f;
        public const float CurbHeight = 0.5f;

        // The sill on the open side and the ladder's top.
        public const float SillHeight = 0.06f;
        public const float LadderHeight = 1f;

        // The end's volume is the square inset by CurbWidth, from the ground to this high above it.
        public const float VolumeHeight = 2f;

        // The arrival lies this far from the anchor toward the facing.
        public const float ArrivalDistance = 2f;

        // The ladder's two rails stand this far from the square's middle across the open side,
        // and its rungs rise every LadderRungSpacing.
        public const float LadderRailOffset = 0.42f;
        public const float LadderRail = 0.06f;
        public const float LadderRungSpacing = 0.3f;
        public const int LadderRungs = 3;
        public const float LadderRungHeight = 0.05f;
        public const float LadderRungDepth = 0.04f;

        // The closed lid: planks with gaps between them across the curbs' outer edges, and two
        // battens across the planks, BattenInset in from the lid's back and front.
        public const int LidPlanks = 4;
        public const float LidGap = 0.04f;
        public const float LidThickness = 0.06f;
        public const float BattenThickness = 0.04f;
        public const float BattenWidth = 0.12f;
        public const float BattenInset = 0.4f;
    }

    // The measures of a mouth, in meters.
    internal static class UndergroundRoomMouthMeasures
    {
        // The framed opening against the rock face: a black panel PanelThickness thick on the
        // face, black cheeks that make a niche NicheDepth deep in front of it, and timber posts
        // and a lintel at the niche's mouth.
        public const float Width = 2.4f;
        public const float Height = 2.6f;
        public const float Post = 0.25f;
        public const float Lintel = 0.2f;
        public const float NicheDepth = 1.4f;
        public const float PanelThickness = 0.7f;

        // The rock around the niche, this thick.
        public const float Casing = 0.4f;

        // The niche's floor is the end's volume, this high.
        public const float VolumeHeight = 2.2f;

        // The arrival lies this far from the anchor toward the facing: 1.5 m in front of the
        // niche, 1.5 m from the end's volume.
        public const float ArrivalDistance = NicheDepth + 1.5f;

        // The closed look's boards across the niche's mouth.
        public const int Boards = 4;
        public const float BoardHeight = 0.3f;
        public const float BoardThickness = 0.05f;
    }

    internal enum UndergroundRoomEntranceMaterial
    {
        Wood,
        Rock,

        // The unlit black, which casts no shadow.
        Void
    }

    // A box of an entrance: its role, the end of its object's name, its material, whether it
    // collides, whether it is a decal on the ground, and its center and size in its group's space.
    internal readonly struct UndergroundRoomEntranceBox
    {
        public UndergroundRoomEntranceBox(string role, UndergroundRoomEntranceMaterial material, bool collides, bool decal, Vector3 center, Vector3 size)
        {
            Role = role;
            Material = material;
            Collides = collides;
            Decal = decal;
            Center = center;
            Size = size;
        }

        public string Role { get; }

        public UndergroundRoomEntranceMaterial Material { get; }

        public bool Collides { get; }

        // A decal lies on the ground with its center's x and z and its size's x and z.
        public bool Decal { get; }

        public Vector3 Center { get; }

        public Vector3 Size { get; }
    }

    // An entrance placed at its anchor: its group's place and turn, its boxes in the group's
    // space in the order they are built, and in world space its transition end, its opening's
    // kind, ground point, and click area.
    internal sealed class UndergroundRoomEntrancePlan
    {
        private readonly List<UndergroundRoomEntranceBox> boxes = new List<UndergroundRoomEntranceBox>();

        public UndergroundRoomEntrancePlan(UndergroundRoomEntrance entrance, bool closed)
        {
            Entrance = entrance;
            Closed = closed;
        }

        public UndergroundRoomEntrance Entrance { get; }

        // Whether the entrance stands in its closed look: its end is arrival only.
        public bool Closed { get; }

        public Vector3 GroupPosition { get; set; }

        public float GroupYaw { get; set; }

        public IReadOnlyList<UndergroundRoomEntranceBox> Boxes
        {
            get { return boxes; }
        }

        // The end's volume, null when the entrance is closed.
        public Bounds? Volume { get; set; }

        public Vector3 Arrival { get; set; }

        public float ArrivalYaw { get; set; }

        public TransitionOpeningKind OpeningKind { get; set; }

        // A point on the ground inside the volume, by which the open opening is named.
        public Vector2 GroundPoint { get; set; }

        public Bounds Area { get; set; }

        public void Add(string role, UndergroundRoomEntranceMaterial material, bool collides, bool decal, Vector3 center, Vector3 size)
        {
            boxes.Add(new UndergroundRoomEntranceBox(role, material, collides, decal, center, size));
        }
    }
}
