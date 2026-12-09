using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mmorpg.WorldData.Worlds;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // Every place and every transition end of a World's underground rooms from their maps alone,
    // without a scene, as Underground Room Authoring in docs/DEVELOPMENT_WORLDS.md describes: a
    // room's place is its map's origin and size, the end of an opening in the room follows from
    // its piece, the end of a drop from its cell, and the end on the surface from the entrance of
    // the library at its anchor. The sync command writes the plan into world.json, the room
    // builder requires world.json to hold it, and the tests compare both with it.
    internal static class UndergroundRoomPlanner
    {
        // The end of a Frame's or a Shaft's transition in the room: its volume reaches this far
        // below the floor and this high above it, and its arrival lies this far into the room
        // from the wall's line.
        public const float FrameVolumeBelowFloor = 0.2f;
        public const float FrameVolumeAboveFloor = 2.2f;
        public const float FrameArrivalDistance = 1.5f;

        // A StairUp's end: its volume on its two highest steps reaches this far below the
        // flight's top and this high above it, and its arrival lies this far into the room from
        // the stair's edge.
        public const float StairUpVolumeBelowTop = 0.5f;
        public const float StairUpVolumeAboveTop = 2f;
        public const float StairUpArrivalDistance = 1f;

        // A StairDown's end: its volume on its three lowest steps reaches this far below the
        // lowest step's top and is this high, and its arrival lies this far into the room from the
        // stair's edge, in its entry cell.
        public const float StairDownVolumeBelowStep = 0.2f;
        public const float StairDownVolumeHeight = 1.2f;
        public const float StairDownArrivalDistance = 1f;

        // The steps of a StairUp and of a StairDown that hold the volume.
        private const int StairUpVolumeSteps = 2;
        private const int StairDownVolumeSteps = 3;

        // Plans every room of the maps and the transitions of their openings and drops, in the
        // ordinal order of the rooms and then of their openings and drops as the maps list them.
        // The surface ends stand in the World's surface places, and the arrival of every opening's
        // end in its room on free floor. Throws with every error.
        public static UndergroundRoomWorldPlan Plan(IReadOnlyList<UndergroundRoomMap> maps, float groundHeight, IReadOnlyList<WorldPlaceDocument> places)
        {
            var errors = new List<string>();
            var rooms = new List<UndergroundRoomPlannedRoom>();
            foreach (var map in maps.OrderBy(candidate => candidate.PlaceId, StringComparer.Ordinal))
            {
                var mapErrors = map.Validate();
                if (mapErrors.Count > 0)
                {
                    errors.AddRange(mapErrors);
                    continue;
                }

                rooms.Add(new UndergroundRoomPlannedRoom(map, map.CreateGrid()));
            }

            if (errors.Count > 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
            }

            var transitions = new List<UndergroundRoomPlannedTransition>();
            var pending = new Dictionary<string, UndergroundRoomPlannedEnd>(StringComparer.Ordinal);
            var owners = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var room in rooms)
            {
                var map = room.Map;
                for (var index = 0; index < room.Grid.Openings.Count; index++)
                {
                    var opening = room.Grid.Openings[index];
                    var document = map.Openings[index];
                    var end = OpeningEnd(map, room.Grid, opening, groundHeight);
                    var name = map.FilePath + ": the opening '" + opening.Mark + "'";
                    CheckArrival(map, room.Grid, opening, end, name, errors);
                    if (document.surface == null)
                    {
                        Pair(transitions, pending, owners, opening.TransitionId, end, name, errors);
                        continue;
                    }

                    if (!Claim(owners, pending, opening.TransitionId, name, errors))
                    {
                        continue;
                    }

                    var surface = SurfaceEnd(document.surface, UndergroundRoomMap.LeadsOnlyOut(document), groundHeight, places, name, errors);
                    if (surface != null)
                    {
                        transitions.Add(new UndergroundRoomPlannedTransition(opening.TransitionId, surface, end));
                    }
                }

                foreach (var drop in map.Drops)
                {
                    var name = map.FilePath + ": the drop '" + drop.mark + "'";
                    if (!Claim(owners, pending, drop.transition, name, errors))
                    {
                        continue;
                    }

                    var surface = SurfaceEnd(drop.surface, false, groundHeight, places, name, errors);
                    if (surface != null)
                    {
                        transitions.Add(new UndergroundRoomPlannedTransition(drop.transition, surface, DropEnd(map, room.Grid, drop, groundHeight)));
                    }
                }
            }

            foreach (var end in pending.Values)
            {
                errors.Add(end.Source + " names the transition '" + end.TransitionId + "' without a surface, but no other room map has an opening "
                    + "that names it; give the opening a surface or open the other room's way with the same transition.");
            }

            if (errors.Count > 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
            }

            return new UndergroundRoomWorldPlan(rooms, transitions);
        }

        // The end of an opening's transition in its room, which can always be entered.
        public static UndergroundRoomPlannedEnd OpeningEnd(UndergroundRoomMap map, UndergroundRoomGrid grid, UndergroundRoomOpening opening, float groundHeight)
        {
            var inward = UndergroundRoomDirections.Opposite(opening.Toward);
            var floor = groundHeight + UndergroundRoomLayout.Height(grid.Level(opening.Entry));
            var edge = UndergroundRoomLayout.CellCenter(opening.Entry, grid.Rows)
                + (UndergroundRoomDirections.Plan(opening.Toward) * (UndergroundRoomMap.CellSize * 0.5f));
            var origin = map.Origin;
            var piece = new Vector3(origin.x + edge.x, floor, origin.y + edge.y);
            var yaw = UndergroundRoomDirections.Yaw(inward);
            Bounds volume;
            float arrivalDistance;
            switch (opening.Kind)
            {
                case UndergroundRoomOpeningKind.StairUp:
                {
                    const float half = UndergroundRoomBuilder.StairUpWidth * 0.5f;
                    var top = floor + (UndergroundRoomBuilder.StairUpSteps * UndergroundRoomBuilder.StairUpRise);
                    volume = Box(piece, yaw,
                        new Vector3(-half, 0f, -UndergroundRoomBuilder.StairUpLength),
                        new Vector3(half, 0f, -(UndergroundRoomBuilder.StairUpLength - (StairUpVolumeSteps * UndergroundRoomBuilder.StairUpTread))),
                        top - StairUpVolumeBelowTop,
                        top + StairUpVolumeAboveTop);
                    arrivalDistance = StairUpArrivalDistance;
                    break;
                }

                case UndergroundRoomOpeningKind.StairDown:
                {
                    const float half = UndergroundRoomBuilder.StairDownWellWidth * 0.5f;
                    const float length = UndergroundRoomBuilder.StairDownWellLength;
                    var lowestStep = floor - (UndergroundRoomBuilder.StairDownSteps * UndergroundRoomBuilder.StairDownRise);
                    var bottom = lowestStep - StairDownVolumeBelowStep;
                    volume = Box(piece, yaw,
                        new Vector3(-half, 0f, -length),
                        new Vector3(half, 0f, -(length - (StairDownVolumeSteps * UndergroundRoomBuilder.StairDownTread))),
                        bottom,
                        bottom + StairDownVolumeHeight);
                    arrivalDistance = StairDownArrivalDistance;
                    break;
                }

                default:
                {
                    const float half = UndergroundRoomBuilder.FrameOpening * 0.5f;
                    volume = Box(piece, yaw,
                        new Vector3(-half, 0f, -UndergroundRoomBuilder.FrameNiche),
                        new Vector3(half, 0f, 0f),
                        floor - FrameVolumeBelowFloor,
                        floor + FrameVolumeAboveFloor);
                    arrivalDistance = FrameArrivalDistance;
                    break;
                }
            }

            var arrival = new Vector2(piece.x, piece.z) + (UndergroundRoomDirections.Plan(inward) * arrivalDistance);
            return new UndergroundRoomPlannedEnd(
                map.PlaceId,
                true,
                volume,
                new Vector3(arrival.x, floor, arrival.y),
                yaw,
                null,
                opening.TransitionId,
                map.FilePath + ": the opening '" + opening.Mark + "'");
        }

        // The arrival of an opening's end in its room stands on a cell of floor without a piece,
        // at the level of the opening's entry cell, so a character arriving stands on the floor.
        // Every opening's arrival lies in its entry cell, which the map's rules hold flat at the
        // opening's level but let hold a piece; the check also holds should an arrival lie
        // beyond it. A drop needs no check: its mark is the floor of its cell.
        private static void CheckArrival(
            UndergroundRoomMap map,
            UndergroundRoomGrid grid,
            UndergroundRoomOpening opening,
            UndergroundRoomPlannedEnd end,
            string name,
            List<string> errors)
        {
            var origin = map.Origin;
            var cell = new Vector2Int(
                Mathf.FloorToInt((end.Arrival.x - origin.x) / UndergroundRoomMap.CellSize),
                grid.Rows - 1 - Mathf.FloorToInt((end.Arrival.z - origin.y) / UndergroundRoomMap.CellSize));
            var level = grid.Level(opening.Entry);
            var problem = ArrivalProblem(grid, cell, level);
            if (problem == null)
            {
                return;
            }

            var cellName = UndergroundRoomMap.CellName(cell);
            errors.Add(name + " arrives at x " + Meters(end.Arrival.x) + ", y " + Meters(end.Arrival.y) + ", z " + Meters(end.Arrival.z)
                + ", in the cell at " + cellName + ", which " + problem + "; " + ArrivalRule(opening.Kind)
                + ", so the cell at " + cellName + " must be free floor (.) at level " + level.ToString(CultureInfo.InvariantCulture) + ".");
        }

        // What keeps a character from standing on the cell at the level, or null.
        private static string ArrivalProblem(UndergroundRoomGrid grid, Vector2Int cell, int level)
        {
            if (!grid.Contains(cell))
            {
                return "lies outside the map";
            }

            switch (grid.Kind(cell))
            {
                case UndergroundRoomCellKind.Floor:
                {
                    var cellLevel = grid.Level(cell);
                    return cellLevel == level
                        ? null
                        : "is floor at level " + cellLevel.ToString(CultureInfo.InvariantCulture) + ", not at the opening's level";
                }

                case UndergroundRoomCellKind.Rock:
                    return "is rock";
                case UndergroundRoomCellKind.Prop:
                    return "holds a piece";
                case UndergroundRoomCellKind.Stair:
                    return "is a slope cell";
                case UndergroundRoomCellKind.Half:
                    return "is a half cell";
                case UndergroundRoomCellKind.Chasm:
                    return "is a chasm cell";
                case UndergroundRoomCellKind.Bridge:
                    return "is a bridge cell";
                default:
                    return "is a cell of an opening";
            }
        }

        // Where the arrival of the opening's kind lies.
        private static string ArrivalRule(UndergroundRoomOpeningKind kind)
        {
            switch (kind)
            {
                case UndergroundRoomOpeningKind.StairUp:
                    return "a " + UndergroundRoomMap.StairUpPiece + "'s arrival lies " + Meters(StairUpArrivalDistance) + " m into the room from the stair's edge";
                case UndergroundRoomOpeningKind.StairDown:
                    return "a " + UndergroundRoomMap.StairDownPiece + "'s arrival lies " + Meters(StairDownArrivalDistance) + " m into the room from the stair's edge, in its entry cell";
                default:
                    return "a " + UndergroundRoomOpeningKinds.Piece(kind) + "'s arrival lies " + Meters(FrameArrivalDistance) + " m into the room from the wall's line";
            }
        }

        // The end of a drop's transition in its room: arrival only, at the middle of its cell and
        // the cell's height, facing the drop's facing.
        public static UndergroundRoomPlannedEnd DropEnd(UndergroundRoomMap map, UndergroundRoomGrid grid, UndergroundRoomDropDocument drop, float groundHeight)
        {
            var cell = map.DropCell(drop);
            var center = UndergroundRoomLayout.CellCenter(cell, grid.Rows);
            UndergroundRoomDirections.TryParse(drop.facing, out var facing);
            var origin = map.Origin;
            return new UndergroundRoomPlannedEnd(
                map.PlaceId,
                true,
                null,
                new Vector3(origin.x + center.x, groundHeight + UndergroundRoomLayout.Height(grid.Level(cell)), origin.y + center.y),
                UndergroundRoomDirections.Yaw(facing),
                null,
                drop.transition,
                map.FilePath + ": the drop '" + drop.mark + "'");
        }

        // The id of the surface place that holds the point, or null.
        public static string SurfacePlaceAt(IReadOnlyList<WorldPlaceDocument> places, Vector2 point)
        {
            foreach (var place in places)
            {
                if (place != null && string.Equals(place.kind, WorldPlaceKinds.Surface, StringComparison.Ordinal)
                    && place.bounds != null && WorldPlaces.Contains(place.bounds, point.x, point.y))
                {
                    return place.id;
                }
            }

            return null;
        }

        private static UndergroundRoomPlannedEnd SurfaceEnd(
            UndergroundRoomSurfaceDocument surface,
            bool closed,
            float groundHeight,
            IReadOnlyList<WorldPlaceDocument> places,
            string name,
            List<string> errors)
        {
            UndergroundRoomEntrance.TryFind(surface.entrance, out var entrance);
            if (entrance.IsCustom)
            {
                return UndergroundRoomPlannedEnd.Custom(name);
            }

            UndergroundRoomDirections.TryParse(surface.facing, out var facing);
            var anchor = new Vector2(surface.x, surface.z);
            var placeId = SurfacePlaceAt(places, anchor);
            if (placeId == null)
            {
                errors.Add(name + " has the entrance " + entrance.Name + " at x " + Meters(anchor.x) + ", z " + Meters(anchor.y)
                    + ", which lies in no surface place; " + SurfaceBoundsText(places) + ".");
                return null;
            }

            var plan = entrance.Plan(anchor, facing, groundHeight, closed);
            return new UndergroundRoomPlannedEnd(placeId, false, plan.Volume, plan.Arrival, plan.ArrivalYaw, plan, null, name);
        }

        // An end of a transition between two rooms waits for the other room's end; the second
        // completes it, the lower place id first.
        private static void Pair(
            List<UndergroundRoomPlannedTransition> transitions,
            Dictionary<string, UndergroundRoomPlannedEnd> pending,
            Dictionary<string, string> owners,
            string transitionId,
            UndergroundRoomPlannedEnd end,
            string name,
            List<string> errors)
        {
            if (owners.TryGetValue(transitionId, out var owner))
            {
                errors.Add(name + " names the transition '" + transitionId + "', which " + owner
                    + " leads to the surface; a transition between two rooms has no surface on either opening.");
                return;
            }

            if (!pending.TryGetValue(transitionId, out var first))
            {
                pending.Add(transitionId, end);
                return;
            }

            if (string.Equals(first.PlaceId, end.PlaceId, StringComparison.Ordinal))
            {
                errors.Add(name + " names the transition '" + transitionId + "' a second time in its room.");
                return;
            }

            pending.Remove(transitionId);
            owners.Add(transitionId, first.Source + " and " + name);
            var ordered = string.CompareOrdinal(first.PlaceId, end.PlaceId) < 0 ? (first, end) : (end, first);
            transitions.Add(new UndergroundRoomPlannedTransition(transitionId, ordered.Item1, ordered.Item2));
        }

        // A transition with a surface is named by this opening or drop alone.
        private static bool Claim(Dictionary<string, string> owners, Dictionary<string, UndergroundRoomPlannedEnd> pending, string transitionId, string name, List<string> errors)
        {
            if (owners.TryGetValue(transitionId, out var owner))
            {
                errors.Add(name + " names the transition '" + transitionId + "', which " + owner + " names already; "
                    + "a transition with a surface has its one end underground in one room.");
                return false;
            }

            if (pending.TryGetValue(transitionId, out var other))
            {
                errors.Add(name + " names the transition '" + transitionId + "', which " + other.Source + " names without a surface; "
                    + "a transition with a surface has its one end underground in one room.");
                pending.Remove(transitionId);
                return false;
            }

            owners.Add(transitionId, name);
            return true;
        }

        // The world box between two points of a piece's frame, from bottom to top.
        private static Bounds Box(Vector3 piece, int yaw, Vector3 first, Vector3 second, float bottom, float top)
        {
            var a = piece + UndergroundRoomLayout.Turn(first, yaw);
            var b = piece + UndergroundRoomLayout.Turn(second, yaw);
            var box = new Bounds();
            box.SetMinMax(
                new Vector3(Mathf.Min(a.x, b.x), bottom, Mathf.Min(a.z, b.z)),
                new Vector3(Mathf.Max(a.x, b.x), top, Mathf.Max(a.z, b.z)));
            return box;
        }

        private static string SurfaceBoundsText(IReadOnlyList<WorldPlaceDocument> places)
        {
            var surfaces = new List<string>();
            foreach (var place in places)
            {
                if (place != null && string.Equals(place.kind, WorldPlaceKinds.Surface, StringComparison.Ordinal) && place.bounds != null)
                {
                    surfaces.Add("'" + place.id + "' holds x " + Meters(place.bounds.minimumX) + " to " + Meters(place.bounds.maximumX)
                        + " and z " + Meters(place.bounds.minimumZ) + " to " + Meters(place.bounds.maximumZ));
                }
            }

            return surfaces.Count == 0 ? "the World has no surface place" : UndergroundRoomText.List(surfaces, "and");
        }

        public static string Meters(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }
    }

    // The plan of a World's rooms and their transitions.
    internal sealed class UndergroundRoomWorldPlan
    {
        public UndergroundRoomWorldPlan(IReadOnlyList<UndergroundRoomPlannedRoom> rooms, IReadOnlyList<UndergroundRoomPlannedTransition> transitions)
        {
            Rooms = rooms;
            Transitions = transitions;
        }

        // In the ordinal order of their place ids.
        public IReadOnlyList<UndergroundRoomPlannedRoom> Rooms { get; }

        public IReadOnlyList<UndergroundRoomPlannedTransition> Transitions { get; }

        public UndergroundRoomPlannedTransition Transition(string id)
        {
            foreach (var transition in Transitions)
            {
                if (string.Equals(transition.Id, id, StringComparison.Ordinal))
                {
                    return transition;
                }
            }

            return null;
        }
    }

    // A room of the plan: its map, its grid, and its place's bounds, the map's origin and size.
    internal sealed class UndergroundRoomPlannedRoom
    {
        public UndergroundRoomPlannedRoom(UndergroundRoomMap map, UndergroundRoomGrid grid)
        {
            Map = map;
            Grid = grid;
            var origin = map.Origin;
            var size = map.Size;
            Bounds = new WorldBoundsDocument
            {
                minimumX = origin.x,
                maximumX = origin.x + size.x,
                minimumZ = origin.y,
                maximumZ = origin.y + size.y
            };
        }

        public UndergroundRoomMap Map { get; }

        public UndergroundRoomGrid Grid { get; }

        public string PlaceId
        {
            get { return Map.PlaceId; }
        }

        public WorldBoundsDocument Bounds { get; }
    }

    // A transition of the plan with its two ends in the order a new transition gets them: the end
    // outside the room first, and of two rooms the lower place id first.
    internal sealed class UndergroundRoomPlannedTransition
    {
        public UndergroundRoomPlannedTransition(string id, UndergroundRoomPlannedEnd first, UndergroundRoomPlannedEnd second)
        {
            Id = id;
            Ends = new[] { first, second };
        }

        public string Id { get; }

        public IReadOnlyList<UndergroundRoomPlannedEnd> Ends { get; }
    }

    // An end of a planned transition: its place, whether it lies in a room, its volume, null when
    // it is arrival only, and its arrival, all in world space. A surface end has its entrance's
    // plan; a custom one has neither place nor values, which world.json holds by hand.
    internal sealed class UndergroundRoomPlannedEnd
    {
        public UndergroundRoomPlannedEnd(
            string placeId,
            bool inRoom,
            Bounds? volume,
            Vector3 arrival,
            float arrivalYaw,
            UndergroundRoomEntrancePlan entrance,
            string transitionId,
            string source)
        {
            PlaceId = placeId;
            InRoom = inRoom;
            Volume = volume;
            Arrival = arrival;
            ArrivalYaw = arrivalYaw;
            Entrance = entrance;
            TransitionId = transitionId;
            Source = source;
        }

        public string PlaceId { get; }

        public bool InRoom { get; }

        public bool IsCustom { get; private set; }

        public bool ArrivalOnly
        {
            get { return !IsCustom && !Volume.HasValue; }
        }

        public Bounds? Volume { get; }

        public Vector3 Arrival { get; }

        public float ArrivalYaw { get; }

        // The entrance's plan of a surface end, else null.
        public UndergroundRoomEntrancePlan Entrance { get; }

        public string TransitionId { get; }

        // The file and the mark that give the end, for messages.
        public string Source { get; }

        public static UndergroundRoomPlannedEnd Custom(string source)
        {
            return new UndergroundRoomPlannedEnd(null, false, null, Vector3.zero, 0f, null, null, source) { IsCustom = true };
        }

        // The end as world.json holds it, its numbers as the sync writes them.
        public WorldTransitionEndDocument ToDocument()
        {
            if (IsCustom)
            {
                throw new InvalidOperationException("A custom end is written by hand.");
            }

            var end = new WorldTransitionEndDocument
            {
                placeId = PlaceId,
                arrivalOnly = ArrivalOnly,
                arrival = new WorldArrivalDocument
                {
                    x = Arrival.x,
                    y = Arrival.y,
                    z = Arrival.z,
                    yawDegrees = ArrivalYaw
                }
            };

            if (Volume.HasValue)
            {
                var volume = Volume.Value;
                end.volume = new WorldVolumeDocument
                {
                    minimumX = volume.min.x,
                    maximumX = volume.max.x,
                    minimumY = volume.min.y,
                    maximumY = volume.max.y,
                    minimumZ = volume.min.z,
                    maximumZ = volume.max.z
                };
            }

            return end;
        }
    }
}
