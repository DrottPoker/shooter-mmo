using System;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.Client.Worlds;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Editor;
using Mmorpg.WorldData.Worlds;
using NUnit.Framework;
using UnityEngine;
using static Mmorpg.Client.Tests.EditMode.UndergroundRoomTestMaps;

namespace Mmorpg.Client.Tests.EditMode
{
    // The planner gives every place and transition end of the rooms from their maps alone: the
    // content's World manifests hold exactly its ends, an opening that leads only out and a drop
    // give arrival-only ends, two rooms' openings pair by their transition, and the arrival of an
    // opening's end stands on free floor at the opening's level.
    public sealed class UndergroundRoomPlannerTests
    {
        private const float Tolerance = 0.001f;

        private static readonly WorldPlaceDocument[] SurfaceOnly =
        {
            new WorldPlaceDocument
            {
                id = "surface",
                kind = WorldPlaceKinds.Surface,
                bounds = new WorldBoundsDocument { minimumX = -100f, maximumX = 100f, minimumZ = -100f, maximumZ = 100f }
            }
        };

        // Every World with room maps holds every planned place and end as the planner gives it,
        // and every transition with an end in a room is planned. The plan passes every check of
        // the planner, the arrivals on free floor among them.
        [Test]
        public void TheContentsManifestsHoldThePlannedEnds()
        {
            var root = RepositoryLayout.ContentRoot(RepositoryLayout.FindRoot());
            var ends = 0;
            foreach (var worldId in ContentLayout.ListWorldIds(ContentLayout.WorldsDirectory(root)))
            {
                var directory = ContentLayout.WorldDirectory(root, worldId);
                var manifest = DevelopmentWorldBuilder.LoadManifest(worldId);
                var plan = UndergroundRoomSync.Plan(directory, manifest);
                foreach (var room in plan.Rooms)
                {
                    var place = manifest.places.Single(candidate => candidate.id == room.PlaceId);
                    Assert.That(place.kind, Is.EqualTo(WorldPlaceKinds.Underground), room.PlaceId);
                    Assert.That(JsonUtility.ToJson(place.bounds), Is.EqualTo(JsonUtility.ToJson(room.Bounds)), room.PlaceId);
                }

                foreach (var planned in plan.Transitions)
                {
                    var transition = manifest.transitions.SingleOrDefault(candidate => candidate.id == planned.Id);
                    Assert.That(transition, Is.Not.Null, worldId + " " + planned.Id);
                    foreach (var end in planned.Ends.Where(candidate => !candidate.IsCustom))
                    {
                        ends++;
                        var found = transition.ends.Single(candidate => candidate.placeId == end.PlaceId);
                        Assert.That(UndergroundRoomSync.Matches(found, end), Is.True, planned.Id + " in " + end.PlaceId + ": " + UndergroundRoomSync.Describe(end));
                    }
                }

                var rooms = plan.Rooms.Select(room => room.PlaceId).ToArray();
                var withRoomEnds = manifest.transitions.Where(transition => transition.ends.Any(end => rooms.Contains(end.placeId))).Select(transition => transition.id);
                Assert.That(withRoomEnds, Is.EquivalentTo(plan.Transitions.Select(transition => transition.Id)), worldId);
            }

            Assert.That(ends, Is.GreaterThan(0));
        }

        // An opening whose way is out gives an arrival-only end on the surface with the entrance
        // closed; its end in the room is entered as any other.
        [Test]
        public void AnOpeningThatLeadsOnlyOutArrivesOnTheSurface()
        {
            var frame = Frame();
            frame.surface = Surface("Mouth", -40f, 0f, "west");
            var shaft = Shaft();
            shaft.surface = Surface("Hatch");
            shaft.way = UndergroundRoomMap.WayOut;
            var plan = UndergroundRoomPlanner.Plan(new[] { Map(PlannedCaveRoom(frame, shaft)) }, 0f, SurfaceOnly);

            var entry = plan.Transition(UndergroundRoomTestMaps.Transition);
            Assert.That(entry.Ends.Select(end => end.PlaceId), Is.EqualTo(new[] { "surface", PlaceId }));
            Assert.That(entry.Ends.Any(end => end.ArrivalOnly), Is.False);
            Assert.That(entry.Ends[0].Entrance.OpeningKind, Is.EqualTo(TransitionOpeningKind.PassageEntrance));

            var down = plan.Transition(DownTransition);
            Assert.That(down.Ends.Select(end => end.PlaceId), Is.EqualTo(new[] { "surface", PlaceId }));
            var surface = down.Ends[0];
            Assert.That(surface.ArrivalOnly, Is.True);
            Assert.That(surface.ToDocument().arrivalOnly, Is.True);
            Assert.That(surface.Entrance.Closed, Is.True);
            Assert.That(surface.Entrance.OpeningKind, Is.EqualTo(TransitionOpeningKind.ClosedHatch));
            Assert.That(Vector3.Distance(surface.Arrival, new Vector3(20f, 0f, 20f + UndergroundRoomHatchMeasures.ArrivalDistance)), Is.LessThan(Tolerance));
            Assert.That(down.Ends[1].ArrivalOnly, Is.False);
            Assert.That(down.Ends[1].InRoom, Is.True);
        }

        // A drop's end in the room is arrival only, at the middle of its cell and the cell's
        // height, facing its facing; the Pit above it is entered.
        [Test]
        public void ADropArrivesInTheMiddleOfItsCell()
        {
            var frame = Frame();
            frame.surface = Surface("Mouth", -40f, 0f, "west");
            var shaft = Shaft();
            shaft.surface = Surface("Hatch");
            var map = Map(PlannedCaveRoom(frame, shaft, Drop()));
            var plan = UndergroundRoomPlanner.Plan(new[] { map }, 0f, SurfaceOnly);

            var pit = plan.Transition("test-pit");
            Assert.That(pit.Ends.Select(end => end.PlaceId), Is.EqualTo(new[] { "surface", PlaceId }));
            Assert.That(pit.Ends[0].ArrivalOnly, Is.False);
            Assert.That(pit.Ends[0].Entrance.OpeningKind, Is.EqualTo(TransitionOpeningKind.PitDown));
            var landing = pit.Ends[1];
            Assert.That(landing.ArrivalOnly, Is.True);
            Assert.That(landing.Volume.HasValue, Is.False);

            // Column 4, row 5 of nine rows, at level 1.
            var expected = new Vector3(Origin.x + 9f, UndergroundRoomMap.LevelHeight, Origin.y + 7f);
            Assert.That(Vector3.Distance(landing.Arrival, expected), Is.LessThan(Tolerance), landing.Arrival.ToString("F3"));
            Assert.That(landing.ArrivalYaw, Is.EqualTo(180f));
        }

        // Two rooms' openings without a surface that name one transition are its two ends, the
        // lower place id first; one that no other map names is an error.
        [Test]
        public void TwoRoomsPairByTheirTransition()
        {
            var upperStair = StairUp();
            upperStair.surface = new UndergroundRoomSurfaceDocument { entrance = "Custom" };
            var rows = Rows();
            rows[3] = "#..D.#";
            rows[4] = "#..D.#";
            var upper = new UndergroundRoomMap("rooms/test-b-upper.json", Document(rows, upperStair, StairDown()));
            var lowerDocument = Document(Rows(), StairUp());
            lowerDocument.openings[0].transition = DownTransition;
            lowerDocument.origin.z = 1300f;
            var lower = new UndergroundRoomMap("rooms/test-a-lower.json", lowerDocument);

            var plan = UndergroundRoomPlanner.Plan(new[] { upper, lower }, 0f, SurfaceOnly);
            Assert.That(plan.Rooms.Select(room => room.PlaceId), Is.EqualTo(new[] { "test-a-lower", "test-b-upper" }));
            Assert.That(plan.Transition(DownTransition).Ends.Select(end => end.PlaceId), Is.EqualTo(new[] { "test-a-lower", "test-b-upper" }));
            Assert.That(plan.Transition(UndergroundRoomTestMaps.Transition).Ends[0].IsCustom, Is.True);

            var exception = Assert.Throws<InvalidOperationException>(() => UndergroundRoomPlanner.Plan(new[] { upper }, 0f, SurfaceOnly));
            Assert.That(exception.Message, Does.Contain("rooms/test-b-upper.json: the opening 'D' names the transition 'test-down' without a surface, "
                + "but no other room map has an opening that names it"));
        }

        [Test]
        public void AnEntranceStandsInASurfacePlace()
        {
            var shaft = Shaft();
            shaft.surface = Surface("Hatch", 150f);
            var exception = Assert.Throws<InvalidOperationException>(() => UndergroundRoomPlanner.Plan(new[] { Map(PlannedCaveRoom(shaft: shaft)) }, 0f, SurfaceOnly));
            Assert.That(exception.Message, Does.Contain("the opening 'L' has the entrance Hatch at x 150, z 20, which lies in no surface place; "
                + "'surface' holds x -100 to 100 and z -100 to 100"));
        }

        // Every end's arrival stands right in front of its opening, facing away from it: 1.5 m
        // into the room from a Frame's or a Shaft's wall line, 1 m from a StairUp's foot and from
        // a StairDown's edge, each in its entry cell, and on the surface 2 m from a Hatch's anchor
        // and 1.5 m in front of a Mouth's niche.
        [Test]
        public void AnOpeningsArrivalStandsRightInFrontOfIt()
        {
            var frame = Frame();
            frame.surface = Surface("Mouth", -40f, 0f, "west");
            var shaft = Shaft();
            shaft.surface = Surface("Hatch");
            var cave = UndergroundRoomPlanner.Plan(new[] { Map(PlannedCaveRoom(frame, shaft)) }, 0f, SurfaceOnly);

            // The Frame opens west from column 1, row 2, at level 1; the Shaft east from column
            // 5, row 7, at level 0.
            var entry = cave.Transition(UndergroundRoomTestMaps.Transition);
            AssertArrival(entry.Ends[0], new Vector3(-42.9f, 0f, 0f), 270f);
            AssertArrival(entry.Ends[1], new Vector3(Origin.x + 3.5f, UndergroundRoomMap.LevelHeight, Origin.y + 13f), 90f);
            var down = cave.Transition(DownTransition);
            AssertArrival(down.Ends[0], new Vector3(20f, 0f, 22f), 0f);
            AssertArrival(down.Ends[1], new Vector3(Origin.x + 10.5f, 0f, Origin.y + 3f), 270f);

            // The StairUp rises north from column 1, row 2 of the lower room; the StairDown
            // descends south from column 3, row 2 of the upper one.
            var upperStair = StairUp();
            upperStair.surface = new UndergroundRoomSurfaceDocument { entrance = "Custom" };
            var rows = Rows();
            rows[3] = "#..D.#";
            rows[4] = "#..D.#";
            var upper = new UndergroundRoomMap("rooms/test-b-upper.json", Document(rows, upperStair, StairDown()));
            var lowerDocument = Document(Rows(), StairUp());
            lowerDocument.openings[0].transition = DownTransition;
            lowerDocument.origin.z = 1300f;
            var lower = new UndergroundRoomMap("rooms/test-a-lower.json", lowerDocument);
            var stairs = UndergroundRoomPlanner.Plan(new[] { upper, lower }, 0f, SurfaceOnly).Transition(DownTransition);
            AssertArrival(stairs.Ends[0], new Vector3(3f, 0f, 1307f), 180f);
            AssertArrival(stairs.Ends[1], new Vector3(7f, 0f, 1007f), 0f);
        }

        // A StairUp's arrival lies 1 m into the room from the stair's foot, in its entry cell,
        // which the map's rules let hold a piece.
        [Test]
        public void AnOpeningsArrivalOnAPieceIsRejected()
        {
            var stair = StairUp();
            stair.surface = new UndergroundRoomSurfaceDocument { entrance = "Custom" };
            var rows = Rows();
            rows[2] = "#b...#";
            var document = Document(rows, stair);
            document.pieces = new[] { Piece("b", "Barrel") };
            var map = Map(document);
            AssertValid(map);

            AssertArrivalError(map, FilePath + ": the opening 'A' arrives at x 3, y 0, z 1007, in the cell at column 1, row 2, which holds a piece; "
                + "a StairUp's arrival lies 1 m into the room from the stair's edge, so the cell at column 1, row 2 must be free floor (.) at level 0.");
        }

        private static void AssertArrival(UndergroundRoomPlannedEnd end, Vector3 arrival, float yaw)
        {
            Assert.That(Vector3.Distance(end.Arrival, arrival), Is.LessThan(Tolerance), end.Source + " arrives at " + end.Arrival.ToString("F3"));
            Assert.That(end.ArrivalYaw, Is.EqualTo(yaw).Within(Tolerance), end.Source);
        }

        // The planner throws the one error.
        private static void AssertArrivalError(UndergroundRoomMap map, string expected)
        {
            var exception = Assert.Throws<InvalidOperationException>(() => UndergroundRoomPlanner.Plan(new[] { map }, 0f, SurfaceOnly));
            Assert.That(exception.Message, Is.EqualTo(expected));
        }

        // The Cave room of the test maps with its Shaft 'L' moved to column 6, row 7, toward east,
        // so its arrival stands on the floor of the south room and not on the ramp north of it.
        private static UndergroundRoomDocument PlannedCaveRoom(
            UndergroundRoomOpeningDocument frame = null,
            UndergroundRoomOpeningDocument shaft = null,
            UndergroundRoomDropDocument drop = null)
        {
            var document = CaveRoomWith(frame, shaft, drop);
            SetCell(document.rows, 4, 8, '#');
            SetCell(document.rows, 6, 7, 'L');
            document.openings[1].toward = "east";
            return document;
        }
    }
}
