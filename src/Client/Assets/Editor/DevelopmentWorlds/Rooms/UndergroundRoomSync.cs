using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Editor;
using Mmorpg.WorldData.Worlds;
using UnityEditor;
using UnityEngine;

namespace Mmorpg.Client.Editor
{
    // Sync Rooms To Manifest: writes a World's underground rooms from their maps into its
    // world.json, as Underground Room Authoring in docs/DEVELOPMENT_WORLDS.md describes. Every
    // underground place is a room of a map, and every transition with an end in one comes from
    // the planner; the surface end of a Custom entrance is kept as world.json holds it. What
    // does not come from maps stays untouched, places and transitions keep their positions and a
    // transition its ends' order, new ones are appended, and those whose map or opening is gone
    // are removed. The file keeps its form, and nothing is written when its text is unchanged.
    // It also writes the room list, rooms/room-list.md, a table of every room and its ways.
    internal static class UndergroundRoomSync
    {
        public const string MenuPath = "MMORPG/Tools/Development Worlds/Sync Rooms To Manifest";

        // The end of an error that world.json does not match the maps.
        public const string RunTheSync = "run " + MenuPath + " or the World's rebuild, which runs it";

        // The generated room list in a World's room map directory.
        public const string RoomListName = "room-list.md";

        [MenuItem(MenuPath)]
        private static void SyncFromMenu()
        {
            var root = RepositoryLayout.ContentRoot(RepositoryLayout.FindRoot());
            foreach (var worldId in ContentLayout.ListWorldIds(ContentLayout.WorldsDirectory(root)))
            {
                var result = Sync(ContentLayout.WorldDirectory(root, worldId));
                Debug.Log("[ROOM SYNC] " + worldId + ": world.json " + (result.ManifestChanged ? "written" : "unchanged")
                    + (result.RoomListText == null ? "." : ", " + RoomListName + " " + (result.RoomListChanged ? "written." : "unchanged.")));
            }
        }

        [MenuItem(MenuPath, true)]
        private static bool ValidateSyncFromMenu()
        {
            return !EditorApplication.isPlayingOrWillChangePlaymode;
        }

        // Syncs the World of the content, which the rebuild of a development World calls first.
        public static UndergroundRoomSyncResult SyncWorld(string worldId)
        {
            return Sync(ContentLayout.WorldDirectory(RepositoryLayout.ContentRoot(RepositoryLayout.FindRoot()), worldId));
        }

        // Computes the sync of the World in the directory and writes what changed, logging every
        // removal.
        public static UndergroundRoomSyncResult Sync(string worldDirectory)
        {
            var result = Compute(worldDirectory);
            if (result.ManifestChanged)
            {
                File.WriteAllText(result.ManifestPath, result.ManifestText, new UTF8Encoding(false));
            }

            if (result.RoomListChanged)
            {
                File.WriteAllText(result.RoomListPath, result.RoomListText, new UTF8Encoding(false));
            }

            foreach (var removal in result.Removals)
            {
                Debug.Log("[ROOM SYNC] " + removal);
            }

            return result;
        }

        // What the sync would write for the World in the directory, without writing it. Throws
        // with every error, among them the validator's when the result is no valid World.
        public static UndergroundRoomSyncResult Compute(string worldDirectory)
        {
            return Compute(worldDirectory, LoadMaps(worldDirectory), out _);
        }

        internal static UndergroundRoomSyncResult Compute(string worldDirectory, IReadOnlyList<UndergroundRoomMap> maps,
            out UndergroundRoomWorldPlan plan, float? extendNorthTo = null)
        {
            var manifestPath = Path.Combine(worldDirectory, WorldManifestFormat.FileName);
            var original = File.ReadAllText(manifestPath);
            var tree = UndergroundRoomJson.Parse(original);
            var manifest = JsonUtility.FromJson<WorldManifestDocument>(original);
            if (extendNorthTo.HasValue && extendNorthTo.Value > manifest.bounds.maximumZ)
            {
                manifest.bounds.maximumZ = extendNorthTo.Value;
                tree.Get("bounds").Set("maximumZ", UndergroundRoomJson.Number(extendNorthTo.Value));
            }

            plan = UndergroundRoomPlanner.Plan(maps, manifest.groundHeight, manifest.places);
            var errors = new List<string>();
            CheckRooms(manifest, plan, manifestPath, errors);
            var removals = new List<string>();
            var places = tree.Get("places");
            var transitions = tree.Get("transitions");
            if (places == null || places.Kind != UndergroundRoomJsonKind.Array
                || transitions == null || transitions.Kind != UndergroundRoomJsonKind.Array)
            {
                throw new InvalidDataException(manifestPath + " needs the arrays places and transitions.");
            }

            var undergroundIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var place in manifest.places)
            {
                if (string.Equals(place.kind, WorldPlaceKinds.Underground, StringComparison.Ordinal))
                {
                    undergroundIds.Add(place.id);
                }
            }

            foreach (var room in plan.Rooms)
            {
                undergroundIds.Add(room.PlaceId);
            }

            var syncedPlaces = SyncPlaces(places, plan, manifestPath, removals, errors);
            var syncedTransitions = SyncTransitions(transitions, plan, undergroundIds, manifestPath, removals, errors);
            if (errors.Count > 0)
            {
                throw new InvalidOperationException(string.Join(Environment.NewLine, errors));
            }

            tree.Set("places", syncedPlaces);
            tree.Set("transitions", syncedTransitions);
            // The file keeps its line endings and its own end: only the written tree is converted.
            var body = tree.Write();
            if (original.Contains("\r\n"))
            {
                body = body.Replace("\n", "\r\n");
            }

            var text = body + original.Substring(original.TrimEnd().Length);

            try
            {
                WorldManifestValidator.Validate(JsonUtility.FromJson<WorldManifestDocument>(text));
            }
            catch (WorldManifestValidationException exception)
            {
                throw new InvalidOperationException(manifestPath + " would be no valid World after the sync, so nothing was written: "
                    + exception.Message, exception);
            }

            var mapDirectory = UndergroundRoomMap.Directory(worldDirectory);
            string roomListPath = null;
            string roomList = null;
            var roomListChanged = false;
            if (Directory.Exists(mapDirectory) || maps.Count > 0)
            {
                roomListPath = Path.Combine(mapDirectory, RoomListName);
                roomList = RoomList(manifest.worldId, plan);
                roomListChanged = !File.Exists(roomListPath) || !string.Equals(File.ReadAllText(roomListPath), roomList, StringComparison.Ordinal);
            }

            return new UndergroundRoomSyncResult(
                manifestPath,
                text,
                !string.Equals(text, original, StringComparison.Ordinal),
                roomListPath,
                roomList,
                roomListChanged,
                removals);
        }

        // Every room map of the World in the directory, in the ordinal order of their place ids;
        // none when it has no room map directory. The room list beside them is no map.
        public static IReadOnlyList<UndergroundRoomMap> LoadMaps(string worldDirectory)
        {
            var directory = UndergroundRoomMap.Directory(worldDirectory);
            if (!Directory.Exists(directory))
            {
                return Array.Empty<UndergroundRoomMap>();
            }

            return Directory.GetFiles(directory, "*.json")
                .OrderBy(path => Path.GetFileNameWithoutExtension(path), StringComparer.Ordinal)
                .Select(UndergroundRoomMap.Load)
                .ToArray();
        }

        // The plan of the World in the directory, for the manifest it has.
        public static UndergroundRoomWorldPlan Plan(string worldDirectory, WorldManifestDocument manifest)
        {
            return UndergroundRoomPlanner.Plan(LoadMaps(worldDirectory), manifest.groundHeight, manifest.places);
        }

        // Every room lies in the World's bounds north of the underground area's start, and at
        // least MinimumUndergroundSpacing from every other room.
        private static void CheckRooms(WorldManifestDocument manifest, UndergroundRoomWorldPlan plan, string manifestPath, List<string> errors)
        {
            var world = manifest.bounds;
            foreach (var room in plan.Rooms)
            {
                var bounds = room.Bounds;
                if (manifest.places.Any(place => string.Equals(place.id, room.PlaceId, StringComparison.Ordinal)
                    && !string.Equals(place.kind, WorldPlaceKinds.Underground, StringComparison.Ordinal)))
                {
                    errors.Add(room.Map.FilePath + ": the room's id '" + room.PlaceId + "' is the id of a place of "
                        + manifestPath + " that is not underground; rename the map.");
                }

                if (bounds.minimumZ < manifest.undergroundStartZ)
                {
                    errors.Add(room.Map.FilePath + ": the room begins at z " + Meters(bounds.minimumZ) + ", south of the underground area's start at z "
                        + Meters(manifest.undergroundStartZ) + "; its origin's z must be at least " + Meters(manifest.undergroundStartZ) + ".");
                }

                if (bounds.minimumX < world.minimumX || bounds.maximumX > world.maximumX
                    || bounds.minimumZ < world.minimumZ || bounds.maximumZ > world.maximumZ)
                {
                    errors.Add(room.Map.FilePath + ": the room lies at x " + Meters(bounds.minimumX) + " to " + Meters(bounds.maximumX)
                        + " and z " + Meters(bounds.minimumZ) + " to " + Meters(bounds.maximumZ) + ", outside the World's bounds x "
                        + Meters(world.minimumX) + " to " + Meters(world.maximumX) + " and z " + Meters(world.minimumZ) + " to "
                        + Meters(world.maximumZ) + " in " + manifestPath + "; they need x "
                        + Meters(Mathf.Min(world.minimumX, bounds.minimumX)) + " to " + Meters(Mathf.Max(world.maximumX, bounds.maximumX))
                        + " and z " + Meters(Mathf.Min(world.minimumZ, bounds.minimumZ)) + " to " + Meters(Mathf.Max(world.maximumZ, bounds.maximumZ))
                        + ", or the room another origin.");
                }
            }

            for (var first = 0; first < plan.Rooms.Count; first++)
            {
                for (var second = first + 1; second < plan.Rooms.Count; second++)
                {
                    var a = plan.Rooms[first];
                    var b = plan.Rooms[second];
                    var distance = Distance(a.Bounds, b.Bounds);
                    if (distance < WorldPlaceRules.MinimumUndergroundSpacing)
                    {
                        errors.Add(b.Map.FilePath + ": the rooms '" + a.PlaceId + "' and '" + b.PlaceId + "' lie " + Meters(distance)
                            + " m apart; underground places lie at least " + Meters(WorldPlaceRules.MinimumUndergroundSpacing)
                            + " m apart, so move one of them " + Meters(WorldPlaceRules.MinimumUndergroundSpacing - distance) + " m further away.");
                    }
                }
            }
        }

        // The places array: an existing underground place becomes its room's, in its position,
        // or is removed when its map is gone, every other place stays, and new rooms follow.
        private static UndergroundRoomJson SyncPlaces(
            UndergroundRoomJson places,
            UndergroundRoomWorldPlan plan,
            string manifestPath,
            List<string> removals,
            List<string> errors)
        {
            var synced = UndergroundRoomJson.NewArray();
            var written = new HashSet<string>(StringComparer.Ordinal);
            foreach (var place in places.Items)
            {
                var id = Text(place, "id");
                if (!string.Equals(Text(place, "kind"), WorldPlaceKinds.Underground, StringComparison.Ordinal))
                {
                    synced.Add(place);
                    continue;
                }

                var room = plan.Rooms.FirstOrDefault(candidate => string.Equals(candidate.PlaceId, id, StringComparison.Ordinal));
                if (room == null)
                {
                    removals.Add(manifestPath + ": removed the underground place '" + id + "', which has no room map.");
                    continue;
                }

                if (!written.Add(id))
                {
                    errors.Add(manifestPath + ": the place '" + id + "' stands twice.");
                    continue;
                }

                synced.Add(PlaceJson(room));
            }

            foreach (var room in plan.Rooms)
            {
                if (written.Add(room.PlaceId))
                {
                    synced.Add(PlaceJson(room));
                }
            }

            return synced;
        }

        // The transitions array: an existing transition of the plan gets the plan's ends in its
        // own order, keeping a custom end as it stands; one with an end underground that the plan
        // does not have is removed; every other stays; and new ones follow.
        private static UndergroundRoomJson SyncTransitions(
            UndergroundRoomJson transitions,
            UndergroundRoomWorldPlan plan,
            HashSet<string> undergroundIds,
            string manifestPath,
            List<string> removals,
            List<string> errors)
        {
            var synced = UndergroundRoomJson.NewArray();
            var written = new HashSet<string>(StringComparer.Ordinal);
            foreach (var transition in transitions.Items)
            {
                var id = Text(transition, "id");
                var planned = plan.Transition(id);
                if (planned == null)
                {
                    if (EndPlaces(transition).Any(undergroundIds.Contains))
                    {
                        removals.Add(manifestPath + ": removed the transition '" + id + "', which no opening or drop of a room map names.");
                        continue;
                    }

                    synced.Add(transition);
                    continue;
                }

                if (!written.Add(id))
                {
                    errors.Add(manifestPath + ": the transition '" + id + "' stands twice.");
                    continue;
                }

                var ends = SyncEnds(transition, planned, manifestPath, errors);
                if (ends == null)
                {
                    continue;
                }

                var copy = UndergroundRoomJson.NewObject();
                foreach (var member in transition.Members)
                {
                    copy.Set(member.Key, member.Key == "ends" ? ends : member.Value);
                }

                synced.Add(copy);
            }

            foreach (var planned in plan.Transitions)
            {
                if (written.Contains(planned.Id))
                {
                    continue;
                }

                var custom = planned.Ends.FirstOrDefault(end => end.IsCustom);
                if (custom != null)
                {
                    var room = planned.Ends.First(end => !end.IsCustom);
                    errors.Add(custom.Source + " has the entrance Custom, and " + manifestPath + " has no transition '" + planned.Id
                        + "'; write the transition by hand with its surface end and its end in '" + room.PlaceId + "', "
                        + Describe(room) + ", then sync again.");
                    continue;
                }

                written.Add(planned.Id);
                var transition = UndergroundRoomJson.NewObject();
                transition.Set("id", UndergroundRoomJson.FromString(planned.Id));
                var ends = UndergroundRoomJson.NewArray();
                foreach (var end in planned.Ends)
                {
                    ends.Add(EndJson(end));
                }

                transition.Set("ends", ends);
                synced.Add(transition);
            }

            return synced;
        }

        // The plan's ends in the order the existing transition has them, by their places; in the
        // plan's order when its places differ. A custom end keeps the existing end that is not
        // the room's.
        private static UndergroundRoomJson SyncEnds(UndergroundRoomJson transition, UndergroundRoomPlannedTransition planned, string manifestPath, List<string> errors)
        {
            var existing = transition.Get("ends");
            var existingPlaces = EndPlaces(transition).ToArray();
            var ends = UndergroundRoomJson.NewArray();
            var custom = planned.Ends.FirstOrDefault(end => end.IsCustom);
            if (custom != null)
            {
                var room = planned.Ends.First(end => !end.IsCustom);
                var roomIndex = Array.FindIndex(existingPlaces, placeId => string.Equals(placeId, room.PlaceId, StringComparison.Ordinal));
                if (existing == null || existing.Items.Count != WorldPlaces.TransitionEndCount || roomIndex < 0)
                {
                    errors.Add(custom.Source + " has the entrance Custom, and the transition '" + planned.Id + "' of " + manifestPath
                        + " has no surface end beside its end in '" + room.PlaceId + "'; write its surface end by hand.");
                    return null;
                }

                for (var index = 0; index < existing.Items.Count; index++)
                {
                    ends.Add(index == roomIndex ? EndJson(room) : existing.Items[index]);
                }

                return ends;
            }

            var reversed = existingPlaces.Length == WorldPlaces.TransitionEndCount
                && string.Equals(existingPlaces[0], planned.Ends[1].PlaceId, StringComparison.Ordinal)
                && string.Equals(existingPlaces[1], planned.Ends[0].PlaceId, StringComparison.Ordinal);
            foreach (var end in reversed ? planned.Ends.Reverse() : (IEnumerable<UndergroundRoomPlannedEnd>)planned.Ends)
            {
                ends.Add(EndJson(end));
            }

            return ends;
        }

        private static IEnumerable<string> EndPlaces(UndergroundRoomJson transition)
        {
            var ends = transition.Get("ends");
            if (ends == null)
            {
                yield break;
            }

            foreach (var end in ends.Items)
            {
                yield return Text(end, "placeId");
            }
        }

        private static UndergroundRoomJson PlaceJson(UndergroundRoomPlannedRoom room)
        {
            var place = UndergroundRoomJson.NewObject();
            place.Set("id", UndergroundRoomJson.FromString(room.PlaceId));
            place.Set("kind", UndergroundRoomJson.FromString(WorldPlaceKinds.Underground));
            var bounds = UndergroundRoomJson.NewObject();
            bounds.Set("minimumX", UndergroundRoomJson.Number(room.Bounds.minimumX));
            bounds.Set("maximumX", UndergroundRoomJson.Number(room.Bounds.maximumX));
            bounds.Set("minimumZ", UndergroundRoomJson.Number(room.Bounds.minimumZ));
            bounds.Set("maximumZ", UndergroundRoomJson.Number(room.Bounds.maximumZ));
            place.Set("bounds", bounds);
            return place;
        }

        // An end in world.json's form: placeId, arrivalOnly when it is arrival only, the volume
        // when it has one, and the arrival.
        private static UndergroundRoomJson EndJson(UndergroundRoomPlannedEnd planned)
        {
            var document = planned.ToDocument();
            var end = UndergroundRoomJson.NewObject();
            end.Set("placeId", UndergroundRoomJson.FromString(document.placeId));
            if (document.arrivalOnly)
            {
                end.Set("arrivalOnly", UndergroundRoomJson.Boolean(true));
            }
            else
            {
                var volume = UndergroundRoomJson.NewObject();
                volume.Set("minimumX", UndergroundRoomJson.Number(document.volume.minimumX));
                volume.Set("maximumX", UndergroundRoomJson.Number(document.volume.maximumX));
                volume.Set("minimumY", UndergroundRoomJson.Number(document.volume.minimumY));
                volume.Set("maximumY", UndergroundRoomJson.Number(document.volume.maximumY));
                volume.Set("minimumZ", UndergroundRoomJson.Number(document.volume.minimumZ));
                volume.Set("maximumZ", UndergroundRoomJson.Number(document.volume.maximumZ));
                end.Set("volume", volume);
            }

            var arrival = UndergroundRoomJson.NewObject();
            arrival.Set("x", UndergroundRoomJson.Number(document.arrival.x));
            arrival.Set("y", UndergroundRoomJson.Number(document.arrival.y));
            arrival.Set("z", UndergroundRoomJson.Number(document.arrival.z));
            arrival.Set("yawDegrees", UndergroundRoomJson.Number(document.arrival.yawDegrees));
            end.Set("arrival", arrival);
            return end;
        }

        // Whether an end of world.json holds what the plan gives, its numbers compared as the sync
        // writes them.
        public static bool Matches(WorldTransitionEndDocument end, UndergroundRoomPlannedEnd planned)
        {
            return planned.IsCustom
                || string.Equals(EndJson(planned).Write(), EndJson(FromDocument(end)).Write(), StringComparison.Ordinal);
        }

        private static UndergroundRoomPlannedEnd FromDocument(WorldTransitionEndDocument end)
        {
            Bounds? volume = null;
            if (WorldPlaces.CanBeEntered(end))
            {
                var box = new Bounds();
                box.SetMinMax(
                    new Vector3(end.volume.minimumX, end.volume.minimumY, end.volume.minimumZ),
                    new Vector3(end.volume.maximumX, end.volume.maximumY, end.volume.maximumZ));
                volume = box;
            }

            return new UndergroundRoomPlannedEnd(
                end.placeId,
                false,
                volume,
                new Vector3(end.arrival.x, end.arrival.y, end.arrival.z),
                end.arrival.yawDegrees,
                null,
                null,
                null);
        }

        // The end as world.json writes it, on one line, for messages.
        public static string Describe(UndergroundRoomPlannedEnd end)
        {
            return end.IsCustom ? "a custom end" : string.Join(" ", EndJson(end).Write().Split('\n').Select(line => line.Trim()));
        }

        private static string Text(UndergroundRoomJson value, string key)
        {
            var member = value.Kind == UndergroundRoomJsonKind.Object ? value.Get(key) : null;
            return member != null && member.Kind == UndergroundRoomJsonKind.String ? member.StringValue : string.Empty;
        }

        // The distance between two rectangles, 0 when they overlap or touch, as the World
        // manifest's validator measures it.
        internal static float Distance(WorldBoundsDocument first, WorldBoundsDocument second)
        {
            var x = Math.Max(0d, Math.Max(first.minimumX - (double)second.maximumX, second.minimumX - (double)first.maximumX));
            var z = Math.Max(0d, Math.Max(first.minimumZ - (double)second.maximumZ, second.minimumZ - (double)first.maximumZ));
            return (float)Math.Sqrt((x * x) + (z * z));
        }

        private static string Meters(float value)
        {
            return UndergroundRoomPlanner.Meters(value);
        }

        // The room list: a line that says it is generated, and a table with one row per room in
        // the ordinal order of the ids, with every opening and drop.
        public static string RoomList(string worldId, UndergroundRoomWorldPlan plan)
        {
            var text = new StringBuilder();
            text.Append("Generated from the room maps in this folder by ").Append(MenuPath)
                .Append(", which the World's rebuild runs; do not edit this file by hand.\n\n");
            text.Append("# Rooms Of ").Append(worldId).Append("\n\n");
            text.Append("One row per room, in the ordinal order of the ids. Bounds lie in the underground area; a surface position is the anchor of the entrance on the surface.\n\n");
            text.Append("| Room | Kit | Size | Bounds | Ways |\n");
            text.Append("| --- | --- | --- | --- | --- |\n");
            foreach (var room in plan.Rooms)
            {
                var map = room.Map;
                var size = map.Size;
                var ways = new List<string>();
                foreach (var opening in map.Openings)
                {
                    ways.Add(OpeningWay(plan, room, opening));
                }

                foreach (var drop in map.Drops)
                {
                    ways.Add("`" + drop.mark + "` drop, `" + drop.transition + "`: only in, " + SurfaceText(drop.surface, false));
                }

                text.Append("| `").Append(room.PlaceId).Append("` | ").Append(map.Kit).Append(" | ")
                    .Append(Meters(size.x)).Append(" m by ").Append(Meters(size.y)).Append(" m | x ")
                    .Append(Meters(room.Bounds.minimumX)).Append(" to ").Append(Meters(room.Bounds.maximumX)).Append(", z ")
                    .Append(Meters(room.Bounds.minimumZ)).Append(" to ").Append(Meters(room.Bounds.maximumZ)).Append(" | ")
                    .Append(string.Join("<br>", ways)).Append(" |\n");
            }

            return text.ToString();
        }

        private static string OpeningWay(UndergroundRoomWorldPlan plan, UndergroundRoomPlannedRoom room, UndergroundRoomOpeningDocument opening)
        {
            var head = "`" + opening.mark + "` " + opening.piece + ", `" + opening.transition + "`: ";
            var onlyOut = UndergroundRoomMap.LeadsOnlyOut(opening);
            if (opening.surface != null)
            {
                return head + (onlyOut ? "only out, " : "both ways, ") + SurfaceText(opening.surface, onlyOut);
            }

            var transition = plan.Transition(opening.transition);
            var other = transition?.Ends.FirstOrDefault(end => !string.Equals(end.PlaceId, room.PlaceId, StringComparison.Ordinal));
            return head + "both ways, to the room `" + (other == null ? "?" : other.PlaceId) + "`";
        }

        private static string SurfaceText(UndergroundRoomSurfaceDocument surface, bool closed)
        {
            if (surface == null)
            {
                return "no surface";
            }

            if (UndergroundRoomEntrance.TryFind(surface.entrance, out var entrance) && entrance.IsCustom)
            {
                return entrance.Name + " on the surface";
            }

            return surface.entrance + (closed ? " closed" : string.Empty) + " at x " + Meters(surface.x) + ", z " + Meters(surface.z)
                + ", facing " + surface.facing;
        }
    }

    // What a sync writes: the text of world.json and of the room list, whether each differs from
    // the file, and every place and transition it removes.
    internal sealed class UndergroundRoomSyncResult
    {
        public UndergroundRoomSyncResult(
            string manifestPath,
            string manifestText,
            bool manifestChanged,
            string roomListPath,
            string roomListText,
            bool roomListChanged,
            IReadOnlyList<string> removals)
        {
            ManifestPath = manifestPath;
            ManifestText = manifestText;
            ManifestChanged = manifestChanged;
            RoomListPath = roomListPath;
            RoomListText = roomListText;
            RoomListChanged = roomListChanged;
            Removals = removals;
        }

        public string ManifestPath { get; }

        public string ManifestText { get; }

        public bool ManifestChanged { get; }

        // Null when the World has no room map directory.
        public string RoomListPath { get; }

        public string RoomListText { get; }

        public bool RoomListChanged { get; }

        public IReadOnlyList<string> Removals { get; }
    }
}
