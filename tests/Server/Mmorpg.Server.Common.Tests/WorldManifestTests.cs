using Mmorpg.Server.Common.Worlds;
using Mmorpg.Testing;
using Mmorpg.WorldData.Worlds;

namespace Mmorpg.Server.Common.Tests;

public sealed class WorldManifestTests
{
    [Fact]
    public void CheckedInWorldManifestsAreValidAndUniquelyMapped()
    {
        var manifests = WorldManifestFileStore.LoadAll(WorldDataRootPath());

        Assert.Equal(2, manifests.Count);
        var worldOne = Assert.Single(
            manifests,
            manifest => manifest.worldId == "development-world-1");
        var worldTwo = Assert.Single(
            manifests,
            manifest => manifest.worldId == "development-world-2");
        Assert.Equal("DevelopmentWorld1", worldOne.clientSceneName);
        Assert.Equal("DevelopmentWorld2", worldTwo.clientSceneName);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ManifestRejectsARetiredFormatVersion(int formatVersion)
    {
        var manifest = CreateManifest();
        manifest.formatVersion = formatVersion;

        var exception = Assert.Throws<WorldManifestValidationException>(
            () => WorldManifestValidator.Validate(manifest));

        Assert.Contains("format version is unsupported", exception.Message);
    }

    [Fact]
    public void ManifestRejectsAWorldBeyondWhatTheSnapshotRecordCarries()
    {
        var edge = CreateManifest();
        edge.bounds.minimumX = -WorldManifestFormat.MaximumHorizontalCoordinate;
        edge.bounds.maximumZ = WorldManifestFormat.MaximumHorizontalCoordinate;
        edge.groundHeight = -WorldManifestFormat.MaximumVerticalCoordinate;
        edge.spawn.y = WorldManifestFormat.MaximumVerticalCoordinate;
        WorldManifestValidator.Validate(edge);

        var wide = CreateManifest();
        wide.bounds.maximumX = WorldManifestFormat.MaximumHorizontalCoordinate + 1f;
        Assert.Contains(
            "World bounds must stay within",
            Assert.Throws<WorldManifestValidationException>(() => WorldManifestValidator.Validate(wide)).Message,
            StringComparison.Ordinal);
        var deep = CreateManifest();
        deep.bounds.minimumZ = -WorldManifestFormat.MaximumHorizontalCoordinate - 1f;
        Assert.Throws<WorldManifestValidationException>(() => WorldManifestValidator.Validate(deep));
        var low = CreateManifest();
        low.groundHeight = -WorldManifestFormat.MaximumVerticalCoordinate - 1f;
        Assert.Contains(
            "GroundHeight",
            Assert.Throws<WorldManifestValidationException>(() => WorldManifestValidator.Validate(low)).Message,
            StringComparison.Ordinal);
        var high = CreateManifest();
        high.spawn.y = WorldManifestFormat.MaximumVerticalCoordinate + 1f;
        Assert.Contains(
            "Spawn.Y",
            Assert.Throws<WorldManifestValidationException>(() => WorldManifestValidator.Validate(high)).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void FileStoreRejectsRetiredServicePoints()
    {
        var root = Path.Combine(Path.GetTempPath(), "MmorpgWorldManifestTests", Guid.NewGuid().ToString("N"));
        var worldDirectory = Path.Combine(root, "test-world");
        Directory.CreateDirectory(worldDirectory);
        try
        {
            File.WriteAllText(
                Path.Combine(worldDirectory, WorldManifestFormat.FileName),
                """
                {
                  "formatVersion": 2,
                  "worldId": "test-world",
                  "displayName": "Test World",
                  "clientSceneName": "TestWorld",
                  "groundHeight": 0.0,
                  "bounds": { "minimumX": -10.0, "maximumX": 10.0, "minimumZ": -10.0, "maximumZ": 10.0 },
                  "spawn": { "x": 0.0, "y": 0.0, "z": 0.0, "yawDegrees": 0.0 },
                  "servicePoints": []
                }
                """);

            var exception = Assert.Throws<InvalidDataException>(
                () => WorldManifestFileStore.Load(root, "test-world"));

            Assert.Contains("servicePoints", exception.Message, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // An arrival-only end leaves its volume out of the file; an unknown field still fails.
    [Fact]
    public void FileStoreLoadsAnArrivalOnlyEndWithoutAVolumeAndRejectsAnUnknownField()
    {
        var loaded = LoadFromFile(OneWayManifestJson(string.Empty));

        var end = loaded.transitions.Single().ends[1];
        Assert.True(end.arrivalOnly);
        Assert.False(WorldPlaces.CanBeEntered(end));
        Assert.Equal(
            (0f, 0f, 0f, 0f, 0f, 0f),
            (end.volume.minimumX, end.volume.maximumX, end.volume.minimumY, end.volume.maximumY, end.volume.minimumZ, end.volume.maximumZ));
        Assert.Equal((-6f, 9f, 90f), (end.arrival.x, end.arrival.z, end.arrival.yawDegrees));
        Assert.True(WorldPlaces.CanBeEntered(loaded.transitions.Single().ends[0]));

        var exception = Assert.Throws<InvalidDataException>(() => LoadFromFile(OneWayManifestJson("\"enteredOnly\": true,")));
        Assert.Contains("enteredOnly", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FileStoreRejectsWorldIdPathTraversal()
    {
        Assert.Throws<InvalidDataException>(() =>
            WorldManifestFileStore.Load(WorldDataRootPath(), "../development-world-1"));
    }

    [Fact]
    public void AManifestWithUndergroundPlacesAndTransitionsIsValid()
    {
        var manifest = CreateManifest();

        WorldManifestValidator.Validate(manifest);

        Assert.Equal(["surface", "cave-a", "cave-b"], manifest.places.Select(place => place.id));
        Assert.Equal(["cellar-stairs", "cave-passage"], manifest.transitions.Select(transition => transition.id));
    }

    [Theory]
    [InlineData("no place", "At least one place is required.")]
    [InlineData("no surface place", "At least one surface place is required.")]
    [InlineData("unknown kind", "Places[1].Kind must be 'surface' or 'underground'.")]
    [InlineData("duplicate place id", "Place id 'cave-a' is used more than once.")]
    [InlineData("duplicate transition id", "Transition id 'cellar-stairs' is used more than once.")]
    [InlineData("place outside the bounds", "Place 'cave-b' must be inside the World bounds.")]
    [InlineData("surface place near the border", "Surface place 'surface' must end at least 600 m south of UndergroundStartZ.")]
    [InlineData("underground place south of the border", "Underground place 'cave-a' must lie north of UndergroundStartZ.")]
    [InlineData("overlapping places", "Places 'cave-a' and 'cave-b' overlap or touch.")]
    [InlineData("underground places too close", "Underground places 'cave-a' and 'cave-b' must lie at least 200 m apart.")]
    [InlineData("spawn in no place", "Spawn must be inside a surface place.")]
    [InlineData("spawn underground", "Spawn must be inside a surface place.")]
    [InlineData("spawn in a volume", "Spawn must lie at least 1 m outside the volume of transition 'cellar-stairs'.")]
    [InlineData("spawn near a volume", "Spawn must lie at least 1 m outside the volume of transition 'cellar-stairs'.")]
    [InlineData("one end", "Transition 'cellar-stairs' must have exactly 2 ends.")]
    [InlineData("unknown place id", "Transition 'cellar-stairs' end 1 names a place that does not exist.")]
    [InlineData("volume outside its place", "Transition 'cellar-stairs' end 0 volume must be inside place 'surface'.")]
    [InlineData("arrival outside its place", "Transition 'cave-passage' end 1 arrival must be inside place 'cave-b'.")]
    [InlineData("overlapping volumes", "The volumes of transitions 'cellar-stairs' and 'cave-passage' overlap.")]
    [InlineData("arrival near a volume", "The arrival of transition 'cellar-stairs' end 0 must lie at least 1 m outside the volume of transition 'cellar-stairs'.")]
    [InlineData("volume too high", "Transition 'cave-passage' end 0.Volume.MaximumY must stay within 511 m of 0")]
    [InlineData("arrival too low", "Transition 'cave-passage' end 1.Arrival.Y must stay within 511 m of 0")]
    [InlineData("arrival-only end with a volume", "Transition 'cellar-stairs' end 1 is arrival only, so it must not have a volume.")]
    [InlineData("both ends arrival only", "Transition 'cave-passage' needs an end that can be entered: at most one of its ends is arrival only.")]
    [InlineData("only way out arrival only", "Place 'cave-b' cannot be left: no chain of transition ends that can be entered leads from it to place 'surface', which holds the spawn.")]
    [InlineData("chain without a way out", "Place 'cave-a' cannot be left: no chain of transition ends that can be entered leads from it to place 'surface', which holds the spawn.")]
    [InlineData("one way into a second surface place", "Place 'field' cannot be left: no chain of transition ends that can be entered leads from it to place 'surface', which holds the spawn.")]
    public void ManifestRejectsAPlaceOrTransitionThatBreaksARule(string rule, string expected)
    {
        var manifest = CreateManifest();
        Break(manifest, rule);

        var exception = Assert.Throws<WorldManifestValidationException>(() => WorldManifestValidator.Validate(manifest));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    // One-way transitions that leave nobody trapped. The World's spawn is (0, 0, 0), where the
    // all-zero volume of an arrival-only end's document lies, and that volume is no volume: the
    // spawn and the arrivals beside it are no closer to a transition, and nothing finds the end.
    [Theory]
    [InlineData("chain through a second underground place")]
    [InlineData("one way down into a cave with another exit")]
    public void AOneWayTransitionThatLeavesNobodyTrappedIsValid(string shape)
    {
        var manifest = CreateManifest();
        var stairs = manifest.transitions[0];
        var passage = manifest.transitions[1];
        switch (shape)
        {
            case "chain through a second underground place":
                // Down the stairs into cave A, through the passage into cave B, and up its ladder,
                // which arrives on the surface beside the origin.
                MakeArrivalOnly(stairs.ends[1]);
                manifest.transitions =
                [
                    stairs,
                    passage,
                    new WorldTransitionDocument
                    {
                        id = "cave-ladder",
                        ends =
                        [
                            End("cave-b", 280f, 282f, 720f, 722f, 278f, 721f, 270f),
                            End("surface", 50f, 52f, 50f, 52f, 0.5f, 0.5f, 0f)
                        ]
                    }
                ];
                break;
            case "one way down into a cave with another exit":
                // A drop from the surface into cave A, whose stairs lead back up; it arrives
                // beside the origin's zero volume.
                manifest.transitions =
                [
                    stairs,
                    passage,
                    new WorldTransitionDocument
                    {
                        id = "cave-drop",
                        ends =
                        [
                            End("surface", 30f, 32f, 30f, 32f, -0.5f, 0f, 180f),
                            ArrivalOnlyEnd("cave-a", -260f, 760f, 0f)
                        ]
                    }
                ];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown shape.");
        }

        WorldManifestValidator.Validate(manifest);

        Assert.False(WorldPlaces.TryFindTransitionEnd(manifest, 0f, 0f, 0f, out _, out _));
        var oneWay = manifest.transitions.Single(transition => transition.ends.Any(end => end.arrivalOnly));
        Assert.Single(oneWay.ends, end => WorldPlaces.CanBeEntered(end));
    }

    // A second surface place needs no way to the spawn's place when it has no transition end,
    // and has one when a two-way transition joins them.
    [Theory]
    [InlineData("second surface place without an end")]
    [InlineData("two-way transition into a second surface place")]
    public void ASecondSurfacePlaceThatLeavesNobodyTrappedIsValid(string shape)
    {
        var manifest = CreateManifest();
        AddField(manifest);
        if (shape == "two-way transition into a second surface place")
        {
            manifest.transitions =
            [
                manifest.transitions[0],
                manifest.transitions[1],
                FieldTransition(End("field", 200f, 202f, 0f, 2f, 198f, 1f, 90f))
            ];
        }
        else if (shape != "second surface place without an end")
        {
            throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown shape.");
        }

        WorldManifestValidator.Validate(manifest);

        Assert.Equal(3, WorldPlaces.FindPlace(manifest, 200f, 0f));
    }

    // The edges of a place and of a volume belong to it.
    [Fact]
    public void ThePlaceLookupsFindThePlaceAndTheTransitionEndOfAPointEdgesIncluded()
    {
        var manifest = CreateManifest();

        Assert.Equal(0, WorldPlaces.FindPlace(manifest, 0f, 0f));
        Assert.Equal(0, WorldPlaces.FindPlace(manifest, 100f, -100f));
        Assert.Equal(1, WorldPlaces.FindPlace(manifest, -200f, 800f));
        Assert.Equal(2, WorldPlaces.FindPlace(manifest, 150f, 750f));
        Assert.Equal(-1, WorldPlaces.FindPlace(manifest, 100.01f, 0f));
        Assert.Equal(-1, WorldPlaces.FindPlace(manifest, 0f, 400f));

        Assert.True(WorldPlaces.TryFindTransitionEnd(manifest, 12f, 2f, 12f, out var transition, out var end));
        Assert.Equal((0, 0), (transition, end));
        Assert.True(WorldPlaces.TryFindTransitionEnd(manifest, 111f, 0f, 781f, out transition, out end));
        Assert.Equal((1, 1), (transition, end));
        Assert.False(WorldPlaces.TryFindTransitionEnd(manifest, 12f, 2.01f, 12f, out transition, out end));
        Assert.Equal((-1, -1), (transition, end));
        Assert.False(WorldPlaces.TryFindTransitionEnd(manifest, 8f, 0f, 11f, out _, out _));

        Assert.Equal(1, WorldPlaces.OtherEnd(0));
        Assert.Equal(0, WorldPlaces.OtherEnd(1));
    }

    // A surface from -100 to 100, the underground area from z 700 on with two caves 300 m apart,
    // stairs from the surface down to the first cave, and a passage between the caves.
    private static WorldManifestDocument CreateManifest()
    {
        return new WorldManifestDocument
        {
            formatVersion = WorldManifestFormat.Version,
            worldId = "test-world",
            displayName = "Test World",
            clientSceneName = "TestWorld",
            bounds = Bounds(-300f, 300f, -100f, 1000f),
            undergroundStartZ = 700f,
            places =
            [
                Place("surface", WorldPlaceKinds.Surface, Bounds(-100f, 100f, -100f, 100f)),
                Place("cave-a", WorldPlaceKinds.Underground, Bounds(-300f, -200f, 700f, 800f)),
                Place("cave-b", WorldPlaceKinds.Underground, Bounds(100f, 300f, 700f, 800f))
            ],
            transitions =
            [
                new WorldTransitionDocument
                {
                    id = "cellar-stairs",
                    ends =
                    [
                        End("surface", 10f, 12f, 10f, 12f, 8f, 11f, 0f),
                        End("cave-a", -250f, -248f, 750f, 752f, -246f, 751f, 90f)
                    ]
                },
                new WorldTransitionDocument
                {
                    id = "cave-passage",
                    ends =
                    [
                        End("cave-a", -210f, -208f, 780f, 782f, -212f, 781f, 270f),
                        End("cave-b", 110f, 112f, 780f, 782f, 114f, 781f, 90f)
                    ]
                }
            ],
            spawn = new WorldSpawnDocument()
        };
    }

    private static void Break(WorldManifestDocument manifest, string rule)
    {
        var stairs = manifest.transitions[0];
        var passage = manifest.transitions[1];
        switch (rule)
        {
            case "no place":
                manifest.places = [];
                break;
            case "no surface place":
                manifest.places = [manifest.places[1]];
                break;
            case "unknown kind":
                manifest.places[1].kind = "attic";
                break;
            case "duplicate place id":
                manifest.places[2].id = "cave-a";
                break;
            case "duplicate transition id":
                passage.id = "cellar-stairs";
                break;
            case "place outside the bounds":
                manifest.places[2].bounds.maximumX = 301f;
                break;
            case "surface place near the border":
                manifest.places[0].bounds.maximumZ = 100.5f;
                break;
            case "underground place south of the border":
                manifest.places[1].bounds.minimumZ = 699f;
                break;
            case "overlapping places":
                manifest.places[1].bounds.maximumX = 100f;
                break;
            case "underground places too close":
                manifest.places[1].bounds.maximumX = -99f;
                break;
            case "spawn in no place":
                manifest.spawn.x = 150f;
                break;
            case "spawn underground":
                manifest.spawn.x = -250f;
                manifest.spawn.z = 750f;
                break;
            case "spawn in a volume":
                manifest.spawn.x = 11f;
                manifest.spawn.z = 11f;
                break;
            case "spawn near a volume":
                manifest.spawn.x = 12.5f;
                manifest.spawn.z = 11f;
                break;
            case "one end":
                stairs.ends = [stairs.ends[0]];
                break;
            case "unknown place id":
                stairs.ends[1].placeId = "cave-c";
                break;
            case "volume outside its place":
                stairs.ends[0].volume.maximumX = 100.5f;
                break;
            case "arrival outside its place":
                passage.ends[1].arrival.x = 301f;
                break;
            case "overlapping volumes":
                passage.ends[0].volume = Volume(11f, 13f, 11f, 13f);
                passage.ends[0].placeId = "surface";
                passage.ends[0].arrival = Arrival(20f, 20f);
                break;
            case "arrival near a volume":
                stairs.ends[0].arrival.x = 12.5f;
                break;
            case "volume too high":
                passage.ends[0].volume.maximumY = 512f;
                break;
            case "arrival too low":
                passage.ends[1].arrival.y = -512f;
                break;
            case "arrival-only end with a volume":
                stairs.ends[1].arrivalOnly = true;
                break;
            case "both ends arrival only":
                MakeArrivalOnly(passage.ends[0]);
                MakeArrivalOnly(passage.ends[1]);
                break;
            case "only way out arrival only":
                // Cave B is reached from cave A, and its only end leads nowhere.
                MakeArrivalOnly(passage.ends[1]);
                break;
            case "chain without a way out":
                // The stairs lead only down, and the passage joins two caves without a way up.
                MakeArrivalOnly(stairs.ends[1]);
                break;
            case "one way into a second surface place":
                // A surface place is no way out by itself: only the spawn's place is.
                AddField(manifest);
                manifest.transitions = [stairs, passage, FieldTransition(ArrivalOnlyEnd("field", 200f, 0f, 90f))];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(rule), rule, "Unknown rule.");
        }
    }

    // Adds the surface place 'field' east of the spawn's place, without a transition end.
    private static void AddField(WorldManifestDocument manifest)
    {
        manifest.places = [.. manifest.places, Place("field", WorldPlaceKinds.Surface, Bounds(150f, 290f, -100f, 100f))];
    }

    // A transition from the box around (31, 31) in the spawn's place to the given end in 'field'.
    private static WorldTransitionDocument FieldTransition(WorldTransitionEndDocument fieldEnd)
    {
        return new WorldTransitionDocument
        {
            id = "field-path",
            ends = [End("surface", 30f, 32f, 30f, 32f, 28f, 31f, 270f), fieldEnd]
        };
    }

    // A surface World with a transition from the box around (9, -9) to an arrival-only end at
    // (-6, 0, 9); extraEndField goes into the arrival-only end.
    private static string OneWayManifestJson(string extraEndField)
    {
        return $$"""
            {
              "formatVersion": 4,
              "worldId": "test-world",
              "displayName": "Test World",
              "clientSceneName": "TestWorld",
              "groundHeight": 0.0,
              "bounds": { "minimumX": -14.0, "maximumX": 14.0, "minimumZ": -14.0, "maximumZ": 1000.0 },
              "undergroundStartZ": 700.0,
              "places": [
                {
                  "id": "surface",
                  "kind": "surface",
                  "bounds": { "minimumX": -14.0, "maximumX": 14.0, "minimumZ": -14.0, "maximumZ": 14.0 }
                }
              ],
              "transitions": [
                {
                  "id": "one-way",
                  "ends": [
                    {
                      "placeId": "surface",
                      "volume": { "minimumX": 8.0, "maximumX": 10.0, "minimumY": -1.0, "maximumY": 2.0, "minimumZ": -10.0, "maximumZ": -8.0 },
                      "arrival": { "x": 6.0, "y": 0.0, "z": -9.0, "yawDegrees": 180.0 }
                    },
                    {
                      "placeId": "surface",
                      "arrivalOnly": true,{{extraEndField}}
                      "arrival": { "x": -6.0, "y": 0.0, "z": 9.0, "yawDegrees": 90.0 }
                    }
                  ]
                }
              ],
              "spawn": { "x": 0.0, "y": 0.0, "z": -1.0, "yawDegrees": 0.0 }
            }
            """;
    }

    // Writes the manifest of World test-world into a temporary World data root and loads it.
    private static WorldManifestDocument LoadFromFile(string json)
    {
        var root = Path.Combine(Path.GetTempPath(), "MmorpgWorldManifestTests", Guid.NewGuid().ToString("N"));
        var worldDirectory = Path.Combine(root, "test-world");
        Directory.CreateDirectory(worldDirectory);
        try
        {
            File.WriteAllText(Path.Combine(worldDirectory, WorldManifestFormat.FileName), json);
            return WorldManifestFileStore.Load(root, "test-world");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static WorldBoundsDocument Bounds(float minimumX, float maximumX, float minimumZ, float maximumZ)
    {
        return new WorldBoundsDocument { minimumX = minimumX, maximumX = maximumX, minimumZ = minimumZ, maximumZ = maximumZ };
    }

    private static WorldPlaceDocument Place(string id, string kind, WorldBoundsDocument bounds)
    {
        return new WorldPlaceDocument { id = id, kind = kind, bounds = bounds };
    }

    // A volume from 1 m below to 2 m above the ground over the box, with the arrival on the
    // ground.
    private static WorldTransitionEndDocument End(
        string placeId,
        float minimumX,
        float maximumX,
        float minimumZ,
        float maximumZ,
        float arrivalX,
        float arrivalZ,
        float yaw)
    {
        return new WorldTransitionEndDocument
        {
            placeId = placeId,
            volume = Volume(minimumX, maximumX, minimumZ, maximumZ),
            arrival = Arrival(arrivalX, arrivalZ, yaw)
        };
    }

    // An end in the place that a character arrives at on the ground and cannot enter.
    private static WorldTransitionEndDocument ArrivalOnlyEnd(string placeId, float arrivalX, float arrivalZ, float yaw)
    {
        return new WorldTransitionEndDocument
        {
            placeId = placeId,
            arrivalOnly = true,
            arrival = Arrival(arrivalX, arrivalZ, yaw)
        };
    }

    // Makes the end arrival only, which leaves it without a volume.
    private static void MakeArrivalOnly(WorldTransitionEndDocument end)
    {
        end.arrivalOnly = true;
        end.volume = new WorldVolumeDocument();
    }

    private static WorldVolumeDocument Volume(float minimumX, float maximumX, float minimumZ, float maximumZ)
    {
        return new WorldVolumeDocument
        {
            minimumX = minimumX,
            maximumX = maximumX,
            minimumY = -1f,
            maximumY = 2f,
            minimumZ = minimumZ,
            maximumZ = maximumZ
        };
    }

    private static WorldArrivalDocument Arrival(float x, float z, float yaw = 0f)
    {
        return new WorldArrivalDocument { x = x, y = 0f, z = z, yawDegrees = yaw };
    }

    private static string WorldDataRootPath()
    {
        return RepositoryPaths.Worlds;
    }
}
