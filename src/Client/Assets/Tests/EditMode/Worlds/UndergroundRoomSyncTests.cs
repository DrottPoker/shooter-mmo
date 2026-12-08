using System;
using System.IO;
using System.Linq;
using Mmorpg.Client.Editor;
using Mmorpg.WorldData.Content;
using Mmorpg.WorldData.Editor;
using Mmorpg.WorldData.Worlds;
using NUnit.Framework;
using UnityEngine;

namespace Mmorpg.Client.Tests.EditMode
{
    // Sync Rooms To Manifest: the content's manifests and room lists are what the sync writes, and
    // on a World in a temporary folder outside Assets it appends new rooms, removes what is gone,
    // keeps the order of an existing transition's ends and a custom end, and stops with plain
    // errors, writing nothing.
    public sealed class UndergroundRoomSyncTests
    {
        private const string FirstRoom = "sync-room-a";
        private const string SecondRoom = "sync-room-b";
        private const string HatchAtTwenty = "{ \"entrance\": \"Hatch\", \"x\": 20, \"z\": 20, \"facing\": \"north\" }";

        private string world;

        [SetUp]
        public void CreateWorld()
        {
            world = Path.Combine(Path.GetTempPath(), "room-sync-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(UndergroundRoomMap.Directory(world));
            File.WriteAllText(ManifestPath, Manifest());
        }

        [TearDown]
        public void DeleteWorld()
        {
            if (Directory.Exists(world))
            {
                Directory.Delete(world, true);
            }
        }

        private string ManifestPath
        {
            get { return Path.Combine(world, WorldManifestFormat.FileName); }
        }

        // Every World of the content: its world.json and its room list are byte for byte what the
        // sync would write, so a sync changes nothing.
        [Test]
        public void TheContentIsSynced()
        {
            var root = RepositoryLayout.ContentRoot(RepositoryLayout.FindRoot());
            var lists = 0;
            foreach (var worldId in ContentLayout.ListWorldIds(ContentLayout.WorldsDirectory(root)))
            {
                var result = UndergroundRoomSync.Compute(ContentLayout.WorldDirectory(root, worldId));
                Assert.That(result.ManifestChanged, Is.False, worldId + ": world.json is not synced; " + UndergroundRoomSync.RunTheSync);
                Assert.That(result.Removals, Is.Empty, worldId);
                if (result.RoomListText != null)
                {
                    lists++;
                    Assert.That(result.RoomListChanged, Is.False, worldId + ": the room list is not synced; " + UndergroundRoomSync.RunTheSync);
                }
            }

            Assert.That(lists, Is.GreaterThan(0));
        }

        [Test]
        public void NumbersAreWrittenAsTheManifestHasThem()
        {
            Assert.That(UndergroundRoomJson.FormatNumber(1.0), Is.EqualTo("1.0"));
            Assert.That(UndergroundRoomJson.FormatNumber(-0.0), Is.EqualTo("0.0"));
            Assert.That(UndergroundRoomJson.FormatNumber(164.3f), Is.EqualTo("164.3"));
            Assert.That(UndergroundRoomJson.FormatNumber(1453.2f), Is.EqualTo("1453.2"));
            Assert.That(UndergroundRoomJson.FormatNumber(0.123456), Is.EqualTo("0.1235"));
            Assert.That(() => UndergroundRoomJson.Parse("{ \"a\": 1, \"a\": 2 }"), Throws.TypeOf<FormatException>());
            var text = "{\n  \"a\": [],\n  \"b\": {\n    \"c\": \"d\",\n    \"e\": 1.5\n  }\n}";
            Assert.That(UndergroundRoomJson.Parse(text).Write(), Is.EqualTo(text));
        }

        [Test]
        public void ANewRoomIsAppendedAndARemovedRoomIsRemoved()
        {
            WriteRoom(FirstRoom, 1000f, HatchAtTwenty);
            WriteRoom(SecondRoom, 1300f, "{ \"entrance\": \"Hatch\", \"x\": 40, \"z\": 20, \"facing\": \"east\" }");
            var result = UndergroundRoomSync.Sync(world);
            Assert.That(result.ManifestChanged, Is.True);
            var manifest = JsonUtility.FromJson<WorldManifestDocument>(File.ReadAllText(ManifestPath));
            Assert.That(manifest.places.Select(place => place.id), Is.EqualTo(new[] { "surface", FirstRoom, SecondRoom }));
            Assert.That(manifest.places[1].bounds.minimumZ, Is.EqualTo(1000f));
            Assert.That(manifest.places[1].bounds.maximumX, Is.EqualTo(10f));
            Assert.That(manifest.transitions.Select(transition => transition.id), Is.EqualTo(new[] { FirstRoom + "-shaft", SecondRoom + "-shaft" }));
            Assert.That(manifest.transitions[0].ends.Select(end => end.placeId), Is.EqualTo(new[] { "surface", FirstRoom }), "a new transition's end outside the room comes first");
            Assert.That(File.ReadAllText(result.RoomListPath), Does.StartWith("Generated from the room maps in this folder by " + UndergroundRoomSync.MenuPath));
            Assert.That(File.ReadAllText(result.RoomListPath), Does.Contain(FirstRoom).And.Contain(SecondRoom + "-shaft"));
            Assert.That(UndergroundRoomSync.Compute(world).ManifestChanged, Is.False, "a second sync changes nothing");

            File.Delete(RoomPath(SecondRoom));
            result = UndergroundRoomSync.Sync(world);
            manifest = JsonUtility.FromJson<WorldManifestDocument>(File.ReadAllText(ManifestPath));
            Assert.That(manifest.places.Select(place => place.id), Is.EqualTo(new[] { "surface", FirstRoom }));
            Assert.That(manifest.transitions.Select(transition => transition.id), Is.EqualTo(new[] { FirstRoom + "-shaft" }));
            Assert.That(result.Removals, Has.Count.EqualTo(2));
            Assert.That(result.Removals, Has.Some.Contains("removed the underground place '" + SecondRoom + "'"));
            Assert.That(result.Removals, Has.Some.Contains("removed the transition '" + SecondRoom + "-shaft'"));
            Assert.That(File.ReadAllText(result.RoomListPath), Does.Not.Contain(SecondRoom));
        }

        [Test]
        public void AManifestWithWindowsLineEndingsKeepsThem()
        {
            WriteRoom(FirstRoom, 1000f, HatchAtTwenty);
            File.WriteAllText(ManifestPath, Manifest().Replace("\n", "\r\n"));
            UndergroundRoomSync.Sync(world);
            var synced = File.ReadAllText(ManifestPath);
            Assert.That(synced, Does.Contain(FirstRoom));
            Assert.That(synced, Does.EndWith("}\r\n"));
            Assert.That(synced.Replace("\r\n", string.Empty), Does.Not.Contain("\r").And.Not.Contain("\n"), "every line ends the same way");
            Assert.That(UndergroundRoomSync.Compute(world).ManifestChanged, Is.False, "a second sync changes nothing");
        }

        [Test]
        public void AnExistingTransitionKeepsTheOrderOfItsEnds()
        {
            WriteRoom(FirstRoom, 1000f, HatchAtTwenty);
            UndergroundRoomSync.Sync(world);
            var synced = File.ReadAllText(ManifestPath);

            // The ends swapped by hand, and a value moved.
            var tree = UndergroundRoomJson.Parse(synced);
            var ends = tree.Get("transitions").Items[0].Get("ends");
            var swapped = ends.Items.Reverse().ToArray();
            ends.Clear();
            foreach (var end in swapped)
            {
                ends.Add(end);
            }

            ends.Items[1].Get("arrival").Set("x", UndergroundRoomJson.Number(3.0));
            File.WriteAllText(ManifestPath, tree.Write() + "\n");

            var result = UndergroundRoomSync.Compute(world);
            var manifest = JsonUtility.FromJson<WorldManifestDocument>(result.ManifestText);
            Assert.That(manifest.transitions[0].ends.Select(end => end.placeId), Is.EqualTo(new[] { FirstRoom, "surface" }));
            Assert.That(manifest.transitions[0].ends[1].arrival.x, Is.EqualTo(20f), "the moved value follows the map again");
        }

        [Test]
        public void ACustomEndIsKeptAndAMissingOneIsAnError()
        {
            WriteRoom(FirstRoom, 1000f, "{ \"entrance\": \"Custom\" }");
            var exception = Assert.Throws<InvalidOperationException>(() => UndergroundRoomSync.Sync(world));
            Assert.That(exception.Message, Does.Contain("has the entrance Custom, and " + ManifestPath + " has no transition '" + FirstRoom + "-shaft'; write the transition by hand"));
            Assert.That(File.ReadAllText(ManifestPath), Is.EqualTo(Manifest()), "nothing is written");

            // The transition written by hand: a surface end of other code, and the room's end
            // with values the sync replaces.
            const string surfaceEnd = "{ \"placeId\": \"surface\", \"volume\": { \"minimumX\": 50.0, \"maximumX\": 52.0, \"minimumY\": 0.0, \"maximumY\": 2.0,"
                + " \"minimumZ\": 50.0, \"maximumZ\": 52.0 }, \"arrival\": { \"x\": 51.0, \"y\": 0.0, \"z\": 55.0, \"yawDegrees\": 0.0 } }";
            var tree = UndergroundRoomJson.Parse(Manifest());
            tree.Get("transitions").Add(UndergroundRoomJson.Parse("{ \"id\": \"" + FirstRoom + "-shaft\", \"ends\": [ " + surfaceEnd
                + ", { \"placeId\": \"" + FirstRoom + "\", \"volume\": { \"minimumX\": 0.0, \"maximumX\": 1.0, \"minimumY\": 0.0, \"maximumY\": 1.0,"
                + " \"minimumZ\": 1000.0, \"maximumZ\": 1001.0 }, \"arrival\": { \"x\": 5.0, \"y\": 0.0, \"z\": 1003.0, \"yawDegrees\": 0.0 } } ] }"));
            File.WriteAllText(ManifestPath, tree.Write() + "\n");

            var result = UndergroundRoomSync.Compute(world);
            var synced = UndergroundRoomJson.Parse(result.ManifestText).Get("transitions").Items[0].Get("ends");
            Assert.That(synced.Items[0].Write(), Is.EqualTo(UndergroundRoomJson.Parse(surfaceEnd).Write()), "the custom end stays as it stands");
            var plan = UndergroundRoomSync.Plan(world, JsonUtility.FromJson<WorldManifestDocument>(result.ManifestText));
            var room = plan.Transition(FirstRoom + "-shaft").Ends.Single(end => !end.IsCustom);
            var manifest = JsonUtility.FromJson<WorldManifestDocument>(result.ManifestText);
            Assert.That(UndergroundRoomSync.Matches(manifest.transitions[0].ends[1], room), Is.True, "the room's end follows the map");
        }

        [Test]
        public void ARoomThatDoesNotFitStopsTheSync()
        {
            AssertSyncError(() => WriteRoom(FirstRoom, 900f, HatchAtTwenty),
                "the room begins at z 900, south of the underground area's start at z 1000; its origin's z must be at least 1000");
            AssertSyncError(() => WriteRoom(FirstRoom, 1495f, HatchAtTwenty),
                "outside the World's bounds x -100 to 100 and z -100 to 1500", "they need x -100 to 100 and z -100 to 1503");
            AssertSyncError(() =>
                {
                    WriteRoom(FirstRoom, 1000f, HatchAtTwenty);
                    WriteRoom(SecondRoom, 1100f, "{ \"entrance\": \"Hatch\", \"x\": 40, \"z\": 20, \"facing\": \"north\" }");
                },
                "the rooms '" + FirstRoom + "' and '" + SecondRoom + "' lie 92 m apart; underground places lie at least 200 m apart, so move one of them 108 m further away");
            AssertSyncError(() => WriteRoom(FirstRoom, 1000f, "{ \"entrance\": \"Hatch\", \"x\": 150, \"z\": 20, \"facing\": \"north\" }"),
                "which lies in no surface place");

            // The spawn in the hatch's volume: no valid World, which the validator says.
            AssertSyncError(() =>
                {
                    WriteRoom(FirstRoom, 1000f, HatchAtTwenty);
                    File.WriteAllText(ManifestPath, Manifest().Replace("\"x\": 0.0,\n    \"y\": 0.0,\n    \"z\": 0.0", "\"x\": 20.0,\n    \"y\": 0.0,\n    \"z\": 20.0"));
                },
                "would be no valid World after the sync, so nothing was written");
        }

        // Runs the arrangement on a fresh World and expects the sync to stop with the error
        // without writing world.json.
        private void AssertSyncError(Action arrange, params string[] fragments)
        {
            DeleteWorld();
            CreateWorld();
            arrange();
            var before = File.ReadAllText(ManifestPath);
            var exception = Assert.Throws<InvalidOperationException>(() => UndergroundRoomSync.Sync(world));
            foreach (var fragment in fragments)
            {
                Assert.That(exception.Message, Does.Contain(fragment));
            }

            Assert.That(File.ReadAllText(ManifestPath), Is.EqualTo(before), "nothing is written");
        }

        private string RoomPath(string placeId)
        {
            return Path.Combine(UndergroundRoomMap.Directory(world), placeId + ".json");
        }

        // A cave room of five by four cells at x 0 and the given z, with a Shaft in its south wall
        // whose transition is the room's id and -shaft, and the given surface.
        private void WriteRoom(string placeId, float originZ, string surface)
        {
            File.WriteAllText(RoomPath(placeId), "{ \"formatVersion\": 2, \"kit\": \"Cave\", \"origin\": { \"x\": 0, \"z\": " + originZ.ToString(System.Globalization.CultureInfo.InvariantCulture) + " },"
                + " \"rows\": [ \"#####\", \"#...#\", \"#...#\", \"##L##\" ],"
                + " \"openings\": [ { \"mark\": \"L\", \"piece\": \"Shaft\", \"toward\": \"south\", \"transition\": \"" + placeId + "-shaft\", \"surface\": " + surface + " } ] }");
        }

        // A World of one surface place and no transitions, in the form the sync writes.
        private static string Manifest()
        {
            return string.Join("\n", new[]
            {
                "{",
                "  \"formatVersion\": 4,",
                "  \"worldId\": \"sync-test-world\",",
                "  \"displayName\": \"Sync Test World\",",
                "  \"clientSceneName\": \"SyncTestWorld\",",
                "  \"groundHeight\": 0.0,",
                "  \"bounds\": {",
                "    \"minimumX\": -100.0,",
                "    \"maximumX\": 100.0,",
                "    \"minimumZ\": -100.0,",
                "    \"maximumZ\": 1500.0",
                "  },",
                "  \"undergroundStartZ\": 1000.0,",
                "  \"places\": [",
                "    {",
                "      \"id\": \"surface\",",
                "      \"kind\": \"surface\",",
                "      \"bounds\": {",
                "        \"minimumX\": -100.0,",
                "        \"maximumX\": 100.0,",
                "        \"minimumZ\": -100.0,",
                "        \"maximumZ\": 100.0",
                "      }",
                "    }",
                "  ],",
                "  \"transitions\": [],",
                "  \"spawn\": {",
                "    \"x\": 0.0,",
                "    \"y\": 0.0,",
                "    \"z\": 0.0,",
                "    \"yawDegrees\": 0.0",
                "  }",
                "}",
                string.Empty
            });
        }
    }
}
